# 0024 — Network for an approved run

**Date:** 2026-12-15
**Status:** Built (2026-12-15), not yet reviewed; reviewer and infosec next
**Source:** Manual. Gareth Hughes, 2026-12-15: "How much effort is it to allow network? npm and nuget are obviously going to
need network access", then "both" (a network run approved per run, and registries through a proxy). Decisions:
[ADR 0068](../decisions/0068-commands-may-reach-the-network-per-run-and-registries-through-a-proxy.md) points 1 to 3, 8 and 9.
**Builds on:** feature 0006 (the sandbox, the self-test), feature 0003 (the approval card), feature 0023 (the socket cover, the
preamble's sandbox paragraph, Allow for this thread).

## Summary

The agent can ask for the network for one command. The user sees why on the approval card and can allow it with
the network, run it without, or deny it. Allowing it with the network is never remembered. That one run shares the host's
network, and keeps every other part of the sandbox.

## Scope

- the `run` tool's input (an optional `network` and its reason);
- the permission engine (a network call always asks);
- the approval card (its sentence and three choices);
- the command policy and `LinuxCommandSandbox` and `BwrapArguments` (no `--unshare-net` for that run; the DNS bind);
- the self-test;
- the preamble's sandbox paragraph;
- the tool row (a network mark);
- the records.

Feature 0025, the proxy, is not in scope.

## Acceptance criteria

- **AC-1** The `run` tool's schema gains an optional boolean `network`. The agent's existing `reason` field gives the
  why. A call without it is unchanged.
- **AC-2** A call with `network: true` always asks, even when an Always allow rule, an Allow for this thread rule or a
  project-command rule would allow the command. A deny rule still denies.
  - A workflow's `run` step cannot ask for the network: the workflow parser refuses a `network` key on it, with a clear
    error.
- **AC-3** The approval card for a network call:
  - leads with "This command asks for the network." and the agent's reason;
  - says once: "With the network it can reach the internet, your local network and services on this computer. The
    folders the sandbox hides stay hidden.";
  - offers "Allow with network", "Run without network" and "Deny". The keyboard order and default focus are those of the
    existing card, with "Allow with network" not the default;
  - offers no Always allow and no Allow for this thread.
  - "Run without network" runs it as any allowed command, and the agent is told it ran without the network.
- **AC-4** An allowed network run's bwrap arguments are the ordinary ones with the network namespace shared:
  - `--unshare-all --share-net`, or the explicit list without `--unshare-net`. Decide which, and test the arguments byte
    for byte.
  - Every bind, hidden folder, the socket cover, seccomp and the folder check are unchanged.
  - `ProcessTable`'s "Saffron's own mount namespace" logic is unaffected (only the network is shared).
- **AC-5** DNS works in a network run. If `/etc/resolv.conf` resolves into a hidden place (on Ubuntu,
  `/run/systemd/resolve/stub-resolv.conf`), that resolved file is bound read-only at its own path for that run only.
  - If the file cannot be resolved, or is not a regular file, the run goes on without it, and DNS may then fail. Never
    bind a folder.
  - A host-only test proves `getent hosts` resolves a name in a network run, or skips with a reason when the machine has no
    network.
- **AC-6** The tool row of a network run shows that it had the network: a small "network" label beside the command, in
  Geist Mono (DQ-231). The record of the call keeps `network: true` and whether the user granted it.
- **AC-7** The self-test for a network run still proves that a host path socket is covered. The abstract-socket proof is
  run for ordinary runs only. The self-test cache is keyed by the network flag, so a passing ordinary self-test does not
  stand in for a network run, or the reverse.
- **AC-8** The preamble's sandbox paragraph gains one sentence: commands have no network. When one needs it (installing
  packages, for example), pass `network: true` with a reason, and the user approves each time. Prefer one restore with the
  network, then build and test without it.
- **AC-9** Logs: an Information line says a run had the network (no command, no host). Nothing else changes.
- **AC-10** Records:
  - R-078 in the risk register: a network run shares the host's network namespace, so for that run abstract Unix
    sockets, host loopback services and the local network are reachable. Accepted by the owner, ADR 0068 point 1.
  - Proposal 0002 P-6 is marked amended by ADR 0068.
  - The CHANGELOG has an entry.
  - The designer note has DQ-231 (the network label) and DQ-232 (the card's sentence and the three choices).

## Tests

These are written first:
- the permission outcome for a network call under each kind of rule;
- the card's choices;
- the bwrap arguments for a network run, byte for byte;
- the resolv.conf bind: a link into `/run`, a plain file, a missing file and a folder;
- the self-test cache key;
- the workflow parser refusing `network`;
- the preamble text.

These are host-only:
- a network run resolves a name and opens a TCP connection to a public host (skipped with a reason offline);
- an ordinary run cannot;
- a network run still cannot connect to a covered host path socket.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | The thread keeps whether a run had the network; the log keeps that a run had it, with no command or host |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | A command the user approves, for that run, reaches what the same command would from the user's terminal; Saffron sends nothing itself |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | The flag is kept with the run, as the rest of the run is |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | Saffron makes no new call. The user chooses, run by run, to let a command make its own, as they would run it in a terminal |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It concerns commands only |

**Result:** No PIA: Saffron sends nothing new; the user decides, each run, whether a command may use the network.

## Designer questions

- **DQ-231** The "network" label on a tool row that had the network.
- **DQ-232** The network approval card: its sentence, and "Allow with network", "Run without network" and "Deny".

## As built

Decided on record ([0042](../decisions/0042-what-comes-to-the-owner.md)), 2026-12-15:

- **AC-4, `--share-net`.** A network run's arguments are `--unshare-all --share-net`, then the ordinary list unchanged.
  The explicit list (`--unshare-user --unshare-pid ...` without `--unshare-net`) would have to track every namespace bwrap
  adds to `--unshare-all`. `--share-net` has existed since bwrap 0.3; Saffron needs 0.5.0. A test checks the arguments
  byte for byte, and checks they equal the ordinary ones less `--share-net`, with files, toolchains, masks and covered sockets.
  `HostSockets` reads `--share-net` as an option with no mount (it refuses any option it does not know). The socket cover's
  view of a network run equals an ordinary run's (`SeenAt`, tested).
- **AC-5, the resolver file is a copy, not a bind** (corrections log). When `/etc/resolv.conf` is a link that resolves
  into `/run/`, to a regular file of at most 64 KiB of UTF-8, `ResolvConf` reads it as the run starts. It lays it read-only
  at its own resolved path with `--ro-bind-data`, as one of the policy's files, in the sandbox's own `/run`. Binding the host
  file would put a host `/run` mount (a tmpfs device) among the places the socket cover treats as shown; the copy shows
  nothing else of `/run`. Anything else (a plain file, which the read-only root already shows; a missing, dangling or folder
  link; a link outside `/run`; too large) lays nothing, and the run goes on. An ordinary run never gets the file.
- **AC-7, the self-test cache** is two entries, ordinary and network, in `CommandRunner` (`CheckedAsync(probe, network)`).
  Neither stands in for the other. As before, a `host_socket_unsafe` answer is not kept. A network self-test runs the
  probe's policy with the network. It passes `--network` as the script's first argument, so the script skips its
  `/dev/tcp` check. It listens on the path socket in the working folder only: no abstract socket, because a network run
  reaches abstract sockets (R-078).
- **AC-3, the card.** The order is Allow with network (the raised look, so it is not read as the default), Run without
  network (the primary look, the Allow once answer), then Deny. There is no default focus, as on every card (D-19). The
  engine grants the network only for `AllowWithNetwork` on a card whose offer is `network`. An Always allow sent for a network
  card keeps no rule and runs without the network.
- **AC-6, the label.** The label goes in the target column, in a two-column grid beside the command. Its width is
  `Metrics.ToolBox.ColumnGap` plus the word measured as the status word is (`StatusFontSize` × `MonoAdvanceEm` per
  character, plus 1): 62. The target gives way and keeps its head truncation. The style is `TextStyles.ToolStatus` (Geist
  Mono 11.5) in `Color.TextSecondary`; the design id is `span:tool-network`. The row's accessible name adds ", with the
  network". The look is a placeholder until DQ-231 is answered, as are the card's words (DQ-232).
- **The record.** The decision event carries `network`: true or false on a network card's answer, absent otherwise. The
  tool result carries `network: true` when the run had it, and so does an interrupted one. The projection reads that into the
  row. The agent is told "Ran without the network: the user chose to run this command without it." before the output.
- **AC-9.** `CommandRunner` logs event 1108 at Information, "Command ran with the network, as the user allowed for this
  run", with no command and no host.
- **The bridge.** The `run` tool's schema gains `network` (boolean). `PermissionTool` sets `PermissionFlags.Network` only for
  a JSON `true`. The description's network line now says how to ask. The agent's reason is the call's `description`, which
  the card already shows.

Host-only evidence (this machine, Linux 7.0, `/etc/resolv.conf` → `../run/systemd/resolve/stub-resolv.conf`):
`NetworkProbeTests`, 6 of 6. A network run resolves `example.com` and connects to it on 443. An ordinary run does neither.
A network run's `/etc/resolv.conf` reads as the host's. A network run cannot connect to a covered host socket in a shown
folder or in the working folder. The network self-test passes, and listens on a path only.

