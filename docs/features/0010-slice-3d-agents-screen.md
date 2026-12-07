# 0010 — Slice 3d: the Agents and skills screen

**Date:** 2026-12-07
**Status:** Built (2026-12-07); infosec passed with comments, fixed; the live scenario passes (section 9).
**Source:** Manual: Gareth Hughes, 2026-12-07, "Do 3d now", after 3c ([feature 0009](0009-slice-3c-import.md)) and the
four-part split ([ADR 0048](../decisions/0048-slice-3-in-four-parts.md): "The Agents and skills destination with the
Markdown view of the editor (`Agents.dc.html`), save, 'Try in a thread'; checked against the reference renders").
Decisions below are accepted on record under [ADR 0042](../decisions/0042-what-comes-to-the-owner.md): each follows the
frame, the plan (the Form view is slice 8), or is a placeholder for a design question (DQ-88).
**Related proposal:** [0001](../proposals/0001-architecture-plan.md), section 16 (slice 3 and slice 8)
**Related decisions:** [0005](../decisions/0005-app-data-sqlite-and-saffron-files.md),
[0015](../decisions/0015-design-fidelity.md), [0048](../decisions/0048-slice-3-in-four-parts.md)

## Summary

The rail's Agents and skills destination is built. Its side panel lists the agents and skills Saffron can see for the
place the Workspace is on (the project's `.saffron/` and the home one), as the frame draws it. Choosing one opens its
file in the main column in the Markdown view: the whole file, front matter and instructions, in one editor. Save checks
the text with Saffron's own parser and writes it only when it loads; "Try in a thread" opens a new thread with that
agent chosen. The Form view (the frame's main column) is slice 8; its button is drawn and not yet available.

## Scope

**In scope**
- The destination: the side panel (`aside "Agents and skills"`), the header (name, path, View switch, Try in a thread),
  the Markdown view, the right column's "Used in workflows" and "On disk" sections.
- The engine: list the definitions of a place, read one file, save one, make a new agent.
- Save: Saffron's parser first; a link never followed; a file changed on disk since it was opened is not overwritten.
- New agent (a file from a template), and the 3c import from "Import from a folder…" and "Import a copy" (the labels as
  amended by the 2026-12-07 design answers, DQ-87; first built as "New agent or skill" and "Import a skill").
- Checked against `Agents.geometry.json` for what is drawn (section 6).

**Out of scope**
- The Form view, field by field, and "Add a field", "View as JSON Schema" (slice 8).
- Export (the Skills screen, with skill import from a file or a Git address; slice 8).
- The Safety section: the agent file has no keys for it yet (`allow` is reserved, ADR 0011's worktree default holds).
- Skills: their own screen (`Skills.dc.html`, files of a skill, "Agents that carry it"). 3d opens a skill's `SKILL.md`
  in the same editor.
- Workflows ("Used in workflows" has none until slice 4).

## Acceptance Criteria

- **AC-1** Agents and skills in the rail opens the destination; its side panel lists AGENTS (each with its model in
  Geist Mono, or nothing) ending in "New agent", and SKILLS ending in "New skill", then "Import from a folder…" after a
  divider, and the footer line (delta 2026-12-07, DQ-87: each section owns its New row).
- **AC-2** The list is the place the Workspace is on: a project thread or the new-thread form of a project shows the
  project's agents then the home ones; the Scratchpad shows the home ones only. An agent hidden by the project's, or
  with a problem, is listed; opening it shows the reason.
- **AC-3** Choosing a row shows its name, its path (`.saffron/agents/<name>.md`, or `~/.saffron/...` for the home one)
  and the file's text in the Markdown view. The View switch shows Markdown pressed and Form not available.
- **AC-4** Save writes the text only when Saffron's parser loads it; otherwise nothing is written and the line under the
  editor gives the reason with its line. An agent whose `name:` changed is saved as the new file and the old one goes,
  unless a file of the new name is there. A file changed on disk since it was opened is not overwritten: the line says
  so and offers Reload.
- **AC-5** Leaving a file with unsaved changes (another row, another destination) asks first: Cancel, Discard.
- **AC-6** Try in a thread opens the Workspace on a new thread of the same place with the agent chosen; it is not
  available while the file has unsaved changes or a problem.
- **AC-7** "New agent" makes `new-agent.md` (then `new-agent-2.md`, …) from a template in the place's root and opens
  it ("New skill", feature 0011, makes `new-skill/`). When nothing is made, a dialog says why (review 0001, 3d m2).
- **AC-8** "Import from a folder…" and "Import a copy" run 3c's import into the place; the list is read again after it.
- **AC-9** No file's content or path is logged; the log counts saves and refusals.
- **AC-10** The destination's drawn elements are within 1 px of `Agents.geometry.json` at 1440x900 in each theme, and
  it works at the minimum window size. **Partly unverified** (review 0001, 3d M4): the 1440x900 part passes; the
  minimum window has no geometry expectation to check against (section 10, M4).

## 1. The engine

`IThreadService` gains:

```csharp
Task<DefinitionCatalog> ListDefinitionsAsync(ThreadSource place, CancellationToken cancellationToken);
Task<DefinitionDocument?> ReadDefinitionAsync(ThreadSource place, DefinitionRef definition, CancellationToken cancellationToken);
Task<DefinitionSaveResult> SaveDefinitionAsync(ThreadSource place, DefinitionRef definition, string text, string version, CancellationToken cancellationToken);
Task<DefinitionSaveResult> NewAgentAsync(ThreadSource place, CancellationToken cancellationToken);
```

`DefinitionRef(Kind, Name, Origin)`; `DefinitionDocument(Ref, ShownPath, Text, Version, Problem)` where `Version` is the
SHA-256 of the bytes read; `DefinitionSaveResult` is `DefinitionSaved(Ref, Version)` or `DefinitionNotSaved(Reason,
Detail)` with reasons `Problem`, `ChangedOnDisk`, `NameTaken`, `Unwritable`, `Gone`.

The writer is 3c's: no link at the root, `agents`, `skills` or the target; a temporary file beside the target, then a
move. A skill's `SKILL.md` is written in place in its folder (its name must stay its folder's).

## 2. The side panel

As the frame: the panel title, the AGENTS section label, one row per agent (name; its model at the right in Geist Mono
11, secondary), the SKILLS label, one row per skill, then the two action rows with their icons, and the footer line
over a top border. The selected row is `surface-active` with the title ink at 500. A row with a problem shows its model
place empty; the reason shows when it is opened.

## 3. The main column (Markdown view)

- **Header** (18/24/14 padding, a bottom border): the name (21, 600, title ink), the path (12, secondary), the View
  group (Form, Markdown; Markdown pressed, shown by its fill; both labels at 400 so the group keeps the frame's width;
  Form not available, its tooltip "The Form view comes in a later version."), Try in a thread.
- **Body** (24 padding): the label "Agent file" (or "SKILL.md") as the frame's field labels (12, 500, title ink), and
  one editor as the frame's instructions box (term-bg, border, radius 10, 12/14 padding, Geist Mono 12.5, line height
  1.7) filling the rest. Under it one line: the problem (danger ink) or nothing; "Reload" when the file changed on disk;
  and **Save** at its right (placeholder, DQ-88: the frame's raised button; not available while nothing changed;
  Ctrl+S). Save is not in the header, where it would move the frame's View group and Try in a thread.
- **Right column** (300 wide with its left border inside, as the frame's border-box; 18/20 padding): "USED IN
  WORKFLOWS" with "Not in a workflow yet." (until slice 4); "ON DISK" with the frame's sentence (the home variant: "A
  file in your home .saffron folder, offered in every project.") and "Import a copy" (the frame's small raised button,
  5/10, 12 at 500). No Safety section (out of scope).

## 4. Try in a thread

The shell switches to the Workspace, which selects a new thread of the same place; the form's agent chip is set to the
agent, as choosing it from the list would.

## 5. Unsaved changes

The dialog (frame Dialogs pattern): title "Discard changes?", body "**developer** has changes that aren't saved.",
buttons Cancel (focused) and Discard (danger).

## 6. Fidelity

Fixture `agents` (the design's example content: seven agents, two skills, `developer` open). Expectations
`tests/fidelity/Agents.slice3d.json` list the elements drawn: the shell's, `aside:Agents and skills`, the two action
buttons, `main`, `header`, `h1:developer`, `div:View`, `button:Form`, `button:Markdown`, `button:Try in a thread`,
`aside:Where this agent is used`, `h2:Used in workflows`. Not compared: the Form view's fields (not drawn), Export,
Safety, the workflow rows, and `h2:On disk` and `button:Import a copy`, which sit 28 px higher than the frame because
the two example workflow rows above them are not drawn until slice 4 (Import a copy's own size is the frame's,
99 by 29). Save sits under the editor, where the frame has no element.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | It edits the user's own definition files in place; nothing new is stored or logged |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The files are read by the same agents as in 3a |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | A renamed agent's old file is removed, as the user asked by renaming it |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | No network |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is inferred |

**Result:** No PIA: it edits the user's own definition files in place, and stores, logs and sends nothing new.

## Risks

- A save to a file in a cloned repository writes into that repository's `.saffron/`; the user is editing it on purpose.
- The editor holds the whole file in memory; files are capped at 256 KiB (3a).

## Open Questions

- **DQ-88** (designer) The Markdown view of the agent editor is not drawn: built as the whole file in the frame's
  instructions box, with a Save button in the header and one status line under the editor. Also: where Save lives,
  what the place is when a user has several projects, and how a skill opens before the Skills screen. **Answered
  2026-12-07 and built** (design answers, item 10): a line-number gutter with a 3 px bar beside changed lines
  (`EditorHasNoLineGutter`), the line under the editor (Saved; Unsaved changes with Discard and Save; "Not saved. Line
  n: …" with the line tinted; the file changed on disk with Reload), Try unavailable while there are changes, the
  side-panel dot, and a skill's SKILL.md in the same editor. Checked by `AgentsMarkdown.slice3d.json`; View, Form and
  Discard are compared on y, w and h only (GTK's whole-pixel text widths move the right-aligned groups 1.5 px left).

## 7. Check results (2026-12-07)

| Check | Result |
|---|---|
| `dotnet build`, warnings as errors | Pass |
| `dotnet test` (whole solution) | Pass: engine `DefinitionFilesTests` (8 at the time, among them the exit: an agent saved through the destination runs with its new instructions), UI `AgentsDestinationTests` (9 at the time). After review 0001's fixes (section 10): `DefinitionFilesTests` 17 cases, `AgentsDestinationTests` 35, `AgentsDestinationReviewTests` 11 |
| `dotnet format --verify-no-changes` | Pass |
| Privacy guard | Pass |
| `check-geometry.sh`, frame Agents | 26 of 26 boxes within 1 px in dark, light and flexoki-dark; 4 of 4 sampled colours equal their role |
| The other frames (WsNew, Main, MainMinimum, Providers, WsFailed, WsApproval) | Unchanged, within tolerance |
| Infosec review | PASS WITH COMMENTS (2026-12-07); every finding fixed, section 8 |
| Live: an agent edited in the app and run | Pass: `check-live.sh`, the agents launch (section 9) |

## 8. Infosec review (2026-12-07)

PASS WITH COMMENTS. Nothing in the engine writes, moves or deletes outside a place's `.saffron` root or through a
link; every name is checked before it becomes a path; no content or path is logged. Semgrep was not run by the
reviewer. Each finding is fixed, with a test:

| Finding | Fix | Test |
|---|---|---|
| **M-1** (Medium): a file opened in project A could be saved into project B's file of the same name after the Workspace moved (Ctrl+O) | The view model keeps the place each file was read from; Save, Reload and Try act there. While the text has unsaved changes the destination stays on its place; the move shows once it is saved. Closing a file drops a read still on its way | `AgentsDestinationTests.A_file_with_changes_stays_on_its_place…` |
| **L-1**: a failed skill save left its `.save-` temp file in the skill, which an agent would be given | The temp file is removed whatever happens | `DefinitionFilesTests.A_skill_saves_in_place_and_leaves_no_temporary_file…` |
| **L-2**: a save cleared a hidden home agent's problem, turning Try on for the project's agent of that name | A hiding outlives a save, and a list read again sets the row's problem afresh (a load problem a save clears: section 10, M1) | `AgentsDestinationTests.A_hidden_agent_keeps_Try_off_after_a_save…` |
| **L-3**: opening, saving and listing did not check for a regular file, so a pipe would hang | Every definition read passes the statx regular-file check (also the 3a listing) | `DefinitionFilesTests.A_pipe_named_like_an_agent_is_never_opened…` |
| **L-4**: a rename deleted the old file unchecked, and a failed delete was reported as not saved | The old file goes only if its hash is still the version opened and no link is on its way; a failed delete does not undo the save; a parser refusal at the last check says the parser's reason | `DefinitionFilesTests.A_rename_keeps_the_old_file…` |
| **L-5**: SKILL.md's 256 KiB limit and the skill's 4 MiB budget differ; a save does not check the folder's total | Accepted on record: a save that pushes a skill over its budget shows the load problem in the list, and nothing is given to an agent; aligning the limits waits for the Skills screen | — |
| **I-1**: the check and the save parsed an agent differently | One `ParseAgent` for both | existing tests |
| **I-2**: the name pattern's `$` matched before a final newline | `\z` | `DefinitionFilesTests.A_name_Saffron_would_not_write_reaches_no_path…` |
| **I-3**: an unreadable skills folder failed the whole list silently | It lists no skills | — |
| **I-4**: a lone surrogate was saved as U+FFFD, not as the text parsed | Strict UTF-8: refused with a sentence | — |
| **I-5**: tests missing for skill saves, links, odd names, leftovers | Added (the rows above) | — |

## 9. The live check (2026-12-07)

`scripts/fidelity/check-live.sh` has a fourth launch, `agents`, for slice 3 (features 0007 to 0010): the real app, the
real CLI on Haiku, a second throwaway project with an agent written by hand and a copy of this repository's `.claude/`,
and a HOME of its own (no `~/.saffron` of the user's is read or written). `PHASES=agents` runs it alone.

| Check | What it shows |
|---|---|
| S3-A | An agent chosen on the chip runs with its instructions (its line is in the file it wrote), model (haiku) and tools; the thread copied it |
| S3-B | It returns its declared fields, and the thread shows them |
| S3-C | Import from the side panel writes the Claude-format agents and the shared rules; the imported developer returns the role table's five fields (slice 3's exit, in the app) |
| S3-D | The agent edited in the Markdown view is saved with Ctrl+S; Try in a thread runs it, the thread's copy is the saved file, and the model followed the new line (3d's exit) |

All passed (CLI 2.1.337). Building the check found three defects, each fixed with a test:

- **Opening a second file froze the app.** The GTK4 backend's `Editor` loops on the UI thread when its non-empty text
  is replaced by other non-empty text; through empty it does not. `Saffron.UI/Controls/EditorTextReplacement.cs`, set by
  the Linux head (src/Saffron.Platform.Linux/README.md). Discard, which puts the saved text back, had the same freeze.
  After the replacement the old text's marks can stay drawn until the next redraw (cosmetic; any input clears them).
- **Starting a thread in a new worktree could end the app** (slice 2's code): the start disposed its cancellation
  source, and when the engine selected the new thread before the form's posted end ran, the form cancelled the disposed
  source. `NewThreadViewModel` lets go of the source first, and a cancel that loses the race is ignored.
- **The live report's cost read $0**: the database was copied without its write-ahead log. It is copied through
  SQLite's backup now.

Found, not changed (a decision for the owner, item 1 of the report): an agent with `tools: [Write]` and no `Read`
cannot write anything on CLI 2.1.337, which takes the `Read` deny that narrows its tools as covering the file to be
written. The check's agent lists `[Read, Write]`.


The full run (all four launches, CLI 2.1.337, Haiku, 2026-12-07): 43 of 46 checks passed, 2 skipped as not needed,
estimated cost $0.087 over 15 turns. The one failure, "nothing is left in this repository", was these fixes being
written while it ran; the agents launch alone was clean.

**Infosec review of these fixes (2026-12-07): PASS WITH COMMENTS**, no Critical, High or Medium.

| Finding | What was done |
|---|---|
| L-1 The CLI writes the run's throwaway task text into its own login folder (history and the like) | Said in the script's header, with how to use a separate login folder |
| L-2 `AGENTS_PRIVATE_HOME=` silently used the real HOME | Only `1` or `off` is accepted; `off` says so |
| L-3 Paths spliced into `bash -c` and into `state.json` (only the developer's own paths reach them; predates this) | Accepted on record |
| L-4 A posted end cleared whichever start was current | The end applies only to its own start |
| L-5 The editor's brief empty text goes through a two-way binding | Accepted on record: S3-D shows the reopened text is the file |
| I-1 A refresh can overwrite keystrokes typed during its read (predates this) | Accepted on record |
| I-2 The throwaway root takes the default umask | Accepted on record (single-user machine, unguessable name) |
| I-3 A failed database copy was silent | It prints a line |
| I-4 The editor switch is global to the UI tests | The Agents tests share its test collection |

## 10. Code review fixes (review 0001, 2026-12-07)

Slice 3's code review ([review 0001](../reviews/0001-slice-3-code-review.md), section "Slice 3d") found four Major
problems here. Each is fixed test first:

| Finding | Fix | Test |
|---|---|---|
| **M1** Fixing a broken agent and saving still showed its problem, and Try in a thread stayed off | A save that loads clears the open file's problem and its row's load problem; only a hiding (the list's row says `Hidden`) outlives it. Every save reads the list again, so a problem that remains (a skill the agent names still missing) comes back from the list | `AgentsDestinationTests.Saving_a_broken_agent_that_now_loads_clears_its_problem_and_Try_comes_back`, `…A_broken_agent_saved_so_it_loads_keeps_no_problem_when_the_list_is_read_again`, `DefinitionFilesTests.A_row_hidden_by_the_projects_of_the_same_name_says_so_and_a_broken_row_does_not` |
| **M2** A listed agent that cannot be read (over 256 KiB, not UTF-8, a link, gone) opened to nothing: the reason was set on the line under the editor, which is drawn only with a document | The row stays selected and, where "Choose an agent or a skill." would be, says why: its row's own problem, else "The file is gone, or cannot be read." (the existing sentence; a hiding, or a skill's other file, says that sentence too). No new wording | `AgentsDestinationTests.A_listed_agent_that_cannot_be_read_stays_chosen_and_says_why_without_a_file`, `…A_listed_agent_gone_since_the_list_was_read_says_so`, `…A_hidden_agent_whose_file_cannot_be_read_says_the_file_cannot_be_read` |
| **M3** A save waiting on the command lease (a command running in the project) was applied to whatever file was open when it landed: Discard did not discard, the saved text and version went wrong, and a rename could put one file's name on another's text | The save notes the file it is for and applies its result to that file only. While it waits, nothing opens another file (a row, a skill's file, Add a file, New agent, New skill, Duplicate, Import again and Reload do nothing) and Discard is not available; leaving the destination goes without asking, the file stays open, and the save lands on it. No new wording: there is no "Saving…" state | `AgentsDestinationTests.A_save_that_lands_after_another_file_opened_leaves_that_file_alone`, `…Choosing_another_file_while_a_save_waits_does_nothing_and_the_save_lands_on_its_own_file`, `…Discard_is_not_available_while_a_save_waits`, `…Leaving_the_destination_while_a_save_waits_goes_without_asking_and_the_save_still_lands` |
| **M4** AC-10's minimum window size had no evidence | Run, recorded below; AC-10 is marked partly unverified | — |

The review's minors and nits (m4, Reload discarding unsaved edits without asking, is the designer's: it touches DQ-88,
and Reload is unchanged):

| Finding | Fix | Test |
|---|---|---|
| **m1** Discard in the leave dialog put the saved text back but left the refusal on the line under the editor and its line tinted | The dialog's Discard does what the Discard button does: the line goes back to the file's own problem, or Saved | `AgentsDestinationReviewTests.Discard_in_the_leave_dialog_clears_the_refusal_with_the_changes` |
| **m2** New agent that made nothing wrote why on the open file's line, where it stayed and kept Try off | A dialog says why, titled "The agent wasn't made" or "The skill wasn't made" (placeholder wording for the designer), with a Close button; the open file's line is left alone | `…A_new_agent_not_made_says_why_in_a_dialog_and_leaves_the_open_files_line_alone`, `…A_new_skill_not_made_says_why_in_a_dialog`, `AgentsDestinationTests.New_agent_opens_the_file_made_and_a_failure_is_said` |
| **m3** A list read again (showing the destination again, an import) never read the open file again, so a file changed on disk showed stale text and its save was refused | When the open file has nothing unsaved and no save is on its way, it is read again; the text read replaces it only if it changed on disk and nothing was typed meanwhile | `…A_list_read_again_reads_the_open_file_again_when_it_has_no_changes`, `…A_list_read_again_leaves_a_file_with_changes_as_typed` |
| **m5** After a move held by unsaved changes, Discard left the destination on the old place, and New agent and the import acted there | Discard shows the Workspace's place at once; New agent, New skill and the import act where the Workspace is unless a file there has unsaved changes | `…Discarding_the_changes_that_held_a_move_shows_the_Workspaces_place`, `…New_agent_after_the_leave_dialogs_Discard_makes_it_in_the_Workspaces_place`, `…Import_after_Discard_lets_a_held_move_go_imports_into_the_Workspaces_place` |
| **m6** The View switch's pressed button, and a row's chosen and unsaved state, were shown only by sight | A row says "developer, selected" and ". Unsaved changes" while it has them; the View switch says "Markdown, selected" and Form gives its tooltip as its hint (the pattern of the Changes scope buttons, DQ-100) | `…A_row_says_whether_it_is_chosen_and_whether_it_has_unsaved_changes`, `…The_View_switch_says_Markdown_is_pressed_and_Form_is_not` |
| **m7** This document's labels, the dialog's wording and the test counts were stale | Updated (AC-1, AC-7, AC-8, section 5, section 7) | — |
| **n1** The Workspace's place was read off the UI thread when a list was read again after an engine call | `RefreshAsync` reads it through a post to the UI thread, whoever calls it | `…The_Workspaces_place_is_read_on_the_UI_thread_only` |
| **n2** New agent and New skill refusals were not logged (AC-9) | Counted as a refused save is, by the reason code only; no name or path | `DefinitionFilesTests.A_new_agent_or_skill_not_made_is_logged_by_its_reason_without_a_path` |

**AC-10 at the minimum window (2026-12-07, M4).** `scripts/fidelity/check-geometry.sh` (default frames, three themes,
1 px tolerance) passes at 1440x900: Agents 29 of 29 boxes and AgentsMarkdown 32 of 32 within 1 px in dark, light and
flexoki-dark, every sampled colour equal to its role. The script has no run of the Agents destination at the minimum
window, and there is no expectation for one: no designer frame draws Agents at 960 by 640, and there is no
`tests/fidelity/AgentsMinimum*.json` (the one minimum-window expectation, `MainMinimum.reference.json`, is the
Workspace's). So it was run by hand: `SCREEN_W=960 SCREEN_H=640 scripts/fidelity/run-headless.sh <dir>
--fidelity-fixture Agents|AgentsMarkdown --theme dark|light|flexoki-dark` (Debug build, Xvfb, 1x), six runs. Every run
drew the window; every element box dumped (39 for Agents, 41 for AgentsMarkdown) lies inside 960 by 640; and the
captures, looked at by eye, show the rail, the side panel (all seven agents, both skills, New agent, New skill, Import
from a folder…, the footer), the header (name, path, Form and Markdown, Try in a thread), the editor with its wrapped
lines and the line under it (Saved; Unsaved changes with Discard and Save), and the right column, with nothing cut or
overlapping in the destination. One overlap is in the top bar, not the destination: the fixture's own "FIXTURE … not
your real data" marker, drawn only on a fixture, lies over the right end of the search box (its "Ctrl K") at 960 wide;
at 1440 it does not. What is missing: an expectation of the boxes at the minimum window (a designer frame, or a regression guard
written from the design's rules as `MainMinimum.reference.json` is) and its run in `check-geometry.sh`; without it this
is an observation, not a comparison.
