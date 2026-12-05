---
trigger: glob
globs: "**/Runtime/Gpu/**, **/Runtime/Playback/**, **/Runtime/Timeline/AlpsShowCompiler.cs, **/Runtime/Timeline/AlpsCompiledShow.cs, **/Tests/**/AlpsShowRule*Tests.cs, **/Tests/**/AlpsShowEngine*Tests.cs, **/Tests/**/AlpsGpuEvaluator*Tests.cs, **/Tests/**/AlpsPlaybackBenchmark*.cs"
description: GPU show compiler (AlpsShowCompiler), AlpsShowLayout v3 texture layout, HLSL evaluator passes/constraints, and complete show evaluation rules.
---

# GPU Show Evaluator & Compiler

There is **no C# evaluator** — preview and Udon runtime share the exact same GPU evaluator passes and compiled layout.

## Compilation (`AlpsShowCompiler` & `AlpsShowLayout`)

- `AlpsShowCompiler.Compile(director)` produces `AlpsCompiledShow`: flat arrays laid out per `Runtime/Playback/AlpsShowLayout.cs` (`Version` 3), plus fixture list, errors, and warnings.
- Target resolution: Resolves each track's target via the director (`AlpsTarget.CollectFixtures` in hierarchy order; identical fixture lists share a target). Compiles valid sequences directly (read-only) and invalid ones from a sanitized copy so assets are never mutated.
- `CompileStandalone(sequence, fixtureCount, fixturesOfTrack)` compiles without a director and without sanitizing (used by engine and rule tests).
- Lives in the **Runtime** assembly because preview needs it. Computes in `double`, writes `float`, compares beats at `1e-6`, and rounds derived beats identically to window editing (`AlpsSequenceEditing.Rnd` = `1e-3`, `R6` = `1e-6` beats, halves up) so cut copies match what the window draws.

## Show Data Layout (`AlpsShowLayout` Version 3)

A layout change touches **`AlpsShowLayout`**, **`AlpsShowCompiler`**, **`AlpsShowPlayer.PackShowData`**, and the **HLSL shaders** together (the shader mirrors every constant and offset).

- **Sections**:
  - **Note rows** (`NoteStride` 22): start, end, kind, track, effect, target, positions, fades, shape, lag, repeat, hit, first hit, whether note starts with its own first hit, ordinal on lane, previous note on lane, whether it abuts previous note, and more. One row per note on a bound track and per surviving piece of a group's copies; a repeating note is still one row regardless of copy count.
  - **Effect rows** (`EffectStride` 29): kind, motion, palette, seed, kind scalars, and up to 4 spread values (spread step pre-divided by position count; for moves: pan, tilt, and both swing amounts).
  - **Tempo rows**: beat, seconds, beats per second.
  - **Colour rows**: 16 gradient samples.
  - **Gobo entries**.
  - **Positions table**: each target member's order position `k` and mirror flag, per target / group size / order / symmetric.
  - **Time index** & **group index**.
  - **Per-fixture defaults** (17 frame channels) & **DMX info**.
- **Texture packing**: `AlpsShowPlayer.PackShowData` packs all sections into a single `RFloat` texture (1024-wide rows) behind a header of section offsets, followed by channel map, aim spaces, and penlight areas.
- **Prebuilt show data**: At build time, `AlpsShowApplier.PrebuildShowData` packs the show portion once into an in-memory texture stored on the scene (`player.showData`) and clears the show arrays on the player. On start, the player writes only scene-derived tail data (defaults, DMX info, channel map, aim spaces, penlights) starting at `showDataTail` (`WriteShowTail`). Packing 10,800 notes float-by-float in Udon took 3.6 s; prebuilding reduces start to tens of ms. Consequently, built players have empty show arrays at runtime. Without `showData` (preview, tests), the player packs everything itself.

## Ordering & Time-Index Buckets

- **Note sort order (load-bearing)**: Sorted by `kind`, then `track`, then place on lane (`start`, ties in list order) using a **stable sort** (`List.Sort` is NOT stable). The evaluator walks lanes in this order and uses it to break held-pose ties.
- **Time index (in beats)**: Buckets from `floor(firstNote.start)`, at least 1 beat wide, at most 4096 buckets. Each note is listed in every bucket it overlaps with margin `BucketMargin` = `4 * Eps`, sorted in note order so each bucket splits cleanly into per-kind ranges (`bucketStart[bucket * 7 + kind]`).
- **Held pose in bucket**: Each bucket also lists every fixture's last move that ended before the bucket (evaluated with the evaluator's own conditions), so held poses live directly in the bucket's list.

## GPU Render Passes (`AlpsShowPlayer.RenderPasses`)

Each active frame sets time and blits three passes (plus a fourth for penlights; see `fixtures-penlights-arrangement.md`):

1. **`Hidden/ALPS/Frames`** (`Runtime/Gpu/AlpsEvaluator.hlsl`): Evaluates each fixture into a 5-texel-wide RGBA row — 17 frame channels, plus `FrameAimed`, `FrameShowToken`, and `FrameTrackHeld`. Converts sequence seconds to beats via the tempo table (beats before row 0 run at row 0's tempo), selects the bucket, finds the held pose, walks each kind's notes in the bucket composing lanes top-down, and aims heads tracking a user.
2. **`Hidden/ALPS/DMX Grid` pass 0**: Lays frames into VRSL's 26 x 240 horizontal grid (`_Udon_DMXGridRenderTexture`, `...Movement`, `...StrobeOutput`).
3. **`Hidden/ALPS/DMX Grid` pass 1**: Writes gobo angle as phase into VRSL's spin timer grid (`_Udon_DMXGridSpinTimer`) — driving stock VRSL gobo spin, laser beam rotation around its cone, and mirror ball rotation.

### Critical Shader Compiler (fxc) Constraints

- Reads show data only via `AlpsRead`; no recursion; only scalars, small fixed arrays, and bounded loops.
- **Single call-site discipline (compilation time)**: `AlpsEvalPiece` MUST only be called from the fold loop of `AlpsComposeLane`, and `AlpsComposeLane` ONLY from the bucket loop (held pose is an extra first pass rather than a second call; brightness pattern and single-note lights share one loop). Adding extra call sites causes fxc to inline exponentially and blows up compile time.
- **No `break` inside walk-back branches**: The walk-back loop stops via a boolean flag in its loop condition, because fxc fails with `X4532` on a `break` inside its branches.

## Evaluation Rules (`AlpsEvaluator.hlsl` & `AlpsShowRuleTests`)

- **Beat precision & comparisons**: Always compare beat differences against `Eps = 1e-4` (`a - b < -Eps`, **never** `a < b - Eps`, where `Eps` vanishes in float32 at large beats). Repeating note pieces count in local note beats (`time - firstHit - lag`, `AlpsFrameOf`) so hit boundaries align even late in a show. "Just before the end" is a lookup mode from first hit; frozen/held pieces evaluate at their end via a flag rather than timestamp. Compiler warns past beat `65536` (`AlpsShowLayout.MaxExactBeat`, 1/128-beat float step) or > `2^24` notes/hits on a lane (`MaxExactCount`). Flicker speed, tracking speed, and mirror ball idle spin remain in **seconds**.
- **Order, symmetry & spreads**: Order position `k` comes from `AlpsShowLayout.OrderPosition` (normal or reverse; notes have no random order). `symmetric` folds fixtures outward from middle and mirrors pan on the first half (`IsMirrored`). `fixtureGroupSize` groups neighbours per position. Spreads run from `first` to `second` over `SpreadPositions`; odd/even counts from 1 (`a + b * k` or `k % 2 == 0 ? a : b`).
- **Lanes & defaults**: A lane is one track's notes of one kind. Active note = last note under way (`start <= T + Eps` and `T < end - Eps`). Later tracks cover earlier tracks kind-by-kind wherever active. Undriven channels: colour, cone width, gobo, and laser shape keep fixture defaults; brightness is dark unless a brightness note lights it; moving heads keep the held pose.
- **Fade-in & lane walk-back**: Fade-in blends over what lay underneath (`AlpsComposeLane` walks back at most `MaxDepth = 8` steps):
  1. Immediately abutting previous note on the same lane (continued as it plays there);
  2. Otherwise whatever tracks above produced;
  3. If nothing above, colour, cone, gobo, and laser take the previous note on the lane frozen at its end.
  - A repeating copy enters from its own note's rest or the prior copy.
- **Swings, sways & fades**:
  - Swing/sway goes to its first value over `fadeIn` and returns to its second value (rest) over `fadeOut`.
  - Swing moves from `centre - amount` to `centre + amount`. `amount` resolves per order position like `centre` and **may be negative**, so odd/even amounts of opposite sign cross like scissors; rest between hits, blackout on return, and held pose all use each position's own amount.
  - Brightness-on with a fade drops to its return level over `fadeOut`, rests there between hits, and subsequent copies rise from it.
  - Blends are linear for pan/tilt (wide pan blends sweep through intermediate pans), mask, colour, cone width, and laser values; discrete switch at weight `0.5` for track effect, gobo, gobo rotation, and laser spin.
- **Repeats, `clipIn` & lag**:
  - Repeating note fires a hit every `repeat` beats from `NoteFirstHit`, each `hit` long (if `hit > repeat`, runs into next hit), resting between hits.
  - Split back pieces carry `clipIn` so hits continue from before start and lagged fixtures show their in-progress hit. Without `clipIn`, a note starts with its own first hit and fixtures not yet reached by `lag` show what was before.
  - `lag` delays a note and its copies by `lag` beats per order position.
- **Groups**: Group rounds are copies of member notes; a note overlapping a copy covers that stretch without fading cut ends (`CoverCopy` and `Pieces` in compiler, mirrored by `AlpsSequenceEditing` for the window). Copies stop at the group's `length`.
- **Flowing colours/gobos, chases & deterministic hashes**:
  - Colours and gobos advance one entry per note or hit across the entire lane (`NoteOrd`), or colour picks randomly via hash of `(k, NoteOrd, seed)`. Gradient entries walk once over their hit.
  - `colorOffset` (`ColorOffset`): position `k` shows entry `ord + k * offset`; fractional part blends adjacent entries (two gradients sampled at the same point of the hit). Random pick ignores `colorOffset`; gobos have none.
  - Chase advances one position per note or hit (`chaseEvery`, `chaseBounce`).
  - Random light picks `randomCount` positions by ranking integer hashes (up to `MaxPositions = 1300`, matching frames targets) or per-position coin toss at `0`.
  - **Bit-exact hashes**: `AlpsHashU` (HLSL) and `AlpsSequenceEditing.Hash` (C#) MUST agree bit-for-bit (ranks compared as `uint`). Pinned by `AlpsSequenceEditingTests.Hash_KeepsItsValues` because saved shows' random picks depend on them.
- **Held pose**: An undriven head holds where the last move reaching it ended (latest end wins, later note row breaks ties), evaluated at its end — purely time-dependent so seeks and late joiners see identical poses. Incoming move notes fade in from it.
- **Blackout on return**: Belongs to a swing — lit from hit start until `fadeOut`, dark during return and rest, with its own beat fades. Darkens composed brightness last.
- **Circle & random move**: `AlpsCircle` traces a spherical ring around `(pan, tilt)` (never folding into a figure-eight), one revolution per hit in `circleDirection`. Random move picks a new pose per hit via hash.
- **Flicker**: Multiplies brightness by `1 - strength * noise` while active (`fadeIn`/`fadeOut` scale strength; noise in seconds). Lowest (last) track's active note wins even at strength `0`; no blending.
- **Gobos & laser**:
  - Gobos switch with no fades (lag holds prior gobo). Rotation = `goboRotationBeats` per turn from `NoteOrigin` (`start - clipIn`, so split pieces keep turning), continuous across copies, plus per-position stagger. Projection switch is CPU-composed (`AlpsProjection`).
  - Laser flatness, beams, and thickness blend like cone width; spin turns once per `laserSpinBeats`, reversed on mirrored positions.
- **User tracking**:
  - Move note with normal fades/lag/repeats whose base pose is what lies under its lane (mask 1), whose track effect tells `Frames` pass to aim the head.
  - Player supplies tracked user hips (or head if avatar lacks hips bone) in `_AlpsTrackTarget0..7` (up to `GpuMaxTrackedUsers = 8` names per show). Show data stores per-fixture world-to-aim matrices captured at player start.
  - Head follows at note speed from previous frames target (`frames` / `framesPrevious` ping-pong). After tracking ends, undriven heads hold previous frame's pose (`FrameTrackHeld`); tracking notes leave no held pose.
  - Frames targets are shared across shows in a scene, so previous frames only count when `_AlpsShowToken` matches (`player.showToken` assigned by Apply; `1` in preview). Preview has no users, so tracking heads keep what lies underneath.
