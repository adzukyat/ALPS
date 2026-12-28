using System.Collections.Generic;
using UnityEngine;

namespace AdzukiSoft.ALPS.Editor
{
    public static partial class AlpsShowConversion
    {
        /// <summary>How a phase moved the values that followed it, as far as a note can tell.</summary>
        private enum Motion
        {
            /// <summary>It never moved: the values stood at one point of their range.</summary>
            Constant,
            /// <summary>A wave swept them, once per cycle.</summary>
            Wave,
            /// <summary>A wave stepped them from one end to the other each cycle (per cycle timing).</summary>
            PerCycle,
            /// <summary>An in / out moved them once over the clip.</summary>
            InOut,
            /// <summary>A random wander.</summary>
            Random,
        }

        /// <summary>The timing a phase gives a note, with what it says about the values.</summary>
        private struct Timing
        {
            public Motion Motion;
            /// <summary>The phase a constant motion stands at.</summary>
            public float Constant;
            /// <summary>Sequence beats of one cycle.</summary>
            public float Cycle;
            /// <summary>Where the in / out of the first order position ends, in beats after the note's start.</summary>
            public float Window;
            public bool Inverse;
            /// <summary>
            /// An in / out on a clip too short for both: the two crossed below the top, which
            /// they reached <see cref="Peak"/> of the way to, and the note's fades meet there.
            /// </summary>
            public bool Short;
            public float Peak;
        }

        private static float SeqBeats(ClipContext c, float clipBeats)
        {
            return clipBeats * c.Tempo;
        }

        /// <summary>
        /// Works out the timing <paramref name="phase"/> gives the values following it and writes
        /// it into <paramref name="draft"/>: repeat, hit, fades, lag and where the hits fall.
        /// <paramref name="offset"/> is the share of a cycle the effect ran late by.
        /// </summary>
        private static Timing Time(ClipContext c, AlpsEffectKind kind, AlpsPhaseSettings phase, bool perCycle, float offset, Draft draft, bool usesFades)
        {
            var timing = new Timing { Inverse = phase.inverse, Cycle = SeqBeats(c, Mathf.Max(0f, phase.beatsPerCycle)) };
            switch (phase.mode)
            {
                case AlpsPhaseMode.InOut:
                    InOutTiming(c, kind, phase, draft, ref timing, usesFades);
                    return timing;
                case AlpsPhaseMode.Random:
                    if (timing.Cycle <= Eps)
                    {
                        // A wander without a speed stands somewhere in its range: the middle is nearest on average.
                        return new Timing { Motion = Motion.Constant, Constant = 0.5f };
                    }

                    timing.Motion = Motion.Random;
                    timing.Inverse = false;
                    var interval = timing.Cycle * 0.5f;
                    draft.Repeat = interval;
                    draft.FadeIn = interval;
                    Delay(c, phase, timing.Cycle, out draft.Lag, out draft.Reverse);
                    Grid(c, draft, interval, timing.Cycle, offset);
                    return timing;
            }

            if (timing.Cycle <= Eps)
            {
                // A wave without a speed stands still where it starts, and per cycle timing on
                // the low end of cycle 0.
                return new Timing { Motion = Motion.Constant, Constant = perCycle ? 0f : WaveAt(phase, 0f) };
            }

            var rise = Mathf.Clamp(phase.rise, 0f, AlpsShowLayout.WaveMaxCycles);
            var high = Mathf.Clamp(phase.holdHigh, 0f, AlpsShowLayout.WaveMaxCycles - rise);
            var fall = Mathf.Clamp(phase.fall, 0f, AlpsShowLayout.WaveMaxCycles - rise - high);
            var span = rise + high + fall;
            if (!perCycle)
            {
                if (span < Eps)
                {
                    return ConstantAt(phase, 0f);
                }

                if (rise < Eps && fall < Eps && high >= 1f - Eps)
                {
                    return ConstantAt(phase, 1f);
                }
            }

            if (phase.fireChance < 1f - Eps && kind != AlpsEffectKind.Brightness)
            {
                c.Report(kind, AlpsConversionSeverity.Dropped, "convert.fireChance", Percent(Mathf.Clamp01(phase.fireChance)));
            }

            Delay(c, phase, timing.Cycle, out draft.Lag, out draft.Reverse);
            if (perCycle)
            {
                // Even cycles stood at the low end and odd ones at the high end: a hit as long as
                // a cycle on the low end, every second cycle, resting on the high end between.
                timing.Motion = Motion.PerCycle;
                timing.Inverse = false;
                draft.Repeat = timing.Cycle * 2f;
                draft.Hit = timing.Cycle;
                Grid(c, draft, draft.Repeat, timing.Cycle, offset);
                return timing;
            }

            timing.Motion = Motion.Wave;
            draft.Repeat = timing.Cycle;
            draft.FadeIn = rise * timing.Cycle;
            draft.FadeOut = fall * timing.Cycle;
            draft.Hit = Mathf.Abs(span - 1f) < Eps ? 0f : span * timing.Cycle;
            if (usesFades)
            {
                draft.Shape = ShapeOf(c, kind, phase, rise > Eps, fall > Eps);
            }

            if (span > 1f + Eps && (kind == AlpsEffectKind.Move || kind == AlpsEffectKind.Cone))
            {
                // Where waves overlapped the higher one showed. Brightness still takes the
                // brightest hit under way, but a head or a cone now turns from the hit before
                // toward the next one as the next one fades in.
                c.Report(kind, AlpsConversionSeverity.Approximated, "convert.wave.overlap", Number(span));
            }

            Grid(c, draft, draft.Repeat, timing.Cycle, offset);
            return timing;
        }

        private static Timing ConstantAt(AlpsPhaseSettings phase, float at)
        {
            return new Timing { Motion = Motion.Constant, Constant = phase.inverse ? 1f - at : at };
        }

        /// <summary>
        /// An in / out: one note with the in as its fade in and the out as its fade out. Its
        /// delay staggers the fixtures, and the last one still ended with the clip, so the first
        /// order position's in / out ends that much before the clip does (<see cref="Timing.Window"/>).
        /// </summary>
        private static void InOutTiming(ClipContext c, AlpsEffectKind kind, AlpsPhaseSettings phase, Draft draft, ref Timing timing, bool usesFades)
        {
            var delay = phase.InOutDelayBeats(c.Positions) * c.Tempo;
            draft.Reverse = delay < 0f;
            draft.Lag = Mathf.Abs(delay);
            var inBeats = SeqBeats(c, phase.PlayedInBeats);
            var outBeats = SeqBeats(c, phase.PlayedOutBeats);
            timing.Window = Mathf.Max(AlpsNote.Epsilon, c.Length - draft.Lag * (c.Positions - 1));
            if (inBeats < Eps && outBeats < Eps)
            {
                // Neither end moves, so the values stand at the top all through.
                timing.Motion = Motion.Constant;
                timing.Constant = phase.inverse ? 0f : 1f;
                return;
            }

            timing.Motion = Motion.InOut;
            // A split clip's second half counts from where the first half began, so the part of
            // the in its first half played is over.
            draft.FadeIn = Mathf.Max(0f, inBeats - c.ClipIn);
            draft.FadeOut = outBeats;
            if (usesFades)
            {
                draft.Shape = ShapeOf(c, kind, phase, draft.FadeIn > Eps, outBeats > Eps);
            }

            if (outBeats > Eps && draft.FadeIn + draft.FadeOut > timing.Window + Eps)
            {
                // The in and the out kept their beats and the lower of the two won, so they
                // crossed short of the top. A note's fades meet at the top, so it rises to where
                // the two crossed, at the time they crossed.
                var peak = -1f;
                var at = 0f;
                const int samples = 2048;
                for (var i = 0; i <= samples; i++)
                {
                    var u = timing.Window * i / samples;
                    var since = u + c.ClipIn;
                    var rise = inBeats > 0f && since < inBeats ? AlpsPhaseCurve.Ease((int)phase.ease, since / inBeats) : 1f;
                    var left = timing.Window - u;
                    var fall = left <= 0f ? 0f : left < outBeats ? 1f - AlpsPhaseCurve.Ease((int)phase.fallEase, 1f - left / outBeats) : 1f;
                    var value = Mathf.Min(rise, fall);
                    if (value > peak)
                    {
                        peak = value;
                        at = u;
                    }
                }

                timing.Short = true;
                timing.Peak = Mathf.Clamp01(peak);
                draft.FadeIn = at;
                draft.FadeOut = timing.Window - at;
                c.Report(kind, AlpsConversionSeverity.Approximated, "convert.inOut.short", Percent(timing.Peak), Number(at));
            }
        }

        /// <summary>
        /// The ends of a value an in / out moved, with the end it rose to brought down to where a
        /// short clip's in and out crossed (<see cref="Timing.Short"/>). The end it rose to is the
        /// high one, the low one when inverted.
        /// </summary>
        private static void ShortenInOut(Timing timing, ref Ends low, ref Ends high)
        {
            if (timing.Motion != Motion.InOut || !timing.Short)
            {
                return;
            }

            if (timing.Inverse)
            {
                low = Ends.Lerp(high, low, timing.Peak);
            }
            else
            {
                high = Ends.Lerp(low, high, timing.Peak);
            }
        }

        /// <summary>
        /// The lag a phase's delay comes to, in beats between neighbouring order positions. A
        /// negative delay ran the order backwards, which a note does by reversing its order.
        /// </summary>
        private static void Delay(ClipContext c, AlpsPhaseSettings phase, float cycle, out float lag, out bool reverse)
        {
            var beats = phase.PositionDelayCycles(c.Positions) * cycle;
            reverse = beats < 0f;
            lag = Mathf.Abs(beats);
        }

        /// <summary>
        /// Puts the hits of a repeating note where the old cycles started. A cycle started at the
        /// clip's start less its Clip In, plus the effect's phase offset, and with a reversed
        /// order the first position of the new order was the last one of the old, which ran that
        /// many delays early. The note takes the remainder as its clip in, so its rhythm goes on
        /// from before its start the way the old cycles before the clip still counted, and the
        /// cycles the remainder leaves out tell a flowing palette where its entries stand.
        /// </summary>
        private static void Grid(ClipContext c, Draft draft, float interval, float cycle, float offset)
        {
            var shift = c.ClipIn - offset * cycle + (draft.Reverse ? draft.Lag * (c.Positions - 1) : 0f);
            var into = shift - Mathf.Floor(shift / interval) * interval;
            if (into < Eps || interval - into < Eps)
            {
                into = interval;
            }

            draft.ClipIn = into;
            draft.Slot0 = Mathf.RoundToInt((shift - into) / interval);
        }

        // --- Eases ---

        /// <summary>
        /// The fade shape closest to an ease: the ones that move fast and settle are a push, the
        /// rest a sine. Only InOutSine and OutCubic are the shapes exactly.
        /// </summary>
        private static AlpsFadeShape ShapeFor(AlpsEaseType ease, out bool exact)
        {
            switch (ease)
            {
                case AlpsEaseType.OutCubic:
                    exact = true;
                    return AlpsFadeShape.Push;
                case AlpsEaseType.OutSine:
                case AlpsEaseType.OutQuad:
                case AlpsEaseType.OutExpo:
                case AlpsEaseType.OutBack:
                case AlpsEaseType.OutBounce:
                    exact = false;
                    return AlpsFadeShape.Push;
                default:
                    exact = ease == AlpsEaseType.InOutSine;
                    return AlpsFadeShape.Sine;
            }
        }

        /// <summary>
        /// One shape for both fades of a note, from the eases the phase used: the rise's when it
        /// rises, else the fall's. Says so where an ease becomes something else.
        /// </summary>
        private static AlpsFadeShape ShapeOf(ClipContext c, AlpsEffectKind kind, AlpsPhaseSettings phase, bool rises, bool falls)
        {
            var riseShape = ShapeFor(phase.ease, out var riseExact);
            var fallShape = ShapeFor(phase.fallEase, out var fallExact);
            var shape = rises || !falls ? riseShape : fallShape;
            if (rises && falls && riseShape != fallShape)
            {
                c.Report(kind, AlpsConversionSeverity.Approximated, "convert.ease.split", phase.ease.ToString(), phase.fallEase.ToString(), ShapeName(shape));
                return shape;
            }

            if (rises && !riseExact)
            {
                c.Report(kind, AlpsConversionSeverity.Approximated, "convert.ease", phase.ease.ToString(), ShapeName(shape));
            }

            if (falls && !fallExact && (!rises || phase.fallEase != phase.ease))
            {
                c.Report(kind, AlpsConversionSeverity.Approximated, "convert.ease", phase.fallEase.ToString(), ShapeName(shape));
            }

            return shape;
        }

        private static Text ShapeName(AlpsFadeShape shape)
        {
            return new Text(shape == AlpsFadeShape.Push ? "convert.shape.push" : "convert.shape.sine");
        }

        // --- Sampling the old phase ---

        private const int CycleSamples = 2880;
        private const int MaxSlots = 64;

        /// <summary>The old wave at <paramref name="cycles"/> for the first order position, every cycle firing.</summary>
        private static float WaveAt(AlpsPhaseSettings phase, float cycles)
        {
            return AlpsPhaseCurve.Phase((int)AlpsPhaseMode.Wave, (int)phase.ease, (int)phase.fallEase, phase.rise, phase.holdHigh, phase.fall,
                phase.inverse, 1f, cycles, 0, 0);
        }

        /// <summary>The palette entry a phase picks among <paramref name="count"/>, as the evaluator picks it within a cycle.</summary>
        private static int EntryAt(float phase, int count, out float local)
        {
            var scaled = Mathf.Clamp01(phase) * count;
            var entry = Mathf.Min(count - 1, Mathf.FloorToInt(scaled));
            local = Mathf.Clamp01(scaled - entry);
            return entry;
        }

        /// <summary>
        /// The palette entries a wave walks within one cycle as a row of equal steps, the fewest
        /// that reproduce it: a sweep over three colours is three steps, a rise and fall over
        /// three is six (there and back). An eased sweep changes on uneven steps, which only many
        /// even ones come near; <paramref name="exact"/> says whether the steps match it.
        /// </summary>
        private static List<int> CycleEntries(AlpsPhaseSettings phase, int count, out bool exact)
        {
            var samples = new int[CycleSamples];
            for (var s = 0; s < CycleSamples; s++)
            {
                samples[s] = EntryAt(WaveAt(phase, (s + 0.5f) / CycleSamples), count, out _);
            }

            List<int> best = null;
            var bestMisses = int.MaxValue;
            for (var slots = 1; slots <= MaxSlots; slots++)
            {
                var entries = new List<int>(slots);
                var misses = 0;
                for (var slot = 0; slot < slots; slot++)
                {
                    var from = slot * CycleSamples / slots;
                    var to = (slot + 1) * CycleSamples / slots;
                    var tally = new int[count];
                    for (var s = from; s < to; s++)
                    {
                        tally[samples[s]]++;
                    }

                    var pick = 0;
                    for (var i = 1; i < count; i++)
                    {
                        if (tally[i] > tally[pick])
                        {
                            pick = i;
                        }
                    }

                    entries.Add(pick);
                    misses += to - from - tally[pick];
                }

                if (misses < bestMisses)
                {
                    best = entries;
                    bestMisses = misses;
                }

                if (misses <= CycleSamples / 100)
                {
                    best = entries;
                    bestMisses = misses;
                    break;
                }
            }

            exact = bestMisses == 0;
            return best;
        }

        /// <summary>A stretch of a clip over which an in / out palette stood on one entry, in sequence beats after the note's start.</summary>
        private struct Run
        {
            public float Start;
            public float End;
            public int Entry;
        }

        /// <summary>
        /// The entries an in / out walks over the clip for the first order position, as the
        /// stretches each one holds: up through the palette over the in, the top entry while it
        /// holds, back down over the out, and the first entry after the first position is done.
        /// </summary>
        private static List<Run> InOutRuns(ClipContext c, AlpsPhaseSettings phase, int count, float lag)
        {
            var tempo = Mathf.Max(1e-6f, c.Tempo);
            var clipIn = c.ClipIn / tempo;
            var length = c.Length / tempo;
            var lastDelay = lag / tempo * (c.Positions - 1);
            System.Func<float, int> entryAt = x => EntryAt(AlpsPhaseCurve.InOut((int)phase.ease, (int)phase.fallEase, phase.inBeats, phase.outBeats,
                (int)phase.inOutMode, phase.inverse, x + clipIn, clipIn + length, 0f, lastDelay), count, out _);

            var runs = new List<Run>();
            const int steps = 1024;
            var start = 0f;
            var entry = entryAt(0.5f * length / steps);
            for (var s = 1; s < steps; s++)
            {
                var x = (s + 0.5f) * length / steps;
                var next = entryAt(x);
                if (next == entry)
                {
                    continue;
                }

                // The change lies between the two samples: halve the gap until it is found.
                var low = x - length / steps;
                var high = x;
                for (var i = 0; i < 24; i++)
                {
                    var middle = (low + high) * 0.5f;
                    if (entryAt(middle) == entry)
                    {
                        low = middle;
                    }
                    else
                    {
                        high = middle;
                    }
                }

                runs.Add(new Run { Start = start * tempo, End = high * tempo, Entry = entry });
                start = high;
                entry = next;
            }

            runs.Add(new Run { Start = start * tempo, End = length * tempo, Entry = entry });
            return runs;
        }

        /// <summary>
        /// Where a circle of the old evaluator points <paramref name="turn"/> rounds round, as
        /// pan and tilt in degrees (AlpsCircle in the shader).
        /// </summary>
        private static Vector2 CirclePoint(float centerTiltDegrees, float centerPanDegrees, float radius, float aspect, float turn)
        {
            var centerTilt = centerTiltDegrees * Mathf.Deg2Rad;
            var centerPan = centerPanDegrees * Mathf.Deg2Rad;
            var sinTilt = Mathf.Sin(centerTilt);
            var cosTilt = Mathf.Cos(centerTilt);
            var sinPan = Mathf.Sin(centerPan);
            var cosPan = Mathf.Cos(centerPan);
            var center = new Vector3(-sinTilt * sinPan, -cosTilt, -sinTilt * cosPan);
            var acrossAxis = new Vector3(cosPan, 0f, -sinPan);
            var upAxis = new Vector3(cosTilt * sinPan, -sinTilt, cosTilt * cosPan);

            var angle = turn * 2f * Mathf.PI;
            var across = radius * aspect * Mathf.Cos(angle);
            var up = radius * Mathf.Sin(angle);
            var opening = Mathf.Sqrt(across * across + up * up);
            var dir = center;
            if (opening > 0.0001f)
            {
                var step = (across * acrossAxis + up * upAxis) / opening;
                dir = Mathf.Cos(opening * Mathf.Deg2Rad) * center + Mathf.Sin(opening * Mathf.Deg2Rad) * step;
            }

            var pan = Mathf.Atan2(-dir.x, -dir.z);
            var tilt = Mathf.Acos(Mathf.Clamp(-dir.y, -1f, 1f));
            if (Mathf.Cos(pan - centerPan) < 0f)
            {
                pan += pan > 0f ? -Mathf.PI : Mathf.PI;
                tilt = -tilt;
            }

            return new Vector2(pan * Mathf.Rad2Deg, tilt * Mathf.Rad2Deg);
        }
    }
}
