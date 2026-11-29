using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// The tempo changes of the sequence, as markers on the ruler: one is added from the ruler's
    /// context menu, dragged along it on the grid (Alt for none), its tempo typed after a double
    /// click, and deleted from its own menu. Notes keep their beats, so they keep their place
    /// on the grid while the music under them runs faster or slower; the ruler stays in beats,
    /// and the waveform and the playhead follow the new tempo map.
    /// </summary>
    public sealed class AlpsTempoMarkers
    {
        private readonly AlpsSequencerView _view;
        private readonly IAlpsSequencerHost _host;
        private readonly List<VisualElement> _markers = new List<VisualElement>();
        private readonly AlpsNumberBox _editor;
        private int _editing = -1;
        private float _editingBeat;

        private int _dragIndex = -1;
        private int _originIndex = -1;
        private int _pointer = -1;
        private float _grab;
        private bool _changed;
        private List<AlpsTempoChange> _original;

        public AlpsTempoMarkers(AlpsSequencerView view, IAlpsSequencerHost host)
        {
            _view = view;
            _host = host;
            _editor = new AlpsNumberBox("BPM", "0.###") { name = "alps-seq-tempo-edit" };
            _editor.Limit = new Vector2(AlpsSequence.MinBpm, AlpsSequence.MaxBpm);
            _editor.AddToClassList("alps-seq__tempo-edit");
            _editor.style.display = DisplayStyle.None;
            _editor.RegisterValueChangedCallback(evt =>
            {
                if (AlpsSequencerInspector.IsOwnChange(evt, _editor))
                {
                    SetBpm(_editing, evt.newValue);
                }
            });
            _editor.RegisterCallback<FocusOutEvent>(_ => _editor.schedule.Execute(StopEditing));
            _editor.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode == KeyCode.Escape)
                {
                    StopEditing();
                    evt.StopPropagation();
                }
            });
            view.RulerOverlay.Add(_editor);

            view.Ruler.RegisterCallback<PointerDownEvent>(OnRulerDown);
            view.ViewChanged += Layout;
            view.ModelChanged += Layout;
        }

        private AlpsSequence Sequence => _host.Document != null ? _host.Document.Sequence : null;

        private float Grid => AlpsSequenceEditing.Grid(Sequence);

        /// <summary>The marker element of the change at <paramref name="index"/>, while it is in view.</summary>
        internal VisualElement MarkerOf(int index)
        {
            foreach (var marker in _markers)
            {
                if (marker.style.display != DisplayStyle.None && marker.userData is int at && at == index)
                {
                    return marker;
                }
            }

            return null;
        }

        /// <summary>The box a tempo is typed into, while one is edited.</summary>
        internal AlpsNumberBox Editor => _editor;

        internal int Editing => _editing;

        // --- Placing ---

        private void Layout()
        {
            var sequence = Sequence;
            var count = 0;
            if (sequence != null && sequence.tempoChanges != null)
            {
                var width = _view.ViewWidth;
                for (var i = 0; i < sequence.tempoChanges.Count; i++)
                {
                    var change = sequence.tempoChanges[i];
                    var x = _view.BeatToX(change.beat);
                    if (x < -60f || x > width + 2f)
                    {
                        continue;
                    }

                    if (count >= _markers.Count)
                    {
                        _markers.Add(CreateMarker());
                    }

                    var marker = _markers[count++];
                    marker.userData = i;
                    marker.style.display = DisplayStyle.Flex;
                    marker.style.left = Mathf.Round(x);
                    marker.Q<Label>().text = Format(change.bpm);
                    marker.tooltip = AlpsStrings.Tr("seq.tempo.marker.tip", Format(change.bpm));
                    marker.EnableInClassList("alps-seq__tempo--dragging", i == _dragIndex);
                }
            }

            for (var i = count; i < _markers.Count; i++)
            {
                _markers[i].style.display = DisplayStyle.None;
            }

            PlaceEditor();
        }

        private static string Format(float bpm)
        {
            return bpm.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private VisualElement CreateMarker()
        {
            var marker = new VisualElement { name = "alps-seq-tempo-marker" };
            marker.AddToClassList("alps-seq__tempo");
            var line = new VisualElement { pickingMode = PickingMode.Ignore };
            line.AddToClassList("alps-seq__tempo-line");
            marker.Add(line);
            var label = new Label { pickingMode = PickingMode.Ignore };
            label.AddToClassList("alps-seq__tempo-label");
            marker.Add(label);
            marker.RegisterCallback<PointerDownEvent>(evt => OnMarkerDown(marker, evt));
            marker.RegisterCallback<PointerMoveEvent>(evt => OnMarkerMove(marker, evt));
            marker.RegisterCallback<PointerUpEvent>(evt => OnMarkerUp(marker, evt));
            marker.RegisterCallback<PointerCaptureOutEvent>(_ => EndDrag());
            _view.RulerOverlay.Insert(0, marker);
            return marker;
        }

        // --- The ruler's menu ---

        private void OnRulerDown(PointerDownEvent evt)
        {
            var sequence = Sequence;
            if (evt.button != 1 || sequence == null)
            {
                return;
            }

            var x = _view.Ruler.WorldToLocal(evt.position).x;
            ShowRulerMenu(x, evt.altKey);
            evt.StopPropagation();
        }

        /// <summary>The ruler's context menu at <paramref name="x"/>: a tempo change there, on the grid unless <paramref name="free"/>.</summary>
        internal void ShowRulerMenu(float x, bool free)
        {
            var sequence = Sequence;
            if (sequence == null)
            {
                return;
            }

            var beat = AlpsSequenceEditing.Rnd(AlpsSequenceEditing.Snap(_view.XToBeat(x), Grid, free));
            var menu = new AlpsSequencerMenu();
            if (beat > AlpsNote.Epsilon)
            {
                menu.AddItem(AlpsStrings.Tr("seq.tempo.add"), false, () => AddChange(beat));
            }
            else
            {
                menu.AddDisabledItem(AlpsStrings.Tr("seq.tempo.add.before"));
            }

            menu.ShowAsContext();
        }

        /// <summary>A tempo change at <paramref name="beat"/>, at the tempo the music has there, whose tempo is then typed.</summary>
        public void AddChange(float beat)
        {
            var index = -1;
            _view.Edit("Add ALPS Tempo Change", s =>
            {
                index = AlpsTempoMap.SetChange(s, beat, AlpsTempoMap.TempoAt(s, beat));
                return index >= 0;
            });
            if (index >= 0)
            {
                BeginEditBpm(index);
            }
        }

        // --- One marker ---

        private void OnMarkerDown(VisualElement marker, PointerDownEvent evt)
        {
            if (!(marker.userData is int index))
            {
                return;
            }

            evt.StopPropagation();
            if (evt.button == 1)
            {
                ShowMarkerMenu(index);
                return;
            }

            if (evt.button != 0)
            {
                return;
            }

            if (evt.clickCount >= 2)
            {
                BeginEditBpm(index);
                return;
            }

            var sequence = Sequence;
            if (sequence == null || index >= sequence.tempoChanges.Count)
            {
                return;
            }

            _pointer = evt.pointerId;
            marker.CapturePointer(evt.pointerId);
            _grab = _view.BeatToX(sequence.tempoChanges[index].beat) - _view.Ruler.WorldToLocal(evt.position).x;
            BeginDrag(index);
        }

        private void OnMarkerMove(VisualElement marker, PointerMoveEvent evt)
        {
            if (_pointer != evt.pointerId || !marker.HasPointerCapture(evt.pointerId))
            {
                return;
            }

            DragTo(_view.Ruler.WorldToLocal(evt.position).x + _grab, evt.altKey);
            evt.StopPropagation();
        }

        private void OnMarkerUp(VisualElement marker, PointerUpEvent evt)
        {
            if (_pointer != evt.pointerId)
            {
                return;
            }

            if (marker.HasPointerCapture(evt.pointerId))
            {
                marker.ReleasePointer(evt.pointerId);
            }

            EndDrag();
            evt.StopPropagation();
        }

        /// <summary>Begins dragging the change at <paramref name="index"/>: the whole drag is one undo step.</summary>
        internal void BeginDrag(int index)
        {
            var sequence = Sequence;
            if (sequence == null || index < 0 || index >= sequence.tempoChanges.Count)
            {
                return;
            }

            EndDrag();
            if (!_view.BeginDragEdit("Move ALPS Tempo Change"))
            {
                return;
            }

            _dragIndex = index;
            _originIndex = index;
            _changed = false;
            _original = new List<AlpsTempoChange>();
            foreach (var change in sequence.tempoChanges)
            {
                _original.Add(new AlpsTempoChange(change));
            }
        }

        /// <summary>
        /// Moves the dragged change to the beat at <paramref name="x"/>, on the grid unless
        /// <paramref name="free"/>, and never onto beat 0 or before it, where the tempo is the base
        /// tempo. Changes it passes over stay as they were; only where it is let go does it
        /// take the place of one on the same beat.
        /// </summary>
        internal void DragTo(float x, bool free)
        {
            var sequence = Sequence;
            if (sequence == null || _dragIndex < 0 || _original == null)
            {
                return;
            }

            var grid = Grid;
            var beat = AlpsSequenceEditing.Snap(_view.XToBeat(x), grid, free);
            beat = AlpsSequenceEditing.Rnd(Math.Max(beat, free ? 0.001 : grid));
            sequence.tempoChanges = new List<AlpsTempoChange>();
            foreach (var change in _original)
            {
                sequence.tempoChanges.Add(new AlpsTempoChange(change));
            }

            _changed = Mathf.Abs((float)beat - _original[_originIndex].beat) > AlpsNote.Epsilon;
            _dragIndex = _changed ? AlpsTempoMap.MoveChange(sequence, _originIndex, (float)beat) : _originIndex;

            _view.PreviewEdit(System.Array.Empty<AlpsNote>());
        }

        /// <summary>
        /// Lets go of a drag without a step, and closes the box a tempo is typed into, as after an
        /// undo: both hold a change by its place in the list, which the undo may have given to
        /// another.
        /// </summary>
        internal void AbortDrag()
        {
            if (_dragIndex >= 0)
            {
                foreach (var marker in _markers)
                {
                    if (_pointer >= 0 && marker.HasPointerCapture(_pointer))
                    {
                        marker.ReleasePointer(_pointer);
                    }
                }

                _dragIndex = -1;
                _originIndex = -1;
                _pointer = -1;
                _original = null;
                _changed = false;
            }

            StopEditing();
        }

        /// <summary>Ends the drag: one undo step when the change moved.</summary>
        internal void EndDrag()
        {
            if (_dragIndex < 0)
            {
                return;
            }

            _dragIndex = -1;
            _originIndex = -1;
            _pointer = -1;
            _original = null;
            _view.EndDragEdit(_changed);
        }

        private void ShowMarkerMenu(int index)
        {
            var menu = new AlpsSequencerMenu();
            menu.AddItem(AlpsStrings.Tr("seq.tempo.edit"), false, () => BeginEditBpm(index));
            menu.AddSeparator(string.Empty);
            menu.AddItem(AlpsStrings.Tr("seq.tempo.delete"), false, () => RemoveChange(index));
            menu.ShowAsContext();
        }

        public void RemoveChange(int index)
        {
            StopEditing();
            _view.Edit("Delete ALPS Tempo Change", s => AlpsTempoMap.RemoveChangeAt(s, index));
        }

        // --- Typing a tempo ---

        /// <summary>Shows the box the tempo of the change at <paramref name="index"/> is typed into, over its marker.</summary>
        public void BeginEditBpm(int index)
        {
            var sequence = Sequence;
            if (sequence == null || index < 0 || index >= sequence.tempoChanges.Count)
            {
                return;
            }

            _editing = index;
            _editingBeat = sequence.tempoChanges[index].beat;
            _editor.SetValueWithoutNotify(sequence.tempoChanges[index].bpm);
            _editor.style.display = DisplayStyle.Flex;
            _editor.BringToFront();
            PlaceEditor();
            var text = _editor.Q<TextField>();
            text?.schedule.Execute(() => text.Focus());
        }

        private void PlaceEditor()
        {
            var sequence = Sequence;
            if (_editing < 0 || sequence == null || _editing >= sequence.tempoChanges.Count)
            {
                if (_editing >= 0)
                {
                    StopEditing();
                }

                return;
            }

            _editor.style.left = Mathf.Round(_view.BeatToX(sequence.tempoChanges[_editing].beat)) + 2f;
        }

        private void StopEditing()
        {
            _editing = -1;
            _editor.style.display = DisplayStyle.None;
        }

        private void SetBpm(int index, float bpm)
        {
            if (index < 0)
            {
                return;
            }

            _view.Edit("Change ALPS Tempo", s =>
            {
                // The change the box was opened on, which is still the one at its place.
                if (index >= s.tempoChanges.Count || Mathf.Abs(s.tempoChanges[index].beat - _editingBeat) > AlpsNote.Epsilon)
                {
                    return false;
                }

                var tempo = AlpsTempoMap.Tempo(bpm);
                if (Mathf.Abs(tempo - s.tempoChanges[index].bpm) < 1e-6f)
                {
                    return false;
                }

                s.tempoChanges[index].bpm = tempo;
                return true;
            });
            StopEditing();
        }
    }
}
