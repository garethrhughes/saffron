# 0057 — A thread without the sandbox

**Date:** 2026-12-31
**Status:** Planned. Infosec's design review is under way. Built after feature 0056 and before part 6. The owner (Gareth Hughes) decided the direction, 2026-12-31 (ADR 0093).
**Decision:** [ADR 0093](../decisions/0093-a-thread-can-run-without-the-sandbox.md)

## Summary

Tests that need Docker or a database, and tools that need the user's own settings, can't run in the sandbox. **It ends when** the user turns the sandbox off for a thread in the message box, an agent there runs a test against a local container and commits its work, and Saffron's own Commit, Push and removal of the worktree still tell the truth.

A rule for all of it: with the sandbox off, nothing but a push, a pull request or another publish gets a new reason to come to the user.

## 1. Saffron tells the truth about an agent's commits (piece 1; useful by itself)

- **AC-1** The Commit panel lists what differs from HEAD as well as from the first snapshot: a file already committed as it stands isn't offered. When all is committed, the panel offers Push, and a workflow's `publish` step goes on to it.
- **AC-2** Beside Push, one line says how many of the commits to be sent weren't made by Saffron, and that no review looked at them. A line, not a question.
- **AC-3** A worktree is removed after a merge only when its HEAD is on the recorded branch or holds nothing that branch lacks; otherwise it is kept and the thread says why. The question before a thread is deleted counts commits that would be lost that way.

## 2. The switch (pieces 2 and 6)

- **AC-4** On when a thread starts, unless the user turned it off in the new thread's box. Only the user's press turns it; `SandboxSwitchPlacementTests` holds who may name the setter. It is stored with the thread, with an event of its own. A new thread never takes it over from another.
- **AC-5** Off counts only once it is stored. On counts at once, and says when it couldn't be stored.
- **AC-6** It is read for each command, under the thread's lock, not once a turn. An answer given under one state never runs a command under the other: the request is decided again. Cards that wait are looked at again. A command under way ends as it began.
- **AC-7** Turning it off shows one warning, each time: commands run as you; what they can read, change and send; that only the project can be brought back; that Saffron's own data and logins are readable too. After that the chip is amber. Each command's row and event keep how it ran.
- **AC-8** It isn't offered where the platform has no host for it (a Mac, for now).

## 3. Running a command (piece 3)

- **AC-9** Another host for commands, chosen by the switch alone. It is never "a sandbox with everything permitted", and a sandbox that is missing or fails never leads to it.
- **AC-10** Output, its limit, the time limits, Stop, and ADR 0079's exit status hold as they do in the sandbox. One command at a time in a folder.
- **AC-11** The command has a session of its own. When its shell ends, by Stop, by the time limit, by itself or because Saffron closes, that session is ended, so a server left in the background can't hold the command or outlive it. What starts a session of its own, or is started by another service (a container), stays. A crash's leftovers are ended at the next start, as today.
- **AC-12** The environment is the user's own shell's (feature 0045), without Saffron's or the provider's names, with `PATH` as their login shell gives it. No question for a password on the terminal. Handles aren't passed on.
- **AC-13** The next command starts in the folder the last one ended in, also outside the project. `/tmp` is the computer's own.

## 4. What is asked (piece 4)

- **AC-14** Commits and other git that only touches this computer, git that Saffron can't read, leaving the folder, and the network are asked about like any command.
- **AC-15** What publishes comes to the user: `git push` and its like, `gh`, `hub` and `glab`, and today's publishing and sending forms, also where git's command can't be read but names one. `curl` that sends to this computer itself isn't sending.
- **AC-16** Plain reading that stays in the project, its links followed, by a program from the system's own folders, runs unasked while the approving agent answers. Builds, tests and listed commands go to the approving agent. With the approving agent off, reading runs unasked only where the user allowed it for the thread, as today.
- **AC-17** An "Allow for this thread" for reading holds in both states. One for builds and tests, or for an exact command, holds only in the state it was given in.
- **AC-18** A command that names Saffron's own data, outside the thread's worktree, comes to the user. This is a check of the text, not a wall, and is described so.
- **AC-19** A skill that asks, a command an agent asks to run in the background, and an agent's own wish to leave the sandbox: as today.
- **AC-20** Read, Edit, Write and search stay in the working folder.

## 5. Steps, checks and what agents are told (pieces 5 and 6)

- **AC-21** Every agent step, `run` step and check follows the switch. A run keeps the state it ran in. A baseline from the other state isn't compared: "No comparison: the sandbox was switched since."
- **AC-22** The preamble, the tool's text and the refusals say what holds in the present state. A switch in the middle of a turn is told with the next command's result.
- **AC-23** The approving agent gets the fact of feature 0056, AC-28a, taken at the moment of the question.

## Pieces

| # | Piece | Needs |
|---|---|---|
| 1 | An agent's commits (AC-1 to 3) | nothing |
| 2 | The switch's state and storage (AC-4 to 6); migration 0024 | 0056's pieces 1 and 2 |
| 3 | The host (AC-9 to 13) | nothing |
| 4 | What is asked (AC-14 to 20) | 2, 3; 0056's piece 5 |
| 5 | Steps, checks and texts (AC-21 to 23) | 4 |
| 6 | The chip and the warning (AC-7, 8); last, so that nothing half built can be switched off | all; DQ-592, DQ-593 |

Each piece gets a named reviewer and infosec.

## Out of scope

- One command without the sandbox; file tools outside the folder; commands that go on after their call; a Mac; containers that Saffron runs itself (issue #106).

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | Commands can read whatever the user can, and their output is stored with the thread and goes to its provider |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | The thread's agents, and so its provider, can see any file of the user's; a command can send it anywhere |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | With the thread, as today. What a command leaves elsewhere is outside Saffron |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | Yes | Any place a command reaches |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** PIA needed: PIA [0011](../privacy/0011-a-thread-without-the-sandbox.md).
