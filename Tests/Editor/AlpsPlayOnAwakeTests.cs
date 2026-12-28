using System.Collections;
using AdzukiSoft.ALPS.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.TestTools;
using VRC.Udon;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// Enters play mode on the preview smoke scene with its director set to play on awake.
    /// Play mode processes a scene after its objects woke up, so the director is already
    /// playing when the show is applied and its timeline swapped, and the scene it is handed
    /// says it is not loaded. Explicit, since it enters play mode.
    /// </summary>
    [Explicit]
    public class AlpsPlayOnAwakeTests
    {
        [UnityTest]
        public IEnumerator ADirectorThatPlaysOnAwake_PlaysInPlayMode()
        {
            if (!Application.isPlaying)
            {
                // Changed in memory only: play mode starts from the open scene as it is.
                var context = AlpsPreviewSmokeFixtureBuilder.OpenFreshScene();
                context.Director.playOnAwake = true;
                context.Director.timeUpdateMode = DirectorUpdateMode.GameTime;
                yield return new EnterPlayMode();
            }

            LogAssert.ignoreFailingMessages = true;
            for (var i = 0; i < 5; i++)
            {
                yield return null;
            }

            var director = Object.FindObjectOfType<PlayableDirector>();
            var state = director.state;
            var time = director.time;
            var timeline = director.playableAsset != null ? director.playableAsset.name : null;
            var drawn = DrawnTime();
            Debug.Log($"[ALPS Play On Awake] state {state}, time {time}, timeline {timeline}, drawn {drawn}");
            yield return new ExitPlayMode();

            // The player's program, which the preflight made for play mode.
            AssetDatabase.DeleteAsset(AlpsShowSetup.GeneratedFolder);
            Assert.AreEqual(PlayState.Playing, state, "The director plays the build timeline.");
            Assert.Greater(time, 0.0, "Its time moves.");
            Assert.Greater(drawn, 0f, "The player draws the show on its own update.");
        }

        /// <summary>
        /// A scene that keeps the light off players has the queues of its own materials moved
        /// below the projections in play mode too, where the scene handed over to be processed
        /// says it is not loaded.
        /// </summary>
        [UnityTest]
        public IEnumerator AScene_KeepsTheLightOffPlayersInPlayMode()
        {
            const string floorName = "Draw Order Floor";
            if (!Application.isPlaying)
            {
                var context = AlpsPreviewSmokeFixtureBuilder.OpenFreshScene();
                context.Group.keepLightOffPlayers = true;
                GameObject.CreatePrimitive(PrimitiveType.Cube).name = floorName;
                yield return new EnterPlayMode();
            }

            LogAssert.ignoreFailingMessages = true;
            yield return null;
            var queue = GameObject.Find(floorName).GetComponent<Renderer>().sharedMaterial.renderQueue;
            yield return new ExitPlayMode();

            AssetDatabase.DeleteAsset(AlpsShowSetup.GeneratedFolder);
            Assert.Less(queue, AlpsRenderOrder.ProjectionQueue, "The world's material draws before the projections.");
        }

        /// <summary>
        /// The player's own update draws the sequence at the director's time less where the show
        /// clip starts, so a show clip moved off the start of the timeline plays from its start.
        /// The proxy of an Udon behaviour does not run its update in the editor, so this is held
        /// in play mode, on the compiled program.
        /// </summary>
        [UnityTest]
        public IEnumerator ThePlayer_FollowsTheDirectorFromWhereTheShowClipStarts()
        {
            const double clipStart = 1.0;
            if (!Application.isPlaying)
            {
                // A copy of the timeline with its show clip moved, for the open scene in memory.
                var context = AlpsPreviewSmokeFixtureBuilder.OpenFreshScene();
                var path = AlpsPreviewSmokeFixtureBuilder.ConvertedTimelinePath;
                AssetDatabase.DeleteAsset(path);
                Assert.IsTrue(AssetDatabase.CopyAsset(AlpsPreviewSmokeFixtureBuilder.TimelinePath, path));
                var moved = AssetDatabase.LoadAssetAtPath<UnityEngine.Timeline.TimelineAsset>(path);
                var clip = AlpsShowTrack.Find(moved).ShowClip;
                clip.start = clipStart;
                moved.durationMode = UnityEngine.Timeline.TimelineAsset.DurationMode.BasedOnClips;
                EditorUtility.SetDirty(moved);
                AssetDatabase.SaveAssets();
                AlpsBuildTimeline.CarryBindings(context.Director, context.Timeline, moved);
                context.Director.playableAsset = moved;
                context.Director.playOnAwake = false;
                context.Director.timeUpdateMode = DirectorUpdateMode.Manual;
                yield return new EnterPlayMode();
            }

            LogAssert.ignoreFailingMessages = true;
            for (var i = 0; i < 5; i++)
            {
                yield return null;
            }

            var director = Object.FindObjectOfType<PlayableDirector>();
            UdonBehaviour player = null;
            foreach (var behaviour in Object.FindObjectsOfType<UdonBehaviour>())
            {
                if (behaviour.gameObject.name == AlpsShowSetup.PlayerName)
                {
                    player = behaviour;
                }
            }

            var drawn = new float[2];
            var brightness = new float[2];
            var times = new[] { clipStart + AlpsPreviewSmokeFixtureBuilder.BaseTime, clipStart - 0.5 };
            for (var i = 0; player != null && i < times.Length; i++)
            {
                director.time = times[i];
                player.RunProgram("_update");
                drawn[i] = (float)player.GetProgramVariable("_lastTime");
                var target = (bool)player.GetProgramVariable("_flip") ? player.GetProgramVariable("frames") : player.GetProgramVariable("framesPrevious");
                brightness[i] = AlpsGpuShow.ReadFrames((RenderTexture)target, 1)[AlpsShowLayout.FrameBrightness];
            }

            yield return new ExitPlayMode();
            AssetDatabase.DeleteAsset(AlpsPreviewSmokeFixtureBuilder.ConvertedTimelinePath);
            AssetDatabase.DeleteAsset(AlpsShowSetup.GeneratedFolder);
            Assert.NotNull(player, "The scene has a player.");
            Assert.AreEqual(AlpsPreviewSmokeFixtureBuilder.BaseTime, drawn[0], 1e-5f, "The director's time less the clip's start is the sequence's.");
            Assert.AreEqual(AlpsPreviewSmokeFixtureBuilder.BaseBrightness, brightness[0], 0.01f, "And the frame is the sequence's there.");
            Assert.AreEqual(-0.5f, drawn[1], 1e-5f);
            Assert.AreEqual(0f, brightness[1], 0.01f, "Before the clip starts the show is dark.");
        }

        /// <summary>The time the player last drew, which stays at -1 while Udon does not run it.</summary>
        private static float DrawnTime()
        {
            foreach (var behaviour in Object.FindObjectsOfType<UdonBehaviour>())
            {
                if (behaviour.gameObject.name == AlpsShowSetup.PlayerName)
                {
                    return (float)behaviour.GetProgramVariable("_lastTime");
                }
            }

            return -1f;
        }
    }
}
