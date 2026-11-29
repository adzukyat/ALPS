using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AdzukiSoft.ALPS.Editor;
using AdzukiSoft.ALPS.Vrsl;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Timeline;
using UnityEngine;
using UnityEngine.Playables;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// Looks at the ALPS Timeline window and the lights it drives together, the way a person
    /// does: the sample show on VRSL movers hung over a floor and standing on it, the window
    /// attached to the Timeline window's preview, a note selected; then a PNG of the window and a
    /// still from a camera of the lights at the same moment, at a few moments, and a note moved
    /// through the window to see the lights follow. It reports what the preview drew. PNGs go to
    /// TestResults~/integration. A person runs it with a window, like the other captures:
    /// <c>-executeMethod AdzukiSoft.ALPS.Tests.AlpsIntegrationCapture.CaptureAndExit</c>.
    /// </summary>
    public static class AlpsIntegrationCapture
    {
        private const int Width = 1600;
        private const int Height = 1000;
        private const string MoverPrefab = "Packages/me.adzuki.live-performance-system/Runtime/VRSL/Prefabs/DMX/Horizontal Mode/VRSL-DMX-Mover-Spotlight-H-13CH.prefab";

        private static readonly Queue<Action> Steps = new Queue<Action>();
        private static int _wait;
        private static AlpsSequencerWindow _window;
        private static AlpsSequencerSample _sample;
        private static Camera _camera;
        private static string _folder;

        public static void CaptureAndExit()
        {
            AlpsStrings.Language = AlpsLanguage.Japanese;
            EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            _folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "TestResults~", "integration"));
            Directory.CreateDirectory(_folder);

            _sample = new AlpsSequencerSample();
            Hang("Upper Truss", 6, 5f, true);
            Hang("Floor", 6, 0.2f, false);
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.transform.localScale = new Vector3(4f, 1f, 4f);
            _sample.made.Add(floor);
            _camera = UnityEngine.Object.FindObjectOfType<Camera>();
            _camera.transform.position = new Vector3(0f, 3f, -14f);
            _camera.transform.rotation = Quaternion.Euler(6f, 0f, 0f);
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = Color.black;
            _camera.depthTextureMode = DepthTextureMode.Depth;
            AlpsPreviewDriver.MarkDirty();

            _window = AlpsSequencerWindow.Open(_sample.director);
            _window.position = new Rect(20, 20, Width, Height);
            Steps.Clear();
            Wait(60);

            foreach (var bar in new[] { 1.5f, 3.25f, 5.1f, 9.25f })
            {
                var at = bar;
                Do(() =>
                {
                    var seconds = AlpsTempoMap.SecondsAt(_sample.Sequence, (at - 1f) * AlpsTempoMap.BeatsPerBar);
                    _window.Seek(seconds);
                    Debug.Log("[AlpsIntegrationCapture] seek to " + seconds.ToString("0.000") + " s; director at " + _sample.director.time.ToString("0.000")
                              + ", Timeline window " + (TimelineEditor.GetWindow() != null) + ", playing " + _sample.director.state);
                });
                Wait(40);
                Do(() =>
                {
                    var seconds = AlpsTempoMap.SecondsAt(_sample.Sequence, (at - 1f) * AlpsTempoMap.BeatsPerBar);
                    Report("the director is where the window put it (" + _sample.director.time.ToString("0.000") + " s, asked " + seconds.ToString("0.000")
                           + " s; window playhead " + _window.PlayheadSeconds.ToString("0.000") + " s, timeline " + (_sample.director.playableAsset != null ? _sample.director.playableAsset.duration.ToString("0.00") : "-") + " s long)",
                        Math.Abs(_sample.director.time - seconds) < 0.01);
                    Report("the Timeline window previews the director", AlpsSequencerTransport.IsAttached(_sample.director));
                    Report("the preview compiled the show (" + (AlpsPreviewDriver.GetShow(_sample.director)?.FixtureCount ?? 0) + " fixtures, "
                           + (AlpsPreviewDriver.GetShow(_sample.director)?.NoteCount ?? 0) + " note rows)",
                        AlpsPreviewDriver.GetShow(_sample.director) != null && AlpsPreviewDriver.GetShow(_sample.director).FixtureCount == 12);
                    ReportLit();
                    var name = "bar-" + at.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                    SaveWindow(name + "-window");
                    SaveCamera(name + "-lights");
                });
            }

            // A note selected, so the inspector shows it, and moved through the window: the lights follow.
            Do(() =>
            {
                var swing = _sample.Sequence.notes.First(n => n.kind == AlpsEffectKind.Move && n.effect.moveMotion == AlpsMoveMotion.Swing);
                _window.State.Select(new[] { swing.id });
                _window.View.Refresh();
                _window.View.Inspector.Rebuild();
                _window.Seek(AlpsTempoMap.SecondsAt(_sample.Sequence, 2.0));
            });
            Wait(40);
            Do(() =>
            {
                SaveWindow("swing-selected-window");
                SaveCamera("swing-selected-lights");
                _window.View.Edit("Move ALPS Swing", s =>
                {
                    var note = s.notes.First(n => n.kind == AlpsEffectKind.Move && n.effect.moveMotion == AlpsMoveMotion.Swing);
                    note.effect.pan = AlpsSpreadValue.Spread(-60f, 60f);
                    note.effect.tilt = new AlpsSpreadValue(55f);
                    return true;
                });
            });
            Wait(40);
            Do(() =>
            {
                SaveWindow("swing-edited-window");
                SaveCamera("swing-edited-lights");
            });
            Do(Finish);

            EditorApplication.update -= Step;
            EditorApplication.update += Step;
        }

        /// <summary>Puts <paramref name="count"/> movers in the sample's container of <paramref name="container"/>, hung or standing, in a row.</summary>
        private static void Hang(string container, int count, float height, bool hung)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(MoverPrefab);
            var parent = _sample.made.OfType<GameObject>().First(g => g.name == container).transform;
            for (var i = 0; i < count; i++)
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                instance.transform.SetParent(parent, false);
                instance.transform.localPosition = new Vector3(-6.25f + i * 2.5f, height, hung ? 2f : 0f);
                instance.transform.localRotation = hung ? Quaternion.Euler(180f, 0f, 0f) : Quaternion.identity;
                instance.AddComponent<AlpsVRSLFixture>().target = instance.GetComponentInChildren<VRStageLighting_DMX_Static>();
            }
        }

        private static void ReportLit()
        {
            var show = AlpsPreviewDriver.GetShow(_sample.director);
            var frames = AlpsPreviewDriver.GetFrames(_sample.director);
            if (show == null || frames == null)
            {
                Report("frames drawn", false);
                return;
            }

            var read = new RenderTexture(frames.width, frames.height, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            Graphics.Blit(frames, read);
            var previous = RenderTexture.active;
            RenderTexture.active = read;
            var texture = new Texture2D(frames.width, frames.height, TextureFormat.RGBAFloat, false, true);
            texture.ReadPixels(new Rect(0, 0, frames.width, frames.height), 0, 0);
            RenderTexture.active = previous;
            read.Release();
            UnityEngine.Object.DestroyImmediate(read);
            var lit = 0;
            var levels = new List<string>();
            for (var f = 0; f < show.FixtureCount; f++)
            {
                // The preview's frames target holds a fixture per row, its 17 channels four to a texel.
                var channel = AlpsShowLayout.FrameBrightness;
                var value = texture.GetPixel(channel / 4, f)[channel % 4];
                levels.Add(value.ToString("0"));
                if (value > 1f)
                {
                    lit++;
                }
            }

            UnityEngine.Object.DestroyImmediate(texture);
            Report("brightness per fixture " + string.Join(" ", levels), lit > 0);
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
            Debug.Log("[AlpsIntegrationCapture] " + (passed ? "PASS " : "FAIL ") + what);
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

        private static void SaveCamera(string name)
        {
            var target = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            _camera.targetTexture = target;
            _camera.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = target;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            image.Apply();
            RenderTexture.active = previous;
            _camera.targetTexture = null;
            var path = Path.Combine(_folder, name + ".png");
            File.WriteAllBytes(path, image.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(image);
            UnityEngine.Object.DestroyImmediate(target);
            Debug.Log("[AlpsIntegrationCapture] wrote " + path);
        }

        /// <summary>Saves what the window draws, painted once more into a texture of its own (see <see cref="AlpsSequencerCapture"/>).</summary>
        private static void SaveWindow(string name)
        {
            const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var panel = _window.rootVisualElement.panel;
            var repaint = panel?.GetType().GetMethod("Repaint", Flags, null, new[] { typeof(Event) }, null);
            if (repaint == null)
            {
                Debug.LogError("[AlpsIntegrationCapture] The panel has no Repaint; nothing was saved.");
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

            var pixels = texture.GetPixels32();
            for (var i = 0; i < pixels.Length; i++)
            {
                var c = pixels[i];
                pixels[i] = new Color32(Decode(c.r), Decode(c.g), Decode(c.b), 255);
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            var path = Path.Combine(_folder, name + ".png");
            File.WriteAllBytes(path, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            Debug.Log("[AlpsIntegrationCapture] wrote " + path);
        }

        private static byte Decode(byte value)
        {
            return (byte)Mathf.RoundToInt(Mathf.GammaToLinearSpace(value / 255f) * 255f);
        }

        private static void Finish()
        {
            var timeline = TimelineEditor.GetWindow();
            if (timeline != null)
            {
                timeline.Close();
            }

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
