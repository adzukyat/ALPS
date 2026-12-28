using System;
using System.Collections.Generic;
using UnityEngine;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// The whole ALPS timeline of a show, which the one clip of an <see cref="AlpsShowTrack"/>
    /// holds: the tempo map, the reference audio, the tracks, the notes and the groups. Notes
    /// are stored in beats; <see cref="AlpsTempoMap"/> turns beats into seconds after the
    /// Timeline clip's start. Tracks, notes and groups refer to each other by ids, which
    /// <see cref="NewId"/> hands out. The helpers here keep the references whole (a note's lane
    /// is on its track, a group has notes), and <see cref="Sanitize"/> brings a sequence loaded
    /// from anywhere back to that.
    /// </summary>
    [Serializable]
    public partial class AlpsSequence
    {
        public const float DefaultBpm = 120f;
        public const float MinBpm = 1f;
        public const float MaxBpm = 999f;
        public const float DefaultReferenceVolume = 0.25f;
        public const float DefaultGridBeats = 0.25f;
        public const float DefaultPixelsPerBeat = 26f;
        public const float MinPixelsPerBeat = 5f;
        public const float MaxPixelsPerBeat = 140f;

        /// <summary>The tempo from beat 0 on, and of the beats before it, until the first change.</summary>
        public float bpm = DefaultBpm;
        /// <summary>Where beat 0 sits, in seconds after the Timeline clip's start: where the music's first beat is.</summary>
        public float firstBeatSeconds;
        /// <summary>Step changes of tempo, sorted, each after beat 0 (<see cref="AlpsTempoMap"/>).</summary>
        public List<AlpsTempoChange> tempoChanges = new List<AlpsTempoChange>();

        /// <summary>
        /// The music the show is made to, drawn and played in the window from sequence time 0.
        /// For the editor alone: a world build must not carry it.
        /// </summary>
        public AudioClip referenceAudio;
        /// <summary>How loud the window plays the reference audio, 0 to 1.</summary>
        public float referenceVolume = DefaultReferenceVolume;

        /// <summary>The tracks, in priority order: a track covers the ones before it, per effect kind.</summary>
        public List<AlpsSequenceTrack> tracks = new List<AlpsSequenceTrack>();
        /// <summary>Every note of every track, in no particular order.</summary>
        public List<AlpsNote> notes = new List<AlpsNote>();
        public List<AlpsNoteGroup> groups = new List<AlpsNoteGroup>();
        /// <summary>The id <see cref="NewId"/> hands out next, shared by tracks, notes and groups.</summary>
        public int nextId = 1;

        /// <summary>The beats the window snaps to. Window state that travels with the data.</summary>
        public float gridBeats = DefaultGridBeats;
        /// <summary>The window's zoom, in pixels per beat. Window state that travels with the data.</summary>
        public float pixelsPerBeat = DefaultPixelsPerBeat;

        public AlpsSequence() { }

        /// <summary>A deep copy. The reference audio is the same asset, and the tracks keep their target names.</summary>
        public AlpsSequence(AlpsSequence other)
        {
            bpm = other.bpm;
            firstBeatSeconds = other.firstBeatSeconds;
            tempoChanges = new List<AlpsTempoChange>();
            if (other.tempoChanges != null)
            {
                foreach (var change in other.tempoChanges)
                {
                    tempoChanges.Add(change != null ? new AlpsTempoChange(change) : null);
                }
            }

            referenceAudio = other.referenceAudio;
            referenceVolume = other.referenceVolume;

            tracks = new List<AlpsSequenceTrack>();
            if (other.tracks != null)
            {
                foreach (var track in other.tracks)
                {
                    tracks.Add(track != null ? new AlpsSequenceTrack(track) : null);
                }
            }

            notes = new List<AlpsNote>();
            if (other.notes != null)
            {
                foreach (var note in other.notes)
                {
                    notes.Add(note != null ? new AlpsNote(note) : null);
                }
            }

            groups = new List<AlpsNoteGroup>();
            if (other.groups != null)
            {
                foreach (var group in other.groups)
                {
                    groups.Add(group != null ? new AlpsNoteGroup(group) : null);
                }
            }

            nextId = other.nextId;
            gridBeats = other.gridBeats;
            pixelsPerBeat = other.pixelsPerBeat;
        }

        /// <summary>A new id for a track, a note or a group.</summary>
        public int NewId()
        {
            if (nextId < 1)
            {
                nextId = 1;
            }

            return nextId++;
        }

        // --- Tracks ---

        /// <summary>Adds a track with no target and the given lanes at the end of the list, where it covers every other.</summary>
        public AlpsSequenceTrack AddTrack(params AlpsEffectKind[] lanes)
        {
            var track = new AlpsSequenceTrack { id = NewId() };
            if (lanes != null)
            {
                foreach (var kind in lanes)
                {
                    track.AddLane(kind);
                }
            }

            tracks.Add(track);
            return track;
        }

        public AlpsSequenceTrack FindTrack(int id)
        {
            foreach (var track in tracks)
            {
                if (track != null && track.id == id)
                {
                    return track;
                }
            }

            return null;
        }

        /// <summary>The place of the track in the priority order, or -1.</summary>
        public int TrackIndex(int id)
        {
            for (var i = 0; i < tracks.Count; i++)
            {
                if (tracks[i] != null && tracks[i].id == id)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>The track <paramref name="note"/> is on, or null.</summary>
        public AlpsSequenceTrack TrackOf(AlpsNote note)
        {
            return note != null ? FindTrack(note.track) : null;
        }

        /// <summary>Moves a track to <paramref name="index"/> of the list (clamped), which is its priority.</summary>
        public bool MoveTrack(int id, int index)
        {
            var from = TrackIndex(id);
            if (from < 0)
            {
                return false;
            }

            var track = tracks[from];
            tracks.RemoveAt(from);
            tracks.Insert(Mathf.Clamp(index, 0, tracks.Count), track);
            return true;
        }

        /// <summary>
        /// Removes a track with its notes, and the groups that are left with none. Its target's
        /// entry on the director stays, unused.
        /// </summary>
        public bool RemoveTrack(int id)
        {
            var index = TrackIndex(id);
            if (index < 0)
            {
                return false;
            }

            tracks.RemoveAt(index);
            notes.RemoveAll(note => note == null || note.track == id);
            NormalizeGroups();
            return true;
        }

        // --- Lanes ---

        /// <summary>Adds the lane of <paramref name="kind"/> to a track, unless it has it.</summary>
        public bool AddLane(int trackId, AlpsEffectKind kind)
        {
            var track = FindTrack(trackId);
            if (track == null)
            {
                return false;
            }

            track.AddLane(kind);
            return true;
        }

        /// <summary>Removes a lane with its notes, and the groups that are left with none.</summary>
        public bool RemoveLane(int trackId, AlpsEffectKind kind)
        {
            var track = FindTrack(trackId);
            if (track == null || !track.HasLane(kind))
            {
                return false;
            }

            track.lanes.Remove(kind);
            notes.RemoveAll(note => note == null || (note.track == trackId && note.kind == kind));
            NormalizeGroups();
            return true;
        }

        /// <summary>The notes on one lane, by start, notes with the same start in list order.</summary>
        public List<AlpsNote> NotesOn(int trackId, AlpsEffectKind kind)
        {
            var lane = new List<AlpsNote>();
            foreach (var note in notes)
            {
                if (note == null || note.track != trackId || note.kind != kind)
                {
                    continue;
                }

                var index = lane.Count;
                while (index > 0 && lane[index - 1].start > note.start)
                {
                    index--;
                }

                lane.Insert(index, note);
            }

            return lane;
        }

        // --- Notes ---

        /// <summary>
        /// Adds a note to a lane of <paramref name="track"/>, adding the lane if the track has
        /// none of its kind. The note takes <paramref name="effect"/> as it is, so a caller that
        /// shares one passes a copy; without one it gets <see cref="AlpsNoteEffect.Create"/>.
        /// Everything else starts at the field defaults of <see cref="AlpsNote"/>.
        /// </summary>
        public AlpsNote AddNote(AlpsSequenceTrack track, AlpsEffectKind kind, float start, float length, AlpsNoteEffect effect = null)
        {
            track.AddLane(kind);
            var note = new AlpsNote
            {
                id = NewId(),
                track = track.id,
                kind = kind,
                start = start,
                length = length,
                effect = effect ?? AlpsNoteEffect.Create(kind),
            };
            notes.Add(note);
            return note;
        }

        /// <summary>
        /// Adds a deep copy of <paramref name="source"/> with an id of its own, on the same lane
        /// and in the same group, and returns it. The lane is added if its track lacks it.
        /// </summary>
        public AlpsNote AddNoteCopy(AlpsNote source)
        {
            var note = new AlpsNote(source) { id = NewId() };
            var track = FindTrack(note.track);
            if (track != null)
            {
                track.AddLane(note.kind);
            }

            notes.Add(note);
            return note;
        }

        public AlpsNote FindNote(int id)
        {
            foreach (var note in notes)
            {
                if (note != null && note.id == id)
                {
                    return note;
                }
            }

            return null;
        }

        /// <summary>Removes a note, and its group if that is left with none.</summary>
        public bool RemoveNote(int id)
        {
            if (notes.RemoveAll(note => note != null && note.id == id) == 0)
            {
                return false;
            }

            NormalizeGroups();
            return true;
        }

        // --- Groups ---

        /// <summary>
        /// Adds a group of one round from <paramref name="start"/>, <paramref name="span"/> beats
        /// long, its rounds reaching <paramref name="length"/> beats. Notes join it by taking its id
        /// in <see cref="AlpsNote.group"/>; until one does, <see cref="NormalizeGroups"/> drops it.
        /// </summary>
        public AlpsNoteGroup AddGroup(float start, float span, float length)
        {
            var group = new AlpsNoteGroup { id = NewId(), start = start, span = span, length = Mathf.Max(span, length) };
            groups.Add(group);
            return group;
        }

        public AlpsNoteGroup FindGroup(int id)
        {
            if (id == 0)
            {
                return null;
            }

            foreach (var group in groups)
            {
                if (group != null && group.id == id)
                {
                    return group;
                }
            }

            return null;
        }

        /// <summary>The notes of a group, in list order.</summary>
        public List<AlpsNote> MembersOf(int groupId)
        {
            var members = new List<AlpsNote>();
            if (groupId == 0)
            {
                return members;
            }

            foreach (var note in notes)
            {
                if (note != null && note.group == groupId)
                {
                    members.Add(note);
                }
            }

            return members;
        }

        /// <summary>
        /// Removes a group; its notes stay where they are, in no group. The copies its rounds
        /// played are not made into notes here: the window does that before it ungroups.
        /// </summary>
        public bool RemoveGroup(int id)
        {
            if (id == 0 || groups.RemoveAll(group => group != null && group.id == id) == 0)
            {
                return false;
            }

            foreach (var note in notes)
            {
                if (note != null && note.group == id)
                {
                    note.group = 0;
                }
            }

            return true;
        }

        /// <summary>
        /// Keeps every group around its notes: a group
        /// without notes goes, one round reaches from the earliest of its start and its notes'
        /// starts to the latest of its own end and its notes' ends, and the rounds keep how many
        /// times they played. A note naming a group that is gone leaves it.
        /// </summary>
        public void NormalizeGroups()
        {
            // Each group's reach over its notes, in one walk over the notes.
            var low = new Dictionary<int, float>(groups.Count);
            var high = new Dictionary<int, float>(groups.Count);
            foreach (var note in notes)
            {
                if (note == null || note.group == 0)
                {
                    continue;
                }

                low[note.group] = low.TryGetValue(note.group, out var l) ? Mathf.Min(l, note.start) : note.start;
                high[note.group] = high.TryGetValue(note.group, out var h) ? Mathf.Max(h, note.End) : note.End;
            }

            var kept = new List<AlpsNoteGroup>();
            var keptIds = new HashSet<int>();
            foreach (var group in groups)
            {
                // A group whose notes start nowhere has no reach either.
                if (group == null || !low.TryGetValue(group.id, out var l) || float.IsPositiveInfinity(l))
                {
                    continue;
                }

                NormalGroup(group, l, high[group.id], out group.start, out group.span, out group.length);
                kept.Add(group);
                keptIds.Add(group.id);
            }

            groups = kept;

            foreach (var note in notes)
            {
                if (note != null && note.group != 0 && !keptIds.Contains(note.group))
                {
                    note.group = 0;
                }
            }
        }

        /// <summary>
        /// Where <see cref="NormalizeGroups"/> puts a group whose notes reach from
        /// <paramref name="low"/> to <paramref name="high"/>: one round from the earliest of its
        /// start and its notes' starts to the latest of its end and its notes' ends, as many
        /// rounds as it played.
        /// </summary>
        private static void NormalGroup(AlpsNoteGroup group, float low, float high, out float start, out float span, out float length)
        {
            // In double, and the rounds over the span as it is kept, so that a group already in
            // place comes out as it is: the rounds times the reach in float came back a step off
            // the length, which rounding to six decimals then kept, and the group crept on with
            // every call.
            var from = Math.Min((double)group.start, low);
            var reach = Math.Max((double)group.start + group.span, high) - from;
            var rounds = Math.Max(1.0, group.length / Math.Max((double)group.span, AlpsNote.Epsilon));
            start = Round6(from);
            span = Round6(reach);
            length = Round6(Math.Max(span, rounds * span));
        }

        private static float Round6(double x)
        {
            return (float)(Math.Round(x * 1e6) / 1e6);
        }

        /// <summary>Whether <see cref="NormalizeGroups"/> would leave <paramref name="group"/> as it is.</summary>
        private static bool GroupIsNormal(AlpsNoteGroup group, float low, float high)
        {
            NormalGroup(group, low, high, out var start, out var span, out var length);
            return start == group.start && span == group.span && length == group.length;
        }

        // --- Length ---

        /// <summary>
        /// The beat the show ends on: the end of its last note or of its last group's rounds,
        /// and 0 without either. The timeline itself has no length.
        /// </summary>
        public float EndBeat()
        {
            var end = 0f;
            foreach (var note in notes)
            {
                if (note != null)
                {
                    end = Mathf.Max(end, note.End);
                }
            }

            foreach (var group in groups)
            {
                if (group != null)
                {
                    end = Mathf.Max(end, group.End);
                }
            }

            return end;
        }

        /// <summary>
        /// How long the Timeline clip holding the sequence lasts, in seconds: to the end of its
        /// last note, and at least one bar (<see cref="AlpsTempoMap.BeatsPerBar"/>).
        /// </summary>
        public double DurationSeconds()
        {
            var seconds = AlpsTempoMap.SecondsAt(this, Mathf.Max(EndBeat(), AlpsTempoMap.BeatsPerBar));
            return Math.Max(seconds, MinDurationSeconds);
        }

        /// <summary>The shortest a Timeline clip holding a sequence is, should beat 0 sit far before the clip's start.</summary>
        public const double MinDurationSeconds = 1.0 / 60.0;
    }
}
