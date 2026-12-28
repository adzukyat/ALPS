using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using AdzukiSoft.ALPS.Editor;
using AdzukiSoft.ALPS.Vrsl;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Timeline;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.TestTools;
using UnityEngine.Timeline;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// The ALPS Timeline window on the real evaluator: an edit made through the window (a note
    /// placed with the pointer, a value typed in the inspector, an undo, a target set on a
    /// track or dropped on the last row, a tempo change, the first beat) reaches the lights the
    /// next time the director evaluates, which is what the Timeline window's preview does. The
    /// frames are read back from what the preview drew on the GPU, on fixtures with VRSL's own
    /// script, so these need a graphics device.
    ///
    /// The tests of an undo preview the director through Unity's Timeline window, as a person
    /// does, docked behind another window so it does not draw, as when a tab covers it: Timeline
    /// rebuilds its graph only when its window draws, and nothing evaluates the director but
    /// what the editor itself does, so the frames read are what the lights show.
    /// </summary>
    public class AlpsSequencerPreviewTests
    {
        private const float Bpm = 60f;
        private const float Tolerance = 0.01f;

        private AlpsLanguage _language;
        private AlpsSequencerWindow _window;
        private CardsWindow _cards;
        private UnityEditor.Editor _cardsEditor;
        private PlayableDirector _director;
        private AlpsContainer _stage;
        private AlpsContainer _side;
        private AlpsSequence _sequence;

        [SetUp]
        public void SetUp()
        {
            AlpsGpuShow.RequireGraphics();
            _language = AlpsStrings.Language;
            AlpsStrings.Language = AlpsLanguage.English;
            AlpsSequencerMenu.Intercept = null;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [TearDown]
        public void TearDown()
        {
            AlpsSequencerMenu.Intercept = null;
            if (_cards != null)
            {
                _cards.Close();
            }

            if (_cardsEditor != null)
            {
                Object.DestroyImmediate(_cardsEditor);
            }

            if (_window != null)
            {
                _window.Close();
            }

            CloseTimelineWindow();

            RenderTexture.active = null;
            AlpsStrings.Language = _language;
            Undo.ClearAll();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AlpsPreviewDriver.MarkDirty();
        }

        // --- The show ---

        /// <summary>
        /// A stage of two fixtures, a side container of one, and a show at 60 BPM (a beat a
        /// second) whose one track drives the stage: white over 16 beats and an empty
        /// brightness lane, so the stage is dark until a brightness note lights it.
        /// </summary>
        private IEnumerator OpenShow()
        {
            _stage = Container("Stage", 2);
            _side = Container("Side", 1);
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            _director = new GameObject("Show").AddComponent<PlayableDirector>();
            _director.playableAsset = timeline;
            _director.playOnAwake = false;
            _director.timeUpdateMode = DirectorUpdateMode.Manual;
            _director.extrapolationMode = DirectorWrapMode.Hold;
            _sequence = AlpsTestShows.AddShow(timeline, Bpm);
            var track = AlpsTestShows.Bind(_director, _sequence, _stage, AlpsEffectKind.Color, AlpsEffectKind.Brightness);
            AlpsTestShows.Color(_sequence, Color.white, 0f, 16f, track);
            _sequence.pixelsPerBeat = 60f;
            _sequence.Sanitize();
            AlpsTestShows.Fit(timeline);

            _window = AlpsSequencerWindow.Open(_director);
            _window.followTimeline = false;
            _window.position = new Rect(40, 40, 1500, 1100);
            _window.State.Tool = AlpsSequencerTool.Note;
            for (var i = 0; i < 6; i++)
            {
                yield return null;
            }

            _window.View.ScrollTo(0f, 0f);
            _window.View.Refresh();
            yield return null;
            Undo.ClearAll();
        }

        private static AlpsContainer Container(string name, int fixtures)
        {
            var container = new GameObject(name).AddComponent<AlpsContainer>();
            for (var i = 0; i < fixtures; i++)
            {
                var fixture = GameObject.CreatePrimitive(PrimitiveType.Cube);
                fixture.name = name + " " + (i + 1);
                fixture.transform.SetParent(container.transform, false);
                var vrsl = fixture.AddComponent<VRStageLighting_DMX_Static>();
                vrsl.objRenderers = new[] { fixture.GetComponent<MeshRenderer>() };
                fixture.AddComponent<AlpsVRSLFixture>().target = vrsl;
            }

            return container;
        }

        private AlpsSequence Sequence => _window.Document.Sequence;

        /// <summary>What the preview draws at <paramref name="seconds"/> into the show, the way the Timeline window's preview evaluates the director.</summary>
        private float[] FramesAt(double seconds)
        {
            _director.time = seconds;
            _director.Evaluate();
            var show = AlpsPreviewDriver.GetShow(_director);
            Assert.NotNull(show, "The director's preview compiled a show.");
            return AlpsGpuShow.ReadFrames(AlpsPreviewDriver.GetFrames(_director), show.FixtureCount);
        }

        /// <summary>The brightness the preview draws for <paramref name="fixture"/> of the show, at <paramref name="seconds"/>.</summary>
        private float BrightnessAt(double seconds, AlpsFixture fixture)
        {
            var frames = FramesAt(seconds);
            var index = AlpsPreviewDriver.GetShow(_director).fixtures.IndexOf(fixture);
            return index < 0 ? -1f : frames[index * AlpsShowLayout.FrameStride + AlpsShowLayout.FrameBrightness];
        }

        private AlpsFixture StageFixture => _stage.Fixtures()[0];

        // --- Input ---

        private void Send(EventType type, Vector2 position, int button = 0)
        {
            var system = new Event { type = type, mousePosition = position, button = button, clickCount = 1 };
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

        private void Click(Vector2 position)
        {
            Send(EventType.MouseDown, position);
            Send(EventType.MouseUp, position);
        }

        private Vector2 LanePoint(int trackIndex, AlpsEffectKind kind, double beat)
        {
            var track = Sequence.tracks[trackIndex];
            var header = _window.rootVisualElement.Q("alps-seq-lane-" + track.id + "-" + kind);
            Assert.IsNotNull(header, "The lane has a header row.");
            var lanes = _window.rootVisualElement.Q("alps-seq-lanes").worldBound;
            return new Vector2(lanes.x + _window.View.BeatToX(beat), header.worldBound.center.y);
        }

        /// <summary>Draws a note with the note tool from <paramref name="from"/> to <paramref name="to"/> beats on a lane.</summary>
        private IEnumerator Draw(int trackIndex, AlpsEffectKind kind, double from, double to)
        {
            Send(EventType.MouseDown, LanePoint(trackIndex, kind, from + 0.02));
            Send(EventType.MouseDrag, LanePoint(trackIndex, kind, (from + to) / 2.0));
            Send(EventType.MouseDrag, LanePoint(trackIndex, kind, to + 0.02));
            Send(EventType.MouseUp, LanePoint(trackIndex, kind, to + 0.02));
            yield return null;
        }

        private T Field<T>(string name) where T : VisualElement
        {
            var field = (_cards != null ? _cards.rootVisualElement.Q<T>(name) : null) ?? _window.rootVisualElement.Q<T>(name);
            Assert.IsNotNull(field, "The window or the Inspector shows " + name + ".");
            return field;
        }

        /// <summary>The cards of the window's selection as Unity's Inspector shows them: its selection object's editor, in a window of its own.</summary>
        private void OpenCards()
        {
            _cardsEditor = UnityEditor.Editor.CreateEditor(_window.SelectionObject);
            _cards = ScriptableObject.CreateInstance<CardsWindow>();
            _cards.ShowUtility();
            _cards.position = new Rect(1560f, 40f, 497f, 1100f);
            var scroll = new ScrollView();
            scroll.Add(_cardsEditor.CreateInspectorGUI());
            _cards.rootVisualElement.Add(scroll);
        }

        private sealed class CardsWindow : EditorWindow
        {
        }

        // --- The Timeline window's preview ---

        private TimelineCover _cover;

        /// <summary>A window for Unity's Timeline window to be docked behind.</summary>
        private sealed class TimelineCover : EditorWindow
        {
        }

        /// <summary>
        /// Opens Unity's Timeline window on the director with its preview on at
        /// <paramref name="seconds"/>, docked behind a window of its own so it does not draw.
        /// </summary>
        private IEnumerator PreviewInHiddenTimelineWindow(double seconds)
        {
            _cover = EditorWindow.GetWindow<TimelineCover>("Cover");
            _cover.position = new Rect(60, 60, 900, 500);
            var timelineType = typeof(TimelineEditorWindow).Assembly.GetType("UnityEditor.Timeline.TimelineWindow");
            var getWindow = typeof(EditorWindow).GetMethods(BindingFlags.Public | BindingFlags.Static).Single(m =>
                m.Name == "GetWindow" && m.IsGenericMethod && m.GetParameters().Select(p => p.ParameterType)
                    .SequenceEqual(new[] { typeof(string), typeof(bool), typeof(Type[]) }));
            var timeline = (TimelineEditorWindow)getWindow.MakeGenericMethod(timelineType)
                .Invoke(null, new object[] { "Timeline", false, new[] { typeof(TimelineCover) } });
            timeline.SetTimeline(_director);
            for (var i = 0; i < 3; i++)
            {
                yield return null;
            }

            Assert.IsTrue(new AlpsSequencerTransport().Seek(_director, seconds), "The Timeline window previews the director.");
            _cover.Focus();
            for (var i = 0; i < 4; i++)
            {
                yield return null;
            }

            Assert.IsTrue(AlpsSequencerTransport.IsPreviewing(_director), "The preview is on.");

            // A rebuild asked of a Timeline window that draws is taken up on its next draw.
            var state = typeof(TimelineEditor).GetProperty("state", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            var rebuild = state.GetType().GetProperty("rebuildGraph", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            TimelineEditor.Refresh(RefreshReason.ContentsModified);
            for (var i = 0; i < 4; i++)
            {
                yield return null;
            }

            Assert.IsTrue((bool)rebuild.GetValue(state), "The Timeline window lies behind the cover and does not draw.");
        }

        /// <summary>Turns the Timeline window's preview on or off, as its preview button does.</summary>
        private static void SetTimelinePreview(bool on)
        {
            var state = typeof(TimelineEditor).GetProperty("state", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            state.GetType().GetProperty("previewMode", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).SetValue(state, on);
        }

        private void CloseTimelineWindow()
        {
            var timeline = TimelineEditor.GetWindow();
            if (timeline != null)
            {
                timeline.Close();
            }

            if (_cover != null)
            {
                _cover.Close();
                _cover = null;
            }
        }

        /// <summary>
        /// The brightness the lights show for <paramref name="fixture"/> now: what the preview last
        /// drew, without evaluating the director.
        /// </summary>
        private float ShownBrightness(AlpsFixture fixture)
        {
            var frames = AlpsPreviewDriver.GetFrames(_director);
            Assert.NotNull(frames, "The preview drew.");
            var fixtures = AlpsGpuShow.ReadFrames(frames, frames.height);
            var index = _shownFixtures.IndexOf(fixture);
            return index < 0 ? -1f : fixtures[index * AlpsShowLayout.FrameStride + AlpsShowLayout.FrameBrightness];
        }

        /// <summary>The fixtures of the show the frames are drawn for, in order, read when it is first previewed.</summary>
        private System.Collections.Generic.List<AlpsFixture> _shownFixtures = new System.Collections.Generic.List<AlpsFixture>();

        /// <summary>
        /// Waits until the lights show <paramref name="expected"/> for <paramref name="fixture"/>,
        /// at most a few dozen editor updates: the editor evaluates a director it was asked to on
        /// a later update, not on the next one.
        /// </summary>
        private IEnumerator Shows(AlpsFixture fixture, float expected)
        {
            for (var i = 0; i < 30 && Mathf.Abs(ShownBrightness(fixture) - expected) > Tolerance; i++)
            {
                yield return null;
            }

        }

        /// <summary>
        /// Asserts the Timeline window still previews the director: a preview it ended leaves
        /// the last frames drawn, which would pass for the lights.
        /// </summary>
        private void AssertPreviewing(string after)
        {
            Assert.IsTrue(AlpsSequencerTransport.IsPreviewing(_director), "The Timeline window previews the show after " + after + ".");
        }

        private static IEnumerator Frames(int count)
        {
            for (var i = 0; i < count; i++)
            {
                yield return null;
            }
        }

        // --- Tests ---

        [UnityTest]
        public IEnumerator ANoteDrawnInTheWindow_LightsTheFixtures()
        {
            yield return OpenShow();
            Assert.AreEqual(0f, BrightnessAt(2.5, StageFixture), Tolerance, "Nothing lights the stage yet.");

            yield return Draw(0, AlpsEffectKind.Brightness, 2.0, 4.0);
            var note = Sequence.notes.Single(n => n.kind == AlpsEffectKind.Brightness);
            Assert.AreEqual(2f, note.start, 1e-5f);
            Assert.AreEqual(2f, note.length, 1e-5f);

            Assert.AreEqual(100f, BrightnessAt(2.5, StageFixture), Tolerance, "The new note lights the stage on the next frame.");
            Assert.AreEqual(100f, BrightnessAt(2.5, _stage.Fixtures()[1]), Tolerance, "Every fixture of the track.");
            Assert.AreEqual(0f, BrightnessAt(4.5, StageFixture), Tolerance, "And only while it lasts.");
        }

        [UnityTest]
        public IEnumerator AnInspectorEditAndItsUndo_ReachTheLights()
        {
            yield return OpenShow();
            yield return Draw(0, AlpsEffectKind.Brightness, 2.0, 4.0);
            var id = Sequence.notes.Single(n => n.kind == AlpsEffectKind.Brightness).id;
            Assert.AreEqual(100f, BrightnessAt(3.0, StageFixture), Tolerance);

            // The note just drawn is selected, so the Inspector shows it.
            Assert.AreSame(_window.SelectionObject, Selection.activeObject, "The window's selection is the editor's.");
            OpenCards();
            yield return null;
            Field<VisualElement>("alps-seq-insp-level").Q<AlpsValueSlider>().value = 40f;
            Assert.AreEqual(40f, Sequence.FindNote(id).effect.level.value, 1e-4f);
            Assert.AreEqual(40f, BrightnessAt(3.0, StageFixture), Tolerance, "The level typed in the inspector reaches the lights.");

            Field<AlpsStepper>("alps-seq-insp-lag").Q<AlpsNumberBox>().value = 0.5f;
            Assert.AreEqual(40f, BrightnessAt(2.25, StageFixture), Tolerance, "The first fixture is not late.");
            Assert.AreEqual(0f, BrightnessAt(2.25, _stage.Fixtures()[1]), Tolerance, "The second is half a beat late.");

            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(40f, BrightnessAt(2.25, _stage.Fixtures()[1]), Tolerance, "Undoing the lag brings the second fixture back in time.");
            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(100f, BrightnessAt(3.0, StageFixture), Tolerance, "Undoing the level brings it back.");
            Undo.PerformUndo();
            yield return null;
            Assert.IsNull(Sequence.FindNote(id), "The note is gone.");
            Assert.AreEqual(0f, BrightnessAt(3.0, StageFixture), Tolerance, "And its light with it.");
            Undo.PerformRedo();
            yield return null;
            Assert.AreEqual(100f, BrightnessAt(3.0, StageFixture), Tolerance, "Redo lights it again.");
        }

        [UnityTest]
        public IEnumerator DraggingANote_TheLightsFollowWhileItMoves()
        {
            yield return OpenShow();
            yield return Draw(0, AlpsEffectKind.Brightness, 2.0, 4.0);
            Assert.AreEqual(0f, BrightnessAt(6.5, StageFixture), Tolerance);

            // Picked up by its body and carried four beats on, without letting go.
            _window.State.Tool = AlpsSequencerTool.Select;
            var revision = AlpsPreviewDriver.Revision;
            Send(EventType.MouseDown, LanePoint(0, AlpsEffectKind.Brightness, 3.0));
            Send(EventType.MouseDrag, LanePoint(0, AlpsEffectKind.Brightness, 5.0));
            Send(EventType.MouseDrag, LanePoint(0, AlpsEffectKind.Brightness, 7.0));
            Assert.Greater(AlpsPreviewDriver.Revision, revision, "The preview is told while the note moves.");
            Assert.AreEqual(100f, BrightnessAt(6.5, StageFixture), Tolerance, "The lights follow the note before it is let go.");
            Assert.AreEqual(0f, BrightnessAt(2.5, StageFixture), Tolerance);
            Send(EventType.MouseUp, LanePoint(0, AlpsEffectKind.Brightness, 7.0));
            yield return null;

            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(100f, BrightnessAt(2.5, StageFixture), Tolerance, "The whole drag is one step.");
            Assert.AreEqual(0f, BrightnessAt(6.5, StageFixture), Tolerance);
        }

        [UnityTest]
        public IEnumerator ATargetSetOnATrackOrDroppedOnTheLastRow_DrivesItsFixtures()
        {
            yield return OpenShow();
            yield return Draw(0, AlpsEffectKind.Brightness, 0.0, 8.0);
            var side = _side.Fixtures()[0];
            Assert.AreEqual(-1f, BrightnessAt(1.0, side), "The side is in no track yet.");

            // A target on the track's own field moves the track's notes to it.
            var field = _window.rootVisualElement.Q("alps-seq-track-" + Sequence.tracks[0].id).Q<ObjectField>("alps-seq-target");
            Assert.IsNotNull(field, "The track header has a target field.");
            field.value = _side;
            yield return null;
            Assert.AreSame(_side, _window.Document.TargetOf(Sequence.tracks[0]));
            Assert.AreEqual(100f, BrightnessAt(1.0, side), Tolerance, "The track drives the side now.");
            Assert.AreEqual(-1f, BrightnessAt(1.0, StageFixture), "And the stage no longer.");

            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(100f, BrightnessAt(1.0, StageFixture), Tolerance, "Undo gives the stage its track back.");

            // Dropped on the last row, a target gets a track of its own, which covers the one above.
            var lanes = _window.rootVisualElement.Q("alps-seq-lanes");
            var add = _window.rootVisualElement.Q<Button>("alps-seq-add-track");
            var point = new Vector2(lanes.worldBound.x + 100f, add.worldBound.center.y);
            DragAndDrop.PrepareStartDrag();
            DragAndDrop.objectReferences = new Object[] { _stage.gameObject };
            using (var update = DragUpdatedEvent.GetPooled(new Event { type = EventType.DragUpdated, mousePosition = point }))
            {
                _window.rootVisualElement.panel.visualTree.SendEvent(update);
            }

            using (var perform = DragPerformEvent.GetPooled(new Event { type = EventType.DragPerform, mousePosition = point }))
            {
                _window.rootVisualElement.panel.visualTree.SendEvent(perform);
            }

            DragAndDrop.objectReferences = new Object[0];
            yield return null;
            Assert.AreEqual(2, Sequence.tracks.Count, "The drop adds a track.");
            _window.View.Refresh();
            yield return null;
            Sequence.tracks[1].AddLane(AlpsEffectKind.Brightness);
            _window.View.Refresh();
            yield return null;
            yield return Draw(1, AlpsEffectKind.Brightness, 2.0, 4.0);
            Sequence.notes.Single(n => n.track == Sequence.tracks[1].id).effect.level = new AlpsSpreadValue(25f);
            AlpsPreviewDriver.MarkDirty();
            Assert.AreEqual(25f, BrightnessAt(3.0, StageFixture), Tolerance, "The new track covers the one above it.");
            Assert.AreEqual(100f, BrightnessAt(1.0, StageFixture), Tolerance, "Where it plays nothing the one above shows.");
        }

        [UnityTest]
        public IEnumerator ATempoChangeAndTheFirstBeat_MoveTheNotesInTime()
        {
            yield return OpenShow();
            yield return Draw(0, AlpsEffectKind.Brightness, 4.0, 5.0);
            Assert.AreEqual(100f, BrightnessAt(4.5, StageFixture), Tolerance, "At 60 BPM beat 4 is at four seconds.");

            // Twice as fast from beat 2 on: beat 4 comes at three seconds.
            var markers = _window.View.TempoMarkers;
            AlpsSequencerMenu captured = null;
            AlpsSequencerMenu.Intercept = menu => captured = menu;
            markers.ShowRulerMenu(_window.View.BeatToX(2.0), false);
            Assert.IsNotNull(captured, "The ruler offers a menu.");
            captured.Find(AlpsStrings.Tr("seq.tempo.add")).action();
            markers.Editor.value = 120f;
            Assert.AreEqual(1, Sequence.tempoChanges.Count);
            Assert.AreEqual(100f, BrightnessAt(3.25, StageFixture), Tolerance, "The note comes at three seconds now.");
            Assert.AreEqual(0f, BrightnessAt(4.25, StageFixture), Tolerance, "And has gone by four.");

            // The toolbar's tempo is the tempo before the change.
            Field<AlpsNumberBox>("alps-seq-bpm").value = 30f;
            Assert.AreEqual(30f, Sequence.bpm, 1e-6f);
            Assert.AreEqual(100f, BrightnessAt(5.25, StageFixture), Tolerance, "Two beats at 30 BPM, then two at 120: five seconds.");

            // The first beat moves every beat with it, and the notes keep their beats.
            Field<AlpsNumberBox>("alps-seq-first-beat").value = 1f;
            Assert.AreEqual(4f, Sequence.notes.Single(n => n.kind == AlpsEffectKind.Brightness).start, 1e-6f);
            Assert.AreEqual(0f, BrightnessAt(5.25, StageFixture), Tolerance, "A second later than before.");
            Assert.AreEqual(100f, BrightnessAt(6.25, StageFixture), Tolerance);
        }

        [UnityTest]
        public IEnumerator AnUndoAndARedoOfANote_ReachTheLightsAtOnce()
        {
            yield return OpenShow();
            _shownFixtures = _stage.Fixtures();
            yield return PreviewInHiddenTimelineWindow(3.0);
            Assert.AreEqual(0f, ShownBrightness(StageFixture), Tolerance, "Nothing lights the stage yet.");

            yield return Draw(0, AlpsEffectKind.Brightness, 2.0, 4.0);
            yield return Shows(StageFixture, 100f);
            Assert.AreEqual(100f, ShownBrightness(StageFixture), Tolerance, "The note drawn lights the stage.");

            Undo.PerformUndo();
            yield return Shows(StageFixture, 0f);
            Assert.AreEqual(0f, ShownBrightness(StageFixture), Tolerance, "The undo darkens it without the playhead moving.");
            AssertPreviewing("the undo");

            Undo.PerformRedo();
            yield return Shows(StageFixture, 100f);
            Assert.AreEqual(100f, ShownBrightness(StageFixture), Tolerance, "And the redo lights it again.");
            AssertPreviewing("the redo");
        }

        [UnityTest]
        public IEnumerator AnUndoOfATarget_TheTempoAndTheFirstBeat_ReachTheLightsAtOnce()
        {
            yield return OpenShow();
            AlpsTestShows.Brightness(Sequence, 100f, 2f, 2f, Sequence.tracks[0]);
            AlpsPreviewDriver.MarkDirty();
            _shownFixtures = _stage.Fixtures();
            yield return PreviewInHiddenTimelineWindow(3.0);
            Assert.AreEqual(100f, ShownBrightness(StageFixture), Tolerance, "Beats 2 to 4 light the stage at three seconds.");

            // The tempo: at 120 BPM the note is over by two seconds.
            Assert.IsTrue(_window.Document.Edit("Tempo", s =>
            {
                s.bpm = 120f;
                return true;
            }));
            yield return Shows(StageFixture, 0f);
            Assert.AreEqual(0f, ShownBrightness(StageFixture), Tolerance, "The tempo moves the note away.");
            Undo.PerformUndo();
            yield return Shows(StageFixture, 100f);
            Assert.AreEqual(100f, ShownBrightness(StageFixture), Tolerance, "Its undo brings it back.");
            AssertPreviewing("the undo of the tempo");

            // The first beat: a second later, beat 2 comes at three seconds, so the note is still on.
            Assert.IsTrue(_window.Document.Edit("First Beat", s =>
            {
                s.firstBeatSeconds = 1.5f;
                return true;
            }));
            yield return Shows(StageFixture, 0f);
            Assert.AreEqual(0f, ShownBrightness(StageFixture), Tolerance, "Beat 2 comes at 3.5 seconds now.");
            Undo.PerformUndo();
            yield return Shows(StageFixture, 100f);
            Assert.AreEqual(100f, ShownBrightness(StageFixture), Tolerance, "Its undo brings the beat back.");
            AssertPreviewing("the undo of the first beat");

            // The target: the track takes the side container, and the stage goes dark.
            Assert.IsTrue(_window.Document.SetTarget(Sequence.tracks[0], _side));
            _shownFixtures = _side.Fixtures();
            yield return Shows(_side.Fixtures()[0], 100f);
            Assert.AreEqual(100f, ShownBrightness(_side.Fixtures()[0]), Tolerance, "The side is lit once it is the target.");
            Undo.PerformUndo();
            _shownFixtures = _stage.Fixtures();
            yield return Shows(StageFixture, 100f);
            Assert.AreEqual(100f, ShownBrightness(StageFixture), Tolerance, "The undo gives the stage the track back.");
            AssertPreviewing("the undo of the target");
            Undo.PerformRedo();
            _shownFixtures = _side.Fixtures();
            yield return Shows(_side.Fixtures()[0], 100f);
            Assert.AreEqual(100f, ShownBrightness(_side.Fixtures()[0]), Tolerance, "And the redo the side.");
            AssertPreviewing("the redo of the target");
        }

        [UnityTest]
        public IEnumerator AnUndoWithTheWindowClosed_AndOfTheShowClipsPlace_ReachTheLights()
        {
            yield return OpenShow();
            _shownFixtures = _stage.Fixtures();
            yield return PreviewInHiddenTimelineWindow(3.0);
            yield return Draw(0, AlpsEffectKind.Brightness, 2.0, 4.0);
            yield return Shows(StageFixture, 100f);
            Assert.AreEqual(100f, ShownBrightness(StageFixture), Tolerance);

            // Moving the show clip in the Timeline window: two seconds later, the note has not
            // started at three.
            var track = AlpsShowTrack.Find(_director);
            Undo.RegisterCompleteObjectUndo(track, "Timeline Move Clip");
            track.ShowClip.start = 2.0;
            Undo.IncrementCurrentGroup();
            new AlpsSequencerTransport().Seek(_director, 3.0);
            yield return Shows(StageFixture, 0f);
            Assert.AreEqual(0f, ShownBrightness(StageFixture), Tolerance, "The clip moved the note away.");
            Undo.PerformUndo();
            yield return Shows(StageFixture, 100f);
            Assert.AreEqual(0.0, track.ShowClip.start, 1e-9);
            Assert.AreEqual(100f, ShownBrightness(StageFixture), Tolerance, "The undo of the clip's place reaches the lights.");
            AssertPreviewing("the undo of the clip's place");

            // With the ALPS Timeline window closed, an undo of its note still does.
            _window.Close();
            _window = null;
            yield return null;
            Undo.PerformUndo();
            yield return Shows(StageFixture, 0f);
            Assert.AreEqual(0f, ShownBrightness(StageFixture), Tolerance, "The undo of the note reaches the lights with the window closed.");
            AssertPreviewing("the undo with the window closed");
        }

        [UnityTest]
        public IEnumerator SelectingInTheWindow_AndItsUndo_KeepTheTimelineWindowsPreviewPlaying()
        {
            yield return OpenShow();
            _shownFixtures = _stage.Fixtures();
            yield return PreviewInHiddenTimelineWindow(3.0);
            Assert.IsTrue(new AlpsSequencerTransport().Play(_director, 3.0));
            yield return Frames(2);
            Assert.AreEqual(PlayState.Playing, _director.state, "Timeline plays the show.");

            // The note drawn is selected, which makes the window's selection object the
            // editor's: the Timeline window, which has no focus, ends its preview on that, and
            // gets it back where it was, still playing.
            yield return Draw(0, AlpsEffectKind.Brightness, 0.0, 16.0);
            yield return Frames(3);
            Assert.AreSame(_window.SelectionObject, Selection.activeObject, "The note drawn is the Inspector's.");
            Assert.IsTrue(AlpsSequencerTransport.IsPreviewing(_director), "The Timeline window previews the show still.");
            Assert.AreEqual(PlayState.Playing, _director.state, "And plays it on.");
            yield return Shows(StageFixture, 100f);
            Assert.AreEqual(100f, ShownBrightness(StageFixture), Tolerance, "The note drawn lights the stage.");
            new AlpsSequencerTransport().Pause(_director);
            yield return Frames(2);

            // The first undo takes the note, the second the selection object; the redos bring
            // both back.
            Undo.PerformUndo();
            yield return Shows(StageFixture, 0f);
            Assert.AreEqual(0f, ShownBrightness(StageFixture), Tolerance, "The undo of the note reaches the lights.");
            Undo.PerformUndo();
            yield return Frames(3);
            Assert.AreNotSame(_window.SelectionObject, Selection.activeObject, "The second undo took the selection object away.");
            Assert.IsTrue(AlpsSequencerTransport.IsPreviewing(_director), "The preview stays on through it.");
            Undo.PerformRedo();
            yield return Frames(3);
            Assert.AreSame(_window.SelectionObject, Selection.activeObject, "The redo brings the selection object back.");
            Assert.IsTrue(AlpsSequencerTransport.IsPreviewing(_director), "And the preview stays on.");
            Undo.PerformRedo();
            yield return Shows(StageFixture, 100f);
            Assert.AreEqual(100f, ShownBrightness(StageFixture), Tolerance, "The redo of the note reaches the lights.");

            // Anything else selected is the Timeline window's to follow as it does.
            var other = ScriptableObject.CreateInstance<ScriptableObject>();
            try
            {
                Selection.activeObject = other;
                yield return Frames(3);
                Assert.IsFalse(AlpsSequencerTransport.IsPreviewing(_director), "Selecting something else ends the preview, as the Timeline window does.");
            }
            finally
            {
                Selection.activeObject = null;
                Object.DestroyImmediate(other);
            }
        }

        [UnityTest]
        public IEnumerator AnUndoWithoutThePreviewOn_EvaluatesNothing()
        {
            yield return OpenShow();
            _cover = EditorWindow.GetWindow<TimelineCover>("Cover");
            var timeline = TimelineEditor.GetOrCreateWindow();
            timeline.SetTimeline(_director);
            yield return Frames(3);
            SetTimelinePreview(false);
            yield return Frames(2);
            Assert.IsFalse(AlpsSequencerTransport.IsPreviewing(_director), "The Timeline window shows the director without its preview.");

            var asset = AlpsShowTrack.FindClipAsset(_director);
            Undo.RecordObject(asset, "Tempo");
            asset.sequence.bpm = 90f;
            Undo.IncrementCurrentGroup();
            Undo.PerformUndo();
            yield return Frames(2);
            Assert.AreEqual(Bpm, asset.sequence.bpm, 1e-6f);
            Assert.IsFalse(AnimationMode.InAnimationMode(), "The undo did not turn the preview on, which evaluating the director would.");
            Assert.IsFalse(AlpsSequencerTransport.IsPreviewing(_director));
        }
    }
}
