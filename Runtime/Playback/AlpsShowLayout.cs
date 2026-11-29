using UnityEngine;

#if UDONSHARP
using UdonSharp;
#endif

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// The layout of a compiled show: the strides and columns of the flat arrays the
    /// compiler (<see cref="AlpsShowCompiler"/>) writes and the GPU evaluator
    /// (<c>Runtime/Gpu/AlpsEvaluator.hlsl</c>) reads, and the order maths the compiler runs once
    /// so playback never has to.
    ///
    /// A show is the notes of an <see cref="AlpsSequence"/>: note rows, effect rows, a tempo
    /// table that turns the time into a beat, colour rows, gobo entries, the positions table, a
    /// time index in beats, the target index and the fixture defaults. The shader mirrors every
    /// constant here, so a layout change touches the compiler, the shader and this together. Ints
    /// travel inside float arrays and are read back with <see cref="ToInt"/>.
    /// </summary>
#if UDONSHARP
    public class AlpsShowLayout : UdonSharpBehaviour
#else
    public class AlpsShowLayout : MonoBehaviour
#endif
    {
        /// <summary>Header slot 0 of the show data holds this, so a show of another layout is told apart.</summary>
        public const int Version = 3;

        // --- Header slots of the show data, mirrored in the shader ---------------------------

        public const int HeaderVersion = 0;
        public const int HeaderNotes = 1;
        public const int HeaderNoteCount = 2;
        public const int HeaderEffects = 3;
        public const int HeaderTempo = 4;
        public const int HeaderColors = 5;
        public const int HeaderGobos = 6;
        public const int HeaderPositions = 7;
        /// <summary>Offset of the bucket ranges, <see cref="KindCount"/> entries per bucket and one more.</summary>
        public const int HeaderBucketStart = 8;
        public const int HeaderBucketCount = 9;
        public const int HeaderBucketNotes = 10;
        /// <summary>Length of a time bucket in beats.</summary>
        public const int HeaderBucketBeats = 11;
        public const int HeaderGroupCount = 12;
        public const int HeaderGroups = 13;
        public const int HeaderGroupIndex = 14;
        public const int HeaderFixtureCount = 15;
        public const int HeaderDefaults = 16;
        public const int HeaderFixtureInfo = 17;
        public const int HeaderGroupColumns = 18;
        public const int HeaderChannelFixtures = 19;
        public const int HeaderAim = 20;
        public const int HeaderPenlight = 21;
        public const int HeaderPenlightAreas = 22;
        /// <summary>Number of tempo rows, at least 1.</summary>
        public const int HeaderTempoCount = 23;
        /// <summary>The beat where time bucket 0 starts.</summary>
        public const int HeaderBucketOrigin = 24;
        public const int HeaderEffectCount = 25;

        // --- Enum values, mirrored from the model --------------------------------------------

        // AlpsEffectKind.
        public const int KindMove = 0;
        public const int KindCone = 1;
        public const int KindColor = 2;
        public const int KindBrightness = 3;
        public const int KindFlicker = 4;
        public const int KindGobo = 5;
        public const int KindLaser = 6;
        public const int KindCount = 7;

        // The motion of each kind, in the order of its segmented control.
        public const int MoveFixed = 0;
        public const int MoveSwing = 1;
        public const int MoveCircle = 2;
        public const int MoveRandom = 3;
        public const int MoveTrack = 4;
        public const int BrightnessOn = 0;
        public const int BrightnessChase = 1;
        public const int BrightnessRandom = 2;
        public const int ColorFlow = 0;
        public const int ColorRandom = 1;
        public const int ConeFixed = 0;
        public const int ConeSway = 1;
        public const int ConeRandom = 2;

        // AlpsFadeShape.
        public const int ShapeSine = 0;
        public const int ShapePush = 1;

        // AlpsOrderMode. A note orders normally or in reverse; random belongs to the old clips.
        public const int OrderNormal = 0;
        public const int OrderReverse = 1;
        public const int OrderRandom = 2;

        // AlpsSpreadMode.
        public const int SpreadSame = 0;
        public const int SpreadSpread = 1;
        public const int SpreadOddEven = 2;

        public const int GoboOff = 1;

        // --- The old clips' phase, which only their inspector still draws --------------------

        public const int PhaseWave = 0;
        public const int PhaseRandom = 1;
        public const int PhaseInOut = 2;

        // AlpsInOutMode: which ends of an in / out phase move.
        public const int InOutInOnly = 0;
        public const int InOutBoth = 1;
        public const int InOutOutOnly = 2;

        /// <summary>Most cycles one wave of the old clips' phase lasts.</summary>
        public const int WaveMaxCycles = 3;

        // --- Note rows -----------------------------------------------------------------------
        // One row per note the evaluator sees: every note of the sequence on a track with a
        // target, and every piece of a group's copies the notes over them leave. A note that
        // repeats stays one row however many copies it plays. Rows are sorted by kind, then by
        // track (list order), then by start on their lane (stable), which is also the order that
        // breaks ties. Positions and lengths are in beats.

        public const int NoteStart = 0;
        /// <summary>Start plus length, copies included.</summary>
        public const int NoteEnd = 1;
        public const int NoteKind = 2;
        /// <summary>Index of the track in the sequence's list: the priority, and the lane within a kind.</summary>
        public const int NoteTrack = 3;
        public const int NoteEffect = 4;
        /// <summary>Target index into the group index.</summary>
        public const int NoteTarget = 5;
        /// <summary>Offset into the positions table, two entries per member.</summary>
        public const int NotePositions = 6;
        /// <summary>Order positions the note counts over (<see cref="SpreadPositions"/>).</summary>
        public const int NotePositionCount = 7;
        /// <summary>Beats, of one hit, already cut to the hit or the note.</summary>
        public const int NoteFadeIn = 8;
        public const int NoteFadeOut = 9;
        public const int NoteShape = 10;
        /// <summary>Beats later per order position.</summary>
        public const int NoteLag = 11;
        /// <summary>Interval in beats, 0 for a note that does not repeat.</summary>
        public const int NoteRepeat = 12;
        /// <summary>Length of one hit: the interval when hit is 0, at most 16 intervals.</summary>
        public const int NoteHit = 13;
        /// <summary>Where the first hit inside the note starts.</summary>
        public const int NoteFirstHit = 14;
        /// <summary>1 when the note starts with its own first hit (clip in 0).</summary>
        public const int NoteSource = 15;
        /// <summary>The note's number among the notes and hits of its lane.</summary>
        public const int NoteOrd = 16;
        /// <summary>Row of the note before it on its lane, -1 for none.</summary>
        public const int NotePrev = 17;
        /// <summary>1 when that note ends where this one starts.</summary>
        public const int NotePrevAbuts = 18;
        /// <summary>Brightness on with fades: it goes back to its return level.</summary>
        public const int NoteHasReturn = 19;
        /// <summary>Start minus clip in: where the rhythm, a gobo's and a laser's turn count from.</summary>
        public const int NoteOrigin = 20;
        /// <summary>1 for a move that leaves a pose (every motion but tracking).</summary>
        public const int NotePose = 21;
        public const int NoteStride = 22;

        // --- Effect rows ---------------------------------------------------------------------
        // One row per note of the sequence; a group's copies share their note's row. A spread
        // value takes three columns: its mode, then its value (Same), its first value and its
        // step per order position (Spread, already divided over the note's positions), or its odd
        // and even values (OddEven). The evaluator reads a + b * k, or a or b by k's parity.

        public const int EffectKind = 0;
        public const int EffectMotion = 1;
        /// <summary>First colour row, or first gobo entry.</summary>
        public const int EffectPaletteStart = 2;
        public const int EffectPaletteCount = 3;
        public const int EffectSeed = 4;
        public const int EffectScalarA = 5;
        public const int EffectScalarB = 6;
        /// <summary>The frames pass reads a tracking move's speed here.</summary>
        public const int EffectScalarC = 7;
        /// <summary>The frames pass reads a tracking move's user here, -1 for none.</summary>
        public const int EffectScalarD = 8;
        public const int EffectScalarE = 9;
        public const int EffectScalarF = 10;
        public const int EffectScalarG = 11;
        public const int EffectScalarH = 12;
        public const int EffectScalarI = 13;
        public const int EffectScalarJ = 14;
        public const int EffectScalarK = 15;
        public const int EffectScalarL = 16;
        public const int EffectValue0 = 17;
        public const int EffectValue1 = 20;
        public const int EffectValue2 = 23;
        public const int EffectValue3 = 26;
        public const int EffectStride = 29;
        public const int ValueMode = 0;
        public const int ValueA = 1;
        public const int ValueB = 2;

        // What the scalars and values hold, by kind. A column a kind does not list is 0.
        public const int MoveTrackSpeed = EffectScalarC;
        public const int MoveTrackUser = EffectScalarD;
        public const int MoveBlackout = EffectScalarE;
        /// <summary>Beats.</summary>
        public const int MoveBlackoutFadeIn = EffectScalarF;
        /// <summary>Beats.</summary>
        public const int MoveBlackoutFadeOut = EffectScalarG;
        /// <summary>Degrees.</summary>
        public const int MoveCircleRadius = EffectScalarH;
        public const int MoveCircleAspect = EffectScalarI;
        /// <summary>1 or -1.</summary>
        public const int MoveCircleDirection = EffectScalarJ;
        public const int MoveRandomPan = EffectScalarK;
        public const int MoveRandomTilt = EffectScalarL;
        public const int MovePan = EffectValue0;
        public const int MoveTilt = EffectValue1;
        /// <summary>Degrees either side of pan, per order position like the pan it swings around.</summary>
        public const int MoveSwingPan = EffectValue2;
        /// <summary>Degrees either side of tilt.</summary>
        public const int MoveSwingTilt = EffectValue3;

        public const int BrightnessChaseCount = EffectScalarA;
        public const int BrightnessChaseEvery = EffectScalarB;
        public const int BrightnessChaseBounce = EffectScalarC;
        public const int BrightnessRandomCount = EffectScalarD;
        /// <summary>Percent.</summary>
        public const int BrightnessLevel = EffectValue0;
        /// <summary>Percent.</summary>
        public const int BrightnessReturnLevel = EffectValue1;

        /// <summary>Entries a flowing palette moves on per order position.</summary>
        public const int ColorOffset = EffectScalarA;

        public const int ConeRandomMin = EffectScalarA;
        public const int ConeRandomMax = EffectScalarB;
        public const int ConeWidth = EffectValue0;
        public const int ConeReturnWidth = EffectValue1;

        /// <summary>Per second.</summary>
        public const int FlickerSpeed = EffectScalarA;
        public const int FlickerStrength = EffectScalarB;
        /// <summary>Per order position.</summary>
        public const int FlickerStagger = EffectScalarC;

        /// <summary>Beats per turn, 0 for none.</summary>
        public const int GoboRotationBeats = EffectScalarA;
        /// <summary>Degrees per order position.</summary>
        public const int GoboStagger = EffectScalarB;
        /// <summary>Read on the CPU only (<see cref="AlpsProjection"/>).</summary>
        public const int GoboProjectionOff = EffectScalarC;

        /// <summary>Beats per turn, 0 for none.</summary>
        public const int LaserSpinBeats = EffectScalarA;
        public const int LaserFlatness = EffectValue0;
        public const int LaserBeams = EffectValue1;
        public const int LaserThickness = EffectValue2;

        // --- Tempo rows ----------------------------------------------------------------------
        // Row 0 is beat 0 at the sequence's first beat with its tempo, then one row per tempo
        // change, sorted by beat. A time before row 0 runs at row 0's tempo, so beats before 0
        // exist.

        public const int TempoBeat = 0;
        public const int TempoSeconds = 1;
        public const int TempoBeatsPerSecond = 2;
        public const int TempoStride = 3;

        // --- Colour rows ---------------------------------------------------------------------

        public const int CurveSamples = 16;
        public const int ColorIsGradient = 0;
        public const int ColorSolid = 1;
        public const int ColorGradient = 4;
        public const int ColorStride = ColorGradient + CurveSamples * 3;

        // --- Frame channels ------------------------------------------------------------------

        public const int FramePan = 0;
        public const int FrameTilt = 1;
        /// <summary>Brightness on the 0..100 scale, blackout on return already applied.</summary>
        public const int FrameBrightness = 2;
        public const int FrameRed = 3;
        public const int FrameGreen = 4;
        public const int FrameBlue = 5;
        public const int FrameConeWidth = 6;
        /// <summary>No note writes it any more, so it keeps the fixture's default.</summary>
        public const int FrameConeLength = 7;
        public const int FrameGobo = 8;
        public const int FrameGoboRotation = 9;
        /// <summary>Flicker multiplier on brightness, 1 when nothing flickers.</summary>
        public const int FrameBrightnessScale = 10;
        /// <summary>Row of the tracking move effect plus one, 0 when not tracking.</summary>
        public const int FrameTrackEffect = 11;
        /// <summary>
        /// The fixture's own cone mesh length. No note writes it, so it keeps the captured
        /// default, and the cone length scales the mesh relative to it.
        /// </summary>
        public const int FrameConeMeshLength = 12;
        /// <summary>
        /// How flat a laser's cone is, in percent: 0 is a round cone and 100 a fan. Only a
        /// laser reads this and the three channels after it, and one no laser note drives
        /// keeps what its material says.
        /// </summary>
        public const int FrameLaserFlatness = 13;
        /// <summary>Beams around a laser's cone. The grid rounds it, since they come whole.</summary>
        public const int FrameLaserBeams = 14;
        /// <summary>Thickness of a laser's beams, in percent of <see cref="AlpsShowPlayer.LaserMaxThickness"/>.</summary>
        public const int FrameLaserThickness = 15;
        /// <summary>How far a laser's beams have gone round its cone, in degrees.</summary>
        public const int FrameLaserSpin = 16;
        public const int FrameStride = 17;

        /// <summary>
        /// 1 while a tracking head is aimed at its user. Only the GPU frames hold it, right
        /// after the channels, so the next frame knows to follow instead of jumping.
        /// </summary>
        public const int FrameAimed = 17;

        /// <summary>
        /// The token of the show that drew the frame, which only the GPU frames hold. Pan and
        /// tilt start from the previous frame only when the same show drew it.
        /// </summary>
        public const int FrameShowToken = 18;

        /// <summary>
        /// 1 while a head stays where a tracked user left it, which only the GPU frames hold,
        /// so it keeps doing so until a move note turns it again.
        /// </summary>
        public const int FrameTrackHeld = 19;

        // --- Evaluation constants, mirrored in the shader -------------------------------------

        /// <summary>
        /// Tolerance of the evaluator on comparisons of beats. 1e-4 beats is 0.05 ms at 120 bpm,
        /// above the float step of a beat below beat 1024, and far below any note's length. Past
        /// beat 2048 the float step is more than twice Eps, so the evaluator compares differences
        /// of beats, never a beat against another moved by Eps, and counts a repeating note's
        /// pieces from its first hit, which keeps it exact to a float step however late.
        /// </summary>
        public const float Eps = 1e-4f;

        /// <summary>
        /// The farthest beat the evaluator keeps to 1/128 of a beat, which is a float's step
        /// there. The compiler warns past it.
        /// </summary>
        public const float MaxExactBeat = 65536f;

        /// <summary>The most notes and hits a lane counts exactly in a float, 2^24. The compiler warns past it.</summary>
        public const int MaxExactCount = 16777216;

        /// <summary>How far back "comes in from what was before" walks.</summary>
        public const int MaxDepth = 8;

        /// <summary>A hit can run on over this many intervals.</summary>
        public const int HitMax = 16;

        /// <summary>
        /// Most order positions a random light ranks: as many fixtures as a show's frames hold
        /// (AlpsGpuAssets.FrameRows), since the segments of multi light bars and the slots of
        /// penlight areas are order positions too.
        /// </summary>
        public const int MaxPositions = 1300;

        /// <summary>Shortest time bucket in beats, and most buckets a show gets.</summary>
        public const float MinBucketBeats = 1f;
        public const int MaxBuckets = 4096;

        /// <summary>How far past its ends a note is listed in buckets, so the evaluator's Eps never misses it.</summary>
        public const float BucketMargin = 4f * Eps;

        // ==================================================================================
        // Helpers the compiler runs once
        // ==================================================================================

        public static int ToInt(float value)
        {
            return Mathf.RoundToInt(value);
        }

        /// <summary>
        /// Deterministic 0..1 hash of an integer pair, which the old clips' random order and
        /// the arrangement's still use. Float based on purpose, since integer overflow is not
        /// something to rely on inside Udon.
        /// </summary>
        public static float Hash01(int a, int b)
        {
            var x = Mathf.Sin(a * 12.9898f + b * 78.233f) * 43758.5453f;
            return x - Mathf.Floor(x);
        }

        /// <summary>How many fixture groups a group of <paramref name="fixtureCount"/> fixtures forms.</summary>
        public static int GroupCount(int fixtureCount, int groupSize)
        {
            var size = Mathf.Max(1, groupSize);
            return Mathf.Max(1, (Mathf.Max(1, fixtureCount) + size - 1) / size);
        }

        /// <summary>
        /// Order position k of the fixture at list index <paramref name="fixtureIndex"/>.
        /// Grouping is applied first, then the symmetric fold, then the order.
        ///
        /// Symmetric folds the groups onto the second half, counted outward from the middle,
        /// so both halves share their positions. The order then counts over that half: normal
        /// starts in the middle, so a spread puts its first value there and its last at the
        /// edges, reverse starts at the edges, and random (the old clips' and the arrangement's
        /// only) shuffles the half so each pair stays mirrored.
        /// The compiler writes every note's positions into the positions table once, so
        /// playback never runs this.
        /// </summary>
        public static int OrderPosition(int order, bool symmetric, int seed, int fixtureIndex, int fixtureCount, int groupSize)
        {
            var groups = GroupCount(fixtureCount, groupSize);
            var group = Mathf.Clamp(Mathf.Max(0, fixtureIndex) / Mathf.Max(1, groupSize), 0, groups - 1);

            var slots = groups;
            var slot = group;
            if (symmetric)
            {
                slots = groups - groups / 2;
                slot = Mathf.Max(group, groups - 1 - group) - groups / 2;
            }

            if (order == OrderReverse)
            {
                return slots - 1 - slot;
            }

            if (order == OrderRandom)
            {
                // Rank of this slot's hash among all slots: a seeded permutation without arrays.
                var own = Hash01(slot, seed);
                var rank = 0;
                for (var other = 0; other < slots; other++)
                {
                    var value = Hash01(other, seed);
                    if (value < own || (value == own && other < slot))
                    {
                        rank++;
                    }
                }

                return rank;
            }

            return slot;
        }

        /// <summary>
        /// True for fixtures on the first half of a symmetric order, whatever it counts in.
        /// Their pan is mirrored, so both halves turn away from the center together. A middle
        /// fixture is not mirrored.
        /// </summary>
        public static bool IsMirrored(bool symmetric, int fixtureIndex, int fixtureCount, int groupSize)
        {
            if (!symmetric)
            {
                return false;
            }

            var groups = GroupCount(fixtureCount, groupSize);
            var group = Mathf.Clamp(Mathf.Max(0, fixtureIndex) / Mathf.Max(1, groupSize), 0, groups - 1);
            return 2 * group < groups - 1;
        }

        /// <summary>
        /// How many order positions a spread is divided across: every fixture group, or with
        /// symmetric on only one half of them.
        /// </summary>
        public static int SpreadPositions(bool symmetric, int fixtureCount, int groupSize)
        {
            var groups = GroupCount(fixtureCount, groupSize);
            if (symmetric)
            {
                return Mathf.Max(1, groups - groups / 2);
            }

            return groups;
        }

        /// <summary>
        /// The per order position step of a value spread that runs from <paramref name="first"/>
        /// at the first position to <paramref name="last"/> at the last. A lone position has no
        /// step and keeps the first value.
        /// </summary>
        public static float StepFromSpread(float first, float last, bool symmetric, int fixtureCount, int groupSize)
        {
            var positions = SpreadPositions(symmetric, fixtureCount, groupSize);
            return positions > 1 ? (last - first) / (positions - 1) : 0f;
        }
    }
}
