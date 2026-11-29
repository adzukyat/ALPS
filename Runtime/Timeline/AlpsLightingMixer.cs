using UnityEngine.Playables;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// The mixer of an old <see cref="AlpsLightingTrack"/>. Old tracks no longer play: their
    /// clips are data the converter reads into an ALPS show, so this does nothing, and the
    /// compiler warns that the Timeline still holds them.
    /// </summary>
    public class AlpsLightingMixer : PlayableBehaviour
    {
        public PlayableDirector director;
    }
}
