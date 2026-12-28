using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// Sets a show up around a container from its inspector: a Timeline asset under
    /// <see cref="ShowsFolder"/>, a parent with a director playing it, and an
    /// <see cref="AlpsShowTrack"/> whose sequence has a track for the container and for each
    /// container nested in it, each bound to its container, in Hierarchy order, so a nested one
    /// comes later and covers the one it is in. Every track starts with lanes for move, colour
    /// and brightness, and the top container's lanes start with one note each, so the lights
    /// come on at once. The nested ones start empty, so they do not cover the top one.
    ///
    /// Everything it creates is in view afterwards, the asset in the Project window, the
    /// director in the Hierarchy and the show in the ALPS Timeline window, so the setup can be
    /// learned from what it left.
    /// </summary>
    public static class AlpsTimelineSetup
    {
        public const string ShowsFolder = AlpsShowSetup.GeneratedFolder + "/Shows";

        /// <summary>Length of the starter notes in beats.</summary>
        public const float StarterBeats = 16f;

        /// <summary>How often the starter move swings, in beats.</summary>
        public const float StarterSwingBeats = 4f;

        /// <summary>
        /// True when the container can be set up: it holds a fixture, no container above it
        /// drives it already, it carries no director of its own and no director plays it, the
        /// old way or the new.
        /// </summary>
        public static bool CanSetUp(AlpsContainer container)
        {
            return container != null
                   && container.Fixtures().Count > 0
                   && IsTopContainer(container)
                   && container.GetComponent<PlayableDirector>() == null
                   && FindDirector(container) == null
                   && FindOldDirector(container) == null;
        }

        /// <summary>True when no container above this one drives its fixtures too.</summary>
        public static bool IsTopContainer(AlpsContainer container)
        {
            var parent = container.transform.parent;
            return parent == null || parent.GetComponentInParent<AlpsContainer>(true) == null;
        }

        /// <summary>
        /// A director in the container's scene whose show has a track bound to it, or null.
        /// </summary>
        public static PlayableDirector FindDirector(AlpsContainer container)
        {
            if (container == null)
            {
                return null;
            }

            foreach (var director in Object.FindObjectsOfType<PlayableDirector>(true))
            {
                if (director.gameObject.scene != container.gameObject.scene)
                {
                    continue;
                }

                var sequence = AlpsShowTrack.FindSequence(director);
                if (sequence != null && sequence.tracks != null)
                {
                    foreach (var track in sequence.tracks)
                    {
                        if (AlpsShowTrack.ResolveTarget(director, track) as AlpsContainer == container)
                        {
                            return director;
                        }
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// A director in the container's scene whose Timeline still binds an old ALPS Lighting
        /// Track to it, which no longer plays and is converted rather than set up again, or null.
        /// </summary>
        public static PlayableDirector FindOldDirector(AlpsContainer container)
        {
            if (container == null)
            {
                return null;
            }

            foreach (var director in Object.FindObjectsOfType<PlayableDirector>(true))
            {
                if (director.gameObject.scene != container.gameObject.scene || !(director.playableAsset is TimelineAsset timeline))
                {
                    continue;
                }

                foreach (var track in AlpsShowCompiler.CollectTracks(timeline))
                {
                    if (director.GetGenericBinding(track) as AlpsContainer == container)
                    {
                        return director;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Creates the asset, the director and the tracks for <paramref name="container"/> as
        /// one undo step, apart from the asset, which stays. Returns the director.
        /// </summary>
        public static PlayableDirector SetUp(AlpsContainer container)
        {
            var timeline = CreateTimeline(container.name);

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Set Up Timeline");
            var undoGroup = Undo.GetCurrentGroup();
            var show = new GameObject(container.name + " Show");
            Undo.RegisterCreatedObjectUndo(show, "Set Up Timeline");
            var parent = container.transform.parent;
            var sibling = container.transform.GetSiblingIndex();
            show.transform.SetParent(parent, false);
            show.transform.SetSiblingIndex(sibling);
            Undo.SetTransformParent(container.transform, show.transform, true, "Set Up Timeline");

            var director = show.AddComponent<PlayableDirector>();
            director.playableAsset = timeline;
            director.playOnAwake = false;
            // Hold keeps the last frame at the end, where None stops the director and a seek
            // without Play would freeze it.
            director.extrapolationMode = DirectorWrapMode.Hold;

            var showTrack = AlpsShowTrack.CreateIn(timeline);
            var clip = showTrack.ShowClip;
            var asset = (AlpsShowClip)clip.asset;
            AddContainer(director, asset.sequence, container, true);
            AlpsShowTrack.FitDuration(clip);

            EditorUtility.SetDirty(asset);
            EditorUtility.SetDirty(timeline);
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(undoGroup);
            AlpsPreviewDriver.MarkDirty();
            return director;
        }

        /// <summary>
        /// Selects <paramref name="director"/> and opens its show in the ALPS Timeline window,
        /// where it is edited. The window brings the Timeline window along when it plays or
        /// scrubs, since the lights preview through it.
        /// </summary>
        public static void Open(PlayableDirector director)
        {
            if (director == null)
            {
                return;
            }

            Selection.activeGameObject = director.gameObject;
            AlpsSequencerWindow.Open(director);
        }

        /// <summary>
        /// For tests: removes <see cref="ShowsFolder"/>, and its parent when that holds nothing
        /// else, unless the shows folder was there before (<paramref name="hadShowsFolder"/>).
        /// </summary>
        public static void DeleteFoldersCreatedSince(bool hadShowsFolder)
        {
            if (hadShowsFolder || !AssetDatabase.IsValidFolder(ShowsFolder)
                || AssetDatabase.FindAssets(string.Empty, new[] { ShowsFolder }).Length > 0)
            {
                return;
            }

            AssetDatabase.DeleteAsset(ShowsFolder);
            if (AssetDatabase.FindAssets(string.Empty, new[] { AlpsShowSetup.GeneratedFolder }).Length == 0)
            {
                AssetDatabase.DeleteAsset(AlpsShowSetup.GeneratedFolder);
            }
        }

        private static TimelineAsset CreateTimeline(string name)
        {
            AlpsShowSetup.EnsureFolder(ShowsFolder);
            var path = AssetDatabase.GenerateUniqueAssetPath($"{ShowsFolder}/{FileName(name)}.playable");
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, path);
            return timeline;
        }

        private static string FileName(string name)
        {
            foreach (var invalid in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(invalid, '_');
            }

            name = name.Trim();
            return string.IsNullOrEmpty(name) ? "Show" : name;
        }

        /// <summary>
        /// A track of the sequence for <paramref name="container"/>, bound to it through
        /// <paramref name="director"/>, with lanes for move, colour and brightness, then the
        /// tracks of the containers nested in it, which come later and so cover it.
        /// </summary>
        private static void AddContainer(PlayableDirector director, AlpsSequence sequence, AlpsContainer container, bool top)
        {
            var track = sequence.AddTrack(AlpsEffectKind.Move, AlpsEffectKind.Color, AlpsEffectKind.Brightness);
            AlpsShowTrack.SetTarget(director, sequence, track, container);
            if (top)
            {
                AddStarterNotes(sequence, track);
            }

            foreach (var child in NestedContainers(container))
            {
                AddContainer(director, sequence, child, false);
            }
        }

        /// <summary>The containers directly below <paramref name="container"/>, with no other container between.</summary>
        public static List<AlpsContainer> NestedContainers(AlpsContainer container)
        {
            var nested = new List<AlpsContainer>();
            foreach (var candidate in container.GetComponentsInChildren<AlpsContainer>(true))
            {
                if (candidate != container && candidate.transform.parent.GetComponentInParent<AlpsContainer>(true) == container)
                {
                    nested.Add(candidate);
                }
            }

            return nested;
        }

        // --- Starter notes --------------------------------------------------------------------

        /// <summary>
        /// A swing every few beats, so the heads sweep, a colour and full brightness, each
        /// <see cref="StarterBeats"/> long from the start.
        /// </summary>
        private static void AddStarterNotes(AlpsSequence sequence, AlpsSequenceTrack track)
        {
            var move = sequence.AddNote(track, AlpsEffectKind.Move, 0f, StarterBeats);
            move.effect.moveMotion = AlpsMoveMotion.Swing;
            move.repeat = StarterSwingBeats;
            move.fadeIn = StarterSwingBeats / 2f;
            move.fadeOut = StarterSwingBeats / 2f;

            var color = sequence.AddNote(track, AlpsEffectKind.Color, 0f, StarterBeats);
            color.effect.colors = new List<AlpsColorStop> { new AlpsColorStop(new Color(0.25f, 0.6f, 1f)) };

            sequence.AddNote(track, AlpsEffectKind.Brightness, 0f, StarterBeats);
        }
    }
}
