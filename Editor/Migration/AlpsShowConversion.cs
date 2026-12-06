using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>How much of what an old clip did a converted show still does.</summary>
    public enum AlpsConversionSeverity
    {
        /// <summary>The show does something close to it, not the same.</summary>
        Approximated,
        /// <summary>The show does not do it at all any more.</summary>
        Dropped,
    }

    /// <summary>
    /// One line of a conversion's report: what of an old track or clip the converted show does
    /// differently, in words a lighting designer reads. The text is resolved when it is shown,
    /// so it follows the language the editor is in.
    /// </summary>
    public sealed class AlpsConversionEntry
    {
        public string TrackName;
        /// <summary>The clip's name, null for a line about the whole track.</summary>
        public string ClipName;
        /// <summary>The beat the clip starts on in the new show.</summary>
        public float ClipBeat;
        public bool HasKind;
        public AlpsEffectKind Kind;
        public AlpsConversionSeverity Severity;
        /// <summary>The <see cref="AlpsStrings"/> key of the message.</summary>
        public string Key;
        public object[] Args = new object[0];

        public bool IsAboutClip => ClipName != null;

        public string Message => AlpsStrings.Tr(Key, Args);

        /// <summary>The effect's name in the active language, or null for a line about the clip or track.</summary>
        public string KindName => HasKind ? AlpsEffectCatalog.GetName(Kind) : null;

        /// <summary>Where the clip starts, as bar and beat counted from 1 the way a DAW counts them.</summary>
        public string Where => AlpsShowConversion.BarAndBeat(ClipBeat);

        /// <summary>The message with the effect's name in front, the way the window and the copied report show it.</summary>
        public string Line => HasKind ? KindName + ": " + Message : Message;
    }

    /// <summary>
    /// What <see cref="AlpsShowConversion.Convert"/> makes of an old show: the sequence, the
    /// target each of its tracks should drive and the report.
    /// </summary>
    public sealed class AlpsShowConversionResult
    {
        public AlpsSequence Sequence = new AlpsSequence();

        /// <summary>The target of each track of <see cref="Sequence"/>, by index, as the director resolved it, or null.</summary>
        public readonly List<AlpsTarget> Targets = new List<AlpsTarget>();

        /// <summary>
        /// The old top level track whose binding each track of <see cref="Sequence"/> takes its
        /// target from, by index, so another director playing the same Timeline can resolve its own.
        /// </summary>
        public readonly List<AlpsLightingTrack> Sources = new List<AlpsLightingTrack>();

        public readonly List<AlpsConversionEntry> Entries = new List<AlpsConversionEntry>();

        /// <summary>Lighting tracks found in the Timeline, converted or not.</summary>
        public int LightingTrackCount;

        /// <summary>Lighting clips found in the Timeline, converted or not.</summary>
        public int ClipCount;

        /// <summary>Tracks merged into another track sharing the same target without overlapping in time.</summary>
        public int MergedTrackCount;

        /// <summary>Old fixtures upgraded alongside the show.</summary>
        public int UpgradedFixtureCount;

        /// <summary>Old fixtures found alongside the show that could not be upgraded automatically.</summary>
        public readonly List<AlpsVrslMigrationItem> BlockedFixtures = new List<AlpsVrslMigrationItem>();

        public int CountOf(AlpsConversionSeverity severity)
        {
            var count = 0;
            foreach (var entry in Entries)
            {
                if (entry.Severity == severity)
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>The report as plain text, a line per entry under a line per track and clip.</summary>
        public string ReportText()
        {
            var text = new System.Text.StringBuilder();
            string heading = null;
            foreach (var entry in Entries)
            {
                var own = entry.IsAboutClip
                    ? AlpsStrings.Tr("convert.report.clip", entry.TrackName, entry.ClipName, entry.Where)
                    : AlpsStrings.Tr("convert.report.track", entry.TrackName);
                if (own != heading)
                {
                    heading = own;
                    text.AppendLine(heading);
                }

                var severity = AlpsStrings.Tr(entry.Severity == AlpsConversionSeverity.Dropped ? "convert.severity.dropped" : "convert.severity.approximated");
                text.Append("  - [").Append(severity).Append("] ").AppendLine(entry.Line);
            }

            return text.ToString();
        }
    }

    /// <summary>
    /// Turns a show authored as ALPS Lighting Tracks of <see cref="AlpsLightingClip"/>s into one
    /// <see cref="AlpsSequence"/>, as closely as the simpler note model allows, and says clip by
    /// clip what it could only approximate or had to leave out.
    ///
    /// Every lighting track that plays becomes a sequence track in the same order, since a later
    /// layer covered the ones before it just as a later track does now, driving the target the
    /// director binds the old top level track to. Every clip becomes a note per effect, on the
    /// lane of the effect's kind, at the same seconds through the show's tempo. What the old
    /// shared phase did to a value becomes the note's timing: a wave's cycle the repeat interval,
    /// its rise, high hold and fall the hit's fade in, length and fade out, the delay along the
    /// fixtures the lag. Only values that moved with the phase depend on it, so an effect whose
    /// values were all plain plays once over its clip.
    ///
    /// This is a pure function of the Timeline and the director's bindings: it changes neither.
    /// <see cref="AlpsShowConverter"/> puts the result into the Timeline with undo.
    /// </summary>
    public static partial class AlpsShowConversion
    {
        /// <summary>
        /// The shortest fade a note gets where a level it rests on between hits must count, since
        /// a note keeps its return level only while it has a fade. Short enough not to be seen.
        /// </summary>
        public const float HairFade = 0.001f;

        private const float Eps = 1e-4f;

        public static AlpsShowConversionResult Convert(TimelineAsset timeline, PlayableDirector director)
        {
            var result = new AlpsShowConversionResult();
            if (timeline == null)
            {
                return result;
            }

            var walk = new Walk
            {
                Result = result,
                Director = director,
                ShowBpm = AlpsLightingTrack.ShowBpm(timeline),
            };
            result.Sequence.bpm = AlpsTempoMap.Tempo(walk.ShowBpm);

            foreach (var track in timeline.GetRootTracks())
            {
                walk.Visit(track, false);
            }

            foreach (var lane in walk.Lanes.Values)
            {
                MeetNeighbours(result.Sequence, lane);
            }

            MergeTracks(result, walk.Lanes);

            foreach (var lane in walk.Lanes.Values)
            {
                MeetNeighbours(result.Sequence, lane);
                RotateFlows(lane);
            }

            result.Sequence.Sanitize();
            return result;
        }

        /// <summary>
        /// Fits a conversion into the show clip a Timeline has already, for converting again.
        /// The clip stays where it is and the show keeps its reference audio and volume, its
        /// first beat, its tempo and tempo changes, and the grid and zoom of the window; only the
        /// tracks and notes are replaced. <see cref="Convert"/> places notes for a clip at time 0
        /// with beat 0 there at the lighting tracks' tempo, so each note is moved to the beat of
        /// the kept tempo map at the same Timeline seconds, and where the kept tempo differs the
        /// beats inside it (fades, lag, repeat and hit, turns) are scaled by the tempo where it
        /// starts, so it still plays in the seconds the old clip did.
        /// </summary>
        public static void KeepShow(AlpsShowConversionResult conversion, AlpsSequence kept, double clipStart, string showName)
        {
            var sequence = conversion.Sequence;
            if (kept == null)
            {
                return;
            }

            var showBpm = sequence.bpm;
            sequence.bpm = kept.bpm;
            sequence.firstBeatSeconds = kept.firstBeatSeconds;
            sequence.tempoChanges = new List<AlpsTempoChange>();
            foreach (var change in kept.tempoChanges ?? new List<AlpsTempoChange>())
            {
                if (change != null)
                {
                    sequence.tempoChanges.Add(new AlpsTempoChange(change));
                }
            }

            sequence.referenceAudio = kept.referenceAudio;
            sequence.referenceVolume = kept.referenceVolume;
            sequence.gridBeats = kept.gridBeats;
            sequence.pixelsPerBeat = kept.pixelsPerBeat;

            double BeatOf(double showBeat)
            {
                return AlpsTempoMap.BeatAt(sequence, showBeat * 60.0 / showBpm - clipStart);
            }

            var retimed = false;
            var beforeClip = 0;
            foreach (var note in sequence.notes)
            {
                var start = BeatOf(note.start);
                var end = BeatOf((double)note.start + note.length);
                if (note.start * 60.0 / showBpm < clipStart - 1e-6)
                {
                    beforeClip++;
                }

                var scale = AlpsTempoMap.TempoAt(sequence, start) / showBpm;
                note.start = (float)start;
                note.length = (float)(end - start);
                if (Mathf.Abs(scale - 1f) > 1e-6f)
                {
                    retimed = true;
                    note.fadeIn *= scale;
                    note.fadeOut *= scale;
                    note.lag *= scale;
                    note.repeat *= scale;
                    note.hit *= scale;
                    note.clipIn *= scale;
                    var effect = note.effect;
                    if (effect != null)
                    {
                        effect.blackoutFadeIn *= scale;
                        effect.blackoutFadeOut *= scale;
                        effect.goboRotationBeats *= scale;
                        effect.laserSpinBeats *= scale;
                    }
                }
            }

            foreach (var entry in conversion.Entries)
            {
                entry.ClipBeat = (float)BeatOf(entry.ClipBeat);
            }

            if (retimed || sequence.tempoChanges.Count > 0)
            {
                conversion.Entries.Add(new AlpsConversionEntry
                {
                    TrackName = showName,
                    Severity = AlpsConversionSeverity.Approximated,
                    Key = "convert.again.tempo",
                    Args = new object[] { Number(showBpm) },
                });
            }

            if (beforeClip > 0)
            {
                conversion.Entries.Add(new AlpsConversionEntry
                {
                    TrackName = showName,
                    Severity = AlpsConversionSeverity.Dropped,
                    Key = "convert.again.beforeClip",
                    Args = new object[] { beforeClip },
                });
            }

            sequence.Sanitize();
        }

        /// <summary>Whether <paramref name="timeline"/> holds any ALPS Lighting Track, played or not.</summary>
        public static bool HasLightingTracks(TimelineAsset timeline)
        {
            return AlpsShowCompiler.CollectTracks(timeline).Count > 0;
        }

        /// <summary>Bar and beat of <paramref name="beat"/>, both counted from 1.</summary>
        public static string BarAndBeat(float beat)
        {
            var bar = AlpsTempoMap.BarOf(beat);
            var inBar = (float)AlpsTempoMap.BeatInBar(beat);
            return (bar + 1).ToString(CultureInfo.InvariantCulture) + "." + Number(inBar + 1f);
        }

        /// <summary>A number the way the report shows one: at most two decimals, a point whatever the language.</summary>
        internal static string Number(float value)
        {
            return Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);
        }

        internal static string Percent(float share)
        {
            return Number(share * 100f);
        }

        /// <summary>A report argument that is itself a string of the tables, resolved when the message is shown.</summary>
        internal sealed class Text
        {
            private readonly string _key;

            public Text(string key)
            {
                _key = key;
            }

            public override string ToString()
            {
                return AlpsStrings.Tr(_key);
            }
        }

        /// <summary>A note being made, before it joins the sequence.</summary>
        private sealed class Draft
        {
            public AlpsEffectKind Kind;
            /// <summary>Beats of the sequence, the start counted from beat 0.</summary>
            public float Start;
            public float Length;
            public float FadeIn;
            public float FadeOut;
            public float Lag;
            public float Repeat;
            public float Hit;
            public float ClipIn;
            public AlpsFadeShape Shape;
            /// <summary>The order runs the other way round from the old clip's.</summary>
            public bool Reverse;
            public AlpsNoteEffect Effect;

            /// <summary>
            /// The old clip faded its own value in from dark, which a brightness note only does
            /// where it does not meet the note before it: a note that meets it fades in from it.
            /// </summary>
            public bool FromDark;

            /// <summary>Which clip of its track the note comes from, counted over the walk.</summary>
            public int Clip;

            /// <summary>
            /// The entries a flowing palette walks, one per hit, before <see cref="RotateFlows"/>
            /// turns them so the first hit plays the one the old clip played there. Null for a
            /// note whose entries need no turning.
            /// </summary>
            public List<AlpsColorStop> ColorCycle;
            public List<AlpsGoboStop> GoboCycle;
            /// <summary>The entry of the cycle at the start of the hit grid, the start less the clip in.</summary>
            public int Slot0;

            public bool Repeats => Repeat > 0f;

            public Draft Copy()
            {
                var copy = (Draft)MemberwiseClone();
                copy.Effect = new AlpsNoteEffect(Effect);
                copy.ColorCycle = ColorCycle != null ? new List<AlpsColorStop>(ColorCycle) : null;
                copy.GoboCycle = GoboCycle != null ? new List<AlpsGoboStop>(GoboCycle) : null;
                return copy;
            }
        }

        /// <summary>A note that joined the sequence with the palette it still has to turn.</summary>
        private sealed class Placed
        {
            public AlpsNote Note;
            public Draft Draft;
        }

        /// <summary>What every effect of one clip shares.</summary>
        private sealed class ClipContext
        {
            public AlpsShowConversionResult Result;
            public string TrackName;
            public string ClipName;
            public AlpsClipEffectSet Set;
            /// <summary>Sequence beats.</summary>
            public float Start;
            public float Length;
            /// <summary>Sequence beats per beat of the clip's own tempo.</summary>
            public float Tempo;
            /// <summary>The seconds Clip In skips, in sequence beats.</summary>
            public float ClipIn;
            /// <summary>Timeline's mix in, a blend or an ease, in sequence beats.</summary>
            public float MixIn;
            /// <summary>The mix in is a blend with the clip before it, which overlaps this one.</summary>
            public bool BlendIn;
            /// <summary>Timeline's ease out alone, in sequence beats. A blend out is the next clip's mix in.</summary>
            public float EaseOut;
            /// <summary>Order positions the fixtures fold into, as the old compiler counted them.</summary>
            public int Positions;
            public int Seed;

            public AlpsPhaseSettings Phase => Set.phase;

            private readonly HashSet<string> _said = new HashSet<string>();

            public void Report(AlpsEffectKind kind, AlpsConversionSeverity severity, string key, params object[] args)
            {
                Add(true, kind, severity, key, args);
            }

            public void ReportClip(AlpsConversionSeverity severity, string key, params object[] args)
            {
                Add(false, default(AlpsEffectKind), severity, key, args);
            }

            private void Add(bool hasKind, AlpsEffectKind kind, AlpsConversionSeverity severity, string key, object[] args)
            {
                var entry = new AlpsConversionEntry
                {
                    TrackName = TrackName,
                    ClipName = ClipName,
                    ClipBeat = Start,
                    HasKind = hasKind,
                    Kind = kind,
                    Severity = severity,
                    Key = key,
                    Args = args ?? new object[0],
                };

                // The same thing said twice about one clip, by both halves of an even and odd
                // pair or by two values, is said once.
                var said = (hasKind ? kind.ToString() : "-") + "|" + key + "|" + string.Join("|", Array.ConvertAll(entry.Args, a => a != null ? a.ToString() : ""));
                if (_said.Add(said))
                {
                    Result.Entries.Add(entry);
                }
            }
        }

        /// <summary>The walk over the Timeline's tracks in the order the old compiler laid them as layers.</summary>
        private sealed class Walk
        {
            public AlpsShowConversionResult Result;
            public PlayableDirector Director;
            public float ShowBpm;
            public int Layer;

            /// <summary>The notes of each lane, in the order they were added, for <see cref="RotateFlows"/>.</summary>
            public readonly Dictionary<string, List<Placed>> Lanes = new Dictionary<string, List<Placed>>();

            public void Visit(TrackAsset track, bool parentMuted)
            {
                var muted = parentMuted || track.muted;
                if (track is AlpsLightingTrack lighting)
                {
                    Result.LightingTrackCount++;
                    if (muted)
                    {
                        foreach (var _ in lighting.GetAlpsClips())
                        {
                            Result.ClipCount++;
                        }

                        TrackEntry(lighting, AlpsConversionSeverity.Dropped, "convert.track.muted");
                    }
                    else
                    {
                        AddTrack(lighting);
                    }
                }

                foreach (var child in track.GetChildTracks())
                {
                    Visit(child, muted);
                }
            }

            private void TrackEntry(AlpsLightingTrack track, AlpsConversionSeverity severity, string key)
            {
                Result.Entries.Add(new AlpsConversionEntry
                {
                    TrackName = track.name,
                    Severity = severity,
                    Key = key,
                });
            }

            private void AddTrack(AlpsLightingTrack lighting)
            {
                var root = lighting.RootTrack;
                var target = Director != null ? Director.GetGenericBinding(root) as AlpsTarget : null;
                if (target == null)
                {
                    TrackEntry(lighting, AlpsConversionSeverity.Approximated, "convert.track.unbound");
                }

                var fixtureCount = target != null ? target.Fixtures().Count : 0;
                var track = Result.Sequence.AddTrack();
                Result.Targets.Add(target);
                Result.Sources.Add(root);

                // The old compiler gave a layer only to a track that plays, and seeds count it.
                var layer = target != null ? Layer++ : Layer;

                var clips = new List<TimelineClip>(lighting.GetAlpsClips());
                clips.Sort((a, b) => a.start.CompareTo(b.start));
                foreach (var clip in clips)
                {
                    Result.ClipCount++;
                    AddClip(lighting, track, clip, fixtureCount, layer);
                }
            }

            private void AddClip(AlpsLightingTrack lighting, AlpsSequenceTrack track, TimelineClip clip, int fixtureCount, int layer)
            {
                var asset = clip.asset as AlpsLightingClip;
                var set = asset != null ? asset.EffectiveData : null;
                if (set == null || set.phase == null || set.effects == null)
                {
                    return;
                }

                var clipBpm = set.bpm > 0f ? set.bpm : ShowBpm;
                var secondsToBeats = Result.Sequence.bpm / 60f;
                var context = new ClipContext
                {
                    Result = Result,
                    TrackName = lighting.name,
                    ClipName = clip.displayName,
                    Set = set,
                    Start = (float)clip.start * secondsToBeats,
                    Length = (float)clip.duration * secondsToBeats,
                    Tempo = Result.Sequence.bpm / clipBpm,
                    ClipIn = Mathf.Max(0f, (float)clip.clipIn) * secondsToBeats,
                    MixIn = (float)clip.mixInDuration * secondsToBeats,
                    BlendIn = clip.hasBlendIn,
                    EaseOut = clip.hasBlendOut ? 0f : (float)clip.easeOutDuration * secondsToBeats,
                    Positions = AlpsShowLayout.SpreadPositions(set.symmetric, fixtureCount, Mathf.Max(1, set.phase.fixtureGroupSize)),
                    // The seed the old compiler gave a clip, so both halves of a split clip share it.
                    Seed = (Mathf.RoundToInt((float)((clip.start - clip.clipIn) * 1000.0)) % 65536) + layer * 7919,
                };

                if (context.Length < AlpsNote.Epsilon)
                {
                    return;
                }

                if (asset.syncProfile && asset.profile != null && asset.profile.data != null)
                {
                    context.ReportClip(AlpsConversionSeverity.Approximated, "convert.clip.profile", asset.profile.name);
                }

                if (set.bpm > 0f && !Mathf.Approximately(set.bpm, ShowBpm))
                {
                    context.ReportClip(AlpsConversionSeverity.Approximated, "convert.clip.bpm", Number(set.bpm), Number(Result.Sequence.bpm));
                }

                if (set.order == AlpsOrderMode.Random)
                {
                    context.ReportClip(AlpsConversionSeverity.Approximated, "convert.clip.randomOrder");
                }

                // A mix of a shape of its own: a note's fade has only its sine or push.
                if (clip.mixInDuration > Eps && clip.blendInCurveMode == TimelineClip.BlendCurveMode.Manual
                    && !IsCurve(clip.mixInCurve, 0f, 1f))
                {
                    context.ReportClip(AlpsConversionSeverity.Approximated, "convert.mix.curveIn");
                }

                if (clip.mixOutDuration > Eps && clip.blendOutCurveMode == TimelineClip.BlendCurveMode.Manual
                    && !IsCurve(clip.mixOutCurve, 1f, 0f))
                {
                    context.ReportClip(AlpsConversionSeverity.Approximated, "convert.mix.curveOut");
                }

                ClipCount++;
                foreach (var draft in ConvertEffects(context))
                {
                    draft.Clip = ClipCount;
                    Place(track, context, draft);
                }
            }

            /// <summary>The clips converted so far, which tells the notes of one clip from those of the next.</summary>
            private int ClipCount;

            private void Place(AlpsSequenceTrack track, ClipContext context, Draft draft)
            {
                if (draft.Length < AlpsNote.Epsilon)
                {
                    return;
                }

                var set = context.Set;
                if (draft.Reverse)
                {
                    ReverseValues(draft.Effect, context.Positions);
                    ReverseOffset(draft, context.Positions);
                }

                var note = Result.Sequence.AddNote(track, draft.Kind, draft.Start, draft.Length, draft.Effect);
                note.fadeIn = Mathf.Max(0f, draft.FadeIn);
                note.fadeOut = Mathf.Max(0f, draft.FadeOut);
                note.shape = draft.Shape;
                note.lag = Mathf.Max(0f, draft.Lag);
                note.repeat = Mathf.Max(0f, draft.Repeat);
                note.hit = draft.Repeats ? Mathf.Max(0f, draft.Hit) : 0f;
                note.clipIn = draft.Repeats ? Mathf.Max(0f, draft.ClipIn) : 0f;
                note.fixtureGroupSize = Mathf.Max(1, set.phase.fixtureGroupSize);
                note.symmetric = set.symmetric;
                var reversed = set.order == AlpsOrderMode.Reverse;
                note.order = reversed != draft.Reverse ? AlpsOrderMode.Reverse : AlpsOrderMode.Normal;
                if (!note.UsesFadeOut)
                {
                    note.fadeOut = 0f;
                }

                if (!note.UsesFadeIn)
                {
                    note.fadeIn = 0f;
                }

                var key = track.id + "|" + (int)draft.Kind;
                if (!Lanes.TryGetValue(key, out var lane))
                {
                    lane = new List<Placed>();
                    Lanes.Add(key, lane);
                }

                lane.Add(new Placed { Note = note, Draft = draft });
            }
        }

        /// <summary>
        /// A spread runs from the first order position to the last, so an order that now runs
        /// the other way takes its two ends the other way too. Odd and even positions trade
        /// places when the positions are an even number.
        /// </summary>
        private static void ReverseValues(AlpsNoteEffect effect, int positions)
        {
            AlpsSpreadValue[] values =
            {
                effect.pan, effect.tilt, effect.panSwing, effect.tiltSwing, effect.level, effect.returnLevel,
                effect.width, effect.returnWidth, effect.laserFlatness, effect.laserBeams, effect.laserThickness,
            };
            foreach (var value in values)
            {
                if (value == null)
                {
                    continue;
                }

                if (value.mode == AlpsSpreadMode.Spread || (value.mode == AlpsSpreadMode.OddEven && positions % 2 == 0))
                {
                    var first = value.first;
                    value.first = value.second;
                    value.second = first;
                    if (value.mode == AlpsSpreadMode.Spread)
                    {
                        value.value = value.first;
                    }
                }
            }
        }

        /// <summary>
        /// A colour offset moves each order position's entry on by the offset times the
        /// position. Old position k is position P - 1 - k of the order that runs the other way, so
        /// the entry ord + k x offset becomes ord + (P - 1) x offset - k x offset: the offset turns
        /// round and the palette is turned by (P - 1) x offset entries, which the even and odd
        /// halves' half a round always comes to a whole number of.
        /// </summary>
        private static void ReverseOffset(Draft draft, int positions)
        {
            var effect = draft.Effect;
            var count = draft.ColorCycle != null ? draft.ColorCycle.Count : effect.colors != null ? effect.colors.Count : 0;
            if (draft.Kind != AlpsEffectKind.Color || count == 0 || Mathf.Abs(effect.colorOffset) < Eps)
            {
                return;
            }

            var turn = (positions - 1) * effect.colorOffset;
            var whole = Mathf.RoundToInt(turn);
            if (Mathf.Abs(turn - whole) > Eps)
            {
                return;
            }

            effect.colorOffset = Mathf.Repeat(-effect.colorOffset, count);
            if (draft.ColorCycle != null)
            {
                draft.Slot0 += whole;
                return;
            }

            var turned = new List<AlpsColorStop>();
            for (var i = 0; i < count; i++)
            {
                turned.Add(effect.colors[Mod(i + whole, count)]);
            }

            effect.colors = turned;
        }

        /// <summary>
        /// A flowing palette takes the next entry on every note or hit of its lane, counted over
        /// the whole lane, so a note's first hit does not play its first entry unless the notes
        /// before it had a whole number of rounds. This turns each note's entries so that the
        /// hit at the start of its grid plays the entry the old clip played there.
        /// </summary>
        private static void RotateFlows(List<Placed> lane)
        {
            // The lane in the order the compiler sorts it: by start, stable.
            var sorted = new List<Placed>(lane);
            var order = new Dictionary<Placed, int>();
            for (var i = 0; i < lane.Count; i++)
            {
                order[lane[i]] = i;
            }

            sorted.Sort((a, b) =>
            {
                var byStart = a.Note.start.CompareTo(b.Note.start);
                return byStart != 0 ? byStart : order[a].CompareTo(order[b]);
            });

            var ord = 0;
            foreach (var placed in sorted)
            {
                var note = placed.Note;
                var draft = placed.Draft;
                var count = draft.ColorCycle != null ? draft.ColorCycle.Count : draft.GoboCycle != null ? draft.GoboCycle.Count : 0;
                if (count > 0)
                {
                    var origin = 0;
                    if (note.Repeats)
                    {
                        // The hit at the start of the grid is this many hits from the note's first own one.
                        var gridOrigin = note.start - note.clipIn;
                        var firstOwn = note.start + note.FirstHit;
                        origin = Mathf.RoundToInt((gridOrigin - firstOwn) / note.repeat);
                    }

                    var turn = draft.Slot0 - ord - origin;
                    if (draft.ColorCycle != null)
                    {
                        note.effect.colors = new List<AlpsColorStop>();
                        for (var i = 0; i < count; i++)
                        {
                            note.effect.colors.Add(new AlpsColorStop(draft.ColorCycle[Mod(i + turn, count)]));
                        }
                    }
                    else
                    {
                        note.effect.gobos = new List<AlpsGoboStop>();
                        for (var i = 0; i < count; i++)
                        {
                            note.effect.gobos.Add(new AlpsGoboStop(draft.GoboCycle[Mod(i + turn, count)]));
                        }
                    }
                }

                ord += HitsOf(note);
            }
        }

        /// <summary>
        /// How many notes or hits a note counts as on its lane, as the compiler counts them: in
        /// double from the note's floats, since float maths puts a hit that lands on the note's
        /// end on either side of it and would turn every later palette of the lane by one.
        /// </summary>
        internal static int HitsOf(AlpsNote note)
        {
            if (!note.Repeats)
            {
                return 1;
            }

            double start = note.start;
            double end = start + note.length;
            double repeat = note.repeat;
            var into = ((note.clipIn % repeat) + repeat) % repeat;
            var first = start + (into > 1e-9 && repeat - into > 1e-9 ? repeat - into : 0.0);
            var hits = 0;
            while (first + hits * repeat < end - 1e-6 && hits < 100000)
            {
                hits++;
            }

            return hits;
        }

        /// <summary>
        /// Combines tracks pointing to the same target when they do not overlap on any effect
        /// lane and merging them does not invert priority with any intervening track sharing a
        /// fixture. Runs after per-track blends are trimmed and before <see cref="RotateFlows"/>
        /// so merged lanes count ordinals together.
        /// </summary>
        private static void MergeTracks(AlpsShowConversionResult result, Dictionary<string, List<Placed>> lanes)
        {
            var tracks = result.Sequence.tracks;
            if (tracks.Count < 2)
            {
                return;
            }

            var fixturesOf = new Dictionary<AlpsTarget, HashSet<AlpsFixture>>();
            foreach (var target in result.Targets)
            {
                if (target == null || fixturesOf.ContainsKey(target))
                {
                    continue;
                }

                var set = new HashSet<AlpsFixture>();
                foreach (var fixture in target.Fixtures())
                {
                    if (fixture != null)
                    {
                        set.Add(fixture);
                    }
                }

                fixturesOf.Add(target, set);
            }

            var notesByTrack = new Dictionary<int, List<AlpsNote>>(tracks.Count);
            foreach (var track in tracks)
            {
                notesByTrack[track.id] = new List<AlpsNote>();
            }

            foreach (var note in result.Sequence.notes)
            {
                if (notesByTrack.TryGetValue(note.track, out var list))
                {
                    list.Add(note);
                }
            }

            for (var b = 1; b < tracks.Count; b++)
            {
                var target = result.Targets[b];
                if (target == null)
                {
                    continue;
                }

                for (var a = 0; a < b; a++)
                {
                    if (result.Targets[a] != target)
                    {
                        continue;
                    }

                    var notesA = notesByTrack[tracks[a].id];
                    var notesB = notesByTrack[tracks[b].id];
                    if (TracksOverlap(notesA, notesB))
                    {
                        continue;
                    }

                    if (CanCrossIntervening(a, b, target, notesB, tracks, result.Targets, notesByTrack, fixturesOf))
                    {
                        AbsorbTrack(result, lanes, notesByTrack, a, b);
                        result.MergedTrackCount++;
                        b--;
                        break;
                    }

                    if (CanCrossIntervening(a, b, target, notesA, tracks, result.Targets, notesByTrack, fixturesOf))
                    {
                        AbsorbTrack(result, lanes, notesByTrack, b, a);
                        result.MergedTrackCount++;
                        b -= 2;
                        break;
                    }
                }
            }
        }

        private static bool CanCrossIntervening(
            int a,
            int b,
            AlpsTarget target,
            List<AlpsNote> movingNotes,
            List<AlpsSequenceTrack> tracks,
            List<AlpsTarget> targets,
            Dictionary<int, List<AlpsNote>> notesByTrack,
            Dictionary<AlpsTarget, HashSet<AlpsFixture>> fixturesOf)
        {
            if (movingNotes.Count == 0)
            {
                return true;
            }

            for (var m = a + 1; m < b; m++)
            {
                var other = targets[m];
                if (!TargetsInteract(target, other, fixturesOf))
                {
                    continue;
                }

                if (TracksOverlap(movingNotes, notesByTrack[tracks[m].id]))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool TargetsInteract(
            AlpsTarget a,
            AlpsTarget b,
            Dictionary<AlpsTarget, HashSet<AlpsFixture>> fixturesOf)
        {
            if (a == null || b == null)
            {
                return false;
            }

            if (a == b)
            {
                return true;
            }

            return fixturesOf.TryGetValue(a, out var setA)
                && fixturesOf.TryGetValue(b, out var setB)
                && setA.Overlaps(setB);
        }

        private static bool TracksOverlap(List<AlpsNote> a, List<AlpsNote> b)
        {
            for (var i = 0; i < a.Count; i++)
            {
                var na = a[i];
                var endA = na.start + na.length;
                for (var j = 0; j < b.Count; j++)
                {
                    var nb = b[j];
                    if (na.kind != nb.kind)
                    {
                        continue;
                    }

                    if (endA > nb.start + Eps && nb.start + nb.length > na.start + Eps)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static void AbsorbTrack(
            AlpsShowConversionResult result,
            Dictionary<string, List<Placed>> lanes,
            Dictionary<int, List<AlpsNote>> notesByTrack,
            int intoIndex,
            int fromIndex)
        {
            var into = result.Sequence.tracks[intoIndex];
            var from = result.Sequence.tracks[fromIndex];

            var fromNotes = notesByTrack[from.id];
            var intoNotes = notesByTrack[into.id];
            foreach (var note in fromNotes)
            {
                note.track = into.id;
                intoNotes.Add(note);
            }

            notesByTrack.Remove(from.id);

            foreach (var kind in AlpsEffectCatalog.Order)
            {
                var fromKey = from.id + "|" + (int)kind;
                if (!lanes.TryGetValue(fromKey, out var fromLane))
                {
                    continue;
                }

                var intoKey = into.id + "|" + (int)kind;
                if (!lanes.TryGetValue(intoKey, out var intoLane))
                {
                    lanes[intoKey] = fromLane;
                }
                else
                {
                    intoLane.AddRange(fromLane);
                }

                lanes.Remove(fromKey);
            }

            result.Sequence.tracks.RemoveAt(fromIndex);
            result.Targets.RemoveAt(fromIndex);
            result.Sources.RemoveAt(fromIndex);
        }

        /// <summary>
        /// Notes of two clips on one lane that overlap were a Timeline blend: the earlier one
        /// ends where the later one starts, so the later one fades in from it as the blend
        /// crossfaded the two. A brightness note whose old clip faded its own value in from dark
        /// and that meets the note before it would fade in from that note instead, so the note
        /// before ends a hair earlier and the later one comes in from dark as it did.
        /// </summary>
        private static void MeetNeighbours(AlpsSequence sequence, List<Placed> lane)
        {
            var sorted = new List<Placed>(lane);
            var order = new Dictionary<Placed, int>();
            for (var i = 0; i < lane.Count; i++)
            {
                order[lane[i]] = i;
            }

            sorted.Sort((a, b) =>
            {
                var byStart = a.Note.start.CompareTo(b.Note.start);
                return byStart != 0 ? byStart : order[a].CompareTo(order[b]);
            });

            for (var i = 0; i + 1 < sorted.Count; i++)
            {
                var before = sorted[i];
                var after = sorted[i + 1];
                if (before.Draft.Clip == after.Draft.Clip)
                {
                    continue;
                }

                var end = before.Note.start + before.Note.length;
                var start = after.Note.start;
                if (end > start + MeetTolerance)
                {
                    before.Note.length = start - before.Note.start;
                }
                else if (after.Draft.FromDark && Mathf.Abs(end - start) <= MeetTolerance)
                {
                    before.Note.length = start - HairGap - before.Note.start;
                }
                else
                {
                    continue;
                }

                if (before.Note.length < AlpsNote.Epsilon)
                {
                    // A clip the next one began over at its own start played nothing of its own.
                    sequence.notes.Remove(before.Note);
                    lane.Remove(before);
                    sorted.RemoveAt(i);
                    i = Mathf.Max(-1, i - 2);
                }
            }
        }

        /// <summary>How far apart a note's end and the next note's start may be and still meet, in beats.</summary>
        private const float MeetTolerance = 1e-3f;

        /// <summary>
        /// The gap left before a brightness note that came in from dark, so it does not fade in
        /// from the note before it. Short enough not to be seen, long enough for the compiler
        /// not to count the two as meeting.
        /// </summary>
        public const float HairGap = 0.001f;

        /// <summary>Whether <paramref name="curve"/> is Timeline's own mix curve from <paramref name="from"/> to <paramref name="to"/>.</summary>
        private static bool IsCurve(AnimationCurve curve, float from, float to)
        {
            if (curve == null)
            {
                return true;
            }

            var standard = AnimationCurve.EaseInOut(0f, from, 1f, to);
            for (var i = 0; i <= 16; i++)
            {
                var t = i / 16f;
                if (Mathf.Abs(curve.Evaluate(t) - standard.Evaluate(t)) > 1e-3f)
                {
                    return false;
                }
            }

            return true;
        }

        private static int Mod(int a, int n)
        {
            return ((a % n) + n) % n;
        }
    }
}
