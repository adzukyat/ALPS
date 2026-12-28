using System;
using UnityEditor;
using UnityEditor.Timeline;
using UnityEngine;
using UnityEngine.Playables;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// Plays a show's reference audio in the editor while its director plays, from this window
    /// or from the Timeline window, in step with it and at the sequence's volume. It stops when
    /// the director stops or another one is previewed, and puts the audio where the director is
    /// when the two drift apart, as after a scrub during playback. It also plays the
    /// metronome's clicks.
    ///
    /// The audio comes from AudioSources on a hidden object of the editor's own, which is never
    /// saved into a scene and never reaches a build; nothing plays in play mode, where the
    /// director plays the build copy of its Timeline, which has no ALPS tracks.
    /// </summary>
    [InitializeOnLoad]
    public static class AlpsReferenceAudio
    {
        public const string ObjectName = "ALPS Reference Audio";

        /// <summary>How far the audio may run from the director, in seconds, before it is put back.</summary>
        public const double DriftLimit = 0.08;

        private static GameObject _host;
        private static AudioSource _source;
        private static AudioSource _clicks;
        private static AudioClip _tick;
        private static AudioClip _accent;

        private static AlpsSequence _localSequence;
        private static double _localSeconds;
        private static bool _localPlaying;
        private static double _localStamp;

        static AlpsReferenceAudio()
        {
            DestroyLeftovers();
            EditorApplication.update += Update;
            AssemblyReloadEvents.beforeAssemblyReload += Shutdown;
            EditorApplication.playModeStateChanged += _ => Stop();
            EditorApplication.quitting += Shutdown;
        }

        /// <summary>The source the reference audio plays from, or null while none was needed.</summary>
        public static AudioSource Source => _source;

        /// <summary>
        /// Whether an enabled AudioListener is in the open scenes. The editor plays an
        /// AudioSource through it in edit mode too, and without one nothing is heard.
        /// </summary>
        public static bool HasListener()
        {
            foreach (var listener in UnityEngine.Object.FindObjectsOfType<AudioListener>())
            {
                if (listener != null && listener.enabled && listener.gameObject.activeInHierarchy)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Whether the reference audio plays now.</summary>
        public static bool Playing => _source != null && _source.isPlaying;

        /// <summary>
        /// A window playing on its own clock, the Timeline window being locked to another
        /// Timeline: the audio follows that clock while it is set, once per editor update.
        /// </summary>
        public static void SetLocal(AlpsSequence sequence, double seconds, bool playing)
        {
            _localSequence = sequence;
            _localSeconds = seconds;
            _localPlaying = playing;
            _localStamp = EditorApplication.timeSinceStartup;
        }

        /// <summary>The director the Timeline window plays now, with its show's sequence and the sequence seconds, if it has a show.</summary>
        private static bool PlayingShow(out AlpsSequence sequence, out double seconds)
        {
            sequence = null;
            seconds = 0.0;
            var director = TimelineEditor.inspectedDirector;
            if (director == null || director.state != PlayState.Playing)
            {
                return false;
            }

            var clip = AlpsShowTrack.FindClip(director);
            sequence = AlpsShowTrack.FindSequence(director);
            if (clip == null || sequence == null)
            {
                return false;
            }

            seconds = AlpsShowTrack.SequenceSeconds(director, clip);
            return true;
        }

        private static void Update()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Stop();
                return;
            }

            AlpsSequence sequence;
            double seconds;
            var playing = PlayingShow(out sequence, out seconds);
            if (!playing && _localPlaying && _localSequence != null && EditorApplication.timeSinceStartup - _localStamp < 0.25)
            {
                sequence = _localSequence;
                seconds = _localSeconds;
                playing = true;
            }

            Follow(playing ? sequence : null, seconds);
        }

        /// <summary>
        /// Brings the audio to <paramref name="sequence"/> at <paramref name="seconds"/>: playing
        /// from there at its volume, or stopped for no sequence, no audio, or a time outside it.
        /// </summary>
        public static void Follow(AlpsSequence sequence, double seconds)
        {
            var clip = sequence != null ? sequence.referenceAudio : null;
            if (clip == null || seconds < 0.0 || seconds >= clip.length)
            {
                if (_source != null && _source.isPlaying)
                {
                    _source.Stop();
                }

                return;
            }

            var source = EnsureSource();
            source.volume = Mathf.Clamp01(sequence.referenceVolume);
            if (source.clip != clip)
            {
                source.Stop();
                source.clip = clip;
            }

            if (!source.isPlaying)
            {
                source.time = (float)seconds;
                source.Play();
                return;
            }

            if (Math.Abs(source.time - seconds) > DriftLimit)
            {
                source.time = (float)seconds;
            }
        }

        public static void Stop()
        {
            if (_source != null)
            {
                _source.Stop();
            }

            _localPlaying = false;
        }

        /// <summary>One click of the metronome: higher on the first beat of a bar.</summary>
        public static void Click(bool accent)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            EnsureSource();
            if (_tick == null)
            {
                _tick = Beep(TickName, 1000f);
                _accent = Beep(AccentName, 1500f);
            }

            _clicks.PlayOneShot(accent ? _accent : _tick, 1f);
        }

        /// <summary>A short sine that dies away: the metronome's click.</summary>
        internal static AudioClip Beep(string name, float frequency)
        {
            const int rate = 44100;
            const float seconds = 0.06f;
            var count = Mathf.RoundToInt(rate * seconds);
            var samples = new float[count];
            for (var i = 0; i < count; i++)
            {
                var t = i / (float)rate;
                samples[i] = Mathf.Sin(2f * Mathf.PI * frequency * t) * 0.35f * Mathf.Exp(-t * 90f);
            }

            var clip = AudioClip.Create(name, count, 1, rate, false);
            clip.SetData(samples, 0);
            clip.hideFlags = HideFlags.HideAndDontSave;
            return clip;
        }

        private static AudioSource EnsureSource()
        {
            if (_host == null)
            {
                DestroyLeftovers();
                _host = EditorUtility.CreateGameObjectWithHideFlags(ObjectName, HideFlags.HideAndDontSave);
                _source = _host.AddComponent<AudioSource>();
                _clicks = _host.AddComponent<AudioSource>();
                foreach (var source in new[] { _source, _clicks })
                {
                    source.playOnAwake = false;
                    source.loop = false;
                    source.spatialBlend = 0f;
                    source.bypassListenerEffects = true;
                    source.bypassReverbZones = true;
                    source.ignoreListenerPause = true;
                }
            }

            return _source;
        }

        private const string TickName = "ALPS Metronome Tick";
        private const string AccentName = "ALPS Metronome Accent";

        /// <summary>
        /// The hidden object and the metronome's clicks an editor session before a domain reload
        /// made, which the reload left behind: what is hidden and never saved outlives the
        /// scripts that made it.
        /// </summary>
        internal static void DestroyLeftovers()
        {
            foreach (var source in Resources.FindObjectsOfTypeAll<AudioSource>())
            {
                if (source != null && source.gameObject.name == ObjectName && (source.gameObject.hideFlags & HideFlags.DontSave) != 0
                    && source.gameObject != _host)
                {
                    UnityEngine.Object.DestroyImmediate(source.gameObject);
                }
            }

            foreach (var clip in Resources.FindObjectsOfTypeAll<AudioClip>())
            {
                if (clip != null && (clip.name == TickName || clip.name == AccentName) && (clip.hideFlags & HideFlags.DontSave) != 0
                    && clip != _tick && clip != _accent && !EditorUtility.IsPersistent(clip))
                {
                    UnityEngine.Object.DestroyImmediate(clip);
                }
            }
        }

        /// <summary>Before a domain reload and on quitting: the hidden object and the clicks go, so nothing is left behind.</summary>
        internal static void Shutdown()
        {
            Stop();
            if (_host != null)
            {
                UnityEngine.Object.DestroyImmediate(_host);
            }

            foreach (var clip in new[] { _tick, _accent })
            {
                if (clip != null)
                {
                    UnityEngine.Object.DestroyImmediate(clip);
                }
            }

            _host = null;
            _source = null;
            _clicks = null;
            _tick = null;
            _accent = null;
        }
    }

    /// <summary>When the metronome clicks: on every beat the playhead crosses while it plays forward, the first beat of a bar louder.</summary>
    public static class AlpsMetronome
    {
        /// <summary>
        /// Whether going from <paramref name="previous"/> to <paramref name="current"/> (beats)
        /// crosses a beat, and which: the last one crossed. Nothing is crossed going back, from
        /// no previous beat (NaN, as when playback starts), or by a jump of more than a beat,
        /// which is a seek.
        /// </summary>
        public static bool Crossed(double previous, double current, out int beat)
        {
            beat = 0;
            if (double.IsNaN(previous) || double.IsNaN(current) || current <= previous || current - previous > 1.0)
            {
                return false;
            }

            var before = Math.Floor(previous + 1e-9);
            var after = Math.Floor(current + 1e-9);
            if (after <= before)
            {
                return false;
            }

            beat = (int)after;
            return true;
        }

        /// <summary>Whether <paramref name="beat"/> starts a bar, the accented click.</summary>
        public static bool IsBar(int beat)
        {
            return ((beat % AlpsTempoMap.BeatsPerBar) + AlpsTempoMap.BeatsPerBar) % AlpsTempoMap.BeatsPerBar == 0;
        }
    }
}
