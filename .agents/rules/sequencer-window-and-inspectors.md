---
trigger: glob
globs: "**/Editor/Sequencer/**, **/Editor/Inspector/**, **/Tests/EditorUi/**"
description: ALPS Timeline window (AlpsSequencerWindow), Painter2D rendering, undo/selection integration with Unity Inspector, snapping/groups, play-mode read-only state, transport/audio/shortcuts, and shared UI Toolkit Inspector controls.
---

# ALPS Timeline Window & Shared Inspectors

## Entry Points & Window State (`Editor/Sequencer`)

- `ALPS > Timeline` (`AlpsSequencerWindow`) is a UI Toolkit sequencer whose selection renders as cards in Unity's Inspector, styled by `AlpsInspector.uss` and `AlpsSequencer.uss`.
- Entry points: container inspector setup row (setup / open / convert), `GameObject/ALPS/Open in ALPS Timeline` on a director, container, or driven fixture (`AlpsSequencerWindow.DirectorFor`), show clip inspector (`AlpsShowClipEditor`), and main menu.
- Show resolution: finds show from current selection, the director inspected by Unity's Timeline window, or the first show in open scenes; offers a picker when multiple exist and offers to create one on a director without a show (`AlpsSequencerDocument.CreateShow`).
- Director, selection, and playhead serialize on the window and survive domain reloads.

## Editing, State & Undo Architecture

- **`AlpsSequenceEditing`**: Pure static editing operations (placing, hit/fade handles, splitting, covering copies, groups, summary rows, lane order) — zero UI dependencies.
- **`AlpsSequencerState`**: Holds selection, active tool, new-note templates, swept range, and clipboard. `Commit` runs after every edit (pending covers, group fitting, `Sanitize`, template updates, pruning).
- **`AlpsSequencerDocument`**:
  - Every edit is one undo step on the clip asset in its **own undo group** unless joining an open step (`BeginEdit` and `SetTarget` start a new group so unrelated records in the current group, such as Unity Timeline's inspected-director record, aren't reverted together).
  - Keeps a snapshot of the sequence at edit start and registers undo **only if `AlpsSequence.SameAs` detects an actual change** — selection-only clicks, zero-delta drags, and inputs rounding back to the same value leave no undo step.
  - Fits clip duration in the same undo step.
  - Target changes record the **entire `PlayableDirector`** (recording individual properties does not restore an `ExposedReference`). Target must belong to the director's own scene (`CanTarget`).
  - Post-edit: calls `AlpsPreviewDriver.MarkDirty()` and evaluates the director via Unity's Timeline window if inspecting it, requesting a graph rebuild separately when duration changed (`ContentsModified`), since rebuild waits for Timeline window repaint.
  - **Live drag preview (`PreviewNow`)**: Updates lights during note/slider/first-beat/tempo drags without committing or creating undo steps, throttled to at most once every `2 * AlpsPreviewDriver.LastCompileSeconds` so large shows stay smooth; window update flushes pending updates, and drag end always updates preview.
  - **Re-entrancy & undo-during-drag**: An edit in progress blocks other edits (keys/menus do nothing mid-drag). Undo/redo mid-drag aborts it (`View.AbortEdits`, `DiscardEdit`) so restored state holds and redo stack stays intact.

## View Rendering & Inspector Cards

- **`AlpsSequencerView` (Painter2D)**:
  - Draws lanes instead of building VisualElements: each visible row is sliced into **256 px canvases** painted via `Painter2D` with only shapes in that slice (UI Toolkit caps elements at 65,535 vertices; boxes < 6 px draw as one quad per pixel column).
  - Labels are pooled; hit-testing uses the painter's own geometry.
  - `Canvas.Snap` aligns rectangle edges to screen pixels so fractional DPI scaling never blurs edges or misaligns note strips and bodies.
  - **Scroller USS fix**: A scroller contains a slider (a field), so `AlpsSequencer.uss` resets field rules on it; otherwise the thumb collapses to zero length.
  - **Cached model**: Built once per refresh in `O(n log n)` (group copies, lane order, summaries, per-lane note index by start). Drags update only affected lanes and repaint only their tracks' rows, keeping drag cost proportional to viewport rather than show size.
- **`AlpsSequencerInspector`**:
  - Builds cards from `Editor/Inspector/Controls`, binding fields by accessor: shows first note's value, dash (`—`) on multi-select mismatch, writes only the changed field to every selected note, resolving against the notes originally targeted even when focus leaves via click (`ResolveOnCommit`).
  - Length and interval show dash on mismatch; `-`/`+` steppers step each note from its own value (`AlpsStepper.StepOverride`).
  - Sliders snap while dragged (`AlpsSequencerSnaps`: 45° angles, 100% levels, quarter shares, integer beam counts); typed values are accepted verbatim.
  - Sweeps rebuild cards once on end; slider drags preserve existing cards.

## Unity Inspector Selection Integration (`AlpsSequencerWindow.Selection.cs`)

- Each window owns a `DontSave` `AlpsSequencerSelection` `ScriptableObject`, set as `Selection.activeObject` once notes or a track are selected. `AlpsSequencerSelectionEditor` builds cards in `CreateInspectorGUI` under `AlpsSequencerInspector.Heading`.
- Supports multiple Inspectors (including locked ones): cards locate their window via the selection object, register while attached to a panel, and rebuild/abort drags across all panels via `RequestRebuildOf` / `AbortDragsOf`.
- Below `NarrowWidth`, cards switch to stacked labels (`alps-seq-insp--narrow`), laying out cleanly down to ~280 px.
- Window keeps its show when its own selection object is active; selecting anything else in Unity clears the window's notes/row; clearing inside the window leaves the selection object active with an empty-selection prompt.
- **Selection undo choreography**:
  - Window selection is its own undo step (kept separate from a subsequent edit in the same event); inside an edit it belongs to the edit's step; right after an edit in the same event (e.g., setting a target then selecting its track) it merges via `CloseSelectionStep` so Ctrl+Z undoes the edit.
  - Closing the window destroys the selection object and leaves `Selection` on it (rather than setting `null`, which would add an extra selection undo step).
  - `FollowEditorSelection` snapshots/restores window note selection across undos/redos that leave/return to the selection object (`Undo.undoRedoEvent` distinguishes undo vs redo).
  - `SelectAgain` recreates and reselects the selection object after domain reload or play mode; editor selection changes are ignored during play-mode transitions.

## Snapping, Handles, Groups & Drag-and-Drop

- **Snapping**: Moving notes (either end), note edges, repeat handles, and group handles snap to grid, OR to other note starts/ends on visible lanes or the playhead when within `SnapPixels` (8 px) and — while grid lines are at least `2 * SnapPixels` apart — no farther than the grid line (`Catches`; on finer grids, edges win). Draws a thin guide line; `Alt` disables snapping.
- Extending repeats (note repeat handle/end, group repeat handle/length) also snaps to copy starts/ends (`Drag.rhythm`). Edge caches build from per-lane start indices once per drag (rebuilt only on viewport scroll), excluding dragged notes.
- Middle mouse button pans lanes and ruler (disabled during another active edit).
- Notes, groups, and summary blocks are drawn square like clips; a note's body matches the height of its left-edge kind colour strip (`BodyOf`). Repeat handle uses procedural `AlpsSequencerIcons.RepeatCursor`; edges/length/fade handles use resize arrow.
- **Group fitting**: New groups span first note start to last note end. Every commit (and live drag) preserves tight edges (`AlpsSequenceEditing.GroupFits` against `EditStart`, then `FollowNotes`): an edge flush with its notes grows/shrinks with them while preserving repeat count; an edge pulled away (rest) or explicitly edited stays as set. `Sanitize` only ever expands groups around notes.
- **Hierarchy drops**: Dropped anywhere over tracks — on a track's header/lanes binds the track to the first dropped object; below tracks creates a new track per object, all in one undo step. View sets `DragAndDrop.visualMode` on every drag update (UI Toolkit otherwise shows refused), leaving target object fields to handle their own drops.

## Play Mode, Pre-Start Notes, Transport, Audio & Shortcuts

- **Play mode (read-only, `AlpsSequencerPlayModeTests`)**: Play mode swaps the director to a stripped Timeline copy without the show track, so the window retains its last edited show (`shownTrack`, `shownAsset`) in read-only mode (`AlpsSequencerDocument.ReadOnlyOf`): edits refused, editing controls disabled, toolbar shows `seq.playMode`, playhead follows `director.time`, ruler does not seek, no Create button, selecting another director does not switch shows. Rebinds across play-mode entry/exit (with or without domain reload) preserving selection, row, playhead, and scroll (re-finding lost directors via show clip).
- **Pre-start notes**: Notes before sequence time `0` (after moving first beat or tempo changes) are never clamped or shifted — the view reaches back to them, dims pre-zero behind an orange line, and shows `seq.beforeStart`. They only play if the director runs before clip start.
- **Transport (`AlpsSequencerTransport`)**: Always routes playback through Unity Timeline window's preview (opens Timeline if closed, points it at director unless locked elsewhere, enables preview via internal `WindowState.previewMode`). Window never evaluates a director itself.
  - Segmented 5-button transport with Unity Timeline keys: Start (`Shift+,`, sequence time 0), Frame Back (`,`), Play (`Space`), Frame Forward (`.`), End (`Shift+.`, clip end). Steps use Timeline asset frame rate on director time and pause playback; each calls `RevealPlayhead`.
  - Zoom slider (even ratio scale) zooms around playhead if visible, else lane center; `Ctrl + wheel` zooms around pointer; writes `pixelsPerBeat` with no undo step.
- **Reference audio & metronome**: Editor-only (stripped in builds with show track). `AlpsReferenceAudio` plays at sequence volume via two `AudioSource`s on a hidden `DontSave` object, re-syncing if drift > 80 ms, plus `AlpsMetronome` clicks. Warns in lane if no `AudioListener` exists in open scenes. `AlpsAudioPeaks` computes multi-resolution waveforms regardless of clip import settings (background decode fallback when `GetData` fails). First-beat marker shifts `firstBeatSeconds`; `AlpsTempoMarkers` manage tempo changes on an endless ruler.
- **Context menus & shortcuts**:
  - `AlpsSequencerMenu` gathers menu items before display so tests can inspect and invoke them.
  - Shortcuts use `[Shortcut]` in window context; copy/paste/duplicate/delete arrive as editor commands. All ignore input while a text field has focus (`View.TypingInText`, including `AlpsNumberBox` since UI Toolkit reports the box rather than its inner text field).
  - Unity's shortcut manager runs via `EditorApplication.globalEventHandler`; `AlpsShortcutProbe` sends real OS keys to verify text fields (`user name`, `tempo`) receive T/B/V/Space/Backspace without firing shortcuts in `2022.3.22`.
  - Clipboard stays scoped to its source show; paste skips notes of effect kinds unsupported by the target track.

## Shared UI Toolkit Controls (`Editor/Inspector`)

- Shared by ALPS Timeline window, container arrangement, and penlight area: sliders (snaps + typed out-of-range values), steppers, expression-parsing number boxes, segmented controls, tabs, switches, S and odd/even flags, palettes, vector icons, and `Resources/AlpsInspector.uss`.
- Matches IMGUI inspector look; `AlpsInspectorFont` matches IMGUI fonts (Inter + OS Japanese/Korean fallback, since UI Toolkit's default picks a different Japanese font).
- Views mutate models directly, so **undo must be registered explicitly on pointer down**.
- Component inspectors live inside Unity's inspector element (15 px left, 6 px right padding), so their root carries `alps-root--component` adding only the 9 px needed to balance sides.
- **`AlpsLayoutAuditTests`**: Measures Yoga-computed layout boxes in batch mode (no collapse, parent overflow, sibling overlap, or text clipping; design tokens hold) across `AlpsCardsHost` (5 widths from 280 px, covering every note kind, single note, and track) and arrangement widths.
