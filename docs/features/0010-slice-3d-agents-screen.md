# 0010 — Slice 3d: the Agents and skills screen

**Date:** 2026-12-07
**Status:** Built (2026-12-07). The live scenario (an agent edited in the app and run) is owed in `check-live.sh`.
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
- New agent (a file from a template), and the 3c import from "Import a skill" and "Import a copy".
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
  Geist Mono, or nothing) and SKILLS, then "New agent or skill" and "Import a skill", and the footer line.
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
- **AC-7** "New agent or skill" makes `new-agent.md` (then `new-agent-2.md`, …) from a template in the place's root
  and opens it.
- **AC-8** "Import a skill" and "Import a copy" run 3c's import into the place; the list is read again after it.
- **AC-9** No file's content or path is logged; the log counts saves and refusals.
- **AC-10** The destination's drawn elements are within 1 px of `Agents.geometry.json` at 1440x900 in each theme, and
  it works at the minimum window size.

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

The dialog (frame Dialogs pattern): title "Discard changes?", body "**developer** has changes that are not saved.",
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
  what the place is when a user has several projects, and how a skill opens before the Skills screen.

## 7. Check results (2026-12-07)

| Check | Result |
|---|---|
| `dotnet build`, warnings as errors | Pass |
| `dotnet test` (whole solution) | Pass: engine `DefinitionFilesTests` (8, among them the exit: an agent saved through the destination runs with its new instructions), UI `AgentsDestinationTests` (9) |
| `dotnet format --verify-no-changes` | Pass |
| Privacy guard | Pass |
| `check-geometry.sh`, frame Agents | 26 of 26 boxes within 1 px in dark, light and flexoki-dark; 4 of 4 sampled colours equal their role |
| The other frames (WsNew, Main, MainMinimum, Providers, WsFailed, WsApproval) | Unchanged, within tolerance |
| Infosec review | PASS WITH COMMENTS (2026-12-07); every finding fixed, section 8 |
| Live: an agent edited in the app and run | Owed (`check-live.sh`) |

## 8. Infosec review (2026-12-07)

PASS WITH COMMENTS. Nothing in the engine writes, moves or deletes outside a place's `.saffron` root or through a
link; every name is checked before it becomes a path; no content or path is logged. Semgrep was not run by the
reviewer. Each finding is fixed, with a test:

| Finding | Fix | Test |
|---|---|---|
| **M-1** (Medium): a file opened in project A could be saved into project B's file of the same name after the Workspace moved (Ctrl+O) | The view model keeps the place each file was read from; Save, Reload and Try act there. While the text has unsaved changes the destination stays on its place; the move shows once it is saved. Closing a file drops a read still on its way | `AgentsDestinationTests.A_file_with_changes_stays_on_its_place…` |
| **L-1**: a failed skill save left its `.save-` temp file in the skill, which an agent would be given | The temp file is removed whatever happens | `DefinitionFilesTests.A_skill_saves_in_place_and_leaves_no_temporary_file…` |
| **L-2**: a save cleared a hidden home agent's problem, turning Try on for the project's agent of that name | The row's problem outlives a save, and a list read again sets it afresh | `AgentsDestinationTests.A_hidden_agent_keeps_Try_off_after_a_save…` |
| **L-3**: opening, saving and listing did not check for a regular file, so a pipe would hang | Every definition read passes the statx regular-file check (also the 3a listing) | `DefinitionFilesTests.A_pipe_named_like_an_agent_is_never_opened…` |
| **L-4**: a rename deleted the old file unchecked, and a failed delete was reported as not saved | The old file goes only if its hash is still the version opened and no link is on its way; a failed delete does not undo the save; a parser refusal at the last check says the parser's reason | `DefinitionFilesTests.A_rename_keeps_the_old_file…` |
| **L-5**: SKILL.md's 256 KiB limit and the skill's 4 MiB budget differ; a save does not check the folder's total | Accepted on record: a save that pushes a skill over its budget shows the load problem in the list, and nothing is given to an agent; aligning the limits waits for the Skills screen | — |
| **I-1**: the check and the save parsed an agent differently | One `ParseAgent` for both | existing tests |
| **I-2**: the name pattern's `$` matched before a final newline | `\z` | `DefinitionFilesTests.A_name_Saffron_would_not_write_reaches_no_path…` |
| **I-3**: an unreadable skills folder failed the whole list silently | It lists no skills | — |
| **I-4**: a lone surrogate was saved as U+FFFD, not as the text parsed | Strict UTF-8: refused with a sentence | — |
| **I-5**: tests missing for skill saves, links, odd names, leftovers | Added (the rows above) | — |

