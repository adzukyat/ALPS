using System;
using System.Collections.Generic;
using UnityEngine;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// A copy of a note that a group plays in one of its later rounds, before or after the notes
    /// of its lane cover it. It is not in the sequence: <see cref="note"/> is a detached clone
    /// that keeps the original's id and group, moved by whole rounds and cut where the group
    /// ends or a note covers it.
    /// </summary>
    public sealed class AlpsNoteCopy
    {
        public AlpsNote note;
        /// <summary>The id of the note it copies.</summary>
        public int of;
        /// <summary>The round it plays in, 1 for the first copy.</summary>
        public int round;
        /// <summary>Which piece of the copy it is, where a note covering it cut it in two.</summary>
        public int piece;

        /// <summary>A name that stays the same while the copy is the same.</summary>
        public string Key => "g" + note.group + "." + round + "." + of + "." + piece;
    }

    /// <summary>
    /// A group around its notes: one round
    /// reaches from the earliest of the group's start and its notes' starts to the latest of its
    /// own end and its notes' ends.
    /// </summary>
    public sealed class AlpsGroupSpan
    {
        public AlpsNoteGroup group;
        public List<AlpsNote> members;
        public float start;
        /// <summary>Beats of one round.</summary>
        public float span;
        /// <summary>How many times the group plays, its own round included.</summary>
        public float rounds;
        /// <summary>Beats from the start to the end of the notes, which a round is never shorter than.</summary>
        public float reach;
        /// <summary>Beats all the rounds take.</summary>
        public float length;

        public float End => start + length;
        public bool Repeats => length > span + 1e-6f;
    }

    /// <summary>
    /// A group's round as it stood against its notes before an edit, which
    /// <see cref="AlpsSequenceEditing.FollowNotes(AlpsSequence,System.Collections.Generic.Dictionary{int,AlpsGroupFit},bool)"/>
    /// keeps: whether it started on its first note's start and ended on its last note's end,
    /// and its round and length then.
    /// </summary>
    public struct AlpsGroupFit
    {
        public float start;
        public float span;
        public float length;
        public bool startOnNotes;
        public bool endOnNotes;
    }

    /// <summary>A hit a note shows, in beats from the note's start, and its number (0 is the first in the note, -1 one carried over from before it).</summary>
    public struct AlpsNoteHit
    {
        public float at;
        public int index;
    }

    /// <summary>What a handle of a note sets when it is dragged.</summary>
    public enum AlpsHandleRole
    {
        FadeIn,
        FadeOut,
        /// <summary>The bottom of the end of a repeating note: the length of the note itself.</summary>
        Hit,
        /// <summary>The top of the end: how many times the note plays.</summary>
        Loop,
        /// <summary>The interval between hits (set from the inspector, not drawn).</summary>
        Spacing,
    }

    /// <summary>A handle of a note: what it sets and the beat it sits on.</summary>
    public struct AlpsNoteHandle
    {
        public AlpsHandleRole role;
        public float beat;

        /// <summary>The diamonds of the fades sit on the top edge, the others at the end.</summary>
        public bool IsDiamond => role == AlpsHandleRole.FadeIn || role == AlpsHandleRole.FadeOut;
    }

    /// <summary>One block of a track's summary row: notes of the track that overlap, and their own stretches.</summary>
    public sealed class AlpsSummaryBlock
    {
        public float start;
        public float end;
        public readonly List<AlpsSummaryItem> items = new List<AlpsSummaryItem>();
    }

    /// <summary>A note or a group's copy of one in a summary block. A copy stands for the note it copies.</summary>
    public struct AlpsSummaryItem
    {
        public float start;
        public float end;
        public int id;
        public AlpsEffectKind kind;
        public bool copy;
    }

    /// <summary>
    /// The editing operations of the ALPS timeline: lengths, repeats and speed, fades, handles,
    /// placing and covering, splits, groups and their copies, and the lane order. A sequence has
    /// no length of its own, so nothing clamps a note to one; notes still do not start
    /// before sequence time 0 (<see cref="MinBeat"/>). Nothing here records undo or knows of a
    /// window: <see cref="AlpsSequencerState"/> adds the selection and what follows from it.
    /// </summary>
    public static class AlpsSequenceEditing
    {
        /// <summary>The shortest a note or hit can be made, in beats.</summary>
        public const float MinLength = 0.02f;

        /// <summary>The longest interval a repeat can have.</summary>
        public const float MaxSpacing = 64f;

        /// <summary>How many rounds or hits a loop walks at most, so a runaway count cannot hang the editor.</summary>
        private const int MaxSteps = 4096;

        // --- Numbers ---

        /// <summary>Rounds to the nearest whole number, a half up toward positive infinity (-2.5 to -2).</summary>
        public static double RoundHalfUp(double x)
        {
            return Math.Floor(x + 0.5);
        }

        /// <summary>Three decimals, which the beats the user sets keep.</summary>
        public static float Rnd(double x)
        {
            return (float)(RoundHalfUp(x * 1000.0) / 1000.0);
        }

        /// <summary>Six decimals, which derived beats keep.</summary>
        public static float R6(double x)
        {
            return (float)(RoundHalfUp(x * 1e6) / 1e6);
        }

        public static double Clamp(double x, double low, double high)
        {
            return Math.Min(high, Math.Max(low, x));
        }

        private static double Mod(double a, double n)
        {
            return ((a % n) + n) % n;
        }

        /// <summary>
        /// The earliest beat a note can start on: the beat of sequence time 0, which is negative
        /// when the music's first beat comes after the clip's start.
        /// </summary>
        public static float MinBeat(AlpsSequence sequence)
        {
            return sequence != null ? (float)AlpsTempoMap.BeatAt(sequence, 0.0) : 0f;
        }

        /// <summary>The grid the window snaps to, never 0.</summary>
        public static float Grid(AlpsSequence sequence)
        {
            return sequence != null && sequence.gridBeats > 0f ? sequence.gridBeats : AlpsSequence.DefaultGridBeats;
        }

        /// <summary>To the nearest grid line, or as it is with Alt held.</summary>
        public static double Snap(double beat, float grid, bool free)
        {
            return free ? beat : RoundHalfUp(beat / grid) * grid;
        }

        /// <summary>
        /// Where a note placed at <paramref name="beat"/> starts: the grid line at or before it,
        /// or the beat itself with Alt, never before <see cref="MinBeat"/> (then the first grid
        /// line at or after it).
        /// </summary>
        public static float PlaceBeat(AlpsSequence sequence, double beat, bool free)
        {
            var grid = Grid(sequence);
            var min = MinBeat(sequence);
            var start = free ? beat : Math.Floor(beat / grid + 1e-6) * grid;
            if (start < min - 1e-6)
            {
                start = free ? min : Math.Ceiling(min / grid - 1e-6) * grid;
            }

            return Rnd(start);
        }

        // --- One note: times, lengths and the interval ---

        /// <summary>
        /// How many times a note plays, itself included; 1 stops
        /// the repeat. A note that starts repeating repeats its own length, the copies end to end.
        /// The back of a split note has no note of its own to go back to and keeps one copy at
        /// least, and while a drag goes on (<paramref name="held"/>) a repeating note keeps its
        /// interval even at 1.
        /// </summary>
        public static void SetTimes(AlpsNote note, double times, bool held = false)
        {
            if (!(note.repeat > 0f))
            {
                if (times <= 1 + 1e-6)
                {
                    return;
                }

                note.repeat = Rnd(note.length);
                note.hit = 0f;
                note.clipIn = 0f;
            }

            if (times <= 1 + 1e-6 && !(note.clipIn > 1e-9f) && !held)
            {
                note.length = Rnd(note.HitLength);
                note.repeat = 0f;
                note.hit = 0f;
                return;
            }

            note.length = Rnd(Math.Max(MinLength, Math.Max(1.0, times) * note.repeat));
        }

        /// <summary>
        /// The length of the note itself while it repeats. Its
        /// copies follow it while they lie end to end (hit 0), so it keeps how many times it
        /// plays; with a gap or an overlap only the note's length changes.
        /// </summary>
        public static void SetHitLength(AlpsNote note, double value)
        {
            var x = Clamp(value, MinLength, note.repeat * AlpsNote.HitMax);
            if (note.hit > 0f)
            {
                note.hit = Rnd(x);
                return;
            }

            var times = note.Times;
            note.repeat = Rnd(x);
            note.length = Rnd(Math.Max(MinLength, times * note.repeat));
        }

        /// <summary>
        /// The interval from the start of the note to the start
        /// of its first copy. It keeps how many times the note plays and the note's own length.
        /// </summary>
        public static void SetSpacing(AlpsNote note, double value)
        {
            var hitLength = note.HitLength;
            var times = note.Times;
            var interval = Rnd(Clamp(value, MinLength, MaxSpacing));
            note.repeat = interval;
            note.hit = Math.Abs(hitLength - interval) < 1e-9 ? 0f : Rnd(Math.Min(hitLength, interval * AlpsNote.HitMax));
            note.length = Rnd(Math.Max(MinLength, times * interval));
        }

        /// <summary>
        /// Twice or half as fast. The interval, the hit, its
        /// fades, the lag, where the rhythm of a split piece stands and the blackout's fades all
        /// scale at once, and the note keeps its length, so it holds twice or half as many hits.
        /// </summary>
        public static void SpeedBy(AlpsNote note, double factor)
        {
            if (!(note.repeat > 0f))
            {
                return;
            }

            note.repeat = R6(Clamp(note.repeat * factor, MinLength, MaxSpacing));
            if (note.hit > 0f)
            {
                note.hit = R6(Clamp(note.hit * factor, MinLength, note.repeat * AlpsNote.HitMax));
            }

            note.lag = R6(Clamp(note.lag * factor, 0, 16));
            if (note.clipIn > 1e-9f)
            {
                var into = Mod(note.clipIn * factor, note.repeat);
                if (into < 1e-9 || note.repeat - into < 1e-9)
                {
                    into = note.repeat;
                }

                note.clipIn = R6(into);
            }

            var hitLength = note.HitLength;
            note.fadeIn = R6(Clamp(note.fadeIn * factor, 0, hitLength));
            note.fadeOut = R6(Clamp(note.fadeOut * factor, 0, hitLength));
            if (note.kind == AlpsEffectKind.Move && note.effect != null)
            {
                note.effect.blackoutFadeIn = R6(note.effect.blackoutFadeIn * factor);
                note.effect.blackoutFadeOut = R6(note.effect.blackoutFadeOut * factor);
            }
        }

        // --- Fades ---

        /// <summary>
        /// A note's two fades meet at most, so the one just set
        /// (<paramref name="fadeIn"/> says which) stops where the other begins.
        /// </summary>
        public static void KeepFades(AlpsNote note, bool fadeIn)
        {
            var room = note.FadeRoom;
            if (fadeIn)
            {
                var other = note.UsesFadeOut ? Math.Min(note.fadeOut, room) : 0f;
                note.fadeIn = Rnd(Clamp(note.fadeIn, 0, room - other));
            }
            else
            {
                note.fadeOut = Rnd(Clamp(note.fadeOut, 0, room - Math.Min(note.fadeIn, room)));
            }
        }

        /// <summary>
        /// A swing or a sway goes out and back by its note's
        /// fades, so one picked for a note without fades gets half the note's length each, on the
        /// half grid.
        /// </summary>
        public static void TwoFades(IEnumerable<AlpsNote> notes, float grid)
        {
            foreach (var note in notes)
            {
                if (!note.HasTwoValues || note.fadeIn > 0f || note.fadeOut > 0f)
                {
                    continue;
                }

                var length = note.Repeats ? note.HitLength : note.length;
                var half = grid / 2.0;
                var fade = Rnd(Math.Min(length / 2.0, Math.Max(half, Math.Floor(length / 2.0 / half + 1e-9) * half)));
                note.fadeIn = fade;
                note.fadeOut = fade;
            }
        }

        // --- Handles ---

        /// <summary>
        /// What dragging <paramref name="role"/> of
        /// <paramref name="source"/> (the note grabbed) to <paramref name="beat"/> sets. A hit's
        /// handles count from the note's first hit. Fades snap to the half grid, the rest to the grid.
        /// </summary>
        public static double HandleValue(AlpsHandleRole role, AlpsNote source, double beat, float grid, bool free)
        {
            var half = grid / 2.0;
            double Half(double x) => free ? x : RoundHalfUp(x / half) * half;
            var snapped = Snap(beat, grid, free);
            var repeats = source.Repeats;
            var firstHit = source.start + source.FirstHit;
            var hitLength = repeats ? source.HitLength : source.length;
            switch (role)
            {
                case AlpsHandleRole.FadeIn:
                    return Half(beat - firstHit);
                case AlpsHandleRole.FadeOut:
                    return Half(firstHit + hitLength - beat);
                case AlpsHandleRole.Hit:
                case AlpsHandleRole.Spacing:
                    return Math.Max(free ? MinLength : grid, snapped - firstHit);
                default:
                    return Math.Max(0, snapped - source.start) / (repeats ? source.repeat : source.length);
            }
        }

        /// <summary>
        /// Sets what a handle set to <paramref name="value"/>
        /// (from <see cref="HandleValue"/>) on <paramref name="note"/>, one of the notes selected.
        /// </summary>
        public static void SetHandle(AlpsHandleRole role, AlpsNote note, double value)
        {
            switch (role)
            {
                case AlpsHandleRole.FadeIn:
                    note.fadeIn = (float)value;
                    KeepFades(note, true);
                    return;
                case AlpsHandleRole.FadeOut:
                    note.fadeOut = (float)value;
                    KeepFades(note, false);
                    return;
                case AlpsHandleRole.Loop:
                    SetTimes(note, value, true);
                    return;
            }

            if (!note.Repeats)
            {
                return;
            }

            if (role == AlpsHandleRole.Hit)
            {
                SetHitLength(note, value);
            }
            else
            {
                SetSpacing(note, value);
            }
        }

        /// <summary>
        /// The hits that show in a note, in beats from its start:
        /// one for a note that does not repeat; for one that does, every hit from the first that
        /// starts in it (index 0), and for the back of a split note those carried over from
        /// before it (negative indexes), as far as they reach into it.
        /// </summary>
        public static List<AlpsNoteHit> HitsOf(AlpsNote note)
        {
            var hits = new List<AlpsNoteHit>();
            if (!note.Repeats)
            {
                hits.Add(new AlpsNoteHit { at = 0f, index = 0 });
                return hits;
            }

            double interval = note.repeat;
            double hitLength = note.HitLength;
            double first = note.FirstHit;
            var from = note.clipIn > 1e-9f ? -(int)Math.Ceiling(hitLength / interval + 1e-9) : 0;
            for (var i = from; first + i * interval < note.length - 1e-6 && hits.Count < MaxSteps; i++)
            {
                var at = first + i * interval;
                if (at + hitLength > 1e-6)
                {
                    hits.Add(new AlpsNoteHit { at = (float)at, index = i });
                }
            }

            return hits;
        }

        /// <summary>
        /// The fades of the note itself; the top of its end
        /// loops it the way a region loops in a DAW, and while it repeats the bottom of its end
        /// sets its length. The end of the last copy is the note's right edge, which sets how far
        /// the copies go. Only handles inside the note count. A gobo has no fade in.
        /// </summary>
        public static List<AlpsNoteHandle> HandlesOf(AlpsNote note)
        {
            var handles = new List<AlpsNoteHandle>();
            var repeats = note.Repeats;
            var start = note.start;
            var length = note.length;
            var hitLength = repeats ? note.HitLength : length;
            var first = start + note.FirstHit;
            var own = !repeats || !(note.clipIn > 1e-9f);

            if (note.UsesFadeIn)
            {
                handles.Add(new AlpsNoteHandle { role = AlpsHandleRole.FadeIn, beat = first + Math.Min(note.fadeIn, hitLength) });
            }

            if (note.UsesFadeOut)
            {
                handles.Add(new AlpsNoteHandle { role = AlpsHandleRole.FadeOut, beat = first + hitLength - Math.Min(note.fadeOut, hitLength) });
            }

            if (repeats && first + hitLength < start + length - 1e-6f)
            {
                handles.Add(new AlpsNoteHandle { role = AlpsHandleRole.Hit, beat = first + hitLength });
            }

            if (own)
            {
                handles.Add(new AlpsNoteHandle { role = AlpsHandleRole.Loop, beat = Math.Min(first + hitLength, start + length) });
            }

            handles.RemoveAll(handle => handle.beat < start - 1e-6f || handle.beat > start + length + 1e-6f);
            return handles;
        }

        /// <summary>
        /// How many order positions a note counts over
        /// <paramref name="fixtures"/> fixtures, after its fixture groups and its symmetry fold them.
        /// </summary>
        public static int SlotsOf(AlpsNote note, int fixtures)
        {
            var count = Math.Max(1, fixtures);
            var size = Math.Max(1, note.fixtureGroupSize);
            var groups = Math.Max(1, (int)Math.Ceiling(count / (double)size));
            return note.symmetric ? groups - groups / 2 : groups;
        }

        // --- Cutting ---

        /// <summary>
        /// What is left of <paramref name="start"/> to
        /// <paramref name="end"/> where something covers <paramref name="coverStart"/> to
        /// <paramref name="coverEnd"/>: none, one piece or two.
        /// </summary>
        public static List<Vector2> Pieces(double start, double end, double coverStart, double coverEnd)
        {
            var pieces = new List<Vector2>();
            if (start < coverStart - 1e-6)
            {
                pieces.Add(new Vector2((float)start, (float)Math.Min(end, coverStart)));
            }

            if (end > coverEnd + 1e-6)
            {
                pieces.Add(new Vector2((float)Math.Max(start, coverEnd), (float)end));
            }

            return pieces;
        }

        /// <summary>
        /// A piece cut from a repeating note goes on with its
        /// rhythm, its hits staying where they were, and has no first hit of its own, so a cut on
        /// a hit's start keeps the whole interval rather than 0.
        /// </summary>
        public static void KeepRhythm(AlpsNote piece, double start0, double clipIn0)
        {
            if (!(piece.repeat > 0f))
            {
                return;
            }

            var into = Mod(piece.start - (start0 - clipIn0), piece.repeat);
            if (into < 1e-6 || piece.repeat - into < 1e-6)
            {
                into = piece.repeat;
            }

            piece.clipIn = R6(into);
        }

        /// <summary>
        /// What is left of a group's copy where a note covers
        /// <paramref name="coverStart"/> to <paramref name="coverEnd"/>, cut the way a cut makes pieces.
        /// </summary>
        public static List<AlpsNoteCopy> CoverCopy(AlpsNoteCopy copy, double coverStart, double coverEnd)
        {
            var start = copy.note.start;
            var end = copy.note.start + copy.note.length;
            if (end <= coverStart + 1e-6 || start >= coverEnd - 1e-6)
            {
                return new List<AlpsNoteCopy> { copy };
            }

            var pieces = Pieces(start, end, coverStart, coverEnd);
            var result = new List<AlpsNoteCopy>();
            for (var i = 0; i < pieces.Count; i++)
            {
                var note = new AlpsNote(copy.note)
                {
                    start = Rnd(pieces[i].x),
                    length = Rnd(pieces[i].y - pieces[i].x),
                };
                if (note.start > start + 1e-6)
                {
                    KeepRhythm(note, start, copy.note.clipIn);
                }

                if (pieces.Count == 2 && !(copy.note.repeat > 0f))
                {
                    if (i == 0)
                    {
                        note.fadeOut = 0f;
                    }
                    else
                    {
                        note.fadeIn = 0f;
                    }
                }

                result.Add(new AlpsNoteCopy { note = note, of = copy.of, round = copy.round, piece = copy.piece });
            }

            return result;
        }

        /// <summary>
        /// What placing or moving the notes of
        /// <paramref name="winners"/> over others does. A note they cover is cut where they lie:
        /// shortened, cut in two or removed. A note that does not repeat stops fading at a cut,
        /// one that repeats keeps its hits' fades. <paramref name="copies"/> are a group's copies,
        /// which cover what they lie over like the winners, but for the notes of their own group.
        /// </summary>
        public static void Resolve(AlpsSequence sequence, ICollection<int> winners, IList<AlpsNoteCopy> copies = null)
        {
            var lanes = new Dictionary<long, List<KeyValuePair<AlpsNote, bool>>>();
            void Add(AlpsNote note, bool copy)
            {
                var key = LaneKey(note.track, note.kind);
                if (!lanes.TryGetValue(key, out var lane))
                {
                    lane = new List<KeyValuePair<AlpsNote, bool>>();
                    lanes.Add(key, lane);
                }

                lane.Add(new KeyValuePair<AlpsNote, bool>(note, copy));
            }

            foreach (var note in sequence.notes)
            {
                if (note != null)
                {
                    Add(note, false);
                }
            }

            if (copies != null)
            {
                foreach (var copy in copies)
                {
                    Add(copy.note, true);
                }
            }

            foreach (var lane in lanes.Values)
            {
                var touched = false;
                foreach (var entry in lane)
                {
                    if (entry.Value || winners.Contains(entry.Key.id))
                    {
                        touched = true;
                        break;
                    }
                }

                if (!touched)
                {
                    continue;
                }

                foreach (var over in lane)
                {
                    var m = over.Key;
                    if (!over.Value && !winners.Contains(m.id))
                    {
                        continue;
                    }

                    double coverStart = m.start;
                    double coverEnd = m.start + m.length;
                    foreach (var under in lane)
                    {
                        var o = under.Key;
                        if (under.Value || winners.Contains(o.id) || (over.Value && o.group == m.group))
                        {
                            continue;
                        }

                        double start = o.start;
                        double end = o.start + o.length;
                        if (end <= coverStart + 1e-6 || start >= coverEnd - 1e-6)
                        {
                            continue;
                        }

                        var pieces = Pieces(start, end, coverStart, coverEnd);
                        if (pieces.Count == 0)
                        {
                            o.length = 0f;
                            continue;
                        }

                        var clipIn0 = o.clipIn;
                        if (pieces.Count == 2)
                        {
                            var tail = new AlpsNote(o)
                            {
                                id = sequence.NewId(),
                                start = Rnd(pieces[1].x),
                                length = Rnd(pieces[1].y - pieces[1].x),
                            };
                            KeepRhythm(tail, start, clipIn0);
                            if (!(tail.repeat > 0f))
                            {
                                tail.fadeIn = 0f;
                                o.fadeOut = 0f;
                            }

                            sequence.notes.Add(tail);
                        }

                        o.start = Rnd(pieces[0].x);
                        o.length = Rnd(pieces[0].y - pieces[0].x);
                        if (o.start > start + 1e-6)
                        {
                            KeepRhythm(o, start, clipIn0);
                        }
                    }
                }
            }

            sequence.notes.RemoveAll(note => note == null || !(note.length > 1e-6f));
        }

        /// <summary>
        /// Splits each of <paramref name="notes"/> that
        /// <paramref name="beat"/> falls inside: the back of a split note goes on from where the
        /// front stopped, its hits where they were, and a note that does not repeat stops fading
        /// at the cut. Returns the backs.
        /// </summary>
        public static List<AlpsNote> Split(AlpsSequence sequence, IEnumerable<AlpsNote> notes, double beat)
        {
            var backs = new List<AlpsNote>();
            foreach (var note in new List<AlpsNote>(notes))
            {
                if (!(beat > note.start + 1e-6 && beat < note.End - 1e-6))
                {
                    continue;
                }

                var back = new AlpsNote(note)
                {
                    id = sequence.NewId(),
                    start = Rnd(beat),
                    length = Rnd(note.start + note.length - beat),
                };
                KeepRhythm(back, note.start, note.clipIn);
                if (!note.Repeats)
                {
                    back.fadeIn = 0f;
                    note.fadeOut = 0f;
                }

                note.length = Rnd(beat - note.start);
                sequence.notes.Add(back);
                backs.Add(back);
            }

            return backs;
        }

        // --- Groups ---

        /// <summary>How near a group's edge has to lie to its notes' extent, in beats, to count as on it.</summary>
        private const double GroupEdgeEpsilon = 1e-4;

        /// <summary>
        /// Every group's round against its notes' extent, as it is before an edit: whether it
        /// starts on its first note's start and ends on its last note's end, which
        /// <see cref="FollowNotes(AlpsSequence,Dictionary{int,AlpsGroupFit},bool)"/> keeps after it.
        /// </summary>
        public static Dictionary<int, AlpsGroupFit> GroupFits(AlpsSequence sequence)
        {
            var fits = new Dictionary<int, AlpsGroupFit>();
            if (sequence == null || sequence.groups == null || sequence.groups.Count == 0)
            {
                return fits;
            }

            NoteExtents(sequence, out var low, out var high);
            foreach (var group in sequence.groups)
            {
                if (group != null && low.TryGetValue(group.id, out var l))
                {
                    fits[group.id] = FitOf(group, l, high[group.id]);
                }
            }

            return fits;
        }

        /// <summary>A group's round against its notes' extent from <paramref name="low"/> to <paramref name="high"/>.</summary>
        public static AlpsGroupFit FitOf(AlpsNoteGroup group, double low, double high)
        {
            return new AlpsGroupFit
            {
                start = group.start,
                span = group.span,
                length = group.length,
                startOnNotes = Math.Abs(group.start - low) < GroupEdgeEpsilon,
                endOnNotes = Math.Abs(group.start + (double)group.span - high) < GroupEdgeEpsilon,
            };
        }

        /// <summary>
        /// Keeps the groups as tight around their notes as they were before an edit
        /// (<paramref name="fits"/>, from <see cref="GroupFits"/>): an edge that lay on the notes'
        /// extent follows it, growing or shrinking with it, and an edge set apart from the notes
        /// (a rest at the end of the round) stays where it is. A group keeps how many times it
        /// plays. With <paramref name="keepEdited"/> a group whose round or length the edit set
        /// itself is left as the edit left it.
        /// </summary>
        public static void FollowNotes(AlpsSequence sequence, Dictionary<int, AlpsGroupFit> fits, bool keepEdited)
        {
            if (sequence == null || fits == null || fits.Count == 0 || sequence.groups == null)
            {
                return;
            }

            NoteExtents(sequence, out var low, out var high);
            foreach (var group in sequence.groups)
            {
                if (group == null || !fits.TryGetValue(group.id, out var fit) || !low.TryGetValue(group.id, out var l))
                {
                    continue;
                }

                if (keepEdited && (group.span != fit.span || group.length != fit.length))
                {
                    continue;
                }

                FollowNotes(group, fit, l, high[group.id]);
            }
        }

        /// <summary>
        /// <see cref="FollowNotes(AlpsSequence,Dictionary{int,AlpsGroupFit},bool)"/> on one group
        /// whose notes now reach from <paramref name="low"/> to <paramref name="high"/>.
        /// </summary>
        public static void FollowNotes(AlpsNoteGroup group, AlpsGroupFit fit, double low, double high)
        {
            if (group == null || double.IsInfinity(low) || double.IsInfinity(high))
            {
                return;
            }

            var from = fit.startOnNotes ? low : Math.Min(group.start, low);
            var to = fit.endOnNotes ? high : Math.Max(group.start + (double)group.span, high);
            var rounds = fit.span > AlpsNote.Epsilon ? Math.Max(1.0, fit.length / (double)fit.span) : 1.0;
            var span = R6(to - from);
            group.start = (float)from;
            group.span = span;
            group.length = rounds <= 1.0 + 1e-6 ? span : R6(Math.Max(span, rounds * span));
        }

        /// <summary>The earliest start and the latest end of each group's notes, by group id.</summary>
        private static void NoteExtents(AlpsSequence sequence, out Dictionary<int, double> low, out Dictionary<int, double> high)
        {
            low = new Dictionary<int, double>();
            high = new Dictionary<int, double>();
            foreach (var note in sequence.notes)
            {
                if (note == null || note.group == 0)
                {
                    continue;
                }

                double end = note.End;
                low[note.group] = low.TryGetValue(note.group, out var l) ? Math.Min(l, note.start) : note.start;
                high[note.group] = high.TryGetValue(note.group, out var h) ? Math.Max(h, end) : end;
            }
        }

        /// <summary>The group around its notes, or null when it has none.</summary>
        public static AlpsGroupSpan GroupOf(AlpsSequence sequence, AlpsNoteGroup group)
        {
            return group != null ? GroupOf(group, sequence.MembersOf(group.id)) : null;
        }

        /// <summary><see cref="GroupOf(AlpsSequence,AlpsNoteGroup)"/> with the group's notes already known, so it need not look through the sequence for them.</summary>
        public static AlpsGroupSpan GroupOf(AlpsNoteGroup group, List<AlpsNote> members)
        {
            if (group == null || members == null || members.Count == 0)
            {
                return null;
            }

            var low = double.PositiveInfinity;
            var high = double.NegativeInfinity;
            foreach (var note in members)
            {
                low = Math.Min(low, note.start);
                high = Math.Max(high, note.start + (double)note.length);
            }

            var start = Math.Min(group.start, low);
            var span = Math.Max(group.start + (double)group.span, high) - start;
            var rounds = Math.Max(1.0, group.length / Math.Max(group.span, 1e-6));
            return new AlpsGroupSpan
            {
                group = group,
                members = members,
                start = (float)start,
                span = (float)span,
                rounds = (float)rounds,
                reach = (float)(high - start),
                length = (float)Math.Max(span, rounds * span),
            };
        }

        /// <summary>
        /// The copies of a group's notes, round by round,
        /// each moved by whole rounds and cut where the group ends, before anything covers them.
        /// </summary>
        public static List<AlpsNoteCopy> GroupRounds(AlpsGroupSpan span)
        {
            var copies = new List<AlpsNoteCopy>();
            double end = span.start + (double)span.length;
            for (var i = 1; span.start + i * (double)span.span < end - 1e-6 && i < MaxSteps; i++)
            {
                foreach (var member in span.members)
                {
                    var start = member.start + i * (double)span.span;
                    if (start >= end - 1e-6)
                    {
                        continue;
                    }

                    var note = new AlpsNote(member)
                    {
                        start = R6(start),
                        length = R6(Math.Min(member.length, end - start)),
                    };
                    copies.Add(new AlpsNoteCopy { note = note, of = member.id, round = i });
                }
            }

            return copies;
        }

        /// <summary>
        /// Every copy the groups play, each cut where a note
        /// of its lane that is not in its group covers it.
        /// </summary>
        public static List<AlpsNoteCopy> GroupCopies(AlpsSequence sequence)
        {
            var result = new List<AlpsNoteCopy>();
            if (sequence.groups == null || sequence.groups.Count == 0)
            {
                return result;
            }

            var lanes = new Dictionary<long, List<AlpsNote>>();
            var members = new Dictionary<int, List<AlpsNote>>();
            foreach (var note in sequence.notes)
            {
                if (note == null)
                {
                    continue;
                }

                var key = LaneKey(note.track, note.kind);
                if (!lanes.TryGetValue(key, out var lane))
                {
                    lane = new List<AlpsNote>();
                    lanes.Add(key, lane);
                }

                lane.Add(note);
                if (note.group != 0)
                {
                    if (!members.TryGetValue(note.group, out var of))
                    {
                        of = new List<AlpsNote>();
                        members.Add(note.group, of);
                    }

                    of.Add(note);
                }
            }

            foreach (var group in sequence.groups)
            {
                if (group == null || !members.TryGetValue(group.id, out var of))
                {
                    continue;
                }

                var span = GroupOf(group, of);
                if (span != null)
                {
                    result.AddRange(CopiesOf(span, lanes));
                }
            }

            return result;
        }

        /// <summary>
        /// The copies one group plays (<see cref="GroupCopies"/> for one group), each cut where a
        /// note of its lane that is not in the group covers it; <paramref name="lanes"/> holds the
        /// notes of every lane by <see cref="LaneKey"/>.
        /// </summary>
        public static List<AlpsNoteCopy> CopiesOf(AlpsGroupSpan span, Dictionary<long, List<AlpsNote>> lanes)
        {
            var result = new List<AlpsNoteCopy>();
            var groupId = span.group.id;
            foreach (var copy in GroupRounds(span))
            {
                var pieces = new List<AlpsNoteCopy> { copy };
                if (lanes.TryGetValue(LaneKey(copy.note.track, copy.note.kind), out var lane))
                {
                    double from = copy.note.start;
                    double to = copy.note.start + (double)copy.note.length;
                    foreach (var cover in lane)
                    {
                        // Only a note that reaches into the copy can cut it.
                        if (cover.group == groupId || cover.start >= to || cover.start + (double)cover.length <= from)
                        {
                            continue;
                        }

                        var next = new List<AlpsNoteCopy>();
                        foreach (var piece in pieces)
                        {
                            next.AddRange(CoverCopy(piece, cover.start, cover.start + (double)cover.length));
                        }

                        pieces = next;
                    }
                }

                for (var j = 0; j < pieces.Count; j++)
                {
                    if (pieces[j].note.length > 1e-6f)
                    {
                        pieces[j].piece = j;
                        result.Add(pieces[j]);
                    }
                }
            }

            return result;
        }

        /// <summary>How many times a group plays, its own round included; the last copy may be cut.</summary>
        public static void SetGroupTimes(AlpsSequence sequence, AlpsNoteGroup group, double times)
        {
            SetGroupTimes(GroupOf(sequence, group), times);
        }

        /// <summary><see cref="SetGroupTimes(AlpsSequence,AlpsNoteGroup,double)"/> on a group already worked out.</summary>
        public static void SetGroupTimes(AlpsGroupSpan span, double times)
        {
            if (span == null)
            {
                return;
            }

            var group = span.group;
            group.start = span.start;
            group.span = span.span;
            group.length = Rnd(times <= 1 + 1e-6 ? span.span : Math.Max(span.span, times * span.span));
        }

        /// <summary>One round of a group, never shorter than its notes reach; it keeps how many times the group plays.</summary>
        public static void SetGroupSpan(AlpsSequence sequence, AlpsNoteGroup group, double value)
        {
            SetGroupSpan(GroupOf(sequence, group), value);
        }

        /// <summary><see cref="SetGroupSpan(AlpsSequence,AlpsNoteGroup,double)"/> on a group already worked out.</summary>
        public static void SetGroupSpan(AlpsGroupSpan span, double value)
        {
            if (span == null)
            {
                return;
            }

            var group = span.group;
            group.start = span.start;
            group.span = Rnd(Math.Max(span.reach, value));
            group.length = Rnd(Math.Max(group.span, span.rounds * (double)group.span));
        }

        /// <summary>Sets how far a group's rounds reach, at least one round (the drag of a repeating group's right edge).</summary>
        public static void SetGroupLength(AlpsSequence sequence, AlpsNoteGroup group, double value)
        {
            SetGroupLength(GroupOf(sequence, group), value);
        }

        /// <summary><see cref="SetGroupLength(AlpsSequence,AlpsNoteGroup,double)"/> on a group already worked out.</summary>
        public static void SetGroupLength(AlpsGroupSpan span, double value)
        {
            if (span == null)
            {
                return;
            }

            var group = span.group;
            group.start = span.start;
            group.span = span.span;
            group.length = Rnd(Math.Max(span.span, value));
        }

        /// <summary>A group repeated, lengthened or moved covers what its copies run over.</summary>
        public static void CoverGroup(AlpsSequence sequence, int groupId)
        {
            var span = GroupOf(sequence, sequence.FindGroup(groupId));
            if (span == null)
            {
                return;
            }

            var copies = GroupRounds(span);
            if (copies.Count > 0)
            {
                Resolve(sequence, new HashSet<int>(), copies);
            }
        }

        /// <summary>
        /// The copies the groups play become notes of their own,
        /// and the groups go. Returns the ids of every note that was in them, copies included.
        /// </summary>
        public static HashSet<int> Ungroup(AlpsSequence sequence, ICollection<int> groupIds)
        {
            var ids = new HashSet<int>();
            if (groupIds.Count == 0)
            {
                return ids;
            }

            foreach (var copy in GroupCopies(sequence))
            {
                if (!groupIds.Contains(copy.note.group))
                {
                    continue;
                }

                var note = new AlpsNote(copy.note) { id = sequence.NewId(), group = 0 };
                sequence.notes.Add(note);
                ids.Add(note.id);
            }

            foreach (var note in sequence.notes)
            {
                if (note != null && groupIds.Contains(note.group))
                {
                    note.group = 0;
                    ids.Add(note.id);
                }
            }

            sequence.groups.RemoveAll(group => group == null || groupIds.Contains(group.id));
            return ids;
        }

        // --- Lanes ---

        /// <summary>A key for a lane: a track id and an effect kind.</summary>
        public static long LaneKey(int track, AlpsEffectKind kind)
        {
            return ((long)track << 8) | (long)(int)kind;
        }

        /// <summary>
        /// Where each note and copy stands among the notes and hits of its lane, as the
        /// compiler counts them (<c>NoteOrd</c>): by start, each repeating note counting one
        /// per hit from its first, the others one. Keyed by note id, and by
        /// <see cref="AlpsNoteCopy.Key"/> for copies. A chase steps and colours flow by it.
        /// </summary>
        public static Dictionary<string, int> LaneOrder(AlpsSequence sequence, IList<AlpsNoteCopy> copies)
        {
            var lanes = new Dictionary<long, List<KeyValuePair<string, AlpsNote>>>();
            void Add(string key, AlpsNote note)
            {
                var lane = LaneKey(note.track, note.kind);
                if (!lanes.TryGetValue(lane, out var list))
                {
                    list = new List<KeyValuePair<string, AlpsNote>>();
                    lanes.Add(lane, list);
                }

                list.Add(new KeyValuePair<string, AlpsNote>(key, note));
            }

            foreach (var note in sequence.notes)
            {
                if (note != null && note.length > 1e-6f)
                {
                    Add(NoteKey(note.id), note);
                }
            }

            if (copies != null)
            {
                foreach (var copy in copies)
                {
                    Add(copy.Key, copy.note);
                }
            }

            var order = new Dictionary<string, int>();
            foreach (var list in lanes.Values)
            {
                OrderLane(list, order);
            }

            return order;
        }

        /// <summary>
        /// <see cref="LaneOrder"/> for the notes and copies of one lane, in the order they come
        /// (the notes in the sequence's order, then the copies), written into <paramref name="order"/>.
        /// </summary>
        public static void OrderLane(List<KeyValuePair<string, AlpsNote>> entries, Dictionary<string, int> order)
        {
            // A stable sort by start, so notes that start together keep the sequence's order.
            var sorted = new List<KeyValuePair<string, AlpsNote>>(entries);
            StableSortByStart(sorted, entry => entry.Value.start);
            var count = 0;
            foreach (var entry in sorted)
            {
                order[entry.Key] = count;
                count += HitCount(entry.Value);
            }
        }

        /// <summary>The key <see cref="LaneOrder"/> gives a note of the sequence.</summary>
        public static string NoteKey(int id)
        {
            return "n" + id;
        }

        /// <summary>How many hits a note counts on its lane: one per interval from its first hit while it repeats, else one.</summary>
        public static int HitCount(AlpsNote note)
        {
            if (!note.Repeats)
            {
                return 1;
            }

            double end = note.start + (double)note.length;
            double first = note.start + note.FirstHit;
            var count = 0;
            while (first + count * (double)note.repeat < end - 1e-6 && count < 100000)
            {
                count++;
            }

            return count;
        }

        /// <summary>Sorts by start keeping the order of equal starts, in n log n whatever order the list was in.</summary>
        private static void StableSortByStart<T>(List<T> list, Func<T, float> start)
        {
            var keys = new KeyValuePair<float, int>[list.Count];
            for (var i = 0; i < list.Count; i++)
            {
                keys[i] = new KeyValuePair<float, int>(start(list[i]), i);
            }

            var items = list.ToArray();
            Array.Sort(keys, (a, b) => a.Key != b.Key ? a.Key.CompareTo(b.Key) : a.Value.CompareTo(b.Value));
            for (var i = 0; i < keys.Length; i++)
            {
                list[i] = items[keys[i].Value];
            }
        }

        /// <summary>
        /// The colour a colour note's hit shows for the first order position, as the timeline
        /// draws it: the next entry every note or hit while it flows, or a pick by the hash while
        /// it is random. <paramref name="order"/> is the hit's place on its lane. A gradient entry
        /// is returned as it is, for the caller to walk.
        /// </summary>
        public static AlpsColorStop HitColor(AlpsNoteEffect effect, int order)
        {
            var colors = effect != null ? effect.colors : null;
            if (colors == null || colors.Count == 0)
            {
                return new AlpsColorStop(Color.white);
            }

            var count = colors.Count;
            int index;
            if (effect.colorMotion == AlpsColorMotion.Random)
            {
                index = Math.Min(count - 1, (int)Math.Floor(Hash(0, order, effect.seed * 17 + 11) * count));
            }
            else
            {
                index = (int)Mod(order, count);
            }

            return colors[index] ?? new AlpsColorStop(Color.white);
        }

        /// <summary>
        /// An integer hash of three numbers to [0, 1), the same bit for bit as the shader's, so
        /// the timeline shows the random picks the lights make.
        /// </summary>
        public static double Hash(int a, int b, int c)
        {
            unchecked
            {
                var h = (a * 374761393) ^ (b * 668265263) ^ ((c + 1) * 1274126177);
                h = (h ^ (int)((uint)h >> 13)) * 1103515245;
                h ^= (int)((uint)h >> 16);
                h *= (int)2246822519u;
                h ^= (int)((uint)h >> 13);
                return (uint)h / 4294967296.0;
            }
        }

        // --- Summary ---

        /// <summary>
        /// What a track holds, its groups' copies included (which
        /// stand for the notes they copy), as blocks of notes that overlap.
        /// </summary>
        public static List<AlpsSummaryBlock> Summary(AlpsSequence sequence, int trackId, IList<AlpsNoteCopy> copies)
        {
            var notes = new List<AlpsNote>();
            foreach (var note in sequence.notes)
            {
                if (note != null && note.track == trackId)
                {
                    notes.Add(note);
                }
            }

            var own = new List<AlpsNoteCopy>();
            if (copies != null)
            {
                foreach (var copy in copies)
                {
                    if (copy.note.track == trackId)
                    {
                        own.Add(copy);
                    }
                }
            }

            return Summary(notes, own);
        }

        /// <summary><see cref="Summary(AlpsSequence,int,IList{AlpsNoteCopy})"/> from one track's notes, in the sequence's order, and its copies.</summary>
        public static List<AlpsSummaryBlock> Summary(IEnumerable<AlpsNote> notes, IEnumerable<AlpsNoteCopy> copies)
        {
            var items = new List<AlpsSummaryItem>();
            foreach (var note in notes)
            {
                if (note != null && note.length > 0f)
                {
                    items.Add(new AlpsSummaryItem { start = note.start, end = note.End, id = note.id, kind = note.kind });
                }
            }

            if (copies != null)
            {
                foreach (var copy in copies)
                {
                    if (copy.note.length > 0f)
                    {
                        items.Add(new AlpsSummaryItem { start = copy.note.start, end = copy.note.End, id = copy.of, kind = copy.note.kind, copy = true });
                    }
                }
            }

            StableSortByStart(items, item => item.start);

            var blocks = new List<AlpsSummaryBlock>();
            foreach (var item in items)
            {
                var last = blocks.Count > 0 ? blocks[blocks.Count - 1] : null;
                if (last != null && item.start < last.end - 1e-6f)
                {
                    last.end = Math.Max(last.end, item.end);
                    last.items.Add(item);
                }
                else
                {
                    var block = new AlpsSummaryBlock { start = item.start, end = item.end };
                    block.items.Add(item);
                    blocks.Add(block);
                }
            }

            return blocks;
        }

        /// <summary>The ids of the notes a summary block stands for, each once.</summary>
        public static List<int> BlockIds(AlpsSummaryBlock block)
        {
            var ids = new List<int>();
            foreach (var item in block.items)
            {
                if (!ids.Contains(item.id))
                {
                    ids.Add(item.id);
                }
            }

            return ids;
        }
    }
}
