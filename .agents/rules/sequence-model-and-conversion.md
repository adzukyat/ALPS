---
trigger: glob
globs: "**/Runtime/Sequence/**, **/Runtime/Model/**, **/Runtime/Timeline/AlpsShowTrack.cs, **/Runtime/Timeline/AlpsShowClip.cs, **/Runtime/Timeline/AlpsLighting*.cs, **/Runtime/Timeline/AlpsClipProfile.cs, **/Editor/Timeline/**, **/Editor/Migration/AlpsShowConversion*.cs, **/Editor/Migration/AlpsShowConverter.cs, **/Editor/Migration/AlpsLegacyShowEditors.cs, **/Tests/**/AlpsSequence*Tests.cs, **/Tests/**/AlpsShowConversion*Tests.cs, **/Tests/**/AlpsTempoMap*Tests.cs, **/Tests/**/AlpsSwingUpgrade*Tests.cs"
description: ALPS show data model (AlpsShowTrack/AlpsShowClip/AlpsSequence), Sanitize/SameAs invariants, legacy model retention, and old-show converter rules.
---

# Sequence Model, Show Track & Legacy Show Converter

## A Show Is One Data Clip on Timeline

- **Structure**: A show is one `AlpsShowTrack` (`ALPS/Show Track` in Timeline's add menu) holding one `AlpsShowClip`, whose `AlpsSequence` is the whole ALPS timeline: tempo, first beat offset, reference audio, tracks, notes, and groups.
- **Why Timeline stays**: `PlayableDirector` is the clock in both the editor and VRChat (YamaPlayer and other players seek the director, and a video player plays the music), and Timeline's preview drives lights alongside animation tracks and restores fixtures afterwards.
- **Timing & duration**:
  - Sequence time `0` is the clip's start (`AlpsShowTrack.SequenceSeconds`: `director.time` minus clip start, read every frame so moving the clip requires no rebuild).
  - The timeline has no independent length: the window keeps the clip duration at the end of the last note or group, at least one bar (`AlpsSequence.DurationSeconds`, `AlpsShowTrack.FitDuration`).
  - A track holds one clip; if more exist, the earliest-starting clip plays (`ShowClip`, `HasExtraClips`), and the first show track of a Timeline (groups walked depth-first) is the show (`AlpsShowTrack.Find`). The compiler warns about both.

## Sequence Data Model (`Runtime/Sequence`)

Plain serializable classes authored in **beats** (4 beats per bar):

- **`AlpsSequenceTrack`**:
  - Names one target (`AlpsContainer` or single fixture) through an `ExposedReference<AlpsTarget>` resolved by the director (the clip asset cannot hold scene objects).
  - `AlpsShowTrack.SetTarget` gives each track its own exposed name before setting the director's reference so two tracks never share one.
  - Has a lane per effect kind it plays, each kind at most once and in `AlpsEffectKind` order.
  - Track list order is priority: a later track covers an earlier one, kind by kind.
- **`AlpsNote`** (one flat list on `AlpsSequence`, each referencing a track id and effect kind):
  - Tracks, notes, and groups share IDs handed out by `NewId`. The window holds IDs, never object references, because Unity writes undone assets back into list elements by index.
  - Timing & rhythm fields: `start`, `length` (whole stretch, copies included), `fadeIn`, `fadeOut` (of one hit), `shape` (sine, or push = OutCubic both ways), `lag` (beats later per order position), `repeat` (interval, `0` for none), `hit` (length of one hit while repeating, at most `HitMax` = 16 intervals, `0` = the interval), `clipIn` (set by a split: how far into its rhythm the piece starts), `order` (normal or reverse), `symmetric`, `fixtureGroupSize` (fixtures per order position), and `group`.
- **`AlpsNoteEffect`**:
  - Single class for every effect kind; the note's kind determines which fields count.
  - Plays once over a note (a repeating note plays it once per copy).
  - Values may vary across order positions via `AlpsSpreadValue`: uniform, spread from first position to last, or odd/even alternating — swing amounts (`panSwing`, `tiltSwing`) included.
  - Colours use `AlpsColorStop` (may be gradients) and gobos use `AlpsGoboStop` (both carried over from the old model).
- **`AlpsNoteGroup`**: Repeats its member notes together, round after round of `span` beats up to `length`.
- **`AlpsTempoMap`**: Runs at `bpm` up to the first `AlpsTempoChange` (step changes after beat `0`, kept sorted) and is piecewise linear after. `firstBeatSeconds` moves beat `0` to the music's first beat; beats before it still exist and run at `bpm`.

## `Sanitize`, `IsSanitized` & `SameAs` Contract

- **`AlpsSequence.Sanitize`**: Brings any sequence into the canonical invariant shape everything else assumes (numbers in range, unique IDs, lanes present on notes' tracks, fades fitting notes, groups enclosing their notes). The window sanitizes what it commits and what an undo leaves.
- **`IsSanitized`**: Checks without mutating whether `Sanitize` would change anything; property tests hold `Sanitize` and `IsSanitized` together across thousands of broken sequences.
- **`SameAs`** (with `AlpsNoteEffect.SameAs`): Checks whether two sequences hold the same data a save would write, without serializing either.
- **Mandatory checklist when adding a model field**: Update copy constructors, `Sanitize`, `IsSanitized`, and `SameAs`. `SameAs_TellsEveryChangeASaveWouldWrite` mutates every serialized field in turn and fails if any is missed.

## Legacy Show Classes (`Runtime/Model`, `Runtime/Timeline`)

- `AlpsLightingTrack`, `AlpsLightingClip`, `AlpsClipProfile`, `AlpsClipEffectSet`, `AlpsEffect`, `AlpsPhaseSettings`, `AlpsPhaseCurve`, `AlpsEase` stay with their script GUIDs and upgrade logic **only** as data for the converter: nothing plays or edits them.
- Timeline hides the old track (`[HideInMenu]`), the Project window no longer creates profiles, and selecting an old track, clip, or profile displays a notice with a button to the converter (`Editor/Migration/AlpsLegacyShowEditors.cs`).
- The compiler warns when a Timeline still contains old tracks, the container's setup row offers conversion, and builds strip them. `AlpsAnimatableValue` stays for `AlpsContainer` arrangement too.

## Converter of Old Shows (`Editor/Migration`)

- Entry: Inspector buttons on `AlpsContainerSetupRow` and `AlpsLegacyShowEditors` (`AlpsLightingTrack`, `AlpsLightingClip`, `AlpsClipProfile`), plus `ALPS > Convert Shows to ALPS Timeline` (`AlpsShowConverter.RunInteractive` / `RunInteractiveAll`, `AlpsShowConverter.Apply`, mapping in `AlpsShowConversion*.cs`). There is no separate show-conversion window: pressing the button converts directly, logs the detailed report to the Console (`AlpsShowConverter.FormatConsoleReport`), and displays a short completion popup (`convert.done`).
- **Fixture upgrades alongside show conversion**: `AlpsShowConverter.Apply` upgrades old fixtures inside the same undo group before converting tracks — migrating legacy `AlpsContainer.LegacyFixtures` order, upgrading stock VRSL package fixtures (`AlpsVrslMigration.FindForShow` / `ConvertInCurrentUndoGroup`), and upgrading any already-vendored Multi Light Bars still carrying `AlpsVRSLFixture` (`AlpsVrslMigration.UseSegments`). Blocked fixtures are recorded on `AlpsShowConversionResult.BlockedFixtures` and printed in the Console report.
- **`AlpsShowConversion.Convert` (pure mapping, covered by `AlpsShowConversionTests`)**:
  - Tempo is the old show BPM; note beats are seconds at that tempo.
  - Each old track becomes a sequence track in old compiler order with its binding as target.
  - **Same-target track merging**: Multiple tracks pointing to the same non-null target whose notes do not overlap on any effect lane merge into one track whenever merging does not invert priority across an intervening track sharing fixtures (`MergeTracks`, run after per-track `MeetNeighbours` and before final `MeetNeighbours` + `RotateFlows`).
  - Old phase -> note timing: wave cycle -> `repeat`, rise/fall -> fades, rise+hold+fall -> `hit`, delay -> `lag`, offsets & Clip In -> `clipIn`, negative delay -> reversed order.
  - Ranges -> swings, sways, and return levels; eases -> sine or push; fire chance -> random light; palettes -> flowing entries.
  - Even/odd halves differing only in values merge into one note with odd/even values (halves sweeping opposite ranges -> one swing with odd/even amounts = scissors; halves flowing palettes half a round apart -> one palette with `colorOffset` of half its entries).
  - Unsupported features (cone length, per-clip tempo, random order, profiles, mix curves) are reported.
  - **Boundary handling**: Two clips blending on a lane become meeting notes where the later fades in from the earlier (`MeetNeighbours`); a clip fade meeting the prior clip still fades from dark by ending the prior a hair early (`HairGap`); fade in/out too short for both rises to where they crossed and returns; hit counts are computed in `double` like the compiler so the next clip starts on its first entry.
- **Re-converting (`KeepShow`)**: Replaces tracks and notes while keeping the existing show clip in place along with its reference audio, volume, first beat, tempo map, grid, and zoom — placing notes at the old Timeline seconds through the kept tempo map. Dialog lists what is replaced vs. kept. Old tracks remain until the user deletes them.
