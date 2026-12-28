using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AdzukiSoft.ALPS.Editor;
using NUnit.Framework;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Playables;
using UnityEngine.Timeline;
using VRC.Udon;
using VRC.Udon.Common;
using static AdzukiSoft.ALPS.Tests.AlpsPreviewSmokeFixtureBuilder;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// Level 3 evaluates the real PreviewSmoke timeline in edit mode. Level 4 applies the
    /// show the way a build does and checks the Udon player reproduces the preview. Both
    /// evaluate on the GPU, so these need a graphics device.
    /// </summary>
    public class AlpsPreviewSmokeTests
    {
        private const float Tolerance = 0.0005f;

        [SetUp]
        public void RequireGraphics()
        {
            AlpsGpuShow.RequireGraphics();
        }

        [TearDown]
        public void CloseScene()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [Test]
        public void Level3_PreviewDrivesTheVrslFixtures()
        {
            var context = OpenFreshScene();
            var authored = context.Fixtures.Select(FixtureState.Capture).ToArray();
            var states = context.Sample(BaseTime);
            var frames = context.Frames();
            var diagnostics = string.Join("\n", states.Select(s => s.ToString()));

            for (var i = 0; i < states.Length; i++)
            {
                var state = states[i];
                float Channel(int channel) => frames[i * AlpsShowLayout.FrameStride + channel];
                Assert.IsTrue(state.EnableDmx, "The fixture reads the DMX grid.\n" + diagnostics);
                Assert.AreEqual(13 * i + 1, state.DmxChannel, "Each fixture has a row of its own.\n" + diagnostics);
                Assert.IsFalse(state.EnableStrobe, diagnostics);
                Assert.AreEqual(Pan + PanSpread * i, Channel(AlpsShowLayout.FramePan), Tolerance, "Pan spread adds per fixture.");
                Assert.AreEqual(Tilt, Channel(AlpsShowLayout.FrameTilt), Tolerance);
                Assert.AreEqual(BaseBrightness, Channel(AlpsShowLayout.FrameBrightness), Tolerance);
                Assert.AreEqual(Tint.r, Channel(AlpsShowLayout.FrameRed), Tolerance);
                Assert.AreEqual(Tint.g, Channel(AlpsShowLayout.FrameGreen), Tolerance);
                Assert.AreEqual(Tint.b, Channel(AlpsShowLayout.FrameBlue), Tolerance);
                Assert.AreEqual(ConeWidth, Channel(AlpsShowLayout.FrameConeWidth), Tolerance);
                var length = Mathf.InverseLerp(AlpsShowPlayer.VrslMinConeLength, AlpsShowPlayer.VrslMaxConeLength, authored[i].ConeLength) * AlpsShowPlayer.ModelConeLengthLimit;
                Assert.AreEqual(length, Channel(AlpsShowLayout.FrameConeLength), Tolerance, "No note sets the cone's length, so it keeps the fixture's.");
                Assert.AreEqual(Gobo, Channel(AlpsShowLayout.FrameGobo), Tolerance);

                // VRSL takes the DMX setup in its property block; what the scene saves stays.
                var fields = FixtureState.Capture(context.Fixtures[i]);
                Assert.AreEqual(authored[i].ToString(), fields.ToString(), "The fixture's fields stay as they were authored.");
            }
        }

        [Test]
        public void Level3_LaterTrackOverridesOnlyItsOwnChannels()
        {
            var context = OpenFreshScene();
            context.Sample(AccentTime);
            var frames = context.Frames();

            Assert.AreEqual(AccentBrightness, frames[AlpsShowLayout.FrameBrightness], Tolerance, "The accent track sets brightness.");
            Assert.AreEqual(Tint.b, frames[AlpsShowLayout.FrameBlue], Tolerance, "Color still comes from the base track.");
        }

        [Test]
        public void Level3_TrackBoundToOneFixtureDrivesItAlone()
        {
            var context = OpenFreshScene();
            var single = context.Fixtures[1].GetComponent<AlpsFixture>();
            var sequence = AlpsShowTrack.FindSequence(context.Director);
            foreach (var track in sequence.tracks)
            {
                AlpsShowTrack.SetTarget(context.Director, sequence, track, single);
            }

            AlpsPreviewDriver.MarkDirty();
            context.Director.RebuildGraph();

            var show = AlpsShowCompiler.Compile(context.Director);
            Assert.IsEmpty(show.warnings, string.Join("\n", show.warnings));
            CollectionAssert.AreEqual(new[] { single }, show.fixtures);

            // Alone, it is the first fixture of its track, so the spread adds nothing.
            var states = context.Sample(BaseTime);
            Assert.AreEqual(Pan, context.Frames()[AlpsShowLayout.FramePan], Tolerance);
            Assert.AreEqual(1, states[1].DmxChannel, "The show's only fixture takes the first row.");
            Assert.AreEqual(0f, states[0].Intensity, Tolerance, "A fixture outside the binding is not driven.");
        }

        [Test]
        public void Level3_NoteEditsReachThePreviewWithoutRebuildingTheGraph()
        {
            var context = OpenFreshScene();
            context.Sample(BaseTime);

            var sequence = AlpsShowTrack.FindSequence(context.Director);
            var note = sequence.notes.First(n => n.kind == AlpsEffectKind.Brightness && n.track == sequence.tracks[0].id);
            var level = note.effect.level.value;
            note.effect.level = new AlpsSpreadValue(12f);
            try
            {
                // An edit only marks the show dirty, many times while dragging, and the next
                // frame compiles it once.
                for (var i = 0; i < 5; i++)
                {
                    AlpsPreviewDriver.MarkDirty();
                }

                context.Sample(BaseTime);
                Assert.AreEqual(12f, context.Frames()[AlpsShowLayout.FrameBrightness], Tolerance);
            }
            finally
            {
                note.effect.level = new AlpsSpreadValue(level);
                AlpsPreviewDriver.MarkDirty();
            }
        }

        [Test]
        public void Level3_MovingTheShowClipMovesTheSequenceWithoutRebuildingTheGraph()
        {
            var context = OpenFreshScene();
            context.Sample(AccentTime);
            Assert.AreEqual(AccentBrightness, context.Frames()[AlpsShowLayout.FrameBrightness], Tolerance);

            // Sequence time 0 is the clip's start, which the mixer reads every frame.
            var clip = AlpsShowTrack.FindClip(context.Director);
            clip.start = 0.5;
            try
            {
                context.Sample(AccentTime);
                Assert.AreEqual(BaseBrightness, context.Frames()[AlpsShowLayout.FrameBrightness], Tolerance, "The accent comes half a second later.");
                context.Sample(AccentTime + 0.5f);
                Assert.AreEqual(AccentBrightness, context.Frames()[AlpsShowLayout.FrameBrightness], Tolerance);
            }
            finally
            {
                clip.start = 0.0;
            }
        }

        [Test]
        public void Level3_StoppingTheTimelinePreviewRevertsTheFixtures()
        {
            var context = OpenFreshScene();
            var authored = context.Fixtures.Select(FixtureState.Capture).ToArray();

            // Stand in for the Timeline window: gather the track properties inside animation mode.
            var driver = ScriptableObject.CreateInstance<AnimationModeDriver>();
            var collector = new AnimationModeCollector();
            AnimationMode.StartAnimationMode(driver);
            try
            {
                foreach (var track in context.Timeline.GetOutputTracks().OfType<AlpsShowTrack>())
                {
                    track.GatherProperties(context.Director, collector);
                }

                CollectionAssert.IsEmpty(collector.Registered, "The preview changes nothing the Timeline window has to put back.");
                var drawn = context.Sample(BaseTime);
                Assert.IsTrue(drawn[0].EnableDmx, "The preview drives the fixtures.");
                Assert.AreEqual(1f, drawn[0].Intensity, Tolerance);
            }
            finally
            {
                AnimationMode.StopAnimationMode(driver);
                Object.DestroyImmediate(driver);
            }

            AlpsPreviewDriver.EndPreviewSession();
            AssertRestored(context, authored);
        }

        [Test]
        public void Level3_RebuiltGraphSetsTheSameFixturesUpAgain()
        {
            var context = OpenFreshScene();
            context.Sample(BaseTime);

            // The old graph goes away, which puts the fixtures back as they were authored (on
            // channel 1 of their own universe), and the new one plays the very same fixtures.
            context.Director.RebuildGraph();
            var after = context.Sample(BaseTime);

            Assert.Greater(after.Length, 1);
            for (var i = 0; i < after.Length; i++)
            {
                Assert.IsTrue(after[i].EnableDmx, $"Fixture {i} reads the DMX grid again.\n{after[i]}");
                Assert.AreEqual(13 * i + 1, after[i].DmxChannel, $"Fixture {i} reads its own row again.\n{after[i]}");
            }
        }

        [Test]
        public void Level3_RebuiltGraphKeepsTheAuthoredDefaults()
        {
            var context = OpenFreshScene();
            var authored = context.Fixtures.Select(FixtureState.Capture).ToArray();
            context.Sample(BaseTime);

            // Move the show clip away and rebuild, like a clip drag in the Timeline window, so
            // the time is before the sequence starts.
            var showClip = AlpsShowTrack.FindClip(context.Director);
            var start = showClip.start;
            try
            {
                showClip.start = 1.0;
                context.Director.RebuildGraph();

                context.Sample(0.5f);
                var frames = context.Frames();
                for (var i = 0; i < authored.Length; i++)
                {
                    float Channel(int channel) => frames[i * AlpsShowLayout.FrameStride + channel];
                    var diagnostics = $"authored: {authored[i]}";
                    Assert.AreEqual(-authored[i].Pan, Channel(AlpsShowLayout.FramePan), Tolerance, "Undriven channels fall back to the authored state.\n" + diagnostics);
                    Assert.AreEqual(authored[i].Tilt - AlpsShowPlayer.VrslDefaultTiltOffset, Channel(AlpsShowLayout.FrameTilt), Tolerance, diagnostics);
                    Assert.AreEqual(authored[i].Color.r, Channel(AlpsShowLayout.FrameRed), Tolerance, "Not the white the preview gave VRSL.\n" + diagnostics);
                    Assert.AreEqual(authored[i].Gobo, Channel(AlpsShowLayout.FrameGobo), Tolerance, diagnostics);
                }
            }
            finally
            {
                showClip.start = start;
            }
        }

        [Test]
        public void Level3_BrightnessAbove100CapturesAsAnSdrColor()
        {
            var fixture = OpenFreshScene().Fixtures[0];
            var frame = new float[AlpsShowLayout.FrameStride];

            // VRSL's default HDR white reads as white at 200%.
            fixture.globalIntensity = 1f;
            fixture.lightColorTint = new Color(2f, 2f, 2f, 1f);
            AlpsShowPlayer.CaptureVRSL(fixture, frame, 0);
            Assert.AreEqual(200f, frame[AlpsShowLayout.FrameBrightness], Tolerance);
            Assert.AreEqual(1f, frame[AlpsShowLayout.FrameRed], Tolerance);

            fixture.globalIntensity = 0.5f;
            fixture.lightColorTint = new Color(0.25f, 0.5f, 1f, 1f);
            AlpsShowPlayer.CaptureVRSL(fixture, frame, 0);
            Assert.AreEqual(50f, frame[AlpsShowLayout.FrameBrightness], Tolerance, "An SDR tint keeps its intensity.");
            Assert.AreEqual(0.5f, frame[AlpsShowLayout.FrameGreen], Tolerance);
        }

        [Test]
        public void Level3_ConeLengthScalesTheFixturesOwnMesh()
        {
            // No note sets the cone's length, so it is the fixture's own: half the limit.
            const float coneLength = AlpsShowPlayer.ModelConeLengthLimit / 2f;
            var context = OpenFreshScene();
            foreach (var fixture in context.Fixtures)
            {
                fixture.maxConeLength = 1.5f;
                fixture.coneLength = Mathf.Lerp(AlpsShowPlayer.VrslMinConeLength, AlpsShowPlayer.VrslMaxConeLength, 0.5f);
            }

            var states = context.Sample(BaseTime);
            var baseLength = 1.5f;
            Assert.AreEqual(baseLength, states[0].MaxConeLength, Tolerance, "The cone stretches from the mesh.");
            Assert.AreEqual(Mathf.Abs(AlpsShowPlayer.VrslMaxConeLength - 10.5f), states[0].ConeLength, Tolerance, "The fade along the cone is left open.");

            // The fine pan channel stretches the mesh by 4 per unit on top of the base length.
            var grid = (RenderTexture)Shader.GetGlobalTexture("_Udon_DMXGridRenderTexture");
            Assert.NotNull(grid, "The preview hands VRSL its grid.");
            var pixels = AlpsGpuShow.ReadBackTexture(grid);
            try
            {
                var stretch = pixels.GetPixel(3, 1).r;
                Assert.AreEqual((1.5f * coneLength / AlpsShowPlayer.ModelConeLengthLimit - baseLength) / 4f, stretch, Tolerance,
                    "A cone half the limit long is half its mesh.");
            }
            finally
            {
                Object.DestroyImmediate(pixels);
            }
        }

        private static void AssertRestored(Context context, FixtureState[] authored)
        {
            for (var i = 0; i < context.Fixtures.Length; i++)
            {
                var restored = FixtureState.Capture(context.Fixtures[i]);
                var diagnostics = $"authored: {authored[i]}\nrestored: {restored}";
                Assert.AreEqual(authored[i].EnableDmx, restored.EnableDmx, diagnostics);
                Assert.IsTrue(context.Fixtures[i].enableStrobe, "Strobe was authored on.\n" + diagnostics);
                Assert.AreEqual(authored[i].Intensity, restored.Intensity, Tolerance, diagnostics);
                Assert.AreEqual(authored[i].Pan, restored.Pan, Tolerance, diagnostics);
                Assert.AreEqual(authored[i].Color, restored.Color, diagnostics);
                Assert.AreEqual(authored[i].Gobo, restored.Gobo, diagnostics);
                Assert.IsTrue(DrawnState.IsAsAuthored(context.Fixtures[i], out var drawn), "VRSL draws it as authored again.\n" + drawn);
            }
        }

        /// <summary>Registers gathered properties with animation mode, like the Timeline window does.</summary>
        private sealed class AnimationModeCollector : IPropertyCollector
        {
            public readonly List<(Component, string)> Registered = new List<(Component, string)>();

            public void AddFromName(Component component, string name)
            {
                var property = new SerializedObject(component).FindProperty(name);
                Assert.NotNull(property, $"{component.GetType().Name} has no serialized property '{name}'.");

                string value;
                switch (property.propertyType)
                {
                    case SerializedPropertyType.Boolean:
                        value = property.boolValue ? "1" : "0";
                        break;
                    case SerializedPropertyType.Integer:
                        value = property.intValue.ToString(CultureInfo.InvariantCulture);
                        break;
                    default:
                        value = property.floatValue.ToString("R", CultureInfo.InvariantCulture);
                        break;
                }

                AnimationMode.AddPropertyModification(
                    EditorCurveBinding.FloatCurve(string.Empty, component.GetType(), name),
                    new PropertyModification { target = component, propertyPath = name, value = value },
                    false);
                Registered.Add((component, name));
            }

            public void PushActiveGameObject(GameObject gameObject) { }
            public void PopActiveGameObject() { }
            public void AddFromClip(AnimationClip clip) { }
            public void AddFromClips(IEnumerable<AnimationClip> clips) { }
            public void AddFromName<T>(string name) where T : Component { }
            public void AddFromName(string name) { }
            public void AddFromClip(GameObject obj, AnimationClip clip) { }
            public void AddFromClips(GameObject obj, IEnumerable<AnimationClip> clips) { }
            public void AddFromName<T>(GameObject obj, string name) where T : Component { }
            public void AddFromName(GameObject obj, string name) { }
            public void AddFromComponent(GameObject obj, Component component) { }
            public void AddObjectProperties(Object obj, AnimationClip clip) { }
        }

        [Test]
        public void Level4_AppliedShowMatchesThePreviewAndKeepsOtherTracks()
        {
            var context = OpenFreshScene();
            context.Sample(AccentTime);
            var preview = context.Frames();
            context.Sample(BaseTime);
            var previewBase = context.Frames();

            // Swapping the timeline out and back gives the build conversion a fresh graph.
            context.Director.playableAsset = null;
            context.Director.playableAsset = context.Timeline;

            // Entering play mode or building leaves the preview first, which puts the fixtures
            // back. Before VRSL 2.7 the DMX setup zeroes the mesh length a capture reads.
            foreach (var fixture in Object.FindObjectsOfType<AlpsFixture>())
            {
                fixture.RestoreAuthored(null, 0);
            }

            Assert.IsNull(AlpsShowSetup.FindPlayer(context.Director), "The authoring scene holds no player.");

            var sourceActivation = context.Timeline.GetRootTracks().OfType<ActivationTrack>().Single();
            var sourceAnimation = context.Timeline.GetRootTracks().OfType<AnimationTrack>().Single();
            var activationBinding = context.Director.GetGenericBinding(sourceActivation);
            var animationBinding = context.Director.GetGenericBinding(sourceAnimation);

            // A container that binds no track is authoring only as well.
            new GameObject("Container").AddComponent<AlpsContainer>();

            var errors = new List<string>();
            try
            {
                Assert.IsTrue(AlpsShowApplier.Apply(context.Director.gameObject.scene, true, errors), string.Join("\n", errors));
                var player = AlpsShowSetup.FindPlayer(context.Director);
                Assert.NotNull(player, "Applying creates the player under the director.");
                var build = context.Director.playableAsset as TimelineAsset;
                Assert.NotNull(build);
                Assert.AreNotSame(context.Timeline, build, "The director switches to the build timeline.");
                Assert.IsFalse(AlpsBuildTimeline.HasAlpsTracks(build), "ALPS tracks are replaced by the player.");
                Assert.IsTrue(AlpsBuildTimeline.HasAlpsTracks(context.Timeline), "The authoring timeline is left alone.");

                var buildActivation = build.GetRootTracks().OfType<ActivationTrack>().Single();
                var buildAnimation = build.GetRootTracks().OfType<AnimationTrack>().Single();
                Assert.AreEqual(ActivationStart, buildActivation.GetClips().Single().start, 0.0001);
                Assert.AreEqual(AnimationDuration, buildAnimation.GetClips().Single().duration, 0.0001);
                Assert.AreSame(activationBinding, context.Director.GetGenericBinding(buildActivation));
                Assert.AreSame(animationBinding, context.Director.GetGenericBinding(buildAnimation));

                Assert.IsTrue(player.gameObject.activeSelf);
                Assert.IsNull(Object.FindObjectOfType<AlpsFixture>(), "Authoring components are stripped.");
                Assert.IsNull(Object.FindObjectOfType<AlpsContainer>());

                for (var i = 0; i < context.Fixtures.Length; i++)
                {
                    Assert.AreEqual(i, player.dmxRows[i], "The scene's only show hands out the rows in order.");
                }

                void AssertMatches(float[] expected, float time)
                {
                    player.EvaluateAt(time);
                    var runtime = AlpsGpuShow.ReadFrames(player.GetCurrentFrames(), context.Fixtures.Length);
                    for (var i = 0; i < expected.Length; i++)
                    {
                        Assert.AreEqual(expected[i], runtime[i], Tolerance,
                            $"Fixture {i / AlpsShowLayout.FrameStride}, channel {i % AlpsShowLayout.FrameStride} at {time}s.");
                    }

                    for (var i = 0; i < context.Fixtures.Length; i++)
                    {
                        var state = FixtureState.Capture(context.Fixtures[i]);
                        Assert.IsTrue(state.EnableDmx, state.ToString());
                        Assert.AreEqual(13 * i + 1, state.DmxChannel, state.ToString());
                    }
                }

                // Each time draws into the other frames target, so both are checked.
                AssertMatches(preview, AccentTime);
                AssertMatches(previewBase, BaseTime);

                var programAsset = UdonSharpProgramAsset.GetProgramAssetForClass(typeof(AlpsShowPlayer));
                Assert.NotNull(programAsset, "No UdonSharp program asset was created for the player.");
                Assert.NotNull(programAsset.GetRealProgram(), "The player did not compile to Udon.");
                var backing = UdonSharpEditorUtility.GetBackingUdonBehaviour(player);
                Assert.NotNull(backing, "The player has no backing UdonBehaviour.");
                Assert.IsTrue(UdonSharpEditorUtility.IsUdonSharpBehaviour(backing));
            }
            finally
            {
                // The player's last blit left one of the generated targets active.
                RenderTexture.active = null;
                if (AssetDatabase.IsValidFolder(AlpsShowSetup.GeneratedFolder))
                {
                    AssetDatabase.DeleteAsset(AlpsShowSetup.GeneratedFolder);
                }
            }
        }

        [Test]
        public void Level4_OtherReferencesToTheTimelineFollowTheBuildCopy()
        {
            var context = OpenFreshScene();

            // Other players keep the timeline and hand it to a director of their own at run time.
            var sourceActivation = context.Timeline.GetRootTracks().OfType<ActivationTrack>().Single();
            var otherDirector = new GameObject("Other Director").AddComponent<PlayableDirector>();
            var otherBinding = new GameObject("Other Target");
            otherDirector.SetGenericBinding(sourceActivation, otherBinding);

            var reaction = new UnityEvent();
            UnityEventTools.AddObjectPersistentListener(reaction, (UnityAction<PlayableAsset>)otherDirector.Play, context.Timeline);
            var receiver = new GameObject("Receiver").AddComponent<SignalReceiver>();
            receiver.AddReaction(ScriptableObject.CreateInstance<SignalAsset>(), reaction);

            var udon = new GameObject("Udon Holder").AddComponent<UdonBehaviour>();
            udon.publicVariables.TryAddVariable(new UdonVariable<TimelineAsset>("timeline", context.Timeline));
            udon.publicVariables.TryAddVariable(new UdonVariable<PlayableAsset[]>("timelines", new PlayableAsset[] { context.Timeline, null }));

            var errors = new List<string>();
            try
            {
                Assert.IsTrue(AlpsShowApplier.Apply(context.Director.gameObject.scene, true, errors), string.Join("\n", errors));

                var build = context.Director.playableAsset as TimelineAsset;
                Assert.AreNotSame(context.Timeline, build);
                var receiverReferences = ObjectReferences(receiver);
                CollectionAssert.Contains(receiverReferences, build, "The event argument follows the build copy.");
                CollectionAssert.DoesNotContain(receiverReferences, context.Timeline);

                Assert.IsTrue(udon.publicVariables.TryGetVariableValue("timeline", out TimelineAsset udonTimeline));
                Assert.AreSame(build, udonTimeline);
                Assert.IsTrue(udon.publicVariables.TryGetVariableValue("timelines", out PlayableAsset[] udonTimelines));
                Assert.AreSame(build, udonTimelines[0]);
                Assert.IsNull(udonTimelines[1]);

                var buildActivation = build.GetRootTracks().OfType<ActivationTrack>().Single();
                Assert.AreSame(otherBinding, otherDirector.GetGenericBinding(buildActivation),
                    "A director handed the timeline later keeps its bindings.");
            }
            finally
            {
                if (AssetDatabase.IsValidFolder(AlpsShowSetup.GeneratedFolder))
                {
                    AssetDatabase.DeleteAsset(AlpsShowSetup.GeneratedFolder);
                }
            }
        }

        [Test]
        public void Level4_TheAppliedSceneReachesNothingOfTheAuthoringTimelines()
        {
            // A director keeps the bindings of every timeline it played, keyed by their tracks,
            // and a scene that names a track takes its timeline into the world with it: the
            // show clip, the sequence, the reference audio and the old lighting clips.
            var context = OpenFreshScene();
            var converted = UseConvertedCopy(context, out var audio);
            var errors = new List<string>();
            try
            {
                Assert.IsTrue(AlpsShowApplier.Apply(context.Director.gameObject.scene, true, errors), string.Join("\n", errors));
                var build = context.Director.playableAsset as TimelineAsset;
                Assert.IsFalse(AlpsBuildTimeline.HasAlpsTracks(build));
                var buildActivation = build.GetRootTracks().OfType<ActivationTrack>().Single();
                Assert.NotNull(context.Director.GetGenericBinding(buildActivation), "The build timeline keeps its bindings.");

                var roots = context.Director.gameObject.scene.GetRootGameObjects();
                var reached = EditorUtility.CollectDependencies(roots);
                var authoring = reached.Where(o => o is AlpsShowClip || o is AlpsShowTrack || o is AlpsLightingTrack || o is AlpsLightingClip
                    || o == audio || o == context.Timeline || o == converted
                    || (o is TimelineAsset timeline && AlpsBuildTimeline.HasAlpsTracks(timeline))).ToList();
                CollectionAssert.IsEmpty(authoring.Select(o => $"{o.GetType().Name} {o.name}"), "Nothing of the authoring timelines is in the scene.");
            }
            finally
            {
                AssetDatabase.DeleteAsset(ConvertedTimelinePath);
                if (AssetDatabase.IsValidFolder(AlpsShowSetup.GeneratedFolder))
                {
                    AssetDatabase.DeleteAsset(AlpsShowSetup.GeneratedFolder);
                }
            }
        }

        private static List<Object> ObjectReferences(Object target)
        {
            var result = new List<Object>();
            var property = new SerializedObject(target).GetIterator();
            while (property.Next(true))
            {
                if (property.propertyType == SerializedPropertyType.ObjectReference)
                {
                    result.Add(property.objectReferenceValue);
                }
            }

            return result;
        }

        [Test]
        public void Level4_StripsAuthoringComponentsWithoutAShow()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var rig = new GameObject("Rig");
            var child = new GameObject("Fixture");
            child.transform.SetParent(rig.transform, false);
            child.transform.localPosition = new Vector3(1f, 2f, 3f);
            child.AddComponent<AlpsVRSLFixture>();
            rig.AddComponent<AlpsContainer>();

            var errors = new List<string>();
            Assert.IsTrue(AlpsShowApplier.Apply(scene, false, errors), string.Join("\n", errors));

            Assert.IsNull(Object.FindObjectOfType<AlpsTarget>());
            Assert.AreEqual(new Vector3(1f, 2f, 3f), child.transform.localPosition, "The transforms stay as they were left.");
        }

        [Test]
        public void Level4_ValidationNeedsNoPlayer()
        {
            var context = OpenFreshScene();
            var errors = new List<string>();
            var warnings = new List<string>();

            AlpsShowApplier.Validate(context.Director.gameObject.scene, errors, warnings);

            Assert.IsEmpty(errors, string.Join("\n", errors));
        }
    }
}
