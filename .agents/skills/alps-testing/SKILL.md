---
name: alps-testing
description: >-
  Run ALPS Unity batch-mode tests, filtered single-fixture runs, performance benchmarks,
  package metadata checks, and manual UI/integration capture harnesses. Use whenever
  executing tests, interpreting test results, running benchmarks, or troubleshooting
  Unity batch-mode test behavior in this repository.
---

# ALPS Testing, Benchmarks & Capture Harnesses

## Environment & Prerequisites

- All automated tests run Unity `2022.3.22f1` in batch mode against `TestProject~`, which references this package via `file:../..`.
- **GPU required**: Shows evaluate on the GPU, so scripts run **without `-nographics`**. Tests that evaluate a show ignore themselves without a graphics device.
- Set `UNITY_EXECUTABLE` if Unity is not at the Unity Hub default path.
- Bootstrap `TestProject~` dependencies (VRChat SDK `3.10.2`, AudioLink, VRSL `2.8.4`) if missing:
  ```sh
  scripts/bootstrap-test-project.sh
  ```
- **Never pass `-quit`**: With this Unity Test Framework version, `-quit` can exit before the results XML is written.
- **Editor lock**: Batch mode refuses a project already open in the Unity Editor (`Temp/UnityLockfile`), except `test-all.sh` which runs in isolated worker copies.
- **`[Explicit]` tests**: This Test Framework version runs `[Explicit]` tests both with no filter and with a filter matching their names, so `test-all.sh` runs benchmarks, play-mode tests, and build tests too.
- Results are written to `TestProject~/TestResults~/`.

## Running Tests

### Full Suite (Parallel Workers)

```sh
scripts/test-all.sh
```

Runs `scripts/check-package-metadata.sh`, then all ~900 tests (including benchmarks, play mode, and build tests) across parallel Unity instances in ~2–4 minutes:

- **Worker scheduling**: Distributes test classes across `ALPS_TEST_JOBS` instances (default: 3 per 8 CPU threads, e.g., 6 on 16 threads; more slows Unity startup more than it shortens shares) weighted by `.cache/test-timings.tsv` (exponentially smoothed 50% toward each run's measurements so classes stick to warm workers).
- **Isolated workers**: Copies package + `TestProject~` into `.cache/test-workers/<n>` (each worker's `Library` is ~2 GB, seeded from `TestProject~` on first run), refreshed from the working tree before each run. Workers preserve their own compiled UdonSharp output (`Assets/SerializedUdonPrograms`, `Assets/UdonSharp`).
- **Safe alongside Editor**: Does not mutate `TestProject~` or the package working tree, and works while `TestProject~` is open in the Unity Editor.
- **Outputs**: Copies `TestResults~` and layout dumps back to `TestProject~`; prints one line per worker with failures; logs/results are `tests-<n>-results.xml` and `tests-<n>.log`.
- **Overrides**: `ALPS_TEST_JOBS=1` runs a single instance; `ALPS_TEST_WORKERS_DIR` relocates workers.
- **Burst disabled**: Every run passes `--burst-disable-compilation` (Burst startup adds ~4 s per launch and play-mode entry; nothing under test uses it).

### Single Assembly or Filtered Fixture

`test-editmode.sh` and `test-editor-ui.sh` run directly against `TestProject~` and forward arguments to Unity:

```sh
scripts/test-editmode.sh -testFilter "AdzukiSoft.ALPS.Tests.AlpsShowRuleTests"
scripts/test-editor-ui.sh -testFilter "AdzukiSoft.ALPS.Tests.AlpsLayoutAuditTests"
scripts/check-package-metadata.sh
```

- `scripts/test-editmode.sh`: `AdzukiSoft.ALPS.EditorTests` (model, engine, show rules, preview, build, converter, window-to-lights integration).
- `scripts/test-editor-ui.sh`: `AdzukiSoft.ALPS.EditorUiTests` (ALPS Timeline window, inspectors, layout audit).

## Performance Benchmarks (`[Explicit]`)

Run individually with `-testFilter` (or together in `test-all.sh`). Outputs land in `TestProject~/TestResults~/`:

| Benchmark Fixture / Test | Measures | Output File / Threshold |
| :--- | :--- | :--- |
| `AlpsPlaybackBenchmark` (Play Mode) | Compiled Udon player on 48 VRSL movers | `benchmark.txt` |
| `Benchmark_CompileTime` | Compiling 10,800 notes | `benchmark-compile.txt` |
| `Benchmark_PlayerStartCost` | Player start on 10,800 notes | `benchmark-start.txt` (< 500 ms) |
| `Capture` | Renders a moment of a small show | `capture.png` |
| `AlpsEditBenchmark` | Window edit latency to lights on 1,000 & 10,000 notes / 96 movers | `benchmark-edit.txt` |
| `AlpsGraphRebuildBenchmark` (Timeline window) | Timeline graph rebuild on non-ALPS track edit during 720-note / 384-fixture preview | `benchmark-rebuild.txt` (< 100 ms) |
| `AlpsSequencerDragBenchmark` | Single pointer move per drag type on 960 & 9,984 notes | `benchmark-drag.txt` |

## Test Levels & Batch-Mode Caveats

- **Level 1**: Pure C# model/editing (`AlpsSequenceModelTests`, `AlpsTempoMapTests`, `AlpsSequenceEditingTests`, `AlpsSequencerStateTests`) + GPU-evaluated compiled arrays via `AlpsGpuShow` (`AlpsShowRuleTests`, `AlpsShowEngineTests`, `AlpsGpuEvaluatorTests`, `AlpsArrangementEvaluatorTests`).
- **Level 3**: Real `PlayableDirector` edit-mode preview reading back rendered frames (`AlpsPreviewSmokeTests`, `AlpsSequencerPreviewTests`, `AlpsPreviewDriverTests`). Regenerate smoke fixture via `ALPS > Debug > Tests > Regenerate Preview Smoke Fixture`.
- **Level 4**: Build conversion comparing compiled Udon player output to preview (`AlpsPreviewSmokeTests`, `AlpsShowBuildTests`, `AlpsPlayOnAwakeTests`).
- **Batch-mode quirks**:
  - IMGUI handlers and `EditorApplication.delayCall` do **not** run in batch mode.
  - `ChangeEvent` only fires on UI Toolkit elements attached to a panel.
  - Window tests start from an empty scene, host views in real `EditorWindow`s / `AlpsCardsHost`, and dispatch pointer events to the panel. Unity's Inspector window opens in batch mode and builds editors on selection changes (`AlpsSequencerSelectionTests`).

## Interactive / Windowed Capture & Probe Harnesses

Batch mode lacks real OS shortcut dispatch, a real Timeline window, and live audio output. Use these interactive harnesses when verifying those paths:

- **`AlpsSequencerCapture`**: Saves PNGs of the ALPS Timeline window and checks transport against a real Unity Timeline window.
- **`AlpsSequencerInspectorCapture`**: Same, plus a real Inspector window beside it (including narrow width), ending in Play Mode through a domain reload. Set `ALPS_CAPTURE_THEN_PROBE=1` to run `AlpsShortcutProbe` in the same Unity launch.
- **`AlpsShortcutProbe`**: Presses real OS keys to verify text fields (user name, tempo) receive `T`, `B`, `V`, `Space`, `Backspace` without triggering window shortcuts while focused Timeline receives `T`/`V`.
- **`AlpsIntegrationCapture`**: Saves the ALPS Timeline window alongside camera stills of driven VRSL movers previewed through Unity's Timeline window.
- **`AlpsAudioProbe`**: Manual check verifying which edit-mode audio path reaches audio output.
