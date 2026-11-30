using System.Collections;
using System.Linq;
using AdzukiSoft.ALPS.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.TestTools;
using UnityEngine.Timeline;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// The ALPS Timeline window through play mode: the director then plays a copy of its
    /// Timeline without the show track, which play mode deletes when it ends, so the window keeps
    /// showing the show, offers to make none and edits nothing, and Unity's Inspector shows the
    /// cards of its selection read only; and when play mode ends it is on the same show, with the
    /// note selected, the scroll and the playhead as they were, and the cards take edits again.
    /// Explicit, since it enters play mode.
    /// </summary>
    [Explicit]
    public class AlpsSequencerPlayModeTests
    {
        private const string Folder = "Assets/AlpsSequencerPlayModeTest";
        private const string TimelinePath = Folder + "/Play Mode Show.playable";
        private const string HostName = "ALPS Play Mode Show";
        private const string Key = "AdzukiSoft.ALPS.Tests.SequencerPlayMode.";

        [UnityTest]
        public IEnumerator PlayMode_ShowsTheShowWithoutEditingItAndComesBackWhereItWas()
        {
            if (!Application.isPlaying)
            {
                AlpsStrings.Language = AlpsLanguage.English;
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                if (!AssetDatabase.IsValidFolder(Folder))
                {
                    AssetDatabase.CreateFolder("Assets", "AlpsSequencerPlayModeTest");
                }

                var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                AssetDatabase.CreateAsset(timeline, TimelinePath);
                var showTrack = AlpsShowTrack.CreateIn(timeline);
                var sequence = showTrack.Sequence;
                sequence.bpm = 120f;
                sequence.pixelsPerBeat = 60f;
                var lane = sequence.AddTrack(AlpsEffectKind.Brightness);
                for (var i = 0; i < 8; i++)
                {
                    sequence.AddNote(lane, AlpsEffectKind.Brightness, i * 2f, 1f);
                }

                AlpsShowTrack.FitDuration(showTrack.ShowClip);
                EditorUtility.SetDirty(showTrack.ShowClipAsset);
                EditorUtility.SetDirty(timeline);
                AssetDatabase.SaveAssets();

                var host = new GameObject(HostName);
                var director = host.AddComponent<PlayableDirector>();
                director.playOnAwake = false;
                director.playableAsset = timeline;
                var target = new GameObject("ALPS Play Mode Target").AddComponent<AlpsContainer>();
                AlpsShowTrack.SetTarget(director, sequence, lane, target);

                var editing = AlpsSequencerWindow.Open(director);
                editing.followTimeline = false;
                editing.position = new Rect(40, 40, 1400, 800);
                for (var i = 0; i < 6; i++)
                {
                    yield return null;
                }

                var note = editing.Document.Sequence.notes[3].id;
                editing.State.Select(new[] { note });
                editing.View.Refresh();
                editing.View.ScrollTo(5f, 0f);
                editing.Seek(AlpsTempoMap.SecondsAt(editing.Document.Sequence, 4.5));
                AlpsCardsHost.OpenInspector(new Rect(1460, 40, 420, 800));
                yield return null;
                SessionState.SetInt(Key + "Note", note);
                SessionState.SetFloat(Key + "Scroll", editing.View.ScrollBeat);
                SessionState.SetFloat(Key + "Playhead", (float)editing.PlayheadSeconds);
                yield return new EnterPlayMode();
            }

            LogAssert.ignoreFailingMessages = true;
            for (var i = 0; i < 10; i++)
            {
                yield return null;
            }

            var playing = Resources.FindObjectsOfTypeAll<AlpsSequencerWindow>().FirstOrDefault();
            Assert.IsNotNull(playing, "The window is there in play mode.");
            var played = Object.FindObjectsOfType<PlayableDirector>().FirstOrDefault(d => d.name == HostName);
            var copied = played != null && AlpsShowTrack.Find(played) == null;
            var shown = playing.View != null;
            var offered = playing.View == null && playing.rootVisualElement.Q<Button>("alps-seq-create") != null;
            var notice = playing.rootVisualElement.Q("alps-seq-play-mode");
            var told = notice != null && notice.style.display.value == DisplayStyle.Flex;
            var before = playing.Document != null ? playing.Document.Sequence.notes.Count : -1;
            if (playing.View != null)
            {
                playing.View.DeleteSelection();
                playing.View.Tap();
            }

            var after = playing.Document != null ? playing.Document.Sequence.notes.Count : -1;
            var created = played != null && AlpsShowTrack.Find(played) != null;
            var selectedInPlay = Selection.activeObject == playing.SelectionObject;
            var cardsInPlay = AlpsCardsHost.CardsIn(Inspector());
            var cardsShown = cardsInPlay != null && cardsInPlay.Q("alps-seq-card-clip") != null;
            var cardsSeen = "inspector " + Inspector() + ", cards " + (cardsInPlay != null ? string.Join(",", cardsInPlay.Children().Select(c => c.name)) : "none")
                            + ", live " + AlpsSequencerInspector.Of(playing).Count + ", selection " + Selection.activeObject + ", window selection " + playing.State.Selection.Count;
            var readOnlyCards = cardsInPlay != null && !cardsInPlay.enabledInHierarchy;
            yield return new ExitPlayMode();

            for (var i = 0; i < 10; i++)
            {
                yield return null;
            }

            var window = Resources.FindObjectsOfTypeAll<AlpsSequencerWindow>().FirstOrDefault();
            var inspector = Inspector();
            try
            {
                Assert.IsTrue(selectedInPlay, "The window's selection stays the editor's in play mode.");
                Assert.IsTrue(cardsShown, "The Inspector shows its cards in play mode: " + cardsSeen);
                Assert.IsTrue(readOnlyCards, "Which take no edit.");
                var cards = AlpsCardsHost.CardsIn(inspector);
                Assert.IsTrue(cards != null && cards.enabledInHierarchy && cards.Q("alps-seq-card-clip") != null, "After play mode the cards take edits again.");

                Assert.IsTrue(copied, "In play mode the director plays a copy of its Timeline without the show track.");
                Assert.IsTrue(shown, "The window keeps showing the show.");
                Assert.IsFalse(offered, "It offers no show to make on the copy play mode deletes.");
                Assert.IsTrue(told, "It says the show is only shown.");
                Assert.AreEqual(8, before);
                Assert.AreEqual(before, after, "Nothing is deleted or tapped in play mode.");
                Assert.IsFalse(created, "Nothing is made on the copy.");

                Assert.IsNotNull(window);
                Assert.IsNotNull(window.Director, "After play mode the window is on a director again.");
                Assert.AreEqual(HostName, window.Director.name, "The same show.");
                Assert.IsNotNull(window.View, "With its timeline.");
                Assert.AreEqual(8, window.Document.Sequence.notes.Count, "The show is as it was.");
                CollectionAssert.AreEquivalent(new[] { SessionState.GetInt(Key + "Note", 0) }, window.State.Selection, "The note selected stays selected.");
                Assert.AreEqual(SessionState.GetFloat(Key + "Scroll", -1f), window.View.ScrollBeat, 1e-3f, "The view is scrolled where it was.");
                Assert.AreEqual(SessionState.GetFloat(Key + "Playhead", -1f), (float)window.PlayheadSeconds, 1e-3f, "The playhead is where it was.");
            }
            finally
            {
                if (inspector != null)
                {
                    inspector.Close();
                }

                if (window != null)
                {
                    window.Close();
                }

                SessionState.EraseInt(Key + "Note");
                SessionState.EraseFloat(Key + "Scroll");
                SessionState.EraseFloat(Key + "Playhead");
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                AssetDatabase.DeleteAsset(Folder);
                AssetDatabase.DeleteAsset(AlpsShowSetup.GeneratedFolder);
            }
        }

        private static EditorWindow Inspector()
        {
            var type = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.InspectorWindow");
            return Resources.FindObjectsOfTypeAll(type).OfType<EditorWindow>().FirstOrDefault();
        }
    }
}
