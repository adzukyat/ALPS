using System;
using System.Collections.Generic;
using System.ComponentModel;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// The track of an ALPS show on a Timeline: one per show, holding the one
    /// <see cref="AlpsShowClip"/> whose <see cref="AlpsSequence"/> is the whole ALPS timeline. It
    /// binds nothing itself; each track of the sequence names its own target, which the director
    /// resolves. The director stays the clock, and the Timeline preview drives the lights and puts
    /// the fixtures back afterwards, which is why the track registers every fixture of every target
    /// (<see cref="GatherProperties"/>).
    ///
    /// A track is meant to hold exactly one clip. Should it hold more, the one that starts first
    /// counts (the earlier in the track's list on a tie) and the others play nothing
    /// (<see cref="ShowClip"/>, <see cref="HasExtraClips"/>). The first show track of a Timeline,
    /// group tracks walked depth first, is the show (<see cref="Find(TimelineAsset)"/>).
    /// </summary>
    [DisplayName("ALPS/Show Track")]
    [TrackColor(0.98f, 0.58f, 0.24f)]
    [TrackClipType(typeof(AlpsShowClip))]
    public class AlpsShowTrack : TrackAsset
    {
        public const string DefaultName = "ALPS Show";

        /// <summary>The clip that counts: the show clip that starts first, or null.</summary>
        public TimelineClip ShowClip
        {
            get
            {
                TimelineClip first = null;
                foreach (var clip in GetClips())
                {
                    if (clip.asset is AlpsShowClip && (first == null || clip.start < first.start))
                    {
                        first = clip;
                    }
                }

                return first;
            }
        }

        /// <summary>The asset of <see cref="ShowClip"/>, or null.</summary>
        public AlpsShowClip ShowClipAsset
        {
            get
            {
                var clip = ShowClip;
                return clip != null ? clip.asset as AlpsShowClip : null;
            }
        }

        /// <summary>The sequence of <see cref="ShowClip"/>, or null.</summary>
        public AlpsSequence Sequence
        {
            get
            {
                var asset = ShowClipAsset;
                return asset != null ? asset.sequence : null;
            }
        }

        /// <summary>Whether the track holds clips besides <see cref="ShowClip"/>, which play nothing.</summary>
        public bool HasExtraClips
        {
            get
            {
                var count = 0;
                foreach (var clip in GetClips())
                {
                    count++;
                }

                return count > 1;
            }
        }

        public override Playable CreateTrackMixer(PlayableGraph graph, GameObject go, int inputCount)
        {
            var director = go != null ? go.GetComponent<PlayableDirector>() : null;

            // A rebuilt graph means the clip or the sequence may have changed, so the compiled
            // show is rebuilt too.
            AlpsPreviewDriver.Invalidate(director);

            var playable = ScriptPlayable<AlpsShowMixer>.Create(graph, inputCount);
            var mixer = playable.GetBehaviour();
            mixer.director = director;
            mixer.track = this;
            return playable;
        }

        /// <summary>
        /// Registers what the preview writes on every fixture of every target the sequence's
        /// tracks resolve to, each fixture once, so Timeline puts them back when the preview ends.
        /// </summary>
        public override void GatherProperties(PlayableDirector director, IPropertyCollector driver)
        {
            var sequence = Sequence;
            if (director == null || sequence == null || sequence.tracks == null)
            {
                return;
            }

            var gathered = new HashSet<AlpsFixture>();
            foreach (var track in sequence.tracks)
            {
                var target = ResolveTarget(director, track);
                if (target == null)
                {
                    continue;
                }

                foreach (var fixture in target.Fixtures())
                {
                    if (fixture != null && gathered.Add(fixture))
                    {
                        fixture.GatherPreviewProperties(driver);
                    }
                }
            }
        }

        // --- Lookups ---

        /// <summary>The show track of <paramref name="timeline"/>: its first, group tracks walked depth first. Null without one.</summary>
        public static AlpsShowTrack Find(TimelineAsset timeline)
        {
            var all = FindAll(timeline);
            return all.Count > 0 ? all[0] : null;
        }

        /// <summary>The show track of the Timeline <paramref name="director"/> plays, or null.</summary>
        public static AlpsShowTrack Find(PlayableDirector director)
        {
            return director != null ? Find(director.playableAsset as TimelineAsset) : null;
        }

        /// <summary>Every show track of <paramref name="timeline"/>, in the order <see cref="Find(TimelineAsset)"/> walks them.</summary>
        public static List<AlpsShowTrack> FindAll(TimelineAsset timeline)
        {
            var result = new List<AlpsShowTrack>();
            if (timeline == null)
            {
                return result;
            }

            foreach (var track in timeline.GetRootTracks())
            {
                Collect(track, result);
            }

            return result;
        }

        /// <summary>The Timeline clip that holds the show of <paramref name="director"/>'s Timeline, or null.</summary>
        public static TimelineClip FindClip(PlayableDirector director)
        {
            var track = Find(director);
            return track != null ? track.ShowClip : null;
        }

        /// <summary>The clip asset that holds the show of <paramref name="director"/>'s Timeline, or null.</summary>
        public static AlpsShowClip FindClipAsset(PlayableDirector director)
        {
            var track = Find(director);
            return track != null ? track.ShowClipAsset : null;
        }

        /// <summary>The sequence of <paramref name="director"/>'s Timeline, or null.</summary>
        public static AlpsSequence FindSequence(PlayableDirector director)
        {
            var track = Find(director);
            return track != null ? track.Sequence : null;
        }

        /// <summary>
        /// Seconds into the sequence at the director's time: sequence time 0 is the clip's start,
        /// so this is negative before it.
        /// </summary>
        public static double SequenceSeconds(PlayableDirector director, TimelineClip clip)
        {
            return director.time - clip.start;
        }

        // --- Targets ---

        /// <summary>The target <paramref name="track"/> drives, as <paramref name="director"/> resolves it, or null.</summary>
        public static AlpsTarget ResolveTarget(PlayableDirector director, AlpsSequenceTrack track)
        {
            return director != null && track != null ? track.Resolve(director) : null;
        }

        /// <summary>
        /// Points <paramref name="track"/> at <paramref name="target"/> on <paramref name="director"/>,
        /// or clears it for null. A track without a name of its own (none yet, or one another track
        /// of <paramref name="sequence"/> shares, as a copied track does) gets a new unique one first,
        /// so the clip asset changes too. Runtime code cannot record undo: an editor records the
        /// director and the clip asset holding the sequence (<see cref="ShowClipAsset"/>) with
        /// <c>Undo.RecordObject</c> before it calls this, and both are then dirty.
        /// </summary>
        public static void SetTarget(PlayableDirector director, AlpsSequence sequence, AlpsSequenceTrack track, AlpsTarget target)
        {
            if (director == null || track == null)
            {
                return;
            }

            if (NeedsOwnName(sequence, track))
            {
                track.target.exposedName = new PropertyName(NewTargetName());
            }

            track.target.defaultValue = null;
            if (target != null)
            {
                director.SetReferenceValue(track.target.exposedName, target);
            }
            else
            {
                director.ClearReferenceValue(track.target.exposedName);
            }
        }

        /// <summary>A name for an exposed reference that no other has.</summary>
        public static string NewTargetName()
        {
            return Guid.NewGuid().ToString("N");
        }

        // --- Making and fitting ---

        /// <summary>
        /// Adds a show track named <paramref name="name"/> with its one clip, at time 0 and as
        /// long as an empty sequence, to <paramref name="timeline"/>. An editor records the
        /// Timeline with undo first, the way it adds any track.
        /// </summary>
        public static AlpsShowTrack CreateIn(TimelineAsset timeline, string name = DefaultName)
        {
            var track = timeline.CreateTrack<AlpsShowTrack>(null, name);
            var clip = track.CreateClip<AlpsShowClip>();
            clip.displayName = name;
            clip.start = 0.0;
            FitDuration(clip);
            return track;
        }

        /// <summary>
        /// Sets the duration of the Timeline clip holding a sequence to the sequence's
        /// (<see cref="AlpsSequence.DurationSeconds"/>) and says whether it changed. An editor
        /// records the clip's track with undo first.
        /// </summary>
        public static bool FitDuration(TimelineClip clip)
        {
            var asset = clip != null ? clip.asset as AlpsShowClip : null;
            if (asset == null || asset.sequence == null)
            {
                return false;
            }

            var duration = asset.sequence.DurationSeconds();
            if (Math.Abs(clip.duration - duration) <= 1e-9)
            {
                return false;
            }

            clip.duration = duration;
            return true;
        }

        private static void Collect(TrackAsset track, List<AlpsShowTrack> result)
        {
            if (track is AlpsShowTrack showTrack)
            {
                result.Add(showTrack);
            }

            foreach (var child in track.GetChildTracks())
            {
                Collect(child, result);
            }
        }

        private static bool NeedsOwnName(AlpsSequence sequence, AlpsSequenceTrack track)
        {
            if (PropertyName.IsNullOrEmpty(track.target.exposedName))
            {
                return true;
            }

            if (sequence == null || sequence.tracks == null)
            {
                return false;
            }

            foreach (var other in sequence.tracks)
            {
                if (other != null && other != track && other.target.exposedName == track.target.exposedName)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
