using System.Globalization;
using UnityEditor;
using UnityEditor.Timeline;
using UnityEngine;
using UnityEngine.Playables;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// What Unity's inspector shows for the ALPS show clip, as when it is selected in the
    /// Timeline window: a short summary of the show it holds and the button that opens it in the
    /// ALPS Timeline window, where it is edited. Timeline's clip inspector calls only the IMGUI
    /// inspector, so this draws in IMGUI.
    /// </summary>
    [CustomEditor(typeof(AlpsShowClip))]
    public sealed class AlpsShowClipEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var clip = target as AlpsShowClip;
            if (clip == null)
            {
                return;
            }

            var sequence = clip.sequence ?? new AlpsSequence();
            EditorGUILayout.LabelField(AlpsStrings.Tr("seq.clip.title"), EditorStyles.boldLabel);
            foreach (var line in Summary(sequence))
            {
                EditorGUILayout.LabelField(line, EditorStyles.wordWrappedLabel);
            }

            EditorGUILayout.Space(4f);
            if (targets.Length > 1)
            {
                EditorGUILayout.HelpBox(AlpsStrings.Tr("seq.clip.several"), MessageType.None);
                return;
            }

            // Without a director in the open scenes the window could only show another show.
            var director = DirectorOf(clip);
            if (director == null)
            {
                EditorGUILayout.HelpBox(AlpsStrings.Tr("seq.clip.noDirector"), MessageType.Info);
            }

            using (new EditorGUI.DisabledScope(director == null))
            {
                if (GUILayout.Button(new GUIContent(AlpsStrings.Tr("seq.clip.open"), AlpsStrings.Tr("seq.clip.open.tip")), GUILayout.Height(24f)))
                {
                    Open(clip);
                }
            }
        }

        /// <summary>The lines of the summary: tracks and notes, tempo, length and the reference audio.</summary>
        public static string[] Summary(AlpsSequence sequence)
        {
            var culture = CultureInfo.InvariantCulture;
            var changes = sequence.tempoChanges != null ? sequence.tempoChanges.Count : 0;
            var end = sequence.EndBeat();
            var bars = Mathf.CeilToInt(Mathf.Max(0f, end) / AlpsTempoMap.BeatsPerBar);
            var tempo = changes > 0
                ? AlpsStrings.Tr("seq.clip.tempoChanges", sequence.bpm.ToString("0.###", culture), changes)
                : AlpsStrings.Tr("seq.clip.tempo", sequence.bpm.ToString("0.###", culture));
            return new[]
            {
                AlpsStrings.Tr("seq.clip.counts", sequence.tracks.Count, sequence.notes.Count),
                tempo + "  " + AlpsStrings.Tr("seq.clip.firstBeat", sequence.firstBeatSeconds.ToString("0.###", culture)),
                AlpsStrings.Tr("seq.clip.length", bars, sequence.DurationSeconds().ToString("0.##", culture)),
                sequence.referenceAudio != null
                    ? AlpsStrings.Tr("seq.clip.audio", sequence.referenceAudio.name)
                    : AlpsStrings.Tr("seq.clip.noAudio"),
            };
        }

        /// <summary>
        /// Opens the ALPS Timeline on <paramref name="clip"/>'s show: through the director the
        /// Timeline window previews when it plays the clip, else the first director of the open
        /// scenes whose show it is. Null, and nothing opened, when no director plays it.
        /// </summary>
        public static AlpsSequencerWindow Open(AlpsShowClip clip)
        {
            var director = DirectorOf(clip);
            return director != null ? AlpsSequencerWindow.Open(director) : null;
        }

        public static PlayableDirector DirectorOf(AlpsShowClip clip)
        {
            var inspected = TimelineEditor.inspectedDirector;
            if (inspected != null && AlpsShowTrack.FindClipAsset(inspected) == clip)
            {
                return inspected;
            }

            foreach (var director in AlpsSequencerDocument.AllDirectors())
            {
                if (AlpsShowTrack.FindClipAsset(director) == clip)
                {
                    return director;
                }
            }

            return null;
        }
    }
}
