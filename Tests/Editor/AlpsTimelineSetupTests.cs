using System.Collections.Generic;
using System.Linq;
using AdzukiSoft.ALPS.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// Setting a show up from the container inspector: the Timeline asset, the director around
    /// the container and a show whose sequence has a track per container, bound and ready to play.
    /// </summary>
    public class AlpsTimelineSetupTests
    {
        private readonly List<string> _assets = new List<string>();
        private AlpsLanguage _language;
        private bool _hadFolders;

        [SetUp]
        public void OpenScene()
        {
            _hadFolders = AssetDatabase.IsValidFolder(AlpsTimelineSetup.ShowsFolder);
            _language = AlpsStrings.Language;
            AlpsStrings.Language = AlpsLanguage.English;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [TearDown]
        public void CloseScene()
        {
            AlpsStrings.Language = _language;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            foreach (var path in _assets)
            {
                AssetDatabase.DeleteAsset(path);
            }

            _assets.Clear();
            AlpsTimelineSetup.DeleteFoldersCreatedSince(_hadFolders);
        }

        /// <summary>A container named <paramref name="name"/> holding <paramref name="fixtures"/> par lights.</summary>
        private static AlpsContainer Container(string name, GameObject parent, int fixtures)
        {
            var containerObject = AlpsCreateMenu.CreateContainer(parent);
            containerObject.name = name;
            for (var i = 0; i < fixtures; i++)
            {
                AlpsCreateMenu.CreateFixture(AlpsCreateMenu.ParLight, containerObject);
            }

            return containerObject.GetComponent<AlpsContainer>();
        }

        private PlayableDirector SetUp(AlpsContainer container)
        {
            var director = AlpsTimelineSetup.SetUp(container);
            _assets.Add(AssetDatabase.GetAssetPath(director.playableAsset));
            return director;
        }

        [Test]
        public void CanSetUp_WaitsForATopContainerWithFixturesNothingPlays()
        {
            var top = Container("Setup Top", null, 0);
            Assert.IsFalse(AlpsTimelineSetup.CanSetUp(top), "Nothing to light yet.");

            AlpsCreateMenu.CreateFixture(AlpsCreateMenu.ParLight, top.gameObject);
            Assert.IsTrue(AlpsTimelineSetup.CanSetUp(top));

            var nested = Container("Setup Nested", top.gameObject, 1);
            Assert.IsFalse(AlpsTimelineSetup.CanSetUp(nested), "The container above drives it already.");

            var director = SetUp(top);
            Assert.IsFalse(AlpsTimelineSetup.CanSetUp(top), "A director plays it now.");
            Assert.AreSame(director, AlpsTimelineSetup.FindDirector(top));
            Assert.AreSame(director, AlpsTimelineSetup.FindDirector(nested), "Its own group is bound too.");
        }

        [Test]
        public void SetUp_PutsADirectorAroundTheContainer()
        {
            var stage = new GameObject("Stage");
            new GameObject("Before").transform.SetParent(stage.transform);
            var container = Container("Setup Around", stage, 2);
            container.transform.position = new Vector3(1f, 2f, 3f);

            var director = SetUp(container);

            // A project may already hold the folder in another case, which Windows keeps.
            var path = AssetDatabase.GetAssetPath(director.playableAsset);
            Assert.IsTrue(path.StartsWith(AlpsTimelineSetup.ShowsFolder + "/", System.StringComparison.OrdinalIgnoreCase), path);
            Assert.AreSame(director.transform, container.transform.parent, "The container sits under the director.");
            Assert.AreSame(stage.transform, director.transform.parent, "Where the container was.");
            Assert.AreEqual(1, director.transform.GetSiblingIndex());
            Assert.AreEqual(new Vector3(1f, 2f, 3f), container.transform.position, "The container stays where it was.");
            Assert.AreEqual(DirectorWrapMode.Hold, director.extrapolationMode);
            Assert.IsFalse(director.playOnAwake);
        }

        [Test]
        public void SetUp_GivesEachContainerATrackWithThreeLanes()
        {
            var top = Container("Setup Layers", null, 2);
            var left = Container("Left", top.gameObject, 2);
            var deep = Container("Deep", left.gameObject, 1);

            var director = SetUp(top);
            var timeline = (TimelineAsset)director.playableAsset;

            var showTrack = (AlpsShowTrack)timeline.GetRootTracks().Single();
            Assert.AreEqual(1, showTrack.GetClips().Count(), "The show is one clip.");
            var sequence = showTrack.Sequence;

            // In Hierarchy order, so a nested container comes later and covers the one it is in.
            CollectionAssert.AreEqual(new AlpsTarget[] { top, left, deep }, sequence.tracks.Select(t => AlpsShowTrack.ResolveTarget(director, t)));
            var lanes = new[] { AlpsEffectKind.Move, AlpsEffectKind.Color, AlpsEffectKind.Brightness };
            foreach (var track in sequence.tracks)
            {
                CollectionAssert.AreEqual(lanes, track.lanes);
            }

            Assert.AreEqual(3, sequence.NotesOn(sequence.tracks[0].id, AlpsEffectKind.Move).Count
                + sequence.NotesOn(sequence.tracks[0].id, AlpsEffectKind.Color).Count
                + sequence.NotesOn(sequence.tracks[0].id, AlpsEffectKind.Brightness).Count, "The top container's lanes start with one note each.");
            Assert.IsTrue(sequence.notes.All(n => n.track == sequence.tracks[0].id), "A nested container starts empty, so it does not cover the top one.");

            var show = AlpsShowCompiler.Compile(director);
            CollectionAssert.IsEmpty(show.errors);
            CollectionAssert.IsEmpty(show.warnings);
            Assert.AreEqual(5, show.FixtureCount);
            Assert.AreEqual(3, show.NoteCount);
        }

        [Test]
        public void SetUp_StartsWithANoteOfEachKind()
        {
            var director = SetUp(Container("Setup Clips", null, 1));
            var sequence = AlpsShowTrack.FindSequence(director);
            var notes = sequence.notes;
            CollectionAssert.AreEqual(new[] { AlpsEffectKind.Move, AlpsEffectKind.Color, AlpsEffectKind.Brightness }, notes.Select(n => n.kind));

            var move = notes[0];
            Assert.AreEqual(AlpsMoveMotion.Swing, move.effect.moveMotion, "The heads sweep.");
            Assert.AreEqual(AlpsTimelineSetup.StarterSwingBeats, move.repeat);
            Assert.AreEqual(1, notes[1].effect.colors.Count);
            Assert.AreEqual(100f, notes[2].effect.level.value);

            foreach (var note in notes)
            {
                Assert.AreEqual(0f, note.start);
                Assert.AreEqual(AlpsTimelineSetup.StarterBeats, note.length);
            }

            var clip = AlpsShowTrack.FindClip(director);
            Assert.AreEqual(0.0, clip.start);
            Assert.AreEqual(AlpsTimelineSetup.StarterBeats * 60.0 / AlpsSequence.DefaultBpm, clip.duration, 0.0001, "The clip ends with the notes.");
        }

        [Test]
        public void SetUp_UndoesInOneStep()
        {
            var stage = new GameObject("Stage");
            var container = Container("Setup Undo", stage, 1);

            var director = SetUp(container);
            var show = director.gameObject;
            Undo.PerformUndo();

            Assert.IsTrue(show == null, "The director's object is gone.");
            Assert.AreSame(stage.transform, container.transform.parent, "The container is back where it was.");
            Assert.AreEqual(1, container.Fixtures().Count, "The fixture added before stays.");
        }

        // --- One way in ---

        [Test]
        public void EveryWayIn_LeadsToTheShowOfTheDirectorThatPlaysIt()
        {
            var top = Container("Way In", null, 2);
            var nested = Container("Way In Nested", top.gameObject, 1);
            var director = SetUp(top);
            var setup = new AlpsContainerSetupRow(top);
            Assert.AreEqual(AlpsContainerSetupStep.Open, setup.Step);
            Assert.AreEqual(AlpsStrings.Tr("setup.openTimeline"), setup.Title);

            // The Hierarchy's item finds the show from the director, a container it drives,
            // a fixture in one, and nothing from an object no show drives.
            Assert.AreSame(director, AlpsSequencerWindow.DirectorFor(director.gameObject));
            Assert.AreSame(director, AlpsSequencerWindow.DirectorFor(top.gameObject));
            Assert.AreSame(director, AlpsSequencerWindow.DirectorFor(nested.gameObject));
            Assert.AreSame(director, AlpsSequencerWindow.DirectorFor(((Component)nested.Fixtures()[0]).gameObject));
            Assert.IsNull(AlpsSequencerWindow.DirectorFor(new GameObject("Elsewhere")));

            // The show clip's inspector finds the director too.
            Assert.AreSame(director, AlpsShowClipEditor.DirectorOf(AlpsShowTrack.FindClipAsset(director)));
        }

        [Test]
        public void AContainerOnlyOldTracksDrive_OffersToConvertThemInsteadOfASetup()
        {
            var container = Container("Old Show", null, 1);
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            var director = new GameObject("Old Director").AddComponent<PlayableDirector>();
            director.playableAsset = timeline;
            var old = timeline.CreateTrack<AlpsLightingTrack>(null, "Old Lights");
            director.SetGenericBinding(old, container);
            try
            {
                Assert.IsNull(AlpsTimelineSetup.FindDirector(container), "Old tracks are no show of the new kind.");
                Assert.AreSame(director, AlpsTimelineSetup.FindOldDirector(container));
                Assert.IsFalse(AlpsTimelineSetup.CanSetUp(container), "A second show beside the old one would light the same fixtures.");

                var setup = new AlpsContainerSetupRow(container);
                Assert.AreEqual(AlpsContainerSetupStep.Convert, setup.Step);
                Assert.AreEqual(AlpsStrings.Tr("setup.convert"), setup.Title);
            }
            finally
            {
                Object.DestroyImmediate(timeline);
            }
        }

        [Test]
        public void OldTracksAndClips_ShowANoticeAndAreNoLongerOffered()
        {
            Assert.IsTrue(System.Attribute.IsDefined(typeof(AlpsLightingTrack), typeof(HideInMenuAttribute), false),
                "Timeline's add menu leaves the old track out.");
            Assert.IsFalse(System.Attribute.IsDefined(typeof(AlpsShowTrack), typeof(HideInMenuAttribute), false));
            Assert.IsFalse(System.Attribute.IsDefined(typeof(AlpsClipProfile), typeof(CreateAssetMenuAttribute), false),
                "The Project window makes no clip profiles any more.");

            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            var profile = ScriptableObject.CreateInstance<AlpsClipProfile>();
            var editors = new List<UnityEditor.Editor>();
            try
            {
                var track = timeline.CreateTrack<AlpsLightingTrack>(null, "Old Lights");
                var clip = track.CreateClip<AlpsLightingClip>();
                foreach (var (target, type) in new (Object, string)[]
                         {
                             (track, "AlpsLightingTrackEditor"),
                             ((Object)clip.asset, "AlpsLightingClipEditor"),
                             (profile, "AlpsClipProfileEditor"),
                         })
                {
                    var editor = UnityEditor.Editor.CreateEditor(target);
                    editors.Add(editor);
                    Assert.AreEqual(type, editor.GetType().Name, $"{target.GetType().Name} shows the notice that it no longer plays.");
                }
            }
            finally
            {
                foreach (var editor in editors)
                {
                    Object.DestroyImmediate(editor);
                }

                Object.DestroyImmediate(profile);
                Object.DestroyImmediate(timeline);
            }
        }
    }
}
