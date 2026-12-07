# 0011 — Slice 3e: a skill's files

**Date:** 2026-12-07
**Status:** Built (2026-12-07); infosec passed with comments, fixed (2026-12-07).
**Source:** Manual: Gareth Hughes, 2026-12-07, three problems found using 3d ([feature 0010](0010-slice-3d-agents-screen.md)):
a skill shows only its SKILL.md and none of its subfolders; "New agent or skill" only makes an agent; Import from a
folder… cannot take a skill folder (a folder with a SKILL.md in it). Also the import dialog's DQ-106 and DQ-107 answers
(`docs/design/DELTA-2026-12-07-design-answers-3.md`). Decisions below are accepted on record under
[ADR 0042](../decisions/0042-what-comes-to-the-owner.md): each follows the Skills frame, the 3a limits, or is a
placeholder for a design question (DQ-108, DQ-109).
**Related proposal:** [0001](../proposals/0001-architecture-plan.md), section 16 (slice 3)
**Related decisions:** [0005](../decisions/0005-app-data-sqlite-and-saffron-files.md),
[0015](../decisions/0015-design-fidelity.md), [0048](../decisions/0048-slice-3-in-four-parts.md)

## Summary

A skill is a folder: its SKILL.md and the files beside it, in subfolders too. Opening a skill now opens its own page
(`Skills.dc.html`): the folder in the header, the agents that carry it, and its files in a column beside the editor.
Each text file opens in the same editor as an agent and saves into its own file, inside the skill's folder only. A
file that is not text, or is too large, says so and does not open. Add a file makes a new empty file in the skill.
New skill, at the end of the Skills section, makes `skills/new-skill/SKILL.md` from a template without asking (DQ-108). Import from a folder
takes a folder with a SKILL.md in it and imports that one skill, with its subfolders, through the same preview dialog.

## Scope

**In scope**
- The engine: list a skill's files, read one, save one, add one, make a new skill; import a single skill folder.
- The skill's page: header (name, folder), Agents that carry it, the files column with Add a file, the editor and the
  line under it (3d's), and the right column's Import a skill with From a folder.
- New skill at the end of the Skills section, as New agent ends the Agents section (DQ-108's answer).
- The import dialog: DQ-106's nothing-found sentence, DQ-107's row order, "Import a skill" as the title for one skill.
- Checked against `Skills.geometry.json` for what is drawn (section 5).

**Out of scope**
- The frame's description field, Duplicate, Export, "Add" on Agents that carry it, Where this one came from, Safety,
  From a file and From a Git address: later slices; not drawn.
- Renaming or deleting a skill file, and folders without files.
- Binary files: listed, never opened or written.

## Acceptance Criteria

1. A skill's files are listed with their subfolder paths, SKILL.md first, then by path.
   — `SkillFilesTests.A_skill_lists_its_files_with_their_subfolders…`, `SkillsDestinationTests.A_skill_shows_its_folder…`
2. A text file in a subfolder opens in the same editor and saves into its own file, never outside the skill's folder.
   — `SkillFilesTests` (saves, `..`, rooted, backslash, reserved names, links on the way), `SkillsDestinationTests.A_file_in_a_subfolder_opens…`
3. A binary, oversized (over 256 KiB) or unreadable file says why and does not open. A name Saffron never opens (a part
   ending in a dot or a space, or holding a colon) and a subfolder that cannot be read are listed as unreadable; the rest
   of the skill still shows (review 0001, 3e m1 and m2).
   — `SkillFilesTests` (kinds, `A_file_whose_name_Saffron_never_opens…`, `A_subfolder_that_cannot_be_read…`),
   `SkillsDestinationTests.A_file_that_is_not_text_says_so…`
4. SKILL.md saves as the skill's definition, through Saffron's parser.
   — `SkillsDestinationTests.SKILL_md_saves_as_the_skills_definition`, `DefinitionFilesTests` (3d)
5. Add a file makes an empty file at a path inside the skill and opens it; a taken name says so, and a file on the way
   says it is a file, not a folder (review 0001, 3e n7). It and New skill write a project's skill only while no command
   runs in the project.
   — `SkillFilesTests.A_file_is_added_empty…`, `…A_file_added_under_a_file_says…`, `SkillsDestinationTests.Add_a_file…`,
   `…cannot_be_added_says_why…`, `DefinitionSaveLeaseTests.A_file_is_added_to_a_project_skill_only_after…`
6. New skill makes `skills/new-skill/SKILL.md` (then `new-skill-2`…) and opens it, without asking (DQ-108's answer).
   — `SkillFilesTests.A_new_skill_is_made_from_a_template…`, `SkillsDestinationTests.New_skill_makes_a_skill_and_opens_it_without_asking`,
   `DefinitionSaveLeaseTests.A_new_project_skill_is_made_only_after…`
7. Import from a folder with a SKILL.md imports that one skill, with its subfolders, into the place's `.saffron/skills/`,
   through the same preview and import record, within the 3a limits.
   — `SkillImportTests`
8. Nothing found reads DQ-106's sentence with the picked folder; rows follow DQ-107's order; the cut-description row
   takes its number from `AgentParser.MaxDescriptionLength`.
   — `ImportAgentsTests`, `ClaudeFormatTests`, `DefinitionImportTests`
9. The drawn parts of the Skills frame are within 1 px in three themes. — `check-geometry.sh`, frame Skills

## 1. The engine

`IThreadService` gains five calls; `ThreadEngine.SkillFiles.cs` implements them.

| Call | What it does |
|---|---|
| `ReadSkillAsync(place, skill)` | The skill's `SkillFolder`: shown folder, `SkillFileRow`s (path and kind: Text, Binary, TooLarge, Unreadable) and the ready agents that carry it |
| `ReadSkillFileAsync(place, skill, file)` | One text file as a `DefinitionDocument` (its `File` is the path in the skill) |
| `SaveSkillFileAsync(place, skill, file, text, version)` | Saves one file; SKILL.md goes through the parser as before |
| `AddSkillFileAsync(place, skill, file)` | Makes an empty file |
| `NewSkillAsync(place)` | `skills/new-skill/SKILL.md` from the template, the next free name |

`DefinitionDocument` gains `File`; `AgentListing` in Core gains the skills an agent carries (`SkillUse`).

**Security.** Every path passes `SkillFolderFiles.Resolve`: relative, `/` only, no empty, `.` or `..` part, no NUL, at
most 8 folders deep (the 3a depth), each part at most 255 UTF-8 bytes, no hidden character (`HiddenCharacters`), not the
reserved `.save-` or `.import-` prefixes, not `.git` in any case, no part ending in a dot or a space or holding a colon
(Windows reads `SKILL.md.` and `SKILL.md:x` as `SKILL.md`), and the full path inside the skill's folder. Whether a file
is the skill's `SKILL.md` (and so goes through the parser) is decided by full path, as the file system compares names.
No link is followed: the listing does not enter one, a save refuses a file or folder on the way that is a link, and Add
a file makes folders one at a time refusing links, and takes away the folders it made if it is refused. A save is a temp
file in the same folder, given the old file's mode (a 0600 file stays 0600, an executable stays executable), then a
move; a temp file that cannot be removed is logged by its error code only. A file changed on disk since it was opened is
not overwritten. Limits are 3a's: a file at most 256 KiB, a skill at most 200 files and 4 MiB (a save that would pass
4 MiB is refused, closing 3d's L-5). Text is strict UTF-8 with no NUL. Logs name the kind and the reason, never a path
or text.

A project's `.saffron/` is inside a My-checkout thread's working folder, which its commands can write, while Saffron
writes outside the sandbox (infosec 3e, M-1). So: (a) saving or adding a project skill's file, saving a project agent
(3d's save shared the race), New agent or skill in a project, and an import into a project hold the project folder as a
running command does (`CommandRunner.HoldFolderAsync`), from the link check to the move: they wait for a command
running there to end, and no command starts meanwhile. (b) The file is written where the skill's folder (or the agents
folder) really was when its links were checked: the temp file is made new and checked on the open file (on Linux its
`/proc/self/fd` path) to be inside that folder, and the file is checked again after the move and removed if it is
outside. A file opened for the page is checked the same way. What is left is R-058.

Saffron's own temporary names (`.save-`, `.import-`) and a `.git` folder (or file) are never part of a skill (infosec
3e, L-1 and M-2): the page does not list them, `ReadSkillFilesAsync` skips them, so no agent is given them, a thread
does not copy them, and no import brings them. A `.git/config` can set `core.fsmonitor` to a program that any git run
in the folder then starts, outside the sandbox, and git would take the skill for an embedded repository.

**Import.** `ClaudeImportPlanner` takes a picked folder with a SKILL.md as one skill, named by its `name:` line, read by
`ReadSkillFilesAsync` (the 3a limits, no link). Its files are converted as a 3c skill's are; it lands in the place's
`skills/<name>/` through the same preview, conflicts and import record. A cloned skill's `.git` is left out, with the
preview row "left out: its git folder" naming the skill (infosec 3e, M-2). A refusal's detail can carry a file's name or
a `name:` value from the folder, so it is drawn by the shared hidden-character rule, as 3c's notices are (infosec 3e, L-3).

## 2. The skill's page

As `Skills.dc.html` draws it: the header has the name and the folder (`.saffron/skills/caveman/`) and no buttons; under
it "Agents that carry it" with a chip per agent (or "No agent carries it yet."); the editor box holds a 180 px files
column (FILES, each path in Geist Mono 12, the open one on surface-active) and the editor. The line under the editor and
unsaved-changes handling are 3d's; moving to another file with changes asks first, naming the file. The right column is
Import a skill: From a folder (the import) and the frame's sentence on copying.

## 3. New skill (DQ-108, answered)

Built first as a dialog (Agent or Skill); DQ-108's answer (design answers 3) replaced it: New agent ends the Agents
section and New skill ends the Skills section, and neither asks anything. New skill writes from the template under the
project's lease.

## 4. Add a file (placeholder, DQ-109)

"Add a file" under the files opens a path box (placeholder `references/notes.md`) with Add and Cancel; Enter adds. The
file opens empty. A refusal is one sentence under the box. The frame draws only the item.

## 5. Fidelity

`tests/fidelity/Skills.slice3e.json` on the `Skills` fixture: the shell, the side panel, the main column and header, the
name, the files' editor (x and w), Add a file (x, w, h), the right column, its heading and From a folder. The frame's
description field and buttons are not built, so the editor's y and h are not compared.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | It edits the user's own skill files in place; nothing new is stored or logged |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | A skill's files were already given to the agents that carry it (3a) |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Nothing is deleted |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | No network |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is inferred |

**Result:** No PIA: it edits and imports the user's own skill files, and stores, logs and sends nothing new.

## Risks

- A skill folder's `.git` and Saffron's reserved names are left out: not listed, not counted, not given to an agent, not
  imported (infosec 3e, L-1 and M-2). Other hidden files (`.env`, say) still count toward the 200-file and 4 MiB limits
  and are listed.
- A binary file in a skill is still given to an agent that carries it, as in 3a; Saffron only declines to edit it.

## Open Questions

- **DQ-108** (designer) New agent or skill's choice is not drawn: built as a dialog, Cancel, Skill, Agent. Answered 2026-12-07 (design answers 3, added after review): New agent and New skill end their own sections and ask nothing; the dialog is gone.
- **DQ-109** (designer) Add a file is drawn as an item only: built as a path box under the files with Add and Cancel.
- The files column is flat, each row its full path in the skill; the frame shows a flat list too, with no subfolder.
- DQ-107: the drawn order and the written order differed; the written order (the frame's bullet and the delta's text)
  is built.
