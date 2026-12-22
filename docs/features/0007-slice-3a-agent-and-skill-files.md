# 0007 — Slice 3a: agent and skill files

**Date:** 2026-12-06
**Status:** Built on `main`, 2026-12-06 (steps 1 to 5; section 8 lists what is owed). Infosec: PASS WITH COMMENTS.
**Source:** Manual: Gareth Hughes, 2026-12-06, "Lets proceed with 3a today and see how far we get, write the brief",
after the four-part split ([ADR 0048](../decisions/0048-slice-3-in-four-parts.md)). Decisions below are taken on his
behalf and accepted on record under [ADR 0042](../decisions/0042-what-comes-to-the-owner.md), except D-4 and D-8,
which the owner answered on 2026-12-06 (Open Questions).
**Related proposal:** [0001](../proposals/0001-architecture-plan.md), sections 7, 8 and 11
**Related decisions:** [0005](../decisions/0005-app-data-sqlite-and-saffron-files.md),
[0006](../decisions/0006-provider-interface-claude-code-cli-first.md), [0010](../decisions/0010-workflow-format-v1.md),
[0011](../decisions/0011-thread-model.md), [0044](../decisions/0044-build-channel.md),
[0048](../decisions/0048-slice-3-in-four-parts.md)

## Summary

A thread can run an agent the user wrote as a file. Agents are `agents/<name>.md` and skills are
`skills/<name>/SKILL.md` (with their other files) under a project's `.saffron/` and under `~/.saffron/` for every
project. The composer's agent chip, today the fixed word "assistant", opens a list of the agents Saffron found; a file
with a problem is listed with the problem and cannot be chosen. When a thread starts it copies its agent and that
agent's skills, so editing the file later does not change a running thread. Each turn hands the agent's instructions and
skills to the provider, runs on the agent's model, and offers only the tools the agent lists.

The agent's `returns:` block (the JSON it declares) is read and checked here, so a bad declaration is a load error from
the start; asking for that JSON and checking the reply is 3b.

## Background / Motivation

Slice 4 runs workflows whose steps are agents. Today every thread runs one built-in "assistant" with no instructions of
its own, the provider's default model and the full tool set. ADR 0005 settles that definitions are Saffron's own files;
ADR 0011 that a thread copies its definitions when it starts (gap G17). Nothing reads those files yet.

## Scope

**In scope**
- Core: `IDefinitionStore` over the two roots, the agent and skill parsers, the `returns:` declaration and its
  conversion to JSON Schema (built and tested; first used in 3b).
- Storage: migration `0006_definitions.sql`, the thread's copy of its agent and skills, by content hash.
- Core: choosing an agent for a new thread; the thread's turns use the copy (instructions, skills, model, tools).
- `TurnRequest` gains `InstructionsFile` and `SkillsDirectory`; the Claude Code adapter passes them (spawn contract 10).
- The tool list: a thread is offered the agent's tools only, as a subset of the folder kind's set; a tool not listed is
  not offered at all (G9).
- UI: the agent chip gets a menu (the slice 2 `Popover` chip list), showing each agent's name, where it is from and,
  for a file with a problem, the problem.
- Deleting a thread deletes its copy.

**Out of scope**
- The declared output asked for and checked, `step_finished` with the JSON, retry (3b).
- Import and the Claude-format adapter (3c). The Agents and skills screen and the editor (3d).
- `allow:` rules on an agent (G8), connections on an agent (slice 6), workflows (slice 4).
- Changing a running thread's agent, and updating a thread to a newer version of its agent.
- Running a skill's own scripts: a skill's files can be read, not run as commands, in 3a.
- Watching the folders for changes: files are read when they are needed (D-7).

## Acceptance Criteria

- **AC-1** An agent file in `<project>/.saffron/agents/` and one in `~/.saffron/agents/` (the channel's folder, ADR
  0044) are both listed in the agent chip of a new thread in that project; a Scratchpad thread lists only the second.
- **AC-2** A thread started with an agent runs with its instructions: a turn's request carries them, and a live run
  shows the model following an instruction it could not otherwise know.
- **AC-3** The thread runs on the agent's `model:`, when it names one; otherwise on the default model, as today.
- **AC-4** A thread offers only the agent's `tools:`. A tool not listed is not given to the provider, and a call to it
  (by name through the bridge) is denied, not asked.
- **AC-5** A skill the agent carries can be read by the agent: its `SKILL.md` name and description are in the
  instructions, and the agent can read the skill's files and no other file in Saffron's data folder.
- **AC-6** Editing or deleting the agent's file or a skill after the thread started changes nothing for that thread,
  across a restart of the app.
- **AC-7** A file with a problem (front matter that does not parse, a missing or mismatched name, an unknown key, tool
  or skill, a bad `returns:` declaration, a file over the size limit, a symlink) is listed with a one-line reason and
  cannot be chosen; other files still load. The reason names the file and the line where there is one.
- **AC-8** An agent and a skill of the same name in both roots: the project's wins, and the other is listed as hidden
  by it.
- **AC-9** Deleting a thread deletes its copy (rows and the run folder); content no other thread uses is deleted with it.
- **AC-10** No agent chosen: the thread runs as today ("assistant", no instructions, the folder kind's full tool set).
- **AC-11** Nothing of an agent's or skill's content is logged; the event log names the agent and its content hash only.

## 1. The files

### 1.1 Layout

```
<project>/.saffron/                         ~/.saffron/  (AppIdentity: the channel's folder)
  agents/<name>.md                            agents/<name>.md
  skills/<name>/SKILL.md (+ other files)      skills/<name>/SKILL.md (+ other files)
```

Other folders under `.saffron/` (workflows, schedules, reports, `connections.yml`) are ignored in 3a.

A project's agent finds a skill in the project's `skills/` first, then the home one. An agent from the home folder finds
its skills in the home folder only, so a repository's skill of the same name never changes what the user's own agent
reads (infosec review, M-2).

### 1.2 An agent file

```markdown
---
name: developer
description: Implements a feature or fix, test first.
model: sonnet
tools: [Read, Grep, Glob, Edit, Write, Bash]
skills: [ci-local]
returns:
  summary:          { type: text, shows: The step's one-line summary }
  files_changed:    { type: paths, shows: File list in the diff panel }
  tests:            { type: one_of, values: [passed, failed, not_run], shows: Status mark on the step }
  touches_security: { type: boolean }
---

The instructions, in Markdown.
```

- `name` (required): `^[a-z0-9][a-z0-9-]{0,63}$`, equal to the file name without `.md`.
- `description` (required): one line, at most 1,024 characters; "When to use it" in the frame. The limit was 500
  until 2026-12-07, when it changed to 1,024 to match the Agent Skills standard (ADR 0049); a skill's `description`
  has the same limit.
- `model` (optional): a model alias the thread's provider lists (`ModelsAsync`). Unknown: a load error on its line,
  "The model <name> is not one this provider offers." (placeholder; enforced since review 0001, closing infosec L-1).
  Model names in an agent file are user data; no model id appears in Core.
- `tools` (optional): Saffron's tool names, `Read`, `Grep`, `Glob`, `Edit`, `Write`, `Bash` (as the frame and Core name it; it runs in Saffron's sandbox through the bridge's `run`). **Missing means none**
  (D-4, the owner's, 2026-12-06). The importer (3c) writes an explicit list.
- `skills` (optional): skill names, each found in the same root or the other; a missing one is a load error on its own
  line. An agent with skills lists `Read` in `tools`, which it reads them with; otherwise a load error on the `skills`
  line, "skills needs Read in tools: the agent reads a skill with it." (placeholder; review 0001, 3a m-1). The skills
  manager's Add offers only agents that list `Read`.
- `returns` (optional): field name (`^[a-z][a-z0-9_]{0,63}$`) to `{ type, shows?, values?, fields? }`. Types: `text`,
  `number`, `boolean`, `one_of` (with `values`), `path`, `paths`, `list` (of `text`), `objects` (a list of objects with
  `fields`, one level, for `findings[]`). Converted to a JSON Schema with every field required and no other fields.
  No `returns:`: the agent returns `{ summary: text }` (the plan's default).
- `allow`, `connections`, `provider`: reserved; a file that uses one loads, with a notice that it is not used yet.
- Any other key: a load error, so a typo is not silently ignored.

### 1.3 A skill folder

`skills/<name>/SKILL.md` with front matter `name` (same rule, equal to the folder name) and `description`; the body is
the skill. Other files in the folder are part of the skill.

### 1.4 Limits (D-6)

An agent file at most 256 KiB; a skill at most 200 files, 200 folders, 8 folder levels and 4 MiB in all; no file is followed through
a symlink, and a symlink anywhere from the root folder (`.saffron` itself) down to the file is a load error: a linked
`.saffron`, `agents`, `skills` or skill folder offers nothing, and a skill is walked one folder at a time so no link is
ever entered (a skill must not carry a link to `~/.ssh` into the thread's copy; infosec review, M-1). Files are read as
UTF-8; a byte-order mark is allowed, invalid UTF-8 is a load error. YAML anchors, aliases, tags and `%` directives are refused, as are more
than 10,000 values and nesting deeper than 32 (M-3); a value with a control character is refused (L-1).
Refusing tags and directives came with the reviews of feature 0038 (accepted on record, 2026-12-23,
[0042](../decisions/0042-what-comes-to-the-owner.md)): nothing in Saffron reads a tag, a file with one loaded with it
silently dropped, and each value a `%TAG` names copied its whole prefix, so a small file could take gigabytes.

## 2. The store

`IDefinitionStore` (Core, `src/Saffron.Core/Definitions/`) has a list of roots: the project's `.saffron/` when the
thread has a project, then `~/.saffron/`. `ListAgentsAsync` returns every agent with its root, its state (ready, hidden
by another, or a problem with a reason) and its content hash. `LoadAgentAsync` returns the parsed agent and its skills,
read in one pass so the hash matches what was parsed.

- **D-7: no watcher.** The roots are read when the chip's menu opens and again when a thread starts. 100 agent files
  list in under 50 ms on the reference machine; a test holds the count, the live check the time.
- The YAML front matter is read through Core's `IYamlReader`, which returns Core's own small tree (`YamlMap`,
  `YamlList`, `YamlScalar`, each with its line). `src/Saffron.Yaml` (references Core only) implements it with YamlDotNet
  (**V3a-4**): Core keeps no package, as `Saffron.Storage.Sqlite` holds the database package, and the architecture tests
  hold both. Slice 4's workflows will use the same reader.
- Core reads the files with `System.IO`, as `BlobStore` does; tests use temp folders. `Saffron.UI` sees an
  `AgentChoice` list from Contracts.

## 3. The thread's copy (ADR 0011, G17)

Migration `0006_definitions.sql`:

```sql
CREATE TABLE definition_content (     -- one row per distinct file, by SHA-256 of its bytes
  hash TEXT PRIMARY KEY, bytes BLOB NOT NULL);
CREATE TABLE thread_definition (      -- what a thread copied
  thread_id TEXT NOT NULL REFERENCES thread(id) ON DELETE CASCADE,
  kind TEXT NOT NULL,                 -- 'agent' | 'skill'
  name TEXT NOT NULL,
  root TEXT NOT NULL,                 -- 'project' | 'home'
  hash TEXT NOT NULL,                 -- the agent file's hash, or the skill's manifest hash
  position INTEGER NOT NULL,          -- a skill's place in the agent's skills: list
  PRIMARY KEY (thread_id, kind, name));
CREATE TABLE thread_definition_file ( -- a skill's files: path and content hash
  thread_id TEXT NOT NULL REFERENCES thread(id) ON DELETE CASCADE,
  skill TEXT NOT NULL, path TEXT NOT NULL, hash TEXT NOT NULL);
```

As built: a skill's files are rows of `thread_definition_file`, not a `manifest_json` column, and the thread row has no
`agent_name`: a thread with an agent has a `thread_definition` row of kind `agent`, one without has none ("assistant").

- When a thread starts with an agent, the agent file and each skill's files are written in the same transaction as the
  thread row.
- Every turn rewrites the thread's run folder from the copy: `<data>/runs/<thread>/instructions.md` (the agent body and
  the Skills section) and `<data>/runs/<thread>/skills/<name>/...`, owner-only files (0600). The database is the
  record; the folder is a cache.
- Deleting a thread deletes its `thread_definition` rows (cascade), its run folder, and any `definition_content` row no
  thread refers to any more, in the same deletion path as its snapshots (AC-9).
- The `step_started` event's agent name is the agent's; its payload gains the agent file's hash.
- A copy that can no longer be read (a later build's parser refuses it, or a content row it names is missing) fails
  closed (review 0001, 3a M-1): the thread keeps its agent's name, and every turn ends Failed with
  `agent_copy_unreadable` before the provider is started, given no tools and not retryable. It never runs as the
  assistant.

## 4. A turn with an agent

- `TurnRequest` gains `InstructionsFile` (the run folder's `instructions.md`, null when no agent) and `SkillsDirectory`
  (the run folder's `skills/`, null when the agent has no skill). Core writes the instructions as the agent body, then
  a short "Skills" section listing each skill's name, description and the absolute path of its `SKILL.md`, so the
  model reads a skill when it needs it.
- `GrantedTools` is the agent's tools intersected with the folder kind's set (`ScratchpadPolicy.Tools` today), mapped
  to the adapter's names in the adapter. An empty list is a text-only turn, as today.
- The adapter (`Saffron.Providers.ClaudeCode`), **spawn contract 10**:
  - passes the instructions file with `--append-system-prompt-file`, written into the run folder, never as text on
    the command line (**V3a-1**);
  - accepts any subset of its granted tools, not only the empty or full set, and checks `init` against that subset
    (**V3a-2**);
  - adds the run folder's `skills/` with `--add-dir`; `FolderToolPolicy` allows only reads there and the policy denies
    every edit on it (`Edit(//<skills>/**)`, which covers `Write` too); the tools not granted, and the bridge's `run`
    when commands are not granted, are denied by name, which leaves them out of `init`; nothing else in the data folder is reachable, and commands still cannot see the data
    folder (**V3a-3**).
  - Raising the contract means the preflight counts as not run on the next start, as for every contract change.
- The bridge denies a call to a tool the turn was not granted with the fixed reason `not_granted`, recorded like other
  fixed denials (AC-4).

## 5. The agent chip

- The chip shows the chosen agent's name (Geist, not mono: it is a name the user gave). Its menu is the slice 2 chip
  list (`Popover`): "assistant" first, then the project's agents, then every project's, each with its description on a
  second line, and a problem or "hidden by the project's" in place of the description where there is one; those rows
  are disabled. DQ-8 (what a chevron chip opens) is still open; this follows the existing chip list.
- The agent is chosen before the first message only; after that the chip shows the name without a menu.
- The start names the folder the agent was chosen in (this project or every project), and only that folder is read: an
  agent of the same name that appears in the other folder meanwhile never runs instead, and a chosen agent that is gone
  is refused (review 0001, 3a m-2).
- Choosing an agent with a `model:` sets the model chip. As built the model chip still has no menu (DQ-20), so the
  model cannot be changed before sending; that comes with the model chip's own list.
- Keyboard: the chip opens with Enter or Space, rows move with the arrow keys, Escape closes; each row has a semantic
  description that includes a disabled row's reason.

## 6. Checks before the build

| Id | Check | If it fails |
|---|---|---|
| **V3a-1** | On the pinned CLI (2.1.335), which option appends a file to the system prompt, and that it is honoured with `--setting-sources ""` and with `--resume` | Write instructions to replace the system prompt, or prepend them to the first user message, in the adapter only; record it |
| **V3a-2** | `--tools` with a subset (for example `Read,Grep`) starts, and `init` lists exactly that subset plus the bridge's tools | Keep the full set and deny the rest at the bridge; record it |
| **V3a-3** | The policy's deny rules can allow `Read` on one folder inside the denied data folder, as they already do for the working folder | Put the run folder beside the working folder; record it |
| **V3a-4** | A YAML library for .NET that is trim- and AOT-clean without reflection | Own reader for the front-matter subset (section 2) |

Each is run against the real CLI and written into section 9 of this document before the code that depends on it.

## 7. Tests (AC traceability)

| AC | Tests |
|---|---|
| AC-1, AC-8 | `DefinitionStoreTests`: two roots on a temp folder; Scratchpad sees one; same name in both; loaded from the root it was chosen in. D-7: `A_hundred_agent_files_are_all_listed` holds the count (the time is the live check's) |
| AC-7 | `AgentParserTests`: one test per problem, each asserting the reason and line, a `SKILL.md`'s own (name, folder, description) included; `SkillScriptsTests` for its `scripts:` line; `DefinitionStoreTests`: a bad file does not stop the others, a symlink anywhere is refused, a missing skill, skills without `Read` and an unknown model each on their line. There is no separate `SkillParserTests` |
| `returns:` | `ReturnsDeclarationTests`: each type to JSON Schema, the expected schema written inline in the test (no golden files); unknown type and bad names refused |
| AC-2, AC-3, AC-4 | Engine against a real SQLite file and the fake provider: the request's instructions, model and tools; a `not_granted` denial with no tools and with some (`AgentThreadTests`) |
| AC-6 | Engine: start, edit and delete the files, restart the engine on the same database, send again: same instructions and skills, run folder rebuilt. Unreadable copy (`AgentThreadTests`): a copy this build's parser refuses, and one whose agent content row is gone, each fail the next turn with `agent_copy_unreadable` and no provider request, cannot be retried, and still name the agent |
| UI | `RunSentencesTests`: the unreadable copy's sentence (DQ-127); its card does not lead to Providers |
| AC-9 | Engine: delete one of two threads that share a skill; the shared content stays, the other's goes; run folder gone (`AgentThreadTests.Deleting_one_of_two_threads_that_share_a_skill_keeps_the_shared_content`, and the single-thread case) |
| AC-10 | Existing engine tests run unchanged |
| AC-11 | Log canary: an agent body with a marker string; the marker is in no log file |
| Contract 10 | `SpawnContractTests` (argument golden files with and without instructions, a tool subset); `GitArgumentsTests` and `SandboxPlacementTests` unchanged |
| UI | View-model tests for the chip list; the chip's menu checked against the reference frame's chip list geometry at both window sizes |
| Live | As built: `saffron-harness turn --agent` on the real CLI (section 9, "Live"). The `check-live.sh` scenario that drives the chip over AT-SPI is owed (section 8) |

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | Copies of the user's agent and skill files are stored in `saffron.db` and `<data>/runs/<thread>/` (class `internal`; they may hold project details). Nothing of their content is logged; the event log holds the agent's name and hash (AC-11) |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | An AI agent sees the instructions and the skills it carries, and may read the skill files in its run folder; it may also see fewer tools than before (AC-4) |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | Yes | A new deletion path: a thread's copy (rows, run folder, and content no other thread uses) goes with the thread (AC-9) |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The instructions and skills go to the same provider as the thread's messages; the agent's `model:` picks among the provider's models already offered |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is inferred |

**Result:** PIA: [docs/privacy/0001-architecture-plan.md](../privacy/0001-architecture-plan.md)

PIA 0001 already covers agent and skill files (`internal`, in `.saffron/`) and the thread's copy (ADR 0011); its data
inventory gains the `definition_content` and `thread_definition` rows and the run folder, and its deletion paths the
thread's copy, when the build lands. No second assessment is opened. Infosec review is required (a new kind of
content reaches the model, and files are copied from a repository into Saffron's store).

## Risks

- **A project's `.saffron/agents/` comes with the repository.** A cloned repository can carry an agent whose
  instructions tell the model to do harm. It runs only when the user chooses it, is marked as from this project (no trust step: the owner's, D-8), and
  its tools still pass the permission engine and the sandbox. Proposed to the risk register as R-057.
- **A skill folder is copied into the database and made readable to the model.** Size limits and the symlink refusal
  (section 1.4) keep it to what the user put in the folder.
- **Spawn contract 10** changes the CLI's arguments; the preflight re-runs, and V3a-1 to V3a-3 are checked first.

## Open Questions

**Answered by the owner, 2026-12-06:**
1. **D-4:** an agent file with no `tools:` line gets no tools. "Yes, default to no tools". The Claude-format importer
   (3c) writes the full list for an agent that had none.
2. **D-8:** a project's agents are offered like any other agent, marked "from this project", with no trust step. "Yes,
   allow them to be used as any other agent".

**Open:**
- **DQ-127** (designer) A thread whose copy of its agent can no longer be read has no frame: built as a failure card,
  not retryable, with Stop the thread only, "Saffron can't read this thread's copy of its agent. Start a new thread to
  run the agent." (review 0001, 3a M-1).

Accepted on record (ADR 0042): D-1 the file format in section 1.2; D-2 the copy in the database with the run folder as
a cache; D-3 skills reached through the instructions and a readable folder, not the CLI's own skill loading (it would
tie skills to one provider and to the CLI's configuration folder); D-5 the agent chosen before the first message only;
D-6 the limits; D-7 no watcher.

## 8. What is owed

- **Infosec review** of steps 3 to 5 (a new kind of content reaches the model; files are copied from a repository).
- **The `check-live.sh` scenario** that chooses an agent on the chip over AT-SPI. The engine and adapter path is
  checked live with the harness (section 9); the chip is checked by view-model tests only.
- **The model chip's list**, so an agent's model can be changed before sending (section 5).
- **The chip list has no frame.** Its words (`AgentSentences`: "Agents", "This project", "Every project") are
  placeholders following the project list (DQ-8); the composer chips are not in the fidelity suite's boxes.
- **CLI 2.1.337** is not in `TestedVersions` (R-055); every check here ran on it.
- **The Windows and Mac Catalyst lockfiles** of `src/Saffron.App` gain YamlDotNet and are not regenerated on Linux.
- **Infosec review, 2026-12-06: BLOCK, then PASS WITH COMMENTS on the re-check** (commit 4e0a5e3; N-1 from the
  re-check, a linked project `.saffron` stopping home agents, fixed after it). **Three Medium findings fixed** (M-1 links on the way, M-2 home agents' skills,
  M-3 YAML aliases; with L-2 the run folder's paths and the agent name). Still open, Low:
  - L-1: an agent's `model:` was not checked against the provider's models (section 1.2 says it is); control
    characters are refused. **Fixed in review 0001's round**: an unknown model is a load error on its line.
  - L-3: no cap on the number of agents listed, and each agent reads its skills again when the list opens.
  - L-4: the `Edit(//…)` deny is written for a Unix path; a Windows path needs the CLI's `//c/...` form before the
    Windows job returns (the folder policy still refuses the write).
  - L-5: a gap between the link check and the read (needs a local process), and a FIFO in a skill would block the read.
  - A project's agent can carry the user's home skills by name (by design); R-057 notes it.
- **Three timing-sensitive tests** failed once each under the whole solution's load and pass alone and in their
  project's run: `BridgedTurnTests.A_pending_request_suspends_idle_and_the_tool_ceiling_and_the_ceiling_runs_from_the_allow`
  and `ProviderSettingsTests.A_rejected_token_blocks_the_composer_until_another_is_saved`; and on CI once,
  `ChangesInThreadTests.A_thread_that_is_no_longer_shown_does_not_follow_the_flag` (a disposed thread view still
  hearing one late activity update). None touches 3a's code.

## 9. Check results

Run 2026-12-06 on CLI **2.1.337** (the installed CLI had updated itself past 2.1.335; 2.1.337 is not in `TestedVersions`,
see R-055), model haiku, the owner's login, in a scratch folder. Cost about US$0.04 in all.

- **V3a-1: passes.** `--append-system-prompt-file <file>` with `--setting-sources ""`: asked for a code word only the
  file gave, the reply was the code word. On `--resume` with the same file, the same. The CLI records the first
  request's system prompt and reuses it on resume (`--system-prompt-snapshot`, on by default), which agrees with the
  thread's copy: the adapter passes the same file on every turn. The instructions file is written to the run folder.
- **V3a-2: passes.** `--tools "Read,Grep"`: `init` lists exactly `Grep` and `Read` (with `--strict-mcp-config`).
  The adapter accepts any subset of its set; `IsSupportedToolSet` and `CliToolsFor` change with it.
- **V3a-3: passes, with a change to section 4.** `--add-dir <run folder>/skills` under
  `blockReadsOutsideWorkingDirectories`: the model read `skills/ci-local/SKILL.md`. An added folder is a working folder
  to the CLI, so it could also be written; Saffron's `FolderToolPolicy` (every file tool goes through the bridge's
  `approve`) allows `Read`, `Grep` and `Glob` inside it and refuses `Edit` and `Write` there, and the policy adds an
  `Edit(//<skills>/**)` deny rule (the CLI's `Edit` rules cover every file-editing tool, `Write` included). A `CLAUDE.md` in the added folder or a skill folder was **not**
  loaded, also with `CLAUDE_CODE_ADDITIONAL_DIRECTORIES_CLAUDE_MD=1` (which the adapter's built-from-nothing
  environment never sets anyway).
- **V3a-4: passes.** YamlDotNet (High reputation; its static generator is AOT-tested upstream). 3a uses only its
  representation model (`YamlStream`, no reflection): every node keeps its line for AC-7's reasons, and unknown keys are
  refused by Saffron's own mapping. The trim and AOT analyzers confirm it when the package is added; the lockfiles
  change with it.

- **Live, after the build (contract 10): passes.** `saffron-harness turn --agent reader` on a project's
  `.saffron/agents/reader.md` (`model: haiku`, `tools: [Read, Grep]`, `skills: [notes]`, instructions "begin your reply
  with PINEAPPLE"; the skill's `word.txt` held MANGO), My checkout of a folder that is not a repository. The CLI got
  `--tools Read,Grep`, `Glob`, `Edit`, `Write` and `run` denied by name, `--add-dir` and an `Edit(//…/skills/**)` deny,
  and `--append-system-prompt-file`; `init` listed `[Grep, Read]`. The model read `SKILL.md` and `word.txt` in the run
  folder (both `Read` calls allowed by `FolderToolPolicy`) and replied "PINEAPPLE … Your secret word is MANGO". The
  copy rows named the agent and the skill from `project`; the log held neither word. About US$0.01.

## Decisions

Recorded above (D-1 to D-7). An ADR is written for D-1 (the agent file format), as slice 4's workflows and 3c's
importer depend on it.
