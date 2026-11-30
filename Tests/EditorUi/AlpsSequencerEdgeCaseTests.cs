using System.Collections;
using System.Linq;
using System.Reflection;
using AdzukiSoft.ALPS.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.Timeline;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// The ALPS Timeline window where its edits meet each other and the rest of the editor: a
    /// key or an undo in the middle of a drag, notes left before the show's start, a value typed
    /// and committed as the focus leaves for another note, fields that stand for notes that
    /// differ, a group's own fields, the effect card's and the palette's delete, the clipboard
    /// and another show, targets the director cannot keep, edits that change nothing, a show
    /// track that lost its clip, the show clip's inspector without a director, the tempo box and
    /// its marker, and a sweep that builds the inspector once.
    /// </summary>
    public class AlpsSequencerEdgeCaseTests
    {
        private AlpsLanguage _language;
        private AlpsSequencerSample _sample;
        private AlpsSequencerWindow _window;
        private AlpsCardsHost _cards;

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
            if (_cards != null)
            {
                _cards.Close();
            }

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
            _window.position = new Rect(40, 40, 1500, 1150);
            _window.State.Tool = AlpsSequencerTool.Note;
            for (var i = 0; i < 6; i++)
            {
                yield return null;
            }

            _window.View.Refresh();
            _cards = AlpsCardsHost.Open(_window);
            yield return null;
            Undo.ClearAll();
        }

        /// <summary>A show with one track (lanes for move and brightness), no notes, zoomed in.</summary>
        private static AlpsSequencerSample Bare()
        {
            var sample = new AlpsSequencerSample(false);
            sample.Sequence.AddTrack(AlpsEffectKind.Move, AlpsEffectKind.Brightness);
            sample.Sequence.bpm = 120f;
            sample.Sequence.pixelsPerBeat = 80f;
            return sample;
        }

        private AlpsSequence Sequence => _window.Document.Sequence;

        private AlpsSequencerInspector Inspector => _cards.Cards;

        /// <summary>The element named <paramref name="name"/> on the cards, or else in the window.</summary>
        private T Field<T>(string name) where T : VisualElement
        {
            var field = _cards.Q<T>(name) ?? _window.rootVisualElement.Q<T>(name);
            Assert.IsNotNull(field, "The window shows " + name + ".");
            return field;
        }

        private IEnumerator SelectNotes(params int[] ids)
        {
            _window.State.Select(ids);
            _window.View.Refresh();
            Inspector.Rebuild();
            yield return null;
        }

        private void Send(EventType type, Vector2 position, int button = 0, EditorWindow to = null)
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
                (to != null ? to : _window).rootVisualElement.panel.visualTree.SendEvent(evt);
            }
        }

        private void Click(Vector2 position)
        {
            Send(EventType.MouseDown, position);
            Send(EventType.MouseUp, position);
        }

        private Vector2 LanePoint(AlpsEffectKind kind, double beat)
        {
            var track = Sequence.tracks[0];
            var header = _window.rootVisualElement.Q("alps-seq-lane-" + track.id + "-" + kind);
            Assert.IsNotNull(header, "The lane has a header row.");
            var lanes = _window.rootVisualElement.Q("alps-seq-lanes").worldBound;
            return new Vector2(lanes.x + _window.View.BeatToX(beat), header.worldBound.center.y);
        }

        private static void Press(Button button)
        {
            var invoke = typeof(Clickable).GetMethod("Invoke", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(EventBase) }, null);
            invoke.Invoke(button.clickable, new object[] { null });
        }

        /// <summary>Presses the - (0) or + (1) of a stepper, as a click on it does.</summary>
        private void Step(AlpsStepper stepper, int button)
        {
            var label = stepper.Query<Label>(className: "alps-stepper__button").ToList()[button];
            using (var evt = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, mousePosition = label.worldBound.center, button = 0, clickCount = 1 }))
            {
                evt.target = label;
                label.SendEvent(evt);
            }
        }

        // --- During a drag ---

        [UnityTest]
        public IEnumerator Drag_ACommandInTheMiddleLeavesTheDragItsUndoStep()
        {
            yield return OpenOn(Bare());
            var note = Sequence.AddNote(Sequence.tracks[0], AlpsEffectKind.Brightness, 1f, 0.5f);
            var id = note.id;
            _window.State.SetRow(Sequence.tracks[0].id, AlpsEffectKind.Brightness);
            _window.Seek(AlpsTempoMap.SecondsAt(Sequence, 6.0));
            _window.View.Refresh();
            yield return null;
            Undo.ClearAll();

            Send(EventType.MouseDown, LanePoint(AlpsEffectKind.Brightness, 1.25));
            Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, 2.25));

            // T and Ctrl+D while the button is still held.
            _window.View.Tap();
            _window.View.DuplicateSelection();
            Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, 4.25));
            Send(EventType.MouseUp, LanePoint(AlpsEffectKind.Brightness, 4.25));
            yield return null;
            Assert.AreEqual(1, Sequence.notes.Count, "Nothing is tapped or duplicated while the drag goes on.");
            Assert.AreEqual(4f, Sequence.FindNote(id).start, 1e-5f);

            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(1f, Sequence.FindNote(id).start, 1e-5f, "The drag is one undo step back to where it started.");
        }

        [UnityTest]
        public IEnumerator Drag_AnUndoInTheMiddleEndsItAndMovesNoOtherNote()
        {
            yield return OpenOn(Bare());
            var track = Sequence.tracks[0];
            var first = Sequence.AddNote(track, AlpsEffectKind.Brightness, 0f, 0.5f).id;
            var dragged = Sequence.AddNote(track, AlpsEffectKind.Brightness, 4f, 0.5f).id;
            var last = Sequence.AddNote(track, AlpsEffectKind.Brightness, 8f, 0.5f).id;
            _window.View.Refresh();
            yield return null;
            Undo.ClearAll();

            // A step that takes the first note out of the list, so the others move up in it.
            yield return SelectNotes(first);
            _window.View.DeleteSelection();
            yield return null;
            Assert.AreEqual(2, Sequence.notes.Count);

            Send(EventType.MouseDown, LanePoint(AlpsEffectKind.Brightness, 4.25));
            Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, 5.25));
            Undo.PerformUndo();
            yield return null;

            // The undo brought the first note back where the dragged one was in the list.
            Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, 7.25));
            Send(EventType.MouseUp, LanePoint(AlpsEffectKind.Brightness, 7.25));
            yield return null;
            Assert.AreEqual(3, Sequence.notes.Count, "The delete is undone.");
            Assert.AreEqual(0f, Sequence.FindNote(first).start, 1e-5f, "The drag moves nothing after the undo.");
            Assert.AreEqual(4f, Sequence.FindNote(dragged).start, 1e-5f, "The dragged note is where the undo put it.");
            Assert.AreEqual(8f, Sequence.FindNote(last).start, 1e-5f);

            Undo.PerformRedo();
            yield return null;
            Assert.IsNull(Sequence.FindNote(first), "The redo is still there: the drag left no step of its own.");
        }

        // --- Before the start ---

        [UnityTest]
        public IEnumerator NotesBeforeTheStart_StayInReachAndShowThatTheyDoNotPlay()
        {
            var sample = Bare();
            sample.Sequence.firstBeatSeconds = 2f;
            yield return OpenOn(sample);
            Assert.AreEqual(-4f, AlpsSequenceEditing.MinBeat(Sequence), 1e-5f);
            var note = Sequence.AddNote(Sequence.tracks[0], AlpsEffectKind.Brightness, -3f, 1f);
            var id = note.id;
            _window.View.Refresh();
            yield return null;

            // The first beat moves a second earlier in the clip, so the start lies two beats on.
            _window.View.SetFirstBeat(1f);
            yield return null;
            Assert.AreEqual(-2f, AlpsSequenceEditing.MinBeat(Sequence), 1e-5f);
            var notice = _window.rootVisualElement.Q("alps-seq-before-start");
            Assert.IsNotNull(notice, "A notice says what lies before the start.");
            Assert.AreEqual(DisplayStyle.Flex, notice.style.display.value, "It shows while a note starts before the show.");

            _window.View.ScrollTo(-10f, 0f);
            yield return null;
            Assert.LessOrEqual(_window.View.ScrollBeat, -3f, "The lanes scroll back to the note.");
            _window.State.ClearSelection();
            Click(LanePoint(AlpsEffectKind.Brightness, -2.5));
            yield return null;
            CollectionAssert.AreEquivalent(new[] { id }, _window.State.Selection, "The note takes the pointer.");
        }

        [UnityTest]
        public IEnumerator NotesBeforeTheStart_ShowWhereTheyAreInTheStartField()
        {
            var sample = Bare();
            sample.Sequence.firstBeatSeconds = 2f;
            yield return OpenOn(sample);
            var id = Sequence.AddNote(Sequence.tracks[0], AlpsEffectKind.Brightness, -3f, 1f).id;
            _window.View.SetFirstBeat(1f);
            yield return null;
            Assert.AreEqual(-2f, AlpsSequenceEditing.MinBeat(Sequence), 1e-5f);

            yield return SelectNotes(id);
            var start = Field<AlpsStepper>("alps-seq-insp-start");
            Assert.AreEqual(-2f, start.value, 1e-5f, "Beat -3 counted from 1, not the start it lies before.");
            Step(start, 1);
            yield return null;
            Assert.AreEqual(-2.75f, Sequence.FindNote(id).start, 1e-5f, "Plus moves it one step on from where it is.");

            Inspector.Rebuild();
            yield return null;
            Step(Field<AlpsStepper>("alps-seq-insp-start"), 0);
            yield return null;
            Assert.AreEqual(-2.75f, Sequence.FindNote(id).start, 1e-5f, "Minus takes it no further back than where it was.");
        }

        // --- The inspector ---

        [UnityTest]
        public IEnumerator Inspector_AValueCommittedAsTheFocusLeavesResolvesTheNoteItWasTypedFor()
        {
            yield return OpenOn(Bare());
            var track = Sequence.tracks[0];
            var typed = Sequence.AddNote(track, AlpsEffectKind.Brightness, 0f, 1f).id;
            var next = Sequence.AddNote(track, AlpsEffectKind.Brightness, 2f, 2f).id;
            var other = Sequence.AddNote(track, AlpsEffectKind.Move, 8f, 1f).id;
            yield return SelectNotes(typed);
            var length = Field<AlpsStepper>("alps-seq-insp-length");

            // A click on another note selects it first; the box commits when the focus leaves.
            _window.State.Select(new[] { other });
            length.value = 3f;
            yield return null;
            Assert.AreEqual(3f, Sequence.FindNote(typed).length, 1e-5f);
            Assert.AreEqual(3f, Sequence.FindNote(next).start, 1e-5f, "The longer note covers the one it now lies over.");
            Assert.AreEqual(8f, Sequence.FindNote(other).start, 1e-5f);
        }

        [UnityTest]
        public IEnumerator Inspector_LengthsThatDifferShowADashAndStepEachNoteFromItsOwn()
        {
            yield return OpenOn(Bare());
            var track = Sequence.tracks[0];
            var plain = Sequence.AddNote(track, AlpsEffectKind.Brightness, 0f, 4f).id;
            var repeating = Sequence.AddNote(track, AlpsEffectKind.Brightness, 8f, 2f);
            repeating.repeat = 0.5f;
            var repeat = repeating.id;
            yield return SelectNotes(plain, repeat);

            var length = Field<AlpsStepper>("alps-seq-insp-length");
            Assert.IsTrue(length.showMixedValue, "Four beats and a hit of half a beat differ.");
            Step(length, 0);
            yield return null;
            Assert.AreEqual(3.75f, Sequence.FindNote(plain).length, 1e-5f, "Minus takes one step off the four beats.");
            Assert.AreEqual(0.25f, Sequence.FindNote(repeat).HitLength, 1e-5f, "And one off the half beat hit.");

            Inspector.Rebuild();
            Field<AlpsStepper>("alps-seq-insp-length").value = 2f;
            yield return null;
            Assert.AreEqual(2f, Sequence.FindNote(plain).length, 1e-5f, "A typed length is not capped by another note's interval.");
            Assert.AreEqual(2f, Sequence.FindNote(repeat).HitLength, 1e-5f);
        }

        [UnityTest]
        public IEnumerator Inspector_IntervalsThatDifferShowADashAndStepEachNoteFromItsOwn()
        {
            yield return OpenOn(Bare());
            var track = Sequence.tracks[0];
            var a = Sequence.AddNote(track, AlpsEffectKind.Brightness, 0f, 4f);
            a.repeat = 1f;
            var b = Sequence.AddNote(track, AlpsEffectKind.Brightness, 8f, 4f);
            b.repeat = 1f;
            b.hit = 0.5f;
            var ids = new[] { a.id, b.id };
            yield return SelectNotes(ids);

            var gap = Field<AlpsStepper>("alps-seq-insp-gap");
            Assert.IsTrue(gap.showMixedValue, "No gap and half a beat differ.");
            Step(gap, 1);
            yield return null;
            Assert.AreEqual(1.25f, Sequence.FindNote(ids[0]).repeat, 1e-5f, "Plus widens the gap of each by one step.");
            Assert.AreEqual(1.25f, Sequence.FindNote(ids[1]).repeat, 1e-5f);
            Assert.AreEqual(0.5f, Sequence.FindNote(ids[1]).HitLength, 1e-5f, "The note itself keeps its length.");
        }

        [UnityTest]
        public IEnumerator Inspector_UserNamesThatDiffer_StayWhenTheFieldIsOnlyClickedInto()
        {
            yield return OpenOn(Bare());
            var track = Sequence.tracks[0];
            var a = Sequence.AddNote(track, AlpsEffectKind.Move, 0f, 2f);
            a.effect.moveMotion = AlpsMoveMotion.Track;
            a.effect.trackUserName = "Alice";
            var b = Sequence.AddNote(track, AlpsEffectKind.Move, 4f, 2f);
            b.effect.moveMotion = AlpsMoveMotion.Track;
            b.effect.trackUserName = "Bob";
            var ids = new[] { a.id, b.id };
            yield return SelectNotes(ids);

            var field = Field<TextField>("alps-seq-insp-user");
            Assert.IsTrue(field.showMixedValue);
            field.Q(className: TextField.inputUssClassName).Focus();
            yield return null;
            _window.View.Focus();
            yield return null;
            yield return null;
            Assert.AreEqual("Alice", Sequence.FindNote(ids[0]).effect.trackUserName, "Focusing and leaving the field changes no name.");
            Assert.AreEqual("Bob", Sequence.FindNote(ids[1]).effect.trackUserName);

            Inspector.Rebuild();
            Field<TextField>("alps-seq-insp-user").value = "Alice";
            yield return null;
            Assert.AreEqual("Alice", Sequence.FindNote(ids[1]).effect.trackUserName, "The shown note's own name typed reaches the other note too.");
        }

        [UnityTest]
        public IEnumerator Inspector_TheGroupsLengthCoversOnlyWhatTheGroupCovers()
        {
            yield return OpenOn(Bare());
            var track = Sequence.tracks[0];
            var m1 = Sequence.AddNote(track, AlpsEffectKind.Brightness, 0f, 1f);
            var m2 = Sequence.AddNote(track, AlpsEffectKind.Brightness, 1f, 1f);
            var group = Sequence.AddGroup(0f, 2f, 2f);
            m1.group = group.id;
            m2.group = group.id;

            // A note that already lies over a member, as one converted or pasted can.
            var loose = Sequence.AddNote(track, AlpsEffectKind.Brightness, 1.5f, 1f).id;
            yield return SelectNotes(m1.id, m2.id);

            Field<AlpsStepper>("alps-seq-insp-group-length").value = 3f;
            yield return null;
            Assert.AreEqual(3f, Sequence.FindGroup(group.id).span, 1e-5f);
            Assert.AreEqual(1.5f, Sequence.FindNote(loose).start, 1e-5f, "The group's notes did not move, so they cover nothing.");
            Assert.AreEqual(1f, Sequence.FindNote(loose).length, 1e-5f);
        }

        [UnityTest]
        public IEnumerator EffectCard_ARightClickOnTheTrashDeletesNothing()
        {
            yield return OpenOn(Bare());
            var id = Sequence.AddNote(Sequence.tracks[0], AlpsEffectKind.Brightness, 0f, 2f).id;
            yield return SelectNotes(id);
            yield return null;

            var card = Field<AlpsEffectCard>("alps-seq-card-effect-brightness");
            var trash = card.Q(className: "alps-card__actions").Children().First(child => child.tooltip == AlpsStrings.Tr("common.delete"));
            Send(EventType.MouseDown, trash.worldBound.center, 1, _cards);
            Send(EventType.MouseUp, trash.worldBound.center, 1, _cards);
            yield return null;
            Assert.IsNotNull(Sequence.FindNote(id), "Only the left button deletes.");
        }

        [UnityTest]
        public IEnumerator Palette_KeepsItsLastColour()
        {
            yield return OpenOn(Bare());
            var track = Sequence.tracks[0];
            track.AddLane(AlpsEffectKind.Color);
            var effect = AlpsNoteEffect.Create(AlpsEffectKind.Color);
            effect.colors.Clear();
            effect.colors.Add(new AlpsColorStop(Color.red));
            var id = Sequence.AddNote(track, AlpsEffectKind.Color, 0f, 2f, effect).id;
            _window.View.Refresh();
            yield return SelectNotes(id);

            var palette = Field<AlpsColorPalette>("alps-seq-insp-palette");
            Assert.IsFalse(palette.CanDelete, "The last colour cannot go.");
            palette.DeleteSelected();
            yield return null;
            var colors = Sequence.FindNote(id).effect.colors;
            Assert.AreEqual(1, colors.Count);
            Assert.AreEqual(Color.red, colors[0].color, "Red stays red, not the white an empty palette plays.");
        }

        // --- Shows, targets and undo ---

        [UnityTest]
        public IEnumerator Clipboard_StaysWithTheShowItWasCopiedFrom()
        {
            yield return OpenOn(Bare());
            var id = Sequence.AddNote(Sequence.tracks[0], AlpsEffectKind.Brightness, 0f, 2f).id;
            yield return SelectNotes(id);
            _window.View.CopySelection();
            Assert.IsTrue(_window.State.HasClip);

            var other = Bare();
            try
            {
                _window.ShowDirector(other.director);
                yield return null;
                Assert.AreSame(other.director, _window.Director);
                Assert.IsFalse(_window.State.HasClip, "Its notes keep track ids that are the other show's own.");
            }
            finally
            {
                other.Dispose();
            }
        }

        [UnityTest]
        public IEnumerator Target_RefusesAPrefabAssetAndAnObjectOfAnotherScene()
        {
            yield return OpenOn(Bare());
            var trackId = Sequence.tracks[0].id;
            var scene = EditorSceneManager.NewPreviewScene();
            const string prefabPath = "Assets/AlpsSequencerTargetTest.prefab";
            try
            {
                var elsewhere = new GameObject("Elsewhere").AddComponent<AlpsContainer>();
                SceneManager.MoveGameObjectToScene(elsewhere.gameObject, scene);
                _window.View.SetTargetById(trackId, elsewhere);
                yield return null;
                Assert.IsNull(_window.Document.TargetOf(Sequence.FindTrack(trackId)), "An object of another scene is a reference the scene would drop.");

                var made = new GameObject("Prefab Target");
                made.AddComponent<AlpsContainer>();
                var prefab = PrefabUtility.SaveAsPrefabAsset(made, prefabPath);
                Object.DestroyImmediate(made);
                _window.View.SetTargetById(trackId, prefab.GetComponent<AlpsContainer>());
                yield return null;
                Assert.IsNull(_window.Document.TargetOf(Sequence.FindTrack(trackId)), "A prefab asset is no object of the scene.");
                Assert.IsNull(_window.rootVisualElement.Q("alps-seq-track-" + trackId).Q<UnityEditor.UIElements.ObjectField>("alps-seq-target").value,
                    "The field shows what the track drives.");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                AssetDatabase.DeleteAsset(prefabPath);
            }
        }

        [UnityTest]
        public IEnumerator EditThatChangesNothing_LeavesNoUndoStep()
        {
            yield return OpenOn(Bare());
            var id = Sequence.AddNote(Sequence.tracks[0], AlpsEffectKind.Brightness, 0f, 2f).id;
            yield return SelectNotes(id);
            Undo.ClearAll();

            Field<AlpsStepper>("alps-seq-insp-lag").value = 0.5f;
            yield return null;
            Assert.AreEqual(0.5f, Sequence.FindNote(id).lag, 1e-6f);

            // Repeat: None on a note that does not repeat.
            _window.View.Edit("Repeat ALPS Notes", s => _window.State.SetRepeat(s, 1));
            yield return null;
            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(0f, Sequence.FindNote(id).lag, 1e-6f, "The undo takes back the lag, the last edit that changed something.");
        }

        [UnityTest]
        public IEnumerator CreateShow_GivesAShowTrackThatLostItsClipANewOne()
        {
            var host = new GameObject("Director Without A Clip");
            var director = host.AddComponent<PlayableDirector>();
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            director.playableAsset = timeline;
            timeline.CreateTrack<AlpsShowTrack>(null, AlpsShowTrack.DefaultName);
            try
            {
                _window = AlpsSequencerWindow.Open(director);
                _window.followTimeline = false;
                yield return null;
                yield return null;
                Assert.IsNull(_window.View, "A show track without its clip is no show.");
                Press(_window.rootVisualElement.Q<Button>("alps-seq-create"));
                yield return null;
                Assert.IsNotNull(AlpsShowTrack.FindClipAsset(director), "The track gets its clip back.");
                Assert.AreEqual(1, timeline.GetRootTracks().OfType<AlpsShowTrack>().Count(), "On the track there was.");
                Assert.IsNotNull(_window.View, "The window shows the show.");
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
        public IEnumerator ShowClipInspector_OpensNothingForAShowNoDirectorPlays()
        {
            yield return OpenOn(Bare());
            var orphan = ScriptableObject.CreateInstance<AlpsShowClip>();
            orphan.sequence = new AlpsSequence();
            try
            {
                Assert.IsNull(AlpsShowClipEditor.DirectorOf(orphan));
                Assert.IsNull(AlpsShowClipEditor.Open(orphan), "Nothing to open it with.");
                Assert.AreSame(_sample.director, _window.Director, "The window stays on its own show.");
            }
            finally
            {
                Object.DestroyImmediate(orphan);
            }
        }

        // --- Tempo changes ---

        [UnityTest]
        public IEnumerator TempoBox_AfterAnUndoTypesIntoNoOtherChange()
        {
            yield return OpenOn(Bare());
            var markers = _window.View.TempoMarkers;

            // Typed into while the box keeps the focus, as when Ctrl+Z comes while it is open.
            markers.AddChange(8f);
            markers.AddChange(4f);
            Assert.AreEqual(2, Sequence.tempoChanges.Count);
            Assert.AreEqual(0, markers.Editing, "The box is open on the change at beat 4, the first in the list.");

            Undo.PerformUndo();
            Assert.AreEqual(1, Sequence.tempoChanges.Count);
            var bpm = Sequence.tempoChanges[0].bpm;
            markers.Editor.value = 150f;
            yield return null;
            Assert.AreEqual(8f, Sequence.tempoChanges[0].beat, 1e-5f);
            Assert.AreEqual(bpm, Sequence.tempoChanges[0].bpm, 1e-4f, "The change at beat 8 now first in the list keeps its tempo.");
        }

        [UnityTest]
        public IEnumerator TempoMarker_KeepsItsDragWhileDraggedOutOfView()
        {
            yield return OpenOn(Bare());
            AlpsTempoMap.SetChange(Sequence, 4f, 140f);
            _window.View.Refresh();
            yield return null;
            var marker = _window.View.TempoMarkers.MarkerOf(0);
            Assert.IsNotNull(marker);
            var lanes = _window.rootVisualElement.Q("alps-seq-lanes").worldBound;
            var y = marker.worldBound.center.y;
            Send(EventType.MouseDown, new Vector2(marker.worldBound.xMin + 1f, y));
            Send(EventType.MouseDrag, new Vector2(lanes.xMax + 600f, y));
            yield return null;
            Assert.IsNull(_window.View.TempoMarkers.MarkerOf(0), "The change is out of view, its marker hidden.");
            Send(EventType.MouseDrag, new Vector2(lanes.x + _window.View.BeatToX(6.0), y));
            Send(EventType.MouseUp, new Vector2(lanes.x + _window.View.BeatToX(6.0), y));
            yield return null;
            Assert.AreEqual(6f, Sequence.tempoChanges[0].beat, 0.3f, "The drag went on, and ends where it was let go.");
        }

        // --- A sweep ---

        [UnityTest]
        public IEnumerator Sweep_BuildsTheInspectorOnceForWhatItEndsOn()
        {
            yield return OpenOn(Bare());
            var track = Sequence.tracks[0];
            Sequence.AddNote(track, AlpsEffectKind.Brightness, 1f, 1f);
            Sequence.AddNote(track, AlpsEffectKind.Brightness, 3f, 1f);
            _window.State.Tool = AlpsSequencerTool.Select;
            _window.View.Refresh();
            yield return null;
            yield return null;

            // A build of the cards puts new cards in them.
            var shown = Inspector.Content.childCount > 0 ? Inspector.Content[0] : null;
            var builds = 0;
            void Look()
            {
                var now = Inspector.Content.childCount > 0 ? Inspector.Content[0] : null;
                if (now != shown)
                {
                    builds++;
                    shown = now;
                }
            }

            Send(EventType.MouseDown, LanePoint(AlpsEffectKind.Brightness, 0.1));
            Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, 1.5));
            yield return null;
            Look();
            var during = builds;
            for (var i = 0; i < 6; i++)
            {
                Send(EventType.MouseDrag, LanePoint(AlpsEffectKind.Brightness, i % 2 == 0 ? 4.5 : 3.5));
                yield return null;
                Look();
            }

            Assert.AreEqual(during, builds, "The cards wait while the sweep goes on.");
            Send(EventType.MouseUp, LanePoint(AlpsEffectKind.Brightness, 4.5));
            for (var i = 0; i < 10; i++)
            {
                yield return null;
                Look();
            }

            Assert.AreEqual(2, _window.State.Selection.Count);
            Assert.AreEqual(during + 1, builds, "It is built once when the sweep ends.");
        }
    }
}
