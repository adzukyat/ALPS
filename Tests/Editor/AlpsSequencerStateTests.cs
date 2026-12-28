using System.Collections.Generic;
using System.Linq;
using AdzukiSoft.ALPS.Editor;
using NUnit.Framework;
using UnityEngine;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// The commands of the ALPS timeline that work on its selection: what
    /// a new note inherits, placing and tapping, duplicate, copy and paste that keep the spacing,
    /// grouping and ungrouping, the marquee, and the commit that follows every edit.
    /// </summary>
    public class AlpsSequencerStateTests
    {
        private const float Tolerance = 1e-5f;

        private AlpsSequence _sequence;
        private AlpsSequenceTrack _track;
        private AlpsSequencerState _state;

        [SetUp]
        public void SetUp()
        {
            _sequence = new AlpsSequence();
            _track = _sequence.AddTrack();
            _state = new AlpsSequencerState();
        }

        private AlpsNote Note(AlpsEffectKind kind, float start, float length)
        {
            return _sequence.AddNote(_track, kind, start, length);
        }

        // --- Templates and new notes ---

        [Test]
        public void NewNote_TakesTheLastTouchedNotesLengthFadesAndContent()
        {
            var source = Note(AlpsEffectKind.Brightness, 0f, 1.5f);
            source.fadeIn = 0.25f;
            source.fadeOut = 0.5f;
            source.shape = AlpsFadeShape.Push;
            source.lag = 0.125f;
            source.fixtureGroupSize = 2;
            source.order = AlpsOrderMode.Reverse;
            source.symmetric = true;
            source.repeat = 0.5f;
            source.hit = 0.25f;
            source.group = 7;
            source.effect.level = new AlpsSpreadValue(60f);
            _state.Select(new[] { source.id });
            _state.SetTemplate(_sequence);

            var placed = _state.NewNote(_sequence, _track, AlpsEffectKind.Brightness, 8f);
            Assert.AreEqual(0.25f, placed.length, Tolerance, "A looped note gives the length of the note itself.");
            Assert.AreEqual(0.25f, placed.fadeIn, Tolerance);
            Assert.AreEqual(0.5f, placed.fadeOut, Tolerance);
            Assert.AreEqual(AlpsFadeShape.Push, placed.shape);
            Assert.AreEqual(0.125f, placed.lag, Tolerance);
            Assert.AreEqual(2, placed.fixtureGroupSize);
            Assert.AreEqual(AlpsOrderMode.Reverse, placed.order);
            Assert.IsTrue(placed.symmetric);
            Assert.AreEqual(0f, placed.repeat, Tolerance, "Not its repeat.");
            Assert.AreEqual(0, placed.group, "Not its group.");
            Assert.AreEqual(60f, placed.effect.level.value, Tolerance);
            Assert.AreNotSame(source.effect, placed.effect);

            // The new note becomes what the next one takes after.
            placed.effect.level = new AlpsSpreadValue(30f);
            var next = _state.NewNote(_sequence, _track, AlpsEffectKind.Brightness, 12f);
            Assert.AreEqual(30f, next.effect.level.value, Tolerance);
        }

        [Test]
        public void NewNote_WithoutATemplateTakesAfterTheNoteBeforeItOrTheGrid()
        {
            var empty = _state.NewNote(_sequence, _track, AlpsEffectKind.Move, 4f);
            Assert.AreEqual(0.25f, empty.length, Tolerance, "A grid step, when nothing came before.");

            var fresh = new AlpsSequencerState();
            var before = Note(AlpsEffectKind.Cone, 0f, 3f);
            before.effect.width = new AlpsSpreadValue(40f);
            var placed = fresh.NewNote(_sequence, _track, AlpsEffectKind.Cone, 5f);
            Assert.AreEqual(3f, placed.length, Tolerance);
            Assert.AreEqual(40f, placed.effect.width.value, Tolerance);
        }

        [Test]
        public void Template_OutlivesItsNote()
        {
            var source = Note(AlpsEffectKind.Brightness, 0f, 2f);
            source.fadeOut = 1f;
            _state.Select(new[] { source.id });
            _state.SetTemplate(_sequence);
            _state.DeleteSelection(_sequence);
            _state.Commit(_sequence);

            var placed = _state.NewNote(_sequence, _track, AlpsEffectKind.Brightness, 4f);
            Assert.AreEqual(2f, placed.length, Tolerance);
            Assert.AreEqual(1f, placed.fadeOut, Tolerance);
        }

        [Test]
        public void PlaceNote_SnapsToTheGridLineBeforeThePointer()
        {
            var note = _state.PlaceNote(_sequence, _track, AlpsEffectKind.Brightness, 2.37, false);
            Assert.AreEqual(2.25f, note.start, Tolerance);
            var free = _state.PlaceNote(_sequence, _track, AlpsEffectKind.Brightness, 2.37, true);
            Assert.AreEqual(2.37f, free.start, Tolerance);
            Assert.IsTrue(_track.HasLane(AlpsEffectKind.Brightness));
        }

        [Test]
        public void Tap_PlacesANoteOnTheLaneLastTouchedAtThePlayhead()
        {
            Assert.IsNull(_state.Tap(_sequence, 3.4), "Nothing without a lane.");
            _state.SetRow(_track.id, null);
            Assert.IsNull(_state.Tap(_sequence, 3.4), "Nor on a track's own row.");

            var under = Note(AlpsEffectKind.Brightness, 0f, 8f);
            _state.SetRow(_track.id, AlpsEffectKind.Brightness);
            var tapped = _state.Tap(_sequence, 3.4);
            Assert.AreEqual(3.25f, tapped.start, Tolerance);
            CollectionAssert.AreEquivalent(new[] { tapped.id }, _state.Selection);
            Assert.AreEqual(3.25f, under.length, Tolerance, "It covers what it lies over.");
        }

        // --- Duplicate, copy, paste ---

        [Test]
        public void Duplicate_MovesByWholeBeatsAndKeepsTheOffBeat()
        {
            var a = Note(AlpsEffectKind.Brightness, 0.5f, 0.5f);
            var b = Note(AlpsEffectKind.Brightness, 1.75f, 0.5f);
            _state.Select(new[] { a.id, b.id });
            Assert.IsTrue(_state.Duplicate(_sequence));

            // From beat 0 (the first note's beat) to 2.25 rounded up: 2 beats wide.
            var copies = _sequence.notes.Where(n => _state.IsSelected(n.id)).OrderBy(n => n.start).ToList();
            Assert.AreEqual(2, copies.Count);
            Assert.AreEqual(2.5f, copies[0].start, Tolerance);
            Assert.AreEqual(3.75f, copies[1].start, Tolerance);
        }

        [Test]
        public void Duplicate_ByASweptRangeMovesTheRangeAlong()
        {
            var a = Note(AlpsEffectKind.Brightness, 1f, 0.5f);
            _state.Select(new[] { a.id });
            _state.SetRange(1f, 1.75f);
            _state.Duplicate(_sequence);
            var copy = _sequence.notes.Single(n => _state.IsSelected(n.id));
            Assert.AreEqual(1.75f, copy.start, Tolerance);
            Assert.IsTrue(_state.Range.set);
            Assert.AreEqual(1.75f, _state.Range.start, Tolerance);
            Assert.AreEqual(2.5f, _state.Range.end, Tolerance);
            Assert.AreEqual(_state.SelectionKey(), _state.Range.key);
        }

        [Test]
        public void CopyAndPaste_PutTheHeadOfTheRangeAtTheTarget()
        {
            var other = _sequence.AddTrack();
            var a = Note(AlpsEffectKind.Brightness, 4.5f, 0.5f);
            var b = Note(AlpsEffectKind.Move, 5.25f, 1f);
            _state.Select(new[] { a.id, b.id });
            Assert.IsTrue(_state.Copy(_sequence));
            Assert.AreEqual(4f, _state.Clipboard.head, Tolerance);

            Assert.AreEqual(8f, _state.PasteTarget(8.6, false), Tolerance, "A paste snaps to whole beats for a range of whole beats.");
            Assert.IsTrue(_state.Paste(_sequence, 8f, other.id));
            var pasted = _sequence.notes.Where(n => _state.IsSelected(n.id)).OrderBy(n => n.start).ToList();
            Assert.AreEqual(8.5f, pasted[0].start, Tolerance);
            Assert.AreEqual(9.25f, pasted[1].start, Tolerance);
            Assert.IsTrue(pasted.All(n => n.track == other.id), "Notes of one track go to the track pasted on.");
            Assert.IsTrue(other.HasLane(AlpsEffectKind.Brightness) && other.HasLane(AlpsEffectKind.Move));
        }

        [Test]
        public void Paste_KeepsTheTracksOfNotesFromSeveral()
        {
            var other = _sequence.AddTrack();
            var a = Note(AlpsEffectKind.Brightness, 0f, 1f);
            var b = _sequence.AddNote(other, AlpsEffectKind.Brightness, 0f, 1f);
            _state.Select(new[] { a.id, b.id });
            _state.Copy(_sequence);
            _state.Paste(_sequence, 4f, other.id);
            var pasted = _sequence.notes.Where(n => _state.IsSelected(n.id)).ToList();
            CollectionAssert.AreEquivalent(new[] { _track.id, other.id }, pasted.Select(n => n.track));
        }

        [Test]
        public void PlaceCopies_LeavesOutWhatWouldStartBeforeTimeZero()
        {
            var a = Note(AlpsEffectKind.Brightness, 0f, 1f);
            _state.Select(new[] { a.id });
            _state.Copy(_sequence);
            Assert.IsFalse(_state.Paste(_sequence, -2f, null));
            Assert.AreEqual(1, _sequence.notes.Count);
        }

        // --- Groups ---

        [Test]
        public void GroupSelection_ReachesFromTheFirstNoteToTheLast()
        {
            var a = Note(AlpsEffectKind.Move, 0.25f, 1f);
            var b = Note(AlpsEffectKind.Move, 1.25f, 1f);
            var elsewhere = Note(AlpsEffectKind.Brightness, 0f, 1f);
            _state.Select(new[] { a.id, elsewhere.id });
            Assert.IsFalse(_state.CanGroup(_sequence), "Notes group only with notes of their own lane.");
            _state.Select(new[] { a.id });
            Assert.IsFalse(_state.CanGroup(_sequence), "Two at least.");

            _state.Select(new[] { a.id, b.id });
            var group = _state.GroupSelection(_sequence);
            Assert.IsNotNull(group);
            Assert.AreEqual(0.25f, group.start, Tolerance, "From the first note's start, with nothing before it.");
            Assert.AreEqual(2f, group.span, Tolerance, "To the last note's end, with nothing after it.");
            Assert.AreEqual(2f, group.length, Tolerance, "Played once.");
            Assert.AreEqual(a.group, group.id);
            Assert.AreEqual(b.group, group.id);
            Assert.AreSame(group, _state.SelectedGroup(_sequence));
            Assert.IsFalse(_state.CanGroup(_sequence), "Not when they are a group already.");

            Assert.IsTrue(_state.UngroupSelection(_sequence));
            Assert.IsEmpty(_sequence.groups);
            Assert.AreEqual(0, a.group);
        }

        [Test]
        public void GroupSelection_LeavesOutTheSweptRange()
        {
            var a = Note(AlpsEffectKind.Move, 1.5f, 0.5f);
            var b = Note(AlpsEffectKind.Move, 2.5f, 0.25f);
            _state.Select(new[] { a.id, b.id });
            _state.SetRange(0f, 4f);
            var group = _state.GroupSelection(_sequence);
            Assert.AreEqual(1.5f, group.start, Tolerance);
            Assert.AreEqual(1.25f, group.span, Tolerance);
        }

        [Test]
        public void Commit_KeepsATightGroupOnItsNotes()
        {
            var a = Note(AlpsEffectKind.Move, 1f, 1f);
            var b = Note(AlpsEffectKind.Move, 2f, 1f);
            _state.Select(new[] { a.id, b.id });
            var group = _state.GroupSelection(_sequence);
            AlpsSequenceEditing.SetGroupTimes(_sequence, group, 2);
            _state.Commit(_sequence);

            var before = new AlpsSequence(_sequence);
            b.length = 0.5f;
            _state.Commit(_sequence, before);
            Assert.AreEqual(1f, group.start, Tolerance);
            Assert.AreEqual(1.5f, group.span, Tolerance, "Shortening the last note shortens the group.");
            Assert.AreEqual(3f, group.length, Tolerance, "Which still plays twice.");

            before = new AlpsSequence(_sequence);
            a.start = 0.5f;
            a.length = 1.5f;
            _state.Commit(_sequence, before);
            Assert.AreEqual(0.5f, group.start, Tolerance, "Its start follows the first note.");
            Assert.AreEqual(2f, group.span, Tolerance);

            before = new AlpsSequence(_sequence);
            _sequence.RemoveNote(b.id);
            _state.Commit(_sequence, before);
            Assert.AreEqual(1.5f, group.span, Tolerance, "And its end the note that is last now.");
            Assert.IsTrue(_sequence.IsSanitized(), "What the group keeps to is what Sanitize keeps.");
        }

        [Test]
        public void WholeGroups_AreTheGroupsAllOfWhoseNotesAreGiven()
        {
            var a = Note(AlpsEffectKind.Move, 0f, 1f);
            var b = Note(AlpsEffectKind.Move, 1f, 1f);
            _state.Select(new[] { a.id, b.id });
            var group = _state.GroupSelection(_sequence);
            Assert.AreEqual(1, AlpsSequencerState.WholeGroups(_sequence, new[] { a.id, b.id }).Count);
            Assert.AreEqual(0, AlpsSequencerState.WholeGroups(_sequence, new[] { a.id }).Count);
            Assert.AreEqual(group, AlpsSequencerState.WholeGroups(_sequence, new[] { a.id, b.id, 99 })[0]);
        }

        // --- Repeat, speed, split, delete ---

        [Test]
        public void SetRepeat_RepeatsEverySelectedNoteAndCovers()
        {
            var a = Note(AlpsEffectKind.Brightness, 0f, 1f);
            var after = Note(AlpsEffectKind.Brightness, 2f, 1f);
            _state.Select(new[] { a.id });
            Assert.IsTrue(_state.SetRepeat(_sequence, 4));
            Assert.AreEqual(4f, a.length, Tolerance);
            Assert.IsNull(_sequence.FindNote(after.id), "The copies cover what they run over.");

            Assert.IsTrue(_state.SpeedSelection(_sequence, 0.5));
            Assert.AreEqual(0.5f, a.repeat, Tolerance);
            Assert.IsTrue(_state.SetRepeat(_sequence, 1));
            Assert.IsFalse(a.Repeats);
        }

        [Test]
        public void SplitSelection_SelectsTheBacks()
        {
            var a = Note(AlpsEffectKind.Brightness, 0f, 4f);
            _state.Select(new[] { a.id });
            Assert.IsFalse(_state.SplitSelection(_sequence, 6), "A cut outside the note does nothing.");
            Assert.IsTrue(_state.SplitSelection(_sequence, 1));
            var back = _sequence.notes.Single(n => n.id != a.id);
            CollectionAssert.AreEquivalent(new[] { back.id }, _state.Selection);
        }

        // --- Marquee and commit ---

        [Test]
        public void MarqueeHits_TakeTheNotesOfTheRowsSwept()
        {
            var other = _sequence.AddTrack();
            var a = Note(AlpsEffectKind.Brightness, 0f, 1f);
            var b = Note(AlpsEffectKind.Move, 0.5f, 1f);
            var c = Note(AlpsEffectKind.Brightness, 3f, 1f);
            var d = _sequence.AddNote(other, AlpsEffectKind.Brightness, 0f, 1f);

            var lane = new[] { new AlpsSequencerState.Row { track = _track.id, lane = true, kind = AlpsEffectKind.Brightness } };
            CollectionAssert.AreEquivalent(new[] { a.id }, AlpsSequencerState.MarqueeHits(_sequence, lane, 0, 2, null));
            var trackRow = new[] { new AlpsSequencerState.Row { track = _track.id } };
            CollectionAssert.AreEquivalent(new[] { a.id, b.id }, AlpsSequencerState.MarqueeHits(_sequence, trackRow, 0, 2, null));
            CollectionAssert.AreEquivalent(new[] { a.id, d.id }, AlpsSequencerState.MarqueeHits(_sequence, lane, 0, 1, new[] { d.id }));
            CollectionAssert.IsEmpty(AlpsSequencerState.MarqueeHits(_sequence, lane, 1, 3, null), "Touching is not overlapping.");
            Assert.IsNotNull(c);
        }

        [Test]
        public void Commit_FitsFadesAndKeepsTheSelectionToWhatExists()
        {
            var a = Note(AlpsEffectKind.Brightness, 0f, 1f);
            a.fadeIn = 1f;
            a.fadeOut = 1f;
            _state.Select(new[] { a.id, 999 });
            _state.SetRow(_track.id, AlpsEffectKind.Laser);
            _state.Commit(_sequence);
            Assert.AreEqual(0.5f, a.fadeIn, Tolerance, "A note shorter than its fades keeps them meeting.");
            Assert.AreEqual(0.5f, a.fadeOut, Tolerance);
            CollectionAssert.AreEquivalent(new[] { a.id }, _state.Selection);
            Assert.IsFalse(_state.ActiveRow.IsSet, "A lane the track does not have is no row.");
        }

        [Test]
        public void Commit_ResolvesAndCoversWhatTheInspectorAskedFor()
        {
            var a = Note(AlpsEffectKind.Brightness, 0f, 4f);
            var b = Note(AlpsEffectKind.Brightness, 1f, 1f);
            _state.Select(new[] { b.id });
            _state.ResolveSelectionOnCommit();
            _state.Commit(_sequence);
            Assert.AreEqual(1f, a.length, Tolerance);
            Assert.AreEqual(3, _sequence.notes.Count);
        }

        [Test]
        public void State_SurvivesSerialization()
        {
            var a = Note(AlpsEffectKind.Brightness, 0f, 1f);
            _state.Select(new[] { a.id });
            _state.SetRow(_track.id, AlpsEffectKind.Brightness);
            _state.Tool = AlpsSequencerTool.Select;
            _state.Copy(_sequence);
            var json = JsonUtility.ToJson(_state);
            var back = JsonUtility.FromJson<AlpsSequencerState>(json);
            CollectionAssert.AreEquivalent(new[] { a.id }, back.Selection);
            Assert.AreEqual(_track.id, back.ActiveRow.track);
            Assert.AreEqual(AlpsSequencerTool.Select, back.Tool);
            Assert.IsTrue(back.HasClip);
        }

        [Test]
        public void SelectionChanged_IsRaisedForTheInspector()
        {
            var count = 0;
            _state.SelectionChanged += () => count++;
            var a = Note(AlpsEffectKind.Brightness, 0f, 1f);
            _state.Select(new[] { a.id });
            _state.SetRow(_track.id, AlpsEffectKind.Brightness);
            _state.ClearSelection();
            Assert.AreEqual(3, count);
        }
    }
}
