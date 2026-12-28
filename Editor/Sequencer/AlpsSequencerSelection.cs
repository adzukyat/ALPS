using UnityEngine;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// What is selected in an ALPS Timeline window, as an object Unity's Inspector can show:
    /// the window makes it the editor's selection while notes or a track are selected in it,
    /// and its editor (<see cref="AlpsSequencerSelectionEditor"/>) shows their cards, the way
    /// Timeline shows a selected clip. One per window, never saved; it holds nothing but the
    /// window it stands for, which keeps the selection itself.
    /// </summary>
    public sealed class AlpsSequencerSelection : ScriptableObject
    {
        /// <summary>The name Unity's undo history gives its selection, "Select ALPS Timeline Selection".</summary>
        public const string ObjectName = "ALPS Timeline Selection";

        [SerializeField] private AlpsSequencerWindow window;

        /// <summary>The window whose selection this is, or null once the window has gone.</summary>
        public AlpsSequencerWindow Window => window;

        /// <summary>A new selection object for <paramref name="owner"/>, kept out of scenes, assets and builds.</summary>
        internal static AlpsSequencerSelection Create(AlpsSequencerWindow owner)
        {
            var selection = CreateInstance<AlpsSequencerSelection>();
            selection.name = ObjectName;
            selection.hideFlags = HideFlags.DontSave;
            selection.window = owner;
            return selection;
        }

        internal void Attach(AlpsSequencerWindow owner)
        {
            window = owner;
        }
    }
}
