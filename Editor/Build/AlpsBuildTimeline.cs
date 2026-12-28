using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// The timeline a built world plays: a copy of the authoring timeline with the ALPS
    /// tracks removed, since the Udon player takes their place. That is the show track, whose
    /// clip holds the sequence with its reference audio, which must never reach a world, and
    /// any old lighting track, which plays nothing any more. Every other track stays
    /// exactly as authored and keeps its director binding. Animation Tracks that switch the
    /// gobo projection (<see cref="AlpsProjectionTracks"/>) are added after them.
    /// </summary>
    public static class AlpsBuildTimeline
    {
        public const string Folder = AlpsShowSetup.GeneratedFolder + "/Generated";

        /// <summary>Whether <paramref name="timeline"/> holds an ALPS show track or an old lighting track.</summary>
        public static bool HasAlpsTracks(TimelineAsset timeline)
        {
            return AlpsShowTrack.FindAll(timeline).Count > 0 || AlpsShowCompiler.CollectTracks(timeline).Count > 0;
        }

        /// <summary>The tracks a build removes: the show track and the old lighting tracks.</summary>
        public static bool IsAlpsTrack(TrackAsset track)
        {
            return track is AlpsShowTrack || track is AlpsLightingTrack;
        }

        /// <summary>
        /// Removes every build timeline. A build has written them into its bundle by the time it
        /// finishes, and play mode plays them only while it runs.
        /// </summary>
        public static void DeleteAll()
        {
            if (AssetDatabase.IsValidFolder(Folder))
            {
                AssetDatabase.DeleteAsset(Folder);
                AlpsShowSetup.DeleteFolderIfEmpty(AlpsShowSetup.GeneratedFolder);
            }
        }

        public static string PathFor(TimelineAsset source)
        {
            var sourcePath = AssetDatabase.GetAssetPath(source);
            var guid = AssetDatabase.AssetPathToGUID(sourcePath);
            var shortGuid = string.IsNullOrEmpty(guid) ? "unsaved" : guid.Substring(0, 8);
            return $"{Folder}/{Sanitize(source.name)}_{shortGuid}_Build.playable";
        }

        /// <summary>
        /// Rewrites the build copy of <paramref name="source"/> from its saved state, with the
        /// projection tracks of <paramref name="show"/>, the show it compiles to.
        /// </summary>
        public static TimelineAsset Generate(TimelineAsset source, AlpsCompiledShow show, List<string> errors)
        {
            var sourcePath = AssetDatabase.GetAssetPath(source);
            if (string.IsNullOrEmpty(sourcePath))
            {
                errors.Add($"Timeline '{source.name}' is not saved as an asset, so it cannot be built.");
                return null;
            }

            // The build copy is made from disk, so unsaved timeline edits have to land first.
            AssetDatabase.SaveAssetIfDirty(source);

            AlpsShowSetup.EnsureFolder(Folder);
            var path = PathFor(source);
            if (AssetDatabase.LoadAssetAtPath<Object>(path) != null)
            {
                AssetDatabase.DeleteAsset(path);
            }

            if (!AssetDatabase.CopyAsset(sourcePath, path))
            {
                errors.Add($"Could not copy timeline '{sourcePath}' to '{path}'.");
                return null;
            }

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var copy = AssetDatabase.LoadAssetAtPath<TimelineAsset>(path);
            if (copy == null)
            {
                errors.Add($"The build timeline at '{path}' could not be loaded.");
                return null;
            }

            // A timeline whose length follows its clips would end where the last other clip
            // ends once the ALPS tracks are gone, at 0 with none left, and its director's time
            // would never move. The build copy keeps the authored length instead.
            copy.durationMode = TimelineAsset.DurationMode.FixedLength;
            copy.fixedDuration = source.duration;

            foreach (var root in new List<TrackAsset>(copy.GetRootTracks()))
            {
                RemoveAlpsTracks(copy, root);
            }

            // Added last, so the other tracks keep the positions their bindings are matched by.
            AlpsProjectionTracks.Write(copy, show);

            EditorUtility.SetDirty(copy);
            AssetDatabase.SaveAssetIfDirty(copy);
            return copy;
        }

        private static void RemoveAlpsTracks(TimelineAsset timeline, TrackAsset track)
        {
            if (IsAlpsTrack(track))
            {
                timeline.DeleteTrack(track);
                return;
            }

            foreach (var child in new List<TrackAsset>(track.GetChildTracks()))
            {
                RemoveAlpsTracks(timeline, child);
            }
        }

        /// <summary>
        /// Points <paramref name="director"/> at <paramref name="build"/> and carries every
        /// binding over. Tracks are matched by their position among non ALPS tracks, which is
        /// stable because the copy only lost ALPS tracks.
        /// </summary>
        public static void SwapAndRebind(PlayableDirector director, TimelineAsset source, TimelineAsset build)
        {
            var sourceTracks = FlattenWithoutAlps(source);
            var bindings = ReadBindings(director, sourceTracks);
            director.playableAsset = build;
            WriteBindings(director, FlattenWithoutAlps(build), bindings);
        }

        /// <summary>
        /// Gives <paramref name="build"/> the bindings <paramref name="director"/> holds for
        /// <paramref name="source"/> without switching its asset. This is for a director that
        /// is handed the timeline by another script while the world runs.
        /// </summary>
        public static void CarryBindings(PlayableDirector director, TimelineAsset source, TimelineAsset build)
        {
            var bindings = ReadBindings(director, FlattenWithoutAlps(source));
            WriteBindings(director, FlattenWithoutAlps(build), bindings);
        }

        /// <summary>
        /// Drops every binding <paramref name="director"/> keeps for a track of a timeline that
        /// holds ALPS tracks, and every binding whose track is gone. A director keeps the
        /// bindings of the timelines it played before, keyed by their tracks, and a scene that
        /// names a track takes the track's timeline into a build with it: the show clip, its
        /// sequence, the reference audio and any old lighting clips. Run after the bindings were
        /// carried over to the build timelines. Returns how many were dropped.
        /// </summary>
        public static int ForgetAuthoringBindings(PlayableDirector director)
        {
            var serialized = new SerializedObject(director);
            var bindings = serialized.FindProperty("m_SceneBindings");
            if (bindings == null || !bindings.isArray)
            {
                return 0;
            }

            var dropped = 0;
            for (var i = bindings.arraySize - 1; i >= 0; i--)
            {
                var key = bindings.GetArrayElementAtIndex(i).FindPropertyRelative("key");
                var track = key != null ? key.objectReferenceValue : null;
                var authoring = track == null
                    || (track is TrackAsset asset && (IsAlpsTrack(asset) || HasAlpsTracks(asset.timelineAsset)));
                if (authoring)
                {
                    bindings.DeleteArrayElementAtIndex(i);
                    dropped++;
                }
            }

            if (dropped > 0)
            {
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }

            return dropped;
        }

        private static List<Object> ReadBindings(PlayableDirector director, List<TrackAsset> tracks)
        {
            var bindings = new List<Object>(tracks.Count);
            foreach (var track in tracks)
            {
                bindings.Add(director.GetGenericBinding(track));
            }

            return bindings;
        }

        private static void WriteBindings(PlayableDirector director, List<TrackAsset> buildTracks, List<Object> bindings)
        {
            var count = Mathf.Min(bindings.Count, buildTracks.Count);
            for (var i = 0; i < count; i++)
            {
                if (bindings[i] != null)
                {
                    director.SetGenericBinding(buildTracks[i], bindings[i]);
                }
            }
        }

        private static List<TrackAsset> FlattenWithoutAlps(TimelineAsset timeline)
        {
            var result = new List<TrackAsset>();
            foreach (var root in timeline.GetRootTracks())
            {
                Flatten(root, result);
            }

            return result;
        }

        private static void Flatten(TrackAsset track, List<TrackAsset> result)
        {
            if (IsAlpsTrack(track))
            {
                return;
            }

            result.Add(track);
            foreach (var child in track.GetChildTracks())
            {
                Flatten(child, result);
            }
        }

        private static string Sanitize(string value)
        {
            foreach (var invalid in System.IO.Path.GetInvalidFileNameChars())
            {
                value = value.Replace(invalid, '_');
            }

            return value;
        }
    }
}
