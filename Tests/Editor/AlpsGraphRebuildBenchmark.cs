using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using AdzukiSoft.ALPS.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Timeline;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.TestTools;
using UnityEngine.Timeline;
using Debug = UnityEngine.Debug;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// Times what an edit of another track costs while Unity's Timeline window previews a show
    /// on a large rig: a clip added to an activation track of the same Timeline, which has
    /// Timeline stop and start its preview and rebuild the graph, the show's mixer and preview
    /// with it. The rig is the size of a concert stage (144 VRSL lights, twenty multi light bars
    /// of twelve segments, 384 fixtures over 224 rows) and the show has 720 notes. The
    /// rebuild is held under <see cref="BoundMs"/>, and the time with the show track muted, which
    /// leaves ALPS out, is reported beside it. Explicit, since it opens the Timeline window.
    /// Written to TestResults~/benchmark-rebuild.txt.
    /// </summary>
    [Explicit]
    public class AlpsGraphRebuildBenchmark
    {
        private const double BoundMs = 100.0;
        private const int Runs = 9;

        [UnityTest]
        public IEnumerator Benchmark_GraphRebuildWithAnUnchangedShow()
        {
            AlpsGpuShow.RequireGraphics();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var director = BuildShow(out var timeline, out var showTrack);
            var activation = timeline.CreateTrack<ActivationTrack>(null, "Other");
            director.SetGenericBinding(activation, new GameObject("Other"));

            var window = TimelineEditor.GetOrCreateWindow();
            window.position = new Rect(40, 40, 1400, 700);
            window.SetTimeline(director);
            for (var i = 0; i < 4; i++)
            {
                yield return null;
            }

            try
            {
                Assert.IsTrue(new AlpsSequencerTransport().Seek(director, 10.0), "The Timeline window previews the director.");
                for (var i = 0; i < 4; i++)
                {
                    yield return null;
                }

                Assert.IsTrue(AlpsSequencerTransport.IsPreviewing(director));
                var show = AlpsPreviewDriver.GetShow(director);
                Assert.AreEqual(384, show.fixtures.Count, "The preview plays the whole rig.");

                var rebuild = Rebuild(window, activation);
                Assert.AreSame(show, AlpsPreviewDriver.GetShow(director), "A rebuild keeps the compile of a show that did not change.");
                showTrack.muted = true;
                var muted = Rebuild(window, activation);
                showTrack.muted = false;

                var report = new StringBuilder();
                report.AppendLine($"[ALPS Bench] graph rebuild of the Timeline window on an edit of another track: {show.fixtures.Count} fixtures, {AlpsShowTrack.FindSequence(director).notes.Count} notes, median of {Runs} (ms)");
                report.AppendLine($"[ALPS Bench]   with the show {rebuild:0.0}, with the show track muted {muted:0.0}, so the show adds {rebuild - muted:0.0} (bound {BoundMs:0})");
                Debug.Log(report.ToString());
                File.WriteAllText(Path.Combine(Application.dataPath, "..", "TestResults~", "benchmark-rebuild.txt"), report.ToString());
                Assert.Less(rebuild, BoundMs, "A rebuild of the graph with an unchanged show stays cheap.");
            }
            finally
            {
                window.Close();
                AlpsPreviewDriver.EndPreviewSession();
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                AlpsPreviewDriver.MarkDirty();
            }
        }

        /// <summary>
        /// The median time the Timeline window takes to take up an edit of another track: a clip
        /// added, then the rebuild its next draw makes, called here the way that draw calls it.
        /// </summary>
        private static double Rebuild(TimelineEditorWindow window, ActivationTrack track)
        {
            var method = window.GetType().GetMethod("RebuildGraphIfNecessary", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(method, "Timeline's window rebuilds its graph through RebuildGraphIfNecessary.");
            var times = new double[Runs + 1];
            for (var i = 0; i < times.Length; i++)
            {
                var clip = track.CreateDefaultClip();
                clip.start = 2.0 * i;
                TimelineEditor.Refresh(RefreshReason.ContentsAddedOrRemoved);
                var watch = Stopwatch.StartNew();
                method.Invoke(window, new object[] { true });
                times[i] = watch.Elapsed.TotalMilliseconds;
            }

            // The first run warms up.
            var measured = new double[Runs];
            Array.Copy(times, 1, measured, 0, Runs);
            Array.Sort(measured);
            return measured[Runs / 2];
        }

        /// <summary>
        /// A director playing a show on a concert stage's rig: twelve containers of twelve stock
        /// VRSL lights, two of ten multi light bars, a track per container and one over all of
        /// them, with move, colour and brightness notes every two beats over 32 bars.
        /// </summary>
        private static PlayableDirector BuildShow(out TimelineAsset timeline, out AlpsShowTrack showTrack)
        {
            timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            var director = new GameObject("Director").AddComponent<PlayableDirector>();
            director.playableAsset = timeline;
            director.playOnAwake = false;
            var sequence = AlpsTestShows.AddShow(timeline, 128f);
            showTrack = AlpsShowTrack.Find(timeline);

            var rig = AlpsCreateMenu.CreateContainer(null);
            var tracks = new List<AlpsSequenceTrack>();
            var kinds = new[] { AlpsCreateMenu.MoverSpotlight, AlpsCreateMenu.MoverWashLight, AlpsCreateMenu.ParLight };
            for (var c = 0; c < 14; c++)
            {
                var container = AlpsCreateMenu.CreateContainer(rig);
                var bars = c >= 12;
                var count = bars ? 10 : 12;
                for (var i = 0; i < count; i++)
                {
                    var fixture = AlpsCreateMenu.CreateFixture(bars ? AlpsCreateMenu.MultiLightBar : kinds[c % kinds.Length], container);
                    fixture.transform.localPosition = new Vector3(i, c, 0f);
                }

                tracks.Add(AlpsTestShows.Bind(director, sequence, container.GetComponent<AlpsContainer>()));
            }

            tracks.Add(AlpsTestShows.Bind(director, sequence, rig.GetComponent<AlpsContainer>()));
            foreach (var track in tracks)
            {
                for (var beat = 0; beat < 128; beat += 8)
                {
                    AlpsTestShows.Move(sequence, beat % 16 == 0 ? -30f : 30f, 40f, beat, 6f, track).repeat = 2f;
                    AlpsTestShows.Color(sequence, Color.HSVToRGB(beat / 128f, 1f, 1f), beat, 8f, track);
                    var flash = AlpsTestShows.Brightness(sequence, 100f, beat, 8f, track);
                    flash.repeat = 1f;
                    flash.fadeOut = 0.5f;
                    flash.lag = 0.125f;
                }
            }

            sequence.Sanitize();
            AlpsTestShows.Fit(timeline);
            return director;
        }
    }
}
