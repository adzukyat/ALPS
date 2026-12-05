---
trigger: always_on
description: Core ALPS project overview, commands, cross-cutting constraints, conventions, and index of subsystem rules and skills.
---

# ALPS — Adzuki Live Performance System

## What This Is

Adzuki Live Performance System (ALPS) is a Unity Package Manager (UPM) package, rooted at the repository root, for lighting shows in VRChat worlds.

- **Authoring**: A show is written in the **ALPS Timeline** window as notes on a beat grid, like a step sequencer: a track per container or fixture, a lane per effect, and notes that say when, how long, and how often an effect plays.
- **Clock & Preview**: The whole show is one data clip on a Unity Timeline, whose `PlayableDirector` is the clock in the editor and in VRChat, so lights preview alongside other Timeline tracks and a world's video player can drive it.
- **Runtime**: In VRChat, an UdonSharp player drives VR Stage Lighting (VRSL) DMX Static fixtures: notes travel to it as data and are evaluated on the GPU into the DMX grid VRSL reads. Nothing is baked into keyframes.
- **Target environment**: Unity `2022.3.22f1`, VRChat SDK `3.10.2`. Fixtures are a vendored copy of VRSL `2.8.4` inside the package (`Runtime/VRSL`), so ALPS needs no VRSL package and does not care which one a world has.
- **PC only**: Quest cannot run the evaluator shader, and ALPS takes over VRSL's DMX grid, so it cannot share it with a video or other DMX source.

## Quick Command Reference

All tests run Unity in batch mode against `TestProject~` (referencing this package via `file:../..`), **without `-nographics`** because shows evaluate on the GPU. Set `UNITY_EXECUTABLE` if Unity is not at the Hub default path. Never pass `-quit` to batch test runs (it can exit before results XML is written).

```sh
scripts/test-all.sh                 # metadata check + all tests across parallel Unity workers
scripts/test-editmode.sh            # AdzukiSoft.ALPS.EditorTests (accepts -testFilter "...")
scripts/test-editor-ui.sh           # AdzukiSoft.ALPS.EditorUiTests (accepts -testFilter "...")
scripts/check-package-metadata.sh   # verifies every importable file/folder has a .meta file
scripts/bootstrap-test-project.sh   # fetches VRChat SDK, AudioLink, and VRSL for TestProject~
python scripts/vendor-vrsl.py       # regenerates Runtime/VRSL from TestProject~'s VRSL package
```

For parallel worker details, benchmarks, and capture harnesses, use the `alps-testing` skill. For `DemoProject~` rebuilds and still captures, use `alps-demo-stage`. For VRSL vendoring patches, use `alps-vendor-vrsl`.

## Cross-Cutting Constraints & Conventions

### UdonSharp & Shaders

- **UdonSharp C# 7.3**: UdonSharp parses every file in `Runtime/` as C# 7.3. Do not use `??=`. U# classes cannot use user structs, generics, `List`, or `ref`/`out`. Editor code is not restricted.
- **HLSL**: Shader comments follow the same English comment rules. HLSL does **not** short-circuit `&&` and `||`, so both sides of a guard are always evaluated.

### Package Metadata & Files

- **`.meta` files**: Every importable file and folder needs a `.meta` (enforced by `scripts/check-package-metadata.sh` and `AlpsPackageMetadataTests`). Folders ending in `~` and dot folders/files (including `.agents/`) are not imported by Unity.
- **Moving files**: Always move the `.meta` alongside the file or folder to preserve GUIDs.

### Git & Commits

- **Auto-commit**: After completing and verifying a task, commit the changes directly without waiting to be asked (do not push unless requested).
- **Style**: Conventional Commits in English (e.g., `feat(timeline): ...`, `fix(preview): ...`, `chore: ...`).

### Load-Bearing Enum Order

These enums are serialized, used as segmented control indices, counted from `0` without gaps (`Sanitize` relies on this), and mirrored as integer constants in `AlpsShowLayout` and HLSL shaders (or `AlpsArrangementEvaluator`):

- Show enums: `AlpsEffectKind`, `AlpsOrderMode`, `AlpsMoveMotion`, `AlpsBrightnessMotion`, `AlpsColorMotion`, `AlpsConeMotion`, `AlpsFadeShape`, `AlpsSpreadMode`.
- Arrangement enums: `AlpsArrangementShape`, `AlpsArrangementSpacing`, `AlpsArrangementFacing`.

Keep C# enums, `AlpsShowLayout`, shaders, and `AlpsArrangementEvaluator` strictly in sync.

### Serialization & Upgrade Versioning

- **`AlpsSequence`**: Has no version field; newly added fields load as defaults and `Sanitize` repairs out-of-range values. Any new field on the sequence model must be added to copy constructors, `Sanitize`, `IsSanitized`, and `SameAs` (enforced by `SameAs_TellsEveryChangeASaveWouldWrite`).
- **`AlpsNoteEffect`**: Carries a private serialized `version` for upgrades a default cannot represent. Before version 1, swing amounts were one float per axis (`swingPan`, `swingTilt`, kept as hidden fields), which `OnAfterDeserialize` converts into `panSwing` and `tiltSwing` with uniform values (`AlpsSwingUpgradeTests`, via JSON and real asset).
- **Legacy model upgrades** (kept so the converter reads any saved version):
  - `AlpsPhaseSettings`: private serialized `version`. Pre-v1 (forward/ping-pong/random modes, Step ease) converts in `OnAfterDeserialize`; pre-v2 splits one shared ease into rise/fall eases (`AlpsEase.Reversed`, swapped when inverted); pre-v3 had beat delay from first to last order position (wave becomes share; in/out needs fixture count so marked `HasLegacyDelay` and read via `InOutDelayBeats` / `AlpsClipEffectSet.ConvertLegacyDelays`). Bumping layout means bumping `version` and converting from the previous one.
  - `AlpsAnimatableValue`: private serialized `version`. Pre-v1 spread was step-per-position (cannot convert without fixture count, so loads closed on the value).
  - `AlpsClipEffectSet` & `AlpsArrangementSettings`: private serialized `version`. Pre-v1 had symmetric = order 2 and random = order 3, loading as normal with `symmetric` on and as random (`AlpsLegacyOrder`).
- **`JsonUtility` caveat**: `JsonUtility` ignores `FormerlySerializedAs`, so renamed fields can only be tested through a real asset import.

### Localization & Fonts

- **Tables**: UI text is localized in English (base), Japanese, and Korean, keyed in `AlpsStrings` (`Runtime/Localization`, resolved via `AlpsStrings.Tr("key")`). Tables live in `Runtime` because the effect catalog reads kind names, but resolution is authoring-only (never during show playback).
- **Sync & tests**: Every new UI string key must be added to `AlpsStrings.English.cs`, `AlpsStrings.Japanese.cs`, and `AlpsStrings.Korean.cs`. `AlpsLocalizationTests` verifies identical key sets across all three tables and checks every dotted key literal in `Editor` and `Runtime` (`EveryKeyTheCodeNames_IsInEveryTable`). Remove unused keys; note a few keys are constructed at runtime (`key + ".tip"` in setup row, `"seq.effect." + kind + ".desc"`).
- **Japanese terminology**: A note is `ノート` on the timeline and `クリップ` in the inspector card; a lane is `効果トラック`.
- **Language setting & tests**: Active language is a per-user editor preference (`AlpsLanguageSettings`, `Preferences > ALPS`, defaulting to Auto following editor system language) setting `AlpsStrings.Language`. UI tests pin the language and reference keys, never literal text. Code comments are English.
- **Fonts**: `AlpsInspectorFont` falls back per script (Japanese: Meiryo UI / Yu Gothic UI on Windows, Hiragino Sans on macOS; Korean: Malgun Gothic on Windows, Apple SD Gothic Neo on macOS), active language first. Changing language invalidates the built font.

### Test Levels & Batch Mode Rules

- **Level 1**: Pure C# model/editing (`AlpsSequenceModelTests`, `AlpsTempoMapTests`, `AlpsSequenceEditingTests`, `AlpsSequencerStateTests`) and compiled show maths evaluated on GPU via `AlpsGpuShow` (`AlpsShowRuleTests` — expected values derived from the rules, never from evaluator output; `AlpsShowEngineTests`; `AlpsGpuEvaluatorTests`; `AlpsArrangementEvaluatorTests`).
- **Level 3**: Edit-mode preview on a real `PlayableDirector` reading back rendered frames (`AlpsPreviewSmokeTests`, `AlpsSequencerPreviewTests`, `AlpsPreviewDriverTests`). Regenerate smoke scene via `ALPS > Debug > Tests > Regenerate Preview Smoke Fixture`.
- **Level 4**: Full build conversion checking that the compiled Udon player draws the same frames as preview (`AlpsPreviewSmokeTests`, `AlpsShowBuildTests`, `AlpsPlayOnAwakeTests`).
- **Batch caveats**: IMGUI handlers and `EditorApplication.delayCall` do not run in batch tests; `ChangeEvent` only fires on panel-attached elements; window tests start from an empty scene and host views in real `EditorWindow`s / `AlpsCardsHost`.

## Subsystem Map (Progressive Context)

Detailed architectural invariants live in glob-triggered rules under `.agents/rules/` (loaded automatically when touching those files, and readable directly for design work) and procedural runbooks live under `.agents/skills/`:

| Area | Location | Covers |
| :--- | :--- | :--- |
| Sequence model & converter | `.agents/rules/sequence-model-and-conversion.md` | `AlpsShowTrack`/`AlpsSequence`, `Sanitize`/`SameAs`, legacy classes, old-show converter |
| GPU evaluator & compiler | `.agents/rules/gpu-evaluator-and-compiler.md` | `AlpsShowCompiler`, `AlpsShowLayout` v3, shader passes, evaluation rules, tracking |
| Preview & projection | `.agents/rules/preview-and-projection.md` | `AlpsPreviewDriver`, `AlpsPreviewSessionWatcher`, Timeline preview guard, `AlpsProjection` |
| Sequencer UI & inspectors | `.agents/rules/sequencer-window-and-inspectors.md` | `AlpsSequencerWindow`, Painter2D view, undo/selection, audio, shortcuts, `Editor/Inspector` |
| Build & play mode | `.agents/rules/build-and-playmode.md` | `AlpsBuildHooks`, `AlpsShowApplier`, UdonSharp play-mode quirks, `AlpsRenderOrder` |
| VRSL DMX & migration | `.agents/rules/vrsl-dmx-and-migration.md` | 9-universe grid, brightness/face/smoke/laser/bar/ball/projection math, `AlpsVrslMigration` |
| Fixtures, penlights, layout | `.agents/rules/fixtures-penlights-arrangement.md` | `AlpsFixture`, `AlpsEmissiveMesh`, `AlpsPenlightArea`/shader, `AlpsContainer` arrangement |
| Tests & benchmarks (skill) | `.agents/skills/alps-testing/SKILL.md` | Parallel test workers, filters, benchmarks, capture & shortcut probe harnesses |
| Demo concert stage (skill) | `.agents/skills/alps-demo-stage/SKILL.md` | `DemoProject~` venue/rig/show scripts, scaling, `Capture Stills` HDR workflow |
| VRSL vendoring (skill) | `.agents/skills/alps-vendor-vrsl/SKILL.md` | `scripts/vendor-vrsl.py` patches, `bootstrap-test-project.sh`, calibration tests |

When a change alters an architectural invariant, constant, or convention, update the matching rule or skill file in `.agents/` in the same task.
