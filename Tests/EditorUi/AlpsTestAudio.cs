using UnityEngine;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>Audio clips made in code for the tests and the captures, so nothing depends on an asset.</summary>
    public static class AlpsTestAudio
    {
        public const int Rate = 44100;

        /// <summary>
        /// A click on every beat at <paramref name="bpm"/> from <paramref name="firstBeat"/> seconds
        /// on, louder on every fourth, over a faint hum, <paramref name="seconds"/> long, in
        /// <paramref name="channels"/> channels (the second a little quieter).
        /// </summary>
        public static AudioClip Clicks(float bpm, float firstBeat, float seconds, int channels = 1)
        {
            var frames = Mathf.RoundToInt(seconds * Rate);
            var data = new float[frames * channels];
            var beat = 60f / bpm;
            for (var f = 0; f < frames; f++)
            {
                var t = f / (float)Rate;
                var value = 0.04f * Mathf.Sin(2f * Mathf.PI * 110f * t);
                if (t >= firstBeat)
                {
                    var since = (t - firstBeat) % beat;
                    var index = Mathf.FloorToInt((t - firstBeat) / beat);
                    var loud = index % 4 == 0 ? 0.9f : 0.5f;
                    value += loud * Mathf.Exp(-since * 40f) * Mathf.Sin(2f * Mathf.PI * 880f * since);
                }

                for (var c = 0; c < channels; c++)
                {
                    data[f * channels + c] = c == 0 ? value : value * 0.6f;
                }
            }

            var clip = AudioClip.Create("ALPS Test Clicks", frames, channels, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>A clip silent but for one sample of <paramref name="value"/> at <paramref name="at"/> seconds.</summary>
        public static AudioClip Spike(float seconds, float at, float value)
        {
            var frames = Mathf.RoundToInt(seconds * Rate);
            var data = new float[frames];
            data[Mathf.Clamp(Mathf.RoundToInt(at * Rate), 0, frames - 1)] = value;
            var clip = AudioClip.Create("ALPS Test Spike", frames, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
