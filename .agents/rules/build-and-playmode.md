---
trigger: glob
globs: "**/Editor/Build/**, **/Runtime/Playback/AlpsShowPlayer.cs, **/Tests/**/AlpsBuild*Tests.cs, **/Tests/**/AlpsShowBuild*Tests.cs, **/Tests/**/AlpsPlayOnAwake*Tests.cs, **/Tests/**/AlpsRenderOrder*Tests.cs"
description: Automatic VRChat build and Play Mode pipeline (AlpsBuildHooks, AlpsShowApplier), UdonSharp play-mode quirks, multi-show DMX row sharing, and AlpsRenderOrder player exclusion.
---

# Build Pipeline, Play Mode & Render Order

There is **no manual bake**. Everything converts automatically on VRChat build and Play Mode entry without modifying the authoring scene or Timeline.

## Build & Play Mode Hooks (`Editor/Build`)

- **`AlpsBuildHooks`**:
  - Validates and generates build Timelines before VRChat builds (`IVRCSDKBuildRequestedCallback`).
  - `IProcessSceneWithReport` (order `-100`, before UdonSharp strips proxies) runs `AlpsShowApplier.Apply` on the build scene copy and on entering Play Mode.
  - Stripping runs on **every scene**, with or without a show.
- **`AlpsShowApplier.Apply`**:
  - Creates an `ALPS Show Player` under each director whose Timeline holds a show (`AlpsShowSetup.GetOrCreatePlayer`, reusing one left by an older version), compiles the show into it (prebuilding `player.showData` and clearing show arrays), swaps the director to a generated Timeline stripped of ALPS tracks (carrying over other bindings), and strips all `AlpsTarget` components (containers and fixtures).
  - Strips both `AlpsShowTrack` and legacy lighting tracks so the show clip and its reference audio never reach the world (`AlpsBuildTimelineTests.BuildCopy_LeavesTheShowClipAndItsAudioBehind`).
  - Directors whose show drives zero fixtures get the stripped Timeline and no player.
  - The player tracks `director.time - sequenceStart` and only renders when time moves, when re-enabled, or every frame while tracking a user.
  - **Shared Timelines**: Directors sharing a Timeline share one build copy generated once from the first director; if a second director's fixtures cannot be keyed identically by the projection tracks, it is a build error.

## Play Mode & UdonSharp Quirks (`AlpsPlayOnAwakeTests`)

1. **`PlayOnAwake` restart**: Play Mode processes scenes *after* objects awake, so a `PlayOnAwake` director is already playing when its Timeline is swapped, which stops it — Apply restarts it from its current time.
2. **UdonSharp double-init avoidance**: Udon ingests every scene behaviour afterwards and throws on any already-initialized behaviour (skipping later behaviours and player updates). UdonSharp's public add initializes immediately in Play Mode, so `AlpsShowSetup.AddPlayer` invokes only the non-public setup step via reflection.
3. **`Scene.isLoaded` is false**: The scene passed into Play Mode `IProcessSceneWithReport` reports `Scene.isLoaded == false` even though all its objects exist. Nothing Apply runs may gate on `Scene.isLoaded` (render order used to, silently skipping queue remapping in Play Mode).

## Reference Rewiring, Cleanup & In-Memory Assets

- **`AlpsBuildReferences`**: Rewires every serialized reference pointing at an authoring Timeline (component fields, `UnityEvent` arguments, UdonBehaviour public variables) to its build copy, and mirrors authoring track bindings onto corresponding build tracks on any director.
- **`AlpsBuildTimeline.ForgetAuthoringBindings`**: Directors retain stale bindings for every track of every Timeline they ever played (which transitively retain authoring Timelines, show clips, and reference audio). Apply drops every binding whose key is missing, is an ALPS track, or belongs to a Timeline with ALPS tracks across every director of every processed scene (`AlpsPreviewSmokeTests.Level4_TheAppliedSceneReachesNothingOfTheAuthoringTimelines` and bundle tests verify zero leakage).
- **Udon program asset**: Created by build preflight and before Play Mode by `AlpsPlayModePreflight` (cannot be created during scene processing).
- **In-memory scene assets**: Shared materials, render targets, `player.showData`, and render-order material copies are created in memory on the scene copy (serialized into the scene on build; verified via asset bundle round-trip in `AlpsShowBuildTests`).
- **`AlpsGeneratedCleanup`**: Build Timelines are the only temporary assets written to disk; cleaned up on `IVRCSdkWorldBuilderApi.OnSdkBuildFinish` and on Play Mode exit. Preflights also run `RemoveLeftovers` to clear aborted build artifacts and legacy `Assets/ALPS/Gpu` files (comparing paths case-insensitively because Unity preserves initial folder casing).

## Multi-Show DMX Grid Sharing

- Every show in a scene shares VRSL's DMX grid (`AlpsGpuAssets.CreateShared` creates shared materials, two frames targets, grid, and spin grid once per scene; each player binds its own `showData` before blitting).
- Only one show drives the grid at a time: Apply assigns DMX rows per show (`AssignDmxRows`, up to `GpuMaxFixtures = 348` rows per show), and fixtures of different shows may share rows.
- A fixture takes 1 row; a multi light bar takes 4 contiguous rows shared by its 12 segments (`AlpsFixture.DmxOwner`, `DmxRowCount`), so 348 is rows, not fixtures (`AlpsGpuAssets.FrameRows` holds 3 fixtures per row).
- A fixture in multiple shows keeps one row free across all of them (`player.dmxRows`). Undriven rows render dark, so whichever show's time moved last owns the grid; inactive shows should keep their fixtures inactive.

## Keeping Light Off Players (`AlpsRenderOrder`)

- Opt-in per scene because it modifies world material render queues: `AlpsContainer.keepLightOffPlayers` defaults to `false`; the scene enables it if any container has it on (`IsOn`), and the container inspector toggles it across every container in the scene (`SetOn`).
- **Mechanism**: Projections only blend onto already-drawn pixels. Apply moves projections (including mirror ball light) to `ProjectionQueue = 1950` and remaps world opaque queues (`<= 2500`) below `1950` preserving order (`Remap`: walking from highest down, each keeps its queue or steps 1 below the queue above so already-low queues stay put and equal queues stay equal). Avatars (opaque queues `>= 2000`) draw afterwards and occlude the projections.
- Depth texture renders before opaque geometry and VRSL projection shaders lack shadow-caster passes, so projections land cleanly and cones stay unaffected.
- **Exclusions**: Renderers on `Player`, `PlayerLocal`, or `MirrorReflection` layers, or under a VRC Avatar Descriptor, count as players and keep original materials.
- Uses in-memory material copies on the scene copy (no project assets created; serialized into builds, verified by `AlpsRenderOrderBuildTests` and `AlpsRenderOrderTests`). Materials swapped at runtime revert to originals and draw after projections again.
