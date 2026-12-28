using System.Collections.Generic;
using System.Linq;
using AdzukiSoft.ALPS.Editor;
using AdzukiSoft.ALPS.Vrsl;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;
using static AdzukiSoft.ALPS.Tests.AlpsPreviewSmokeFixtureBuilder;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// What the preview does to the fixtures and its own GPU objects as shows change around it:
    /// a fixture a show stops driving goes back to how it was, two directors previewing the same
    /// fixtures one after the other keep the authored look between them, the objects of a
    /// destroyed director are freed, a show too large for the grid says so once, nothing a scene
    /// saves is changed, and a graph rebuilt by Timeline keeps the compile of a show nothing
    /// changed and compiles one again that changed. The directors are evaluated the way the
    /// Timeline window's preview evaluates them.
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

        /// <summary>Whether VRSL draws <paramref name="light"/> in DMX mode, which is how the preview sets a fixture up.</summary>
        private static bool InDmxMode(VRStageLighting_DMX_Static light)
        {
            return DrawnState.Capture(light).EnableDmx;
        }

        private static void AssertAsAuthored(VRStageLighting_DMX_Static light, string message)
        {
            Assert.IsTrue(DrawnState.IsAsAuthored(light, out var diagnostics), message + "\n" + diagnostics);
            Assert.IsFalse(light.enableDMXChannels, "Its fields are as authored.");
            Assert.AreEqual(AuthoredTint, light.lightColorTint);
            Assert.AreEqual(AuthoredIntensity, light.globalIntensity);
        }

        /// <summary>Rebuilds the director's graph the way Timeline does on an edit of its Timeline: the old graph goes, then the new one starts.</summary>
        private static void RebuildGraph(PlayableDirector director, double seconds = 1.0)
        {
            director.RebuildGraph();
            Preview(director, seconds);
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
                Assert.IsTrue(InDmxMode(light), "The stage reads the grid while the show drives it.");
            }

            // The track takes the side container: it gets the stage's first row.
            AlpsShowTrack.SetTarget(director, sequence, track, side);
            AlpsPreviewDriver.MarkDirty();
            Preview(director);
            Assert.IsTrue(InDmxMode(Lights(side)[0]));
            Assert.AreEqual(1, DrawnState.Capture(Lights(side)[0]).DmxChannel);
            foreach (var light in Lights(stage))
            {
                AssertAsAuthored(light, $"{light.name} no longer reads the rows the show now hands to the side.");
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
            Assert.IsTrue(InDmxMode(light));

            EndPreview(first);
            Assert.IsTrue(InDmxMode(light), "The second show still drives the fixture once the first one's graph is gone.");

            EndPreview(second);
            AssertAsAuthored(light, "The last preview to go puts the fixture back, as it was authored.");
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

        [Test]
        public void ThePreview_ChangesNothingASceneSaves()
        {
            // Stock fixtures: a mover with a projection, a multi light bar and a mesh that glows.
            var rig = AlpsCreateMenu.CreateContainer(null);
            AlpsCreateMenu.CreateFixture(AlpsCreateMenu.MoverSpotlight, rig);
            AlpsCreateMenu.CreateFixture(AlpsCreateMenu.MultiLightBar, rig);
            AlpsCreateMenu.CreateFixture(AlpsCreateMenu.ParLight, rig);
            var director = AlpsTestShows.Director("Show", rig.GetComponent<AlpsContainer>(), out var sequence, out var track);
            AlpsTestShows.Color(sequence, Color.red, 0f, 4f, track);
            AlpsTestShows.Brightness(sequence, 100f, 0f, 4f, track);
            AlpsTestShows.Move(sequence, 40f, 30f, 0f, 4f, track);

            // A gobo that hides the projection, so the preview's projection switch is on.
            var gobo = AlpsTestShows.Note(sequence, AlpsEffectKind.Gobo, 0f, 4f, track);
            gobo.effect.goboProjectionOff = true;
            AlpsTestShows.Fit((TimelineAsset)director.playableAsset);

            var components = rig.GetComponentsInChildren<Component>(true).Where(c => c != null && !(c is Transform)).ToArray();
            var before = components.Select(Serialized).ToArray();
            Preview(director);
            var show = AlpsPreviewDriver.GetShow(director);
            Assert.Greater(show.fixtures.Count, 3, "The bar's segments are fixtures of the show.");
            foreach (var light in rig.GetComponentsInChildren<VRStageLighting_DMX_Static>(true))
            {
                Assert.IsTrue(InDmxMode(light), $"{light.name} is driven.");
            }

            var projection = rig.GetComponentsInChildren<Renderer>(true).Where(r => r.forceRenderingOff).ToArray();
            Assert.IsNotEmpty(projection, "The gobo hides the mover's projection.");
            for (var i = 0; i < components.Length; i++)
            {
                Assert.AreEqual(before[i], Serialized(components[i]), $"{components[i].GetType().Name} on {components[i].name} keeps what the scene saves.");
            }

            EndPreview(director);
            Assert.IsEmpty(rig.GetComponentsInChildren<Renderer>(true).Where(r => r.forceRenderingOff), "The projection shows again.");
        }

        /// <summary>Every serialized value of <paramref name="component"/>, as a save would write it.</summary>
        private static string Serialized(Component component)
        {
            return EditorJsonUtility.ToJson(component);
        }

        // --- A graph rebuilt by Timeline ---

        [Test]
        public void ARebuiltGraph_KeepsTheCompileAndSetsTheFixturesUpAgain()
        {
            var stage = Container("Stage", 2);
            var director = Show("Show", stage, out _, out _);
            Preview(director);
            var show = AlpsPreviewDriver.GetShow(director);
            var frames = AlpsPreviewDriver.GetFrames(director);

            // Timeline rebuilds the graph when another track of the Timeline is edited: the old
            // graph puts the fixtures back, and the new one plays the same show.
            AlpsPreviewDriver.Release(director);
            foreach (var light in Lights(stage))
            {
                AssertAsAuthored(light, "The graph that went put the fixture back.");
            }

            RebuildGraph(director);
            Assert.AreSame(show, AlpsPreviewDriver.GetShow(director), "The show is not compiled again.");
            Assert.AreSame(frames, AlpsPreviewDriver.GetFrames(director), "The GPU objects stay.");
            for (var i = 0; i < 2; i++)
            {
                var drawn = DrawnState.Capture(Lights(stage)[i]);
                Assert.IsTrue(drawn.EnableDmx, "The new graph sets the fixture up again.");
                Assert.AreEqual(13 * i + 1, drawn.DmxChannel, "On its own row.");
            }

            var lit = AlpsGpuShow.ReadFrames(AlpsPreviewDriver.GetFrames(director), 2);
            Assert.AreEqual(100f, lit[AlpsShowLayout.FrameBrightness], 0.01f, "And draws it.");
        }

        [Test]
        public void ARebuiltGraph_CompilesAgainWhatChangedWithoutBeingTold()
        {
            var stage = Container("Stage", 2);
            var side = Container("Side", 1);
            var director = Show("Show", stage, out var sequence, out var track);
            Preview(director);
            var show = AlpsPreviewDriver.GetShow(director);

            // None of these tells the preview; the rebuilt graph finds them.
            AlpsShowTrack.SetTarget(director, sequence, track, side);
            RebuildGraph(director);
            Assert.AreNotSame(show, AlpsPreviewDriver.GetShow(director), "A target set on the director.");
            CollectionAssert.AreEqual(side.Fixtures(), AlpsPreviewDriver.GetShow(director).fixtures);
            show = AlpsPreviewDriver.GetShow(director);

            var added = GameObject.CreatePrimitive(PrimitiveType.Cube);
            added.transform.SetParent(side.transform, false);
            var vrsl = added.AddComponent<VRStageLighting_DMX_Static>();
            vrsl.objRenderers = new[] { added.GetComponent<MeshRenderer>() };
            added.AddComponent<AlpsVRSLFixture>().target = vrsl;
            RebuildGraph(director);
            Assert.AreNotSame(show, AlpsPreviewDriver.GetShow(director), "A fixture added to the target.");
            Assert.AreEqual(2, AlpsPreviewDriver.GetShow(director).fixtures.Count);
            show = AlpsPreviewDriver.GetShow(director);

            sequence.notes.RemoveAt(sequence.notes.Count - 1);
            RebuildGraph(director);
            Assert.AreNotSame(show, AlpsPreviewDriver.GetShow(director), "A note removed.");
            show = AlpsPreviewDriver.GetShow(director);

            var clip = AlpsShowTrack.FindClip(director);
            clip.start = 0.5;
            RebuildGraph(director);
            Assert.AreNotSame(show, AlpsPreviewDriver.GetShow(director), "The show clip moved.");
            Assert.AreEqual(0.5, AlpsPreviewDriver.GetShow(director).sequenceStart, 1e-9);
            show = AlpsPreviewDriver.GetShow(director);

            var asset = AlpsShowTrack.FindClipAsset(director);
            asset.sequence = new AlpsSequence(asset.sequence);
            RebuildGraph(director);
            Assert.AreNotSame(show, AlpsPreviewDriver.GetShow(director), "The clip given another sequence.");
            show = AlpsPreviewDriver.GetShow(director);

            AlpsShowTrack.Find(director).muted = true;
            RebuildGraph(director);
            Assert.IsFalse(AlpsPreviewDriver.GetShow(director).HasNotes, "The show track muted.");
        }

        [Test]
        public void AnEditOrAnUndo_CompilesAgainWithoutARebuiltGraph()
        {
            var stage = Container("Stage", 1);
            var director = Show("Show", stage, out var sequence, out _);
            Preview(director);
            var show = AlpsPreviewDriver.GetShow(director);

            // An edit of a value keeps every size of the sequence, so it is the mark that tells.
            sequence.notes.Single(n => n.kind == AlpsEffectKind.Brightness).effect.level = new AlpsSpreadValue(40f);
            AlpsPreviewDriver.MarkDirty();
            Preview(director, 1.1);
            Assert.AreNotSame(show, AlpsPreviewDriver.GetShow(director), "An edit marks the preview dirty.");
            show = AlpsPreviewDriver.GetShow(director);

            var asset = AlpsShowTrack.FindClipAsset(director);
            Undo.RecordObject(asset, "Level");
            asset.sequence.notes.Single(n => n.kind == AlpsEffectKind.Brightness).effect.level = new AlpsSpreadValue(70f);
            Undo.IncrementCurrentGroup();
            var revision = AlpsPreviewDriver.Revision;
            Undo.PerformUndo();
            Assert.Greater(AlpsPreviewDriver.Revision, revision, "An undo marks the preview dirty.");
            Preview(director, 1.2);
            Assert.AreNotSame(show, AlpsPreviewDriver.GetShow(director));
            Undo.ClearAll();
        }
    }
}
