# Building the 2026-12-07 design answers

How the answers in [DELTA-2026-12-07-design-answers.md](DELTA-2026-12-07-design-answers.md) are built, on `main`, in
five streams that touch different files. Each stream first checks its answers against `src/` (an answer marked "As
built" that the build does not match is built as a change, and listed in its stream's report), then builds, tests and
checks its frames. Where an answer's text and a frame disagree, the frame wins (the delta says so). The sentences are
used as the delta writes them, contractions included; vendor words stay in the adapter (AGENTS.md).

Status and what is left are recorded at the end when the streams are merged.

## Streams

### A. Thread header and right panel

Frames: `ThreadHeader`, `Main`, `WsNew`, `WsApproval`, `WsFailed`, `WsRounds`, `WsDone`, `WsTerminal`, `ThreadSingle`,
`Dialogs`, `CommandBar` (the header only).

| Answer | Change |
|---|---|
| Item 1, DQ-80 | No folder path, no key caps on the header's buttons; Events is not a header button; Diff is **Changes**; a ⋯ button ends the row. Narrowing: title cut to 120 px, then the chip becomes its icon, Working its dot and Terminal moves into ⋯, then Changes becomes the panel icon. Branch cut in the middle to 24 characters. |
| Item 2 (button), DQ-72 | 8 px `warn` dot on the Changes button's corner until a later turn is recorded; its accessible name. Order Pause, Changes, Terminal, ⋯. |
| DQ-7 | The Changes button: the ghost button's states, accent border while open. |
| Diff or Changes | **Changes** everywhere: the button, the shortcut's name, the panel. |
| DQ-23, Dialogs | The ⋯ menu holds Terminal and Events when they don't fit, then Delete thread…; it opens below its button, right edges aligned. |
| Right panel title | The Changes/Events switch replaces the "Changes" title. |
| ThreadSingle | Seq column 36. |
| DQ-71, DQ-81 | Right panel 360 to 640 px; under 1180 px wide it overlays the thread; the 300 px narrowing goes. |

### B. The Changes panel

Frame `ChangesPanel`.

| Answer | Change |
|---|---|
| DQ-65 | **R** in `accent` for a rename, path `dir/{old → new}`. |
| DQ-66 | A cut list ends "and 312 more files". |
| DQ-67, DQ-68, DQ-73, DQ-82, DQ-84, DQ-85, DQ-77 | The sentences, sizes and icons as written. |
| DQ-69 | Later hunks: a dashed divider row "Line 214", 11 px `text-secondary`. |
| DQ-70 | No wrapping; the whole diff scrolls sideways together; 24 px fade at the right edge while anything is cut; overlay bar. |
| DQ-74 | Tab width 4; hidden or direction-changing characters as their code point in a warn tag; a variation selector after an emoji is not marked. |
| DQ-79, DQ-83 | Focus rings: 2 px out, inset 2 px for the list and the diff. |
| DQ-7 | Scope buttons and file rows' states. |

### C. The transcript

Frames `ThreadReturned`, `States`, `ThreadCards`, `AgentsSheet` (the second miss).

| Answer | Change |
|---|---|
| DQ-86 | The returned block's header row ("RETURNED", the field count, a **{ } JSON** toggle); rows and value colours as written; "None", "Not returned"; never scrolls or cuts. "Asked again: the reply didn't match the declared fields." The second miss's card with Retry, **Open the agent**, Stop the thread. |
| Item 2 (row), DQ-75 | A divider row at the end of a turn whose changes weren't recorded: warn triangle, the sentence, **Why** (opens the panel), the time. |
| Transcript | The git guard's tail, the Always-allow line, the working dot and needs-you diamond before running and waiting tool rows' words. |
| ThreadCards | Raised buttons 33 px (the known design defect for WsFailed's Stop the thread goes). |

### D. Providers, side panel, new thread

Frames `ProvidersCard`, `Projects`, `States` (side panel), `WsNew` (the reasons only).

| Answer | Change |
|---|---|
| Item 8 | Git in its own **Tools Saffron runs** card under the providers. |
| Providers | Git's reasons, older git (ADR 0045) with **Use this git anyway**; the CLI's four missing sentences. |
| Side panel and footer | Keychain unavailable / locked with the `danger` dot; Claude Code not checked with the ring; the footer row is always a button to Providers. A thread of a missing project offers **Delete this thread…**. |
| DQ-53 | The three worktree reasons. |
| Popover | Width 240 to 360; branch ages ("now", "12 min", "3 h", "2 d", "5 w", then the date). |

### E. Agents and skills

Frames `AgentsMarkdown`, `AgentsSheet`, `Agents`.

| Answer | Change |
|---|---|
| Item 9, DQ-87 | **Import from a folder…** on the side panel; the 600 px import dialog with a row per finding, each opening to its names; Import / Import as written / **Import and rewrite**; nothing found. |
| Item 10, DQ-88 | Gutter, 3 px accent bar beside changed lines; "Unsaved changes" with Discard and a filled Save; "Saved"; Ctrl+S; a refusal names its line and tints it; changed on disk with Reload; Try in a thread unavailable while there are changes; the side-panel row's accent dot. A skill opens its SKILL.md here. |

## Not built in this round

- DQ-23's extras (for later, the delta says).
- The side-panel row's context menu stays GTK's native menu (accepted until the popover can be a context menu).
