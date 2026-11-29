using System;
using System.Collections.Generic;
using UnityEngine;

namespace AdzukiSoft.ALPS
{
    public partial class AlpsSequence
    {
        // How many values each enum of the model has. They count from 0 without gaps, as the
        // layout and the shader that mirror them as integers need, so a value is known when it
        // is below the count. Enum.IsDefined boxes and looks the value up on every call, which
        // on a show of thousands of notes took most of the time Sanitize took.
        private static readonly int EffectKinds = Enum.GetValues(typeof(AlpsEffectKind)).Length;
        private static readonly int FadeShapes = Enum.GetValues(typeof(AlpsFadeShape)).Length;
        private static readonly int SpreadModes = Enum.GetValues(typeof(AlpsSpreadMode)).Length;
        private static readonly int MoveMotions = Enum.GetValues(typeof(AlpsMoveMotion)).Length;
        private static readonly int BrightnessMotions = Enum.GetValues(typeof(AlpsBrightnessMotion)).Length;
        private static readonly int ColorMotions = Enum.GetValues(typeof(AlpsColorMotion)).Length;
        private static readonly int ConeMotions = Enum.GetValues(typeof(AlpsConeMotion)).Length;

        /// <summary>
        /// Brings a sequence loaded from anywhere (an old asset, a paste, a hand edit) into a valid
        /// state, which the window also does after every edit:
        /// <list type="bullet">
        /// <item>The tempo, the first beat, the volume, the grid and the zoom are numbers within range,
        /// and the tempo changes are sorted (<see cref="AlpsTempoMap.Normalize"/>).</item>
        /// <item>Ids are positive and unique, and <see cref="nextId"/> is past every one. Where two share
        /// an id the later one gets a new one, so the notes of a duplicate track stay with the first.</item>
        /// <item>A track's lanes are known kinds, each once, in the order of <see cref="AlpsEffectKind"/>.</item>
        /// <item>A note goes when its track is gone, its kind is unknown or it is no longer than
        /// <see cref="AlpsNote.Epsilon"/>; every other note's lane is on its track.</item>
        /// <item>A note's enums are known values (an order other than reverse is normal), its beats are
        /// numbers not below 0 where they have to be, its counts within their minimums, its effect and
        /// its values are there, it has at least one colour and one gobo, and its fades fit it
        /// (<see cref="AlpsNote.FitFades"/>).</item>
        /// <item>Groups are kept around their notes (<see cref="NormalizeGroups"/>).</item>
        /// </list>
        /// What a target resolves to is the director's business and is left alone.
        /// <see cref="IsSanitized"/> says whether this would change anything.
        /// </summary>
        public void Sanitize()
        {
            bpm = AlpsTempoMap.Tempo(bpm);
            firstBeatSeconds = Finite(firstBeatSeconds, 0f);
            referenceVolume = Mathf.Clamp01(Finite(referenceVolume, DefaultReferenceVolume));
            gridBeats = Finite(gridBeats, DefaultGridBeats);
            if (!(gridBeats > 0f))
            {
                gridBeats = DefaultGridBeats;
            }

            pixelsPerBeat = Mathf.Clamp(Finite(pixelsPerBeat, DefaultPixelsPerBeat), MinPixelsPerBeat, MaxPixelsPerBeat);

            if (tempoChanges == null)
            {
                tempoChanges = new List<AlpsTempoChange>();
            }

            AlpsTempoMap.Normalize(this);

            if (tracks == null)
            {
                tracks = new List<AlpsSequenceTrack>();
            }

            if (notes == null)
            {
                notes = new List<AlpsNote>();
            }

            if (groups == null)
            {
                groups = new List<AlpsNoteGroup>();
            }

            tracks.RemoveAll(track => track == null);
            notes.RemoveAll(note => note == null);
            groups.RemoveAll(group => group == null);

            SanitizeIds();

            // Ids are unique now, so each names one track.
            var tracksById = new Dictionary<int, AlpsSequenceTrack>(tracks.Count);
            foreach (var track in tracks)
            {
                var lanes = new List<AlpsEffectKind>();
                if (track.lanes != null)
                {
                    foreach (var kind in track.lanes)
                    {
                        if (IsKnown(kind) && !lanes.Contains(kind))
                        {
                            lanes.Add(kind);
                        }
                    }
                }

                lanes.Sort();
                track.lanes = lanes;
                tracksById[track.id] = track;
            }

            notes.RemoveAll(note => !tracksById.ContainsKey(note.track) || !IsKnown(note.kind)
                || !IsFinite(note.start) || !IsFinite(note.length) || !(note.length > AlpsNote.Epsilon));

            foreach (var note in notes)
            {
                tracksById[note.track].AddLane(note.kind);
                SanitizeNote(note);
                note.FitFades();
            }

            NormalizeGroups();
        }

        /// <summary>
        /// Whether <see cref="Sanitize"/> would leave the sequence exactly as it is. It checks the
        /// same things without changing or making anything, so a sequence the window has
        /// committed (which it sanitizes) can be compiled as it is, without a sanitized copy.
        /// </summary>
        public bool IsSanitized()
        {
            if (bpm != AlpsTempoMap.Tempo(bpm) || !IsFinite(firstBeatSeconds)
                || !IsFinite(referenceVolume) || referenceVolume < 0f || referenceVolume > 1f
                || !IsFinite(gridBeats) || !(gridBeats > 0f)
                || !IsFinite(pixelsPerBeat) || pixelsPerBeat < MinPixelsPerBeat || pixelsPerBeat > MaxPixelsPerBeat)
            {
                return false;
            }

            if (tempoChanges == null || tracks == null || notes == null || groups == null)
            {
                return false;
            }

            // Normalize keeps a list in order with no two changes within an epsilon of each other.
            var previous = 0f;
            for (var i = 0; i < tempoChanges.Count; i++)
            {
                var change = tempoChanges[i];
                if (change == null || !IsFinite(change.beat) || !(change.beat > 0f) || change.bpm != AlpsTempoMap.Tempo(change.bpm)
                    || (i > 0 && !(change.beat - previous > AlpsNote.Epsilon)))
                {
                    return false;
                }

                previous = change.beat;
            }

            var highest = 0;
            var used = new HashSet<int>();
            var tracksById = new Dictionary<int, AlpsSequenceTrack>(tracks.Count);
            foreach (var track in tracks)
            {
                if (track == null || track.id <= 0 || !used.Add(track.id) || track.lanes == null)
                {
                    return false;
                }

                highest = Math.Max(highest, track.id);
                tracksById.Add(track.id, track);
                for (var i = 0; i < track.lanes.Count; i++)
                {
                    if (!IsKnown(track.lanes[i]) || (i > 0 && !(track.lanes[i] > track.lanes[i - 1])))
                    {
                        return false;
                    }
                }
            }

            var groupsById = new Dictionary<int, AlpsNoteGroup>(groups.Count);
            foreach (var group in groups)
            {
                if (group == null || group.id <= 0 || !used.Add(group.id))
                {
                    return false;
                }

                highest = Math.Max(highest, group.id);
                groupsById.Add(group.id, group);
            }

            // Each group's reach over its notes, as NormalizeGroups works it out.
            var low = new Dictionary<int, float>(groups.Count);
            var high = new Dictionary<int, float>(groups.Count);
            foreach (var note in notes)
            {
                if (note == null || note.id <= 0 || !used.Add(note.id)
                    || !tracksById.TryGetValue(note.track, out var track) || !IsKnown(note.kind) || !track.lanes.Contains(note.kind)
                    || !IsFinite(note.start) || !IsFinite(note.length) || !(note.length > AlpsNote.Epsilon)
                    || !IsNoteSanitized(note))
                {
                    return false;
                }

                highest = Math.Max(highest, note.id);
                if (note.group != 0)
                {
                    if (!groupsById.ContainsKey(note.group))
                    {
                        return false;
                    }

                    low[note.group] = low.TryGetValue(note.group, out var l) ? Mathf.Min(l, note.start) : note.start;
                    high[note.group] = high.TryGetValue(note.group, out var h) ? Mathf.Max(h, note.End) : note.End;
                }
            }

            if (nextId < highest + 1)
            {
                return false;
            }

            foreach (var group in groups)
            {
                if (!low.TryGetValue(group.id, out var l) || float.IsPositiveInfinity(l) || !GroupIsNormal(group, l, high[group.id]))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsNoteSanitized(AlpsNote note)
        {
            if ((note.order != AlpsOrderMode.Normal && note.order != AlpsOrderMode.Reverse) || !IsKnown((int)note.shape, FadeShapes)
                || !IsNotBelowZero(note.fadeIn) || !IsNotBelowZero(note.fadeOut) || !IsNotBelowZero(note.lag)
                || !IsNotBelowZero(note.repeat) || !IsNotBelowZero(note.hit) || !IsNotBelowZero(note.clipIn)
                || (note.repeat > 0f && note.hit > note.repeat * AlpsNote.HitMax)
                || note.fixtureGroupSize < 1 || note.group < 0 || note.effect == null || !IsEffectSanitized(note.effect))
            {
                return false;
            }

            // FitFades would change nothing: the fades it uses fit the room it gives them.
            var fadeOutUsed = note.UsesFadeOut ? note.fadeOut : 0f;
            return !(note.fadeIn + fadeOutUsed > note.FadeRoom + AlpsNote.Epsilon);
        }

        private static bool IsEffectSanitized(AlpsNoteEffect effect)
        {
            if (!IsKnown((int)effect.moveMotion, MoveMotions) || !IsKnown((int)effect.brightnessMotion, BrightnessMotions)
                || !IsKnown((int)effect.colorMotion, ColorMotions) || !IsKnown((int)effect.coneMotion, ConeMotions)
                || !IsSpreadSanitized(effect.pan) || !IsSpreadSanitized(effect.tilt)
                || !IsSpreadSanitized(effect.panSwing) || !IsSpreadSanitized(effect.tiltSwing)
                || !IsSpreadSanitized(effect.level) || !IsSpreadSanitized(effect.returnLevel)
                || !IsSpreadSanitized(effect.width) || !IsSpreadSanitized(effect.returnWidth)
                || !IsSpreadSanitized(effect.laserFlatness) || !IsSpreadSanitized(effect.laserBeams) || !IsSpreadSanitized(effect.laserThickness)
                || !IsNotBelowZero(effect.blackoutFadeIn) || !IsNotBelowZero(effect.blackoutFadeOut)
                || (effect.circleDirection != 1 && effect.circleDirection != -1) || effect.trackUserName == null
                || effect.chaseCount < 1 || effect.chaseEvery < 1 || effect.randomCount < 0 || !IsFinite(effect.colorOffset)
                || effect.colors == null || effect.colors.Count == 0 || effect.gobos == null || effect.gobos.Count == 0)
            {
                return false;
            }

            foreach (var stop in effect.colors)
            {
                if (stop == null || stop.gradient == null)
                {
                    return false;
                }
            }

            foreach (var stop in effect.gobos)
            {
                if (stop == null || stop.goboIndex < AlpsGoboStop.OffIndex || stop.goboIndex > AlpsGoboStop.MaxIndex)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsSpreadSanitized(AlpsSpreadValue value)
        {
            return value != null && IsKnown((int)value.mode, SpreadModes)
                   && IsFinite(value.value) && IsFinite(value.first) && IsFinite(value.second);
        }

        private void SanitizeIds()
        {
            var highest = 0;
            foreach (var track in tracks)
            {
                highest = Math.Max(highest, track.id);
            }

            foreach (var note in notes)
            {
                highest = Math.Max(highest, note.id);
            }

            foreach (var group in groups)
            {
                highest = Math.Max(highest, group.id);
            }

            nextId = Math.Max(nextId, highest + 1);

            var used = new HashSet<int>();
            foreach (var track in tracks)
            {
                if (track.id <= 0 || !used.Add(track.id))
                {
                    track.id = NewId();
                    used.Add(track.id);
                }
            }

            // A group that is the only one with its id but shares it with a track takes its notes
            // to its new id, since notes name groups and tracks apart. Of two groups with one id,
            // the notes stay with the first.
            var groupsWithId = new Dictionary<int, int>();
            foreach (var group in groups)
            {
                groupsWithId[group.id] = groupsWithId.TryGetValue(group.id, out var count) ? count + 1 : 1;
            }

            foreach (var group in groups)
            {
                if (group.id <= 0 || !used.Add(group.id))
                {
                    var old = group.id;
                    group.id = NewId();
                    used.Add(group.id);
                    if (old > 0 && groupsWithId[old] == 1)
                    {
                        foreach (var note in notes)
                        {
                            if (note.group == old)
                            {
                                note.group = group.id;
                            }
                        }
                    }
                }
            }

            foreach (var note in notes)
            {
                if (note.id <= 0 || !used.Add(note.id))
                {
                    note.id = NewId();
                    used.Add(note.id);
                }
            }
        }

        private static void SanitizeNote(AlpsNote note)
        {
            if (note.order != AlpsOrderMode.Reverse)
            {
                note.order = AlpsOrderMode.Normal;
            }

            if (!IsKnown((int)note.shape, FadeShapes))
            {
                note.shape = AlpsFadeShape.Sine;
            }

            note.fadeIn = NotBelowZero(note.fadeIn);
            note.fadeOut = NotBelowZero(note.fadeOut);
            note.lag = NotBelowZero(note.lag);
            note.repeat = NotBelowZero(note.repeat);
            note.hit = NotBelowZero(note.hit);
            if (note.repeat > 0f)
            {
                note.hit = Mathf.Min(note.hit, note.repeat * AlpsNote.HitMax);
            }

            note.clipIn = NotBelowZero(note.clipIn);
            note.fixtureGroupSize = Math.Max(1, note.fixtureGroupSize);
            if (note.group < 0)
            {
                note.group = 0;
            }

            if (note.effect == null)
            {
                note.effect = AlpsNoteEffect.Create(note.kind);
            }

            SanitizeEffect(note.effect);
        }

        private static void SanitizeEffect(AlpsNoteEffect effect)
        {
            if (!IsKnown((int)effect.moveMotion, MoveMotions))
            {
                effect.moveMotion = AlpsMoveMotion.Fixed;
            }

            if (!IsKnown((int)effect.brightnessMotion, BrightnessMotions))
            {
                effect.brightnessMotion = AlpsBrightnessMotion.On;
            }

            if (!IsKnown((int)effect.colorMotion, ColorMotions))
            {
                effect.colorMotion = AlpsColorMotion.Flow;
            }

            if (!IsKnown((int)effect.coneMotion, ConeMotions))
            {
                effect.coneMotion = AlpsConeMotion.Fixed;
            }

            effect.pan = Spread(effect.pan, 0f);
            effect.tilt = Spread(effect.tilt, 35f);
            effect.panSwing = Spread(effect.panSwing, 40f);
            effect.tiltSwing = Spread(effect.tiltSwing, 0f);
            effect.level = Spread(effect.level, 100f);
            effect.returnLevel = Spread(effect.returnLevel, 0f);
            effect.width = Spread(effect.width, 12f);
            effect.returnWidth = Spread(effect.returnWidth, 30f);
            effect.laserFlatness = Spread(effect.laserFlatness, 50f);
            effect.laserBeams = Spread(effect.laserBeams, 8f);
            effect.laserThickness = Spread(effect.laserThickness, 100f);

            effect.blackoutFadeIn = NotBelowZero(effect.blackoutFadeIn);
            effect.blackoutFadeOut = NotBelowZero(effect.blackoutFadeOut);
            effect.circleDirection = effect.circleDirection < 0 ? -1 : 1;
            if (effect.trackUserName == null)
            {
                effect.trackUserName = string.Empty;
            }

            effect.chaseCount = Math.Max(1, effect.chaseCount);
            effect.chaseEvery = Math.Max(1, effect.chaseEvery);
            effect.randomCount = Math.Max(0, effect.randomCount);
            effect.colorOffset = Finite(effect.colorOffset, 0f);

            if (effect.colors == null)
            {
                effect.colors = new List<AlpsColorStop>();
            }

            effect.colors.RemoveAll(stop => stop == null);
            foreach (var stop in effect.colors)
            {
                if (stop.gradient == null)
                {
                    stop.gradient = new Gradient();
                }
            }

            if (effect.colors.Count == 0)
            {
                effect.colors = AlpsNoteEffect.DefaultColors();
            }

            if (effect.gobos == null)
            {
                effect.gobos = new List<AlpsGoboStop>();
            }

            effect.gobos.RemoveAll(stop => stop == null);
            foreach (var stop in effect.gobos)
            {
                stop.goboIndex = Mathf.Clamp(stop.goboIndex, AlpsGoboStop.OffIndex, AlpsGoboStop.MaxIndex);
            }

            if (effect.gobos.Count == 0)
            {
                effect.gobos = AlpsNoteEffect.DefaultGobos();
            }
        }

        private static AlpsSpreadValue Spread(AlpsSpreadValue value, float fallback)
        {
            if (value == null)
            {
                return new AlpsSpreadValue(fallback);
            }

            if (!IsKnown((int)value.mode, SpreadModes))
            {
                value.mode = AlpsSpreadMode.Same;
            }

            value.value = Finite(value.value, fallback);
            value.first = Finite(value.first, value.value);
            value.second = Finite(value.second, value.value);
            return value;
        }

        private static bool IsKnown(AlpsEffectKind kind)
        {
            return IsKnown((int)kind, EffectKinds);
        }

        private static bool IsKnown(int value, int count)
        {
            return value >= 0 && value < count;
        }

        private static bool IsFinite(float x)
        {
            return !float.IsNaN(x) && !float.IsInfinity(x);
        }

        private static float Finite(float x, float fallback)
        {
            return IsFinite(x) ? x : fallback;
        }

        private static float NotBelowZero(float x)
        {
            return IsFinite(x) && x > 0f ? x : 0f;
        }

        /// <summary>Whether <see cref="NotBelowZero"/> keeps <paramref name="x"/> as it is (it turns -0 into 0).</summary>
        private static bool IsNotBelowZero(float x)
        {
            return IsFinite(x) && (x > 0f || (x == 0f && !IsNegativeZero(x)));
        }

        private static bool IsNegativeZero(float x)
        {
            return x == 0f && float.IsNegativeInfinity(1f / x);
        }
    }
}
