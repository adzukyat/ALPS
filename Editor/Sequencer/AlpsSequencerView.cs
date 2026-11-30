using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>What the timeline view needs from the window that hosts it.</summary>
    public interface IAlpsSequencerHost
    {
        /// <summary>The show edited, or null.</summary>
        AlpsSequencerDocument Document { get; }

        AlpsSequencerState State { get; }

        /// <summary>Sequence seconds of the playhead.</summary>
        double PlayheadSeconds { get; }

        bool IsPlaying { get; }

        /// <summary>Whether the Timeline window is locked to another Timeline, so the preview cannot follow.</summary>
        bool PreviewBlocked { get; }

        void TogglePlay();

        /// <summary>Moves the playhead to <paramref name="sequenceSeconds"/>, through the preview where it can.</summary>
        void Seek(double sequenceSeconds);
    }

    /// <summary>
    /// The ALPS timeline in UI Toolkit. A toolbar, a ruler in bars
    /// and beats that goes on as far as one scrolls, and per track a row with its target, the
    /// triangle that folds it and a summary of its notes, and a lane per effect kind.
    ///
    /// The lanes are drawn, not built: one element paints the rows in view
    /// (<c>generateVisualContent</c>), labels come from a pool laid out for what is in view, and
    /// pointer input is hit tested against the same geometry. Hovering only repaints; a drag
    /// recomputes the cached model and lays the labels out again. The header column holds real
    /// elements (object fields, buttons), rebuilt only when the tracks or their lanes change.
    ///
    /// Seams for the second part of the window: <see cref="AboveTracksHeader"/> and
    /// <see cref="AboveTracksCanvas"/> (lanes above the tracks, such as the reference audio),
    /// <see cref="RulerOverlay"/> (markers on the ruler) and the mapping between beats and pixels
    /// (<see cref="BeatToX"/>, <see cref="XToBeat"/>, <see cref="ViewChanged"/>). The selection's
    /// cards are in Unity's Inspector (<see cref="AlpsSequencerInspector"/>), told to rebuild
    /// after every refresh.
    /// </summary>
    public sealed partial class AlpsSequencerView : VisualElement
    {
        public const float HeaderWidth = 268f;
        public const float RulerHeight = 22f;
        public const float TrackHeight = 30f;
        public const float LaneHeight = 34f;
        public const float AddHeight = 32f;

        /// <summary>Beats past the last note the content reaches, two bars.</summary>
        public const float ContentTail = 8f;

        internal enum RowType
        {
            Track,
            Lane,
            Add,
        }

        internal sealed class RowInfo
        {
            public RowType type;
            public int track;
            public AlpsEffectKind kind;
            public float y;
            public float height;
            public VisualElement header;

            public float Bottom => y + height;
        }

        /// <summary>The sequence as the view draws it: the groups' copies and where each note stands on its lane.</summary>
        internal sealed class ModelCache
        {
            public readonly Dictionary<string, int> order = new Dictionary<string, int>();
            public readonly Dictionary<long, List<AlpsNote>> laneNotes = new Dictionary<long, List<AlpsNote>>();
            public readonly Dictionary<int, List<AlpsNote>> trackNotes = new Dictionary<int, List<AlpsNote>>();
            public readonly Dictionary<int, int> noteTracks = new Dictionary<int, int>();
            public readonly Dictionary<int, List<AlpsNote>> groupMembers = new Dictionary<int, List<AlpsNote>>();
            public readonly Dictionary<int, HashSet<long>> groupLanes = new Dictionary<int, HashSet<long>>();
            public readonly Dictionary<int, AlpsGroupSpan> groupSpans = new Dictionary<int, AlpsGroupSpan>();
            public readonly Dictionary<int, List<AlpsNoteCopy>> groupCopies = new Dictionary<int, List<AlpsNoteCopy>>();
            public readonly Dictionary<long, List<AlpsNoteCopy>> laneCopies = new Dictionary<long, List<AlpsNoteCopy>>();
            public readonly Dictionary<long, List<AlpsGroupSpan>> laneGroups = new Dictionary<long, List<AlpsGroupSpan>>();
            public readonly Dictionary<int, List<AlpsSummaryBlock>> summaries = new Dictionary<int, List<AlpsSummaryBlock>>();
            public readonly Dictionary<int, int> groupNumbers = new Dictionary<int, int>();
            public readonly Dictionary<long, LaneIndex> laneIndex = new Dictionary<long, LaneIndex>();
            public float endBeat;

            /// <summary>The earliest beat a note or a group starts on, which the view scrolls back to.</summary>
            public float startBeat = float.PositiveInfinity;
        }

        /// <summary>The notes of a lane by start, so what lies in view is found without going through all of them.</summary>
        internal sealed class LaneIndex
        {
            public AlpsNote[] notes;
            /// <summary>Where each note stands in the lane's own order, the sequence's.</summary>
            public int[] places;
            public float longest;

            public LaneIndex(List<AlpsNote> lane)
            {
                places = new int[lane.Count];
                for (var i = 0; i < places.Length; i++)
                {
                    places[i] = i;
                }

                Array.Sort(places, (a, b) => lane[a].start != lane[b].start ? lane[a].start.CompareTo(lane[b].start) : a.CompareTo(b));
                notes = new AlpsNote[places.Length];
                for (var i = 0; i < places.Length; i++)
                {
                    notes[i] = lane[places[i]];
                    longest = Mathf.Max(longest, notes[i].length);
                }
            }
        }

        private static readonly AlpsEffectKind[] Kinds =
        {
            AlpsEffectKind.Move, AlpsEffectKind.Cone, AlpsEffectKind.Color, AlpsEffectKind.Brightness,
            AlpsEffectKind.Flicker, AlpsEffectKind.Gobo, AlpsEffectKind.Laser,
        };

        private static readonly float[] GridChoices = { 1f, 0.5f, 1f / 3f, 0.25f, 0.125f };
        private static readonly string[] GridKeys = { "seq.grid.1", "seq.grid.2", "seq.grid.3", "seq.grid.4", "seq.grid.8" };

        private readonly IAlpsSequencerHost _host;

        // Toolbar
        private readonly VisualElement _toolbar;
        private readonly DropdownField _showPicker;
        private readonly AlpsSegmentedControl _tools;
        private readonly Button _toStart;
        private readonly Button _previousFrame;
        private readonly Button _play;
        private readonly AlpsVectorIcon _playIcon;
        private readonly Button _nextFrame;
        private readonly Button _toEnd;
        private readonly Slider _zoom;
        private readonly AlpsNumberBox _bpm;
        private readonly AlpsNumberBox _firstBeat;
        private readonly DropdownField _grid;
        private readonly Button _tap;
        private readonly Button _metronome;
        private readonly Label _notice;
        private readonly Label _playModeNotice;
        private readonly Label _beforeStartNotice;
        private readonly List<VisualElement> _editControls = new List<VisualElement>();

        // Timeline
        private readonly VisualElement _headerViewport;
        private readonly VisualElement _headerContent;
        private readonly VisualElement _laneViewport;
        private readonly VisualElement _laneCanvas;
        private readonly VisualElement _labelLayer;
        private readonly VisualElement _overlay;
        private readonly VisualElement _ruler;
        private readonly VisualElement _rulerCanvas;
        private readonly VisualElement _rulerLabelLayer;
        private readonly VisualElement _playhead;
        private readonly VisualElement _rulerPlayhead;
        private readonly VisualElement _marquee;
        private readonly VisualElement _snapGuide;
        private readonly VisualElement _headerDropLine;
        private readonly VisualElement _laneDropLine;
        private readonly Label _dropHint;
        private readonly Scroller _vScroller;
        private readonly Scroller _hScroller;
        private readonly VisualElement _topSpacer;
        private readonly VisualElement _bottomCorner;

        private readonly List<RowCanvas> _rowCanvases = new List<RowCanvas>();
        private readonly List<Label> _noteLabels = new List<Label>();
        private readonly List<Label> _groupLabels = new List<Label>();
        private readonly List<Label> _rulerLabels = new List<Label>();
        private readonly List<PlayableDirectorChoice> _showChoices = new List<PlayableDirectorChoice>();

        private List<RowInfo> _rows = new List<RowInfo>();
        private float _contentHeight;
        private string _structure;
        private ModelCache _cache = new ModelCache();

        private float _scrollBeat;
        private float _scrollY;
        private float _ppb = AlpsSequence.DefaultPixelsPerBeat;
        private bool _syncingScrollers;
        private bool _bpmFocused;
        private bool _firstBeatFocused;

        private struct PlayableDirectorChoice
        {
            public UnityEngine.Playables.PlayableDirector director;
            public string label;
        }

        /// <summary>Raised when another show is picked in the toolbar's show picker.</summary>
        public event Action<UnityEngine.Playables.PlayableDirector> ShowPicked;

        /// <summary>Raised when the scroll or the zoom changes, for whatever draws along the beats above the tracks.</summary>
        public event Action ViewChanged;

        /// <summary>Raised when the playhead line moves: its x in the lanes and whether it is in view.</summary>
        public event Action<float, bool> PlayheadMoved;

        /// <summary>Raised after the view was brought to the sequence, also while an edit is still going on, for what draws the sequence's tempo, audio and markers.</summary>
        public event Action ModelChanged;

        public AlpsSequencerView(IAlpsSequencerHost host)
        {
            _host = host;
            AddToClassList("alps-root");
            AddToClassList("alps-seq");
            var inspectorSheet = AlpsStyleSheets.Load(AlpsStyleSheets.Inspector);
            if (inspectorSheet != null)
            {
                styleSheets.Add(inspectorSheet);
            }

            var sheet = AlpsStyleSheets.Load("AlpsSequencer");
            if (sheet != null)
            {
                styleSheets.Add(sheet);
            }

            AlpsInspectorFont.Apply(this);
            focusable = true;
            pickingMode = PickingMode.Position;

            // --- Toolbar ---
            _toolbar = new VisualElement { name = "alps-seq-toolbar" };
            _toolbar.AddToClassList("alps-seq__toolbar");
            Add(_toolbar);

            // The transport, with Unity Timeline's keys: the start, a frame back, play, a frame on, the end.
            var transport = Group();
            transport.name = "alps-seq-transport";
            transport.AddToClassList("alps-seq__transport");
            _toStart = TransportButton(transport, "alps-seq-to-start", AlpsSequencerIcons.ToStart, "seq.transport.start.tip", GoToStart, out _);
            _previousFrame = TransportButton(transport, "alps-seq-previous-frame", AlpsSequencerIcons.PreviousFrame, "seq.transport.previousFrame.tip", () => StepFrame(-1), out _);
            _play = TransportButton(transport, "alps-seq-play", AlpsSequencerIcons.Play, "seq.play.tip", () => _host.TogglePlay(), out _playIcon);
            _nextFrame = TransportButton(transport, "alps-seq-next-frame", AlpsSequencerIcons.NextFrame, "seq.transport.nextFrame.tip", () => StepFrame(1), out _);
            _toEnd = TransportButton(transport, "alps-seq-to-end", AlpsSequencerIcons.ToEnd, "seq.transport.end.tip", GoToEnd, out _);
            _toolbar.Add(transport);

            _showPicker = new DropdownField { name = "alps-seq-show", tooltip = AlpsStrings.Tr("seq.show.tip") };
            _showPicker.AddToClassList("alps-seq__popup");
            _showPicker.AddToClassList("alps-seq__show");
            _showPicker.RegisterValueChangedCallback(OnShowPicked);
            _toolbar.Add(_showPicker);

            _tools = new AlpsSegmentedControl(null, AlpsStrings.Tr("seq.tool.select"), AlpsStrings.Tr("seq.tool.note")) { name = "alps-seq-tools" };
            _tools.AddToClassList("alps-seq__tools");
            _tools.RegisterValueChangedCallback(evt => SetTool(evt.newValue == 0 ? AlpsSequencerTool.Select : AlpsSequencerTool.Note));
            var toolItems = _tools.Query<Label>(className: AlpsSegmentedControl.ussClassName + "__item").ToList();
            AddToolIcon(toolItems[0], AlpsSequencerIcons.Pointer, "seq.tool.select.tip");
            AddToolIcon(toolItems[1], AlpsSequencerIcons.Pen, "seq.tool.note.tip");
            _toolbar.Add(_tools);

            var bpmGroup = Group();
            bpmGroup.Add(ToolbarLabel(AlpsStrings.Tr("seq.bpm")));
            _bpm = new AlpsNumberBox(string.Empty, "0.###") { name = "alps-seq-bpm" };
            _bpm.AddToClassList("alps-seq__bpm");
            _bpm.Limit = new Vector2(AlpsSequence.MinBpm, AlpsSequence.MaxBpm);
            _bpm.RegisterValueChangedCallback(evt => SetBpm(evt.newValue));
            _bpm.RegisterCallback<FocusInEvent>(_ => _bpmFocused = true);
            _bpm.RegisterCallback<FocusOutEvent>(_ => _bpmFocused = false);
            bpmGroup.Add(_bpm);
            _toolbar.Add(bpmGroup);

            var firstBeatGroup = Group();
            firstBeatGroup.tooltip = AlpsStrings.Tr("seq.firstBeat.tip");
            firstBeatGroup.Add(ToolbarLabel(AlpsStrings.Tr("seq.firstBeat")));
            _firstBeat = new AlpsNumberBox(AlpsStrings.Tr("seq.unit.seconds"), "0.###") { name = "alps-seq-first-beat" };
            _firstBeat.AddToClassList("alps-seq__first-beat");
            _firstBeat.RegisterValueChangedCallback(evt => SetFirstBeat(evt.newValue));
            _firstBeat.RegisterCallback<FocusInEvent>(_ => _firstBeatFocused = true);
            _firstBeat.RegisterCallback<FocusOutEvent>(_ => _firstBeatFocused = false);
            firstBeatGroup.Add(_firstBeat);
            _toolbar.Add(firstBeatGroup);

            var gridGroup = Group();
            gridGroup.Add(ToolbarLabel(AlpsStrings.Tr("seq.grid")));
            _grid = new DropdownField(GridKeys.Select(key => AlpsStrings.Tr(key)).ToList(), 3) { name = "alps-seq-grid" };
            _grid.AddToClassList("alps-seq__popup");
            _grid.RegisterValueChangedCallback(evt => SetGrid(_grid.index));
            gridGroup.Add(_grid);
            _toolbar.Add(gridGroup);

            _tap = new Button(Tap) { name = "alps-seq-tap", text = AlpsStrings.Tr("seq.tap"), tooltip = AlpsStrings.Tr("seq.tap.tip") };
            _tap.AddToClassList("alps-seq__button");
            _toolbar.Add(_tap);

            _metronome = new Button(ToggleMetronome) { name = "alps-seq-metronome", text = AlpsStrings.Tr("seq.metronome"), tooltip = AlpsStrings.Tr("seq.metronome.tip") };
            _metronome.AddToClassList("alps-seq__button");
            _toolbar.Add(_metronome);

            _notice = new Label(AlpsStrings.Tr("seq.timelineLocked")) { name = "alps-seq-notice" };
            _notice.AddToClassList("alps-seq__notice");
            _toolbar.Add(_notice);

            _playModeNotice = new Label(AlpsStrings.Tr("seq.playMode")) { name = "alps-seq-play-mode" };
            _playModeNotice.AddToClassList("alps-seq__notice");
            _toolbar.Add(_playModeNotice);

            _beforeStartNotice = new Label(AlpsStrings.Tr("seq.beforeStart")) { name = "alps-seq-before-start" };
            _beforeStartNotice.AddToClassList("alps-seq__notice");
            _toolbar.Add(_beforeStartNotice);

            var spacer = new VisualElement();
            spacer.AddToClassList("alps-seq__spacer");
            _toolbar.Add(spacer);

            // The zoom, on a scale even in ratio: a step along it zooms by as much anywhere.
            var zoomGroup = Group();
            zoomGroup.tooltip = AlpsStrings.Tr("seq.zoom.tip");
            var zoomLabel = ToolbarLabel(AlpsStrings.Tr("seq.zoom"));
            zoomLabel.AddToClassList("alps-seq__muted");
            zoomGroup.Add(zoomLabel);
            _zoom = new Slider(Mathf.Log(AlpsSequence.MinPixelsPerBeat, 2f), Mathf.Log(AlpsSequence.MaxPixelsPerBeat, 2f)) { name = "alps-seq-zoom" };
            _zoom.AddToClassList("alps-seq__zoom");
            _zoom.SetValueWithoutNotify(Mathf.Log(_ppb, 2f));
            _zoom.RegisterValueChangedCallback(evt => ZoomTo(Mathf.Pow(2f, evt.newValue), ZoomAnchor()));
            zoomGroup.Add(_zoom);
            zoomGroup.style.marginRight = 0;
            _toolbar.Add(zoomGroup);

            // --- Timeline ---
            var main = new VisualElement();
            main.AddToClassList("alps-seq__main");
            Add(main);

            var timeline = new VisualElement { name = "alps-seq-timeline" };
            timeline.AddToClassList("alps-seq__timeline");
            main.Add(timeline);

            // The ruler and the lanes above the tracks stay put while the tracks scroll.
            var top = new VisualElement();
            top.AddToClassList("alps-seq__top");
            timeline.Add(top);

            var topHeader = new VisualElement();
            topHeader.AddToClassList("alps-seq__header-column");
            top.Add(topHeader);
            var rulerHeader = new VisualElement();
            rulerHeader.AddToClassList("alps-seq__hrow");
            rulerHeader.AddToClassList("alps-seq__hrow--ruler");
            rulerHeader.Add(new Label(AlpsStrings.Tr("seq.ruler")));
            topHeader.Add(rulerHeader);
            AboveTracksHeader = new VisualElement { name = "alps-seq-above-header" };
            AboveTracksHeader.AddToClassList("alps-seq__above");
            topHeader.Add(AboveTracksHeader);

            var topCanvas = new VisualElement();
            topCanvas.AddToClassList("alps-seq__top-canvas");
            top.Add(topCanvas);
            _ruler = new VisualElement { name = "alps-seq-ruler" };
            _ruler.AddToClassList("alps-seq__ruler");
            topCanvas.Add(_ruler);
            _rulerCanvas = new VisualElement { pickingMode = PickingMode.Ignore };
            _rulerCanvas.AddToClassList("alps-seq__canvas");
            _rulerCanvas.generateVisualContent += DrawRuler;
            _ruler.Add(_rulerCanvas);
            _rulerLabelLayer = new VisualElement { pickingMode = PickingMode.Ignore };
            _rulerLabelLayer.AddToClassList("alps-seq__layer");
            _ruler.Add(_rulerLabelLayer);
            RulerOverlay = new VisualElement { name = "alps-seq-ruler-overlay", pickingMode = PickingMode.Ignore };
            RulerOverlay.AddToClassList("alps-seq__layer");
            _ruler.Add(RulerOverlay);
            _rulerPlayhead = new VisualElement { pickingMode = PickingMode.Ignore };
            _rulerPlayhead.AddToClassList("alps-seq__playhead");
            _ruler.Add(_rulerPlayhead);
            AboveTracksCanvas = new VisualElement { name = "alps-seq-above-canvas" };
            AboveTracksCanvas.AddToClassList("alps-seq__above");
            topCanvas.Add(AboveTracksCanvas);
            _topSpacer = new VisualElement();
            _topSpacer.AddToClassList("alps-seq__scroll-corner");
            top.Add(_topSpacer);

            // The tracks.
            var body = new VisualElement();
            body.AddToClassList("alps-seq__body");
            timeline.Add(body);

            _headerViewport = new VisualElement { name = "alps-seq-headers" };
            _headerViewport.AddToClassList("alps-seq__header");
            body.Add(_headerViewport);
            _headerContent = new VisualElement();
            _headerContent.AddToClassList("alps-seq__header-content");
            _headerViewport.Add(_headerContent);
            _headerDropLine = new VisualElement { pickingMode = PickingMode.Ignore };
            _headerDropLine.AddToClassList("alps-seq__dropline");
            _headerDropLine.style.display = DisplayStyle.None;
            _headerViewport.Add(_headerDropLine);

            _laneViewport = new VisualElement { name = "alps-seq-lanes", focusable = true };
            _laneViewport.AddToClassList("alps-seq__viewport");
            body.Add(_laneViewport);
            _laneCanvas = new VisualElement { pickingMode = PickingMode.Ignore };
            _laneCanvas.AddToClassList("alps-seq__canvas");
            _laneViewport.Add(_laneCanvas);
            _labelLayer = new VisualElement { pickingMode = PickingMode.Ignore };
            _labelLayer.AddToClassList("alps-seq__layer");
            _laneViewport.Add(_labelLayer);
            _overlay = new VisualElement { pickingMode = PickingMode.Ignore };
            _overlay.AddToClassList("alps-seq__layer");
            _laneViewport.Add(_overlay);
            _dropHint = new Label(AlpsStrings.Tr("seq.dropHint")) { pickingMode = PickingMode.Ignore };
            _dropHint.AddToClassList("alps-seq__drop-hint");
            _overlay.Add(_dropHint);
            _playhead = new VisualElement { pickingMode = PickingMode.Ignore };
            _playhead.AddToClassList("alps-seq__playhead");
            _overlay.Add(_playhead);
            _marquee = new VisualElement { pickingMode = PickingMode.Ignore };
            _marquee.AddToClassList("alps-seq__marquee");
            _marquee.style.display = DisplayStyle.None;
            _overlay.Add(_marquee);
            _snapGuide = new VisualElement { name = "alps-seq-snap-guide", pickingMode = PickingMode.Ignore };
            _snapGuide.AddToClassList("alps-seq__snap-guide");
            _snapGuide.style.display = DisplayStyle.None;
            _overlay.Add(_snapGuide);
            _laneDropLine = new VisualElement { pickingMode = PickingMode.Ignore };
            _laneDropLine.AddToClassList("alps-seq__dropline");
            _laneDropLine.style.display = DisplayStyle.None;
            _overlay.Add(_laneDropLine);

            _vScroller = new Scroller(0f, 1f, value => OnVerticalScroll(value), SliderDirection.Vertical) { name = "alps-seq-vscroll" };
            _vScroller.AddToClassList("alps-seq__vscroll");
            body.Add(_vScroller);

            var bottom = new VisualElement();
            bottom.AddToClassList("alps-seq__bottom");
            timeline.Add(bottom);
            var bottomSpacer = new VisualElement();
            bottomSpacer.AddToClassList("alps-seq__bottom-spacer");
            bottom.Add(bottomSpacer);
            _hScroller = new Scroller(0f, 1f, value => OnHorizontalScroll(value), SliderDirection.Horizontal) { name = "alps-seq-hscroll" };
            _hScroller.AddToClassList("alps-seq__hscroll");
            bottom.Add(_hScroller);
            _bottomCorner = new VisualElement();
            _bottomCorner.AddToClassList("alps-seq__scroll-corner");
            bottom.Add(_bottomCorner);

            _laneViewport.RegisterCallback<GeometryChangedEvent>(_ => OnViewportResized());
            RegisterInput();
            AudioLane = new AlpsAudioLane(this, host);
            TempoMarkers = new AlpsTempoMarkers(this, host);

            // What edits the show, which a show only shown (play mode) turns off; the lanes take
            // no edit then either, but still scroll.
            _editControls.AddRange(new VisualElement[]
            {
                _showPicker, _tools, _play, _bpm, _firstBeat, _grid, _tap, _headerViewport,
                AboveTracksHeader, AboveTracksCanvas, RulerOverlay,
            });

            // The rest of the transport, which does not seek in play mode as the ruler does not.
            _editControls.AddRange(new VisualElement[] { _toStart, _previousFrame, _nextFrame, _toEnd });
            SyncToolbar();
        }

        /// <summary>The reference audio lane above the tracks, with the first beat marker.</summary>
        public AlpsAudioLane AudioLane { get; }

        /// <summary>The tempo change markers on the ruler.</summary>
        public AlpsTempoMarkers TempoMarkers { get; }

        /// <summary>The ruler itself, for what is placed or clicked on it.</summary>
        internal VisualElement Ruler => _ruler;

        /// <summary>Header cells of lanes above the tracks (the reference audio, say), 268 pixels wide, beside <see cref="AboveTracksCanvas"/>.</summary>
        public VisualElement AboveTracksHeader { get; }

        /// <summary>The lanes above the tracks, as wide as the lanes and placed by <see cref="BeatToX"/>.</summary>
        public VisualElement AboveTracksCanvas { get; }

        /// <summary>A layer over the ruler, for markers (the first beat, tempo changes). It takes no pointer events itself; what is added to it does.</summary>
        public VisualElement RulerOverlay { get; }

        /// <summary>The zoom, in pixels per beat.</summary>
        public float PixelsPerBeat => _ppb;

        /// <summary>The beat at the left edge of the lanes.</summary>
        public float ScrollBeat => _scrollBeat;

        /// <summary>How far the tracks are scrolled down, in pixels.</summary>
        public float ScrollY => _scrollY;

        /// <summary>Pixels from the left edge of the lanes to <paramref name="beat"/>.</summary>
        public float BeatToX(double beat)
        {
            return (float)((beat - _scrollBeat) * _ppb);
        }

        /// <summary>The beat at <paramref name="x"/> pixels from the left edge of the lanes.</summary>
        public double XToBeat(float x)
        {
            return _scrollBeat + x / (double)_ppb;
        }

        /// <summary>Width of the lanes in pixels.</summary>
        public float ViewWidth => Mathf.Max(1f, _laneViewport.contentRect.width);

        private AlpsSequence Sequence => _host.Document != null ? _host.Document.Sequence : null;

        private AlpsSequencerState State => _host.State;

        private static VisualElement Group()
        {
            var group = new VisualElement();
            group.AddToClassList("alps-seq__group");
            return group;
        }

        private static Label ToolbarLabel(string text)
        {
            var label = new Label(text);
            label.AddToClassList("alps-seq__label");
            return label;
        }

        /// <summary>A button of the transport: an icon and a tooltip that names its key, no text.</summary>
        private static Button TransportButton(VisualElement group, string name, string[] icon, string tipKey, Action clicked, out AlpsVectorIcon drawn)
        {
            var button = new Button(clicked) { name = name, tooltip = AlpsStrings.Tr(tipKey) };
            button.AddToClassList("alps-seq__button");
            button.AddToClassList("alps-seq__transport-button");
            drawn = new AlpsVectorIcon(null, new Vector2(24f, 24f), 0f, true) { name = name + "-icon" };
            drawn.AddToClassList("alps-seq__transport-icon");
            drawn.SetPaths(icon);
            button.Add(drawn);
            button.EnableInClassList("alps-seq__transport-button--first", group.childCount == 0);
            group.Add(button);
            return button;
        }

        /// <summary>
        /// An icon before the name of a tool, and the tooltip with its key. A label measures its
        /// own text only while it has no children, so the name moves into a label of its own
        /// beside the icon.
        /// </summary>
        private static void AddToolIcon(Label item, string[] icon, string tipKey)
        {
            item.AddToClassList("alps-seq__tool");
            item.tooltip = AlpsStrings.Tr(tipKey);
            var name = new Label(item.text) { pickingMode = PickingMode.Ignore };
            name.AddToClassList("alps-seq__tool-name");
            item.text = string.Empty;
            var drawn = new AlpsVectorIcon(null, new Vector2(24f, 24f), 0f, true);
            drawn.AddToClassList("alps-seq__tool-icon");
            drawn.SetPaths(icon);
            item.Add(drawn);
            item.Add(name);
        }

        // --- Kinds ---

        /// <summary>The colour a kind's notes and chips carry, one per kind so the lanes tell apart at a glance.</summary>
        public static Color KindColor(AlpsEffectKind kind)
        {
            switch (kind)
            {
                case AlpsEffectKind.Move: return Hex(0x7fb2ff);
                case AlpsEffectKind.Cone: return Hex(0xc7a6ff);
                case AlpsEffectKind.Color: return Hex(0xff9bc8);
                case AlpsEffectKind.Brightness: return Hex(0xffd66a);
                case AlpsEffectKind.Flicker: return Hex(0xff9f5a);
                case AlpsEffectKind.Gobo: return Hex(0xb9c46a);
                default: return Hex(0x6ad9e8);
            }
        }

        public static string KindName(AlpsEffectKind kind)
        {
            return AlpsStrings.Tr("effect." + kind.ToString().ToLowerInvariant() + ".name");
        }

        /// <summary>
        /// What a note shows on the timeline: the motion of its effect, or the kind's name for a
        /// colour of one entry and the kinds that have no motion.
        /// </summary>
        public static string NoteName(AlpsNote note)
        {
            var effect = note.effect;
            if (effect == null)
            {
                return KindName(note.kind);
            }

            switch (note.kind)
            {
                case AlpsEffectKind.Move:
                    return AlpsStrings.Tr("seq.motion.move." + effect.moveMotion.ToString().ToLowerInvariant());
                case AlpsEffectKind.Brightness:
                    return AlpsStrings.Tr("seq.motion.brightness." + effect.brightnessMotion.ToString().ToLowerInvariant());
                case AlpsEffectKind.Color:
                    return effect.colors == null || effect.colors.Count < 2
                        ? KindName(note.kind)
                        : AlpsStrings.Tr("seq.motion.color." + effect.colorMotion.ToString().ToLowerInvariant());
                case AlpsEffectKind.Cone:
                    return AlpsStrings.Tr("seq.motion.cone." + effect.coneMotion.ToString().ToLowerInvariant());
                default:
                    return KindName(note.kind);
            }
        }

        private static Color Hex(int rgb, float alpha = 1f)
        {
            return new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, alpha);
        }

        private static int KindIndex(AlpsEffectKind kind)
        {
            return Array.IndexOf(Kinds, kind);
        }

        // --- Refresh ---

        /// <summary>
        /// Brings the whole view to the sequence: the cached model, the rows (and the header
        /// column when the tracks or their lanes changed), the toolbar, the labels and the paint.
        /// </summary>
        public void Refresh()
        {
            var sequence = Sequence;
            if (sequence == null)
            {
                return;
            }

            _ppb = Mathf.Clamp(sequence.pixelsPerBeat, AlpsSequence.MinPixelsPerBeat, AlpsSequence.MaxPixelsPerBeat);
            BuildCache(sequence);
            var structure = StructureKey(sequence);
            if (structure != _structure)
            {
                _structure = structure;
                BuildRows(sequence);
            }

            SyncHeaders(sequence);
            SyncToolbar();
            UpdateScrollers();
            LayoutLabels();
            UpdatePlayhead();
            RepaintRows();
            _rulerCanvas.MarkDirtyRepaint();
            ModelChanged?.Invoke();
            AlpsSequencerInspector.RequestRebuildOf(_host);
        }

        /// <summary>
        /// What a drag changes as it goes: the cached model, the labels and the paint, but not the
        /// header column. With <paramref name="changed"/> only the lanes of those notes (and of the
        /// groups on them) are worked out again, so a pointer move costs what those lanes hold and
        /// not what the whole show does; empty, the notes stayed as they were. Null rebuilds all.
        /// </summary>
        private void SoftRefresh(ICollection<AlpsNote> changed = null)
        {
            var sequence = Sequence;
            if (sequence == null)
            {
                return;
            }

            HashSet<int> tracks = null;
            if (changed == null)
            {
                BuildCache(sequence);
            }
            else if (changed.Count > 0)
            {
                tracks = UpdateCache(sequence, changed);
            }

            UpdateScrollers();
            LayoutLabels();
            UpdatePlayhead();
            if (tracks != null)
            {
                // Only the rows of the tracks whose notes changed are painted again.
                foreach (var track in tracks)
                {
                    RepaintTrack(track, true);
                }
            }
            else
            {
                RepaintRows();
            }
            _rulerCanvas.MarkDirtyRepaint();
            ModelChanged?.Invoke();
        }

        /// <summary>Paints again the rows of the tracks of <paramref name="ids"/>, the notes whose selection changed.</summary>
        private void RepaintTracksOf(IEnumerable<int> ids)
        {
            var tracks = new HashSet<int>();
            foreach (var id in ids)
            {
                if (_cache.noteTracks.TryGetValue(id, out var track))
                {
                    tracks.Add(track);
                }
            }

            foreach (var track in tracks)
            {
                RepaintTrack(track, true);
            }
        }

        /// <summary>Only the paint, for a change of hover.</summary>
        private void Repaint()
        {
            RepaintRows();
        }

        private void RepaintTrack(int track, bool summary = false)
        {
            foreach (var canvas in _rowCanvases)
            {
                if (canvas.row != null && canvas.row.track == track && (canvas.row.type == RowType.Lane || (summary && canvas.row.type == RowType.Track)))
                {
                    canvas.MarkDirtyRepaint();
                }
            }
        }

        private void RepaintRows()
        {
            foreach (var canvas in _rowCanvases)
            {
                if (canvas.row != null)
                {
                    canvas.MarkDirtyRepaint();
                }
            }
        }

        /// <summary>Gives every stretch of every row in view a canvas of its own, at its place.</summary>
        private void LayoutRowCanvases()
        {
            var count = 0;
            var viewHeight = _laneViewport.contentRect.height;
            var viewWidth = ViewWidth;
            if (Sequence != null)
            {
                foreach (var row in _rows)
                {
                    var top = row.y - _scrollY;
                    if (top > viewHeight || top + row.height < 0f)
                    {
                        continue;
                    }

                    for (var x0 = 0f; x0 < viewWidth; x0 += ChunkWidth)
                    {
                        if (count >= _rowCanvases.Count)
                        {
                            var created = new RowCanvas(this);
                            _laneCanvas.Add(created);
                            _rowCanvases.Add(created);
                        }

                        // A canvas that stays where it was keeps its paint: what changed under it
                        // marks it for itself, so a drag paints the rows it changes and no others.
                        var canvas = _rowCanvases[count++];
                        var width = Mathf.Min(ChunkWidth, viewWidth - x0);
                        if (canvas.row == row && Mathf.Approximately(canvas.x0, x0) && Mathf.Approximately(canvas.top, top)
                            && Mathf.Approximately(canvas.width, width) && canvas.style.display == DisplayStyle.Flex)
                        {
                            continue;
                        }

                        canvas.row = row;
                        canvas.x0 = x0;
                        canvas.top = top;
                        canvas.width = width;
                        canvas.style.display = DisplayStyle.Flex;
                        canvas.style.left = x0;
                        canvas.style.width = width;
                        canvas.style.top = top;
                        canvas.style.height = row.height;
                        canvas.MarkDirtyRepaint();
                    }
                }
            }

            for (var i = count; i < _rowCanvases.Count; i++)
            {
                if (_rowCanvases[i].row != null)
                {
                    _rowCanvases[i].row = null;
                    _rowCanvases[i].style.display = DisplayStyle.None;
                }
            }
        }

        /// <summary>Drops the rows so the next <see cref="Refresh"/> builds them again, as after another show is opened.</summary>
        public void Invalidate()
        {
            _structure = null;
        }

        /// <summary>
        /// The whole cached model: the notes by lane, track and group, every group's copies, where
        /// each note and copy stands on its lane, and the summary of every track. The notes are
        /// sorted out once, so this grows with the show and not with its square.
        /// </summary>
        private void BuildCache(AlpsSequence sequence)
        {
            var cache = new ModelCache();
            foreach (var note in sequence.notes)
            {
                if (note == null)
                {
                    continue;
                }

                Bucket(cache.laneNotes, AlpsSequenceEditing.LaneKey(note.track, note.kind)).Add(note);
                Bucket(cache.trackNotes, note.track).Add(note);
                cache.noteTracks[note.id] = note.track;
                if (note.group != 0)
                {
                    Bucket(cache.groupMembers, note.group).Add(note);
                }

                cache.endBeat = Mathf.Max(cache.endBeat, note.End);
                cache.startBeat = Mathf.Min(cache.startBeat, note.start);
            }

            for (var i = 0; i < sequence.groups.Count; i++)
            {
                var group = sequence.groups[i];
                if (group == null || !cache.groupMembers.TryGetValue(group.id, out var members))
                {
                    continue;
                }

                var span = AlpsSequenceEditing.GroupOf(group, members);
                if (span == null)
                {
                    continue;
                }

                cache.groupNumbers[group.id] = i + 1;
                cache.groupSpans[group.id] = span;
                cache.endBeat = Mathf.Max(cache.endBeat, span.End);
                cache.startBeat = Mathf.Min(cache.startBeat, span.start);
                var lanes = new HashSet<long>();
                foreach (var member in span.members)
                {
                    lanes.Add(AlpsSequenceEditing.LaneKey(member.track, member.kind));
                }

                cache.groupLanes[group.id] = lanes;
                foreach (var lane in lanes)
                {
                    Bucket(cache.laneGroups, lane).Add(span);
                }

                var copies = AlpsSequenceEditing.CopiesOf(span, cache.laneNotes);
                cache.groupCopies[group.id] = copies;
                foreach (var copy in copies)
                {
                    Bucket(cache.laneCopies, AlpsSequenceEditing.LaneKey(copy.note.track, copy.note.kind)).Add(copy);
                }
            }

            foreach (var pair in cache.laneNotes)
            {
                cache.laneIndex[pair.Key] = new LaneIndex(pair.Value);
            }

            var ordered = new HashSet<long>(cache.laneNotes.Keys);
            ordered.UnionWith(cache.laneCopies.Keys);
            foreach (var lane in ordered)
            {
                OrderLane(cache, lane);
            }

            foreach (var track in sequence.tracks)
            {
                if (track != null)
                {
                    SummarizeTrack(sequence, cache, track.id);
                }
            }

            _cache = cache;
        }

        /// <summary>
        /// Brings the cached model to <paramref name="changed"/> notes that moved, grew or took
        /// other values during a drag: their lanes, the groups with notes on them and those
        /// groups' lanes, and the summaries of their tracks. Nothing joins or leaves a lane while
        /// a drag goes on, so the notes stay in the buckets they are in. Returns the tracks whose
        /// rows the change reaches.
        /// </summary>
        private HashSet<int> UpdateCache(AlpsSequence sequence, ICollection<AlpsNote> changed)
        {
            var cache = _cache;
            var lanes = new HashSet<long>();
            foreach (var note in changed)
            {
                if (note == null)
                {
                    continue;
                }

                lanes.Add(AlpsSequenceEditing.LaneKey(note.track, note.kind));
                cache.endBeat = Mathf.Max(cache.endBeat, note.End);
                cache.startBeat = Mathf.Min(cache.startBeat, note.start);
            }

            // The groups with notes on those lanes: their round and their copies, which the
            // notes of their lanes cut, are worked out again.
            var touched = new List<AlpsNoteGroup>();
            foreach (var group in sequence.groups)
            {
                if (group != null && cache.groupLanes.TryGetValue(group.id, out var on) && on.Overlaps(lanes))
                {
                    touched.Add(group);
                }
            }

            foreach (var group in touched)
            {
                var span = AlpsSequenceEditing.GroupOf(group, cache.groupMembers[group.id]);
                if (span == null)
                {
                    continue;
                }

                cache.groupSpans[group.id] = span;
                cache.groupCopies[group.id] = AlpsSequenceEditing.CopiesOf(span, cache.laneNotes);
                cache.endBeat = Mathf.Max(cache.endBeat, span.End);
                cache.startBeat = Mathf.Min(cache.startBeat, span.start);
                lanes.UnionWith(cache.groupLanes[group.id]);
            }

            var tracks = new HashSet<int>();
            foreach (var lane in lanes)
            {
                tracks.Add((int)(lane >> 8));
                var spans = new List<AlpsGroupSpan>();
                var copies = new List<AlpsNoteCopy>();
                foreach (var group in sequence.groups)
                {
                    if (group == null || !cache.groupLanes.TryGetValue(group.id, out var on) || !on.Contains(lane)
                        || !cache.groupSpans.TryGetValue(group.id, out var span))
                    {
                        continue;
                    }

                    spans.Add(span);
                    foreach (var copy in cache.groupCopies[group.id])
                    {
                        if (AlpsSequenceEditing.LaneKey(copy.note.track, copy.note.kind) == lane)
                        {
                            copies.Add(copy);
                        }
                    }
                }

                cache.laneGroups[lane] = spans;
                cache.laneCopies[lane] = copies;
                if (cache.laneNotes.TryGetValue(lane, out var notes))
                {
                    cache.laneIndex[lane] = new LaneIndex(notes);
                }

                OrderLane(cache, lane);
            }

            foreach (var track in tracks)
            {
                SummarizeTrack(sequence, cache, track);
            }

            return tracks;
        }

        /// <summary>
        /// The notes of <paramref name="lane"/> that reach into <paramref name="from"/> to
        /// <paramref name="to"/> beats, in the lane's own order (which note lies over which): what
        /// a stretch in view draws and labels, found by start without going through the lane.
        /// </summary>
        internal List<AlpsNote> NotesIn(long lane, double from, double to)
        {
            var found = new List<KeyValuePair<int, AlpsNote>>();
            if (_cache.laneIndex.TryGetValue(lane, out var index))
            {
                var notes = index.notes;
                var least = from - index.longest;
                int low = 0, high = notes.Length;
                while (low < high)
                {
                    var middle = (low + high) / 2;
                    if (notes[middle].start < least)
                    {
                        low = middle + 1;
                    }
                    else
                    {
                        high = middle;
                    }
                }

                for (var i = low; i < notes.Length && notes[i].start <= to; i++)
                {
                    if (notes[i].start + (double)notes[i].length >= from)
                    {
                        found.Add(new KeyValuePair<int, AlpsNote>(index.places[i], notes[i]));
                    }
                }
            }

            found.Sort((a, b) => a.Key.CompareTo(b.Key));
            var result = new List<AlpsNote>(found.Count);
            foreach (var pair in found)
            {
                result.Add(pair.Value);
            }

            return result;
        }

        /// <summary>Where each note and copy of a lane stands on it, written into the cache's order.</summary>
        private static void OrderLane(ModelCache cache, long lane)
        {
            var entries = new List<KeyValuePair<string, AlpsNote>>();
            if (cache.laneNotes.TryGetValue(lane, out var notes))
            {
                foreach (var note in notes)
                {
                    if (note.length > 1e-6f)
                    {
                        entries.Add(new KeyValuePair<string, AlpsNote>(AlpsSequenceEditing.NoteKey(note.id), note));
                    }
                }
            }

            if (cache.laneCopies.TryGetValue(lane, out var copies))
            {
                foreach (var copy in copies)
                {
                    entries.Add(new KeyValuePair<string, AlpsNote>(copy.Key, copy.note));
                }
            }

            AlpsSequenceEditing.OrderLane(entries, cache.order);
        }

        /// <summary>The summary of a track: its notes in the sequence's order, then the copies of the groups on it in the groups' order.</summary>
        private static void SummarizeTrack(AlpsSequence sequence, ModelCache cache, int trackId)
        {
            var copies = new List<AlpsNoteCopy>();
            foreach (var group in sequence.groups)
            {
                if (group == null || !cache.groupCopies.TryGetValue(group.id, out var of))
                {
                    continue;
                }

                foreach (var copy in of)
                {
                    if (copy.note.track == trackId)
                    {
                        copies.Add(copy);
                    }
                }
            }

            cache.trackNotes.TryGetValue(trackId, out var notes);
            cache.summaries[trackId] = AlpsSequenceEditing.Summary(notes ?? new List<AlpsNote>(), copies);
        }

        private static List<T> Bucket<TKey, T>(Dictionary<TKey, List<T>> map, TKey key)
        {
            if (!map.TryGetValue(key, out var list))
            {
                list = new List<T>();
                map.Add(key, list);
            }

            return list;
        }

        private string StructureKey(AlpsSequence sequence)
        {
            var key = new StringBuilder();
            foreach (var track in sequence.tracks)
            {
                if (track == null)
                {
                    continue;
                }

                key.Append(track.id).Append(track.expanded ? '+' : '-');
                foreach (var lane in track.lanes)
                {
                    key.Append((int)lane).Append(',');
                }

                key.Append(track.target.exposedName.GetHashCode()).Append(';');
            }

            return key.ToString();
        }

        private void BuildRows(AlpsSequence sequence)
        {
            _rows = new List<RowInfo>();
            _headerContent.Clear();
            var y = 0f;
            foreach (var track in sequence.tracks)
            {
                if (track == null)
                {
                    continue;
                }

                var trackRow = new RowInfo { type = RowType.Track, track = track.id, y = y, height = TrackHeight };
                trackRow.header = BuildTrackHeader(sequence, track);
                _rows.Add(trackRow);
                _headerContent.Add(trackRow.header);
                y += TrackHeight;
                if (!track.expanded)
                {
                    continue;
                }

                foreach (var kind in Kinds)
                {
                    if (!track.HasLane(kind))
                    {
                        continue;
                    }

                    var laneRow = new RowInfo { type = RowType.Lane, track = track.id, kind = kind, y = y, height = LaneHeight };
                    laneRow.header = BuildLaneHeader(track, kind);
                    _rows.Add(laneRow);
                    _headerContent.Add(laneRow.header);
                    y += LaneHeight;
                }
            }

            var addRow = new RowInfo { type = RowType.Add, y = y, height = AddHeight };
            addRow.header = BuildAddHeader();
            _rows.Add(addRow);
            _headerContent.Add(addRow.header);
            y += AddHeight;
            _contentHeight = y;
            _headerContent.style.height = y;
        }

        private VisualElement BuildTrackHeader(AlpsSequence sequence, AlpsSequenceTrack track)
        {
            var row = new VisualElement { name = "alps-seq-track-" + track.id };
            row.AddToClassList("alps-seq__hrow");
            row.AddToClassList("alps-seq__hrow--track");
            row.userData = track.id;

            var grip = new VisualElement { tooltip = AlpsStrings.Tr("seq.track.grip.tip") };
            grip.AddToClassList("alps-seq__grip");
            grip.generateVisualContent += DrawGrip;
            row.Add(grip);

            var id = track.id;
            var tri = new Button(() => ToggleExpanded(id))
            {
                text = track.expanded ? "▼" : "▶",
                tooltip = AlpsStrings.Tr(track.expanded ? "seq.track.fold" : "seq.track.unfold"),
            };
            tri.AddToClassList("alps-seq__tri");
            row.Add(tri);

            var field = new ObjectField { objectType = typeof(AlpsTarget), allowSceneObjects = true, name = "alps-seq-target" };
            field.AddToClassList("alps-seq__target");
            field.SetValueWithoutNotify(_host.Document != null ? _host.Document.TargetOf(track) : null);
            field.tooltip = TargetTooltip(field.value as AlpsTarget);
            field.RegisterValueChangedCallback(evt => SetTarget(id, evt.newValue as AlpsTarget));
            row.Add(field);

            var target = _host.Document != null ? _host.Document.TargetOf(track) : null;
            if (Kinds.Any(kind => !track.HasLane(kind) && AlpsSequencerInspector.Offers(kind, target)))
            {
                var add = new Button { text = "+", tooltip = AlpsStrings.Tr("seq.track.addLane") };
                add.AddToClassList("alps-seq__hbutton");
                add.clicked += () => ShowAddLaneMenu(id, add.worldBound);
                row.Add(add);
            }

            var remove = new Button(() => RemoveTrack(id)) { text = "×", tooltip = AlpsStrings.Tr("seq.track.remove") };
            remove.AddToClassList("alps-seq__hbutton");
            row.Add(remove);

            RegisterTrackHeaderInput(row, id);
            return row;
        }

        private static string TargetTooltip(AlpsTarget target)
        {
            var tip = AlpsStrings.Tr("seq.track.target.tip");
            if (target == null)
            {
                return tip;
            }

            var path = target.name;
            for (var parent = target.transform.parent; parent != null; parent = parent.parent)
            {
                path = parent.name + " › " + path;
            }

            return path + "\n" + tip;
        }

        private VisualElement BuildLaneHeader(AlpsSequenceTrack track, AlpsEffectKind kind)
        {
            var row = new VisualElement { name = "alps-seq-lane-" + track.id + "-" + kind };
            row.AddToClassList("alps-seq__hrow");
            row.AddToClassList("alps-seq__hrow--lane");
            var chip = new VisualElement();
            chip.AddToClassList("alps-seq__chip");
            chip.style.backgroundColor = KindColor(kind);
            row.Add(chip);
            var name = new Label(KindName(kind));
            name.AddToClassList("alps-seq__lane-name");
            row.Add(name);
            var id = track.id;
            var remove = new Button(() => RemoveLane(id, kind)) { text = "×", tooltip = AlpsStrings.Tr("seq.lane.remove") };
            remove.AddToClassList("alps-seq__hbutton");
            row.Add(remove);
            row.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (evt.button != 0 || IsOnButton(evt.target))
                {
                    return;
                }

                State.SetRow(id, kind);
                State.ClearSelection();
                Refresh();
            });
            return row;
        }

        private VisualElement BuildAddHeader()
        {
            var row = new VisualElement();
            row.AddToClassList("alps-seq__hrow");
            row.AddToClassList("alps-seq__hrow--add");
            var add = new Button(AddTrack) { name = "alps-seq-add-track", text = AlpsStrings.Tr("seq.addTrack") };
            add.AddToClassList("alps-seq__button");
            row.Add(add);
            return row;
        }

        private static bool IsOnButton(IEventHandler target)
        {
            for (var element = target as VisualElement; element != null; element = element.parent)
            {
                if (element is Button || element is ObjectField)
                {
                    return true;
                }

                if (element.ClassListContains("alps-seq__hrow"))
                {
                    return false;
                }
            }

            return false;
        }

        private void SyncHeaders(AlpsSequence sequence)
        {
            var active = State.ActiveRow;
            foreach (var row in _rows)
            {
                if (row.header == null)
                {
                    continue;
                }

                var on = active.IsSet && row.type != RowType.Add && active.track == row.track
                         && (row.type == RowType.Track ? !active.lane : active.lane && active.kind == row.kind);
                row.header.EnableInClassList("alps-seq__hrow--active", on);
                if (row.type == RowType.Track)
                {
                    var field = row.header.Q<ObjectField>("alps-seq-target");
                    var track = sequence.FindTrack(row.track);
                    if (field != null && track != null)
                    {
                        var target = _host.Document != null ? _host.Document.TargetOf(track) : null;
                        if (field.value != target)
                        {
                            field.SetValueWithoutNotify(target);
                        }

                        field.tooltip = TargetTooltip(target);
                    }
                }
            }
        }

        /// <summary>Fills the show picker; shown only while the open scenes hold more than one show.</summary>
        public void SetShows(IList<UnityEngine.Playables.PlayableDirector> directors, UnityEngine.Playables.PlayableDirector current)
        {
            _showChoices.Clear();
            var names = new Dictionary<string, int>();
            foreach (var director in directors)
            {
                if (director == null)
                {
                    continue;
                }

                var label = director.name + (director.playableAsset != null ? " — " + director.playableAsset.name : string.Empty);
                names.TryGetValue(label, out var seen);
                names[label] = seen + 1;
                if (seen > 0)
                {
                    label += " (" + (seen + 1) + ")";
                }

                _showChoices.Add(new PlayableDirectorChoice { director = director, label = label });
            }

            _showPicker.choices = _showChoices.Select(choice => choice.label).ToList();
            var index = _showChoices.FindIndex(choice => choice.director == current);
            _showPicker.SetValueWithoutNotify(index >= 0 ? _showChoices[index].label : string.Empty);
            _showPicker.style.display = _showChoices.Count > 1 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void OnShowPicked(ChangeEvent<string> evt)
        {
            var choice = _showChoices.FindIndex(c => c.label == evt.newValue);
            if (choice >= 0)
            {
                ShowPicked?.Invoke(_showChoices[choice].director);
            }
        }

        /// <summary>Brings the toolbar to the sequence and the transport.</summary>
        public void SyncToolbar()
        {
            _tools.SetValueWithoutNotify(State != null && State.Tool == AlpsSequencerTool.Select ? 0 : 1);
            var playing = _host.IsPlaying;
            if (playing != _play.ClassListContains("alps-seq__button--on"))
            {
                _playIcon.SetPaths(playing ? AlpsSequencerIcons.Pause : AlpsSequencerIcons.Play);
                _play.tooltip = AlpsStrings.Tr(playing ? "seq.pause.tip" : "seq.play.tip");
                _play.EnableInClassList("alps-seq__button--on", playing);
            }

            _zoom.SetValueWithoutNotify(Mathf.Log(_ppb, 2f));
            _metronome.EnableInClassList("alps-seq__button--on", AlpsSequencerPrefs.Metronome);
            _notice.style.display = _host.PreviewBlocked ? DisplayStyle.Flex : DisplayStyle.None;
            var readOnly = _host.Document != null && _host.Document.ReadOnly;
            _playModeNotice.style.display = readOnly ? DisplayStyle.Flex : DisplayStyle.None;
            _beforeStartNotice.style.display = HasNotesBeforeStart ? DisplayStyle.Flex : DisplayStyle.None;
            EnableInClassList("alps-seq--read-only", readOnly);
            foreach (var control in _editControls)
            {
                if (control.enabledSelf == readOnly)
                {
                    control.SetEnabled(!readOnly);
                }
            }

            var sequence = Sequence;
            if (sequence == null)
            {
                return;
            }

            if (!_bpmFocused)
            {
                _bpm.SetValueWithoutNotify(sequence.bpm);
            }

            if (!_firstBeatFocused)
            {
                _firstBeat.SetValueWithoutNotify(sequence.firstBeatSeconds);
            }

            var gridIndex = 0;
            for (var i = 1; i < GridChoices.Length; i++)
            {
                if (Mathf.Abs(GridChoices[i] - sequence.gridBeats) < Mathf.Abs(GridChoices[gridIndex] - sequence.gridBeats))
                {
                    gridIndex = i;
                }
            }

            _grid.SetValueWithoutNotify(_grid.choices[gridIndex]);
        }

        // --- Scrolling and zoom ---

        /// <summary>
        /// The beat the lanes scroll back to: sequence time 0, or beat 0 when that comes first,
        /// and a beat before the earliest note or group should one start before sequence time 0
        /// (after the first beat moved later or the tempo dropped), so nothing is out of reach.
        /// </summary>
        private float LeftLimit()
        {
            var sequence = Sequence;
            var limit = Mathf.Min(0f, sequence != null ? AlpsSequenceEditing.MinBeat(sequence) : 0f);
            if (sequence != null && _cache.startBeat < limit)
            {
                limit = Mathf.Floor(_cache.startBeat) - 1f;
            }

            return limit;
        }

        /// <summary>Whether a note or a group starts before sequence time 0, where it does not play.</summary>
        internal bool HasNotesBeforeStart
        {
            get
            {
                var sequence = Sequence;
                return sequence != null && _cache.startBeat < AlpsSequenceEditing.MinBeat(sequence) - AlpsNote.Epsilon;
            }
        }

        /// <summary>The beat the content reaches: a little past the last note, at least a few bars, and as far as one has scrolled.</summary>
        private float ContentEnd()
        {
            return Mathf.Max(_cache.endBeat + ContentTail, 4f * AlpsTempoMap.BeatsPerBar);
        }

        private void UpdateScrollers()
        {
            _syncingScrollers = true;
            try
            {
                var viewBeats = ViewWidth / _ppb;
                var low = LeftLimit();
                var high = Mathf.Max(ContentEnd() - viewBeats, _scrollBeat + viewBeats * 0.5f);
                high = Mathf.Max(high, low);
                _hScroller.lowValue = low;
                _hScroller.highValue = high;
                _hScroller.Adjust(Mathf.Clamp01(viewBeats / Mathf.Max(viewBeats, high - low + viewBeats)));
                _hScroller.value = Mathf.Clamp(_scrollBeat, low, high);

                var viewHeight = Mathf.Max(1f, _laneViewport.contentRect.height);
                var maxY = Mathf.Max(0f, _contentHeight - viewHeight);
                _scrollY = Mathf.Clamp(_scrollY, 0f, maxY);
                _vScroller.lowValue = 0f;
                _vScroller.highValue = maxY;
                _vScroller.Adjust(Mathf.Clamp01(viewHeight / Mathf.Max(viewHeight, _contentHeight)));
                _vScroller.value = _scrollY;
                var showV = maxY > 0.5f;
                _vScroller.style.display = showV ? DisplayStyle.Flex : DisplayStyle.None;
                var width = showV ? _vScroller.resolvedStyle.width : 0f;
                if (float.IsNaN(width) || width <= 0f)
                {
                    width = showV ? 13f : 0f;
                }

                _topSpacer.style.width = width;
                _bottomCorner.style.width = width;
                _headerContent.style.top = -_scrollY;
            }
            finally
            {
                _syncingScrollers = false;
            }
        }

        private void OnHorizontalScroll(float value)
        {
            if (_syncingScrollers)
            {
                return;
            }

            ScrollTo(value, _scrollY);
        }

        private void OnVerticalScroll(float value)
        {
            if (_syncingScrollers)
            {
                return;
            }

            ScrollTo(_scrollBeat, value);
        }

        /// <summary>Scrolls the lanes to <paramref name="beat"/> at the left edge and <paramref name="y"/> pixels down.</summary>
        public void ScrollTo(float beat, float y)
        {
            _scrollBeat = Mathf.Max(LeftLimit(), beat);
            _scrollY = Mathf.Max(0f, y);
            UpdateScrollers();
            LayoutLabels();
            UpdatePlayhead();
            RepaintRows();
            _rulerCanvas.MarkDirtyRepaint();
            ViewChanged?.Invoke();
        }

        private void OnViewportResized()
        {
            UpdateScrollers();
            LayoutLabels();
            UpdatePlayhead();
            RepaintRows();
            _rulerCanvas.MarkDirtyRepaint();
            ViewChanged?.Invoke();
        }

        /// <summary>
        /// Zooms by <paramref name="factor"/>, keeping the beat under <paramref name="anchorX"/>
        /// (the pointer) in place, or the left edge without one.
        /// </summary>
        public void ZoomBy(float factor, float? anchorX)
        {
            ZoomTo(_ppb * factor, anchorX);
        }

        /// <summary>
        /// Zooms to <paramref name="pixelsPerBeat"/>, keeping the beat at <paramref name="anchorX"/>
        /// pixels from the left edge of the lanes where it is, or the left edge without one. The
        /// zoom travels with the sequence but is no undo step, since it changes how the show is
        /// seen, not the show.
        /// </summary>
        public void ZoomTo(float pixelsPerBeat, float? anchorX)
        {
            var sequence = Sequence;
            if (sequence == null)
            {
                return;
            }

            var x = anchorX ?? 0f;
            var anchorBeat = XToBeat(x);
            var ppb = AlpsSequenceEditing.Rnd(Mathf.Clamp(pixelsPerBeat, AlpsSequence.MinPixelsPerBeat, AlpsSequence.MaxPixelsPerBeat));
            _host.Document.SetQuietly(s => s.pixelsPerBeat = ppb);
            _ppb = ppb;
            _zoom.SetValueWithoutNotify(Mathf.Log(ppb, 2f));
            _scrollBeat = Mathf.Max(LeftLimit(), (float)(anchorBeat - x / ppb));
            UpdateScrollers();
            LayoutLabels();
            UpdatePlayhead();
            RepaintRows();
            _rulerCanvas.MarkDirtyRepaint();
            ViewChanged?.Invoke();
        }

        /// <summary>Where the zoom slider zooms around: the playhead while it is in view, else the middle of the lanes.</summary>
        internal float ZoomAnchor()
        {
            var x = BeatToX(PlayheadBeat());
            return x >= 0f && x <= ViewWidth ? x : ViewWidth / 2f;
        }

        // --- Transport ---

        /// <summary>Whether the transport can move the playhead: a show to edit, not one only shown in play mode, which does not seek.</summary>
        private bool CanSeek => _host.Document != null && !_host.Document.ReadOnly;

        /// <summary>Shift+,: the playhead to sequence time 0, the show clip's start.</summary>
        public void GoToStart()
        {
            if (CanSeek)
            {
                _host.Seek(0.0);
                RevealPlayhead();
            }
        }

        /// <summary>Shift+.: the playhead to the end of the show, the show clip's end.</summary>
        public void GoToEnd()
        {
            if (CanSeek)
            {
                _host.Seek(EndSeconds());
                RevealPlayhead();
            }
        }

        /// <summary>The end of the show in sequence seconds: the show clip's length, or the sequence's own without a clip.</summary>
        internal double EndSeconds()
        {
            var document = _host.Document;
            var clip = document != null ? document.Clip : null;
            if (clip != null)
            {
                return clip.duration;
            }

            return Sequence != null ? Sequence.DurationSeconds() : 0.0;
        }

        /// <summary>The frame rate of the director's Timeline, by which , and . step.</summary>
        internal double FrameRate()
        {
            var document = _host.Document;
            var timeline = document != null && document.director != null ? document.director.playableAsset as UnityEngine.Timeline.TimelineAsset : null;
            var rate = timeline != null ? timeline.editorSettings.frameRate : 0.0;
            return rate > 0.0 ? rate : 60.0;
        }

        /// <summary>
        /// , and .: the playhead <paramref name="frames"/> frames of the Timeline's frame rate
        /// back or on, from the frame it is on or the one before or after it when it is between
        /// two, counted on the director's time as the Timeline window counts them. Stepping
        /// pauses playback, and the playhead stops at sequence time 0.
        /// </summary>
        public void StepFrame(int frames)
        {
            var document = _host.Document;
            if (!CanSeek || frames == 0)
            {
                return;
            }

            if (_host.IsPlaying)
            {
                _host.TogglePlay();
            }

            var rate = FrameRate();
            var at = document.DirectorTime(_host.PlayheadSeconds) * rate;
            var nearest = Math.Round(at);
            double frame;
            if (Math.Abs(at - nearest) < 1e-6)
            {
                frame = nearest + frames;
            }
            else
            {
                frame = (frames > 0 ? Math.Ceiling(at) : Math.Floor(at)) + frames - Math.Sign(frames);
            }

            _host.Seek(Math.Max(0.0, document.SequenceSeconds(frame / rate)));
            RevealPlayhead();
        }

        /// <summary>
        /// Scrolls the lanes to the playhead when the transport moved it out of view: just inside
        /// the edge it left by, as playing keeps it.
        /// </summary>
        private void RevealPlayhead()
        {
            var beat = PlayheadBeat();
            var x = BeatToX(beat);
            var margin = Mathf.Min(40f, ViewWidth / 2f);
            if (x < 0f)
            {
                ScrollTo((float)(beat - margin / _ppb), _scrollY);
            }
            else if (x > ViewWidth)
            {
                ScrollTo((float)(beat - (ViewWidth - margin) / _ppb), _scrollY);
            }
        }

        /// <summary>Moves the playhead line to the host's playhead, and keeps it in view while playing.</summary>
        public void UpdatePlayhead()
        {
            var sequence = Sequence;
            if (sequence == null)
            {
                return;
            }

            var beat = AlpsTempoMap.BeatAt(sequence, _host.PlayheadSeconds);
            var x = BeatToX(beat);
            if (_host.IsPlaying && (x < 0f || x > ViewWidth - 24f))
            {
                _scrollBeat = Mathf.Max(LeftLimit(), (float)(beat - 40f / _ppb));
                UpdateScrollers();
                LayoutLabels();
                RepaintRows();
                _rulerCanvas.MarkDirtyRepaint();
                ViewChanged?.Invoke();
                x = BeatToX(beat);
            }

            var visible = x >= -1f && x <= ViewWidth + 1f;
            _playhead.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            _rulerPlayhead.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            _playhead.style.left = Mathf.Round(x);
            _rulerPlayhead.style.left = Mathf.Round(x);
            PlayheadMoved?.Invoke(x, visible);
        }

        /// <summary>The beat of the playhead.</summary>
        public double PlayheadBeat()
        {
            var sequence = Sequence;
            return sequence != null ? AlpsTempoMap.BeatAt(sequence, _host.PlayheadSeconds) : 0.0;
        }

        // --- Labels ---

        private void LayoutLabels()
        {
            LayoutRowCanvases();
            var sequence = Sequence;
            var noteCount = 0;
            var groupCount = 0;
            if (sequence != null)
            {
                var viewHeight = _laneViewport.contentRect.height;
                var viewWidth = ViewWidth;
                foreach (var row in _rows)
                {
                    var top = row.y - _scrollY;
                    if (top > viewHeight || top + row.height < 0f)
                    {
                        if (row.type == RowType.Add)
                        {
                            _dropHint.style.display = DisplayStyle.None;
                        }

                        continue;
                    }

                    if (row.type == RowType.Add)
                    {
                        _dropHint.style.display = DisplayStyle.Flex;
                        _dropHint.style.top = top;
                        _dropHint.style.height = row.height;
                        continue;
                    }

                    if (row.type != RowType.Lane)
                    {
                        continue;
                    }

                    var lane = AlpsSequenceEditing.LaneKey(row.track, row.kind);
                    if (_cache.laneGroups.TryGetValue(lane, out var groups))
                    {
                        foreach (var span in groups)
                        {
                            var x = BeatToX(span.start);
                            var w = Mathf.Min(span.span, span.length) * _ppb;
                            if (x > viewWidth || x + w < 0f || w < 12f)
                            {
                                continue;
                            }

                            var label = Take(_groupLabels, ref groupCount, "alps-seq__group-label");
                            _cache.groupNumbers.TryGetValue(span.group.id, out var number);
                            var text = AlpsStrings.Tr("seq.group.name", number);
                            if (span.Repeats)
                            {
                                text += " ×" + TimesText(span.length / span.span);
                            }

                            label.text = text;
                            PlaceLabel(label, x + 5f, top + 2f, w - 9f, 9f, 1f);
                        }
                    }

                    if (_cache.laneCopies.TryGetValue(lane, out var copies))
                    {
                        foreach (var copy in copies)
                        {
                            LabelNote(copy.note, top, true, viewWidth, ref noteCount);
                        }
                    }

                    foreach (var note in NotesIn(lane, XToBeat(-16f), XToBeat(viewWidth + 16f)))
                    {
                        LabelNote(note, top, false, viewWidth, ref noteCount);
                    }
                }
            }
            else
            {
                _dropHint.style.display = DisplayStyle.None;
            }

            Hide(_noteLabels, noteCount);
            Hide(_groupLabels, groupCount);
            LayoutRulerLabels();
        }

        private void LabelNote(AlpsNote note, float rowTop, bool copy, float viewWidth, ref int count)
        {
            var x = BeatToX(note.start);
            var w = note.length * _ppb;
            if (x > viewWidth || x + w < 0f || w < 14f)
            {
                return;
            }

            var box = NoteBox(note, rowTop);
            var name = NoteName(note);
            float left;
            float width;
            if (note.Repeats)
            {
                if (!FirstShownHit(note, out var x0, out var x1))
                {
                    return;
                }

                left = x + x0 * _ppb;
                width = (x1 - x0) * _ppb;
                name += " ×" + TimesText(note.Times);
            }
            else
            {
                left = x;
                width = box.width;
            }

            if (width < 14f)
            {
                return;
            }

            var label = Take(_noteLabels, ref count, "alps-seq__note-label");
            label.text = name;
            PlaceLabel(label, left + 8f, box.y + 2f, width - 13f, 16f, copy ? 0.45f : 1f);
        }

        /// <summary>
        /// Where the first hit of a repeating note that shows in it lies, in beats from its start:
        /// the first of <see cref="AlpsSequenceEditing.HitsOf"/> that reaches into the note,
        /// found without listing every hit, since a label is placed on every move of a drag.
        /// </summary>
        private static bool FirstShownHit(AlpsNote note, out float x0, out float x1)
        {
            double interval = note.repeat;
            double hitLength = note.HitLength;
            double first = note.FirstHit;
            var from = note.clipIn > 1e-9f ? -(int)Math.Ceiling(hitLength / interval + 1e-9) : 0;
            for (var i = from; first + i * interval < note.length - 1e-6 && i - from < 4096; i++)
            {
                var at = (float)(first + i * interval);
                if (at + hitLength <= 1e-6)
                {
                    continue;
                }

                x0 = Mathf.Max(0f, at);
                x1 = Mathf.Min(note.length, at + (float)hitLength);
                if (x1 - x0 > 1e-6f)
                {
                    return true;
                }
            }

            x0 = 0f;
            x1 = 0f;
            return false;
        }

        private static void PlaceLabel(Label label, float x, float y, float width, float height, float opacity)
        {
            label.style.display = DisplayStyle.Flex;
            label.style.left = x;
            label.style.top = y;
            label.style.width = Mathf.Max(0f, width);
            label.style.height = height;
            label.style.opacity = opacity;
        }

        private Label Take(List<Label> pool, ref int count, string className)
        {
            if (count >= pool.Count)
            {
                var label = new Label { pickingMode = PickingMode.Ignore };
                label.AddToClassList(className);
                (className == "alps-seq__ruler-label" ? _rulerLabelLayer : _labelLayer).Add(label);
                pool.Add(label);
            }

            return pool[count++];
        }

        private static void Hide(List<Label> pool, int from)
        {
            for (var i = from; i < pool.Count; i++)
            {
                if (pool[i].style.display != DisplayStyle.None)
                {
                    pool[i].style.display = DisplayStyle.None;
                }
            }
        }

        /// <summary>How many times, to two decimals.</summary>
        public static string TimesText(float times)
        {
            return (Math.Round(times * 100.0) / 100.0).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>How many beats lie between two labels of the ruler at the zoom.</summary>
        private int RulerEvery()
        {
            return _ppb >= 24f ? 1 : _ppb >= 12f ? 2 : _ppb >= 6f ? 4 : 8;
        }

        private void LayoutRulerLabels()
        {
            var count = 0;
            if (Sequence != null)
            {
                var every = RulerEvery();
                var width = ViewWidth;
                var first = (int)Math.Floor(_scrollBeat / every) * every;
                for (var beat = first; BeatToX(beat) < width; beat += every)
                {
                    var x = BeatToX(beat);
                    if (x < -60f)
                    {
                        continue;
                    }

                    var label = Take(_rulerLabels, ref count, "alps-seq__ruler-label");
                    var bar = AlpsTempoMap.BarOf(beat);
                    var inBar = (int)Math.Round(AlpsTempoMap.BeatInBar(beat));
                    label.text = inBar == 0 ? (bar + 1).ToString() : (bar + 1) + "." + (inBar + 1);
                    label.EnableInClassList("alps-seq__ruler-label--bar", inBar == 0);
                    label.style.display = DisplayStyle.Flex;
                    label.style.left = Mathf.Round(x);
                }
            }

            Hide(_rulerLabels, count);
        }
    }
}
