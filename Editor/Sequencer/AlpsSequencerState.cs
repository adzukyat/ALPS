using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>The two tools of the timeline: the select tool sweeps a range, the note tool places notes.</summary>
    public enum AlpsSequencerTool
    {
        Select,
        Note,
    }

    /// <summary>
    /// What the ALPS timeline knows besides the sequence: the selected notes, the row last
    /// touched, the tool, the template a new note inherits, the range swept with the select tool
    /// and the clipboard; and the commands that work on them. It is serializable so a domain
    /// reload keeps it, and it records no undo: the window wraps every command in one undo step
    /// and then calls <see cref="Commit"/>, which tidies the sequence and the selection after it.
    /// </summary>
    [Serializable]
    public class AlpsSequencerState : ISerializationCallbackReceiver
    {
        /// <summary>The row last touched: a track, and the lane of <see cref="kind"/> when <see cref="lane"/> is set.</summary>
        [Serializable]
        public struct Row
        {
            public int track;
            public bool lane;
            public AlpsEffectKind kind;

            public bool IsSet => track != 0;
        }

        [Serializable]
        private class Template
        {
            public AlpsEffectKind kind;
            public int id;
            public AlpsNote note;
        }

        /// <summary>The range swept with the select tool, kept while the selection it made stays.</summary>
        [Serializable]
        public struct SweptRange
        {
            public bool set;
            public float start;
            public float end;
            public string key;
        }

        /// <summary>What Copy took: the notes, where the range they were copied by starts, its width and the grid a paste snaps to.</summary>
        [Serializable]
        public class Clip
        {
            public List<AlpsNote> notes = new List<AlpsNote>();
            public float head;
            public float width;
            public float unit;
        }

        /// <summary>The range a selection copies and duplicates by.</summary>
        public struct SelectionRange
        {
            public float start;
            public float width;
            public float unit;
            public bool swept;
        }

        [SerializeField] private List<int> selected = new List<int>();
        [SerializeField] private Row row;
        [SerializeField] private AlpsSequencerTool tool = AlpsSequencerTool.Note;
        [SerializeField] private List<Template> templates = new List<Template>();
        [SerializeField] private SweptRange range;
        [SerializeField] private Clip clip;
        [SerializeField] private bool hasClip;

        [NonSerialized] private HashSet<int> _selection = new HashSet<int>();
        [NonSerialized] private bool _resolvePending;
        [NonSerialized] private readonly HashSet<int> _resolveIds = new HashSet<int>();
        [NonSerialized] private readonly HashSet<int> _coverPending = new HashSet<int>();

        /// <summary>Raised when the selection or the row changes, for the cards and the window's selection object.</summary>
        public event Action SelectionChanged;

        /// <summary>The ids of the selected notes. Change it through the methods below, which raise <see cref="SelectionChanged"/>.</summary>
        public IReadOnlyCollection<int> Selection => _selection;

        public Row ActiveRow => row;

        public AlpsSequencerTool Tool
        {
            get => tool;
            set => tool = value;
        }

        public SweptRange Range => range;

        public bool HasClip => hasClip && clip != null && clip.notes.Count > 0;

        public Clip Clipboard => HasClip ? clip : null;

        public bool IsSelected(int id)
        {
            return _selection.Contains(id);
        }

        // --- Serialization ---

        public void OnBeforeSerialize()
        {
            selected = new List<int>(_selection);
        }

        public void OnAfterDeserialize()
        {
            _selection = new HashSet<int>(selected ?? new List<int>());
            if (templates == null)
            {
                templates = new List<Template>();
            }
        }

        // --- Selection and row ---

        public void Select(IEnumerable<int> ids)
        {
            var next = new HashSet<int>(ids);
            if (next.SetEquals(_selection))
            {
                // A sweep selects on every pointer move; the same notes again change nothing.
                return;
            }

            _selection = next;
            NotifySelection();
        }

        public void AddToSelection(IEnumerable<int> ids)
        {
            foreach (var id in ids)
            {
                _selection.Add(id);
            }

            NotifySelection();
        }

        public void RemoveFromSelection(IEnumerable<int> ids)
        {
            foreach (var id in ids)
            {
                _selection.Remove(id);
            }

            NotifySelection();
        }

        public void ClearSelection()
        {
            if (_selection.Count == 0)
            {
                return;
            }

            _selection.Clear();
            NotifySelection();
        }

        /// <summary>Sets the row last touched: a lane with <paramref name="kind"/>, or the track's own row with null.</summary>
        public void SetRow(int track, AlpsEffectKind? kind)
        {
            var next = new Row { track = track, lane = kind.HasValue, kind = kind ?? default };
            if (next.track == row.track && next.lane == row.lane && (!next.lane || next.kind == row.kind))
            {
                return;
            }

            row = next;
            NotifySelection();
        }

        public void ClearRow()
        {
            row = default;
            NotifySelection();
        }

        public void SetRange(float start, float end)
        {
            range = new SweptRange { set = true, start = start, end = end, key = SelectionKey() };
        }

        public void ClearRange()
        {
            range = default;
        }

        /// <summary>The selected notes of <paramref name="sequence"/>, in its list order.</summary>
        public List<AlpsNote> SelectedNotes(AlpsSequence sequence)
        {
            var notes = new List<AlpsNote>();
            foreach (var note in sequence.notes)
            {
                if (note != null && _selection.Contains(note.id))
                {
                    notes.Add(note);
                }
            }

            return notes;
        }

        /// <summary>The selection as one text, so a range can tell whether it still belongs to it.</summary>
        public string SelectionKey()
        {
            return string.Join(",", _selection.OrderBy(id => id));
        }

        private void NotifySelection()
        {
            SelectionChanged?.Invoke();
        }

        // --- Commit ---

        /// <summary>
        /// Asks the next <see cref="Commit"/> to let the selected notes cover what they lie over,
        /// as an edit of their start or length in the inspector does.
        /// </summary>
        public void ResolveSelectionOnCommit()
        {
            _resolvePending = true;
        }

        /// <summary>
        /// Asks the next <see cref="Commit"/> to let the notes of <paramref name="ids"/> cover what
        /// they lie over: the notes an edit changed, which the selection need no longer be by the
        /// time it commits (a typed value commits when the focus leaves it, as for a click on
        /// another note).
        /// </summary>
        public void ResolveOnCommit(IEnumerable<int> ids)
        {
            foreach (var id in ids)
            {
                _resolveIds.Add(id);
            }
        }

        /// <summary>Asks the next <see cref="Commit"/> to let a group's copies cover what they lie over.</summary>
        public void CoverGroupOnCommit(int groupId)
        {
            _coverPending.Add(groupId);
        }

        /// <summary>
        /// What follows every edit: the pending covers, the groups kept as tight around their
        /// notes as they were in <paramref name="before"/> (the sequence before the edit, when it
        /// is known), then <see cref="AlpsSequence.Sanitize"/> (fades fitted, groups kept round
        /// their notes), the templates refreshed from their notes, and the selection, the row and
        /// the range kept to what still exists.
        /// </summary>
        public void Commit(AlpsSequence sequence, AlpsSequence before = null)
        {
            if (_resolvePending)
            {
                _resolvePending = false;
                _resolveIds.UnionWith(_selection);
            }

            if (_resolveIds.Count > 0)
            {
                var ids = new HashSet<int>(_resolveIds);
                _resolveIds.Clear();
                AlpsSequenceEditing.Resolve(sequence, ids);
            }

            if (before != null)
            {
                AlpsSequenceEditing.FollowNotes(sequence, AlpsSequenceEditing.GroupFits(before), true);
            }

            foreach (var id in _coverPending)
            {
                AlpsSequenceEditing.CoverGroup(sequence, id);
            }

            _coverPending.Clear();
            sequence.Sanitize();
            RefreshTemplates(sequence);
            Prune(sequence);
        }

        /// <summary>Keeps the selection, the row and the range to what <paramref name="sequence"/> still has, as after an undo.</summary>
        public void Prune(AlpsSequence sequence)
        {
            var before = _selection.Count;
            _selection.RemoveWhere(id => sequence.FindNote(id) == null);
            var changed = before != _selection.Count;

            if (row.IsSet)
            {
                var track = sequence.FindTrack(row.track);
                if (track == null || (row.lane && !track.HasLane(row.kind)))
                {
                    row = default;
                    changed = true;
                }
            }

            if (range.set && range.key != SelectionKey())
            {
                range = default;
            }

            if (changed)
            {
                NotifySelection();
            }
        }

        /// <summary>
        /// Drops everything that belongs to one show, for when the window shows another. The
        /// clipboard goes too: its notes keep the ids of the tracks they came from, which another
        /// show gives to tracks of its own.
        /// </summary>
        public void Reset()
        {
            _selection.Clear();
            row = default;
            templates.Clear();
            range = default;
            clip = null;
            hasClip = false;
            _resolvePending = false;
            _resolveIds.Clear();
            _coverPending.Clear();
            NotifySelection();
        }

        // --- Templates ---

        /// <summary>
        /// A single selected note becomes what a new note of its
        /// kind inherits.
        /// </summary>
        public void SetTemplate(AlpsSequence sequence)
        {
            var notes = SelectedNotes(sequence);
            if (notes.Count != 1)
            {
                return;
            }

            SetTemplateNote(notes[0]);
        }

        private void SetTemplateNote(AlpsNote note)
        {
            var entry = templates.Find(t => t.kind == note.kind);
            if (entry == null)
            {
                entry = new Template { kind = note.kind };
                templates.Add(entry);
            }

            entry.id = note.id;
            entry.note = new AlpsNote(note);
        }

        private void RefreshTemplates(AlpsSequence sequence)
        {
            foreach (var entry in templates)
            {
                var note = sequence.FindNote(entry.id);
                if (note != null && note.kind == entry.kind)
                {
                    entry.note = new AlpsNote(note);
                }
            }
        }

        /// <summary>
        /// The note a new note of <paramref name="kind"/> takes
        /// after: the last one touched while it exists, else what it was when last touched, else
        /// the note before <paramref name="start"/> on the same lane. A copy, or null.
        /// </summary>
        public AlpsNote TemplateFor(AlpsSequence sequence, AlpsSequenceTrack track, AlpsEffectKind kind, float start)
        {
            var entry = templates.Find(t => t.kind == kind);
            if (entry != null)
            {
                var note = sequence.FindNote(entry.id);
                if (note != null && note.kind == kind)
                {
                    return new AlpsNote(note);
                }

                if (entry.note != null)
                {
                    return new AlpsNote(entry.note);
                }
            }

            AlpsNote before = null;
            foreach (var note in sequence.notes)
            {
                if (note != null && note.track == track.id && note.kind == kind && note.start <= start && (before == null || note.start > before.start))
                {
                    before = note;
                }
            }

            return before != null ? new AlpsNote(before) : null;
        }

        /// <summary>
        /// A new note takes the length, the fades, how it counts
        /// the fixtures and the content of the note it takes after, and not its repeat or its
        /// group: a looped note gives the length of the note itself. <paramref name="length"/>
        /// overrides the length. It becomes the template of its kind.
        /// </summary>
        public AlpsNote NewNote(AlpsSequence sequence, AlpsSequenceTrack track, AlpsEffectKind kind, float start, float? length = null)
        {
            var source = TemplateFor(sequence, track, kind, start);
            var beats = length ?? (source != null ? (source.Repeats ? source.HitLength : source.length) : AlpsSequenceEditing.Grid(sequence));
            var note = sequence.AddNote(track, kind, start, AlpsSequenceEditing.Rnd(Math.Max(AlpsSequenceEditing.MinLength, beats)),
                source != null ? new AlpsNoteEffect(source.effect) : AlpsNoteEffect.Create(kind));
            if (source != null)
            {
                note.lag = source.lag;
                note.fixtureGroupSize = source.fixtureGroupSize;
                note.order = source.order;
                note.symmetric = source.symmetric;
                note.fadeIn = source.fadeIn;
                note.fadeOut = source.fadeOut;
                note.shape = source.shape;
            }

            SetTemplateNote(note);
            return note;
        }

        /// <summary>A new note on the grid line at or before <paramref name="beat"/> (or at it with Alt).</summary>
        public AlpsNote PlaceNote(AlpsSequence sequence, AlpsSequenceTrack track, AlpsEffectKind kind, double beat, bool free)
        {
            return NewNote(sequence, track, kind, AlpsSequenceEditing.PlaceBeat(sequence, beat, free));
        }

        // --- Commands on the selection ---

        /// <summary>
        /// A note on the lane last touched, at the grid line at or
        /// before <paramref name="beat"/> (the playhead), covering what it lies over and selected.
        /// </summary>
        public AlpsNote Tap(AlpsSequence sequence, double beat)
        {
            var track = row.IsSet && row.lane ? sequence.FindTrack(row.track) : null;
            if (track == null)
            {
                return null;
            }

            var note = PlaceNote(sequence, track, row.kind, beat, false);
            AlpsSequenceEditing.Resolve(sequence, new HashSet<int> { note.id });
            Select(new[] { note.id });
            return note;
        }

        /// <summary>Deletes the selected notes and clears the selection and the swept range.</summary>
        public bool DeleteSelection(AlpsSequence sequence)
        {
            if (_selection.Count == 0)
            {
                return false;
            }

            sequence.notes.RemoveAll(note => note == null || _selection.Contains(note.id));
            range = default;
            ClearSelection();
            return true;
        }

        /// <summary>
        /// The range a selection copies and duplicates by: the
        /// range swept with the select tool while the selection is the one it made, else from the
        /// first note's beat to the last one's end rounded up to whole beats.
        /// </summary>
        public SelectionRange RangeOf(AlpsSequence sequence, List<AlpsNote> notes)
        {
            if (range.set && range.key == SelectionKey())
            {
                return new SelectionRange { start = range.start, width = range.end - range.start, unit = AlpsSequenceEditing.Grid(sequence), swept = true };
            }

            var low = notes.Min(note => note.start);
            var high = notes.Max(note => note.End);
            return new SelectionRange
            {
                start = (float)Math.Floor(low + 1e-6),
                width = (float)Math.Max(1.0, Math.Ceiling(high - low - 1e-6)),
                unit = 1f,
                swept = false,
            };
        }

        /// <summary>
        /// Copies of <paramref name="notes"/> moved by
        /// <paramref name="offset"/> beats, on <paramref name="to"/> when given, out of any group,
        /// covering what they lie over and selected. A copy that would start before sequence
        /// time 0 is left out, and so is one <paramref name="takes"/> says its track cannot play
        /// (a laser on a track without one).
        /// </summary>
        public HashSet<int> PlaceCopies(AlpsSequence sequence, IEnumerable<AlpsNote> notes, double offset, AlpsSequenceTrack to,
            Func<AlpsSequenceTrack, AlpsEffectKind, bool> takes = null)
        {
            var ids = new HashSet<int>();
            var min = AlpsSequenceEditing.MinBeat(sequence);
            foreach (var source in notes)
            {
                var start = AlpsSequenceEditing.Rnd(source.start + offset);
                if (start < min - 1e-6f)
                {
                    continue;
                }

                var track = to ?? sequence.FindTrack(source.track);
                if (track == null || (takes != null && !track.HasLane(source.kind) && !takes(track, source.kind)))
                {
                    continue;
                }

                var copy = new AlpsNote(source) { id = sequence.NewId(), group = 0, start = start, track = track.id };
                track.AddLane(copy.kind);
                sequence.notes.Add(copy);
                ids.Add(copy.id);
            }

            if (ids.Count > 0)
            {
                AlpsSequenceEditing.Resolve(sequence, ids);
                Select(ids);
            }

            return ids;
        }

        /// <summary>
        /// Ctrl+D: copies of the selection just after it, by the
        /// width of the range it copies by. A swept range moves along with them.
        /// </summary>
        public bool Duplicate(AlpsSequence sequence)
        {
            var notes = SelectedNotes(sequence);
            if (notes.Count == 0)
            {
                return false;
            }

            var copyRange = RangeOf(sequence, notes);
            var ids = PlaceCopies(sequence, notes, copyRange.width, null);
            if (copyRange.swept && ids.Count > 0)
            {
                SetRange(copyRange.start + copyRange.width, copyRange.start + 2f * copyRange.width);
            }
            else
            {
                range = default;
            }

            return ids.Count > 0;
        }

        /// <summary>Ctrl+C: the selection and the range it is copied by.</summary>
        public bool Copy(AlpsSequence sequence)
        {
            var notes = SelectedNotes(sequence);
            if (notes.Count == 0)
            {
                return false;
            }

            var copyRange = RangeOf(sequence, notes);
            clip = new Clip { head = copyRange.start, width = copyRange.width, unit = copyRange.unit };
            foreach (var note in notes)
            {
                clip.notes.Add(new AlpsNote(note));
            }

            hasClip = true;
            return true;
        }

        /// <summary>Where a paste at <paramref name="beat"/> puts the head of the copied range, on the grid it was copied with.</summary>
        public float PasteTarget(double beat, bool free)
        {
            var unit = HasClip && clip.unit > 0f ? clip.unit : 1f;
            return (float)(free ? beat : Math.Floor(beat / unit + 1e-6) * unit);
        }

        /// <summary>
        /// Ctrl+V: the copied notes with the head of their range
        /// at <paramref name="beat"/>. Notes copied from one track go to <paramref name="trackId"/>
        /// (or the row last touched) when that is another track; from several they keep theirs.
        /// </summary>
        public bool Paste(AlpsSequence sequence, double beat, int? trackId, Func<AlpsSequenceTrack, AlpsEffectKind, bool> takes = null)
        {
            if (!HasClip)
            {
                return false;
            }

            var tracks = new HashSet<int>(clip.notes.Select(note => note.track));
            var target = trackId ?? (row.IsSet ? row.track : (int?)null);
            var to = tracks.Count == 1 && target.HasValue && target.Value != clip.notes[0].track ? sequence.FindTrack(target.Value) : null;
            return PlaceCopies(sequence, clip.notes, beat - clip.head, to, takes).Count > 0;
        }

        /// <summary>Splits the selected notes at <paramref name="beat"/>: the backs become the selection.</summary>
        public bool SplitSelection(AlpsSequence sequence, double beat)
        {
            var backs = AlpsSequenceEditing.Split(sequence, SelectedNotes(sequence), beat);
            if (backs.Count == 0)
            {
                return false;
            }

            Select(backs.Select(note => note.id));
            return true;
        }

        /// <summary>Sets how often the selected notes play: each plays <paramref name="times"/> times and covers what it then lies over.</summary>
        public bool SetRepeat(AlpsSequence sequence, double times)
        {
            var notes = SelectedNotes(sequence);
            if (notes.Count == 0)
            {
                return false;
            }

            foreach (var note in notes)
            {
                AlpsSequenceEditing.SetTimes(note, times);
            }

            AlpsSequenceEditing.Resolve(sequence, new HashSet<int>(_selection));
            return true;
        }

        /// <summary>Speeds the selected notes up or down: <paramref name="factor"/> 0.5 is twice as fast, 2 half as fast.</summary>
        public bool SpeedSelection(AlpsSequence sequence, double factor)
        {
            var notes = SelectedNotes(sequence).Where(note => note.Repeats).ToList();
            if (notes.Count == 0)
            {
                return false;
            }

            foreach (var note in notes)
            {
                AlpsSequenceEditing.SpeedBy(note, factor);
            }

            return true;
        }

        // --- Groups ---

        /// <summary>The groups whose notes are all among <paramref name="ids"/>.</summary>
        public static List<AlpsNoteGroup> WholeGroups(AlpsSequence sequence, ICollection<int> ids)
        {
            var groups = new List<AlpsNoteGroup>();
            foreach (var group in sequence.groups)
            {
                if (group == null)
                {
                    continue;
                }

                var members = sequence.MembersOf(group.id);
                if (members.Count > 0 && members.All(note => ids.Contains(note.id)))
                {
                    groups.Add(group);
                }
            }

            return groups;
        }

        /// <summary>The group the selection is, when it is all of one group's notes and nothing else.</summary>
        public AlpsNoteGroup SelectedGroup(AlpsSequence sequence)
        {
            var notes = SelectedNotes(sequence);
            if (notes.Count == 0 || notes[0].group == 0 || notes.Any(note => note.group != notes[0].group))
            {
                return null;
            }

            var group = sequence.FindGroup(notes[0].group);
            return group != null && sequence.MembersOf(group.id).Count == notes.Count ? group : null;
        }

        /// <summary>Notes group only with notes of their own lane, two at least, and not when they are a group already.</summary>
        public bool CanGroup(AlpsSequence sequence)
        {
            var notes = SelectedNotes(sequence);
            return notes.Count > 1
                   && notes.All(note => note.track == notes[0].track && note.kind == notes[0].kind)
                   && SelectedGroup(sequence) == null;
        }

        /// <summary>
        /// Ctrl+G: the selection becomes a group of one round, from its first note's start to
        /// its last note's end, which it then keeps to as the notes change.
        /// </summary>
        public AlpsNoteGroup GroupSelection(AlpsSequence sequence)
        {
            if (!CanGroup(sequence))
            {
                return null;
            }

            var notes = SelectedNotes(sequence);
            var low = notes.Min(note => note.start);
            var high = notes.Max(note => (double)note.End);
            var span = AlpsSequenceEditing.R6(high - low);
            var group = sequence.AddGroup(low, span, span);
            foreach (var note in notes)
            {
                note.group = group.id;
            }

            range = default;
            return group;
        }

        /// <summary>The copies become notes, and every note that was in the groups is selected.</summary>
        public bool Ungroup(AlpsSequence sequence, ICollection<int> groupIds)
        {
            if (groupIds.Count == 0)
            {
                return false;
            }

            var ids = AlpsSequenceEditing.Ungroup(sequence, groupIds);
            range = default;
            Select(ids);
            return true;
        }

        /// <summary>Ctrl+Shift+G: ungroups every group a selected note is in.</summary>
        public bool UngroupSelection(AlpsSequence sequence)
        {
            var groups = new HashSet<int>();
            foreach (var note in SelectedNotes(sequence))
            {
                if (note.group != 0 && sequence.FindGroup(note.group) != null)
                {
                    groups.Add(note.group);
                }
            }

            return Ungroup(sequence, groups);
        }

        // --- Marquee ---

        /// <summary>
        /// The notes on <paramref name="rows"/> that overlap
        /// <paramref name="from"/> to <paramref name="to"/>, added to <paramref name="baseIds"/>
        /// when given. A track's own row takes every note of the track.
        /// </summary>
        public static HashSet<int> MarqueeHits(AlpsSequence sequence, IEnumerable<Row> rows, double from, double to, IEnumerable<int> baseIds)
        {
            var candidates = new List<AlpsNote>();
            foreach (var hit in rows)
            {
                foreach (var note in sequence.notes)
                {
                    if (note != null && note.track == hit.track && (!hit.lane || note.kind == hit.kind))
                    {
                        candidates.Add(note);
                    }
                }
            }

            return MarqueeHits(candidates, from, to, baseIds);
        }

        /// <summary>
        /// <see cref="MarqueeHits(AlpsSequence,IEnumerable{Row},double,double,IEnumerable{int})"/>
        /// from the notes of the rows swept, gathered already (the view keeps them by lane).
        /// </summary>
        public static HashSet<int> MarqueeHits(IEnumerable<AlpsNote> candidates, double from, double to, IEnumerable<int> baseIds)
        {
            var ids = baseIds != null ? new HashSet<int>(baseIds) : new HashSet<int>();
            foreach (var note in candidates)
            {
                if (note != null && note.End > from + 1e-6 && note.start < to - 1e-6)
                {
                    ids.Add(note.id);
                }
            }

            return ids;
        }
    }
}
