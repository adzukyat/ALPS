using System;
using System.Collections.Generic;
using UnityEngine;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// A track of the ALPS timeline: one target (an ALPS Container or a fixture) and a lane per
    /// effect kind it plays. The target is an exposed reference, since the clip asset cannot hold
    /// scene objects: the director playing the Timeline resolves it
    /// (<see cref="AlpsShowTrack.ResolveTarget"/>, <see cref="AlpsShowTrack.SetTarget"/>).
    /// </summary>
    [Serializable]
    public class AlpsSequenceTrack
    {
        /// <summary>Unique among the tracks of the sequence, from <see cref="AlpsSequence.NewId"/>.</summary>
        public int id;
        public ExposedReference<AlpsTarget> target;
        /// <summary>Whether the window shows the lanes or only the track's summary row.</summary>
        public bool expanded = true;
        /// <summary>The lanes, each kind once, in the order of <see cref="AlpsEffectKind"/>.</summary>
        public List<AlpsEffectKind> lanes = new List<AlpsEffectKind>();

        public AlpsSequenceTrack() { }

        /// <summary>
        /// A deep copy, id and target name included, so the copy resolves to the same target.
        /// A copy meant as a track of its own gets a name of its own from
        /// <see cref="AlpsShowTrack.SetTarget"/>.
        /// </summary>
        public AlpsSequenceTrack(AlpsSequenceTrack other)
        {
            id = other.id;
            target = other.target;
            expanded = other.expanded;
            lanes = other.lanes != null ? new List<AlpsEffectKind>(other.lanes) : new List<AlpsEffectKind>();
        }

        public bool HasLane(AlpsEffectKind kind)
        {
            return lanes != null && lanes.Contains(kind);
        }

        /// <summary>Adds the lane of <paramref name="kind"/> in its place, unless the track has it.</summary>
        public void AddLane(AlpsEffectKind kind)
        {
            if (lanes == null)
            {
                lanes = new List<AlpsEffectKind>();
            }

            if (lanes.Contains(kind))
            {
                return;
            }

            var index = 0;
            while (index < lanes.Count && lanes[index] < kind)
            {
                index++;
            }

            lanes.Insert(index, kind);
        }

        /// <summary>
        /// The target this track drives, resolved through <paramref name="resolver"/> (the
        /// director), or null when it has none or the director does not know it.
        /// </summary>
        public AlpsTarget Resolve(IExposedPropertyTable resolver)
        {
            if (resolver == null || PropertyName.IsNullOrEmpty(target.exposedName))
            {
                return null;
            }

            var resolved = resolver.GetReferenceValue(target.exposedName, out var valid);
            return valid ? resolved as AlpsTarget : null;
        }
    }
}
