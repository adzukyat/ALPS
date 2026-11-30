using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AdzukiSoft.ALPS.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Timeline;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.UIElements;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// Looks at the ALPS timeline the way a person does, which batch mode cannot: opens the
    /// window on the sample show in a new scene, lets it lay out and paint, and saves what it
    /// draws as PNGs under TestResults~/sequencer; then plays and scrubs through the Timeline
    /// window and logs whether the director followed. Run it in an editor started without
    /// -batchmode, from the editor's own folder (the shader compiler needs it to draw the
    /// editor's UI):
    /// <c>Unity.exe -projectPath &lt;worker&gt;/TestProject~ -executeMethod AdzukiSoft.ALPS.Tests.AlpsSequencerCapture.CaptureAndExit</c>.
    /// The windows show on screen for a few seconds. The pictures are drawn by the window's own
    /// panel into a texture; the screen is never read, so nothing else on it gets in.
    /// </summary>
    public static class AlpsSequencerCapture
    {
        private const int Width = 1500;
        private const int Height = 760;

        private static readonly Queue<Action> Steps = new Queue<Action>();
        private static int _wait;
        private static AlpsSequencerWindow _window;
        private static AlpsSequencerSample _sample;
        private static string _folder;
        private static double _mark;

        public static void CaptureAndExit()
        {
            AlpsStrings.Language = AlpsLanguage.Japanese;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            _sample = new AlpsSequencerSample();
            _folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "TestResults~", "sequencer"));
            Directory.CreateDirectory(_folder);

            _window = AlpsSequencerWindow.Open(_sample.director);
            _window.position = new Rect(60, 60, Width, Height);
            Steps.Clear();
            Wait(40);
            Do(() => Save("01-demo"));

            Do(() =>
            {
                // The pointer over the swing on the upper truss: its handles show.
                var lanes = _window.rootVisualElement.Q("alps-seq-lanes").worldBound;
                var move = _sample.Sequence.tracks[1];
                var header = _window.rootVisualElement.Q("alps-seq-lane-" + move.id + "-" + AlpsEffectKind.Move).worldBound;
                Pointer(EventType.MouseMove, new Vector2(lanes.x + _window.View.BeatToX(1.0), header.center.y));
            });
            Wait(10);
            Do(() => Save("02-hover"));

            Do(() =>
            {
                // A swing and the chase on the floor, selected, so their handles show.
                var sequence = _sample.Sequence;
                var picks = sequence.notes.Where(n => n.kind == AlpsEffectKind.Move && n.Repeats && n.start == 0f
                                                      || n.kind == AlpsEffectKind.Brightness && n.hit > 0f).Select(n => n.id);
                _window.State.Select(picks);
                _window.View.Refresh();
            });
            Wait(20);
            Do(() => Save("03-selected"));

            Do(() =>
            {
                // The grouped notes of the last track, zoomed in on them.
                var sequence = _sample.Sequence;
                _window.State.Select(sequence.MembersOf(sequence.groups[0].id).Select(n => n.id));
                _window.View.ZoomBy(1.6f, null);
                _window.View.ScrollTo(30f, 0f);
                _window.View.Refresh();
            });
            Wait(20);
            Do(() => Save("04-group"));

            Vector2 repeatHandle = default;
            Do(() =>
            {
                // The pointer on the repeat handle of the high tilt on the solo track: the
                // handle's cursor, which the panel does not draw, is laid over the picture.
                var sequence = _sample.Sequence;
                var solo = sequence.tracks[3];
                var note = sequence.notes.First(n => n.track == solo.id && n.kind == AlpsEffectKind.Move);
                _window.State.Select(new[] { note.id });
                _window.View.ZoomTo(60f, null);
                _window.View.ScrollTo(14f, 0f);
                _window.View.Refresh();
                var lanes = _window.rootVisualElement.Q("alps-seq-lanes").worldBound;
                var header = _window.rootVisualElement.Q("alps-seq-lane-" + solo.id + "-" + AlpsEffectKind.Move).worldBound;
                repeatHandle = new Vector2(lanes.x + _window.View.BeatToX(note.End) - 4f, header.y + 7f);
                Pointer(EventType.MouseMove, repeatHandle);
            });
            Wait(10);
            Do(() =>
            {
                Report("the repeat handle shows the repeat cursor", _window.View.LaneCursor == AlpsSequencerView.RepeatCursorKey);
                Save("08-repeat-cursor", repeatHandle);
            });

            Do(() =>
            {
                // The same note dragged by its body until its start meets the start of the
                // brightness on the stage track: it snaps there, and the guide shows.
                var sequence = _sample.Sequence;
                var solo = sequence.tracks[3];
                var lanes = _window.rootVisualElement.Q("alps-seq-lanes").worldBound;
                var header = _window.rootVisualElement.Q("alps-seq-lane-" + solo.id + "-" + AlpsEffectKind.Move).worldBound;
                _window.View.ScrollTo(8f, 0f);
                var grab = new Vector2(lanes.x + _window.View.BeatToX(18.0), header.center.y + 4f);
                Pointer(EventType.MouseDown, grab);
                Pointer(EventType.MouseDrag, grab + new Vector2(-2f * 60f, 0f));
                Pointer(EventType.MouseDrag, grab + new Vector2(-4.04f * 60f, 0f));
            });
            Wait(10);
            Do(() =>
            {
                Report("the drag snapped to another note", _window.View.SnapGuideBeat.HasValue && Math.Abs(_window.View.SnapGuideBeat.Value - 12.0) < 1e-4);
                Save("09-snap");
                var lanes = _window.rootVisualElement.Q("alps-seq-lanes").worldBound;
                Pointer(EventType.MouseUp, new Vector2(lanes.x + _window.View.BeatToX(12.0), lanes.y + 10f));
            });

            Do(() =>
            {
                // Three thousand short notes on one lane, zoomed all the way out: a row stays
                // within what its elements can draw.
                var sequence = _sample.Sequence;
                var track = sequence.tracks[2];
                for (var i = 0; i < 3000; i++)
                {
                    sequence.AddNote(track, AlpsEffectKind.Cone, 0.125f * i, 0.1f);
                }

                _window.State.ClearSelection();
                _window.View.ZoomBy(0.01f, null);
                _window.View.ScrollTo(0f, 0f);
                _window.View.Refresh();
            });
            Wait(20);
            Do(() => Save("05-many-notes"));

            // The transport, through the Timeline window's preview.
            Do(() =>
            {
                _window.View.ZoomBy(100f, null);
                _window.Seek(2.0);
            });
            Wait(30);
            Do(() =>
            {
                var clip = _sample.track.ShowClip;
                Report("scrub attaches the Timeline window", TimelineEditor.inspectedDirector == _sample.director);
                Report("scrub moves the director", Math.Abs(_sample.director.time - (clip.start + 2.0)) < 1e-3);
                Report("the playhead reads the director", Math.Abs(_window.PlayheadSeconds - 2.0) < 1e-3);
                _window.TogglePlay();
                _mark = _sample.director.time;
            });
            Wait(60);
            Do(() =>
            {
                Report("play plays the director", _sample.director.state == PlayState.Playing && _sample.director.time > _mark + 0.05);
                Report("the window says it plays", _window.IsPlaying);
                Save("06-playing");
                _window.TogglePlay();
            });
            Wait(10);
            Do(() =>
            {
                Report("stop pauses it", _sample.director.state != PlayState.Playing && !_window.IsPlaying);
                var window = TimelineEditor.GetWindow();
                if (window != null)
                {
                    window.Close();
                }
            });
            Wait(10);
            Do(() => Report("closing the Timeline window lets the preview go", !AlpsSequencerTransport.IsAttached(_sample.director)));

            Do(() =>
            {
                AlpsStrings.Language = AlpsLanguage.English;
                _window.Close();
                _window = AlpsSequencerWindow.Open();
                _window.position = new Rect(60, 60, Width, Height);
                _window.ShowDirector(null);
            });
            Wait(30);
            Do(() => Save("07-empty"));
            Do(Finish);

            EditorApplication.update -= Step;
            EditorApplication.update += Step;
        }

        private static void Do(Action action)
        {
            Steps.Enqueue(action);
        }

        private static void Wait(int frames)
        {
            Steps.Enqueue(() => _wait = frames);
        }

        private static void Report(string what, bool passed)
        {
            Debug.Log("[AlpsSequencerCapture] " + (passed ? "PASS " : "FAIL ") + what);
        }

        private static void Pointer(EventType type, Vector2 position)
        {
            var system = new Event { type = type, mousePosition = position, button = 0, clickCount = 1 };
            EventBase evt;
            switch (type)
            {
                case EventType.MouseDown:
                    evt = PointerDownEvent.GetPooled(system);
                    break;
                case EventType.MouseUp:
                    evt = PointerUpEvent.GetPooled(system);
                    break;
                default:
                    evt = PointerMoveEvent.GetPooled(system);
                    break;
            }

            using (evt)
            {
                _window.rootVisualElement.panel.visualTree.SendEvent(evt);
            }
        }

        private static void Step()
        {
            if (_window != null)
            {
                _window.Repaint();
            }

            if (_wait > 0)
            {
                _wait--;
                return;
            }

            if (Steps.Count == 0)
            {
                EditorApplication.update -= Step;
                return;
            }

            try
            {
                Steps.Dequeue()();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                Steps.Clear();
                Steps.Enqueue(Finish);
            }
        }

        /// <summary>
        /// Saves what the window draws: its panel paints once more into a texture of its own
        /// (the panel's internal Repaint), so nothing on screen is read.
        /// </summary>
        private static void Save(string name, Vector2? repeatCursor = null)
        {
            const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var panel = _window.rootVisualElement.panel;
            var repaint = panel?.GetType().GetMethod("Repaint", Flags, null, new[] { typeof(Event) }, null);
            if (repaint == null)
            {
                Debug.LogError("[AlpsSequencerCapture] The panel has no Repaint to draw the window with; nothing was saved.");
                return;
            }

            var scale = EditorGUIUtility.pixelsPerPoint;
            var width = Mathf.RoundToInt(_window.position.width * scale);
            var height = Mathf.RoundToInt(_window.position.height * scale);
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            target.Create();
            var previous = RenderTexture.active;
            RenderTexture.active = target;
            GL.Viewport(new Rect(0, 0, width, height));
            GL.Clear(true, true, Color.black);
            GL.PushMatrix();
            GL.LoadPixelMatrix(0, width, height, 0);
            try
            {
                repaint.Invoke(panel, new object[] { new Event { type = EventType.Repaint } });
            }
            finally
            {
                GL.PopMatrix();
            }

            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            texture.Apply();
            RenderTexture.active = previous;
            target.Release();
            UnityEngine.Object.DestroyImmediate(target);

            // The editor draws its colours as they show, and the sRGB target encodes them once more:
            // decoding them once gives what the window shows.
            var pixels = texture.GetPixels32();
            for (var i = 0; i < pixels.Length; i++)
            {
                var c = pixels[i];
                pixels[i] = new Color32(Decode(c.r), Decode(c.g), Decode(c.b), 255);
            }

            if (repeatCursor.HasValue)
            {
                DrawCursor(pixels, width, height, repeatCursor.Value * scale);
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            var first = pixels[0];
            if (pixels.All(p => p.r == first.r && p.g == first.g && p.b == first.b))
            {
                Debug.LogError("[AlpsSequencerCapture] the panel drew one colour " + first + " for " + name + "; nothing was saved.");
                UnityEngine.Object.DestroyImmediate(texture);
                return;
            }

            var path = Path.Combine(_folder, name + ".png");
            File.WriteAllBytes(path, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            Debug.Log("[AlpsSequencerCapture] wrote " + path);
        }

        /// <summary>Lays the repeat cursor over a picture read back bottom row first, its hotspot at <paramref name="at"/> pixels from the top left.</summary>
        private static void DrawCursor(Color32[] pixels, int width, int height, Vector2 at)
        {
            var cursor = AlpsSequencerIcons.RepeatTexture;
            var hotspot = AlpsSequencerIcons.RepeatCursor.hotspot;
            var size = AlpsSequencerIcons.CursorSize;
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    // The cursor's rows run from its bottom as well.
                    var c = cursor.GetPixel(x, y);
                    var px = Mathf.RoundToInt(at.x - hotspot.x) + x;
                    var fromTop = Mathf.RoundToInt(at.y - hotspot.y) + (size - 1 - y);
                    var py = height - 1 - fromTop;
                    if (c.a <= 0f || px < 0 || px >= width || py < 0 || py >= height)
                    {
                        continue;
                    }

                    var under = (Color)pixels[py * width + px];
                    pixels[py * width + px] = Color.Lerp(under, new Color(c.r, c.g, c.b, 1f), c.a);
                }
            }
        }

        private static byte Decode(byte value)
        {
            return (byte)Mathf.RoundToInt(Mathf.GammaToLinearSpace(value / 255f) * 255f);
        }

        private static void Finish()
        {
            if (_window != null)
            {
                _window.Close();
            }

            _sample?.Dispose();
            _sample = null;
            EditorApplication.update -= Step;
            EditorApplication.Exit(0);
        }
    }
}
