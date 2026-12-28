using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// What Unity's Inspector shows for an ALPS Timeline window's selection
    /// (<see cref="AlpsSequencerSelection"/>): the cards of the selected notes or of the track
    /// last touched, built by <see cref="AlpsSequencerInspector"/>, under a header that names
    /// them. Every Inspector that shows the selection, locked ones too, holds an editor of its
    /// own, whose cards follow the window as the ones of the others do.
    /// </summary>
    [CustomEditor(typeof(AlpsSequencerSelection))]
    public sealed class AlpsSequencerSelectionEditor : UnityEditor.Editor
    {
        private const float HeaderHeight = 44f;
        private const float ChipSize = 22f;

        private static GUIStyle _titleStyle;
        private static GUIStyle _subtitleStyle;

        /// <summary>The cards this editor shows, or null until they are built or when the window has gone.</summary>
        internal AlpsSequencerInspector Cards { get; private set; }

        private AlpsSequencerWindow Window => target is AlpsSequencerSelection selection ? selection.Window : null;

        private string _heading;
        private string _subtitle;
        private AlpsEffectKind? _kind;

        public override VisualElement CreateInspectorGUI()
        {
            var cards = new AlpsSequencerInspector(target as AlpsSequencerSelection);
            cards.Rebuilt += OnRebuilt;
            Cards = cards;
            cards.Rebuild();
            return cards;
        }

        /// <summary>The header names what the cards were built for, worked out once per build rather than per repaint.</summary>
        private void OnRebuilt()
        {
            _heading = AlpsSequencerInspector.Heading(Window, out _subtitle, out _kind);
            Repaint();
        }

        /// <summary>
        /// The header names what is selected (the kind and count of the notes, or the track),
        /// not the selection object, and has nothing to open, reset or look up.
        /// </summary>
        protected override void OnHeaderGUI()
        {
            if (_heading == null)
            {
                _heading = AlpsSequencerInspector.Heading(Window, out _subtitle, out _kind);
            }

            var title = _heading;
            var subtitle = _subtitle;
            var kind = _kind;
            var rect = GUILayoutUtility.GetRect(1f, HeaderHeight, GUILayout.ExpandWidth(true));
            if (Event.current.type != EventType.Repaint)
            {
                return;
            }

            if (_titleStyle == null)
            {
                _titleStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 13, clipping = TextClipping.Clip };
                _subtitleStyle = new GUIStyle(EditorStyles.miniLabel) { clipping = TextClipping.Clip };
            }

            GUIStyle background = "In BigTitle";
            background.Draw(rect, GUIContent.none, false, false, false, false);
            var chip = new Rect(rect.x + 10f, rect.y + (rect.height - ChipSize) * 0.5f, ChipSize, ChipSize);
            EditorGUI.DrawRect(chip, kind.HasValue ? AlpsSequencerView.KindColor(kind.Value) : new Color(0.45f, 0.45f, 0.45f));
            var textX = chip.xMax + 10f;
            var width = Mathf.Max(0f, rect.xMax - textX - 6f);
            _titleStyle.Draw(new Rect(textX, rect.y + 6f, width, 18f), new GUIContent(title), false, false, false, false);
            _subtitleStyle.Draw(new Rect(textX, rect.y + 24f, width, 14f), new GUIContent(subtitle), false, false, false, false);
        }
    }
}
