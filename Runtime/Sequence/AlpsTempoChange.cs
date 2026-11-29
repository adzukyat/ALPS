using System;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// A step change of tempo: from <see cref="beat"/> on, the music runs at <see cref="bpm"/>.
    /// A sequence keeps its changes sorted, each after beat 0 and after the one before
    /// (<see cref="AlpsTempoMap.Normalize"/>).
    /// </summary>
    [Serializable]
    public class AlpsTempoChange
    {
        public float beat;
        public float bpm = AlpsSequence.DefaultBpm;

        public AlpsTempoChange() { }

        public AlpsTempoChange(float beat, float bpm)
        {
            this.beat = beat;
            this.bpm = bpm;
        }

        public AlpsTempoChange(AlpsTempoChange other)
        {
            beat = other.beat;
            bpm = other.bpm;
        }
    }
}
