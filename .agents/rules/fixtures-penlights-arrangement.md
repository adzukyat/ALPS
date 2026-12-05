---
trigger: glob
globs: "**/Runtime/Fixtures/**, **/Runtime/Penlight/**, **/Runtime/Timeline/AlpsPenlight.cs, **/Runtime/Gpu/AlpsPenlightGrid.shader, **/Runtime/Playback/AlpsArrangementEvaluator.cs, **/Editor/Fixtures/**, **/Editor/Penlight/**, **/Editor/Arrangement/**, **/Editor/Menus/**, **/Tests/**/AlpsPenlight*Tests.cs, **/Tests/**/AlpsArrangement*Tests.cs, **/Tests/**/AlpsEmissiveMesh*Tests.cs"
description: Fixture adapter seam (AlpsFixture, AlpsEmissiveMesh), penlight areas and standalone avatar shader (ALPS/Penlight), and AlpsContainer hierarchy arrangement.
---

# Fixtures, Emissive Meshes, Penlights & Containers

## Fixture Adapter Seam (`Runtime/Fixtures`, `Editor/Fixtures`)

- **`AlpsFixture`**: Adapter seam defining `AdapterKind`, default capture, preview DMX setup, and restore.
  - `AlpsVRSLFixture`: Only fixture with its own light.
  - `AlpsPenlightSlot`: One slot of an `AlpsPenlightArea`.
  - `AlpsVRSLMultiLightBarSegment`: One segment of an `AlpsVRSLMultiLightBar` (its parent bar owns the VRSL script; `AlpsVrslAuthoredState` preserves authored fields around preview DMX setup for both).
- **UdonSharp boundary**: Udon cannot call MonoBehaviour adapters, so VRSL mapping lives as statics on `AlpsShowPlayer` (`CaptureVRSL`, `CaptureVRSLDmxInfo`, `ConfigureVRSLDmx`) and `AlpsVRSLFixture` delegates to them. Nothing mutates VRSL fields while a show plays: DMX mode is configured once and every channel flows through the grid.

## Emissive Meshes (`AlpsEmissiveMesh`, `AlpsEmissiveMeshTests`)

- `GameObject/ALPS/Make Selection Emissive` attaches VRSL's DMX Static script and `AlpsVRSLFixture` to each selected object, applying ALPS's single shared vendored surface material to its mesh and descendant meshes (excluding subtrees under another `AlpsTarget` or VRSL script; prompts if unselected descendant meshes are included).
- `GameObject/ALPS/Emissive Mesh` and the last tile in the container inspector's fixture catalog create a placeholder cube configured this way.
- Uses VRSL's surface shader example material vendored in 13-channel mode calibrated to 4x white at 100% (`FACE`). Shared across all emissive meshes (creates no project assets; retains no per-mesh texture). Supports `MeshRenderer` only (VRSL script holds `MeshRenderer`s).

## Penlights (`Runtime/Penlight`, `Editor/Penlight`, `AlpsPenlightTests`)

- **`AlpsPenlightArea`** (`ALPS/Penlight Area` create menu): Target like a container; tracks bound to it drive hidden child `AlpsPenlightSlot` objects synced to `slots` count (`AlpsPenlightSlots.Sync` from inspector & create menu).
- Slots act as normal fixtures to the compiler (order, spreads, lag apply), but consume **no DMX row** (`AlpsFixture.UsesDmxRow == false`, row `-1` in `dmxRows`), which is why `AlpsGpuAssets.FrameRows` exceeds the DMX grid row capacity.
- **4th GPU pass (`Hidden/ALPS/Penlight Grid`, `AlpsShowPlayer.RenderPenlight`)**:
  - Blits from frames into a **68 x 4** texture bound globally as `_Udon_AlpsPenlight` (`BindPenlight`), readable by world and avatar shaders alike.
  - 1 row per area (up to `GpuMaxPenlightAreas = 4`): 64 slot texels (`GpuMaxPenlightSlots = 64`) holding `AlpsLight` RGB (same `level^2.2` curve as fixtures) + brightness in alpha, followed by 3 rows of world-to-area matrix and 1 texel of `(slotCount, shape, size, 1)`.
  - Slot-to-fixture mapping lives in show data (`AlpsPenlight.Compile`, header 21–22, `GpuPenlightAreaStride`); player captures area transforms into `penlightTransforms` on start (like aim spaces).
  - Shared across shows in a scene like the DMX grid; shows without areas clear it. Preview recompiles on area move/change (`AlpsPenlight.Moved`).
- **Standalone avatar shader (`ALPS/Penlight`, `Runtime/Penlight/AlpsPenlight.shader`)**:
  - Must have **zero ALPS shader includes** (copied as a single file into avatar projects), so it mirrors texture layout and `AlpsPenlightArea.PositionOf` manually.
  - Evaluates object origin along each active area (`AlpsPenlightShape`: line along X, radial from center, angle around center), blends adjacent slots, clamps ends (wraps angle), takes brightest area per channel, validates texture size & area flag, and falls back to its own emissive colour when no show drives it. `AlpsPenlightTests` renders it against `PositionOf` for every shape.

## Containers & Arrangement (`AlpsContainer`, `Editor/Arrangement`)

- **`AlpsContainer` (`Runtime/Fixtures`)**: Replaced both legacy fixture group and arrangement component. Keeps the old fixture group's script GUID so Timeline bindings survive; legacy `fixtures` loads into hidden `legacyFixtures`, migrated into child hierarchy order on scene open by `AlpsArrangementWatcher.MigrateScene` -> `AlpsArrangementLayout.MigrateFixtureOrder`, then cleared. Old `AlpsArrangement` component settings were not migrated.
- **Geometry & evaluation (`AlpsArrangementEvaluator`, `Runtime/Playback`)**:
  - Lays out direct children in hierarchy order (including inactive ones) along line, circle/arc, polygon, rectangle, or grid from `AlpsArrangementSettings` (`AlpsAnimatableValue` sizes/offsets/rotations). Defaults to `Off`.
  - Currently editor-only (UI shows S, not R in `AlpsAnimatableView`; saved ranges ignored), but `AlpsArrangementEvaluator` stays UdonSharp-compatible so Timeline-driven layouts can run in Udon later. Values resolve identically to non-range show values (verified against GPU evaluator by `AlpsArrangementEvaluatorTests`).
- **Inspector & setup (`Editor/Arrangement`)**:
  - Below arrangement controls: always-open fixture catalog (`AlpsAddFixtureCatalog`, sharing `AlpsCatalogPanel` with ALPS Timeline) starting with a container tile (showing nesting) then each VRSL create-menu prefab, keeping the container selected for rapid placement; plus `AlpsContainerSetupRow` (also mirrored in `GameObject/ALPS` menu).
  - `AlpsContainerSetupRow` either sets up a new show (`AlpsTimelineSetup`: Timeline under `Assets/ALPS/Shows`, parent with Hold / non-PlayOnAwake director, sequence tracks for top container then nested containers with move/colour/brightness lanes and starter notes on top only), opens the driving show in ALPS Timeline, or opens the converter if only legacy lighting tracks drive it.
- **Minimal writes & watcher**:
  - `AlpsArrangementLayout` only writes children whose pose actually differs — avoiding empty prefab overrides and layout loops.
  - `AlpsArrangementWatcher` reacts to `ObjectChangeEvents` (child add/remove/reorder/reparent/move, descendant fixture add, component add/reset) and marks preview dirty. Records into the **current undo group** (never increments it), skips the publish after undo/redo, and defers while a handle is held. First shape selection calls `Initialize` (starting line on first and last child).
