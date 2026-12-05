---
name: alps-demo-stage
description: >-
  Edit, rebuild, and capture preview stills of the ALPS concert stage demo in DemoProject~.
  Use when changing the demo venue, rig, lighting show, or cues, or when rendering
  contact sheets and fixture probes via AlpsDemoCapture.
---

# ALPS Demo Stage (`DemoProject~`)

`DemoProject~` is a concert stage generated entirely from code. **Never edit generated scene or Timeline assets by hand** — edit the builder scripts under `DemoProject~/Assets/Editor` and rebuild.

## Rebuilding the Demo

- **Editor menu**: `ALPS > Debug > Demo > Rebuild Example`
- **Batch entry**: `AlpsDemoBuilder.RebuildAndExit`
- Regenerates the demo scene, everything under `Assets/Demo`, and `ExampleTimeline.playable` (sized to its clips so notes added past the show's end play before the director loops).

## Code-Generated Stage Architecture (`DemoProject~/Assets/Editor`)

### Scale & World Measurements

- Everything is authored for ~1.7 m humans, then the demo root is scaled down for VRChat avatars (`AlpsDemoVenue.Scale = 0.75`), fixtures included, so the show looks identical from avatar eye height.
- Anything positioned or measured in world units (spawn, cameras, capture views, light ranges) passes through `AlpsDemoVenue.World`.
- Because VRSL dims static light projections and computes reach in world units, `AlpsDemoRig.ScaledProjection` gives pars and blinders a copy of their projection material scaled back to venue space.
- Every container enables `keepLightOffPlayers`, and the crowd + penlights sit on the `Player` layer so Play Mode and builds demonstrate player occlusion directly.

### Venue & Rig (`AlpsDemoVenue` & `AlpsDemoRig`)

- **`AlpsDemoVenue`**: Models the hall, deck, truss, and world-owned glowing meshes (stage-edge strips, ring arcs, sign letters).
- **`AlpsDemoRig`**: Hangs **113 fixtures**, **43 emissive meshes**, and **20 multi light bars** across **19 containers**, plus **1 mirror ball** and **2 penlight areas** — occupying **237 of the DMX grid's 348 rows**:
  - **Fixture orientations & reach**: Shows do not control cone length, so `AlpsDemoRig` sets mover `maxConeLength` and laser `LaserReach` (on material). VRSL movers' pan axis is local `+Z`: hung movers rotate to `Euler(90, 180, 0)`, standing movers to `Euler(-90, 0, 0)`, with tilt `0` pointing straight down/up.
  - **Lasers (6 on back truss)**: Material flattens cone into fans; tilt lifts/lowers and pan rolls. `Fx.Laser` fills omitted values from the material's fan (since laser notes set all three) to bend into cones, vary beam count, and spin. Keep thickness near the fan's default (thicker beams glow wider; eye-level beams draw a line across the frame).
  - **Multi light bars**: 4 across drum riser (48 segments counted house left -> house right) and 16 along front truss (192 segments).
  - **Flashers & strobe panels**: 9 flashers on mid truss; 8 strobe panels climbing downstage towers (listed up one tower and down the other).
  - **Emissive meshes**: Stage-edge strips, ring arcs, and sign letters converted via `AlpsEmissiveMesh.Convert` (1 object & 1 row each, ordered as notes count them; kept non-static so batching doesn't merge fixture values).
  - **Mirror ball**: Hung beside the rig container so whole-rig flashes leave it dark; its track binds the ball directly. Scaled by `AlpsDemoVenue.MirrorBallScale` (prefab is a 25 m cube around a 2.4 cm ball at scale 1) with material copy `ScaledMirrorBall` compensating inverse-square world-space falloff.

### Show & Cues DSL (`AlpsDemoShow` & `AlpsDemoCues.cs`)

- **`AlpsDemoShow`**: Writes 112 bars at 128 BPM (section by section, 835 notes) as one `AlpsShowTrack`: one track per container in rig order, a second side-wash track with a `Follow` note tracking a player in the break, penlights, mirror ball, and whole rig last for flashes.
- **`AlpsDemoCues.cs` shorthand**:
  - `Fx`: Creates effects (`Fx.Swing` takes uniform, spread, or odd/even amounts for crossing scissors; `.Offset` advances flowing colours per fixture).
  - `Play`: Configures playback (`Every`, `Fade`, `Lag`, `Sym`, `Running`).
  - `Spread.Across`: Computes lag from the interval the last fixture trails the first.
  - Patterns: `Alternate` (two grouped notes for opening/closing fans), `Climb`, `Fading`. Every flowing palette is offset to start on its first entry (since flow counts across the whole lane).
  - Deterministic randomness: Sparkles, strobes, wanders, and random colours seed from `(target, kind, bar)` via `AlpsDemoShow.Seed` (FNV hash) so edits earlier in the show don't disturb later picks.

## Capturing Preview Stills (`AlpsDemoCapture`)

Preview show changes visually without entering Play Mode:

- **Editor menu**: `ALPS > Debug > Demo > Capture Stills`
- **Batch entries**: `AlpsDemoCapture.CaptureAndExit` or `AlpsDemoCapture.RebuildAndCaptureAndExit`
- **Output**: Contact sheets (and individual stills when capturing <= 9 moments) written to `DemoProject~/TestResults~/demo` (override base folder with `ALPS_DEMO_OUT`).
- **HDR bloom & tonemapping**: Renders into an HDR target so Post Processing bloom/tonemapping match the scene camera (8-bit targets clamp above white and lose bloom).
- **Beat timing tip**: Default auto-selected moments fall off the beat, so on-beat flashes (strobe panels, flashers, blinders) appear dark — request moments just after a bar line to inspect them.

### Environment Variables

| Variable | Purpose |
| :--- | :--- |
| `ALPS_DEMO_TIMES` | Comma-separated moments in seconds or bars (e.g., `b17,b17.5`) |
| `ALPS_DEMO_VIEW` | Camera preset: `house`, `crowd`, `side`, `top`, `stage`, `back`, `riser`, `hall`, `truss` |
| `ALPS_DEMO_SIZE` | Still width in pixels |
| `ALPS_DEMO_PLAN` | Path to a plan file rendered in one Unity launch; lines of `view[@name] times` (`@name` sets filename) or `probe@<name> times` (dumps evaluated frames for fixtures whose names match `<name>`) |
| `ALPS_DEMO_OUT` | Output directory beside `TestResults~/demo` |
