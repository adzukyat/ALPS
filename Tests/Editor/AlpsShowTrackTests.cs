using System.Collections.Generic;
using System.IO;
using System.Linq;
using AdzukiSoft.ALPS.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// The show track and its one clip: finding them, the clip that counts, the clip's length,
    /// a sequence saved and loaded again with every effect kind, and targets resolved through
    /// the director.
    /// </summary>
    public class AlpsShowTrackTests
    {
        private const string Folder = "Assets/AlpsTestFixtures";
        private const string SavedPath = Folder + "/ShowTrackRoundTrip.playable";
        private const string LoadedPath = Folder + "/ShowTrackRoundTripCopy.playable";

        private readonly List<Object> _created = new List<Object>();

        [SetUp]
        public void OpenScene()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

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
            AssetDatabase.DeleteAsset(SavedPath);
            AssetDatabase.DeleteAsset(LoadedPath);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [Test]
        public void CreateIn_AddsATrackWithItsOneClip()
        {
            var timeline = NewTimeline();
            timeline.CreateTrack<AnimationTrack>(null, "Animation");
            var group = timeline.CreateTrack<GroupTrack>(null, "Group");

            var track = AlpsShowTrack.CreateIn(timeline);

            Assert.AreSame(track, AlpsShowTrack.Find(timeline));
            Assert.AreEqual(AlpsShowTrack.DefaultName, track.name);
            var clip = track.ShowClip;
            Assert.NotNull(clip);
            Assert.AreEqual(0.0, clip.start);
            Assert.AreEqual(2.0, clip.duration, 1e-9, "One bar at 120.");
            Assert.AreSame(clip.asset, track.ShowClipAsset);
            Assert.AreSame(track.ShowClipAsset.sequence, track.Sequence);
            Assert.AreEqual(ClipCaps.None, track.ShowClipAsset.clipCaps);
            Assert.IsFalse(track.HasExtraClips);

            var nested = timeline.CreateTrack<AlpsShowTrack>(group, "Nested");
            CollectionAssert.AreEqual(new[] { nested, track }, AlpsShowTrack.FindAll(timeline), "The group comes before the show track.");
            Assert.AreSame(nested, AlpsShowTrack.Find(timeline), "The first one walked depth first is the show.");
        }

        [Test]
        public void TheShowTrack_ComesFromTheDirectorsTimeline()
        {
            var timeline = NewTimeline();
            var track = AlpsShowTrack.CreateIn(timeline);
            var director = NewDirector(timeline);

            Assert.AreSame(track, AlpsShowTrack.Find(director));
            Assert.AreSame(track.ShowClip, AlpsShowTrack.FindClip(director));
            Assert.AreSame(track.ShowClipAsset, AlpsShowTrack.FindClipAsset(director));
            Assert.AreSame(track.Sequence, AlpsShowTrack.FindSequence(director));

            var clip = track.ShowClip;
            clip.start = 1.5;
            director.time = 4.0;
            Assert.AreEqual(2.5, AlpsShowTrack.SequenceSeconds(director, clip), 1e-9);
            director.time = 0.5;
            Assert.AreEqual(-1.0, AlpsShowTrack.SequenceSeconds(director, clip), 1e-9, "Before the clip the time is negative.");

            Assert.IsNull(AlpsShowTrack.Find((PlayableDirector)null));
            Assert.IsNull(AlpsShowTrack.Find(NewTimeline()));
        }

        [Test]
        public void TheClipThatStartsFirst_Counts()
        {
            var timeline = NewTimeline();
            var track = AlpsShowTrack.CreateIn(timeline);
            var first = track.ShowClip;
            first.start = 4.0;

            var earlier = track.CreateClip<AlpsShowClip>();
            earlier.start = 1.0;

            Assert.AreSame(earlier, track.ShowClip);
            Assert.AreSame(earlier.asset, track.ShowClipAsset);
            Assert.IsTrue(track.HasExtraClips);
        }

        [Test]
        public void FitDuration_FollowsTheLastNote()
        {
            var timeline = NewTimeline();
            var track = AlpsShowTrack.CreateIn(timeline);
            var clip = track.ShowClip;
            var sequence = track.Sequence;
            sequence.AddNote(sequence.AddTrack(), AlpsEffectKind.Brightness, 0f, 16f);

            Assert.IsTrue(AlpsShowTrack.FitDuration(clip));
            Assert.AreEqual(8.0, clip.duration, 1e-9);
            Assert.IsFalse(AlpsShowTrack.FitDuration(clip), "Nothing changed the second time.");
            Assert.AreEqual(8.0, track.ShowClipAsset.duration, 1e-9, "A new clip takes the sequence's length.");
        }

        [Test]
        public void ASavedShow_LoadsBackWithEveryEffectKind()
        {
            if (!AssetDatabase.IsValidFolder(Folder))
            {
                AssetDatabase.CreateFolder("Assets", Folder.Substring("Assets/".Length));
            }

            AssetDatabase.DeleteAsset(SavedPath);
            AssetDatabase.DeleteAsset(LoadedPath);
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, SavedPath);
            var track = AlpsShowTrack.CreateIn(timeline);
            var asset = track.ShowClipAsset;
            asset.sequence = AlpsSequenceModelTests.Filled();
            var audio = AnyAudioClip();
            asset.sequence.referenceAudio = audio;
            var expected = AlpsSequenceModelTests.Json(asset.sequence);
            EditorUtility.SetDirty(asset);
            EditorUtility.SetDirty(timeline);
            AssetDatabase.SaveAssets();

            // A copy of the file imports as a new asset, so what loads is what the file holds.
            var root = Path.GetDirectoryName(Application.dataPath);
            File.Copy(Path.Combine(root, SavedPath), Path.Combine(root, LoadedPath), true);
            AssetDatabase.ImportAsset(LoadedPath, ImportAssetOptions.ForceSynchronousImport);
            var loaded = AssetDatabase.LoadAssetAtPath<TimelineAsset>(LoadedPath);
            Assert.NotNull(loaded);
            Assert.AreNotSame(timeline, loaded);

            var loadedTrack = AlpsShowTrack.Find(loaded);
            Assert.NotNull(loadedTrack, "The show track loads.");
            var sequence = loadedTrack.Sequence;
            Assert.NotNull(sequence, "Its clip and sequence load.");
            Assert.AreEqual(expected, AlpsSequenceModelTests.Json(sequence));

            var kinds = sequence.notes.Select(note => note.kind).Distinct().OrderBy(kind => kind).ToArray();
            CollectionAssert.AreEqual(System.Enum.GetValues(typeof(AlpsEffectKind)), kinds, "Every effect kind is in the file.");
            Assert.AreEqual(new PropertyName("alps-test-stage"), sequence.tracks[0].target.exposedName);
            var gradient = sequence.notes[0].effect.colors[1];
            Assert.IsTrue(gradient.isGradient);
            var end = gradient.gradient.Evaluate(1f);
            Assert.AreEqual(0f, end.r, 1e-3f);
            Assert.AreEqual(1f, end.b, 1e-3f);
            Assert.AreEqual(0.5f, end.a, 1e-3f);
            Assert.AreEqual(AlpsMoveMotion.Swing, sequence.notes[0].effect.moveMotion);
            Assert.AreEqual(AlpsSpreadMode.OddEven, sequence.notes[0].effect.tilt.mode);
            Assert.AreEqual(2, sequence.tempoChanges.Count);
            Assert.AreEqual(70f, sequence.tempoChanges[1].bpm);
            Assert.AreSame(audio, sequence.referenceAudio);
        }

        [Test]
        public void ATarget_IsResolvedThroughTheDirector()
        {
            var timeline = NewTimeline();
            var track = AlpsShowTrack.CreateIn(timeline);
            var director = NewDirector(timeline);
            var sequence = track.Sequence;
            var stage = sequence.AddTrack(AlpsEffectKind.Move);
            var container = new GameObject("Stage").AddComponent<AlpsContainer>();

            Assert.IsNull(AlpsShowTrack.ResolveTarget(director, stage), "A new track has no target.");

            AlpsShowTrack.SetTarget(director, sequence, stage, container);
            Assert.IsFalse(PropertyName.IsNullOrEmpty(stage.target.exposedName), "The track got a name.");
            Assert.AreSame(container, AlpsShowTrack.ResolveTarget(director, stage));
            Assert.AreSame(container, stage.Resolve(director));

            // A copy shares the name, and so the target, until it is given one of its own.
            var copy = new AlpsSequenceTrack(stage) { id = sequence.NewId() };
            sequence.tracks.Add(copy);
            Assert.AreSame(container, AlpsShowTrack.ResolveTarget(director, copy));
            var solo = new GameObject("Solo").AddComponent<AlpsContainer>();
            AlpsShowTrack.SetTarget(director, sequence, copy, solo);
            Assert.AreNotEqual(stage.target.exposedName, copy.target.exposedName);
            Assert.AreSame(solo, AlpsShowTrack.ResolveTarget(director, copy));
            Assert.AreSame(container, AlpsShowTrack.ResolveTarget(director, stage), "The original keeps its target.");

            var name = stage.target.exposedName;
            AlpsShowTrack.SetTarget(director, sequence, stage, container);
            Assert.AreEqual(name, stage.target.exposedName, "A name of its own is kept.");

            AlpsShowTrack.SetTarget(director, sequence, stage, null);
            Assert.IsNull(AlpsShowTrack.ResolveTarget(director, stage));

            var other = NewDirector(timeline);
            Assert.IsNull(AlpsShowTrack.ResolveTarget(other, copy), "Another director resolves its own targets.");
        }

        [Test]
        public void GatherProperties_RegistersEveryFixtureOnce()
        {
            var timeline = NewTimeline();
            var track = AlpsShowTrack.CreateIn(timeline);
            var director = NewDirector(timeline);
            var sequence = track.Sequence;

            var containerObject = AlpsCreateMenu.CreateContainer(null);
            var par = AlpsCreateMenu.CreateFixture(AlpsCreateMenu.ParLight, containerObject);
            var fixture = par.GetComponent<AlpsFixture>();
            AlpsShowTrack.SetTarget(director, sequence, sequence.AddTrack(), containerObject.GetComponent<AlpsContainer>());
            AlpsShowTrack.SetTarget(director, sequence, sequence.AddTrack(), fixture);
            sequence.AddTrack();

            var expected = new CountingCollector();
            fixture.GatherPreviewProperties(expected);
            var collector = new CountingCollector();
            track.GatherProperties(director, collector);

            Assert.Greater(expected.Registered.Count, 0);
            CollectionAssert.AreEqual(expected.Registered, collector.Registered,
                "The fixture of both tracks is registered once, and the track with no target adds nothing.");
        }

        private TimelineAsset NewTimeline()
        {
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            _created.Add(timeline);
            return timeline;
        }

        private static PlayableDirector NewDirector(TimelineAsset timeline)
        {
            var director = new GameObject("Director").AddComponent<PlayableDirector>();
            director.playOnAwake = false;
            director.playableAsset = timeline;
            return director;
        }

        private static AudioClip AnyAudioClip()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:AudioClip"))
            {
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath(guid));
                if (clip != null)
                {
                    return clip;
                }
            }

            return null;
        }

        private sealed class CountingCollector : IPropertyCollector
        {
            public readonly List<(Component, string)> Registered = new List<(Component, string)>();

            public void AddFromName(Component component, string name) { Registered.Add((component, name)); }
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
    }
}
