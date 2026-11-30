using System.Collections;
using System.Linq;
using System.Reflection;
using AdzukiSoft.ALPS.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// The timeline half of the ALPS Timeline window, driven with events sent to its panel: the
    /// transport and the tools in the toolbar, the zoom slider, panning with the middle button,
    /// the cursors over a note's handles, snapping to notes and the playhead, groups that keep
    /// to their notes, targets dropped from the Hierarchy, and notes drawn square and full height.
    /// </summary>
    public class AlpsSequencerTimelineTests
    {
        private const float Tolerance = 1e-4f;

        private AlpsLanguage _language;
        private AlpsSequencerSample _sample;
        private AlpsSequencerWindow _window;

        [SetUp]
        public void SetUp()
        {
            _language = AlpsStrings.Language;
            AlpsStrings.Language = AlpsLanguage.English;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [TearDown]
        public void TearDown()
        {
            if (_window != null)
            {
                _window.Close();
            }

            _sample?.Dispose();
            _sample = null;
            AlpsStrings.Language = _language;
            DragAndDrop.objectReferences = new Object[0];
            Undo.ClearAll();
        }

        private IEnumerator OpenOn(AlpsSequencerSample sample, float height = 700f)
        {
            _sample = sample;
            _window = AlpsSequencerWindow.Open(sample.director);
            _window.followTimeline = false;
            _window.position = new Rect(40, 40, 1400, height);
            _window.State.Tool = AlpsSequencerTool.Select;
            for (var i = 0; i < 6; i++)
            {
                yield return null;
            }

            _window.View.Refresh();
            yield return null;
        }

        /// <summary>A show with one track and a brightness lane, zoomed to 80 pixels a beat on a grid of a quarter beat.</summary>
        private static AlpsSequencerSample Bare()
        {
            var sample = new AlpsSequencerSample(false);
            sample.Sequence.AddTrack(AlpsEffectKind.Brightness);
            sample.Sequence.bpm = 120f;
            sample.Sequence.pixelsPerBeat = 80f;
            sample.Sequence.gridBeats = 0.25f;
            return sample;
        }

        private AlpsSequence Sequence => _window.Document.Sequence;

        private VisualElement Lanes => _window.rootVisualElement.Q("alps-seq-lanes");

        private VisualElement LaneHeader(AlpsEffectKind kind)
        {
            var track = Sequence.tracks[0];
            return _window.rootVisualElement.Q("alps-seq-lane-" + track.id + "-" + kind);
        }

        /// <summary>A point in the panel on the first track's lane of <paramref name="kind"/>, at <paramref name="beat"/>, <paramref name="dy"/> pixels below the lane's middle.</summary>
        private Vector2 LanePoint(AlpsEffectKind kind, double beat, float dy = 0f)
        {
            var header = LaneHeader(kind);
            Assert.IsNotNull(header, "The lane has a header row.");
            return new Vector2(Lanes.worldBound.x + _window.View.BeatToX(beat), header.worldBound.center.y + dy);
        }

        private void Send(EventType type, Vector2 position, int button = 0, EventModifiers modifiers = EventModifiers.None)
        {
            var system = new Event { type = type, mousePosition = position, button = button, clickCount = 1, modifiers = modifiers };
            EventBase evt;
            switch (type)
            {
                case EventType.MouseDown:
                    evt = PointerDownEvent.GetPooled(system);
                    break;
                case EventType.MouseUp:
                    evt = PointerUpEvent.GetPooled(system);
                    break;
                default:
                    evt = PointerMoveEvent.GetPooled(system);
                    break;
            }

            using (evt)
            {
                _window.rootVisualElement.panel.visualTree.SendEvent(evt);
            }
        }

        private static void Press(Button button)
        {
            var invoke = typeof(Clickable).GetMethod("Invoke", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(EventBase) }, null);
            Assert.IsNotNull(invoke, "Clickable.Invoke is there to press a button with.");
            invoke.Invoke(button.clickable, new object[] { null });
        }

        private AlpsNote AddNote(float start, float length)
        {
            var note = Sequence.AddNote(Sequence.tracks[0], AlpsEffectKind.Brightness, start, length);
            _window.View.Refresh();
            return note;
        }

        // --- Toolbar ---

        [UnityTest]
        public IEnumerator Toolbar_StartsWithTheTransportAndGivesTheToolsIcons()
        {
            yield return OpenOn(Bare());
            var toolbar = _window.rootVisualElement.Q("alps-seq-toolbar");
            Assert.AreEqual("alps-seq-transport", toolbar[0].name, "The transport stands where the title was.");
            string[] names = { "alps-seq-to-start", "alps-seq-previous-frame", "alps-seq-play", "alps-seq-next-frame", "alps-seq-to-end" };
            string[] keys = { "(Shift+,)", "(,)", "(Space)", "(.)", "(Shift+.)" };
            for (var i = 0; i < names.Length; i++)
            {
                var button = toolbar[0].Q<Button>(names[i]);
                Assert.IsNotNull(button, names[i]);
                Assert.IsTrue(string.IsNullOrEmpty(button.text), "Icons only: " + names[i]);
                Assert.IsNotNull(button.Q<AlpsVectorIcon>(), "An icon: " + names[i]);
                StringAssert.Contains(keys[i], button.tooltip, "The tooltip names the key.");
            }

            Assert.AreEqual(1, _window.rootVisualElement.Query<Button>("alps-seq-play").ToList().Count, "One play button.");
            var tools = _window.rootVisualElement.Q("alps-seq-tools").Query<Label>(className: "alps-seg__item").ToList();
            Assert.AreEqual(2, tools.Count);
            Assert.IsTrue(tools.All(item => item.Q<AlpsVectorIcon>() != null), "Both tools have an icon.");
            StringAssert.Contains("(V)", tools[0].tooltip);
            StringAssert.Contains("(B)", tools[1].tooltip);
            Assert.IsTrue(tools.All(item => item.Q<Label>(className: "alps-seq__tool-name") is Label name && !string.IsNullOrEmpty(name.text)), "And keep their names.");
            Assert.IsTrue(tools.All(item => item.layout.height >= 14f), "Laid out as tall as their names.");
        }

        [UnityTest]
        public IEnumerator Transport_StepsFramesOfTheTimelineAndGoesToTheEnds()
        {
            yield return OpenOn(Bare());
            _sample.timeline.editorSettings.frameRate = 30.0;
            _sample.track.ShowClip.start = 0.51;
            AddNote(0f, 8f);
            AlpsShowTrack.FitDuration(_sample.track.ShowClip);
            var toolbar = _window.rootVisualElement.Q("alps-seq-transport");
            var next = toolbar.Q<Button>("alps-seq-next-frame");
            var previous = toolbar.Q<Button>("alps-seq-previous-frame");

            // Frames are counted on the director's time: the clip starts at 0.51 s, between
            // frames 15 and 16.
            Press(next);
            Assert.AreEqual(16.0 / 30.0 - 0.51, _window.PlayheadSeconds, 1e-6, "To the next frame of the Timeline.");
            Press(next);
            Assert.AreEqual(17.0 / 30.0 - 0.51, _window.PlayheadSeconds, 1e-6);
            Press(previous);
            Assert.AreEqual(16.0 / 30.0 - 0.51, _window.PlayheadSeconds, 1e-6, "A frame back from one.");
            _window.Seek(0.2);
            Press(previous);
            Assert.AreEqual(21.0 / 30.0 - 0.51, _window.PlayheadSeconds, 1e-6, "A frame back from between two is the one before.");

            Press(toolbar.Q<Button>("alps-seq-to-end"));
            Assert.AreEqual(_sample.track.ShowClip.duration, _window.PlayheadSeconds, 1e-6, "The end of the show is the clip's end.");
            Press(toolbar.Q<Button>("alps-seq-to-start"));
            Assert.AreEqual(0.0, _window.PlayheadSeconds, 1e-9, "The start is sequence time 0.");
            Press(previous);
            Assert.AreEqual(0.0, _window.PlayheadSeconds, 1e-9, "Nothing before the start.");

            _window.View.StepFrame(1);
            Assert.AreEqual(16.0 / 30.0 - 0.51, _window.PlayheadSeconds, 1e-6, "The keys step the same.");
            _window.View.GoToEnd();
            Assert.AreEqual(_sample.track.ShowClip.duration, _window.PlayheadSeconds, 1e-6);
            _window.View.GoToStart();
            Assert.AreEqual(0.0, _window.PlayheadSeconds, 1e-9);
        }

        [UnityTest]
        public IEnumerator Zoom_TheSliderKeepsThePlayheadInPlaceAndFollowsTheWheel()
        {
            yield return OpenOn(Bare());
            Undo.ClearAll();
            var slider = _window.rootVisualElement.Q<Slider>("alps-seq-zoom");
            Assert.IsNotNull(slider, "The zoom is a slider.");
            Assert.AreEqual(Mathf.Log(80f, 2f), slider.value, 1e-3f, "It shows the zoom the sequence keeps.");

            _window.Seek(AlpsTempoMap.SecondsAt(Sequence, 3.0));
            var x = _window.View.BeatToX(3.0);
            slider.value = Mathf.Log(120f, 2f);
            Assert.AreEqual(120f, _window.View.PixelsPerBeat, 0.01f);
            Assert.AreEqual(120f, Sequence.pixelsPerBeat, 0.01f, "Saved in the sequence.");
            Assert.AreEqual(x, _window.View.BeatToX(3.0), 0.5f, "The playhead stays where it is on screen.");

            // With the playhead out of view the middle of the lanes stays.
            _window.Seek(AlpsTempoMap.SecondsAt(Sequence, 400.0));
            _window.View.ScrollTo(20f, 0f);
            var middle = _window.View.ViewWidth / 2f;
            var beat = _window.View.XToBeat(middle);
            slider.value = Mathf.Log(40f, 2f);
            Assert.AreEqual(beat, _window.View.XToBeat(middle), 1e-2, "The middle stays where it is.");

            // Ctrl and the wheel zoom around the pointer, and the slider follows.
            var at = new Vector2(Lanes.worldBound.x + 200f, Lanes.worldBound.y + 20f);
            var under = _window.View.XToBeat(200f);
            using (var wheel = WheelEvent.GetPooled(new Event { type = EventType.ScrollWheel, mousePosition = at, delta = new Vector2(0f, -3f), modifiers = EventModifiers.Control }))
            {
                _window.rootVisualElement.panel.visualTree.SendEvent(wheel);
            }

            Assert.Greater(_window.View.PixelsPerBeat, 40f, "The wheel zooms in.");
            Assert.AreEqual(under, _window.View.XToBeat(200f), 1e-2, "Around the pointer.");
            Assert.AreEqual(Mathf.Log(_window.View.PixelsPerBeat, 2f), slider.value, 1e-3f, "The slider follows the wheel.");

            var zoom = _window.View.PixelsPerBeat;
            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(zoom, _window.Document.Sequence.pixelsPerBeat, 0.01f, "The zoom is no undo step.");
        }

        // --- Scroll bars and the toolbar's line ---

        [UnityTest]
        public IEnumerator Scrollers_HaveALengthTheirThumbsMoveAlong()
        {
            yield return OpenOn(new AlpsSequencerSample(), 360f);
            var vertical = _window.rootVisualElement.Q<Scroller>("alps-seq-vscroll");
            var track = vertical.Q("unity-drag-container");
            var thumb = vertical.Q("unity-dragger");
            var low = vertical.Q(className: Scroller.lowButtonUssClassName).worldBound;
            var high = vertical.Q(className: Scroller.highButtonUssClassName).worldBound;
            Assert.Greater(vertical.highValue, 1f, "The tracks are taller than the window.");
            Assert.AreEqual(low.yMax, track.worldBound.yMin, 1f, "The thumb's way starts below the upper button.");
            Assert.AreEqual(high.yMin, track.worldBound.yMax, 1f, "And ends above the lower one.");
            Assert.AreEqual(track.worldBound.yMin, thumb.worldBound.yMin, 1f, "At the top the thumb is at the top.");

            vertical.value = vertical.highValue;
            yield return null;
            yield return null;
            Assert.AreEqual(vertical.highValue, _window.View.ScrollY, 0.5f, "The scroller scrolls the tracks.");
            Assert.AreEqual(track.worldBound.yMax, thumb.worldBound.yMax, 1f, "At the end the thumb is at the bottom.");

            var horizontal = _window.rootVisualElement.Q<Scroller>("alps-seq-hscroll");
            var across = horizontal.Q("unity-drag-container").worldBound;
            Assert.AreEqual(horizontal.Q(className: Scroller.lowButtonUssClassName).worldBound.xMax, across.xMin, 1f);
            Assert.AreEqual(horizontal.Q(className: Scroller.highButtonUssClassName).worldBound.xMin, across.xMax, 1f);
        }

        [UnityTest]
        public IEnumerator Toolbar_ItsControlsShareATopAndABottom()
        {
            yield return OpenOn(Bare());
            var root = _window.rootVisualElement;
            var play = root.Q("alps-seq-play").worldBound;
            foreach (var name in new[] { "alps-seq-to-start", "alps-seq-tools", "alps-seq-bpm", "alps-seq-first-beat", "alps-seq-grid", "alps-seq-tap", "alps-seq-metronome" })
            {
                var box = root.Q(name).worldBound;
                Assert.AreEqual(play.yMin, box.yMin, 0.01f, name + " starts where the others do.");
                Assert.AreEqual(play.yMax, box.yMax, 0.01f, name + " ends where the others do.");
            }

            var icon = root.Q("alps-seq-play-icon").worldBound;
            Assert.AreEqual(play.center.x, icon.center.x, 0.01f, "The icon is in the middle of its button.");
            Assert.AreEqual(play.center.y, icon.center.y, 0.01f);
            Assert.IsTrue(root.Q<AlpsVectorIcon>("alps-seq-play-icon").Filled, "The transport's icons are filled shapes.");
            Assert.AreEqual(play.center.y, root.Q("alps-seq-zoom").worldBound.center.y, 0.51f, "The zoom slider is on the same line.");
        }

        // --- Panning ---

        [UnityTest]
        public IEnumerator MiddleDrag_PansTheLanesAndTheRulerWithoutEditing()
        {
            yield return OpenOn(new AlpsSequencerSample(), 360f);
            Undo.ClearAll();
            _window.View.ScrollTo(8f, 0f);
            var before = new AlpsSequence(Sequence);
            var selection = _window.State.Selection.ToList();
            var ppb = _window.View.PixelsPerBeat;
            var lanes = Lanes.worldBound;
            var from = new Vector2(lanes.x + 300f, lanes.y + 60f);

            Send(EventType.MouseDown, from, 2);
            Assert.IsTrue(_window.View.Panning);
            Send(EventType.MouseDrag, from + new Vector2(-40f, -30f), 2);
            Send(EventType.MouseDrag, from + new Vector2(-80f, -50f), 2);
            Send(EventType.MouseUp, from + new Vector2(-80f, -50f), 2);
            Assert.IsFalse(_window.View.Panning);
            Assert.AreEqual(8f + 80f / ppb, _window.View.ScrollBeat, 1e-3f, "Dragged left, the lanes go on to later beats.");
            Assert.AreEqual(50f, _window.View.ScrollY, 0.5f, "Dragged up, they scroll down.");
            Assert.IsTrue(before.SameAs(Sequence), "Nothing is edited.");
            CollectionAssert.AreEquivalent(selection, _window.State.Selection, "Nor selected.");

            // From the ruler, back the other way.
            var ruler = _window.View.Ruler.worldBound;
            var on = new Vector2(ruler.x + 300f, ruler.center.y);
            Send(EventType.MouseDown, on, 2);
            Send(EventType.MouseDrag, on + new Vector2(80f, 50f), 2);
            Send(EventType.MouseUp, on + new Vector2(80f, 50f), 2);
            Assert.AreEqual(8f, _window.View.ScrollBeat, 1e-3f);
            Assert.AreEqual(0f, _window.View.ScrollY, 0.5f);
            Assert.AreEqual(0.0, _window.PlayheadSeconds, 1e-9, "A pan on the ruler does not seek.");
            Assert.IsTrue(before.SameAs(Sequence));
        }

        [UnityTest]
        public IEnumerator MiddleDrag_WaitsForAnEditUnderWay()
        {
            yield return OpenOn(Bare());
            var note = AddNote(1f, 1f);
            yield return null;
            var scroll = _window.View.ScrollBeat;
            Send(EventType.MouseDown, LanePoint(AlpsEffectKind.Brightness, 1.5));
            Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, 2.5));
            Send(EventType.MouseDown, LanePoint(AlpsEffectKind.Brightness, 2.5), 2);
            Assert.IsFalse(_window.View.Panning, "No pan while a note is dragged.");
            Send(EventType.MouseUp, LanePoint(AlpsEffectKind.Brightness, 2.5));
            Assert.AreEqual(2f, Sequence.FindNote(note.id).start, Tolerance, "The drag goes on as it was.");
            Assert.AreEqual(scroll, _window.View.ScrollBeat, 1e-6f);
        }

        // --- Cursors ---

        [UnityTest]
        public IEnumerator Cursor_ShowsRepeatOverTheRepeatHandleAndResizeOverEdges()
        {
            yield return OpenOn(Bare());
            var note = AddNote(1f, 2f);
            _window.State.Select(new[] { note.id });
            _window.View.Refresh();
            yield return null;

            // The repeat handle sits at the top of the note's end, just inside it.
            var top = LaneHeader(AlpsEffectKind.Brightness).worldBound.y;
            var end = Lanes.worldBound.x + _window.View.BeatToX(3.0) - 1f;
            Send(EventType.MouseMove, new Vector2(end - 3f, top + 6f));
            Assert.AreEqual(AlpsSequencerView.RepeatCursorKey, _window.View.LaneCursor, "The repeat cursor over the repeat handle.");
            Assert.AreSame(AlpsSequencerIcons.RepeatTexture, Lanes.style.cursor.value.texture);

            Send(EventType.MouseMove, new Vector2(end - 2f, top + 26f));
            Assert.AreEqual((int)MouseCursor.ResizeHorizontal, _window.View.LaneCursor, "A resize arrow over the end below it.");
            Send(EventType.MouseMove, LanePoint(AlpsEffectKind.Brightness, 2.0, 6f));
            Assert.AreEqual((int)MouseCursor.Pan, _window.View.LaneCursor, "A hand over the body.");

            var fade = new AlpsSequencerView.Hit { type = AlpsSequencerView.HitType.Note, role = "handle", stack = new System.Collections.Generic.List<AlpsHandleRole> { AlpsHandleRole.FadeIn } };
            Assert.AreEqual((int)MouseCursor.ResizeHorizontal, AlpsSequencerView.CursorOf(fade, AlpsSequencerTool.Select), "A fade handle drags sideways.");
            var loop = new AlpsSequencerView.Hit { type = AlpsSequencerView.HitType.Group, role = "gloop" };
            Assert.AreEqual(AlpsSequencerView.RepeatCursorKey, AlpsSequencerView.CursorOf(loop, AlpsSequencerTool.Select), "And a group's repeat handle repeats.");
        }

        [Test]
        public void RepeatCursor_IsDrawnLightOnDarkAroundItsHotspot()
        {
            var texture = AlpsSequencerIcons.RepeatTexture;
            Assert.AreEqual(AlpsSequencerIcons.CursorSize, texture.width);
            Assert.AreEqual(AlpsSequencerIcons.CursorSize, texture.height);
            var pixels = texture.GetPixels32();
            Assert.IsTrue(pixels.Any(p => p.a == 255 && p.r > 240), "A white stroke.");
            Assert.IsTrue(pixels.Any(p => p.a == 255 && p.r < 20), "With a dark outline.");
            Assert.AreEqual(0, texture.GetPixel(AlpsSequencerIcons.CursorSize / 2, AlpsSequencerIcons.CursorSize / 2).a, 1e-3f, "Open in the middle, where the hotspot is.");
            Assert.AreEqual(new Vector2(16f, 16f), AlpsSequencerIcons.RepeatCursor.hotspot);
        }

        // --- Snapping ---

        [UnityTest]
        public IEnumerator Drag_SnapsToTheEdgesOfOtherNotesAndThePlayhead()
        {
            yield return OpenOn(Bare());
            AddNote(0f, 1.03f);
            var moved = AddNote(3.03f, 1f);
            AddNote(5.47f, 0.53f);
            yield return null;

            // Its start 1.08 lies 4 pixels from the first note's end and 6.4 from the grid line.
            var grab = LanePoint(AlpsEffectKind.Brightness, 3.5);
            Send(EventType.MouseDown, grab);
            Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, 3.5 - 1.95));
            Assert.AreEqual(1.03f, moved.start, Tolerance, "The start lands on the other note's end.");
            Assert.AreEqual(1.03, _window.View.SnapGuideBeat.Value, 1e-4, "The guide stands where it snapped.");

            // Its end 5.43 lies 3.2 pixels from the third note's start, its start 5.6 from the grid.
            Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, 3.5 + 1.4));
            Assert.AreEqual(4.47f, moved.start, Tolerance, "Either end snaps.");
            Assert.AreEqual(5.47, _window.View.SnapGuideBeat.Value, 1e-4);

            // Far from any note the grid takes it, and no guide shows.
            Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, 3.5 - 0.6));
            Assert.AreEqual(2.5f, moved.start, Tolerance);
            Assert.IsNull(_window.View.SnapGuideBeat);

            // Alt turns snapping off, to notes as to the grid.
            Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, 3.5 - 1.95), 0, EventModifiers.Alt);
            Assert.AreEqual(1.08f, moved.start, Tolerance);
            Assert.IsNull(_window.View.SnapGuideBeat);
            Send(EventType.MouseUp, LanePoint(AlpsEffectKind.Brightness, 3.5 - 1.95), 0, EventModifiers.Alt);
            Assert.IsNull(_window.View.SnapGuideBeat, "The guide goes with the drag.");

            // An edge snaps to the playhead.
            _window.Seek(AlpsTempoMap.SecondsAt(Sequence, 2.6));
            moved.start = 3.03f;
            _window.View.Refresh();
            yield return null;
            Send(EventType.MouseDown, LanePoint(AlpsEffectKind.Brightness, 3.03 + 0.03));
            Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, 2.63));
            Assert.AreEqual(2.6f, moved.start, Tolerance, "The left edge lands on the playhead.");
            Assert.AreEqual(4.03f, moved.End, Tolerance, "Its end stays.");
            Send(EventType.MouseUp, LanePoint(AlpsEffectKind.Brightness, 2.63));
        }

        [UnityTest]
        public IEnumerator Drag_DoesNotSnapToTheNotesItMoves()
        {
            yield return OpenOn(Bare());
            var note = AddNote(3.03f, 1f);
            yield return null;

            // Moved 0.02 beats, its start would lie 1.6 pixels from where it was and 4 from the grid line.
            Send(EventType.MouseDown, LanePoint(AlpsEffectKind.Brightness, 3.5));
            Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, 3.52));
            Assert.AreEqual(3f, note.start, Tolerance);
            Send(EventType.MouseUp, LanePoint(AlpsEffectKind.Brightness, 3.52));
        }

        // --- Groups ---

        [UnityTest]
        public IEnumerator Group_StartsOnItsNotesAndShrinksWithThem()
        {
            yield return OpenOn(Bare());
            var a = AddNote(1.25f, 1f);
            var b = AddNote(2.5f, 1f);
            _window.State.Select(new[] { a.id, b.id });
            _window.View.GroupSelection();
            yield return null;
            var group = Sequence.groups.Single();
            Assert.AreEqual(1.25f, group.start, Tolerance, "No blank before the first note.");
            Assert.AreEqual(2.25f, group.span, Tolerance, "None after the last.");

            // The last note's end dragged in: the group's end goes with it as it is dragged.
            var last = Sequence.FindNote(b.id);
            Send(EventType.MouseDown, LanePoint(AlpsEffectKind.Brightness, 3.5, 10f) + new Vector2(-2f, 0f));
            Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, 3.0, 10f));
            Assert.AreEqual(3f, last.End, Tolerance);
            Assert.AreEqual(1.75f, Sequence.groups.Single().span, Tolerance, "While it is dragged.");
            Send(EventType.MouseUp, LanePoint(AlpsEffectKind.Brightness, 3.0, 10f));
            Assert.AreEqual(1.75f, Sequence.groups.Single().span, Tolerance, "And after.");
            Assert.AreEqual(1.75f, Sequence.groups.Single().length, Tolerance, "It still plays once.");

            // Shortened from the inspector's side, through an edit, it follows as well.
            _window.View.Edit("Shorten", s =>
            {
                s.FindNote(b.id).length = 0.25f;
                return true;
            });
            Assert.AreEqual(1.5f, Sequence.groups.Single().span, Tolerance);

            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(1.75f, _window.Document.Sequence.groups.Single().span, Tolerance, "The note and its group are one step.");
        }

        // --- Dropping targets ---

        private void Drag(Vector2 at, bool perform, params Object[] dragged)
        {
            DragAndDrop.PrepareStartDrag();
            DragAndDrop.objectReferences = dragged;
            DragAndDrop.visualMode = DragAndDropVisualMode.None;
            using (var update = DragUpdatedEvent.GetPooled(new Event { type = EventType.DragUpdated, mousePosition = at }))
            {
                _window.rootVisualElement.panel.visualTree.SendEvent(update);
            }

            if (perform)
            {
                using (var drop = DragPerformEvent.GetPooled(new Event { type = EventType.DragPerform, mousePosition = at }))
                {
                    _window.rootVisualElement.panel.visualTree.SendEvent(drop);
                }
            }
        }

        private AlpsContainer Container(string name)
        {
            var container = new GameObject(name).AddComponent<AlpsContainer>();
            _sample.made.Add(container.gameObject);
            return container;
        }

        [UnityTest]
        public IEnumerator Drop_OnATracksRowsSetsItsTarget()
        {
            yield return OpenOn(Bare());
            var first = Container("First");
            var second = Container("Second");
            var track = Sequence.tracks[0].id;

            // On the lane's header row.
            var header = LaneHeader(AlpsEffectKind.Brightness).worldBound;
            Drag(new Vector2(header.x + 60f, header.center.y), false, first.gameObject);
            Assert.AreEqual(DragAndDropVisualMode.Link, DragAndDrop.visualMode, "The window takes the drag.");
            Assert.IsTrue(_window.rootVisualElement.Q("alps-seq-track-" + track).ClassListContains("alps-seq__hrow--drop"), "The track it lands on shows.");
            Drag(new Vector2(header.x + 60f, header.center.y), true, first.gameObject);
            yield return null;
            Assert.AreEqual(1, Sequence.tracks.Count, "No track is added.");
            Assert.AreSame(first, _window.Document.TargetOf(Sequence.tracks[0]), "The track drives what was dropped.");

            // On the lane itself, and on the grip of the track's row.
            Drag(LanePoint(AlpsEffectKind.Brightness, 2.0), true, second.gameObject);
            yield return null;
            Assert.AreSame(second, _window.Document.TargetOf(Sequence.tracks[0]));
            var row = _window.rootVisualElement.Q("alps-seq-track-" + track).worldBound;
            Drag(new Vector2(row.x + 4f, row.center.y), true, first);
            yield return null;
            Assert.AreSame(first, _window.Document.TargetOf(Sequence.tracks[0]), "A target component dropped counts as its object.");
            Assert.IsFalse(_window.rootVisualElement.Q("alps-seq-track-" + track).ClassListContains("alps-seq__hrow--drop"));

            Undo.PerformUndo();
            yield return null;
            Assert.AreSame(second, _window.Document.TargetOf(_window.Document.Sequence.tracks[0]), "Each drop is an undo step.");
        }

        [UnityTest]
        public IEnumerator Drop_BelowTheTracksAddsATrackForEachTarget()
        {
            yield return OpenOn(Bare());
            Undo.ClearAll();
            var first = Container("First");
            var second = Container("Second");
            var plain = new GameObject("Plain");
            _sample.made.Add(plain);

            // On the header column's last row, where the button to add a track is.
            var add = _window.rootVisualElement.Q<Button>("alps-seq-add-track").worldBound;
            var at = new Vector2(add.xMax + 4f, add.center.y);
            Drag(at, false, plain);
            Assert.AreEqual(DragAndDropVisualMode.Rejected, DragAndDrop.visualMode, "An object without a target is refused.");
            Drag(at, true, first.gameObject, plain, second.gameObject, first.gameObject);
            yield return null;
            Assert.AreEqual(3, Sequence.tracks.Count, "A track for each target, once each.");
            Assert.AreSame(first, _window.Document.TargetOf(Sequence.tracks[1]));
            Assert.AreSame(second, _window.Document.TargetOf(Sequence.tracks[2]));

            // Below the rows of the lanes too.
            var lanes = Lanes.worldBound;
            Drag(new Vector2(lanes.x + 200f, lanes.yMax - 4f), true, second.gameObject);
            yield return null;
            Assert.AreEqual(4, Sequence.tracks.Count);

            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(3, _window.Document.Sequence.tracks.Count);
            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(1, _window.Document.Sequence.tracks.Count, "The tracks of one drop are one step.");

            // Over the ruler nothing is dropped.
            var ruler = _window.View.Ruler.worldBound;
            Drag(ruler.center, false, first.gameObject);
            Assert.AreEqual(DragAndDropVisualMode.Rejected, DragAndDrop.visualMode);
        }

        [UnityTest]
        public IEnumerator Drop_OfSeveralTargets_IsOneStepWithTheSelectionItMakes()
        {
            yield return OpenOn(Bare());
            var before = new GameObject("Selected Before");
            _sample.made.Add(before);
            Selection.activeGameObject = before;
            yield return null;
            Undo.ClearAll();
            var first = Container("First");
            var second = Container("Second");

            // The drop adds a track for each target, sets their targets and selects the last
            // track, which makes the window's selection object the editor's selection.
            var add = _window.rootVisualElement.Q<Button>("alps-seq-add-track").worldBound;
            Drag(new Vector2(add.xMax + 4f, add.center.y), true, first.gameObject, second.gameObject);
            yield return null;
            yield return null;
            Assert.AreEqual(3, Sequence.tracks.Count);
            Assert.AreSame(_window.SelectionObject, Selection.activeObject, "The track added last is selected, in the Inspector too.");

            Undo.PerformUndo();
            yield return null;
            yield return null;
            Assert.AreEqual(1, _window.Document.Sequence.tracks.Count, "One undo takes the tracks back.");
            Assert.AreSame(before, Selection.activeGameObject, "And the selection the drop made.");

            Undo.PerformRedo();
            yield return null;
            yield return null;
            Assert.AreEqual(3, _window.Document.Sequence.tracks.Count, "One redo brings the drop back.");
            Assert.AreSame(first, _window.Document.TargetOf(_window.Document.Sequence.tracks[1]), "With its targets.");
            Assert.AreSame(second, _window.Document.TargetOf(_window.Document.Sequence.tracks[2]));
            Assert.AreSame(_window.SelectionObject, Selection.activeObject, "And its selection.");
        }

        // --- Drawing ---

        [Test]
        public void NoteBody_IsAsTallAsTheStripOfItsKind()
        {
            var box = new Rect(10f, 3f, 80f, 27f);
            var body = AlpsSequencerView.BodyOf(box);
            Assert.AreEqual(box.yMin, body.yMin, 1e-6f);
            Assert.AreEqual(box.yMax, body.yMax, 1e-6f);
            Assert.AreEqual(box.x + 3f, body.x, 1e-6f, "Right of the strip of its kind's colour.");
        }
    }
}
