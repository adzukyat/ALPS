using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Playables;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// Finds out which way of playing a clip in edit mode reaches the audio output: an AudioSource
    /// on a hidden object, the editor's clip preview, and a playable graph of its own. Each plays a
    /// tone for a second while the output of the listener and of the source are read. Run in an
    /// editor with a window: <c>-executeMethod AdzukiSoft.ALPS.Tests.AlpsAudioProbe.ProbeAndExit</c>.
    /// </summary>
    public static class AlpsAudioProbe
    {
        private static readonly Queue<Action> Steps = new Queue<Action>();
        private static int _wait;
        private static AudioClip _tone;
        private static GameObject _host;
        private static AudioSource _source;
        private static PlayableGraph _graph;
        private static float _peak;
        private static GameObject _listener;

        public static void ProbeAndExit()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            _tone = Tone();
            Log("audioMasterMute " + EditorUtility.audioMasterMute + ", output sample rate " + AudioSettings.outputSampleRate
                + ", listeners " + UnityEngine.Object.FindObjectsOfType<AudioListener>().Length);
            Wait(20);
            Do(() => Measure("an empty scene, nothing playing"));
            Do(() => Preview(true));
            Wait(60);
            Do(() =>
            {
                Measure("an empty scene, the editor's clip preview");
                Preview(false);
                _host = EditorUtility.CreateGameObjectWithHideFlags("ALPS Probe", HideFlags.HideAndDontSave, typeof(AudioSource));
                _source = _host.GetComponent<AudioSource>();
                _source.clip = _tone;
                _source.Play();
            });
            Wait(60);
            Do(() =>
            {
                Measure("an empty scene, a hidden AudioSource");
                _source.Stop();
                _host.AddComponent<AudioListener>();
            });
            Wait(10);
            Do(() => _source.Play());
            Wait(60);
            Do(() =>
            {
                Measure("an empty scene, a hidden AudioSource with a hidden listener beside it");
                _source.Stop();
                UnityEngine.Object.DestroyImmediate(_host.GetComponent<AudioListener>());
                _listener = new GameObject("Listener", typeof(AudioListener));
            });
            Wait(10);
            Do(() => _source.Play());
            Wait(60);
            Do(() =>
            {
                Measure("an empty scene, a hidden AudioSource with a listener in the scene");
                _source.Stop();
                UnityEngine.Object.DestroyImmediate(_host);
                EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                _host = EditorUtility.CreateGameObjectWithHideFlags("ALPS Probe", HideFlags.HideAndDontSave, typeof(AudioSource));
                _source = _host.GetComponent<AudioSource>();
                _source.clip = _tone;
            });
            Wait(10);
            Do(() => _source.Play());
            Wait(60);
            Do(() =>
            {
                Measure("a default scene with its camera's listener, a hidden AudioSource");
                _source.Stop();
                UnityEngine.Object.DestroyImmediate(_host);
                EditorApplication.Exit(0);
            });

            EditorApplication.update += Step;
        }

        private static void Preview(bool play)
        {
            var util = typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil");
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            if (play)
            {
                util.GetMethod("PlayPreviewClip", flags).Invoke(null, new object[] { _tone, 0, false });
            }
            else
            {
                util.GetMethod("StopAllPreviewClips", flags).Invoke(null, null);
            }
        }

        private static void Measure(string what)
        {
            var output = new float[4096];
            AudioListener.GetOutputData(output, 0);
            var listener = Mathf.Sqrt(output.Sum(x => x * x) / output.Length);
            var own = 0f;
            if (_source != null && _source.isPlaying)
            {
                var data = new float[4096];
                _source.GetOutputData(data, 0);
                own = Mathf.Sqrt(data.Sum(x => x * x) / data.Length);
            }

            Log(what + ": listener output rms " + listener.ToString("0.00000") + ", source output rms " + own.ToString("0.00000")
                + ", source playing " + (_source != null && _source.isPlaying) + " at " + (_source != null ? _source.time.ToString("0.000") : "-")
                + ", dspTime " + AudioSettings.dspTime.ToString("0.000") + ", loudest of the samples taken " + _peak.ToString("0.00000"));
            _peak = 0f;
        }

        /// <summary>Reads the listener's output now and keeps the loudest reading.</summary>
        private static void Sample()
        {
            var output = new float[2048];
            AudioListener.GetOutputData(output, 0);
            _peak = Mathf.Max(_peak, Mathf.Sqrt(output.Sum(x => x * x) / output.Length));
        }

        private static AudioClip Tone()
        {
            const int rate = 44100;
            var data = new float[rate * 3];
            for (var i = 0; i < data.Length; i++)
            {
                data[i] = 0.5f * Mathf.Sin(2f * Mathf.PI * 440f * i / rate);
            }

            var clip = AudioClip.Create("ALPS Probe Tone", data.Length, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static void Log(string text)
        {
            Debug.Log("[AlpsAudioProbe] " + text);
        }

        private static void Do(Action action)
        {
            Steps.Enqueue(action);
        }

        private static void Wait(int frames)
        {
            Steps.Enqueue(() => _wait = frames);
        }

        private static void Step()
        {
            if (_wait > 0)
            {
                _wait--;
                Sample();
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
                EditorApplication.Exit(1);
            }
        }
    }
}
