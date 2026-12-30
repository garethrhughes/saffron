# 0054 — A neutral command path

**Date:** 2026-12-30
**Status:** Built, 2026-12-30. Reviewer PASS WITH COMMENTS and infosec APPROVED WITH COMMENTS, both again after the merge with feature 0051; their points are fixed or in proposal 0005's cautions. Waiting for Linux's CI, the only place bwrap's probes run
**Source:** Manual (Gareth Hughes, 2026-12-29)
**Related proposal:** [0005](../proposals/0005-saffron-on-the-mac.md), part 3 · ADR [0090](../decisions/0090-commands-on-a-mac-run-in-a-seatbelt-sandbox.md)

## Summary

What the shared command code takes for granted about Linux moves behind the sandbox, so a Mac's sandbox can bring its own. On
Linux nothing changes: a command gets the same arguments, byte for byte.

## Background / Motivation

Core builds each command's policy and wraps it in a shell script. Both hold Linux values: the search path, `/tmp`, a file in
`/run`, and GNU `env --default-signal`, which a Mac's `env` refuses. The wrapper's tests are skipped on a Mac, so nothing says
whether its bash 3.2 runs it. Tried by hand on 2026-12-30, all 20 cases gave the right status on bash 3.2 once the signals were put
back by the Mac's own `perl`; with today's line, three were wrong.

`SandboxArgumentsTests` holds bwrap's arguments for a policy written by hand. Nothing holds them for the policy Core really
builds, so this part's own mistakes would pass it.

## Scope

**In scope**
- A golden test of the whole Linux path, written before anything else changes.
- The Linux values, behind `ICommandSandbox`.
- The wrapper on the Mac's bash 3.2, with its tests running there.

**Out of scope**
- A Mac sandbox (part 4). The Mac app still registers none, and every command is still refused.
- The self-test's script: it is already the sandbox's own (`ICommandSandbox.SelfTestScript`).
- The registry forwarder's port and the proxy variables (part 7), and the words agents and users read (part 4).
- The rest of #107 and #108.

## Decisions

| # | Decision | Why |
|---|---|---|
| D-1 | One record, given by the sandbox, holds what is fixed for a platform: the folders ahead of the system's, the system's program folders, how signals are put back and the program that is tried on. The search path is made from its folders | `SystemPrograms` trusts a program by where the search path finds it. Two lists could drift apart, and the wrong program be trusted |
| D-2 | The sandbox fills in what belongs to one run: `TMPDIR`, and the path of the stubs' exclude file. Core gives the file's content | ADR 0090 gives each run on a Mac its own folder, and Seatbelt can't lay a file over a path. A constant would be undone in part 4 |
| D-3 | The member has no default, and with no sandbox no program counts as the system's | A new sandbox must not take Linux's values without anyone noticing |
| D-4 | On a Mac, `/usr/bin/perl` puts the signals back and becomes the shell; SIGFPE stays as it came, which matters only if Saffron was started with it ignored. If it can't start the shell it exits 127. Without `perl`, signals stay as they came, as with an old `env` on Linux | Without that exit, `perl` ends with 0 and a command that never ran counts as passed (seen 2026-12-30), against ADR 0079 |
| D-5 | `/bin/bash`, `LANG=C.UTF-8` and the markers stay in Core | Both platforms have them (checked on macOS 27.2 only; older ones in part 4) |

## Acceptance Criteria

- **AC-1** Given the code before this part, when the golden test runs, then it passes; and it passes after it with no expected value
  changed. It goes from Core's own policy, through the sandbox's resolving, to bwrap's arguments with the whole wrapper text. It
  covers a worktree with hidden config and stubs, the Scratchpad, a project in a subfolder, a toolchain folder, a network run, a run with
  registry access and the self-test. Every expected value is written out, never read from the code's own constants. It runs on Linux and on a Mac.
- **AC-2** Given Linux, when a command runs, then the wrapper's text, the environment and the files laid over are as before.
- **AC-3** Given the source, when the placement test runs, then no search path, `/tmp`, `/run` or `env` option for commands is in
  `Saffron.Core`'s command code, and none of the Mac's either.
- **AC-4** Given `SystemPrograms`, when a program is looked up, then the folders are those of D-1's record; with no sandbox nothing is found.
- **AC-5** Given a Mac, when `CommandExitTests` runs, then it runs with the Mac's bash 3.2 and values and passes. A case that needs
  Linux's `/proc` has a Mac counterpart, or says why there is none. The number skipped is written here: 0 of 70 (macOS 27.2, 2026-12-30).
  `StrictStartTests`, which came with feature 0051, runs on a Mac too: 0 of 25 skipped.
- **AC-6** Given a program that can't be started after the signals were put back, when the wrapper ends, then the status is not 0. Given
  the cleared environment of a real command, then the control stream holds only Saffron's own lines.
- **AC-7** Given a Mac, when the app is composed, then it has no command sandbox and a command is refused with `unsupported_platform`.
- **AC-8** Given the tests of `CommandPolicy`, when they run on a Mac, then none fails for the linked temporary folder (#107). The
  check for a stub's own path isn't loosened.
- **AC-9** Given the same tests on a Mac, when compared with the baseline below, then no test that passed fails. Given
  Linux, when CI runs, then all pass: bwrap's own probes run only there.

**Baseline on the owner's Mac, 2026-12-30, before any change**

| Project | Total | Passed | Failed | Skipped |
|---|---|---|---|---|
| Core | 8,298 | 8,111 | 26 | 161 |
| Sandbox | 722 | 326 | 37 | 359 |
| Architecture | 141 | 141 | 0 | 0 |
| Engine, the 14 classes that use the command path | 308 | 304 | 4 | 0 |

The engine classes ran with `TMPDIR` in a folder with no link in it, the other three without. The whole engine project has never
passed on a Mac: it stopped making progress after 10 minutes with 273 failures, mostly in snapshots and projects, which later parts
build. Only Linux's CI can hold it.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | The same policy, built in another place |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | A command sees what it saw; none runs on a Mac yet |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Nothing kept or deleted changes |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | No network call is added |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** No PIA: a change inside the code, with the same behaviour.

## Left to later parts

The conditions infosec set for parts 4 to 9 are in [proposal 0005](../proposals/0005-saffron-on-the-mac.md), under "Cautions for the parts".
- **Part 7:** the card's warning on abstract sockets means nothing on a Mac.
