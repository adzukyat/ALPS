using System.Collections.Generic;
using UnityEngine;

namespace AdzukiSoft.ALPS.Editor
{
    public static partial class AlpsShowConversion
    {
        /// <summary>A value at the first and the last order position.</summary>
        private struct Ends
        {
            public float First;
            public float Last;

            public Ends(float both)
            {
                First = both;
                Last = both;
            }

            public Ends(float first, float last)
            {
                First = first;
                Last = last;
            }

            public Ends(Vector2 spread)
            {
                First = spread.x;
                Last = spread.y;
            }

            public bool Same => Mathf.Abs(First - Last) < Eps;

            public static Ends Lerp(Ends a, Ends b, float t)
            {
                return new Ends(Mathf.LerpUnclamped(a.First, b.First, t), Mathf.LerpUnclamped(a.Last, b.Last, t));
            }

            public AlpsSpreadValue ToSpread()
            {
                return Same ? new AlpsSpreadValue(First) : AlpsSpreadValue.Spread(First, Last);
            }

            public string Describe()
            {
                return Same ? Number(First) : Number(First) + "–" + Number(Last);
            }
        }

        /// <summary>What a value stood at with its phase at 0: the low end of its range, or its value.</summary>
        private static Ends Low(AlpsAnimatableValue value)
        {
            if (value == null)
            {
                return new Ends(0f);
            }

            if (value.hasSpread)
            {
                return new Ends(value.spreadRange);
            }

            return new Ends(value.isRange ? value.range.x : value.value);
        }

        /// <summary>What a value stood at with its phase at 1: the high end of its range, or its value.</summary>
        private static Ends High(AlpsAnimatableValue value)
        {
            if (value == null || !value.isRange)
            {
                return Low(value);
            }

            return value.hasSpread ? new Ends(value.spreadRangeEnd) : new Ends(value.range.y);
        }

        /// <summary>Whether a value moved with its phase at all: a range between two different ends.</summary>
        private static bool Animates(AlpsAnimatableValue value)
        {
            return value != null && value.isRange && value.HasMultipleStops;
        }

        private static AlpsPhaseSettings PhaseOf(ClipContext c, AlpsAnimatableValue value)
        {
            return value != null && value.useOwnPhase && value.ownPhase != null ? value.ownPhase : c.Phase;
        }

        private static bool PerCycle(ClipContext c, AlpsAnimatableValue value)
        {
            return value != null && value.timing == AlpsTimingMode.PerCycle && PhaseOf(c, value).mode != AlpsPhaseMode.InOut;
        }

        /// <summary>Whether two values moved with the same timing, so one note can carry both.</summary>
        private static bool SameTiming(ClipContext c, AlpsAnimatableValue a, AlpsAnimatableValue b)
        {
            var phaseA = PhaseOf(c, a);
            var phaseB = PhaseOf(c, b);
            var samePhase = phaseA == phaseB || JsonUtility.ToJson(phaseA) == JsonUtility.ToJson(phaseB);
            return samePhase && PerCycle(c, a) == PerCycle(c, b);
        }

        private static Draft NewDraft(ClipContext c, AlpsEffectKind kind)
        {
            var effect = AlpsNoteEffect.Create(kind);
            effect.seed = c.Seed;
            return new Draft { Kind = kind, Start = c.Start, Length = c.Length, Effect = effect, Shape = AlpsFadeShape.Sine };
        }

        /// <summary>A note that plays once over its clip, with no timing of a phase.</summary>
        private static void Still(Draft draft)
        {
            draft.Repeat = 0f;
            draft.Hit = 0f;
            draft.ClipIn = 0f;
            draft.FadeIn = 0f;
            draft.FadeOut = 0f;
            draft.Lag = 0f;
            draft.Reverse = false;
        }

        // --- The clip ---

        private static List<Draft> ConvertEffects(ClipContext c)
        {
            var drafts = new List<Draft>();
            foreach (AlpsEffectKind kind in System.Enum.GetValues(typeof(AlpsEffectKind)))
            {
                AlpsEffect all = null;
                AlpsEffect even = null;
                AlpsEffect odd = null;
                foreach (var effect in c.Set.effects)
                {
                    if (effect == null || effect.kind != kind)
                    {
                        continue;
                    }

                    if (effect.parity == AlpsParity.Even)
                    {
                        even = even ?? effect;
                    }
                    else if (effect.parity == AlpsParity.Odd)
                    {
                        odd = odd ?? effect;
                    }
                    else
                    {
                        all = all ?? effect;
                    }
                }

                List<Draft> made;
                if (all != null)
                {
                    made = ConvertEffect(c, all);
                }
                else if (even != null && odd != null)
                {
                    made = MergeParity(c, kind, ConvertEffect(c, even), ConvertEffect(c, odd));
                }
                else if (even != null || odd != null)
                {
                    var half = even ?? odd;
                    c.Report(kind, AlpsConversionSeverity.Approximated, "convert.parity.single",
                        new Text(half.parity == AlpsParity.Even ? "convert.parity.even" : "convert.parity.odd"));
                    made = ConvertEffect(c, half);
                }
                else
                {
                    continue;
                }

                ApplyMixes(c, kind, made);
                drafts.AddRange(made);
            }

            return drafts;
        }

        private static List<Draft> ConvertEffect(ClipContext c, AlpsEffect effect)
        {
            switch (effect.kind)
            {
                case AlpsEffectKind.Move:
                    return ConvertMove(c, effect);
                case AlpsEffectKind.Cone:
                    return ConvertCone(c, effect);
                case AlpsEffectKind.Color:
                    return ConvertPalette(c, effect);
                case AlpsEffectKind.Brightness:
                    return ConvertBrightness(c, effect);
                case AlpsEffectKind.Flicker:
                    return ConvertFlicker(c, effect);
                case AlpsEffectKind.Gobo:
                    return ConvertPalette(c, effect);
                case AlpsEffectKind.Laser:
                    return ConvertLaser(c, effect);
                default:
                    return new List<Draft>();
            }
        }

        /// <summary>
        /// Timeline's mix in becomes the fade in of what the clip holds. A blend with the clip
        /// before it fades in from that clip's note, which <see cref="MeetNeighbours"/> ends where
        /// this one starts. An ease in comes in from what lies under the note's lane, the tracks
        /// above it, as the ease blended with the layers below, but brightness rises from dark
        /// and covers the tracks above all the while. A note that repeats fades every hit in by
        /// its fade in, so the mix cannot reach it. An ease out becomes a brightness fade out,
        /// which goes dark rather than to the tracks above it. A blend out is the next clip's mix in.
        /// </summary>
        private static void ApplyMixes(ClipContext c, AlpsEffectKind kind, List<Draft> drafts)
        {
            if (drafts.Count == 0 || kind == AlpsEffectKind.Gobo)
            {
                return;
            }

            Draft first = drafts[0];
            Draft last = drafts[0];
            foreach (var draft in drafts)
            {
                if (draft.Start < first.Start)
                {
                    first = draft;
                }

                if (draft.Start + draft.Length >= last.Start + last.Length)
                {
                    last = draft;
                }
            }

            if (c.MixIn > Eps)
            {
                if (first.Repeats)
                {
                    c.Report(kind, AlpsConversionSeverity.Dropped, "convert.mix.inRepeat", Number(c.MixIn));
                }
                else
                {
                    first.FadeIn = Mathf.Max(first.FadeIn, c.MixIn);
                    var key = c.BlendIn ? "convert.mix.blend" : kind == AlpsEffectKind.Brightness ? "convert.mix.inBrightness" : "convert.mix.in";
                    c.Report(kind, AlpsConversionSeverity.Approximated, key, Number(c.MixIn));
                }
            }

            if (c.EaseOut > Eps)
            {
                if ((kind == AlpsEffectKind.Brightness || kind == AlpsEffectKind.Flicker) && !last.Repeats)
                {
                    last.FadeOut = Mathf.Max(last.FadeOut, c.EaseOut);
                    c.Report(kind, AlpsConversionSeverity.Approximated, "convert.mix.out", Number(c.EaseOut));
                }
                else
                {
                    c.Report(kind, AlpsConversionSeverity.Dropped, "convert.mix.outDropped", Number(c.EaseOut));
                }
            }
        }

        // --- Move ---

        private static List<Draft> ConvertMove(ClipContext c, AlpsEffect e)
        {
            var draft = NewDraft(c, AlpsEffectKind.Move);
            var fx = draft.Effect;
            switch (e.moveMode)
            {
                case AlpsMoveMode.TrackUser:
                    fx.moveMotion = AlpsMoveMotion.Track;
                    fx.trackUserName = e.trackUserName ?? string.Empty;
                    fx.trackSpeed = e.trackSpeed;
                    fx.pan = Low(e.pan).ToSpread();
                    fx.tilt = Low(e.tilt).ToSpread();
                    return new List<Draft> { draft };
                case AlpsMoveMode.Circle:
                    return ConvertCircle(c, e, draft);
                default:
                    return ConvertAngle(c, e, draft);
            }
        }

        private static List<Draft> ConvertAngle(ClipContext c, AlpsEffect e, Draft draft)
        {
            var drafts = new List<Draft> { draft };
            var fx = draft.Effect;
            var tiltMoves = Animates(e.tilt);
            var panMoves = Animates(e.pan);
            var returnValue = AlpsEffect.ReturnValue(e);
            var blackout = e.blackoutOnReturn && PhaseOf(c, returnValue).mode == AlpsPhaseMode.Wave;
            if (!tiltMoves && !panMoves && !blackout)
            {
                fx.moveMotion = AlpsMoveMotion.Fixed;
                fx.pan = Low(e.pan).ToSpread();
                fx.tilt = Low(e.tilt).ToSpread();
                return drafts;
            }

            // The value whose phase the note follows: the one blackout on return followed while it
            // moves, else the one that moves.
            var primary = Animates(returnValue) ? returnValue : tiltMoves ? e.tilt : panMoves ? e.pan : returnValue;
            var other = primary == e.tilt ? e.pan : e.tilt;
            var primaryName = new Text(primary == e.tilt ? "convert.value.tilt" : "convert.value.pan");
            if (Animates(other) && !SameTiming(c, primary, other))
            {
                c.Report(AlpsEffectKind.Move, AlpsConversionSeverity.Approximated, "convert.value.ownTiming",
                    new Text(other == e.tilt ? "convert.value.tilt" : "convert.value.pan"), primaryName);
            }

            var phase = PhaseOf(c, primary);
            var timing = Time(c, AlpsEffectKind.Move, phase, PerCycle(c, primary), e.phaseOffset, draft, true);
            ReportOffset(c, AlpsEffectKind.Move, e, timing);

            var tiltLow = Low(e.tilt);
            var tiltHigh = High(e.tilt);
            var panLow = Low(e.pan);
            var panHigh = High(e.pan);
            ShortenInOut(timing, ref tiltLow, ref tiltHigh);
            ShortenInOut(timing, ref panLow, ref panHigh);
            switch (timing.Motion)
            {
                case Motion.Constant:
                    Still(draft);
                    fx.moveMotion = AlpsMoveMotion.Fixed;
                    fx.pan = Ends.Lerp(panLow, panHigh, timing.Constant).ToSpread();
                    fx.tilt = Ends.Lerp(tiltLow, tiltHigh, timing.Constant).ToSpread();
                    return drafts;
                case Motion.Random:
                    fx.moveMotion = AlpsMoveMotion.Random;
                    fx.pan = Ends.Lerp(panLow, panHigh, 0.5f).ToSpread();
                    fx.tilt = Ends.Lerp(tiltLow, tiltHigh, 0.5f).ToSpread();
                    fx.randomPan = Mathf.Abs(Half(panLow, panHigh));
                    fx.randomTilt = Mathf.Abs(Half(tiltLow, tiltHigh));
                    c.Report(AlpsEffectKind.Move, AlpsConversionSeverity.Approximated, "convert.random.noise", Number(draft.Repeat));
                    return drafts;
            }

            ReportFromBefore(c, AlpsEffectKind.Move, draft, timing);
            if (InAlone(draft, timing))
            {
                fx.moveMotion = AlpsMoveMotion.Fixed;
                fx.pan = (timing.Inverse ? panLow : panHigh).ToSpread();
                fx.tilt = (timing.Inverse ? tiltLow : tiltHigh).ToSpread();
                return drafts;
            }

            // A swing rests on pan less the swing and goes to pan plus the swing by its fade in.
            // The wave rested on the low end, inverted on the high end, and per cycle timing held
            // the low end on the hits and the high end between them.
            var swap = timing.Motion == Motion.PerCycle || timing.Inverse;
            fx.moveMotion = AlpsMoveMotion.Swing;
            fx.pan = Ends.Lerp(panLow, panHigh, 0.5f).ToSpread();
            fx.tilt = Ends.Lerp(tiltLow, tiltHigh, 0.5f).ToSpread();
            fx.panSwing = new AlpsSpreadValue(SwingOf(c, panLow, panHigh, swap, "convert.value.pan"));
            fx.tiltSwing = new AlpsSpreadValue(SwingOf(c, tiltLow, tiltHigh, swap, "convert.value.tilt"));

            if (e.tilt.isRange && e.pan.isRange && tiltMoves && panMoves && timing.Motion != Motion.InOut)
            {
                var degrees = Mathf.Repeat(e.panTiltPhaseOffsetDegrees, 360f);
                if (degrees > 0.5f && degrees < 359.5f)
                {
                    if (Mathf.Abs(degrees - 180f) < 0.5f && timing.Motion == Motion.Wave && Symmetric(phase))
                    {
                        // Half a cycle ahead on a wave that falls as it rises is the wave upside down.
                        fx.panSwing = new AlpsSpreadValue(-fx.panSwing.value);
                    }
                    else
                    {
                        c.Report(AlpsEffectKind.Move, AlpsConversionSeverity.Approximated, "convert.panTiltOffset", Number(degrees));
                    }
                }
            }

            if (blackout)
            {
                if (timing.Motion == Motion.Wave)
                {
                    // The fades were shares of the way out, the rise and the high hold.
                    var way = (Mathf.Max(0f, phase.rise) + Mathf.Max(0f, phase.holdHigh)) * timing.Cycle;
                    fx.blackoutOnReturn = true;
                    fx.blackoutFadeIn = Mathf.Clamp(e.blackoutFadeIn, 0f, 0.5f) * way;
                    fx.blackoutFadeOut = Mathf.Clamp(e.blackoutFadeOut, 0f, 0.5f) * way;
                    if (e.blackoutFadeIn > 0f || e.blackoutFadeOut > 0f)
                    {
                        c.Report(AlpsEffectKind.Move, AlpsConversionSeverity.Approximated, "convert.blackout.fades",
                            Percent(Mathf.Clamp(e.blackoutFadeIn, 0f, 0.5f)), Percent(Mathf.Clamp(e.blackoutFadeOut, 0f, 0.5f)),
                            Number(fx.blackoutFadeIn), Number(fx.blackoutFadeOut));
                    }
                }
                else
                {
                    c.Report(AlpsEffectKind.Move, AlpsConversionSeverity.Dropped, "convert.blackout.timing");
                }
            }

            AddInOutTail(c, drafts, draft, timing);
            return drafts;
        }

        /// <summary>Half the way from one end to the other, averaged over the order positions.</summary>
        private static float Half(Ends low, Ends high)
        {
            return ((high.First - low.First) + (high.Last - low.Last)) * 0.25f;
        }

        /// <summary>
        /// How far a swing goes to either side, from the ends it rests on and goes to. A swing
        /// goes as far on every fixture, so a sweep that differed along them takes their average.
        /// </summary>
        private static float SwingOf(ClipContext c, Ends low, Ends high, bool swap, string valueKey)
        {
            var first = (high.First - low.First) * 0.5f;
            var last = (high.Last - low.Last) * 0.5f;
            var swing = (first + last) * 0.5f;
            if (Mathf.Abs(first - last) > Eps)
            {
                c.Report(AlpsEffectKind.Move, AlpsConversionSeverity.Approximated, "convert.swing.spread", new Text(valueKey), Number(Mathf.Abs(swing)));
            }

            return swap ? -swing : swing;
        }

        /// <summary>Whether a wave falls the way it rises and holds as long high as low, so half a cycle later it is upside down.</summary>
        private static bool Symmetric(AlpsPhaseSettings phase)
        {
            return Mathf.Abs(phase.rise - phase.fall) < Eps && Mathf.Abs(phase.holdHigh - phase.HoldLow) < Eps && phase.ease == phase.fallEase;
        }

        /// <summary>Says how an effect's phase offset now reaches the note, where it did anything.</summary>
        private static void ReportOffset(ClipContext c, AlpsEffectKind kind, AlpsEffect e, Timing timing)
        {
            var offset = Mathf.Clamp01(e.phaseOffset);
            if (offset > Eps && offset < 1f - Eps && (timing.Motion == Motion.Wave || timing.Motion == Motion.PerCycle || timing.Motion == Motion.Random))
            {
                c.Report(kind, AlpsConversionSeverity.Approximated, "convert.phaseOffset", Percent(offset), Number(offset * timing.Cycle));
            }
        }

        /// <summary>
        /// An in / out with a delay ended the last order position with the clip and the first
        /// that many delays before it. A note's end comes at once for every fixture, so the note
        /// ends where the first position's out does, and a note at the value it went back to
        /// follows it with the same lag: each fixture goes on fading out until it reaches it.
        /// </summary>
        private static void AddInOutTail(ClipContext c, List<Draft> drafts, Draft main, Timing timing)
        {
            if (timing.Motion != Motion.InOut || main.Lag < Eps || main.FadeOut < Eps || c.Positions < 2 || c.Length - timing.Window < Eps)
            {
                return;
            }

            var tail = main.Copy();
            tail.FromDark = false;
            main.Length = timing.Window;
            tail.Start = main.Start + timing.Window;
            tail.Length = c.Length - timing.Window;
            tail.FadeIn = 0f;
            tail.FadeOut = 0f;
            RestOf(tail);
            drafts.Add(tail);
        }

        /// <summary>Turns a draft of two values into one holding the value it goes back to.</summary>
        private static void RestOf(Draft draft)
        {
            var fx = draft.Effect;
            switch (draft.Kind)
            {
                case AlpsEffectKind.Move:
                    // The converter's swings go as far on every fixture.
                    fx.pan = Shifted(fx.pan, -fx.panSwing.value);
                    fx.tilt = Shifted(fx.tilt, -fx.tiltSwing.value);
                    fx.moveMotion = AlpsMoveMotion.Fixed;
                    fx.blackoutOnReturn = false;
                    break;
                case AlpsEffectKind.Cone:
                    fx.width = new AlpsSpreadValue(fx.returnWidth);
                    fx.coneMotion = AlpsConeMotion.Fixed;
                    break;
                case AlpsEffectKind.Brightness:
                    fx.level = new AlpsSpreadValue(fx.returnLevel);
                    fx.returnLevel = new AlpsSpreadValue(0f);
                    break;
            }
        }

        private static AlpsSpreadValue Shifted(AlpsSpreadValue value, float by)
        {
            return new AlpsSpreadValue { value = value.value + by, mode = value.mode, first = value.first + by, second = value.second + by };
        }

        // --- Circle ---

        private static List<Draft> ConvertCircle(ClipContext c, AlpsEffect e, Draft draft)
        {
            var drafts = new List<Draft> { draft };
            var fx = draft.Effect;
            var centerTilt = Middle(c, AlpsEffectKind.Move, e.circleCenterTilt, "effect.move.centerTilt");
            var centerPan = Middle(c, AlpsEffectKind.Move, e.circleCenterPan, "effect.move.centerPan");
            var radiusEnds = Middle(c, AlpsEffectKind.Move, e.circleRadius, "common.radius");
            var radius = (radiusEnds.First + radiusEnds.Last) * 0.5f;
            if (!radiusEnds.Same)
            {
                c.Report(AlpsEffectKind.Move, AlpsConversionSeverity.Approximated, "convert.circle.radiusSpread", Number(radius));
            }

            fx.moveMotion = AlpsMoveMotion.Circle;
            fx.tilt = centerTilt.ToSpread();
            fx.pan = centerPan.ToSpread();
            fx.circleRadius = radius;
            fx.circleAspect = e.circleAspect;
            fx.circleDirection = 1;

            var phase = c.Phase;
            if (e.blackoutOnReturn && phase.mode == AlpsPhaseMode.Wave)
            {
                c.Report(AlpsEffectKind.Move, AlpsConversionSeverity.Dropped, "convert.blackout.circle");
            }

            // Where the circle starts and ends a round: a head that holds there between rounds.
            var startTilt = new Ends(CirclePoint(centerTilt.First, centerPan.First, radius, e.circleAspect, 0f).y,
                CirclePoint(centerTilt.Last, centerPan.Last, radius, e.circleAspect, 0f).y);
            var startPan = new Ends(CirclePoint(centerTilt.First, centerPan.First, radius, e.circleAspect, 0f).x,
                CirclePoint(centerTilt.Last, centerPan.Last, radius, e.circleAspect, 0f).x);

            var cycle = SeqBeats(c, Mathf.Max(0f, phase.beatsPerCycle));
            switch (phase.mode)
            {
                case AlpsPhaseMode.InOut:
                    return CircleInOut(c, e, draft, startPan, startTilt);
                case AlpsPhaseMode.Random:
                    if (cycle <= Eps)
                    {
                        break;
                    }

                    c.Report(AlpsEffectKind.Move, AlpsConversionSeverity.Approximated, "convert.circle.random", Number(cycle));
                    draft.Repeat = cycle;
                    Delay(c, phase, cycle, out draft.Lag, out draft.Reverse);
                    Grid(c, draft, cycle, cycle, e.phaseOffset);
                    return drafts;
            }

            var rise = Mathf.Max(0f, phase.rise);
            var fall = Mathf.Max(0f, phase.fall);
            if (phase.mode != AlpsPhaseMode.Wave || cycle <= Eps || (rise < Eps && fall < Eps))
            {
                // It stands on the point every round starts and ends on.
                Still(draft);
                HoldAt(fx, startPan, startTilt);
                return drafts;
            }

            if (phase.fireChance < 1f - Eps)
            {
                c.Report(AlpsEffectKind.Move, AlpsConversionSeverity.Dropped, "convert.fireChance", Percent(Mathf.Clamp01(phase.fireChance)));
            }

            ReportOffset(c, AlpsEffectKind.Move, e, new Timing { Motion = Motion.Wave, Cycle = cycle });
            var direction = phase.inverse ? -1 : 1;
            var later = 0f;
            AlpsEaseType ease;
            draft.Repeat = cycle;
            if (fall < Eps)
            {
                // Round once over the rise, and hold where it ends, which is where it began.
                draft.Hit = Mathf.Abs(rise - 1f) < Eps ? 0f : Mathf.Min(rise, AlpsShowLayout.WaveMaxCycles) * cycle;
                ease = phase.ease;
            }
            else if (rise < Eps)
            {
                // Round back over the fall, after the high hold.
                direction = -direction;
                draft.Hit = Mathf.Abs(fall - 1f) < Eps ? 0f : Mathf.Min(fall, AlpsShowLayout.WaveMaxCycles) * cycle;
                later = Mathf.Max(0f, phase.holdHigh);
                ease = phase.fallEase;
            }
            else
            {
                c.Report(AlpsEffectKind.Move, AlpsConversionSeverity.Approximated, "convert.circle.back");
                draft.Hit = 0f;
                ease = phase.ease;
            }

            if (ease != AlpsEaseType.Linear)
            {
                c.Report(AlpsEffectKind.Move, AlpsConversionSeverity.Approximated, "convert.circle.eased", ease.ToString());
            }

            fx.circleDirection = direction;
            Delay(c, phase, cycle, out draft.Lag, out draft.Reverse);
            Grid(c, draft, cycle, cycle, e.phaseOffset + later);
            return drafts;
        }

        private static void HoldAt(AlpsNoteEffect fx, Ends pan, Ends tilt)
        {
            fx.moveMotion = AlpsMoveMotion.Fixed;
            fx.pan = pan.ToSpread();
            fx.tilt = tilt.ToSpread();
        }

        /// <summary>
        /// A circle on an in / out went round once over the in, held where it began and came back
        /// round over the out. A circle note goes round once over itself, so it becomes a round,
        /// a hold and a round the other way.
        /// </summary>
        private static List<Draft> CircleInOut(ClipContext c, AlpsEffect e, Draft round, Ends startPan, Ends startTilt)
        {
            var phase = c.Phase;
            var drafts = new List<Draft>();
            var delay = phase.InOutDelayBeats(c.Positions) * c.Tempo;
            var reverse = delay < 0f;
            var lag = Mathf.Abs(delay);
            var inBeats = SeqBeats(c, phase.PlayedInBeats);
            var outBeats = SeqBeats(c, phase.PlayedOutBeats);
            var window = Mathf.Max(AlpsNote.Epsilon, c.Length - lag * (c.Positions - 1));
            var inEnd = Mathf.Max(0f, inBeats - c.ClipIn);
            var outStart = window - outBeats;
            if (inEnd > outStart)
            {
                // Where the in and the out overlap the lower one won, so they meet half way.
                inEnd = Mathf.Max(0f, (inEnd + outStart) * 0.5f);
                outStart = inEnd;
            }

            var direction = phase.inverse ? -1 : 1;
            void Add(float from, float to, int turn)
            {
                if (to - from < Eps)
                {
                    return;
                }

                var piece = round.Copy();
                Still(piece);
                piece.Start = c.Start + from;
                piece.Length = to - from;
                piece.Lag = lag;
                piece.Reverse = reverse;
                if (turn == 0)
                {
                    HoldAt(piece.Effect, startPan, startTilt);
                }
                else
                {
                    piece.Effect.circleDirection = turn;
                }

                // Holds run into each other.
                var last = drafts.Count > 0 ? drafts[drafts.Count - 1] : null;
                if (turn == 0 && last != null && last.Effect.moveMotion == AlpsMoveMotion.Fixed)
                {
                    last.Length = piece.Start + piece.Length - last.Start;
                    return;
                }

                drafts.Add(piece);
            }

            Add(0f, inEnd, direction);
            Add(inEnd, outStart, 0);
            Add(outStart, window, -direction);
            Add(window, c.Length, 0);

            var moves = drafts.FindAll(d => d.Effect.moveMotion == AlpsMoveMotion.Circle).Count;
            if (moves > 0)
            {
                c.Report(AlpsEffectKind.Move, AlpsConversionSeverity.Approximated, "convert.circle.inOut");
                var ease = inEnd > Eps ? phase.ease : phase.fallEase;
                if (ease != AlpsEaseType.Linear)
                {
                    c.Report(AlpsEffectKind.Move, AlpsConversionSeverity.Approximated, "convert.circle.eased", ease.ToString());
                }
            }

            if (drafts.Count == 0)
            {
                Still(round);
                HoldAt(round.Effect, startPan, startTilt);
                drafts.Add(round);
            }

            return drafts;
        }

        /// <summary>
        /// A value that has no second value any more: a range holds its middle, which it passed
        /// on every sweep, and says so.
        /// </summary>
        private static Ends Middle(ClipContext c, AlpsEffectKind kind, AlpsAnimatableValue value, string nameKey)
        {
            var low = Low(value);
            if (!Animates(value))
            {
                return low;
            }

            var high = High(value);
            var middle = Ends.Lerp(low, high, 0.5f);
            c.Report(kind, AlpsConversionSeverity.Approximated, "convert.value.range", new Text(nameKey), low.Describe(), high.Describe(), middle.Describe());
            return middle;
        }

        // --- Cone ---

        private static List<Draft> ConvertCone(ClipContext c, AlpsEffect e)
        {
            var draft = NewDraft(c, AlpsEffectKind.Cone);
            var drafts = new List<Draft> { draft };
            var fx = draft.Effect;
            var length = Animates(e.coneLength) ? Low(e.coneLength).Describe() + " → " + High(e.coneLength).Describe() : Low(e.coneLength).Describe();
            c.Report(AlpsEffectKind.Cone, AlpsConversionSeverity.Dropped, "convert.cone.length", length);

            var width = e.coneWidth;
            var low = Low(width);
            var high = High(width);
            if (!Animates(width))
            {
                fx.coneMotion = AlpsConeMotion.Fixed;
                fx.width = low.ToSpread();
                return drafts;
            }

            var timing = Time(c, AlpsEffectKind.Cone, PhaseOf(c, width), PerCycle(c, width), e.phaseOffset, draft, true);
            ReportOffset(c, AlpsEffectKind.Cone, e, timing);
            ShortenInOut(timing, ref low, ref high);
            switch (timing.Motion)
            {
                case Motion.Constant:
                    Still(draft);
                    fx.coneMotion = AlpsConeMotion.Fixed;
                    fx.width = Ends.Lerp(low, high, timing.Constant).ToSpread();
                    return drafts;
                case Motion.Random:
                    fx.coneMotion = AlpsConeMotion.Random;
                    fx.randomMin = Mathf.Min(Mathf.Min(low.First, low.Last), Mathf.Min(high.First, high.Last));
                    fx.randomMax = Mathf.Max(Mathf.Max(low.First, low.Last), Mathf.Max(high.First, high.Last));
                    c.Report(AlpsEffectKind.Cone, AlpsConversionSeverity.Approximated, "convert.random.noise", Number(draft.Repeat));
                    return drafts;
            }

            // A sway rests on its return width and reaches the width by its fade in.
            var swap = timing.Motion == Motion.PerCycle || timing.Inverse;
            fx.coneMotion = AlpsConeMotion.Sway;
            fx.width = (swap ? low : high).ToSpread();
            fx.returnWidth = (swap ? high : low).ToSpread();
            ReportFromBefore(c, AlpsEffectKind.Cone, draft, timing);
            if (InAlone(draft, timing))
            {
                // It holds the width it narrows or opens to, which a sway would leave.
                fx.coneMotion = AlpsConeMotion.Fixed;
                return drafts;
            }

            AddInOutTail(c, drafts, draft, timing);
            return drafts;
        }

        /// <summary>
        /// Whether an in / out has no out: it held the end it rose to until the clip ended and
        /// left the head or the cone there. A note of two values is back on the one it rests on
        /// once it is over, which the next note would fade in from and a head would be held at,
        /// so an in alone becomes a note that holds that end, coming in from what was before it
        /// by its fade in as the note of two values did.
        /// </summary>
        private static bool InAlone(Draft draft, Timing timing)
        {
            return timing.Motion == Motion.InOut && draft.FadeOut < Eps;
        }

        /// <summary>An in / out rose from one end of its range; a note's fade in comes in from what was before it.</summary>
        private static void ReportFromBefore(ClipContext c, AlpsEffectKind kind, Draft draft, Timing timing)
        {
            if (timing.Motion == Motion.InOut && draft.FadeIn > Eps)
            {
                c.Report(kind, AlpsConversionSeverity.Approximated, "convert.inOut.fromBefore");
            }
        }

        // --- Brightness ---

        private static List<Draft> ConvertBrightness(ClipContext c, AlpsEffect e)
        {
            var draft = NewDraft(c, AlpsEffectKind.Brightness);
            var drafts = new List<Draft> { draft };
            var fx = draft.Effect;
            fx.brightnessMotion = AlpsBrightnessMotion.On;
            var value = e.brightness;
            var low = Low(value);
            var high = High(value);
            var fadeIn = SeqBeats(c, Mathf.Max(0f, e.fadeInBeats));
            var fadeOut = SeqBeats(c, Mathf.Max(0f, e.fadeOutBeats));

            if (e.blackoutOnReturn && PhaseOf(c, value).mode == AlpsPhaseMode.Wave)
            {
                c.Report(AlpsEffectKind.Brightness, AlpsConversionSeverity.Dropped, "convert.blackout.brightness");
            }

            if (!Animates(value))
            {
                fx.level = low.ToSpread();
                draft.FadeIn = fadeIn;
                draft.FadeOut = fadeOut;
                draft.FromDark = fadeIn > Eps;
                return drafts;
            }

            var phase = PhaseOf(c, value);
            var timing = Time(c, AlpsEffectKind.Brightness, phase, PerCycle(c, value), e.phaseOffset, draft, true);
            ReportOffset(c, AlpsEffectKind.Brightness, e, timing);
            ShortenInOut(timing, ref low, ref high);
            Ends level;
            Ends rest;
            switch (timing.Motion)
            {
                case Motion.Constant:
                    Still(draft);
                    fx.level = Ends.Lerp(low, high, timing.Constant).ToSpread();
                    draft.FadeIn = fadeIn;
                    draft.FadeOut = fadeOut;
                    draft.FromDark = fadeIn > Eps;
                    return drafts;
                case Motion.Random:
                    fx.brightnessMotion = AlpsBrightnessMotion.Random;
                    fx.randomCount = 0;
                    fx.level = high.ToSpread();
                    draft.FadeIn = draft.Repeat * 0.5f;
                    draft.FadeOut = draft.Repeat * 0.5f;
                    c.Report(AlpsEffectKind.Brightness, AlpsConversionSeverity.Approximated, "convert.random.brightness", Number(draft.Repeat));
                    ReportFadeOnRepeat(c, fadeIn, fadeOut);
                    return drafts;
                case Motion.PerCycle:
                    level = low;
                    rest = high;
                    break;
                default:
                    level = timing.Inverse ? low : high;
                    rest = timing.Inverse ? high : low;
                    break;
            }

            fx.level = level.ToSpread();
            fx.returnLevel = rest.ToSpread();
            var restsLit = Mathf.Abs(rest.First) > Eps || Mathf.Abs(rest.Last) > Eps;

            if (timing.Motion == Motion.InOut)
            {
                if ((fadeIn > Eps && draft.FadeIn > Eps) || (fadeOut > Eps && draft.FadeOut > Eps))
                {
                    c.Report(AlpsEffectKind.Brightness, AlpsConversionSeverity.Approximated, "convert.brightness.fadeCombined");
                }

                draft.FadeIn = Mathf.Max(draft.FadeIn, fadeIn);
                draft.FadeOut = Mathf.Max(draft.FadeOut, fadeOut);
                var from = timing.Inverse ? high : low;
                var fromLit = Mathf.Abs(from.First) > Eps || Mathf.Abs(from.Last) > Eps;
                if (draft.FadeIn > Eps && fromLit)
                {
                    c.Report(AlpsEffectKind.Brightness, AlpsConversionSeverity.Approximated, "convert.inOut.fromBefore");
                }

                // An in that rose from dark came in from dark however the clip before it ended.
                draft.FromDark = draft.FadeIn > Eps && !fromLit;

                AddInOutTail(c, drafts, draft, timing);
                return drafts;
            }

            ReportFadeOnRepeat(c, fadeIn, fadeOut);
            if (timing.Motion == Motion.Wave && phase.fireChance < 1f - Eps)
            {
                var chance = Mathf.Clamp01(phase.fireChance);
                if (chance <= Eps)
                {
                    // A wave that never fires rests where it starts.
                    Still(draft);
                    fx.level = rest.ToSpread();
                    fx.returnLevel = new AlpsSpreadValue(0f);
                    c.Report(AlpsEffectKind.Brightness, AlpsConversionSeverity.Approximated, "convert.fireChance.never");
                    return drafts;
                }

                fx.brightnessMotion = AlpsBrightnessMotion.Random;
                fx.randomCount = Mathf.Abs(chance - 0.5f) < 0.05f ? 0 : Mathf.Clamp(Mathf.RoundToInt(chance * c.Positions), 1, Mathf.Max(1, c.Positions));
                c.Report(AlpsEffectKind.Brightness, AlpsConversionSeverity.Approximated,
                    fx.randomCount == 0 ? "convert.fireChance.half" : "convert.fireChance.random", Percent(chance), fx.randomCount);
                if (restsLit)
                {
                    c.Report(AlpsEffectKind.Brightness, AlpsConversionSeverity.Approximated, "convert.brightness.restRandom", rest.Describe());
                }

                return drafts;
            }

            if (restsLit && draft.FadeIn < Eps && draft.FadeOut < Eps)
            {
                // Brightness keeps the level it rests on only while its note has a fade.
                draft.FadeIn = HairFade;
            }

            return drafts;
        }

        private static void ReportFadeOnRepeat(ClipContext c, float fadeIn, float fadeOut)
        {
            if (fadeIn > Eps || fadeOut > Eps)
            {
                c.Report(AlpsEffectKind.Brightness, AlpsConversionSeverity.Dropped, "convert.brightness.fadeRepeat", Number(fadeIn), Number(fadeOut));
            }
        }

        // --- Flicker ---

        private static List<Draft> ConvertFlicker(ClipContext c, AlpsEffect e)
        {
            var draft = NewDraft(c, AlpsEffectKind.Flicker);
            draft.Effect.flickerSpeed = e.flickerSpeed;
            draft.Effect.flickerStrength = Mathf.Clamp01(e.flickerStrength);
            draft.Effect.flickerFixtureStagger = e.flickerFixtureStagger;
            return new List<Draft> { draft };
        }

        // --- Laser ---

        private static List<Draft> ConvertLaser(ClipContext c, AlpsEffect e)
        {
            var draft = NewDraft(c, AlpsEffectKind.Laser);
            var fx = draft.Effect;
            fx.laserFlatness = Middle(c, AlpsEffectKind.Laser, e.laserFlatness, "effect.laser.flatness").ToSpread();
            fx.laserBeams = Middle(c, AlpsEffectKind.Laser, e.laserBeams, "effect.laser.beams").ToSpread();
            fx.laserThickness = Middle(c, AlpsEffectKind.Laser, e.laserThickness, "effect.laser.thickness").ToSpread();
            fx.laserSpinBeats = SeqBeats(c, e.laserSpinBeats);
            return new List<Draft> { draft };
        }

        // --- Colour and gobo palettes ---

        private static List<Draft> ConvertPalette(ClipContext c, AlpsEffect e)
        {
            var kind = e.kind;
            var isColor = kind == AlpsEffectKind.Color;
            var draft = NewDraft(c, kind);
            var drafts = new List<Draft> { draft };
            var fx = draft.Effect;

            var colors = new List<AlpsColorStop>();
            var gobos = new List<AlpsGoboStop>();
            if (isColor)
            {
                foreach (var stop in e.colorStops ?? new List<AlpsColorStop>())
                {
                    colors.Add(stop != null ? new AlpsColorStop(stop) : new AlpsColorStop());
                }
            }
            else
            {
                foreach (var stop in e.goboStops ?? new List<AlpsGoboStop>())
                {
                    gobos.Add(stop != null ? new AlpsGoboStop(stop) : new AlpsGoboStop());
                }

                fx.goboRotationBeats = SeqBeats(c, e.goboRotationBeats);
                fx.goboFixtureStaggerDegrees = e.goboFixtureStaggerDegrees;
                fx.goboProjectionOff = e.goboProjectionOff;
            }

            var count = isColor ? colors.Count : gobos.Count;
            if (count == 0)
            {
                var key = isColor ? "convert.color.empty" : Mathf.Abs(e.goboRotationBeats) > Eps ? "convert.gobo.turnOnly" : "convert.gobo.empty";
                c.Report(kind, AlpsConversionSeverity.Dropped, key);
                return new List<Draft>();
            }

            var hasGradient = colors.Exists(stop => stop.isGradient);
            var phasing = isColor ? e.colorPhasing : e.goboPhasing;
            var phase = PhaseOf(c, phasing);
            var perCycle = phasing != null && phasing.timing == AlpsTimingMode.PerCycle && phase.mode != AlpsPhaseMode.InOut;
            var animated = count > 1 || hasGradient;
            var cycle = SeqBeats(c, Mathf.Max(0f, phase.beatsPerCycle));

            // One entry for the whole note, a gradient at the point the phase stood at.
            void Hold(int entry, float local)
            {
                Still(draft);
                if (isColor)
                {
                    var stop = colors[entry];
                    fx.colors = new List<AlpsColorStop> { stop.isGradient ? new AlpsColorStop(stop.Evaluate(local)) : stop };
                }
                else
                {
                    fx.gobos = new List<AlpsGoboStop> { gobos[entry] };
                }
            }

            if (!animated)
            {
                Still(draft);
                if (isColor)
                {
                    fx.colors = colors;
                }
                else
                {
                    fx.gobos = gobos;
                }

                return drafts;
            }

            if (phase.mode == AlpsPhaseMode.Wave && phase.fireChance < 1f - Eps)
            {
                c.Report(kind, AlpsConversionSeverity.Dropped, "convert.fireChance", Percent(Mathf.Clamp01(phase.fireChance)));
            }

            switch (phase.mode)
            {
                case AlpsPhaseMode.InOut:
                    return PaletteInOut(c, draft, phase, colors, gobos);
                case AlpsPhaseMode.Random:
                    if (cycle <= Eps)
                    {
                        Hold(0, 0.5f);
                        return drafts;
                    }

                    draft.Repeat = cycle * 0.5f;
                    Delay(c, phase, cycle, out draft.Lag, out draft.Reverse);
                    Grid(c, draft, draft.Repeat, cycle, e.phaseOffset);
                    if (isColor)
                    {
                        fx.colorMotion = AlpsColorMotion.Random;
                        fx.colors = colors;
                        c.Report(kind, AlpsConversionSeverity.Approximated, "convert.random.noise", Number(draft.Repeat));
                    }
                    else
                    {
                        fx.gobos = gobos;
                        draft.GoboCycle = gobos;
                        c.Report(kind, AlpsConversionSeverity.Approximated, "convert.random.gobo", Number(draft.Repeat));
                    }

                    return drafts;
            }

            if (cycle <= Eps)
            {
                // Without a speed the phase stands where it starts, per cycle timing on the first entry.
                var at = WaveAt(phase, 0f);
                var local = at;
                var entry = perCycle ? 0 : EntryAt(at, count, out local);
                Hold(entry, local);
                return drafts;
            }

            ReportOffset(c, kind, e, new Timing { Motion = Motion.Wave, Cycle = cycle });
            Delay(c, phase, cycle, out draft.Lag, out draft.Reverse);
            List<int> entries;
            if (perCycle)
            {
                // One entry per cycle, in order; a gradient is walked by the wave within it.
                entries = new List<int>();
                for (var i = 0; i < count; i++)
                {
                    entries.Add(i);
                }

                if (hasGradient && !Sweeps(phase))
                {
                    c.Report(kind, AlpsConversionSeverity.Approximated, "convert.palette.gradient");
                }
            }
            else
            {
                entries = CycleEntries(phase, count, out var exact);
                var steady = entries.TrueForAll(entry => entry == entries[0]);
                if (steady && !(hasGradient && colors[entries[0]].isGradient))
                {
                    Hold(entries[0], 0f);
                    return drafts;
                }

                if (!exact)
                {
                    c.Report(kind, AlpsConversionSeverity.Approximated, "convert.palette.steps", entries.Count);
                }

                if (hasGradient && !(Sweeps(phase) && entries.Count == count))
                {
                    c.Report(kind, AlpsConversionSeverity.Approximated, "convert.palette.gradient");
                }
            }

            // Per cycle an entry lasts a cycle; within one, the cycle is shared out among its steps.
            draft.Repeat = perCycle ? cycle : cycle / entries.Count;
            Grid(c, draft, draft.Repeat, cycle, e.phaseOffset);
            if (isColor)
            {
                draft.ColorCycle = entries.ConvertAll(entry => new AlpsColorStop(colors[entry]));
                fx.colors = new List<AlpsColorStop>(draft.ColorCycle);
            }
            else
            {
                draft.GoboCycle = entries.ConvertAll(entry => new AlpsGoboStop(gobos[entry]));
                fx.gobos = new List<AlpsGoboStop>(draft.GoboCycle);
            }

            return drafts;
        }

        /// <summary>A wave that rises evenly over the whole cycle and drops back, the sawtooth a gradient walks once per hit.</summary>
        private static bool Sweeps(AlpsPhaseSettings phase)
        {
            return Mathf.Abs(phase.rise - 1f) < Eps && phase.holdHigh < Eps && phase.fall < Eps && phase.ease == AlpsEaseType.Linear && !phase.inverse;
        }

        /// <summary>
        /// A palette on an in / out walked up through its entries over the in and back down over
        /// the out. A note flows one entry per note or hit, so each stretch on one entry becomes a
        /// note of its own, all with the in / out's lag.
        /// </summary>
        private static List<Draft> PaletteInOut(ClipContext c, Draft draft, AlpsPhaseSettings phase, List<AlpsColorStop> colors, List<AlpsGoboStop> gobos)
        {
            var isColor = draft.Kind == AlpsEffectKind.Color;
            var count = isColor ? colors.Count : gobos.Count;
            var delay = phase.InOutDelayBeats(c.Positions) * c.Tempo;
            var lag = Mathf.Abs(delay);
            var runs = InOutRuns(c, phase, count, lag);
            var drafts = new List<Draft>();
            foreach (var run in runs)
            {
                if (run.End - run.Start < Eps)
                {
                    continue;
                }

                var piece = draft.Copy();
                Still(piece);
                piece.Start = c.Start + run.Start;
                piece.Length = run.End - run.Start;
                piece.Lag = lag;
                piece.Reverse = delay < 0f;
                if (isColor)
                {
                    piece.Effect.colors = new List<AlpsColorStop> { new AlpsColorStop(colors[run.Entry]) };
                }
                else
                {
                    piece.Effect.gobos = new List<AlpsGoboStop> { new AlpsGoboStop(gobos[run.Entry]) };
                }

                drafts.Add(piece);
            }

            if (drafts.Count > 1)
            {
                c.Report(draft.Kind, AlpsConversionSeverity.Approximated, "convert.palette.inOut", drafts.Count);
            }

            if (colors.Exists(stop => stop.isGradient))
            {
                c.Report(draft.Kind, AlpsConversionSeverity.Approximated, "convert.palette.gradient");
            }

            return drafts;
        }

        // --- Even and odd ---

        /// <summary>
        /// An even and an odd half of one effect become one note: values that differ between
        /// the halves become odd and even values (a swing's amounts too, so halves sweeping
        /// opposite ranges cross like scissors), palettes that flow half a round apart one
        /// palette with a colour offset, and halves half a cycle apart take turns through the
        /// lag. Halves that differ in more keep the even half's note for both.
        /// </summary>
        private static List<Draft> MergeParity(ClipContext c, AlpsEffectKind kind, List<Draft> even, List<Draft> odd)
        {
            if (even.Count == 1 && odd.Count == 1)
            {
                var a = even[0];
                var b = odd[0];
                if (MergeValues(a, b, out var merged))
                {
                    if (SameTiming(a, b))
                    {
                        b.Effect = merged;
                        return odd;
                    }

                    if (HalfApart(a, b))
                    {
                        // Odd positions, counted from 1, are the first, third and so on, which the
                        // odd half's grid plays. Half an interval more lag per position moves every
                        // second one by half an interval, onto the even half's grid.
                        b.Effect = merged;
                        b.Lag += b.Repeat * 0.5f;
                        c.Report(kind, AlpsConversionSeverity.Approximated, "convert.parity.turns");
                        return odd;
                    }
                }
            }

            if (even.Count == 0 && odd.Count == 0)
            {
                return even;
            }

            c.Report(kind, AlpsConversionSeverity.Approximated, "convert.parity.dropped");
            return even.Count > 0 ? even : odd;
        }

        private static bool Near(float a, float b)
        {
            return Mathf.Abs(a - b) < Eps;
        }

        private static bool SameTiming(Draft a, Draft b)
        {
            return Near(a.Start, b.Start) && Near(a.Length, b.Length) && Near(a.FadeIn, b.FadeIn) && Near(a.FadeOut, b.FadeOut)
                   && Near(a.Lag, b.Lag) && Near(a.Repeat, b.Repeat) && Near(a.Hit, b.Hit) && Near(a.ClipIn, b.ClipIn)
                   && a.Shape == b.Shape && a.Reverse == b.Reverse && a.Slot0 == b.Slot0;
        }

        /// <summary>Two repeating halves alike but for where their hits fall, half an interval apart.</summary>
        private static bool HalfApart(Draft a, Draft b)
        {
            if (!a.Repeats || !b.Repeats || a.ColorCycle != null || a.GoboCycle != null)
            {
                return false;
            }

            var apart = Mathf.Repeat(a.ClipIn - b.ClipIn, a.Repeat);
            return Near(a.Start, b.Start) && Near(a.Length, b.Length) && Near(a.FadeIn, b.FadeIn) && Near(a.FadeOut, b.FadeOut)
                   && Near(a.Lag, b.Lag) && Near(a.Repeat, b.Repeat) && Near(a.Hit, b.Hit) && a.Shape == b.Shape && a.Reverse == b.Reverse
                   && Mathf.Abs(apart - a.Repeat * 0.5f) < Eps;
        }

        private delegate AlpsSpreadValue Field(AlpsNoteEffect effect);

        private delegate void SetField(AlpsNoteEffect effect, AlpsSpreadValue value);

        /// <summary>
        /// The effect of both halves, with the values in which they differ as odd and even
        /// values, or false where they differ in anything else.
        /// </summary>
        private static bool MergeValues(Draft even, Draft odd, out AlpsNoteEffect merged)
        {
            merged = new AlpsNoteEffect(odd.Effect);
            var other = new AlpsNoteEffect(even.Effect);
            var fields = new (Field get, SetField set)[]
            {
                (f => f.pan, (f, v) => f.pan = v),
                (f => f.tilt, (f, v) => f.tilt = v),
                (f => f.panSwing, (f, v) => f.panSwing = v),
                (f => f.tiltSwing, (f, v) => f.tiltSwing = v),
                (f => f.level, (f, v) => f.level = v),
                (f => f.returnLevel, (f, v) => f.returnLevel = v),
                (f => f.width, (f, v) => f.width = v),
                (f => f.returnWidth, (f, v) => f.returnWidth = v),
                (f => f.laserFlatness, (f, v) => f.laserFlatness = v),
                (f => f.laserBeams, (f, v) => f.laserBeams = v),
                (f => f.laserThickness, (f, v) => f.laserThickness = v),
            };
            foreach (var field in fields)
            {
                var oddValue = field.get(merged);
                var evenValue = field.get(other);
                if (JsonUtility.ToJson(oddValue) == JsonUtility.ToJson(evenValue))
                {
                    continue;
                }

                if (oddValue.mode != AlpsSpreadMode.Same || evenValue.mode != AlpsSpreadMode.Same)
                {
                    return false;
                }

                var both = AlpsSpreadValue.OddEven(oddValue.value, evenValue.value);
                field.set(merged, both);
                field.set(other, new AlpsSpreadValue(both));
            }

            if (!SameStops(merged.colors, other.colors) || !SameStops(odd.ColorCycle, even.ColorCycle))
            {
                // The even half flowing the odd half's palette half a round on is the odd half's
                // palette moved on by half its entries per order position: odd positions, counted
                // from 1, are 0, 2, 4 from the start and land on whole rounds, even ones half a
                // round on.
                if (!HalfRoundOn(odd, even))
                {
                    return false;
                }

                var half = odd.ColorCycle.Count / 2;
                merged.colorOffset = half;
                other.colorOffset = half;
                other.colors = merged.colors;
            }

            if (!SameGobos(merged.gobos, other.gobos) || !SameGobos(odd.GoboCycle, even.GoboCycle))
            {
                return false;
            }

            var mergedColors = merged.colors;
            merged.colors = null;
            other.colors = null;
            var same = JsonUtility.ToJson(merged) == JsonUtility.ToJson(other);
            merged.colors = mergedColors;
            return same;
        }

        /// <summary>
        /// Whether the two halves flow palettes of an even number of entries, the even half's
        /// the odd half's turned by half of them.
        /// </summary>
        private static bool HalfRoundOn(Draft odd, Draft even)
        {
            var a = odd.ColorCycle;
            var b = even.ColorCycle;
            if (a == null || b == null || a.Count != b.Count || a.Count < 2 || a.Count % 2 != 0
                || odd.Effect.colorMotion != AlpsColorMotion.Flow || even.Effect.colorMotion != AlpsColorMotion.Flow
                || Mathf.Abs(odd.Effect.colorOffset) > Eps || Mathf.Abs(even.Effect.colorOffset) > Eps)
            {
                return false;
            }

            var half = a.Count / 2;
            var turned = new List<AlpsColorStop>();
            for (var i = 0; i < a.Count; i++)
            {
                turned.Add(a[(i + half) % a.Count]);
            }

            return SameStops(turned, b);
        }

        private static bool SameStops(List<AlpsColorStop> a, List<AlpsColorStop> b)
        {
            if (a == null || b == null)
            {
                return a == b;
            }

            if (a.Count != b.Count)
            {
                return false;
            }

            for (var i = 0; i < a.Count; i++)
            {
                if (a[i].isGradient != b[i].isGradient || a[i].color != b[i].color)
                {
                    return false;
                }

                if (a[i].isGradient)
                {
                    for (var s = 0; s <= 8; s++)
                    {
                        if (a[i].Evaluate(s / 8f) != b[i].Evaluate(s / 8f))
                        {
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        private static bool SameGobos(List<AlpsGoboStop> a, List<AlpsGoboStop> b)
        {
            if (a == null || b == null)
            {
                return a == b;
            }

            if (a.Count != b.Count)
            {
                return false;
            }

            for (var i = 0; i < a.Count; i++)
            {
                if (a[i].goboIndex != b[i].goboIndex)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
