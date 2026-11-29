using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// Builds shows for tests: sequences compiled on their own, and show tracks on a director's
    /// Timeline whose tracks are bound to targets the way the window binds them.
    /// </summary>
    internal static class AlpsTestShows
    {
        /// <summary>
        /// A sequence at <paramref name="bpm"/>. At the default of 60 a beat is a second, so
        /// times in beats and in sequence seconds are the same number.
        /// </summary>
        public static AlpsSequence Sequence(float bpm = 60f)
        {
            return new AlpsSequence { bpm = bpm };
        }

        /// <summary>The first track of <paramref name="sequence"/>, added when it has none.</summary>
        public static AlpsSequenceTrack FirstTrack(AlpsSequence sequence)
        {
            return sequence.tracks.Count > 0 ? sequence.tracks[0] : sequence.AddTrack();
        }

        /// <summary>A note on <paramref name="track"/>, the first track when it is left out.</summary>
        public static AlpsNote Note(AlpsSequence sequence, AlpsEffectKind kind, float start = 0f, float length = 10f, AlpsSequenceTrack track = null)
        {
            return sequence.AddNote(track ?? FirstTrack(sequence), kind, start, length);
        }

        /// <summary>A colour note of one colour.</summary>
        public static AlpsNote Color(AlpsSequence sequence, Color color, float start = 0f, float length = 10f, AlpsSequenceTrack track = null)
        {
            var note = Note(sequence, AlpsEffectKind.Color, start, length, track);
            note.effect.colors = new List<AlpsColorStop> { new AlpsColorStop(color) };
            return note;
        }

        /// <summary>A brightness note at <paramref name="level"/> percent.</summary>
        public static AlpsNote Brightness(AlpsSequence sequence, float level = 100f, float start = 0f, float length = 10f, AlpsSequenceTrack track = null)
        {
            var note = Note(sequence, AlpsEffectKind.Brightness, start, length, track);
            note.effect.level = new AlpsSpreadValue(level);
            return note;
        }

        /// <summary>A fixed move to <paramref name="pan"/> and <paramref name="tilt"/>.</summary>
        public static AlpsNote Move(AlpsSequence sequence, float pan, float tilt, float start = 0f, float length = 10f, AlpsSequenceTrack track = null)
        {
            var note = Note(sequence, AlpsEffectKind.Move, start, length, track);
            note.effect.pan = new AlpsSpreadValue(pan);
            note.effect.tilt = new AlpsSpreadValue(tilt);
            return note;
        }

        /// <summary>Compiles <paramref name="sequence"/> on its own for <paramref name="fixtures"/> fixtures, every track driving all of them.</summary>
        public static AlpsCompiledShow Compile(AlpsSequence sequence, int fixtures)
        {
            return AlpsShowCompiler.CompileStandalone(sequence, fixtures);
        }

        // --- On a director ---------------------------------------------------------------------

        /// <summary>
        /// Adds a show track with its clip at <paramref name="start"/> to <paramref name="timeline"/>
        /// and gives back the clip's sequence, at <paramref name="bpm"/>.
        /// </summary>
        public static AlpsSequence AddShow(TimelineAsset timeline, float bpm = 60f, double start = 0.0)
        {
            var track = AlpsShowTrack.CreateIn(timeline);
            var clip = track.ShowClip;
            clip.start = start;
            var sequence = ((AlpsShowClip)clip.asset).sequence;
            sequence.bpm = bpm;
            return sequence;
        }

        /// <summary>A track of <paramref name="sequence"/> bound to <paramref name="target"/> through <paramref name="director"/>.</summary>
        public static AlpsSequenceTrack Bind(PlayableDirector director, AlpsSequence sequence, AlpsTarget target, params AlpsEffectKind[] lanes)
        {
            var track = sequence.AddTrack(lanes);
            AlpsShowTrack.SetTarget(director, sequence, track, target);
            return track;
        }

        /// <summary>
        /// Fits the show clip of <paramref name="timeline"/> to its notes, which a test does once
        /// it has added them, so the time it previews lies inside the clip, and marks the preview dirty.
        /// </summary>
        public static void Fit(TimelineAsset timeline)
        {
            var track = AlpsShowTrack.Find(timeline);
            if (track != null)
            {
                AlpsShowTrack.FitDuration(track.ShowClip);
                UnityEditor.EditorUtility.SetDirty(track.ShowClipAsset);
            }

            UnityEditor.EditorUtility.SetDirty(timeline);
            AlpsPreviewDriver.MarkDirty();
        }

        /// <summary>
        /// A director on a new object playing a new in memory Timeline with a show bound to
        /// <paramref name="target"/>, in manual time, and the sequence to put notes in.
        /// </summary>
        public static PlayableDirector Director(string name, AlpsTarget target, out AlpsSequence sequence, out AlpsSequenceTrack track, float bpm = 60f)
        {
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            var director = new GameObject(name).AddComponent<PlayableDirector>();
            director.playableAsset = timeline;
            director.playOnAwake = false;
            director.timeUpdateMode = DirectorUpdateMode.Manual;
            sequence = AddShow(timeline, bpm);
            track = Bind(director, sequence, target);
            return director;
        }
    }
}
