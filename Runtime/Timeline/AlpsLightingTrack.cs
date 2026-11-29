using System.Collections.Generic;
using System.ComponentModel;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// The old lighting lane bound to an ALPS Container or a single fixture, whose clips held
    /// effects on a shared phase. It no longer plays: shows are notes of an
    /// <see cref="AlpsShowTrack"/> now, and the old tracks and clips stay only as data the
    /// converter reads, with their script GUIDs. The compiler warns about a Timeline that still
    /// holds them, and a build removes them. Timeline no longer offers them in its add menu.
    /// </summary>
    [HideInMenu]
    [DisplayName("ALPS/Lighting Track")]
    [TrackColor(0.82f, 0.92f, 0.33f)]
    [TrackClipType(typeof(AlpsLightingClip))]
    [TrackBindingType(typeof(AlpsTarget))]
    public class AlpsLightingTrack : TrackAsset, ILayerable
    {
        public const float DefaultBpm = 120f;

        /// <summary>
        /// The show's tempo, one value for the whole timeline. Every old track kept a copy so
        /// the value survived deleting any one track. The converter reads it through
        /// <see cref="ShowBpm"/>.
        /// </summary>
        [HideInInspector] [Min(1f)] public float bpm = DefaultBpm;

        /// <summary>The tempo of the whole timeline: the first ALPS track's copy.</summary>
        public static float ShowBpm(TimelineAsset timeline)
        {
            foreach (var track in AlpsShowCompiler.CollectTracks(timeline))
            {
                return track.bpm > 0f ? track.bpm : DefaultBpm;
            }

            return DefaultBpm;
        }

        /// <summary>The top level ALPS track this one belongs to, itself for a top level track.</summary>
        public AlpsLightingTrack RootTrack
        {
            get
            {
                var root = this;
                while (root.parent is AlpsLightingTrack parentTrack)
                {
                    root = parentTrack;
                }

                return root;
            }
        }

        public override Playable CreateTrackMixer(PlayableGraph graph, GameObject go, int inputCount)
        {
            return CreateMixer(graph, go, inputCount);
        }

        public Playable CreateLayerMixer(PlayableGraph graph, GameObject go, int inputCount)
        {
            return CreateMixer(graph, go, inputCount);
        }

        private static Playable CreateMixer(PlayableGraph graph, GameObject go, int inputCount)
        {
            var director = go != null ? go.GetComponent<PlayableDirector>() : null;
            var playable = ScriptPlayable<AlpsLightingMixer>.Create(graph, inputCount);
            playable.GetBehaviour().director = director;
            return playable;
        }

        public IEnumerable<TimelineClip> GetAlpsClips()
        {
            foreach (var clip in GetClips())
            {
                if (clip.asset is AlpsLightingClip)
                {
                    yield return clip;
                }
            }
        }
    }
}
