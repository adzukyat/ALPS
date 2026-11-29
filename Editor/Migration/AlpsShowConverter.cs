using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// Puts a converted show (<see cref="AlpsShowConversion"/>) into its Timeline: an ALPS Show
    /// track with its one clip holding the sequence, and each sequence track pointed at its
    /// target on every director of the open scenes that plays the Timeline. The old lighting
    /// tracks stay as they are, playing nothing, so the two can be compared before they are
    /// deleted. Converting a Timeline that has a show track already replaces that track's
    /// tracks and notes, so converting again starts over from the lighting tracks, but keeps
    /// the clip where it is with its reference audio, first beat and tempo map. Only the
    /// directors of the open scenes get targets. One undo step takes all of it back.
    /// </summary>
    public static class AlpsShowConverter
    {
        public const string UndoName = "Convert Show to ALPS Timeline";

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
        /// Converts the lighting tracks of <paramref name="director"/>'s Timeline and puts the
        /// show into it, replacing the sequence of a show track it has already. Returns the
        /// conversion with its report, or null without a Timeline.
        /// </summary>
        public static AlpsShowConversionResult Apply(PlayableDirector director)
        {
            var timeline = director != null ? director.playableAsset as TimelineAsset : null;
            if (timeline == null)
            {
                return null;
            }

            var conversion = AlpsShowConversion.Convert(timeline, director);

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(UndoName);
            var group = Undo.GetCurrentGroup();

            var directors = DirectorsOf(timeline, director);
            // A whole copy of each director: the exposed references SetTarget writes are not
            // taken back by a plain record of the object.
            foreach (var each in directors)
            {
                Undo.RegisterCompleteObjectUndo(each, UndoName);
            }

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

            Undo.CollapseUndoOperations(group);
            RefreshTimelineWindow();
            return conversion;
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
                UnityEditor.Timeline.TimelineEditor.Refresh(UnityEditor.Timeline.RefreshReason.ContentsAddedOrRemoved);
            }
            catch (System.Exception)
            {
                // The Timeline window may not be open, which needs no refresh.
            }
        }
    }
}
