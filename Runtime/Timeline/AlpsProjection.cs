using System.Collections.Generic;
using UnityEngine;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// Whether a fixture's gobo projection shows, worked out on the CPU from a compiled show.
    ///
    /// VRSL reads nothing from DMX that hides the projection alone, so the GPU never sees this
    /// switch. The preview sets the projection renderers from <see cref="IsLit"/>, and a build
    /// keys the same switches into Animation Tracks (<see cref="Switches"/>). It composes the
    /// switch the way the evaluator composes the gobo entry: the lanes in track order, each the
    /// fixture belongs to giving its active note's switch, a later track covering an earlier
    /// one. A note its lag has not reached yet shows what the lane had before it (the note
    /// before when it runs right up to it, or the tracks above, or with nothing there the note
    /// before as it ended), and with nothing covering it the projection shows.
    /// </summary>
    public static class AlpsProjection
    {
        /// <summary>True when some gobo note of the show hides the projection.</summary>
        public static bool AnyOff(AlpsCompiledShow show)
        {
            var stride = AlpsShowLayout.EffectStride;
            for (var row = 0; row + stride <= show.effects.Length; row += stride)
            {
                if ((int)show.effects[row + AlpsShowLayout.EffectKind] == AlpsShowLayout.KindGobo
                    && show.effects[row + AlpsShowLayout.GoboProjectionOff] > 0.5f)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Whether fixture <paramref name="fixture"/> shows its projection at <paramref name="seconds"/> of sequence time.</summary>
        public static bool IsLit(AlpsCompiledShow show, int fixture, float seconds)
        {
            return IsLitAtBeat(show, fixture, show.BeatAt(seconds));
        }

        /// <summary>Whether fixture <paramref name="fixture"/> shows its projection at beat <paramref name="beat"/>.</summary>
        public static bool IsLitAtBeat(AlpsCompiledShow show, int fixture, double beat)
        {
            var stride = AlpsShowLayout.NoteStride;
            var notes = show.notes;
            var count = show.NoteCount;
            double eps = AlpsShowLayout.Eps;
            var off = 0;
            var lane = -1;
            var active = -1;
            var activeMember = -1;
            for (var i = 0; i <= count; i++)
            {
                var note = -1;
                var member = -1;
                var noteLane = -1;
                if (i < count)
                {
                    var row = i * stride;
                    if ((int)notes[row + AlpsShowLayout.NoteKind] != AlpsShowLayout.KindGobo)
                    {
                        continue;
                    }

                    member = MemberOf(show, (int)notes[row + AlpsShowLayout.NoteTarget], fixture);
                    if (member < 0)
                    {
                        continue;
                    }

                    note = i;
                    noteLane = (int)notes[row + AlpsShowLayout.NoteTrack];
                }

                if (noteLane != lane)
                {
                    if (active >= 0)
                    {
                        var value = LaneValue(show, active, activeMember, beat, off != 0);
                        if (value != 0)
                        {
                            off = value;
                        }
                    }

                    lane = noteLane;
                    active = -1;
                }

                if (note >= 0)
                {
                    var row = note * stride;
                    if (notes[row + AlpsShowLayout.NoteStart] <= beat + eps && beat < notes[row + AlpsShowLayout.NoteEnd] - eps)
                    {
                        active = note;
                        activeMember = member;
                    }
                }
            }

            return off != 1;
        }

        /// <summary>
        /// What a lane whose active note is <paramref name="active"/> says: 1 hidden, -1 shown,
        /// 0 nothing, so what is under it shows. It walks back as the evaluator's lanes do: a
        /// gobo has no fades, so a note is all there once the fixture has reached it.
        /// </summary>
        private static int LaneValue(AlpsCompiledShow show, int active, int member, double beat, bool under)
        {
            var notes = show.notes;
            var stride = AlpsShowLayout.NoteStride;
            double eps = AlpsShowLayout.Eps;
            var note = active;
            for (var depth = 0; depth <= AlpsShowLayout.MaxDepth; depth++)
            {
                var row = note * stride;
                var k = PositionK(show, note, member);
                var lag = notes[row + AlpsShowLayout.NoteLag];
                bool reached;
                if (notes[row + AlpsShowLayout.NoteRepeat] > 0f)
                {
                    // A repeating note is reached at its first hit.
                    reached = notes[row + AlpsShowLayout.NoteSource] < 0.5f
                        || beat >= notes[row + AlpsShowLayout.NoteFirstHit] + lag * k - eps;
                }
                else
                {
                    reached = beat - lag * k - notes[row + AlpsShowLayout.NoteStart] >= -eps;
                }

                if (reached)
                {
                    return Value(show, note);
                }

                var prev = (int)notes[row + AlpsShowLayout.NotePrev];
                if (prev < 0)
                {
                    return 0;
                }

                if (notes[row + AlpsShowLayout.NotePrevAbuts] < 0.5f)
                {
                    // The note before as it ended, only where nothing is under the lane.
                    return under ? 0 : Value(show, prev);
                }

                if (depth == AlpsShowLayout.MaxDepth)
                {
                    return 0;
                }

                note = prev;
            }

            return 0;
        }

        /// <summary>1 when the note hides the projection, -1 when it shows it, 0 for an empty palette.</summary>
        private static int Value(AlpsCompiledShow show, int note)
        {
            var effect = (int)show.notes[note * AlpsShowLayout.NoteStride + AlpsShowLayout.NoteEffect] * AlpsShowLayout.EffectStride;
            if (effect + AlpsShowLayout.EffectStride > show.effects.Length || show.effects[effect + AlpsShowLayout.EffectPaletteCount] < 0.5f)
            {
                return 0;
            }

            return show.effects[effect + AlpsShowLayout.GoboProjectionOff] > 0.5f ? 1 : -1;
        }

        /// <summary>
        /// The times fixture <paramref name="fixture"/> switches its projection, each one
        /// flipping it, in seconds of the director's Timeline, starting from
        /// <paramref name="litAtStart"/> at time 0. After the last note nothing covers it, so it
        /// ends lit.
        /// </summary>
        public static List<float> Switches(AlpsCompiledShow show, int fixture, out bool litAtStart)
        {
            var stride = AlpsShowLayout.NoteStride;
            var notes = show.notes;
            var start = show.sequenceStart;
            var origin = show.BeatAt(-start);

            // The switch only changes where a gobo note the fixture belongs to starts, ends, or
            // is reached by an order position's lag, so one sample between two of those beats
            // tells the whole stretch.
            var bounds = new List<double> { origin };
            var last = origin;
            for (var i = 0; i < show.NoteCount; i++)
            {
                var row = i * stride;
                if ((int)notes[row + AlpsShowLayout.NoteKind] != AlpsShowLayout.KindGobo)
                {
                    continue;
                }

                var member = MemberOf(show, (int)notes[row + AlpsShowLayout.NoteTarget], fixture);
                if (member < 0)
                {
                    continue;
                }

                var lag = notes[row + AlpsShowLayout.NoteLag] * PositionK(show, i, member);
                var noteStart = notes[row + AlpsShowLayout.NoteStart];
                var noteEnd = notes[row + AlpsShowLayout.NoteEnd];
                bounds.Add(noteStart);
                bounds.Add(noteEnd);
                bounds.Add(noteStart + lag);
                bounds.Add(notes[row + AlpsShowLayout.NoteFirstHit] + lag);
                last = System.Math.Max(last, noteEnd);
            }

            // Past the last note nothing covers it, so one more stretch brings it back.
            bounds.Add(last + 1.0);
            bounds.Sort();

            var switches = new List<float>();
            litAtStart = IsLitAtBeat(show, fixture, origin);
            var lit = litAtStart;
            for (var i = 0; i + 1 < bounds.Count; i++)
            {
                var from = bounds[i];
                var to = bounds[i + 1];
                if (to <= from || to <= origin)
                {
                    continue;
                }

                from = System.Math.Max(from, origin);
                var sampled = IsLitAtBeat(show, fixture, (from + to) * 0.5);
                if (sampled != lit)
                {
                    switches.Add((float)(show.SecondsAt(from) + start));
                    lit = sampled;
                }
            }

            return switches;
        }

        private static int PositionK(AlpsCompiledShow show, int note, int member)
        {
            var at = (int)show.notes[note * AlpsShowLayout.NoteStride + AlpsShowLayout.NotePositions] + member * 2;
            return at >= 0 && at < show.positions.Length ? show.positions[at] : member;
        }

        private static int MemberOf(AlpsCompiledShow show, int target, int fixture)
        {
            if (target < 0 || fixture < 0 || fixture >= show.fixtureCount || (target + 1) * show.fixtureCount > show.groupIndex.Length)
            {
                return -1;
            }

            return show.groupIndex[target * show.fixtureCount + fixture];
        }
    }
}
