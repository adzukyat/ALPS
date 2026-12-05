---
name: alps-vendor-vrsl
description: >-
  Regenerate or update ALPS's vendored VRSL 2.8.4 fixtures under Runtime/VRSL using
  scripts/vendor-vrsl.py, bootstrap TestProject~ dependencies, and verify fixture
  calibration and shader behavior tests. Use whenever modifying VRSL shaders, materials,
  calibration constants, or upgrading the vendored VRSL copy.
---

# Vendoring VRSL Fixtures (`Runtime/VRSL`)

`Runtime/VRSL` is an automated copy of VRSL `2.8.4` generated from `TestProject~`'s stock VRSL package. **Never edit files under `Runtime/VRSL` by hand** — make all changes in `scripts/vendor-vrsl.py` and re-run it.

## Commands

```sh
scripts/bootstrap-test-project.sh   # ensures TestProject~ has stock VRSL 2.8.4 (+ VRChat SDK & AudioLink)
python scripts/vendor-vrsl.py       # regenerates Runtime/VRSL (prefabs, meshes, materials, textures, shaders, DMX Static script + Udon program)
scripts/check-package-metadata.sh   # confirms every generated file/folder has valid .meta files
```

`TestProject~` intentionally keeps a stock VRSL package alongside ALPS both as the source for `vendor-vrsl.py` and for migration and projection comparison tests.

## What `scripts/vendor-vrsl.py` Isolates & Patches

### Isolation from User Worlds' VRSL Packages

- **GUIDs**: Every GUID becomes `md5("alps-vrsl:" + original_guid)`.
- **Shaders**: Renamed under `ALPS/VRSL/...` and rewritten to include each other by relative path.
- **Script namespace**: DMX Static script placed in `AdzukiSoft.ALPS.Vrsl`.
- **Render texture refs**: References to stock VRSL's own DMX render textures are cleared.
- **Global shader properties**: `_Udon_DMXGrid...` and grid layout stay VRSL-compatible (an ALPS show and another VRSL system take turns on the grid, never playing simultaneously).

### Visual & Functional Patches Held by `vendor-vrsl.py`

| Patch Constant(s) | Purpose |
| :--- | :--- |
| `_EnableExtraChannels` | Enables cone length via DMX fine-pan channel on all ALPS volumetric materials |
| `DARK_CUTOFF` | Lowers VRSL's cone & projection dark culling threshold so `level^2.2` dims smoothly below 2% (instead of cutting off at 10–17%) |
| `FACE` | Calibrates `_FixtureMaxIntensity` (and `_LensMaxBrightness` on spotlight cone, plus shared emissive surface material `MATERIALS`) so white lit faces output **4x white at 100%** and **0.87 at 50%** across all fixtures |
| `SMOKE` | Lowers mover cone `_Noise2Power` / `_Noise2PowerDefault` to `0.5` and reduces volumetric `_FixtureMaxIntensity` by ~25% to remove beam holes without brightening average output |
| `CLOSE_LIGHT_DISTANCE` / `CLOSE_LIGHT_NONE` | Clamps & fades par/blinder projection intensity below `25 cm` down to `0` at `10 cm` so static lights don't illuminate their own faces |
| `LASER_SPIN` / `LASER_SCROLL` | Makes laser beams read absolute phase from spin grid instead of shader time (deterministic across seeks and visitors) |
| `_CHANNEL_MODE` | Switches multi light bar material to 48-channel mode (12 segments across 4 rows) |
| `STATIC_13CH` | Switches flasher and 6x4 strobe panel materials (property + valid keyword list) to standard 13-channel static light row |
| `BALL_READ` / `BALL_VALUES` / `BALL_CLOSE_DISTANCE` / `BALL_CLOSE_NONE` | Makes mirror ball (`ALPS/VRSL/Other/Discoball`) read standard 13-channel row, rotate from spin grid, square pattern/falloff without squaring colour, fade within `1 m` to `0` just outside the ball, and blend additively undithered at queue `3001` (`_Multiplier = 0.9`) |
| `PROJECTION_BLEND` / `PROJECTION_INTENSITY_SCALE` | Changes projection shaders from multiplicative `Blend DstColor [_BlendDst]` to additive `Blend One One` and scales `_ProjectionIntensity` / `_ProjectionMaxIntensity` by `0.1` |

## Verification Tests After Re-Vendoring

Run metadata check plus the fixture calibration & VRSL test suite:

```sh
scripts/check-package-metadata.sh
scripts/test-editmode.sh -testFilter "AlpsFaceBrightnessTests|AlpsLaserBeamTests|AlpsMirrorBallTests|AlpsProjectionLightTests|AlpsEmissiveMeshTests|AlpsGpuEvaluatorTests|AlpsVrslMigrationTests"
```
