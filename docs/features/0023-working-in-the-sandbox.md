# 0023 — Working in the sandbox

**Date:** 2026-12-14
**Status:** Built (pending review), 2026-12-14. Built after feature 0022 was merged (both touch the command runner).
**Source:** Manual: Gareth Hughes, 2026-12-14, after a Feature cycle run that never reached its reviewer: "Lets look at the
sandbox fighting, this is likely going to be an ongoing issue", then "Yes, allow sockets. And yes for the recommendations,
but don't include that text in the agents visible to the user, include it automatically in any agent", "Yes, it should"
(project commands allowed once per thread), and "failed steps still showed with a tick". Decisions:
[ADR 0067](../decisions/0067-the-sandbox-allows-unix-sockets-and-agents-are-told-about-it.md).
**Builds on:** feature 0006 (the sandbox, the self-test), ADR 0059 (toolchain folders), feature 0016 (run steps, the
preamble, `.saffron/commands.yml`), feature 0018 (the strip, stages), ADR 0064 (the optional check), feature 0003 (Always allow).

## Summary

Commands can use Unix sockets, with every host socket they could see covered over, so `dotnet test` and build servers work
in the sandbox. Every agent is told, in Saffron's hidden preamble, what the sandbox allows and which project commands exist.
A workflow runs its check once on the starting code and asks before going on if it already fails. A project command allowed
once in a thread is not asked about again there. A failed step no longer shows a tick.

## Acceptance criteria

### Sockets

- **AC-1** `SeccompRules` no longer refuses `socket(AF_UNIX)`; the byte-for-byte rules test and its description are updated.
  Other families are unchanged.
- **AC-2** Before each command, Core (or the sandbox, behind `ICommandSandbox`) reads the host's `/proc/net/unix`, takes each
  path socket (state listening or not; a path starting `/`) that would be visible in the sandbox (not under a folder the
  policy hides, `/run`, `/tmp`, or the home folder except toolchain binds), and adds a read-only bind of an empty file over
  it, after every other bind. Paths with characters bwrap cannot take, or that cannot be resolved, make the command fail
  closed with a sandbox reason, never run uncovered. Nothing about the paths is logged but a count.
- **AC-3** The self-test (and a `[HostOnly]` test) proves: a command can create and use its own Unix socket pair and a
  listening socket in the working folder; a socket the test listens on in a shown folder outside the working folder cannot
  be connected to; an abstract socket the test listens on cannot be reached; the session bus address, if any, cannot be
  reached.
- **AC-4** `dotnet build` and `dotnet test` of a small test project (in a `[HostOnly]` test, using the machine's SDK through
  the toolchain binds) succeed inside the sandbox with no special flags.

### Environment

- **AC-5** `CommandPolicy` adds `DOTNET_CLI_USE_MSBUILD_SERVER=0`, `MSBUILDDISABLENODEREUSE=1`, `DOTNET_NOLOGO=1`,
  `DOTNET_CLI_TELEMETRY_OPTOUT=1` and `SAFFRON_SANDBOX=1` to every command's environment, and run steps alike.

### The preamble

- **AC-6** `SaffronPreamble` gains a sandbox paragraph for every agent turn (single-agent threads and workflow steps):
  "Commands run in Saffron's sandbox. There is no network. Only the working folder can be written; the rest of the machine
  is read-only, and the home folder and the machine's services are hidden. Command output is already cut to fit, so do not
  pipe it through tail or head." When the thread's project has `.saffron/commands.yml`, it adds: "This project names its
  commands; prefer them to build and test:" and each `name: command` line, as fenced data, each command cut at 300
  characters and at most 20 entries. The text is never in an agent file, never shown in the UI, never stored by Saffron and
  never logged, as the rest of the preamble.
- **AC-7** The preamble's tests cover: no commands file, an empty one, a long one (the cut), and that a command text
  containing a fence cannot end the fenced block.

### The starting check

- **AC-8** A workflow thread whose workflow has a `run` of `project.commands.check` that is not skipped (ADR 0064) runs the
  check once on its starting tree before its first step, asked for under the thread's permission mode like any run. Its
  events are a `run` step with a reserved id `baseline` (not shown in the strip; shown in the stage list as
  "Check before the change").
- **AC-9** If it exits 0, the workflow starts. If not, the thread goes to Needs you with a gate: "The check fails before any
  change." with its last lines and "Carry on" and "Stop". Stop stops the thread. Carry on starts the workflow; every later
  step's preamble then says: "The project's check already failed before this change, with these last lines:" and up to 40
  lines, fenced; the report and the stage list say "The check failed before the change."
- **AC-10** A thread resumed after a restart does not run the baseline again if its result is recorded.

### Project commands allowed for the thread

- **AC-11** When the user allows a run of a project's named command (a `run` step of `project.commands.<name>`), a
  thread rule is stored for that exact command text from the thread's copy of `.saffron/commands.yml`; later runs of the same
  name and text in the same thread are allowed without asking ("allowed for this thread" in the event, "allowed · done" on the
  row by DQ-41's words). The approval card for a project command says "Allow for this thread" alongside "Allow once". An agent
  command with the same text is not covered by it. Tests cover: same text allowed, changed text asked, another thread asked.

### Failed steps

- **AC-12** In the strip and the stage list, a `run` step that exited non-zero, timed out or failed to start, and any step
  that ended failed, refused or interrupted, shows the failed mark (the danger cross from the States frame), never the tick;
  a skipped step keeps its skipped look. A test per ending holds it.

### Host-only tests

- **AC-13** `SaffronRootTests.Build_with_review_loops_until_the_check_and_the_reviewer_pass_then_writes_its_report` is
  marked `[HostOnly]` with the right need. The engine test fixture (and any shared fixture that starts the real sandbox or
  real git) throws at construction with "This test needs [HostOnly]: it is running inside Saffron's sandbox." when
  `SAFFRON_SANDBOX=1`, read through the fixture's options, not `Environment` elsewhere.

### Records

- **AC-14** Risk register R-076 and R-077 (ADR 0067's consequences); proposal 0002's P-4 marked confirmed as (b) by the
  owner; ADR 0038's line in AGENTS.md amended; corrections-log rows for the tick and the unmarked test. DQ-229 (the
  baseline gate's look) and DQ-230 ("Allow for this thread" on the card) added here and to the designer note.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | The project's command lines and the baseline check's last lines go to the thread's provider in the preamble, as a run step's output already does; nothing about a person |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The agent already reads `.saffron/commands.yml` and run output; sockets reach only what the command itself made |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | The baseline run is stored as any run step is |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The sandbox still has no network; telemetry is turned off for dotnet |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It concerns commands and tests only |

**Result:** No PIA: the data reaching the provider is of kinds it already receives, and nothing new is kept or sent elsewhere.

## Designer questions

- **DQ-229** The "check fails before any change" gate: its look, and where its last lines sit.
- **DQ-230** "Allow for this thread" on the approval card for a project command, beside "Allow once".

## Checks

The commands in AGENTS.md, the `[HostOnly]` tests run on the host, and the geometry check for the strip and the card.
