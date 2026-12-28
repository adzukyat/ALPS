using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// Plays a director's ALPS show on the scene fixtures while the timeline is evaluated
    /// outside VRChat, which is editor preview and play mode without an applied show.
    ///
    /// The show track's sequence compiles into one <see cref="AlpsCompiledShow"/> and is
    /// evaluated on the GPU into VRSL's DMX grid, by the same shaders and passes the Udon player
    /// uses. Fixture state from before the preview is captured once and restored when the graph
    /// goes away. The preview holds no users, so a head set to track one keeps the pose the
    /// tracks above it give it.
    ///
    /// An edit only marks the show dirty (<see cref="MarkDirty"/>); it is compiled again the
    /// next time a frame is evaluated, so many edits between two frames cost one compile. A
    /// compile that keeps the same fixtures only uploads the new show data, keeping the
    /// materials, the targets and the fixtures' DMX setup.
    ///
    /// Timeline rebuilds the graph on most edits of the Timeline, mostly of its other tracks,
    /// and the old graph goes before the new one starts. The old one puts the fixtures back
    /// (<see cref="Release"/>), which only builds their property blocks again, and the new one
    /// keeps the compile, the GPU objects and the uploaded data when what the show is compiled
    /// from did not change (<see cref="GraphRebuilt"/>), so it only sets the fixtures up again.
    /// </summary>
    public static class AlpsPreviewDriver
    {
        private sealed class State
        {
            public int users;
            public int revision = -1;
            public bool stale = true;
            /// <summary>The graph was rebuilt since the last compile, which is kept if <see cref="inputs"/> still hold.</summary>
            public bool recheck;
            /// <summary>Whether <see cref="gpuFixtures"/> are set up for this preview now, which <see cref="Release"/> undoes.</summary>
            public bool configured;
            /// <summary>What the compile was made from.</summary>
            public Inputs inputs;
            public ulong lastFrameId = ulong.MaxValue;
            public float lastTime = float.NaN;
            public AlpsCompiledShow show;
            public float[] defaults = new float[0];
            /// <summary>The fixtures the GPU objects were set up for, and their rows and DMX info.</summary>
            public readonly List<AlpsFixture> gpuFixtures = new List<AlpsFixture>();
            public int[] rows = new int[0];
            public float[] info = new float[0];
            /// <summary>Whether the last frame hid a projection, so an edit that clears every switch shows them again.</summary>
            public bool projectionSwitched;
            public readonly Dictionary<AlpsFixture, float[]> captured = new Dictionary<AlpsFixture, float[]>();
            /// <summary>The fixtures of the last show that did not fit VRSL's grid, which was warned about once.</summary>
            public readonly List<AlpsFixture> warnedNotFitting = new List<AlpsFixture>();

            public Texture2D gpuData;
            public Material gpuFramesMaterial;
            public Material gpuGridMaterial;
            public RenderTexture gpuFrames;
            public RenderTexture gpuFramesPrevious;
            public RenderTexture gpuGrid;
            public RenderTexture gpuSpin;
            public Material gpuPenlightMaterial;
            public RenderTexture gpuPenlight;
        }

        /// <summary>
        /// What a compile reads besides the fixtures' own settings: the Timeline's show track,
        /// its clip and sequence, and each sequence track's target and fixtures, as the director
        /// resolves them. An edit of the sequence marks the preview dirty (<see cref="MarkDirty"/>,
        /// which an undo does through the clip's OnValidate), so the sequence is told by its
        /// object and its sizes, not compared field by field, which on a large show costs as
        /// much as compiling it.
        /// </summary>
        private sealed class Inputs
        {
            private Object _timeline;
            private Object _track;
            private Object _asset;
            private AlpsSequence _sequence;
            private double _clipStart;
            private bool _muted;
            private int _showTracks;
            private int _oldTracks;
            private bool _extraClips;
            private int _notes;
            private int _tracks;
            private int _groups;
            private int _tempoChanges;
            private float _bpm;
            private float _firstBeat;

            /// <summary>Each sequence track's target, then its fixtures.</summary>
            private readonly List<Object> _targets = new List<Object>();

            public static Inputs Read(PlayableDirector director)
            {
                var inputs = new Inputs();
                var timeline = director != null ? director.playableAsset as TimelineAsset : null;
                inputs._timeline = timeline;
                if (timeline == null)
                {
                    return inputs;
                }

                var showTracks = AlpsShowTrack.FindAll(timeline);
                inputs._showTracks = showTracks.Count;
                inputs._oldTracks = AlpsShowCompiler.CollectTracks(timeline).Count;
                var track = showTracks.Count > 0 ? showTracks[0] : null;
                inputs._track = track;
                if (track == null)
                {
                    return inputs;
                }

                var clip = track.ShowClip;
                var asset = clip != null ? clip.asset as AlpsShowClip : null;
                inputs._asset = asset;
                inputs._extraClips = track.HasExtraClips;
                inputs._muted = AlpsShowCompiler.IsMuted(track);
                inputs._clipStart = clip != null ? clip.start : 0.0;
                var sequence = asset != null ? asset.sequence : null;
                inputs._sequence = sequence;
                if (sequence == null)
                {
                    return inputs;
                }

                inputs._notes = sequence.notes != null ? sequence.notes.Count : -1;
                inputs._tracks = sequence.tracks != null ? sequence.tracks.Count : -1;
                inputs._groups = sequence.groups != null ? sequence.groups.Count : -1;
                inputs._tempoChanges = sequence.tempoChanges != null ? sequence.tempoChanges.Count : -1;
                inputs._bpm = sequence.bpm;
                inputs._firstBeat = sequence.firstBeatSeconds;
                if (sequence.tracks != null)
                {
                    var fixtures = new List<AlpsFixture>();
                    foreach (var sequenceTrack in sequence.tracks)
                    {
                        var target = AlpsShowTrack.ResolveTarget(director, sequenceTrack);
                        inputs._targets.Add(target);
                        if (target != null)
                        {
                            fixtures.Clear();
                            target.CollectFixtures(fixtures);
                            foreach (var fixture in fixtures)
                            {
                                inputs._targets.Add(fixture);
                            }
                        }
                    }
                }

                return inputs;
            }

            public bool SameAs(Inputs other)
            {
                if (other == null || _timeline != other._timeline || _track != other._track || _asset != other._asset
                    || !ReferenceEquals(_sequence, other._sequence) || _clipStart != other._clipStart || _muted != other._muted
                    || _showTracks != other._showTracks || _oldTracks != other._oldTracks || _extraClips != other._extraClips
                    || _notes != other._notes || _tracks != other._tracks || _groups != other._groups
                    || _tempoChanges != other._tempoChanges || _bpm != other._bpm || _firstBeat != other._firstBeat
                    || _targets.Count != other._targets.Count)
                {
                    return false;
                }

                for (var i = 0; i < _targets.Count; i++)
                {
                    if (_targets[i] != other._targets[i])
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        private static readonly Dictionary<PlayableDirector, State> States = new Dictionary<PlayableDirector, State>();

        /// <summary>Bumped by every edit, so compiled shows know to rebuild.</summary>
        public static int Revision { get; private set; }

        /// <summary>
        /// How long the last compile and upload of a show took, in seconds. An edit still under
        /// way (a drag) previews no more often than this allows, so a large show stays smooth to drag.
        /// </summary>
        public static double LastCompileSeconds { get; private set; }

        public const string GpuFramesShader = "Hidden/ALPS/Frames";
        public const string GpuGridShader = "Hidden/ALPS/DMX Grid";

        /// <summary>
        /// Says that something a show is compiled from changed: a sequence, a target, a fixture
        /// or a container. Every preview compiles again the next time it evaluates a frame, so
        /// calling this many times a second, as a drag does, costs one compile per frame.
        /// </summary>
        public static void MarkDirty()
        {
            Revision++;
        }

        /// <summary>Compiles <paramref name="director"/>'s show again the next time it evaluates a frame.</summary>
        public static void Invalidate(PlayableDirector director)
        {
            if (director != null && States.TryGetValue(director, out var state))
            {
                state.stale = true;
            }
        }

        /// <summary>
        /// Says that Timeline rebuilt <paramref name="director"/>'s graph, which it does on most
        /// edits of the Timeline. The next frame compares what the show is compiled from with
        /// what the last compile read, and compiles again only when it changed.
        /// </summary>
        public static void GraphRebuilt(PlayableDirector director)
        {
            if (director != null && States.TryGetValue(director, out var state))
            {
                state.recheck = true;
            }
        }

        public static void Retain(PlayableDirector director)
        {
            if (director == null)
            {
                return;
            }

            PurgeDestroyedDirectors();
            if (!States.TryGetValue(director, out var state))
            {
                state = new State();
                States.Add(director, state);
            }

            state.users++;
        }

        public static void Release(PlayableDirector director)
        {
            // A closing scene destroys the director before its graph, so a destroyed key still counts.
            if (ReferenceEquals(director, null) || !States.TryGetValue(director, out var state))
            {
                return;
            }

            state.users--;
            if (state.users > 0)
            {
                return;
            }

            // Timeline rebuilds the graph on most edits, and the old graph may go away before or
            // after the new one starts. The captured defaults stay, and so do the compile and
            // the GPU objects, which a rebuilt graph that plays the same show keeps. Only the
            // end of a preview session forgets the defaults.
            state.users = 0;
            state.recheck = true;
            foreach (var pair in state.captured)
            {
                // A fixture another preview still drives stays as that preview set it up.
                if (pair.Key != null && !DrivenElsewhere(state, pair.Key))
                {
                    pair.Key.RestoreAuthored(pair.Value, 0);
                }
            }

            // The fixtures are out of DMX mode now, so the next graph sets them up again even
            // when it plays the same ones.
            state.configured = false;
        }

        /// <summary>
        /// The Timeline window stopped previewing and reverted the fixture properties it
        /// gathered. Visuals are refreshed and defaults are captured again next time.
        /// </summary>
        public static void EndPreviewSession()
        {
            PurgeDestroyedDirectors();
            foreach (var state in States.Values)
            {
                foreach (var fixture in state.captured.Keys)
                {
                    if (fixture != null)
                    {
                        fixture.RefreshAfterPreview();
                    }
                }

                state.captured.Clear();
                state.gpuFixtures.Clear();
                state.configured = false;
                state.stale = true;
                state.lastFrameId = ulong.MaxValue;
            }
        }

        /// <summary>The compiled show a director is previewing, compiling it if needed.</summary>
        public static AlpsCompiledShow GetShow(PlayableDirector director)
        {
            return director != null && States.TryGetValue(director, out var state) ? EnsureCompiled(director, state) : null;
        }

        /// <summary>
        /// Draws <paramref name="director"/>'s show at <paramref name="time"/>, in sequence
        /// seconds (the director's time minus the show clip's start), once per frame.
        /// </summary>
        public static void Evaluate(PlayableDirector director, float time, ulong frameId)
        {
            if (director == null || !States.TryGetValue(director, out var state))
            {
                return;
            }

            // Nothing else notices a penlight area that was moved or reshaped.
            if (state.show != null && !state.stale && state.show.penlightAreas.Count > 0 && AlpsPenlight.Moved(state.show))
            {
                state.stale = true;
            }

            // A frame already drawn at this time is not drawn again.
            if (state.lastFrameId == frameId && Mathf.Approximately(state.lastTime, time) && !state.stale && !state.recheck
                && state.configured && state.revision == Revision)
            {
                return;
            }

            state.lastFrameId = frameId;
            state.lastTime = time;

            EnsureCompiled(director, state);
            if (state.gpuData == null)
            {
                return;
            }

            // Another director's preview may have taken VRSL's grid since, so it is handed back each time.
            state.gpuFramesMaterial.SetFloat("_AlpsTime", time);
            AlpsShowPlayer.BindGrid(state.gpuGrid, state.gpuSpin);
            AlpsShowPlayer.RenderPasses(state.gpuData, state.gpuFramesMaterial, state.gpuGridMaterial, state.gpuFrames, state.gpuGrid, state.gpuSpin);
            if (state.gpuPenlightMaterial != null)
            {
                AlpsShowPlayer.BindPenlight(state.gpuPenlight);
                AlpsShowPlayer.RenderPenlight(state.gpuFrames, state.gpuPenlightMaterial, state.gpuPenlight);
            }

            // The next frame carries pan and tilt on from this one.
            Graphics.CopyTexture(state.gpuFrames, state.gpuFramesPrevious);

            ApplyProjection(state, time);
        }

        /// <summary>
        /// Shows or hides each fixture's projection, which VRSL cannot take from the grid. A
        /// show without a gobo that hides it leaves the renderers alone.
        /// </summary>
        private static void ApplyProjection(State state, float time)
        {
            var show = state.show;
            var switches = AlpsProjection.AnyOff(show);
            if (!switches && !state.projectionSwitched)
            {
                return;
            }

            state.projectionSwitched = switches;
            for (var i = 0; i < show.fixtures.Count; i++)
            {
                var fixture = show.fixtures[i];
                if (fixture != null)
                {
                    fixture.SetPreviewProjection(!switches || AlpsProjection.IsLit(show, i, time));
                }
            }
        }

        /// <summary>The penlight texture a director's preview last drew, for tests and debugging.</summary>
        public static RenderTexture GetPenlight(PlayableDirector director)
        {
            return director != null && States.TryGetValue(director, out var state) ? state.gpuPenlight : null;
        }

        /// <summary>The frames target a director's preview last drew, for tests and debugging.</summary>
        public static RenderTexture GetFrames(PlayableDirector director)
        {
            return director != null && States.TryGetValue(director, out var state) ? state.gpuFrames : null;
        }

        /// <summary>The DMX grid a director's preview last drew, for tests and debugging.</summary>
        public static RenderTexture GetGrid(PlayableDirector director)
        {
            return director != null && States.TryGetValue(director, out var state) ? state.gpuGrid : null;
        }

        private static void PurgeDestroyedDirectors()
        {
            List<PlayableDirector> destroyed = null;
            foreach (var director in States.Keys)
            {
                if (director == null)
                {
                    if (destroyed == null)
                    {
                        destroyed = new List<PlayableDirector>();
                    }

                    destroyed.Add(director);
                }
            }

            if (destroyed != null)
            {
                foreach (var director in destroyed)
                {
                    // Its graph released the fixtures already; the GPU objects kept for a
                    // rebuilt graph have no graph left to use them.
                    ReleaseGpu(States[director]);
                    States.Remove(director);
                }
            }
        }

        /// <summary>Whether a preview other than <paramref name="state"/> that is playing drives <paramref name="fixture"/>.</summary>
        private static bool DrivenElsewhere(State state, AlpsFixture fixture)
        {
            foreach (var other in States.Values)
            {
                if (other != state && other.users > 0 && other.configured && other.gpuFixtures.Contains(fixture))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The default another preview captured for <paramref name="fixture"/>, or null. While a
        /// preview drives a fixture it holds the DMX setup, not the authored look, so a second
        /// preview of the same fixture takes the first one's capture.
        /// </summary>
        private static float[] CapturedElsewhere(State state, AlpsFixture fixture)
        {
            foreach (var other in States.Values)
            {
                if (other != state && other.captured.TryGetValue(fixture, out var captured))
                {
                    return captured;
                }
            }

            return null;
        }

        private static AlpsCompiledShow EnsureCompiled(PlayableDirector director, State state)
        {
            // A rebuilt graph keeps the compile when what it was made from did not change.
            if (state.recheck && state.show != null && !state.stale && state.revision == Revision)
            {
                state.stale = !Inputs.Read(director).SameAs(state.inputs);
            }

            state.recheck = false;
            if (state.show != null && !state.stale && state.revision == Revision)
            {
                // A graph that went away put the fixtures back, and the new one sets them up again.
                if (!state.configured && state.users > 0 && state.gpuData != null)
                {
                    ConfigureFixtures(state);
                }

                return state.show;
            }

            var started = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                return Compile(director, state);
            }
            finally
            {
                LastCompileSeconds = started.Elapsed.TotalSeconds;
            }
        }

        private static AlpsCompiledShow Compile(PlayableDirector director, State state)
        {
            state.inputs = Inputs.Read(director);
            state.show = AlpsShowCompiler.Compile(director);
            state.stale = false;
            state.revision = Revision;

            var stride = AlpsShowLayout.FrameStride;
            state.defaults = new float[state.show.fixtures.Count * stride];
            for (var i = 0; i < state.show.fixtures.Count; i++)
            {
                var fixture = state.show.fixtures[i];
                if (fixture == null)
                {
                    AlpsShowPlayer.WriteNeutralFrame(state.defaults, i * stride);
                    continue;
                }

                // Capture only the first time a fixture is seen, before the preview has written to it.
                if (!state.captured.TryGetValue(fixture, out var captured))
                {
                    var elsewhere = CapturedElsewhere(state, fixture);
                    if (elsewhere != null)
                    {
                        captured = (float[])elsewhere.Clone();
                    }
                    else
                    {
                        captured = new float[stride];
                        fixture.CaptureDefault(captured, 0);
                    }

                    state.captured.Add(fixture, captured);
                }

                System.Array.Copy(captured, 0, state.defaults, i * stride, stride);
            }

            // The same fixtures keep their DMX setup, materials and targets, so an edit only
            // uploads the show data again.
            if (state.gpuData != null && SameFixtures(state.gpuFixtures, state.show.fixtures))
            {
                if (!state.configured && state.users > 0)
                {
                    ConfigureFixtures(state);
                }

                UploadShowData(state);
                return state.show;
            }

            // Fixtures the show no longer drives (a track that took another target, a fixture
            // moved out of a container) go back to how they were, or they would go on reading
            // the rows the show now hands to others.
            List<AlpsFixture> dropped = null;
            var driven = new HashSet<AlpsFixture>(state.show.fixtures);
            foreach (var fixture in state.captured.Keys)
            {
                if (!driven.Contains(fixture))
                {
                    if (dropped == null)
                    {
                        dropped = new List<AlpsFixture>();
                    }

                    dropped.Add(fixture);
                }
            }

            if (dropped != null)
            {
                foreach (var fixture in dropped)
                {
                    if (fixture != null && !DrivenElsewhere(state, fixture))
                    {
                        fixture.RestoreAuthored(state.captured[fixture], 0);
                    }

                    state.captured.Remove(fixture);
                }
            }

            // An edit compiles the show again, and the heads stay where they were if the
            // fixture count did not change.
            var previous = state.gpuFramesPrevious;
            state.gpuFramesPrevious = null;
            ReleaseGpu(state);
            SetUpGpu(state);
            if (previous != null && state.gpuFramesPrevious != null && previous.height == state.gpuFramesPrevious.height)
            {
                Graphics.CopyTexture(previous, state.gpuFramesPrevious);
            }

            DestroyGpuObject(previous);
            return state.show;
        }

        private static bool SameFixtures(List<AlpsFixture> a, List<AlpsFixture> b)
        {
            if (a.Count != b.Count)
            {
                return false;
            }

            for (var i = 0; i < a.Count; i++)
            {
                if (a[i] != b[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static float[] PackShowData(State state)
        {
            var show = state.show;
            var count = show.fixtures.Count;
            return AlpsShowPlayer.PackShowData(
                show.notes, show.effects, show.tempo, show.colors, show.gobos, show.positions,
                show.bucketStart, show.bucketNotes, show.bucketBeats, show.bucketOrigin, show.groupCount, show.groupIndex,
                count, state.defaults, state.info, state.rows, new float[count * AlpsShowPlayer.GpuAimStride], show.penlight);
        }

        /// <summary>Writes the show data into the texture the materials read, resizing it if it has to.</summary>
        private static void UploadShowData(State state)
        {
            var data = PackShowData(state);
            var height = Mathf.Max(1, data.Length / AlpsShowPlayer.GpuDataWidth);
            if (state.gpuData.height != height)
            {
                state.gpuData.Reinitialize(AlpsShowPlayer.GpuDataWidth, height);
            }

            // The texture holds one float per texel, so the data goes in as it is, without a
            // colour per texel made for it, which on a large show took longer than the compile.
            var texels = state.gpuData.width * state.gpuData.height;
            if (data.Length != texels)
            {
                System.Array.Resize(ref data, texels);
            }

            state.gpuData.SetPixelData(data, 0);
            state.gpuData.Apply(false);
        }

        private static void SetUpGpu(State state)
        {
            var show = state.show;
            var count = show.fixtures.Count;
            if (count == 0)
            {
                return;
            }

            // Only the fixtures that read VRSL's grid take a row of it, in their own order,
            // since the preview plays one director. The segments of a multi light bar share
            // the rows of their bar, which stay in one band of the grid.
            var rows = new int[count];
            var owned = new Dictionary<Object, int>();
            var next = 0;
            var dmxCount = 0;
            var fits = true;
            for (var i = 0; i < count; i++)
            {
                var fixture = show.fixtures[i];
                if (fixture != null && !fixture.UsesDmxRow)
                {
                    rows[i] = -1;
                    continue;
                }

                var owner = fixture != null ? fixture.DmxOwner : null;
                if (owner == null || !owned.TryGetValue(owner, out var row))
                {
                    var size = fixture != null ? Mathf.Max(1, fixture.DmxRowCount) : 1;
                    row = AlpsShowPlayer.FitDmxRows(next, size);
                    fits &= row < AlpsShowPlayer.GpuDmxRowSpan;
                    next = row + size;
                    dmxCount += size;
                    if (owner != null)
                    {
                        owned.Add(owner, row);
                    }
                }

                rows[i] = row;
            }

            if (!fits)
            {
                // Every edit compiles again, so the warning is given once for these fixtures.
                if (!SameFixtures(state.warnedNotFitting, show.fixtures))
                {
                    state.warnedNotFitting.Clear();
                    state.warnedNotFitting.AddRange(show.fixtures);
                    Debug.LogWarning($"[ALPS] A show's fixtures take {AlpsShowPlayer.GpuMaxFixtures} rows of VRSL's DMX grid at most, in three bands that each hold whole multi light bars. This one's take {dmxCount}. It is not previewed.");
                }

                return;
            }

            state.warnedNotFitting.Clear();

            var framesShader = Shader.Find(GpuFramesShader);
            var gridShader = Shader.Find(GpuGridShader);
            if (framesShader == null || gridShader == null || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                Debug.LogWarning("[ALPS] The show shaders are missing or there is no graphics device. The show is not previewed.");
                return;
            }

            state.rows = rows;
            state.gpuFixtures.Clear();
            state.gpuFixtures.AddRange(show.fixtures);
            ConfigureFixtures(state);
            state.gpuData = AlpsShowPlayer.CreateShowTexture(PackShowData(state));
            state.gpuData.hideFlags = HideFlags.HideAndDontSave;
            state.gpuFramesMaterial = new Material(framesShader) { hideFlags = HideFlags.HideAndDontSave };
            state.gpuGridMaterial = new Material(gridShader) { hideFlags = HideFlags.HideAndDontSave };
            state.gpuFrames = CreateGpuTarget("ALPS Frames", AlpsShowPlayer.GpuFrameTexels, count);
            state.gpuFramesPrevious = CreateGpuTarget("ALPS Frames Previous", AlpsShowPlayer.GpuFrameTexels, count);
            state.gpuGrid = CreateGpuTarget("ALPS DMX Grid", AlpsShowPlayer.GpuGridWidth, AlpsShowPlayer.GpuGridHeight);
            state.gpuSpin = CreateGpuTarget("ALPS DMX Spin", AlpsShowPlayer.GpuGridWidth, AlpsShowPlayer.GpuGridHeight);
            state.gpuFramesMaterial.SetTexture("_AlpsData", state.gpuData);
            state.gpuFramesMaterial.SetTexture("_AlpsPrevFrames", state.gpuFramesPrevious);
            state.gpuFramesMaterial.SetFloat("_AlpsFrameRows", state.gpuFrames.height);
            state.gpuFramesMaterial.SetFloat("_AlpsShowToken", 1f);
            state.gpuGridMaterial.SetTexture("_AlpsData", state.gpuData);

            var penlightShader = Shader.Find(AlpsPenlight.GridShader);
            if (penlightShader != null)
            {
                state.gpuPenlightMaterial = new Material(penlightShader) { hideFlags = HideFlags.HideAndDontSave };
                state.gpuPenlightMaterial.SetTexture("_AlpsData", state.gpuData);
                state.gpuPenlight = CreateGpuTarget("ALPS Penlight", AlpsShowPlayer.GpuPenlightWidth, AlpsShowPlayer.GpuMaxPenlightAreas);
            }
        }

        /// <summary>
        /// Sets <see cref="State.gpuFixtures"/> up on their rows and reads what the GPU needs to
        /// know about them into <see cref="State.info"/>, uploading it again when it changed.
        /// </summary>
        private static void ConfigureFixtures(State state)
        {
            var fixtures = state.gpuFixtures;
            var count = fixtures.Count;
            var info = new float[count * AlpsShowPlayer.GpuFixtureInfoStride];
            for (var i = 0; i < count; i++)
            {
                var fixture = fixtures[i];
                if (fixture != null)
                {
                    fixture.ConfigureGpu(state.rows[i], state.defaults, i * AlpsShowLayout.FrameStride, info, i * AlpsShowPlayer.GpuFixtureInfoStride);
                }
                else
                {
                    AlpsShowPlayer.WriteNeutralDmxInfo(info, i * AlpsShowPlayer.GpuFixtureInfoStride);
                }
            }

            state.configured = true;
            var changed = !SameValues(state.info, info);
            state.info = info;
            if (changed && state.gpuData != null)
            {
                UploadShowData(state);
            }
        }

        private static bool SameValues(float[] a, float[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
            {
                return false;
            }

            for (var i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>A float target read texel by texel, as the GPU evaluator and VRSL read it.</summary>
        public static RenderTexture CreateGpuTarget(string name, int width, int height)
        {
            var target = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
            {
                name = name,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false,
                hideFlags = HideFlags.HideAndDontSave,
            };
            target.Create();
            return target;
        }

        private static void ReleaseGpu(State state)
        {
            DestroyGpuObject(state.gpuData);
            DestroyGpuObject(state.gpuFramesMaterial);
            DestroyGpuObject(state.gpuGridMaterial);
            DestroyGpuObject(state.gpuFrames);
            DestroyGpuObject(state.gpuFramesPrevious);
            DestroyGpuObject(state.gpuGrid);
            DestroyGpuObject(state.gpuSpin);
            DestroyGpuObject(state.gpuPenlightMaterial);
            DestroyGpuObject(state.gpuPenlight);
            state.gpuData = null;
            state.gpuFramesMaterial = null;
            state.gpuGridMaterial = null;
            state.gpuFrames = null;
            state.gpuFramesPrevious = null;
            state.gpuGrid = null;
            state.gpuSpin = null;
            state.gpuPenlightMaterial = null;
            state.gpuPenlight = null;
            state.gpuFixtures.Clear();
            state.configured = false;
        }

        private static void DestroyGpuObject(Object target)
        {
            if (target != null)
            {
                // A blit leaves its target active, and releasing the active target warns.
                if (RenderTexture.active == target)
                {
                    RenderTexture.active = null;
                }

                Object.DestroyImmediate(target);
            }
        }
    }
}
