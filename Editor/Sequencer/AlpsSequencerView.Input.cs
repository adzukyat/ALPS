using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Cursor = UnityEngine.UIElements.Cursor;

namespace AdzukiSoft.ALPS.Editor
{
    public sealed partial class AlpsSequencerView
    {
        /// <summary>How many times a note or a group can be set to play from a menu, itself included.</summary>
        private static readonly int[] RepeatChoices = { 1, 2, 4, 8, 16 };

        private const double DoubleClickSeconds = 0.45;

        internal enum HitType
        {
            None,
            Empty,
            Note,
            Copy,
            Block,
            Group,
        }

        /// <summary>What lies under the pointer on the lanes.</summary>
        internal struct Hit
        {
            public HitType type;
            public RowInfo row;
            public AlpsNote note;
            public AlpsNoteCopy copy;
            public AlpsSummaryBlock block;
            public AlpsGroupSpan group;
            /// <summary>body, l, r, handle, gloop, gspan or gr.</summary>
            public string role;
            /// <summary>The handles that lie on each other under the pointer, in the order the note places them: a drag to the left takes the first, to the right the last.</summary>
            public List<AlpsHandleRole> stack;
        }

        private sealed class Drag
        {
            public string type;
            public int pointerId;
            public Vector2 start;
            public double startBeat;
            public float startContentY;
            public float s0;
            public float e0;
            public bool moved;
            public bool stretch;
            public bool add;
            public HashSet<int> baseSelection;
            public double low;
            public double high;
            public int id;
            public AlpsHandleRole role;
            public List<AlpsHandleRole> stack;
            public string groupRole;
            public int groupId;
            public bool repeats;
            public List<int> ids;
            public List<KeyValuePair<AlpsNote, Vector2>> orig;
            public List<KeyValuePair<AlpsNoteGroup, float>> groupOrig;

            /// <summary>The notes the drag changes, taken when it starts: nothing joins or leaves the sequence while it goes on, so a move need not look for them.</summary>
            public List<AlpsNote> notes;
        }

        private sealed class RowDrag
        {
            public int id;
            public float y0;
            public bool on;
            public VisualElement header;
            public int? slot;
            public int pointerId;
        }

        private Drag _drag;
        private RowDrag _rowDrag;
        private int _hoverNote;
        private int _hoverGroup;
        private int _hoverTrack;
        private bool _dropActive;
        private double _lastDownTime = -10.0;
        private Vector2 _lastDownPosition;
        private bool _lastDownOnLane;
        private double? _pointerBeat;
        private int? _pointerTrack;
        private MouseCursor _cursor = MouseCursor.Arrow;

        private void RegisterInput()
        {
            _laneViewport.RegisterCallback<PointerDownEvent>(OnLanePointerDown);
            _laneViewport.RegisterCallback<PointerMoveEvent>(OnLanePointerMove);
            _laneViewport.RegisterCallback<PointerUpEvent>(OnLanePointerUp);
            _laneViewport.RegisterCallback<PointerCaptureOutEvent>(_ => CancelDrag());
            _laneViewport.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                if (_drag == null)
                {
                    _pointerBeat = null;
                    _pointerTrack = null;
                    SetHover(0, 0);
                }
            });
            _laneViewport.RegisterCallback<WheelEvent>(OnWheel);
            _headerViewport.RegisterCallback<WheelEvent>(OnWheel);

            _ruler.RegisterCallback<PointerDownEvent>(OnRulerPointerDown);
            _ruler.RegisterCallback<PointerMoveEvent>(OnRulerPointerMove);
            _ruler.RegisterCallback<PointerUpEvent>(OnRulerPointerUp);

            _headerViewport.RegisterCallback<PointerMoveEvent>(OnHeaderPointerMove);
            _headerViewport.RegisterCallback<PointerUpEvent>(OnHeaderPointerUp);

            _laneViewport.RegisterCallback<DragUpdatedEvent>(OnDragUpdated);
            _laneViewport.RegisterCallback<DragPerformEvent>(OnDragPerform);
            _laneViewport.RegisterCallback<DragLeaveEvent>(_ => SetDropActive(false));
            _laneViewport.RegisterCallback<DragExitedEvent>(_ => SetDropActive(false));

            RegisterCallback<ValidateCommandEvent>(OnValidateCommand);
            RegisterCallback<ExecuteCommandEvent>(OnExecuteCommand);
            RegisterCallback<KeyDownEvent>(OnKeyDown);
        }

        // --- Editing ---

        /// <summary>
        /// One edit of the sequence as one undo step, followed by the tidying that follows every
        /// edit (<see cref="AlpsSequencerState.Commit"/>) and a refresh. <paramref name="edit"/> says
        /// whether it changed anything.
        /// </summary>
        public bool Edit(string undoName, Func<AlpsSequence, bool> edit, bool closeStep = true, bool join = false)
        {
            var document = _host.Document;
            if (document == null)
            {
                return false;
            }

            var changed = document.Edit(undoName, sequence =>
            {
                var did = edit(sequence);
                if (did)
                {
                    State.Commit(sequence);
                }

                return did;
            }, closeStep, join);
            Refresh();
            return changed;
        }

        /// <summary>
        /// What an edit that is still going on shows: the timeline drawn from the sequence as it
        /// is and the lights following, without the commit and the undo step its end brings.
        /// </summary>
        /// <param name="changed">The notes the edit changes, whose lanes alone are drawn from the sequence again; empty when it changes no note (a tempo, the first beat); null for anything.</param>
        public void PreviewEdit(ICollection<AlpsNote> changed = null)
        {
            SoftRefresh(changed);
            ViewChanged?.Invoke();
            _host.Document?.PreviewNow();
        }

        /// <summary>Whether a sweep with the select tool goes on, during which the inspector waits to be built for what it ends on.</summary>
        internal bool Sweeping => _drag != null && _drag.type == "marq";

        /// <summary>
        /// Starts an edit that runs over several events, such as a drag or a slider of the
        /// inspector: the sequence as it is now becomes the undo step should
        /// <see cref="EndDragEdit"/> say it changed.
        /// </summary>
        public bool BeginDragEdit(string name)
        {
            var document = _host.Document;
            if (document == null || !document.CanEdit)
            {
                return false;
            }

            document.BeginEdit(name);
            return true;
        }

        /// <summary>Whether the show can be edited now: there is one, it is not only shown (play mode), and no other edit is under way.</summary>
        internal bool CanEdit => _host.Document != null && _host.Document.CanEdit;

        /// <summary>
        /// Ends every drag under way without a step, for an undo that came in the middle of one:
        /// the drags hold the notes, markers and values as they were before it, so going on with
        /// them would write the old state over what the undo brought back.
        /// </summary>
        public void AbortEdits()
        {
            var document = _host.Document;
            if (_drag != null)
            {
                var drag = _drag;
                _drag = null;
                if (_laneViewport.HasPointerCapture(drag.pointerId))
                {
                    _laneViewport.ReleasePointer(drag.pointerId);
                }

                _marquee.style.display = DisplayStyle.None;
            }

            AlpsSequencerInspector.AbortDragsOf(_host);
            TempoMarkers.AbortDrag();
            AudioLane.AbortDrags();
            document?.DiscardEdit();
        }

        /// <summary>Ends what <see cref="BeginDragEdit"/> started: when it changed something, the commit, one undo step and a refresh.</summary>
        public void EndDragEdit(bool changed)
        {
            var document = _host.Document;
            if (document == null)
            {
                return;
            }

            if (changed)
            {
                State.Commit(document.Sequence);
            }

            document.EndEdit(changed);
            Refresh();
        }

        private float Grid => AlpsSequenceEditing.Grid(Sequence);

        private double Snap(double beat, bool free)
        {
            return AlpsSequenceEditing.Snap(beat, Grid, free);
        }

        // --- Hit testing ---

        private RowInfo RowAt(float contentY)
        {
            foreach (var row in _rows)
            {
                if (contentY >= row.y && contentY < row.Bottom)
                {
                    return row;
                }
            }

            return null;
        }

        /// <summary>What lies under <paramref name="local"/>, a point on the lanes, topmost first as they are drawn.</summary>
        internal Hit HitTest(Vector2 local)
        {
            var hit = new Hit { type = HitType.None };
            var row = RowAt(local.y + _scrollY);
            if (row == null || Sequence == null)
            {
                return hit;
            }

            hit.row = row;
            hit.type = HitType.Empty;
            var top = row.y - _scrollY;
            if (row.type == RowType.Add)
            {
                return hit;
            }

            if (row.type == RowType.Track)
            {
                if (_cache.summaries.TryGetValue(row.track, out var blocks))
                {
                    for (var i = blocks.Count - 1; i >= 0; i--)
                    {
                        var rect = BlockRect(blocks[i], top);
                        if (!rect.Contains(local))
                        {
                            continue;
                        }

                        hit.type = HitType.Block;
                        hit.block = blocks[i];
                        hit.role = local.x >= rect.xMax - 6f ? "r" : local.x < rect.x + 6f ? "l" : "body";
                        return hit;
                    }
                }

                return hit;
            }

            var lane = AlpsSequenceEditing.LaneKey(row.track, row.kind);
            _cache.laneGroups.TryGetValue(lane, out var groups);
            _cache.laneNotes.TryGetValue(lane, out var notes);
            _cache.laneCopies.TryGetValue(lane, out var copies);

            // A group's handles lie over everything on its lane while it is selected or under the pointer.
            if (groups != null)
            {
                for (var i = groups.Count - 1; i >= 0; i--)
                {
                    var span = groups[i];
                    if (!GroupSelected(span) && _hoverGroup != span.group.id)
                    {
                        continue;
                    }

                    var x = BeatToX(span.start + span.span);
                    var end = BeatToX(span.start) + Mathf.Max(3f, span.length * _ppb - 1f);
                    var inner = LaneHeight - 1f;
                    string role = null;
                    if (span.Repeats && local.x >= end - 6f && local.x <= end && local.y >= top && local.y < top + inner)
                    {
                        role = "gr";
                    }
                    else if (span.Repeats && local.x >= x - 4f && local.x <= x + 5f && local.y >= top + inner / 2f && local.y < top + inner)
                    {
                        role = "gspan";
                    }
                    else if (local.x >= x - 12f && local.x <= x - 2f && local.y >= top + 2f && local.y <= top + 11f)
                    {
                        role = "gloop";
                    }

                    if (role != null)
                    {
                        hit.type = HitType.Group;
                        hit.group = span;
                        hit.role = role;
                        return hit;
                    }
                }
            }

            if (notes != null)
            {
                for (var pass = 0; pass < 2; pass++)
                {
                    for (var i = notes.Count - 1; i >= 0; i--)
                    {
                        var note = notes[i];
                        if (State.IsSelected(note.id) != (pass == 0))
                        {
                            continue;
                        }

                        if (HitNote(note, top, local, ref hit))
                        {
                            return hit;
                        }
                    }

                    if (pass == 0 && copies != null && HitCopies(copies, top, local, true, ref hit))
                    {
                        return hit;
                    }
                }
            }

            if (copies != null && HitCopies(copies, top, local, false, ref hit))
            {
                return hit;
            }

            if (groups != null)
            {
                for (var i = groups.Count - 1; i >= 0; i--)
                {
                    var span = groups[i];
                    var rounds = RoundCount(span);
                    for (var round = 0; round < rounds; round++)
                    {
                        var rect = RoundRect(span, round, top);
                        if (local.x >= rect.x && local.x <= rect.xMax && local.y >= rect.y && local.y < rect.y + 11f)
                        {
                            hit.type = HitType.Group;
                            hit.group = span;
                            hit.role = "body";
                            return hit;
                        }
                    }
                }
            }

            return hit;
        }

        private bool HitCopies(List<AlpsNoteCopy> copies, float top, Vector2 local, bool selected, ref Hit hit)
        {
            for (var i = copies.Count - 1; i >= 0; i--)
            {
                var copy = copies[i];
                if (State.IsSelected(copy.of) != selected)
                {
                    continue;
                }

                if (InBody(copy.note, NoteBox(copy.note, top), local))
                {
                    hit.type = HitType.Copy;
                    hit.copy = copy;
                    hit.note = copy.note;
                    hit.role = "body";
                    return true;
                }
            }

            return false;
        }

        private bool InBody(AlpsNote note, Rect box, Vector2 local)
        {
            if (!box.Contains(local))
            {
                return false;
            }

            if (!note.Repeats)
            {
                return true;
            }

            // A repeating note takes the pointer only on its hits: between them lies the lane.
            foreach (var hitBox in HitBoxes(note))
            {
                var from = box.x + hitBox.x / note.length * box.width;
                var to = box.x + hitBox.y / note.length * box.width;
                if (local.x >= from && local.x <= to)
                {
                    return true;
                }
            }

            return false;
        }

        private bool HitNote(AlpsNote note, float top, Vector2 local, ref Hit hit)
        {
            var box = NoteBox(note, top);
            var reach = new Rect(box.x - 8f, box.y - 3f, box.width + 16f, box.height + 3f);
            if (!reach.Contains(local))
            {
                return false;
            }

            // The handles show on the note under the pointer, so they take it first.
            var placed = PlaceHandles(note, box);
            int topmost = -1;
            for (var i = placed.Count - 1; i >= 0 && topmost < 0; i--)
            {
                if (OnHandle(placed[i], box, local))
                {
                    topmost = i;
                }
            }

            if (topmost >= 0)
            {
                var kind = HandleClass(placed[topmost].role);
                var near = placed.Where(h => HandleClass(h.role) == kind).ToList();
                var best = near.Min(h => Mathf.Abs(box.x + h.x - local.x));
                hit.type = HitType.Note;
                hit.note = note;
                hit.role = "handle";
                hit.stack = near.Where(h => Mathf.Abs(Mathf.Abs(box.x + h.x - local.x) - best) < 3f).Select(h => h.role).ToList();
                return true;
            }

            if (!box.Contains(local))
            {
                return false;
            }

            if (local.x >= box.xMax - 6f || local.x < box.x + 6f)
            {
                hit.type = HitType.Note;
                hit.note = note;
                hit.role = local.x >= box.xMax - 6f ? "r" : "l";
                return true;
            }

            if (InBody(note, box, local))
            {
                hit.type = HitType.Note;
                hit.note = note;
                hit.role = "body";
                return true;
            }

            return false;
        }

        private static int HandleClass(AlpsHandleRole role)
        {
            switch (role)
            {
                case AlpsHandleRole.FadeIn:
                case AlpsHandleRole.FadeOut:
                    return 0;
                case AlpsHandleRole.Hit:
                    return 1;
                default:
                    return 2;
            }
        }

        private static bool OnHandle(PlacedHandle handle, Rect box, Vector2 local)
        {
            var x = box.x + handle.x;
            switch (handle.role)
            {
                case AlpsHandleRole.FadeIn:
                case AlpsHandleRole.FadeOut:
                    return Mathf.Abs(local.x - (x + 0.5f)) + Mathf.Abs(local.y - (box.y + 3.5f)) <= 6.5f;
                case AlpsHandleRole.Hit:
                    return local.x >= x - 4f && local.x <= x + 5f && local.y >= box.y + box.height / 2f && local.y <= box.yMax;
                default:
                    return local.x >= x - 6f && local.x <= x && local.y >= box.y && local.y <= box.y + box.height * 0.45f;
            }
        }

        /// <summary>Shows the handles of the note or group under the pointer; only the rows of the track it was and is on are drawn again.</summary>
        private void SetHover(int note, int group, int track = 0)
        {
            if (note == _hoverNote && group == _hoverGroup)
            {
                return;
            }

            _hoverNote = note;
            _hoverGroup = group;
            if (_hoverTrack != 0)
            {
                RepaintTrack(_hoverTrack);
            }

            _hoverTrack = track;
            if (track != 0)
            {
                RepaintTrack(track);
            }
        }

        private void UpdateHover(Hit hit)
        {
            var note = hit.type == HitType.Note ? hit.note.id : 0;
            var group = hit.type == HitType.Group ? hit.group.group.id : 0;
            SetHover(note, group, note != 0 || group != 0 ? hit.row.track : 0);
            var cursor = MouseCursor.Arrow;
            if (hit.type == HitType.Note || hit.type == HitType.Block)
            {
                cursor = hit.role == "body" ? MouseCursor.Pan : MouseCursor.ResizeHorizontal;
            }
            else if (hit.type == HitType.Group)
            {
                cursor = hit.role == "body" ? MouseCursor.Pan : MouseCursor.ResizeHorizontal;
            }
            else if (hit.type == HitType.Copy)
            {
                cursor = MouseCursor.Pan;
            }
            else if (hit.type == HitType.Empty && hit.row != null && hit.row.type == RowType.Lane && State.Tool == AlpsSequencerTool.Note)
            {
                cursor = MouseCursor.ArrowPlus;
            }

            SetCursor(cursor);
        }

        private void SetCursor(MouseCursor cursor)
        {
            if (cursor == _cursor)
            {
                return;
            }

            _cursor = cursor;
            var property = typeof(Cursor).GetProperty("defaultCursorId", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (property == null)
            {
                return;
            }

            object boxed = new Cursor();
            property.SetValue(boxed, (int)cursor);
            _laneViewport.style.cursor = new StyleCursor((Cursor)boxed);
        }

        // --- Pointer on the lanes ---

        private void OnLanePointerDown(PointerDownEvent evt)
        {
            var sequence = Sequence;
            if (sequence == null)
            {
                return;
            }

            Focus();

            // A show only shown (play mode) takes no edits, and neither does one while another
            // edit is under way, whose undo step it would take.
            if (!CanEdit)
            {
                evt.StopPropagation();
                return;
            }

            var local = (Vector2)evt.localPosition;
            var beat = XToBeat(local.x);
            var hit = HitTest(local);
            if (evt.button == 1)
            {
                ShowLaneMenu(hit, beat, evt.altKey);
                evt.StopPropagation();
                return;
            }

            if (evt.button != 0 || hit.row == null || hit.row.type == RowType.Add)
            {
                return;
            }

            var track = sequence.FindTrack(hit.row.track);
            if (track == null)
            {
                return;
            }

            AlpsEffectKind? kind = hit.row.type == RowType.Lane ? hit.row.kind : (AlpsEffectKind?)null;
            State.SetRow(track.id, kind);
            var shift = evt.shiftKey;
            var action = evt.actionKey;
            var alt = evt.altKey;
            var selectTool = State.Tool == AlpsSequencerTool.Select;
            _laneViewport.CapturePointer(evt.pointerId);
            evt.StopPropagation();

            // A group's strip selects all its notes and moves them as one; its handles repeat it and set its length.
            if (hit.type == HitType.Group)
            {
                var ids = hit.group.members.Select(note => note.id).ToList();
                var all = ids.All(State.IsSelected);
                if (shift && hit.role == "body")
                {
                    if (all)
                    {
                        State.RemoveFromSelection(ids);
                    }
                    else
                    {
                        State.AddToSelection(ids);
                    }
                }
                else if (!all)
                {
                    State.Select(ids);
                }

                BeginDragEdit(hit.role == "body" ? "Move ALPS Notes" : "Repeat ALPS Group");
                _drag = hit.role == "body"
                    ? BodyDrag(sequence, ids, beat, hit.group.start, hit.group.End)
                    : new Drag { type = "g", groupRole = hit.role, groupId = hit.group.group.id, repeats = hit.group.Repeats, notes = sequence.MembersOf(hit.group.group.id) };
                StartDrag(evt, local, beat);
                Refresh();
                return;
            }

            if (hit.type == HitType.Note && hit.role == "handle")
            {
                var id = hit.note.id;
                if (!State.IsSelected(id))
                {
                    if (shift)
                    {
                        State.AddToSelection(new[] { id });
                    }
                    else
                    {
                        State.Select(new[] { id });
                    }
                }

                State.SetTemplate(sequence);
                BeginDragEdit("Edit ALPS Note");
                _drag = new Drag { type = "h", id = id, role = hit.stack[0], stack = hit.stack.Count > 1 ? hit.stack : null, notes = State.SelectedNotes(sequence) };
                StartDrag(evt, local, beat);
                Refresh();
                return;
            }

            var item = hit.type == HitType.Note || hit.type == HitType.Copy || hit.type == HitType.Block;
            if (!item || (kind.HasValue && action))
            {
                // The select tool sweeps a range, and so does the note tool with Shift; Ctrl places a
                // note with either; two clicks in one place with the select tool place one too.
                if ((selectTool && !action) || (!selectTool && shift && !item))
                {
                    var now = EditorApplication.timeSinceStartup;
                    var twice = selectTool && kind.HasValue && _lastDownOnLane && now - _lastDownTime < DoubleClickSeconds
                                && Vector2.Distance(_lastDownPosition, (Vector2)evt.position) < 6f;
                    _lastDownTime = now;
                    _lastDownPosition = evt.position;
                    _lastDownOnLane = selectTool && kind.HasValue;
                    if (twice)
                    {
                        _lastDownOnLane = false;
                        _laneViewport.ReleasePointer(evt.pointerId);
                        Edit("Add ALPS Note", s =>
                        {
                            var placed = State.PlaceNote(s, s.FindTrack(track.id), kind.Value, beat, alt);
                            AlpsSequenceEditing.Resolve(s, new HashSet<int> { placed.id });
                            State.Select(new[] { placed.id });
                            return true;
                        });
                        return;
                    }

                    _drag = new Drag
                    {
                        type = "marq",
                        add = selectTool && shift,
                        baseSelection = new HashSet<int>(State.Selection),
                    };
                    StartDrag(evt, local, beat);
                    return;
                }

                if (!kind.HasValue)
                {
                    State.ClearSelection();
                    _laneViewport.ReleasePointer(evt.pointerId);
                    Refresh();
                    return;
                }

                BeginDragEdit("Add ALPS Note");
                var note = State.PlaceNote(sequence, track, kind.Value, beat, alt);
                State.Select(new[] { note.id });
                _drag = new Drag { type = "new", id = note.id, moved = true, notes = new List<AlpsNote> { note } };
                StartDrag(evt, local, beat);
                SoftRefresh();
                return;
            }

            var itemIds = hit.type == HitType.Block
                ? AlpsSequenceEditing.BlockIds(hit.block)
                : new List<int> { hit.type == HitType.Copy ? hit.copy.of : hit.note.id };
            var allSelected = itemIds.All(State.IsSelected);
            if (shift)
            {
                if (allSelected && State.Selection.Count > itemIds.Count)
                {
                    State.RemoveFromSelection(itemIds);
                }
                else
                {
                    State.AddToSelection(itemIds);
                }
            }
            else if (!allSelected)
            {
                State.Select(itemIds);
            }

            State.SetTemplate(sequence);
            float s0;
            float e0;
            if (hit.type == HitType.Block)
            {
                s0 = hit.block.start;
                e0 = hit.block.end;
            }
            else
            {
                s0 = hit.note.start;
                e0 = hit.note.End;
            }

            var role = hit.type == HitType.Copy ? "body" : hit.role;
            BeginDragEdit(role == "body" ? "Move ALPS Notes" : "Resize ALPS Notes");
            if (role == "body")
            {
                _drag = BodyDrag(sequence, itemIds, beat, s0, e0);
            }
            else
            {
                _drag = new Drag
                {
                    type = role,
                    ids = itemIds,
                    s0 = s0,
                    e0 = e0,
                    orig = itemIds.Select(sequence.FindNote).Where(n => n != null)
                        .Select(n => new KeyValuePair<AlpsNote, Vector2>(n, new Vector2(n.start, n.length))).ToList(),
                };
                _drag.notes = _drag.orig.Select(pair => pair.Key).ToList();
            }

            StartDrag(evt, local, beat);
            Refresh();
        }

        private void StartDrag(PointerDownEvent evt, Vector2 local, double beat)
        {
            _drag.pointerId = evt.pointerId;
            _drag.start = local;
            _drag.startBeat = beat;
            _drag.startContentY = local.y + _scrollY;
        }

        /// <summary>Moving the selection: a group whose notes all move goes with them.</summary>
        private Drag BodyDrag(AlpsSequence sequence, List<int> ids, double beat, float s0, float e0)
        {
            var selection = State.SelectedNotes(sequence);
            return new Drag
            {
                type = "body",
                notes = selection,
                ids = ids,
                s0 = s0,
                e0 = e0,
                orig = selection.Select(n => new KeyValuePair<AlpsNote, Vector2>(n, new Vector2(n.start, n.length))).ToList(),
                groupOrig = AlpsSequencerState.WholeGroups(sequence, new HashSet<int>(State.Selection))
                    .Select(g => new KeyValuePair<AlpsNoteGroup, float>(g, g.start)).ToList(),
            };
        }

        private void OnLanePointerMove(PointerMoveEvent evt)
        {
            var local = (Vector2)evt.localPosition;
            var beat = XToBeat(local.x);
            if (_drag == null)
            {
                var hit = HitTest(local);
                UpdateHover(hit);
                if (hit.row != null && hit.row.type != RowType.Add)
                {
                    _pointerBeat = beat;
                    _pointerTrack = hit.row.track;
                }
                else
                {
                    _pointerBeat = null;
                    _pointerTrack = null;
                }

                return;
            }

            if (evt.pointerId != _drag.pointerId)
            {
                return;
            }

            DragTo(local, beat, evt.altKey);
        }

        /// <summary>One step of the drag under way, for a pointer move.</summary>
        private void DragTo(Vector2 local, double beat, bool alt)
        {
            var sequence = Sequence;
            var drag = _drag;
            if (sequence == null || drag == null)
            {
                return;
            }

            var grid = Grid;
            var min = alt ? AlpsSequenceEditing.MinLength : grid;
            var minBeat = AlpsSequenceEditing.MinBeat(sequence);
            switch (drag.type)
            {
                case "marq":
                {
                    if (!drag.moved && Vector2.Distance(local, drag.start) < 4f)
                    {
                        return;
                    }

                    drag.moved = true;
                    var x0 = BeatToX(drag.startBeat);
                    var y0 = drag.startContentY - _scrollY;
                    var rect = Rect.MinMaxRect(Mathf.Min(x0, local.x), Mathf.Min(y0, local.y), Mathf.Max(x0, local.x), Mathf.Max(y0, local.y));
                    _marquee.style.display = DisplayStyle.Flex;
                    _marquee.style.left = rect.x;
                    _marquee.style.top = rect.y;
                    _marquee.style.width = rect.width;
                    _marquee.style.height = rect.height;
                    var low = Math.Min(drag.startBeat, beat);
                    var high = Math.Max(drag.startBeat, beat);
                    drag.low = alt ? low : Math.Floor(low / grid + 1e-6) * grid;
                    drag.high = alt ? high : Math.Ceiling(high / grid - 1e-6) * grid;
                    var top = rect.yMin + _scrollY;
                    var bottom = rect.yMax + _scrollY;
                    // The notes of the rows swept, from the cache: the row of a track takes every note of the track.
                    var candidates = new List<AlpsNote>();
                    foreach (var row in _rows)
                    {
                        if (row.type == RowType.Add || row.Bottom < top || row.y > bottom)
                        {
                            continue;
                        }

                        List<AlpsNote> notes;
                        if (row.type == RowType.Lane
                                ? _cache.laneNotes.TryGetValue(AlpsSequenceEditing.LaneKey(row.track, row.kind), out notes)
                                : _cache.trackNotes.TryGetValue(row.track, out notes))
                        {
                            candidates.AddRange(notes);
                        }
                    }

                    var before = new HashSet<int>(State.Selection);
                    State.Select(AlpsSequencerState.MarqueeHits(candidates, drag.low, drag.high, drag.add ? drag.baseSelection : null));
                    before.SymmetricExceptWith(State.Selection);
                    RepaintTracksOf(before);
                    return;
                }
                case "new":
                {
                    var note = drag.notes[0];
                    if (note == null)
                    {
                        return;
                    }

                    if (!drag.stretch && Mathf.Abs(local.x - drag.start.x) < 5f)
                    {
                        return;
                    }

                    drag.stretch = true;
                    note.length = AlpsSequenceEditing.Rnd(Math.Max(min, Snap(beat, alt) - note.start));
                    break;
                }
                case "h":
                {
                    var source = drag.notes.Find(n => n.id == drag.id);
                    if (source == null)
                    {
                        return;
                    }

                    if (drag.stack != null)
                    {
                        if (Mathf.Abs(local.x - drag.start.x) < 3f)
                        {
                            return;
                        }

                        drag.role = drag.stack[local.x < drag.start.x ? 0 : drag.stack.Count - 1];
                        drag.stack = null;
                    }

                    var value = AlpsSequenceEditing.HandleValue(drag.role, source, beat, grid, alt);
                    foreach (var note in drag.notes)
                    {
                        AlpsSequenceEditing.SetHandle(drag.role, note, value);
                    }

                    drag.moved = true;
                    break;
                }
                case "body":
                {
                    var delta = Snap(drag.s0 + beat - drag.startBeat, alt) - drag.s0;
                    foreach (var pair in drag.orig)
                    {
                        delta = Math.Max(delta, minBeat - pair.Value.x);
                    }

                    foreach (var pair in drag.groupOrig)
                    {
                        delta = Math.Max(delta, minBeat - pair.Value);
                    }

                    if (Math.Abs(delta) > 1e-6)
                    {
                        drag.moved = true;
                    }

                    foreach (var pair in drag.orig)
                    {
                        pair.Key.start = AlpsSequenceEditing.Rnd(pair.Value.x + delta);
                    }

                    foreach (var pair in drag.groupOrig)
                    {
                        pair.Key.start = AlpsSequenceEditing.Rnd(pair.Value + delta);
                    }

                    break;
                }
                case "g":
                {
                    var group = sequence.FindGroup(drag.groupId);
                    var span = AlpsSequenceEditing.GroupOf(group, drag.notes);
                    if (span == null)
                    {
                        return;
                    }

                    var snapped = Snap(beat, alt);
                    if (drag.groupRole == "gloop")
                    {
                        AlpsSequenceEditing.SetGroupTimes(span, Math.Max(0, snapped - span.start) / span.span);
                    }
                    else if (drag.groupRole == "gspan" || !drag.repeats)
                    {
                        AlpsSequenceEditing.SetGroupSpan(span, snapped - span.start);
                    }
                    else
                    {
                        AlpsSequenceEditing.SetGroupLength(span, snapped - span.start);
                    }

                    drag.moved = true;
                    break;
                }
                case "r":
                {
                    var end = Math.Max(Snap(beat, alt), drag.s0 + min);
                    foreach (var pair in drag.orig)
                    {
                        var note = pair.Key;
                        var start = pair.Value.x;
                        if (Math.Abs(start + pair.Value.y - drag.e0) < 1e-4 && end > start + 0.01)
                        {
                            var least = note.Repeats && !(note.clipIn > 1e-9f) ? note.repeat : 0f;
                            note.length = AlpsSequenceEditing.Rnd(Math.Max(end - start, least));
                            drag.moved = true;
                        }
                    }

                    break;
                }
                case "l":
                {
                    var start = AlpsSequenceEditing.Clamp(Snap(beat, alt), minBeat, drag.e0 - min);
                    foreach (var pair in drag.orig)
                    {
                        var end = pair.Value.x + pair.Value.y;
                        if (Math.Abs(pair.Value.x - drag.s0) < 1e-4 && start < end - 0.01)
                        {
                            pair.Key.start = AlpsSequenceEditing.Rnd(start);
                            pair.Key.length = AlpsSequenceEditing.Rnd(end - start);
                            drag.moved = true;
                        }
                    }

                    break;
                }
                default:
                    return;
            }

            SoftRefresh(drag.notes);

            // The lights follow the notes while they are dragged, as they follow a slider: the
            // preview compiles once on the next frame however many moves came before it. A
            // marquee changes no note.
            if (drag.type != "marq")
            {
                _host.Document?.PreviewNow();
            }
        }

        private void OnLanePointerUp(PointerUpEvent evt)
        {
            if (_drag == null || evt.pointerId != _drag.pointerId)
            {
                return;
            }

            if (_laneViewport.HasPointerCapture(evt.pointerId))
            {
                _laneViewport.ReleasePointer(evt.pointerId);
            }

            EndDrag();
        }

        private void CancelDrag()
        {
            if (_drag != null)
            {
                EndDrag();
            }
        }

        /// <summary>The end of a drag: what it leaves covers what it lies over, and the edit becomes one undo step.</summary>
        private void EndDrag()
        {
            var drag = _drag;
            _drag = null;
            var sequence = Sequence;
            if (drag == null || sequence == null)
            {
                return;
            }

            if (drag.type == "marq")
            {
                _marquee.style.display = DisplayStyle.None;
                if (!drag.moved)
                {
                    if (!drag.add)
                    {
                        State.ClearSelection();
                    }

                    State.ClearRange();
                    Refresh();
                    return;
                }

                if (State.Selection.Count > 0)
                {
                    State.SetRange((float)drag.low, (float)drag.high);
                }
                else
                {
                    State.ClearRange();
                }

                State.SetTemplate(sequence);
                Refresh();
                return;
            }

            if (!drag.moved)
            {
                EndDragEdit(false);
                return;
            }

            if (drag.type == "g")
            {
                AlpsSequenceEditing.CoverGroup(sequence, drag.groupId);
                EndDragEdit(true);
                return;
            }

            foreach (var note in State.SelectedNotes(sequence))
            {
                if (note.Repeats && !(note.clipIn > 1e-9f) && note.Times <= 1 + 1e-6f)
                {
                    AlpsSequenceEditing.SetTimes(note, 1);
                }
            }

            if (drag.type == "new" || drag.type == "h")
            {
                State.SetTemplate(sequence);
            }

            if (drag.type != "h" || drag.role == AlpsHandleRole.Loop || drag.role == AlpsHandleRole.Hit)
            {
                ICollection<int> winners = drag.type == "new"
                    ? new HashSet<int> { drag.id }
                    : drag.type == "body" || drag.type == "h"
                        ? new HashSet<int>(State.Selection)
                        : new HashSet<int>(drag.ids);
                AlpsSequenceEditing.Resolve(sequence, winners);
            }

            if (drag.type == "body")
            {
                foreach (var pair in drag.groupOrig)
                {
                    AlpsSequenceEditing.CoverGroup(sequence, pair.Key.id);
                }
            }

            EndDragEdit(true);
        }

        private void OnWheel(WheelEvent evt)
        {
            if (Sequence == null)
            {
                return;
            }

            if (evt.actionKey)
            {
                var x = evt.currentTarget == _laneViewport ? ((Vector2)evt.localMousePosition).x : 0f;
                ZoomBy(evt.delta.y < 0f ? 1.15f : 1f / 1.15f, x);
            }
            else if (evt.shiftKey || Mathf.Abs(evt.delta.x) > Mathf.Abs(evt.delta.y))
            {
                var delta = Mathf.Abs(evt.delta.x) > Mathf.Abs(evt.delta.y) ? evt.delta.x : evt.delta.y;
                ScrollTo(_scrollBeat + delta * 16f / _ppb, _scrollY);
            }
            else
            {
                ScrollTo(_scrollBeat, _scrollY + evt.delta.y * 16f);
            }

            evt.StopPropagation();
        }

        // --- Ruler ---

        private bool _scrubbing;

        private void OnRulerPointerDown(PointerDownEvent evt)
        {
            if (evt.button != 0 || Sequence == null || _host.Document.ReadOnly)
            {
                return;
            }

            Focus();
            _scrubbing = true;
            _ruler.CapturePointer(evt.pointerId);
            ScrubTo(((Vector2)evt.localPosition).x);
            evt.StopPropagation();
        }

        private void OnRulerPointerMove(PointerMoveEvent evt)
        {
            if (_scrubbing && _ruler.HasPointerCapture(evt.pointerId))
            {
                ScrubTo(((Vector2)evt.localPosition).x);
            }
        }

        private void OnRulerPointerUp(PointerUpEvent evt)
        {
            if (!_scrubbing)
            {
                return;
            }

            _scrubbing = false;
            if (_ruler.HasPointerCapture(evt.pointerId))
            {
                _ruler.ReleasePointer(evt.pointerId);
            }
        }

        private void ScrubTo(float x)
        {
            var sequence = Sequence;
            if (sequence == null)
            {
                return;
            }

            var seconds = AlpsTempoMap.SecondsAt(sequence, XToBeat(x));
            _host.Seek(Math.Max(0.0, seconds));
            UpdatePlayhead();
        }

        // --- Track headers: selecting, reordering ---

        private void RegisterTrackHeaderInput(VisualElement row, int trackId)
        {
            row.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (IsOnButton(evt.target))
                {
                    return;
                }

                if (evt.button == 1)
                {
                    ShowTrackMenu(trackId);
                    evt.StopPropagation();
                    return;
                }

                if (evt.button != 0)
                {
                    return;
                }

                _rowDrag = new RowDrag { id = trackId, y0 = evt.position.y, header = row, pointerId = evt.pointerId };
                _headerViewport.CapturePointer(evt.pointerId);
                evt.StopPropagation();
            });
        }

        private void OnHeaderPointerMove(PointerMoveEvent evt)
        {
            var drag = _rowDrag;
            if (drag == null || evt.pointerId != drag.pointerId)
            {
                return;
            }

            if (!drag.on)
            {
                if (Mathf.Abs(evt.position.y - drag.y0) < 5f)
                {
                    return;
                }

                drag.on = true;
                drag.header.AddToClassList("alps-seq__hrow--dragging");
                _headerDropLine.style.display = DisplayStyle.Flex;
                _laneDropLine.style.display = DisplayStyle.Flex;
            }

            var contentY = _headerViewport.WorldToLocal(evt.position).y + _scrollY;
            var slot = DropSlot(contentY, drag.id, out var lineY);
            drag.slot = slot;
            _headerDropLine.style.top = lineY - _scrollY;
            _laneDropLine.style.top = lineY - _scrollY;
        }

        private void OnHeaderPointerUp(PointerUpEvent evt)
        {
            var drag = _rowDrag;
            if (drag == null || evt.pointerId != drag.pointerId)
            {
                return;
            }

            _rowDrag = null;
            if (_headerViewport.HasPointerCapture(evt.pointerId))
            {
                _headerViewport.ReleasePointer(evt.pointerId);
            }

            _headerDropLine.style.display = DisplayStyle.None;
            _laneDropLine.style.display = DisplayStyle.None;
            drag.header.RemoveFromClassList("alps-seq__hrow--dragging");
            if (!drag.on)
            {
                // A click on a track's row selects the track.
                State.SetRow(drag.id, null);
                State.ClearSelection();
                Refresh();
                return;
            }

            if (drag.slot.HasValue)
            {
                MoveTrack(drag.id, drag.slot.Value);
            }
        }

        /// <summary>The place in the list a track dragged to <paramref name="contentY"/> goes, counted without it, and where its line is drawn.</summary>
        private int DropSlot(float contentY, int skip, out float lineY)
        {
            var tracks = _rows.Where(r => r.type == RowType.Track && r.track != skip).ToList();
            var i = 0;
            for (; i < tracks.Count; i++)
            {
                if (contentY < tracks[i].y + tracks[i].height / 2f)
                {
                    break;
                }
            }

            var add = _rows.FirstOrDefault(r => r.type == RowType.Add);
            lineY = i < tracks.Count ? tracks[i].y : add != null ? add.y : _contentHeight;
            return i;
        }

        // --- Dropping targets from the Hierarchy ---

        private static AlpsTarget DraggedTarget()
        {
            foreach (var reference in DragAndDrop.objectReferences)
            {
                if (reference is AlpsTarget target)
                {
                    return target;
                }

                if (reference is GameObject gameObject)
                {
                    var found = gameObject.GetComponent<AlpsTarget>();
                    if (found != null)
                    {
                        return found;
                    }
                }
            }

            return null;
        }

        private bool OverAddRow(Vector2 local)
        {
            var row = RowAt(local.y + _scrollY);
            return row != null && row.type == RowType.Add;
        }

        private void OnDragUpdated(DragUpdatedEvent evt)
        {
            var target = DraggedTarget();
            var over = OverAddRow(evt.localMousePosition) && target != null && CanEdit && _host.Document.CanTarget(target);
            DragAndDrop.visualMode = over ? DragAndDropVisualMode.Link : DragAndDropVisualMode.Rejected;
            SetDropActive(over);
        }

        private void OnDragPerform(DragPerformEvent evt)
        {
            SetDropActive(false);
            var target = DraggedTarget();
            if (target == null || !OverAddRow(evt.localMousePosition) || !CanEdit || !_host.Document.CanTarget(target))
            {
                return;
            }

            DragAndDrop.AcceptDrag();
            AddTrackFor(target);
        }

        private void SetDropActive(bool on)
        {
            if (_dropActive == on)
            {
                return;
            }

            _dropActive = on;
            _dropHint.EnableInClassList("alps-seq__drop-hint--on", on);
            Repaint();
        }

        // --- Track and lane commands ---

        private void AddTrack()
        {
            Edit("Add ALPS Track", s =>
            {
                var track = s.AddTrack();
                State.SetRow(track.id, null);
                State.ClearSelection();
                return true;
            });
        }

        /// <summary>A track for <paramref name="target"/> at the end of the list, as dropping it on the last row does.</summary>
        public void AddTrackFor(AlpsTarget target)
        {
            var document = _host.Document;
            if (document == null || target == null || !document.CanEdit || !document.CanTarget(target))
            {
                return;
            }

            var id = 0;
            document.BeginEdit("Add ALPS Track");
            var track = document.Sequence.AddTrack();
            id = track.id;
            State.SetRow(id, null);
            State.ClearSelection();
            State.Commit(document.Sequence);
            document.EndEdit(true, "Add ALPS Track", false);
            document.SetTarget(document.Sequence.FindTrack(id), target);
            Refresh();
        }

        internal void SetTargetById(int trackId, AlpsTarget target)
        {
            SetTarget(trackId, target);
        }

        internal void RemoveTrackById(int trackId)
        {
            RemoveTrack(trackId);
        }

        private void SetTarget(int trackId, AlpsTarget target)
        {
            var document = _host.Document;
            var track = document != null ? document.Sequence.FindTrack(trackId) : null;
            if (track == null)
            {
                return;
            }

            // A target the track cannot take (a prefab asset, an object of another scene) is
            // refused, and the refresh puts the field back to what the track drives.
            if (document.SetTarget(track, target))
            {
                State.SetRow(trackId, null);
            }

            Refresh();
        }

        private void ToggleExpanded(int trackId)
        {
            Edit("Fold ALPS Track", s =>
            {
                var track = s.FindTrack(trackId);
                if (track == null)
                {
                    return false;
                }

                track.expanded = !track.expanded;
                return true;
            });
        }

        private void ShowAddLaneMenu(int trackId, Rect anchor)
        {
            var track = Sequence?.FindTrack(trackId);
            if (track == null)
            {
                return;
            }

            var menu = new AlpsSequencerMenu();
            var target = _host.Document != null ? _host.Document.TargetOf(track) : null;
            foreach (var kind in Kinds)
            {
                if (track.HasLane(kind) || !AlpsSequencerInspector.Offers(kind, target))
                {
                    continue;
                }

                var chosen = kind;
                menu.AddItem(new GUIContent(AlpsStrings.Tr("seq.track.addLane.item", KindName(kind))), false, () => AddLane(trackId, chosen));
            }

            menu.DropDown(anchor);
        }

        /// <summary>A lane of <paramref name="kind"/> on the track, which opens and becomes the row last touched.</summary>
        public void AddLane(int trackId, AlpsEffectKind kind)
        {
            Edit("Add ALPS Effect Lane", s =>
            {
                var track = s.FindTrack(trackId);
                if (track == null)
                {
                    return false;
                }

                track.AddLane(kind);
                track.expanded = true;
                State.SetRow(trackId, kind);
                State.ClearSelection();
                return true;
            });
        }

        private void RemoveLane(int trackId, AlpsEffectKind kind)
        {
            Edit("Delete ALPS Effect Lane", s =>
            {
                if (!s.RemoveLane(trackId, kind))
                {
                    return false;
                }

                State.SetRow(trackId, null);
                return true;
            });
        }

        private void RemoveTrack(int trackId)
        {
            Edit("Delete ALPS Track", s =>
            {
                if (!s.RemoveTrack(trackId))
                {
                    return false;
                }

                State.ClearRow();
                return true;
            });
        }

        /// <summary>The list order is the stacking order, a track covering the ones above it.</summary>
        public void MoveTrack(int trackId, int index)
        {
            Edit("Move ALPS Track", s =>
            {
                var before = s.tracks.Select(t => t.id).ToList();
                s.MoveTrack(trackId, index);
                if (before.SequenceEqual(s.tracks.Select(t => t.id)))
                {
                    return false;
                }

                State.SetRow(trackId, null);
                return true;
            });
        }

        private void ShowTrackMenu(int trackId)
        {
            var sequence = Sequence;
            if (sequence == null)
            {
                return;
            }

            var index = sequence.TrackIndex(trackId);
            var menu = new AlpsSequencerMenu();
            if (index > 0)
            {
                menu.AddItem(new GUIContent(AlpsStrings.Tr("seq.menu.moveUp")), false, () => MoveTrack(trackId, index - 1));
            }

            if (index < sequence.tracks.Count - 1)
            {
                menu.AddItem(new GUIContent(AlpsStrings.Tr("seq.menu.moveDown")), false, () => MoveTrack(trackId, index + 1));
            }

            if (menu.GetItemCount() > 0)
            {
                menu.AddSeparator(string.Empty);
            }

            menu.AddItem(new GUIContent(AlpsStrings.Tr("seq.menu.deleteTrack")), false, () => RemoveTrack(trackId));
            menu.ShowAsContext();
        }

        // --- Toolbar commands ---

        public void SetTool(AlpsSequencerTool tool)
        {
            if (State == null)
            {
                return;
            }

            State.Tool = tool;
            AlpsSequencerPrefs.Tool = tool;
            SyncToolbar();
        }

        private void SetBpm(float bpm)
        {
            Edit("Change ALPS BPM", s =>
            {
                var tempo = AlpsTempoMap.Tempo(bpm);
                if (Mathf.Approximately(tempo, s.bpm))
                {
                    return false;
                }

                s.bpm = tempo;
                return true;
            });
        }

        /// <summary>Where the music's first beat is, in seconds after the clip's start: the notes keep their beats and move with the grid.</summary>
        internal void SetFirstBeat(float seconds)
        {
            if (float.IsNaN(seconds) || float.IsInfinity(seconds))
            {
                return;
            }

            Edit("Set ALPS First Beat", s =>
            {
                var value = AlpsSequenceEditing.Rnd(seconds);
                if (Mathf.Abs(value - s.firstBeatSeconds) < 1e-6f)
                {
                    return false;
                }

                s.firstBeatSeconds = value;
                return true;
            });
        }

        /// <summary>Turns the click on the beats on or off, a setting of the user's that every show shares.</summary>
        public void ToggleMetronome()
        {
            AlpsSequencerPrefs.Metronome = !AlpsSequencerPrefs.Metronome;
            SyncToolbar();
        }

        private void SetGrid(int index)
        {
            if (index < 0 || index >= GridChoices.Length)
            {
                return;
            }

            Edit("Change ALPS Grid", s =>
            {
                if (Mathf.Approximately(s.gridBeats, GridChoices[index]))
                {
                    return false;
                }

                s.gridBeats = GridChoices[index];
                return true;
            });
        }

        /// <summary>T: a note at the playhead on the lane last touched.</summary>
        public void Tap()
        {
            var row = State.ActiveRow;
            if (!row.IsSet || !row.lane)
            {
                return;
            }

            var beat = PlayheadBeat();
            Edit("Tap ALPS Note", s => State.Tap(s, beat) != null);
        }

        public void DeleteSelection()
        {
            Edit("Delete ALPS Notes", s => State.DeleteSelection(s));
        }

        public void DuplicateSelection()
        {
            Edit("Duplicate ALPS Notes", s => State.Duplicate(s));
        }

        public void CopySelection()
        {
            var sequence = Sequence;
            if (sequence != null)
            {
                State.Copy(sequence);
            }
        }

        /// <summary>Ctrl+V: at the pointer when it is over the lanes, else at the playhead.</summary>
        public void PasteAtPointer(bool free = false)
        {
            if (!State.HasClip)
            {
                return;
            }

            var beat = State.PasteTarget(_pointerBeat ?? PlayheadBeat(), free);
            var track = _pointerBeat.HasValue ? _pointerTrack : null;
            Edit("Paste ALPS Notes", s => State.Paste(s, beat, track, Plays));
        }

        /// <summary>Whether a track can play a lane of <paramref name="kind"/>: a laser only where its target has one.</summary>
        private bool Plays(AlpsSequenceTrack track, AlpsEffectKind kind)
        {
            return AlpsSequencerInspector.Offers(kind, _host.Document != null ? _host.Document.TargetOf(track) : null);
        }

        public void GroupSelection()
        {
            Edit("Group ALPS Notes", s => State.GroupSelection(s) != null);
        }

        public void UngroupSelection()
        {
            Edit("Ungroup ALPS Notes", s => State.UngroupSelection(s));
        }

        /// <summary>Escape: nothing selected and no range.</summary>
        public void ClearSelection()
        {
            State.ClearSelection();
            State.ClearRange();
            Refresh();
        }

        // --- Menus ---

        private void ShowLaneMenu(Hit hit, double beat, bool alt)
        {
            var sequence = Sequence;
            if (sequence == null || hit.row == null)
            {
                return;
            }

            var menu = new AlpsSequencerMenu();
            if (hit.type == HitType.Group)
            {
                // A group's menu, from the strip along its frame: how many times it plays, and ungrouping.
                var span = hit.group;
                var ids = span.members.Select(n => n.id).ToList();
                if (!ids.All(State.IsSelected))
                {
                    State.Select(ids);
                    Refresh();
                }

                var groupId = span.group.id;
                foreach (var times in RepeatChoices)
                {
                    var n = times;
                    menu.AddItem(new GUIContent(AlpsStrings.Tr("seq.menu.repeat", RepeatText(n))), false, () => Edit("Repeat ALPS Group", s =>
                    {
                        var group = s.FindGroup(groupId);
                        AlpsSequenceEditing.SetGroupTimes(s, group, n);
                        AlpsSequenceEditing.CoverGroup(s, groupId);
                        return true;
                    }));
                }

                menu.AddSeparator(string.Empty);
                menu.AddItem(new GUIContent(AlpsStrings.Tr("seq.menu.ungroup")), false, () => Edit("Ungroup ALPS Notes", s => State.Ungroup(s, new[] { groupId })));
                menu.AddSeparator(string.Empty);
                menu.AddItem(new GUIContent(AlpsStrings.Tr("seq.menu.delete")), false, DeleteSelection);
                menu.ShowAsContext();
                return;
            }

            if (hit.row.type == RowType.Add)
            {
                return;
            }

            var track = hit.row.track;
            var lane = hit.row.type == RowType.Lane;
            State.SetRow(track, lane ? hit.row.kind : (AlpsEffectKind?)null);
            var pasteAt = State.PasteTarget(beat, alt);
            var item = hit.type == HitType.Note || hit.type == HitType.Copy || hit.type == HitType.Block;
            if (!item)
            {
                if (State.HasClip)
                {
                    menu.AddItem(new GUIContent(AlpsStrings.Tr("seq.menu.paste")), false, () => Edit("Paste ALPS Notes", s => State.Paste(s, pasteAt, track, Plays)));
                }
                else
                {
                    menu.AddDisabledItem(new GUIContent(AlpsStrings.Tr("seq.menu.nothingCopied")));
                }

                menu.ShowAsContext();
                return;
            }

            var itemIds = hit.type == HitType.Block
                ? AlpsSequenceEditing.BlockIds(hit.block)
                : new List<int> { hit.type == HitType.Copy ? hit.copy.of : hit.note.id };
            if (!itemIds.All(State.IsSelected))
            {
                State.Select(itemIds);
                State.SetTemplate(sequence);
                Refresh();
            }

            var selected = State.SelectedNotes(sequence);
            if (lane)
            {
                foreach (var times in RepeatChoices)
                {
                    var n = times;
                    menu.AddItem(new GUIContent(AlpsStrings.Tr("seq.menu.repeat", RepeatText(n))), false, () => Edit("Repeat ALPS Notes", s => State.SetRepeat(s, n)));
                }

                if (selected.Any(n => n.Repeats))
                {
                    menu.AddSeparator(string.Empty);
                    menu.AddItem(new GUIContent(AlpsStrings.Tr("seq.menu.faster")), false, () => Edit("Speed ALPS Notes", s => State.SpeedSelection(s, 0.5)));
                    menu.AddItem(new GUIContent(AlpsStrings.Tr("seq.menu.slower")), false, () => Edit("Speed ALPS Notes", s => State.SpeedSelection(s, 2.0)));
                }

                menu.AddSeparator(string.Empty);
                var splitAt = Snap(beat, alt);
                menu.AddItem(new GUIContent(AlpsStrings.Tr("seq.menu.split")), false, () => Edit("Split ALPS Notes", s => State.SplitSelection(s, splitAt)));
            }

            menu.AddItem(new GUIContent(AlpsStrings.Tr("seq.menu.duplicate")), false, DuplicateSelection);
            menu.AddItem(new GUIContent(AlpsStrings.Tr("seq.menu.copy")), false, CopySelection);
            if (State.HasClip)
            {
                menu.AddItem(new GUIContent(AlpsStrings.Tr("seq.menu.paste")), false, () => Edit("Paste ALPS Notes", s => State.Paste(s, pasteAt, track, Plays)));
            }

            var canGroup = State.CanGroup(sequence);
            var canUngroup = selected.Any(n => n.group != 0);
            if (canGroup || canUngroup)
            {
                menu.AddSeparator(string.Empty);
                if (canGroup)
                {
                    menu.AddItem(new GUIContent(AlpsStrings.Tr("seq.menu.group")), false, GroupSelection);
                }

                if (canUngroup)
                {
                    menu.AddItem(new GUIContent(AlpsStrings.Tr("seq.menu.ungroup")), false, UngroupSelection);
                }
            }

            menu.AddSeparator(string.Empty);
            menu.AddItem(new GUIContent(AlpsStrings.Tr("seq.menu.delete")), false, DeleteSelection);
            menu.ShowAsContext();
        }

        private static string RepeatText(int times)
        {
            return times <= 1 ? AlpsStrings.Tr("seq.repeat.none") : AlpsStrings.Tr("seq.repeat.times", times);
        }

        // --- Keys ---

        private static bool IsTextInput(IEventHandler target)
        {
            for (var element = target as VisualElement; element != null; element = element.parent)
            {
                if (element is TextField || element is AlpsNumberBox || element is TextElement && element.focusable && element.parent is TextField)
                {
                    return true;
                }

                if (element.GetType().Name.Contains("TextInput"))
                {
                    return true;
                }
            }

            return false;
        }

        private void OnValidateCommand(ValidateCommandEvent evt)
        {
            if (IsTextInput(evt.target) || Sequence == null)
            {
                return;
            }

            switch (evt.commandName)
            {
                case "Copy":
                case "Duplicate":
                case "Delete":
                case "SoftDelete":
                    if (State.Selection.Count > 0)
                    {
                        evt.StopPropagation();
                    }

                    break;
                case "Paste":
                    if (State.HasClip)
                    {
                        evt.StopPropagation();
                    }

                    break;
            }
        }

        private void OnExecuteCommand(ExecuteCommandEvent evt)
        {
            if (IsTextInput(evt.target) || Sequence == null)
            {
                return;
            }

            switch (evt.commandName)
            {
                case "Copy":
                    CopySelection();
                    break;
                case "Duplicate":
                    DuplicateSelection();
                    break;
                case "Delete":
                case "SoftDelete":
                    DeleteSelection();
                    break;
                case "Paste":
                    PasteAtPointer();
                    break;
                default:
                    return;
            }

            evt.StopPropagation();
        }

        private void OnKeyDown(KeyDownEvent evt)
        {
            if (IsTextInput(evt.target) || Sequence == null)
            {
                return;
            }

            if (evt.keyCode == KeyCode.Escape)
            {
                ClearSelection();
                evt.StopPropagation();
            }
        }

        /// <summary>Whether a key typed now would go to a text field of the window rather than to the timeline.</summary>
        public bool TypingInText()
        {
            var focused = focusController != null ? focusController.focusedElement : null;
            return IsTextInput(focused);
        }
    }
}
