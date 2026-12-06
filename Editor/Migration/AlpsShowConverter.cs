using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.Timeline;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// Puts a converted show (<see cref="AlpsShowConversion"/>) into its Timeline: upgrades old
    /// VRSL fixtures and legacy multi light bars alongside it, adds an ALPS Show track with its
    /// one clip holding the sequence, and points each sequence track at its target on every
    /// director of the open scenes that plays the Timeline. The old lighting tracks stay as they
    /// are, playing nothing, so the two can be compared before they are deleted. Converting a
    /// Timeline that has a show track already replaces that track's tracks and notes, so
    /// converting again starts over from the lighting tracks, but keeps the clip where it is
    /// with its reference audio, first beat and tempo map. Only the directors of the open scenes
    /// get targets. One undo step takes all of it back.
    /// </summary>
    public static class AlpsShowConverter
    {
        public const string UndoName = "Convert Show to ALPS Timeline";

        [MenuItem(AlpsMainMenu.Root + "Convert Shows to ALPS Timeline", false, AlpsMainMenu.MigrationPriority + 1)]
        private static void ConvertOpenScenesMenu()
        {
            RunInteractiveAll();
        }

        /// <summary>The directors of the open scenes whose Timeline holds ALPS Lighting Tracks.</summary>
        public static List<PlayableDirector> FindDirectors()
        {
            var result = new List<PlayableDirector>();
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded)
                {
                    continue;
                }

                foreach (var root in scene.GetRootGameObjects())
                {
                    foreach (var director in root.GetComponentsInChildren<PlayableDirector>(true))
                    {
                        if (AlpsShowConversion.HasLightingTracks(director.playableAsset as TimelineAsset))
                        {
                            result.Add(director);
                        }
                    }
                }
            }

            return result;
        }

        /// <summary>A director in the open scenes playing <paramref name="track"/>'s Timeline, or null.</summary>
        public static PlayableDirector FindDirectorFor(AlpsLightingTrack track)
        {
            var timeline = track != null ? track.timelineAsset : null;
            return FindDirectorForTimeline(timeline);
        }

        /// <summary>A director in the open scenes whose Timeline contains <paramref name="clip"/>, or null.</summary>
        public static PlayableDirector FindDirectorFor(AlpsLightingClip clip)
        {
            if (clip == null)
            {
                return null;
            }

            var inspected = TimelineEditor.inspectedDirector;
            if (inspected != null && TimelineContainsClip(inspected.playableAsset as TimelineAsset, clip))
            {
                return inspected;
            }

            foreach (var director in FindDirectors())
            {
                if (TimelineContainsClip(director.playableAsset as TimelineAsset, clip))
                {
                    return director;
                }
            }

            return null;
        }

        /// <summary>
        /// Directors in the open scenes whose Timeline has a lighting clip referencing
        /// <paramref name="profile"/>, or all directors with lighting tracks when none reference it.
        /// </summary>
        public static List<PlayableDirector> FindDirectorsFor(AlpsClipProfile profile)
        {
            var all = FindDirectors();
            if (profile == null)
            {
                return all;
            }

            var matching = new List<PlayableDirector>();
            foreach (var director in all)
            {
                if (TimelineUsesProfile(director.playableAsset as TimelineAsset, profile))
                {
                    matching.Add(director);
                }
            }

            return matching.Count > 0 ? matching : all;
        }

        /// <summary>Whether <paramref name="director"/>'s Timeline has an ALPS Show track with its clip, converted or made by hand.</summary>
        public static bool HasShow(PlayableDirector director)
        {
            return AlpsShowTrack.FindClip(director) != null;
        }

        /// <summary>
        /// What <see cref="Apply"/> would make of <paramref name="director"/>'s Timeline, with
        /// its report, without changing anything: a Timeline that has a show clip already keeps
        /// the clip's place and tempo map (<see cref="AlpsShowConversion.KeepShow"/>).
        /// </summary>
        public static AlpsShowConversionResult Preview(PlayableDirector director)
        {
            var timeline = director != null ? director.playableAsset as TimelineAsset : null;
            var conversion = AlpsShowConversion.Convert(timeline, director);
            var track = timeline != null ? AlpsShowTrack.Find(timeline) : null;
            var clip = track != null ? track.ShowClip : null;
            if (clip != null && clip.asset is AlpsShowClip asset)
            {
                AlpsShowConversion.KeepShow(conversion, asset.sequence, clip.start, track.name);
            }

            return conversion;
        }

        /// <summary>
        /// Upgrades old fixtures, converts the lighting tracks of <paramref name="director"/>'s
        /// Timeline and puts the show into it, replacing the sequence of a show track it has
        /// already. Returns the conversion with its report, or null without a Timeline.
        /// </summary>
        public static AlpsShowConversionResult Apply(PlayableDirector director)
        {
            var timeline = director != null ? director.playableAsset as TimelineAsset : null;
            if (timeline == null)
            {
                return null;
            }

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(UndoName);
            var group = Undo.GetCurrentGroup();

            var directors = DirectorsOf(timeline, director);
            // A whole copy of each director: the exposed references SetTarget writes, and any
            // bindings fixture upgrades rewrite, are not taken back by a plain record.
            foreach (var each in directors)
            {
                Undo.RegisterCompleteObjectUndo(each, UndoName);
            }

            var blockedFixtures = new List<AlpsVrslMigrationItem>();
            var upgradedFixtures = UpgradeFixtures(timeline, directors, blockedFixtures);

            var conversion = AlpsShowConversion.Convert(timeline, director);
            conversion.UpgradedFixtureCount = upgradedFixtures;
            conversion.BlockedFixtures.AddRange(blockedFixtures);

            var track = AlpsShowTrack.Find(timeline);
            var clip = track != null ? track.ShowClip : null;
            AlpsShowClip asset;
            if (clip == null)
            {
                Undo.RecordObject(timeline, UndoName);
                track = AlpsShowTrack.CreateIn(timeline);
                clip = track.ShowClip;
                asset = track.ShowClipAsset;
                Undo.RegisterCreatedObjectUndo(track, UndoName);
                Undo.RegisterCreatedObjectUndo(asset, UndoName);
            }
            else
            {
                asset = (AlpsShowClip)clip.asset;
                Undo.RecordObject(asset, UndoName);
                Undo.RecordObject(track, UndoName);

                // The old sequence's targets would be left on the directors with nothing naming them.
                if (asset.sequence != null)
                {
                    foreach (var old in asset.sequence.tracks)
                    {
                        if (old == null || PropertyName.IsNullOrEmpty(old.target.exposedName))
                        {
                            continue;
                        }

                        foreach (var each in directors)
                        {
                            each.ClearReferenceValue(old.target.exposedName);
                        }
                    }
                }

                // The clip stays where it is and keeps its audio, first beat and tempo map.
                AlpsShowConversion.KeepShow(conversion, asset.sequence, clip.start, track.name);
            }

            var sequence = conversion.Sequence;
            asset.sequence = sequence;
            for (var i = 0; i < sequence.tracks.Count; i++)
            {
                foreach (var each in directors)
                {
                    var target = each == director
                        ? conversion.Targets[i]
                        : each.GetGenericBinding(conversion.Sources[i]) as AlpsTarget;
                    AlpsShowTrack.SetTarget(each, sequence, sequence.tracks[i], target);
                }
            }

            AlpsShowTrack.FitDuration(clip);
            EditorUtility.SetDirty(asset);
            EditorUtility.SetDirty(track);
            EditorUtility.SetDirty(timeline);
            foreach (var each in directors)
            {
                EditorUtility.SetDirty(each);
            }

            Undo.SetCurrentGroupName(UndoName);
            Undo.CollapseUndoOperations(group);
            AlpsPreviewDriver.MarkDirty();
            RefreshTimelineWindow();
            return conversion;
        }

        /// <summary>Converts <paramref name="director"/> directly, logs details to the console and shows a completion popup.</summary>
        public static bool RunInteractive(PlayableDirector director)
        {
            return RunInteractive(director != null ? new[] { director } : new PlayableDirector[0]);
        }

        /// <summary>Converts every show with lighting tracks in the open scenes directly.</summary>
        public static bool RunInteractiveAll()
        {
            return RunInteractive(FindDirectors());
        }

        /// <summary>
        /// Converts the distinct Timelines of <paramref name="directors"/> directly, prompting
        /// only when a Timeline already has an ALPS Show track. Details go to the console and a
        /// short completion dialog confirms when done.
        /// </summary>
        public static bool RunInteractive(IEnumerable<PlayableDirector> directors)
        {
            var unique = DeduplicateByTimeline(directors);
            if (unique.Count == 0)
            {
                EditorUtility.DisplayDialog(
                    AlpsStrings.Tr("convert.title"),
                    AlpsStrings.Tr("convert.none"),
                    AlpsStrings.Tr("convert.done.ok"));
                return false;
            }

            var anyHasShow = false;
            foreach (var director in unique)
            {
                if (HasShow(director))
                {
                    anyHasShow = true;
                    break;
                }
            }

            if (anyHasShow && !EditorUtility.DisplayDialog(
                    AlpsStrings.Tr("convert.again.title"),
                    AlpsStrings.Tr("convert.again.message"),
                    AlpsStrings.Tr("convert.again.ok"),
                    AlpsStrings.Tr("convert.again.cancel")))
            {
                return false;
            }

            var converted = 0;
            foreach (var director in unique)
            {
                var result = Apply(director);
                if (result == null)
                {
                    continue;
                }

                converted++;
                Debug.Log(FormatConsoleReport(director, result), director);
            }

            if (converted > 0)
            {
                EditorUtility.DisplayDialog(
                    AlpsStrings.Tr("convert.title"),
                    AlpsStrings.Tr("convert.done"),
                    AlpsStrings.Tr("convert.done.ok"));
            }

            return converted > 0;
        }

        /// <summary>Formats the detailed migration report printed to the Unity Console.</summary>
        public static string FormatConsoleReport(PlayableDirector director, AlpsShowConversionResult result)
        {
            var name = director != null && director.playableAsset != null
                ? director.playableAsset.name
                : director != null ? director.name : "Show";
            var text = new StringBuilder();
            text.Append("[ALPS] ").AppendLine(AlpsStrings.Tr(
                "convert.console.header",
                name,
                result.LightingTrackCount,
                result.ClipCount,
                result.Sequence.tracks.Count,
                result.Sequence.notes.Count));

            if (result.MergedTrackCount > 0)
            {
                text.AppendLine(AlpsStrings.Tr("convert.console.merged", result.MergedTrackCount));
            }

            if (result.UpgradedFixtureCount > 0)
            {
                text.AppendLine(AlpsStrings.Tr("convert.console.fixtures", result.UpgradedFixtureCount));
            }

            if (result.BlockedFixtures.Count > 0)
            {
                text.AppendLine(AlpsStrings.Tr("convert.console.fixturesBlocked", result.BlockedFixtures.Count));
                foreach (var item in result.BlockedFixtures)
                {
                    var fixtureName = item.Root != null ? item.Root.name : "?";
                    text.Append("  - ").Append(fixtureName).Append(": ").AppendLine(AlpsStrings.Tr(item.BlockedKey));
                }
            }

            if (result.Entries.Count == 0)
            {
                text.Append(AlpsStrings.Tr("convert.report.clean"));
            }
            else
            {
                var approximated = result.CountOf(AlpsConversionSeverity.Approximated);
                var dropped = result.CountOf(AlpsConversionSeverity.Dropped);
                text.AppendLine(AlpsStrings.Tr("convert.summary", approximated, dropped));
                text.Append(result.ReportText().TrimEnd());
            }

            return text.ToString();
        }

        /// <summary>
        /// Upgrades old VRSL fixtures, legacy fixture-group ordering, and already-vendored multi
        /// light bars still carrying a single <see cref="AlpsVRSLFixture"/> inside the current
        /// undo group, before converting tracks so converted tracks see the upgraded targets and
        /// segment counts.
        /// </summary>
        private static int UpgradeFixtures(
            TimelineAsset timeline,
            List<PlayableDirector> directors,
            List<AlpsVrslMigrationItem> blockedOut)
        {
            var targetRoots = new List<GameObject>();
            var seenTargets = new HashSet<GameObject>();
            var scenes = new List<Scene>();
            var seenScenes = new HashSet<Scene>();

            void AddScene(Scene scene)
            {
                if (scene.IsValid() && scene.isLoaded && seenScenes.Add(scene))
                {
                    scenes.Add(scene);
                }
            }

            foreach (var each in directors)
            {
                if (each == null)
                {
                    continue;
                }

                AddScene(each.gameObject.scene);
            }

            foreach (var lighting in AlpsShowCompiler.CollectTracks(timeline))
            {
                var rootTrack = lighting.RootTrack;
                foreach (var each in directors)
                {
                    var target = each.GetGenericBinding(rootTrack) as AlpsTarget;
                    if (target == null)
                    {
                        continue;
                    }

                    if (target is AlpsContainer container && container.LegacyFixtures != null && container.LegacyFixtures.Count > 0)
                    {
                        AlpsArrangementLayout.MigrateFixtureOrder(container, recordUndo: true);
                    }

                    if (seenTargets.Add(target.gameObject))
                    {
                        targetRoots.Add(target.gameObject);
                        AddScene(target.gameObject.scene);
                    }
                }
            }

            var items = AlpsVrslMigration.FindForShow(targetRoots, scenes);
            var convertible = new List<AlpsVrslMigrationItem>();
            foreach (var item in items)
            {
                if (item.Blocked)
                {
                    blockedOut.Add(item);
                }
                else
                {
                    convertible.Add(item);
                }
            }

            var converted = AlpsVrslMigration.ConvertInCurrentUndoGroup(convertible);
            var upgradedCount = converted.Count;

            // Also upgrade any already-vendored multi light bars still using AlpsVRSLFixture.
            var legacyBars = new List<GameObject>();
            var seenBars = new HashSet<GameObject>(converted);
            CollectLegacyMultiLightBars(targetRoots, seenBars, legacyBars);
            foreach (var scene in scenes)
            {
                CollectLegacyMultiLightBars(scene.GetRootGameObjects(), seenBars, legacyBars);
            }

            foreach (var bar in legacyBars)
            {
                AlpsVrslMigration.UseSegments(bar);
                upgradedCount++;
            }

            return upgradedCount;
        }

        private static void CollectLegacyMultiLightBars(
            IEnumerable<GameObject> roots,
            HashSet<GameObject> seen,
            List<GameObject> into)
        {
            foreach (var root in roots)
            {
                if (root == null)
                {
                    continue;
                }

                foreach (var fixture in root.GetComponentsInChildren<AlpsVRSLFixture>(true))
                {
                    if (fixture == null || seen.Contains(fixture.gameObject))
                    {
                        continue;
                    }

                    if (AlpsVRSLMultiLightBar.IsMultiLightBar(fixture.ResolveTarget()))
                    {
                        seen.Add(fixture.gameObject);
                        into.Add(fixture.gameObject);
                    }
                }
            }
        }

        private static List<PlayableDirector> DeduplicateByTimeline(IEnumerable<PlayableDirector> directors)
        {
            var result = new List<PlayableDirector>();
            if (directors == null)
            {
                return result;
            }

            var inspected = TimelineEditor.inspectedDirector;
            var byTimeline = new Dictionary<TimelineAsset, int>();
            foreach (var director in directors)
            {
                if (director == null)
                {
                    continue;
                }

                var timeline = director.playableAsset as TimelineAsset;
                if (timeline == null || !AlpsShowConversion.HasLightingTracks(timeline))
                {
                    continue;
                }

                if (byTimeline.TryGetValue(timeline, out var index))
                {
                    if (director == inspected)
                    {
                        result[index] = director;
                    }

                    continue;
                }

                byTimeline.Add(timeline, result.Count);
                result.Add(director);
            }

            return result;
        }

        private static PlayableDirector FindDirectorForTimeline(TimelineAsset timeline)
        {
            if (timeline == null)
            {
                return null;
            }

            var inspected = TimelineEditor.inspectedDirector;
            if (inspected != null && inspected.playableAsset == timeline)
            {
                return inspected;
            }

            foreach (var director in FindDirectors())
            {
                if (director.playableAsset == timeline)
                {
                    return director;
                }
            }

            return null;
        }

        private static bool TimelineContainsClip(TimelineAsset timeline, AlpsLightingClip clip)
        {
            if (timeline == null || clip == null)
            {
                return false;
            }

            foreach (var track in AlpsShowCompiler.CollectTracks(timeline))
            {
                foreach (var timelineClip in track.GetAlpsClips())
                {
                    if (timelineClip.asset == clip)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool TimelineUsesProfile(TimelineAsset timeline, AlpsClipProfile profile)
        {
            if (timeline == null || profile == null)
            {
                return false;
            }

            foreach (var track in AlpsShowCompiler.CollectTracks(timeline))
            {
                foreach (var timelineClip in track.GetAlpsClips())
                {
                    if (timelineClip.asset is AlpsLightingClip lightingClip && lightingClip.profile == profile)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// <paramref name="director"/> and every other director of the open scenes playing
        /// <paramref name="timeline"/>, which need the same targets set on them.
        /// </summary>
        private static List<PlayableDirector> DirectorsOf(TimelineAsset timeline, PlayableDirector director)
        {
            var result = new List<PlayableDirector> { director };
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded)
                {
                    continue;
                }

                foreach (var root in scene.GetRootGameObjects())
                {
                    foreach (var other in root.GetComponentsInChildren<PlayableDirector>(true))
                    {
                        if (other != director && other.playableAsset == timeline)
                        {
                            result.Add(other);
                        }
                    }
                }
            }

            return result;
        }

        private static void RefreshTimelineWindow()
        {
            try
            {
                TimelineEditor.Refresh(RefreshReason.ContentsAddedOrRemoved);
            }
            catch (System.Exception)
            {
                // The Timeline window may not be open, which needs no refresh.
            }
        }
    }
}
