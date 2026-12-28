using System.Collections.Generic;
using AdzukiSoft.ALPS.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;
using AdzukiSoft.ALPS.Vrsl;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// The gobo's projection switch, which VRSL cannot take from DMX: how it composes on the
    /// CPU (<see cref="AlpsProjection"/>) the way the evaluator composes the gobo, lanes in
    /// track order and lag holding a fixture on what was before, and the Animation Tracks a
    /// build keys it into (<see cref="AlpsProjectionTracks"/>). At 60 bpm a beat is a second.
    /// </summary>
    public class AlpsProjectionTests
    {
        private const float Bpm = 60f;
        private const string Folder = "Assets/AlpsTestFixtures";
        private const string TimelinePath = Folder + "/ProjectionTracks.playable";
        private const string MoverPrefab = "Packages/me.adzuki.live-performance-system/Runtime/VRSL/Prefabs/DMX/Horizontal Mode/VRSL-DMX-Mover-Spotlight-H-13CH.prefab";

        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void CleanUp()
        {
            foreach (var created in _created)
            {
                if (created != null)
                {
                    Object.DestroyImmediate(created);
                }
            }

            _created.Clear();
            AssetDatabase.DeleteAsset(TimelinePath);
        }

        [Test]
        public void OffNote_HidesOnlyWhileItPlays()
        {
            var sequence = AlpsTestShows.Sequence(Bpm);
            Gobo(sequence, false, 1f, 2f);
            var show = AlpsTestShows.Compile(sequence, 1);

            Assert.IsTrue(AlpsProjection.IsLit(show, 0, 0.5f));
            Assert.IsFalse(AlpsProjection.IsLit(show, 0, 2f));
            Assert.IsTrue(AlpsProjection.IsLit(show, 0, 3.5f));

            var switches = AlpsProjection.Switches(show, 0, out var litAtStart);
            Assert.IsTrue(litAtStart);
            CollectionAssert.AreEqual(new[] { 1f, 3f }, switches);

            // The switches are on the director's Timeline, where the show clip starts.
            show.sequenceStart = 2.0;
            CollectionAssert.AreEqual(new[] { 3f, 5f }, AlpsProjection.Switches(show, 0, out _));
        }

        [Test]
        public void SwitchesFollowTheTempo()
        {
            var sequence = AlpsTestShows.Sequence(120f);
            sequence.firstBeatSeconds = 0.5f;
            Gobo(sequence, false, 2f, 2f);
            var show = AlpsTestShows.Compile(sequence, 1);

            CollectionAssert.AreEqual(new[] { 1.5f, 2.5f }, AlpsProjection.Switches(show, 0, out var litAtStart), "Beats 2 and 4 at 120 bpm from half a second on.");
            Assert.IsTrue(litAtStart);
        }

        [Test]
        public void LaterTrackGobo_ShowsItAgain()
        {
            var sequence = AlpsTestShows.Sequence(Bpm);
            Gobo(sequence, false, 0f, 4f, sequence.AddTrack());
            Gobo(sequence, true, 1f, 1f, sequence.AddTrack());
            var show = AlpsTestShows.Compile(sequence, 1);

            var switches = AlpsProjection.Switches(show, 0, out var litAtStart);
            Assert.IsFalse(litAtStart);
            CollectionAssert.AreEqual(new[] { 1f, 2f, 4f }, switches);
        }

        [Test]
        public void LaterTrackWithoutGobo_LeavesItOff()
        {
            var sequence = AlpsTestShows.Sequence(Bpm);
            Gobo(sequence, false, 0f, 4f, sequence.AddTrack());
            AlpsTestShows.Brightness(sequence, 100f, 1f, 1f, sequence.AddTrack());
            var show = AlpsTestShows.Compile(sequence, 1);

            Assert.IsFalse(AlpsProjection.IsLit(show, 0, 1.5f));
        }

        [Test]
        public void Lag_SwitchesEachFixtureWhenItReachesTheNote()
        {
            var sequence = AlpsTestShows.Sequence(Bpm);
            Gobo(sequence, false, 1f, 3f).lag = 1f;
            var show = AlpsTestShows.Compile(sequence, 2);

            CollectionAssert.AreEqual(new[] { 1f, 4f }, AlpsProjection.Switches(show, 0, out _));
            CollectionAssert.AreEqual(new[] { 2f, 4f }, AlpsProjection.Switches(show, 1, out _), "A beat later.");
        }

        [Test]
        public void Lag_HoldsAFixtureOnTheNoteBefore()
        {
            // Right up against the note before, a fixture the lag holds back keeps it.
            var sequence = AlpsTestShows.Sequence(Bpm);
            Gobo(sequence, false, 0f, 2f);
            Gobo(sequence, true, 2f, 2f).lag = 1f;
            var show = AlpsTestShows.Compile(sequence, 2);

            CollectionAssert.AreEqual(new[] { 2f }, AlpsProjection.Switches(show, 0, out var first));
            CollectionAssert.AreEqual(new[] { 3f }, AlpsProjection.Switches(show, 1, out var second));
            Assert.IsFalse(first);
            Assert.IsFalse(second);

            // With a gap before it, it keeps the note before as it ended where nothing is above.
            var gap = AlpsTestShows.Sequence(Bpm);
            Gobo(gap, false, 0f, 1f);
            Gobo(gap, true, 2f, 2f).lag = 1f;
            show = AlpsTestShows.Compile(gap, 2);
            Assert.IsTrue(AlpsProjection.IsLit(show, 1, 1.5f), "Between the notes nothing hides it.");
            Assert.IsFalse(AlpsProjection.IsLit(show, 1, 2.5f), "Held back, it is the note before as it ended.");
            Assert.IsTrue(AlpsProjection.IsLit(show, 0, 2.5f));
        }

        [Test]
        public void ShowWithoutOffGobo_AddsNoTracks()
        {
            var sequence = AlpsTestShows.Sequence(Bpm);
            Gobo(sequence, true, 0f, 4f);
            var show = AlpsTestShows.Compile(sequence, 1);
            var timeline = CreateTimeline();

            AlpsProjectionTracks.Write(timeline, show);

            foreach (var track in timeline.GetOutputTracks())
            {
                Assert.IsNotInstanceOf<AnimationTrack>(track);
            }
        }

        [Test]
        public void VrslFixture_FindsItsProjectionAndHidesItInThePreview()
        {
            var fixture = CreateFixture(CreateRig(), "Mover");
            var projection = Projection(fixture);
            Assert.AreEqual(1, projection.Count, "The stock mover has one projection renderer.");
            StringAssert.EndsWith("/Projection", projection[0].sharedMaterial.shader.name);

            var frame = new float[AlpsShowLayout.FrameStride];
            fixture.CaptureDefault(frame, 0);
            fixture.SetPreviewProjection(false);
            Assert.IsTrue(projection[0].forceRenderingOff, "The preview hides the projection.");
            Assert.IsTrue(projection[0].enabled, "Through what a scene does not save.");

            fixture.RestoreAuthored(frame, 0);
            Assert.IsFalse(projection[0].forceRenderingOff);
            Assert.IsTrue(projection[0].enabled);
        }

        [Test]
        public void Build_KeysTheSwitchesAndBindsAnAnimatorAboveTheFixtures()
        {
            var sequence = AlpsTestShows.Sequence(Bpm);
            Gobo(sequence, false, 1f, 2f);
            var show = AlpsTestShows.Compile(sequence, 2);
            var rig = CreateRig();
            var first = CreateFixture(rig, "Left");
            var second = CreateFixture(rig, "Right");
            show.fixtures.Add(first);
            show.fixtures.Add(second);
            var timeline = CreateTimeline();

            AlpsProjectionTracks.Write(timeline, show);

            AnimationTrack projectionTrack = null;
            foreach (var track in timeline.GetOutputTracks())
            {
                if (track.name == AlpsProjectionTracks.TrackName(0))
                {
                    projectionTrack = track as AnimationTrack;
                }
            }

            Assert.NotNull(projectionTrack, "The build timeline has no projection track.");
            var clip = ((AnimationPlayableAsset)new List<TimelineClip>(projectionTrack.GetClips())[0].asset).clip;
            var bindings = AnimationUtility.GetCurveBindings(clip);
            Assert.AreEqual(2, bindings.Length);
            foreach (var binding in bindings)
            {
                Assert.AreEqual("m_Enabled", binding.propertyName);
                Assert.AreEqual(typeof(MeshRenderer), binding.type);
                var curve = AnimationUtility.GetEditorCurve(clip, binding);
                Assert.AreEqual(1f, curve.Evaluate(0.5f));
                Assert.AreEqual(0f, curve.Evaluate(2f));
                Assert.AreEqual(1f, curve.Evaluate(3.5f));
            }

            CollectionAssert.AreEquivalent(
                new[]
                {
                    AnimationUtility.CalculateTransformPath(Projection(first)[0].transform, rig.transform),
                    AnimationUtility.CalculateTransformPath(Projection(second)[0].transform, rig.transform),
                },
                new[] { bindings[0].path, bindings[1].path });

            var director = new GameObject("Director").AddComponent<PlayableDirector>();
            _created.Add(director.gameObject);
            director.playableAsset = timeline;
            var errors = new List<string>();
            AlpsProjectionTracks.Bind(director, timeline, show, errors);

            Assert.IsEmpty(errors, string.Join("\n", errors));
            var animator = rig.GetComponent<Animator>();
            Assert.NotNull(animator, "The rig above both fixtures should carry the Animator.");
            Assert.AreSame(animator, director.GetGenericBinding(projectionTrack));
        }

        [Test]
        public void Build_ADirectorSharingTheTimelineOnOtherFixtures_IsAnError()
        {
            // Directors sharing a timeline share its build copy, keyed for the first of them.
            var sequence = AlpsTestShows.Sequence(Bpm);
            Gobo(sequence, false, 1f, 2f);
            var timeline = CreateTimeline();
            var keyed = AlpsTestShows.Compile(sequence, 2);
            var rig = CreateRig();
            keyed.fixtures.Add(CreateFixture(rig, "Left"));
            keyed.fixtures.Add(CreateFixture(rig, "Right"));
            AlpsProjectionTracks.Write(timeline, keyed);

            AlpsCompiledShow OnRig(AlpsSequence played, string name, params string[] fixtures)
            {
                var show = AlpsTestShows.Compile(played, fixtures.Length);
                var other = new GameObject(name);
                _created.Add(other);
                foreach (var fixture in fixtures)
                {
                    show.fixtures.Add(CreateFixture(other, fixture));
                }

                return show;
            }

            var director = new GameObject("Director").AddComponent<PlayableDirector>();
            _created.Add(director.gameObject);
            director.playableAsset = timeline;
            var errors = new List<string>();
            AlpsProjectionTracks.Bind(director, timeline, OnRig(sequence, "Copy", "Left", "Right"), errors);
            Assert.IsEmpty(errors, "A rig laid out the same way follows the same tracks.");

            AlpsProjectionTracks.Bind(director, timeline, OnRig(sequence, "Other", "Left", "Middle"), errors);
            Assert.AreEqual(1, errors.Count, "One anchor each, but the tracks switch a fixture this rig does not have.");

            var later = AlpsTestShows.Sequence(Bpm);
            Gobo(later, false, 2f, 2f);
            errors.Clear();
            AlpsProjectionTracks.Bind(director, timeline, OnRig(later, "Third", "Left", "Right"), errors);
            Assert.AreEqual(1, errors.Count, "Or switches them at other times.");
        }

        /// <summary>A gobo note that shows the projection or, with <paramref name="projection"/> off, hides it.</summary>
        private static AlpsNote Gobo(AlpsSequence sequence, bool projection, float start, float length, AlpsSequenceTrack track = null)
        {
            var note = AlpsTestShows.Note(sequence, AlpsEffectKind.Gobo, start, length, track);
            note.effect.goboProjectionOff = !projection;
            return note;
        }

        private GameObject CreateRig()
        {
            var rig = new GameObject("Rig");
            _created.Add(rig);
            return rig;
        }

        private static AlpsVRSLFixture CreateFixture(GameObject rig, string name)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(MoverPrefab);
            Assert.NotNull(prefab, MoverPrefab);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.name = name;
            instance.transform.SetParent(rig.transform, false);
            var fixture = instance.AddComponent<AlpsVRSLFixture>();
            fixture.target = instance.GetComponentInChildren<VRStageLighting_DMX_Static>();
            return fixture;
        }

        private static List<Renderer> Projection(AlpsFixture fixture)
        {
            var renderers = new List<Renderer>();
            fixture.CollectProjectionRenderers(renderers);
            return renderers;
        }

        private static TimelineAsset CreateTimeline()
        {
            if (!AssetDatabase.IsValidFolder(Folder))
            {
                AssetDatabase.CreateFolder("Assets", Folder.Substring("Assets/".Length));
            }

            AssetDatabase.DeleteAsset(TimelinePath);
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, TimelinePath);
            timeline.durationMode = TimelineAsset.DurationMode.FixedLength;
            timeline.fixedDuration = 8.0;
            return timeline;
        }
    }
}
