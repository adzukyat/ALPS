using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// The window's selection in Unity's Inspector: the window makes its
    /// <see cref="AlpsSequencerSelection"/> the editor's selection while notes or a track are
    /// selected in it, the editor's selection moving on to anything else clears the window's,
    /// and an undo or a redo that takes the selection object away or brings it back takes the
    /// window's selection with it.
    /// </summary>
    public sealed partial class AlpsSequencerWindow
    {
        /// <summary>What Unity's Inspector shows the window's selection through, and whether it was the editor's selection when last looked.</summary>
        [SerializeField] private AlpsSequencerSelection selectionObject;
        [SerializeField] private bool selectionShown;

        /// <summary>What the window had selected each time the editor's selection left the selection object, for the undo (or redo) that brings it back.</summary>
        private readonly List<SelectionSnapshot> _undoSelections = new List<SelectionSnapshot>();
        private readonly List<SelectionSnapshot> _redoSelections = new List<SelectionSnapshot>();
        private bool _followingEditor;

        /// <summary>Whether an undo or a redo is being followed, during which the window's selection waits for it to be done.</summary>
        private bool _inUndo;

        /// <summary>The editor updates so far, and the undo group of the last step an edit of the window made, with the update it came in.</summary>
        private int _updates;
        private int _stepGroup = -1;
        private int _stepUpdate = -1;

        private sealed class SelectionSnapshot
        {
            public List<int> notes;
            public AlpsSequencerState.Row row;
        }

        private void OnDestroy()
        {
            if (selectionObject == null)
            {
                return;
            }

            // The editor's selection is left on the object, which goes: selecting nothing
            // instead would be a step of the undo history, which the next undo after closing
            // would take back rather than the last edit.
            DestroyImmediate(selectionObject);
            selectionObject = null;
        }

        // --- The selection in Unity's Inspector ---

        /// <summary>The object Unity's Inspector shows the window's selection through, one per window and never saved.</summary>
        public AlpsSequencerSelection SelectionObject => EnsureSelectionObject();

        private AlpsSequencerSelection EnsureSelectionObject()
        {
            if (selectionObject == null)
            {
                selectionObject = AlpsSequencerSelection.Create(this);
            }
            else if (selectionObject.Window != this)
            {
                selectionObject.Attach(this);
            }

            return selectionObject;
        }

        /// <summary>Whether the window has something selected for the Inspector: notes, or the track last touched.</summary>
        private bool HasSelection => _document != null && (state.Selection.Count > 0 || state.ActiveRow.IsSet);

        /// <summary>Whether the editor's selection is the window's selection object.</summary>
        private bool ShowsSelection => selectionObject != null && Selection.activeObject == selectionObject;

        /// <summary>
        /// The window's selection changed through the window: the selection object becomes the
        /// editor's selection when there is one. With none left it stays the editor's selection,
        /// whose Inspector then says what to select, so a delete or an Escape records no
        /// selection of its own and the next click in the window none either.
        /// </summary>
        private void OnStateSelectionChanged()
        {
            if (_followingEditor || _inUndo)
            {
                return;
            }

            if (HasSelection && !ShowsSelection)
            {
                SelectInEditor();
            }
        }

        /// <summary>An edit of the window made an undo step, which a selection right after it in the same event joins.</summary>
        private void NoteStep()
        {
            // A step left open for the next edit to join (colours picked one after another) is
            // still the current group.
            if (_inUndo || _document == null || _document.StepOpen)
            {
                _stepGroup = -1;
                return;
            }

            _stepGroup = Undo.GetCurrentGroup() - 1;
            _stepUpdate = _updates;
        }

        /// <summary>
        /// Selects the selection object again when the one the window had before a domain reload
        /// or play mode was the editor's selection and did not come through.
        /// </summary>
        private void SelectAgain()
        {
            if (selectionShown && !ShowsSelection)
            {
                selectionShown = false;
                if (HasSelection)
                {
                    SelectInEditor();
                }
            }
        }

        private void SelectInEditor()
        {
            selectionShown = true;
            _redoSelections.Clear();
            Selection.activeObject = EnsureSelectionObject();
            CloseSelectionStep();
        }

        /// <summary>
        /// Gives the undo step Unity records for a selection its place: inside an edit it is part
        /// of the edit's step; right after one, in the same event (a target set, then its track
        /// selected), it joins that step, so one undo takes both back; otherwise it is a step of
        /// its own, kept apart from an edit that may follow in the same event.
        /// </summary>
        private void CloseSelectionStep()
        {
            if (_document != null && _document.InEdit)
            {
                return;
            }

            if (_stepUpdate == _updates && _stepGroup >= 0 && _stepGroup == Undo.GetCurrentGroup() - 1)
            {
                Undo.CollapseUndoOperations(_stepGroup);
            }

            Undo.IncrementCurrentGroup();
        }

        /// <summary>
        /// An undo or a redo: the window brings its show to what it left, and then its selection
        /// to the editor's, which the step may have changed too.
        /// </summary>
        private void OnUndoRedo(in UndoRedoInfo info)
        {
            // What was selected before the undo took notes away, should the step take the
            // selection object away as well.
            var before = Snapshot();
            _inUndo = true;
            try
            {
                AfterUndoRedo();
            }
            finally
            {
                _inUndo = false;
            }

            FollowEditorSelection(!info.isRedo, info.isRedo, before);
        }

        /// <summary>
        /// Brings the window's selection to the editor's: when the selection object stopped being
        /// the editor's selection, the window's (<paramref name="before"/> a step changed it) is
        /// kept aside and cleared; when an undo or a redo brought it back, what was kept aside
        /// when that step left it comes back. <paramref name="undo"/> and <paramref name="redo"/>
        /// tell what moved it.
        /// </summary>
        private void FollowEditorSelection(bool undo, bool redo, SelectionSnapshot before = null)
        {
            // Into play mode or out of it, and before the window is built again after a domain
            // reload, the editor puts its selection back by itself; the window keeps its own.
            if (_view == null || EditorApplication.isPlayingOrWillChangePlaymode != EditorApplication.isPlaying)
            {
                return;
            }

            var shown = ShowsSelection;
            if (shown != selectionShown)
            {
                selectionShown = shown;
                if (!shown)
                {
                    (undo ? _redoSelections : _undoSelections).Add(before ?? Snapshot());
                    if (!undo && !redo)
                    {
                        _redoSelections.Clear();
                    }

                    SetSelection(null);
                    return;
                }

                var kept = redo ? _redoSelections : undo ? _undoSelections : null;
                if (kept != null && kept.Count > 0)
                {
                    SetSelection(kept[kept.Count - 1]);
                    kept.RemoveAt(kept.Count - 1);
                }
            }
        }

        private SelectionSnapshot Snapshot()
        {
            return new SelectionSnapshot { notes = new List<int>(state.Selection), row = state.ActiveRow };
        }

        /// <summary>Gives the window <paramref name="snapshot"/>'s selection, as far as the show still has it, or none.</summary>
        private void SetSelection(SelectionSnapshot snapshot)
        {
            _followingEditor = true;
            try
            {
                var sequence = _document != null ? _document.Sequence : null;
                if (snapshot == null || sequence == null)
                {
                    state.ClearSelection();
                    state.ClearRow();
                }
                else
                {
                    state.Select(snapshot.notes.Where(id => sequence.FindNote(id) != null));
                    var track = snapshot.row.IsSet ? sequence.FindTrack(snapshot.row.track) : null;
                    if (track != null && (!snapshot.row.lane || track.HasLane(snapshot.row.kind)))
                    {
                        state.SetRow(track.id, snapshot.row.lane ? snapshot.row.kind : (AlpsEffectKind?)null);
                    }
                    else
                    {
                        state.ClearRow();
                    }
                }
            }
            finally
            {
                _followingEditor = false;
            }

            _view?.Refresh();
        }
    }
}
