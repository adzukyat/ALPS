using System;
using System.IO;
using System.Linq;
using AdzukiSoft.ALPS.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;
using AdzukiSoft.ALPS.Vrsl;
using Object = UnityEngine.Object;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// Builds the PreviewSmoke scene and timeline: two VRSL fixtures in a container, a show
    /// track whose sequence has a base track and an accent track after it, both bound to the
    /// container, and the activation and animation tracks a build must keep. The sequence runs
    /// at 60 bpm from the start of the Timeline, so a beat is a second of the director's time.
    /// </summary>
    internal static class AlpsPreviewSmokeFixtureBuilder
    {
        public const string FolderPath = "Assets/AlpsTestFixtures";
        public const string ScenePath = FolderPath + "/PreviewSmoke.unity";
        public const string TimelinePath = FolderPath + "/PreviewSmoke.playable";

        public const float Bpm = 60f;
        public const float BaseTime = 1f;
        public const float AccentTime = 1.75f;

        public const float BaseBrightness = 70f;
        public const float AccentBrightness = 30f;
        public const float Pan = 30f;
        public const float PanSpread = 10f;
        public const float Tilt = 60f;
        public const float ConeWidth = 45f;
        public const int Gobo = 4;

        /// <summary>When the accent note starts and how long it lasts, in beats.</summary>
        public const float AccentStart = 1.5f;
        public const float AccentLength = 0.5f;
        public static readonly Color Tint = new Color(0.25f, 0.5f, 1f, 1f);

        public const double ActivationStart = 0.25;
        public const double ActivationDuration = 1.25;
        public const double AnimationStart = 0.5;
        public const double AnimationDuration = 1.0;

        [MenuItem(AlpsMainMenu.DebugRoot + "Tests/Regenerate Preview Smoke Fixture", false, AlpsMainMenu.DebugPriority)]
        public static void RegenerateAssets()
        {
            EnsureFolder(FolderPath);
            AssetDatabase.DeleteAsset(ScenePath);
            AssetDatabase.DeleteAsset(TimelinePath);

            CreateTimelineAsset();
            AssetDatabase.SaveAssets();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Opening a new scene can swap the in-memory timeline for a freshly loaded one,
            // so bind against the asset as it is on disk.
            CreateSceneObjects(AssetDatabase.LoadAssetAtPath<TimelineAsset>(TimelinePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
        }

        public static Context OpenFreshScene()
        {
            if (!HasCompleteAssets())
            {
                RegenerateAssets();
            }

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            return new Context();
        }

        private static bool HasCompleteAssets()
        {
            var timeline = AssetDatabase.LoadAssetAtPath<TimelineAsset>(TimelinePath);
            var sequence = timeline != null ? AlpsShowTrack.Find(timeline)?.Sequence : null;
            return timeline != null &&
                File.Exists(ScenePath) &&
                sequence != null &&
                sequence.tracks.Count == 2 &&
                !AlpsShowCompiler.CollectTracks(timeline).Any() &&
                timeline.GetRootTracks().OfType<ActivationTrack>().Any() &&
                timeline.GetRootTracks().OfType<AnimationTrack>().Any();
        }

        private static TimelineAsset CreateTimelineAsset()
        {
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            timeline.name = "PreviewSmoke";
            AssetDatabase.CreateAsset(timeline, TimelinePath);
            timeline.durationMode = TimelineAsset.DurationMode.FixedLength;
            timeline.fixedDuration = 2.0;

            var showTrack = AlpsShowTrack.CreateIn(timeline);
            var sequence = showTrack.Sequence;
            sequence.bpm = Bpm;
            AddBaseTrack(sequence);

            var accent = sequence.AddTrack(AlpsEffectKind.Brightness);
            accent.target.exposedName = new PropertyName(AlpsShowTrack.NewTargetName());
            AlpsTestShows.Brightness(sequence, AccentBrightness, AccentStart, AccentLength, accent);
            AlpsShowTrack.FitDuration(showTrack.ShowClip);
            EditorUtility.SetDirty(showTrack.ShowClipAsset);

            var activationTrack = timeline.CreateTrack<ActivationTrack>(null, "Activation Retained");
            var activationClip = activationTrack.CreateDefaultClip();
            activationClip.start = ActivationStart;
            activationClip.duration = ActivationDuration;

            var animationTrack = timeline.CreateTrack<AnimationTrack>(null, "Animation Retained");
            var retainedAnimation = new AnimationClip { name = "PreviewSmoke Retained AnimationClip", frameRate = 30f };
            AnimationUtility.SetEditorCurve(
                retainedAnimation,
                EditorCurveBinding.FloatCurve("", typeof(Transform), "m_LocalPosition.x"),
                AnimationCurve.Linear(0f, 0f, 1f, 1f));
            AssetDatabase.AddObjectToAsset(retainedAnimation, timeline);
            var animationClip = animationTrack.CreateClip(retainedAnimation);
            animationClip.start = AnimationStart;
            animationClip.duration = AnimationDuration;

            EditorUtility.SetDirty(timeline);
            return timeline;
        }

        /// <summary>The base track: a note of every kind over the first two beats.</summary>
        private static void AddBaseTrack(AlpsSequence sequence)
        {
            var track = sequence.AddTrack();
            track.target.exposedName = new PropertyName(AlpsShowTrack.NewTargetName());

            // The container holds two fixtures, so the last one sits a single step on.
            AlpsTestShows.Move(sequence, Pan, Tilt, 0f, 2f, track).effect.pan = AlpsSpreadValue.Spread(Pan, Pan + PanSpread);
            AlpsTestShows.Note(sequence, AlpsEffectKind.Cone, 0f, 2f, track).effect.width = new AlpsSpreadValue(ConeWidth);
            AlpsTestShows.Color(sequence, Tint, 0f, 2f, track);
            AlpsTestShows.Brightness(sequence, BaseBrightness, 0f, 2f, track);
            var gobo = AlpsTestShows.Note(sequence, AlpsEffectKind.Gobo, 0f, 2f, track).effect;
            gobo.gobos = new System.Collections.Generic.List<AlpsGoboStop> { new AlpsGoboStop(Gobo) };
            gobo.goboRotationBeats = 0f;
            gobo.goboFixtureStaggerDegrees = 0f;
        }

        private static void CreateSceneObjects(TimelineAsset timeline)
        {
            var directorObject = new GameObject("PreviewSmoke Director");
            var director = directorObject.AddComponent<PlayableDirector>();
            director.playableAsset = timeline;
            director.playOnAwake = false;
            director.timeUpdateMode = DirectorUpdateMode.Manual;
            director.extrapolationMode = DirectorWrapMode.Hold;

            var groupObject = new GameObject("PreviewSmoke Fixtures");
            var group = groupObject.AddComponent<AlpsContainer>();
            for (var i = 0; i < 2; i++)
            {
                var fixtureObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
                fixtureObject.name = "Fixture " + (i + 1);
                fixtureObject.transform.SetParent(groupObject.transform, false);
                var vrslFixture = fixtureObject.AddComponent<VRStageLighting_DMX_Static>();
                vrslFixture.objRenderers = new[] { fixtureObject.GetComponent<MeshRenderer>() };
                vrslFixture.enableDMXChannels = true;
                vrslFixture.enableStrobe = true;
                vrslFixture.globalIntensity = 0f;
                vrslFixture.lightColorTint = Color.black;
                vrslFixture.coneWidth = 0f;
                vrslFixture.coneLength = 0.5f;
                vrslFixture.selectGOBO = 1;
                var alpsFixture = fixtureObject.AddComponent<AlpsVRSLFixture>();
                alpsFixture.target = vrslFixture;
            }

            var sequence = AlpsShowTrack.Find(timeline).Sequence;
            foreach (var sequenceTrack in sequence.tracks)
            {
                director.SetReferenceValue(sequenceTrack.target.exposedName, group);
            }

            foreach (var track in timeline.GetRootTracks())
            {
                if (track is ActivationTrack)
                {
                    director.SetGenericBinding(track, new GameObject("Retained Activation Target"));
                }
                else if (track is AnimationTrack)
                {
                    director.SetGenericBinding(track, new GameObject("Retained Animation Target").AddComponent<Animator>());
                }
            }
        }

        private static void EnsureFolder(string folder)
        {
            if (!AssetDatabase.IsValidFolder(folder))
            {
                AssetDatabase.CreateFolder("Assets", folder.Substring("Assets/".Length));
            }
        }

        public const string ConvertedTimelinePath = FolderPath + "/PreviewSmokeConverted.playable";
        public const string ReferenceAudioPath = "Packages/com.vrchat.worlds/Samples/MidiPlaybackExampleScene/AudioMidiAssets/MidiDemoLoop.mp3";

        /// <summary>
        /// Points the open scene's director at a copy of the timeline that looks like a converted
        /// show in use: its show clip has a reference audio clip, and the old lighting track it was
        /// converted from is still there, bound to the container. The director keeps its bindings
        /// for the timeline it played before, as directors do. Delete the copy afterwards.
        /// </summary>
        public static TimelineAsset UseConvertedCopy(Context context, out AudioClip audio)
        {
            audio = AssetDatabase.LoadAssetAtPath<AudioClip>(ReferenceAudioPath);
            NUnit.Framework.Assert.NotNull(audio, ReferenceAudioPath);
            AssetDatabase.DeleteAsset(ConvertedTimelinePath);
            NUnit.Framework.Assert.IsTrue(AssetDatabase.CopyAsset(TimelinePath, ConvertedTimelinePath));
            var copy = AssetDatabase.LoadAssetAtPath<TimelineAsset>(ConvertedTimelinePath);
            var asset = AlpsShowTrack.Find(copy).ShowClipAsset;
            asset.sequence.referenceAudio = audio;
            EditorUtility.SetDirty(asset);
            var old = copy.CreateTrack<AlpsLightingTrack>(null, "Old Lighting");
            old.CreateClip<AlpsLightingClip>().duration = 1.0;
            EditorUtility.SetDirty(copy);
            AssetDatabase.SaveAssets();

            AdzukiSoft.ALPS.Editor.AlpsBuildTimeline.CarryBindings(context.Director, context.Timeline, copy);
            context.Director.playableAsset = copy;
            context.Director.SetGenericBinding(old, context.Group);
            return copy;
        }

        /// <summary>The objects of the open PreviewSmoke scene.</summary>
        internal sealed class Context
        {
            public readonly PlayableDirector Director;
            public readonly TimelineAsset Timeline;
            public readonly AlpsContainer Group;
            public readonly VRStageLighting_DMX_Static[] Fixtures;

            public Context()
            {
                Director = Object.FindObjectOfType<PlayableDirector>();
                Timeline = Director != null ? Director.playableAsset as TimelineAsset : null;
                Group = Object.FindObjectOfType<AlpsContainer>();
                Fixtures = Group != null
                    ? Group.Fixtures().Select(f => ((AlpsVRSLFixture)f).target).ToArray()
                    : Array.Empty<VRStageLighting_DMX_Static>();
            }

            /// <summary>What VRSL draws every fixture with at <paramref name="time"/>, as the preview sets it up.</summary>
            public DrawnState[] Sample(float time)
            {
                Director.time = time;
                Director.Evaluate();
                return Fixtures.Select(DrawnState.Capture).ToArray();
            }

            /// <summary>What the preview last drew for every fixture of the show, channel after channel.</summary>
            public float[] Frames()
            {
                var frames = AlpsPreviewDriver.GetFrames(Director);
                NUnit.Framework.Assert.NotNull(frames, "The preview drew no frames.");
                return AlpsGpuShow.ReadFrames(frames, AlpsPreviewDriver.GetShow(Director).FixtureCount);
            }
        }

        internal readonly struct FixtureState
        {
            public readonly bool EnableDmx;
            public readonly bool EnableStrobe;
            public readonly int DmxChannel;
            public readonly float Pan;
            public readonly float Tilt;
            public readonly float Intensity;
            public readonly Color Color;
            public readonly float ConeWidth;
            public readonly float ConeLength;
            public readonly float MaxConeLength;
            public readonly int Gobo;

            private FixtureState(VRStageLighting_DMX_Static fixture)
            {
                EnableDmx = fixture.enableDMXChannels;
                EnableStrobe = fixture.enableStrobe;
                DmxChannel = fixture.dmxChannel;
                Pan = fixture.panOffsetBlueGreen;
                Tilt = fixture.tiltOffsetBlue;
                Intensity = fixture.globalIntensity;
                Color = fixture.lightColorTint;
                ConeWidth = fixture.coneWidth;
                ConeLength = fixture.coneLength;
                MaxConeLength = fixture.maxConeLength;
                Gobo = fixture.selectGOBO;
            }

            public static FixtureState Capture(VRStageLighting_DMX_Static fixture)
            {
                return new FixtureState(fixture);
            }

            public override string ToString()
            {
                return $"dmx={EnableDmx}, channel={DmxChannel}, strobe={EnableStrobe}, pan={Pan:0.###}, tilt={Tilt:0.###}, intensity={Intensity:0.###}, color={Color}, coneWidth={ConeWidth:0.###}, coneLength={ConeLength:0.###}, maxConeLength={MaxConeLength:0.###}, gobo={Gobo}";
            }
        }

        /// <summary>
        /// What VRSL draws a fixture with: the property block its script builds from its fields,
        /// which is where the preview puts the DMX setup while the fields stay as authored.
        /// </summary>
        internal readonly struct DrawnState
        {
            public readonly bool EnableDmx;
            public readonly bool EnableStrobe;
            /// <summary>The absolute channel VRSL reads the fixture's first from.</summary>
            public readonly int DmxChannel;
            public readonly bool NineUniverses;
            public readonly float Intensity;
            public readonly Color Color;
            /// <summary>VRSL's distance of the cone's length from its middle, |coneLength - 10.5|.</summary>
            public readonly float ConeLength;
            public readonly float MaxConeLength;

            private DrawnState(MaterialPropertyBlock block)
            {
                EnableDmx = block.GetInt("_EnableDMX") == 1;
                EnableStrobe = block.GetInt("_EnableStrobe") == 1;
                DmxChannel = block.GetInt("_DMXChannel");
                NineUniverses = block.GetInt("_NineUniverseMode") == 1;
                Intensity = block.GetFloat("_GlobalIntensity");
                Color = block.GetColor("_Emission");
                ConeLength = block.GetFloat("_ConeLength");
                MaxConeLength = block.GetFloat("_MaxConeLength");
            }

            public static DrawnState Capture(VRStageLighting_DMX_Static fixture)
            {
                var block = new MaterialPropertyBlock();
                fixture.objRenderers[0].GetPropertyBlock(block);
                return new DrawnState(block);
            }

            /// <summary>
            /// Whether VRSL draws <paramref name="fixture"/> the way its fields say, which is how
            /// a fixture the preview put back looks: out of DMX mode unless it was authored in it,
            /// on its own channel, with its own tint and intensity.
            /// </summary>
            public static bool IsAsAuthored(VRStageLighting_DMX_Static fixture, out string diagnostics)
            {
                var drawn = Capture(fixture);
                var channel = fixture.dmxChannel + (fixture.dmxUniverse - 1) * 520;
                diagnostics = $"drawn: {drawn}\nfields: dmx={fixture.enableDMXChannels}, channel={channel}, intensity={fixture.globalIntensity}, color={fixture.lightColorTint}";
                return drawn.EnableDmx == fixture.enableDMXChannels && drawn.EnableStrobe == fixture.enableStrobe
                    && (fixture.useLegacySectorMode || drawn.DmxChannel == channel) && drawn.NineUniverses == fixture.nineUniverseMode
                    && Mathf.Approximately(drawn.Intensity, fixture.globalIntensity)
                    && Mathf.Approximately(drawn.MaxConeLength, fixture.maxConeLength);
            }

            public override string ToString()
            {
                return $"dmx={EnableDmx}, channel={DmxChannel}, strobe={EnableStrobe}, nine universes={NineUniverses}, intensity={Intensity:0.###}, color={Color}, coneLength={ConeLength:0.###}, maxConeLength={MaxConeLength:0.###}";
            }
        }
    }
}
