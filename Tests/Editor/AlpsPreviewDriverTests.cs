using System.Collections.Generic;
using AdzukiSoft.ALPS.Vrsl;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// What the preview does to the fixtures and its own GPU objects as shows change around it:
    /// a fixture a show stops driving goes back to how it was, two directors previewing the same
    /// fixtures one after the other keep the authored look between them, the objects of a
    /// destroyed director are freed, and a show too large for the grid says so once. The
    /// directors are evaluated the way the Timeline window's preview evaluates them.
    /// </summary>
    public class AlpsPreviewDriverTests
    {
        private static readonly Color AuthoredTint = new Color(0.2f, 0.4f, 0.6f, 1f);
        private const float AuthoredIntensity = 0.5f;

        [SetUp]
        public void SetUp()
        {
            AlpsGpuShow.RequireGraphics();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [TearDown]
        public void TearDown()
        {
            RenderTexture.active = null;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AlpsPreviewDriver.EndPreviewSession();
            AlpsPreviewDriver.MarkDirty();
        }

        /// <summary>A container of <paramref name="fixtures"/> fixtures with VRSL's script, each out of DMX mode with a look of its own.</summary>
        private static AlpsContainer Container(string name, int fixtures)
        {
            var container = new GameObject(name).AddComponent<AlpsContainer>();
            for (var i = 0; i < fixtures; i++)
            {
                var fixture = GameObject.CreatePrimitive(PrimitiveType.Cube);
                fixture.name = name + " " + (i + 1);
                fixture.transform.SetParent(container.transform, false);
                var vrsl = fixture.AddComponent<VRStageLighting_DMX_Static>();
                vrsl.objRenderers = new[] { fixture.GetComponent<MeshRenderer>() };
                vrsl.enableDMXChannels = false;
                vrsl.lightColorTint = AuthoredTint;
                vrsl.globalIntensity = AuthoredIntensity;
                fixture.AddComponent<AlpsVRSLFixture>().target = vrsl;
            }

            return container;
        }

        private static VRStageLighting_DMX_Static[] Lights(AlpsContainer container)
        {
            return container.GetComponentsInChildren<VRStageLighting_DMX_Static>();
        }

        /// <summary>A director whose show lights <paramref name="target"/> white for four beats.</summary>
        private static PlayableDirector Show(string name, AlpsTarget target, out AlpsSequence sequence, out AlpsSequenceTrack track)
        {
            var director = AlpsTestShows.Director(name, target, out sequence, out track);
            AlpsTestShows.Color(sequence, Color.white, 0f, 4f, track);
            AlpsTestShows.Brightness(sequence, 100f, 0f, 4f, track);
            AlpsTestShows.Fit((UnityEngine.Timeline.TimelineAsset)director.playableAsset);
            return director;
        }

        private static void Preview(PlayableDirector director, double seconds = 1.0)
        {
            director.time = seconds;
            director.Evaluate();
        }

        /// <summary>
        /// Stops previewing a director, as the Timeline window does. The show's mixer releases
        /// the preview when its graph is destroyed, which the editor does later, at its own
        /// time, so the release is made here the way the mixer makes it.
        /// </summary>
        private static void EndPreview(PlayableDirector director)
        {
            director.Stop();
            AlpsPreviewDriver.Release(director);
        }

        [Test]
        public void AFixtureTheShowStopsDriving_GoesBackToHowItWas()
        {
            var stage = Container("Stage", 2);
            var side = Container("Side", 1);
            var director = Show("Show", stage, out var sequence, out var track);
            Preview(director);
            foreach (var light in Lights(stage))
            {
                Assert.IsTrue(light.enableDMXChannels, "The stage reads the grid while the show drives it.");
            }

            // The track takes the side container: it gets the stage's first row.
            AlpsShowTrack.SetTarget(director, sequence, track, side);
            AlpsPreviewDriver.MarkDirty();
            Preview(director);
            Assert.IsTrue(Lights(side)[0].enableDMXChannels);
            Assert.AreEqual(1, Lights(side)[0].dmxChannel);
            foreach (var light in Lights(stage))
            {
                Assert.IsFalse(light.enableDMXChannels, $"{light.name} no longer reads the rows the show now hands to the side.");
                Assert.AreEqual(AuthoredTint, light.lightColorTint);
                Assert.AreEqual(AuthoredIntensity, light.globalIntensity);
            }
        }

        [Test]
        public void TwoDirectorsOnTheSameFixtures_KeepTheAuthoredLookBetweenThem()
        {
            // The second preview starts before the first one's graph goes, as when another
            // director is picked in the Timeline window.
            var stage = Container("Stage", 1);
            var light = Lights(stage)[0];
            var first = Show("First", stage, out _, out _);
            var second = Show("Second", stage, out _, out _);
            Preview(first);
            Preview(second);
            Assert.IsTrue(light.enableDMXChannels);

            EndPreview(first);
            Assert.IsTrue(light.enableDMXChannels, "The second show still drives the fixture once the first one's graph is gone.");

            EndPreview(second);
            Assert.IsFalse(light.enableDMXChannels, "The last preview to go puts the fixture back.");
            Assert.AreEqual(AuthoredTint, light.lightColorTint, "As it was authored, not as the first preview had set it up.");
            Assert.AreEqual(AuthoredIntensity, light.globalIntensity);
        }

        [Test]
        public void ADestroyedDirectorsPreview_FreesItsGpuObjects()
        {
            var stage = Container("Stage", 1);
            var director = Show("Show", stage, out _, out _);
            Preview(director);
            var frames = AlpsPreviewDriver.GetFrames(director);
            var grid = AlpsPreviewDriver.GetGrid(director);
            Assert.IsTrue(frames != null && grid != null, "The preview drew.");

            Object.DestroyImmediate(director.gameObject);
            var other = Show("Other", Container("Side", 1), out _, out _);
            Preview(other);
            Assert.IsTrue(frames == null, "The frames target of the destroyed director is freed.");
            Assert.IsTrue(grid == null, "And its grid.");
        }

        [Test]
        public void AShowTooLargeForTheGrid_SaysSoOnce()
        {
            var stage = Container("Stage", AlpsShowPlayer.GpuMaxFixtures + 1);
            var director = Show("Show", stage, out _, out _);
            var warnings = new List<string>();
            void Count(string message, string stack, LogType type)
            {
                if (type == LogType.Warning && message.Contains("It is not previewed"))
                {
                    warnings.Add(message);
                }
            }

            Application.logMessageReceived += Count;
            try
            {
                for (var i = 0; i < 3; i++)
                {
                    AlpsPreviewDriver.MarkDirty();
                    Preview(director, 1.0 + i * 0.1);
                }
            }
            finally
            {
                Application.logMessageReceived -= Count;
            }

            Assert.AreEqual(1, warnings.Count, "Every edit compiles again, and the warning is given once.");
        }
    }
}
