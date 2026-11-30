using System.Collections.Generic;
using System.Linq;
using AdzukiSoft.ALPS.Editor;
using NUnit.Framework;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// The editing operations of the ALPS timeline on their own: lengths, repeats, the interval and the speed; fades that
    /// fit and never cross; the handles and what dragging them sets; what placing a note over
    /// others does; splits that keep the rhythm; groups, their copies and what covers them.
    /// </summary>
    public class AlpsSequenceEditingTests
    {
        private const float Tolerance = 1e-5f;

        private static AlpsSequence Sequence(out AlpsSequenceTrack track)
        {
            var sequence = new AlpsSequence();
            track = sequence.AddTrack();
            return sequence;
        }

        private static AlpsNote Note(AlpsSequence sequence, AlpsSequenceTrack track, AlpsEffectKind kind, float start, float length)
        {
            return sequence.AddNote(track, kind, start, length);
        }

        private static AlpsNote Lone(AlpsEffectKind kind, float start, float length)
        {
            return new AlpsNote { id = 1, track = 1, kind = kind, start = start, length = length };
        }

        // --- Numbers ---

        [Test]
        public void Rounding_GoesUpOnHalves()
        {
            Assert.AreEqual(0.003f, AlpsSequenceEditing.Rnd(0.0025), Tolerance);
            Assert.AreEqual(-0.002f, AlpsSequenceEditing.Rnd(-0.0025), Tolerance);
            Assert.AreEqual(1.234568f, AlpsSequenceEditing.R6(1.2345675), 1e-6f);
            Assert.AreEqual(3.0, AlpsSequenceEditing.Snap(2.88, 0.25f, false), 1e-9);
            Assert.AreEqual(2.88, AlpsSequenceEditing.Snap(2.88, 0.25f, true), 1e-9);
        }

        [Test]
        public void Hash_KeepsItsValues()
        {
            // Pinned: the shader computes the same integer hash, and the random picks of every
            // saved show (colours, random lights, random moves) follow it, so a change to the
            // hash would change them all.
            Assert.AreEqual(0.12458176747895777, AlpsSequenceEditing.Hash(0, 0, 0), 1e-15);
            Assert.AreEqual(0.74258779967203736, AlpsSequenceEditing.Hash(1, 2, 3), 1e-15);
            Assert.AreEqual(0.26453210576437414, AlpsSequenceEditing.Hash(7, -5, 1234), 1e-15);
            Assert.AreEqual(0.77624811558052897, AlpsSequenceEditing.Hash(0, 3, 11), 1e-15);
            Assert.AreEqual(0.16240120166912675, AlpsSequenceEditing.Hash(-1, -1, -1), 1e-15);
        }

        [Test]
        public void MinBeat_IsTheBeatOfSequenceTimeZero()
        {
            var sequence = new AlpsSequence { bpm = 120f, firstBeatSeconds = 1f };
            Assert.AreEqual(-2f, AlpsSequenceEditing.MinBeat(sequence), Tolerance);

            // Placed before it, a note starts on the first grid line from it.
            Assert.AreEqual(-2f, AlpsSequenceEditing.PlaceBeat(sequence, -5.0, false), Tolerance);
            Assert.AreEqual(-1.75f, AlpsSequenceEditing.PlaceBeat(sequence, -1.6, false), Tolerance);

            sequence.firstBeatSeconds = 0.1f;
            Assert.AreEqual(-0.2f, AlpsSequenceEditing.MinBeat(sequence), Tolerance);
            Assert.AreEqual(0f, AlpsSequenceEditing.PlaceBeat(sequence, -1.0, false), Tolerance);
            Assert.AreEqual(-0.2f, AlpsSequenceEditing.PlaceBeat(sequence, -1.0, true), Tolerance);

            // There is no timeline length: a note goes as far right as one likes.
            Assert.AreEqual(4096f, AlpsSequenceEditing.PlaceBeat(sequence, 4096.1, false), Tolerance);
        }

        // --- Times, hit length, spacing, speed ---

        [Test]
        public void SetTimes_RepeatsTheNotesOwnLengthEndToEnd()
        {
            var note = Lone(AlpsEffectKind.Move, 0f, 2f);
            AlpsSequenceEditing.SetTimes(note, 4);
            Assert.AreEqual(2f, note.repeat, Tolerance);
            Assert.AreEqual(0f, note.hit, Tolerance);
            Assert.AreEqual(8f, note.length, Tolerance);
            Assert.AreEqual(4f, note.Times, Tolerance);

            AlpsSequenceEditing.SetTimes(note, 2.5);
            Assert.AreEqual(5f, note.length, Tolerance, "A last copy may be cut short.");

            // While a drag goes on, one time keeps the interval; let go, it stops repeating.
            AlpsSequenceEditing.SetTimes(note, 1, true);
            Assert.AreEqual(2f, note.repeat, Tolerance);
            Assert.AreEqual(2f, note.length, Tolerance);
            AlpsSequenceEditing.SetTimes(note, 1);
            Assert.AreEqual(0f, note.repeat, Tolerance);
            Assert.AreEqual(2f, note.length, Tolerance);

            // Once does nothing to a note that does not repeat.
            AlpsSequenceEditing.SetTimes(note, 0.5);
            Assert.AreEqual(2f, note.length, Tolerance);
        }

        [Test]
        public void SetTimes_KeepsTheBackOfASplitNoteRepeating()
        {
            var note = Lone(AlpsEffectKind.Brightness, 1.5f, 2.5f);
            note.repeat = 1f;
            note.clipIn = 0.5f;
            AlpsSequenceEditing.SetTimes(note, 1);
            Assert.AreEqual(1f, note.repeat, Tolerance, "It has no note of its own to go back to.");
            Assert.AreEqual(1f, note.length, Tolerance);
        }

        [Test]
        public void SetHitLength_TakesTheCopiesAlongWhileTheyLieEndToEnd()
        {
            var note = Lone(AlpsEffectKind.Move, 0f, 8f);
            note.repeat = 2f;
            AlpsSequenceEditing.SetHitLength(note, 1);
            Assert.AreEqual(1f, note.repeat, Tolerance);
            Assert.AreEqual(4f, note.length, Tolerance, "It keeps how many times it plays.");

            note.hit = 0.5f;
            AlpsSequenceEditing.SetHitLength(note, 0.75);
            Assert.AreEqual(0.75f, note.hit, Tolerance);
            Assert.AreEqual(1f, note.repeat, Tolerance, "With a gap only the note's own length changes.");
            Assert.AreEqual(4f, note.length, Tolerance);

            AlpsSequenceEditing.SetHitLength(note, 100);
            Assert.AreEqual(16f, note.hit, Tolerance, "A hit runs on over 16 intervals at most.");
        }

        [Test]
        public void SetSpacing_KeepsTheTimesAndTheNotesLength()
        {
            var note = Lone(AlpsEffectKind.Move, 0f, 8f);
            note.repeat = 2f;
            AlpsSequenceEditing.SetSpacing(note, 3);
            Assert.AreEqual(3f, note.repeat, Tolerance);
            Assert.AreEqual(2f, note.hit, Tolerance);
            Assert.AreEqual(12f, note.length, Tolerance);

            AlpsSequenceEditing.SetSpacing(note, 2);
            Assert.AreEqual(0f, note.hit, Tolerance, "Back end to end, the hit is the interval again.");
            Assert.AreEqual(8f, note.length, Tolerance);

            AlpsSequenceEditing.SetSpacing(note, 1);
            Assert.AreEqual(2f, note.hit, Tolerance, "A hit longer than its interval overlaps the copies.");
            Assert.AreEqual(4f, note.length, Tolerance);
        }

        [Test]
        public void SpeedBy_ScalesTheRhythmButNotTheLength()
        {
            var note = Lone(AlpsEffectKind.Move, 0f, 8f);
            note.repeat = 2f;
            note.hit = 1f;
            note.lag = 0.5f;
            note.fadeIn = 0.5f;
            note.fadeOut = 0.25f;
            note.clipIn = 1f;
            note.effect.blackoutFadeIn = 0.5f;
            note.effect.blackoutFadeOut = 1f;
            AlpsSequenceEditing.SpeedBy(note, 0.5);
            Assert.AreEqual(1f, note.repeat, Tolerance);
            Assert.AreEqual(0.5f, note.hit, Tolerance);
            Assert.AreEqual(0.25f, note.lag, Tolerance);
            Assert.AreEqual(0.25f, note.fadeIn, Tolerance);
            Assert.AreEqual(0.125f, note.fadeOut, Tolerance);
            Assert.AreEqual(0.5f, note.clipIn, Tolerance);
            Assert.AreEqual(0.25f, note.effect.blackoutFadeIn, Tolerance);
            Assert.AreEqual(0.5f, note.effect.blackoutFadeOut, Tolerance);
            Assert.AreEqual(8f, note.length, Tolerance);
            Assert.AreEqual(8f, note.Times, Tolerance, "Twice as fast holds twice as many hits.");

            var still = Lone(AlpsEffectKind.Move, 0f, 4f);
            AlpsSequenceEditing.SpeedBy(still, 0.5);
            Assert.AreEqual(4f, still.length, Tolerance, "A note that does not repeat has no speed.");
        }

        // --- Fades ---

        [Test]
        public void KeepFades_StopsTheFadeMovedWhereTheOtherBegins()
        {
            var note = Lone(AlpsEffectKind.Brightness, 0f, 4f);
            note.fadeOut = 2f;
            note.fadeIn = 3f;
            AlpsSequenceEditing.KeepFades(note, true);
            Assert.AreEqual(2f, note.fadeIn, Tolerance);
            note.fadeOut = 3.5f;
            AlpsSequenceEditing.KeepFades(note, false);
            Assert.AreEqual(2f, note.fadeOut, Tolerance);

            // A fixed move has no fade out, so its fade in may take the whole note.
            var move = Lone(AlpsEffectKind.Move, 0f, 4f);
            move.fadeOut = 3f;
            move.fadeIn = 5f;
            AlpsSequenceEditing.KeepFades(move, true);
            Assert.AreEqual(4f, move.fadeIn, Tolerance);

            // A repeating note's fades share one hit.
            var repeating = Lone(AlpsEffectKind.Brightness, 0f, 8f);
            repeating.repeat = 2f;
            repeating.fadeIn = 3f;
            AlpsSequenceEditing.KeepFades(repeating, true);
            Assert.AreEqual(2f, repeating.fadeIn, Tolerance);
        }

        [Test]
        public void TwoFades_GivesASwingWithoutFadesHalfItsLengthEach()
        {
            var swing = Lone(AlpsEffectKind.Move, 0f, 3f);
            swing.effect.moveMotion = AlpsMoveMotion.Swing;
            var fixedMove = Lone(AlpsEffectKind.Move, 0f, 3f);
            var faded = Lone(AlpsEffectKind.Cone, 0f, 3f);
            faded.effect.coneMotion = AlpsConeMotion.Sway;
            faded.fadeIn = 0.5f;
            AlpsSequenceEditing.TwoFades(new[] { swing, fixedMove, faded }, 0.25f);
            Assert.AreEqual(1.5f, swing.fadeIn, Tolerance);
            Assert.AreEqual(1.5f, swing.fadeOut, Tolerance);
            Assert.AreEqual(0f, fixedMove.fadeIn, Tolerance);
            Assert.AreEqual(0.5f, faded.fadeIn, Tolerance, "A note with a fade keeps its fades.");
            Assert.AreEqual(0f, faded.fadeOut, Tolerance);

            var shortSwing = Lone(AlpsEffectKind.Move, 0f, 0.1f);
            shortSwing.effect.moveMotion = AlpsMoveMotion.Swing;
            AlpsSequenceEditing.TwoFades(new[] { shortSwing }, 0.25f);
            Assert.AreEqual(0.05f, shortSwing.fadeIn, Tolerance, "Never more than half the note.");
        }

        // --- Handles ---

        [Test]
        public void HandleValue_SnapsFadesToTheHalfGridAndTheRestToTheGrid()
        {
            var note = Lone(AlpsEffectKind.Brightness, 2f, 4f);
            Assert.AreEqual(0.25, AlpsSequenceEditing.HandleValue(AlpsHandleRole.FadeIn, note, 2.3, 0.25f, false), 1e-9);
            Assert.AreEqual(0.3, AlpsSequenceEditing.HandleValue(AlpsHandleRole.FadeIn, note, 2.3, 0.25f, true), 1e-6);
            Assert.AreEqual(0.875, AlpsSequenceEditing.HandleValue(AlpsHandleRole.FadeOut, note, 5.1, 0.25f, false), 1e-9);
            Assert.AreEqual(2.0, AlpsSequenceEditing.HandleValue(AlpsHandleRole.Loop, note, 10.1, 0.25f, false), 1e-9, "Loop gives how many times.");

            var repeating = Lone(AlpsEffectKind.Brightness, 0f, 4f);
            repeating.repeat = 1f;
            Assert.AreEqual(2.5, AlpsSequenceEditing.HandleValue(AlpsHandleRole.Loop, repeating, 2.4, 0.25f, false), 1e-9);
            Assert.AreEqual(0.5, AlpsSequenceEditing.HandleValue(AlpsHandleRole.Hit, repeating, 0.55, 0.25f, false), 1e-9);
            Assert.AreEqual(0.25, AlpsSequenceEditing.HandleValue(AlpsHandleRole.Hit, repeating, 0.01, 0.25f, false), 1e-9, "At least the grid.");
            Assert.AreEqual(0.02, AlpsSequenceEditing.HandleValue(AlpsHandleRole.Hit, repeating, 0.001, 0.25f, true), 1e-6, "At least .02 with Alt.");
        }

        [Test]
        public void SetHandle_FadesNeverCross()
        {
            var note = Lone(AlpsEffectKind.Brightness, 0f, 4f);
            note.fadeOut = 1f;
            AlpsSequenceEditing.SetHandle(AlpsHandleRole.FadeIn, note, 3.5);
            Assert.AreEqual(3f, note.fadeIn, Tolerance);
            AlpsSequenceEditing.SetHandle(AlpsHandleRole.FadeOut, note, 2);
            Assert.AreEqual(1f, note.fadeOut, Tolerance);
            AlpsSequenceEditing.SetHandle(AlpsHandleRole.FadeIn, note, -1);
            Assert.AreEqual(0f, note.fadeIn, Tolerance);

            AlpsSequenceEditing.SetHandle(AlpsHandleRole.Loop, note, 3);
            Assert.AreEqual(4f, note.repeat, Tolerance);
            Assert.AreEqual(12f, note.length, Tolerance);
            AlpsSequenceEditing.SetHandle(AlpsHandleRole.Hit, note, 2);
            Assert.AreEqual(2f, note.repeat, Tolerance);
            Assert.AreEqual(6f, note.length, Tolerance);
        }

        [Test]
        public void HitsOf_ListsTheCopiesAndThoseCarriedIntoASplitPiece()
        {
            var repeating = Lone(AlpsEffectKind.Brightness, 0f, 4f);
            repeating.repeat = 1f;
            CollectionAssert.AreEqual(new[] { 0f, 1f, 2f, 3f }, AlpsSequenceEditing.HitsOf(repeating).Select(h => h.at));

            var back = Lone(AlpsEffectKind.Brightness, 1.5f, 2.5f);
            back.repeat = 1f;
            back.clipIn = 0.5f;
            var hits = AlpsSequenceEditing.HitsOf(back);
            CollectionAssert.AreEqual(new[] { -0.5f, 0.5f, 1.5f }, hits.Select(h => h.at));
            CollectionAssert.AreEqual(new[] { -1, 0, 1 }, hits.Select(h => h.index));

            Assert.AreEqual(1, AlpsSequenceEditing.HitsOf(Lone(AlpsEffectKind.Move, 0f, 3f)).Count);
        }

        [Test]
        public void HandlesOf_ShowsWhatEachNoteCanBeDraggedBy()
        {
            var light = Lone(AlpsEffectKind.Brightness, 0f, 4f);
            light.fadeIn = 1f;
            light.fadeOut = 1f;
            var handles = AlpsSequenceEditing.HandlesOf(light);
            CollectionAssert.AreEqual(new[] { AlpsHandleRole.FadeIn, AlpsHandleRole.FadeOut, AlpsHandleRole.Loop }, handles.Select(h => h.role));
            CollectionAssert.AreEqual(new[] { 1f, 3f, 4f }, handles.Select(h => h.beat));

            // A fixed move does not fade out; a repeating note gets the hit length handle.
            var move = Lone(AlpsEffectKind.Move, 0f, 4f);
            move.repeat = 1f;
            handles = AlpsSequenceEditing.HandlesOf(move);
            CollectionAssert.AreEqual(new[] { AlpsHandleRole.FadeIn, AlpsHandleRole.Hit, AlpsHandleRole.Loop }, handles.Select(h => h.role));
            CollectionAssert.AreEqual(new[] { 0f, 1f, 1f }, handles.Select(h => h.beat));

            // The back of a split note has no note of its own to loop.
            var back = Lone(AlpsEffectKind.Brightness, 1.5f, 2.5f);
            back.repeat = 1f;
            back.clipIn = 0.5f;
            Assert.IsFalse(AlpsSequenceEditing.HandlesOf(back).Any(h => h.role == AlpsHandleRole.Loop));

            // A gobo changes at once.
            Assert.IsFalse(AlpsSequenceEditing.HandlesOf(Lone(AlpsEffectKind.Gobo, 0f, 2f)).Any(h => h.IsDiamond));
        }

        [Test]
        public void SlotsOf_CountsGroupsOfFixturesAndFoldsASymmetricOrder()
        {
            var note = Lone(AlpsEffectKind.Move, 0f, 1f);
            Assert.AreEqual(8, AlpsSequenceEditing.SlotsOf(note, 8));
            note.symmetric = true;
            Assert.AreEqual(4, AlpsSequenceEditing.SlotsOf(note, 8));
            note.fixtureGroupSize = 3;
            Assert.AreEqual(2, AlpsSequenceEditing.SlotsOf(note, 8));
            note.symmetric = false;
            Assert.AreEqual(3, AlpsSequenceEditing.SlotsOf(note, 8));
            Assert.AreEqual(1, AlpsSequenceEditing.SlotsOf(note, 0));
        }

        // --- Covering and splitting ---

        [Test]
        public void Pieces_AreWhatACoverLeaves()
        {
            Assert.AreEqual(2, AlpsSequenceEditing.Pieces(0, 4, 1, 2).Count);
            Assert.AreEqual(1, AlpsSequenceEditing.Pieces(0, 4, 2, 5).Count);
            Assert.AreEqual(0, AlpsSequenceEditing.Pieces(1, 2, 0, 4).Count);
        }

        [Test]
        public void Resolve_CutsWhatAPlacedNoteLiesOver()
        {
            var sequence = Sequence(out var track);
            var under = Note(sequence, track, AlpsEffectKind.Brightness, 0f, 4f);
            under.fadeIn = 0.5f;
            under.fadeOut = 0.5f;
            var other = Note(sequence, track, AlpsEffectKind.Move, 0f, 4f);
            var over = Note(sequence, track, AlpsEffectKind.Brightness, 1f, 1f);
            AlpsSequenceEditing.Resolve(sequence, new HashSet<int> { over.id });

            Assert.AreEqual(0f, under.start, Tolerance);
            Assert.AreEqual(1f, under.length, Tolerance);
            Assert.AreEqual(0f, under.fadeOut, Tolerance, "A note that does not repeat stops fading at a cut.");
            var tail = sequence.notes.Single(n => n.kind == AlpsEffectKind.Brightness && n.start == 2f);
            Assert.AreEqual(2f, tail.length, Tolerance);
            Assert.AreEqual(0f, tail.fadeIn, Tolerance);
            Assert.AreEqual(0.5f, tail.fadeOut, Tolerance);
            Assert.AreNotEqual(under.id, tail.id);
            Assert.AreEqual(4f, other.length, Tolerance, "Another lane is left alone.");

            // A note lying wholly under another goes.
            var hidden = Note(sequence, track, AlpsEffectKind.Brightness, 1.25f, 0.5f);
            var cover = Note(sequence, track, AlpsEffectKind.Brightness, 0.5f, 2f);
            AlpsSequenceEditing.Resolve(sequence, new HashSet<int> { cover.id });
            Assert.IsNull(sequence.FindNote(hidden.id));
            Assert.IsNull(sequence.FindNote(over.id));
        }

        [Test]
        public void Resolve_KeepsTheRhythmOfARepeatingNoteItCuts()
        {
            var sequence = Sequence(out var track);
            var under = Note(sequence, track, AlpsEffectKind.Brightness, 0f, 4f);
            under.repeat = 1f;
            under.fadeOut = 0.25f;
            var over = Note(sequence, track, AlpsEffectKind.Brightness, 1.5f, 0.75f);
            AlpsSequenceEditing.Resolve(sequence, new HashSet<int> { over.id });

            Assert.AreEqual(1.5f, under.length, Tolerance);
            Assert.AreEqual(0.25f, under.fadeOut, Tolerance, "A repeating note keeps its hits' fades.");
            var tail = sequence.notes.Single(n => n.start == 2.25f);
            Assert.AreEqual(1.75f, tail.length, Tolerance);
            Assert.AreEqual(0.25f, tail.clipIn, Tolerance, "The tail goes on a quarter into its interval.");
            Assert.AreEqual(0.75f, tail.FirstHit, Tolerance, "Its first whole hit is on beat 3, where it was.");
        }

        [Test]
        public void KeepRhythm_KeepsAWholeIntervalForACutOnAHit()
        {
            var piece = Lone(AlpsEffectKind.Brightness, 2f, 2f);
            piece.repeat = 1f;
            AlpsSequenceEditing.KeepRhythm(piece, 0, 0);
            Assert.AreEqual(1f, piece.clipIn, Tolerance);
            piece.start = 2.5f;
            AlpsSequenceEditing.KeepRhythm(piece, 0, 0);
            Assert.AreEqual(0.5f, piece.clipIn, Tolerance);
            piece.start = 2.5f;
            AlpsSequenceEditing.KeepRhythm(piece, 0, 0.25);
            Assert.AreEqual(0.75f, piece.clipIn, Tolerance, "A piece of a piece goes on from where that one stood.");
        }

        [Test]
        public void Split_GoesOnFromWhereTheFrontStopped()
        {
            var sequence = Sequence(out var track);
            var plain = Note(sequence, track, AlpsEffectKind.Brightness, 0f, 4f);
            plain.fadeIn = 1f;
            plain.fadeOut = 1f;
            var repeating = Note(sequence, track, AlpsEffectKind.Move, 0f, 4f);
            repeating.repeat = 1f;
            var outside = Note(sequence, track, AlpsEffectKind.Cone, 2f, 1f);
            var backs = AlpsSequenceEditing.Split(sequence, new[] { plain, repeating, outside }, 1.5);

            Assert.AreEqual(2, backs.Count, "A note the cut misses stays whole.");
            Assert.AreEqual(1.5f, plain.length, Tolerance);
            Assert.AreEqual(0f, plain.fadeOut, Tolerance);
            var plainBack = backs.Single(n => n.kind == AlpsEffectKind.Brightness);
            Assert.AreEqual(1.5f, plainBack.start, Tolerance);
            Assert.AreEqual(2.5f, plainBack.length, Tolerance);
            Assert.AreEqual(0f, plainBack.fadeIn, Tolerance);
            Assert.AreEqual(1f, plainBack.fadeOut, Tolerance);
            var repeatBack = backs.Single(n => n.kind == AlpsEffectKind.Move);
            Assert.AreEqual(0.5f, repeatBack.clipIn, Tolerance);
            Assert.AreEqual(1.5f, repeating.length, Tolerance);
        }

        // --- Groups ---

        private static AlpsSequence Grouped(out AlpsSequenceTrack track, out AlpsNoteGroup group)
        {
            var sequence = Sequence(out track);
            group = sequence.AddGroup(0f, 2f, 8f);
            Note(sequence, track, AlpsEffectKind.Move, 0f, 1f).group = group.id;
            Note(sequence, track, AlpsEffectKind.Move, 1f, 1f).group = group.id;
            return sequence;
        }

        [Test]
        public void GroupOf_ReachesOverItsNotesWhereverTheyAre()
        {
            var sequence = Grouped(out var track, out var group);
            var span = AlpsSequenceEditing.GroupOf(sequence, group);
            Assert.AreEqual(0f, span.start, Tolerance);
            Assert.AreEqual(2f, span.span, Tolerance);
            Assert.AreEqual(4f, span.rounds, Tolerance);
            Assert.AreEqual(8f, span.length, Tolerance);
            Assert.AreEqual(2f, span.reach, Tolerance);

            sequence.MembersOf(group.id)[1].length = 2f;
            span = AlpsSequenceEditing.GroupOf(sequence, group);
            Assert.AreEqual(3f, span.span, Tolerance, "A round never ends before its notes.");
            Assert.AreEqual(12f, span.length, Tolerance, "It keeps how many times it plays.");

            Assert.IsNull(AlpsSequenceEditing.GroupOf(sequence, sequence.AddGroup(0f, 1f, 1f)), "A group without notes is none.");
        }

        [Test]
        public void GroupCopies_PlayEveryRoundUnlessANoteCoversThem()
        {
            var sequence = Grouped(out var track, out var group);
            var copies = AlpsSequenceEditing.GroupCopies(sequence);
            CollectionAssert.AreEqual(new[] { 2f, 3f, 4f, 5f, 6f, 7f }, copies.Select(c => c.note.start).OrderBy(s => s));
            Assert.IsTrue(copies.All(c => c.note.group == group.id));
            Assert.AreEqual(3, copies.Max(c => c.round));

            // A note of the lane placed over copies covers them; another lane does not.
            Note(sequence, track, AlpsEffectKind.Move, 5.5f, 2.5f);
            Note(sequence, track, AlpsEffectKind.Brightness, 2f, 2f);
            copies = AlpsSequenceEditing.GroupCopies(sequence);
            CollectionAssert.AreEqual(new[] { 2f, 3f, 4f, 5f }, copies.Select(c => c.note.start).OrderBy(s => s));
            Assert.AreEqual(0.5f, copies.Single(c => c.note.start == 5f).note.length, Tolerance);
        }

        [Test]
        public void SetGroupTimesAndSpan_KeepTheRoundsInStep()
        {
            var sequence = Grouped(out var track, out var group);
            AlpsSequenceEditing.SetGroupTimes(sequence, group, 2);
            Assert.AreEqual(4f, group.length, Tolerance);
            AlpsSequenceEditing.SetGroupTimes(sequence, group, 0.5);
            Assert.AreEqual(2f, group.length, Tolerance, "Once is the group's own round.");

            AlpsSequenceEditing.SetGroupTimes(sequence, group, 4);
            AlpsSequenceEditing.SetGroupSpan(sequence, group, 3);
            Assert.AreEqual(3f, group.span, Tolerance);
            Assert.AreEqual(12f, group.length, Tolerance);
            AlpsSequenceEditing.SetGroupSpan(sequence, group, 1);
            Assert.AreEqual(2f, group.span, Tolerance, "Never shorter than its notes reach.");

            AlpsSequenceEditing.SetGroupLength(sequence, group, 5);
            Assert.AreEqual(5f, group.length, Tolerance);
            AlpsSequenceEditing.SetGroupLength(sequence, group, 1);
            Assert.AreEqual(2f, group.length, Tolerance);
        }

        [Test]
        public void FollowNotes_KeepsATightGroupOnItsNotesAndKeepsItsRounds()
        {
            var sequence = Grouped(out var track, out var group);
            var fits = AlpsSequenceEditing.GroupFits(sequence);
            Assert.IsTrue(fits[group.id].startOnNotes && fits[group.id].endOnNotes, "A round from the first note's start to the last one's end is tight.");

            var last = sequence.MembersOf(group.id)[1];
            last.length = 0.5f;
            AlpsSequenceEditing.FollowNotes(sequence, fits, true);
            Assert.AreEqual(0f, group.start, Tolerance);
            Assert.AreEqual(1.5f, group.span, Tolerance, "The round shrinks with its last note.");
            Assert.AreEqual(6f, group.length, Tolerance, "It still plays four times.");

            fits = AlpsSequenceEditing.GroupFits(sequence);
            var first = sequence.MembersOf(group.id)[0];
            first.start = 0.25f;
            first.length = 0.75f;
            last.length = 2f;
            AlpsSequenceEditing.FollowNotes(sequence, fits, true);
            Assert.AreEqual(0.25f, group.start, Tolerance, "The start follows the first note.");
            Assert.AreEqual(2.75f, group.span, Tolerance, "The end grows with the last note.");
            Assert.AreEqual(11f, group.length, Tolerance);
        }

        [Test]
        public void FollowNotes_LeavesARestAtTheEndAndAGroupThatDoesNotRepeat()
        {
            var sequence = Sequence(out var track);
            var group = sequence.AddGroup(0f, 4f, 4f);
            Note(sequence, track, AlpsEffectKind.Move, 0f, 1f).group = group.id;
            var last = Note(sequence, track, AlpsEffectKind.Move, 1f, 1f);
            last.group = group.id;

            var fits = AlpsSequenceEditing.GroupFits(sequence);
            Assert.IsFalse(fits[group.id].endOnNotes, "An end pulled away from the notes is a rest.");
            last.length = 0.5f;
            AlpsSequenceEditing.FollowNotes(sequence, fits, true);
            Assert.AreEqual(4f, group.span, Tolerance, "The rest stays.");
            Assert.AreEqual(4f, group.length, Tolerance, "A group that does not repeat still does not.");

            last.length = 4f;
            AlpsSequenceEditing.FollowNotes(sequence, fits, true);
            Assert.AreEqual(5f, group.span, Tolerance, "A note past the rest still takes the round with it.");
            Assert.AreEqual(5f, group.length, Tolerance);
        }

        [Test]
        public void FollowNotes_LeavesAGroupTheEditSetItself()
        {
            var sequence = Grouped(out var track, out var group);
            var fits = AlpsSequenceEditing.GroupFits(sequence);
            AlpsSequenceEditing.SetGroupSpan(sequence, group, 3);
            AlpsSequenceEditing.FollowNotes(sequence, fits, true);
            Assert.AreEqual(3f, group.span, Tolerance, "A round set by hand is kept.");
            Assert.AreEqual(12f, group.length, Tolerance);
        }

        [Test]
        public void CoverGroup_LetsTheCopiesCoverWhatTheyRunOver()
        {
            var sequence = Grouped(out var track, out var group);
            var inTheWay = Note(sequence, track, AlpsEffectKind.Move, 4.5f, 1f);
            var elsewhere = Note(sequence, track, AlpsEffectKind.Brightness, 4.5f, 1f);
            AlpsSequenceEditing.CoverGroup(sequence, group.id);
            Assert.IsNull(sequence.FindNote(inTheWay.id));
            Assert.IsNotNull(sequence.FindNote(elsewhere.id));
            Assert.AreEqual(2, sequence.MembersOf(group.id).Count, "The group's own notes stay.");
        }

        [Test]
        public void Ungroup_MakesTheCopiesNotesOfTheirOwn()
        {
            var sequence = Grouped(out var track, out var group);
            var ids = AlpsSequenceEditing.Ungroup(sequence, new[] { group.id });
            Assert.AreEqual(8, ids.Count);
            Assert.AreEqual(8, sequence.notes.Count);
            Assert.IsTrue(sequence.notes.All(n => n.group == 0));
            Assert.IsEmpty(sequence.groups);
            CollectionAssert.AreEqual(Enumerable.Range(0, 8).Select(i => (float)i), sequence.notes.Select(n => n.start).OrderBy(s => s));
        }

        // --- Lanes and summaries ---

        [Test]
        public void LaneOrder_CountsEveryHitOfARepeatingNote()
        {
            var sequence = Sequence(out var track);
            var a = Note(sequence, track, AlpsEffectKind.Color, 0f, 1f);
            var c = Note(sequence, track, AlpsEffectKind.Color, 3f, 1f);
            var b = Note(sequence, track, AlpsEffectKind.Color, 1f, 2f);
            b.repeat = 0.5f;
            var order = AlpsSequenceEditing.LaneOrder(sequence, null);
            Assert.AreEqual(0, order[AlpsSequenceEditing.NoteKey(a.id)]);
            Assert.AreEqual(1, order[AlpsSequenceEditing.NoteKey(b.id)]);
            Assert.AreEqual(5, order[AlpsSequenceEditing.NoteKey(c.id)]);
        }

        [Test]
        public void HitColor_FlowsOneEntryPerHitOrPicksByTheHash()
        {
            var effect = AlpsNoteEffect.Create(AlpsEffectKind.Color);
            effect.colors.Clear();
            effect.colors.Add(new AlpsColorStop(UnityEngine.Color.red));
            effect.colors.Add(new AlpsColorStop(UnityEngine.Color.green));
            effect.colors.Add(new AlpsColorStop(UnityEngine.Color.blue));
            Assert.AreEqual(UnityEngine.Color.green, AlpsSequenceEditing.HitColor(effect, 4).color);

            effect.colorMotion = AlpsColorMotion.Random;
            effect.seed = 2;
            var expected = (int)System.Math.Floor(AlpsSequenceEditing.Hash(0, 5, 2 * 17 + 11) * 3);
            Assert.AreEqual(effect.colors[expected].color, AlpsSequenceEditing.HitColor(effect, 5).color);
        }

        [Test]
        public void Summary_MergesNotesThatOverlap()
        {
            var sequence = Grouped(out var track, out var group);
            var lone = Note(sequence, track, AlpsEffectKind.Brightness, 10f, 1f);
            Note(sequence, track, AlpsEffectKind.Brightness, 0.5f, 0.25f);
            var blocks = AlpsSequenceEditing.Summary(sequence, track.id, AlpsSequenceEditing.GroupCopies(sequence));

            // 0 to 8 holds the group, its copies and the brightness note, end to end; 10 stands alone.
            Assert.AreEqual(9, blocks.Count, "Notes that only touch are separate blocks.");
            Assert.AreEqual(2, blocks[0].items.Count, "The first beat holds a move and the short brightness note.");
            Assert.IsTrue(blocks.Any(b => b.items.Any(i => i.copy)));
            Assert.AreEqual(new List<int> { lone.id }, AlpsSequenceEditing.BlockIds(blocks.Last()));
            Assert.IsTrue(blocks.Where(b => b.items.Any(i => i.copy)).All(b => b.items.All(i => sequence.FindNote(i.id) != null)),
                "A copy stands for the note it copies.");
        }
    }
}
