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

- the check failed every round on one test, which timed out after 20 s inside the sandbox. It was taken then to need the
  host; the review of feature 0023 found it waited for "no approval card" between two approvals, a state the view could
  skip, and it passes inside the sandbox once it waits for the card to change (corrections log, row 94);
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
2. **Every host socket a command could still see is covered.** Before each command, Saffron lays an empty read-only file
   over each host socket a command could reach, so connecting fails. Abstract sockets stay cut off by the command's own
   network namespace.

   *As built, on record (2026-12-15, after the reviews of feature 0023, round 3; [ADR 0042](0042-what-comes-to-the-owner.md)):*
   - The host's sockets come from `NETLINK_SOCK_DIAG` dumps (`UNIX_DIAG_NAME`, `UNIX_DIAG_VFS`), not `/proc/net/unix`:
     each name as raw bytes, and the device and inode of each bound socket's file. One dump is not one moment across its
     datagrams, so the sockets listed are those of two dumps together. A dump that is cut, interrupted or not as the kernel
     writes it refuses the command (`host_socket_unsafe`).
   - Devices are superblock devices, as the dump gives them: a file's device is its mount's, from `/proc/self/mountinfo`
     by the mount id `statx` gives (else the longest mount point over its path), never `statx`'s own device, which on
     Btrfs is a subvolume's. A mount id not in the list has it read again, then refuses; no mount id (a kernel older than
     5.8) refuses. The list is decoded as strict UTF-8. A shown folder makes its mount's device visible.
   - Visibility comes first: a socket on a file system no shown mount or folder is on is passed over unread. One named in a
     hidden place (`/tmp`, `/run`, `/var/tmp`, the home folder but its toolchain binds, the data folder, the deny list) is
     placed as any other if its folder resolves to a shown one; otherwise its name is looked at on the host, and it is passed
     over when the socket's own file is there with one link. When the name is gone, another file's, or one of several, its
     holders decide (the owner, 2026-12-15, "Skip other-namespace owners"): a holder in Saffron's own mount namespace refuses
     the command, and the user's row names the program (its `comm`, cleaned, 32 characters, never logged) and says closing
     it lets commands run again; the agent is told the plain reason, so the name never goes to the provider (on record).
     *Since [ADR 0080](0080-a-host-socket-that-closes-as-a-command-starts.md), points 7 and 8 (issue #31):* the row also names the
     socket and says what the user can do, and a socket file nothing listens on is still covered.
     The processes are read once per command, when a socket first needs it; ones that cannot be read refuse; a socket held only in another mount namespace (a snap, a PrivateTmp service) or with no holder
     this user can see is passed over (R-076 (d)). A name under `/proc` on a shown file system always refuses.
   - Any other name must be UTF-8 (a throwing decoder), absolute and free of control characters, or the command is
     refused. The name is looked up on the host: a socket there with the same device and inode and one link is covered
     where the sandbox shows it. Otherwise (renamed, replaced, hard-linked) its folder is searched for every entry with that
     file and each is covered; fewer found than its links, or none, refuses the command. A name behind a folder this user
     cannot search refuses when that folder is this user's (a command where it is writable could `chmod` it back); behind
     another user's, its holders decide as for a hidden name (feature 0023, round 6, review B-1 and M-1).
   - A socket that would refuse the command is taken to have closed, and passed over, only when two further dumps both
     leave it out.
   - Every folder a command may write and shares with the host (the working folder), and the rest of its work tree when it
     is shown read-only, is walked on the host side, without following links, and every socket file in it is covered,
     whoever holds it. The walk enters a folder on the same mount whatever device `statx` gives it (a Btrfs subvolume) and a
     writable mount inside; not a read-only one. A folder it cannot open refuses the command unless this user can neither
     search it nor owns it (only its owner may change its mode; round 6, review B-1). More than 1,000,000 entries or 256 folders deep refuses the command with
     `folder_too_large`: "Saffron could not check the project folder for sockets: it holds more than 1,000,000 files or
     folders nested deeper than 256." (the limit accepted by the owner, Gareth Hughes, 2026-12-15: "Yes, refuse and say
     why"; [feature 0023](../features/0023-working-in-the-sandbox.md)).
   - A command shown the rest of its work tree holds the whole tree's folder lease while it runs, so no other thread's
     command in another subfolder of it runs at the same time.
   - `/var/tmp`, and `/var/crash`, `/var/lib/php/sessions` and `/var/metrics` where they are sticky folders anyone may
     write, are hidden with an empty folder as `/tmp` is, so no shown folder is left for a host process and a command to
     share.
   - The self-test binds a host socket in a folder it makes in the probe's working folder (through a short link in a
     private temporary folder when the path is too long for a socket's address, never through `/proc`), and one random
     abstract socket, and the probe must reach neither. The probe connects to a path from inside its folder by its own
     name, so no length matters; only "refused" and "no such file" count as out of reach, any other error fails it. It binds
     its own socket by a relative name. It probes with python3, else perl; with neither, it fails rather than pass on a
     claim it did not check. A `host_socket_unsafe` self-test is not kept: the next command runs it again.
   - What is left is R-076; what refuses that no command could reach is R-077.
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
   **Amended, owner, 2026-12-15 (feature 0026):** "Yes". An agent's own `run` call of a listed line, exact to the byte,
   gets the same Allow for this thread offer and rule as a run step, when: the line is also in `.saffron/commands.yml` at
   the work tree's HEAD (a line an earlier thread's agent added or changed is asked each time); the call starts in the
   working folder; and it does not ask for the network. The user still approves it once per thread, seeing the full line.
7. **A failed step is drawn as failed.** A `run` step that exits non-zero, a step that failed or was interrupted, is never
   drawn with the tick in the strip or the stage list.
8. **A test that needs the host says so at once.** In Saffron's own repository, the shared test fixtures fail immediately
   with "This test needs [HostOnly]" when `SAFFRON_SANDBOX` is set, and the failing test is marked. *On record, 2026-12-15:*
   the fixtures that start the real sandbox or git refuse; the stand-in sandbox, which starts ordinary child processes,
   does not, because those run inside the sandbox (the engine tests pass there, `Build_with_review...` among them).

## Consequences

- `dotnet test`, MSBuild's server and other toolchains that talk to their own processes over a socket work in the
  sandbox; `.saffron/commands.yml`'s `check` line can be simplified later.
- R-076: what the cover leaves (a socket made after the dump and the walk, for that command; another namespace's sockets
  in shown folders outside the working folder; the self-test's limits). R-077: what the cover refuses that no command could
  reach, until it is gone.
- Point 5 costs one extra check run per workflow thread; a project with no check command is unchanged (ADR 0064).
- Point 6 amends feature 0003's exact-text Always allow (R-030) for project commands, which the user's own repository
  names; the agent cannot add one mid-thread, because the thread's copy is fixed when it starts.
