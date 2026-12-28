using System.Collections;
using System.Linq;
using System.Reflection;
using AdzukiSoft.ALPS.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// The parts of the reference audio and the metronome that are arithmetic: the peaks a
    /// waveform is drawn from, the beats the metronome clicks on, and where on the beat axis the
    /// music's seconds land with a first beat offset and tempo changes.
    /// </summary>
    public class AlpsSequencerAudioTests
    {
        // --- Metronome ---

        [Test]
        public void Metronome_ClicksOnTheBeatCrossedPlayingForward()
        {
            Assert.IsTrue(AlpsMetronome.Crossed(0.9, 1.05, out var beat));
            Assert.AreEqual(1, beat);
            Assert.IsTrue(AlpsMetronome.Crossed(3.99, 4.0, out beat), "Landing on the beat crosses it.");
            Assert.AreEqual(4, beat);
            Assert.IsTrue(AlpsMetronome.Crossed(-1.2, -0.95, out beat), "Beats before the first one click too.");
            Assert.AreEqual(-1, beat);

            Assert.IsFalse(AlpsMetronome.Crossed(1.1, 1.4, out _), "Inside a beat nothing is crossed.");
            Assert.IsFalse(AlpsMetronome.Crossed(double.NaN, 1.0, out _), "Playback just started.");
            Assert.IsFalse(AlpsMetronome.Crossed(2.1, 1.9, out _), "Going back is a seek.");
            Assert.IsFalse(AlpsMetronome.Crossed(1.9, 3.2, out _), "A jump of more than a beat is a seek.");
            Assert.IsFalse(AlpsMetronome.Crossed(2.0, 2.0, out _), "Standing still.");
        }

        [Test]
        public void Metronome_AccentsTheFirstBeatOfABar()
        {
            Assert.IsTrue(AlpsMetronome.IsBar(0));
            Assert.IsTrue(AlpsMetronome.IsBar(8));
            Assert.IsTrue(AlpsMetronome.IsBar(-4));
            Assert.IsFalse(AlpsMetronome.IsBar(1));
            Assert.IsFalse(AlpsMetronome.IsBar(-1));
            Assert.IsFalse(AlpsMetronome.IsBar(6));
        }

        // --- Peaks ---

        [Test]
        public void Peaks_FindTheLoudestSampleAtEveryZoom()
        {
            const int rate = 1000;
            var samples = new float[rate * 10];
            samples[2500] = 0.8f;
            samples[7300] = -0.6f;
            var peaks = AlpsAudioPeaks.FromSamples(samples, 1, rate);

            Assert.AreEqual(rate * 10, peaks.frames);
            Assert.AreEqual(10.0, peaks.Seconds, 1e-9);
            Assert.IsFalse(peaks.coarse);
            Assert.AreEqual(Mathf.CeilToInt(samples.Length / (float)AlpsAudioPeaks.BlockFrames), peaks.Points);

            // A narrow stretch round the spike, and wide ones that take coarser levels.
            foreach (var half in new[] { 0.01, 0.2, 1.0, 4.0 })
            {
                Assert.IsTrue(peaks.Range(2.5 - half, 2.5 + half, out var min, out var max));
                Assert.AreEqual(0.8f, max, 1e-6f, "The spike, " + half + " s either side.");
            }

            Assert.IsTrue(peaks.Range(7.2, 7.4, out var low, out _));
            Assert.AreEqual(-0.6f, low, 1e-6f);
            Assert.IsTrue(peaks.Range(4.0, 6.0, out low, out var high));
            Assert.AreEqual(0f, high, 1e-6f, "Silence between them.");
            Assert.AreEqual(0f, low, 1e-6f);
            Assert.IsTrue(peaks.Range(0.0, 10.0, out low, out high));
            Assert.AreEqual(0.8f, high, 1e-6f);
            Assert.AreEqual(-0.6f, low, 1e-6f);

            Assert.IsFalse(peaks.Range(-2.0, -1.0, out _, out _), "Before the clip starts there is nothing.");
            Assert.IsFalse(peaks.Range(10.5, 11.0, out _, out _), "Nor after it ends.");
        }

        [Test]
        public void Peaks_TakeEveryChannel()
        {
            const int rate = 1000;
            var samples = new float[rate * 2 * 2];
            samples[2 * 500 + 1] = 0.5f;
            samples[2 * 1500] = -0.25f;
            var peaks = AlpsAudioPeaks.FromSamples(samples, 2, rate);
            Assert.AreEqual(rate * 2, peaks.frames);
            Assert.IsTrue(peaks.Range(0.4, 0.6, out _, out var max));
            Assert.AreEqual(0.5f, max, 1e-6f, "The right channel's peak.");
            Assert.IsTrue(peaks.Range(1.4, 1.6, out var min, out _));
            Assert.AreEqual(-0.25f, min, 1e-6f, "The left channel's.");
        }

        [Test]
        public void Peaks_FromTheEditorsPreviewData()
        {
            // Two channels, four points, max then min per channel per point.
            var data = new[]
            {
                0.1f, -0.1f, 0.2f, -0.3f,
                0.9f, -0.2f, 0.1f, -0.1f,
                0.0f, 0.0f, 0.0f, 0.0f,
                0.4f, -0.5f, 0.6f, -0.7f,
            };
            var peaks = AlpsAudioPeaks.FromMinMax(data, 2, 4000, 1000);
            Assert.IsTrue(peaks.coarse);
            Assert.AreEqual(4, peaks.Points);
            Assert.IsTrue(peaks.Range(1.1, 1.9, out var min, out var max));
            Assert.AreEqual(0.9f, max, 1e-6f);
            Assert.AreEqual(-0.2f, min, 1e-6f);
            Assert.IsTrue(peaks.Range(3.0, 4.0, out min, out max));
            Assert.AreEqual(0.6f, max, 1e-6f);
            Assert.AreEqual(-0.7f, min, 1e-6f);
        }

        // --- Lifetime ---

        /// <summary>
        /// A clip read from its file in the background, given up on while it is read (its import
        /// changed, or the cache was cleared), lets go of the read without an error on every
        /// editor update after it.
        /// </summary>
        [UnityTest]
        public IEnumerator Peaks_ADecodeGivenUpOnLetsGoQuietly()
        {
            var paths = new[]
            {
                "Packages/com.vrchat.worlds/Samples/MidiPlaybackExampleScene/AudioMidiAssets/MidiDemoLoop.mp3",
                "Packages/com.acchosen.vr-stage-lighting/Runtime/Prefabs/Media/Lamp_SludgeBath.mp3",
            };
            var clip = paths.Select(AssetDatabase.LoadAssetAtPath<AudioClip>)
                .FirstOrDefault(found => found != null && found.loadType != AudioClipLoadType.DecompressOnLoad);
            if (clip == null)
            {
                Assert.Ignore("The test project has no compressed clip to decode.");
            }

            AlpsAudioPeaks.Clear();
            var first = AlpsAudioPeaks.For(clip);
            Assert.IsTrue(first == null || first.coarse, "The full read goes on in the background.");
            AlpsAudioPeaks.Clear();
            for (var i = 0; i < 30; i++)
            {
                yield return null;
            }

            // Read again after that, the clip still comes to every sample.
            var again = AlpsAudioPeaks.For(clip);
            for (var i = 0; i < 300 && (again == null || again.coarse); i++)
            {
                yield return null;
                again = AlpsAudioPeaks.For(clip);
            }

            Assert.IsNotNull(again);
            Assert.IsFalse(again.coarse);
        }

        /// <summary>
        /// The metronome's clicks are hidden clips no scene holds, which outlive a domain reload;
        /// they go with the hidden player before one, and any a reload left behind are found and
        /// destroyed.
        /// </summary>
        [Test]
        public void Metronome_ClicksLeaveNothingBehind()
        {
            const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            var type = typeof(AlpsReferenceAudio);
            var shutdown = type.GetMethod("Shutdown", Static);
            var leftovers = type.GetMethod("DestroyLeftovers", Static);
            Assert.IsNotNull(shutdown);
            Assert.IsNotNull(leftovers);
            int Clicks() => Resources.FindObjectsOfTypeAll<AudioClip>().Count(clip => clip.name.StartsWith("ALPS Metronome", System.StringComparison.Ordinal));

            AlpsReferenceAudio.Click(false);
            Assert.Greater(Clicks(), 0, "Clicking made the clicks.");
            shutdown.Invoke(null, null);
            Assert.AreEqual(0, Clicks(), "They go before a domain reload.");

            // What a session before a reload left behind.
            AlpsReferenceAudio.Beep("ALPS Metronome Tick", 1000f);
            AlpsReferenceAudio.Beep("ALPS Metronome Accent", 1500f);
            leftovers.Invoke(null, null);
            Assert.AreEqual(0, Clicks(), "Those a reload left are destroyed.");
        }
    }
}
