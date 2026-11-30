using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AdzukiSoft.ALPS.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// The second part of the ALPS Timeline window, driven through its own controls: the
    /// cards of its selection, in an Inspector of their own (<see cref="AlpsCardsHost"/>), editing one note and several (dashes for what differs, only the changed value
    /// written, one undo step, a slider drag one step with the lights told as it moves), the
    /// effect cards and catalogs, the reference audio lane's mapping between seconds and pixels
    /// and its first beat marker, tempo markers, and the loose ends of part one: shortcuts while
    /// typing, context menus, reordering by drag, dropping a target, undoing a target.
    /// </summary>
    public class AlpsSequencerInspectorTests
    {
        private AlpsLanguage _language;
        private AlpsSequencerSample _sample;
        private AlpsSequencerWindow _window;
        private AlpsCardsHost _cards;
        private readonly List<AlpsSequencerMenu> _menus = new List<AlpsSequencerMenu>();

        [SetUp]
        public void SetUp()
        {
            _language = AlpsStrings.Language;
            AlpsStrings.Language = AlpsLanguage.English;
            _menus.Clear();
            AlpsSequencerMenu.Intercept = menu => _menus.Add(menu);
            AlpsSequencerInspector.ClearClipboard();
        }

        [TearDown]
        public void TearDown()
        {
            AlpsSequencerMenu.Intercept = null;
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
            Assert.IsNotNull(field, "The inspector shows " + name + ".");
            return field;
        }

        /// <summary>The element named <paramref name="name"/> on the cards, or null.</summary>
        private VisualElement Card(string name)
        {
            return _cards.Q<VisualElement>(name);
        }

        /// <summary>Selects <paramref name="ids"/> and builds the inspector for them.</summary>
        private IEnumerator SelectNotes(params int[] ids)
        {
            _window.State.Select(ids);
            _window.View.Refresh();
            Inspector.Rebuild();
            yield return null;
        }

        private void Send(EventType type, Vector2 position, int button = 0, EventModifiers modifiers = EventModifiers.None, EditorWindow to = null)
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
                (to != null ? to : _window).rootVisualElement.panel.visualTree.SendEvent(evt);
            }
        }

        private Vector2 LanePoint(int trackIndex, AlpsEffectKind kind, double beat)
        {
            var track = Sequence.tracks[trackIndex];
            var header = _window.rootVisualElement.Q("alps-seq-lane-" + track.id + "-" + kind);
            Assert.IsNotNull(header);
            var lanes = _window.rootVisualElement.Q("alps-seq-lanes").worldBound;
            return new Vector2(lanes.x + _window.View.BeatToX(beat), header.worldBound.center.y);
        }

        private static string Describe(VisualElement element)
        {
            var path = "";
            for (; element != null; element = element.parent)
            {
                path = element.GetType().Name + "#" + element.name + "." + string.Join(".", element.GetClasses()) + " > " + path;
            }

            return path;
        }

        private static void Press(Button button)
        {
            var invoke = typeof(Clickable).GetMethod("Invoke", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(EventBase) }, null);
            invoke.Invoke(button.clickable, new object[] { null });
        }

        private AlpsSequencerMenu.Item MenuItem(string key)
        {
            Assert.IsNotEmpty(_menus, "A menu was shown.");
            var item = _menus[_menus.Count - 1].Find(AlpsStrings.Tr(key));
            Assert.IsNotNull(item, "The menu offers " + key + ".");
            return item;
        }

        // --- One note, several notes, undo ---

        [UnityTest]
        public IEnumerator Inspector_EditsOneNoteAsOneUndoStep()
        {
            yield return OpenOn(Bare());
            var note = Sequence.AddNote(Sequence.tracks[0], AlpsEffectKind.Brightness, 2f, 2f);
            var id = note.id;
            yield return SelectNotes(id);

            Assert.IsNotNull(Card("alps-seq-card-clip"), "The clip card is there.");
            Assert.IsNull(Card("alps-seq-insp-notice"), "One note has no notice.");
            // Typed into the box inside the stepper, which reports its own change as well.
            Field<AlpsStepper>("alps-seq-insp-lag").Q<AlpsNumberBox>().value = 0.5f;
            Assert.AreEqual(0.5f, Sequence.FindNote(id).lag, 1e-6f);

            Field<AlpsStepper>("alps-seq-insp-repeat").value = 4f;
            Assert.AreEqual(4f, Sequence.FindNote(id).Times, 1e-4f, "Repeat sets how many times it plays.");
            Assert.AreEqual(8f, Sequence.FindNote(id).length, 1e-4f, "Its copies follow end to end.");

            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(2f, Sequence.FindNote(id).length, 1e-4f, "The repeat is one step.");
            Assert.AreEqual(0.5f, Sequence.FindNote(id).lag, 1e-6f, "The lag is the step before it.");
            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(0f, Sequence.FindNote(id).lag, 1e-6f);

            // The inspector shows the note as the undo left it.
            Inspector.Rebuild();
            Assert.AreEqual(0f, Field<AlpsStepper>("alps-seq-insp-lag").value, 1e-6f);
        }

        [UnityTest]
        public IEnumerator Inspector_SeveralNotes_ShowDashesAndWriteOnlyWhatChanged()
        {
            yield return OpenOn(Bare());
            var track = Sequence.tracks[0];
            var a = Sequence.AddNote(track, AlpsEffectKind.Brightness, 0f, 2f);
            a.lag = 0.25f;
            a.fadeIn = 0.5f;
            var b = Sequence.AddNote(track, AlpsEffectKind.Brightness, 4f, 2f);
            b.lag = 0.75f;
            b.fadeIn = 1f;
            var ids = new[] { a.id, b.id };
            yield return SelectNotes(ids);

            Assert.IsNotNull(Card("alps-seq-insp-notice"), "Several notes are announced.");
            var lag = Field<AlpsStepper>("alps-seq-insp-lag");
            Assert.IsTrue(lag.showMixedValue, "The lags differ, so the stepper shows a dash.");
            Assert.IsFalse(Field<AlpsStepper>("alps-seq-insp-length").showMixedValue, "Both are two beats long.");
            Assert.IsTrue(Field<AlpsNumberBox>("alps-seq-insp-fade-in").showMixedValue);

            lag.value = 1f;
            Assert.AreEqual(1f, Sequence.FindNote(ids[0]).lag, 1e-6f);
            Assert.AreEqual(1f, Sequence.FindNote(ids[1]).lag, 1e-6f);
            Assert.AreEqual(0.5f, Sequence.FindNote(ids[0]).fadeIn, 1e-6f, "Only the value changed is written.");
            Assert.AreEqual(1f, Sequence.FindNote(ids[1]).fadeIn, 1e-6f);

            // The effect's values too: the level as a slider, with the spread flags beside it.
            yield return null;
            Inspector.Rebuild();
            Assert.IsNotNull(Card("alps-seq-card-effect-brightness"));
            var level = Card("alps-seq-insp-level").Q<AlpsValueSlider>();
            Assert.IsFalse(level.showMixedValue, "Both are at 100%.");
            level.value = 40f;
            Assert.AreEqual(40f, Sequence.FindNote(ids[0]).effect.level.value, 1e-4f);
            Assert.AreEqual(40f, Sequence.FindNote(ids[1]).effect.level.value, 1e-4f);

            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(100f, Sequence.FindNote(ids[0]).effect.level.value, 1e-4f, "One undo step for every note.");
            Assert.AreEqual(100f, Sequence.FindNote(ids[1]).effect.level.value, 1e-4f);
            Assert.AreEqual(1f, Sequence.FindNote(ids[1]).lag, 1e-6f);
            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(0.25f, Sequence.FindNote(ids[0]).lag, 1e-6f);
            Assert.AreEqual(0.75f, Sequence.FindNote(ids[1]).lag, 1e-6f);
        }

        [UnityTest]
        public IEnumerator Inspector_SliderDragIsOneStepAndTheLightsFollow()
        {
            yield return OpenOn(Bare());
            var note = Sequence.AddNote(Sequence.tracks[0], AlpsEffectKind.Move, 0f, 4f);
            var id = note.id;
            yield return SelectNotes(id);
            yield return null;

            var slider = Card("alps-seq-insp-pan").Q<AlpsValueSlider>();
            var track = slider.Q<AlpsSliderTrack>();
            var bounds = track.worldBound;
            Assert.Greater(bounds.width, 20f, "The slider is laid out.");
            var revision = AlpsPreviewDriver.Revision;
            Send(EventType.MouseDown, new Vector2(bounds.xMin + bounds.width * 0.6f, bounds.center.y), to: _cards);
            Send(EventType.MouseDrag, new Vector2(bounds.xMin + bounds.width * 0.7f, bounds.center.y), to: _cards);
            Assert.Greater(AlpsPreviewDriver.Revision, revision, "The preview is told while the drag goes on.");
            Assert.IsTrue(Inspector.Dragging);
            Send(EventType.MouseDrag, new Vector2(bounds.xMin + bounds.width * 0.85f, bounds.center.y), to: _cards);
            Send(EventType.MouseUp, new Vector2(bounds.xMin + bounds.width * 0.85f, bounds.center.y), to: _cards);
            Assert.IsFalse(Inspector.Dragging);
            var pan = Sequence.FindNote(id).effect.pan.value;
            Assert.Greater(pan, 90f, "The pan follows the thumb.");

            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(0f, Sequence.FindNote(id).effect.pan.value, 1e-4f, "The whole drag is one step.");
        }

        [UnityTest]
        public IEnumerator Inspector_SpreadFlagsAndMotionTabs()
        {
            yield return OpenOn(Bare());
            var note = Sequence.AddNote(Sequence.tracks[0], AlpsEffectKind.Move, 0f, 4f);
            note.effect.pan.value = 20f;
            var id = note.id;
            yield return SelectNotes(id);

            // S spreads the value from the first fixture to the last, starting both ends at it.
            _cards.Q<AlpsRangeFlag>("alps-seq-insp-flag-s").value = true;
            var pan = Sequence.FindNote(id).effect.pan;
            Assert.AreEqual(AlpsSpreadMode.Spread, pan.mode);
            Assert.AreEqual(20f, pan.first, 1e-6f);
            Assert.AreEqual(20f, pan.second, 1e-6f);
            yield return null;
            Inspector.Rebuild();
            Field<AlpsNumberBox>("alps-seq-insp-spread-second").value = -30f;
            Assert.AreEqual(-30f, Sequence.FindNote(id).effect.pan.second, 1e-6f);

            // Off again, the value is the first end's.
            Inspector.Rebuild();
            _cards.Q<AlpsRangeFlag>("alps-seq-insp-flag-s").value = false;
            pan = Sequence.FindNote(id).effect.pan;
            Assert.AreEqual(AlpsSpreadMode.Same, pan.mode);
            Assert.AreEqual(20f, pan.value, 1e-6f);

            // A swing picked for a note without fades gets half the note each way.
            Inspector.Rebuild();
            Field<AlpsTabControl>("alps-seq-insp-motion").value = (int)AlpsMoveMotion.Swing;
            note = Sequence.FindNote(id);
            Assert.AreEqual(AlpsMoveMotion.Swing, note.effect.moveMotion);
            Assert.AreEqual(2f, note.fadeIn, 1e-6f);
            Assert.AreEqual(2f, note.fadeOut, 1e-6f);
            yield return null;
            Inspector.Rebuild();
            Assert.IsNotNull(Card("alps-seq-insp-blackout"), "The swing's rows show.");
            Assert.IsNotNull(Card("alps-seq-insp-shape"), "With fades, their shape shows.");
        }

        [UnityTest]
        public IEnumerator Inspector_SwingAmountsAndColourOffset_EditSeveralNotes()
        {
            yield return OpenOn(Bare());
            var track = Sequence.tracks[0];
            var moves = new[] { Sequence.AddNote(track, AlpsEffectKind.Move, 0f, 4f), Sequence.AddNote(track, AlpsEffectKind.Move, 4f, 4f) };
            foreach (var move in moves)
            {
                move.effect.moveMotion = AlpsMoveMotion.Swing;
                move.fadeIn = 2f;
                move.fadeOut = 2f;
            }

            moves[0].effect.panSwing.value = 30f;
            moves[1].effect.panSwing.value = 50f;
            var colors = new[] { Sequence.AddNote(track, AlpsEffectKind.Color, 0f, 4f), Sequence.AddNote(track, AlpsEffectKind.Color, 4f, 4f) };
            colors[1].effect.colorOffset = 0.5f;
            var ids = moves.Concat(colors).Select(note => note.id).ToArray();
            yield return SelectNotes(ids);

            // The two swing rows are the pan and tilt rows: a slider, S and 偶奇, a range either side of 0.
            VisualElement Row(string name) => Field<VisualElement>("alps-seq-insp-" + name);
            foreach (var name in new[] { "pan-swing", "tilt-swing" })
            {
                Assert.IsNotNull(Row(name).Q<AlpsRangeFlag>("alps-seq-insp-flag-s"), name + " has S.");
                Assert.IsNotNull(Row(name).Q<AlpsRangeFlag>("alps-seq-insp-flag-oddeven"), name + " has 偶奇.");
                var limit = Row(name).Q<AlpsValueSlider>().Limit;
                Assert.AreEqual(-limit.y, limit.x, 1e-6f, name + " swings either way.");
            }

            var amount = Row("pan-swing").Q<AlpsValueSlider>();
            Assert.IsTrue(amount.showMixedValue, "The amounts differ, so the slider shows a dash.");
            amount.value = -20f;
            Assert.AreEqual(-20f, Sequence.FindNote(ids[0]).effect.panSwing.value, 1e-4f, "A negative amount swings the other way first.");
            Assert.AreEqual(-20f, Sequence.FindNote(ids[1]).effect.panSwing.value, 1e-4f);
            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(30f, Sequence.FindNote(ids[0]).effect.panSwing.value, 1e-4f);
            Assert.AreEqual(50f, Sequence.FindNote(ids[1]).effect.panSwing.value, 1e-4f);

            // 偶奇 on the pan swing: the shown note's amount at both ends of every note.
            Inspector.Rebuild();
            Row("pan-swing").Q<AlpsRangeFlag>("alps-seq-insp-flag-oddeven").value = true;
            foreach (var id in ids.Take(2))
            {
                var swing = Sequence.FindNote(id).effect.panSwing;
                Assert.AreEqual(AlpsSpreadMode.OddEven, swing.mode);
                Assert.AreEqual(30f, swing.first, 1e-6f);
                Assert.AreEqual(30f, swing.second, 1e-6f);
            }

            // The even positions swing the other way: scissors, in one undo step for both notes.
            yield return null;
            Inspector.Rebuild();
            Assert.IsNull(Row("pan-swing").Q<AlpsValueSlider>(), "Odd and even show two numbers instead.");
            Row("pan-swing").Q<AlpsNumberBox>("alps-seq-insp-spread-second").value = -30f;
            foreach (var id in ids.Take(2))
            {
                Assert.AreEqual(30f, Sequence.FindNote(id).effect.panSwing.first, 1e-6f);
                Assert.AreEqual(-30f, Sequence.FindNote(id).effect.panSwing.second, 1e-6f);
            }

            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(30f, Sequence.FindNote(ids[1]).effect.panSwing.second, 1e-6f);

            // S on the tilt swing spreads it, leaving the pan swing as it is.
            Inspector.Rebuild();
            Row("tilt-swing").Q<AlpsRangeFlag>("alps-seq-insp-flag-s").value = true;
            Assert.AreEqual(AlpsSpreadMode.Spread, Sequence.FindNote(ids[0]).effect.tiltSwing.mode);
            Assert.AreEqual(AlpsSpreadMode.Spread, Sequence.FindNote(ids[1]).effect.tiltSwing.mode);
            Assert.AreEqual(AlpsSpreadMode.OddEven, Sequence.FindNote(ids[1]).effect.panSwing.mode);

            // The colour offset: a dash while the notes differ, one value written to both.
            yield return null;
            Inspector.Rebuild();
            var offset = Field<AlpsStepper>("alps-seq-insp-color-offset");
            Assert.IsTrue(offset.showMixedValue);
            Assert.AreEqual(AlpsStrings.Tr("seq.insp.color.offset.tip"), offset.tooltip);
            offset.value = 1f;
            Assert.AreEqual(1f, Sequence.FindNote(ids[2]).effect.colorOffset, 1e-6f);
            Assert.AreEqual(1f, Sequence.FindNote(ids[3]).effect.colorOffset, 1e-6f);
            Assert.AreEqual(AlpsSpreadMode.Spread, Sequence.FindNote(ids[0]).effect.tiltSwing.mode, "Only the value changed is written.");
            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(0f, Sequence.FindNote(ids[2]).effect.colorOffset, 1e-6f);
            Assert.AreEqual(0.5f, Sequence.FindNote(ids[3]).effect.colorOffset, 1e-6f);

            // A random pick has no use for it.
            Inspector.Rebuild();
            Field<VisualElement>("alps-seq-card-effect-color").Q<AlpsTabControl>("alps-seq-insp-motion").value = (int)AlpsColorMotion.Random;
            yield return null;
            Inspector.Rebuild();
            Assert.IsNull(Card("alps-seq-insp-color-offset"));
        }

        [UnityTest]
        public IEnumerator Inspector_StartMovesTheNotesTogetherAndStopsAtTheFirstMoment()
        {
            yield return OpenOn(Bare());
            var track = Sequence.tracks[0];
            var a = Sequence.AddNote(track, AlpsEffectKind.Brightness, 4f, 1f);
            var b = Sequence.AddNote(track, AlpsEffectKind.Brightness, 6f, 1f);
            yield return SelectNotes(a.id, b.id);

            var start = Field<AlpsStepper>("alps-seq-insp-start");
            Assert.AreEqual(5f, start.value, 1e-6f, "Beats count from 1, as the ruler does.");
            start.value = 9f;
            Assert.AreEqual(8f, Sequence.FindNote(a.id).start, 1e-6f);
            Assert.AreEqual(10f, Sequence.FindNote(b.id).start, 1e-6f, "The notes keep their spacing.");

            // Beat 0 one second after the clip's start: the notes cannot go before the clip.
            Sequence.firstBeatSeconds = 1f;
            Inspector.Rebuild();
            Field<AlpsStepper>("alps-seq-insp-start").value = -10f;
            Assert.AreEqual(AlpsSequenceEditing.MinBeat(Sequence), Sequence.FindNote(a.id).start, 1e-4f);
        }

        [UnityTest]
        public IEnumerator EffectCards_CopyPasteAndDelete()
        {
            yield return OpenOn(Bare());
            var track = Sequence.tracks[0];
            var a = Sequence.AddNote(track, AlpsEffectKind.Move, 0f, 2f);
            a.effect.moveMotion = AlpsMoveMotion.Circle;
            a.effect.circleRadius = 33f;
            var b = Sequence.AddNote(track, AlpsEffectKind.Move, 4f, 2f);
            var dim = Sequence.AddNote(track, AlpsEffectKind.Brightness, 4f, 2f);
            yield return SelectNotes(a.id);

            var card = Field<AlpsEffectCard>("alps-seq-card-effect-move");
            Assert.IsFalse(card.PasteAvailable, "Nothing copied yet.");
            card.RequestCopy();
            yield return SelectNotes(b.id);
            card = Field<AlpsEffectCard>("alps-seq-card-effect-move");
            Assert.IsTrue(card.PasteAvailable, "A move's parameters paste onto a move.");
            card.RequestPaste();
            Assert.AreEqual(AlpsMoveMotion.Circle, Sequence.FindNote(b.id).effect.moveMotion);
            Assert.AreEqual(33f, Sequence.FindNote(b.id).effect.circleRadius, 1e-6f);

            yield return SelectNotes(dim.id);
            Assert.IsFalse(Field<AlpsEffectCard>("alps-seq-card-effect-brightness").PasteAvailable, "Not onto another kind.");

            yield return SelectNotes(b.id, dim.id);
            Field<AlpsEffectCard>("alps-seq-card-effect-brightness").RequestDelete();
            Assert.IsNull(Sequence.FindNote(dim.id), "Delete takes the selected notes of that kind.");
            Assert.IsNotNull(Sequence.FindNote(b.id));

            Undo.PerformUndo();
            yield return null;
            Assert.IsNotNull(Sequence.FindNote(dim.id));
        }

        [UnityTest]
        public IEnumerator Catalogs_AddALaneOrANoteOverTheSelection()
        {
            yield return OpenOn(Bare());
            var trackId = Sequence.tracks[0].id;

            // A track with nothing selected: its card, and the lanes it has not got yet.
            _window.State.ClearSelection();
            _window.State.SetRow(trackId, null);
            _window.View.Refresh();
            Inspector.Rebuild();
            Assert.IsNotNull(Card("alps-seq-card-track"));
            Assert.IsNull(Card("alps-seq-catalog-Move"), "It has a move lane.");
            Assert.IsNull(Card("alps-seq-catalog-Laser"), "No laser plays on it.");

            // A rebuild the refresh asked for runs in the next frame, and its layout in the one after.
            yield return null;
            yield return null;
            var cone = Field<VisualElement>("alps-seq-catalog-Cone");
            Send(EventType.MouseDown, cone.worldBound.center, to: _cards);
            Send(EventType.MouseUp, cone.worldBound.center, to: _cards);
            Assert.IsTrue(Sequence.FindTrack(trackId).HasLane(AlpsEffectKind.Cone));

            // Notes selected: a note of another kind over their stretch, counted like them.
            var note = Sequence.AddNote(Sequence.FindTrack(trackId), AlpsEffectKind.Move, 2f, 3f);
            note.lag = 0.5f;
            note.symmetric = true;
            yield return SelectNotes(note.id);
            Assert.IsNull(Card("alps-seq-catalog-Move"), "A move is there already.");
            var color = Field<VisualElement>("alps-seq-catalog-Color");
            Inspector.ScrollIntoView(color);
            yield return null;
            yield return null;
            color = Field<VisualElement>("alps-seq-catalog-Color");
            Send(EventType.MouseDown, color.worldBound.center, to: _cards);
            Send(EventType.MouseUp, color.worldBound.center, to: _cards);
            var added = Sequence.notes.Single(n => n.kind == AlpsEffectKind.Color);
            Assert.AreEqual(2f, added.start, 1e-6f);
            Assert.AreEqual(3f, added.length, 1e-6f);
            Assert.AreEqual(0.5f, added.lag, 1e-6f);
            Assert.IsTrue(added.symmetric);
            Assert.IsTrue(_window.State.IsSelected(added.id), "The new note joins the selection.");
        }

        [UnityTest]
        public IEnumerator TrackCard_MovesTheTrackInTheStack()
        {
            yield return OpenOn(Bare());
            Sequence.AddTrack(AlpsEffectKind.Brightness);
            var first = Sequence.tracks[0].id;
            _window.State.SetRow(first, null);
            _window.View.Refresh();
            Inspector.Rebuild();
            var down = Card("alps-seq-card-track").Query<Button>().ToList().Single(b => b.text == AlpsStrings.Tr("seq.insp.track.down"));
            Press(down);
            Assert.AreEqual(first, Sequence.tracks[1].id, "Down moves it under the next one, where it covers it.");
            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(first, Sequence.tracks[0].id);
        }

        // --- Targets ---

        [UnityTest]
        public IEnumerator Target_UndoBringsThePreviousTargetBack()
        {
            yield return OpenOn(Bare());
            var a = new GameObject("A").AddComponent<AlpsContainer>();
            var b = new GameObject("B").AddComponent<AlpsContainer>();
            _sample.made.Add(a.gameObject);
            _sample.made.Add(b.gameObject);
            var id = Sequence.tracks[0].id;
            _window.View.SetTargetById(id, a);
            _window.View.SetTargetById(id, b);
            Assert.AreSame(b, _window.Document.TargetOf(Sequence.FindTrack(id)));

            Undo.PerformUndo();
            yield return null;
            Assert.AreSame(a, _window.Document.TargetOf(Sequence.FindTrack(id)), "Undo puts the director's reference back, not only the name.");
            Undo.PerformUndo();
            yield return null;
            Assert.IsNull(_window.Document.TargetOf(Sequence.FindTrack(id)));
            Undo.PerformRedo();
            Undo.PerformRedo();
            yield return null;
            Assert.AreSame(b, _window.Document.TargetOf(Sequence.FindTrack(id)));
        }

        [UnityTest]
        public IEnumerator Target_DroppedOnTheLastRowMakesATrack()
        {
            yield return OpenOn(Bare());
            var container = new GameObject("Dropped").AddComponent<AlpsContainer>();
            _sample.made.Add(container.gameObject);
            var lanes = _window.rootVisualElement.Q("alps-seq-lanes");
            var add = _window.rootVisualElement.Q<Button>("alps-seq-add-track");
            var point = new Vector2(lanes.worldBound.x + 100f, add.worldBound.center.y);

            DragAndDrop.PrepareStartDrag();
            DragAndDrop.objectReferences = new Object[] { container.gameObject };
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
            Assert.AreSame(container, _window.Document.TargetOf(Sequence.tracks[1]), "For what was dropped.");
            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(1, Sequence.tracks.Count, "Track and target are one step.");
        }

        // --- Part one's input, driven by events ---

        [UnityTest]
        public IEnumerator Shortcuts_DoNothingWhileATextFieldIsFocused()
        {
            yield return OpenOn(Bare());
            var note = Sequence.AddNote(Sequence.tracks[0], AlpsEffectKind.Move, 0f, 4f);
            note.effect.moveMotion = AlpsMoveMotion.Track;
            _window.State.SetRow(Sequence.tracks[0].id, AlpsEffectKind.Brightness);
            yield return SelectNotes(note.id);
            _window.Seek(AlpsTempoMap.SecondsAt(Sequence, 6.0));

            var tap = typeof(AlpsSequencerWindow).GetMethod("TapShortcut", BindingFlags.Static | BindingFlags.NonPublic);
            var tool = typeof(AlpsSequencerWindow).GetMethod("SelectToolShortcut", BindingFlags.Static | BindingFlags.NonPublic);
            var arguments = new ShortcutArguments { context = _window };
            var steps = new[] { "PreviousFrameShortcut", "NextFrameShortcut", "GoToStartShortcut", "GoToEndShortcut" }
                .Select(name => typeof(AlpsSequencerWindow).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)).ToArray();
            Assert.IsTrue(steps.All(step => step != null), "The transport has its shortcuts.");
            void Step(int index) => steps[index].Invoke(null, new object[] { arguments });

            // The cards are in the Inspector, another window, which the window's shortcuts never
            // reach; in the window itself the tempo box is typed into.
            var text = _window.rootVisualElement.Q<AlpsNumberBox>("alps-seq-bpm");
            text.Q(className: TextField.inputUssClassName).Focus();
            yield return null;
            Assert.IsTrue(_window.View.TypingInText(), "The tempo box has the focus.");
            var count = Sequence.notes.Count;
            tap.Invoke(null, new object[] { arguments });
            tool.Invoke(null, new object[] { arguments });
            Assert.AreEqual(count, Sequence.notes.Count, "T taps nothing while typing.");
            Assert.AreEqual(AlpsSequencerTool.Note, _window.State.Tool, "V picks no tool while typing.");
            var playhead = _window.PlayheadSeconds;
            for (var i = 0; i < steps.Length; i++)
            {
                Step(i);
            }

            Assert.AreEqual(playhead, _window.PlayheadSeconds, 1e-9, ", and . move no playhead while typing, with Shift or without.");

            _window.View.Focus();
            yield return null;
            Assert.IsFalse(_window.View.TypingInText());

            // With the timeline focused they step and jump, and the notes stay selected, in the
            // window and in the Inspector.
            Step(1);
            var on = _window.PlayheadSeconds;
            Assert.Greater(on, playhead, ". steps a frame on.");
            Step(0);
            Assert.Less(_window.PlayheadSeconds, on, ", steps a frame back.");
            Step(3);
            Assert.AreEqual(_window.View.EndSeconds(), _window.PlayheadSeconds, 1e-6, "Shift+. goes to the end.");
            Step(2);
            Assert.AreEqual(0.0, _window.PlayheadSeconds, 1e-9, "Shift+, to the start.");
            yield return null;
            CollectionAssert.AreEquivalent(new[] { note.id }, _window.State.Selection, "The notes stay selected.");
            Assert.AreSame(_window.SelectionObject, Selection.activeObject, "And the Inspector shows them still.");
            _window.Seek(AlpsTempoMap.SecondsAt(Sequence, 6.0));
            tap.Invoke(null, new object[] { arguments });
            Assert.AreEqual(count + 1, Sequence.notes.Count, "With the timeline focused, T taps a note at the playhead.");
            tool.Invoke(null, new object[] { arguments });
            Assert.AreEqual(AlpsSequencerTool.Select, _window.State.Tool);
        }

        [UnityTest]
        public IEnumerator Commands_DeleteAndDuplicateComeAsEditorCommands()
        {
            yield return OpenOn(Bare());
            var note = Sequence.AddNote(Sequence.tracks[0], AlpsEffectKind.Brightness, 1f, 1f);
            yield return SelectNotes(note.id);
            _window.View.Focus();

            using (var evt = ExecuteCommandEvent.GetPooled("Duplicate"))
            {
                evt.target = _window.View;
                _window.View.SendEvent(evt);
            }

            yield return null;
            Assert.AreEqual(2, Sequence.notes.Count);
            using (var evt = ExecuteCommandEvent.GetPooled("SoftDelete"))
            {
                evt.target = _window.View;
                _window.View.SendEvent(evt);
            }

            yield return null;
            Assert.AreEqual(1, Sequence.notes.Count, "The duplicate, which was selected, is deleted.");
        }

        [UnityTest]
        public IEnumerator ContextMenus_OfANoteAndOfATrack()
        {
            yield return OpenOn(Bare());
            var note = Sequence.AddNote(Sequence.tracks[0], AlpsEffectKind.Brightness, 1f, 1f);
            _window.View.Refresh();
            yield return null;

            var point = LanePoint(0, AlpsEffectKind.Brightness, 1.5);
            Send(EventType.MouseDown, point, 1);
            Send(EventType.MouseUp, point, 1);
            Assert.IsTrue(_window.State.IsSelected(note.id), "A right click selects the note under it.");
            MenuItem("seq.menu.duplicate").action();
            Assert.AreEqual(2, Sequence.notes.Count, "Its menu duplicates it.");

            _menus.Clear();
            Send(EventType.MouseDown, point, 1);
            Send(EventType.MouseUp, point, 1);
            _menus.Last().Find(AlpsStrings.Tr("seq.menu.repeat", AlpsStrings.Tr("seq.repeat.times", 4))).action();
            Assert.AreEqual(4f, Sequence.FindNote(note.id).Times, 1e-4f, "Repeat from the menu.");

            _menus.Clear();
            var second = Sequence.AddTrack(AlpsEffectKind.Move).id;
            _window.View.Refresh();
            yield return null;
            var header = _window.rootVisualElement.Q("alps-seq-track-" + second);
            var grip = new Vector2(header.worldBound.xMin + 4f, header.worldBound.center.y);
            Send(EventType.MouseDown, grip, 1);
            Send(EventType.MouseUp, grip, 1);
            MenuItem("seq.menu.moveUp").action();
            Assert.AreEqual(second, Sequence.tracks[0].id, "The track's menu moves it up.");
        }

        [UnityTest]
        public IEnumerator Tracks_ReorderByDraggingTheirHeader()
        {
            yield return OpenOn(Bare());
            Sequence.AddTrack(AlpsEffectKind.Brightness);
            Sequence.AddTrack(AlpsEffectKind.Color);
            _window.View.Refresh();
            yield return null;
            var first = Sequence.tracks[0].id;
            var header = _window.rootVisualElement.Q("alps-seq-track-" + first);
            var last = _window.rootVisualElement.Q<Button>("alps-seq-add-track");
            var from = new Vector2(header.worldBound.xMin + 4f, header.worldBound.center.y);
            Send(EventType.MouseDown, from);
            Send(EventType.MouseDrag, from + new Vector2(0f, 10f));
            Send(EventType.MouseDrag, new Vector2(from.x, last.worldBound.yMin - 2f));
            Send(EventType.MouseUp, new Vector2(from.x, last.worldBound.yMin - 2f));
            yield return null;
            Assert.AreEqual(first, Sequence.tracks[2].id, "Dropped under the last track, it goes last.");
            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(first, Sequence.tracks[0].id, "The drag is one step.");
        }

        // --- Tempo, first beat, audio lane ---

        [UnityTest]
        public IEnumerator AudioLane_MapsSecondsToBeatsThroughTheTempoMap()
        {
            yield return OpenOn(Bare());
            var lane = _window.View.AudioLane;
            Sequence.bpm = 120f;
            Sequence.firstBeatSeconds = 0.5f;
            AlpsTempoMap.SetChange(Sequence, 8f, 60f);
            _window.View.ScrollTo(-1f, 0f);
            var ppb = _window.View.PixelsPerBeat;

            Assert.AreEqual(_window.View.BeatToX(0.0), lane.SecondsToX(0.5), 1e-3f, "The first beat sits at its seconds.");
            Assert.AreEqual(_window.View.BeatToX(-1.0), lane.SecondsToX(0.0), 1e-3f, "Half a second before it is a beat at 120.");
            Assert.AreEqual(_window.View.BeatToX(8.0), lane.SecondsToX(4.5), 1e-3f, "Eight beats at 120 are four seconds.");
            Assert.AreEqual(_window.View.BeatToX(10.0), lane.SecondsToX(6.5), 1e-3f, "After the change a beat is a second.");
            Assert.AreEqual(2f * ppb, lane.SecondsToX(6.5) - lane.SecondsToX(4.5), 1e-3f);
            foreach (var seconds in new[] { 0.0, 0.3, 2.0, 4.5, 5.25, 9.0 })
            {
                Assert.AreEqual(seconds, lane.XToSeconds(lane.SecondsToX(seconds)), 1e-4, "Pixels back to " + seconds + " s.");
            }
        }

        [UnityTest]
        public IEnumerator AudioLane_ShowsAGeneratedClipAndItsVolume()
        {
            yield return OpenOn(Bare());
            var clip = AlpsTestAudio.Clicks(120f, 0.25f, 3f, 2);
            try
            {
                var field = Field<ObjectField>("alps-seq-audio-clip");
                field.value = clip;
                Assert.AreSame(clip, Sequence.referenceAudio, "The clip is the sequence's reference audio.");
                var peaks = AlpsAudioPeaks.For(clip);
                Assert.IsNotNull(peaks, "A clip made in code is read at once.");
                Assert.IsFalse(peaks.coarse);
                Assert.AreEqual(clip.samples, peaks.frames);
                Assert.IsTrue(peaks.Range(0.25, 0.27, out _, out var click));
                Assert.Greater(click, 0.5f, "The first click is where it was made.");
                Assert.IsTrue(peaks.Range(0.1, 0.2, out _, out var quiet));
                Assert.Less(quiet, 0.05f, "Only the hum before it.");

                Assert.AreEqual(AlpsSequence.DefaultReferenceVolume * 100f, Field<AlpsValueSlider>("alps-seq-audio-volume").value, 1e-3f);
                Field<AlpsValueSlider>("alps-seq-audio-volume").value = 60f;
                Assert.AreEqual(0.6f, Sequence.referenceVolume, 1e-5f);
                Undo.PerformUndo();
                yield return null;
                Assert.AreEqual(AlpsSequence.DefaultReferenceVolume, Sequence.referenceVolume, 1e-5f);
                Undo.PerformUndo();
                yield return null;
                Assert.IsNull(Sequence.referenceAudio);
            }
            finally
            {
                Object.DestroyImmediate(clip);
            }
        }

        [UnityTest]
        public IEnumerator AudioLane_ReadsAnImportedClipWhateverItsLoadType()
        {
            yield return OpenOn(Bare());
            var paths = new[]
            {
                "Packages/com.vrchat.worlds/Samples/MidiPlaybackExampleScene/AudioMidiAssets/MidiDemoLoop.mp3",
                "Packages/com.acchosen.vr-stage-lighting/Runtime/Prefabs/Media/Lamp_SludgeBath.mp3",
            };
            var tried = 0;
            foreach (var path in paths)
            {
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                if (clip == null)
                {
                    continue;
                }

                tried++;
                AlpsAudioPeaks.Clear();
                var first = AlpsAudioPeaks.For(clip);
                for (var i = 0; i < 300 && (first == null || first.coarse); i++)
                {
                    yield return null;
                    first = AlpsAudioPeaks.For(clip);
                }

                Assert.IsNotNull(first, clip.loadType + ": the waveform can be read.");
                Assert.IsFalse(first.coarse, clip.loadType + ": every sample, in the end.");
                Assert.AreEqual(clip.length, first.Seconds, 0.1, clip.loadType + ": as long as the clip.");
                Assert.IsTrue(first.Range(0.0, first.Seconds, out _, out var max));
                Assert.Greater(max, 0.01f, "There is sound in it.");
            }

            if (tried == 0)
            {
                Assert.Ignore("The test project has none of the audio clips this reads.");
            }
        }

        [UnityTest]
        public IEnumerator FirstBeatMarker_SlidesTheGridUnderTheMusic()
        {
            yield return OpenOn(Bare());
            var note = Sequence.AddNote(Sequence.tracks[0], AlpsEffectKind.Brightness, 4f, 1f);
            var id = note.id;
            _window.View.ScrollTo(0f, 0f);
            _window.View.Refresh();
            yield return null;
            var lane = _window.View.AudioLane;
            var x = _window.View.BeatToX(2.0);
            var music = lane.XToSeconds(x);

            lane.BeginMarkerDrag();
            lane.DragMarkerTo(x);
            lane.FinishMarkerDrag();
            Assert.AreEqual((float)music, Sequence.firstBeatSeconds, 1e-3f, "The music under the pointer is the first beat now.");
            Assert.AreEqual(x, _window.View.BeatToX(0.0), 0.5f, "Beat 0 stays under the pointer.");
            Assert.AreEqual(music, lane.XToSeconds(x), 1e-3, "And the music with it.");
            Assert.AreEqual(4f, Sequence.FindNote(id).start, 1e-6f, "Notes keep their beats.");

            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(0f, Sequence.firstBeatSeconds, 1e-6f, "The drag is one step.");

            Field<AlpsNumberBox>("alps-seq-first-beat").value = 1.25f;
            Assert.AreEqual(1.25f, Sequence.firstBeatSeconds, 1e-6f, "The toolbar sets it too.");
        }

        [UnityTest]
        public IEnumerator TempoMarkers_AddMoveEditAndDelete()
        {
            yield return OpenOn(Bare());
            Sequence.gridBeats = 1f;
            var note = Sequence.AddNote(Sequence.tracks[0], AlpsEffectKind.Brightness, 6f, 1f);
            var id = note.id;
            _window.View.ScrollTo(0f, 0f);
            _window.View.Refresh();
            yield return null;
            var markers = _window.View.TempoMarkers;

            // The ruler's menu, on the grid.
            markers.ShowRulerMenu(_window.View.BeatToX(4.2), false);
            MenuItem("seq.tempo.add").action();
            Assert.AreEqual(1, Sequence.tempoChanges.Count);
            Assert.AreEqual(4f, Sequence.tempoChanges[0].beat, 1e-6f);
            Assert.AreEqual(120f, Sequence.tempoChanges[0].bpm, 1e-6f, "At the tempo the music has there.");
            Assert.AreEqual(0, markers.Editing, "Its tempo is typed next.");
            markers.Editor.value = 150f;
            Assert.AreEqual(150f, Sequence.tempoChanges[0].bpm, 1e-6f);
            Assert.AreEqual(6f, Sequence.FindNote(id).start, 1e-6f, "Notes keep their beats.");
            Assert.AreEqual(4.0 * 0.5 + 2.0 * 0.4, AlpsTempoMap.SecondsAt(Sequence, 6.0), 1e-6, "The music after it runs faster.");

            _menus.Clear();
            markers.ShowRulerMenu(_window.View.BeatToX(10.0), false);
            MenuItem("seq.tempo.add").action();
            Assert.AreEqual(2, Sequence.tempoChanges.Count);
            Assert.AreEqual(150f, Sequence.tempoChanges[1].bpm, 1e-6f);
            Assert.IsNotNull(markers.MarkerOf(0), "The markers are on the ruler.");

            // Dragged across the other one and back, it stays itself; let go, it is one step.
            Undo.ClearAll();
            markers.BeginDrag(0);
            markers.DragTo(_window.View.BeatToX(10.0), false);
            Assert.AreEqual(1, Sequence.tempoChanges.Count, "On the same beat it takes the other's place for now.");
            markers.DragTo(_window.View.BeatToX(12.3), false);
            Assert.AreEqual(2, Sequence.tempoChanges.Count, "Passed over, the other comes back.");
            Assert.AreEqual(10f, Sequence.tempoChanges[0].beat, 1e-6f);
            Assert.AreEqual(12f, Sequence.tempoChanges[1].beat, 1e-6f, "On the grid.");
            markers.DragTo(_window.View.BeatToX(-3.0), false);
            Assert.AreEqual(1f, Sequence.tempoChanges[0].beat, 1e-6f, "Never onto beat 0 or before it.");
            markers.DragTo(_window.View.BeatToX(8.0), false);
            markers.EndDrag();
            Assert.AreEqual(8f, Sequence.tempoChanges[0].beat, 1e-6f);
            Undo.PerformUndo();
            yield return null;
            Assert.AreEqual(4f, Sequence.tempoChanges[0].beat, 1e-6f, "The drag is one step.");

            // Its own menu deletes it.
            _window.View.Refresh();
            _menus.Clear();
            var marker = markers.MarkerOf(0);
            Send(EventType.MouseDown, marker.worldBound.center, 1);
            Send(EventType.MouseUp, marker.worldBound.center, 1);
            MenuItem("seq.tempo.delete").action();
            Assert.AreEqual(1, Sequence.tempoChanges.Count);
            Assert.AreEqual(10f, Sequence.tempoChanges[0].beat, 1e-6f);
        }

        [UnityTest]
        public IEnumerator ReferenceAudio_FollowsTheShowsTime()
        {
            yield return OpenOn(Bare());
            var clip = AlpsTestAudio.Clicks(120f, 0f, 6f);
            try
            {
                Sequence.referenceAudio = clip;
                Sequence.referenceVolume = 0.4f;
                AlpsReferenceAudio.Follow(Sequence, 2.0);
                var source = AlpsReferenceAudio.Source;
                Assert.IsNotNull(source, "A hidden source plays it.");
                Assert.AreEqual(HideFlags.HideAndDontSave, source.gameObject.hideFlags, "It is never saved into a scene or a build.");
                Assert.AreSame(clip, source.clip);
                Assert.AreEqual(0.4f, source.volume, 1e-6f);
                if (!source.isPlaying)
                {
                    Assert.Ignore("Audio does not play in this batch mode run; the capture checks it with a window.");
                }

                Assert.AreEqual(2.0, source.time, 0.05, "From the show's time.");
                AlpsReferenceAudio.Follow(Sequence, 4.0);
                Assert.AreEqual(4.0, source.time, 0.05, "Put back when it drifts, as after a scrub.");
                AlpsReferenceAudio.Follow(Sequence, -1.0);
                Assert.IsFalse(source.isPlaying, "Nothing before the clip's start.");
                AlpsReferenceAudio.Follow(null, 0.0);
                Assert.IsFalse(source.isPlaying);
            }
            finally
            {
                AlpsReferenceAudio.Stop();
                Object.DestroyImmediate(clip);
            }
        }

        [UnityTest]
        public IEnumerator Cards_PutTheirLabelsAboveTheirControlsInANarrowInspector()
        {
            yield return OpenOn(Bare());
            var note = Sequence.AddNote(Sequence.tracks[0], AlpsEffectKind.Brightness, 0f, 2f);
            yield return SelectNotes(note.id);
            yield return null;
            var lag = Field<AlpsStepper>("alps-seq-insp-lag");
            Assert.IsFalse(Inspector.ClassListContains(AlpsSequencerInspector.NarrowClass), "A card's width keeps the labels beside.");
            Assert.Less(lag.labelElement.worldBound.xMax, lag.Q(className: BaseField<float>.inputUssClassName).worldBound.xMin + 0.5f);

            var narrow = AlpsCardsHost.Open(_window, 280f, 900f);
            try
            {
                for (var i = 0; i < 3; i++)
                {
                    yield return null;
                }

                var cards = narrow.Cards;
                Assert.IsTrue(cards.ClassListContains(AlpsSequencerInspector.NarrowClass), "About the narrowest Inspector puts them above.");
                var narrowLag = narrow.Q<AlpsStepper>("alps-seq-insp-lag");
                var input = narrowLag.Q(className: BaseField<float>.inputUssClassName);
                Assert.LessOrEqual(narrowLag.labelElement.worldBound.yMax, input.worldBound.yMin + 0.5f, "The label is above its stepper.");
                Assert.LessOrEqual(input.worldBound.xMax, cards.worldBound.xMax + 0.5f, "Which fits the card.");
            }
            finally
            {
                narrow.Close();
            }
        }

        [UnityTest]
        public IEnumerator ShowClipInspector_SummarisesAndFindsTheDirector()
        {
            yield return OpenOn(new AlpsSequencerSample());
            var lines = AlpsShowClipEditor.Summary(_sample.Sequence);
            Assert.AreEqual(AlpsStrings.Tr("seq.clip.counts", _sample.Sequence.tracks.Count, _sample.Sequence.notes.Count), lines[0]);
            Assert.AreEqual(AlpsStrings.Tr("seq.clip.noAudio"), lines[3]);
            Assert.AreSame(_sample.director, AlpsShowClipEditor.DirectorOf(_sample.ClipAsset));

            var editor = UnityEditor.Editor.CreateEditor(_sample.ClipAsset);
            try
            {
                Assert.IsInstanceOf<AlpsShowClipEditor>(editor, "The show clip has an inspector of its own.");
            }
            finally
            {
                Object.DestroyImmediate(editor);
            }
        }
    }
}
