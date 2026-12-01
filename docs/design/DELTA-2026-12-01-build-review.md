# Review of the 2026-12-01 design answers against the build

This review checks each answer in [DELTA-2026-12-01-design-answers.md](DELTA-2026-12-01-design-answers.md) against
`src/` as of commit `72a6a11`, and records how it is being built on branch `design-answers-2026-12-01`. Paths are
relative to `src/`.

## Summary

- **Main did not build after the design commit.** The generator rejected the new `tokens.css` (a second `.dr` block and
  `color-mix`, `var` and `rgba` values). It now follows the cascade and evaluates those values. Its output matches a
  separate Python evaluation (`GeneratedOutputTests.ExpressionRoles`).
- **A bug the answers exposed:** the engine never sends a needs-you count. `Core/.../WorkspaceService.cs` hard-codes
  `NeedsYouCount: 0`, so the top-bar pill never shows in the real app (items 18 and 19).
- **Seven answers say "As built" but the build differs:** DQ-14, DQ-36, DQ-38, DQ-42, DQ-55/60, DQ-58 and item 18. Each
  is treated as a change below.
- Saffron.UI has **no dialog, popover or context-menu infrastructure**. DQ-23, DQ-50/62, DQ-52, DQ-48/61 and DQ-24 all
  need it, so it is built once.

## Status (2026-12-02)

The streams below are built and merged on the branch; ADR [0037](../decisions/0037-applying-the-2026-12-01-design-answers.md)
records what changed outside the UI. Build, 3603 tests, format, privacy guard, the geometry check (every frame, three
themes) and every drive script (slices 1 to 2d, engine parts a to release) pass. The one geometry miss is a recorded
design defect (WsFailed's Stop the thread, 31 or 33 px).

Left, from the streams:

- DQ-31/39: opening a tool row to show its whole output (needs a read of a call's full output and a row that grows).
- DQ-34: the working dot and needs-you diamond in tool rows (asked of the designer).
- DQ-51: an existing thread of a missing project offers no Remove project (asked of the designer).
- DQ-24: the newer-data page has no version and no Download (an owner decision).
- Fixture banner: it sits before the needs-you pill, not after it.
- DQ-23: the side-panel row's context menu has GTK's native look.
- The "Later" list at the end of this document: DQ-9, DQ-22, DQ-26, DQ-52, item 6.
- The Windows and Mac Catalyst head (`src/Saffron.App`) has not been updated for the window title, the clipboard or the
  dialog's focus capture. It has never been built.

## Done first, before the streams

| Answer | What changed |
|---|---|
| New colour roles, DQ-1, item 17 | Generator: cascade, `color-mix` (premultiplied sRGB), `var`, `rgba`. Derived roles it still adds: `danger-hover`/`danger-press` (12% and 20%), `window-edge` (title-ink at 10%), `raised-hover`/`raised-press` (the wash composited over `surface-raised`), and the Linux window buttons' .20/.28. The plan's 35% `focus-ring` is gone. |
| Item 1 / DQ-7 / item 23 | `PlaceholderButtonStates` is now `ButtonStates`: one row per kind of the states table. The focus ring is a 2 px solid outline 2 px outside the control (inset for keyboard stops). A content-drawn fill (Start/Send, the New thread tile, raised buttons) hides the native button's wash, so the GTK handler reports hover and pressed to `ContentButton.PointerState` and the content swaps its fill role. |
| Item 2 | 1 px `window-edge` outline inside the rounded window; none when square. |
| Mark accessible name, mark colours | The mark is out of the accessible tree; the pill diamond is `attention-bar`. |
| Item 3 / DQ-21 | Enter sends in both forms, Ctrl+Enter (⌘↵) too, Shift+Enter inserts a line. The key cap is the return icon alone, 11 px at stroke 2.2 as the WsNew frame draws it (the answer's text says 12). |
| Composer placeholders | "What should the agent do?" / "Reply to the agent". |
| Item 5 / DQ-6 (Diff) | `KeyModifiers.ShiftWhereCtrl`: Shift where Primary is Ctrl, nothing on macOS. Diff is Ctrl+Shift+D / ⌘D. |

## Decisions taken where the answer and the code disagree

These go to the designer note for confirmation; the build follows the first option meanwhile.

| Question | Taken |
|---|---|
| WsNew still draws **Diff**, ThreadSingle draws **Changes** for the header button | Keep **Diff** until the designer says which. |
| "Claude", `claude setup-token` in UI copy (DQ-12, DQ-15, DQ-17) | Vendor words stay in the adapter (AGENTS.md): new words in `ProviderWords`, supplied by the Claude Code adapter. |
| DQ-22 inline code: a padded, rounded background on a run of text | MAUI spans on GTK/Pango can colour a run but not pad or round it. Use `surface-raised` as the run's background colour, no radius or padding. |
| DQ-29 lists 7 CLI states; the build also has Not found, Not supported here, Can't be run | Keep all; "Can't be run" reads "Found, but it won't run". |
| DQ-53 gives words for 3 of 5 worktree reasons | Keep the built sentences for RepositoryUnsupported, NoCommits, ProjectMissing. |
| DQ-55 "already open as `app`" | Show the line and select the project, as now. |
| DQ-62 "commits that aren't on any other branch" | Still counts commits ahead of the base: a different git query needs a decision first. |
| DQ-23's frame also lists Rename… and Copy thread link | Not built: no rename in the engine and no thread links. |

## To build, by stream

Size: S < 30 lines, M < 150, L more. "Ct" means a contract change.

### Shell, side panel, start-up (stream A)

| Answer | Change | Size |
|---|---|---|
| Item 7 | Window title: "<thread> — Saffron", a destination's name, or "Saffron" (`App.Linux/SaffronApp.cs`, `ShellViewModel`). | S |
| Item 21 / DQ-11 | Remove the avatar (`ShellPage.xaml`, `ShellViewModel`, fidelity fixtures). The new geometry places Settings 34 px lower. | S |
| Items 18, 19 | Engine sends the needs-you count and longest-waiting order (Core, Ct); "9+ need you"; the pill is a button that opens the longest-waiting thread, then the next, with a tooltip. | M |
| Fixture banner | Outlined `warn` pill after the needs-you pill, Geist Mono 11. | S |
| DQ-24, already running | Start-up page: 40 px mark at 50%, 17 px title, a sentence, buttons (Copy details / Quit; Download / Quit; Quit), no destinations. Version in `EngineStart` (Ct). | M |
| DQ-25 | The destination's rail icon at 40 px, "Not in this version yet." | S |
| Footer | Dot plus words left, reason right; the whole row opens Providers. | S–M |
| DQ-19, DQ-59 | "No threads yet" under an empty Scratchpad; Projects label always; "Open folder…"; Scratchpad by last activity (Core). | M |
| DQ-55/60 | Refusal line in `danger`, cleared after 10 s or the next pick; the five sentences. | S |
| DQ-51 | "Missing" 10 px `warn`; in place of the composer, the sentence and a ghost Remove project. | M |
| Status marks, WsNew glyph | Side-panel mark margin 0; empty New thread shows the crocus at 28 px in `text-secondary`. | S |
| DQ-40 | Notify only when the window isn't focused; body "An agent is waiting for you."; the app icon. | S |

### Transcript and cards (stream B)

| Answer | Change | Size |
|---|---|---|
| DQ-30 | Paths cut in the middle keeping the first folder and the file name; commands cut at the end; tooltip has the whole target. | S–M |
| DQ-31/39 | Tail in Geist Mono 11.5 with a 2 px `border-color` rule on the left. Opening a row to show everything needs more than two lines in `ToolCallItem` (Ct). | M |
| DQ-32 | "The run stopped", "Retry", the frame's body. | S |
| DQ-33 | Retried divider: icon, "Retried" 12 px, time on the right (needs a timestamp, Ct), note 13 px indented 20. | S–M |
| DQ-34, DQ-41, DQ-58 | Status words and colours (done `ok`, running `warn` with dot, denied `warn`, refused `warn`, interrupted, waiting with diamond); who decided ("allowed once", "always allowed", "denied by you"); a Refused outcome for the git guard (Ct, Core). | M |
| DQ-36, DQ-37/47, DQ-38, DQ-46 | Rule line on its own 12 px line with a shield; "Always allow this exact command"; "N more waiting" in the paused text's place; 12 px spinner before the pressed button's label. | S–M |
| DQ-18 | Usage limit: Retry enabled; sentence ends at the reset time. | S |
| DQ-42 | Its own outcome when Saffron closed while waiting (Ct, Core), with the answer's sentence. | S–M |
| DQ-17 | Model line above the first block, Working/Thinking in the header, 3-dot indicator, Interrupted with a square (Ct, Core). | L |

### New thread and composer (stream C)

| Answer | Change | Size |
|---|---|---|
| DQ-48, DQ-61, DQ-8 | Popover: opens upward over the transcript; `panel-bg`, radius 10, `pop-shadow`, min 240 wide, max 360 tall, rows 32 radius 7, section labels, second lines, filter over 8 items, "Open folder…" at the end of the project list. Branch age needs Ct. | M–L |
| DQ-53, DQ-57, DQ-63 | Static "In this folder" chip; the reason as one 12 px line under the chips; My checkout warning with the triangle; folder icon on the My checkout chip. | S–M |
| DQ-54 | Making a worktree: text read-only at 50%, spinner in Start, the 5 s line, ghost Cancel (cancellable start, Core), failure in `danger` under the chips. | M |
| DQ-20 | One-choice chips static ("Single agent"); the permissions chip. | M |
| DQ-15 | First-run card above a disabled composer; adapter word for "Claude". | S–M |

### Providers (stream D)

| Answer | Change | Size |
|---|---|---|
| DQ-12 | Label above the field; the hint line from the adapter (Ct). | M |
| DQ-14 | Info icon on the data line; Token rejected opens the field with its sentence; Not found's path line. | S–M |
| DQ-29, DQ-56 | Check mark for Ready; Use this version anyway as ghost with `warn` text; `RuntimeTrust.Blocked` with its sentence (Ct, Core); tested version in the sentence (Ct). | M |
| DQ-53 (Git line) | Inside the card with a path line and the new sentences (Ct). | S–M |
| Wording | "Found, but it won't run". | S |

### Thread header and right panel (stream E)

| Answer | Change | Size |
|---|---|---|
| DQ-16 | The event log becomes the right panel's Events view beside Changes, with a segmented control, rows 30, kind column 120, a filter field; header button Events with its key cap; Ctrl+Shift+E / ⌘E. | M–L |
| DQ-23, DQ-50/62 | Dialog infrastructure (scrim, 440 px, radius 12, `pop-shadow`, focus, Esc); `⋯` header menu with Delete thread…; the side-panel row's context menu and Delete key; the worktree dialog with warning rows and three buttons (change count, Ct). | L |

### Later in this branch, or a slice of its own

- DQ-9: splitters and remembered sizes; the right panel overlays under 1180 px. L.
- DQ-22: markdown heading sizes, spacing, code block head row with Copy, links (parser, Ct). M–L.
- DQ-26 / DQ-4: Paused mark, Continue (Ct, Core). M.
- DQ-52: project `⋯` menu, Open in file manager (platform launcher), Remove from Saffron… dialog. L.
- Item 6: overlay scroll bar (3 px inset, fade, hover width), composer to 240 px. M.

## Already as built

Items 2 and 22 (apart from the edge colour), DQ-13, DQ-27, DQ-28, DQ-35, DQ-43, DQ-44, DQ-45, DQ-64, DQ-5 (model chip
Mono), light tile and mono mark.

## Not built: answers kept for their slice

Item 4 (command bar), DQ-3 (Settings General/Projects/Appearance/Keyboard, Run history, theme previews, update
available), DQ-10 (gate and publish), DQ-20's model choice, and the terminal parts of item 5 and DQ-9 (Ctrl+Shift+T,
Ctrl+\`, the drawer).
