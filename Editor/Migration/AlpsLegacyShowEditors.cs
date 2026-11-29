using UnityEditor;
using UnityEngine;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// What Unity's inspector shows for the parts of a show made the old way: a lighting track,
    /// one of its clips, or a clip profile. None of them plays any more, so instead of their
    /// settings the inspector says so and offers the window that converts them into an ALPS
    /// show (<see cref="AlpsShowConversionWindow"/>). The data stays as it is for the converter
    /// to read. Timeline's clip inspector calls only the IMGUI inspector, so these draw in IMGUI.
    /// </summary>
    internal static class AlpsLegacyShowNotice
    {
        public static void Draw(string messageKey)
        {
            EditorGUILayout.HelpBox(AlpsStrings.Tr(messageKey), MessageType.Warning);
            EditorGUILayout.Space(2f);
            if (GUILayout.Button(new GUIContent(AlpsStrings.Tr("legacy.convert"), AlpsStrings.Tr("legacy.convert.tip")), GUILayout.Height(24f)))
            {
                AlpsShowConversionWindow.Open();
            }
        }
    }

    [CustomEditor(typeof(AlpsLightingClip))]
    [CanEditMultipleObjects]
    internal sealed class AlpsLightingClipEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            AlpsLegacyShowNotice.Draw("legacy.clip");
        }
    }

    [CustomEditor(typeof(AlpsLightingTrack))]
    [CanEditMultipleObjects]
    internal sealed class AlpsLightingTrackEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            AlpsLegacyShowNotice.Draw("legacy.track");
        }
    }

    [CustomEditor(typeof(AlpsClipProfile))]
    [CanEditMultipleObjects]
    internal sealed class AlpsClipProfileEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            AlpsLegacyShowNotice.Draw("legacy.profile");
        }
    }
}
