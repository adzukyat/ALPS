using System.Collections.Generic;
using AdzukiSoft.ALPS;
using UnityEngine;

/// <summary>
/// A value along the order positions, as a note's inspector row sets it: one number for every
/// fixture, a spread from the first position to the last (S), or odd and even positions taking
/// turns (OE).
/// </summary>
public struct V
{
    private float _a;
    private float _b;
    private AlpsSpreadMode _mode;

    public static implicit operator V(float value)
    {
        return new V { _a = value, _b = value };
    }

    /// <summary><paramref name="first"/> at the first order position, <paramref name="last"/> at the last.</summary>
    public static V S(float first, float last)
    {
        return new V { _mode = AlpsSpreadMode.Spread, _a = first, _b = last };
    }

    /// <summary>The odd order positions, counted from 1, take <paramref name="odd"/> and the even ones <paramref name="even"/>.</summary>
    public static V OE(float odd, float even)
    {
        return new V { _mode = AlpsSpreadMode.OddEven, _a = odd, _b = even };
    }

    public AlpsSpreadValue Value
    {
        get
        {
            switch (_mode)
            {
                case AlpsSpreadMode.Spread:
                    return AlpsSpreadValue.Spread(_a, _b);
                case AlpsSpreadMode.OddEven:
                    return AlpsSpreadValue.OddEven(_a, _b);
                default:
                    return new AlpsSpreadValue(_a);
            }
        }
    }
}

/// <summary>
/// The effects the demo's notes play, the way the ALPS timeline's add effect list makes them.
/// An effect says what and where; the note says when, how often and how it fades.
/// </summary>
public static class Fx
{
    // --- Move -----------------------------------------------------------------------------

    /// <summary>The heads at one tilt and pan.</summary>
    public static AlpsNoteEffect Aim(V tilt, V pan)
    {
        var effect = new AlpsNoteEffect { moveMotion = AlpsMoveMotion.Fixed };
        effect.tilt = tilt.Value;
        effect.pan = pan.Value;
        return effect;
    }

    /// <summary>
    /// A swing between two poses: each hit goes from tilt and pan less the swing to tilt and
    /// pan plus it by the note's fade in, back by its fade out, and rests on the first between hits.
    /// The swing may differ along the order: odd and even amounts of opposite sign cross the
    /// fixtures like scissors.
    /// </summary>
    public static AlpsNoteEffect Swing(V tilt, V pan, V swingTilt, V swingPan)
    {
        var effect = Aim(tilt, pan);
        effect.moveMotion = AlpsMoveMotion.Swing;
        effect.tiltSwing = swingTilt.Value;
        effect.panSwing = swingPan.Value;
        return effect;
    }

    /// <summary>A swing from <paramref name="from"/> to <paramref name="to"/> in tilt alone.</summary>
    public static AlpsNoteEffect TiltSwing(float from, float to, V pan)
    {
        return Swing((from + to) * 0.5f, pan, (to - from) * 0.5f, 0f);
    }

    /// <summary>A swing from <paramref name="from"/> to <paramref name="to"/> in pan alone.</summary>
    public static AlpsNoteEffect PanSwing(V tilt, float from, float to)
    {
        return Swing(tilt, (from + to) * 0.5f, 0f, (to - from) * 0.5f);
    }

    /// <summary>Dark while a swing goes back, with fades of its own in beats.</summary>
    public static AlpsNoteEffect Blackout(this AlpsNoteEffect effect, float fadeIn = 0.12f, float fadeOut = 0.3f)
    {
        effect.blackoutOnReturn = true;
        effect.blackoutFadeIn = fadeIn;
        effect.blackoutFadeOut = fadeOut;
        return effect;
    }

    /// <summary>A ring around a direction, once round per hit. An aspect above 1 widens it in pan.</summary>
    public static AlpsNoteEffect Circle(V tilt, V pan, float radius, float aspect = 1f, int direction = 1)
    {
        var effect = Aim(tilt, pan);
        effect.moveMotion = AlpsMoveMotion.Circle;
        effect.circleRadius = radius;
        effect.circleAspect = aspect;
        effect.circleDirection = direction;
        return effect;
    }

    /// <summary>A new pose at random around tilt and pan on every hit, within the ranges given to either side.</summary>
    public static AlpsNoteEffect Wander(V tilt, V pan, float tiltRange, float panRange, int seed)
    {
        var effect = Aim(tilt, pan);
        effect.moveMotion = AlpsMoveMotion.Random;
        effect.randomTilt = tiltRange;
        effect.randomPan = panRange;
        effect.seed = seed;
        return effect;
    }

    /// <summary>Follows a player while the show plays. The preview keeps the pose of the tracks above.</summary>
    public static AlpsNoteEffect Follow(string userName, float speed = 5.5f)
    {
        return new AlpsNoteEffect { moveMotion = AlpsMoveMotion.Track, trackUserName = userName, trackSpeed = speed };
    }

    // --- Brightness -----------------------------------------------------------------------

    /// <summary>
    /// Lit at <paramref name="level"/> percent. While the note has fades it falls back to
    /// <paramref name="rest"/> by its fade out, rests there between hits and rises from there.
    /// </summary>
    public static AlpsNoteEffect Lit(V level, V rest = default)
    {
        var effect = new AlpsNoteEffect { brightnessMotion = AlpsBrightnessMotion.On };
        effect.level = level.Value;
        effect.returnLevel = rest.Value;
        return effect;
    }

    /// <summary>Lights <paramref name="count"/> fixtures picked anew on every hit.</summary>
    public static AlpsNoteEffect Sparkle(int count, int seed, float level = 100f)
    {
        var effect = Lit(level);
        effect.brightnessMotion = AlpsBrightnessMotion.Random;
        effect.randomCount = count;
        effect.seed = seed;
        return effect;
    }

    // --- Colour ---------------------------------------------------------------------------

    /// <summary>One colour, or colours that flow, the next one on every note or hit of the lane.</summary>
    public static AlpsNoteEffect Colors(params Color[] colors)
    {
        var effect = new AlpsNoteEffect { colorMotion = AlpsColorMotion.Flow, colors = new List<AlpsColorStop>() };
        foreach (var color in colors)
        {
            effect.colors.Add(new AlpsColorStop(color));
        }

        return effect;
    }

    /// <summary>
    /// Each fixture in the order <paramref name="colors"/> entries further on than the one before
    /// it: 1 puts neighbours on colours in turn from the first hit.
    /// </summary>
    public static AlpsNoteEffect Offset(this AlpsNoteEffect effect, float colors)
    {
        effect.colorOffset = colors;
        return effect;
    }

    /// <summary>One of the colours at random on every hit.</summary>
    public static AlpsNoteEffect RandomColors(int seed, params Color[] colors)
    {
        var effect = Colors(colors);
        effect.colorMotion = AlpsColorMotion.Random;
        effect.seed = seed;
        return effect;
    }

    /// <summary>A gradient walked once over every hit, so a lag lays it along the fixtures.</summary>
    public static AlpsNoteEffect Gradient(params Color[] keys)
    {
        var effect = new AlpsNoteEffect { colorMotion = AlpsColorMotion.Flow, colors = new List<AlpsColorStop>() };
        effect.colors.Add(new AlpsColorStop { isGradient = true, gradient = MakeGradient(keys) });
        return effect;
    }

    public static Gradient MakeGradient(params Color[] keys)
    {
        var gradient = new Gradient();
        var count = Mathf.Min(keys.Length, 8);
        var colorKeys = new GradientColorKey[count];
        for (var i = 0; i < count; i++)
        {
            colorKeys[i] = new GradientColorKey(keys[i], count > 1 ? i / (count - 1f) : 0f);
        }

        gradient.SetKeys(colorKeys, new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        return gradient;
    }

    // --- Beam -----------------------------------------------------------------------------

    /// <summary>The cone's width in degrees.</summary>
    public static AlpsNoteEffect Cone(V width)
    {
        var effect = new AlpsNoteEffect { coneMotion = AlpsConeMotion.Fixed };
        effect.width = width.Value;
        return effect;
    }

    /// <summary>A cone that opens to <paramref name="width"/> on every hit and rests at <paramref name="rest"/>.</summary>
    public static AlpsNoteEffect Sway(V width, V rest)
    {
        var effect = Cone(width);
        effect.coneMotion = AlpsConeMotion.Sway;
        effect.returnWidth = rest.Value;
        return effect;
    }

    /// <summary>
    /// Gobos by VRSL number, 1 for the open beam, the next one on every note or hit. They turn
    /// once round every <paramref name="turnBeats"/> beats, each fixture
    /// <paramref name="staggerDegrees"/> further than the one before it.
    /// </summary>
    public static AlpsNoteEffect Gobo(float turnBeats, float staggerDegrees, params int[] gobos)
    {
        var effect = new AlpsNoteEffect { gobos = new List<AlpsGoboStop>() };
        foreach (var gobo in gobos)
        {
            effect.gobos.Add(new AlpsGoboStop(gobo));
        }

        effect.goboRotationBeats = turnBeats;
        effect.goboFixtureStaggerDegrees = staggerDegrees;
        return effect;
    }

    /// <summary>
    /// Turns a mirror ball once round every <paramref name="beats"/> beats, counted from the
    /// note's start. A ball no note turns keeps to its own slow speed.
    /// </summary>
    public static AlpsNoteEffect Turn(float beats)
    {
        return Gobo(beats, 0f, AlpsGoboStop.OffIndex);
    }

    /// <summary>
    /// A laser's beams: how flat its cone is in percent, from a round cone at 0 to a fan at
    /// 100, how many beams it has, how thick they are in percent, and the beats they take to go
    /// once round the cone, 0 to leave them standing. Left out, a value is the demo's fan.
    /// </summary>
    public static AlpsNoteEffect Laser(V? flatness = null, V? beams = null, V? thickness = null, float spinBeats = 0f)
    {
        var effect = new AlpsNoteEffect();
        effect.laserFlatness = (flatness ?? AlpsDemoRig.LaserFanFlatness).Value;
        effect.laserBeams = (beams ?? AlpsDemoRig.LaserFanBeams).Value;
        effect.laserThickness = (thickness ?? AlpsDemoRig.LaserFanThickness).Value;
        effect.laserSpinBeats = spinBeats;
        return effect;
    }

    public static AlpsNoteEffect Flicker(float speed, float strength, float stagger = 0.6f)
    {
        return new AlpsNoteEffect { flickerSpeed = speed, flickerStrength = strength, flickerFixtureStagger = stagger };
    }
}

/// <summary>How a note plays its effect, written after the note the way its inspector card reads.</summary>
public static class Play
{
    /// <summary>Repeats every <paramref name="beats"/> beats. A hit shorter than that leaves a rest after it, a longer one runs on into the next.</summary>
    public static AlpsNote Every(this AlpsNote note, float beats, float hit = 0f)
    {
        note.repeat = beats;
        note.hit = hit;
        return note;
    }

    /// <summary>Fades in from what was before over <paramref name="fadeIn"/> beats, and out over <paramref name="fadeOut"/>, on every hit.</summary>
    public static AlpsNote Fade(this AlpsNote note, float fadeIn, float fadeOut = 0f)
    {
        note.fadeIn = fadeIn;
        note.fadeOut = fadeOut;
        return note;
    }

    /// <summary>Each order position plays the note this many beats after the one before it.</summary>
    public static AlpsNote Lag(this AlpsNote note, float beats)
    {
        note.lag = beats;
        return note;
    }

    /// <summary>Counts the fixtures from the middle outward, both sides alike, and mirrors pan.</summary>
    public static AlpsNote Sym(this AlpsNote note)
    {
        note.symmetric = true;
        return note;
    }

    public static AlpsNote Reverse(this AlpsNote note)
    {
        note.order = AlpsOrderMode.Reverse;
        return note;
    }

    /// <summary>Fades that move fast and settle, both ways, for what hits.</summary>
    public static AlpsNote Push(this AlpsNote note)
    {
        note.shape = AlpsFadeShape.Push;
        return note;
    }

    /// <summary>
    /// The rhythm was already going before the note starts, the way the back of a split note
    /// goes on with it: every order position is on its hits from the note's first beat, where
    /// a lag would otherwise keep the later ones on what was before.
    /// </summary>
    public static AlpsNote Running(this AlpsNote note)
    {
        note.clipIn = note.repeat;
        return note;
    }

    /// <summary>The rhythm started <paramref name="beats"/> before the note, so its hits fall that much earlier in their interval.</summary>
    public static AlpsNote ClipIn(this AlpsNote note, float beats)
    {
        note.clipIn = beats;
        return note;
    }
}

/// <summary>The demo's colours, saturated the way stage light is.</summary>
public static class Ink
{
    public static readonly Color White = new Color(1f, 1f, 1f);
    public static readonly Color Warm = new Color(1f, 0.78f, 0.52f);
    public static readonly Color Ice = new Color(0.7f, 0.88f, 1f);
    public static readonly Color Blue = new Color(0.05f, 0.18f, 1f);
    public static readonly Color Azure = new Color(0.15f, 0.45f, 1f);
    public static readonly Color DeepBlue = new Color(0.03f, 0.04f, 0.75f);
    public static readonly Color Cyan = new Color(0f, 0.78f, 1f);
    public static readonly Color Teal = new Color(0f, 1f, 0.62f);
    public static readonly Color Green = new Color(0.1f, 1f, 0.15f);
    public static readonly Color Yellow = new Color(1f, 0.85f, 0f);
    public static readonly Color Amber = new Color(1f, 0.5f, 0.03f);
    public static readonly Color Red = new Color(1f, 0.02f, 0.02f);
    public static readonly Color Magenta = new Color(1f, 0f, 0.7f);
    public static readonly Color Violet = new Color(0.45f, 0.08f, 1f);
    public static readonly Color Lavender = new Color(0.6f, 0.48f, 1f);

    /// <summary>Once round the colour wheel, ending where it starts so a scroll has no seam.</summary>
    public static readonly Color[] Rainbow = { Red, Yellow, Green, Cyan, Blue, Magenta, Red };
}
