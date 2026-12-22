# 0038 — The assistant and Saffron's own files

**Date:** 2026-12-23
**Status:** Built (2026-12-23). Reviewed 2026-12-23: reviewer PASS WITH COMMENTS, infosec APPROVED WITH COMMENTS, fixed. See [As built](#as-built)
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
  for that file. A test compares the two over the same set of files. For a workflow that loads and that Saffron would refuse to start whatever
  the task, it says both, with the start's own reason; what depends on the task it leaves out and does not promise.
- **AC-6** It is offered to the built-in assistant and to agents given one of the two skills, and to no other. A call from another turn is
  refused as any tool that was not granted is.
- **AC-7** Paths outside ADR 0082 point 6 are refused with one sentence: absolute, `..`, a link anywhere on the way, a folder, a device, a
  name in other letter case, a git folder. Nothing outside the working folder is opened because of the path.
- **AC-8** No text from a file outside the working folder is in an answer, also when a workflow names an agent whose file in `~/.saffron` is
  broken. A test puts a mark in such a file and looks for it in the answer, the event log, the row and the log.
- **AC-9** It writes nothing: the working folder, the store's definitions, and what the user has accepted are the same before and after.
- **AC-10** The transcript shows a row: "Check .saffron/workflows/release.yml", and "loads" or "doesn't load". Provisional words.
- **AC-11** An answer is at most 2,000 characters; one check at a time per thread; 10 seconds; Stop ends it.
- **AC-12** The log holds the kind of file, the result's code and the time taken. No path, name or problem text.
- **AC-13** The size of an assistant's first message before and after is measured and written here.
- **AC-14** The CLI lists exactly the tools the contract names, with and without the new one, or the turn fails closed as today.

## As built

What the plan left open, or got wrong:

- **The row says "Check", not "Checked".** The row's name column is as wide as the other tools' names (Read, Write). No view changed.
- **A skill that cannot be read never stops the assistant.** When Saffron's own copy of one is missing or broken, a new thread starts without
  it and the log says how many. When a thread's stored copy is lost or altered, that skill is left out.
- **A build whose shipped folder is inside the home folder or a registered project gives the assistant neither skill, nor the check, always**,
  as it gives no shipped agent: an agent could write there. That is a development build run from its repository. Only the log says so (event
  1125), once. Accepted that the user is not told: it cannot happen to an installed `.deb`, whose folder is under `/usr/lib`.
- **A workflow can load and still never start**: with no agent step, with a sign-off first, with no step that runs, or with two agents that
  carry different skills of one name. The check says so from the start's own code. The Agents and skills screen and the menu still show such a
  workflow as ready: a question for the designer. The skill's name is not told, as one of the two agents is from outside the project.
- **One sentence for a file that is not simply read**: a link, no regular file, not in its folder as opened, or not readable. It names no
  entry. The screen gives the reason, as before.
- **Definition files are opened without waiting and without following a link out of their folder**, for every reader of them, so a pipe put
  in a file's place holds nothing. A skill may have at most 200 folders.
- **A thread that already exists has neither the skills nor the tool.** The tool goes with the skills a thread carries. An agent given a skill of
  the user's own named `saffron-files` or `saffron-workflows` has the tool too: it says what any such agent could find out.
- **`tools:` in an agent file cannot name the check.** Listing one of the two skills is the way to it.
- **Where the text comes from is kept beside each problem** (`Told` in `DefinitionStore`), and is empty unless the store knows that all of it is
  from the checked file or a limit of Saffron's. The check says only that; the screen's words are unchanged.
- **What an answer still tells of a file outside the project:** whether an agent or skill of a name is there and loads; and, by a workflow's
  `headline` or `body_from`, whether an agent there returns a field of a name the workflow already gives.
- **A worktree's own files are checked**, not the project folder's. In the Scratchpad the answer adds that a `.saffron` folder is not used there.
- **A commands file has no row on the Agents and skills screen.** AC-5 compares it with the reason a workflow that runs one of its commands gives.
- **A check stuck past 10 seconds keeps the thread's one place** until it has really ended, so checks cannot pile up. Later ones are told so.
- **A draft cannot be checked**: `.saffron/drafts/` is outside ADR 0082 point 6. `workflow-author` says so in its summary.

**The size of a first message (AC-13).** What the installed CLI (2.1.355) sent a stand-in model for "Hello" with no project, in characters:

| | System | Tools | Messages | Together |
|---|---|---|---|---|
| Before: no skill, no check | 7,903 | 10,506 | 1,285 | 19,694 |
| After: both skills, the check | 8,845 | 11,073 | 1,388 | 21,306 |

1,612 characters more (8%): 942 for the two skills' names and descriptions, 567 for the tool, 103 for the folder the skills are in.

**The CLI's tools (AC-14).** `InstalledCliToolsTests` ran 2.1.332, 2.1.334, 2.1.335 (the npm registry's packages, their published SHA-512
checked, nothing installed) and 2.1.355 with fresh folders, a made-up token and a stand-in model. With and without the check, `init` and the request
listed exactly the contract's tools, and the check was called through the real bridge and hub. 2.1.355 also sends the model a
`DeferredToolPlaceholder` entry, with or without this feature: "never call this tool", with no input, and not in `init`.

**Not proven:** a real model choosing the skill or the tool; the row on a screen; the Windows and macOS builds.

## Streams

- **A** The skill, both skills for the assistant, AC-1 to AC-4 and AC-13.
- **B** The tool: bridge, hub, contract, Core service, row and log, AC-5 to AC-12 and AC-14.

Both touch what a turn is given (`ThreadEngine.Agents.cs`, `SpawnContract.cs`): A goes first, B builds on it.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | The row names a file in the project and whether it loads; the log holds a kind, a code and a duration |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | An agent can already read the files it may check; text from a file outside the working folder is never in an answer (AC-8). It can learn, by a name it guesses, whether an agent or skill of it is in `~/.saffron` and loads, whether such an agent returns a field of a name it guesses, and whether two agents carry different skills of one name: facts about definitions, not data about a person (R-091) |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | The row lives and goes with its thread, as every row does |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The answer goes to the same model provider, in the same turn |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It validates files |

**Result:** No PIA: it validates files in the user's own project, and stores, logs and sends nothing new about a person.

## Risks

- A problem's text could carry something from the user's own files: point 7 and AC-8.
- Text in a checked file could address the agent: the agent can read the file already; the answer is fenced as data.
- The two skills could drift from the code: the test of issue #41.
