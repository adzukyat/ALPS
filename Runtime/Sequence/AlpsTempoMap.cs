using System.Collections.Generic;
using UnityEngine;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// Beats to seconds and back for a sequence. Before its first tempo change the music runs at
    /// the sequence's <see cref="AlpsSequence.bpm"/>, and a change at beat B sets the tempo from B
    /// on, so the seconds of a beat are piecewise linear in it. Beat 0 sits
    /// <see cref="AlpsSequence.firstBeatSeconds"/> after the sequence's start (the Timeline clip's
    /// start), and the beats before it run at the base tempo, so every time has a beat and every
    /// beat a time, and <see cref="SecondsAt(AlpsSequence,double)"/> and
    /// <see cref="BeatAt(AlpsSequence,double)"/> are inverses of each other everywhere.
    ///
    /// The maps expect the changes sorted, which <see cref="Normalize"/> and the editing helpers
    /// here keep. A change out of order (at or before the one before it, or at or before beat 0)
    /// is skipped, so an unsorted list still maps one to one.
    /// </summary>
    public static class AlpsTempoMap
    {
        /// <summary>Bars are four beats, bar 0 starting on beat 0.</summary>
        public const int BeatsPerBar = 4;

        /// <summary>Seconds after the sequence's start that <paramref name="beat"/> sits at.</summary>
        public static double SecondsAt(AlpsSequence sequence, double beat)
        {
            return SecondsAt(sequence.bpm, sequence.firstBeatSeconds, sequence.tempoChanges, beat);
        }

        /// <summary>The beat at <paramref name="seconds"/> after the sequence's start.</summary>
        public static double BeatAt(AlpsSequence sequence, double seconds)
        {
            return BeatAt(sequence.bpm, sequence.firstBeatSeconds, sequence.tempoChanges, seconds);
        }

        /// <summary>The tempo the music runs at on <paramref name="beat"/>.</summary>
        public static float TempoAt(AlpsSequence sequence, double beat)
        {
            var tempo = Tempo(sequence.bpm);
            var previous = 0.0;
            var changes = sequence.tempoChanges;
            if (changes == null)
            {
                return tempo;
            }

            foreach (var change in changes)
            {
                if (change == null || !(change.beat > previous))
                {
                    continue;
                }

                if (beat < change.beat)
                {
                    break;
                }

                previous = change.beat;
                tempo = Tempo(change.bpm);
            }

            return tempo;
        }

        /// <summary>
        /// <see cref="SecondsAt(AlpsSequence,double)"/> from the parts of a tempo map, for a
        /// map that is not a sequence's, such as the compiler's table.
        /// </summary>
        public static double SecondsAt(float bpm, float firstBeatSeconds, List<AlpsTempoChange> changes, double beat)
        {
            var tempo = (double)Tempo(bpm);
            if (beat < 0.0 || changes == null)
            {
                return firstBeatSeconds + beat * 60.0 / tempo;
            }

            var previous = 0.0;
            var seconds = 0.0;
            foreach (var change in changes)
            {
                if (change == null || !(change.beat > previous))
                {
                    continue;
                }

                if (beat <= change.beat)
                {
                    break;
                }

                seconds += (change.beat - previous) * 60.0 / tempo;
                previous = change.beat;
                tempo = Tempo(change.bpm);
            }

            return firstBeatSeconds + seconds + (beat - previous) * 60.0 / tempo;
        }

        /// <summary><see cref="BeatAt(AlpsSequence,double)"/> from the parts of a tempo map.</summary>
        public static double BeatAt(float bpm, float firstBeatSeconds, List<AlpsTempoChange> changes, double seconds)
        {
            var tempo = (double)Tempo(bpm);
            var time = seconds - firstBeatSeconds;
            if (time < 0.0 || changes == null)
            {
                return time * tempo / 60.0;
            }

            var previous = 0.0;
            var reached = 0.0;
            foreach (var change in changes)
            {
                if (change == null || !(change.beat > previous))
                {
                    continue;
                }

                var length = (change.beat - previous) * 60.0 / tempo;
                if (time <= reached + length)
                {
                    break;
                }

                reached += length;
                previous = change.beat;
                tempo = Tempo(change.bpm);
            }

            return previous + (time - reached) * tempo / 60.0;
        }

        /// <summary>
        /// A tempo the maps can run at: <paramref name="bpm"/> held within
        /// <see cref="AlpsSequence.MinBpm"/> and <see cref="AlpsSequence.MaxBpm"/>, the default
        /// for a value that is no number.
        /// </summary>
        public static float Tempo(float bpm)
        {
            if (float.IsNaN(bpm) || float.IsInfinity(bpm))
            {
                return AlpsSequence.DefaultBpm;
            }

            return Mathf.Clamp(bpm, AlpsSequence.MinBpm, AlpsSequence.MaxBpm);
        }

        /// <summary>
        /// Puts a sequence's tempo changes in order: drops those that are missing, not numbers
        /// or at or before beat 0, holds each tempo within range, sorts them by beat and keeps the
        /// later entry of the list where two share a beat.
        /// </summary>
        public static void Normalize(AlpsSequence sequence)
        {
            var source = sequence.tempoChanges ?? new List<AlpsTempoChange>();
            var kept = new List<AlpsTempoChange>();
            for (var i = 0; i < source.Count; i++)
            {
                var change = source[i];
                if (change == null || float.IsNaN(change.beat) || float.IsInfinity(change.beat) || change.beat <= 0f)
                {
                    continue;
                }

                change.bpm = Tempo(change.bpm);
                var at = kept.FindIndex(other => Mathf.Abs(other.beat - change.beat) <= AlpsNote.Epsilon);
                if (at >= 0)
                {
                    kept[at] = change;
                }
                else
                {
                    kept.Add(change);
                }
            }

            // A stable sort, so the order of the list never depends on the sort's own.
            var sorted = new List<AlpsTempoChange>(kept.Count);
            foreach (var change in kept)
            {
                var index = sorted.Count;
                while (index > 0 && sorted[index - 1].beat > change.beat)
                {
                    index--;
                }

                sorted.Insert(index, change);
            }

            sequence.tempoChanges = sorted;
        }

        /// <summary>
        /// Sets the tempo from <paramref name="beat"/> on: replaces the change on that beat or adds
        /// one in its place, and returns its index. A beat at or before 0 sets the base tempo
        /// instead and returns -1.
        /// </summary>
        public static int SetChange(AlpsSequence sequence, float beat, float bpm)
        {
            if (sequence.tempoChanges == null)
            {
                sequence.tempoChanges = new List<AlpsTempoChange>();
            }

            if (!(beat > 0f))
            {
                sequence.bpm = Tempo(bpm);
                return -1;
            }

            var changes = sequence.tempoChanges;
            var index = 0;
            while (index < changes.Count && changes[index].beat < beat - AlpsNote.Epsilon)
            {
                index++;
            }

            if (index < changes.Count && Mathf.Abs(changes[index].beat - beat) <= AlpsNote.Epsilon)
            {
                changes[index].bpm = Tempo(bpm);
                return index;
            }

            changes.Insert(index, new AlpsTempoChange(beat, Tempo(bpm)));
            return index;
        }

        /// <summary>Removes the change at <paramref name="index"/>, if there is one.</summary>
        public static bool RemoveChangeAt(AlpsSequence sequence, int index)
        {
            if (sequence.tempoChanges == null || index < 0 || index >= sequence.tempoChanges.Count)
            {
                return false;
            }

            sequence.tempoChanges.RemoveAt(index);
            return true;
        }

        /// <summary>
        /// Moves the change at <paramref name="index"/> to <paramref name="beat"/> and returns its
        /// new index, as <see cref="SetChange"/> sets it there: it replaces a change already on that
        /// beat, and moved to or before beat 0 it becomes the base tempo (-1). An index that is
        /// no change's returns -1 and changes nothing.
        /// </summary>
        public static int MoveChange(AlpsSequence sequence, int index, float beat)
        {
            if (sequence.tempoChanges == null || index < 0 || index >= sequence.tempoChanges.Count)
            {
                return -1;
            }

            var bpm = sequence.tempoChanges[index].bpm;
            sequence.tempoChanges.RemoveAt(index);
            return SetChange(sequence, beat, bpm);
        }

        /// <summary>The bar <paramref name="beat"/> falls in: bar 0 from beat 0, bar -1 for the four beats before it.</summary>
        public static int BarOf(double beat)
        {
            return (int)System.Math.Floor(beat / BeatsPerBar);
        }

        /// <summary>The beat <paramref name="bar"/> starts on.</summary>
        public static double BarStart(int bar)
        {
            return (double)bar * BeatsPerBar;
        }

        /// <summary>How far into its bar <paramref name="beat"/> is, 0 up to <see cref="BeatsPerBar"/>.</summary>
        public static double BeatInBar(double beat)
        {
            return beat - BarStart(BarOf(beat));
        }
    }
}
