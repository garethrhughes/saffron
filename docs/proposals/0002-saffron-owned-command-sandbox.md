# 0002 — Saffron runs every command in its own sandbox

**Date:** 2026-12-03
**Status:** Accepted (Gareth Hughes, 2026-12-03). Direction: "yes I think a saffron sandbox is the best
way forward here". Design: "Windows can pause for now, macOS too, also happy to drop flatpak … lets do
this as 2e". P-1, P-2, P-3 and P-7 were answered in those words. P-4, P-5, P-6 and P-8 were taken as
recommended under "otherwise yes", pending the owner's confirmation. Built as slice 2e. 2026-12-03, under [ADR 0042](../decisions/0042-what-comes-to-the-owner.md): P-4, P-5 and P-6 are accepted on record; P-8 (sending the report) is for the owner, item 10 of the [owner review](../decisions/owner-review-2026-12-03.md). Owner's answers, 2026-12-03 ([owner review](../decisions/owner-review-2026-12-03.md)): P-8 declined, "Don't send" (item 10); the rule that Saffron changes nothing on the system is amended for the `.deb` only, which will install an AppArmor profile for `/usr/bin/bwrap` (item 12, R-056); AppImage and dev builds keep the rule and show a one-time message naming the cause and the fix.
**Author:** Claude (Opus 5.5), from spike S10
**Related ADRs:** [0038](../decisions/0038-saffron-runs-commands-in-its-own-sandbox.md) (this
direction); would amend [0006](../decisions/0006-provider-interface-claude-code-cli-first.md),
[0008](../decisions/0008-process-boundaries.md), [0023](../decisions/0023-slice-2b-spawn-contract.md),
[0025](../decisions/0025-slice-2b-permissions-and-approval.md),
[0029](../decisions/0029-slice-2c-spawn-contract-and-isolation-canary.md),
[0030](../decisions/0030-git-guard-refuses-commit-and-publish.md)
**Evidence:** [spike S10](../../spikes/s10-command-sandbox/RESULT.md)
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md)

## Problem Statement

Slice 2b runs an agent's commands through the Claude Code CLI's Bash tool, inside the CLI's own
sandbox ([0023](../decisions/0023-slice-2b-spawn-contract.md)). That sandbox cannot start any command on
Ubuntu 23.10 or later with the default settings (Y-1). Its `apply-seccomp` helper creates a nested user
namespace and needs `CAP_SYS_ADMIN` in it. AppArmor's `unprivileged_userns` and `unpriv_bwrap` profiles
deny that (S10, kernel log). The only fixes need root and weaken the whole machine. So Y-1 is not a
one-time owner fix: it is every user of Ubuntu and the distributions built on it.

Second, a borrowed sandbox only serves the provider that brings it. The plan's second adapter (the C#
SDK with Saffron's own loop) and Bedrock through `Anthropic.Bedrock` have no sandbox at all. Another
agent CLI brings its own, with different rules, measured again on each of its releases.

## Proposed Solution

### 1. Summary

Saffron runs every agent command itself, in a sandbox it builds, through one tool, `run`, offered on
`saffron-bridge`. The CLI's Bash tool is turned off. The hub decides each call with the permission
engine as today, then the engine runs the command and returns its output. Every provider gets the
same tool, the same policy and the same sandbox.

S10 showed it works. On Linux, bwrap installs Saffron's seccomp filter itself (`--seccomp FD`), so no
nested namespace is needed. 25 of 25 probes passed on default Ubuntu, with no root and no AppArmor
denials. Claude used the bridge tool as well as Bash: Haiku 18/18 and Sonnet 12/12 in both conditions,
with the same turns, time and cost.

### 2. The tool

`run` on `saffron-bridge`, input `{command, description?, timeout?}`. Bash's own shape, without
`run_in_background` (O-5 stands) or `dangerouslyDisableSandbox`.

- **Working directory** carries over between calls in a thread (as Bash's does); it is kept by the
  engine per thread and reset to the workspace root at the start of each turn. Nothing else carries
  over: not environment variables, functions or processes. This closes V2c-19 by construction (an
  `unset GIT_DIR` cannot reach the next call).
- **Output** is stdout and stderr interleaved, sent to the model with the middle cut past 30,000
  characters, and an `Exit code N` first line when non-zero (as Bash). The whole output is kept as
  today's tool results are (a blob past 8 KiB, [0022](../decisions/0022-blobs-per-thread.md)).
- **Timeout:** 2 minutes by default, 10 at most. On timeout the sandbox is killed and the output so
  far is returned with a note.
- **Stdin** is `/dev/null`. A command that waits for input gets end of file.
- **Live output.** The engine owns the pipe, so the command tab ([0013](../decisions/0013-terminal.md))
  shows output as it arrives (S10 P4). The CLI's Bash could not do this (S3 finding g).

The description given to the model says what the sandbox allows (S10's `run_server.py` wording). The
CLI is told nothing else; the model was as fluent with this as with Bash in S10.

### 3. How a call flows

1. The CLI calls `mcp__saffron-bridge__run`. The CLI policy allows that tool, so the CLI does not call
   the permission tool for it.
2. The bridge forwards the call to the hub. The engine records the `tool_call` and runs the
   permission engine in [0025](../decisions/0025-slice-2b-permissions-and-approval.md)'s order: fixed
   rules (the git guard of [0030](../decisions/0030-git-guard-refuses-commit-and-publish.md) included),
   then the thread's exact Always-allow rules, then the user. It flushes the `decision` before
   anything runs, as today.
3. Once allowed, the engine runs the command in the sandbox, streams output to the command tab, and
   sends MCP progress notifications while it runs, so the CLI does not give up (S3 b: 30 minutes
   without them).
4. It returns the result to the bridge, and the CLI passes it to the model. Stop, or the turn's end,
   kills the sandbox (section 5).

An SDK or Bedrock adapter calls the same engine method in process, with no bridge.

### 4. The sandbox

One interface in Core, `ICommandSandbox` (`Start(SandboxPolicy, command) → SandboxProcess`), with one
implementation per platform in a new UI-free assembly, `src/Saffron.Sandbox`. That is the only place
bwrap arguments and the seccomp rules appear. A `SandboxArgumentsTests`, like `GitArgumentsTests`,
compares the bwrap arguments and the rule list Saffron hands libseccomp byte for byte. The compiled
program can differ between libseccomp versions, so it is checked by what it does: S10's probes run as
tests.

**The policy** (`SandboxPolicy`, built by Core per call):

| | Scratchpad | New worktree | My checkout |
|---|---|---|---|
| Writable | the scratch folder | the worktree | the checkout |
| Read-only inside it | — | the worktree's git admin folder, the common dir, a tree hooks folder | the git dir, a tree hooks folder |
| Git pin (environment) | `GIT_DIR=<data>/no-git-repository` | `GIT_DIR`, `GIT_WORK_TREE`, `GIT_CEILING_DIRECTORIES` as [0029](../decisions/0029-slice-2c-spawn-contract-and-isolation-canary.md) point 4 | the same |

The same in every kind:
- `$HOME` is empty except the writable folder, so the data folder, `~/.claude`, `~/.ssh` and the
  keyring are absent (S10 F2).
- `/` is read-only.
- Each call gets a private `/tmp` and `/run` (closes R-031's shared `/tmp`, Y-7).
- No network (O-3, O-11 stand), but loopback works.
- The environment is cleared to `PATH`, `HOME`, `LANG`, `TERM`, `TMPDIR`, plus the git pin and
  [0028](../decisions/0028-saffron-runs-git-against-untrusted-repositories.md)'s git overrides, so no
  token can be there (S10 P5). `~/.bashrc` is never read (closes R-014, Y-7).

**Linux, on proven parts.** Saffron writes no namespace or mount code of its own.

- **bwrap** does the namespaces and mounts. It is the same binary Flatpak, the Claude Code CLI and the
  Codex CLI use, and the only one Ubuntu ships an AppArmor profile for. That profile is why it works
  under Ubuntu's restriction where another namespace tool (nsjail, `unshare`) would not.
- **libseccomp** compiles the syscall filter. It is the system library (`libseccomp2`) that Flatpak,
  systemd, Docker and podman use, and is present wherever systemd is. Saffron calls it through
  `LibraryImport`: `seccomp_init`, `seccomp_arch_add`, `seccomp_rule_add`, `seccomp_export_bpf` to a
  memfd. libseccomp handles the architecture checks, x32, the multiplexed calls and the ABI details.
  S10's 63 hand-written instructions are the part this replaces.
- **The deny list starts from Flatpak's** (`flatpak-run.c`, `setup_seccomp`), which has been reviewed
  for years, then adds what Saffron needs beyond it.
- Flatpak works exactly this way: it builds the filter with libseccomp and passes it to bwrap with
  `--seccomp`. Codex's Linux sandbox has moved to the same design: bwrap plus an in-process seccomp
  filter, with Landlock kept only as a fallback.

What Saffron still owns is the policy (which folders, which calls, which variables) and the code that
joins the two. A missing libseccomp or bwrap fails the self-test with its own reason.

The filter refuses with EPERM:
- new namespaces: `unshare`, `setns`, and `clone` with a `CLONE_NEW*` flag;
- mounting, the new mount API and `pivot_root`;
- `ptrace`, the keyring calls, `bpf`, `perf_event_open`, `userfaultfd` and io_uring;
- `socket(AF_UNIX)`, which would reach the session bus, an ssh agent or `docker.sock`.

`clone3` gets ENOSYS, so libc falls back to `clone`. A foreign architecture or x32 call kills the
process. libseccomp enforces the architecture check itself.

**macOS and Windows: paused (P-1, P-2).** `ICommandSandbox` has no implementation there, so commands are
refused and file tools work as today. When macOS is resumed, the starting point is Seatbelt
(`sandbox-exec -p`, S10 `macos/probe.sh`, not run). It is weaker by design: there's no pid namespace,
so a command that calls `setsid()` outlives the call, and "no network" is a rule, not a namespace.

**A self-test** runs before the first command of each app session. It's a small set of S10's probes:
- a command runs;
- `unshare -U` is refused;
- a TCP connect fails;
- `~/.ssh` is absent.

If any fails, commands are refused with `sandbox_unavailable` and a card that says what is missing
(bwrap not installed, bwrap too old, user namespaces turned off), never a system change to make.
Amended 2026-12-03 (R-056, owner review item 12): the `.deb` installs an AppArmor profile that lets
`/usr/bin/bwrap` create user namespaces; other builds still change nothing and name the fix once.
S10 did not measure startup cost; the budget proposed is 50 ms per call (C-6).

### 5. Process lifetime

The pid namespace ends every process when its init dies; S10 P2 and P3 left nothing behind after a
`setsid` escape or a SIGKILL. Stop and each turn's end kill the sandbox's bwrap. `--die-with-parent`
covers the app's death. This closes R-029 on Linux. [0025](../decisions/0025-slice-2b-permissions-and-approval.md)'s
group-and-session kill and the start-up sweep stay, for the CLI process itself and for macOS.

### 6. What changes in the CLI contract

The changes, as contract version 9:
- `--tools "Read,Grep,Glob,Edit,Write"`: Bash goes.
- The policy allows `mcp__saffron-bridge__run` and keeps `ask` for the five file tools.
- The `sandbox` keys go, and the deny rules for `Bash(git commit:*)`, `Bash(git push:*)` and
  `Bash(gh pr:*)` go too. The hub's git guard and the read-only binds hold that lock now.
- The `init` checks no longer read `sandbox_enabled`: `CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1` forces it on
  (S10 finding), and with no Bash it guards nothing. The scrub stays.
- [0023](../decisions/0023-slice-2b-spawn-contract.md) point 7 (the `apply-seccomp` result) goes, and
  Saffron's self-test replaces it.
- M-B6's sandbox re-measure per CLI version goes. The canary stays.
- Expected, to check (C-3): with the CLI's sandbox unused, Z-3 (no commands in My checkout) and the
  mount-point part of Z-1 (empty entries in the git folders) stop.

The file tools stay the CLI's, gated by the hub and `FolderToolPolicy` as today. They are not
sandboxed, as today. Moving them into Saffron is for the SDK adapter, not this change.

### 7. Other providers

- **SDK loop and Bedrock:** offer `run` and Saffron's own file tools in process.
- **Another agent CLI:** turn its shell off and give it `saffron-bridge`. Unverified for any CLI but
  Claude Code. If a CLI can't turn its shell off, it isn't offered commands.

## Alternatives Considered

- **Keep the CLI's sandbox; tell users to run a root fix.** Rejected: it breaks on default Ubuntu,
  weakens the machine, and contradicts "Saffron never needs root".
- **`enableWeakerNestedSandbox`.** Not measured. It serves one provider at best and is weaker by name.
- **An AppArmor profile in the `.deb`.** It would attach to a user-writable binary under `~`, which is a
  hole, and it does nothing for the AppImage.
- **Wait for the CLI to change.** Report it anyway (P-8). Doesn't help other providers.
- **Other sandbox tools.**
  - **nsjail, Firejail, `systemd-run --user`:** nsjail and `systemd-run` create namespaces with no
    AppArmor profile of their own, so default Ubuntu strips their capabilities as it does the CLI's
    helper. Firejail is setuid root and has the weaker security record.
  - **Landlock alone** (an unprivileged kernel filesystem filter, on here): no pid or network
    isolation on its own. It is a possible second filesystem layer later, as in Codex's fallback.
  - **The Codex CLI's `codex-linux-sandbox` helper:** another vendor's binary, which brings back the
    dependency this proposal removes.
- **Run the whole CLI inside Saffron's sandbox.** S10's baseline did this. The CLI needs the network
  and its login, so its commands would have them too. Rejected as the main design; kept as a possible
  extra layer later.

## Impact Assessment

- **Security:** Saffron owns security-critical code: the filter, the binds and the environment. Each
  change to `src/Saffron.Sandbox` needs an infosec review, and the S10 probes become tests that run on
  each platform in CI (new risk R-054).
- **Closes or narrows:**
  - Y-1;
  - R-029 on Linux;
  - R-031's shared `/tmp` and its "never measured";
  - R-014's `~/.bashrc`;
  - V2c-19;
  - S3 finding g;
  - expected: Z-3 and part of Z-1 (C-3).
- **Unblocks:** the live tests owed after Y-1. They run against Saffron's sandbox instead: R-052,
  V2c-1, V2c-9, M-B1 to M-B5, V2b-8 to V2b-10.
- **New dependencies:** on Linux, bwrap 0.5 or later and libseccomp 2.5 or later. The `.deb` declares
  `bubblewrap` and `libseccomp2`. The AppImage needs them installed, and the self-test says so. The
  Flatpak target is dropped (P-3, [0039](../decisions/0039-drop-the-flatpak-target.md)).
- **Rework:** the slice 2b and 2c contract code and tests, the `sandbox_unavailable` path, the
  permission engine's tool names, the Always-allow rule tool (P-5). The approval card is unchanged.
- **Performance:** one bwrap start per command; to measure (C-6).

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | Command output is kept and sent exactly as Bash's tool results are today; live output goes only to the user's own command tab |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | It narrows it: a command, and so the agent and the provider through its output, can no longer read the home folder, other processes or the shared `/tmp` |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Output follows the tool-result rows and blobs of PIA 0001 unchanged; each call's `/tmp` is gone when it ends |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | No new party or network call; commands still have no network |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** PIA: [docs/privacy/0001-architecture-plan.md](../privacy/0001-architecture-plan.md)

PIA 0001 already assesses command output, its storage and what reaches the provider. This proposal
only narrows what a command can read, so no second assessment is opened.

## Open Questions

All answered on 2026-12-03. The owner's words are in the status line. Each item below shows the
choice taken.

- **P-1, Windows. Taken: paused.** No commands for now.
- **P-2, macOS. Taken: paused.** No commands for now; Seatbelt is the starting point when resumed.
- **P-3, Flatpak. Taken: (b) the target is dropped**
  ([0039](../decisions/0039-drop-the-flatpak-target.md), amends [0009](../decisions/0009-packaging-and-updates.md)).
- **P-4, Unix sockets. Confirmed: (b) allowed** by the owner, 2026-12-14, a security exception
  ([ADR 0067](../decisions/0067-the-sandbox-allows-unix-sockets-and-agents-are-told-about-it.md), point 1; R-076, R-077):
  `/run`, `/tmp` and the home folder stay hidden, and each host socket a command could still see is covered. Built in
  [feature 0023](../features/0023-working-in-the-sandbox.md). Earlier: (a) refused, as the CLI's sandbox does, taken pending
  confirmation.
- **P-5, existing Always-allow rules** stored for Bash. **Taken: (a) read as `run` rules, same exact
  text, pending confirmation.**
- **P-6, network. Amended by [ADR 0068](../decisions/0068-commands-may-reach-the-network-per-run-and-registries-through-a-proxy.md)**, the owner, 2026-12-15, a security exception (R-078): a command may ask for the network for one run, which the user approves each time; that run shares the host's network and keeps every other part of the sandbox. Built in [feature 0024](../features/0024-network-for-an-approved-run.md). Registries through Saffron's proxy follow in [feature 0025](../features/0025-registries-through-saffrons-proxy.md). Earlier: stays off, pending confirmation; a registry-only proxy so `npm install` works is a later proposal.
- **P-7, when. Taken: slice 2e,** before slice 3.
- **P-8, upstream. Taken: report it, pending confirmation.** Report the `apply-seccomp` failure to
  Anthropic (the CLI's sandbox runtime) with S10's evidence. **Declined by the owner, 2026-12-03:** "Don't send". The report is not sent.

## Checks before building

- **C-1:** the filter and probes on an arm64 Linux machine. libseccomp builds the aarch64 filter.
- **C-2:** S10 part B on a Mac, when macOS is resumed. **Done 2026-12-30** ([ADR 0090](../decisions/0090-commands-on-a-mac-run-in-a-seatbelt-sandbox.md)).
- **C-3:** with Bash off, does the CLI still make Z-1's mount-point entries, and can My checkout run
  commands (Z-3)?
- **C-4:** the self-test across Ubuntu 22.04, 24.04 and 26.04, Debian 12 and 13, Fedora and Arch, and
  on a kernel with unprivileged user namespaces off (it must fail cleanly).
- **C-5:** a `run` call over 30 minutes stays alive with progress notifications.
- **C-6:** bwrap start-up cost per call (cold and warm), against the 50 ms budget.
- **C-7:** a longer agentic task (a `create-feature`-sized run) with `run` against Bash. S10's tasks were
  small.

## Risks to raise

- **R-054 (new):** Saffron owns the command sandbox. A mistake in the filter, binds or environment is
  a hole with no vendor behind it. Treatment: one assembly; arguments compared byte for byte; S10's
  probes as tests on every platform CI covers; infosec review of every change; the self-test at
  start.
- Y-1, R-029, R-031 and R-014 to be updated as above once built.

## ADRs to write once approved

- [0038](../decisions/0038-saffron-runs-commands-in-its-own-sandbox.md): the direction, written now.
- [0039](../decisions/0039-drop-the-flatpak-target.md): the Flatpak target dropped, written now.
- The `run` tool, the sandbox policy and the self-test: amends 0023, 0025, 0029 and 0030, and
  supersedes 0023 point 7.
- The spawn contract v9.

## Acceptance Criteria

- **AC-1:** On default Ubuntu 26.04 with no root and no system change, an agent in a Scratchpad, a new
  worktree and My checkout runs a command after the user allows it, and the output appears in the
  thread and live in the command tab.
- **AC-2:** The S10 probes pass as automated tests through `ICommandSandbox` on Linux.
- **AC-3:** A Bash call is impossible: `init` lists no Bash tool, and the contract test proves it.
- **AC-4:** Stop mid-command leaves no process from the call (pid namespace), checked by a test.
- **AC-5:** A failed self-test refuses commands with `sandbox_unavailable` and the reason, and file
  tools still work.
- **AC-6:** `cd` carries over between `run` calls; an exported variable does not.
- **AC-7:** R-052's live test passes: a command can't read or write `<data>/snapshots`.
