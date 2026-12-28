using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using AdzukiSoft.ALPS.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// Finds out what Unity's shortcut manager does with the keys of the ALPS Timeline's
    /// shortcuts (T, B, V, Space and Backspace) while a text field has the focus: it presses
    /// them through the system's input queue, as the keyboard does, into the tracked user's name
    /// field on the cards in Unity's Inspector and into the window's tempo box, and then presses T and V with the timeline
    /// focused, which tap a note and pick a tool when the keys reach the shortcuts at all. Keys
    /// are sent only while the editor is the window in front: it waits for a click on the
    /// editor's window for a minute and a half, and sends none if the editor is behind another
    /// program, so a key can never land anywhere else. Batch mode has no native event loop, so this runs with a window, by hand, on
    /// Windows: <c>-executeMethod AdzukiSoft.ALPS.Tests.AlpsShortcutProbe.RunAndExit</c>.
    /// Written to TestResults~/shortcut-probe.txt.
    /// </summary>
    public static class AlpsShortcutProbe
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, Input[] inputs, int size);

        [StructLayout(LayoutKind.Sequential)]
        private struct KeyboardInput
        {
            public ushort virtualKey;
            public ushort scanCode;
            public uint flags;
            public uint time;
            public IntPtr extra;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct Input
        {
            [FieldOffset(0)] public uint type;
            [FieldOffset(8)] public KeyboardInput keyboard;
            [FieldOffset(8)] private long padding0;
            [FieldOffset(16)] private long padding1;
            [FieldOffset(24)] private long padding2;
            [FieldOffset(32)] private long padding3;
        }

        /// <summary>Whether the window the keyboard types into belongs to this editor, so keys sent can reach nothing else on the screen.</summary>
        private static bool EditorIsInFront()
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out var owner);
            return owner == (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        }

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

        private static readonly Queue<Action> Steps = new Queue<Action>();
        private static readonly StringBuilder Report = new StringBuilder();
        private static AlpsSequencerWindow _window;
        private static EditorWindow _inspector;
        private static AlpsSequencerSample _sample;
        private static Func<bool> _until;
        private static double _untilDeadline;

        private struct Key
        {
            public int virtualKey;
            public int scanCode;
            public string name;
        }

        private static readonly Key T = new Key { virtualKey = 0x54, scanCode = 0x14, name = "T" };
        private static readonly Key B = new Key { virtualKey = 0x42, scanCode = 0x30, name = "B" };
        private static readonly Key V = new Key { virtualKey = 0x56, scanCode = 0x2F, name = "V" };
        private static readonly Key Space = new Key { virtualKey = 0x20, scanCode = 0x39, name = "Space" };
        private static readonly Key Backspace = new Key { virtualKey = 0x08, scanCode = 0x0E, name = "Backspace" };
        private static readonly Key One = new Key { virtualKey = 0x31, scanCode = 0x02, name = "1" };

        public static void RunAndExit()
        {
            AlpsStrings.Language = AlpsLanguage.English;
            EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            _sample = new AlpsSequencerSample(false);
            var sequence = _sample.Sequence;
            var track = sequence.AddTrack(AlpsEffectKind.Move, AlpsEffectKind.Brightness);
            sequence.bpm = 120f;
            var note = sequence.AddNote(track, AlpsEffectKind.Move, 0f, 4f);
            note.effect.moveMotion = AlpsMoveMotion.Track;
            note.effect.trackUserName = string.Empty;
            AlpsTempoMap.SetChange(sequence, 8f, 140f);

            _window = AlpsSequencerWindow.Open(_sample.director);
            _window.followTimeline = false;
            _window.position = new Rect(60, 60, 1400, 900);
            _window.State.Tool = AlpsSequencerTool.Note;
            _inspector = AlpsCardsHost.OpenInspector(new Rect(1480, 60, 420, 900));
            Steps.Clear();
            Wait(30);
            Do(() =>
            {
                _window.State.SetRow(track.id, AlpsEffectKind.Brightness);
                _window.State.Select(new[] { note.id });
                _window.Seek(AlpsTempoMap.SecondsAt(_window.Document.Sequence, 6.0));
                _window.View.Refresh();
                _window.Focus();
            });
            Wait(15);
            Do(() =>
            {
                if (!EditorIsInFront())
                {
                    Line("waiting for the editor to be in front: click its window");
                }

                Until(EditorIsInFront, 90.0);
            });
            Do(() =>
            {
                _inspector.Focus();
                Line("focused window " + EditorWindow.focusedWindow + ", editor in front " + EditorIsInFront());
                Field("alps-seq-insp-user").Q(className: TextField.inputUssClassName).Focus();
            });
            Wait(10);
            Do(() => Line("typing into the user name in the Inspector; focused element " + _inspector.rootVisualElement.panel.focusController.focusedElement + ", focused window " + EditorWindow.focusedWindow));
            foreach (var key in new[] { T, B, V, Space, T, Backspace })
            {
                Press(key);
            }

            Wait(20);
            Do(() =>
            {
                var text = Field("alps-seq-insp-user").text;
                Line($"user name field holds \"{text}\" (typed t b v space t backspace: \"tbv \" when every key reached it)");
                Line("notes " + _window.Document.Sequence.notes.Count + " (1 when T tapped nothing), tool " + _window.State.Tool + " (Note when B and V picked none), playing " + _window.IsPlaying);
            });

            // The tempo box, typed into after a double click on its marker.
            Do(() =>
            {
                _window.Focus();
                _window.View.Focus();
                _window.View.TempoMarkers.BeginEditBpm(0);
            });
            Wait(10);
            Do(() =>
            {
                var box = _window.View.TempoMarkers.Editor.Q<TextField>();
                box.Q(className: TextField.inputUssClassName).Focus();
                box.SelectAll();
            });
            Wait(5);
            foreach (var key in new[] { One, One, Backspace, T })
            {
                Press(key);
            }

            Wait(20);
            Do(() =>
            {
                var box = _window.View.TempoMarkers.Editor.Q<TextField>();
                Line($"tempo box holds \"{box.text}\" (typed 1 1 backspace t: \"1t\" when every key reached it)");
                Line("notes " + _window.Document.Sequence.notes.Count + ", tool " + _window.State.Tool);
            });

            // With the timeline focused the same key is a shortcut, which shows the keys reach the shortcuts at all.
            Do(() =>
            {
                _window.View.TempoMarkers.AbortDrag();
                _window.View.Focus();
            });
            Wait(10);
            Do(() => Line("timeline focused; focused element " + _window.rootVisualElement.panel.focusController.focusedElement + ", typing " + _window.View.TypingInText()));
            Press(T);
            Press(V);
            Wait(20);
            Do(() => Line("notes " + _window.Document.Sequence.notes.Count + " (2 when T tapped a note), tool " + _window.State.Tool + " (Select when V picked it)"));
            Do(Finish);
            EditorApplication.update -= Step;
            EditorApplication.update += Step;
        }

        private static TextField Field(string name)
        {
            return _window.rootVisualElement.Q<TextField>(name) ?? _inspector.rootVisualElement.Q<TextField>(name);
        }

        /// <summary>
        /// Presses a key as the keyboard does, through the system's input queue, while this
        /// editor is the window in front; otherwise the key could land in another program, so it
        /// is not sent.
        /// </summary>
        private static void Press(Key key)
        {
            Do(() =>
            {
                if (!EditorIsInFront())
                {
                    Line("the editor is not in front, " + key.name + " not sent");
                    return;
                }

                var inputs = new Input[2];
                inputs[0].type = 1;
                inputs[0].keyboard = new KeyboardInput { virtualKey = (ushort)key.virtualKey, scanCode = (ushort)key.scanCode };
                inputs[1].type = 1;
                inputs[1].keyboard = new KeyboardInput { virtualKey = (ushort)key.virtualKey, scanCode = (ushort)key.scanCode, flags = 2 };
                var sent = SendInput(2, inputs, Marshal.SizeOf(typeof(Input)));
                if (sent != 2)
                {
                    Line("sending " + key.name + " failed: " + Marshal.GetLastWin32Error());
                }
            });
            Wait(6);
        }

        private static void Line(string text)
        {
            Report.AppendLine(text);
            Debug.Log("[AlpsShortcutProbe] " + text);
        }

        private static void Finish()
        {
            var path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "TestResults~", "shortcut-probe.txt"));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, Report.ToString());
            _inspector.Close();
            _window.Close();
            _sample.Dispose();
        }

        private static void Do(Action action)
        {
            Steps.Enqueue(action);
        }

        private static void Wait(int frames)
        {
            for (var i = 0; i < frames; i++)
            {
                Steps.Enqueue(null);
            }
        }

        /// <summary>Holds the steps after this one until <paramref name="condition"/> holds, or <paramref name="seconds"/> have passed.</summary>
        private static void Until(Func<bool> condition, double seconds)
        {
            _until = condition;
            _untilDeadline = EditorApplication.timeSinceStartup + seconds;
        }

        private static void Step()
        {
            if (_until != null)
            {
                if (!_until() && EditorApplication.timeSinceStartup < _untilDeadline)
                {
                    return;
                }

                _until = null;
            }

            if (Steps.Count == 0)
            {
                EditorApplication.update -= Step;
                EditorApplication.Exit(0);
                return;
            }

            var action = Steps.Dequeue();
            try
            {
                action?.Invoke();
            }
            catch (Exception e)
            {
                Line("failed: " + e);
                Steps.Clear();
                Finish();
            }
        }
    }
}
