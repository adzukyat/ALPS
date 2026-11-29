using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using AdzukiSoft.ALPS.Editor;
using AdzukiSoft.ALPS.Vrsl;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.TestTools;
using UnityEngine.Timeline;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// Times what an edit in the ALPS Timeline window costs before the lights show it, on
    /// shows of 1,000 and 10,000 notes over 96 VRSL movers: the copy the window keeps at the
    /// start of an edit, the commit, the undo step, and the recompile the preview makes on the
    /// next frame, once for an edit that ends and once per frame of a slider drag. Explicit,
    /// since it only reports. Written to TestResults~/benchmark-edit.txt.
    /// </summary>
    [Explicit]
    public class AlpsEditBenchmark
    {
        private const string MoverPrefab = "Packages/me.adzuki.live-performance-system/Runtime/VRSL/Prefabs/DMX/Horizontal Mode/VRSL-DMX-Mover-Spotlight-H-13CH.prefab";
        private const int Containers = 8;
        private const int FixturesPerContainer = 12;
        private const int Runs = 7;

        private static readonly AlpsEffectKind[] Kinds =
        {
            AlpsEffectKind.Move, AlpsEffectKind.Color, AlpsEffectKind.Brightness,
            AlpsEffectKind.Cone, AlpsEffectKind.Flicker, AlpsEffectKind.Gobo,
        };

        [UnityTest]
        public IEnumerator Benchmark_EditToShow()
        {
            AlpsGpuShow.RequireGraphics();
            var report = new StringBuilder();
            foreach (var notes in new[] { 1000, 10000 })
            {
                var lines = new List<string>();
                yield return Measure(notes, lines);
                foreach (var line in lines)
                {
                    report.AppendLine(line);
                }
            }

            Debug.Log(report.ToString());
            File.WriteAllText(Path.Combine(Application.dataPath, "..", "TestResults~", "benchmark-edit.txt"), report.ToString());
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        private static IEnumerator Measure(int noteCount, List<string> lines)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var director = BuildShow(noteCount, out var sequence);
            var document = AlpsSequencerDocument.For(director);
            var state = new AlpsSequencerState();
            director.time = 30.0;
            director.Evaluate();

            // Warm everything once, as an editor that has been editing for a while is.
            Assert.IsNotNull(AlpsPreviewDriver.GetShow(director));
            Assert.IsTrue(AlpsPreviewDriver.GetShow(director).HasNotes, "The show compiles and plays.");

            var window = AlpsSequencerWindow.Open(director);
            window.followTimeline = false;
            window.position = new Rect(40, 40, 1400, 800);
            for (var i = 0; i < 4; i++)
            {
                yield return null;
            }

            try
            {
                var moved = sequence.notes[sequence.notes.Count / 2].id;
                var copy = Time(() => new AlpsSequence(document.Sequence));
                var sanitize = Time(() => new AlpsSequence(document.Sequence).Sanitize()) - copy;
                Assert.IsTrue(document.Sequence.IsSanitized(), "A sanitized show needs no sanitized copy to compile.");
                var check = Time(() => document.Sequence.IsSanitized());
                var compile = Time(() => AlpsShowCompiler.Compile(director));
                var idle = Time(() => director.Evaluate());
                var view = Time(() => window.View.Refresh());

                // An edit that ends: the note moves a beat and back, one undo step each.
                var flip = 1f;
                var edit = Time(() =>
                {
                    document.Edit("Move", s =>
                    {
                        s.FindNote(moved).start += flip;
                        flip = -flip;
                        state.Commit(s);
                        return true;
                    });
                });
                var editThenShow = Time(() =>
                {
                    document.Edit("Move", s =>
                    {
                        s.FindNote(moved).start += flip;
                        flip = -flip;
                        state.Commit(s);
                        return true;
                    });
                    director.Evaluate();
                });

                // A slider drag: one copy when it starts, then per frame the value, the preview
                // told, and the frame the Timeline evaluates.
                var begin = Time(() =>
                {
                    document.BeginEdit("Drag");
                    document.CancelEdit();
                });
                document.BeginEdit("Drag");
                var level = 10f;
                var dragFrame = Time(() =>
                {
                    document.Sequence.FindNote(moved).effect.level.value = level;
                    level = level > 90f ? 10f : level + 5f;
                    document.PreviewNow();
                    director.Evaluate();
                });
                document.EndEdit(true);

                lines.Add($"[ALPS Bench] {noteCount} notes on {sequence.tracks.Count} tracks over {Containers * FixturesPerContainer} movers, median of {Runs} (ms)");
                lines.Add($"[ALPS Bench]   copy {copy:0.0}, sanitize {sanitize:0.0}, check {check:0.0}, compile(director) {compile:0.0}, idle frame {idle:0.0}, view refresh {view:0.0}");
                lines.Add($"[ALPS Bench]   edit (commit + undo step) {edit:0.0}, edit then the frame that shows it {editThenShow:0.0}, so edit to show {editThenShow - idle:0.0}");
                lines.Add($"[ALPS Bench]   drag start {begin:0.0}, drag frame (value, preview, frame) {dragFrame:0.0}");
            }
            finally
            {
                window.Close();
                Undo.ClearAll();
            }
        }

        private static double Time(Action action)
        {
            action();
            var times = new double[Runs];
            for (var i = 0; i < Runs; i++)
            {
                var watch = Stopwatch.StartNew();
                action();
                times[i] = watch.Elapsed.TotalMilliseconds;
            }

            Array.Sort(times);
            return times[Runs / 2];
        }

        /// <summary>
        /// A director in the open scene with a show of about <paramref name="noteCount"/> notes:
        /// a track per container of movers and one over all of them, each with repeating notes
        /// of six kinds every two bars, colours of three entries one of them a gradient, and a
        /// group of copies on every track.
        /// </summary>
        private static PlayableDirector BuildShow(int noteCount, out AlpsSequence sequence)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(MoverPrefab);
            Assert.NotNull(prefab, MoverPrefab);
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            var director = new GameObject("Director").AddComponent<PlayableDirector>();
            director.playableAsset = timeline;
            director.playOnAwake = false;
            director.timeUpdateMode = DirectorUpdateMode.Manual;
            sequence = AlpsTestShows.AddShow(timeline, 128f);

            var all = new GameObject("All").AddComponent<AlpsContainer>();
            var tracks = new List<AlpsSequenceTrack>();
            for (var c = 0; c < Containers; c++)
            {
                var container = new GameObject("Container " + c).AddComponent<AlpsContainer>();
                container.transform.SetParent(all.transform, false);
                for (var i = 0; i < FixturesPerContainer; i++)
                {
                    var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                    instance.transform.SetParent(container.transform, false);
                    instance.transform.localPosition = new Vector3(i, c * 2f, 0f);
                    instance.AddComponent<AlpsVRSLFixture>().target = instance.GetComponentInChildren<VRStageLighting_DMX_Static>();
                }

                tracks.Add(AlpsTestShows.Bind(director, sequence, container));
            }

            tracks.Add(AlpsTestShows.Bind(director, sequence, all));
            var perLane = Math.Max(1, noteCount / (tracks.Count * Kinds.Length));
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(Color.red, 0f), new GradientColorKey(Color.blue, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            foreach (var track in tracks)
            {
                for (var bar = 0; bar < perLane; bar++)
                {
                    foreach (var kind in Kinds)
                    {
                        var note = AlpsTestShows.Note(sequence, kind, bar * 8f, 7f, track);
                        note.repeat = 1f;
                        note.lag = 0.1f;
                        note.fadeIn = 0.25f;
                        note.fadeOut = 0.25f;
                        if (kind == AlpsEffectKind.Color)
                        {
                            note.effect.colors = new List<AlpsColorStop>
                            {
                                new AlpsColorStop(Color.red),
                                new AlpsColorStop(Color.green),
                                new AlpsColorStop { isGradient = true, gradient = gradient },
                            };
                        }
                    }
                }

                var group = sequence.AddGroup(perLane * 8f, 8f, 32f);
                AlpsTestShows.Note(sequence, AlpsEffectKind.Brightness, perLane * 8f, 4f, track).group = group.id;
            }

            sequence.Sanitize();
            AlpsTestShows.Fit(timeline);
            return director;
        }
    }
}
