# 0013 — Slice 4a: workflow files and agent steps

**Date:** 2026-12-07
**Status:** Part-built (parser, listing, storage, payloads); paused on 2026-12-07 for slice 3's code review, resumed the same day through `create-feature`.
**Source:** Manual: Gareth Hughes, 2026-12-07, "Next slice", after slice 3e. The split is
[ADR 0051](../decisions/0051-slice-4-in-three-parts.md). The decisions below are taken on his behalf and accepted on record under
[ADR 0042](../decisions/0042-what-comes-to-the-owner.md). Each one follows the approved format
([ADR 0010](../decisions/0010-workflow-format-v1.md), proposal 0001 §11) or the thread model
([ADR 0011](../decisions/0011-thread-model.md)). None of them sends data off the machine or changes a settled decision.
**Related proposal:** [0001](../proposals/0001-architecture-plan.md), §11 and §16
**Related decisions:** [0005](../decisions/0005-app-data-sqlite-and-saffron-files.md), [0010](../decisions/0010-workflow-format-v1.md),
[0011](../decisions/0011-thread-model.md), [0051](../decisions/0051-slice-4-in-three-parts.md)

## Summary

A workflow is a YAML file in `.saffron/workflows/` (the project's or the home one). Saffron parses the whole v1 format: agent,
loop, if, gate, run, report, publish and call blocks, step ids, `with:`, `context:`, and conditions as a tree. The composer's
agent chip lists workflows under their own heading.

Starting a thread with a workflow copies the workflow file into the thread, together with every agent it names and each
agent's skills. Editing the files afterwards changes nothing for that thread.

In this part the runner runs **agent steps** in order. Each step is a turn of that step's agent, in a session kept per step.
The step is given the thread's task and the values its `with:` names. Its returned JSON is what later steps read. A
workflow that uses a block the runner does not run yet is listed but cannot be chosen, with the reason shown.

## Scope

**In scope**
- The workflow file (§1), the parser and its problems (§2), the condition tree (§2.3). Conditions are parsed but not evaluated.
- Listing: workflows in the definition store, and in the chip's menu (§5).
- The thread's copy (§3): the workflow, every agent it names and their skills, written with the thread.
- The runner for agent steps (§4): the cursor, `with:` values, `context:`, a session per step, a `handoff` event between
  steps, and the step header row in the thread (§6). Pause, stop, retry and recovery mid-workflow.
- A message after the workflow ends (§4.6).

**Out of scope**
- Running `loop`, `if`, `gate`, `run`, `report` (4b), `publish` (slice 5) and `call` (later). The `condition` and
  `skipped` events (4b). `thread.diff` (4b).
- The workflow strip, the Stages view and the Feature cycle template (4c). The diagram editor (slice 8).
- Workflow `limits:` (turns, budget): parsed and stored, not enforced (§2.2).
- Allow rules on a workflow or a project (ADR 0010, G8): later.

## Acceptance Criteria

- **AC-1** A file `.saffron/workflows/<name>.yml` whose content is valid v1 is listed in the chip's menu under
  "Workflows" by its `name:`, project files first, then home files. A project file hides a home file with the same file name.
- **AC-2** A file that is not valid v1 is listed, cannot be chosen, and shows one line naming the file, the line and the
  reason. Examples: a YAML error, an unknown key or block, a duplicate or invalid step id, a reference to an id that is not
  defined, a malformed condition, an agent that is missing or has a problem, or a file over 256 KiB.
- **AC-3** A valid file that uses a block the runner does not run yet (loop, if, gate, run, report, publish, call) is
  listed and cannot be chosen. The line says which block, and from which part it runs.
- **AC-4** Starting a thread with a workflow writes, in the same command as the thread, a copy of the workflow file and of
  every agent and skill it names. Editing or deleting those files afterwards does not change the thread's run.
- **AC-5** The steps run top to bottom. Each step is one turn of its agent, with that agent's instructions, skills,
  tools, model and declared output. A step whose reply is invalid twice fails the thread, as in 3b.
- **AC-6** A step is sent the thread's task and each `with:` value, under its name: a literal, `inputs.<name>`,
  `thread.task`, or `<id>.<field>`. `<id>.<field>` is that field from the latest completed execution of that step. A step
  that has not run gives "(none)".
- **AC-7** `context: continue` resumes the session from the step's last execution. `context: fresh` (the default) starts
  a new session. `fresh_each_round: true` is read as `context: fresh`.
- **AC-8** Between two steps the log has the first step's `step_finished`, a `handoff` event (`from`, `to`), and the next
  step's `step_started`, which carries the step's id, its position and the agent. The thread shows a header row for each
  step: "Step N", the agent, its model, and its outcome ("Handed off", or for the last step "Done").
- **AC-9** Pause or stop during a step, and Retry on a failed step, run that step again. A step that already
  finished is never run again. After a restart, a thread that was `working` is recovered as today, and Retry continues
  from the same step.
- **AC-10** When the last step finishes, the thread is `Done`. A message sent afterwards goes to the last step's agent,
  in that step's session, as a one-agent turn. The workflow does not run again.
- **AC-11** Nothing of a workflow file, a `with:` value or a returned value is logged. The event log shows a `handoff`
  as its two step ids only.

## 1. The file

`.saffron/workflows/<file>.yml`, where `<file>` matches the agent-name rule (`^[a-z0-9][a-z0-9-]{0,63}$`); a step id may also use underscores (`^[a-z0-9][a-z0-9_-]{0,63}$`, the plan's `brief_ok`), and `inputs`, `thread` and `project` are reserved. Keys at the top:

| Key | Required | Meaning |
|---|---|---|
| `name` | yes | What the menu shows; 1 to 80 characters, one line |
| `description` | no | One line under it; up to 1,024 characters |
| `inputs` | no | A map of input names to `{ from: task }` or `{ default: <scalar> }` |
| `steps` | yes | A non-empty list of blocks |

A block is a map with exactly one of these keys: `agent`, `loop`, `if`, `gate`, `run`, `report`, `publish`, `call`. Each
block may also carry `id` (the agent-name rule, unique in the file). `id` is required on gate, run and publish.

- **agent**: `agent: <agent name>`. Also `with:` (a map, name to value), `context: fresh | continue`,
  `fresh_each_round: <bool>` (an alias for `context`), and `limits: { turns: <int>, budget_usd: <number> }`.
  An agent step without an `id` gets the id `<agent name>`, or `<agent name>-2` for its second unnamed use in the file, and so on.
- **loop**: `until:` (a condition), `max_rounds:` (1 to 100, optional), `on_exhausted: ask | fail | continue`
  (default `ask`), and `steps:`.
- **if**: `if:` (a condition), `steps:`, and optionally `else:` (a list of blocks). Nothing ends the workflow early yet:
  "end" from the handoff's skip, ask or end is 4b's.
- **gate**: `gate: { show: [<ref>...], answers: [<word>...] }`. Answers default to `[accept, revise, stop]`.
- **run**: `run: <text>`, the command as one line, or `project.commands.<name>` (4b defines where those live). Also `with:`.
- **report**: `report: { from: all, save_to: <relative folder> }`.
- **publish**: `publish: { pull_request: { body_from: <id> } }`.
- **call**: `call: <workflow file>` with `with:`.

A **value** in `with:` is a scalar literal, a reference (a string that matches `<id>.<field>`, `inputs.<name>`,
`thread.task` or `thread.diff`), or a list of values. A literal that looks like a reference is written in quotes inside
the YAML string (`'"a.b"'`). That is the one escape.

## 2. Parsing

### 2.1 Where

`src/Saffron.Core/Workflows/`: `WorkflowModel.cs` (records), `WorkflowParser.cs` (over the `YamlNode` tree that
`IYamlReader` builds, as the agent parser works), `ConditionParser.cs`. Core does not reference YamlDotNet.

### 2.2 Checks, in order; the first problem is reported with its line

1. The file is at most 256 KiB, UTF-8, and a regular file inside its root (the same check as agents).
2. YAML reads, and its root is a map.
3. Top-level keys are known; `name` and `steps` are present.
4. Each block has exactly one kind key, and only the keys its kind allows.
5. Ids follow the rule and are unique, explicit and generated together. A reference names an id defined somewhere in the
   file, or an input. A forward reference is allowed (a loop's `until` names a step inside it). `thread.*` must be `task` or `diff`.
6. Numbers are in range (`max_rounds`, `limits`). Nesting is at most 8 blocks deep, with at most 200 blocks in all.
7. Conditions parse (§2.3).

Checks of the agents themselves (each one exists in a root and loads) happen at listing time and at start, through the
definition store. They are not part of the parser.

### 2.3 Conditions

A condition is a string or a map with exactly one key `all:` or `any:`, holding a list of conditions (nested to 4 levels).
A string has one of these forms:

- `<ref> <op> <literal>`, where `op` is `==`, `!=`, `>`, `<`, `>=` or `<=`
- `<ref> in [<literal>, ...]`
- `<ref> is skipped`

`<ref>` is `<id>.<field>` or `<id>.<field>.<field>` (at most 4 parts), or `inputs.<name>`. `<literal>` is a quoted
string (double quotes, with `\"` and `\\`), a number, `true`, `false` or `null`.

It is tokenised by hand into a tree: `Compare(Ref, Op, Literal)`, `In(Ref, Literal[])`, `IsSkipped(Id)`, `All([...])`,
`Any([...])`. Nothing is evaluated as code. 4b evaluates it: a step that never ran or was skipped gives `null`.
`== null` is valid, and any other comparison with `null` is false (ADR 0010).

## 3. The thread's copy

Migration `0009_workflow_copy.sql` adds two tables:

- `thread_workflow(thread_id, name, root, hash, cursor)` holds the workflow file, by hash in `definition_content`, and the
  cursor (§4.1).
- `thread_step_session(thread_id, step_id, handle)` holds the session for each step.

The agents and skills are rows of `thread_definition` and `thread_definition_file`, as a one-agent thread's are. That
table's key `(thread_id, kind, name)` already holds several agents. A skill carried by two agents is one row. Deleting a
thread keeps content that another thread's workflow still uses.

In Core, `ThreadCopyRecord` keeps its shape for a one-agent thread. It reads as null for a workflow thread. A workflow
thread's copy is `WorkflowCopyRecord(ThreadId, Name, Root, File, Agents[], Skills[], CursorJson)`, written by
`InsertWorkflowCopy` in the thread's command and read with its step sessions by `ReadWorkflowThreadAsync`.

**What 4a must keep (infosec, review 0001 fixes, M-1).** Before the runner exists, `ThreadEngine.LoadAsync` reads
`ReadWorkflowThreadAsync` for any thread with no one-agent copy, and a thread it returns is marked by
`ApplyWorkflowCopy` as a copy that cannot be read: no tools, and every turn fails with `AgentCopyUnreadable` before the
provider starts. 4a replaces that marking with the runner, and must keep the two properties under it: a thread with a
`thread_workflow` row is never loaded as the assistant (never `Agent` and `UnreadableCopy` both null, so never the full
tool set), and a copy whose workflow, agent or skill file content row is gone (`WorkflowCopyRecord.FileMissing`, read
through a `LEFT JOIN`) fails closed the same way rather than throwing or reading as no workflow. The marking's log line (1095, "agent copy unreadable") and its card sentence (DQ-127, "this thread's copy of its agent") are about agent threads; 4a replaces them for workflow threads, and its runner reads `FileMissing` itself.

At start, Core loads the workflow, then each agent it names, through the existing `LoadAgentAsync`, with the same roots
(project first). Any problem refuses the start with `AgentRefused(reason)`, and nothing is created. A workflow from
every project's folder uses only every project's agents. This follows the rule for an agent's skills (infosec review of
3a, M-2): a repository's agent of the same name cannot stand in for one the user's own workflow runs.

## 4. The runner

### 4.1 State

`ThreadEntry.Workflow` holds the parsed copy and a cursor. The **cursor** is the index into the top-level `steps` of the
step to run next. Only agent steps run in 4a, so a flat index is enough. 4b turns it into a path. It is stored in
`thread_workflow.cursor` as JSON, `{ "path": [i] }`, written in the same command as each step's `step_finished`.

**Sessions** are per step id, in `thread_step_session`, written as the thread's session is written today. The thread's own `Session` column is not used by a workflow thread.

**Outputs** are rebuilt at load from the thread's `step_finished` events that carry a `step`. The latest completed one
per id wins. They are kept in memory as `Dictionary<string, JsonElement>`.

### 4.2 A step

Running a step means a turn as today, with:
- `entry.Agent` set to the step's agent, from the copy;
- the session for the step id when `context: continue` and one exists, otherwise a new one;
- the user message as composed in §4.3. It is **not** written as a user `message` event, and it is not stored: the
  step's `step_started` records only its size in characters (`Given`). The Stages view (4c) rebuilds what the step was
  given from the copy and the earlier steps' outputs (accepted on record, ADR 0042, 2026-12-07: no second copy of
  confidential text in the log);
- `step_started` gains `Step` (the id), `Path` (`[i]`), `Begins` (true on a step's first `step_started`, absent on a
  retry's second attempt) and `Given`. `Round` is 4b's.

When the step's turn completes with valid output, the turn's end writes, in one command:
- `step_finished` (with `Step`);
- if there is a next step: `handoff { from, to }` and the cursor advanced, and the next step starts at once in the same
  task, without a `state_changed` (the thread stays Working);
- if it was the last step: the cursor past the end and `state_changed` to Done.

### 4.3 What a step is sent

```
<thread.task>

## What you are given

### <with-name>
<value>
...
```

The heading appears only when the step has `with:`. A value is rendered like this:
- a string as itself;
- a number or boolean in JSON form;
- `null` as "(none)";
- an object or array as indented JSON in a fenced block;
- a list as its items, one per line under `- `.

Each value is cut at 64 KiB, with "(cut at 64 KiB)" after it. The whole message is cut at 256 KiB. The step's agent
reads files named by a path field itself, from the working folder.

### 4.4 Failure, stop, pause, retry

These use the same paths as a one-agent thread. The cursor is not advanced by a step that did not complete. Retry sends
the step its composed message again, in the step's session when it has one. When the failure was `output_invalid`,
Retry sends the ask-again message, as 3b does. Resume after a pause continues the interrupted step in its session.

### 4.5 Recovery

At load, a workflow thread is rebuilt from its copy, its cursor and its `step_finished` events. A thread left `working` is
recovered as today (failed, retryable). Its Retry runs the step at the cursor.

### 4.6 After the end

A message sent in a Done workflow thread runs the agent of the last step that ran, in that step's session, as a one-agent
turn: `step_started` with no `Step`. The cursor does not move. "Run another workflow" (WsDone) is slice 5's.

## 5. Listing and choosing

`DefinitionStore.ListWorkflowsAsync(roots)` returns one listing per file: its name, description, root, state (Ready,
Hidden, Problem or NotYet) and the reason line. It checks each named agent through `ListAgentsAsync`'s results.

Contracts: `ListAgentsAsync` returns the same `AgentChoice` rows plus workflows, with `AgentChoice.Kind`
(`Agent | Workflow`) and `Name` set to the file name. `StartAsync(source, text, placement, agent, ...)` takes
`workflow:<file>` in `agent` for a workflow. The UI never builds that prefix by hand: `AgentChoice.Key` carries it.

UI: the agent chip's menu gets a "Workflows" heading after the agents, with rows of the same shape. A chosen workflow
sets the chip's text to the workflow's name, and the model chip shows "per step" (no model choice). No frame draws this
menu section; it follows the agent rows' look (a placeholder until the designer answers DQ-124).

## 6. The thread view

A step header row (`StepHeaderItem`) is drawn before each workflow step's first message, from `step_started`. It shows:
- "Step N" (10 px, 700, uppercase, 0.08em tracking, `text-secondary`), where N is the step's 1-based position;
- the agent (600, `title-ink`);
- the model in Geist Mono 11 px (`text-secondary`);
- a 1 px `border-color` rule;
- the outcome, from that step's `step_finished`: "Handed off" in `ok` with the check icon, "Done" for the last step,
  "Failed" in `danger`, and nothing while it runs.

These values are read from Main.dc.html. A retry's second `step_started` (attempt 2) draws no second header. The returned
block (3b) stays under the agent's message as it is.

The event log lists `handoff` as `from → to`.

## 7. Tests (AC traceability)

- Core, parser: valid files of each block kind, and every problem in §2.2 with its line (AC-2, AC-3). Conditions: each
  form, each literal kind, nesting, and malformed inputs (unterminated string, unknown operator, `in` without a list,
  too deep).
- Core, store: listing order, hiding, the not-yet line, a missing agent (AC-1 to AC-3).
- Engine, against a real SQLite file and the fake provider: a two-step run (AC-5, AC-8), the message the second step is
  sent (AC-6), context fresh and continue (AC-7), the copy surviving an edit (AC-4), stop and retry mid-step, and a restart
  between steps (AC-9). Also a message after Done (AC-10), and that the log has no values (AC-11).
- UI: the menu's Workflows section and the step header row, from deltas.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | A thread stores a copy of the user's own workflow file, its cursor and a session id per step, in the existing database; a step's composed message is not stored, only its size. Workflow files are `internal`; returned fields stay `confidential`, as task text |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | A step's agent is given the fields earlier steps returned, which the same provider already saw in this thread |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | The copy, cursor and step sessions are deleted with the thread, as a one-agent thread's copy is |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | Steps send the provider what a one-agent thread sends |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is inferred |

**Result:** No PIA: a workflow thread stores its own copy and cursor in the existing database and sends nothing new. Data inventory: add the cursor and step sessions to the thread rows.

## Risks

- One thread with several sessions: the CLI's session files under the provider's state folder grow per step.
  They are deleted with the thread, as today.
- A step's composed message can repeat a large returned field. It is capped (§4.3).

## Open Questions

- DQ-124 (to the designer): how the agent chip's menu shows workflows; until answered, a "Workflows" heading in the
  agent rows' style.
