# 0032 — An agent that can write or edit files must also be able to read them

**Date:** 2026-12-17
**Status:** Built
**Source:** The owner's live default run, 2026-12-17 (S4b-1: "Write fixed.txt, denied" on Claude Code 2.1.347); the owner's
answer the same day, "Load problem (Recommended)".
**Decision:** [ADR 0073](../decisions/0073-an-agent-that-writes-must-read.md).
**Builds on:** feature 0007 (agent files, tools), ADR 0054 point 1 (`AgentParser.CheckSkillsReadable`), feature 0009
(import), feature 0002 / ADR 0020 (the CLI preflight and its canary).

## Summary

An agent file that lists `Write` or `Edit` without `Read` shows a load problem saying to add `Read`, and is not offered
or run. The importer writes such an agent as it is and its preview says so; Saffron never adds `Read`.

## Scope

**In:** the load rule and its message; every listing and start path honours it; the importer's preview; the live check's
`fixer` fixture gains `Read`.
**Out:** changing how tools are hidden from the CLI (`SpawnContract` deny list); adding `Read` automatically; a preflight
write check (AC-4, withdrawn by the owner).

## Acceptance Criteria

- **AC-1** An agent with `Write` and no `Read`, or `Edit` and no `Read`, has one load problem on its `tools` line:
  "An agent that can write or edit files needs Read too: add Read to tools." With `Read` it loads as before.
- **AC-2** Such an agent is not offered in the agent chip or the skills manager's Add, is shown with its problem in Agents
  and skills, and a workflow naming it in a step has a load problem on that step naming the agent (as an unloadable agent
  does today). Tests at each place.
- **AC-3** The importer's preview of such an agent shows the problem; the file is written unchanged; `Read` is never added.
- **AC-4** *Withdrawn by the owner, 2026-12-17 ("Drop it (Recommended)"): the CLI preflight runs without the token, so it cannot run a turn that writes. A CLI version Saffron has not tested already stops at "Use this version anyway" (ADR 0020); with point 1, no agent has the shape that met the refusal. The gap left: after "Use this version anyway", nothing re-checks writes on that CLI version.* The preflight canary runs a turn with an agent granted `Read` and `Write` (the rest denied as usual) that writes
  one file in the canary's folder, and fails the preflight, naming the reason, when the file is not written. Contract
  tests with the fake provider cover pass and fail.
- **AC-5** `scripts/fidelity/check-live.sh`'s `fixer` declares `[Read, Write]`.
- **AC-6** Every existing agent test, the shipped agents and the tests' Feature cycle fixture load with no problem.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | It adds a load check on an agent file's tool list |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | No agent gains a tool; one class of agent stops loading |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Nothing is kept |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | It adds no network call: a load rule and an import notice, on the user's machine |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It reads a tool list only |

**Result:** No PIA: a load rule and an import notice on the user's own machine.

## Open Questions

None.

## Decisions

- D-1 Edit counts as writing (accepted on record: it cannot work without reading).

## As built

**Where.** The rule is `AgentParser.CheckWritesReadable` beside `CheckSkillsReadable` in
`src/Saffron.Core/Definitions/DefinitionParsers.cs`, with `WritesWithoutRead(tools)`, `WritingTools` (Write, Edit; D-1) and the
message `WritesWithoutReadReason`. `AgentDefinition.ToolsLine` (the `tools:` value's line) carries the problem's line.
`DefinitionStore.LoadFileAsync` runs it before the skills check, so every listing and start reads it from one place: the
chip (`ListAgentsAsync`), a start by name, Agents and skills (`ListDefinitionsAsync`), the skills manager's Add (only `Ready`
agents are offered or listed as having no Read) and a workflow's step ("The agent fixer cannot be used: ..."). The importer
(`ClaudeFormat.ConvertAgent`) adds the notice `ImportNoticeKind.WritesWithoutRead` and writes the tools as the source gave
them; the preview's "left out or changed" row says "N agent(s) won't load until Read is added to its (their) tools, as it
(they) can write or edit files: names" (wording accepted on record; no frame has the line).

**Tests per criterion.**

- **AC-1.** `DefinitionStoreTests`: `An_agent_that_can_write_or_edit_without_Read_is_a_problem_on_its_tools_line` (Write, Edit,
  Grep+Write+Edit; line and message), `An_agent_that_reads_or_does_not_write_loads`, `A_writing_agent_without_Read_is_listed_with_its_problem`.
- **AC-2.** `WritingAgentNeedsReadTests` (engine): the chip, a start by name (refused, no provider request), Agents and skills,
  the skills manager's Add (not offered, not in the no-Read list, Add refused), and a workflow step's problem naming the agent.
- **AC-3.** `ClaudeFormatTests.An_agent_that_writes_without_read_is_converted_as_it_is_with_a_notice_and_Read_is_never_added`
  and its negative; `DefinitionImportTests.An_imported_agent_that_writes_without_read_is_written_as_it_is_and_shows_its_problem`
  (preview notice, file written with the source's tools, then the load problem); `ImportAgentsTests` for the preview line.
- **AC-5.** `scripts/fidelity/check-live.sh`: the `fixer` declares `[Read, Write]`.
- **AC-6.** The whole suite passes unchanged except one case: `DefinitionImportTests.An_imported_agent_without_read_loads_without_the_shared_skill`
  used `disallowedTools: Read`, which leaves Write and Edit and so is now, by AC-3, an agent with the problem; that case is now
  `disallowedTools: Read, Write, Edit`, and the `disallowedTools: Read` case is covered by the AC-3 test. The shipped agents and
  the Feature cycle fixture load (the `SaffronRootTests` and the 4c fixture tests pass).

**AC-4, withdrawn by the owner (2026-12-17, "Drop it (Recommended)").** The preflight runs the CLI with no token and passes
only when the CLI could not authenticate (feature 0002 section 2.5, ADR 0020), so it cannot run a turn that writes. An untested CLI
version already stops at "Use this version anyway" (ADR 0020), and AC-1 removes the agent shape that met the refusal. The gap
left: after "Use this version anyway", nothing re-checks writes on that CLI version. ADR 0073 point 3 is amended.

**Accepted on record.**

- A thread started before this change resumes its own copy of its agent without the check, as with `CheckSkillsReadable`
  (a thread copies its agents when it starts, ADR 0011).
- The Markdown view's save does not run the rule (it checks only that the file parses), as for skills without Read; the saved
  agent then shows the load problem in Agents and skills.
- An agent with the command tool (`Bash`) and no `Read` can still read and write files through commands in Saffron's sandbox
  (infosec, Info): the rule is about the file tools the CLI may refuse, not a boundary on what an agent can touch.
