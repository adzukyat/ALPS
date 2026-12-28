---
trigger: glob
globs: "**/Editor/Preview/**, **/Runtime/Timeline/AlpsPreviewDriver.cs, **/Runtime/Timeline/AlpsProjection.cs, **/Runtime/Timeline/AlpsShowTrack.cs, **/Runtime/Timeline/AlpsShowMixer.cs, **/Editor/Build/AlpsProjectionTracks.cs, **/Tests/**/AlpsPreview*Tests.cs"
description: Edit-mode Timeline preview (AlpsPreviewDriver, AlpsPreviewSessionWatcher), zero-dirty fixture restoration, graph rebuild caching, and CPU projection switch.
---

# Edit-Mode Preview & Projection Switch

## Preview Driver Lifecycle (`AlpsShowMixer` & `AlpsPreviewDriver`)

- `AlpsShowTrack.CreateTrackMixer` creates an `AlpsShowMixer`, which retains the director's preview when the graph starts, releases it when the playable is destroyed, and pushes every evaluated frame to the static `AlpsPreviewDriver` at `SequenceSeconds`.
- `AlpsPreviewDriver`:
  - Compiles once per director, puts fixtures into DMX mode on rows in their own order (`AlpsFixture.ConfigureGpu`), and renders the passes once per frame using its own materials and targets.
  - Copies `frames` into its own `framesPrevious` afterwards (preserved across recompiles while fixture count matches) so pan/tilt continuity holds.
  - Exposes `GetShow`, `GetFrames`, `GetGrid`, and `GetPenlight` for tests to inspect rendered outputs.
- **Coalesced recompilation**:
  - Edits call `AlpsPreviewDriver.MarkDirty()`, which only bumps a revision counter. Recompilation happens lazily on the next evaluated frame, coalescing multiple edits between frames into one compile.
  - If fixtures haven't changed, recompile only re-uploads the new show data texture.
- **Undo/Redo propagation**:
  - `AlpsShowClip.OnValidate` and `AlpsPreviewSessionWatcher` mark dirty on any undo/redo (whether the ALPS Timeline window is open or not).
  - The watcher immediately evaluates the director being previewed by Unity's Timeline window (`AlpsSequencerTransport.ShowUndo`) **if its preview is already on** (never enabling preview if it was off), because Timeline only rebuilds graphs when its window repaints — which it doesn't when covered by another tab.

## Guarding Timeline Preview Mode (`AlpsPreviewSessionWatcher`)

Unity's Timeline window exits preview mode (restoring lights and stopping playback) unexpectedly when:
1. Unlocked and unfocused (behind a tab or beside the working window) and `Selection` changes to anything that is neither a Timeline nor a GameObject — including the ALPS Timeline window's `AlpsSequencerSelection` object;
2. In a deferred `EditorApplication.delayCall` after an undo/redo that reverts its own selection record (which it merges into the current undo group when focusing a director);
3. Undoing the director itself tears down its graph after the undo.

**Mitigation (`Guard`)**:
- The watcher tracks the show director the Timeline window was previewing on the last editor update, and keeps its preview alive for a few updates across undo, redo, and selection changes that select the ALPS selection object.
- It checks immediately, after deferred `delayCall`s, and on subsequent updates, restoring preview at its prior time and play state (`AlpsSequencerTransport.Resume`) as long as the Timeline window still inspects the same director.
- Any other editor selection change is left alone for Unity's Timeline window to handle normally.

## Zero-Dirty Authored State & Graph Rebuild Caching

- **Never dirties the scene**:
  - VRSL fixtures enter preview DMX mode by temporarily writing fields, invoking the VRSL script to rebuild its `MaterialPropertyBlock`, and immediately restoring the authored field values (`AlpsVrslAuthoredState.ConfigurePreview`).
  - Projection switches hide renderers via `Renderer.forceRenderingOff` (not serialized).
  - Restoring a fixture simply rebuilds its property block from its unchanged authored fields.
  - **No Timeline animation-mode property registration**: `AlpsShowTrack` registers zero properties with Timeline animation mode (which costs ~0.25 ms per property per graph rebuild — seconds on the demo rig). Saving during preview always writes clean authored fixtures.
- **Fast Timeline graph rebuilds (`Inputs`)**:
  - Edits to *other* tracks on the Timeline tear down the old graph (`Release`) and create a new one (`CreateTrackMixer`, calling `GraphRebuilt`).
  - On the next frame, if compilation `Inputs` are unchanged (show track, clip, start/mute, sequence object & sizes, each track's resolved target & fixture list) and `MarkDirty` was not called, the driver **reuses** the compiled show, GPU objects, and uploaded data, only re-configuring fixtures. (`AlpsPreviewDriverTests` and `AlpsGraphRebuildBenchmark` enforce `< 100 ms` on 720 notes / 384 fixtures.)
- **Cleanup & multi-director sharing**:
  - `AlpsPreviewSessionWatcher` restores fixtures when animation mode ends; captured defaults survive graph rebuilds until then.
  - When a recompile drops fixtures, removed fixtures are restored and forgotten unless another playing preview drives them.
  - Two directors may preview the same rig: the second adopts the first's captured defaults, and `Release` leaves fixtures still driven by another playing preview untouched.
  - `PurgeDestroyedDirectors` frees GPU objects of destroyed directors.
  - Grid-capacity warnings emit once per fixture list.
  - **Edit-mode test caveat**: `director.Stop()` does not invoke `AlpsShowMixer.OnPlayableDestroy` immediately in edit mode, so tests release preview explicitly the way the mixer does.

## Projection Switch (`AlpsProjection` & `AlpsProjectionTracks`)

- VRSL reads nothing from DMX that hides only the floor projection, so `goboProjectionOff` is composed on the CPU in `AlpsProjection`:
  - Composes lanes in track order matching the GPU evaluator's gobo rules (lagged fixtures not yet reached show the prior note on the lane; projection is visible where nothing covers it).
- **Preview**: Drives VRSL renderers whose shader name ends in `/Projection` via `AlpsFixture.SetPreviewProjection` using `forceRenderingOff` (not saved in scene).
- **Build**: `AlpsProjectionTracks` keys stepped `m_Enabled` curves onto Animation Tracks appended to the generated build Timeline, one per anchor (closest common object above the fixtures per scene root), bound by Apply to an `Animator` added at that anchor.
