using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using AdzukiSoft.ALPS.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// Times one pointer move of the drags of the ALPS Timeline window on a show of 10,000 notes
    /// (and of 1,000 to compare: 16 tracks of three lanes, a fifth of the notes repeating, groups, the notes out of
    /// order in the list as pasted ones are): moving a note, dragging a fade handle, sweeping a
    /// range and dragging a slider of the inspector, each with the paint that follows it.
    /// Explicit, since it only reports. Written to TestResults~/benchmark-drag.txt.
    /// </summary>
    [Explicit]
    public class AlpsSequencerDragBenchmark
    {
        private const int Moves = 60;

        private AlpsLanguage _language;
        private AlpsSequencerSample _sample;
        private AlpsSequencerWindow _window;

        /// <summary>Where the pointer events go: the window, or the Inspector of its cards.</summary>
        private EditorWindow _target;

        [SetUp]
        public void SetUp()
        {
            _language = AlpsStrings.Language;
            AlpsStrings.Language = AlpsLanguage.English;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [TearDown]
        public void TearDown()
        {
            if (_window != null)
            {
                _window.Close();
            }

            _sample?.Dispose();
            _sample = null;
            AlpsStrings.Language = _language;
            Undo.ClearAll();
        }

        private static AlpsSequencerSample BigShow(int count)
        {
            var sample = new AlpsSequencerSample(false);
            var sequence = sample.Sequence;
            sequence.bpm = 128f;
            sequence.pixelsPerBeat = 40f;
            var kinds = new[] { AlpsEffectKind.Move, AlpsEffectKind.Color, AlpsEffectKind.Brightness };
            var tracks = new List<AlpsSequenceTrack>();
            for (var t = 0; t < 16; t++)
            {
                tracks.Add(sequence.AddTrack(kinds));
            }

            var perLane = count / (tracks.Count * kinds.Length);
            var made = 0;
            foreach (var track in tracks)
            {
                foreach (var kind in kinds)
                {
                    for (var i = 0; i < perLane && made < count; i++, made++)
                    {
                        var note = sequence.AddNote(track, kind, i * 2f, 1f);
                        if (i % 5 == 0)
                        {
                            note.repeat = 0.5f;
                            note.length = 1.5f;
                        }
                    }
                }
            }

            // Groups of two neighbours on a lane.
            for (var g = 0; g < count / 33; g++)
            {
                var a = sequence.notes[g * 30];
                var b = sequence.notes[g * 30 + 1];
                if (a.track != b.track || a.kind != b.kind)
                {
                    continue;
                }

                var group = sequence.AddGroup(a.start, b.End - a.start, (b.End - a.start) * 2f);
                a.group = group.id;
                b.group = group.id;
            }

            // Pasted and converted notes come after the others in the list.
            var random = new System.Random(7);
            for (var i = sequence.notes.Count - 1; i > 0; i--)
            {
                var j = random.Next(i + 1);
                var swap = sequence.notes[i];
                sequence.notes[i] = sequence.notes[j];
                sequence.notes[j] = swap;
            }

            sequence.Sanitize();
            AlpsShowTrack.FitDuration(sample.track.ShowClip);
            return sample;
        }

        private void Send(EventType type, Vector2 position)
        {
            var system = new Event { type = type, mousePosition = position, button = 0, clickCount = 1 };
            EventBase evt = type == EventType.MouseDown ? PointerDownEvent.GetPooled(system)
                : type == EventType.MouseUp ? (EventBase)PointerUpEvent.GetPooled(system)
                : PointerMoveEvent.GetPooled(system);
            using (evt)
            {
                (_target != null ? _target : _window).rootVisualElement.panel.visualTree.SendEvent(evt);
            }
        }

        private Vector2 LanePoint(AlpsSequenceTrack track, AlpsEffectKind kind, double beat)
        {
            var header = _window.rootVisualElement.Q("alps-seq-lane-" + track.id + "-" + kind);
            var lanes = _window.rootVisualElement.Q("alps-seq-lanes").worldBound;
            return new Vector2(lanes.x + _window.View.BeatToX(beat), header.worldBound.center.y);
        }

        private static readonly MethodInfo RepaintNow = typeof(EditorWindow).GetMethod("RepaintImmediately", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        /// <summary>Milliseconds per move: the moves alone, and the moves with the window painted after each.</summary>
        private Vector2 Time(Func<int, Vector2> point)
        {
            var moves = new Stopwatch();
            var painted = new Stopwatch();
            for (var i = 1; i <= Moves; i++)
            {
                painted.Start();
                moves.Start();
                Send(EventType.MouseDrag, point(i));
                moves.Stop();
                RepaintNow?.Invoke(_target != null ? _target : _window, null);
                painted.Stop();
            }

            return new Vector2((float)moves.Elapsed.TotalMilliseconds / Moves, (float)painted.Elapsed.TotalMilliseconds / Moves);
        }

        [UnityTest]
        public IEnumerator Benchmark_OnePointerMoveOfEachDrag()
        {
            var report = new StringBuilder();
            foreach (var size in new[] { 1000, 10000 })
            {
                yield return Measure(size, report);
                _window.Close();
                _window = null;
                _sample.Dispose();
                _sample = null;
            }

            var text = report.ToString();
            Debug.Log(text);
            var path = Path.Combine(Application.dataPath, "..", "TestResults~", "benchmark-drag.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
        }

        private IEnumerator Measure(int size, StringBuilder report)
        {
            _sample = BigShow(size);
            _window = AlpsSequencerWindow.Open(_sample.director);
            _window.followTimeline = false;
            _window.position = new Rect(40, 40, 1500, 900);
            _window.State.Tool = AlpsSequencerTool.Note;
            for (var i = 0; i < 6; i++)
            {
                yield return null;
            }

            report.AppendLine("ALPS Timeline drag benchmark: " + _window.Document.Sequence.notes.Count + " notes, " + Moves + " moves each, ms per move (move / move and paint)");

            // A plain note in the middle of its lane, with the view on it.
            var sequence = _window.Document.Sequence;
            var track = sequence.tracks[0];
            var plain = new List<AlpsNote>();
            foreach (var note in sequence.notes)
            {
                if (note.track == track.id && note.kind == AlpsEffectKind.Brightness && note.group == 0 && !note.Repeats)
                {
                    plain.Add(note);
                }
            }

            plain.Sort((a, b) => a.start.CompareTo(b.start));
            var target = plain[plain.Count / 2];
            var start = target.start;
            _window.View.Refresh();
            _window.View.ScrollTo(start - 10f, 0f);
            yield return null;
            var id = target.id;

            // Moving the note, a grid step at a time.
            Send(EventType.MouseDown, LanePoint(track, AlpsEffectKind.Brightness, start + 0.5));
            var body = Time(i => LanePoint(track, AlpsEffectKind.Brightness, start + 0.5 + (i % 2 == 0 ? 0.25 : 0.5)));
            Send(EventType.MouseUp, LanePoint(track, AlpsEffectKind.Brightness, start + 0.5));
            yield return null;
            report.AppendLine($"move a note       {body.x,8:0.00} {body.y,8:0.00}");

            // The fade in handle at the note's top left.
            _window.View.Refresh();
            yield return null;
            sequence = _window.Document.Sequence;
            var note2 = sequence.FindNote(id);
            var header = _window.rootVisualElement.Q("alps-seq-lane-" + track.id + "-" + AlpsEffectKind.Brightness);
            var lanes = _window.rootVisualElement.Q("alps-seq-lanes").worldBound;
            var top = header.worldBound.yMin;
            var x = lanes.x + _window.View.BeatToX(note2.start);
            Send(EventType.MouseDown, new Vector2(x + 0.5f, top + 6f));
            var handle = Time(i => new Vector2(x + 4f + (i % 2) * 6f, top + 6f));
            Send(EventType.MouseUp, new Vector2(x + 4f, top + 6f));
            yield return null;
            report.AppendLine($"drag a handle     {handle.x,8:0.00} {handle.y,8:0.00}");

            // A sweep with the select tool over a few lanes.
            _window.State.Tool = AlpsSequencerTool.Select;
            _window.View.Refresh();
            yield return null;
            var from = LanePoint(track, AlpsEffectKind.Move, start - 8.9);
            Send(EventType.MouseDown, from);
            var sweep = Time(i => LanePoint(sequence.tracks[1], AlpsEffectKind.Color, start - 8.9 + (i % 2 == 0 ? 12 : 14)));
            Send(EventType.MouseUp, LanePoint(sequence.tracks[1], AlpsEffectKind.Color, start + 4));
            yield return null;
            report.AppendLine($"sweep a range     {sweep.x,8:0.00} {sweep.y,8:0.00}");

            // A slider of the cards in the Inspector, the level of the note.
            _window.State.Select(new[] { id });
            _window.View.Refresh();
            var cards = AlpsCardsHost.Open(_window);
            _target = cards;
            yield return null;
            yield return null;
            var slider = cards.Q<VisualElement>("alps-seq-insp-level").Q<AlpsSliderTrack>();
            var bounds = slider.worldBound;
            Send(EventType.MouseDown, new Vector2(bounds.xMin + bounds.width * 0.5f, bounds.center.y));
            var level = Time(i => new Vector2(bounds.xMin + bounds.width * (i % 2 == 0 ? 0.4f : 0.6f), bounds.center.y));
            Send(EventType.MouseUp, new Vector2(bounds.xMin + bounds.width * 0.5f, bounds.center.y));
            _target = null;
            cards.Close();
            yield return null;
            report.AppendLine($"drag a slider     {level.x,8:0.00} {level.y,8:0.00}");
        }
    }
}
