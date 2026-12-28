using UnityEngine.Playables;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// The mixer of an <see cref="AlpsShowTrack"/>, which hands every frame the Timeline
    /// evaluates to <see cref="AlpsPreviewDriver"/>: it retains the director's preview when the
    /// graph starts, releases it when the playable goes, and evaluates the show at
    /// <see cref="SequenceSeconds"/> once per frame.
    /// </summary>
    public class AlpsShowMixer : PlayableBehaviour
    {
        /// <summary>The director playing the graph, which resolves the targets. Null outside one.</summary>
        public PlayableDirector director;

        /// <summary>The track this mixer belongs to.</summary>
        public AlpsShowTrack track;

        private bool _retained;

        /// <summary>
        /// Seconds into the sequence at the director's time, or null without a director or a
        /// show clip. Negative before the clip starts.
        /// </summary>
        public double? SequenceSeconds
        {
            get
            {
                var clip = track != null ? track.ShowClip : null;
                if (director == null || clip == null)
                {
                    return null;
                }

                return AlpsShowTrack.SequenceSeconds(director, clip);
            }
        }

        public override void OnGraphStart(Playable playable)
        {
            if (!_retained && director != null)
            {
                AlpsPreviewDriver.Retain(director);
                _retained = true;
            }
        }

        public override void OnPlayableDestroy(Playable playable)
        {
            if (_retained)
            {
                AlpsPreviewDriver.Release(director);
                _retained = false;
            }
        }

        public override void ProcessFrame(Playable playable, FrameData info, object playerData)
        {
            var seconds = SequenceSeconds;
            if (director == null || seconds == null)
            {
                return;
            }

            if (!_retained)
            {
                AlpsPreviewDriver.Retain(director);
                _retained = true;
            }

            AlpsPreviewDriver.Evaluate(director, (float)seconds.Value, info.frameId);
        }
    }
}
