using System.Collections;
using System.Linq;
using System.Reflection;
using AdzukiSoft.ALPS.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.TestTools;
using UnityEngine.Timeline;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// The ALPS Timeline window itself, opened on a show that lives in memory and driven with
    /// real pointer events: it opens on the show and lays out its tracks, a click with the note
    /// tool places a note on the grid, clicks select, and every edit is one undo step.
    /// </summary>
    public class AlpsSequencerWindowTests
    {
        private AlpsLanguage _language;
        private AlpsSequencerSample _sample;
        private AlpsSequencerWindow _window;

        [SetUp]
        public void SetUp()
        {
            _language = AlpsStrings.Language;
            AlpsStrings.Language = AlpsLanguage.English;

            // The window looks for shows in the open scenes, so a show another test left there
            // would be found too.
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
            Undo.ClearAll();
        }

        private IEnumerator OpenOn(AlpsSequencerSample sample)
        {
            _sample = sample;
            _window = AlpsSequencerWindow.Open(sample.director);
            _window.followTimeline = false;
            _window.position = new Rect(40, 40, 1400, 700);
            _window.State.Tool = AlpsSequencerTool.Note;
            for (var i = 0; i < 6; i++)
            {
                yield return null;
            }

            _window.View.Refresh();
            yield return null;
        }

        /// <summary>A show with one track and a brightness lane, no notes.</summary>
        private static AlpsSequencerSample Bare()
        {
            var sample = new AlpsSequencerSample(false);
            sample.Sequence.AddTrack(AlpsEffectKind.Brightness);
            sample.Sequence.bpm = 120f;

            // Zoomed in, so a quarter beat note is wide enough to take a click on its body.
            sample.Sequence.pixelsPerBeat = 80f;
            return sample;
        }

        private VisualElement Lanes => _window.rootVisualElement.Q("alps-seq-lanes");

        /// <summary>A point in the panel on the lane of <paramref name="kind"/> of the first track, at <paramref name="beat"/>.</summary>
        private Vector2 LanePoint(AlpsEffectKind kind, double beat)
        {
            var track = _window.Document.Sequence.tracks[0];
            var header = _window.rootVisualElement.Q("alps-seq-lane-" + track.id + "-" + kind);
            Assert.IsNotNull(header, "The lane has a header row.");
            var lanes = Lanes.worldBound;
            return new Vector2(lanes.x + _window.View.BeatToX(beat), header.worldBound.center.y);
        }

        private void Send(EventType type, Vector2 position, EventModifiers modifiers = EventModifiers.None)
        {
            var system = new Event { type = type, mousePosition = position, button = 0, clickCount = 1, modifiers = modifiers };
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

        private void Click(Vector2 position, EventModifiers modifiers = EventModifiers.None)
        {
            Send(EventType.MouseDown, position, modifiers);
            Send(EventType.MouseUp, position, modifiers);
        }

        private static void Press(Button button)
        {
            var invoke = typeof(Clickable).GetMethod("Invoke", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(EventBase) }, null);
            Assert.IsNotNull(invoke, "Clickable.Invoke is there to press a button with.");
            invoke.Invoke(button.clickable, new object[] { null });
        }

        // --- Opening ---

        [UnityTest]
        public IEnumerator Window_OpensOnTheShowAndLaysOutItsTracks()
        {
            yield return OpenOn(new AlpsSequencerSample());

            Assert.IsNotNull(_window.View, "The timeline is shown, not the empty state.");
            Assert.AreSame(_sample.director, _window.Director);
            Assert.AreSame(_sample.ClipAsset, _window.Document.asset);
            var sequence = _window.Document.Sequence;
            foreach (var track in sequence.tracks)
            {
                var header = _window.rootVisualElement.Q("alps-seq-track-" + track.id);
                Assert.IsNotNull(header, "Every track has a header row.");
                var field = header.Q<UnityEditor.UIElements.ObjectField>("alps-seq-target");
                Assert.AreSame(_window.Document.TargetOf(track), field.value, "The target field shows what the director resolves.");
                foreach (var kind in track.lanes)
                {
                    Assert.IsNotNull(_window.rootVisualElement.Q("alps-seq-lane-" + track.id + "-" + kind));
                }
            }

            Assert.Greater(Lanes.worldBound.width, 100f, "The lanes are laid out.");
            Assert.IsNull(_window.rootVisualElement.Q("alps-seq-inspector-content"), "The cards are in Unity's Inspector, not in the window.");
            Assert.AreEqual(_window.rootVisualElement.worldBound.xMax, _window.rootVisualElement.Q("alps-seq-vscroll").worldBound.xMax, 1f,
                "The timeline takes the whole width, its scroll bar at the window's right edge.");
            Assert.IsTrue(_window.rootVisualElement.Query<Label>().ToList().Any(l => l.text == AlpsStrings.Tr("seq.ruler")));
        }

        [UnityTest]
        public IEnumerator Window_OffersToCreateAShowOnADirectorWithoutOne()
        {
            var host = new GameObject("Bare Director");
            var director = host.AddComponent<PlayableDirector>();
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            director.playableAsset = timeline;
            try
            {
                _window = AlpsSequencerWindow.Open(director);
                _window.followTimeline = false;
                yield return null;
                yield return null;
                Assert.IsNull(_window.View, "No timeline without a show.");
                var create = _window.rootVisualElement.Q<Button>("alps-seq-create");
                Assert.IsNotNull(create, "A director without a show is offered one.");

                Press(create);
                yield return null;
                Assert.IsNotNull(AlpsShowTrack.Find(director), "The show track is made on the director's Timeline.");
                Assert.IsNotNull(_window.View, "The window shows the new show.");

                Undo.PerformUndo();
                yield return null;
                Assert.IsNull(AlpsShowTrack.Find(director), "Making the show is one undo step.");
                Assert.IsNull(_window.View, "The window goes back to the offer.");
            }
            finally
            {
                foreach (var track in timeline.GetRootTracks().ToList())
                {
                    timeline.DeleteTrack(track);
                }

                Object.DestroyImmediate(timeline);
                Object.DestroyImmediate(host);
            }
        }

        [UnityTest]
        public IEnumerator Window_LetsGoOfADirectorThatIsDeleted()
        {
            yield return OpenOn(new AlpsSequencerSample());
            Object.DestroyImmediate(_sample.director.gameObject);
            for (var i = 0; i < 3; i++)
            {
                yield return null;
            }

            Assert.IsNull(_window.View, "With the show gone, the window shows no timeline.");
            Assert.IsNull(_window.Document);
        }

        // --- Placing, selecting, undo ---

        [UnityTest]
        public IEnumerator Click_WithTheNoteToolPlacesANoteOnTheGrid()
        {
            yield return OpenOn(Bare());
            var sequence = _window.Document.Sequence;
            Click(LanePoint(AlpsEffectKind.Brightness, 2.1));
            yield return null;

            sequence = _window.Document.Sequence;
            Assert.AreEqual(1, sequence.notes.Count);
            var note = sequence.notes[0];
            Assert.AreEqual(2f, note.start, 1e-5f, "On the grid line at or before the pointer.");
            Assert.AreEqual(0.25f, note.length, 1e-5f, "A grid step, with nothing to take after.");
            Assert.AreEqual(AlpsEffectKind.Brightness, note.kind);
            CollectionAssert.AreEquivalent(new[] { note.id }, _window.State.Selection);
            Assert.Greater(_sample.track.ShowClip.duration, 0.0, "The Timeline clip is fitted.");

            // A drag with the note tool sets the new note's length.
            var from = LanePoint(AlpsEffectKind.Brightness, 4.05);
            Send(EventType.MouseDown, from);
            Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, 5.0));
            Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, 6.1));
            Send(EventType.MouseUp, LanePoint(AlpsEffectKind.Brightness, 6.1));
            yield return null;
            sequence = _window.Document.Sequence;
            var drawn = sequence.notes.Single(n => n.start == 4f);
            Assert.AreEqual(2f, drawn.length, 1e-5f);
        }

        [UnityTest]
        public IEnumerator Clicks_SelectAndShiftAdds()
        {
            yield return OpenOn(Bare());
            var sequence = _window.Document.Sequence;
            var track = sequence.tracks[0];
            var a = sequence.AddNote(track, AlpsEffectKind.Brightness, 0f, 1f);
            var b = sequence.AddNote(track, AlpsEffectKind.Brightness, 2f, 1f);
            _window.View.Refresh();
            yield return null;

            Click(LanePoint(AlpsEffectKind.Brightness, 0.5));
            CollectionAssert.AreEquivalent(new[] { a.id }, _window.State.Selection);
            Click(LanePoint(AlpsEffectKind.Brightness, 2.5), EventModifiers.Shift);
            CollectionAssert.AreEquivalent(new[] { a.id, b.id }, _window.State.Selection);
            Click(LanePoint(AlpsEffectKind.Brightness, 2.5), EventModifiers.Shift);
            CollectionAssert.AreEquivalent(new[] { a.id }, _window.State.Selection, "Shift on a selected note takes it out.");
            Assert.IsTrue(_window.State.ActiveRow.lane);
            Assert.AreEqual(AlpsEffectKind.Brightness, _window.State.ActiveRow.kind);

            // With the select tool, a sweep over empty space selects what it covers.
            _window.State.Tool = AlpsSequencerTool.Select;
            Send(EventType.MouseDown, LanePoint(AlpsEffectKind.Brightness, 3.6));
            Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, 2.0));
            Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, 0.2));
            Send(EventType.MouseUp, LanePoint(AlpsEffectKind.Brightness, 0.2));
            CollectionAssert.AreEquivalent(new[] { a.id, b.id }, _window.State.Selection);
            Assert.IsTrue(_window.State.Range.set, "The range swept is kept for copying.");
            Assert.AreEqual(0f, _window.State.Range.start, 1e-5f);
            Assert.AreEqual(3.75f, _window.State.Range.end, 1e-5f);
        }

        [UnityTest]
        public IEnumerator EveryEdit_IsOneUndoStep()
        {
            yield return OpenOn(Bare());
            Undo.ClearAll();

            Click(LanePoint(AlpsEffectKind.Brightness, 1.0));
            yield return null;
            Assert.AreEqual(1, _window.Document.Sequence.notes.Count);

            // A drag that moves the note, over several pointer moves, is one step.
            var id = _window.Document.Sequence.notes[0].id;
            Send(EventType.MouseDown, LanePoint(AlpsEffectKind.Brightness, 1.1));
            Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, 2.1));
            Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, 3.1));
            Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, 4.1));
            Send(EventType.MouseUp, LanePoint(AlpsEffectKind.Brightness, 4.1));
            yield return null;
            Assert.AreEqual(4f, _window.Document.Sequence.FindNote(id).start, 1e-5f);

            // A click that only selects leaves no step.
            Click(LanePoint(AlpsEffectKind.Brightness, 4.1));
            yield return null;

            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(1f, _window.Document.Sequence.FindNote(id).start, 1e-5f, "The whole drag comes back in one step.");

            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(0, _window.Document.Sequence.notes.Count, "The note placed is the step before.");

            Undo.PerformRedo();
            yield return null;
            Assert.AreEqual(1, _window.Document.Sequence.notes.Count);
            CollectionAssert.IsSubsetOf(_window.State.Selection, _window.Document.Sequence.notes.Select(n => n.id),
                "The selection keeps to notes that exist after an undo.");
        }

        [UnityTest]
        public IEnumerator Commands_DeleteDuplicateAndTap()
        {
            yield return OpenOn(Bare());
            var sequence = _window.Document.Sequence;
            var track = sequence.tracks[0];
            var a = sequence.AddNote(track, AlpsEffectKind.Brightness, 0.5f, 0.5f);
            _window.View.Refresh();
            yield return null;

            Click(LanePoint(AlpsEffectKind.Brightness, 0.75));
            _window.View.DuplicateSelection();
            sequence = _window.Document.Sequence;
            Assert.AreEqual(2, sequence.notes.Count);
            Assert.IsTrue(sequence.notes.Any(n => n.start == 1.5f), "Duplicated by the note rounded out to a whole beat.");

            _window.View.DeleteSelection();
            sequence = _window.Document.Sequence;
            Assert.AreEqual(1, sequence.notes.Count);
            Assert.AreEqual(a.id, sequence.notes[0].id);

            _window.Seek(AlpsTempoMap.SecondsAt(sequence, 3.1));
            _window.View.Tap();
            sequence = _window.Document.Sequence;
            Assert.IsTrue(sequence.notes.Any(n => n.start == 3f), "Tap places a note at the playhead on the lane last touched.");

            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(1, _window.Document.Sequence.notes.Count, "Tap is one step.");
        }

        [UnityTest]
        public IEnumerator Tracks_AddMoveAndRemoveAsUndoSteps()
        {
            yield return OpenOn(Bare());
            var addButton = _window.rootVisualElement.Q<Button>("alps-seq-add-track");
            Press(addButton);
            yield return null;
            var sequence = _window.Document.Sequence;
            Assert.AreEqual(2, sequence.tracks.Count);

            // Undo writes the asset back into the objects it holds, so ids are kept, not tracks.
            var added = sequence.tracks[1].id;
            Assert.IsNotNull(_window.rootVisualElement.Q("alps-seq-track-" + added), "The new track has its row.");

            _window.View.MoveTrack(added, 0);
            yield return null;
            Assert.AreEqual(added, _window.Document.Sequence.tracks[0].id, "The list order is the priority.");

            _window.View.AddLane(added, AlpsEffectKind.Move);
            yield return null;
            Assert.IsTrue(_window.Document.Sequence.FindTrack(added).HasLane(AlpsEffectKind.Move));

            Undo.PerformUndo();
            yield return null;
            Assert.IsFalse(_window.Document.Sequence.FindTrack(added).HasLane(AlpsEffectKind.Move), "The lane added is the last step.");
            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(added, _window.Document.Sequence.tracks[1].id, "The move is the step before.");
            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(1, _window.Document.Sequence.tracks.Count, "Adding the track is the first.");
            Assert.IsNull(_window.rootVisualElement.Q("alps-seq-track-" + added), "Its row goes with it.");
        }

        [UnityTest]
        public IEnumerator Target_SetThroughTheDirectorWithUndo()
        {
            yield return OpenOn(Bare());
            var container = new GameObject("Target").AddComponent<AlpsContainer>();
            _sample.made.Add(container.gameObject);
            var track = _window.Document.Sequence.tracks[0];
            var field = _window.rootVisualElement.Q("alps-seq-track-" + track.id).Q<UnityEditor.UIElements.ObjectField>("alps-seq-target");
            field.value = container;
            yield return null;
            Assert.AreSame(container, _window.Document.TargetOf(_window.Document.Sequence.tracks[0]));

            Undo.PerformUndo();
            yield return null;
            Assert.IsNull(_window.Document.TargetOf(_window.Document.Sequence.tracks[0]));
        }

        [UnityTest]
        public IEnumerator Zoom_KeepsTheBeatUnderThePointer()
        {
            yield return OpenOn(new AlpsSequencerSample());
            var before = _window.View.XToBeat(300f);
            _window.View.ZoomBy(1.5f, 300f);
            Assert.AreEqual(before, _window.View.XToBeat(300f), 1e-3);
            Assert.AreEqual(_window.View.PixelsPerBeat, _window.Document.Sequence.pixelsPerBeat, 1e-3f, "The zoom travels with the sequence.");
        }
    }
}
