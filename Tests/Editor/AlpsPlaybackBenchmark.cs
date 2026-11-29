using System.Collections.Generic;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AdzukiSoft.ALPS.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.TestTools;
using UnityEngine.Timeline;
using VRC.Udon;
using AdzukiSoft.ALPS.Vrsl;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// Times the compiled Udon player in play mode on real VRSL movers, and renders a moment
    /// of a show to look at. Explicit, since these enter play mode and only report. Results
    /// are logged with an [ALPS Bench] prefix and written to TestResults~.
    /// </summary>
    [Explicit]
    public class AlpsPlaybackBenchmark
    {
        private const string Folder = "Assets/AlpsTestFixtures/Baked";
        private const string ScenePath = Folder + "/Benchmark.unity";
        private const string TimelinePath = Folder + "/Benchmark.playable";
        private const string MoverPrefab = "Packages/me.adzuki.live-performance-system/Runtime/VRSL/Prefabs/DMX/Horizontal Mode/VRSL-DMX-Mover-Spotlight-H-13CH.prefab";
        private const int Containers = 3;
        private const int FixturesPerContainer = 16;
        private const int Frames = 300;
        private const float FrameSeconds = 1f / 90f;

        [UnityTest]
        public IEnumerator Benchmark_PlayerFrameCost()
        {
            if (!Application.isPlaying)
            {
                BuildScene(false);
                yield return new EnterPlayMode();
            }

            LogAssert.ignoreFailingMessages = true;
            for (var i = 0; i < 5; i++)
            {
                yield return null;
            }

            Measure();
            yield return new ExitPlayMode();
        }

        /// <summary>
        /// Times how long the Udon player takes to start on a large show: the 48 movers with
        /// 10,800 more notes over 3600 beats, a repeating note of every kind but the laser every
        /// two bars on each of four tracks. Starting packs the show data and makes its texture in
        /// Udon, a step per float. Written to TestResults~/benchmark-start.txt.
        /// </summary>
        [UnityTest]
        public IEnumerator Benchmark_PlayerStartCost()
        {
            if (!Application.isPlaying)
            {
                BuildScene(true);
                yield return new EnterPlayMode();
            }

            LogAssert.ignoreFailingMessages = true;
            for (var i = 0; i < 5; i++)
            {
                yield return null;
            }

            var player = Object.FindObjectsOfType<UdonBehaviour>().FirstOrDefault(b => b.gameObject.name == AlpsShowSetup.PlayerName);
            Assert.NotNull(player, "No player in play mode.");
            var notes = 0;
            var prebuilt = player.GetProgramVariable("showData") as Texture2D;
            if (prebuilt != null)
            {
                notes = Mathf.RoundToInt(prebuilt.GetPixel(AlpsShowLayout.HeaderNoteCount, 0).r);
            }
            const int runs = 3;
            var watch = Stopwatch.StartNew();
            for (var i = 0; i < runs; i++)
            {
                player.RunProgram("Initialize");
            }

            var start = watch.Elapsed.TotalMilliseconds / runs;
            var data = (Texture2D)player.GetProgramVariable("_data");
            var report = $"[ALPS Bench] the player starts in {start:0} ms on {notes} note rows, {data.width * data.height} floats of show data ({data.height} rows)";
            Debug.Log(report);
            File.WriteAllText(Path.Combine(Application.dataPath, "..", "TestResults~", "benchmark-start.txt"), report);
            yield return new ExitPlayMode();

            // Laying the whole show out in Udon took 3.7 s here; the build lays it out instead.
            Assert.Less(start, 500.0, "A joining player is not held up for long.");
        }

        /// <summary>
        /// Times compiling a large show the way the preview does after every edit: 24 tracks on
        /// 348 fixtures with a repeating note of every kind but the laser every two bars over 600
        /// beats, a group of copies on each track, and laying it out as show data. Written to
        /// TestResults~/benchmark-compile.txt.
        /// </summary>
        [Test]
        public void Benchmark_CompileTime()
        {
            const int fixtures = 348;
            const int tracks = 24;
            var sequence = AlpsTestShows.Sequence(128f);
            var rig = new Dictionary<int, int[]>();
            for (var t = 0; t < tracks; t++)
            {
                var track = sequence.AddTrack();
                rig[track.id] = Enumerable.Range(t * fixtures / tracks, fixtures / tracks).ToArray();
                for (var bar = 0; bar < 75; bar++)
                {
                    foreach (var kind in new[] { AlpsEffectKind.Move, AlpsEffectKind.Color, AlpsEffectKind.Brightness, AlpsEffectKind.Cone, AlpsEffectKind.Flicker, AlpsEffectKind.Gobo })
                    {
                        var note = AlpsTestShows.Note(sequence, kind, bar * 8f, 7f, track);
                        note.repeat = 1f;
                        note.lag = 0.1f;
                        note.fadeIn = 0.25f;
                        note.fadeOut = 0.25f;
                    }
                }

                var group = sequence.AddGroup(600f, 8f, 64f);
                foreach (var note in sequence.NotesOn(track.id, AlpsEffectKind.Brightness).Take(1))
                {
                    note.group = group.id;
                }
            }

            // What Compile(director) does: a sanitized copy of the sequence, then the arrays.
            const int runs = 5;
            var copies = new AlpsSequence[runs];
            var watch = Stopwatch.StartNew();
            for (var i = 0; i < runs; i++)
            {
                copies[i] = new AlpsSequence(sequence);
            }

            var copy = watch.Elapsed.TotalMilliseconds / runs;
            watch.Restart();
            foreach (var copied in copies)
            {
                copied.Sanitize();
            }

            var sanitize = watch.Elapsed.TotalMilliseconds / runs;
            watch.Restart();
            AlpsCompiledShow show = null;
            for (var i = 0; i < runs; i++)
            {
                show = AlpsShowCompiler.CompileStandalone(sequence, fixtures, rig);
            }

            var compile = watch.Elapsed.TotalMilliseconds / runs;
            watch.Restart();
            var data = AlpsShowPlayer.PackShowData(
                show.notes, show.effects, show.tempo, show.colors, show.gobos, show.positions,
                show.bucketStart, show.bucketNotes, show.bucketBeats, show.bucketOrigin, show.groupCount, show.groupIndex,
                fixtures, AlpsGpuShow.NeutralDefaults(fixtures), new float[fixtures * AlpsShowPlayer.GpuFixtureInfoStride],
                new int[fixtures], new float[fixtures * AlpsShowPlayer.GpuAimStride], new float[0]);
            var pack = watch.Elapsed.TotalMilliseconds;
            var report =
                $"[ALPS Bench] {sequence.notes.Count} notes ({show.NoteCount} rows with the group's copies) on {tracks} tracks and {fixtures} fixtures\n" +
                $"[ALPS Bench] copy: {copy:0.0} ms, sanitize: {sanitize:0.0} ms, compile: {compile:0.0} ms, pack: {pack:0.0} ms, {data.Length / AlpsShowPlayer.GpuDataWidth} rows of show data";
            Debug.Log(report);
            File.WriteAllText(Path.Combine(Application.dataPath, "..", "TestResults~", "benchmark-compile.txt"), report);
        }

        private const float CaptureTime = 13.37f;

        /// <summary>Renders a moment of a small show into TestResults~/capture.png, to look at by eye.</summary>
        [UnityTest]
        public IEnumerator Capture()
        {
            if (!Application.isPlaying)
            {
                BuildCaptureScene();
                yield return new EnterPlayMode();
            }

            LogAssert.ignoreFailingMessages = true;
            for (var i = 0; i < 5; i++)
            {
                yield return null;
            }

            RenderCapture("capture.png");
            yield return new ExitPlayMode();
        }

        private static void RenderCapture(string file)
        {
            var player = Object.FindObjectsOfType<UdonBehaviour>().FirstOrDefault(b => b.gameObject.name == AlpsShowSetup.PlayerName);
            Assert.NotNull(player, "No player in play mode.");
            var director = Object.FindObjectOfType<PlayableDirector>();
            director.timeUpdateMode = DirectorUpdateMode.Manual;
            director.time = CaptureTime;
            player.RunProgram("_update");

            var camera = Object.FindObjectOfType<Camera>();
            // VRSL's volumetric cones fade out where they meet the scene, read from the depth texture.
            camera.depthTextureMode = DepthTextureMode.Depth;

            var target = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            camera.targetTexture = target;
            camera.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = target;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            image.Apply();
            RenderTexture.active = previous;
            camera.targetTexture = null;
            File.WriteAllBytes(Path.Combine(Application.dataPath, "..", "TestResults~", file), image.EncodeToPNG());

            Object.Destroy(image);
            Object.Destroy(target);
        }

        private static void BuildCaptureScene()
        {
            if (!AssetDatabase.IsValidFolder(Folder))
            {
                AssetDatabase.CreateFolder("Assets/AlpsTestFixtures", "Baked");
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(TimelinePath);
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, TimelinePath);

            var director = new GameObject("Director").AddComponent<PlayableDirector>();
            director.playableAsset = timeline;
            director.playOnAwake = false;
            director.timeUpdateMode = DirectorUpdateMode.Manual;

            var camera = new GameObject("Camera").AddComponent<Camera>();
            camera.transform.position = new Vector3(0f, 4f, -12f);
            camera.transform.rotation = Quaternion.Euler(12f, 0f, 0f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.transform.localScale = new Vector3(4f, 1f, 4f);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(MoverPrefab);
            var container = new GameObject("Container").AddComponent<AlpsContainer>();
            for (var i = 0; i < 8; i++)
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                instance.transform.SetParent(container.transform, false);
                instance.transform.localPosition = new Vector3(-7f + i * 2f, 6f, 0f);
                instance.transform.localRotation = Quaternion.Euler(180f, 0f, 0f);
                instance.AddComponent<AlpsVRSLFixture>().target = instance.GetComponentInChildren<VRStageLighting_DMX_Static>();
            }

            var sequence = AlpsTestShows.AddShow(timeline, ShowBpm);
            var track = AlpsTestShows.Bind(director, sequence, container);
            AddMovingNotes(sequence, track, 0, 120f);
            sequence.notes.First(n => n.kind == AlpsEffectKind.Gobo).effect.gobos = new List<AlpsGoboStop> { new AlpsGoboStop(4) };
            AlpsTestShows.Fit(timeline);

            EditorUtility.SetDirty(timeline);
            AssetDatabase.SaveAssets();
            EditorSceneManager.SaveScene(scene, ScenePath);
        }

        /// <summary>
        /// Kept out of the test's iterator: entering play mode reloads the domain, and the
        /// iterator comes back without the closure its lambdas would capture into.
        /// </summary>
        private static void Measure()
        {
            var behaviours = Object.FindObjectsOfType<UdonBehaviour>();
            var player = behaviours.FirstOrDefault(b => b.gameObject.name == AlpsShowSetup.PlayerName);
            Assert.NotNull(player, "No player in play mode. Udon behaviours: " + string.Join(", ", behaviours.Select(b => b.gameObject.name)));
            var director = Object.FindObjectOfType<PlayableDirector>();
            Assert.NotNull(director, "No director in play mode.");
            director.timeUpdateMode = DirectorUpdateMode.Manual;
            var grid = (RenderTexture)player.GetProgramVariable("grid");
            var readback = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);

            var start = 10f;
            double Run(bool render, bool wait)
            {
                var watch = new Stopwatch();
                for (var i = 0; i < 30 + Frames; i++)
                {
                    if (i == 30)
                    {
                        watch.Start();
                    }

                    if (render)
                    {
                        director.time = start + i * FrameSeconds;
                        player.RunProgram("_update");
                    }

                    if (wait)
                    {
                        // Reading a texel back waits until the GPU has drawn the grid.
                        var previous = RenderTexture.active;
                        RenderTexture.active = grid;
                        readback.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                        RenderTexture.active = previous;
                    }
                }

                watch.Stop();
                start += 20f;
                return watch.Elapsed.TotalMilliseconds / Frames;
            }

            var cpu = Run(true, false);
            var waited = Run(true, true);
            var waitOnly = Run(false, true);
            Object.Destroy(readback);

            var report =
                $"[ALPS Bench] {Containers * FixturesPerContainer} VRSL movers\n" +
                $"[ALPS Bench] player frame on the CPU:          {cpu:0.000} ms\n" +
                $"[ALPS Bench] until the GPU has drawn the grid: {waited - waitOnly:0.000} ms (readback alone {waitOnly:0.000} ms)";
            Debug.Log(report);
            File.WriteAllText(Path.Combine(Application.dataPath, "..", "TestResults~", "benchmark.txt"), report);
        }

        private static void BuildScene(bool large)
        {
            if (!AssetDatabase.IsValidFolder(Folder))
            {
                AssetDatabase.CreateFolder("Assets/AlpsTestFixtures", "Baked");
            }

            // A new scene unloads unreferenced assets, so the timeline comes after it.
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(TimelinePath);
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, TimelinePath);
            var director = new GameObject("Director").AddComponent<PlayableDirector>();
            director.playableAsset = timeline;
            director.playOnAwake = false;
            director.timeUpdateMode = DirectorUpdateMode.Manual;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(MoverPrefab);
            Assert.NotNull(prefab, MoverPrefab);

            var sequence = AlpsTestShows.AddShow(timeline, ShowBpm);
            var tracks = new List<AlpsSequenceTrack>();
            var all = new GameObject("All").AddComponent<AlpsContainer>();
            for (var c = 0; c < Containers; c++)
            {
                var container = new GameObject("Container " + c).AddComponent<AlpsContainer>();
                container.transform.SetParent(all.transform, false);
                for (var i = 0; i < FixturesPerContainer; i++)
                {
                    var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                    instance.transform.SetParent(container.transform, false);
                    instance.transform.localPosition = new Vector3(i, c * 2f, 0f);
                    var vrslFixture = instance.GetComponentInChildren<VRStageLighting_DMX_Static>();
                    var alps = instance.AddComponent<AlpsVRSLFixture>();
                    alps.target = vrslFixture;
                }

                tracks.Add(AlpsTestShows.Bind(director, sequence, container));
            }

            for (var c = 0; c < Containers; c++)
            {
                AddMovingNotes(sequence, tracks[c], c, 240f);
            }

            // Accents over all of them: twelve chases with a fade in and out, each with a flicker.
            var accentTrack = AlpsTestShows.Bind(director, sequence, all);
            for (var i = 0; i < 12; i++)
            {
                var accent = AlpsTestShows.Note(sequence, AlpsEffectKind.Brightness, i * 20f, 16f, accentTrack);
                accent.symmetric = true;
                accent.repeat = 1f;
                accent.lag = 0.25f;
                accent.fadeIn = 0.25f;
                accent.fadeOut = 0.5f;
                accent.effect.brightnessMotion = AlpsBrightnessMotion.Chase;
                AlpsTestShows.Note(sequence, AlpsEffectKind.Flicker, i * 20f, 16f, accentTrack);
            }

            if (large)
            {
                tracks.Add(accentTrack);
                foreach (var track in tracks)
                {
                    for (var bar = 0; bar < 450; bar++)
                    {
                        foreach (var kind in new[] { AlpsEffectKind.Move, AlpsEffectKind.Color, AlpsEffectKind.Brightness, AlpsEffectKind.Cone, AlpsEffectKind.Flicker, AlpsEffectKind.Gobo })
                        {
                            var note = AlpsTestShows.Note(sequence, kind, 240f + bar * 8f, 7f, track);
                            note.repeat = 1f;
                            note.lag = 0.1f;
                            note.fadeIn = 0.25f;
                            note.fadeOut = 0.25f;
                        }
                    }
                }
            }

            AlpsTestShows.Fit(timeline);
            EditorUtility.SetDirty(timeline);
            AssetDatabase.SaveAssets();
            EditorSceneManager.SaveScene(scene, ScenePath);
        }

        private const float ShowBpm = 120f;

        /// <summary>
        /// A note of every kind but the laser over <paramref name="beats"/>, each repeating so
        /// the heads swing, the colours flow, the light chases, the cone sways and the gobo
        /// turns, with a lag along the fixtures. The order is normal, reverse or symmetric in
        /// turn, the cone's width spread along them.
        /// </summary>
        private static void AddMovingNotes(AlpsSequence sequence, AlpsSequenceTrack track, int index, float beats)
        {
            var reverse = index % 3 == 1;
            var symmetric = index % 3 == 2;
            AlpsNote Note(AlpsEffectKind kind)
            {
                var note = AlpsTestShows.Note(sequence, kind, 0f, beats, track);
                note.order = reverse ? AlpsOrderMode.Reverse : AlpsOrderMode.Normal;
                note.symmetric = symmetric;
                note.repeat = 4f;
                note.lag = 0.125f;
                return note;
            }

            var move = Note(AlpsEffectKind.Move);
            move.fadeIn = 2f;
            move.fadeOut = 2f;
            move.effect.moveMotion = AlpsMoveMotion.Swing;
            move.effect.pan = AlpsSpreadValue.Spread(-30f, 30f);
            move.effect.tilt = new AlpsSpreadValue(60f);
            move.effect.panSwing = new AlpsSpreadValue(30f);
            move.effect.tiltSwing = new AlpsSpreadValue(30f);

            var color = Note(AlpsEffectKind.Color);
            color.effect.colors = new List<AlpsColorStop> { new AlpsColorStop(Color.red), new AlpsColorStop(Color.green), new AlpsColorStop(Color.blue) };

            var brightness = Note(AlpsEffectKind.Brightness);
            brightness.fadeIn = 1f;
            brightness.fadeOut = 2f;
            brightness.effect.brightnessMotion = AlpsBrightnessMotion.Chase;
            brightness.effect.chaseCount = 4;
            brightness.effect.level = new AlpsSpreadValue(100f);
            brightness.effect.returnLevel = new AlpsSpreadValue(30f);

            var cone = Note(AlpsEffectKind.Cone);
            cone.fadeIn = 2f;
            cone.fadeOut = 2f;
            cone.effect.coneMotion = AlpsConeMotion.Sway;
            cone.effect.width = AlpsSpreadValue.Spread(10f, 40f);

            var gobo = Note(AlpsEffectKind.Gobo);
            gobo.effect.gobos = new List<AlpsGoboStop> { new AlpsGoboStop(2), new AlpsGoboStop(3) };
            gobo.effect.goboRotationBeats = 4f;
        }
    }
}
