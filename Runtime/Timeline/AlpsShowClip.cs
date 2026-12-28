using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// The one data clip of an <see cref="AlpsShowTrack"/>: it holds the whole ALPS timeline of
    /// the show as an <see cref="AlpsSequence"/>, whose time 0 is the clip's start. It neither
    /// blends nor trims, and evaluation happens in the track's mixer, so the clip's playable
    /// carries nothing.
    /// </summary>
    public class AlpsShowClip : PlayableAsset, ITimelineClipAsset
    {
        public AlpsSequence sequence = new AlpsSequence();

        public ClipCaps clipCaps => ClipCaps.None;

        /// <summary>
        /// The length Timeline gives the clip when it is made: to the end of the last note, at
        /// least one bar. The window keeps the clip's duration there afterwards
        /// (<see cref="AlpsShowTrack.FitDuration"/>).
        /// </summary>
        public override double duration => sequence != null ? sequence.DurationSeconds() : base.duration;

        public override Playable CreatePlayable(PlayableGraph graph, GameObject owner)
        {
            return Playable.Create(graph);
        }

        private void OnValidate()
        {
            if (sequence == null)
            {
                sequence = new AlpsSequence();
            }

            // An edit in the inspector or an undo changes what the preview plays.
            AlpsPreviewDriver.MarkDirty();
        }
    }
}
