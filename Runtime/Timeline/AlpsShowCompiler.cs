using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// Flattens the <see cref="AlpsSequence"/> of a director's <see cref="AlpsShowTrack"/> into
    /// an <see cref="AlpsCompiledShow"/>: everything that does not depend on the time, so the
    /// evaluator never has to. That is the groups' copies and their covering by the notes over
    /// them, the lanes, each note's number on its lane, the link to the note before it, the order
    /// positions and mirror flags, the spread steps, the time index in beats and the tempo table.
    ///
    /// It computes in double and writes float, compares beats at 1e-6, and rounds the beats it
    /// derives the way the editor does (<c>AlpsSequenceEditing</c>): to 1e-3 where a cut lands
    /// on beats the user set, to 1e-6 where it works them out, and halves up, so a copy cut
    /// here lies where the window draws it.
    /// </summary>
    public static class AlpsShowCompiler
    {
        /// <summary>
        /// Compiles the show of <paramref name="director"/>'s Timeline: its first
        /// <see cref="AlpsShowTrack"/>, whose clip's start is sequence time 0, with every
        /// sequence track's target resolved through the director. A sequence that is not valid
        /// is compiled from a sanitized copy, and the asset is never changed. Old ALPS Lighting
        /// Tracks play nothing and only bring a warning.
        /// </summary>
        public static AlpsCompiledShow Compile(PlayableDirector director)
        {
            var show = new AlpsCompiledShow();
            var timeline = director != null ? director.playableAsset as TimelineAsset : null;
            if (timeline == null)
            {
                return show;
            }

            var oldTracks = CollectTracks(timeline).Count;
            if (oldTracks > 0)
            {
                show.warnings.Add(oldTracks == 1
                    ? $"Timeline '{timeline.name}' has an ALPS Lighting Track of the old kind. It no longer plays: convert it to an ALPS show."
                    : $"Timeline '{timeline.name}' has {oldTracks} ALPS Lighting Tracks of the old kind. They no longer play: convert them to an ALPS show.");
            }

            var showTracks = AlpsShowTrack.FindAll(timeline);
            var track = showTracks.Count > 0 ? showTracks[0] : null;
            var clip = track != null ? track.ShowClip : null;
            var asset = clip != null ? clip.asset as AlpsShowClip : null;
            if (showTracks.Count > 1)
            {
                show.warnings.Add($"Timeline '{timeline.name}' has {showTracks.Count} ALPS show tracks. Only the first, '{track.name}', plays.");
            }

            if (track != null && track.HasExtraClips)
            {
                show.warnings.Add($"ALPS show track '{track.name}' holds more than one clip. Only the first, at {clip?.start ?? 0.0:0.###} s, plays.");
            }

            if (asset == null || asset.sequence == null || IsMuted(track))
            {
                AlpsPenlight.Compile(show);
                return show;
            }

            show.sequenceStart = clip.start;

            // The window sanitizes what it commits, so the sequence is usually valid already
            // and is compiled as it is, which the compiler only reads. Anything else (an asset
            // from elsewhere, a slider in the middle of a drag) is compiled from a sanitized
            // copy, so the asset is never changed.
            var sequence = asset.sequence;
            if (!sequence.IsSanitized())
            {
                sequence = new AlpsSequence(sequence);
                sequence.Sanitize();
            }

            var fixturesOfTrack = new Dictionary<int, int[]>();
            var indexOf = new Dictionary<AlpsFixture, int>();
            for (var t = 0; t < sequence.tracks.Count; t++)
            {
                var sequenceTrack = sequence.tracks[t];
                var target = sequenceTrack.Resolve(director);
                if (target == null)
                {
                    show.warnings.Add($"Track {t + 1} of the show is not bound to an ALPS Container or a fixture, so it plays nothing.");
                    continue;
                }

                fixturesOfTrack[sequenceTrack.id] = CollectFixtures(show, target, indexOf);
            }

            Build(show, sequence, show.fixtures.Count, fixturesOfTrack);
            AlpsPenlight.Compile(show);
            return show;
        }

        /// <summary>
        /// Compiles <paramref name="sequence"/> as it is, without a director, for
        /// <paramref name="fixtureCount"/> fixtures: each track drives the fixture indices
        /// <paramref name="fixturesOfTrack"/> gives its id, in order, and every fixture when it
        /// is left out. A track it gives none drives nothing. This is what the tests use.
        /// </summary>
        public static AlpsCompiledShow CompileStandalone(AlpsSequence sequence, int fixtureCount, Dictionary<int, int[]> fixturesOfTrack = null)
        {
            var show = new AlpsCompiledShow();
            if (fixturesOfTrack == null)
            {
                fixturesOfTrack = new Dictionary<int, int[]>();
                var all = new int[Mathf.Max(0, fixtureCount)];
                for (var i = 0; i < all.Length; i++)
                {
                    all[i] = i;
                }

                if (sequence != null && sequence.tracks != null)
                {
                    foreach (var track in sequence.tracks)
                    {
                        if (track != null)
                        {
                            fixturesOfTrack[track.id] = all;
                        }
                    }
                }
            }

            Build(show, sequence ?? new AlpsSequence(), Mathf.Max(0, fixtureCount), fixturesOfTrack);
            return show;
        }

        /// <summary>Every old ALPS Lighting Track of a timeline, parents before their override tracks.</summary>
        public static List<AlpsLightingTrack> CollectTracks(TimelineAsset timeline)
        {
            var result = new List<AlpsLightingTrack>();
            if (timeline == null)
            {
                return result;
            }

            foreach (var track in timeline.GetRootTracks())
            {
                CollectTracks(track, result);
            }

            return result;
        }

        private static void CollectTracks(TrackAsset track, List<AlpsLightingTrack> result)
        {
            if (track is AlpsLightingTrack alpsTrack)
            {
                result.Add(alpsTrack);
            }

            foreach (var child in track.GetChildTracks())
            {
                CollectTracks(child, result);
            }
        }

        /// <summary>Whether <paramref name="track"/> or a group above it is muted, so it plays nothing.</summary>
        public static bool IsMuted(TrackAsset track)
        {
            for (var at = track; at != null; at = at.parent as TrackAsset)
            {
                if (at.muted)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The show's index of every fixture <paramref name="target"/> drives, adding the ones
        /// it does not have yet, and the errors and warnings about them.
        /// </summary>
        private static int[] CollectFixtures(AlpsCompiledShow show, AlpsTarget target, Dictionary<AlpsFixture, int> indexOf)
        {
            var indices = new List<int>();
            foreach (var fixture in target.Fixtures())
            {
                if (fixture == null)
                {
                    continue;
                }

                if (!fixture.IsReady)
                {
                    var error = $"Fixture '{fixture.name}' in '{target.name}' has nothing to drive. Assign its target.";
                    if (!show.errors.Contains(error))
                    {
                        show.errors.Add(error);
                    }
                }

                if (!indexOf.TryGetValue(fixture, out var index))
                {
                    // What a fixture warns about does not depend on the track, so it is asked once.
                    var warning = fixture.SetupWarning;
                    if (!string.IsNullOrEmpty(warning) && !show.warnings.Contains(warning))
                    {
                        show.warnings.Add(warning);
                    }

                    index = show.fixtures.Count;
                    show.fixtures.Add(fixture);
                    indexOf.Add(fixture, index);
                }

                indices.Add(index);
            }

            if (indices.Count == 0)
            {
                var warning = $"'{target.name}' has no fixtures.";
                if (!show.warnings.Contains(warning))
                {
                    show.warnings.Add(warning);
                }
            }

            return indices.ToArray();
        }

        // ==================================================================================
        // From the sequence to the arrays
        // ==================================================================================

        /// <summary>A note of the sequence, or a piece of a group's copy of one, in double.</summary>
        private sealed class Source
        {
            public AlpsNote note;
            public int id;
            public int track;
            public int kind;
            public int group;
            public double start;
            public double length;
            public double fadeIn;
            public double fadeOut;
            public double clipIn;
            public double repeat;
            public double hit;
            public double lag;

            /// <summary>The id of the note a copy is of, -1 for the note itself.</summary>
            public int copyOf = -1;

            public static Source Of(AlpsNote note)
            {
                return new Source
                {
                    note = note,
                    id = note.id,
                    track = note.track,
                    kind = (int)note.kind,
                    group = note.group,
                    start = note.start,
                    length = note.length,
                    fadeIn = note.fadeIn,
                    fadeOut = note.fadeOut,
                    clipIn = note.clipIn,
                    repeat = note.repeat,
                    hit = note.hit,
                    lag = note.lag,
                };
            }

            public Source Clone()
            {
                return (Source)MemberwiseClone();
            }
        }

        /// <summary>One note row before it is written.</summary>
        private sealed class Block
        {
            public Source n;
            public int layer;
            public int target;
            public int kind;
            public int effect;
            public double start;
            public double end;
            public bool pat;
            public double R;
            public bool src;
            public double o;
            public int J;
            public double L;
            public double fi;
            public double fo;
            public int seq;
            public int lanePos;
            public int ord;
            public Block prev;
            public int index;
        }

        private static double Mod(double a, double n)
        {
            return ((a % n) + n) % n;
        }

        private static double RoundHalfUp(double x)
        {
            return Math.Floor(x + 0.5);
        }

        private static double Rnd(double x)
        {
            return RoundHalfUp(x * 1000.0) / 1000.0;
        }

        private static double R6(double x)
        {
            return RoundHalfUp(x * 1e6) / 1e6;
        }

        private static int MotionOf(AlpsNote note)
        {
            var effect = note.effect;
            if (effect == null)
            {
                return 0;
            }

            if (note.kind == AlpsEffectKind.Move)
            {
                return (int)effect.moveMotion;
            }

            if (note.kind == AlpsEffectKind.Brightness)
            {
                return (int)effect.brightnessMotion;
            }

            if (note.kind == AlpsEffectKind.Color)
            {
                return (int)effect.colorMotion;
            }

            if (note.kind == AlpsEffectKind.Cone)
            {
                return (int)effect.coneMotion;
            }

            return 0;
        }

        // --- Groups ----------------------------------------------------------------------------
        // A group is the notes that name it and one round of them from its start, span beats
        // long; length is how far the rounds go, the last one maybe cut short. The group reaches
        // over its notes wherever they are moved. A round's copy of a note is the note moved by
        // whole rounds and cut at the group's end, and a note of the lane lying over a copy
        // covers it, cut the way a split cuts a note. Only the sequence's own notes cover copies.

        private sealed class GroupSpan
        {
            public List<Source> ms;
            public double start;
            public double span;
            public double len;
        }

        private static GroupSpan GroupOf(List<Source> notes, AlpsNoteGroup g)
        {
            var ms = new List<Source>();
            foreach (var c in notes)
            {
                if (c.group == g.id)
                {
                    ms.Add(c);
                }
            }

            if (ms.Count == 0)
            {
                return null;
            }

            var lo = double.PositiveInfinity;
            var hi = double.NegativeInfinity;
            foreach (var c in ms)
            {
                lo = Math.Min(lo, c.start);
                hi = Math.Max(hi, c.start + c.length);
            }

            var start = Math.Min(g.start, lo);
            var span = Math.Max((double)g.start + g.span, hi) - start;
            var n = Math.Max(1.0, g.length / Math.Max((double)g.span, 1e-6));
            return new GroupSpan { ms = ms, start = start, span = span, len = Math.Max(span, n * span) };
        }

        private static List<Source> GroupRounds(GroupSpan group)
        {
            var output = new List<Source>();
            var end = group.start + group.len;
            for (var i = 1; group.start + i * group.span < end - 1e-6 && i < 4096; i++)
            {
                foreach (var m in group.ms)
                {
                    var s = m.start + i * group.span;
                    if (s >= end - 1e-6)
                    {
                        continue;
                    }

                    var copy = m.Clone();
                    copy.start = R6(s);
                    copy.length = R6(Math.Min(m.length, end - s));
                    copy.copyOf = m.id;
                    output.Add(copy);
                }
            }

            return output;
        }

        private static List<double[]> Pieces(double os, double oe, double ms, double me)
        {
            var output = new List<double[]>();
            if (os < ms - 1e-6)
            {
                output.Add(new[] { os, Math.Min(oe, ms) });
            }

            if (oe > me + 1e-6)
            {
                output.Add(new[] { Math.Max(os, me), oe });
            }

            return output;
        }

        /// <summary>
        /// A piece cut from a repeating note goes on with its rhythm: its hits stay where they
        /// were, and it has no first hit of its own, so a cut on a hit's start keeps the whole
        /// interval (clip in = repeat) rather than 0, which would make that hit the note's first
        /// and bring it in anew.
        /// </summary>
        private static void KeepRhythm(Source p, double start0, double cin0)
        {
            if (!(p.repeat > 0))
            {
                return;
            }

            var v = Mod(p.start - (start0 - cin0), p.repeat);
            if (v < 1e-6 || p.repeat - v < 1e-6)
            {
                v = p.repeat;
            }

            p.clipIn = R6(v);
        }

        private static List<Source> CoverCopy(Source v, double ms, double me)
        {
            var os = v.start;
            var oe = v.start + v.length;
            if (oe <= ms + 1e-6 || os >= me - 1e-6)
            {
                return new List<Source> { v };
            }

            var ps = Pieces(os, oe, ms, me);
            var output = new List<Source>();
            for (var i = 0; i < ps.Count; i++)
            {
                var x = v.Clone();
                x.start = Rnd(ps[i][0]);
                x.length = Rnd(ps[i][1] - ps[i][0]);
                if (x.start > os + 1e-6)
                {
                    KeepRhythm(x, os, v.clipIn);
                }

                if (ps.Count == 2 && !(v.repeat > 0))
                {
                    if (i == 0)
                    {
                        x.fadeOut = 0;
                    }
                    else
                    {
                        x.fadeIn = 0;
                    }
                }

                output.Add(x);
            }

            return output;
        }

        /// <summary>The copies a sequence's groups play, round by round, with the notes over them cutting them.</summary>
        private static List<Source> GroupCopies(List<Source> notes, List<AlpsNoteGroup> groups)
        {
            var output = new List<Source>();
            if (groups.Count == 0)
            {
                return output;
            }

            var lanes = new Dictionary<(int, int), List<Source>>();
            foreach (var c in notes)
            {
                var key = (c.track, c.kind);
                if (!lanes.TryGetValue(key, out var lane))
                {
                    lane = new List<Source>();
                    lanes.Add(key, lane);
                }

                lane.Add(c);
            }

            foreach (var g in groups)
            {
                if (g == null)
                {
                    continue;
                }

                var group = GroupOf(notes, g);
                if (group == null)
                {
                    continue;
                }

                foreach (var v in GroupRounds(group))
                {
                    var ps = new List<Source> { v };
                    if (lanes.TryGetValue((v.track, v.kind), out var lane))
                    {
                        foreach (var m in lane)
                        {
                            if (m.group == g.id)
                            {
                                continue;
                            }

                            var cut = new List<Source>();
                            foreach (var p in ps)
                            {
                                cut.AddRange(CoverCopy(p, m.start, m.start + m.length));
                            }

                            ps = cut;
                        }
                    }

                    foreach (var p in ps)
                    {
                        if (p.length > 1e-6)
                        {
                            output.Add(p);
                        }
                    }
                }
            }

            return output;
        }

        // --- The compiler ----------------------------------------------------------------------

        private static void Build(AlpsCompiledShow show, AlpsSequence seq, int fixtureCount, Dictionary<int, int[]> fixturesOfTrack)
        {
            show.fixtureCount = fixtureCount;
            var tracks = seq.tracks ?? new List<AlpsSequenceTrack>();
            var sequenceNotes = new List<AlpsNote>();
            if (seq.notes != null)
            {
                foreach (var note in seq.notes)
                {
                    if (note != null)
                    {
                        // The sequence is only read: a note without an effect plays a copy of it
                        // with the default one.
                        sequenceNotes.Add(note.effect != null ? note : new AlpsNote(note) { effect = AlpsNoteEffect.Create(note.kind) });
                    }
                }
            }

            // Tracks with a target, the target of each and the priority, which is the list order.
            var targets = new List<int[]>();
            var targetByKey = new Dictionary<string, int>();
            var trackLayer = new Dictionary<int, int>();
            var trackTarget = new Dictionary<int, int>();
            for (var layer = 0; layer < tracks.Count; layer++)
            {
                var t = tracks[layer];
                if (t == null || !fixturesOfTrack.TryGetValue(t.id, out var given) || given == null)
                {
                    continue;
                }

                var fixtures = given.Where(f => f >= 0 && f < fixtureCount).ToArray();
                if (fixtures.Length == 0 || trackLayer.ContainsKey(t.id))
                {
                    continue;
                }

                var key = string.Join(",", fixtures);
                if (!targetByKey.TryGetValue(key, out var target))
                {
                    target = targets.Count;
                    targets.Add(fixtures);
                    targetByKey.Add(key, target);
                }

                trackLayer.Add(t.id, layer);
                trackTarget.Add(t.id, target);
            }

            // Positions: one run per target, group size, order and symmetric switch.
            var positions = new List<int>();
            var positionStart = new Dictionary<(int, int, int, bool), int>();
            int PositionsOf(int target, int groupSize, int order, bool symmetric)
            {
                var key = (target, groupSize, order, symmetric);
                if (positionStart.TryGetValue(key, out var at))
                {
                    return at;
                }

                at = positions.Count;
                var n = targets[target].Length;
                for (var i = 0; i < n; i++)
                {
                    positions.Add(AlpsShowLayout.OrderPosition(order, symmetric, 0, i, n, groupSize));
                    positions.Add(AlpsShowLayout.IsMirrored(symmetric, i, n, groupSize) ? 1 : 0);
                }

                positionStart.Add(key, at);
                return at;
            }

            int GroupSizeOf(AlpsNote n)
            {
                return Math.Max(1, (int)RoundHalfUp(n.fixtureGroupSize > 0 ? n.fixtureGroupSize : 1));
            }

            int NpOf(AlpsNote n)
            {
                return AlpsShowLayout.SpreadPositions(n.symmetric, targets[trackTarget[n.track]].Length, GroupSizeOf(n));
            }

            // Effect rows, one per note of a track with a target; copies share them.
            var effects = new List<float>();
            var colors = new List<float>();
            var gobos = new List<float>();
            var userNames = new List<string>();
            var effectOf = new Dictionary<int, int>();
            foreach (var n in sequenceNotes)
            {
                if (!trackTarget.ContainsKey(n.track))
                {
                    continue;
                }

                var e = n.effect;
                var np = NpOf(n);
                var row = new float[AlpsShowLayout.EffectStride];
                row[AlpsShowLayout.EffectKind] = (int)n.kind;
                row[AlpsShowLayout.EffectMotion] = MotionOf(n);
                row[AlpsShowLayout.EffectSeed] = e.seed;
                switch (n.kind)
                {
                    case AlpsEffectKind.Move:
                        row[AlpsShowLayout.MoveTrackSpeed] = e.trackSpeed;
                        var user = -1;
                        if (e.moveMotion == AlpsMoveMotion.Track && !string.IsNullOrEmpty(e.trackUserName))
                        {
                            user = userNames.IndexOf(e.trackUserName);
                            if (user < 0)
                            {
                                user = userNames.Count;
                                userNames.Add(e.trackUserName);
                            }
                        }

                        row[AlpsShowLayout.MoveTrackUser] = user;
                        row[AlpsShowLayout.MoveBlackout] = e.blackoutOnReturn ? 1f : 0f;
                        row[AlpsShowLayout.MoveBlackoutFadeIn] = e.blackoutFadeIn;
                        row[AlpsShowLayout.MoveBlackoutFadeOut] = e.blackoutFadeOut;
                        row[AlpsShowLayout.MoveCircleRadius] = e.circleRadius;
                        row[AlpsShowLayout.MoveCircleAspect] = e.circleAspect;
                        row[AlpsShowLayout.MoveCircleDirection] = e.circleDirection;
                        row[AlpsShowLayout.MoveRandomPan] = e.randomPan;
                        row[AlpsShowLayout.MoveRandomTilt] = e.randomTilt;
                        WriteSpread(row, AlpsShowLayout.MovePan, e.pan, np);
                        WriteSpread(row, AlpsShowLayout.MoveTilt, e.tilt, np);
                        WriteSpread(row, AlpsShowLayout.MoveSwingPan, e.panSwing, np);
                        WriteSpread(row, AlpsShowLayout.MoveSwingTilt, e.tiltSwing, np);
                        break;
                    case AlpsEffectKind.Brightness:
                        row[AlpsShowLayout.BrightnessChaseCount] = Math.Max(1, e.chaseCount);
                        row[AlpsShowLayout.BrightnessChaseEvery] = Math.Max(1, e.chaseEvery > 0 ? e.chaseEvery : 1);
                        row[AlpsShowLayout.BrightnessChaseBounce] = e.chaseBounce ? 1f : 0f;
                        row[AlpsShowLayout.BrightnessRandomCount] = e.randomCount;
                        WriteSpread(row, AlpsShowLayout.BrightnessLevel, e.level, np);
                        WriteSpread(row, AlpsShowLayout.BrightnessReturnLevel, e.returnLevel, np);
                        break;
                    case AlpsEffectKind.Color:
                        var stops = e.colors ?? new List<AlpsColorStop>();
                        row[AlpsShowLayout.EffectPaletteStart] = colors.Count / AlpsShowLayout.ColorStride;
                        row[AlpsShowLayout.EffectPaletteCount] = stops.Count;
                        row[AlpsShowLayout.ColorOffset] = e.colorOffset;
                        foreach (var stop in stops)
                        {
                            AddColor(colors, stop ?? new AlpsColorStop());
                        }

                        break;
                    case AlpsEffectKind.Cone:
                        row[AlpsShowLayout.ConeRandomMin] = e.randomMin;
                        row[AlpsShowLayout.ConeRandomMax] = e.randomMax;
                        WriteSpread(row, AlpsShowLayout.ConeWidth, e.width, np);
                        WriteSpread(row, AlpsShowLayout.ConeReturnWidth, e.returnWidth, np);
                        break;
                    case AlpsEffectKind.Flicker:
                        row[AlpsShowLayout.FlickerSpeed] = e.flickerSpeed;
                        row[AlpsShowLayout.FlickerStrength] = e.flickerStrength;
                        row[AlpsShowLayout.FlickerStagger] = e.flickerFixtureStagger;
                        break;
                    case AlpsEffectKind.Gobo:
                        var entries = e.gobos ?? new List<AlpsGoboStop>();
                        row[AlpsShowLayout.EffectPaletteStart] = gobos.Count;
                        row[AlpsShowLayout.EffectPaletteCount] = entries.Count;
                        foreach (var g in entries)
                        {
                            gobos.Add(Math.Min(AlpsGoboStop.MaxIndex, Math.Max(AlpsGoboStop.OffIndex, g != null ? g.goboIndex : AlpsGoboStop.OffIndex)));
                        }

                        row[AlpsShowLayout.GoboRotationBeats] = e.goboRotationBeats;
                        row[AlpsShowLayout.GoboStagger] = e.goboFixtureStaggerDegrees;
                        row[AlpsShowLayout.GoboProjectionOff] = e.goboProjectionOff ? 1f : 0f;
                        break;
                    case AlpsEffectKind.Laser:
                        row[AlpsShowLayout.LaserSpinBeats] = e.laserSpinBeats;
                        WriteSpread(row, AlpsShowLayout.LaserFlatness, e.laserFlatness, np);
                        WriteSpread(row, AlpsShowLayout.LaserBeams, e.laserBeams, np);
                        WriteSpread(row, AlpsShowLayout.LaserThickness, e.laserThickness, np);
                        break;
                }

                if (!effectOf.ContainsKey(n.id))
                {
                    effectOf.Add(n.id, effects.Count / AlpsShowLayout.EffectStride);
                }

                effects.AddRange(row);
            }

            // Blocks: the sequence's notes, then the groups' copies. Lanes sort by start with
            // ties in this order, so a note keeps its place before the copies that start with it.
            var sources = sequenceNotes.Select(Source.Of).ToList();
            var all = new List<Source>(sources);
            all.AddRange(GroupCopies(sources, seq.groups ?? new List<AlpsNoteGroup>()));
            var blocks = new List<Block>();
            foreach (var n in all)
            {
                if (!trackLayer.TryGetValue(n.track, out var layer))
                {
                    continue;
                }

                var start = n.start;
                var end = n.start + n.length;
                if (end - start < 1e-6 || !effectOf.TryGetValue(n.copyOf >= 0 ? n.copyOf : n.id, out var effect))
                {
                    continue;
                }

                var b = new Block { n = n, layer = layer, target = trackTarget[n.track], kind = n.kind, start = start, end = end, effect = effect };
                if (n.repeat > 0)
                {
                    var r = n.repeat;
                    var ci = Mod(n.clipIn, r);
                    b.pat = true;
                    b.R = r;
                    b.src = !(n.clipIn > 1e-9);
                    b.o = start + (ci > 1e-9 && r - ci > 1e-9 ? r - ci : 0);
                    // The hits that start before the note's end, the first j with o + j r >= end - 1e-6,
                    // worked out at once and then settled on the comparison itself.
                    var j = (long)Math.Max(0, Math.Ceiling((end - 1e-6 - b.o) / r));
                    while (j > 0 && !(b.o + (j - 1) * r < end - 1e-6))
                    {
                        j--;
                    }

                    while (b.o + j * r < end - 1e-6)
                    {
                        j++;
                    }

                    b.J = (int)Math.Min(j, int.MaxValue / 2);
                    b.L = n.hit > 0 ? Math.Min(n.hit, r * AlpsShowLayout.HitMax) : r;
                    b.fi = Math.Min(n.fadeIn, b.L);
                    b.fo = Math.Min(n.fadeOut, b.L);
                }
                else
                {
                    b.pat = false;
                    b.R = 0;
                    b.src = true;
                    b.o = start;
                    b.J = 1;
                    b.L = end - start;
                    b.fi = Math.Min(n.fadeIn, end - start);
                    b.fo = Math.Min(n.fadeOut, end - start);
                }

                // A gobo switches; it has no fades.
                if (n.kind == AlpsShowLayout.KindGobo)
                {
                    b.fi = 0;
                    b.fo = 0;
                }

                blocks.Add(b);
            }

            // Lanes: a track's notes of one kind, sorted by start (stable), each counting the
            // notes and hits before it and linked to the note before it.
            var lanes = new Dictionary<(int, int), List<Block>>();
            var laneOrder = new List<List<Block>>();
            foreach (var b in blocks)
            {
                var key = (b.layer, b.kind);
                if (!lanes.TryGetValue(key, out var lane))
                {
                    lane = new List<Block>();
                    lanes.Add(key, lane);
                    laneOrder.Add(lane);
                }

                lane.Add(b);
            }

            foreach (var unsorted in laneOrder)
            {
                for (var i = 0; i < unsorted.Count; i++)
                {
                    unsorted[i].seq = i;
                }

                var lane = unsorted.OrderBy(b => b.start).ThenBy(b => b.seq).ToList();
                long ord = 0;
                for (var i = 0; i < lane.Count; i++)
                {
                    var b = lane[i];
                    b.lanePos = i;
                    b.ord = (int)Math.Min(ord, int.MaxValue);
                    ord += b.pat ? b.J : 1;
                    b.prev = i > 0 ? lane[i - 1] : null;
                }

                // The GPU counts a lane's notes and hits in floats, which hold whole numbers
                // exactly up to 2^24.
                if (ord > AlpsShowLayout.MaxExactCount && lane.Count > 0)
                {
                    show.warnings.Add($"Track {lane[0].layer + 1} of the show plays {ord} notes and hits of one kind, more than the {AlpsShowLayout.MaxExactCount} the GPU counts exactly, so its colours, gobos, chases and random picks repeat early after that. Repeat its notes less often or split the show.");
                }
            }

            // Rows sorted by kind, track and lane position: the evaluator's order and its tie break.
            blocks = blocks.OrderBy(b => b.kind).ThenBy(b => b.layer).ThenBy(b => b.lanePos).ToList();
            for (var i = 0; i < blocks.Count; i++)
            {
                blocks[i].index = i;
            }

            var stride = AlpsShowLayout.NoteStride;
            var notes = new float[blocks.Count * stride];
            foreach (var b in blocks)
            {
                var at = b.index * stride;
                var n = b.n;
                var note = n.note;
                notes[at + AlpsShowLayout.NoteStart] = (float)b.start;
                notes[at + AlpsShowLayout.NoteEnd] = (float)b.end;
                notes[at + AlpsShowLayout.NoteKind] = b.kind;
                notes[at + AlpsShowLayout.NoteTrack] = b.layer;
                notes[at + AlpsShowLayout.NoteEffect] = b.effect;
                notes[at + AlpsShowLayout.NoteTarget] = b.target;
                notes[at + AlpsShowLayout.NotePositions] = PositionsOf(b.target, GroupSizeOf(note),
                    note.order == AlpsOrderMode.Reverse ? AlpsShowLayout.OrderReverse : AlpsShowLayout.OrderNormal, note.symmetric);
                notes[at + AlpsShowLayout.NotePositionCount] = NpOf(note);
                notes[at + AlpsShowLayout.NoteFadeIn] = (float)b.fi;
                notes[at + AlpsShowLayout.NoteFadeOut] = (float)b.fo;
                notes[at + AlpsShowLayout.NoteShape] = (int)note.shape;
                notes[at + AlpsShowLayout.NoteLag] = (float)n.lag;
                notes[at + AlpsShowLayout.NoteRepeat] = (float)b.R;
                notes[at + AlpsShowLayout.NoteHit] = (float)b.L;
                notes[at + AlpsShowLayout.NoteFirstHit] = (float)b.o;
                notes[at + AlpsShowLayout.NoteSource] = b.src ? 1f : 0f;
                notes[at + AlpsShowLayout.NoteOrd] = b.ord;
                notes[at + AlpsShowLayout.NotePrev] = b.prev != null ? b.prev.index : -1;
                notes[at + AlpsShowLayout.NotePrevAbuts] = b.prev != null && Math.Abs(b.prev.end - b.start) < 1e-6 ? 1f : 0f;
                notes[at + AlpsShowLayout.NoteHasReturn] = b.kind == AlpsShowLayout.KindBrightness
                    && note.effect.brightnessMotion == AlpsBrightnessMotion.On && (n.fadeIn > 0 || n.fadeOut > 0) ? 1f : 0f;
                notes[at + AlpsShowLayout.NoteOrigin] = (float)(b.start - (b.pat ? n.clipIn : 0));
                notes[at + AlpsShowLayout.NotePose] = b.kind == AlpsShowLayout.KindMove && note.effect.moveMotion != AlpsMoveMotion.Track ? 1f : 0f;
            }

            // The group index: each fixture's position in each target, -1 where it is not a member.
            var groupCount = targets.Select(t => t.Length).ToArray();
            var groupIndex = new int[targets.Count * fixtureCount];
            for (var i = 0; i < groupIndex.Length; i++)
            {
                groupIndex[i] = -1;
            }

            for (var ti = 0; ti < targets.Count; ti++)
            {
                for (var i = 0; i < targets[ti].Length; i++)
                {
                    groupIndex[ti * fixtureCount + targets[ti][i]] = i;
                }
            }

            show.notes = notes;
            show.effects = effects.ToArray();
            show.colors = colors.ToArray();
            show.gobos = gobos.ToArray();
            show.userNames = userNames.ToArray();
            show.positions = positions.ToArray();
            show.groupCount = groupCount;
            show.groupIndex = groupIndex;
            BuildTimeIndex(show, targets);
            show.tempo = BuildTempo(seq);

            // The GPU works in float beats, whose step past MaxExactBeat is more than 1/128 of a
            // beat, which a fade, a lag or a short hit would be rounded to.
            var farthest = 0.0;
            foreach (var b in blocks)
            {
                farthest = Math.Max(farthest, Math.Max(Math.Abs(b.start), Math.Abs(b.end)));
            }

            if (farthest > AlpsShowLayout.MaxExactBeat)
            {
                show.warnings.Add($"The show reaches beat {farthest:0}. The GPU counts beats as floats, which past beat {AlpsShowLayout.MaxExactBeat:0} step by more than 1/128 of a beat, so short fades, lags and hits lose their precision there. Split it into shows of fewer beats.");
            }

            if (userNames.Count > AlpsShowPlayer.GpuMaxTrackedUsers)
            {
                show.errors.Add($"A show tracks {AlpsShowPlayer.GpuMaxTrackedUsers} users at most, this one tracks {userNames.Count}.");
            }
        }

        private static void WriteSpread(float[] row, int at, AlpsSpreadValue v, int np)
        {
            if (v == null)
            {
                v = new AlpsSpreadValue();
            }

            row[at + AlpsShowLayout.ValueMode] = (int)v.mode;
            if (v.mode == AlpsSpreadMode.Spread)
            {
                row[at + AlpsShowLayout.ValueA] = v.first;
                row[at + AlpsShowLayout.ValueB] = np > 1 ? (float)(((double)v.second - v.first) / (np - 1)) : 0f;
            }
            else if (v.mode == AlpsSpreadMode.OddEven)
            {
                row[at + AlpsShowLayout.ValueA] = v.first;
                row[at + AlpsShowLayout.ValueB] = v.second;
            }
            else
            {
                row[at + AlpsShowLayout.ValueA] = v.value;
                row[at + AlpsShowLayout.ValueB] = 0f;
            }
        }

        private static void AddColor(List<float> colors, AlpsColorStop stop)
        {
            var row = new float[AlpsShowLayout.ColorStride];
            row[AlpsShowLayout.ColorIsGradient] = stop.isGradient ? 1f : 0f;
            row[AlpsShowLayout.ColorSolid] = stop.color.r;
            row[AlpsShowLayout.ColorSolid + 1] = stop.color.g;
            row[AlpsShowLayout.ColorSolid + 2] = stop.color.b;
            for (var i = 0; i < AlpsShowLayout.CurveSamples; i++)
            {
                var color = stop.Evaluate(i / (float)(AlpsShowLayout.CurveSamples - 1));
                var offset = AlpsShowLayout.ColorGradient + i * 3;
                row[offset] = color.r;
                row[offset + 1] = color.g;
                row[offset + 2] = color.b;
            }

            colors.AddRange(row);
        }

        /// <summary>
        /// The time index, in beats. Every note is listed in the buckets it overlaps, a margin
        /// past its ends. A bucket also lists, for every fixture, the move that left the head
        /// where it is when the bucket starts (the held pose), found with the evaluator's own
        /// conditions on the stored values. A bucket's list is in note order, so it falls into
        /// ranges per kind.
        /// </summary>
        private static void BuildTimeIndex(AlpsCompiledShow show, List<int[]> targets)
        {
            var notes = show.notes;
            var stride = AlpsShowLayout.NoteStride;
            var count = notes.Length / stride;
            double origin = 0;
            double maxEnd = 0;
            if (count > 0)
            {
                var minStart = double.PositiveInfinity;
                maxEnd = double.NegativeInfinity;
                for (var i = 0; i < count; i++)
                {
                    minStart = Math.Min(minStart, notes[i * stride + AlpsShowLayout.NoteStart]);
                    maxEnd = Math.Max(maxEnd, notes[i * stride + AlpsShowLayout.NoteEnd]);
                }

                origin = Math.Floor(minStart);
            }

            var span = Math.Max(0, maxEnd - origin);
            var bucketBeats = (float)Math.Max(AlpsShowLayout.MinBucketBeats, Math.Max(span / AlpsShowLayout.MaxBuckets, 1e-3));
            var bucketCount = (int)Math.Min(AlpsShowLayout.MaxBuckets, Math.Max(1, Math.Ceiling(span / bucketBeats)));

            int BucketOf(double beat)
            {
                var b = Math.Floor((beat - origin) / bucketBeats);
                return (int)Math.Min(bucketCount - 1, Math.Max(0, b));
            }

            // The notes are added in index order, so each bucket's list is sorted as it is.
            var lists = new List<int>[bucketCount];
            for (var b = 0; b < bucketCount; b++)
            {
                lists[b] = new List<int>();
            }

            double margin = AlpsShowLayout.BucketMargin;
            for (var i = 0; i < count; i++)
            {
                var at = i * stride;
                var b0 = BucketOf(notes[at + AlpsShowLayout.NoteStart] - margin);
                var b1 = BucketOf(notes[at + AlpsShowLayout.NoteEnd] + margin);
                for (var b = b0; b <= b1; b++)
                {
                    lists[b].Add(i);
                }
            }

            var poseNotes = new List<int>();
            for (var i = 0; i < count; i++)
            {
                if (notes[i * stride + AlpsShowLayout.NotePose] > 0.5f)
                {
                    poseNotes.Add(i);
                }
            }

            poseNotes = poseNotes.OrderBy(i => notes[i * stride + AlpsShowLayout.NoteEnd]).ThenBy(i => i).ToList();
            var best = new int[show.fixtureCount];
            for (var f = 0; f < best.Length; f++)
            {
                best[f] = -1;
            }

            double eps = AlpsShowLayout.Eps;
            var p = 0;

            // The held moves of all fixtures, each once and sorted, worked out again only when
            // a move ended since the bucket before.
            var held = new List<int>();
            var heldStamp = new int[count];
            var stamp = 0;
            var heldChanged = false;
            var kinds = AlpsShowLayout.KindCount;
            var bucketStarts = new int[bucketCount * kinds + 1];
            var bucketNotes = new List<int>();
            var merged = new List<int>();
            for (var b = 0; b < bucketCount; b++)
            {
                var bucketStart = origin + b * (double)bucketBeats;
                while (p < poseNotes.Count && notes[poseNotes[p] * stride + AlpsShowLayout.NoteEnd] < bucketStart - margin)
                {
                    var i = poseNotes[p++];
                    var at = i * stride;
                    var members = targets[(int)notes[at + AlpsShowLayout.NoteTarget]];
                    double end = notes[at + AlpsShowLayout.NoteEnd];
                    double start = notes[at + AlpsShowLayout.NoteStart];
                    double lag = notes[at + AlpsShowLayout.NoteLag];
                    for (var m = 0; m < members.Length; m++)
                    {
                        var k = show.positions[(int)notes[at + AlpsShowLayout.NotePositions] + m * 2];
                        if (notes[at + AlpsShowLayout.NoteRepeat] > 0)
                        {
                            if (notes[at + AlpsShowLayout.NoteSource] > 0.5f && notes[at + AlpsShowLayout.NoteFirstHit] + lag * k > end - eps)
                            {
                                continue;
                            }
                        }
                        else if (end - lag * k <= start + eps)
                        {
                            continue;
                        }

                        best[members[m]] = i;
                        heldChanged = true;
                    }
                }

                if (heldChanged)
                {
                    heldChanged = false;
                    stamp++;
                    held.Clear();
                    for (var f = 0; f < best.Length; f++)
                    {
                        if (best[f] >= 0 && heldStamp[best[f]] != stamp)
                        {
                            heldStamp[best[f]] = stamp;
                            held.Add(best[f]);
                        }
                    }

                    held.Sort();
                }

                // The bucket's notes and the held moves, in note order, each once.
                var own = lists[b];
                merged.Clear();
                var x = 0;
                var y = 0;
                while (x < own.Count || y < held.Count)
                {
                    if (y >= held.Count || (x < own.Count && own[x] < held[y]))
                    {
                        merged.Add(own[x++]);
                    }
                    else if (x >= own.Count || held[y] < own[x])
                    {
                        merged.Add(held[y++]);
                    }
                    else
                    {
                        merged.Add(own[x++]);
                        y++;
                    }
                }

                var next = 0;
                for (var kind = 0; kind < kinds; kind++)
                {
                    bucketStarts[b * kinds + kind] = bucketNotes.Count;
                    while (next < merged.Count && (int)notes[merged[next] * stride + AlpsShowLayout.NoteKind] == kind)
                    {
                        bucketNotes.Add(merged[next++]);
                    }
                }
            }

            bucketStarts[bucketCount * kinds] = bucketNotes.Count;
            show.bucketStart = bucketStarts;
            show.bucketNotes = bucketNotes.ToArray();
            show.bucketBeats = bucketBeats;
            show.bucketOrigin = (float)origin;
        }

        /// <summary>
        /// The tempo table: beat 0 at the first beat with the sequence's tempo, then a row per
        /// tempo change after beat 0, in order, each starting where the one before reaches its beat.
        /// </summary>
        private static float[] BuildTempo(AlpsSequence seq)
        {
            var stride = AlpsShowLayout.TempoStride;
            var tempo = new List<double> { 0, seq.firstBeatSeconds, Math.Max(1e-3, seq.bpm) / 60.0 };
            var changes = new List<(double beat, double bpm, int i)>();
            if (seq.tempoChanges != null)
            {
                for (var i = 0; i < seq.tempoChanges.Count; i++)
                {
                    var c = seq.tempoChanges[i];
                    if (c != null && c.beat > 0)
                    {
                        changes.Add((c.beat, c.bpm, i));
                    }
                }
            }

            foreach (var c in changes.OrderBy(c => c.beat).ThenBy(c => c.i))
            {
                var r = tempo.Count - stride;
                tempo.Add(c.beat);
                tempo.Add(tempo[r + AlpsShowLayout.TempoSeconds] + (c.beat - tempo[r + AlpsShowLayout.TempoBeat]) / tempo[r + AlpsShowLayout.TempoBeatsPerSecond]);
                tempo.Add(Math.Max(1e-3, c.bpm) / 60.0);
            }

            return tempo.Select(v => (float)v).ToArray();
        }
    }
}
