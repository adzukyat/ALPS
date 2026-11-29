using System.Collections.Generic;
using System.Linq;
using AdzukiSoft.ALPS;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;
using static AlpsDemoRig;

/// <summary>
/// Writes the demo's show into its timeline: 112 bars at 128 BPM, three and a half minutes,
/// in the sections <see cref="Sections"/> lists. The show is one ALPS show track whose one
/// clip holds the whole sequence.
///
/// Every container has a track of its own with a lane per effect, and the whole rig has one
/// more at the end, which covers everything below it with the flashes that hit every light
/// at once. Notes sit on beats: a pulse is a note that repeats, a chase along the fixtures is
/// a lag, figures that take turns are two notes in a group played round after round, and a
/// look that grows out of the last one is a note fading in from what was before.
///
/// Read <see cref="AlpsDemoRig"/> for what tilt and pan mean on each group. Where a note is
/// symmetric, a pan spread opens outward with a negative pan on the hung movers and with a
/// positive one on the standing ones, since the two are mounted the other way up. The lasers
/// are fans: tilt lifts and lowers the sheet of beams, and pan rolls it. A laser note bends
/// the fan into a cone, changes how many beams it has and how thick they are, and sends them
/// round. The pixel bars are 48 segments in a row and the roof pixels 192, so a lag runs
/// along the riser and the front truss. A show sets no cone length, so each group's beams are
/// as long as the rig makes them (<see cref="AlpsDemoRig"/>).
///
/// The flashers and the strobe panels have no strobe of their own: a note that hits and
/// decays flashes them, as it flashes any light. The strips along the stage's edge, the arcs
/// round the ring and the letters of the sign are meshes of the venue that glow, a fixture
/// each. The mirror ball keeps to the quiet sections and the last drop, and turns at its own
/// speed unless a note on its gobo lane turns it.
/// </summary>
public sealed class AlpsDemoShow
{
    public const string TimelinePath = "Assets/ExampleTimeline.playable";
    public const string ProfileFolder = AlpsDemoVenue.Folder + "/Profiles";
    public const float Bpm = 128f;
    public const int Bars = 112;

    /// <summary>The track below the side wash's own, whose note follows a player through the break.</summary>
    private const string SideWashFollow = "Side Wash Follow";

    /// <summary>The song: each section's name, its first bar and how many bars it lasts.</summary>
    public static readonly (string name, int bar, int bars)[] Sections =
    {
        ("Intro", 1, 8),
        ("Build", 9, 8),
        ("Drop A", 17, 8),
        ("Drop B", 25, 8),
        ("Break", 33, 8),
        ("Verse", 41, 16),
        ("Riser", 57, 8),
        ("Drop C", 65, 8),
        ("Rainbow", 73, 8),
        ("Bridge", 81, 8),
        ("Drop A again", 89, 8),
        ("Rainbow again", 97, 8),
        ("Outro", 105, 8),
    };

    private static readonly string[] Spots = { BackSpots, MidSpots, FloorSpots, TotemSpots };

    /// <summary>A 32nd note in bars: what starts this much after the note before it ends comes in from dark.</summary>
    private const float Cut = 1f / 128f;

    private readonly AlpsSequence _sequence = new AlpsSequence { bpm = Bpm };
    private readonly Dictionary<string, AlpsSequenceTrack> _tracks = new Dictionary<string, AlpsSequenceTrack>();
    private readonly Dictionary<string, AlpsTarget> _targets = new Dictionary<string, AlpsTarget>();

    /// <summary>Seconds from the start of the show to the start of bar 1 + <paramref name="bars"/>.</summary>
    public static double Seconds(double bars)
    {
        return bars * 4.0 * 60.0 / Bpm;
    }

    public static double Duration => Seconds(Bars) + 2.0;

    public static TimelineAsset Build(PlayableDirector director, Dictionary<string, AlpsTarget> targets)
    {
        var timeline = AssetDatabase.LoadAssetAtPath<TimelineAsset>(TimelinePath);
        if (timeline == null)
        {
            timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, TimelinePath);
        }

        // The asset is kept and emptied, so the scene's reference to it holds.
        foreach (var track in timeline.GetRootTracks().ToList())
        {
            timeline.DeleteTrack(track);
        }

        timeline.name = "ExampleTimeline";
        timeline.durationMode = TimelineAsset.DurationMode.FixedLength;
        timeline.fixedDuration = Duration;
        timeline.editorSettings.frameRate = 60.0;
        director.playableAsset = timeline;

        // The show of lighting clips kept looks a section played twice shared as profiles.
        if (AssetDatabase.IsValidFolder(ProfileFolder))
        {
            AssetDatabase.DeleteAsset(ProfileFolder);
        }

        var show = new AlpsDemoShow();
        show.AddTracks(targets);
        show.Write();
        show._sequence.Sanitize();

        var showTrack = AlpsShowTrack.CreateIn(timeline);
        var clip = showTrack.ShowClip;
        var asset = showTrack.ShowClipAsset;
        asset.sequence = show._sequence;
        foreach (var track in show._sequence.tracks)
        {
            AlpsShowTrack.SetTarget(director, show._sequence, track, show._targets[TargetName(show, track)]);
        }

        AlpsShowTrack.FitDuration(clip);
        EditorUtility.SetDirty(asset);
        EditorUtility.SetDirty(showTrack);
        EditorUtility.SetDirty(timeline);
        EditorUtility.SetDirty(director);
        AssetDatabase.SaveAssets();
        return timeline;
    }

    private static string TargetName(AlpsDemoShow show, AlpsSequenceTrack track)
    {
        return show._tracks.First(pair => pair.Value == track).Key;
    }

    // ======================================================================================
    // Tracks
    // ======================================================================================

    /// <summary>
    /// A track per container in the order of <see cref="AlpsDemoRig.Containers"/>, then the
    /// penlights and the mirror ball, and last the whole rig, which covers every track above.
    /// </summary>
    private void AddTracks(Dictionary<string, AlpsTarget> targets)
    {
        foreach (var container in Containers)
        {
            AddTrack(container, targets[container]);
            if (container == SideWash)
            {
                // Below the side wash's own track, so its note covers the moves there.
                AddTrack(SideWashFollow, targets[SideWash]);
            }
        }

        AddTrack(PenlightSweep, targets[PenlightSweep]);
        AddTrack(PenlightRipple, targets[PenlightRipple]);
        // Bound to the ball itself: a track drives one fixture as it drives a container.
        AddTrack(MirrorBall, targets[MirrorBall]);
        AddTrack(All, targets[All]);
    }

    private void AddTrack(string name, AlpsTarget target)
    {
        var track = _sequence.AddTrack();
        _tracks[name] = track;
        _targets[name] = target;
        Spread.FixtureCounts[track.id] = target.Fixtures().Count;
    }

    // ======================================================================================
    // Notes
    // ======================================================================================

    private static float Beat(float bar)
    {
        return (bar - 1f) * AlpsTempoMap.BeatsPerBar;
    }

    /// <summary>A note on a target's lane from <paramref name="bar"/>, counted from 1, for <paramref name="bars"/> bars.</summary>
    private AlpsNote Put(string target, AlpsEffectKind kind, float bar, float bars, AlpsNoteEffect effect)
    {
        return _sequence.AddNote(_tracks[target], kind, Beat(bar), bars * AlpsTempoMap.BeatsPerBar, effect);
    }

    private AlpsNote Move(string target, float bar, float bars, AlpsNoteEffect effect) => Put(target, AlpsEffectKind.Move, bar, bars, effect);
    private AlpsNote Cone(string target, float bar, float bars, AlpsNoteEffect effect) => Put(target, AlpsEffectKind.Cone, bar, bars, effect);
    private AlpsNote Color(string target, float bar, float bars, AlpsNoteEffect effect) => Put(target, AlpsEffectKind.Color, bar, bars, effect);
    private AlpsNote Dim(string target, float bar, float bars, AlpsNoteEffect effect) => Put(target, AlpsEffectKind.Brightness, bar, bars, effect);
    private AlpsNote Gobo(string target, float bar, float bars, AlpsNoteEffect effect) => Put(target, AlpsEffectKind.Gobo, bar, bars, effect);
    private AlpsNote Laser(string target, float bar, float bars, AlpsNoteEffect effect) => Put(target, AlpsEffectKind.Laser, bar, bars, effect);
    private AlpsNote Flicker(string target, float bar, float bars, AlpsNoteEffect effect) => Put(target, AlpsEffectKind.Flicker, bar, bars, effect);

    private AlpsNote Cone(string target, float bar, float bars, float width) => Cone(target, bar, bars, Fx.Cone(width));
    private AlpsNote Color(string target, float bar, float bars, Color color) => Color(target, bar, bars, Fx.Colors(color));
    private AlpsNote Dim(string target, float bar, float bars, float level) => Dim(target, bar, bars, Fx.Lit(level));

    /// <summary>
    /// Two notes in turn, each <paramref name="beats"/> long and fading in over all of it from
    /// the other, grouped and played round after round for <paramref name="bars"/> bars: a fan
    /// opening and closing. Odd and even fixtures crossing are one swing with odd and even amounts.
    /// </summary>
    private void Alternate(string target, AlpsEffectKind kind, float bar, float bars, float beats, AlpsNoteEffect there, AlpsNoteEffect back, bool push = false, bool symmetric = false)
    {
        var start = Beat(bar);
        var group = _sequence.AddGroup(start, beats * 2f, bars * AlpsTempoMap.BeatsPerBar);
        foreach (var (effect, at) in new[] { (there, 0f), (back, beats) })
        {
            var note = _sequence.AddNote(_tracks[target], kind, start + at, beats, effect).Fade(beats);
            note.group = group.id;
            note.shape = push ? AlpsFadeShape.Push : AlpsFadeShape.Sine;
            note.symmetric = symmetric;
        }
    }

    /// <summary>
    /// A climb over a section: on the downbeat at once to where it starts, a beat there, then
    /// the rest of the section fading in to where it ends, the way the old shared phase rose
    /// from one end of a range.
    /// </summary>
    private void Climb(string target, AlpsEffectKind kind, float bar, float bars, AlpsNoteEffect from, AlpsNoteEffect to, bool symmetric = false)
    {
        var quick = Put(target, kind, bar, 0.25f, from);
        var climb = Put(target, kind, bar + 0.25f, bars - 0.25f, to).Fade((bars - 0.25f) * AlpsTempoMap.BeatsPerBar);
        quick.symmetric = symmetric;
        climb.symmetric = symmetric;
    }

    /// <summary>
    /// A pattern that fades out in steps: <paramref name="piece"/> makes the pattern for a
    /// stretch at a share of its level, and each stretch after the first goes on with the
    /// rhythm of the one before it.
    /// </summary>
    private static void Fading(float bar, float bars, int steps, System.Func<float, float, float, AlpsNote> piece)
    {
        for (var i = 0; i < steps; i++)
        {
            var note = piece(bar + bars * i / steps, bars / steps, 1f - (float)i / steps);
            if (i > 0)
            {
                note.Running();
            }
        }
    }

    /// <summary>
    /// A seed of its own for every note that picks at random, from what it drives, its kind
    /// and where it starts alone, so a note added or taken away elsewhere in the show leaves
    /// every other note's picks as they were.
    /// </summary>
    private static int Seed(string target, AlpsEffectKind kind, float bar)
    {
        // FNV-1a, which unlike string.GetHashCode is the same on every run and every machine.
        var hash = 2166136261u;
        foreach (var c in target + "/" + (int)kind)
        {
            hash = unchecked((hash ^ c) * 16777619u);
        }

        return Mathf.RoundToInt(bar * 16f) + (int)(hash % 7919u) * 131;
    }

    // ======================================================================================
    // The show
    // ======================================================================================

    private void Write()
    {
        Intro(1);
        BuildUp(9);
        DropA(17);
        DropB(25);
        Break(33);
        Verse(41);
        Riser(57);
        DropC(65);
        Rainbow(73);
        Bridge(81);
        DropA(89);
        FinaleExtras(89);
        Rainbow(97);
        Outro(105);
        StartFlowsOnTheirFirstEntry();
    }

    /// <summary>
    /// Every palette of the show starts on its first entry. Colours and gobos that flow take
    /// the next entry on every note or hit of their lane, counted over the whole lane, so each
    /// note's entries are turned by the count of the notes and hits before it.
    /// </summary>
    private void StartFlowsOnTheirFirstEntry()
    {
        var lanes = _sequence.notes
            .Where(note => note.kind == AlpsEffectKind.Color || note.kind == AlpsEffectKind.Gobo)
            .GroupBy(note => (note.track, note.kind));
        foreach (var lane in lanes)
        {
            var ord = 0;
            foreach (var note in lane.OrderBy(note => note.start))
            {
                var effect = note.effect;
                if (note.kind == AlpsEffectKind.Color && effect.colorMotion == AlpsColorMotion.Flow)
                {
                    effect.colors = Turned(effect.colors, ord);
                }
                else if (note.kind == AlpsEffectKind.Gobo)
                {
                    effect.gobos = Turned(effect.gobos, ord);
                }

                ord += HitsOf(note);
            }
        }
    }

    /// <summary>The entries turned so that the one at <paramref name="ord"/> is the first.</summary>
    private static List<T> Turned<T>(List<T> entries, int ord)
    {
        var count = entries.Count;
        var turned = new List<T>(entries);
        for (var i = 0; i < count; i++)
        {
            turned[((ord + i) % count + count) % count] = entries[i];
        }

        return turned;
    }

    /// <summary>How many notes or hits a note counts as on its lane: its own hits, not those carried from before it.</summary>
    private static int HitsOf(AlpsNote note)
    {
        if (!note.Repeats)
        {
            return 1;
        }

        var hits = 0;
        while (note.start + note.FirstHit + hits * note.repeat < note.End - AlpsNote.Epsilon)
        {
            hits++;
        }

        return hits;
    }

    // --- Shared looks ---------------------------------------------------------------------

    /// <summary>The side washes thrown across the deck from both wings.</summary>
    private void SideAcross(float bar, float bars, float cone = 55f)
    {
        Cone(SideWash, bar, bars, cone);
        Move(SideWash, bar, bars, Fx.Aim(38, 90)).Sym();
    }

    /// <summary>The front washes turned round onto the band.</summary>
    private void FrontOnStage(float bar, float bars)
    {
        Cone(FrontWash, bar, bars, 50);
        Move(FrontWash, bar, bars, Fx.Aim(-32, 0));
    }

    /// <summary>The front washes swept out over the audience and back, once every <paramref name="beats"/> beats.</summary>
    private void FrontOverCrowd(float bar, float bars, float beats)
    {
        Cone(FrontWash, bar, bars, 30);
        Move(FrontWash, bar, bars, Fx.TiltSwing(78, 50, V.S(0, -40))).Every(beats).Fade(beats / 2f, beats / 2f).Sym();
    }

    /// <summary>The totem spots straight up, fanned a little away from the middle.</summary>
    private void TotemsUp(float bar, float bars)
    {
        Cone(TotemSpots, bar, bars, 4);
        Move(TotemSpots, bar, bars, Fx.Aim(V.S(10, 30), 80)).Sym();
    }

    /// <summary>On the beat: up at once to <paramref name="high"/> and back down to <paramref name="low"/> by the next.</summary>
    private AlpsNote Kick(string target, float bar, float bars, float low, float high)
    {
        return Dim(target, bar, bars, Fx.Lit(high, low)).Every(1f, 0.7f).Fade(0f, 0.6f).Push();
    }

    /// <summary>Half the fixtures, picked anew on every eighth, flash and go dark.</summary>
    private AlpsNote Strobe(string target, float bar, float bars, float share)
    {
        var count = Mathf.Max(1, Mathf.RoundToInt(_targets[target].Fixtures().Count * share));
        return Dim(target, bar, bars, Fx.Sparkle(count, Seed(target, AlpsEffectKind.Brightness, bar))).Every(0.5f, 0.225f).Fade(0f, 0.075f).Push();
    }

    /// <summary>
    /// A flash of the whole rig on the one, on the last track, which covers every other: white
    /// past full, falling away to half over a beat and a half, when the look below comes back.
    /// A note on a lower track covers the tracks above it until it ends and does not fade back
    /// to them, so the flash falls to a level of its own rather than to dark, which would
    /// leave the rig black before the look returns.
    /// </summary>
    private void Flash(float bar)
    {
        Color(All, bar, 0.375f, Ink.White);
        Dim(All, bar, 0.375f, Fx.Lit(140, 50)).Fade(0f, 1.25f).Push();
    }

    // --- 1: Intro -------------------------------------------------------------------------
    // The room wakes up: a ring of light over the stage, the cyclorama breathing, and four
    // bars in, the back truss lifting out of the floor.
    private void Intro(float b)
    {
        Color(CycPars, b, 8, Ink.DeepBlue);
        Dim(CycPars, b, 8, Fx.Lit(60, 30)).Every(16).Fade(8, 8).Sym().Enters(0.5f);

        Color(TotemBars, b, 8, Ink.Cyan);
        Dim(TotemBars, b, 8, Fx.Lit(65)).Fade(8, 8).Lag(1.5f).Sym();

        Color(ApronBars, b, 8, Ink.DeepBlue);
        Dim(ApronBars, b, 8, Fx.Lit(55, 20)).Every(8).Fade(4, 4).Enters(1);

        Color(PixelBars, b, 8, Ink.DeepBlue);
        Dim(PixelBars, b, 8, Fx.Lit(70)).Every(8, 4.8f).Fade(0.64f, 4).Enters(1);

        // The sign comes on a letter at a time, and the edge of the stage draws itself from the thrust.
        Color(Sign, b, 8, Ink.Ice);
        Dim(Sign, b, 8, Fx.Lit(60)).Fade(4).Lag(6);

        Color(StageEdge, b, 8, Ink.DeepBlue);
        Dim(StageEdge, b, 8, Fx.Lit(60)).Every(8, 4.8f).Fade(0.64f, 4).Sym().Enters(1);

        Color(RingGlow, b, 8, Ink.DeepBlue);
        Dim(RingGlow, b, 8, Fx.Lit(60, 10)).Every(8, 6.4f).Fade(2.4f, 3.2f).Enters(1);

        Color(RoofPixels, b, 8, Ink.Ice);
        Dim(RoofPixels, b, 8, Fx.Sparkle(12, Seed(RoofPixels, AlpsEffectKind.Brightness, b), 70)).Every(2, 1.8f).Fade(0.4f, 1.2f);

        Cone(Halo, b, 8, 10);
        Move(Halo, b, 8, Fx.Aim(0, 0));
        Color(Halo, b, 8, Ink.DeepBlue);
        Dim(Halo, b, 8, Fx.Lit(65, 25)).Every(8, 6.4f).Fade(2.4f, 3.2f).Enters(1);

        // Out of the floor: each head rises from straight down a little after the one beside it.
        Cone(BackSpots, b + 4, 4, 7);
        Move(BackSpots, b + 4, 4, Fx.Aim(62, V.S(0, -30))).Fade(14).Lag(0.4f).Sym();
        Color(BackSpots, b + 4, 4, Ink.Ice);
        Dim(BackSpots, b + 4, 4, Fx.Lit(55)).Fade(8).Lag(0.4f).Sym();

        Color(PenlightRipple, b, 8, Ink.DeepBlue);
        Dim(PenlightRipple, b, 8, Fx.Lit(70)).Every(8, 7.2f).Fade(2.4f, 4).Enters(1);
    }

    // --- 9: Build -------------------------------------------------------------------------
    // The fan opens, the floor package leans out, and everything stops half a bar early.
    private void BuildUp(float b)
    {
        const float len = 7.5f;
        // Deep blue and violet in turn, each fading into the other, along the cloth.
        Color(CycPars, b, len, Fx.Colors(Ink.DeepBlue, Ink.Violet)).Every(8).Fade(8).Across(0.5f);
        Dim(CycPars, b, len, 60);

        Cone(BackSpots, b, len, 7);
        Move(BackSpots, b, len, Fx.Aim(62, V.S(0, -62))).Fade(24).Sym();
        Color(BackSpots, b, len, Ink.Cyan).Fade(24);
        Dim(BackSpots, b, len, 60);

        Cone(FloorSpots, b, len, 5);
        Move(FloorSpots, b, len, Fx.Aim(32, V.S(0, 50))).Fade(20).Sym();
        Color(FloorSpots, b, len, Ink.Blue);
        Dim(FloorSpots, b, len, Fx.Lit(60)).Fade(16);

        Cone(MidSpots, b, len, 16);
        Gobo(MidSpots, b, len, Fx.Gobo(8, 30, 4));
        Move(MidSpots, b, len, Fx.Aim(10, V.S(0, 18))).Sym();
        Color(MidSpots, b, len, Ink.White);
        Dim(MidSpots, b, len, Fx.Sparkle(2, Seed(MidSpots, AlpsEffectKind.Brightness, b), 70)).Every(1, 0.65f).Fade(0, 0.5f).Push();

        Color(TotemBars, b, len, Ink.Cyan);
        Dim(TotemBars, b, len, Fx.Lit(75)).Every(4, 1.32f).Fade(0, 1.2f).Push();

        Color(ApronBars, b, len, Ink.Blue);
        Dim(ApronBars, b, len, Fx.Lit(70)).Every(2, 1).Fade(0.2f, 0.6f).Sym().Across(1);

        Color(PixelBars, b, len, Fx.Gradient(Ink.Blue, Ink.Cyan, Ink.Blue)).Every(8).Across(1);
        Dim(PixelBars, b, len, Fx.Lit(80)).Every(2, 1.2f).Fade(0.2f, 0.8f).Sym().Across(1);

        Color(Sign, b, len, Ink.Cyan);
        Dim(Sign, b, len, Fx.Lit(80, 25)).Every(4, 1.32f).Fade(0, 1.2f).Push();

        Color(StageEdge, b, len, Ink.Blue);
        Dim(StageEdge, b, len, Fx.Lit(70)).Every(2, 1).Fade(0.2f, 0.6f).Sym().Across(1);

        Color(RingGlow, b, len, Fx.Gradient(Ink.Blue, Ink.Cyan, Ink.Blue)).Every(4).Across(1);
        Dim(RingGlow, b, len, Fx.Lit(75, 15)).Every(4, 3.2f).Fade(1.2f, 1.6f).Across(1);

        Color(RoofPixels, b, len, Fx.Gradient(Ink.Blue, Ink.Cyan, Ink.Blue)).Every(8).Across(1);
        Dim(RoofPixels, b, len, Fx.Lit(65)).Every(2, 0.84f).Fade(0.12f, 0.6f).Sym().Across(2);

        Color(Flashers, b + 6, 1.5f, Ink.White);
        Dim(Flashers, b + 6, 1.5f, Fx.Sparkle(2, Seed(Flashers, AlpsEffectKind.Brightness, b + 6), 80)).Every(0.5f, 0.3f).Fade(0, 0.15f).Push();

        FrontOnStage(b, len);
        Color(FrontWash, b, len, Ink.DeepBlue);
        Dim(FrontWash, b, len, 60);

        SideAcross(b, len);
        Color(SideWash, b, len, Ink.Violet);
        Dim(SideWash, b, len, 60);

        Cone(Halo, b, len, 14);
        Move(Halo, b, len, Fx.Aim(28, 0)).Fade(24);
        Color(Halo, b, len, Fx.Gradient(Ink.Blue, Ink.Cyan, Ink.Blue)).Every(4).Across(1);
        Dim(Halo, b, len, Fx.Lit(75, 30)).Every(4, 3.2f).Fade(1.2f, 1.6f).Across(1);

        // The blinders swell into the drop: dark until two beats before the stop, then up.
        Color(Blinders, b + 7, 0.5f, Ink.Warm);
        Dim(Blinders, b + 7, 0.5f, Fx.Lit(85)).Fade(2);

        Color(PenlightSweep, b, len, Ink.Blue);
        Dim(PenlightSweep, b, len, Fx.Lit(85, 25)).Every(4).Fade(2, 2).Across(1);
    }

    // --- 17 and 89: Drop A ----------------------------------------------------------------
    // Magenta and cyan. Mids fly out with the light off on the way back, the back truss
    // scissors, the floor package twirls.
    private void DropA(float b)
    {
        Color(Blinders, b, 8, Ink.Warm);
        Dim(Blinders, b, 8, Fx.Lit(100)).Every(16, 2.56f).Fade(0, 2.24f).Push();

        Cone(MidSpots, b, 8, 9);
        Move(MidSpots, b, 8, Fx.TiltSwing(5, 82, V.S(0, -30)).Blackout()).Every(2).Fade(1.2f, 0.8f).Push().Sym().Across(1);
        Color(MidSpots, b, 8, Ink.Magenta);
        Dim(MidSpots, b, 8, 100);

        // Odd and even heads cross and cross back, two beats each way.
        Cone(BackSpots, b, 8, 17);
        Gobo(BackSpots, b, 8, Fx.Gobo(4, 36, 3));
        Move(BackSpots, b, 8, Fx.Swing(52, 0, 0, V.OE(-55, 55))).Every(4).Fade(2, 2);
        Color(BackSpots, b, 8, Ink.Cyan);
        Dim(BackSpots, b, 8, 90);

        Cone(FloorSpots, b, 8, 5);
        Move(FloorSpots, b, 8, Fx.Circle(28, 0, 24)).Every(4).Fade(1).Across(1);
        Color(FloorSpots, b, 8, Fx.Colors(Ink.White, Ink.Cyan)).Every(4);
        Dim(FloorSpots, b, 8, 100);

        TotemsUp(b, 8);
        Color(TotemSpots, b, 8, Ink.White);
        Strobe(TotemSpots, b, 8, 0.5f);

        Cone(Halo, b, 8, 14);
        Move(Halo, b, 8, Fx.Aim(35, 0));
        Color(Halo, b, 8, Fx.Gradient(Ink.Magenta, Ink.Blue, Ink.Magenta)).Every(4).Across(1);
        Dim(Halo, b, 8, Fx.Lit(100, 35)).Every(2, 1).Fade(0.1f, 0.6f).Across(2);

        SideAcross(b, 8);
        Color(SideWash, b, 8, Fx.Colors(Ink.Magenta, Ink.Cyan)).Every(4);
        Dim(SideWash, b, 8, 85);

        FrontOverCrowd(b, 8, 8);
        Color(FrontWash, b, 8, Ink.Blue);
        Dim(FrontWash, b, 8, 70);

        // The fan stays as flat, as full and as thin as it is, and its beams run along it.
        Cone(Lasers, b, 8, 34);
        Laser(Lasers, b, 8, Fx.Laser(spinBeats: 8));
        Move(Lasers, b, 8, Fx.TiltSwing(-24, 4, 0)).Every(4).Fade(2, 2).Sym().Across(1);
        Color(Lasers, b, 8, Ink.Cyan);
        Kick(Lasers, b, 8, 45, 100);

        Color(CycPars, b, 8, Fx.Colors(Ink.Magenta, Ink.Cyan, Ink.Blue)).Every(2).Across(0.5f);
        Kick(CycPars, b, 8, 60, 95);

        Color(TotemBars, b, 8, Ink.Magenta);
        Dim(TotemBars, b, 8, Fx.Lit(85)).Every(1, 0.6f).Fade(0, 0.5f).Push().Lag(0.125f).Sym().Reverse();

        Color(ApronBars, b, 8, Ink.White);
        Dim(ApronBars, b, 8, Fx.Lit(95)).Every(1, 0.5f).Fade(0, 0.3f).Push().Across(1);

        Color(PixelBars, b, 8, Fx.Gradient(Ink.Magenta, Ink.Cyan, Ink.Magenta)).Every(2).Across(2);
        Dim(PixelBars, b, 8, Fx.Lit(100, 20)).Every(1, 0.7f).Fade(0, 0.6f).Push().Lag(0.02f).Sym();

        Color(Flashers, b, 8, Ink.Cyan);
        Dim(Flashers, b, 8, Fx.Sparkle(2, Seed(Flashers, AlpsEffectKind.Brightness, b))).Every(0.25f, 0.175f).Fade(0, 0.075f).Push();

        Color(StrobePanels, b, 8, Ink.White);
        Dim(StrobePanels, b, 8, Fx.Lit(100)).Every(4, 0.96f).Fade(0, 0.8f).Push().Lag(0.08f).Sym();

        Color(Sign, b, 8, Fx.Colors(Ink.Magenta, Ink.Cyan)).Every(4);
        Kick(Sign, b, 8, 40, 100);

        Color(StageEdge, b, 8, Fx.Gradient(Ink.Magenta, Ink.Cyan, Ink.Magenta)).Every(2).Across(2);
        Dim(StageEdge, b, 8, Fx.Lit(100, 15)).Every(1, 0.7f).Fade(0, 0.6f).Push().Lag(0.04f).Sym();

        Color(RingGlow, b, 8, Fx.Gradient(Ink.Magenta, Ink.Blue, Ink.Magenta)).Every(4).Across(1);
        Dim(RingGlow, b, 8, Fx.Lit(100, 10)).Every(2, 1).Fade(0.1f, 0.6f).Across(2);

        Color(RoofPixels, b, 8, Fx.Gradient(Ink.Magenta, Ink.Cyan, Ink.Magenta)).Every(2).Across(2);
        Dim(RoofPixels, b, 8, Fx.Lit(90)).Every(2, 0.56f).Fade(0.06f, 0.4f).Across(4);

        Color(PenlightSweep, b, 8, Fx.Colors(Ink.Magenta, Ink.Cyan)).Every(2);
        Dim(PenlightSweep, b, 8, Fx.Lit(100)).Every(2, 1.4f).Fade(0.2f, 0.8f).Across(1);
    }

    // --- 25: Drop B -----------------------------------------------------------------------
    // The same energy in amber and red, with the moves traded between the trusses.
    private void DropB(float b)
    {
        Color(Blinders, b, 8, Ink.Warm);
        Dim(Blinders, b, 7, Fx.Lit(100)).Every(16, 2.56f).Fade(0, 2.24f).Push();
        Dim(Blinders, b + 7, 1, Fx.Lit(100)).Every(0.5f, 0.35f).Fade(0, 0.2f).Push();

        Cone(MidSpots, b, 8, 9);
        Move(MidSpots, b, 8, Fx.Circle(45, 0, 30)).Every(4).Fade(1).Sym().Across(0.5f);
        Color(MidSpots, b, 8, Ink.Amber);
        Dim(MidSpots, b, 8, 100);

        Cone(BackSpots, b, 8, 8);
        Move(BackSpots, b, 8, Fx.TiltSwing(18, 90, 0).Blackout()).Every(2).Fade(1.2f, 0.8f).Push().Across(1);
        Color(BackSpots, b, 8, Ink.Red);
        Dim(BackSpots, b, 8, 100);

        Cone(FloorSpots, b, 8, 5);
        Move(FloorSpots, b, 8, Fx.Swing(40, 0, 0, V.OE(-50, 50))).Every(4).Fade(2, 2);
        Color(FloorSpots, b, 8, Ink.White);
        Dim(FloorSpots, b, 8, 100);

        TotemsUp(b, 8);
        Color(TotemSpots, b, 8, Ink.Amber);
        Strobe(TotemSpots, b, 8, 0.5f);

        Cone(Halo, b, 8, 14);
        Move(Halo, b, 8, Fx.TiltSwing(10, 60, 0)).Every(2).Fade(1, 1).Across(1);
        Color(Halo, b, 8, Fx.Colors(Ink.Amber, Ink.Red)).Every(2);
        Dim(Halo, b, 8, 100);

        SideAcross(b, 8);
        Color(SideWash, b, 8, Fx.Colors(Ink.Red, Ink.Amber)).Every(4);
        Dim(SideWash, b, 8, 85);

        FrontOverCrowd(b, 8, 4);
        Color(FrontWash, b, 8, Ink.Amber);
        Dim(FrontWash, b, 8, 70);

        // Fewer beams, a little thicker. A thicker beam glows wider, and one aimed at the eyes
        // of who looks on draws a line across all they see, so these stay near the fan's own.
        Cone(Lasers, b, 8, 22);
        Laser(Lasers, b, 8, Fx.Laser(beams: 5, thickness: 10));
        Move(Lasers, b, 8, Fx.TiltSwing(-28, 28, 90)).Every(2).Fade(1, 1).Sym().Across(0.5f);
        Color(Lasers, b, 8, Ink.Red);
        Dim(Lasers, b, 8, 100);

        Color(CycPars, b, 8, Fx.Colors(Ink.Red, Ink.Amber)).Every(2).Across(0.5f);
        Kick(CycPars, b, 8, 60, 95);

        Color(TotemBars, b, 8, Ink.Amber);
        Dim(TotemBars, b, 8, Fx.Lit(85)).Every(1, 0.6f).Fade(0, 0.5f).Push().Lag(0.125f).Sym();

        Color(ApronBars, b, 8, Ink.Red);
        Dim(ApronBars, b, 8, Fx.Lit(95)).Every(1, 0.5f).Fade(0, 0.3f).Push().Reverse().Across(1);

        Color(PixelBars, b, 8, Fx.Colors(Ink.Amber, Ink.Red)).Every(2);
        Dim(PixelBars, b, 8, Fx.Lit(100)).Every(1, 0.45f).Fade(0.05f, 0.3f).Across(2);

        Color(Flashers, b, 8, Ink.Amber);
        Dim(Flashers, b, 8, Fx.Sparkle(3, Seed(Flashers, AlpsEffectKind.Brightness, b))).Every(0.5f, 0.3f).Fade(0, 0.15f).Push();

        // On two and four.
        Color(StrobePanels, b, 8, Ink.Warm);
        Dim(StrobePanels, b + 0.25f, 7.75f, Fx.Lit(90)).Every(2, 0.7f).Fade(0, 0.6f).Push();

        Color(Sign, b, 8, Ink.Amber);
        Dim(Sign, b, 8, Fx.Lit(100, 20)).Every(1, 0.6f).Fade(0, 0.4f).Push().Across(1);

        Color(StageEdge, b, 8, Fx.Colors(Ink.Red, Ink.Amber)).Every(2);
        Dim(StageEdge, b, 8, Fx.Lit(95)).Every(1, 0.5f).Fade(0, 0.3f).Push().Reverse().Across(1);

        Color(RingGlow, b, 8, Fx.Colors(Ink.Amber, Ink.Red)).Every(2);
        Kick(RingGlow, b, 8, 30, 100);

        Color(RoofPixels, b, 8, Fx.Colors(Ink.Amber, Ink.Red)).Every(2);
        Dim(RoofPixels, b, 8, Fx.Lit(90)).Every(1, 0.28f).Fade(0.03f, 0.2f).Reverse().Across(2);

        Color(PenlightSweep, b, 8, Fx.Colors(Ink.Amber, Ink.Red)).Every(2);
        Dim(PenlightSweep, b, 8, Fx.Lit(100)).Every(2, 1.4f).Fade(0.2f, 0.8f).Reverse().Across(1);
    }

    // --- 33: Break ------------------------------------------------------------------------
    // Nearly dark. The mirror ball turns over the hall, the ring opens into a crown, the mids
    // pick the centre out, and the side washes are ready to follow a player. The drop stops
    // on the one, and what fades in starts a 32nd later, so nothing before it abuts and it
    // rises from dark instead of from the drop.
    private void Break(float b)
    {
        // No note turns the ball here, so it turns at its own speed.
        Color(MirrorBall, b, 8, Ink.Warm);
        Dim(MirrorBall, b + Cut, 8 - Cut, Fx.Lit(100)).Fade(4, 4);

        Color(Sign, b, 8, Ink.Warm);
        Dim(Sign, b + Cut, 8 - Cut, Fx.Lit(40)).Fade(2, 2);

        Color(StageEdge, b, 8, Ink.Amber);
        Dim(StageEdge, b, 8, Fx.Lit(45, 10)).Every(8).Fade(4, 4).Sym().Across(0.5f);

        Color(RingGlow, b, 8, Ink.Amber);
        Dim(RingGlow, b + Cut, 8 - Cut, Fx.Lit(45)).Fade(4, 4);

        Color(RoofPixels, b, 8, Ink.Warm);
        Dim(RoofPixels, b, 8, Fx.Sparkle(10, Seed(RoofPixels, AlpsEffectKind.Brightness, b), 70)).Every(1, 0.9f).Fade(0.2f, 0.6f);

        // The crown opens over four bars, holds, and closes over the last three.
        Cone(Halo, b, 8, 6);
        Move(Halo, b, 5, Fx.Aim(32, 0)).Fade(16);
        Move(Halo, b + 5, 3, Fx.Aim(0, 0)).Fade(12);
        Color(Halo, b, 8, Ink.Amber);
        Dim(Halo, b + Cut, 8 - Cut, Fx.Lit(85)).Fade(4, 4);

        Cone(MidSpots, b, 8, 12);
        Gobo(MidSpots, b, 8, Fx.Gobo(16, 0, 6));
        Move(MidSpots, b, 8, Fx.Aim(V.S(10, 45), V.S(0, 85))).Sym();
        Color(MidSpots, b, 8, Ink.Warm);
        Dim(MidSpots, b + Cut, 8 - Cut, Fx.Lit(V.S(100, -100))).Fade(2, 2).Sym();

        // Embers: each par drifts from one warm colour to the next of its own.
        Color(CycPars, b, 8, Fx.RandomColors(Seed(CycPars, AlpsEffectKind.Color, b), Ink.Amber, Ink.Red, Ink.Violet)).Every(4).Fade(4).Lag(0.4f);
        Dim(CycPars, b + Cut, 8 - Cut, Fx.Lit(50)).Fade(2, 2);

        Color(TotemBars, b, 8, Ink.Warm);
        Dim(TotemBars, b, 8, Fx.Sparkle(1, Seed(TotemBars, AlpsEffectKind.Brightness, b), 80)).Every(0.5f, 0.45f).Fade(0.1f, 0.3f);

        Color(ApronBars, b, 8, Ink.Amber);
        Dim(ApronBars, b, 8, Fx.Lit(55, 20)).Every(8).Fade(4, 4).Sym().Across(0.5f);

        Color(PixelBars, b, 8, Ink.Warm);
        Dim(PixelBars, b, 8, Fx.Sparkle(5, Seed(PixelBars, AlpsEffectKind.Brightness, b), 80)).Every(0.5f, 0.45f).Fade(0.1f, 0.3f);

        FrontOnStage(b, 8);
        Color(FrontWash, b, 8, Ink.Warm);
        Dim(FrontWash, b + Cut, 8 - Cut, Fx.Lit(60)).Fade(4, 2);

        Cone(SideWash, b, 8, 30);
        Move(SideWash, b, 8, Fx.Aim(35, 90)).Sym();
        Color(SideWash, b, 8, Ink.Warm);
        Dim(SideWash, b + Cut, 8 - Cut, Fx.Lit(65)).Fade(4, 2);
        // Below the side wash's moves: once a display name is typed into this note, the heads follow that player.
        Move(SideWashFollow, b, 8, Fx.Follow(string.Empty)).Fade(2);

        Color(PenlightRipple, b, 8, Ink.Amber);
        Dim(PenlightRipple, b, 8, Fx.Lit(85)).Every(8, 7.2f).Fade(2.4f, 4).Across(1);
    }

    // --- 41: Verse ------------------------------------------------------------------------
    // Sixteen bars of groove in teal and violet. The back truss scissors, then half way
    // breathes as a fan that grows out of the scissors, and the mids wander.
    private void Verse(float b)
    {
        Cone(BackSpots, b, 16, 10);
        Move(BackSpots, b, 8, Fx.Swing(50, V.S(0, -20), V.OE(20, -20), 0)).Every(8).Fade(4, 4).Sym();
        Alternate(BackSpots, AlpsEffectKind.Move, b + 8, 8, 4, Fx.Aim(54, V.S(0, -45)), Fx.Aim(54, V.S(0, 40)), symmetric: true);
        Color(BackSpots, b, 16, Fx.Colors(Ink.Teal, Ink.Violet)).Every(8);
        Dim(BackSpots, b, 16, 70);

        Cone(MidSpots, b, 16, 18);
        Gobo(MidSpots, b, 16, Fx.Gobo(8, 20, 5));
        Move(MidSpots, b, 16, Fx.Wander(25, 0, 20, 40, Seed(MidSpots, AlpsEffectKind.Move, b))).Every(4).Fade(4).Lag(0.4f);
        Color(MidSpots, b, 16, Ink.Lavender);
        Dim(MidSpots, b, 16, 60);

        Cone(FloorSpots, b, 16, 6);
        Move(FloorSpots, b, 16, Fx.TiltSwing(50, 15, V.S(0, 35))).Every(8).Fade(4, 4).Lag(0.5f).Sym().Running();
        Color(FloorSpots, b, 16, Ink.Teal);
        Dim(FloorSpots, b, 16, Fx.Lit(80, 30)).Every(8).Fade(4, 4).Lag(0.5f).Sym().Running();

        Cone(TotemSpots, b + 8, 8, 5);
        Move(TotemSpots, b + 8, 8, Fx.TiltSwing(30, 2, V.S(5, 32))).Every(8).Fade(4, 4).Sym().Across(0.5f);
        Color(TotemSpots, b + 8, 8, Ink.Teal);
        Dim(TotemSpots, b + 8, 8, Fx.Lit(55)).Fade(4);

        Cone(Halo, b, 16, 16);
        Move(Halo, b, 16, Fx.Aim(22, 0));
        Color(Halo, b, 16, Fx.Gradient(Ink.Teal, Ink.Violet, Ink.Teal)).Every(16).Across(1);
        Dim(Halo, b, 16, 70);

        // Violet and teal in turn, each fading into the other over two bars.
        SideAcross(b, 16);
        Color(SideWash, b, 16, Fx.Colors(Ink.Violet, Ink.Teal)).Every(8).Fade(8);
        Dim(SideWash, b, 16, 70);

        FrontOnStage(b, 16);
        Color(FrontWash, b, 16, Fx.Colors(Ink.Teal, Ink.Violet)).Every(8).Fade(8);
        Dim(FrontWash, b, 16, 65);

        // Neighbours a colour apart and swapping every two bars.
        Color(CycPars, b, 16, Fx.Colors(Ink.Teal, Ink.Violet).Offset(1)).Every(8);
        Dim(CycPars, b, 16, 65);

        // On the and of every beat.
        Color(TotemBars, b, 16, Ink.Lavender);
        Dim(TotemBars, b + 0.125f, 15.875f, Fx.Lit(75)).Every(1, 0.5f).Fade(0, 0.4f).Push();

        Color(ApronBars, b, 16, Ink.Violet);
        Dim(ApronBars, b, 16, Fx.Lit(75, 25)).Every(4).Fade(2, 2).Sym().Across(1);

        Color(PixelBars, b, 16, Fx.Gradient(Ink.Teal, Ink.Violet, Ink.Teal)).Every(8).Across(1);
        Dim(PixelBars, b, 16, Fx.Lit(70, 20)).Every(4).Fade(2, 2).Sym().Across(1);

        Color(Sign, b, 16, Fx.Colors(Ink.Teal, Ink.Violet)).Every(8);
        Dim(Sign, b, 16, 60);

        Color(StageEdge, b, 16, Fx.Gradient(Ink.Teal, Ink.Violet, Ink.Teal)).Every(8).Across(1);
        Dim(StageEdge, b, 16, Fx.Lit(65, 15)).Every(4).Fade(2, 2).Sym().Across(1);

        Color(RingGlow, b, 16, Fx.Gradient(Ink.Teal, Ink.Violet, Ink.Teal)).Every(16).Across(1);
        Dim(RingGlow, b, 16, Fx.Lit(75, 25)).Every(8, 6.4f).Fade(1.6f, 4).Across(1);

        Color(RoofPixels, b, 16, Ink.Lavender);
        Dim(RoofPixels, b, 16, Fx.Lit(70)).Every(4, 1.44f).Fade(0.16f, 1.2f).Across(3);

        Color(PenlightSweep, b, 16, Ink.Teal);
        Dim(PenlightSweep, b, 16, Fx.Lit(80, 35)).Every(16).Fade(8, 8).Across(1);
        Color(PenlightRipple, b + 8, 8, Ink.Violet);
        Dim(PenlightRipple, b + 8, 8, Fx.Lit(90)).Every(4, 3.6f).Fade(1.2f, 2).Across(1);
    }

    // --- 57: Riser ------------------------------------------------------------------------
    // Every beam climbs for eight bars while the pulse doubles every two.
    private void Riser(float b)
    {
        var beats = new[] { 2f, 1f, 0.5f, 0.25f };

        Climb(MidSpots, AlpsEffectKind.Move, b, 8, Fx.Aim(2, V.S(0, -20)), Fx.Aim(88, V.S(0, -20)), true);
        Climb(BackSpots, AlpsEffectKind.Move, b, 8, Fx.Aim(2, V.S(0, -35)), Fx.Aim(88, V.S(0, -35)), true);
        Climb(FloorSpots, AlpsEffectKind.Move, b, 8, Fx.Aim(65, V.S(0, 30)), Fx.Aim(0, V.S(0, 30)), true);
        Climb(TotemSpots, AlpsEffectKind.Move, b, 8, Fx.Aim(55, V.S(5, 25)), Fx.Aim(0, V.S(5, 25)), true);

        foreach (var spots in Spots)
        {
            Climb(spots, AlpsEffectKind.Cone, b, 8, Fx.Cone(14), Fx.Cone(4));
            Color(spots, b, 8, Fx.Gradient(Ink.Blue, Ink.Ice, Ink.White));
            for (var i = 0; i < 4; i++)
            {
                var beat = beats[i];
                Dim(spots, b + i * 2, 2, Fx.Lit(100, 15)).Every(beat, beat * 0.6f).Fade(0, beat * 0.3f).Push();
            }
        }

        Flicker(MidSpots, b + 6, 2, Fx.Flicker(22, 0.6f));
        Flicker(BackSpots, b + 6, 2, Fx.Flicker(22, 0.6f));

        // Four beams to begin with, and ten times as many by the drop.
        Climb(Lasers, AlpsEffectKind.Cone, b, 8, Fx.Cone(40), Fx.Cone(3));
        Climb(Lasers, AlpsEffectKind.Laser, b, 8, Fx.Laser(beams: 4), Fx.Laser(beams: 40));
        Climb(Lasers, AlpsEffectKind.Move, b, 8, Fx.Aim(-22, 0), Fx.Aim(8, 0));
        Color(Lasers, b, 8, Fx.Gradient(Ink.Blue, Ink.Ice, Ink.White));

        Cone(Halo, b, 8, 12);
        Climb(Halo, AlpsEffectKind.Move, b, 8, Fx.Aim(10, 0), Fx.Aim(55, 0));
        Color(Halo, b, 8, Fx.Gradient(Ink.Blue, Ink.Ice, Ink.White));
        for (var i = 0; i < 4; i++)
        {
            var bar = b + i * 2;
            var beat = beats[i];
            Hits(TotemBars, bar, beat, 0, 85);
            Hits(Lasers, bar, beat, 25, 100);
            Hits(ApronBars, bar, beat, 0, 85).Sym().Across(1);
            Hits(PixelBars, bar, beat, 0, 100).Sym().Across(1);
            Hits(Flashers, bar, beat, 0, 100);
            Hits(Sign, bar, beat, 20, 100);
            Hits(StageEdge, bar, beat, 0, 90).Sym().Across(1);
            Hits(RoofPixels, bar, beat, 0, 90).Sym().Across(1);
            Dim(Halo, bar, 2, Fx.Lit(100, 25)).Every(beat * 2f, beat * 1.1f).Fade(beat * 0.1f, beat * 0.6f).Across(1);
            Dim(RingGlow, bar, 2, Fx.Lit(100, 15)).Every(beat * 2f, beat * 1.1f).Fade(beat * 0.1f, beat * 0.6f).Across(1);
            Dim(PenlightSweep, bar, 2, Fx.Lit(100, 35)).Every(beat * 2f, beat * 1.4f).Fade(beat * 0.2f, beat * 0.8f).Across(1);
        }

        Color(TotemBars, b, 8, Ink.White);
        Color(ApronBars, b, 8, Ink.White);
        Color(PixelBars, b, 8, Fx.Gradient(Ink.Blue, Ink.Ice, Ink.White));
        Color(Flashers, b, 8, Ink.White);
        foreach (var glowing in new[] { Sign, StageEdge, RingGlow, RoofPixels, PenlightSweep })
        {
            Color(glowing, b, 8, Fx.Gradient(Ink.Blue, Ink.Ice, Ink.White));
        }

        // The panels hold back until the last bar.
        Color(StrobePanels, b + 7, 1, Ink.White);
        Dim(StrobePanels, b + 7, 1, Fx.Lit(100)).Every(0.25f, 0.15f).Fade(0, 0.075f).Push();

        Color(CycPars, b, 8, Fx.Gradient(Ink.DeepBlue, Ink.Ice, Ink.White));
        Climb(CycPars, AlpsEffectKind.Brightness, b, 8, Fx.Lit(35), Fx.Lit(100));

        Cone(FrontWash, b, 8, 30);
        Climb(FrontWash, AlpsEffectKind.Move, b, 8, Fx.Aim(45, V.S(0, -35)), Fx.Aim(85, V.S(0, -35)), true);
        Color(FrontWash, b, 8, Fx.Gradient(Ink.Blue, Ink.Ice, Ink.White));
        Climb(FrontWash, AlpsEffectKind.Brightness, b, 8, Fx.Lit(35), Fx.Lit(85));

        SideAcross(b, 8);
        Color(SideWash, b, 8, Ink.Blue);
        Dim(SideWash, b, 8, 60);

        // The blinders swell over the last three beats.
        Color(Blinders, b + 7.25f, 0.75f, Ink.Warm);
        Dim(Blinders, b + 7.25f, 0.75f, Fx.Lit(100)).Fade(3);
    }

    /// <summary>A pulse for two bars: a hit every <paramref name="beats"/> beats, up to <paramref name="high"/> and down to <paramref name="low"/>.</summary>
    private AlpsNote Hits(string target, float bar, float beats, float low, float high)
    {
        return Dim(target, bar, 2, Fx.Lit(high, low)).Every(beats, beats * 0.6f).Fade(0, beats * 0.3f).Push();
    }

    // --- 65: Drop C -----------------------------------------------------------------------
    // Red and white, twice as fast, opened by a flash of the whole rig.
    private void DropC(float b)
    {
        Flash(b);

        Color(Blinders, b, 8, Ink.Warm);
        Dim(Blinders, b, 8, Fx.Lit(100)).Every(8, 1.84f).Fade(0, 1.6f).Push();

        Cone(MidSpots, b, 8, 6);
        Move(MidSpots, b, 8, Fx.Circle(40, 0, 32, 1.6f)).Every(2).Fade(0.5f).Across(1);
        Color(MidSpots, b, 8, Ink.White);
        Dim(MidSpots, b, 8, 100);

        Cone(BackSpots, b, 8, 9);
        Move(BackSpots, b, 8, Fx.TiltSwing(15, 88, 0).Blackout()).Every(2).Fade(1.2f, 0.8f).Push().Reverse().Across(1);
        Color(BackSpots, b, 8, Ink.Red);
        Dim(BackSpots, b, 8, 100);

        Cone(FloorSpots, b, 8, 5);
        Move(FloorSpots, b, 8, Fx.Swing(42, 0, 0, V.OE(-60, 60))).Every(2).Fade(1, 1);
        Color(FloorSpots, b, 8, Ink.White);
        Dim(FloorSpots, b, 8, 100);
        Flicker(FloorSpots, b, 8, Fx.Flicker(16, 0.45f));

        TotemsUp(b, 8);
        Color(TotemSpots, b, 8, Ink.Red);
        Strobe(TotemSpots, b, 8, 0.5f);

        Cone(Halo, b, 8, 12);
        Move(Halo, b, 8, Fx.TiltSwing(50, 15, 0)).Every(4).Fade(2, 2).Across(0.5f);
        Color(Halo, b, 8, Fx.Colors(Ink.White, Ink.Red)).Every(1);
        Strobe(Halo, b, 8, 0.55f);

        SideAcross(b, 8);
        Color(SideWash, b, 8, Ink.Red);
        Dim(SideWash, b, 8, 90);

        FrontOverCrowd(b, 8, 4);
        Color(FrontWash, b, 8, Ink.Red);
        Dim(FrontWash, b, 8, 75);

        // Round cones instead of fans: six tunnels over the crowd that open on the kick, their
        // beams going round once a bar.
        Cone(Lasers, b, 8, Fx.Sway(14, 5)).Every(1, 0.7f).Fade(0, 0.6f).Push();
        Laser(Lasers, b, 8, Fx.Laser(0, 12, 10, 4));
        Move(Lasers, b, 8, Fx.TiltSwing(-18, -4, 0)).Every(4).Fade(2, 2).Sym().Across(1);
        Color(Lasers, b, 8, Fx.Colors(Ink.White, Ink.Red)).Every(2);
        Dim(Lasers, b, 8, 100);

        Color(CycPars, b, 8, Fx.Colors(Ink.Red, Ink.White)).Every(1).Across(0.5f);
        Kick(CycPars, b, 8, 60, 95);

        Color(TotemBars, b, 8, Ink.White);
        Dim(TotemBars, b, 8, Fx.Sparkle(3, Seed(TotemBars, AlpsEffectKind.Brightness, b), 85)).Every(0.25f, 0.15f).Fade(0, 0.05f).Push();

        Color(ApronBars, b, 8, Ink.Red);
        Dim(ApronBars, b, 8, Fx.Lit(95)).Every(1, 0.5f).Fade(0, 0.3f).Push().Sym().Across(1);

        Color(PixelBars, b, 8, Fx.Colors(Ink.White, Ink.Red)).Every(1);
        Dim(PixelBars, b, 8, Fx.Sparkle(19, Seed(PixelBars, AlpsEffectKind.Brightness, b))).Every(0.25f, 0.15f).Fade(0, 0.05f).Push();

        Color(Flashers, b, 8, Ink.White);
        Dim(Flashers, b, 8, Fx.Sparkle(3, Seed(Flashers, AlpsEffectKind.Brightness, b))).Every(0.25f, 0.15f).Fade(0, 0.05f).Push();

        Color(StrobePanels, b, 8, Ink.White);
        Dim(StrobePanels, b, 8, Fx.Lit(100)).Every(4, 1.16f).Fade(0, 1).Push().Lag(0.08f).Sym().Reverse();

        Color(Sign, b, 8, Fx.Colors(Ink.White, Ink.Red)).Every(1);
        Dim(Sign, b, 8, Fx.Sparkle(2, Seed(Sign, AlpsEffectKind.Brightness, b))).Every(0.25f, 0.15f).Fade(0, 0.05f).Push();

        Color(StageEdge, b, 8, Ink.Red);
        Dim(StageEdge, b, 8, Fx.Lit(95)).Every(1, 0.5f).Fade(0, 0.3f).Push().Sym().Across(1);

        Color(RingGlow, b, 8, Fx.Colors(Ink.White, Ink.Red)).Every(1);
        Dim(RingGlow, b, 8, Fx.Lit(100)).Every(1, 0.5f).Fade(0.05f, 0.3f).Across(2);

        Color(RoofPixels, b, 8, Fx.Colors(Ink.White, Ink.Red)).Every(1);
        Dim(RoofPixels, b, 8, Fx.Sparkle(58, Seed(RoofPixels, AlpsEffectKind.Brightness, b), 90)).Every(0.25f, 0.15f).Fade(0, 0.05f).Push();

        Color(PenlightSweep, b, 8, Fx.Colors(Ink.Red, Ink.White)).Every(1);
        Dim(PenlightSweep, b, 8, Fx.Lit(100)).Every(2, 1.4f).Fade(0.2f, 0.8f).Sym().Across(1);
    }

    // --- 73 and 97: Rainbow ---------------------------------------------------------------
    // Every group scrolls the colour wheel at its own speed.
    private void Rainbow(float b)
    {
        Flash(b);

        Color(Blinders, b, 8, Ink.Warm);
        Dim(Blinders, b, 6, Fx.Lit(100)).Every(8, 1.84f).Fade(0, 1.6f).Push();
        Dim(Blinders, b + 6, 2, Fx.Lit(100)).Every(4, 1.12f).Fade(0, 1).Push();

        Cone(MidSpots, b, 8, 8);
        Move(MidSpots, b, 8, Fx.Circle(45, 0, 25, 2)).Every(4).Fade(1).Across(1);
        Color(MidSpots, b, 8, Fx.Gradient(Ink.Rainbow)).Every(4).Across(1);
        Dim(MidSpots, b, 8, 100);

        Cone(BackSpots, b, 8, 11);
        Gobo(BackSpots, b, 8, Fx.Gobo(2, 36, 7));
        Move(BackSpots, b, 8, Fx.Circle(50, 0, 34)).Every(4).Fade(1).Sym().Across(1);
        Color(BackSpots, b, 8, Fx.Gradient(Ink.Rainbow)).Every(8).Across(1);
        Dim(BackSpots, b, 8, 100);

        // The fan snaps open and shut on every beat.
        Cone(FloorSpots, b, 8, 5);
        Alternate(FloorSpots, AlpsEffectKind.Move, b, 8, 1, Fx.Aim(V.S(0, 55), 90), Fx.Aim(V.S(0, 5), 90), push: true, symmetric: true);
        Color(FloorSpots, b, 8, Fx.Gradient(Ink.Rainbow)).Every(2).Across(1);
        Dim(FloorSpots, b, 8, 100);

        Cone(TotemSpots, b, 8, 4);
        Move(TotemSpots, b, 8, Fx.TiltSwing(35, 2, V.S(5, 35))).Every(4).Fade(2, 2).Sym().Across(0.5f);
        Color(TotemSpots, b, 8, Fx.Gradient(Ink.Rainbow)).Every(4).Across(1);
        Dim(TotemSpots, b, 8, 100);

        Cone(Halo, b, 8, 14);
        Move(Halo, b, 8, Fx.TiltSwing(15, 55, 0)).Every(2).Fade(1, 1).Across(1);
        Color(Halo, b, 8, Fx.Gradient(Ink.Rainbow)).Every(4).Across(1);
        Dim(Halo, b, 8, Fx.Lit(100, 40)).Every(1, 0.55f).Fade(0.05f, 0.3f).Across(3);

        SideAcross(b, 8);
        Color(SideWash, b, 8, Fx.Gradient(Ink.Rainbow)).Every(8).Across(1);
        Dim(SideWash, b, 8, 90);

        FrontOverCrowd(b, 8, 4);
        Color(FrontWash, b, 8, Fx.Gradient(Ink.Rainbow)).Every(8).Across(1);
        Dim(FrontWash, b, 8, 75);

        // A fan is the same one a half turn on, so a pan that runs from -90 to 90 turns it for good.
        Cone(Lasers, b, 8, 38);
        Laser(Lasers, b, 8, Fx.Laser());
        Move(Lasers, b, 8, Fx.PanSwing(0, -90, 90)).Every(8).Fade(8).Sym().Across(1);
        Color(Lasers, b, 8, Fx.Gradient(Ink.Rainbow)).Every(4).Across(1);
        Dim(Lasers, b, 8, 100);

        Color(CycPars, b, 8, Fx.Gradient(Ink.Rainbow)).Every(4).Across(1);
        Kick(CycPars, b, 8, 65, 100);

        Color(TotemBars, b, 8, Fx.Gradient(Ink.Rainbow)).Every(2).Across(1);
        Kick(TotemBars, b, 8, 20, 85);

        Color(ApronBars, b, 8, Fx.Gradient(Ink.Rainbow)).Every(2).Across(1);
        Dim(ApronBars, b, 8, Fx.Lit(95, 20)).Every(1, 0.5f).Fade(0, 0.3f).Push().Across(1);

        Color(PixelBars, b, 8, Fx.Gradient(Ink.Rainbow)).Every(2).Across(1);
        Kick(PixelBars, b, 8, 45, 100);

        Color(Flashers, b, 8, Fx.Gradient(Ink.Rainbow)).Every(2).Across(1);
        Dim(Flashers, b, 8, Fx.Lit(100)).Every(1, 0.5f).Fade(0, 0.4f).Push().Across(1);

        // The blinders hit on every other bar, and the panels on the bars between.
        Color(StrobePanels, b, 8, Fx.Gradient(Ink.Rainbow)).Every(4).Across(1);
        Dim(StrobePanels, b + 1, 7, Fx.Lit(100)).Every(8, 1.84f).Fade(0, 1.6f).Push();

        Color(Sign, b, 8, Fx.Gradient(Ink.Rainbow)).Every(4).Across(0.5f);
        Kick(Sign, b, 8, 50, 100);

        Color(StageEdge, b, 8, Fx.Gradient(Ink.Rainbow)).Every(2).Across(1);
        Dim(StageEdge, b, 8, Fx.Lit(95, 20)).Every(1, 0.5f).Fade(0, 0.3f).Push().Across(1);

        Color(RingGlow, b, 8, Fx.Gradient(Ink.Rainbow)).Every(4).Across(1);
        Dim(RingGlow, b, 8, Fx.Lit(100, 30)).Every(1, 0.55f).Fade(0.05f, 0.3f).Across(3);

        Color(RoofPixels, b, 8, Fx.Gradient(Ink.Rainbow)).Every(4).Across(2);
        Dim(RoofPixels, b, 8, Fx.Lit(90, 30)).Every(2).Fade(1, 1).Across(2);

        Color(PenlightSweep, b, 8, Fx.Gradient(Ink.Rainbow)).Every(4).Across(1);
        Dim(PenlightSweep, b, 8, Fx.Lit(100, 60)).Every(2).Fade(1, 1).Across(1);
    }

    // --- 81: Bridge -----------------------------------------------------------------------
    // Half time: the music stays at 128 BPM, and the lights move at half its pace, so every
    // interval and fade here is twice what it would be in a drop.
    private void Bridge(float b)
    {
        Cone(BackSpots, b, 8, 16);
        Move(BackSpots, b, 8, Fx.TiltSwing(82, 44, 0)).Every(8).Fade(4, 4);
        Color(BackSpots, b, 8, Ink.Blue);
        Dim(BackSpots, b, 8, 110);

        // The same wall half a cycle late: its rhythm started four beats before the note.
        Cone(MidSpots, b, 8, 16);
        Move(MidSpots, b, 8, Fx.TiltSwing(82, 44, 0)).Every(8).Fade(4, 4).ClipIn(4);
        Color(MidSpots, b, 8, Ink.Azure);
        Dim(MidSpots, b, 8, 110);

        Cone(FloorSpots, b, 8, 3);
        Move(FloorSpots, b, 8, Fx.Aim(0, 0));
        Color(FloorSpots, b, 8, Ink.White);
        Dim(FloorSpots, b, 8, Fx.Lit(100)).Every(4, 3).Fade(0, 2.8f).Push().Lag(0.5f).Sym().Running();

        Cone(Halo, b, 8, 8);
        Move(Halo, b, 8, Fx.Aim(0, 0));
        Color(Halo, b, 8, Ink.DeepBlue);
        Dim(Halo, b, 8, 55);

        Color(CycPars, b, 8, Ink.Violet);
        Dim(CycPars, b, 8, 55);

        // The fan breathes wider and narrower, its many thin beams going slowly round.
        Cone(Lasers, b, 8, Fx.Sway(44, 26)).Every(16).Fade(8, 8);
        Laser(Lasers, b, 8, Fx.Laser(90, 24, 6, 32));
        Move(Lasers, b, 8, Fx.TiltSwing(2, -24, 0)).Every(16).Fade(8, 8).Lag(1).Sym().Running();
        Color(Lasers, b, 8, Ink.Azure);
        // From dark: a 32nd after the rainbow's lasers stop.
        Dim(Lasers, b + Cut, 8 - Cut, Fx.Lit(85)).Fade(8, 4);

        Color(TotemBars, b, 8, Ink.Blue);
        Dim(TotemBars, b, 8, Fx.Lit(75)).Every(4, 2.6f).Fade(0, 2.4f).Push();

        Color(ApronBars, b, 8, Ink.DeepBlue);
        Dim(ApronBars, b, 8, Fx.Lit(55, 20)).Every(8).Fade(4, 4).Sym().Across(0.5f);

        Color(PixelBars, b, 8, Ink.Azure);
        Dim(PixelBars, b, 8, Fx.Lit(80)).Every(8, 4.8f).Fade(0.64f, 4).Across(2);

        // A note on the ball's gobo lane turns it, here faster than it turns on its own.
        Gobo(MirrorBall, b, 8, Fx.Turn(48));
        Color(MirrorBall, b, 8, Ink.Ice);
        Dim(MirrorBall, b, 8, Fx.Lit(100)).Fade(8, 4);

        Color(Sign, b, 8, Ink.Azure);
        Dim(Sign, b, 8, 45);

        Color(StageEdge, b, 8, Ink.DeepBlue);
        Dim(StageEdge, b, 8, Fx.Lit(70)).Every(8, 4.8f).Fade(0.64f, 4).Sym().Across(2);

        Color(RingGlow, b, 8, Ink.DeepBlue);
        Dim(RingGlow, b, 8, Fx.Lit(60, 15)).Every(8, 6.4f).Fade(2.4f, 3.2f).Across(1);

        Color(RoofPixels, b, 8, Ink.Azure);
        Dim(RoofPixels, b, 8, Fx.Sparkle(10, Seed(RoofPixels, AlpsEffectKind.Brightness, b), 70)).Every(2, 1.8f).Fade(0.4f, 1.2f);

        SideAcross(b, 8);
        Color(SideWash, b, 8, Ink.DeepBlue);
        Dim(SideWash, b, 8, 65);

        Color(PenlightRipple, b, 8, Ink.Blue);
        Dim(PenlightRipple, b, 8, Fx.Lit(85)).Every(8, 7.2f).Fade(2.4f, 4).Across(1);
    }

    // --- 89: what the last Drop A adds ------------------------------------------------------
    private void FinaleExtras(float b)
    {
        Flash(b);
        Flicker(MidSpots, b, 8, Fx.Flicker(18, 0.4f));
        Flicker(BackSpots, b, 8, Fx.Flicker(14, 0.35f));
        Color(PenlightRipple, b, 8, Ink.White);
        Dim(PenlightRipple, b, 8, Fx.Lit(85)).Every(2, 1.2f).Fade(0, 1).Push().Across(1);

        // The ball joins the last drop, turning fast, and the panels chatter through its last
        // bar, a note over the one already on their lane.
        Gobo(MirrorBall, b, 8, Fx.Turn(32));
        Color(MirrorBall, b, 8, Ink.White);
        Kick(MirrorBall, b, 8, 40, 100);
        Dim(StrobePanels, b + 7, 1, Fx.Lit(100)).Every(0.25f, 0.15f).Fade(0, 0.075f).Push();
    }

    // --- 105: Outro -----------------------------------------------------------------------
    // One last hit, then the beams gather on the middle of the deck and everything fades, the
    // patterns a step at a time, the sign a letter at a time and the mirror ball last.
    private void Outro(float b)
    {
        Flash(b);
        Color(Blinders, b, 2, Ink.Warm);
        Dim(Blinders, b, 2, Fx.Lit(100)).Fade(0, 8).Push();

        Cone(MidSpots, b, 6, Fx.Cone(4)).Fade(16);
        Move(MidSpots, b, 6, Fx.Aim(8, V.S(0, 40))).Fade(16).Sym();
        Color(MidSpots, b, 6, Ink.Ice);
        Dim(MidSpots, b, 6, Fx.Lit(70)).Fade(0, 12);

        Cone(BackSpots, b, 6, Fx.Cone(4)).Fade(16);
        Move(BackSpots, b, 6, Fx.Aim(15, V.S(0, 50))).Fade(16).Sym();
        Color(BackSpots, b, 6, Ink.Blue);
        Dim(BackSpots, b, 6, Fx.Lit(70)).Fade(0, 12);

        Cone(FloorSpots, b, 4, 4);
        Move(FloorSpots, b, 4, Fx.Aim(0, 0)).Fade(2);
        Color(FloorSpots, b, 4, Ink.Blue);
        Dim(FloorSpots, b, 4, Fx.Lit(60)).Fade(0, 8);

        Cone(Halo, b, 8, 8);
        Move(Halo, b, 8, Fx.Aim(0, 0)).Fade(4);
        Color(Halo, b, 8, Ink.DeepBlue);
        Fading(b, 8, 4, (bar, bars, share) => Dim(Halo, bar, bars, Fx.Lit(75 * share, 35 * share)).Every(8, 6.4f).Fade(2.4f, 3.2f).Across(1));

        Climb(Lasers, AlpsEffectKind.Move, b, 6, Fx.Aim(-16, 0), Fx.Aim(12, 0));
        Cone(Lasers, b, 6, Fx.Cone(2)).Fade(20);
        Laser(Lasers, b, 6, Fx.Laser(beams: 4)).Fade(20);
        Color(Lasers, b, 6, Ink.Blue);
        Dim(Lasers, b, 6, Fx.Lit(75)).Fade(0, 12);

        Color(CycPars, b, 0.5f, Ink.Violet);
        Color(CycPars, b + 0.5f, 7.5f, Ink.DeepBlue).Fade(24);
        Dim(CycPars, b, 8, Fx.Lit(60)).Fade(0, 24);

        Color(TotemBars, b, 6, Ink.Warm);
        Fading(b, 6, 3, (bar, bars, share) => Dim(TotemBars, bar, bars, Fx.Sparkle(1, Seed(TotemBars, AlpsEffectKind.Brightness, bar), 80 * share)).Every(0.5f, 0.45f).Fade(0.1f, 0.3f));

        Color(ApronBars, b, 6, Ink.DeepBlue);
        Fading(b, 6, 3, (bar, bars, share) => Dim(ApronBars, bar, bars, Fx.Lit(55 * share, 20 * share)).Every(8).Fade(4, 4).Sym().Across(0.5f));

        Color(PixelBars, b, 6, Ink.Blue);
        Fading(b, 6, 3, (bar, bars, share) => Dim(PixelBars, bar, bars, Fx.Lit(70 * share)).Every(8, 4.8f).Fade(0.64f, 4).Across(1));

        // The sign goes out a letter at a time: a dark note fading in from the lit one, each
        // letter a bar after the one before it.
        Color(Sign, b, 7, Ink.Ice);
        Dim(Sign, b, 3, 65);
        Dim(Sign, b + 3, 4, Fx.Lit(0)).Fade(4).Lag(4);

        Color(StageEdge, b, 6, Ink.DeepBlue);
        Fading(b, 6, 3, (bar, bars, share) => Dim(StageEdge, bar, bars, Fx.Lit(60 * share)).Every(8, 4.8f).Fade(0.64f, 4).Sym().Across(1));

        Color(RingGlow, b, 8, Ink.DeepBlue);
        Fading(b, 8, 4, (bar, bars, share) => Dim(RingGlow, bar, bars, Fx.Lit(60 * share, 10 * share)).Every(8, 6.4f).Fade(2.4f, 3.2f).Across(1));

        Color(RoofPixels, b, 8, Ink.Ice);
        Fading(b, 8, 4, (bar, bars, share) => Dim(RoofPixels, bar, bars, Fx.Sparkle(12, Seed(RoofPixels, AlpsEffectKind.Brightness, bar), 70 * share)).Every(2, 1.8f).Fade(0.4f, 1.2f));

        Color(MirrorBall, b, 0.5f, Ink.Ice);
        Color(MirrorBall, b + 0.5f, 7.5f, Ink.DeepBlue).Fade(24);
        Dim(MirrorBall, b, 8, Fx.Lit(100)).Fade(4, 16);

        FrontOnStage(b, 4);
        Color(FrontWash, b, 4, Ink.Warm);
        Dim(FrontWash, b, 4, Fx.Lit(60)).Fade(0, 12);

        Color(PenlightRipple, b, 8, Ink.Blue);
        Fading(b, 8, 4, (bar, bars, share) => Dim(PenlightRipple, bar, bars, Fx.Lit(80 * share)).Every(8, 7.2f).Fade(2.4f, 4).Across(1));
    }
}

/// <summary>Lags worked out the way the old shared phase spread a wave over a group.</summary>
public static class Spread
{
    /// <summary>The fixtures each sequence track drives, by track id, filled in as the show adds its tracks.</summary>
    public static readonly Dictionary<int, int> FixtureCounts = new Dictionary<int, int>();

    /// <summary>
    /// Lags the note so its hits travel along the fixtures, the last order position
    /// <paramref name="intervals"/> repeats behind the first, which is how many waves are
    /// under way along the group at once. The rhythm is already going when the note starts,
    /// so every fixture is on it from the first beat. Set order, symmetry and groups first.
    /// </summary>
    public static AlpsNote Across(this AlpsNote note, float intervals)
    {
        Enters(note, intervals);
        return note.Repeats ? note.Running() : note;
    }

    /// <summary>
    /// Lags the note as <see cref="Across"/> does, with its waves entering from the first
    /// order position: each later one shows what was before until its first hit comes.
    /// </summary>
    public static AlpsNote Enters(this AlpsNote note, float intervals)
    {
        var fixtures = FixtureCounts.TryGetValue(note.track, out var count) ? count : 1;
        var positions = AlpsShowLayout.SpreadPositions(note.symmetric, fixtures, Mathf.Max(1, note.fixtureGroupSize));
        note.lag = (note.Repeats ? note.repeat : note.length) * intervals / positions;
        return note;
    }
}
