using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AdzukiSoft.ALPS.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// The ALPS Timeline window's selection in Unity's Inspector: the window makes its selection
    /// object the editor's selection while notes or a track are selected in it, real Inspector
    /// windows (one locked among them) show its cards and follow it, selecting anything else
    /// clears the window's selection without unbinding its show, an undo or a redo that takes the
    /// selection object away or brings it back takes the window's selection with it, a click on a
    /// note leaves the keyboard with the timeline, and the window selects a selection object of
    /// its own again when the one before did not come through.
    /// </summary>
    public class AlpsSequencerSelectionTests
    {
        private AlpsLanguage _language;
        private AlpsSequencerSample _sample;
        private AlpsSequencerWindow _window;
        private readonly List<EditorWindow> _inspectors = new List<EditorWindow>();
        private readonly List<Object> _made = new List<Object>();

        [SetUp]
        public void SetUp()
        {
            _language = AlpsStrings.Language;
            AlpsStrings.Language = AlpsLanguage.English;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Selection.activeObject = null;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var inspector in _inspectors.Where(inspector => inspector != null))
            {
                SetLocked(inspector, false);
                inspector.Close();
            }

            _inspectors.Clear();
            if (_window != null)
            {
                _window.Close();
            }

            foreach (var made in _made.Where(made => made != null))
            {
                Object.DestroyImmediate(made);
            }

            _made.Clear();
            _sample?.Dispose();
            _sample = null;
            AlpsStrings.Language = _language;
            Selection.activeObject = null;
            Undo.ClearAll();
        }

        private IEnumerator Open()
        {
            _sample = new AlpsSequencerSample(false);
            var track = _sample.Sequence.AddTrack(AlpsEffectKind.Move, AlpsEffectKind.Brightness);
            _sample.Sequence.bpm = 120f;
            _sample.Sequence.pixelsPerBeat = 80f;
            _sample.Sequence.AddNote(track, AlpsEffectKind.Brightness, 1f, 1f);
            _sample.Sequence.AddNote(track, AlpsEffectKind.Brightness, 4f, 2f);
            _window = AlpsSequencerWindow.Open(_sample.director);
            _window.followTimeline = false;
            _window.position = new Rect(40, 40, 1400, 700);
            _window.State.Tool = AlpsSequencerTool.Select;
            for (var i = 0; i < 6; i++)
            {
                yield return null;
            }

            _window.View.ScrollTo(0f, 0f);
            _window.View.Refresh();
            yield return null;
            Undo.ClearAll();
        }

        private AlpsSequence Sequence => _window.Document.Sequence;

        private AlpsNote Note(int index)
        {
            return Sequence.notes[index];
        }

        private EditorWindow OpenInspector(float x)
        {
            var inspector = AlpsCardsHost.OpenInspector(new Rect(x, 40, 420, 900));
            _inspectors.Add(inspector);
            return inspector;
        }

        private static void SetLocked(EditorWindow inspector, bool locked)
        {
            var property = inspector.GetType().GetProperty("isLocked", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            property?.SetValue(inspector, locked);
        }

        private static IEnumerator Frames(int count)
        {
            for (var i = 0; i < count; i++)
            {
                yield return null;
            }
        }

        private Vector2 NotePoint(AlpsNote note, double beat)
        {
            var track = Sequence.FindTrack(note.track);
            var header = _window.rootVisualElement.Q("alps-seq-lane-" + track.id + "-" + note.kind);
            var lanes = _window.rootVisualElement.Q("alps-seq-lanes").worldBound;
            return new Vector2(lanes.x + _window.View.BeatToX(beat), header.worldBound.center.y);
        }

        private void Click(Vector2 position)
        {
            foreach (var type in new[] { EventType.MouseDown, EventType.MouseUp })
            {
                var system = new Event { type = type, mousePosition = position, button = 0, clickCount = 1 };
                using (var evt = type == EventType.MouseDown ? (EventBase)PointerDownEvent.GetPooled(system) : PointerUpEvent.GetPooled(system))
                {
                    _window.rootVisualElement.panel.visualTree.SendEvent(evt);
                }
            }
        }

        // --- Selecting ---

        [UnityTest]
        public IEnumerator SelectingNotes_MakesTheSelectionObjectTheEditorsAndTheInspectorShowsTheirCards()
        {
            yield return Open();
            var inspector = OpenInspector(1460);
            var before = new AlpsSequence(Sequence);
            Assert.IsNull(Selection.activeObject, "Nothing is selected yet.");

            _window.State.Select(new[] { Note(0).id });
            Assert.AreSame(_window.SelectionObject, Selection.activeObject, "The window's selection is the editor's.");
            Assert.AreEqual(HideFlags.DontSave, _window.SelectionObject.hideFlags & HideFlags.DontSave, "Never saved.");
            Assert.AreSame(_window, _window.SelectionObject.Window);
            yield return Frames(3);

            var cards = AlpsCardsHost.CardsIn(inspector);
            Assert.IsNotNull(cards, "The Inspector shows the cards.");
            Assert.IsNotNull(cards.Q("alps-seq-card-clip"), "Of the note selected.");
            Assert.AreSame(_sample.director, _window.Director, "The window keeps its show.");
            Assert.IsNotNull(_window.View);
            Assert.AreEqual(AlpsStrings.Tr("seq.proxy.clip", AlpsSequencerView.KindName(AlpsEffectKind.Brightness)),
                AlpsSequencerInspector.Heading(_window, out var subtitle, out var kind), "The header names what is selected.");
            Assert.AreEqual(AlpsEffectKind.Brightness, kind);
            Assert.AreEqual(AlpsStrings.Tr("seq.proxy.subtitle", _sample.director.name), subtitle);
            Assert.IsTrue(before.SameAs(Sequence), "Selecting changes nothing in the show.");

            // Both notes: the cards and the header follow, with the Inspector still on the same object.
            _window.State.Select(new[] { Note(0).id, Note(1).id });
            yield return Frames(3);
            Assert.IsNotNull(AlpsCardsHost.CardsIn(inspector).Q("alps-seq-insp-notice"), "The cards of both notes.");
            Assert.AreEqual(AlpsStrings.Tr("seq.proxy.kindClips", 2, AlpsSequencerView.KindName(AlpsEffectKind.Brightness)),
                AlpsSequencerInspector.Heading(_window, out _, out _));

            // The track last touched, with no note: its card.
            _window.State.ClearSelection();
            _window.State.SetRow(Sequence.tracks[0].id, null);
            yield return Frames(3);
            Assert.AreSame(_window.SelectionObject, Selection.activeObject);
            Assert.IsNotNull(AlpsCardsHost.CardsIn(inspector).Q("alps-seq-card-track"), "The track's card.");
            Assert.AreEqual(AlpsStrings.Tr("seq.proxy.track", AlpsStrings.Tr("seq.insp.track.noTarget")), AlpsSequencerInspector.Heading(_window, out _, out _));
        }

        [UnityTest]
        public IEnumerator ClickingANote_SelectsItInTheInspectorAndLeavesTheKeyboardWithTheTimeline()
        {
            yield return Open();
            var inspector = OpenInspector(1460);
            var note = Note(1);
            var count = Sequence.notes.Count;
            _window.View.Focus();
            yield return null;

            Click(NotePoint(note, 5.0));
            yield return Frames(3);
            Assert.IsTrue(_window.State.IsSelected(note.id), "The click selects the note.");
            Assert.AreSame(_window.SelectionObject, Selection.activeObject, "And the editor's selection is the window's.");
            Assert.IsNotNull(AlpsCardsHost.CardsIn(inspector)?.Q("alps-seq-card-clip"), "The Inspector shows its cards.");
            var focused = _window.rootVisualElement.panel.focusController.focusedElement as VisualElement;
            Assert.IsNotNull(focused, "Something of the window has the keyboard.");
            Assert.IsTrue(focused == _window.View || _window.View.Contains(focused), "The timeline keeps it, not the Inspector.");
            Assert.IsFalse(_window.View.TypingInText());

            // A command right after the click reaches the timeline.
            using (var evt = ExecuteCommandEvent.GetPooled("SoftDelete"))
            {
                evt.target = focused;
                focused.SendEvent(evt);
            }

            yield return null;
            Assert.AreEqual(count - 1, Sequence.notes.Count, "Delete takes the note just clicked.");
        }

        [UnityTest]
        public IEnumerator SelectingSomethingElse_ClearsTheWindowsSelectionAndKeepsItsShow()
        {
            yield return Open();
            var inspector = OpenInspector(1460);
            _window.State.SetRow(Sequence.tracks[0].id, AlpsEffectKind.Brightness);
            _window.State.Select(new[] { Note(0).id });
            yield return Frames(2);

            var other = new GameObject("Something Else");
            _made.Add(other);
            Selection.activeGameObject = other;
            yield return Frames(3);
            CollectionAssert.IsEmpty(_window.State.Selection, "Selecting another object deselects the notes.");
            Assert.IsFalse(_window.State.ActiveRow.IsSet, "And the track.");
            Assert.AreSame(_sample.director, _window.Director, "The window stays on its show.");
            Assert.IsNull(AlpsCardsHost.CardsIn(inspector), "The Inspector shows the object.");

            // Selecting in the window again brings the cards back.
            _window.State.Select(new[] { Note(1).id });
            yield return Frames(3);
            Assert.AreSame(_window.SelectionObject, Selection.activeObject);
            Assert.IsNotNull(AlpsCardsHost.CardsIn(inspector)?.Q("alps-seq-card-clip"));
        }

        // --- Several Inspectors ---

        [UnityTest]
        public IEnumerator TwoInspectors_OneLocked_BothShowLiveCardsAndEdit()
        {
            yield return Open();
            var first = OpenInspector(1460);
            var locked = OpenInspector(1890);
            var a = Note(0).id;
            var b = Note(1).id;
            _window.State.Select(new[] { a });
            yield return Frames(3);
            SetLocked(locked, true);
            Assert.AreEqual(2, AlpsSequencerInspector.Of(_window).Count, "Each Inspector holds cards of its own.");

            // An edit in the one reaches the other.
            AlpsCardsHost.CardsIn(first).Q<AlpsStepper>("alps-seq-insp-lag").value = 0.5f;
            Assert.AreEqual(0.5f, Sequence.FindNote(a).lag, 1e-6f);
            yield return Frames(3);
            Assert.AreEqual(0.5f, AlpsCardsHost.CardsIn(locked).Q<AlpsStepper>("alps-seq-insp-lag").value, 1e-6f, "The locked Inspector shows the value.");

            AlpsCardsHost.CardsIn(locked).Q<AlpsStepper>("alps-seq-insp-lag").value = 0.25f;
            Assert.AreEqual(0.25f, Sequence.FindNote(a).lag, 1e-6f, "And edits the notes too.");
            yield return Frames(3);
            Assert.AreEqual(0.25f, AlpsCardsHost.CardsIn(first).Q<AlpsStepper>("alps-seq-insp-lag").value, 1e-6f);

            // Another note selected in the window: both follow.
            _window.State.Select(new[] { b });
            yield return Frames(3);
            Assert.AreEqual(0f, Sequence.FindNote(b).lag, 1e-6f, "The other note was not edited.");
            Assert.AreEqual(0f, AlpsCardsHost.CardsIn(first).Q<AlpsStepper>("alps-seq-insp-lag").value, 1e-6f, "The first Inspector shows the other note.");
            Assert.AreEqual(0f, AlpsCardsHost.CardsIn(locked).Q<AlpsStepper>("alps-seq-insp-lag").value, 1e-6f);

            // The selection moves on: the locked Inspector keeps the cards, which have nothing left to show.
            var other = new GameObject("Something Else");
            _made.Add(other);
            Selection.activeGameObject = other;
            yield return Frames(3);
            Assert.IsNull(AlpsCardsHost.CardsIn(first));
            var cards = AlpsCardsHost.CardsIn(locked);
            Assert.IsNotNull(cards, "The locked Inspector keeps its editor.");
            Assert.IsNotNull(cards.Q("alps-seq-insp-hint"), "Which shows the hint.");
            Assert.AreEqual(1, AlpsSequencerInspector.Of(_window).Count, "Only cards on a panel follow the window.");

            // The one that goes takes its cards with it.
            SetLocked(locked, false);
            locked.Close();
            yield return null;
            Assert.AreEqual(0, AlpsSequencerInspector.Of(_window).Count);
        }

        // --- Undo and redo ---

        [UnityTest]
        public IEnumerator Undo_UndoesTheEditFirstAndThenTheSelection_AndRedoBringsBoth()
        {
            yield return Open();
            var inspector = OpenInspector(1460);
            var director = new GameObject("Something Else");
            _made.Add(director);
            Selection.activeGameObject = director;
            yield return null;
            Undo.ClearAll();

            var id = Note(0).id;
            _window.State.Select(new[] { id });
            yield return Frames(3);
            AlpsCardsHost.CardsIn(inspector).Q<AlpsStepper>("alps-seq-insp-lag").value = 0.5f;
            Assert.AreEqual(0.5f, Sequence.FindNote(id).lag, 1e-6f);

            Undo.PerformUndo();
            yield return Frames(3);
            Assert.AreEqual(0f, Sequence.FindNote(id).lag, 1e-6f, "The first undo undoes the edit.");
            Assert.AreSame(_window.SelectionObject, Selection.activeObject, "And leaves the selection.");
            CollectionAssert.AreEquivalent(new[] { id }, _window.State.Selection);
            Assert.AreEqual(0f, AlpsCardsHost.CardsIn(inspector).Q<AlpsStepper>("alps-seq-insp-lag").value, 1e-6f, "The cards show the note as the undo left it.");

            Undo.PerformUndo();
            yield return Frames(3);
            Assert.AreSame(director, Selection.activeGameObject, "The next undo selects what was selected before.");
            CollectionAssert.IsEmpty(_window.State.Selection, "And the window lets go of the note, agreeing with it.");
            Assert.AreSame(_sample.director, _window.Director);

            Undo.PerformRedo();
            yield return Frames(3);
            Assert.AreSame(_window.SelectionObject, Selection.activeObject, "Redo selects the window's selection again.");
            CollectionAssert.AreEquivalent(new[] { id }, _window.State.Selection, "With the note it had.");
            Assert.IsNotNull(AlpsCardsHost.CardsIn(inspector)?.Q("alps-seq-card-clip"));

            Undo.PerformRedo();
            yield return Frames(3);
            Assert.AreEqual(0.5f, Sequence.FindNote(id).lag, 1e-6f, "And the edit after it.");
        }

        [UnityTest]
        public IEnumerator Undo_OfSelectingSomethingElse_BringsTheNotesBack()
        {
            yield return Open();
            var a = Note(0).id;
            var b = Note(1).id;
            _window.State.Select(new[] { a, b });
            yield return null;
            Undo.ClearAll();

            var other = new GameObject("Something Else");
            _made.Add(other);
            Selection.activeGameObject = other;
            Undo.IncrementCurrentGroup();
            yield return Frames(2);
            CollectionAssert.IsEmpty(_window.State.Selection);

            Undo.PerformUndo();
            yield return Frames(2);
            Assert.AreSame(_window.SelectionObject, Selection.activeObject, "Undo selects the window's selection again.");
            CollectionAssert.AreEquivalent(new[] { a, b }, _window.State.Selection, "With the notes it had then.");

            Undo.PerformRedo();
            yield return Frames(2);
            Assert.AreSame(other, Selection.activeGameObject);
            CollectionAssert.IsEmpty(_window.State.Selection, "Redo lets go of them again.");
        }

        [UnityTest]
        public IEnumerator Undo_ThatBringsTheSelectionObjectBackWithNothingLeft_LetsItGo()
        {
            yield return Open();
            var other = new GameObject("Something Else");
            _made.Add(other);
            Selection.activeGameObject = other;
            yield return null;
            Undo.ClearAll();

            // A note added and selected in one step, then the selection moved on.
            _window.View.Edit("Add ALPS Note", s =>
            {
                var note = s.AddNote(s.tracks[0], AlpsEffectKind.Brightness, 8f, 1f);
                _window.State.Select(new[] { note.id });
                return true;
            });
            Assert.AreSame(_window.SelectionObject, Selection.activeObject);
            var added = _window.State.Selection.Single();

            // Undoing the add takes the note and the selection with it.
            Undo.PerformUndo();
            yield return Frames(2);
            Assert.IsNull(Sequence.FindNote(added));
            Assert.AreSame(other, Selection.activeGameObject, "The step held the selection too.");
            CollectionAssert.IsEmpty(_window.State.Selection);

            Undo.PerformRedo();
            yield return Frames(2);
            Assert.IsNotNull(Sequence.FindNote(added), "Redo brings the note back.");
            Assert.AreSame(_window.SelectionObject, Selection.activeObject, "And its selection.");
            CollectionAssert.AreEquivalent(new[] { added }, _window.State.Selection);
        }

        [UnityTest]
        public IEnumerator AClickThatOnlySelects_AddsNoStepToTheShow()
        {
            yield return Open();
            var before = new AlpsSequence(Sequence);
            Click(NotePoint(Note(0), 1.5));
            yield return null;
            Click(NotePoint(Note(1), 5.0));
            yield return null;
            Assert.IsTrue(_window.State.IsSelected(Note(1).id));

            // Whatever the undo takes back, it is never the show: there is no step of it.
            Undo.PerformUndo();
            yield return Frames(2);
            Assert.IsTrue(before.SameAs(Sequence), "The show is as it was.");
            Assert.AreEqual(Selection.activeObject == _window.SelectionObject, _window.State.Selection.Count > 0 || _window.State.ActiveRow.IsSet,
                "The window and the editor agree on what is selected.");
        }

        // --- Reloads ---

        [UnityTest]
        public IEnumerator AWindowBuiltAgain_SelectsASelectionObjectOfItsOwnAgain()
        {
            yield return Open();
            var id = Note(0).id;
            _window.State.Select(new[] { id });
            var first = _window.SelectionObject;
            Assert.AreSame(first, Selection.activeObject);

            // What a domain reload that loses the object leaves: the window's selection, kept on
            // the window, and no selection object. The window goes through what a reload calls.
            void Call(string method) => typeof(AlpsSequencerWindow).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(_window, null);
            Call("OnDisable");
            Object.DestroyImmediate(first);
            Assert.IsTrue(Selection.activeObject == null);
            Call("OnEnable");
            Call("CreateGUI");
            yield return Frames(2);

            Assert.IsNotNull(_window.SelectionObject);
            Assert.AreNotSame(first, _window.SelectionObject);
            Assert.AreSame(_window.SelectionObject, Selection.activeObject, "The window selects its new selection object.");
            CollectionAssert.AreEquivalent(new[] { id }, _window.State.Selection, "Its selection is the one it had.");
        }

        [UnityTest]
        public IEnumerator ClosingTheWindow_TakesItsSelectionObjectAway()
        {
            yield return Open();
            _window.State.Select(new[] { Note(0).id });
            var selection = _window.SelectionObject;
            Assert.AreSame(selection, Selection.activeObject);
            _window.Close();
            _window = null;
            yield return null;
            Assert.IsTrue(selection == null, "The selection object goes with its window.");
            Assert.IsTrue(Selection.activeObject == null);
        }

        [UnityTest]
        public IEnumerator ClosingTheWindow_LeavesNoStepBeforeTheLastEdit()
        {
            yield return Open();
            var id = Note(0).id;
            _window.State.Select(new[] { id });
            yield return Frames(2);
            Assert.IsTrue(_window.View.Edit("Lag", s =>
            {
                s.FindNote(id).lag = 0.5f;
                return true;
            }));
            _window.Close();
            _window = null;
            yield return Frames(2);

            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(0f, _sample.Sequence.FindNote(id).lag, 1e-6f, "The first undo after closing takes back the last edit.");
        }
    }
}
