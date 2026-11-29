using System.Collections.Generic;
using NUnit.Framework;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// Beats to seconds and back: the base tempo before the first change and before beat 0,
    /// step changes after it, the first beat's offset, and the two maps undoing each other.
    /// </summary>
    public class AlpsTempoMapTests
    {
        private const double Tolerance = 1e-9;

        [Test]
        public void ASteadyTempo_IsLinearFromTheFirstBeat()
        {
            var sequence = new AlpsSequence { bpm = 120f, firstBeatSeconds = 0.5f };

            Assert.AreEqual(0.5, AlpsTempoMap.SecondsAt(sequence, 0.0), Tolerance, "Beat 0 is where the music starts.");
            Assert.AreEqual(2.5, AlpsTempoMap.SecondsAt(sequence, 4.0), Tolerance);
            Assert.AreEqual(4.0, AlpsTempoMap.BeatAt(sequence, 2.5), Tolerance);
        }

        [Test]
        public void BeatsBeforeZero_RunAtTheBaseTempo()
        {
            var sequence = new AlpsSequence { bpm = 120f, firstBeatSeconds = 0.5f };
            AlpsTempoMap.SetChange(sequence, 4f, 60f);

            Assert.AreEqual(-0.5, AlpsTempoMap.SecondsAt(sequence, -2.0), Tolerance);
            Assert.AreEqual(-1.0, AlpsTempoMap.BeatAt(sequence, 0.0), Tolerance, "The clip's start is a beat before the music.");
            Assert.AreEqual(-5.0, AlpsTempoMap.BeatAt(sequence, -2.0), Tolerance);
            Assert.AreEqual(120f, AlpsTempoMap.TempoAt(sequence, -8.0));
        }

        [Test]
        public void AChange_SetsTheTempoFromItsBeatOn()
        {
            var sequence = new AlpsSequence { bpm = 120f };
            AlpsTempoMap.SetChange(sequence, 12f, 240f);
            AlpsTempoMap.SetChange(sequence, 8f, 60f);

            Assert.AreEqual(4.0, AlpsTempoMap.SecondsAt(sequence, 8.0), Tolerance);
            Assert.AreEqual(6.0, AlpsTempoMap.SecondsAt(sequence, 10.0), Tolerance, "Two beats at 60.");
            Assert.AreEqual(8.0, AlpsTempoMap.SecondsAt(sequence, 12.0), Tolerance);
            Assert.AreEqual(9.0, AlpsTempoMap.SecondsAt(sequence, 16.0), Tolerance, "Four beats at 240.");
            Assert.AreEqual(10.0, AlpsTempoMap.BeatAt(sequence, 6.0), Tolerance);
            Assert.AreEqual(16.0, AlpsTempoMap.BeatAt(sequence, 9.0), Tolerance);

            Assert.AreEqual(120f, AlpsTempoMap.TempoAt(sequence, 7.99));
            Assert.AreEqual(60f, AlpsTempoMap.TempoAt(sequence, 8.0));
            Assert.AreEqual(240f, AlpsTempoMap.TempoAt(sequence, 100.0));
        }

        [Test]
        public void TheMaps_UndoEachOther()
        {
            var sequence = new AlpsSequence { bpm = 128f, firstBeatSeconds = 1.37f };
            AlpsTempoMap.SetChange(sequence, 3.5f, 90f);
            AlpsTempoMap.SetChange(sequence, 17f, 174f);
            AlpsTempoMap.SetChange(sequence, 33.25f, 61f);

            var previous = double.NegativeInfinity;
            for (var beat = -20.0; beat < 60.0; beat += 0.37)
            {
                var seconds = AlpsTempoMap.SecondsAt(sequence, beat);
                Assert.Greater(seconds, previous, $"Seconds rise with the beat at {beat}.");
                previous = seconds;
                Assert.AreEqual(beat, AlpsTempoMap.BeatAt(sequence, seconds), Tolerance, $"Beat {beat}");
            }

            for (var seconds = -10.0; seconds < 40.0; seconds += 0.29)
            {
                Assert.AreEqual(seconds, AlpsTempoMap.SecondsAt(sequence, AlpsTempoMap.BeatAt(sequence, seconds)), Tolerance, $"{seconds} s");
            }

            foreach (var change in sequence.tempoChanges)
            {
                var at = AlpsTempoMap.SecondsAt(sequence, change.beat);
                Assert.AreEqual(change.beat, AlpsTempoMap.BeatAt(sequence, at), Tolerance, "On a change itself.");
            }
        }

        [Test]
        public void SetChange_KeepsTheChangesSorted()
        {
            var sequence = new AlpsSequence();

            Assert.AreEqual(0, AlpsTempoMap.SetChange(sequence, 16f, 100f));
            Assert.AreEqual(0, AlpsTempoMap.SetChange(sequence, 8f, 90f));
            Assert.AreEqual(2, AlpsTempoMap.SetChange(sequence, 24f, 80f));
            Assert.AreEqual(1, AlpsTempoMap.SetChange(sequence, 16f, 110f), "A change on the same beat is replaced.");
            Assert.AreEqual(3, sequence.tempoChanges.Count);
            Assert.AreEqual(110f, sequence.tempoChanges[1].bpm);

            Assert.AreEqual(-1, AlpsTempoMap.SetChange(sequence, 0f, 140f), "Beat 0 is the base tempo.");
            Assert.AreEqual(140f, sequence.bpm);
            Assert.AreEqual(3, sequence.tempoChanges.Count);

            Assert.AreEqual(1, AlpsTempoMap.MoveChange(sequence, 0, 20f));
            AssertBeats(sequence, 16f, 20f, 24f);
            Assert.AreEqual(90f, sequence.tempoChanges[1].bpm, "The moved change keeps its tempo.");

            Assert.AreEqual(0, AlpsTempoMap.MoveChange(sequence, 0, 20f), "Moved onto another, it replaces it.");
            AssertBeats(sequence, 20f, 24f);
            Assert.AreEqual(110f, sequence.tempoChanges[0].bpm);

            Assert.AreEqual(-1, AlpsTempoMap.MoveChange(sequence, 1, -2f), "Moved before beat 0, it is the base tempo.");
            Assert.AreEqual(80f, sequence.bpm);
            AssertBeats(sequence, 20f);

            Assert.IsTrue(AlpsTempoMap.RemoveChangeAt(sequence, 0));
            Assert.IsFalse(AlpsTempoMap.RemoveChangeAt(sequence, 0));
            Assert.IsEmpty(sequence.tempoChanges);
        }

        [Test]
        public void ChangesOutOfOrder_AreSkippedUntilNormalized()
        {
            var sequence = new AlpsSequence
            {
                bpm = 120f,
                tempoChanges = new List<AlpsTempoChange> { new AlpsTempoChange(8f, 60f), new AlpsTempoChange(4f, 240f) },
            };

            Assert.AreEqual(4.0, AlpsTempoMap.SecondsAt(sequence, 8.0), Tolerance, "The change at 4 comes after 8 in the list.");
            Assert.AreEqual(8.0, AlpsTempoMap.BeatAt(sequence, AlpsTempoMap.SecondsAt(sequence, 8.0)), Tolerance);

            AlpsTempoMap.Normalize(sequence);

            AssertBeats(sequence, 4f, 8f);
            Assert.AreEqual(2.0 + 1.0, AlpsTempoMap.SecondsAt(sequence, 8.0), Tolerance);
        }

        [Test]
        public void Bars_AreFourBeatsFromBeatZero()
        {
            Assert.AreEqual(0, AlpsTempoMap.BarOf(0.0));
            Assert.AreEqual(0, AlpsTempoMap.BarOf(3.99));
            Assert.AreEqual(1, AlpsTempoMap.BarOf(4.0));
            Assert.AreEqual(-1, AlpsTempoMap.BarOf(-0.5));
            Assert.AreEqual(-2, AlpsTempoMap.BarOf(-4.5));
            Assert.AreEqual(-4.0, AlpsTempoMap.BarStart(-1));
            Assert.AreEqual(3.0, AlpsTempoMap.BeatInBar(-1.0), Tolerance);
            Assert.AreEqual(1.5, AlpsTempoMap.BeatInBar(9.5), Tolerance);
        }

        [Test]
        public void Duration_ReachesTheLastNoteAndOneBarAtLeast()
        {
            var sequence = new AlpsSequence { bpm = 120f, firstBeatSeconds = 1f };
            Assert.AreEqual(3.0, sequence.DurationSeconds(), Tolerance, "One bar at 120 after the first beat.");

            var track = sequence.AddTrack();
            sequence.AddNote(track, AlpsEffectKind.Brightness, 8f, 8f);
            AlpsTempoMap.SetChange(sequence, 8f, 60f);

            Assert.AreEqual(16f, sequence.EndBeat());
            Assert.AreEqual(1.0 + 4.0 + 8.0, sequence.DurationSeconds(), Tolerance);
        }

        private static void AssertBeats(AlpsSequence sequence, params float[] beats)
        {
            var actual = new List<float>();
            foreach (var change in sequence.tempoChanges)
            {
                actual.Add(change.beat);
            }

            CollectionAssert.AreEqual(beats, actual);
        }
    }
}
