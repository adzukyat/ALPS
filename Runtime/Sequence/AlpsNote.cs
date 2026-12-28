using System;
using UnityEngine;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// A note on a lane of the ALPS timeline: one effect on one track, from a start for a
    /// length in beats. A note that repeats is its first hit and copies of it, one every
    /// <see cref="repeat"/> beats, and <see cref="length"/> is the whole stretch the copies fill.
    /// The first hit comes in from what was before the note, each copy from the copy before it.
    /// </summary>
    [Serializable]
    public class AlpsNote
    {
        /// <summary>How many intervals a hit longer than its interval can run on over.</summary>
        public const int HitMax = 16;

        /// <summary>Beats shorter than this count as none.</summary>
        public const float Epsilon = 1e-6f;

        /// <summary>Unique among the notes of the sequence, from <see cref="AlpsSequence.NewId"/>.</summary>
        public int id;
        /// <summary>The <see cref="AlpsSequenceTrack.id"/> the note is on.</summary>
        public int track;
        /// <summary>The lane of the track the note is on, and which fields of <see cref="effect"/> count.</summary>
        public AlpsEffectKind kind;

        /// <summary>Beat the note starts on. Beats before 0 run before the music's first beat.</summary>
        public float start;
        /// <summary>Beats the note lasts, its copies included.</summary>
        public float length;
        /// <summary>Beats of one hit's fade in.</summary>
        public float fadeIn;
        /// <summary>Beats of one hit's fade out. Only some effects fade out (<see cref="UsesFadeOut"/>).</summary>
        public float fadeOut;
        public AlpsFadeShape shape = AlpsFadeShape.Sine;
        /// <summary>Beats each order position plays the note and its copies later than the one before.</summary>
        public float lag;
        /// <summary>Beats from the start of a hit to the start of the next. 0 does not repeat.</summary>
        public float repeat;
        /// <summary>Beats of one hit while the note repeats, 0 for the whole interval. It may be longer than the interval.</summary>
        public float hit;
        /// <summary>
        /// Set by a split: how far into its rhythm the back of a split note starts, so its hits
        /// stay where they were. A piece with a clip in has no first hit of its own.
        /// </summary>
        public float clipIn;

        /// <summary>How many fixtures in a row count as one order position.</summary>
        public int fixtureGroupSize = 1;
        /// <summary><see cref="AlpsOrderMode.Normal"/> or <see cref="AlpsOrderMode.Reverse"/>. A note has no random order.</summary>
        public AlpsOrderMode order = AlpsOrderMode.Normal;
        /// <summary>Counts the order from the middle outward and mirrors the pan of the first half.</summary>
        public bool symmetric;
        /// <summary>The <see cref="AlpsNoteGroup.id"/> the note is in, 0 for none.</summary>
        public int group;

        public AlpsNoteEffect effect;

        public AlpsNote()
        {
            // Made here rather than where it is declared, so a copy does not make one to throw away.
            effect = new AlpsNoteEffect();
        }

        /// <summary>A deep copy, id included.</summary>
        public AlpsNote(AlpsNote other)
        {
            id = other.id;
            track = other.track;
            kind = other.kind;
            start = other.start;
            length = other.length;
            fadeIn = other.fadeIn;
            fadeOut = other.fadeOut;
            shape = other.shape;
            lag = other.lag;
            repeat = other.repeat;
            hit = other.hit;
            clipIn = other.clipIn;
            fixtureGroupSize = other.fixtureGroupSize;
            order = other.order;
            symmetric = other.symmetric;
            group = other.group;
            effect = other.effect != null ? new AlpsNoteEffect(other.effect) : null;
        }

        /// <summary>The beat the note ends on, its copies included.</summary>
        public float End => start + length;

        public bool Repeats => repeat > 0f;

        /// <summary>
        /// Beats of one hit: the note's own length while it repeats (the interval when
        /// <see cref="hit"/> is 0, at most <see cref="HitMax"/> intervals), else its whole length.
        /// </summary>
        public float HitLength => Repeats ? (hit > 0f ? Mathf.Min(hit, repeat * HitMax) : repeat) : length;

        /// <summary>How many times the note plays, itself included: 1 when it does not repeat, maybe a fraction for a last copy cut short.</summary>
        public float Times => Repeats ? length / repeat : 1f;

        /// <summary>
        /// Beats from the note's start to its first hit's start. 0 but for the back of a split
        /// note, whose rhythm goes on <see cref="clipIn"/> beats in, so its first whole hit
        /// starts where the next interval does.
        /// </summary>
        public float FirstHit
        {
            get
            {
                if (!Repeats)
                {
                    return 0f;
                }

                var into = Mod(clipIn, repeat);
                return into > 1e-9f && repeat - into > 1e-9f ? repeat - into : 0f;
            }
        }

        /// <summary>Beats the two fades share: one hit while the note repeats, else the whole note.</summary>
        public float FadeRoom => Repeats ? HitLength : length;

        /// <summary>Whether the note's effect fades in. A gobo changes at once.</summary>
        public bool UsesFadeIn => kind != AlpsEffectKind.Gobo;

        /// <summary>
        /// Whether the note's effect fades out: brightness,
        /// flicker, and a move or cone with two values. The others hold their value to the end.
        /// </summary>
        public bool UsesFadeOut => kind == AlpsEffectKind.Brightness || kind == AlpsEffectKind.Flicker
            || (effect != null && effect.HasTwoValues(kind));

        /// <summary>Whether the note's effect has two values a hit moves between (a swing or a sway).</summary>
        public bool HasTwoValues => effect != null && effect.HasTwoValues(kind);

        /// <summary>
        /// Keeps the two fades within <see cref="FadeRoom"/>: a note made shorter than its fades
        /// keeps them meeting, each the share of it it had.
        /// A fade out the effect does not use is left as it is.
        /// </summary>
        public void FitFades()
        {
            var room = FadeRoom;
            var fadeOutUsed = UsesFadeOut ? fadeOut : 0f;
            var sum = fadeIn + fadeOutUsed;
            if (!(sum > room + Epsilon))
            {
                return;
            }

            var scale = room / sum;
            fadeIn = Round6(fadeIn * scale);
            if (fadeOutUsed > 0f)
            {
                fadeOut = Round6(fadeOutUsed * scale);
            }
        }

        /// <summary>The remainder that keeps the sign of <paramref name="n"/>.</summary>
        public static float Mod(float a, float n)
        {
            return ((a % n) + n) % n;
        }

        /// <summary>Rounds to six decimals, which derived beats keep.</summary>
        public static float Round6(float x)
        {
            return (float)(Math.Round(x * 1e6) / 1e6);
        }
    }
}
