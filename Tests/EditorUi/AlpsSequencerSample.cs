using System.Collections.Generic;
using AdzukiSoft.ALPS.Editor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;
using Object = UnityEngine.Object;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// A show to open the ALPS timeline on: a director playing a Timeline that lives only in
    /// memory, with two small shows on it (one of layered tracks, repeats and lag, then one of
    /// two notes grouped and repeated), and containers in the scene for the tracks to drive. Nothing
    /// is saved; <see cref="Dispose"/> destroys what it made.
    /// </summary>
    public sealed class AlpsSequencerSample : System.IDisposable
    {
        public readonly PlayableDirector director;
        public readonly TimelineAsset timeline;
        public readonly AlpsShowTrack track;
        public readonly List<Object> made = new List<Object>();

        public AlpsSequencerSample(bool withNotes = true)
        {
            var stage = Container("Stage", null);
            var upper = Container("Upper Truss", stage.transform);
            var floor = Container("Floor", stage.transform);

            var host = new GameObject("ALPS Show");
            made.Add(host);
            director = host.AddComponent<PlayableDirector>();
            director.playOnAwake = false;
            timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            timeline.name = "Sample Show";
            made.Add(timeline);
            director.playableAsset = timeline;
            track = AlpsShowTrack.CreateIn(timeline);
            made.Add(track.ShowClipAsset);
            made.Add(track);

            var sequence = track.Sequence;
            sequence.bpm = 128f;
            if (withNotes)
            {
                Demo(sequence, stage, upper, floor);
            }

            AlpsShowTrack.FitDuration(track.ShowClip);
        }

        public AlpsSequence Sequence => track.Sequence;

        public AlpsShowClip ClipAsset => track.ShowClipAsset;

        private AlpsContainer Container(string name, Transform parent)
        {
            var gameObject = new GameObject(name);
            made.Add(gameObject);
            if (parent != null)
            {
                gameObject.transform.SetParent(parent, false);
            }

            return gameObject.AddComponent<AlpsContainer>();
        }

        private AlpsSequenceTrack Track(AlpsSequence sequence, AlpsTarget target)
        {
            var sequenceTrack = sequence.AddTrack();
            AlpsShowTrack.SetTarget(director, sequence, sequenceTrack, target);
            return sequenceTrack;
        }

        private static AlpsNote Note(AlpsSequence sequence, AlpsSequenceTrack track, AlpsEffectKind kind, float start, float length, AlpsNoteEffect effect = null)
        {
            return sequence.AddNote(track, kind, start, length, effect);
        }

        private static AlpsNoteEffect Effect(AlpsEffectKind kind)
        {
            return AlpsNoteEffect.Create(kind);
        }

        private static AlpsNoteEffect Palette(params string[] colors)
        {
            var effect = Effect(AlpsEffectKind.Color);
            effect.colors.Clear();
            foreach (var hex in colors)
            {
                ColorUtility.TryParseHtmlString(hex, out var color);
                effect.colors.Add(new AlpsColorStop(color));
            }

            return effect;
        }

        /// <summary>A show of layered tracks with repeats and lag, then two notes grouped and repeated on a track of their own after it.</summary>
        private void Demo(AlpsSequence s, AlpsContainer stage, AlpsContainer upper, AlpsContainer floor)
        {
            var st = Track(s, stage);
            var up = Track(s, upper);
            var fl = Track(s, floor);
            var solo = Track(s, upper);
            var bk = Track(s, stage);

            var c1 = Palette("#2f8fff", "#8a5cff");
            var flow = Note(s, st, AlpsEffectKind.Color, 0f, 16f, c1);
            flow.repeat = 2f;
            flow.fadeIn = 1f;
            flow.lag = 0.25f;
            Note(s, st, AlpsEffectKind.Color, 16f, 16f, Palette("#ffb040")).fadeIn = 2f;

            AlpsNoteEffect Dark()
            {
                var dark = Effect(AlpsEffectKind.Brightness);
                dark.level = new AlpsSpreadValue(0f);
                return dark;
            }

            Note(s, st, AlpsEffectKind.Brightness, 0f, 7.5f).lag = 0.25f;
            Note(s, bk, AlpsEffectKind.Brightness, 7.5f, 0.5f, Dark());
            Note(s, st, AlpsEffectKind.Brightness, 12f, 3.5f);
            Note(s, bk, AlpsEffectKind.Brightness, 15.5f, 0.5f, Dark());
            Note(s, st, AlpsEffectKind.Brightness, 16f, 16f).fadeIn = 2f;

            var swing = Effect(AlpsEffectKind.Move);
            swing.moveMotion = AlpsMoveMotion.Swing;
            swing.pan = AlpsSpreadValue.Spread(-35f, 35f);
            swing.panSwing = new AlpsSpreadValue(22f);
            var swingNote = Note(s, up, AlpsEffectKind.Move, 0f, 16f, swing);
            swingNote.repeat = 4f;
            swingNote.fadeIn = 2f;
            swingNote.fadeOut = 2f;
            swingNote.lag = 0.25f;

            var circle = Effect(AlpsEffectKind.Move);
            circle.moveMotion = AlpsMoveMotion.Circle;
            circle.tilt = new AlpsSpreadValue(30f);
            var circleNote = Note(s, up, AlpsEffectKind.Move, 16f, 16f, circle);
            circleNote.repeat = 4f;
            circleNote.fadeIn = 2f;
            circleNote.lag = 0.33f;

            AlpsNoteEffect Hit()
            {
                var random = Effect(AlpsEffectKind.Brightness);
                random.brightnessMotion = AlpsBrightnessMotion.Random;
                random.randomCount = 3;
                return random;
            }

            var h1 = Note(s, up, AlpsEffectKind.Brightness, 8f, 1f, Hit());
            h1.repeat = 1f;
            h1.fadeOut = 0.5f;
            var h2 = Note(s, up, AlpsEffectKind.Brightness, 9.5f, 0.5f, Hit());
            h2.repeat = 1f;
            h2.fadeOut = 0.5f;
            var h3 = Note(s, up, AlpsEffectKind.Brightness, 10f, 2f, Hit());
            h3.repeat = 0.5f;
            h3.fadeOut = 0.25f;

            var fan = Effect(AlpsEffectKind.Move);
            fan.pan = AlpsSpreadValue.Spread(-40f, 40f);
            fan.tilt = new AlpsSpreadValue(22f);
            Note(s, fl, AlpsEffectKind.Move, 0f, 32f, fan);
            var chase = Effect(AlpsEffectKind.Brightness);
            chase.brightnessMotion = AlpsBrightnessMotion.Chase;
            var chaseNote = Note(s, fl, AlpsEffectKind.Brightness, 0f, 32f, chase);
            chaseNote.repeat = 0.5f;
            chaseNote.hit = 1.5f;
            chaseNote.fadeOut = 1f;

            var high = Effect(AlpsEffectKind.Move);
            high.tilt = new AlpsSpreadValue(62f);
            var cone = Effect(AlpsEffectKind.Cone);
            cone.width = new AlpsSpreadValue(24f);
            Note(s, solo, AlpsEffectKind.Move, 16f, 8f, high);
            Note(s, solo, AlpsEffectKind.Cone, 16f, 8f, cone);
            Note(s, solo, AlpsEffectKind.Color, 16f, 8f);

            // Then two notes in turn on each lane, grouped and played eight times, the last round's
            // brightness a note of its own over the copy.
            var alt = Track(s, upper);
            AlpsNoteEffect Lit(float odd, float even)
            {
                var lit = Effect(AlpsEffectKind.Brightness);
                lit.level = AlpsSpreadValue.OddEven(odd, even);
                return lit;
            }

            AlpsNoteEffect Aim(float first, float last, float tilt)
            {
                var aim = Effect(AlpsEffectKind.Move);
                aim.pan = AlpsSpreadValue.Spread(first, last);
                aim.tilt = new AlpsSpreadValue(tilt);
                return aim;
            }

            const float At = 32f;
            var moves = s.AddGroup(At, 2f, 16f);
            var dims = s.AddGroup(At, 2f, 16f);
            var m1 = Note(s, alt, AlpsEffectKind.Move, At, 1f, Aim(-40f, 40f, 20f));
            m1.fadeIn = 0.5f;
            m1.group = moves.id;
            var m2 = Note(s, alt, AlpsEffectKind.Move, At + 1f, 1f, Aim(40f, -40f, 45f));
            m2.fadeIn = 0.5f;
            m2.group = moves.id;
            var d1 = Note(s, alt, AlpsEffectKind.Brightness, At, 1f, Lit(100f, 0f));
            d1.fadeOut = 0.5f;
            d1.group = dims.id;
            var d2 = Note(s, alt, AlpsEffectKind.Brightness, At + 1f, 1f, Lit(0f, 100f));
            d2.fadeOut = 0.5f;
            d2.group = dims.id;
            Note(s, alt, AlpsEffectKind.Brightness, At + 14f, 2f).fadeOut = 1f;
            Note(s, alt, AlpsEffectKind.Color, At, 16f, Palette("#ffd28a"));
            s.Sanitize();
        }

        public void Dispose()
        {
            foreach (var item in made)
            {
                if (item != null)
                {
                    Object.DestroyImmediate(item);
                }
            }

            made.Clear();
        }
    }
}
