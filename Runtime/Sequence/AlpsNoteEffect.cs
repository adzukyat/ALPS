using System;
using System.Collections.Generic;
using UnityEngine;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// What a note plays: one concrete class for every kind, of which the note's
    /// <see cref="AlpsNote.kind"/> says which fields count. An effect says what and where; when,
    /// how long, how often and how the fades move belong to the note. Every field starts at the
    /// default a new note of its kind gets, so a set saved before a field existed loads it as that.
    /// Angles are degrees, levels percent (100 is full), times beats unless they say otherwise.
    /// </summary>
    [Serializable]
    public class AlpsNoteEffect : ISerializationCallbackReceiver
    {
        /// <summary>
        /// The layout <see cref="version"/> marks. Effects saved before it had one swing amount
        /// per axis for every fixture (<see cref="swingPan"/>, <see cref="swingTilt"/>), which
        /// <see cref="OnAfterDeserialize"/> turns into the same value for every position.
        /// </summary>
        private const int CurrentVersion = 1;

        // --- Move ---
        public AlpsMoveMotion moveMotion = AlpsMoveMotion.Fixed;
        /// <summary>Where the head points, the middle of a swing, a circle or a random move.</summary>
        public AlpsSpreadValue pan;
        public AlpsSpreadValue tilt;
        /// <summary>
        /// How far a swing goes to either side of pan, in degrees, which may differ along the
        /// order positions. A negative amount swings the other way first, so odd and even
        /// fixtures with opposite amounts cross like scissors.
        /// </summary>
        public AlpsSpreadValue panSwing;
        /// <summary>How far a swing goes to either side of tilt, in degrees, like <see cref="panSwing"/>.</summary>
        public AlpsSpreadValue tiltSwing;
        /// <summary>
        /// A swing is lit only on its way out, from the hit's start until its fade out, and dark
        /// on the way back and while it rests between hits.
        /// </summary>
        public bool blackoutOnReturn;
        /// <summary>Beats the light takes to come up at the start of the way out.</summary>
        public float blackoutFadeIn;
        /// <summary>Beats the light takes to go dark before the end of the way out.</summary>
        public float blackoutFadeOut;
        /// <summary>Opening angle from pan and tilt to the ring a circle traces.</summary>
        public float circleRadius = 14f;
        /// <summary>Width over height of the ring. 1 is a circle.</summary>
        public float circleAspect = 1f;
        /// <summary>1 or -1, the way the circle turns.</summary>
        public int circleDirection = 1;
        /// <summary>How far a random move picks to either side of pan.</summary>
        public float randomPan = 60f;
        /// <summary>How far a random move picks to either side of tilt.</summary>
        public float randomTilt = 20f;
        /// <summary>The user a tracking head follows, by display name. Empty follows anyone.</summary>
        public string trackUserName = string.Empty;
        /// <summary>How fast a tracking head turns toward its user. Counted in seconds, not beats.</summary>
        public float trackSpeed = 5.5f;

        // --- Brightness ---
        public AlpsBrightnessMotion brightnessMotion = AlpsBrightnessMotion.On;
        /// <summary>The level a lit fixture takes, 0 to 200 percent.</summary>
        public AlpsSpreadValue level;
        /// <summary>
        /// The level brightness that is on goes back to by its fade out, rests on between hits
        /// and rises from in its copies. It counts only while the note has a fade.
        /// </summary>
        public AlpsSpreadValue returnLevel;
        /// <summary>How many fixtures a chase lights at once.</summary>
        public int chaseCount = 2;
        /// <summary>A chase takes a step every this many notes or hits of its lane.</summary>
        public int chaseEvery = 1;
        /// <summary>A chase goes back and forth instead of round.</summary>
        public bool chaseBounce;
        /// <summary>How many fixtures a random light lights. 0 lights each one or not by chance.</summary>
        public int randomCount = 4;

        // --- Colour ---
        public AlpsColorMotion colorMotion = AlpsColorMotion.Flow;
        /// <summary>
        /// The colours, at least one. An entry may be a gradient, walked once over a hit from its
        /// start to its natural end.
        /// </summary>
        public List<AlpsColorStop> colors;
        /// <summary>
        /// How many entries further each order position's colour is, when the colours flow: 1
        /// gives each fixture the next colour of its neighbour, 0 the same one. A fraction mixes
        /// an entry with the one after it. A random pick does not use it.
        /// </summary>
        public float colorOffset;

        // --- Cone ---
        public AlpsConeMotion coneMotion = AlpsConeMotion.Fixed;
        /// <summary>Width of the beam in degrees. A sway reaches it by its fade in.</summary>
        public AlpsSpreadValue width;
        /// <summary>The width a sway starts from, goes back to and rests on between hits.</summary>
        public AlpsSpreadValue returnWidth;
        /// <summary>The narrowest width a random cone picks.</summary>
        public float randomMin = 6f;
        /// <summary>The widest width a random cone picks.</summary>
        public float randomMax = 30f;

        // --- Flicker ---
        /// <summary>How fast the light flickers. Counted in seconds, not beats.</summary>
        public float flickerSpeed = 12f;
        /// <summary>How deep it dims at most, 0 to 1. The note's fades scale it.</summary>
        public float flickerStrength = 0.3f;
        /// <summary>How far apart in the noise neighbouring fixtures flicker.</summary>
        public float flickerFixtureStagger = 0.6f;

        // --- Gobo ---
        /// <summary>The gobos, at least one, flowing one per note or hit like colours.</summary>
        public List<AlpsGoboStop> gobos;
        /// <summary>Beats a gobo takes to turn once, counted from the note's first hit. 0 does not turn.</summary>
        public float goboRotationBeats;
        /// <summary>How much further each order position's gobo stands, in degrees.</summary>
        public float goboFixtureStaggerDegrees;
        /// <summary>Hides the pattern the light projects while the beam keeps its gobo (composed on the CPU).</summary>
        public bool goboProjectionOff;

        // --- Laser ---
        /// <summary>How flat the cone is, in percent: 0 is round, 100 a fan.</summary>
        public AlpsSpreadValue laserFlatness;
        /// <summary>Beams around the cone, rounded to whole beams.</summary>
        public AlpsSpreadValue laserBeams;
        /// <summary>Thickness of a beam in percent of the thickest a laser draws.</summary>
        public AlpsSpreadValue laserThickness;
        /// <summary>Beats the beams take to go once round the cone. 0 leaves them standing.</summary>
        public float laserSpinBeats;

        /// <summary>Seed of whatever the effect picks at random.</summary>
        public int seed;

        /// <summary>The swing's pan amount as saved before version 1, for every position alike.</summary>
        [SerializeField, HideInInspector] private float swingPan = 40f;
        /// <summary>The swing's tilt amount as saved before version 1.</summary>
        [SerializeField, HideInInspector] private float swingTilt;

        /// <summary>
        /// Missing from anything saved before <see cref="CurrentVersion"/>, so it reads as 0
        /// there. Every save writes the current one.
        /// </summary>
        [SerializeField, HideInInspector] private int version;

        /// <summary>The gobo a new gobo note shows: VRSL's first pattern after the open beam.</summary>
        public const int DefaultGoboIndex = AlpsGoboStop.OffIndex + 1;

        /// <summary>
        /// A new effect at every default. The values and lists are made here rather than where
        /// they are declared, so the copy constructor does not make them twice.
        /// </summary>
        public AlpsNoteEffect()
        {
            pan = new AlpsSpreadValue(0f);
            tilt = new AlpsSpreadValue(35f);
            panSwing = new AlpsSpreadValue(40f);
            tiltSwing = new AlpsSpreadValue(0f);
            level = new AlpsSpreadValue(100f);
            returnLevel = new AlpsSpreadValue(0f);
            colors = DefaultColors();
            width = new AlpsSpreadValue(12f);
            returnWidth = new AlpsSpreadValue(30f);
            gobos = DefaultGobos();
            laserFlatness = new AlpsSpreadValue(50f);
            laserBeams = new AlpsSpreadValue(8f);
            laserThickness = new AlpsSpreadValue(100f);
        }

        public AlpsNoteEffect(AlpsNoteEffect other)
        {
            moveMotion = other.moveMotion;
            pan = Copy(other.pan, 0f);
            tilt = Copy(other.tilt, 35f);
            panSwing = Copy(other.panSwing, 40f);
            tiltSwing = Copy(other.tiltSwing, 0f);
            blackoutOnReturn = other.blackoutOnReturn;
            blackoutFadeIn = other.blackoutFadeIn;
            blackoutFadeOut = other.blackoutFadeOut;
            circleRadius = other.circleRadius;
            circleAspect = other.circleAspect;
            circleDirection = other.circleDirection;
            randomPan = other.randomPan;
            randomTilt = other.randomTilt;
            trackUserName = other.trackUserName;
            trackSpeed = other.trackSpeed;

            brightnessMotion = other.brightnessMotion;
            level = Copy(other.level, 100f);
            returnLevel = Copy(other.returnLevel, 0f);
            chaseCount = other.chaseCount;
            chaseEvery = other.chaseEvery;
            chaseBounce = other.chaseBounce;
            randomCount = other.randomCount;

            colorMotion = other.colorMotion;
            colorOffset = other.colorOffset;
            colors = new List<AlpsColorStop>();
            if (other.colors != null)
            {
                foreach (var stop in other.colors)
                {
                    colors.Add(stop != null ? new AlpsColorStop(stop) : null);
                }
            }

            coneMotion = other.coneMotion;
            width = Copy(other.width, 12f);
            returnWidth = Copy(other.returnWidth, 30f);
            randomMin = other.randomMin;
            randomMax = other.randomMax;

            flickerSpeed = other.flickerSpeed;
            flickerStrength = other.flickerStrength;
            flickerFixtureStagger = other.flickerFixtureStagger;

            gobos = new List<AlpsGoboStop>();
            if (other.gobos != null)
            {
                foreach (var stop in other.gobos)
                {
                    gobos.Add(stop != null ? new AlpsGoboStop(stop) : null);
                }
            }

            goboRotationBeats = other.goboRotationBeats;
            goboFixtureStaggerDegrees = other.goboFixtureStaggerDegrees;
            goboProjectionOff = other.goboProjectionOff;

            laserFlatness = Copy(other.laserFlatness, 50f);
            laserBeams = Copy(other.laserBeams, 8f);
            laserThickness = Copy(other.laserThickness, 100f);
            laserSpinBeats = other.laserSpinBeats;

            seed = other.seed;
        }

        /// <summary>
        /// A new effect of <paramref name="kind"/> with the defaults a new note starts with:
        /// the first motion of the kind, and every value as a new note of it starts.
        /// </summary>
        public static AlpsNoteEffect Create(AlpsEffectKind kind)
        {
            // Every field already starts at its kind's default, so the kind changes nothing yet.
            // It stays the one place a kind would start differently.
            return new AlpsNoteEffect();
        }

        /// <summary>
        /// Whether the effect has two values a hit moves between, a swing or a sway: it goes
        /// from the second to the first by the fade in, back by the fade out, and rests on the
        /// second between hits.
        /// </summary>
        public bool HasTwoValues(AlpsEffectKind kind)
        {
            return (kind == AlpsEffectKind.Move && moveMotion == AlpsMoveMotion.Swing)
                || (kind == AlpsEffectKind.Cone && coneMotion == AlpsConeMotion.Sway);
        }

        /// <summary>The colours a new colour note has: white.</summary>
        public static List<AlpsColorStop> DefaultColors()
        {
            return new List<AlpsColorStop> { new AlpsColorStop(Color.white) };
        }

        /// <summary>The gobos a new gobo note has: <see cref="DefaultGoboIndex"/>.</summary>
        public static List<AlpsGoboStop> DefaultGobos()
        {
            return new List<AlpsGoboStop> { new AlpsGoboStop(DefaultGoboIndex) };
        }

        public void OnBeforeSerialize()
        {
            version = CurrentVersion;
        }

        public void OnAfterDeserialize()
        {
            if (version < CurrentVersion)
            {
                panSwing = new AlpsSpreadValue(swingPan);
                tiltSwing = new AlpsSpreadValue(swingTilt);
            }

            version = CurrentVersion;
        }

        /// <summary>
        /// Whether <paramref name="other"/> holds the same values, as a save of each would write
        /// them (the version stamp aside, which every save writes as the current one). Part of
        /// <see cref="AlpsSequence.SameAs"/>.
        /// </summary>
        public bool SameAs(AlpsNoteEffect other)
        {
            if (other == null)
            {
                return false;
            }

            if (moveMotion != other.moveMotion || !Same(pan, other.pan) || !Same(tilt, other.tilt) || !Same(panSwing, other.panSwing)
                || !Same(tiltSwing, other.tiltSwing) || blackoutOnReturn != other.blackoutOnReturn || blackoutFadeIn != other.blackoutFadeIn
                || blackoutFadeOut != other.blackoutFadeOut || circleRadius != other.circleRadius || circleAspect != other.circleAspect
                || circleDirection != other.circleDirection || randomPan != other.randomPan || randomTilt != other.randomTilt
                || trackUserName != other.trackUserName || trackSpeed != other.trackSpeed)
            {
                return false;
            }

            if (brightnessMotion != other.brightnessMotion || !Same(level, other.level) || !Same(returnLevel, other.returnLevel)
                || chaseCount != other.chaseCount || chaseEvery != other.chaseEvery || chaseBounce != other.chaseBounce
                || randomCount != other.randomCount)
            {
                return false;
            }

            if (colorMotion != other.colorMotion || colorOffset != other.colorOffset || !SameColors(colors, other.colors))
            {
                return false;
            }

            if (coneMotion != other.coneMotion || !Same(width, other.width) || !Same(returnWidth, other.returnWidth)
                || randomMin != other.randomMin || randomMax != other.randomMax)
            {
                return false;
            }

            if (flickerSpeed != other.flickerSpeed || flickerStrength != other.flickerStrength || flickerFixtureStagger != other.flickerFixtureStagger)
            {
                return false;
            }

            if (!SameGobos(gobos, other.gobos) || goboRotationBeats != other.goboRotationBeats
                || goboFixtureStaggerDegrees != other.goboFixtureStaggerDegrees || goboProjectionOff != other.goboProjectionOff)
            {
                return false;
            }

            if (!Same(laserFlatness, other.laserFlatness) || !Same(laserBeams, other.laserBeams) || !Same(laserThickness, other.laserThickness)
                || laserSpinBeats != other.laserSpinBeats)
            {
                return false;
            }

            return seed == other.seed && swingPan == other.swingPan && swingTilt == other.swingTilt;
        }

        private static bool Same(AlpsSpreadValue a, AlpsSpreadValue b)
        {
            if (a == null || b == null)
            {
                return a == b;
            }

            return a.value == b.value && a.mode == b.mode && a.first == b.first && a.second == b.second;
        }

        private static bool SameColors(List<AlpsColorStop> a, List<AlpsColorStop> b)
        {
            var count = a != null ? a.Count : 0;
            if (count != (b != null ? b.Count : 0))
            {
                return false;
            }

            for (var i = 0; i < count; i++)
            {
                var x = a[i];
                var y = b[i];
                if (x == null || y == null)
                {
                    if (x != y)
                    {
                        return false;
                    }

                    continue;
                }

                // Color's == forgives small differences; a save does not.
                if (x.isGradient != y.isGradient || !x.color.Equals(y.color) || !SameGradient(x.gradient, y.gradient))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool SameGradient(Gradient a, Gradient b)
        {
            if (a == null || b == null)
            {
                return a == b;
            }

            if (a.mode != b.mode)
            {
                return false;
            }

            var colorsA = a.colorKeys;
            var colorsB = b.colorKeys;
            var alphasA = a.alphaKeys;
            var alphasB = b.alphaKeys;
            if (colorsA.Length != colorsB.Length || alphasA.Length != alphasB.Length)
            {
                return false;
            }

            for (var i = 0; i < colorsA.Length; i++)
            {
                if (!colorsA[i].color.Equals(colorsB[i].color) || colorsA[i].time != colorsB[i].time)
                {
                    return false;
                }
            }

            for (var i = 0; i < alphasA.Length; i++)
            {
                if (alphasA[i].alpha != alphasB[i].alpha || alphasA[i].time != alphasB[i].time)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool SameGobos(List<AlpsGoboStop> a, List<AlpsGoboStop> b)
        {
            var count = a != null ? a.Count : 0;
            if (count != (b != null ? b.Count : 0))
            {
                return false;
            }

            for (var i = 0; i < count; i++)
            {
                var x = a[i];
                var y = b[i];
                if (x == null || y == null ? x != y : x.goboIndex != y.goboIndex)
                {
                    return false;
                }
            }

            return true;
        }

        private static AlpsSpreadValue Copy(AlpsSpreadValue value, float fallback)
        {
            return value != null ? new AlpsSpreadValue(value) : new AlpsSpreadValue(fallback);
        }
    }
}
