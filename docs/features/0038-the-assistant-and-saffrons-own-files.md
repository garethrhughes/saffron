# 0038 — The assistant and Saffron's own files

**Date:** 2026-12-23
**Status:** Planned
**Source:** Issue #40 and its scope comment (2026-12-22). Issue #41, the test of the skills' snippets, is built.
**Decision:** [ADR 0082](../decisions/0082-the-assistant-knows-saffrons-own-files.md)
**Builds on:** features 0007 (agents and skills), 0019 (the workflow skill), 0034 (project commands), 0006 (the `run` tool and the bridge)

## Summary

In a thread with no agent chosen, the assistant can explain, write and fix Saffron's own files, and check that Saffron would load them.

## Scope

**In:** the `saffron-files` skill; both skills for the built-in assistant; the `check_saffron_file` tool, its row and its limits; the spawn
contract; `workflow-author` and `saffron-workflows` told to check what they write.
**Out:** a tool that writes or proposes a file; a "Set up a check command" action; any change to who approves commands; schedules and
connections, which come with later slices.

## Acceptance criteria

- **AC-1** Saffron's own root ships `saffron-files`. Every snippet in it passes the test of issue #41.
- **AC-2** A new thread with no agent chosen has both skills, copied at its start, readable and never writable. A thread that already exists is
  unchanged. The Scratchpad has them too.
- **AC-3** The assistant's two skills come from Saffron's own root even when a project or the home folder has one of the same name.
- **AC-4** An agent from a file gets only the skills it lists, as before.
- **AC-5** `check_saffron_file` answers "loads" or the first problem with its line and reason, the same as the Agents and skills screen gives
  for that file. A test compares the two over the same set of files.
- **AC-6** It is offered to the built-in assistant and to agents given one of the two skills, and to no other. A call from another turn is
  refused as any tool that was not granted is.
- **AC-7** Paths outside ADR 0082 point 6 are refused with one sentence: absolute, `..`, a link anywhere on the way, a folder, a device, a
  name in other letter case, a git folder. Nothing outside the working folder is opened because of the path.
- **AC-8** No text from a file outside the working folder is in an answer, also when a workflow names an agent whose file in `~/.saffron` is
  broken. A test puts a mark in such a file and looks for it in the answer, the event log, the row and the log.
- **AC-9** It writes nothing: the working folder, the store's definitions, and what the user has accepted are the same before and after.
- **AC-10** The transcript shows a row: "Checked .saffron/workflows/release.yml", and "loads" or "doesn't load". Provisional words.
- **AC-11** An answer is at most 2,000 characters; one check at a time per thread; 10 seconds; Stop ends it.
- **AC-12** The log holds the kind of file, the result's code and the time taken. No path, name or problem text.
- **AC-13** The size of an assistant's first message before and after is measured and written here.
- **AC-14** The CLI lists exactly the tools the contract names, with and without the new one, or the turn fails closed as today.

## Streams

- **A** The skill, both skills for the assistant, AC-1 to AC-4 and AC-13.
- **B** The tool: bridge, hub, contract, Core service, row and log, AC-5 to AC-12 and AC-14.

Both touch what a turn is given (`ThreadEngine.Agents.cs`, `SpawnContract.cs`): A goes first, B builds on it.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | The row names a file in the project and whether it loads; the log holds a kind, a code and a duration |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | An agent can already read the files it may check; text from a file outside the working folder is never in an answer (AC-8). It can learn whether an agent of a given name exists in `~/.saffron`: a definition's name, not data about a person |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | The row lives and goes with its thread, as every row does |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The answer goes to the same model provider, in the same turn |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It validates files |

**Result:** No PIA: it validates files in the user's own project, and stores, logs and sends nothing new about a person.

## Risks

- A problem's text could carry something from the user's own files: point 7 and AC-8.
- Text in a checked file could address the agent: the agent can read the file already; the answer is fenced as data.
- The two skills could drift from the code: the test of issue #41.
