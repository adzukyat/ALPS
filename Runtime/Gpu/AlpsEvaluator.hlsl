// The show evaluator. Reads the compiled show from one float texture laid out by
// AlpsShowPlayer.PackShowData and gives the frame of one fixture at a time in sequence seconds,
// for the preview and the Udon player alike.
//
// It reads the show only through AlpsRead, has no recursion, and only scalars, small fixed
// arrays and bounded loops, which is what a pixel shader runs. Every index and constant here
// mirrors AlpsShowLayout and PackShowData. Changing the layout on one side means changing it
// here too.
//
// How a frame is made:
//   1. The time becomes a beat through the tempo table, and the beat picks a time bucket.
//   2. The bucket's moves give the held pose: the move that ended last before the beat.
//   3. For each kind, the bucket's notes are walked in order (track, then lane position). Each
//      lane (a track's notes of that kind) the fixture belongs to gives its active note, the last
//      one under way, and AlpsComposeLane turns it into the lane's value: it walks back over what
//      the note comes in from (at most ALPS_MAX_DEPTH steps), then folds forward, blending each
//      piece over what was before it by its fade in weight. A lane covers the tracks above it.
//   4. Channels no lane drives keep the fixture's default, brightness is dark unless lit, and a
//      move's blackout on return darkens it last.
//
// The shader compiles in seconds only because each piece is evaluated at one place in the
// code: AlpsEvalPiece is called only from the fold loop of AlpsComposeLane, and AlpsComposeLane
// only from the bucket loop, whose held pose is an extra first pass rather than a second call.
// Calling them from more places has the compiler inline them over and over.

#ifndef ALPS_EVALUATOR_INCLUDED
#define ALPS_EVALUATOR_INCLUDED

Texture2D<float> _AlpsData;
float _AlpsTime;

// --- Data texture header, mirrored from AlpsShowLayout and AlpsShowPlayer.PackShowData ---

#define ALPS_DATA_WIDTH 1024
#define ALPS_HEADER_NOTES 1
#define ALPS_HEADER_NOTE_COUNT 2
#define ALPS_HEADER_EFFECTS 3
#define ALPS_HEADER_TEMPO 4
#define ALPS_HEADER_COLORS 5
#define ALPS_HEADER_GOBOS 6
#define ALPS_HEADER_POSITIONS 7
#define ALPS_HEADER_BUCKET_START 8
#define ALPS_HEADER_BUCKET_COUNT 9
#define ALPS_HEADER_BUCKET_NOTES 10
#define ALPS_HEADER_BUCKET_BEATS 11
#define ALPS_HEADER_GROUP_COUNT 12
#define ALPS_HEADER_GROUPS 13
#define ALPS_HEADER_GROUP_INDEX 14
#define ALPS_HEADER_FIXTURE_COUNT 15
#define ALPS_HEADER_DEFAULTS 16
#define ALPS_HEADER_FIXTURE_INFO 17
#define ALPS_HEADER_GROUP_COLUMNS 18
#define ALPS_HEADER_CHANNEL_FIXTURES 19
#define ALPS_HEADER_AIM 20
#define ALPS_HEADER_PENLIGHT 21
#define ALPS_HEADER_PENLIGHT_AREAS 22
#define ALPS_HEADER_TEMPO_COUNT 23
#define ALPS_HEADER_BUCKET_ORIGIN 24
#define ALPS_HEADER_EFFECT_COUNT 25

#define ALPS_FIXTURE_INFO_STRIDE 8
// AlpsShowPlayer.InfoIdleSpin, how fast a mirror ball's gobo angle turns where no gobo turns it.
#define ALPS_INFO_IDLE_SPIN 6
#define ALPS_AIM_STRIDE 12
#define ALPS_MAX_FIXTURES 348

// The penlight areas, mirrored from AlpsShowPlayer.GpuPenlightAreaStride and what it holds.
#define ALPS_PENLIGHT_AREAS 4
#define ALPS_PENLIGHT_SLOTS 64
#define ALPS_PENLIGHT_SLOT_COUNT 0
#define ALPS_PENLIGHT_SHAPE 1
#define ALPS_PENLIGHT_SIZE 2
#define ALPS_PENLIGHT_MATRIX 4
#define ALPS_PENLIGHT_FIRST_SLOT 16
#define ALPS_PENLIGHT_STRIDE (ALPS_PENLIGHT_FIRST_SLOT + ALPS_PENLIGHT_SLOTS)
#define ALPS_PENLIGHT_WIDTH (ALPS_PENLIGHT_SLOTS + 4)

// What a colour channel gives off at a level, which is the brightness as a share of 100%.
// The colour is authored the way a tint is, which Unity turns from gamma into linear in a
// linear project, and the level goes through the same curve, so it darkens and brightens a
// colour the way picking a darker or a brighter one would. The light given off follows the
// level to the power of 2.2, which is about how the eye reads it: half the level looks half
// as bright, below 100% and past it.
#define ALPS_LEVEL_GAMMA 2.2

float AlpsLight(float tint, float level)
{
    #ifdef UNITY_COLORSPACE_GAMMA
    return tint * level;
    #else
    return GammaToLinearSpaceExact(tint) * pow(level, ALPS_LEVEL_GAMMA);
    #endif
}

// --- Layout constants, mirrored from AlpsShowLayout -----------------------------------

#define KindMove 0
#define KindCone 1
#define KindColor 2
#define KindBrightness 3
#define KindFlicker 4
#define KindGobo 5
#define KindLaser 6
#define KindCount 7

#define MoveFixed 0
#define MoveSwing 1
#define MoveCircle 2
#define MoveRandom 3
#define MoveTrack 4
#define BrightnessOn 0
#define BrightnessChase 1
#define BrightnessRandom 2
#define ColorFlow 0
#define ColorRandom 1
#define ConeFixed 0
#define ConeSway 1
#define ConeRandom 2

#define ShapeSine 0
#define ShapePush 1

#define SpreadSame 0
#define SpreadSpread 1
#define SpreadOddEven 2

#define NoteStart 0
#define NoteEnd 1
#define NoteKind 2
#define NoteTrack 3
#define NoteEffect 4
#define NoteTarget 5
#define NotePositions 6
#define NotePositionCount 7
#define NoteFadeIn 8
#define NoteFadeOut 9
#define NoteShape 10
#define NoteLag 11
#define NoteRepeat 12
#define NoteHit 13
#define NoteFirstHit 14
#define NoteSource 15
#define NoteOrd 16
#define NotePrev 17
#define NotePrevAbuts 18
#define NoteHasReturn 19
#define NoteOrigin 20
#define NotePose 21
#define NoteStride 22

#define EffectKind 0
#define EffectMotion 1
#define EffectPaletteStart 2
#define EffectPaletteCount 3
#define EffectSeed 4
#define EffectScalarA 5
#define EffectScalarB 6
#define EffectScalarC 7
#define EffectScalarD 8
#define EffectScalarE 9
#define EffectScalarF 10
#define EffectScalarG 11
#define EffectScalarH 12
#define EffectScalarI 13
#define EffectScalarJ 14
#define EffectScalarK 15
#define EffectScalarL 16
#define EffectValue0 17
#define EffectValue1 20
#define EffectValue2 23
#define EffectValue3 26
#define EffectStride 29
#define ValueMode 0
#define ValueA 1
#define ValueB 2

#define MoveTrackSpeed EffectScalarC
#define MoveTrackUser EffectScalarD
#define MoveBlackout EffectScalarE
#define MoveBlackoutFadeIn EffectScalarF
#define MoveBlackoutFadeOut EffectScalarG
#define MoveCircleRadius EffectScalarH
#define MoveCircleAspect EffectScalarI
#define MoveCircleDirection EffectScalarJ
#define MoveRandomPan EffectScalarK
#define MoveRandomTilt EffectScalarL
#define MovePan EffectValue0
#define MoveTilt EffectValue1
#define MoveSwingPan EffectValue2
#define MoveSwingTilt EffectValue3
#define BrightnessChaseCount EffectScalarA
#define BrightnessChaseEvery EffectScalarB
#define BrightnessChaseBounce EffectScalarC
#define BrightnessRandomCount EffectScalarD
#define BrightnessLevel EffectValue0
#define BrightnessReturnLevel EffectValue1
#define ColorOffset EffectScalarA
#define ConeRandomMin EffectScalarA
#define ConeRandomMax EffectScalarB
#define ConeWidth EffectValue0
#define ConeReturnWidth EffectValue1
#define FlickerSpeed EffectScalarA
#define FlickerStrength EffectScalarB
#define FlickerStagger EffectScalarC
#define GoboRotationBeats EffectScalarA
#define GoboStagger EffectScalarB
#define LaserSpinBeats EffectScalarA
#define LaserFlatness EffectValue0
#define LaserBeams EffectValue1
#define LaserThickness EffectValue2

#define TempoBeat 0
#define TempoSeconds 1
#define TempoBeatsPerSecond 2
#define TempoStride 3

#define CurveSamples 16
#define ColorIsGradient 0
#define ColorSolid 1
#define ColorGradient 4
#define ColorStride (ColorGradient + CurveSamples * 3)

#define FramePan 0
#define FrameTilt 1
#define FrameBrightness 2
#define FrameRed 3
#define FrameGreen 4
#define FrameBlue 5
#define FrameConeWidth 6
#define FrameConeLength 7
#define FrameGobo 8
#define FrameGoboRotation 9
#define FrameBrightnessScale 10
#define FrameTrackEffect 11
#define FrameConeMeshLength 12
#define FrameLaserFlatness 13
#define FrameLaserBeams 14
#define FrameLaserThickness 15
#define FrameLaserSpin 16
#define FrameStride 17
#define FrameAimed 17
#define FrameShowToken 18
#define FrameTrackHeld 19

// AlpsShowPlayer.GpuFrameTexels, the RGBA texels a fixture's row of the frames takes.
#define ALPS_FRAME_TEXELS 5

// AlpsShowLayout's evaluation constants: the tolerance on comparisons of beats, how far back a
// lane walks, how many intervals a hit runs on over, how many positions a random light ranks,
// and a beat that stands for "never ends".
//
// Past beat 2048 a float beat steps by more than twice ALPS_EPS, so a beat plus or minus it is the
// beat itself. Every comparison within ALPS_EPS is therefore made on a difference of two beats,
// which a float takes exactly when they are near each other, and a repeating note's pieces are
// counted from its first hit (AlpsFrameOf), so that where a hit starts, where the hit before it
// ends and how far into it a time is come from small numbers however late the show is.
#define ALPS_EPS 1e-4
#define ALPS_MAX_DEPTH 8
#define ALPS_CHAIN_LEVELS 9
#define ALPS_HIT_MAX 16
#define ALPS_MAX_POSITIONS 1300
#define ALPS_INFINITY 1e30

#define ALPS_PI 3.14159265358979

// A piece is what one note gives over a stretch of time: a note that does not repeat is one
// piece (whole); a repeating one is its hits and the rests after them, and repeating brightness
// is taken whole as its pattern of hits. ext carries a repeating note's hits on past its end,
// for while the note after it fades in.
#define ALPS_PART_WHOLE 0
#define ALPS_PART_HIT 1
#define ALPS_PART_REST 2
#define ALPS_PART_PATTERN 3

// How a level of a lane's chain combines with what is before it: its own value at full weight,
// blended over what is before by its weight, or not reached yet, which shows what is before.
#define ALPS_TYPE_OWN 0
#define ALPS_TYPE_BLEND 1
#define ALPS_TYPE_NOT_REACHED 2

// What lies under the bottom of a lane's chain: nothing, since the bottom level has full
// weight; what is under the lane (the tracks above, or dark for brightness); the same, and with
// nothing there the note before as it ended; or the held pose, the move kind's first pass.
#define ALPS_TERM_NONE 0
#define ALPS_TERM_UNDER 1
#define ALPS_TERM_UNDER_FROZEN 2
#define ALPS_TERM_HELD 3

// --- Data access -------------------------------------------------------------------------

float AlpsRead(int index)
{
    return _AlpsData.Load(int3(index % ALPS_DATA_WIDTH, index / ALPS_DATA_WIDTH, 0));
}

int AlpsReadInt(int index)
{
    return (int)round(AlpsRead(index));
}

// Sections of the data texture, read once per evaluation.
struct AlpsShow
{
    int notes;
    int noteCount;
    int effects;
    int tempo;
    int tempoCount;
    int colors;
    int gobos;
    int positions;
    int bucketStart;
    int bucketCount;
    int bucketNotes;
    float bucketBeats;
    float bucketOrigin;
    int groupCount;
    int groups;
    int groupIndex;
    int fixtureCount;
    int defaults;
    int fixtureInfo;
    int groupColumns;
    int channelFixtures;
    int aim;
};

AlpsShow AlpsLoadShow()
{
    AlpsShow show;
    show.notes = AlpsReadInt(ALPS_HEADER_NOTES);
    show.noteCount = AlpsReadInt(ALPS_HEADER_NOTE_COUNT);
    show.effects = AlpsReadInt(ALPS_HEADER_EFFECTS);
    show.tempo = AlpsReadInt(ALPS_HEADER_TEMPO);
    show.tempoCount = AlpsReadInt(ALPS_HEADER_TEMPO_COUNT);
    show.colors = AlpsReadInt(ALPS_HEADER_COLORS);
    show.gobos = AlpsReadInt(ALPS_HEADER_GOBOS);
    show.positions = AlpsReadInt(ALPS_HEADER_POSITIONS);
    show.bucketStart = AlpsReadInt(ALPS_HEADER_BUCKET_START);
    show.bucketCount = AlpsReadInt(ALPS_HEADER_BUCKET_COUNT);
    show.bucketNotes = AlpsReadInt(ALPS_HEADER_BUCKET_NOTES);
    show.bucketBeats = AlpsRead(ALPS_HEADER_BUCKET_BEATS);
    show.bucketOrigin = AlpsRead(ALPS_HEADER_BUCKET_ORIGIN);
    show.groupCount = AlpsReadInt(ALPS_HEADER_GROUP_COUNT);
    show.groups = AlpsReadInt(ALPS_HEADER_GROUPS);
    show.groupIndex = AlpsReadInt(ALPS_HEADER_GROUP_INDEX);
    show.fixtureCount = AlpsReadInt(ALPS_HEADER_FIXTURE_COUNT);
    show.defaults = AlpsReadInt(ALPS_HEADER_DEFAULTS);
    show.fixtureInfo = AlpsReadInt(ALPS_HEADER_FIXTURE_INFO);
    show.groupColumns = AlpsReadInt(ALPS_HEADER_GROUP_COLUMNS);
    show.channelFixtures = AlpsReadInt(ALPS_HEADER_CHANNEL_FIXTURES);
    show.aim = AlpsReadInt(ALPS_HEADER_AIM);
    return show;
}

int AlpsNoteRow(AlpsShow show, int note)
{
    return show.notes + note * NoteStride;
}

int AlpsEffectRow(AlpsShow show, int note)
{
    return show.effects + AlpsReadInt(AlpsNoteRow(show, note) + NoteEffect) * EffectStride;
}

// Position of a fixture in a target, or -1 when it is not a member.
int AlpsMemberOf(AlpsShow show, int target, int fixture)
{
    if (target < 0 || target >= show.groups || fixture < 0 || fixture >= show.groupColumns) return -1;
    return AlpsReadInt(show.groupIndex + target * show.groupColumns + fixture);
}

int AlpsPositionK(AlpsShow show, int note, int member)
{
    return AlpsReadInt(show.positions + AlpsReadInt(AlpsNoteRow(show, note) + NotePositions) + member * 2);
}

bool AlpsPositionMirrored(AlpsShow show, int note, int member)
{
    return AlpsRead(show.positions + AlpsReadInt(AlpsNoteRow(show, note) + NotePositions) + member * 2 + 1) > 0.5;
}

// --- Scalar helpers ----------------------------------------------------------------------

int AlpsImod(int a, int n)
{
    int m = a % n;
    return m < 0 ? m + n : m;
}

// a / b rounded down, for a negative a too.
int AlpsFloorDiv(int a, int b)
{
    int q = a / b;
    return (q * b != a && ((a < 0) != (b < 0))) ? q - 1 : q;
}

float AlpsWrap360(float a)
{
    return a - floor(a / 360.0) * 360.0;
}

// The shape of a fade: sine eases in and out, push (OutCubic) moves fast and settles both
// ways. AlpsEaseIn takes how far a fade in has gone, AlpsEaseBack how much of a fade out is left.
float AlpsEaseIn(int shape, float x)
{
    if (shape == ShapePush)
    {
        float u = 1.0 - x;
        return 1.0 - u * u * u;
    }

    return -(cos(ALPS_PI * x) - 1.0) * 0.5;
}

float AlpsEaseBack(int shape, float x)
{
    if (shape == ShapePush) return x * x * x;
    return -(cos(ALPS_PI * x) - 1.0) * 0.5;
}

// An integer hash of three numbers, in 32 bit unsigned maths, so the editor's C# copy of it
// (AlpsSequenceEditing.Hash) agrees bit for bit. Compared as uints, never as floats.
uint AlpsHashU(int a, int b, int c)
{
    uint h = (asuint(a) * 374761393u) ^ (asuint(b) * 668265263u) ^ (asuint(c + 1) * 1274126177u);
    h = (h ^ (h >> 13)) * 1103515245u;
    h ^= h >> 16;
    h *= 2246822519u;
    h ^= h >> 13;
    return h;
}

// The hash as 0..1. A float has 24 bits, so only continuous values use this.
float AlpsHash01(int a, int b, int c)
{
    return AlpsHashU(a, b, c) / 4294967296.0;
}

// floor(hash * n / 2^32), exactly in 32 bit integers, for n below 32768.
int AlpsHashIndex(uint h, int n)
{
    uint hi = h >> 16;
    uint lo = h & 0xffffu;
    return (int)((hi * (uint)n + ((lo * (uint)n) >> 16)) >> 16);
}

// Whether a random light picking <count> of <np> positions picks position k: the rank of k's
// hash among the hashes of all positions, ties broken by position.
bool AlpsRankPicks(int key, int np, int k, int count)
{
    uint own = AlpsHashU(k, key, 77);
    int rank = 0;
    bool picked = true;
    [loop]
    for (int o = 0; o < ALPS_MAX_POSITIONS; o++)
    {
        if (o >= np) break;
        uint h = AlpsHashU(o, key, 77);
        if (h < own || (h == own && o < k))
        {
            rank++;
            if (rank >= count)
            {
                picked = false;
                break;
            }
        }
    }

    return picked;
}

// A spread value: a + b * k, or a or b by k's parity (positions counted from 1).
float AlpsSpreadValue(int at, int k)
{
    int mode = AlpsReadInt(at + ValueMode);
    float a = AlpsRead(at + ValueA);
    float b = AlpsRead(at + ValueB);
    if (mode == SpreadSpread) return a + b * k;
    if (mode == SpreadOddEven) return (k % 2) == 0 ? a : b;
    return a;
}

// Smooth 2D value noise in 0..1, which flicker shakes the brightness with.
float AlpsHash(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float AlpsNoise(float x, float y)
{
    float2 p = float2(x, y);
    float2 i = floor(p);
    float2 f = p - i;
    float2 u = f * f * (3.0 - 2.0 * f);
    float a = AlpsHash(i);
    float b = AlpsHash(i + float2(1, 0));
    float c = AlpsHash(i + float2(0, 1));
    float d = AlpsHash(i + float2(1, 1));
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

// Pan and tilt of a beam on a ring around a center direction, <turn> radians round. The
// ring is worked out on the sphere, so it stays a ring wherever the center points, where
// sweeping pan and tilt with two waves would fold into a figure eight.
float2 AlpsCircle(float centerTilt, float centerPan, float radius, float aspect, float turn)
{
    float sinTilt = sin(centerTilt);
    float cosTilt = cos(centerTilt);
    float sinPan = sin(centerPan);
    float cosPan = cos(centerPan);
    float3 center = float3(-sinTilt * sinPan, -cosTilt, -sinTilt * cosPan);
    float3 acrossAxis = float3(cosPan, 0.0, -sinPan);
    float3 upAxis = float3(cosTilt * sinPan, -sinTilt, cosTilt * cosPan);

    float across = radius * aspect * cos(turn);
    float up = radius * sin(turn);
    float opening = sqrt(across * across + up * up);

    float3 dir = center;
    if (opening > 0.0001)
    {
        float3 step = (across * acrossAxis + up * upAxis) / opening;
        dir = cos(radians(opening)) * center + sin(radians(opening)) * step;
    }

    // acos folds tilt into [0, 180] and flips pan by 180 for a center below the horizon,
    // so a negative center tilt would read as its mirror on the opposite pan. Keep the
    // branch whose pan stays nearest the center's, which lets tilt go negative around the
    // center the user set, as the fixed move's own tilt does. cos is negative exactly when
    // the raw pan sits more than a quarter turn from the center's.
    float pan = atan2(-dir.x, -dir.z);
    float tilt = acos(clamp(-dir.y, -1.0, 1.0));
    if (cos(pan - centerPan) < 0.0)
    {
        pan += pan > 0.0 ? -ALPS_PI : ALPS_PI;
        tilt = -tilt;
    }

    return float2(degrees(pan), degrees(tilt));
}

// --- Time to beat ------------------------------------------------------------------------

// The beat at <seconds> of sequence time: the last tempo row that starts at or before the
// time sets the tempo, and a time before the first runs at the first's.
float AlpsBeatAt(AlpsShow show, float seconds)
{
    int row = show.tempo;
    [loop]
    for (int i = 1; i < show.tempoCount; i++)
    {
        int r = show.tempo + i * TempoStride;
        if (AlpsRead(r + TempoSeconds) > seconds) break;
        row = r;
    }

    return AlpsRead(row + TempoBeat) + (seconds - AlpsRead(row + TempoSeconds)) * AlpsRead(row + TempoBeatsPerSecond);
}

// --- Pieces ------------------------------------------------------------------------------

// The beats a note's pieces are counted in: a note that does not repeat in beats, a repeating
// one from the first hit of order position k (its first hit plus k lags), so that late in a long
// show its hits, where each starts and ends and how far into one a time is are small numbers.
// AlpsPiece and the time AlpsEvalPiece works at are in these beats.
float AlpsFrameOf(AlpsShow show, int note, float tb, int k)
{
    int r = AlpsNoteRow(show, note);
    if (!(AlpsRead(r + NoteRepeat) > 0.0)) return tb;
    return (tb - AlpsRead(r + NoteFirstHit)) - AlpsRead(r + NoteLag) * k;
}

// The piece of a repeating note under way at T for order position k, or with <before> the
// piece just before the note's end (T is not read then), and in <j> its hit.
int AlpsPieceAt(AlpsShow show, int note, float T, int k, bool ext, bool before, out int j)
{
    int r = AlpsNoteRow(show, note);
    j = 0;
    if (AlpsReadInt(r + NoteKind) == KindBrightness) return ALPS_PART_PATTERN;

    float R = AlpsRead(r + NoteRepeat);
    float last = AlpsFrameOf(show, note, AlpsRead(r + NoteEnd), k);
    float u = before ? last - 2.0 * ALPS_EPS : AlpsFrameOf(show, note, T, k);
    int hit = (int)floor((u + ALPS_EPS) / R);
    if (AlpsRead(r + NoteSource) > 0.5 && hit < 0) hit = 0;
    float cs = hit * R;
    float hitEnd = min(cs + AlpsRead(r + NoteHit), ext ? ALPS_INFINITY : last);
    j = hit;
    return u - hitEnd < -ALPS_EPS && hitEnd - AlpsFrameOf(show, note, AlpsRead(r + NoteStart), k) > ALPS_EPS ? ALPS_PART_HIT : ALPS_PART_REST;
}

// Where a piece starts, ends and would end uncut (in the note's beats, AlpsFrameOf), its fades,
// whether a copy rises from the note's other value (inner) and its number on the lane.
struct AlpsPiece
{
    float start;
    float end;
    float naturalEnd;
    float fadeIn;
    float fadeOut;
    bool inner;
    int ord;
};

AlpsPiece AlpsPieceBounds(AlpsShow show, int note, int part, int j, bool ext, int k)
{
    int r = AlpsNoteRow(show, note);
    float start = AlpsFrameOf(show, note, AlpsRead(r + NoteStart), k);
    float end = AlpsFrameOf(show, note, AlpsRead(r + NoteEnd), k);
    AlpsPiece p;
    p.fadeIn = AlpsRead(r + NoteFadeIn);
    p.fadeOut = AlpsRead(r + NoteFadeOut);
    p.inner = false;
    p.ord = AlpsReadInt(r + NoteOrd);
    p.start = start;
    p.end = end;
    p.naturalEnd = end;
    if (part == ALPS_PART_WHOLE) return p;

    float endCap = ext ? ALPS_INFINITY : end;
    if (part == ALPS_PART_PATTERN)
    {
        p.end = endCap;
        p.naturalEnd = endCap;
        return p;
    }

    float R = AlpsRead(r + NoteRepeat);
    float hit = AlpsRead(r + NoteHit);
    bool src = AlpsRead(r + NoteSource) > 0.5;
    float cs = j * R;
    float hitEnd = min(cs + hit, endCap);
    p.ord += j;
    if (part == ALPS_PART_HIT)
    {
        p.start = cs;
        p.end = hitEnd;
        p.naturalEnd = cs + hit;
        p.inner = hit <= R + ALPS_EPS && !(src && j <= 0);
        return p;
    }

    p.start = max(hitEnd, start);
    p.end = min(cs + R, endCap);
    p.naturalEnd = p.end;
    p.fadeIn = 0.0;
    p.fadeOut = 0.0;
    return p;
}

// Whether order position k has reached a repeating note by tb: until its first hit starts it
// shows what was before the note.
bool AlpsReached(AlpsShow show, int note, float tb, int k)
{
    int r = AlpsNoteRow(show, note);
    return AlpsRead(r + NoteSource) < 0.5 || AlpsFrameOf(show, note, tb, k) >= -ALPS_EPS;
}

// A swing and a sway have two values: they rise to the first by the fade in and fall back to
// the second by the fade out.
bool AlpsIsTwo(int kind, int motion)
{
    return (kind == KindMove && motion == MoveSwing) || (kind == KindCone && motion == ConeSway);
}

// A piece's weight while it fades in from what was before, or -1 while a fixture has not
// reached a note that does not repeat (its lag holds it back). A copy rising from its note's
// other value takes all its weight at once, as its value rises; a rest shows at once, and so
// does repeating brightness, but for its first hit's way in.
float AlpsFadeWeight(AlpsShow show, int kind, int motion, int note, int part, int j, bool ext, int k, float tb)
{
    if (part == ALPS_PART_REST) return 1.0;

    int r = AlpsNoteRow(show, note);
    int shape = AlpsReadInt(r + NoteShape);
    float t = AlpsFrameOf(show, note, tb, k);
    AlpsPiece p = AlpsPieceBounds(show, note, part, j, ext, k);
    float x;
    if (part == ALPS_PART_PATTERN)
    {
        if (AlpsRead(r + NoteSource) < 0.5 || !(p.fadeIn > 0.0)) return 1.0;
        x = t / p.fadeIn;
    }
    else if (part == ALPS_PART_HIT)
    {
        if (p.inner && AlpsIsTwo(kind, motion)) return 1.0;
        if (!(p.fadeIn > 0.0)) return 1.0;
        x = (t - p.start) / p.fadeIn;
    }
    else
    {
        float u = t - p.start;
        if (u < -ALPS_EPS) return -1.0;
        if (!(p.fadeIn > 0.0)) return 1.0;
        x = u / p.fadeIn;
    }

    return AlpsEaseIn(shape, saturate(x));
}

// How far a piece of a value with two values is toward its own one, 0 to 1.
float AlpsTwoAt(float tb, int shape, AlpsPiece p)
{
    if (tb - p.naturalEnd >= -ALPS_EPS) return 0.0;
    float rise = p.inner && p.fadeIn > 0.0 ? AlpsEaseIn(shape, saturate((tb - p.start) / max(p.fadeIn, 1e-30))) : 1.0;
    float fall = p.fadeOut > 0.0 ? AlpsEaseBack(shape, saturate((p.naturalEnd - tb) / max(p.fadeOut, 1e-30))) : 1.0;
    return rise * fall;
}

// Dark on the way back: lit from a piece's start until its fade out, with fades of its own.
float AlpsReturnMask(float tb, float fadeIn, float fadeOut, AlpsPiece p)
{
    float leg = p.naturalEnd - p.fadeOut - p.start;
    float u = tb - p.start;
    if (leg <= ALPS_EPS || u < -ALPS_EPS || u >= leg - ALPS_EPS) return 0.0;
    float lit = 1.0;
    if (fadeIn > 0.0) lit = min(lit, u / fadeIn);
    if (fadeOut > 0.0) lit = min(lit, (leg - u) / fadeOut);
    return lit;
}

// Whether the piece numbered idx on its lane lights order position k. A chase lights count of
// the positions, starting with the first count, and moves on by one every so many pieces;
// going back and forth, it turns where its last one reaches the last position. A random light
// picks count of them anew each piece, or with a count of 0 lights each one or not by chance.
bool AlpsLights(int effect, int motion, int idx, int k, int np)
{
    if (motion == BrightnessChase)
    {
        int count = AlpsReadInt(effect + BrightnessChaseCount);
        int every = max(1, AlpsReadInt(effect + BrightnessChaseEvery));
        int step = AlpsFloorDiv(idx, every);
        if (AlpsRead(effect + BrightnessChaseBounce) > 0.5 && np > count)
        {
            int last = np - count;
            int q = AlpsImod(step, 2 * last);
            int a = q <= last ? q : 2 * last - q;
            return k >= a && k < a + count;
        }

        return AlpsImod(k - step, max(1, np)) < count;
    }

    if (motion == BrightnessRandom)
    {
        int count = AlpsReadInt(effect + BrightnessRandomCount);
        int seed = AlpsReadInt(effect + EffectSeed);
        if (count > 0) return AlpsRankPicks(seed * 7919 + idx * 131 + 17, np, k, count);
        return AlpsHashU(k, idx, seed * 7919 + 23) < 2147483648u;
    }

    return true;
}

// --- One piece of one note for one fixture ---------------------------------------------

// Evaluates one piece at tb, or with <atEnd> as the piece ends (tb is not read then), for the
// fixture at <member> of the note's target into <pv>, and says whether the piece gives a value
// (an empty palette gives none). What a piece gives, by
// kind: move pan, tilt, blackout mask, track effect; brightness level (0..2); colour r, g, b;
// cone width; flicker the brightness scale and its strength; gobo entry and rotation; laser
// flatness, beams, thickness, spin. <under> is what lies under the lane, which a head tracking
// a user keeps.
bool AlpsEvalPiece(AlpsShow show, int kind, int note, int part, int j, bool ext, float tb, bool atEnd, int member, float seconds, float4 under, out float4 pv)
{
    int r = AlpsNoteRow(show, note);
    int e = AlpsEffectRow(show, note);
    int motion = AlpsReadInt(e + EffectMotion);
    int seed = AlpsReadInt(e + EffectSeed);
    int k = AlpsPositionK(show, note, member);
    bool mirrored = AlpsPositionMirrored(show, note, member);
    int np = AlpsReadInt(r + NotePositionCount);
    int shape = AlpsReadInt(r + NoteShape);
    bool pat = AlpsRead(r + NoteRepeat) > 0.0;
    bool two = AlpsIsTwo(kind, motion);
    pv = 0;

    // The rest after a hit: a value with two values rests on its other one; move, colour and
    // cone hold the hit's last value, so the note still covers the tracks above it.
    float at = AlpsFrameOf(show, note, tb, k);
    bool holds = false;
    if (part == ALPS_PART_REST && !two && (kind == KindMove || kind == KindColor || kind == KindCone))
    {
        float cs = j * AlpsRead(r + NoteRepeat);
        at = min(cs + AlpsRead(r + NoteHit), ext ? ALPS_INFINITY : AlpsFrameOf(show, note, AlpsRead(r + NoteEnd), k));
        part = ALPS_PART_HIT;
        holds = true;
    }

    AlpsPiece p = AlpsPieceBounds(show, note, part, j, ext, k);
    if (atEnd && !holds) at = p.end;

    // How far a gobo or a laser has turned: beats since the note's rhythm started, the lag included.
    float turnBeats = pat ? at + (AlpsRead(r + NoteFirstHit) - AlpsRead(r + NoteOrigin)) : at - AlpsRead(r + NoteOrigin);

    if (kind == KindMove && motion == MoveTrack)
    {
        // Tracking a user: the frames pass aims the head while the user is there, so the pose
        // here is what lies under the lane. The note says which effect tracks, and it is not
        // coming back from anything.
        pv = float4(under.x, under.y, 1.0, AlpsReadInt(r + NoteEffect) + 1);
        return true;
    }

    if (kind == KindMove)
    {
        float basePan = AlpsSpreadValue(e + MovePan, k);
        float baseTilt = AlpsSpreadValue(e + MoveTilt, k);
        float pan = basePan;
        float tilt = baseTilt;
        float mask = 1.0;
        if (motion == MoveSwing)
        {
            // How far this position swings to either side, negative to swing the other way first.
            float swingPan = AlpsSpreadValue(e + MoveSwingPan, k);
            float swingTilt = AlpsSpreadValue(e + MoveSwingTilt, k);
            bool blackout = AlpsRead(e + MoveBlackout) > 0.5;
            if (part == ALPS_PART_REST)
            {
                pan = basePan - swingPan;
                tilt = baseTilt - swingTilt;
                mask = blackout ? 0.0 : 1.0;
            }
            else
            {
                float w = 2.0 * AlpsTwoAt(at, shape, p) - 1.0;
                pan = basePan + swingPan * w;
                tilt = baseTilt + swingTilt * w;
                if (blackout) mask = AlpsReturnMask(at, AlpsRead(e + MoveBlackoutFadeIn), AlpsRead(e + MoveBlackoutFadeOut), p);
            }
        }
        else if (motion == MoveCircle)
        {
            float turn = 2.0 * ALPS_PI * AlpsRead(e + MoveCircleDirection) * (at - p.start) / max(ALPS_EPS, p.naturalEnd - p.start);
            float2 ring = AlpsCircle(radians(baseTilt), radians(basePan), AlpsRead(e + MoveCircleRadius), AlpsRead(e + MoveCircleAspect), turn);
            pan = ring.x;
            tilt = ring.y;
        }
        else if (motion == MoveRandom)
        {
            pan = basePan + AlpsRead(e + MoveRandomPan) * (AlpsHash01(k, p.ord, seed * 13 + 1) * 2.0 - 1.0);
            tilt = baseTilt + AlpsRead(e + MoveRandomTilt) * (AlpsHash01(k, p.ord, seed * 13 + 2) * 2.0 - 1.0);
        }

        pv = float4(mirrored ? -pan : pan, tilt, holds ? 1.0 : mask, 0.0);
        return true;
    }

    if (kind == KindBrightness)
    {
        float level = clamp(AlpsSpreadValue(e + BrightnessLevel, k) / 100.0, 0.0, 2.0);
        float back = AlpsRead(r + NoteHasReturn) > 0.5 ? clamp(AlpsSpreadValue(e + BrightnessReturnLevel, k) / 100.0, 0.0, 2.0) : 0.0;

        // A repeating note is its pattern: the brightest of the hits under way that light the
        // fixture, over the level it rests at. A copy rises from that level; the first hit is
        // taken at full here and comes in from what was before by its weight. A note that does
        // not repeat is the one hit of the same loop, so the light is decided at one place.
        // A pattern is counted in the note's beats (AlpsFrameOf), as its pieces are.
        bool pattern = part == ALPS_PART_PATTERN;
        float R = AlpsRead(r + NoteRepeat);
        float hit = AlpsRead(r + NoteHit);
        bool src = AlpsRead(r + NoteSource) > 0.5;
        float last = AlpsFrameOf(show, note, AlpsRead(r + NoteEnd), k);
        int ord = AlpsReadInt(r + NoteOrd);
        int j1 = 0;
        int hits = 1;
        if (pattern)
        {
            j1 = (int)floor((at + ALPS_EPS) / R);
            hits = ALPS_HIT_MAX + 2;
        }

        float lit = 0.0;
        bool lights = false;
        [loop]
        for (int n = 0; n < hits; n++)
        {
            int jj = j1 - n;
            float cs = jj * R;
            float rise = 1.0;
            float fall = 1.0;
            int idx = p.ord;
            if (pattern)
            {
                if (src && jj < 0) break;
                if ((cs - at) + hit <= ALPS_EPS) break;
                if (!ext && cs - last >= -ALPS_EPS) continue;
                idx = ord + jj;
                if (p.fadeIn > 0.0 && !(src && jj == 0)) rise = AlpsEaseIn(shape, saturate((at - cs) / p.fadeIn));
                if (p.fadeOut > 0.0) fall = AlpsEaseBack(shape, saturate((cs + hit - at) / p.fadeOut));
            }
            else if (p.fadeOut > 0.0)
            {
                fall = AlpsEaseBack(shape, saturate((p.naturalEnd - at) / p.fadeOut));
            }

            if (!AlpsLights(e, motion, idx, k, np)) continue;
            lights = true;
            lit = max(lit, rise * fall);
            if (lit >= 1.0) break;
        }

        if (pattern)
        {
            pv.x = lit <= 0.0 ? back : lerp(back, level, lit);
        }
        else
        {
            pv.x = lights ? lerp(back, level, lit) : 0.0;
        }

        return true;
    }

    if (kind == KindColor)
    {
        // The next colour every note or hit when it flows, moved on by the offset times the order
        // position; a fractional offset mixes the entry with the one after it by its fraction. A
        // random pick ignores the offset. A gradient is walked once over the hit, and two
        // gradients mixed are each taken at the same point of the hit.
        int count = AlpsReadInt(e + EffectPaletteCount);
        if (count <= 0) return false;
        int index;
        float mix = 0.0;
        if (motion == ColorRandom)
        {
            index = AlpsHashIndex(AlpsHashU(k, p.ord, seed * 17 + 11), count);
        }
        else
        {
            float shift = k * AlpsRead(e + ColorOffset);
            float whole = floor(shift + ALPS_EPS);
            mix = shift - whole < ALPS_EPS ? 0.0 : shift - whole;
            index = AlpsImod(p.ord + (int)whole, count);
        }

        float x = saturate((at - p.start) / max(ALPS_EPS, p.naturalEnd - p.start)) * (CurveSamples - 1);
        int i = min(CurveSamples - 2, (int)floor(x));
        int first = AlpsReadInt(e + EffectPaletteStart);
        float3 colour = 0.0;
        int entries = mix > 0.0 ? 2 : 1;
        [loop]
        for (int n = 0; n < entries; n++)
        {
            int row = show.colors + (first + AlpsImod(index + n, count)) * ColorStride;
            float3 c;
            if (AlpsRead(row + ColorIsGradient) > 0.5)
            {
                int a = row + ColorGradient + i * 3;
                c = lerp(float3(AlpsRead(a), AlpsRead(a + 1), AlpsRead(a + 2)), float3(AlpsRead(a + 3), AlpsRead(a + 4), AlpsRead(a + 5)), x - i);
            }
            else
            {
                c = float3(AlpsRead(row + ColorSolid), AlpsRead(row + ColorSolid + 1), AlpsRead(row + ColorSolid + 2));
            }

            colour += (n == 0 ? 1.0 - mix : mix) * c;
        }

        pv.xyz = colour;
        return true;
    }

    if (kind == KindCone)
    {
        if (motion == ConeSway)
        {
            float back = AlpsSpreadValue(e + ConeReturnWidth, k);
            pv.x = part == ALPS_PART_REST ? back : lerp(back, AlpsSpreadValue(e + ConeWidth, k), AlpsTwoAt(at, shape, p));
        }
        else if (motion == ConeRandom)
        {
            pv.x = lerp(AlpsRead(e + ConeRandomMin), AlpsRead(e + ConeRandomMax), AlpsHash01(k, p.ord, seed * 13 + 3));
        }
        else
        {
            pv.x = AlpsSpreadValue(e + ConeWidth, k);
        }

        return true;
    }

    if (kind == KindFlicker)
    {
        // While a hit is on, brightness is multiplied by 1 - strength * noise, the fades scaling
        // the strength. A rest does not flicker.
        float strength = 0.0;
        if (part != ALPS_PART_REST && at - p.start >= -ALPS_EPS && at - p.naturalEnd < -ALPS_EPS)
        {
            float rise = p.fadeIn > 0.0 ? AlpsEaseIn(shape, saturate((at - p.start) / max(p.fadeIn, 1e-30))) : 1.0;
            float fall = p.fadeOut > 0.0 ? AlpsEaseBack(shape, saturate((p.naturalEnd - at) / max(p.fadeOut, 1e-30))) : 1.0;
            strength = saturate(AlpsRead(e + FlickerStrength)) * rise * fall;
        }

        float noise = saturate(AlpsNoise(seconds * AlpsRead(e + FlickerSpeed) + k * AlpsRead(e + FlickerStagger), 3.7 + seed * 0.071));
        pv.x = 1.0 - strength * noise;
        pv.y = strength;
        return true;
    }

    if (kind == KindGobo)
    {
        int count = AlpsReadInt(e + EffectPaletteCount);
        if (count <= 0) return false;
        float beatsPerTurn = AlpsRead(e + GoboRotationBeats);
        pv.x = AlpsRead(show.gobos + AlpsReadInt(e + EffectPaletteStart) + AlpsImod(p.ord, count));
        pv.y = AlpsWrap360(360.0 * (beatsPerTurn > 0.0 ? turnBeats / beatsPerTurn : 0.0) + k * AlpsRead(e + GoboStagger));
        return true;
    }

    // Laser: the beams go round the other way on the mirrored half of a symmetric order.
    float spinBeats = AlpsRead(e + LaserSpinBeats);
    float spin = spinBeats > 0.0 ? turnBeats / spinBeats : 0.0;
    pv.x = AlpsSpreadValue(e + LaserFlatness, k);
    pv.y = AlpsSpreadValue(e + LaserBeams, k);
    pv.z = AlpsSpreadValue(e + LaserThickness, k);
    pv.w = AlpsWrap360(360.0 * (mirrored ? -spin : spin));
    return true;
}

// --- One lane ----------------------------------------------------------------------------

// The held pose: the move that ended last before the beat, found once per evaluation, as
// the piece it ended on, or the default pan and tilt when none did.
struct AlpsHeld
{
    int note;
    int part;
    int j;
    float tb;
    bool atEnd;
    int member;
    float pan;
    float tilt;
};

// Blends the piece value <pv> over <lb> by weight <w> and says whether the result is a value.
// Every blend of two poses is linear in pan and in tilt; discrete channels switch at half
// weight.
bool AlpsBlend(int kind, inout float4 lb, bool bValid, float4 pv, bool vValid, float w)
{
    float k = max(0.0, w);
    if (kind == KindBrightness)
    {
        lb.x = lerp(bValid ? lb.x : 0.0, pv.x, k);
        return true;
    }

    if (!vValid) return bValid;
    if (!bValid)
    {
        if (w < 0.0) return false;
        lb = pv;
        return true;
    }

    if (kind == KindMove)
    {
        lb.xyz = lerp(lb.xyz, pv.xyz, k);
        lb.w = k >= 0.5 ? pv.w : lb.w;
    }
    else if (kind == KindColor)
    {
        lb.xyz = lerp(lb.xyz, pv.xyz, k);
    }
    else if (kind == KindCone)
    {
        lb.x = lerp(lb.x, pv.x, k);
    }
    else if (kind == KindLaser)
    {
        lb.xyz = lerp(lb.xyz, pv.xyz, k);
        lb.w = k >= 0.5 ? pv.w : lb.w;
    }
    else
    {
        lb = k >= 0.5 ? pv : lb;
    }

    return true;
}

// The value one lane gives the fixture at <member> of its target, from its active note, or
// with <active> -1 the held pose. <accValid> and <acc> are what lies under the lane. Leaves the
// value in <lb> and says whether there is one.
bool AlpsComposeLane(AlpsShow show, int kind, int active, int member, float T, float seconds, bool accValid, float4 acc, AlpsHeld held, out float4 lb)
{
    int lvNote[ALPS_CHAIN_LEVELS];
    int lvPart[ALPS_CHAIN_LEVELS];
    int lvJ[ALPS_CHAIN_LEVELS];
    int lvExt[ALPS_CHAIN_LEVELS];
    float lvTb[ALPS_CHAIN_LEVELS];
    int lvType[ALPS_CHAIN_LEVELS];
    float lvWeight[ALPS_CHAIN_LEVELS];
    [unroll]
    for (int z = 0; z < ALPS_CHAIN_LEVELS; z++)
    {
        lvNote[z] = -1;
        lvPart[z] = 0;
        lvJ[z] = 0;
        lvExt[z] = 0;
        lvTb[z] = 0.0;
        lvType[z] = ALPS_TYPE_OWN;
        lvWeight[z] = 1.0;
    }

    int levels = 0;
    int term = ALPS_TERM_HELD;
    int frozenNote = -1;
    int frozenPart = 0;
    int frozenJ = 0;
    float frozenTb = 0.0;
    bool frozenAtEnd = false;
    lb = 0;

    // Walk back: what the active piece comes in from, while a piece does not show at full weight.
    if (active >= 0)
    {
        term = ALPS_TERM_NONE;
        int note = active;
        int part = ALPS_PART_WHOLE;
        int j = 0;
        bool ext = false;
        float tb = T;
        int r0 = AlpsNoteRow(show, note);
        int k0 = AlpsPositionK(show, note, member);
        if (AlpsRead(r0 + NoteRepeat) > 0.0)
        {
            part = AlpsPieceAt(show, note, T, k0, false, false, j);
        }
        else
        {
            tb = T - AlpsRead(r0 + NoteLag) * k0;
        }

        // The walk stops by its flag rather than by break: fxc cannot map a break from inside
        // the branches it takes, and a break after work in a loop has miscompiled before.
        bool walking = true;
        [loop]
        for (int d = 0; walking && d < ALPS_CHAIN_LEVELS; d++)
        {
            lvNote[d] = note;
            lvPart[d] = part;
            lvJ[d] = j;
            lvExt[d] = ext ? 1 : 0;
            lvTb[d] = tb;
            lvWeight[d] = 1.0;
            lvType[d] = ALPS_TYPE_OWN;
            levels = d + 1;
            int r = AlpsNoteRow(show, note);
            int k = AlpsPositionK(show, note, member);
            int motion = AlpsReadInt(AlpsEffectRow(show, note) + EffectMotion);
            bool pat = AlpsRead(r + NoteRepeat) > 0.0;

            // What comes next: 0 the note before, 1 nothing (this level has full weight), 2 the
            // rest or hit before in the same note.
            int next = 0;
            if (kind == KindFlicker)
            {
                next = 1;
            }
            else if (pat && !AlpsReached(show, note, tb, k))
            {
                lvType[d] = ALPS_TYPE_NOT_REACHED;
            }
            else
            {
                float w = AlpsFadeWeight(show, kind, motion, note, part, j, ext, k, tb);
                lvWeight[d] = w;
                if (w >= 1.0)
                {
                    next = 1;
                }
                else
                {
                    lvType[d] = ALPS_TYPE_BLEND;
                    // A copy follows the rest or the copy before it in its own note; a note that
                    // does not repeat, repeating brightness and a note's own first hit follow the
                    // note before.
                    bool fromNoteBefore = part == ALPS_PART_WHOLE || part == ALPS_PART_PATTERN
                        || (part == ALPS_PART_HIT && AlpsRead(r + NoteSource) > 0.5 && j <= 0);
                    next = fromNoteBefore ? 0 : 2;
                }
            }

            if (next == 1)
            {
                term = ALPS_TERM_NONE;
                walking = false;
            }
            else if (next == 2)
            {
                if (d == ALPS_MAX_DEPTH)
                {
                    term = ALPS_TERM_UNDER;
                    walking = false;
                }
                else
                {
                    if (part == ALPS_PART_REST)
                    {
                        part = ALPS_PART_HIT;
                    }
                    else
                    {
                        part = AlpsRead(r + NoteHit) < AlpsRead(r + NoteRepeat) - ALPS_EPS ? ALPS_PART_REST : ALPS_PART_HIT;
                        j -= 1;
                    }

                    tb = T;
                }
            }
            else
            {
                int prev = AlpsReadInt(r + NotePrev);
                int pr = AlpsNoteRow(show, prev);
                int pk = AlpsPositionK(show, prev, member);
                bool prevPat = AlpsRead(pr + NoteRepeat) > 0.0;
                float prevEnd = AlpsRead(pr + NoteEnd);
                if (prev < 0)
                {
                    term = ALPS_TERM_UNDER;
                    walking = false;
                }
                else if (AlpsRead(r + NotePrevAbuts) < 0.5)
                {
                    // A note before that ends before this one starts is not faded from, but
                    // colour, cone, gobo and laser keep it as it ended when nothing is under the lane.
                    term = ALPS_TERM_UNDER_FROZEN;
                    frozenNote = prev;
                    if (prevPat)
                    {
                        frozenPart = AlpsPieceAt(show, prev, 0.0, pk, false, true, frozenJ);
                        frozenAtEnd = true;
                    }
                    else
                    {
                        frozenPart = ALPS_PART_WHOLE;
                        frozenJ = 0;
                        frozenTb = prevEnd - AlpsRead(pr + NoteLag) * pk;
                    }

                    walking = false;
                }
                else if (d == ALPS_MAX_DEPTH)
                {
                    term = ALPS_TERM_UNDER;
                    walking = false;
                }
                else
                {
                    // The note before goes on: a repeating one with its hits carried on past its end.
                    note = prev;
                    ext = false;
                    j = 0;
                    tb = T;
                    if (prevPat)
                    {
                        ext = T - prevEnd >= -ALPS_EPS;
                        part = AlpsPieceAt(show, prev, T, pk, ext, !ext, j);
                    }
                    else
                    {
                        part = ALPS_PART_WHOLE;
                        tb = T - AlpsRead(pr + NoteLag) * pk;
                    }
                }
            }
        }
    }

    // Fold forward, from what is under the bottom of the chain up to the active piece.
    bool bValid = false;
    if ((term == ALPS_TERM_UNDER || term == ALPS_TERM_UNDER_FROZEN) && kind != KindBrightness && accValid)
    {
        lb = acc;
        bValid = true;
    }

    [loop]
    for (int step = levels; step >= 0; step--)
    {
        int note = -1;
        int part = 0;
        int j = 0;
        bool ext = false;
        float tb = 0.0;
        bool atEnd = false;
        int who = member;
        bool evaluate = true;
        bool own = true;
        float w = 1.0;
        if (step == levels)
        {
            if (term == ALPS_TERM_HELD)
            {
                if (held.note < 0)
                {
                    lb = float4(held.pan, held.tilt, 1.0, 0.0);
                    bValid = true;
                    evaluate = false;
                }
                else
                {
                    note = held.note;
                    part = held.part;
                    j = held.j;
                    tb = held.tb;
                    atEnd = held.atEnd;
                    who = held.member;
                }
            }
            else if (term == ALPS_TERM_UNDER_FROZEN && !bValid && (kind == KindColor || kind == KindCone || kind == KindLaser || kind == KindGobo))
            {
                note = frozenNote;
                part = frozenPart;
                j = frozenJ;
                tb = frozenTb;
                atEnd = frozenAtEnd;
            }
            else
            {
                evaluate = false;
            }
        }
        else
        {
            int type = lvType[step];
            if (type == ALPS_TYPE_NOT_REACHED)
            {
                if (kind == KindBrightness && !bValid)
                {
                    lb.x = 0.0;
                    bValid = true;
                }

                evaluate = false;
            }
            else
            {
                note = lvNote[step];
                part = lvPart[step];
                j = lvJ[step];
                ext = lvExt[step] > 0;
                tb = lvTb[step];
                own = type == ALPS_TYPE_OWN;
                w = lvWeight[step];
            }
        }

        if (!evaluate) continue;

        float4 pv;
        bool vValid = AlpsEvalPiece(show, kind, note, part, j, ext, tb, atEnd, who, seconds, acc, pv);
        if (own)
        {
            lb = pv;
            bValid = vValid;
            if (step == levels && term == ALPS_TERM_HELD)
            {
                lb.z = 1.0;
                lb.w = 0.0;
            }

            continue;
        }

        bValid = AlpsBlend(kind, lb, bValid, pv, vValid, w);
    }

    return bValid;
}

// --- One fixture -------------------------------------------------------------------------

// The frame of one fixture at <seconds> of sequence time, as the FrameStride channels of
// AlpsShowLayout. <moved> tells whether a move note other than tracking turns the head at that
// time, which the frames pass needs to know whether a head a tracked user left stays there.
void AlpsEvaluateFixture(int fixture, float seconds, out float result[FrameStride], out bool moved, AlpsShow show)
{
    moved = false;
    int defaultRow = show.defaults + fixture * FrameStride;
    [unroll]
    for (int ch = 0; ch < FrameStride; ch++)
    {
        result[ch] = AlpsRead(defaultRow + ch);
    }

    result[FrameBrightness] = 0.0;

    // A mirror ball turns by the time alone where no gobo turns it.
    result[FrameGoboRotation] = AlpsWrap360(result[FrameGoboRotation] + seconds * AlpsRead(show.fixtureInfo + fixture * ALPS_FIXTURE_INFO_STRIDE + ALPS_INFO_IDLE_SPIN));
    if (fixture < 0 || fixture >= show.fixtureCount || show.bucketCount <= 0) return;

    float T = AlpsBeatAt(show, seconds);
    int bucket = (int)clamp(floor((T - show.bucketOrigin) / show.bucketBeats), 0.0, show.bucketCount - 1.0);
    int bucketRow = show.bucketStart + bucket * KindCount;

    // The held pose: the move that ended last, the later in note order on a tie. A fixture
    // whose lag kept it from reaching a note before its end was not moved by it.
    AlpsHeld held;
    held.note = -1;
    held.part = ALPS_PART_WHOLE;
    held.j = 0;
    held.tb = 0.0;
    held.atEnd = false;
    held.member = -1;
    held.pan = AlpsRead(defaultRow + FramePan);
    held.tilt = AlpsRead(defaultRow + FrameTilt);
    float heldEnd = 0.0;
    int heldK = 0;
    int moveFirst = AlpsReadInt(bucketRow + KindMove);
    int moveLast = AlpsReadInt(bucketRow + KindMove + 1);
    [loop]
    for (int h = moveFirst; h < moveLast; h++)
    {
        int note = AlpsReadInt(show.bucketNotes + h);
        int r = AlpsNoteRow(show, note);
        if (AlpsRead(r + NotePose) < 0.5) continue;
        int member = AlpsMemberOf(show, AlpsReadInt(r + NoteTarget), fixture);
        if (member < 0) continue;
        float end = AlpsRead(r + NoteEnd);
        if (end - T > ALPS_EPS) continue;
        int k = AlpsPositionK(show, note, member);
        float lag = AlpsRead(r + NoteLag);
        if (AlpsRead(r + NoteRepeat) > 0.0)
        {
            if (AlpsRead(r + NoteSource) > 0.5 && (end - AlpsRead(r + NoteFirstHit)) - lag * k < ALPS_EPS) continue;
        }
        else if ((end - AlpsRead(r + NoteStart)) - lag * k <= ALPS_EPS)
        {
            continue;
        }

        if (held.note < 0 || end >= heldEnd)
        {
            held.note = note;
            heldEnd = end;
            held.member = member;
            heldK = k;
        }
    }

    if (held.note >= 0)
    {
        int r = AlpsNoteRow(show, held.note);
        if (AlpsRead(r + NoteRepeat) > 0.0)
        {
            // As the note was at its end; the rest after a hit that does not swing holds the hit.
            int part = AlpsPieceAt(show, held.note, 0.0, heldK, false, true, held.j);
            if (part == ALPS_PART_REST && AlpsReadInt(AlpsEffectRow(show, held.note) + EffectMotion) != MoveSwing) part = ALPS_PART_HIT;
            held.part = part;
            held.atEnd = true;
        }
        else
        {
            held.part = ALPS_PART_WHOLE;
            held.tb = heldEnd - AlpsRead(r + NoteLag) * heldK;
        }
    }

    // Every kind: the lanes in track order, each covering the ones above it.
    float mask = 1.0;
    float level = 0.0;
    [loop]
    for (int kind = 0; kind < KindCount; kind++)
    {
        int first = AlpsReadInt(bucketRow + kind);
        int last = AlpsReadInt(bucketRow + kind + 1);
        bool accValid = false;
        float4 acc = 0;
        int lane = -1;
        int active = -1;
        int activeMember = -1;
        [loop]
        for (int i = first - 1; i <= last; i++)
        {
            // Which lane to compose in this pass: -2 none, -1 the held pose, else its active note.
            int compose = -2;
            int composeMember = -1;
            if (i == first - 1)
            {
                if (kind == KindMove) compose = -1;
            }
            else
            {
                int note = -1;
                if (i < last) note = AlpsReadInt(show.bucketNotes + i);
                int member = -1;
                int noteLane = -1;
                if (note >= 0)
                {
                    int r = AlpsNoteRow(show, note);
                    member = AlpsMemberOf(show, AlpsReadInt(r + NoteTarget), fixture);
                    noteLane = AlpsReadInt(r + NoteTrack);
                }

                if (note < 0 || member >= 0)
                {
                    if (noteLane != lane)
                    {
                        if (active >= 0)
                        {
                            compose = active;
                            composeMember = activeMember;
                        }

                        lane = noteLane;
                        active = -1;
                    }

                    if (note >= 0)
                    {
                        int r = AlpsNoteRow(show, note);
                        if (AlpsRead(r + NoteStart) - T <= ALPS_EPS && T - AlpsRead(r + NoteEnd) < -ALPS_EPS)
                        {
                            active = note;
                            activeMember = member;
                        }
                    }
                }
            }

            if (compose > -2)
            {
                float4 lb;
                if (AlpsComposeLane(show, kind, compose, composeMember, T, seconds, accValid, acc, held, lb))
                {
                    acc = lb;
                    accValid = true;
                }

                if (kind == KindMove && compose >= 0 && AlpsRead(AlpsNoteRow(show, compose) + NotePose) > 0.5)
                {
                    moved = true;
                }
            }
        }

        if (!accValid) continue;
        if (kind == KindMove)
        {
            result[FramePan] = acc.x;
            result[FrameTilt] = acc.y;
            mask = acc.z;
            result[FrameTrackEffect] = acc.w;
        }
        else if (kind == KindBrightness)
        {
            level = acc.x;
        }
        else if (kind == KindColor)
        {
            result[FrameRed] = acc.x;
            result[FrameGreen] = acc.y;
            result[FrameBlue] = acc.z;
        }
        else if (kind == KindCone)
        {
            result[FrameConeWidth] = acc.x;
        }
        else if (kind == KindFlicker)
        {
            result[FrameBrightnessScale] = acc.x;
        }
        else if (kind == KindGobo)
        {
            result[FrameGobo] = acc.x;
            result[FrameGoboRotation] = acc.y;
        }
        else
        {
            result[FrameLaserFlatness] = acc.x;
            result[FrameLaserBeams] = acc.y;
            result[FrameLaserThickness] = acc.z;
            result[FrameLaserSpin] = acc.w;
        }
    }

    // Blackout on return darkens the composed brightness last, whichever track lights it.
    result[FrameBrightness] = level * 100.0 * mask;
}

#endif
