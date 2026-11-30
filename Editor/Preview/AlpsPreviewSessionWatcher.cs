using UnityEditor;
using UnityEditor.Timeline;
using UnityEngine.Playables;
using Object = UnityEngine.Object;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// Notices when the editor leaves animation mode, which is how the Timeline window ends a
    /// preview, so the preview driver puts the fixtures back and forgets the defaults it
    /// captured; shows every undo and redo on the lights at once (<see cref="OnUndoRedo"/>);
    /// and keeps the Timeline window's preview of a show on through an undo, a redo and the
    /// selection changes of the ALPS Timeline window (<see cref="Guard"/>).
    /// </summary>
    [InitializeOnLoad]
    internal static class AlpsPreviewSessionWatcher
    {
        /// <summary>
        /// How many editor updates a guard lasts once the calls the editor put off until after
        /// the change have run, and how many it lasts at most should they never run.
        /// </summary>
        private const int GuardUpdates = 3;
        private const int GuardUpdatesAtMost = 120;

        private static bool _wasInAnimationMode;

        /// <summary>The director whose show the Timeline window previewed when last looked, its time then and whether it played, or null.</summary>
        private static PlayableDirector _previewed;
        private static double _previewedTime;
        private static bool _previewedPlaying;

        /// <summary>
        /// The editor updates left for which the preview remembered is kept on, those left at
        /// most, whether the calls put off until after the change are still to run, and the
        /// editor's selection as last seen.
        /// </summary>
        private static int _guard;
        private static int _guardAtMost;
        private static bool _awaitingDelayed;
        private static Object _active;

        static AlpsPreviewSessionWatcher()
        {
            EditorApplication.update += Poll;
            Undo.undoRedoPerformed += OnUndoRedo;
            Selection.selectionChanged += OnSelectionChanged;
            _active = Selection.activeObject;
        }

        internal static void Poll()
        {
            if (_guard > 0)
            {
                ResumePreview();
                if (_guard > 0 && (!_awaitingDelayed || --_guardAtMost <= 0))
                {
                    _guard--;
                }
            }

            var inAnimationMode = AnimationMode.InAnimationMode();
            if (_wasInAnimationMode && !inAnimationMode)
            {
                AlpsPreviewDriver.EndPreviewSession();
            }

            _wasInAnimationMode = inAnimationMode;

            // While guarded, the preview to keep is the one from before the change.
            if (_guard == 0)
            {
                RememberPreview();
            }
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
            Guard();
            var director = TimelineEditor.inspectedDirector;
            if (director != null && AlpsShowTrack.Find(director) != null)
            {
                AlpsSequencerTransport.ShowUndo(director);
            }
        }

        /// <summary>
        /// The ALPS Timeline window selecting notes makes its selection object the editor's
        /// selection. That, and any change of the selection an undo or a redo makes, is kept from
        /// ending the Timeline window's preview (<see cref="Guard"/>); anything else selected is
        /// left to the Timeline window.
        /// </summary>
        private static void OnSelectionChanged()
        {
            var before = _active;
            var active = Selection.activeObject;
            _active = active;
            if (Undo.isProcessing)
            {
                // The undo is not done yet; its handler turns the preview on again once it is,
                // so the lights show what it left.
                _guard = _previewed != null ? GuardUpdates : 0;
            }
            else if (active is AlpsSequencerSelection || (before is AlpsSequencerSelection && before == null))
            {
                Guard();
            }
            else
            {
                _guard = 0;
            }
        }

        /// <summary>
        /// Keeps the Timeline window's preview of a show on as it was before an undo, a redo or a
        /// selection change of the ALPS Timeline window. The Timeline window ends its preview when,
        /// unlocked and without focus, it sees the editor's selection change to anything but a
        /// Timeline or a GameObject, and, in a call it puts off until later, when an undo or a
        /// redo brings back its record of what it shows, which it merges into the steps around a
        /// selection; either would put the lights back to the authored scene and stop playback
        /// in the middle of editing the show. The preview is turned on again at the time it had,
        /// playing when it played, while the Timeline window shows its director. Which handler
        /// runs first is not known, so this looks now, after the calls put off, and on the
        /// editor updates after them.
        /// </summary>
        private static void Guard()
        {
            if (_previewed == null)
            {
                return;
            }

            _guard = GuardUpdates;
            _guardAtMost = GuardUpdatesAtMost;
            _awaitingDelayed = true;
            EditorApplication.delayCall -= AfterDelayed;
            EditorApplication.delayCall += AfterDelayed;
            ResumePreview();
        }

        private static void AfterDelayed()
        {
            _awaitingDelayed = false;
            if (_guard > 0)
            {
                ResumePreview();
                _guard = GuardUpdates;
            }
        }

        private static void ResumePreview()
        {
            var director = _previewed;
            if (director == null)
            {
                _guard = 0;
                return;
            }

            // The Timeline window turned to another director is left alone. An undo of the
            // director itself takes its graph away after the undo, which the Timeline window
            // builds again only when it draws, so a preview without one is evaluated again too.
            if (AlpsSequencerTransport.IsAttached(director)
                && (!AlpsSequencerTransport.IsPreviewing(director) || !director.playableGraph.IsValid()))
            {
                AlpsSequencerTransport.Resume(director, _previewedTime, _previewedPlaying);
            }
        }

        private static void RememberPreview()
        {
            var director = TimelineEditor.inspectedDirector;
            if (director == null || !AlpsSequencerTransport.IsPreviewing(director) || AlpsShowTrack.Find(director) == null)
            {
                _previewed = null;
                return;
            }

            _previewed = director;
            _previewedTime = director.time;
            _previewedPlaying = director.state == PlayState.Playing;
        }
    }
}
