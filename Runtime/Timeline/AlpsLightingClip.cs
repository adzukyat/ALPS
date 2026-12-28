using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// A clip of an old <see cref="AlpsLightingTrack"/>: the order, shared settings and effect
    /// stack a show was made of before the ALPS Timeline. It no longer plays and nothing edits
    /// it; it stays, with its script GUID, as data the converter reads.
    /// </summary>
    public class AlpsLightingClip : PlayableAsset, ITimelineClipAsset
    {
        public AlpsClipEffectSet data = AlpsClipEffectSet.CreateNew();

        [Tooltip("A saved clip setup this clip can load from, save to, or follow.")]
        public AlpsClipProfile profile;

        [Tooltip("Play the profile's effects instead of the clip's own.")]
        public bool syncProfile;

        // Clip In lets a split clip's second half play on from where the first half stopped.
        public ClipCaps clipCaps => ClipCaps.Blending | ClipCaps.ClipIn;

        /// <summary>The effect set that plays, which is the profile's while synced.</summary>
        public AlpsClipEffectSet EffectiveData => syncProfile && profile != null && profile.data != null ? profile.data : data;

        public override Playable CreatePlayable(PlayableGraph graph, GameObject owner)
        {
            return Playable.Create(graph);
        }

        private void OnValidate()
        {
            if (data == null)
            {
                data = AlpsClipEffectSet.CreateNew();
            }
        }
    }
}
