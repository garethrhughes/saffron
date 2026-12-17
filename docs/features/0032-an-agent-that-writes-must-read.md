# 0032 — An agent that can write or edit files must also be able to read them

**Date:** 2026-12-17
**Status:** Planned
**Source:** The owner's live default run, 2026-12-17 (S4b-1: "Write fixed.txt, denied" on Claude Code 2.1.347); the owner's
answer the same day, "Load problem (Recommended)".
**Decision:** [ADR 0073](../decisions/0073-an-agent-that-writes-must-read.md).
**Builds on:** feature 0007 (agent files, tools), ADR 0054 point 1 (`AgentParser.CheckSkillsReadable`), feature 0009
(import), feature 0002 / ADR 0020 (the CLI preflight and its canary).

## Summary

An agent file that lists `Write` or `Edit` without `Read` shows a load problem saying to add `Read`, and is not offered
or run. The CLI preflight checks that Saffron's policy for a Read-and-Write agent still lets it write.

## Scope

**In:** the load rule and its message; every listing and start path honours it; the importer's preview; the preflight
canary step; the live check's `fixer` fixture gains `Read`.
**Out:** changing how tools are hidden from the CLI (`SpawnContract` deny list); adding `Read` automatically.

## Acceptance Criteria

- **AC-1** An agent with `Write` and no `Read`, or `Edit` and no `Read`, has one load problem on its `tools` line:
  "An agent that can write or edit files needs Read too: add Read to tools." With `Read` it loads as before.
- **AC-2** Such an agent is not offered in the agent chip or the skills manager's Add, is shown with its problem in Agents
  and skills, and a workflow naming it in a step has a load problem on that step naming the agent (as an unloadable agent
  does today). Tests at each place.
- **AC-3** The importer's preview of such an agent shows the problem; the file is written unchanged; `Read` is never added.
- **AC-4** The preflight canary runs a turn with an agent granted `Read` and `Write` (the rest denied as usual) that writes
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
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The canary's extra turn runs in the canary's own folder, as the preflight's turns already do |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It reads a tool list only |

**Result:** No PIA: a load rule and a preflight check on the user's own machine.

## Open Questions

None.

## Decisions

- D-1 Edit counts as writing (accepted on record: it cannot work without reading).
