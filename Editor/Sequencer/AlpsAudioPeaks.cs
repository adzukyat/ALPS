using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// The loudest and quietest sample of an audio clip over every stretch of it, kept at a few
    /// resolutions so a waveform of any zoom reads only what lies under each pixel.
    /// The finest level holds one pair per <see cref="BlockFrames"/> frames, every coarser one
    /// four blocks of the level below.
    /// </summary>
    public sealed class AlpsAudioPeaks
    {
        public const int BlockFrames = 64;
        private const int Fan = 4;

        private readonly List<float[]> _levels = new List<float[]>();
        private readonly double _baseFrames;

        /// <summary>Frames per second of the clip.</summary>
        public readonly int frequency;

        /// <summary>How many frames (samples per channel) the clip has.</summary>
        public readonly int frames;

        /// <summary>Whether these come from the editor's preview of the clip, which holds far fewer points than the clip has samples.</summary>
        public readonly bool coarse;

        private AlpsAudioPeaks(float[] baseLevel, double baseFrames, int frequency, int frames, bool coarse)
        {
            _baseFrames = baseFrames;
            this.frequency = Math.Max(1, frequency);
            this.frames = Math.Max(0, frames);
            this.coarse = coarse;
            _levels.Add(baseLevel);
            while (_levels[_levels.Count - 1].Length / 2 > 1)
            {
                var below = _levels[_levels.Count - 1];
                var count = (below.Length / 2 + Fan - 1) / Fan;
                var level = new float[count * 2];
                for (var i = 0; i < count; i++)
                {
                    var max = float.NegativeInfinity;
                    var min = float.PositiveInfinity;
                    for (var j = i * Fan; j < Math.Min(below.Length / 2, (i + 1) * Fan); j++)
                    {
                        max = Math.Max(max, below[2 * j]);
                        min = Math.Min(min, below[2 * j + 1]);
                    }

                    level[2 * i] = max;
                    level[2 * i + 1] = min;
                }

                _levels.Add(level);
            }
        }

        /// <summary>The clip's length in seconds.</summary>
        public double Seconds => frames / (double)frequency;

        /// <summary>How many pairs the finest level holds.</summary>
        public int Points => _levels[0].Length / 2;

        /// <summary>
        /// The loudest and quietest sample, over all channels, from <paramref name="from"/> to
        /// <paramref name="to"/> seconds of the clip. False where that lies outside it.
        /// </summary>
        public bool Range(double from, double to, out float min, out float max)
        {
            min = 0f;
            max = 0f;
            if (frames == 0 || to <= 0.0 || from >= Seconds)
            {
                return false;
            }

            var first = Math.Max(0.0, from * frequency);
            var last = Math.Min(frames, to * frequency);
            var level = 0;
            var size = _baseFrames;
            while (level + 1 < _levels.Count && (last - first) >= size * Fan * 2.0)
            {
                level++;
                size *= Fan;
            }

            var data = _levels[level];
            var count = data.Length / 2;
            var a = (int)Math.Floor(first / size);
            var b = (int)Math.Ceiling(last / size);
            a = Math.Max(0, Math.Min(count - 1, a));
            b = Math.Max(a + 1, Math.Min(count, b));
            max = float.NegativeInfinity;
            min = float.PositiveInfinity;
            for (var i = a; i < b; i++)
            {
                max = Math.Max(max, data[2 * i]);
                min = Math.Min(min, data[2 * i + 1]);
            }

            return true;
        }

        /// <summary>Peaks of interleaved samples, as <see cref="AudioClip.GetData"/> gives them.</summary>
        public static AlpsAudioPeaks FromSamples(float[] samples, int channels, int frequency)
        {
            var builder = new Builder(channels);
            builder.Add(samples, samples.Length / Math.Max(1, channels));
            return builder.Finish(frequency);
        }

        /// <summary>
        /// Peaks of the editor's preview data of an imported clip: per point and channel the
        /// largest and then the smallest sample.
        /// </summary>
        public static AlpsAudioPeaks FromMinMax(float[] minMax, int channels, int frames, int frequency)
        {
            channels = Math.Max(1, channels);
            var points = minMax.Length / (2 * channels);
            if (points == 0)
            {
                return null;
            }

            var level = new float[points * 2];
            for (var i = 0; i < points; i++)
            {
                var max = float.NegativeInfinity;
                var min = float.PositiveInfinity;
                for (var c = 0; c < channels; c++)
                {
                    var at = (i * channels + c) * 2;
                    max = Math.Max(max, minMax[at]);
                    min = Math.Min(min, minMax[at + 1]);
                }

                level[2 * i] = max;
                level[2 * i + 1] = min;
            }

            return new AlpsAudioPeaks(level, frames / (double)points, frequency, frames, true);
        }

        /// <summary>Gathers samples a chunk at a time, so a long clip never sits in memory as one array.</summary>
        private sealed class Builder
        {
            private readonly int _channels;
            private readonly List<float> _level = new List<float>();
            private int _frames;
            private int _inBlock;
            private float _max = float.NegativeInfinity;
            private float _min = float.PositiveInfinity;

            public Builder(int channels)
            {
                _channels = Math.Max(1, channels);
            }

            public void Add(float[] samples, int frameCount)
            {
                for (var f = 0; f < frameCount; f++)
                {
                    for (var c = 0; c < _channels; c++)
                    {
                        var x = samples[f * _channels + c];
                        if (x > _max)
                        {
                            _max = x;
                        }

                        if (x < _min)
                        {
                            _min = x;
                        }
                    }

                    _frames++;
                    if (++_inBlock == BlockFrames)
                    {
                        Flush();
                    }
                }
            }

            private void Flush()
            {
                _level.Add(_max);
                _level.Add(_min);
                _inBlock = 0;
                _max = float.NegativeInfinity;
                _min = float.PositiveInfinity;
            }

            public AlpsAudioPeaks Finish(int frequency)
            {
                if (_inBlock > 0)
                {
                    Flush();
                }

                if (_level.Count == 0)
                {
                    _level.Add(0f);
                    _level.Add(0f);
                }

                return new AlpsAudioPeaks(_level.ToArray(), BlockFrames, frequency, _frames, false);
            }
        }

        // --- Reading a clip, whatever its import settings ---

        private sealed class Entry
        {
            public string signature;
            public AlpsAudioPeaks peaks;
            public UnityWebRequest request;
        }

        private static readonly Dictionary<int, Entry> Cache = new Dictionary<int, Entry>();
        private static MethodInfo _minMaxData;
        private static bool _minMaxReflected;
        private const int ChunkFrames = 1 << 16;

        /// <summary>Raised when a clip's peaks arrive after being read in the background.</summary>
        public static event Action Loaded;

        /// <summary>
        /// The peaks of <paramref name="clip"/>, or null while none can be had yet. A clip whose
        /// samples can be read here (decompressed on load, or made in code) is read at once; any
        /// other is first shown from the editor's preview data and decoded from its file in the
        /// background, after which <see cref="Loaded"/> is raised.
        /// </summary>
        public static AlpsAudioPeaks For(AudioClip clip)
        {
            if (clip == null)
            {
                return null;
            }

            var id = clip.GetInstanceID();
            var path = AssetDatabase.GetAssetPath(clip);
            var signature = clip.samples + "/" + clip.channels + "/" + clip.frequency + "/"
                            + (string.IsNullOrEmpty(path) ? string.Empty : AssetDatabase.GetAssetDependencyHash(path).ToString());
            if (Cache.TryGetValue(id, out var entry) && entry.signature == signature)
            {
                return entry.peaks;
            }

            // A decode still under way for what the clip was is let go; its own update sees it
            // is no longer the entry's and disposes of it there, before reading it again.
            if (entry != null)
            {
                entry.request = null;
            }

            entry = new Entry { signature = signature };
            Cache[id] = entry;
            entry.peaks = ReadNow(clip, path);
            if (entry.peaks == null || entry.peaks.coarse)
            {
                StartDecode(entry, clip, path);
            }

            return entry.peaks;
        }

        /// <summary>Forgets every clip read, as when the clips may have changed under the cache.</summary>
        public static void Clear()
        {
            foreach (var entry in Cache.Values)
            {
                entry.request = null;
            }

            Cache.Clear();
        }

        private static AlpsAudioPeaks ReadNow(AudioClip clip, string path)
        {
            // GetData works on a clip made in code and on one decompressed when it loads; on any
            // other it logs an error, so it is not asked.
            if (string.IsNullOrEmpty(path) || clip.loadType == AudioClipLoadType.DecompressOnLoad)
            {
                if (clip.loadState != AudioDataLoadState.Loaded)
                {
                    clip.LoadAudioData();
                }

                var peaks = clip.loadState == AudioDataLoadState.Loaded ? FromClip(clip) : null;
                if (peaks != null)
                {
                    return peaks;
                }
            }

            return string.IsNullOrEmpty(path) ? null : FromPreview(clip, path);
        }

        /// <summary>Reads a loaded clip's samples a chunk at a time. Null when the clip will not give them.</summary>
        internal static AlpsAudioPeaks FromClip(AudioClip clip)
        {
            var channels = Math.Max(1, clip.channels);
            var builder = new Builder(channels);
            var buffer = new float[Math.Min(ChunkFrames, Math.Max(1, clip.samples)) * channels];
            for (var offset = 0; offset < clip.samples; offset += ChunkFrames)
            {
                var count = Math.Min(ChunkFrames, clip.samples - offset);
                if (count * channels != buffer.Length)
                {
                    buffer = new float[count * channels];
                }

                if (!clip.GetData(buffer, offset))
                {
                    return null;
                }

                builder.Add(buffer, count);
            }

            return builder.Finish(clip.frequency);
        }

        /// <summary>The editor's own preview data of an imported clip (AudioUtil.GetMinMaxData, internal).</summary>
        private static AlpsAudioPeaks FromPreview(AudioClip clip, string path)
        {
            if (!_minMaxReflected)
            {
                _minMaxReflected = true;
                var util = typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil");
                _minMaxData = util?.GetMethod("GetMinMaxData", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null,
                    new[] { typeof(AudioImporter) }, null);
            }

            var importer = AssetImporter.GetAtPath(path) as AudioImporter;
            if (_minMaxData == null || importer == null)
            {
                return null;
            }

            try
            {
                var data = _minMaxData.Invoke(null, new object[] { importer }) as float[];
                return data != null && data.Length > 0 ? FromMinMax(data, clip.channels, clip.samples, clip.frequency) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static AudioType TypeOf(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".wav": return AudioType.WAV;
                case ".ogg": return AudioType.OGGVORBIS;
                case ".mp3": return AudioType.MPEG;
                case ".aif":
                case ".aiff": return AudioType.AIFF;
                default: return AudioType.UNKNOWN;
            }
        }

        /// <summary>Decodes the clip's file into a clip of its own in memory, whose samples can be read whatever the import settings.</summary>
        private static void StartDecode(Entry entry, AudioClip clip, string path)
        {
            if (string.IsNullOrEmpty(path) || TypeOf(path) == AudioType.UNKNOWN)
            {
                return;
            }

            // A package's assets are under Packages/, which is not where they are on disk.
            var full = Path.GetFullPath(FileUtil.GetPhysicalPath(path));
            if (!File.Exists(full))
            {
                return;
            }

            var request = UnityWebRequestMultimedia.GetAudioClip(new Uri(full).AbsoluteUri, TypeOf(path));
            if (request.downloadHandler is DownloadHandlerAudioClip handler)
            {
                handler.streamAudio = false;
                handler.compressed = false;
            }

            entry.request = request;
            request.SendWebRequest();
            var signature = entry.signature;
            void Poll()
            {
                // A decode given up on (the clip changed, the cache was cleared) goes first, so a
                // request disposed elsewhere is never read.
                if (entry.request != request || entry.signature != signature)
                {
                    EditorApplication.update -= Poll;
                    request.Dispose();
                    return;
                }

                if (!request.isDone)
                {
                    return;
                }

                EditorApplication.update -= Poll;

                entry.request = null;
                try
                {
                    if (request.result == UnityWebRequest.Result.Success)
                    {
                        var decoded = DownloadHandlerAudioClip.GetContent(request);
                        if (decoded != null)
                        {
                            decoded.hideFlags = HideFlags.HideAndDontSave;
                            var peaks = decoded.loadState == AudioDataLoadState.Loaded || decoded.LoadAudioData() ? FromClip(decoded) : null;
                            UnityEngine.Object.DestroyImmediate(decoded);
                            if (peaks != null)
                            {
                                entry.peaks = peaks;
                                Loaded?.Invoke();
                            }
                        }
                    }
                }
                finally
                {
                    request.Dispose();
                }
            }

            EditorApplication.update += Poll;
        }
    }
}
