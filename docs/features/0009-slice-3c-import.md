# 0009 — Slice 3c: import from a folder

**Date:** 2026-12-07
**Status:** Built on `main` (2026-12-07): Core's Claude-format adapter and planner, the engine's preview and import (migration 0007), the agent list's import item and the preview dialog (placeholders, DQ-87). **Slice 3's exit is met** (V3c-2, live). Infosec passed with comments, all fixed (section 11). Slice 3's code review (review 0001) found one Major, fixed in 1cbff10, and its Minors and nits are fixed too (section 12).
**Source:** Manual: Gareth Hughes, 2026-12-07, "Continue to 3c", after 3b
([feature 0008](0008-slice-3b-declared-output.md)) and the four-part split
([ADR 0048](../decisions/0048-slice-3-in-four-parts.md)). Decisions below are taken on his behalf and accepted on record
under [ADR 0042](../decisions/0042-what-comes-to-the-owner.md): each follows the approved plan (proposal 0001, section
11, "Getting the existing agents into Saffron"), the Skills frame ("Importing copies it into .saffron/skills/. The
original is left alone and later changes to it don't follow."), or is a placeholder for a design question (DQ-87).
**Related proposal:** [0001](../proposals/0001-architecture-plan.md), sections 7 and 11 (G14, G15)
**Related decisions:** [0005](../decisions/0005-app-data-sqlite-and-saffron-files.md),
[0012](../decisions/0012-git-snapshots-and-publish.md), [0048](../decisions/0048-slice-3-in-four-parts.md)

## Summary

The user picks a folder of Claude-format agents (a `.claude` folder, or a folder that holds one) and Saffron copies
them into its own files: each agent becomes `.saffron/agents/<name>.md` with an explicit tool list and a declared
`returns:` block from a role table, the shared rule files (`RULES.md`, `rules/`, `templates/`) become one skill,
`engineering-rules`, that every imported agent carries, and the agents' relative links to those files are rewritten to
it. Lines that conflict with Saffron (branches, commits, pushes, pull requests, `<base>...HEAD`, the GitHub MCP server)
are counted and shown before anything is written; the user imports them as written or with Saffron's rewrite. Where
each file came from and its hash are kept, so importing again updates a file the user has not changed and keeps one
they have. **Slice 3's exit:** the imported `developer` agent runs in a thread and returns valid JSON.

## Background / Motivation

ADR 0005 settles that Saffron reads only its own files; import is the one bridge, an action the user takes, and it
copies. The owner's agents exist today as `.claude/agents/*.md` with shared files beside them; they return prose (G14)
and link to `../RULES.md` (G15), so a plain copy would neither declare output nor find its rules.

## Scope

**In scope**
- Core: a Claude-format reader and converter (pure), a planner that reads a chosen folder within limits, and a writer
  into a definition root that never follows a link; the import's origin kept in `saffron.db`.
- The engine: preview an import (what would be written, skipped and flagged), then import it, as one call each.
- UI: "Import agents from a folder…" at the foot of the agent chip's list, the folder picker, and one dialog with the
  preview; placeholders until the Agents and skills screen (3d) and the designer's answer (DQ-87).
- The engine harness: an `import` command, for the live exit check.

**Out of scope**
- Import from a file (`.zip`, `.skill`) or a Git address, and "Import a skill" from a single skill folder (3d, with the
  Skills screen; the plan's slice 8 has Git import).
- "Where this one came from" and "Import again to update" as screens (3d); 3c keeps the data and updates on re-import.
- Export (3d). MCP configs (slice 6). The "Feature cycle" workflow template and a `feature-intake` agent (slice 4).

## Acceptance Criteria

- **AC-1** Picking a folder that holds `agents/*.md` (or one hidden folder that does, such as a project's `.claude`) shows a preview before anything is
  written: the agents to import, the skill made from the shared files, what is skipped and why, and the number of lines
  that conflict with Saffron. Cancel writes nothing.
- **AC-2** Each imported agent is a Saffron agent file that loads without a problem: `name` and `description` kept
  (description made one line); `tools:` mapped to Saffron's names, tools Saffron does not offer left out and named in
  the preview, and no `tools:` written as Saffron's full list; `model:` kept when the provider lists it, otherwise left
  out and named; other keys left out; the body kept.
- **AC-3** An agent whose name is in the role table gets that `returns:` block; any other gets `{ summary }` and is named
  in the preview as returning only a summary.
- **AC-4** `RULES.md`, `rules/` and `templates/` beside the agents become the skill `engineering-rules`, and every
  imported agent that lists Read carries it (one without Read is written without it, its links counted, and the preview
  says so: Read is never added; review of the 0001 fixes, item 1); a Markdown link in an agent to `../RULES.md`, `../rules/...` or `../templates/...` is
  rewritten to `engineering-rules/...`; a relative link to anything else is kept and counted in the preview.
- **AC-5** `create-feature` and `jira-feature` are not imported (they drive other agents; Saffron's workflows do that)
  and the preview says so.
- **AC-6** With the "In Saffron" note chosen (the dialog's checkbox, on by default; first built as an "Import and rewrite"
  button, section 7), each file with a conflicting line starts with Saffron's fixed "In Saffron" note and
  `<base>...HEAD` reads `HEAD`; without it the files are written as converted, nothing else changed.
- **AC-7** Into a project, files go to the project's `.saffron/`; from the Scratchpad, to `~/.saffron/` (every project).
  An existing file is replaced only when it was written by an earlier import and is unchanged since; otherwise it is
  kept and the preview says so. A link anywhere from the root down is refused and nothing is written there.
- **AC-8** Each written file's origin (the source file and its hash, the written hash, the time) is kept in `saffron.db`.
- **AC-9** The source folder is read within the 3a limits (no link followed, sizes capped, UTF-8, the YAML limits); a
  source file with a problem is skipped and named, and the others still import. The source is never written.
- **AC-10** Nothing of a file's content or a source path is logged; the log counts agents, skills and lines.
- **AC-11** (exit) The imported `developer` agent runs in a thread with the real CLI and returns JSON that passes its
  declaration.

## 1. The source folder

The chosen folder `F` is read as:

| What | Where | Becomes |
|---|---|---|
| Agents | `F/agents/*.md`; if there is none, the one hidden folder of `F` that has `agents/` (a project's `.claude`; `F` below then means that folder). The folder's name is not written in Core (the vendor-words rule) | `agents/<name>.md` |
| Skills | `F/skills/<name>/SKILL.md` and the files beside it | `skills/<name>/`, as they are |
| Shared files | `F/RULES.md`, `F/rules/**`, `F/templates/**` | the skill `engineering-rules` |

Nothing else under `F` is read. A folder with no agent and no skill is "Nothing to import here" and writes nothing.

Limits are 3a's (feature 0007, section 1.4): an agent file at most 256 KiB, a skill (and the shared files together) at
most 200 files, 8 levels and 4 MiB, no link followed or entered, strict UTF-8, the YAML limits. At most 100 agents and
100 skills are read; more is a problem with the folder.

## 2. Converting an agent (the Claude-format adapter)

| Claude front matter | Saffron |
|---|---|
| `name` | `name`; must already be a Saffron name and the file's name, otherwise the agent is skipped with the reason |
| `description` | `description`, whitespace runs made one space; over 1,024 characters is cut at the last sentence end before it and named (500 until 2026-12-07, changed to match the Agent Skills standard) |
| `tools: A, B` or `[A, B]` | Saffron's `Read`, `Grep`, `Glob`, `Edit`, `Write`, `Bash` in that order; `MultiEdit` is `Edit`; any other (`WebFetch`, `Task`, an `mcp__` tool) is left out and named |
| no `tools` | `[Read, Grep, Glob, Edit, Write, Bash]` (the plan: "a missing `tools:` becomes an explicit full list") |
| `model` | kept when the provider's model list has it; `inherit` and an unknown one are left out (the latter named) |
| anything else (`color`, …) | left out |
| — | `skills: [engineering-rules]` when that skill is imported and the agent's tools list Read; `returns:` from the role table |

The body is kept byte for byte, except the link rewrite (section 4) and, when chosen, the rewrite of section 5.

**The role table** (G14; the plan's proposal, fitted to the 3a types, which have no optional field: a file an agent may
or may not write is `paths`, empty when none):

| Agent | `returns:` |
|---|---|
| `architect` | `summary: text`, `needs_proposal: boolean`, `proposal: paths`, `has_ui: boolean`, `privacy_pia: one_of [not_needed, updated, new]` |
| `developer` | `summary: text`, `files_changed: paths`, `tests: one_of [passed, failed, not_run]`, `touches_security: boolean`, `pr_draft: paths` |
| `reviewer` | `verdict: one_of [pass, pass_with_comments, block]`, `summary: text`, `findings: objects { severity: one_of [blocker, major, minor, nit], where: text, finding: text }` |
| `infosec` | `verdict: one_of [approved, requires_changes, approved_with_exception]`, `summary: text`, `findings: objects { severity: one_of [critical, high, medium, low, info], where: text, finding: text }`, `exceptions: list` |
| `decision-log` | `summary: text`, `adrs: paths` |
| `design` | `summary: text`, `plan: paths` |

`summary` is added to `infosec`, which the plan's row leaves out: every step card in the frames has a summary line.
`where` is text, not a path: a finding can name a line, a setting or a dependency.

**Not imported:** `create-feature` and `jira-feature` (the plan: "prose that drives other skills"; slice 4 ships the
"Feature cycle" workflow instead).

## 3. The shared files become `engineering-rules`

`skills/engineering-rules/` holds `RULES.md`, `rules/` and `templates/` as they are, and a `SKILL.md` Saffron writes:

```markdown
---
name: engineering-rules
description: The shared engineering rules the imported agents follow (RULES.md, the stack overlays in rules/, templates/).
---

These are the rules your instructions point to. A link written `engineering-rules/<file>` in your instructions is the
file of that name in this folder: RULES.md, rules/<stack>.md, templates/...
```

No absolute path is written into a file Saffron makes (the files may be checked in).

## 4. Links (G15)

In an agent's body, a Markdown link target `../RULES.md[#…]`, `../rules/…` or `../templates/…` becomes
`engineering-rules/RULES.md[#…]` and so on. Inside `engineering-rules`, links between its own files stay as they are
(their relative layout is kept). Any other relative target is kept and counted ("links to files not brought in"):
one that starts `../` or `./` or neither (`notes/plan.md`, a sibling `release.md`). Not relative, and not counted: an
address with a scheme (`https:`, `mailto:`), an anchor in the same file (`#testing`) and an absolute path. A link with a
title (`[a](../RULES.md "The rules")`) is read like one without, and its title kept (review 0001, 3c n-2).

## 5. Lines that conflict with Saffron

ADR 0012: agents never branch, commit, push or open pull requests; Saffron does, after the user approves. A line is
flagged when it matches one of:

`git commit`, `git push`, `git checkout -b`, `git switch -c`, `gh pr`, `<base>...HEAD`, "GitHub MCP server",
"push and open" / "push or open", "open a PR" / "open a pull request", "create a branch" / "create branches",
"same commit".

The list is narrow on purpose: "the lockfile is committed" or "review a pull request" describe, they do not instruct.

**The rewrite** does not edit prose, which would risk changing what a rule means. With the note chosen:

- each agent file and the shared skill's `SKILL.md`, when it or (for the skill) its files have a flagged line, gets
  this note at the top of the body:

  > **In Saffron.** These instructions were written for another tool. Saffron keeps your changes uncommitted in your
  > working folder and, after the user approves, commits, pushes and opens pull requests itself. Do not create branches,
  > commit, push or open pull requests, and do not use a GitHub MCP server; where these instructions say to, stop
  > there and say so in your summary. Where they compare with `<base>...HEAD`, compare with `HEAD`.

- every `<base>...HEAD` becomes `HEAD` (in the skill's files too).

Without it, nothing of this is added. The preview counts the flagged lines either way.

## 6. Where it goes, and importing again

Into the project's `.saffron/` when the new-thread form's source is a project; into `~/.saffron/` (the channel's folder)
from the Scratchpad. The writer:

- refuses a link at the root or anywhere below it (the 3a check, now for writing), and writes nothing there;
- writes each file to a temporary name in its folder, then moves it into place; a skill is written as a temporary
  folder and moved in whole;
- replaces an existing agent file or skill folder only when `saffron.db` says an earlier import wrote it and its hash
  is unchanged since; otherwise it is kept and named ("kept: changed since it was imported" or "kept: not imported by
  Saffron").

Migration `0007_definition_import.sql`:

```sql
CREATE TABLE definition_import (
    target       TEXT PRIMARY KEY,  -- the written file or skill folder, absolute
    kind         TEXT NOT NULL,     -- 'agent' | 'skill'
    source       TEXT NOT NULL,     -- the source file or folder, absolute
    source_hash  TEXT NOT NULL,     -- SHA-256 of the source bytes (a skill: its manifest hash)
    written_hash TEXT NOT NULL,     -- SHA-256 of what was written (a skill: its manifest hash)
    rewritten    INTEGER NOT NULL,  -- 1 when written with the rewrite
    imported_at  INTEGER NOT NULL  -- Unix milliseconds; the migration adds CHECK constraints on kind and rewritten
) STRICT;
```

A row whose target no longer exists is removed at the next import into that root. Saffron reserves the prefix `.import-`
in `agents/` and `skills/`: an import sweeps any entry of that name there (never followed), whatever wrote it (infosec I-2).

## 7. The engine and the UI

`IThreadService` gains:

```csharp
Task<ImportPreviewResult> PreviewImportAsync(ThreadSource into, string folder, CancellationToken cancellationToken);
Task<ImportResult> ImportAsync(string previewId, bool rewrite, CancellationToken cancellationToken);
Task DiscardImportAsync(string previewId, CancellationToken cancellationToken);
```

The preview is kept in memory under its id for ten minutes, one per place: a new preview for the same place lets go of
the one before. The dialog lets go of it at once when it does not import (Cancel, Close, Pick another folder…;
`DiscardImportAsync`, review 0001, 3c m-1). Import reads the source again and compares each file's hash, and the
provider's models, with the preview's; a change is "The folder changed since the preview" and nothing is written. An
import that stops part way (a file cannot be written) keeps what it wrote, with its origin, and returns `ImportPartial`
naming it; the dialog says so (DQ-133, a placeholder) and the list is refreshed (review 0001, 3c m-2).

**UI (placeholder, DQ-87).** The agent chip's list ends with a pinned "Import agents from a folder…". It closes the
list, opens the folder picker, asks for the preview, and shows one dialog (wide):

- Title "Import agents". Body: "From **<folder name>** into **<.saffron/ in project | ~/.saffron/>**: 11 agents and the
  skill **engineering-rules**." The literal names in Geist Mono.
- Warning rows, each one line: not imported (orchestrators, problems), kept files, tools left out, summary-only agents,
  links not brought in, and "N lines conflict with Saffron (branches, commits, pushes, pull requests)."
- Buttons, as first built: Cancel (focused), "Import as written", "Import and rewrite" (raised). **Superseded** by DQ-87's
  answer, simplified after the owner's review: Cancel (focused) and Import (filled), with a checkbox, on by default,
  "Add an "In Saffron" note to those files" when lines are flagged; "Nothing to import here" has Pick another folder…
  and Close (`ImportSentences`).

After an import the chip's list opens again with the new agents. A failure is a dialog with its one-line reason.

## 8. Checks before the build

- **V3c-1** The repository's own `.claude/` (the upstream copy, read only) converts: every agent other than the two
  orchestrators parses with `AgentParser` and loads with its skill through `DefinitionStore`. Held by a test that reads
  the folder in place.
- **V3c-2** Live (AC-11): import `.claude/` into the live check's project, start a `developer` thread on the real CLI with
  a task that changes nothing, and check its `step_finished` is `completed` with the role table's fields.

## 9. Tests (AC traceability)

| AC | Tests |
|---|---|
| AC-1, AC-5, AC-9 | `ClaudeImportPlannerTests`: temp folders: the preview's lists and notices; both layouts; nothing to import; a bad file skipped; a link refused; the limits; shared files too deep for the skill; the models in the fingerprint; a skill being replaced put back. `DefinitionImportTests.An_import_never_writes_in_the_folder_it_reads` |
| AC-2, AC-3 | `ClaudeFormatTests`: tools, model, description, other keys, role table, default; every output parses with `AgentParser` |
| AC-4, AC-6 | `ClaudeFormatTests`: link rewrite, every relative link counted, titled links, flagged lines, both choices |
| AC-7, AC-8 | `DefinitionImportTests` (engine, real SQLite): project and home roots; re-import updates an unchanged file and keeps a changed or foreign one; a linked `agents` folder refused; origin rows with their hashes and time; an origin forgotten when its file is gone |
| Held previews | `DefinitionImportHoldTests` (engine, a manual clock): ten minutes, one per place, let go without importing; an import that stops part way and what it left swept by the next |
| AC-10 | log canary in `DefinitionImportTests` |
| V3c-1 | `RepositoryAgentsImportTests` |
| UI | `ImportAgentsTests`, `ImportDescriptionLimitTests`: the dialog's runs, rows, checkbox and buttons from a preview; Cancel and Pick another let the preview go; a part-way import |
| AC-11 | V3c-2, live |

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | `saffron.db` keeps each import's source and target paths (which name the user's home folder), hashes and time (class `internal`). Nothing is logged |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The copied agents and rules are files the user chose; they reach the provider only as 3a's agents do |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | An origin row is kept until the next import into the same root finds its target gone, or until the data folder is removed (section 6; infosec L-5) |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | No network |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is inferred |

**Result:** one Yes (Q1), covered by [PIA 0001](../privacy/0001-architecture-plan.md) (local app data, `internal`); the
data inventory gains the `definition_import` row with the build.

## Risks

- Imported copies drift from their source (the plan's accepted price); re-import updates only unchanged files.
- An imported agent's instructions are untrusted text from a folder the user picked; they run with 3a's limits (tools
  the file lists, Saffron's sandbox, approvals), as a hand-written agent does.
- The conflict list can miss a phrasing; the "In Saffron" note and ADR 0012's enforcement (agents cannot reach the
  remote; commits are Saffron's) are the backstop.

## Open Questions

- **DQ-87** (designer) Where "Import agents from a folder" lives before the Agents and skills screen, and how the
  preview (what is imported, kept, left out, the conflicting lines) is drawn. Built as a pinned item in the agent chip's
  list and one wide dialog with warning rows. **Answered 2026-12-07 and built** (design answers, item 9): the panel's
  "Import from a folder…", one 600 px dialog from both places with a row per finding that opens to its names (the
  flagged lines last, in warn), the Rewrite line, Cancel / Import as written / Import and rewrite; "Nothing to import
  here" with Pick another folder…. The nothing sentence says "its own hidden folder" where the frame names the vendor's
  folder (the vendor-words rule).

## 10. Check results

- **V3c-1** `RepositoryAgentsImportTests` reads the repository's `.claude/` in place: 11 agents (all but the two
  orchestrators) and `engineering-rules` convert, are written to a temporary root, and load through `DefinitionStore`
  with their skill, as written and with the rewrite. It found two things the design had missed (below).
- **V3c-2** Live, 2026-12-07, CLI 2.1.337, on the live check's project (`harness import --folder <repository>
  --project … --rewrite`, then `turn --agent developer --existing-login`): the preview found the project's hidden
  folder, 11 agents, `engineering-rules` and 11 conflicting lines; the import wrote them. The `developer` thread ran on
  the default model (`sonnet`) with its five tools, read the folder with Glob and Read (its one `run` call was denied by
  the harness's answer), and ended `completed` with all five role-table fields (`tests: not_run`,
  `files_changed: []`). About US$0.08.

**Found while building, decided on record (ADR 0042):**

- Claude-format front matter is not always YAML: `design.md` and `infosec.md` have a description with an unquoted
  `: ` in it, which strict YAML refuses and the other tool accepts. The importer reads such front matter as plain
  `key: value` lines (`LooseFrontMatterReader`), only after YAML fails to parse it and never after one of the reader's
  own refusals (alias, depth, size). Saffron's own files stay strict. The loose reading takes `- item` lines under a
  key with no value as a list (review 0001, 3c M-1: they had been glued into one value, so a block list of
  `disallowedTools` forbade nothing). A key whose lines mix items and text is refused only when the items come
  first. When text comes first, later indented `- ` lines are read as more of that text: `disallowedTools` is then
  refused as not a tool name, and in `tools` the whole run is one name Saffron does not have, left out with a notice.
  An unindented `- ` line after text refuses the file (review 0001, minor 5). Under `disallowedTools`, an item that
  is itself a list or a map refuses the agent too (review 0001, minor 1).
- The vendor-words rule (`VendorWordsTests`) keeps the CLI's name out of Core, so the planner does not name the hidden
  folder: a folder with no `agents/` is read through its one hidden subfolder that has `agents/`.
- A target root is writable only when its parent exists (a project folder, or the home folder).

## 11. Infosec review (2026-12-07)

**Verdict: PASS WITH COMMENTS.** No write, move or delete outside the target root, no link followed, nothing logged
that should not be. Semgrep was not run by the reviewer; the CI Semgrep job covers the files. All findings fixed:

| # | Finding | Fix |
|---|---|---|
| M-1 | Saffron's own `.saffron` could be the source, read with the other tool's default (no `tools:` = every tool); `disallowedTools` and `permissionMode` were dropped | The planner passes over `.saffron` and `.saffron-*` as the hidden source and refuses one picked itself (`AlreadySaffron`); `disallowedTools` is subtracted and `permissionMode: plan` keeps only Read, Grep, Glob, each with a `ToolsNarrowed` notice ("reviewer does not get Bash: its file forbids them."). Fail closed (review 0001, 3c M-1): a `disallowedTools` entry is matched whatever its case, a rule on part of a tool (`Bash(git push:*)`) forbids the whole tool, and an entry that is not a tool name refuses the agent with a problem ("disallowedTools has an entry that is not a tool name.") |
| L-1 | An unreadable file or folder faulted the preview silently | `UnauthorizedAccessException` is a file's problem; a folder that cannot be listed is `FolderUnreadable`; the UI flow ends in a dialog with the reason whatever fails, never an exception's message |
| L-2 | A pipe hung the preview; the read was not bounded | Every read in the planner asks the statx reader whether the path is a regular file (a problem otherwise, never opened); every read stops one byte past its limit |
| L-3 | A write could replace a file that appeared, or delete a skill that changed, in the window before it | A new agent's move does not overwrite; a skill folder is replaced only when its manifest hash, checked after it is moved aside, is the one written, and put back otherwise |
| L-4 | Held previews had no total limit | One held preview per place; at most 32 MiB in one; listing stops at the limit plus one |
| L-5 | The retention answer was not quite true | Screening answer and inventory row corrected (rows stay until the next import into that root, or the data folder goes) |
| I-1 | Source strings reached the dialog unchanged | Control and format characters become U+FFFD, each string cut to 64 |
| I-2 | The sweep deletes any committed `.import-*` entry | Recorded as Saffron's reserved prefix (section 6) |
| I-3 | The SQL here said `imported_at TEXT` | Corrected to the migration's `INTEGER` |

## 12. Slice 3's code review (review 0001, 2026-12-07)

The Major (M-1, the loose reader's block lists) is fixed in 1cbff10 and its follow-up 92a364b. The Minors and nits:

| # | Finding | Fix |
|---|---|---|
| m-1 | A cancelled preview was held for its ten minutes | `DiscardImportAsync`; the dialog calls it on Cancel, Close and Pick another folder…. The held previews are one store for every source, so a package's or a clone's folder goes with its preview too |
| m-2 | An import that stopped part way was said as the target refusing, and the list was not refreshed | `ImportPartial` names what was written; the dialog says so (DQ-133) and the list is refreshed |
| m-3 | Gaps: the forgotten origin, the ten minutes, one per place, a part-way write and its leftovers, AC-8's columns, the source never written | The tests in section 9 |
| m-4 | This brief was stale | This section, the status line, sections 4, 5, 7 and 9 |
| n-1 | `NothingToImport`'s comment said the folder's own name | It says where Saffron looked |
| n-2 | AC-4 counted every relative link; the code only `../` and `./`, and no titled link | The code follows AC-4 (section 4) |
| n-3 | `rules/` eight deep is nine inside `engineering-rules`: a skill that could not load, kept as changed at every import | A problem on the shared skill, as a skill's own depth is |
| n-4 | The provider's models were not in the fingerprint | They are |
| n-5 | A skill being replaced that could not be read once moved aside was left under a temporary name, and swept | It is put back |
