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
using UnityEngine.Timeline;
using UnityEngine.UIElements;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// Looks at the second part of the ALPS timeline the way a person does: the cards in a real
    /// Inspector window beside it for every effect kind and motion, in a narrow Inspector too, a
    /// selection of several notes, a group, the reference audio lane with a waveform made in code
    /// and one read from an mp3, tempo markers; then checks that the reference audio plays along
    /// with the director and reaches the audio output, that a key typed into a text field of the
    /// cards does not fire the window's shortcut, and that the window and its cards come back after
    /// a domain reload, lets go of a scene that closes, and shows the cards read only in play mode.
    /// PNGs go to TestResults~/sequencer2, the window's as name.png and the Inspector's as
    /// name-inspector.png. Run like <see cref="AlpsSequencerCapture"/>, with
    /// <c>-executeMethod AdzukiSoft.ALPS.Tests.AlpsSequencerInspectorCapture.CaptureAndExit</c>.
    /// </summary>
    public static class AlpsSequencerInspectorCapture
    {
        private const int Width = 1500;
        private const int Height = 1060;
        private const int InspectorWidth = 420;
        private const int NarrowWidth = 290;
        private const string ResumeKey = "AdzukiSoft.ALPS.Tests.InspectorCapture.Resume";
        private const string NotesKey = "AdzukiSoft.ALPS.Tests.InspectorCapture.Notes";
        private const string SelectionKey = "AdzukiSoft.ALPS.Tests.InspectorCapture.Selection";
        private const string PlayKey = "AdzukiSoft.ALPS.Tests.InspectorCapture.PlayMode";
        private const string PlayFolder = "Assets/AlpsInspectorCapturePlayMode";

        private static readonly Queue<Action> Steps = new Queue<Action>();
        private static int _wait;
        private static AlpsSequencerWindow _window;
        private static EditorWindow _inspector;
        private static AlpsSequencerSample _sample;
        private static string _folder;
        private static int _probe;
        private static int _count;
        private static bool _sampling;
        private static float _loudest;

        public static void CaptureAndExit()
        {
            AlpsStrings.Language = AlpsLanguage.Japanese;
            EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            _sample = new AlpsSequencerSample();
            _folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "TestResults~", "sequencer2"));
            Directory.CreateDirectory(_folder);

            var probe = _sample.Sequence.AddTrack();
            AlpsShowTrack.SetTarget(_sample.director, _sample.Sequence, probe, _sample.made.OfType<GameObject>().First(g => g.name == "Stage").GetComponent<AlpsContainer>());
            _probe = probe.id;

            _window = AlpsSequencerWindow.Open(_sample.director);
            _window.position = new Rect(40, 20, Width, Height);
            OpenInspector();
            Steps.Clear();
            Wait(40);

            // --- The track card, with the catalog of lanes ---
            Do(() =>
            {
                _window.State.ClearSelection();
                _window.State.SetRow(_sample.Sequence.tracks[1].id, null);
                _window.View.Refresh();
            });
            Wait(15);
            Do(() => Save("20-track"));

            // --- Every effect kind and motion ---
            Shot("21-move-fixed", AlpsEffectKind.Move, n => { n.effect.moveMotion = AlpsMoveMotion.Fixed; n.effect.pan = AlpsSpreadValue.Spread(-40f, 40f); });
            Shot("22-move-swing", AlpsEffectKind.Move, n =>
            {
                n.effect.moveMotion = AlpsMoveMotion.Swing;
                n.effect.pan = new AlpsSpreadValue(0f);
                n.effect.tilt = AlpsSpreadValue.OddEven(20f, 50f);
                n.effect.blackoutOnReturn = true;
                n.repeat = 2f;
                n.length = 8f;
                n.fadeIn = 1f;
                n.fadeOut = 1f;
            });
            Shot("22b-move-scissors", AlpsEffectKind.Move, n =>
            {
                n.effect.moveMotion = AlpsMoveMotion.Swing;
                n.effect.pan = new AlpsSpreadValue(0f);
                n.effect.tilt = new AlpsSpreadValue(52f);
                n.effect.panSwing = AlpsSpreadValue.OddEven(-55f, 55f);
                n.effect.tiltSwing = AlpsSpreadValue.Spread(0f, 20f);
                n.effect.blackoutOnReturn = false;
            });
            Shot("23-move-circle", AlpsEffectKind.Move, n => n.effect.moveMotion = AlpsMoveMotion.Circle);
            Shot("24-move-random", AlpsEffectKind.Move, n => n.effect.moveMotion = AlpsMoveMotion.Random);
            Shot("25-move-track", AlpsEffectKind.Move, n => n.effect.moveMotion = AlpsMoveMotion.Track);
            Shot("26-dim-on", AlpsEffectKind.Brightness, n => { n.effect.brightnessMotion = AlpsBrightnessMotion.On; n.fadeOut = 1f; });
            Shot("27-dim-chase", AlpsEffectKind.Brightness, n => n.effect.brightnessMotion = AlpsBrightnessMotion.Chase);
            Shot("28-dim-random", AlpsEffectKind.Brightness, n => n.effect.brightnessMotion = AlpsBrightnessMotion.Random);
            Shot("29-color-flow", AlpsEffectKind.Color, n =>
            {
                n.effect.colorMotion = AlpsColorMotion.Flow;
                n.effect.colors = new List<AlpsColorStop> { new AlpsColorStop(new Color(0.2f, 0.55f, 1f)), new AlpsColorStop(new Color(1f, 0.4f, 0.7f)), Gradient() };
            });
            Shot("29b-color-offset", AlpsEffectKind.Color, n =>
            {
                n.effect.colorMotion = AlpsColorMotion.Flow;
                n.effect.colors = new List<AlpsColorStop> { new AlpsColorStop(new Color(0.1f, 0.8f, 0.75f)), new AlpsColorStop(new Color(0.55f, 0.25f, 1f)) };
                n.effect.colorOffset = 1f;
            });
            Shot("30-color-random", AlpsEffectKind.Color, n => n.effect.colorMotion = AlpsColorMotion.Random);
            Shot("31-cone-fixed", AlpsEffectKind.Cone, n => { n.effect.coneMotion = AlpsConeMotion.Fixed; n.effect.width = AlpsSpreadValue.Spread(6f, 30f); });
            Shot("32-cone-sway", AlpsEffectKind.Cone, n => { n.effect.coneMotion = AlpsConeMotion.Sway; n.fadeIn = 1f; n.fadeOut = 1f; });
            Shot("33-cone-random", AlpsEffectKind.Cone, n => n.effect.coneMotion = AlpsConeMotion.Random);
            Shot("34-flicker", AlpsEffectKind.Flicker, n => { });
            Shot("35-gobo", AlpsEffectKind.Gobo, n => n.effect.gobos = new List<AlpsGoboStop> { new AlpsGoboStop(2), new AlpsGoboStop(5) });
            Shot("36-laser", AlpsEffectKind.Laser, n => n.effect.laserBeams = AlpsSpreadValue.OddEven(8f, 16f));

            // --- A narrow Inspector, docked beside the scene ---
            Do(() => _inspector.position = new Rect(1560, 20, NarrowWidth, Height));
            Shot("36b-narrow-move", AlpsEffectKind.Move, n =>
            {
                n.effect.moveMotion = AlpsMoveMotion.Swing;
                n.effect.panSwing = AlpsSpreadValue.OddEven(-55f, 55f);
            });
            Shot("36c-narrow-color", AlpsEffectKind.Color, n => n.effect.colorMotion = AlpsColorMotion.Flow);
            Do(() => _inspector.position = new Rect(1560, 20, InspectorWidth, Height));

            // --- Several notes, a group ---
            Do(() =>
            {
                var s = _sample.Sequence;
                var swing = s.notes.First(n => n.kind == AlpsEffectKind.Move && n.effect.moveMotion == AlpsMoveMotion.Swing && n.track != _probe);
                var fan = s.notes.First(n => n.kind == AlpsEffectKind.Move && n.effect.moveMotion == AlpsMoveMotion.Fixed && n.track != _probe && n.length > 20f);
                var chase = s.notes.First(n => n.kind == AlpsEffectKind.Brightness && n.effect.brightnessMotion == AlpsBrightnessMotion.Chase && n.track != _probe);
                _window.State.Select(new[] { swing.id, fan.id, chase.id });
                _window.View.Refresh();
            });
            Wait(12);
            Do(() => Save("37-multi"));
            Do(() =>
            {
                var s = _sample.Sequence;
                _window.State.Select(s.MembersOf(s.groups[0].id).Select(n => n.id));
                _window.View.Refresh();
            });
            Wait(12);
            Do(() => Save("38-group"));

            // --- Lengths that differ show a dash ---
            Do(() =>
            {
                var s = _sample.Sequence;
                var track = s.FindTrack(_probe);
                var plain = s.AddNote(track, AlpsEffectKind.Brightness, 48f, 4f);
                var repeating = s.AddNote(track, AlpsEffectKind.Brightness, 56f, 2f);
                repeating.repeat = 0.5f;
                s.Sanitize();
                _window.State.Select(new[] { plain.id, repeating.id });
                _window.State.SetRow(_probe, AlpsEffectKind.Brightness);
                _window.View.Refresh();
                _window.View.ScrollTo(44f, 0f);
            });
            Wait(12);
            Do(() =>
            {
                var length = Cards()?.Q<AlpsStepper>("alps-seq-insp-length");
                Report("the Length of a plain note and a repeating one shows a dash", length != null && length.showMixedValue);
                Save("39-mixed-length");
            });

            // --- Notes before the start ---
            var early = 0;
            Do(() =>
            {
                var s = _sample.Sequence;
                s.firstBeatSeconds = 2f;
                var note = s.AddNote(s.FindTrack(_probe), AlpsEffectKind.Brightness, -3.5f, 1.5f);
                early = note.id;
                s.firstBeatSeconds = 1f;
                _window.State.Select(new[] { early });
                _window.View.Refresh();
                _window.View.ScrollTo(-6f, 0f);
            });
            Wait(12);
            Do(() =>
            {
                var notice = _window.rootVisualElement.Q("alps-seq-before-start");
                Report("a note before the start shows the notice", notice != null && notice.style.display.value == DisplayStyle.Flex);
                Save("39b-before-start");
                _sample.Sequence.RemoveNote(early);
                _sample.Sequence.firstBeatSeconds = 0f;
                _window.State.ClearSelection();
                _window.View.Refresh();
            });

            // --- The reference audio lane ---
            Do(() =>
            {
                var s = _sample.Sequence;
                s.referenceAudio = AlpsTestAudio.Clicks(128f, 0.5f, 40f, 2);
                s.firstBeatSeconds = 0.5f;
                AlpsTempoMap.SetChange(s, 16f, 150f);
                AlpsTempoMap.SetChange(s, 40f, 100f);
                _window.State.ClearSelection();
                _window.State.ClearRow();
                _window.View.Refresh();
                _window.View.ZoomBy(26f / _window.View.PixelsPerBeat, null);
                _window.View.ScrollTo(-1.5f, 0f);
            });
            Wait(15);
            Do(() => Save("40-audio"));
            Do(() =>
            {
                _window.View.ZoomBy(80f / _window.View.PixelsPerBeat, null);
                _window.View.ScrollTo(13f, 0f);
                _window.View.TempoMarkers.BeginEditBpm(0);
            });
            Wait(15);
            Do(() => Save("41-audio-tempo"));

            var mp3 = AssetDatabase.LoadAssetAtPath<AudioClip>("Packages/com.vrchat.worlds/Samples/MidiPlaybackExampleScene/AudioMidiAssets/MidiDemoLoop.mp3");
            if (mp3 != null)
            {
                Do(() =>
                {
                    var first = AlpsAudioPeaks.For(mp3);
                    Report("a clip compressed in memory shows the editor's preview data at once", first != null && first.coarse);
                    _sample.Sequence.referenceAudio = mp3;
                    _sample.Sequence.tempoChanges.Clear();
                    _sample.Sequence.firstBeatSeconds = 0f;
                    _window.View.ZoomBy(26f / _window.View.PixelsPerBeat, null);
                    _window.View.ScrollTo(0f, 0f);
                    _window.View.Refresh();
                });
                Wait(120);
                Do(() =>
                {
                    var peaks = AlpsAudioPeaks.For(mp3);
                    Report("and its samples, decoded from the file, " + (peaks != null ? peaks.Points + " points" : "none"), peaks != null && !peaks.coarse);
                    _window.View.Refresh();
                });
                Wait(10);
                Do(() => Save("42-audio-mp3"));
            }

            // --- Hearing it ---
            Do(() =>
            {
                _sample.Sequence.referenceAudio = AlpsTestAudio.Clicks(128f, 0.5f, 40f, 2);
                _sample.Sequence.referenceVolume = 0.25f;
                _window.Seek(1.0);
            });
            Wait(30);
            Do(() =>
            {
                _window.TogglePlay();
                _sampling = true;
                _loudest = 0f;
            });
            Wait(90);
            Do(() =>
            {
                var clip = _sample.track.ShowClip;
                var seconds = _sample.director.time - clip.start;
                var source = AlpsReferenceAudio.Source;
                Report("the director plays", _sample.director.state == PlayState.Playing);
                Report("the reference audio plays along", AlpsReferenceAudio.Playing);
                Report("at the director's time (audio " + (source != null ? source.time.ToString("0.000") : "-") + " s, director " + seconds.ToString("0.000") + " s)",
                    source != null && Math.Abs(source.time - seconds) < 0.12);
                Report("at the volume set", source != null && Mathf.Abs(source.volume - 0.25f) < 1e-4f);
                _sampling = false;
                Report("something reaches the audio output (loudest rms read while playing " + _loudest.ToString("0.00000") + ", listeners in the scene "
                       + UnityEngine.Object.FindObjectsOfType<AudioListener>().Length + ")", _loudest > 1e-4f);
                Save("43-playing-audio");
                _window.TogglePlay();
            });
            Wait(15);
            Do(() => Report("stopping the director stops the audio", !AlpsReferenceAudio.Playing));

            // --- A key typed into a text field of the cards is not a shortcut ---
            Do(() =>
            {
                var s = _sample.Sequence;
                var note = s.notes.First(n => n.track == _probe && n.kind == AlpsEffectKind.Move);
                note.effect.moveMotion = AlpsMoveMotion.Track;
                _window.State.Select(new[] { note.id });
                _window.State.SetRow(_probe, AlpsEffectKind.Move);
                _window.View.Refresh();
                _inspector.Focus();
            });
            Wait(10);
            Do(() =>
            {
                _count = _sample.Sequence.notes.Count;
                var field = Cards()?.Q<TextField>("alps-seq-insp-user");
                field?.Q(className: TextField.inputUssClassName)?.Focus();
                Report("the user name field in the Inspector takes the focus", field != null && _inspector.rootVisualElement.panel.focusController.focusedElement != null);
                _inspector.SendEvent(Event.KeyboardEvent("t"));
                _inspector.SendEvent(new Event { type = EventType.KeyDown, character = 't', keyCode = KeyCode.None });
            });
            Wait(5);
            Do(() =>
            {
                var field = Cards()?.Q<TextField>("alps-seq-insp-user");
                Report("T typed into it taps no note (" + _sample.Sequence.notes.Count + " notes, was " + _count + "; the field reads \"" + (field != null ? field.text : "?") + "\")",
                    _sample.Sequence.notes.Count == _count);
                _window.Focus();
                _window.View.Focus();
                _window.SendEvent(Event.KeyboardEvent("t"));
            });
            Wait(5);
            Do(() => Report("T with the timeline focused taps a note (" + _sample.Sequence.notes.Count + " notes)", _sample.Sequence.notes.Count == _count + 1));

            // --- A domain reload, then a scene that closes ---
            Do(() =>
            {
                SessionState.SetString(ResumeKey, _folder);
                SessionState.SetInt(NotesKey, _window.Document.Sequence.notes.Count);
                SessionState.SetString(SelectionKey, _window.State.SelectionKey());
                EditorUtility.RequestScriptReload();
            });

            EditorApplication.update -= Step;
            EditorApplication.update += Step;
        }

        /// <summary>
        /// A show saved as assets (play mode keeps nothing that lives only in memory), a note
        /// selected, then play mode: the window shows the show it was on, read only.
        /// </summary>
        private static void EnterPlayModePhase()
        {
            if (!AssetDatabase.IsValidFolder(PlayFolder))
            {
                AssetDatabase.CreateFolder("Assets", PlayFolder.Substring("Assets/".Length));
            }

            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, PlayFolder + "/Play Mode Show.playable");
            var showTrack = AlpsShowTrack.CreateIn(timeline);
            var sequence = showTrack.Sequence;
            sequence.bpm = 128f;
            sequence.pixelsPerBeat = 40f;
            var front = sequence.AddTrack(AlpsEffectKind.Move, AlpsEffectKind.Color, AlpsEffectKind.Brightness);
            var back = sequence.AddTrack(AlpsEffectKind.Brightness);
            var swing = sequence.AddNote(front, AlpsEffectKind.Move, 0f, 16f);
            swing.effect.moveMotion = AlpsMoveMotion.Swing;
            swing.repeat = 4f;
            swing.fadeIn = 1f;
            swing.fadeOut = 1f;
            sequence.AddNote(front, AlpsEffectKind.Color, 0f, 16f);
            sequence.AddNote(front, AlpsEffectKind.Brightness, 0f, 16f);
            for (var i = 0; i < 8; i++)
            {
                sequence.AddNote(back, AlpsEffectKind.Brightness, i * 2f, 1f);
            }

            sequence.Sanitize();
            AlpsShowTrack.FitDuration(showTrack.ShowClip);
            EditorUtility.SetDirty(showTrack.ShowClipAsset);
            EditorUtility.SetDirty(timeline);
            AssetDatabase.SaveAssets();

            var host = new GameObject("ALPS Play Mode Show");
            var director = host.AddComponent<PlayableDirector>();
            director.playOnAwake = false;
            director.playableAsset = timeline;
            AlpsShowTrack.SetTarget(director, sequence, front, new GameObject("Front Truss").AddComponent<AlpsContainer>());
            AlpsShowTrack.SetTarget(director, sequence, back, new GameObject("Back Truss").AddComponent<AlpsContainer>());

            _window = AlpsSequencerWindow.Open(director);
            _window.followTimeline = false;
            _window.position = new Rect(40, 20, Width, Height);
            _inspector = FindInspector() ?? OpenInspector();
            Wait(20);
            Do(() =>
            {
                _window.State.Select(new[] { _window.Document.Sequence.notes.First(n => n.kind == AlpsEffectKind.Move).id });
                _window.View.Refresh();
                _window.Seek(AlpsTempoMap.SecondsAt(_window.Document.Sequence, 4.5));
            });
            Wait(15);
            Do(() => Save("52-before-play-mode"));
            Do(() =>
            {
                SessionState.SetString(PlayKey, _folder);
                EditorApplication.EnterPlaymode();
            });
        }

        private static void InPlayMode()
        {
            Wait(60);
            Do(() =>
            {
                _window = Resources.FindObjectsOfTypeAll<AlpsSequencerWindow>().FirstOrDefault();
                _inspector = FindInspector();
                var notice = _window != null ? _window.rootVisualElement.Q("alps-seq-play-mode") : null;
                Report("in play mode the window shows the show", _window != null && _window.View != null);
                Report("and says it is only shown", notice != null && notice.style.display.value == DisplayStyle.Flex);
                _window?.View?.Refresh();
            });
            Wait(10);
            Do(() => Report("the Inspector shows the cards, read only", Cards() != null && Cards().Q("alps-seq-card-clip") != null && !Cards().enabledInHierarchy));
            Wait(10);
            Do(() => Save("53-play-mode"));
            Do(() =>
            {
                SessionState.SetString(PlayKey, "out:" + _folder);
                EditorApplication.ExitPlaymode();
            });
            AfterPlayMode();
        }

        private static void AfterPlayMode()
        {
            Wait(60);
            Do(() =>
            {
                SessionState.EraseString(PlayKey);
                _window = Resources.FindObjectsOfTypeAll<AlpsSequencerWindow>().FirstOrDefault();
                _inspector = FindInspector();
                Report("after play mode the window edits the show again", _window != null && _window.View != null && _window.Document != null && !_window.Document.ReadOnly);
                _window?.View?.Refresh();
            });
            Wait(10);
            Do(() => Report("and its cards take edits again", Cards() != null && Cards().enabledInHierarchy));
            Do(() => Save("54-after-play-mode"));
            Do(() =>
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                AssetDatabase.DeleteAsset(PlayFolder);
                AssetDatabase.DeleteAsset(AlpsShowSetup.GeneratedFolder);
            });
            Do(Finish);
        }

        [InitializeOnLoadMethod]
        private static void Resume()
        {
            var play = SessionState.GetString(PlayKey, string.Empty);
            if (!string.IsNullOrEmpty(play))
            {
                Steps.Clear();
                if (play.StartsWith("out:"))
                {
                    _folder = play.Substring(4);
                    AfterPlayMode();
                }
                else
                {
                    _folder = play;
                    InPlayMode();
                }

                EditorApplication.update -= Step;
                EditorApplication.update += Step;
                return;
            }

            var folder = SessionState.GetString(ResumeKey, string.Empty);
            if (string.IsNullOrEmpty(folder))
            {
                return;
            }

            SessionState.EraseString(ResumeKey);
            _folder = folder;
            Steps.Clear();
            Wait(30);
            Do(() =>
            {
                _window = Resources.FindObjectsOfTypeAll<AlpsSequencerWindow>().FirstOrDefault();
                Report("the window is there after the domain reload", _window != null);
                Report("on the same show", _window != null && _window.Document != null && _window.Document.Sequence.notes.Count == SessionState.GetInt(NotesKey, -1));
                Report("with the same notes selected", _window != null && _window.State.SelectionKey() == SessionState.GetString(SelectionKey, "?"));
                _inspector = FindInspector();
                Report("its selection is still the editor's", _window != null && Selection.activeObject == _window.SelectionObject);
                _window?.View?.Refresh();
            });
            Wait(15);
            Do(() => Report("and the Inspector shows its cards again", Cards() != null && Cards().Q("alps-seq-card-clip") != null));
            Wait(15);
            Do(() => Save("50-after-reload"));
            Do(() => EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single));
            Wait(30);
            Do(() =>
            {
                Report("a new scene takes the show away", _window != null && _window.View == null);
                Save("51-after-new-scene");
            });
            Do(EnterPlayModePhase);
            EditorApplication.update -= Step;
            EditorApplication.update += Step;
        }

        private static AlpsColorStop Gradient()
        {
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.6f, 0.1f), 0f), new GradientColorKey(new Color(0.5f, 0.1f, 1f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            return new AlpsColorStop { isGradient = true, gradient = gradient };
        }

        /// <summary>Selects the probe track's note of <paramref name="kind"/>, set up by <paramref name="setup"/>, and saves the window.</summary>
        private static void Shot(string name, AlpsEffectKind kind, Action<AlpsNote> setup)
        {
            Do(() =>
            {
                var s = _sample.Sequence;
                var track = s.FindTrack(_probe);
                var note = s.notes.FirstOrDefault(n => n.track == _probe && n.kind == kind) ?? s.AddNote(track, kind, 40f, 4f);
                setup(note);
                s.Sanitize();
                _window.State.Select(new[] { note.id });
                _window.State.SetRow(_probe, kind);
                _window.View.Refresh();
            });
            Wait(12);
            Do(() => Save(name));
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
            Debug.Log("[AlpsSequencerInspectorCapture] " + (passed ? "PASS " : "FAIL ") + what);
        }

        private static void Step()
        {
            if (_window != null)
            {
                _window.Repaint();
            }

            if (_inspector != null)
            {
                _inspector.Repaint();
            }

            if (_wait > 0)
            {
                _wait--;
                if (_sampling)
                {
                    var output = new float[2048];
                    AudioListener.GetOutputData(output, 0);
                    _loudest = Mathf.Max(_loudest, Mathf.Sqrt(output.Sum(x => x * x) / output.Length));
                }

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

        /// <summary>A real Inspector window beside the ALPS Timeline window, which shows its cards.</summary>
        private static EditorWindow OpenInspector()
        {
            _inspector = AlpsCardsHost.OpenInspector(new Rect(1560, 20, InspectorWidth, Height));
            return _inspector;
        }

        private static EditorWindow FindInspector()
        {
            var type = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.InspectorWindow");
            return Resources.FindObjectsOfTypeAll(type).OfType<EditorWindow>().FirstOrDefault();
        }

        /// <summary>The cards the Inspector shows now, or null.</summary>
        private static AlpsSequencerInspector Cards()
        {
            return AlpsCardsHost.CardsIn(_inspector);
        }

        /// <summary>Saves what the window and the Inspector draw.</summary>
        private static void Save(string name)
        {
            Save(_window, name);
            if (_inspector != null)
            {
                _inspector.Repaint();
                Save(_inspector, name + "-inspector");
            }
        }

        /// <summary>Saves what <paramref name="window"/> draws, painted once more into a texture of its own (see <see cref="AlpsSequencerCapture"/>).</summary>
        private static void Save(EditorWindow window, string name)
        {
            if (window == null)
            {
                return;
            }

            const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var panel = window.rootVisualElement.panel;
            var repaint = panel?.GetType().GetMethod("Repaint", Flags, null, new[] { typeof(Event) }, null);
            if (repaint == null)
            {
                Debug.LogError("[AlpsSequencerInspectorCapture] The panel has no Repaint; nothing was saved.");
                return;
            }

            var scale = EditorGUIUtility.pixelsPerPoint;
            var width = Mathf.RoundToInt(window.position.width * scale);
            var height = Mathf.RoundToInt(window.position.height * scale);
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
            Debug.Log("[AlpsSequencerInspectorCapture] wrote " + path);
        }

        private static byte Decode(byte value)
        {
            return (byte)Mathf.RoundToInt(Mathf.GammaToLinearSpace(value / 255f) * 255f);
        }

        private static void Finish()
        {
            if (_inspector != null)
            {
                _inspector.Close();
            }

            if (_window != null)
            {
                _window.Close();
            }

            _sample?.Dispose();
            _sample = null;
            EditorApplication.update -= Step;

            // One start of Unity for both, since each shows a window on the screen.
            if (Environment.GetEnvironmentVariable("ALPS_CAPTURE_THEN_PROBE") == "1")
            {
                AlpsShortcutProbe.RunAndExit();
                return;
            }

            EditorApplication.Exit(0);
        }
    }
}
