using UnityEditor;
using UnityEditor.Timeline;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// Notices when the editor leaves animation mode, which is how the Timeline window ends a
    /// preview, so the preview driver puts the fixtures back and forgets the defaults it
    /// captured; and shows every undo and redo on the lights at once (<see cref="OnUndoRedo"/>).
    /// </summary>
    [InitializeOnLoad]
    internal static class AlpsPreviewSessionWatcher
    {
        private static bool _wasInAnimationMode;

        static AlpsPreviewSessionWatcher()
        {
            EditorApplication.update += Poll;
            Undo.undoRedoPerformed += OnUndoRedo;
        }

        internal static void Poll()
        {
            var inAnimationMode = AnimationMode.InAnimationMode();
            if (_wasInAnimationMode && !inAnimationMode)
            {
                AlpsPreviewDriver.EndPreviewSession();
            }

            _wasInAnimationMode = inAnimationMode;
        }

        /// <summary>
        /// An undo or a redo can bring back anything a show is compiled from (the sequence, a
        /// target the director resolves, the fixtures below a container, the show clip's place),
        /// whether or not the ALPS Timeline window is open, so every preview compiles again, and
        /// the director the Timeline window previews is evaluated now rather than when its
        /// playhead next moves.
        /// </summary>
        internal static void OnUndoRedo()
        {
            AlpsPreviewDriver.MarkDirty();
            var director = TimelineEditor.inspectedDirector;
            if (director != null && AlpsShowTrack.Find(director) != null)
            {
                AlpsSequencerTransport.ShowUndo(director);
            }
        }
    }
}
