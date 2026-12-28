using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.ShortcutManagement;
using UnityEditor.Timeline;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.UIElements;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>Per user settings of the ALPS timeline, kept in the editor's preferences.</summary>
    internal static class AlpsSequencerPrefs
    {
        private const string ToolKey = "AdzukiSoft.ALPS.Timeline.Tool";
        private const string MetronomeKey = "AdzukiSoft.ALPS.Timeline.Metronome";

        public static AlpsSequencerTool Tool
        {
            get => (AlpsSequencerTool)EditorPrefs.GetInt(ToolKey, (int)AlpsSequencerTool.Note);
            set => EditorPrefs.SetInt(ToolKey, (int)value);
        }

        /// <summary>Whether the window clicks on the beats while the show plays.</summary>
        public static bool Metronome
        {
            get => EditorPrefs.GetBool(MetronomeKey, false);
            set => EditorPrefs.SetBool(MetronomeKey, value);
        }
    }

    /// <summary>
    /// The ALPS Timeline window (ALPS > Timeline), where a show is authored: it edits the
    /// <see cref="AlpsSequence"/> of a director's <see cref="AlpsShowClip"/>. It finds the show
    /// from the selection, from the director the Timeline window inspects, or the first one in the
    /// open scenes, offers a picker when there are several, and offers to create the show track
    /// and clip on a director that has none.
    ///
    /// What it shows stays right across domain reloads (the director, the selection and the
    /// playhead are serialized), scene changes, the clip or the director being deleted, and undo,
    /// after which the sequence is sanitized and the view rebuilt.
    ///
    /// What is selected in it, notes or the track last touched, Unity's Inspector shows through
    /// <see cref="SelectionObject"/>, which the window makes the editor's selection while it
    /// has one, as Timeline does with a clip. The editor's selection moving on to anything else
    /// clears the window's, and an undo or a redo that takes the selection object away or
    /// brings it back takes the window's selection with it (<see cref="FollowEditorSelection"/>).
    /// </summary>
    public sealed partial class AlpsSequencerWindow : EditorWindow, IAlpsSequencerHost
    {
        public const string MenuPath = AlpsMainMenu.Root + "Timeline";

        [SerializeField] private PlayableDirector director;
        [SerializeField] private AlpsSequencerState state = new AlpsSequencerState();
        [SerializeField] private double localSeconds;
        [SerializeField] private float scrollBeat;
        [SerializeField] private float scrollY;

        // The show last edited, which play mode shows while the director plays a copy of its
        // Timeline without it, and whose director is found again should play mode lose it.
        [SerializeField] private AlpsShowTrack shownTrack;
        [SerializeField] private AlpsShowClip shownAsset;

        /// <summary>Whether a show was picked (not found by the window), which a domain reload keeps.</summary>
        [SerializeField] private bool chosen;

        private AlpsSequencerDocument _document;
        private AlpsSequencerView _view;
        private VisualElement _empty;
        private readonly AlpsSequencerTransport _transport = new AlpsSequencerTransport();
        private PlayableDirector _lastInspected;
        private double _lastDirectorTime = double.NaN;
        private bool _lastPlaying;
        private bool _lastBlocked;
        private bool _localPlaying;
        private double _localClock;
        private int _showsHash;
        private double _lastClickBeat = double.NaN;

        /// <summary>
        /// Whether the editor is in play mode or on its way in or out: the director then plays a
        /// copy of its Timeline that play mode deletes, so the window shows the show and changes
        /// nothing.
        /// </summary>
        private static bool InPlayMode => EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode;

        /// <summary>Whether play and the playhead go through the Timeline window's preview. Tests turn it off to keep the Timeline window shut.</summary>
        internal bool followTimeline = true;

        [MenuItem(MenuPath, false, AlpsMainMenu.TimelinePriority)]
        public static AlpsSequencerWindow Open()
        {
            var window = GetWindow<AlpsSequencerWindow>();
            window.titleContent = new GUIContent(AlpsStrings.Tr("seq.window.title"));
            window.Show();
            return window;
        }

        /// <summary>Opens the window on <paramref name="target"/>'s show.</summary>
        public static AlpsSequencerWindow Open(PlayableDirector target)
        {
            var window = Open();
            window.ShowDirector(target);
            return window;
        }

        /// <summary>
        /// The Hierarchy's way in: on a director, its show (or the offer to make one); on a
        /// container or a fixture, the show of a director that drives it or a container above it.
        /// Above the create items, which keep their own group.
        /// </summary>
        [MenuItem(HierarchyMenuPath, false, -20)]
        private static void OpenFromHierarchy()
        {
            var director = DirectorFor(Selection.activeGameObject);
            if (director != null)
            {
                Open(director);
            }
        }

        [MenuItem(HierarchyMenuPath, true)]
        private static bool CanOpenFromHierarchy()
        {
            return DirectorFor(Selection.activeGameObject) != null;
        }

        public const string HierarchyMenuPath = "GameObject/ALPS/Open in ALPS Timeline";

        /// <summary>
        /// The director whose show <paramref name="gameObject"/> leads to: its own, else that of
        /// a show with a track bound to its target or to a container above it, or null.
        /// </summary>
        public static PlayableDirector DirectorFor(GameObject gameObject)
        {
            if (gameObject == null)
            {
                return null;
            }

            var own = gameObject.GetComponent<PlayableDirector>();
            if (own != null)
            {
                return own;
            }

            var targets = new List<AlpsTarget>(gameObject.GetComponentsInParent<AlpsTarget>(true));
            if (targets.Count == 0)
            {
                return null;
            }

            foreach (var director in AlpsSequencerDocument.DirectorsWithShows())
            {
                var sequence = AlpsShowTrack.FindSequence(director);
                if (sequence == null || sequence.tracks == null)
                {
                    continue;
                }

                foreach (var track in sequence.tracks)
                {
                    var target = AlpsShowTrack.ResolveTarget(director, track);
                    if (target != null && targets.Contains(target))
                    {
                        return director;
                    }
                }
            }

            return null;
        }

        // --- Host ---

        public AlpsSequencerDocument Document => _document;

        public AlpsSequencerState State => state;

        /// <summary>The timeline view, or null while no show is open.</summary>
        public AlpsSequencerView View => _document != null ? _view : null;

        /// <summary>The director whose show is shown, or offered to be made.</summary>
        public PlayableDirector Director => director;

        public double PlayheadSeconds
        {
            get
            {
                // In play mode the playhead shows where the game plays, and the one of edit mode
                // is kept for when it ends.
                if (_document != null && _document.ReadOnly && director != null && EditorApplication.isPlaying)
                {
                    return _document.SequenceSeconds(director.time);
                }

                if (_document != null && AlpsSequencerTransport.IsAttached(director))
                {
                    localSeconds = _document.SequenceSeconds(director.time);
                }

                return localSeconds;
            }
        }

        public bool IsPlaying => _document != null && !_document.ReadOnly && (AlpsSequencerTransport.IsPlaying(director) || _localPlaying);

        public bool PreviewBlocked => director != null && _document != null && !_document.ReadOnly && AlpsSequencerTransport.IsBlocked(director);

        public void TogglePlay()
        {
            if (_document == null || _document.ReadOnly)
            {
                return;
            }

            if (IsPlaying)
            {
                _localPlaying = false;
                AlpsReferenceAudio.SetLocal(null, 0.0, false);
                _transport.Pause(director);
            }
            else if (!followTimeline || !_transport.Play(director, _document.DirectorTime(localSeconds)))
            {
                // The Timeline window cannot take the director: the playhead runs on its own,
                // with nothing in the scene moving.
                _localPlaying = true;
                _localClock = EditorApplication.timeSinceStartup;
            }

            _view?.SyncToolbar();
        }

        public void Seek(double sequenceSeconds)
        {
            if (_document != null && _document.ReadOnly)
            {
                return;
            }

            localSeconds = sequenceSeconds;
            if (_document != null && followTimeline)
            {
                _transport.Seek(director, _document.DirectorTime(sequenceSeconds));
            }

            _view?.UpdatePlayhead();
        }

        // --- Life cycle ---

        private void OnEnable()
        {
            titleContent = new GUIContent(AlpsStrings.Tr("seq.window.title"));
            if (state == null)
            {
                state = new AlpsSequencerState();
            }

            state.Tool = AlpsSequencerPrefs.Tool;
            state.SelectionChanged -= OnStateSelectionChanged;
            state.SelectionChanged += OnStateSelectionChanged;
            EnsureSelectionObject();
            Selection.selectionChanged += OnSelectionChanged;
            Undo.undoRedoEvent += OnUndoRedo;
            EditorApplication.update += Tick;
            EditorApplication.hierarchyChanged += OnHierarchyChanged;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneClosed += OnSceneClosed;
            EditorSceneManager.newSceneCreated += OnNewScene;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private void OnDisable()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            Selection.selectionChanged -= OnSelectionChanged;
            Undo.undoRedoEvent -= OnUndoRedo;
            state.SelectionChanged -= OnStateSelectionChanged;
            EditorApplication.update -= Tick;
            EditorApplication.hierarchyChanged -= OnHierarchyChanged;
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneClosed -= OnSceneClosed;
            EditorSceneManager.newSceneCreated -= OnNewScene;
            if (_view != null)
            {
                scrollBeat = _view.ScrollBeat;
                scrollY = _view.ScrollY;
            }
        }

        private void CreateGUI()
        {
            rootVisualElement.Clear();
            _view = new AlpsSequencerView(this);
            _view.ShowPicked += ShowDirector;
            _view.style.flexGrow = 1f;
            rootVisualElement.Add(_view);

            _empty = new VisualElement();
            _empty.AddToClassList("alps-seq__empty");
            _view.Add(_empty);

            // The director of the show last edited, should a play mode round trip have lost it.
            if (director == null && shownAsset != null && !InPlayMode)
            {
                director = AlpsShowClipEditor.DirectorOf(shownAsset);
            }

            // A show picked before the window was first drawn stays; otherwise the window finds
            // one. In play mode no director has a show of its own, so the one there is kept.
            if (!chosen && !InPlayMode && (director == null || AlpsSequencerDocument.For(director) == null))
            {
                director = Pick(true);
            }

            Bind(director, false);
            _view.ScrollTo(scrollBeat, scrollY);
            SelectAgain();
        }

        // --- Choosing the show ---

        /// <summary>Shows <paramref name="target"/>'s show, or the offer to make one.</summary>
        public void ShowDirector(PlayableDirector target)
        {
            // In play mode every director plays a copy without its show, so the window stays on
            // the show it has.
            if (InPlayMode && target != director)
            {
                return;
            }

            chosen = true;
            if (target == director && _document != null && _document.IsValid)
            {
                return;
            }

            Bind(target, !InPlayMode);
        }

        /// <summary>
        /// The director to show: the selected one with a show, the one the Timeline window
        /// inspects with a show, or the first with a show in the open scenes. Without any, a
        /// selected or inspected director to offer a show to, else null.
        /// </summary>
        private static PlayableDirector Pick(bool includeSelection)
        {
            var selected = includeSelection && Selection.activeGameObject != null ? Selection.activeGameObject.GetComponent<PlayableDirector>() : null;
            if (selected != null && AlpsShowTrack.FindClipAsset(selected) != null)
            {
                return selected;
            }

            var inspected = TimelineEditor.inspectedDirector;
            if (inspected != null && AlpsShowTrack.FindClipAsset(inspected) != null)
            {
                return inspected;
            }

            var shows = AlpsSequencerDocument.DirectorsWithShows();
            if (shows.Count > 0)
            {
                return shows[0];
            }

            return selected != null ? selected : inspected;
        }

        private void Bind(PlayableDirector target, bool reset)
        {
            var changed = target != director || reset;
            director = target;
            if (_document != null)
            {
                _document.Changed -= OnDocumentChanged;
            }

            _document = OpenDocument();
            if (_document != null)
            {
                _document.Changed += OnDocumentChanged;
                if (!_document.ReadOnly)
                {
                    _document.Sequence.Sanitize();
                    shownTrack = _document.track;
                    shownAsset = _document.asset;
                }
            }

            if (changed && reset)
            {
                state.Reset();
                localSeconds = 0.0;
                _localPlaying = false;
                if (_view != null)
                {
                    _view.Invalidate();
                    _view.ScrollTo(0f, 0f);
                }
            }

            if (_document != null)
            {
                state.Prune(_document.Sequence);
            }

            RefreshShows(true);
            ShowContent();
        }

        /// <summary>
        /// The show of the director: to edit in edit mode, and in play mode the show it was last
        /// edited with, only shown, since the director then plays a copy without it.
        /// </summary>
        private AlpsSequencerDocument OpenDocument()
        {
            if (director == null)
            {
                return null;
            }

            if (!InPlayMode)
            {
                return AlpsSequencerDocument.For(director);
            }

            var track = AlpsShowTrack.Find(director);
            if (track == null || track.ShowClipAsset == null)
            {
                track = shownTrack;
            }

            return AlpsSequencerDocument.ReadOnlyOf(director, track);
        }

        private void ShowContent()
        {
            if (_view == null)
            {
                return;
            }

            var editing = _document != null;
            foreach (var child in _view.Children())
            {
                if (child != _empty)
                {
                    child.style.display = editing ? DisplayStyle.Flex : DisplayStyle.None;
                }
            }

            _empty.style.display = editing ? DisplayStyle.None : DisplayStyle.Flex;
            if (editing)
            {
                _view.Invalidate();
                _view.Refresh();
                return;
            }

            _empty.Clear();
            var text = new Label(InPlayMode
                ? AlpsStrings.Tr("seq.empty.playMode")
                : director != null
                    ? AlpsStrings.Tr("seq.empty.noShow", director.name)
                    : AlpsStrings.Tr("seq.empty.noDirector"));
            text.name = "alps-seq-empty-text";
            text.AddToClassList("alps-seq__empty-text");
            _empty.Add(text);

            // A show made in play mode would go on the copy play mode deletes.
            if (director != null && !InPlayMode)
            {
                var create = new Button(CreateShow)
                {
                    name = "alps-seq-create",
                    text = AlpsStrings.Tr("seq.empty.create"),
                    tooltip = AlpsStrings.Tr("seq.empty.create.tip"),
                };
                create.AddToClassList("alps-seq__button");
                _empty.Add(create);
            }
        }

        private void CreateShow()
        {
            if (director == null || InPlayMode)
            {
                return;
            }

            AlpsSequencerDocument.CreateShow(director);
            Bind(director, true);
        }

        private void RefreshShows(bool force)
        {
            if (_view == null)
            {
                return;
            }

            var shows = AlpsSequencerDocument.DirectorsWithShows();
            var hash = 17;
            foreach (var show in shows)
            {
                hash = hash * 31 + show.GetInstanceID();
            }

            hash = hash * 31 + (director != null ? director.GetInstanceID() : 0);
            if (!force && hash == _showsHash)
            {
                return;
            }

            _showsHash = hash;
            _view.SetShows(shows, director);
        }

        // --- Events ---

        private void OnSelectionChanged()
        {
            // An undo or a redo is followed once it is done, knowing which of the two it was.
            if (!Undo.isProcessing && !_inUndo)
            {
                FollowEditorSelection(false, false);
            }

            var selected = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponent<PlayableDirector>() : null;
            if (selected == null || selected == director || InPlayMode)
            {
                return;
            }

            // A director with a show takes the window; one without takes it only while nothing is shown.
            if (AlpsShowTrack.FindClipAsset(selected) != null || _document == null)
            {
                ShowDirector(selected);
            }
        }

        private void AfterUndoRedo()
        {
            // A drag the undo came in the middle of holds the notes as they were; it ends here,
            // and what the undo left stays.
            _view?.AbortEdits();
            if (_document == null || !_document.IsValid || _document.ReadOnly != InPlayMode)
            {
                Revalidate();
                return;
            }

            if (!_document.ReadOnly)
            {
                _document.Sequence.Sanitize();
            }

            state.Prune(_document.Sequence);
            _document.AfterUndo();
            _view?.Invalidate();
            _view?.Refresh();
        }

        private void OnDocumentChanged()
        {
            NoteStep();
            Repaint();
        }

        private void OnHierarchyChanged()
        {
            Revalidate();
            RefreshShows(false);
        }

        private void OnSceneOpened(UnityEngine.SceneManagement.Scene scene, OpenSceneMode mode)
        {
            Revalidate();
            RefreshShows(true);
        }

        private void OnSceneClosed(UnityEngine.SceneManagement.Scene scene)
        {
            Revalidate();
            RefreshShows(true);
        }

        private void OnNewScene(UnityEngine.SceneManagement.Scene scene, NewSceneSetup setup, NewSceneMode mode)
        {
            Revalidate();
            RefreshShows(true);
        }

        /// <summary>
        /// Keeps the window on something that exists: the same director when it is still there
        /// (with the offer of a show when its show went), else another show.
        /// </summary>
        private void Revalidate()
        {
            if (_document != null && _document.IsValid && _document.ReadOnly == InPlayMode)
            {
                return;
            }

            // Into play mode or out of it the show stays the same, and so does what the window
            // knows about it: the selection, the row, the playhead and the scroll.
            if (InPlayMode || (_document != null && _document.ReadOnly))
            {
                // Nothing to show in play mode stays as it is, however often the scene changes.
                if (_document == null && InPlayMode && OpenDocument() == null)
                {
                    return;
                }

                RebindAcrossPlayMode();
                return;
            }

            if (director != null)
            {
                if (_document == null && AlpsSequencerDocument.For(director) == null)
                {
                    return;
                }

                Bind(director, true);
                return;
            }

            var next = Pick(false);
            if (next == null && _document == null)
            {
                return;
            }

            Bind(next, true);
        }

        private void OnPlayModeChanged(PlayModeStateChange change)
        {
            RebindAcrossPlayMode();
        }

        /// <summary>
        /// Shows the same show again after play mode began or ended, keeping the selection, the
        /// row, the playhead and the scroll: in play mode only to look at, after it to edit.
        /// </summary>
        private void RebindAcrossPlayMode()
        {
            if (director == null && shownAsset != null && !InPlayMode)
            {
                director = AlpsShowClipEditor.DirectorOf(shownAsset);
            }

            var scroll = _view != null ? new Vector2(_view.ScrollBeat, _view.ScrollY) : new Vector2(scrollBeat, scrollY);
            Bind(director, false);
            _view?.ScrollTo(scroll.x, scroll.y);
        }

        private void Tick()
        {
            _updates++;
            _transport.Update();
            if (_document != null && (!_document.IsValid || _document.ReadOnly != InPlayMode))
            {
                Revalidate();
            }

            _document?.FlushPreview();

            // The Timeline window turning to another director with a show takes this window with it.
            var inspected = TimelineEditor.inspectedDirector;
            if (inspected != _lastInspected)
            {
                _lastInspected = inspected;
                if (inspected != null && inspected != director && !InPlayMode && AlpsShowTrack.FindClipAsset(inspected) != null && !_transport.IsAttaching)
                {
                    ShowDirector(inspected);
                }
            }

            if (_view == null || _document == null)
            {
                return;
            }

            if (_localPlaying)
            {
                if (AlpsSequencerTransport.IsAttached(director))
                {
                    _localPlaying = false;
                }
                else
                {
                    var now = EditorApplication.timeSinceStartup;
                    localSeconds += now - _localClock;
                    _localClock = now;
                    _view.UpdatePlayhead();
                }
            }

            var time = AlpsSequencerTransport.IsAttached(director) || (_document.ReadOnly && EditorApplication.isPlaying && director != null) ? director.time : double.NaN;
            if (!time.Equals(_lastDirectorTime))
            {
                _lastDirectorTime = time;
                _view.UpdatePlayhead();
            }

            var playing = IsPlaying;
            Listen(playing);
            var blocked = PreviewBlocked;
            if (playing != _lastPlaying || blocked != _lastBlocked)
            {
                _lastPlaying = playing;
                _lastBlocked = blocked;
                _view.SyncToolbar();
            }
        }

        /// <summary>
        /// The sound of playback: the reference audio follows the window's own clock while it
        /// plays on it (a director the Timeline window plays is followed by the audio player
        /// itself), and the metronome clicks on every beat the playhead crosses.
        /// </summary>
        private void Listen(bool playing)
        {
            var sequence = _document.Sequence;
            if (_localPlaying)
            {
                AlpsReferenceAudio.SetLocal(sequence, localSeconds, true);
            }

            if (!playing || !AlpsSequencerPrefs.Metronome)
            {
                _lastClickBeat = double.NaN;
                return;
            }

            var beat = AlpsTempoMap.BeatAt(sequence, PlayheadSeconds);
            if (AlpsMetronome.Crossed(_lastClickBeat, beat, out var crossed))
            {
                AlpsReferenceAudio.Click(AlpsMetronome.IsBar(crossed));
            }

            _lastClickBeat = beat;
        }

        // --- Shortcuts, active while the window has focus ---

        private static void WithView(ShortcutArguments args, System.Action<AlpsSequencerWindow, AlpsSequencerView> action)
        {
            if (args.context is AlpsSequencerWindow window && window.View != null && !window.View.TypingInText())
            {
                action(window, window.View);
            }
        }

        [Shortcut("ALPS/Timeline/Play or Stop", typeof(AlpsSequencerWindow), KeyCode.Space)]
        private static void PlayShortcut(ShortcutArguments args)
        {
            WithView(args, (window, view) => window.TogglePlay());
        }

        [Shortcut("ALPS/Timeline/Go to Start", typeof(AlpsSequencerWindow), KeyCode.Comma, ShortcutModifiers.Shift)]
        private static void GoToStartShortcut(ShortcutArguments args)
        {
            WithView(args, (window, view) => view.GoToStart());
        }

        [Shortcut("ALPS/Timeline/Previous Frame", typeof(AlpsSequencerWindow), KeyCode.Comma)]
        private static void PreviousFrameShortcut(ShortcutArguments args)
        {
            WithView(args, (window, view) => view.StepFrame(-1));
        }

        [Shortcut("ALPS/Timeline/Next Frame", typeof(AlpsSequencerWindow), KeyCode.Period)]
        private static void NextFrameShortcut(ShortcutArguments args)
        {
            WithView(args, (window, view) => view.StepFrame(1));
        }

        [Shortcut("ALPS/Timeline/Go to End", typeof(AlpsSequencerWindow), KeyCode.Period, ShortcutModifiers.Shift)]
        private static void GoToEndShortcut(ShortcutArguments args)
        {
            WithView(args, (window, view) => view.GoToEnd());
        }

        [Shortcut("ALPS/Timeline/Select Tool", typeof(AlpsSequencerWindow), KeyCode.V)]
        private static void SelectToolShortcut(ShortcutArguments args)
        {
            WithView(args, (window, view) => view.SetTool(AlpsSequencerTool.Select));
        }

        [Shortcut("ALPS/Timeline/Note Tool", typeof(AlpsSequencerWindow), KeyCode.B)]
        private static void NoteToolShortcut(ShortcutArguments args)
        {
            WithView(args, (window, view) => view.SetTool(AlpsSequencerTool.Note));
        }

        [Shortcut("ALPS/Timeline/Tap", typeof(AlpsSequencerWindow), KeyCode.T)]
        private static void TapShortcut(ShortcutArguments args)
        {
            WithView(args, (window, view) => view.Tap());
        }

        [Shortcut("ALPS/Timeline/Delete (Backspace)", typeof(AlpsSequencerWindow), KeyCode.Backspace)]
        private static void BackspaceShortcut(ShortcutArguments args)
        {
            WithView(args, (window, view) => view.DeleteSelection());
        }

        [Shortcut("ALPS/Timeline/Group", typeof(AlpsSequencerWindow), KeyCode.G, ShortcutModifiers.Action)]
        private static void GroupShortcut(ShortcutArguments args)
        {
            WithView(args, (window, view) => view.GroupSelection());
        }

        [Shortcut("ALPS/Timeline/Ungroup", typeof(AlpsSequencerWindow), KeyCode.G, ShortcutModifiers.Action | ShortcutModifiers.Shift)]
        private static void UngroupShortcut(ShortcutArguments args)
        {
            WithView(args, (window, view) => view.UngroupSelection());
        }
    }
}
