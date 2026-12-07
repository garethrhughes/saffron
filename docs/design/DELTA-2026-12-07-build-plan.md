# Building the 2026-12-07 design answers

How the answers in [DELTA-2026-12-07-design-answers.md](DELTA-2026-12-07-design-answers.md) are built, on `main`, in
five streams that touch different files. Each stream first checks its answers against `src/` (an answer marked "As
built" that the build does not match is built as a change, and listed in its stream's report), then builds, tests and
checks its frames. Where an answer's text and a frame disagree, the frame wins (the delta says so). The sentences are
used as the delta writes them, contractions included; vendor words stay in the adapter (AGENTS.md).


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

## Status (2026-12-07)

All five streams are built and merged on `main`; ADR [0049](../decisions/0049-applying-the-2026-12-07-design-answers.md)
records what changed outside the UI. Build, 4,248 tests, format, the privacy guard, the geometry check (WsNew, Main,
MainMinimum, Providers, WsFailed, WsApproval, Agents, and the new AgentsMarkdown and ThreadReturned, in three themes)
and the drive scripts for slices 1 to 2d pass. The WsFailed known design defect is gone (raised buttons are 33 px). The
infosec review passed with comments (one Medium, five Lows), all fixed.

The third round ([DELTA-2026-12-07-design-answers-3.md](DELTA-2026-12-07-design-answers-3.md)) is built apart from the
import dialog (DQ-106, DQ-107) and the Agents View segment weight (DQ-93), which other streams own: Events always in ⋯
(DQ-89), drawn tooltips with their keys (DQ-92), the overlaid panel's shadow and close button (DQ-91), the engine's
bound in "More than 20,000 files changed" (DQ-95), the JSON view and links (DQ-100, DQ-101) and every git state as a
row with Stop using it (DQ-105). ADR 0049's third-round lines record the engine changes.

Left:

- The splitter and a remembered panel width (DQ-9); Terminal in the header (a later slice), so the last narrowing step,
  and Terminal going first in ⋯ when it leaves the row (DQ-89), are checked by unit tests only or not at all.
- Drawn tooltips cover the thread header (Changes and the location chip); the Agents screen's Form, Try and Save, the
  top bar's needs-you pill and a tool row's target still use the platform's tooltip.
- No geometry expectations for the Tools Saffron runs card, the ⋯ menu, the popovers or a tooltip; Details draws its
  states as illustrations, not app screens, so it has no geometry file the app can be compared with.
- AgentsMarkdown compares y, w and h only for View, Form and Discard (GTK draws text widths in whole pixels; two frames
  draw the group 0.5 px apart, DQ-93; the weight is another stream's).
- New design questions from the third round go to the designer note: the ⋯ menu's width (Details and Dialogs draw 240,
  ThreadHeader 260; built 240), the overlaid panel's background (Details draws panel-bg, the docked frames surface;
  built surface), and short JSON arrays (Details keeps them on one line; built one value per line).

## Added after review (2026-12-07)

The delta's last section ([design answers 3](DELTA-2026-12-07-design-answers-3.md#added-after-review-the-agents-and-skills-side-panel-and-a-simpler-import))
is built:

- **The side panel.** Agents and Skills headings in `Text.PanelHeading` (Geist 600, 12.5, title ink) with the count in
  Geist Mono 11 on the baseline; New agent ends the Agents list and New skill the Skills list, each making its file
  without asking (the "New agent or skill" choice, DQ-108's placeholder, is gone); a 1 px divider, inset 9 with 10
  above and below, before Skills and before Import from a folder…, whose arrow now points up out of the tray.
  `AgentsPanelView`, `Metrics.Agents.Section*`. Agents, AgentsMarkdown and Skills are within 1 px in three themes.
- **The import dialog.** Three rows (`ImportSentences.Findings`): what comes in (agents, then skills; the shared-files
  skill says "from RULES.md, rules/, templates/"), "things left out or changed on the way in" with one line per kind
  in the frame's order (DQ-107's two kinds among them, and a skill's git folder), and the flagged lines in warn. The
  first row starts open only when it is the only row. With flagged lines, `DialogCheck` "Add an "In Saffron" note to
  those files", on; Import with it on rewrites (`ImportChoice.Rewrite`), off imports as written. Cancel has focus.
- **The checkbox** is a new part of `DialogRequest`: a keyboard stop between the findings and the buttons; Enter or
  Space turns it (`KeyNames.Space`); `DialogPresenter.AskAsync` answers with the button and the box
  (`DialogAnswer`). The dialog's old `Note` line is gone.
- Rows pad 9 above and below as the simplified frame draws them (the "Nothing flagged" frame still draws 7: built 9
  for both, one dialog). A count's 22 px column is fixed, as GTK ignores a label's minimum width in an Auto column.
- The lines of the second row are sentences, so they are Geist 12, not Geist Mono (ADR 0015); names stay Geist Mono.
- The dialog has no geometry expectations (the AgentsSheet frame is an answer sheet); it was checked by eye on the
  Agents fixture, open and closed, checkbox on and off.

## Open after the slice 3 code review

- **DQ-125** (designer) The Claude Code row's sentence when the CLI found is a script, not a program (a CLI installed
  with npm is one): built as "This Claude Code is a script, not a program, so Saffron won't run it.", following git's
  matching sentence (DQ-105).
- **DQ-126** (designer) The Claude Code row's sentence when the CLI found didn't answer with its version: built as
  "This Claude Code didn't answer with its version, so Saffron won't run it.", following git's matching sentence (DQ-105).

## Open after the slice 3 code review's Minors and nits

Raised while fixing review 0001's Minors and nits ([ADR 0054](../decisions/0054-fixing-slice-3s-code-review-the-minors-and-nits.md)).
Each is built as written here, and stays a placeholder until the designer answers.

- **DQ-128** (designer, behaviour) **Reload with unsaved changes.** When the open agent or skill file changed on disk
  while it has unsaved edits, the line shows the warn triangle, "The file changed on disk since you opened it." and
  **Reload** only (DQ-88); Save and Discard are hidden, and Reload drops the edits without asking (review 0001, 3d m4).
  Should Reload ask first ("Discard changes?" as leaving does), or should the line also offer a way to keep the edits
  (Save over it, or copy them)? Not changed until answered.
- **DQ-129** An agent with skills but no Read in its tools no longer loads: the problem on its `skills` line, "skills
  needs Read in tools: the agent reads a skill with it." (agent chip, start refusal, Agents and skills row; 3a m-1).
- **DQ-130** An agent whose `model:` the provider does not offer: "The model {name} is not one this provider offers."
  (same places; 3a, infosec L-1 of 3a).
- **DQ-131** Reasons sent to the agent when its returned JSON holds text that is not valid (a lone surrogate): "{field}
  is not valid text." and "The reply is not valid text." (3b m1; the agent sees them, and the step's problems keep them).
- **DQ-132** The failure card's paragraph when the first reply missed its fields and there was no session to ask again
  in: "The agent didn't return the fields it declares." (3b n6; the card no longer says it was asked twice).
- **DQ-133** The import dialog, Close only, when an import wrote some files and then failed: "A file couldn't be written
  to {.saffron/ | ~/.saffron/}, so the import stopped part way. Imported: {names}." Names cut after 5 with "and N
  more" (3c m-2).
- **DQ-134** The last line of a transcript tool row refused because Saffron couldn't read what a command does with
  git: "Saffron couldn't tell what this command does with git, so it didn't run it." (design answers m-3).
- **DQ-135**, **DQ-136** Dialog titles when New agent or New skill makes nothing: "The agent wasn't made", "The skill
  wasn't made"; the body is the refusal's existing sentence, Close (3d m2; it no longer writes into the open file's
  line).
- **DQ-137** What a screen reader says for an Agents or Skills row: "{name}, selected. Unsaved changes" (3d m6; built
  from the existing ", selected" and unsaved wording).
- **DQ-138** The tooltip of a skill file Saffron can't open: "Saffron can't open this file: it's a link, a folder it
  can't read, not a regular file, or its name has a hidden character or a colon, or ends in a dot or a space." (3e
  step 1 m1, m2).
- **DQ-139** Safety on a skill's page when its files could not all be read: "An imported skill can carry code. Saffron
  couldn't read all of this one's files, so it can't say whether this one has any." (3e step 2 m-3).
- **DQ-140** Under Add a file's path box when part of the path is a file: "{path} is a file, not a folder." (3e step 1
  n7).
- **DQ-141** A line of the import preview's second row: "N agent(s) left without the shared rules, as it has (they
  have) no Read to read them with: {names}" (an imported agent with no Read is written without `engineering-rules`).
- **DQ-142** The problem on an agent's `model:` line when the provider's model list can't be read: "Saffron couldn't
  get this provider's models, so it can't check {model}."
- **DQ-143** Dialog title when Duplicate makes no copy: "The skill wasn't copied" (body as DQ-135).
- **DQ-144** A skill's name already taken (Duplicate, New skill): "Not saved: a skill of that name is already there."
