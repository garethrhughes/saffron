# 0067 — The sandbox allows Unix sockets, and agents are told about it

**Date:** 2026-12-14
**Status:** Accepted. Points 1, 4 and 6 are Gareth Hughes's, 2026-12-14: "Yes, allow sockets. And yes for the
recommendations, but don't include that text in the agents visible to the user, include it automatically in any agent",
and "Yes, it should" (point 6). Point 1 is a security exception, accepted by the owner; it confirms proposal 0002's P-4 as
option (b), not the (a) taken pending confirmation. Points 2, 3, 5, 7 and 8 are accepted on record
([ADR 0042](0042-what-comes-to-the-owner.md)).
**Related:** [ADR 0038](0038-saffron-runs-commands-in-its-own-sandbox.md) and proposal 0002 (P-4), [ADR 0058](0058-slice-4bs-decisions.md)
points 5, 6 and 11 (a run step is asked for; project commands; the preamble), [ADR 0059](0059-the-sandbox-mounts-named-toolchain-folders-read-only.md),
[feature 0023](../features/0023-working-in-the-sandbox.md).

## Context

The owner's first Feature cycle on Saffron itself ran four rounds without reaching the reviewer (thread of 2026-12-14,
10:23 to 10:48, read from its events):

- the check failed every round on one test, which needs the host (it runs a workflow's check for real) and was not marked
  `[HostOnly]`; it timed out after 20 s inside the sandbox;
- the developer spent about ten minutes rediscovering that MSBuild's build server and `dotnet test` fail in the sandbox,
  because the sandbox refuses `socket(AF_UNIX)`, which they use between their own processes;
- the owner answered 24 approvals, none of which could be always allowed, and approved the same check command every round;
- the strip showed the failed check steps with a tick.

P-4 refused Unix sockets so a command could not reach the session bus, an ssh agent or `docker.sock`. Every host socket on a
path is under `/run`, `/tmp` or the home folder on the owner's machine (checked from `/proc/net/unix`), all hidden by the
sandbox's mounts; abstract sockets are per network namespace, and every command has its own.

## Decision

1. **Commands may create Unix sockets.** The seccomp rule refusing `socket(AF_UNIX)` is removed. A command can then reach
   only sockets it can see.
2. **Every host socket a command could still see is covered.** Before each command, Saffron reads the host's
   `/proc/net/unix` and, for each listening socket path visible inside the sandbox (not under a hidden folder), binds an
   empty read-only file over it, so connecting fails. Abstract sockets stay cut off by the command's own network namespace.
   The sandbox self-test proves both: a socket the test opens on the host in a shown folder, and one abstract socket, cannot
   be reached from a command.
3. **The sandbox sets the dotnet tool variables**: `DOTNET_CLI_USE_MSBUILD_SERVER=0`, `MSBUILDDISABLENODEREUSE=1`,
   `DOTNET_NOLOGO=1`, `DOTNET_CLI_TELEMETRY_OPTOUT=1`, and `SAFFRON_SANDBOX=1`, which says a process is in Saffron's
   sandbox and promises nothing else.
4. **Saffron tells every agent about the sandbox, in its own preamble** (`SaffronPreamble`, ADR 0058 point 11): never in an
   agent file, never shown to the user. It says: commands run in a sandbox with no network; only the working folder can be
   written; the rest of the machine is read-only and the home folder and host services are hidden; output is already cut for
   you, so do not pipe it through `tail` or `head`; and, where the project has them, its named commands (`check`, `build`,
   `test` and the rest from `.saffron/commands.yml`) are listed as the way to build and test.
5. **A workflow checks its starting point.** A workflow with a `run` of `project.commands.check` runs it once on the
   thread's starting tree before its first step. If it fails, the thread asks the user before going on: "The check fails
   before any change." with "Carry on" and "Stop". Carrying on tells every later step, in the preamble, that the check
   already failed before the change, and gives them that run's last lines; the stage list and the report say so.
6. **A project's own named command, once allowed in a thread, runs without asking again in that thread.** The rule is the
   exact command text from `.saffron/commands.yml` as read when the thread started (the thread's copy), for this thread
   only; a changed text asks again.
7. **A failed step is drawn as failed.** A `run` step that exits non-zero, a step that failed or was interrupted, is never
   drawn with the tick in the strip or the stage list.
8. **A test that needs the host says so at once.** In Saffron's own repository, the shared test fixtures fail immediately
   with "This test needs [HostOnly]" when `SAFFRON_SANDBOX` is set, and the failing test is marked.

## Consequences

- `dotnet test`, MSBuild's server and other toolchains that talk to their own processes over a socket work in the
  sandbox; `.saffron/commands.yml`'s `check` line can be simplified later.
- R-076: a host process that makes a listening socket in a shown folder after a command starts is not covered for that
  command. R-077: point 2 depends on `/proc/net/unix` naming every path socket, which holds for the host's network namespace;
  a socket in another namespace (a container's) is not listed, and is covered only by the mounts.
- Point 5 costs one extra check run per workflow thread; a project with no check command is unchanged (ADR 0064).
- Point 6 amends feature 0003's exact-text Always allow (R-030) for project commands, which the user's own repository
  names; the agent cannot add one mid-thread, because the thread's copy is fixed when it starts.
