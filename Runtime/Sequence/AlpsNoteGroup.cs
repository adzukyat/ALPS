using System;
using UnityEngine;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// Notes of one lane played again together, round after round. The group is the notes that
    /// name it (<see cref="AlpsNote.group"/>) and one round of them from <see cref="start"/>,
    /// <see cref="span"/> beats long; <see cref="length"/> is how far the rounds go, the last one
    /// maybe cut short. A round's copy of a note is the note moved by whole rounds and cut at the
    /// group's end, and a note of the lane lying over a copy covers it.
    /// </summary>
    [Serializable]
    public class AlpsNoteGroup
    {
        public int id;
        /// <summary>Beat the first round starts on.</summary>
        public float start;
        /// <summary>Beats of one round, never shorter than its notes reach.</summary>
        public float span;
        /// <summary>Beats all the rounds take together, at least one round.</summary>
        public float length;

        public AlpsNoteGroup() { }

        public AlpsNoteGroup(AlpsNoteGroup other)
        {
            id = other.id;
            start = other.start;
            span = other.span;
            length = other.length;
        }

        /// <summary>The beat the last round ends on.</summary>
        public float End => start + length;

        /// <summary>How many times the group plays, its own round included; a fraction for a last round cut short.</summary>
        public float Rounds => Mathf.Max(1f, length / Mathf.Max(span, AlpsNote.Epsilon));
    }
}
