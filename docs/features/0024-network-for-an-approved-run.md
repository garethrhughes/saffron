# 0024 — Network for an approved run

**Date:** 2026-12-15
**Status:** Built (2026-12-15): reviewer passed with comments, infosec approved with comments, after three rounds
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

## As built, round 2

After the reviewer's BLOCK (one Major, m1 to m4) and infosec's APPROVED WITH COMMENTS (M-1, M-2, L-1, N-1), and the owner's
re-confirmation (ADR 0068, point 10). Decided on record:

- **The engine's gate is tested (Major).** "Allow with network" answered on an ordinary card, or on a workflow run step's,
  runs without the network, records no `network` on the decision or the result, and draws no label
  (`NetworkCommandTests`). Dropping `asksNetwork &&` turns both red.
- **The agent's reason (M-1).** Core cleans it for every command's card (`CommandRules.ReasonForDisplay`). Line breaks, and
  runs of them, fold to one space. Hidden and reordering characters are drawn as `\u{XXXX}`, as the command is. It is cut
  to 300 characters with an ellipsis, never inside a drawn code or a surrogate pair. On a network card, "This command asks
  for the network." is its own label (`span:card-lead`, `BodySemibold`), and the agent's words are another label under it
  (`span:card-reason`), led by "The agent says: ". Both are placeholders until DQ-232 is answered. An ordinary card's body
  is the cleaned reason, as before.
- **Abstract sockets (M-2, ADR 0068 point 10): Saffron's own binary as an exec wrapper.** A thread inside the app scoped
  with Landlock was tried first. The host test found that every thread and process the scoped thread caused to be made
  inherits the scope (the child-reaping and pool threads), so later ordinary commands were scoped too. Had an unscoped
  thread made them first, network runs would not have been scoped. So a network run starts Saffron's own binary with
  `--saffron-scoped-exec /usr/bin/bwrap <bwrap's arguments>`. `Main` in the Linux head checks for that first, before GTK,
  settings or the single-instance lock. That process sets no_new_privs, applies a ruleset that handles only
  `LANDLOCK_SCOPE_ABSTRACT_UNIX_SOCKET`, and execs bwrap with an empty environment and the descriptors it inherited. It
  starts nothing but `/usr/bin/bwrap`. The wrapper is given only `DOTNET_ROOT`, from the app's environment or from the
  runtime it runs on, for a framework-dependent build. Nothing of the app is restricted, nothing new runs inside the
  sandbox, and nothing new is shipped. Feature 0025's helper can be a second mode beside this one. Landlock code and the
  mode live in `Saffron.Sandbox` (`Landlock`, `ScopedExec`, `ScopeWrapper`); the composition root builds the wrapper.
- **Where the kernel cannot scope** (Landlock ABI below 6; round 3 refuses a run with no wrapper), the run goes on, and the card adds "On this
  computer it can also reach abstract sockets, such as the display's." (placeholder, DQ-232). The sandbox says which
  (`ICommandSandbox.NetworkRunsScopeAbstractSockets`), and the engine reads it through `CommandRunner`.
- **The network self-test** listens on a path socket and, where scoped, an abstract one. Landlock refuses with EPERM, which
  the python and perl probes count as out of reach for an abstract target only. Without that, the self-test fails.
- **The card sentence** is now "With the network it can reach the internet, your local network and services on this
  computer, which may let it act as you. The folders the sandbox hides stay hidden." (placeholder, DQ-232).
- **ResolvConf (m2, m3, N-1).** The file is opened with `O_NOFOLLOW | O_NONBLOCK` and judged on that handle
  (`statx` with `AT_EMPTY_PATH`): a pipe or a device is never read, and nothing waits. Then it is read to at most 64 KiB
  and decoded as strict UTF-8. **Link chains:** the chain is followed one link at a time. A chain whose links outside
  `/run` end at a file in `/run` is laid at that file (the read-only root shows the links). A chain with a link inside
  `/run` lays nothing, because the sandbox's own `/run` would not have that link; the run goes on, and names may not
  resolve. That is a limitation, recorded here rather than laying links with `--symlink`. Tested: a pipe, non-UTF-8
  content, and both kinds of chain. Dropping the regular-file check, or decoding as Latin-1, turns them red.
- **`network` must be a boolean.** A `run` call whose `network` is there but is not JSON `true` or `false` is refused
  before anything is asked: "network must be true or false. Nothing ran." `PermissionToolCall`'s log line (event 4020)
  already writes the request's flags, so it now says `Network` when a call asked for it; it has no command or host.
- **Evidence for the UI (m4).** The `NetworkApproval` and `NetworkApprovalMinimum` regression guards draw the
  `waiting-network` fixture (a row that had the network, then a waiting network card) at 1440 by 900 and 960 by 640,
  in each theme: the label, the lead, the agent's words and the three buttons. Widening the label by 20 fails the guard.
- **Records.** R-078 is reworded and raised (Medium, High). The seccomp comment names the shared namespace (L-1). Corrections
  log row 106.

Host-only evidence, round 2 (Linux 7.0, Landlock ABI 8): `NetworkProbeTests`, 15 of 15. A host abstract socket is
refused with EPERM in a network run; the command's own abstract socket works; with ABI 5 assumed, the run reaches the host's
socket and the sandbox says it does not scope; both probes read EPERM as out of reach; the earlier six still pass.

## As built, round 3

After the reviewer's PASS WITH COMMENTS and infosec's APPROVED WITH COMMENTS on round 2, and feature 0026's review. Decided on
record:

- **The scope fails closed (infosec R2-1).** Where the kernel offers Landlock ABI 6, every network run is scoped or
  refused: with no scoped mode (`ScopeWrapper.ForThisProcess` gave none), `scope_unavailable`. The card's "abstract sockets
  are reachable" sentence is only for a kernel without ABI 6 (`NetworkRunsScopeAbstractSockets` now says what the kernel
  can do). Ordinary runs are unaffected.
- **The mode's files must not be writable by commands (reviewer Minor 1).** The scoped mode loads the app's program,
  assembly and runtime before it scopes itself. A network run is refused with `scope_wrapper_writable` when any of those
  folders (`ScopeWrapper.LoadedFrom`) is, or lies in, the run's working folder (as given and resolved; every writable bind
  lies in it) or another folder commands may write (the toolchain request's writable folders). This catches a dev build
  run from inside the project its thread works in. Decided on record; no hash of the files is taken.
- **A mode failure is a sandbox refusal (infosec R2-2).** `ReasonFor` reads the mode's `saffron: scoped exec:` line (it
  exits 126 with it) as `scope_unavailable`, so the agent and the row are told the network run was refused, never given
  an empty result.
- **No diagnostics in the mode (R2-4, reviewer Minor 2).** Its environment is the `DOTNET_ROOT*` variables and
  `DOTNET_EnableDiagnostics=0`, nothing else; tested exactly.
- **Refusals tested in a child process (reviewer Minor 3).** `ScopedExec.IsAllowed` is the pure check, with unit tests;
  the refusal itself runs the built app with the mark and checks exit 126 and the one line, so a regression cannot exec
  over the test host.
- **A repeated key is refused (feature 0026's review).** A `run` input with any key twice, at any depth (above all
  `network`), is refused before any decision: "The input has a repeated key. Nothing ran." Feature 0026 reads `network`
  last-wins; no reader now sees such an input.
- The pipe test runs under `SandboxRig.HangGuard`, so an open that waited would fail rather than hang.
- The new reasons' sentences say only the network run was refused, and to run it without the network.
- R-078 says both: closed or refused where ABI 6 is offered; a setuid bwrap refuses network runs only there.
- Mutations: dropping the fail-closed check, or the writable check, each turns its test red; the reason mapping and the
  repeated-key check were red before they were written.

