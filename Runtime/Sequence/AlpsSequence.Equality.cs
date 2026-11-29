using System.Collections.Generic;
using UnityEngine;

namespace AdzukiSoft.ALPS
{
    public partial class AlpsSequence
    {
        /// <summary>
        /// Whether <paramref name="other"/> holds the same data as this sequence, field for field,
        /// as a save of each would write it. The ALPS timeline asks it whether an edit changed
        /// anything at all, which a comparison of the two as JSON answered in 400 ms a side on a
        /// show of 10,000 notes. It stops at the first field that differs. Every serialized field
        /// of the model is compared here or in <see cref="AlpsNoteEffect.SameAs"/>; a field added
        /// to the model belongs in them too, which a test that changes every field holds.
        /// </summary>
        public bool SameAs(AlpsSequence other)
        {
            if (other == null)
            {
                return false;
            }

            if (ReferenceEquals(this, other))
            {
                return true;
            }

            if (bpm != other.bpm || firstBeatSeconds != other.firstBeatSeconds || !ReferenceEquals(referenceAudio, other.referenceAudio)
                || referenceVolume != other.referenceVolume || nextId != other.nextId || gridBeats != other.gridBeats
                || pixelsPerBeat != other.pixelsPerBeat)
            {
                return false;
            }

            if (!SameCount(tempoChanges, other.tempoChanges) || !SameCount(tracks, other.tracks)
                || !SameCount(notes, other.notes) || !SameCount(groups, other.groups))
            {
                return false;
            }

            for (var i = 0; i < Count(tempoChanges); i++)
            {
                if (!Same(tempoChanges[i], other.tempoChanges[i]))
                {
                    return false;
                }
            }

            for (var i = 0; i < Count(tracks); i++)
            {
                if (!Same(tracks[i], other.tracks[i]))
                {
                    return false;
                }
            }

            for (var i = 0; i < Count(notes); i++)
            {
                if (!Same(notes[i], other.notes[i]))
                {
                    return false;
                }
            }

            for (var i = 0; i < Count(groups); i++)
            {
                if (!Same(groups[i], other.groups[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private static int Count<T>(List<T> list)
        {
            return list != null ? list.Count : 0;
        }

        // A save writes a missing list as an empty one.
        private static bool SameCount<T>(List<T> a, List<T> b)
        {
            return Count(a) == Count(b);
        }

        private static bool Same(AlpsTempoChange a, AlpsTempoChange b)
        {
            if (a == null || b == null)
            {
                return a == b;
            }

            return a.beat == b.beat && a.bpm == b.bpm;
        }

        private static bool Same(AlpsSequenceTrack a, AlpsSequenceTrack b)
        {
            if (a == null || b == null)
            {
                return a == b;
            }

            if (a.id != b.id || a.expanded != b.expanded || a.target.exposedName != b.target.exposedName
                || !ReferenceEquals(a.target.defaultValue, b.target.defaultValue) || !SameCount(a.lanes, b.lanes))
            {
                return false;
            }

            for (var i = 0; i < Count(a.lanes); i++)
            {
                if (a.lanes[i] != b.lanes[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static bool Same(AlpsNote a, AlpsNote b)
        {
            if (a == null || b == null)
            {
                return a == b;
            }

            if (a.id != b.id || a.track != b.track || a.kind != b.kind || a.start != b.start || a.length != b.length
                || a.fadeIn != b.fadeIn || a.fadeOut != b.fadeOut || a.shape != b.shape || a.lag != b.lag
                || a.repeat != b.repeat || a.hit != b.hit || a.clipIn != b.clipIn || a.fixtureGroupSize != b.fixtureGroupSize
                || a.order != b.order || a.symmetric != b.symmetric || a.group != b.group)
            {
                return false;
            }

            if (a.effect == null || b.effect == null)
            {
                return a.effect == b.effect;
            }

            return a.effect.SameAs(b.effect);
        }

        private static bool Same(AlpsNoteGroup a, AlpsNoteGroup b)
        {
            if (a == null || b == null)
            {
                return a == b;
            }

            return a.id == b.id && a.start == b.start && a.span == b.span && a.length == b.length;
        }
    }
}
