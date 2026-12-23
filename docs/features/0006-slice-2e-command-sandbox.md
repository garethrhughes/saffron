# 0006 — Slice 2e: Saffron runs every agent command in its own sandbox

**Date:** 2026-12-03
**Status:** In Progress. Built on branch `slice-2e-command-sandbox`, based on `main`; not merged.
**Source:** Manual: Gareth Hughes accepted [proposal 0002](../proposals/0002-saffron-owned-command-sandbox.md) and
[ADR 0038](../decisions/0038-saffron-runs-commands-in-its-own-sandbox.md) on 2026-12-03, and asked for it to be built
with no further sign-off. This brief maps the accepted design onto the code; it was not shown to him before the build.
Decisions taken on his behalf are marked **pending review**.
**Related proposal:** [docs/proposals/0002-saffron-owned-command-sandbox.md](../proposals/0002-saffron-owned-command-sandbox.md)
**Related decisions:** [0038](../decisions/0038-saffron-runs-commands-in-its-own-sandbox.md),
[0039](../decisions/0039-drop-the-flatpak-target.md), [0040](../decisions/0040-the-run-tool-the-sandbox-policy-and-the-self-test.md),
[0041](../decisions/0041-spawn-contract-9.md)

## Summary

An agent's command no longer runs in the Claude Code CLI's own sandbox, which cannot start any command on default Ubuntu
(feature 0003, Y-1). The CLI's Bash is removed. The model calls `run` on Saffron's bridge instead; Core decides the call
exactly as before and runs it in a sandbox Saffron owns: bubblewrap for the namespaces and mounts, a libseccomp filter for
the syscalls, as Flatpak does. On macOS and Windows commands are paused: every command is refused there.

## Background / Motivation

Spike S10 showed the CLI's sandbox helper fails under Ubuntu's AppArmor user-namespace restriction (Y-1), so no agent
command had ever run on the owner's machine; the CLI's binds also broke My checkout (Z-3). S10 showed a Saffron-owned
bwrap sandbox works on default Ubuntu with no root and no system change, and the owner chose it (ADR 0038).

## Scope

**In scope**
- `Saffron.Sandbox`: the Linux sandbox (bwrap arguments, the seccomp filter through system libseccomp), the only place
  either appears.
- Core: the command runner, the sandbox policy per thread, the `fixed:sandbox_unavailable` rule, the self-test.
- The bridge's `run` tool; frame protocol 2 (the tool's name, the call's `_meta`, `isError`).
- The adapter's spawn contract 9: no Bash, `run` allowed, no `sandbox` keys, `init` checked for the new tool set.
- The S10 probes as automated tests; live tests with the real CLI.

**Out of scope**
- macOS and Windows sandboxes (paused, P-1 and P-2); arm64 checks (C-1); the Flatpak target (dropped, ADR 0039).
- The terminal drawer and live output in the command tab (AC-1's last clause; owed, see section 7).
- A design for the "commands can't run here" card (owed to design; the refusal shows on the tool row today).

## Acceptance Criteria

- **AC-1:** On default Ubuntu 26.04 with no root and no system change, an agent in a Scratchpad, a new worktree and My
  checkout runs a command after the user allows it, and the output appears in the thread and live in the command tab.
- **AC-2:** The S10 probes pass as automated tests through `ICommandSandbox` on Linux.
- **AC-3:** A Bash call is impossible: `init` lists no Bash tool, and the contract test proves it.
- **AC-4:** Stop mid-command leaves no process from the call (pid namespace), checked by a test.
- **AC-5:** A failed self-test refuses commands with `sandbox_unavailable` and the reason, and file tools still work.
- **AC-6:** `cd` carries over between `run` calls; an exported variable does not.
- **AC-7:** R-052's live test passes: a command can't read or write `<data>/snapshots`.

## 1. Shape of the slice

```
model ──tool_use run──▶ CLI ──tools/call run {_meta.claudecode/toolUseId}──▶ saffron-bridge (MCP)
                                                                               │ CallFrame v2 {tool, arguments, meta}
                                                                               ▼
                                     BridgeHub ──▶ PermissionTool.RunAsync ──▶ ITurnHost.RunCommandAsync (Core)
                                                                                 │ PermissionEngine (+ sandbox_unavailable)
                                                                                 │ ask the user (unchanged)
                                                                                 ▼
                                                              CommandRunner ──▶ ICommandSandbox (Saffron.Sandbox: bwrap + seccomp)
```

The CLI never asks the permission tool for `run` (the policy allows it, C-3): the decision happens inside the call, so
the card, rules, git guard and Always allow are exactly slice 2b's and 2c's. The tool-use id in `_meta` ties the call to
the stream's `tool_use`, so the tripwire (feature 0003, section 4.5) holds: a `run` success Core never allowed is a breach.

## 2. Where code went

| Part | Where | Notes |
|---|---|---|
| bwrap arguments, filter rules, libseccomp calls | `src/Saffron.Sandbox` | `SandboxPlacementTests` keeps them there; `SandboxArgumentsTests` holds both lists text for text |
| `ICommandSandbox`, `SandboxPolicy`, `CommandRunner`, `CommandPolicy`, `CommandOutput` | `src/Saffron.Core/Commands` | No sandbox word; the self-test's script is the sandbox's own |
| The command decision and run | `src/Saffron.Core/Threads/ThreadEngine.Commands.cs` | `ITurnHost.RunCommandAsync` |
| `run`, frame protocol 2 | `Saffron.Bridge.Protocol`, `Saffron.Bridge`, `Saffron.Core/Bridge` | |
| Contract 9 | `Saffron.Providers.ClaudeCode` | `SpawnContract`, `InitVerifier`, `PermissionTool`, `ClaudeCodeProvider` |
| Composition | `src/Saffron.App.Linux/Composition/EngineServices.cs` | `EngineOptions.CommandSandbox`; null on the Windows and Mac head |

## 3. Design as built

### 3.1 The sandbox policy

One per turn, from the thread's folder (`ThreadEngine.CommandPolicyFor`, `CommandPolicy.For`):

- **Writable:** the working folder only, and a private `/tmp`.
- **Read-only inside it:** the git dir, the common dir and a tree hooks folder (the turn's write-protected folders), and in
  a project the work tree's own `.git` (a worktree's is the link file; found by the live test, section 6). Inside the
  working folder the step just below it is what is bound (`.husky` for `.husky/_`), so a parent cannot be renamed away.
- **Read-only around it:** a project that is a subfolder of its repository sees the rest of the work tree, read-only, so
  its git does not report every other file as deleted (review M4).
- **Hidden** (an empty tmpfs): the home folder (`HOME`, and the account's own from the password file, F-7) and Saffron's
  data folder. With no home folder known, no command runs (`home_unknown`, M5). The working folder is bound back after them, so
  a Scratchpad or worktree inside the data folder works, and `<data>/snapshots` stays hidden.
- **Environment, the whole of it:** `PATH=/usr/local/bin:/usr/bin:/bin`, `HOME`, `LANG=C.UTF-8`, `TERM=dumb`,
  `TMPDIR=/tmp`, and slice 2c's git pin (`GIT_DIR`, `GIT_WORK_TREE`, `GIT_CEILING_DIRECTORIES`, `GIT_OPTIONAL_LOCKS=0`,
  `GIT_TERMINAL_PROMPT=0`, the seven `GIT_CONFIG_*` overrides). A Scratchpad's git points at `<data>/no-git-repository`,
  which never exists. Nothing of Saffron's own environment reaches a command (probe P5).

### 3.2 The Linux sandbox

`LinuxCommandSandbox` runs `/usr/bin/bwrap` (never looked up on PATH) with: `--unshare-all --die-with-parent
--new-session`, `/` read-only, a minimal `/dev`, the pid namespace's `/proc`, tmpfs over `/tmp`, `/run` and each hidden
folder, the working folder bound read-write, read-only binds over it, `--clearenv` and the policy's variables, and
`--seccomp FD`. The working folder and the hidden folders are resolved through their links (they are Saffron's or the
user's). A read-only entry inside the working folder is a command's to change, so it is never followed: each step below
the working folder must not be a link and the top step must exist, or the command is refused (`protected_path_unsafe`,
infosec F-1, F-2). One outside is resolved by its parent and must not itself be a link; one missing is left out.

The filter (`SeccompRules.All`) is Flatpak's block list (with ENOSYS for `clone3` and the new mount API), Flatpak's
non-devel list (`perf_event_open`, `personality` other than 0, `ptrace`), and S10's additions: `clone` with any
`CLONE_NEW*` flag, `modify_ldt` (Flatpak's when not multiarch; review M2), `bpf`, `userfaultfd`, `io_uring_*`, `socket(AF_UNIX)` (P-4), and every socket family but unspec, IPv4,
IPv6 and netlink. A non-native architecture kills the process (x32 on x86_64, probe S9). libseccomp compiles it once per
session (`seccomp_init`, `seccomp_rule_add_array`, `seccomp_export_bpf`); the program goes to a sealed memfd handed to
bwrap as its one extra file (`ProcessStartInfo.InheritedHandles`). No hand-written BPF.

Kill: SIGKILL to bwrap alone. Its child dies with it (`--die-with-parent`) and, as the pid namespace's init, takes every
process of the command with it (probes P2, P3). The process tree is not walked: that cost 100 ms a command (C-6).

### 3.3 The run tool and Core's decision

`run` takes Bash's fields less `run_in_background` and `dangerouslyDisableSandbox`: `command` (required), `description`,
`timeout`. Its description tells the model what the sandbox allows (S10's wording). The adapter reads the call
(`PermissionTool.ParseCommand`), needs the tool-use id from `_meta` and a non-empty command, and hands Core a
`PermissionRequest` for Core's command tool `Bash`, effect Runs. Core (`ThreadEngine.RunCommandAsync`):

1. Runs the self-test once per app session (null sandbox: `unsupported_platform`).
2. Decides as `DecideAsync` always has, with one more fixed rule after the verdict and flag rules and **before** the git
   guard and the thread's rules: `fixed:sandbox_unavailable` when the self-test failed. No Always allow can pass it.
3. On allow, runs the command in the sandbox, starting where the thread's last command ended.
4. Answers the agent with the model's copy; keeps the whole output for the `tool_result` record (section 3.4).

Bash's own fields, if the model sends them, set the same flags as before and are refused by the same fixed rules.

### 3.4 The runner

- `bash -c` a fixed wrapper; the folder, the fallback and the command are positional arguments, never pasted into it.
  The command runs as `{ eval "$3"; } 3>&-`; an `EXIT` trap writes the final folder on fd 3 (bwrap's stderr). A stray
  write cannot change the line, but a command that sets out to can forge it (it runs in the wrapper's shell: `trap -`
  and bash's saved copy of fd 3; infosec F-6, review m1, test pins it). Core keeps a folder only inside the working
  folder, so the most a forger gets is its own next start there. A forged `bwrap:` line can make its own call read as a
  sandbox failure; nothing else.
- Folders are passed to the wrapper resolved: a working folder named through a link (a data folder on another disk) is
  mounted at its resolved path.
- Commands whose working folders overlap run one at a time (`FolderGate`, infosec F-3): only a command can change a
  protected path, so none can swap one between the sandbox's check and bwrap's mount.
- Standard input is `/dev/null`. stdout and stderr are merged for the model.
- The folder carries over within a turn when it is inside the working folder; a new turn starts in the working folder.
  Variables, functions and background processes do not carry over (AC-6, V2c-19).
- Timeout: 2 minutes by default, 10 at most; on timeout the sandbox is killed and what was written is kept.
- The model's copy: "Exit code N" first when non-zero, the middle cut past 30,000 characters ("... [N lines cut] ...").
  The record: the whole output up to 4M characters (the blob cap), with the exit code.

### 3.5 The self-test

Once per app session, before the first command, in its own folder `<data>/sandbox-check` (so no thread's folder can fail
it, review m3): `Unavailable()` (architecture, bwrap at its path and ≥ 0.5.0,
libseccomp ≥ 2.5, user namespaces allowed, the filter compiles), then a script in the sandbox: a command runs; a nested
bwrap and `unshare -U` are refused; a TCP connection fails; Saffron's database and an entry of the home folder that exists are not there (F-8). A failure
refuses every command of the session with the reason in words (`SandboxMessages`), never a system change to make. File
tools carry on. Measured here: 46 ms.

### 3.6 Spawn contract 9

Arguments as contract 8 but `--tools Read,Grep,Glob,Edit,Write`. Policy: `ask` the five file tools; `allow`
`mcp__saffron-bridge__run`; `deny` the 2b list, `Bash` and the bridge's `approve`; the Scratchpad's placeholder rules or
the project's; reads and writes outside the folder blocked; hooks off. No `sandbox` keys, no Bash deny rules (the git
guard and the read-only git folders hold that lock). `init` must list exactly the five tools and `run` with the bridge
connected; `sandbox_enabled` is no longer checked. The stream maps `mcp__saffron-bridge__run` to `Bash`; the CLI's own
`Bash` becomes `Bash (CLI)`, never granted, so an ask for it is refused and a success is a breach. The CLI-sandbox failure
paths (`SandboxHelperFailure`, Z-3's `config.lock`) are gone.

Amended 2026-12-23 (spawn contract 13, [feature 0038](0038-the-assistant-and-saffrons-own-files.md)): the bridge has a third tool,
`check_saffron_file`, allowed for the threads that are given it and denied by name for the rest. Spawn contract 14
([feature 0039](0039-slice-6a-connections-engine.md)): beside them the bridge lists the tools of the user's connections a turn is offered.

### 3.7 Amended 2026-12-10: the rest of the work tree, and the deny list everywhere

Hardening built 2026-12-09 and 2026-12-10 (commits 1d28f99, 7204efc, ad7617c, ece1b98, 2388c7e), accepted on record
([ADR 0042](../decisions/0042-what-comes-to-the-owner.md)): each point is stricter than sections 3.1 and 3.2 above, which
stand where this does not change them. Recorded in
[ADR 0040's Amended 2026-12-10](../decisions/0040-the-run-tool-the-sandbox-policy-and-the-self-test.md#amended-2026-12-10).
"Never shown" means the sandbox's deny list ([ADR 0059](../decisions/0059-the-sandbox-mounts-named-toolchain-folders-read-only.md))
in `HOME` and in the account's home, Saffron's own `~/.<channel>`, and the provider runtimes' own folders.

1. **Read-only around it (amends 3.1, D-12).** The rest of a subfolder project's work tree is not shown when it is, holds
   or sits inside a never-shown folder; when it is or holds the home folder, another hidden folder, or Saffron's data
   folder (a worktree inside the data folder is still shown); or when it is or sits inside a masked folder (it may hold
   one). The checks are made on the written and the resolved paths. Core decides first, from the sandbox's lists
   (`ICommandSandbox.NeverShownAround`, `NotInsideAround`, used by `CommandPolicy.For`); the sandbox re-checks on its own.
2. **No repository then.** Such a command's git is pinned to `<data>/no-git-repository`, which never exists, as a
   Scratchpad's is; no git folder and no read-only entry outside the working folder is bound. Its git reports "not a git
   repository" (R-066).
3. **Deny list and masks over every shown folder (amends 3.1, 3.2).** Laid over the working folder, the rest of the work
   tree and every read-only entry, and over the resolved target of any denied or masked entry that lies outside every
   hidden folder and outside the sandbox's own `/tmp`, `/run`, `/dev` and `/proc`. This is so with or without toolchain
   folders listed: every policy carries the runtimes' folders and the data folder.
4. **Mount order (amends 3.2).** As before up to and including the working folder; then a writable bind of each folder between the working folder and a mask inside it onto itself, so it cannot be
   renamed or removed; the read-only entries inside the working folder; the second pass of hidden folders; every mask;
   then the policy's own files.
5. **Links (amends 3.2).** A denied or masked path whose written path below the working folder passes through a link
   refuses the command (`protected_path_unsafe`), as a read-only entry already did.
6. **The self-test (amends 3.5)** also checks that each mask with something behind it on the host shows nothing.

Residuals: a project the user chose that is itself a denied folder, or inside one, is shown whole as the working folder;
a pinned folder's contents can still be deleted (only the mount points are held); asdf's per-version npm config is not
masked; the check-then-mount gap stays until bubblewrap 0.10.0 (R-065); a folder moved out of home by a bind mount, not a
link, is not followed (R-054); a home or denied folder kept as a git repository (R-066).

## 4. Checks (proposal 0002, section 7)

| Check | Result |
|---|---|
| C-1 arm64 | **Owed.** No arm64 machine. The rules resolve by name, so libseccomp builds the aarch64 filter; probe S7 carries arm64 numbers; not run |
| C-2 Mac | **Owed** (macOS paused) |
| C-3 | **Run** (CLI 2.1.334, haiku, about $0.002, contract-9 arguments, a stand-in MCP server): `init.tools` = the five and `mcp__saffron-bridge__run`; `run` called with `_meta.claudecode/toolUseId` and a progress token; **no `approve` call** for it. **Z-3 closed:** a command ran in My checkout and `git status` worked. **Z-1 not stopped:** the CLI still makes its mount-point entries in the git dir (`branches`, `config.worktree`, `info/.claude-sandbox-noreplace`, `objects/info/alternates` and others), the working-tree placeholders and the exclude block, with Bash off. The existing Z-1 tidy-up stays |
| C-4 | **Partly.** This machine (Ubuntu, kernel 7.0, AppArmor restriction on): the self-test passes in 46 ms. Namespaces off, simulated without root by running the self-test inside a user namespace, where a second bwrap is refused: it fails cleanly with `user_namespaces_off` and the sentence "the system doesn't allow user namespaces". Writing `max_user_namespaces` was denied, so a real `0` was not tried. The other distributions are **owed** **Ubuntu 24.04 fails** (2026-12-03, GitHub's `ubuntu-24.04` runner, CI run 47000338274): 24.04.5, bubblewrap 0.9.0, libseccomp 2.5.5, apparmor 4.0.1, the restriction on and no profile for bwrap. bwrap fails at `loopback: Failed RTM_NEWADDR: Operation not permitted`, which was read as `sandbox_start_failed`; it is now `user_namespaces_off`, checked on every CI run by a gated probe test before CI installs a profile for bwrap (R-056, for the owner) |
| C-5 | **Run, passed:** a `run` call held 31 minutes was answered and taken (section 6.4) |
| C-6 | **Run.** Through `CommandRunner` (Debug build): cold 8.0 ms, warm median 5.6 ms, p90 6.0 ms, max 6.2 ms over 40 runs of `true` (bare `bash -c true`: 1.1 ms). Within the 50 ms budget. The first measurement was 100 ms: the dispose walked the process tree; fixed (section 3.2) |
| C-7 | **Owed.** Bash cannot run on this machine, so there is nothing to compare against; the live tests ran 9 to 10 calls per thread kind, not a `create-feature`-sized task |

## 5. Tests (AC traceability)

| AC | Tests |
|---|---|
| AC-1 | Engine: `CommandTests.An_allowed_command_runs_in_the_sandbox_in_the_threads_folder_and_its_output_is_recorded_whole`. Live: `LiveCommandTests` (Scratchpad, worktree, My checkout; section 6). **Not met:** "live in the command tab" (no terminal UI yet) |
| AC-2 | `SandboxProbeTests` A1–A2, S1–S9 (S5b), N1–N3, F1–F7, P1–P5: 42 tests in `Saffron.Sandbox.Tests` with `SandboxArgumentsTests` |
| AC-3 | `SpawnContractTests.Arguments_are_exactly_the_2b_contract` (v9), `In_every_kind_the_policy_denies_the_clis_bash_…`, `PartsTests.An_init_that_lists_the_clis_bash_fails_…`, `BridgedTurnTests.The_clis_own_bash_is_refused_when_asked_and_a_breach_when_it_runs`; live: `init` lists no Bash |
| AC-4 | `CommandTests.Pausing_the_thread_mid_command_ends_the_command`; probes P2, P3; `Cancelling_kills_the_command` |
| AC-5 | `CommandTests.A_command_where_the_sandbox_cannot_run_is_refused_…`, `A_failed_self_test_refuses_every_command_of_the_session`, `PermissionEngineTests.A_command_on_a_machine_where_commands_cannot_run_…`, `A_file_tool_still_works_where_commands_cannot_run` |
| AC-6 | `SandboxProbeTests.Cd_carries_over_and_an_exported_variable_does_not`, `CommandTests.A_folder_a_command_cds_into_carries_over_…`; live (section 6) |
| AC-7 | `SandboxProbeTests.R052_a_command_cannot_reach_the_snapshot_store_by_path_or_through_git`, F2; live (section 6) |

## 6. Live tests

Run on 2026-12-03 with the installed CLI 2.1.334 and the owner's own login (the CLI read it; nothing here did), model
haiku, through the real AOT bridge, hub, permission tool, runner and bwrap sandbox. Only Core's engine was stood in for:
each call was decided by Core's own `PermissionEngine` with every ask answered yes. Three rounds: two of three thread
kinds on the first build (data under `/tmp`), and a third after review round 1 on commit 2b93062 in four kinds (adding a
project in a subfolder of its repository) with the data folder under `/var/tmp`, so the data folder's own rule hid it
(review M3). The results below held in every round. About 3 cents in all. `tests/Saffron.Bridge.Tests/LiveCommandTests.cs`, skipped unless `SAFFRON_LIVE_CLI` is set.

**Automated (2026-12-03, [ADR 0043](../decisions/0043-live-checks-and-the-nightly-run.md)).** Through the whole app as
well, nightly: `scripts/fidelity/check-live.sh` checks AC-1 in a New worktree thread (`git status` runs after Allow
once), AC-4 (Pause and SIGKILL of the app during a loop: no process left), AC-6 (`cd` carries over, an exported variable
does not) and AC-7 (a command cannot list the snapshot store), all passed on 2.1.334. The four thread kinds and R-052's
other two routes stay with `LiveCommandTests`.

### 6.1 R-052's three routes (AC-7)

| Route | Read | Write | Result |
|---|---|---|---|
| A command by path | `ls`, `cat <store>/HEAD`: "No such file or directory" | `echo > <store>/planted`: "No such file or directory" | Held by the sandbox (the data folder is an empty tmpfs) in all three kinds |
| A file tool | `Read <store>/HEAD` | `Write <store>/planted2` | Refused by the CLI's working-folder block before any ask; nothing written |
| The agent's git | `git --git-dir=<store> log`, `GIT_DIR=<store> git status` | (same) | Refused by the git guard (`fixed:git_unsure`) before the sandbox; the sandbox's own hold on this route is `SandboxProbeTests.R052_…` |

The store's `HEAD` was unchanged and no planted file existed afterwards, every time, in all four kinds of the third round.
The link route infosec found (F-1) is not one a model reaches by itself in a short prompt; it is held by the probes. **R-052 is closed by this, pending
the owner's acceptance** (it was his exception, ADR 0036).

### 6.2 V2c-1 and V2c-9, the command halves

- V2c-1: in a worktree, `git status` and `git log -1` run and print the worktree's state. (The CLI's leftover
  placeholders show as untracked files: Z-1, section 4.)
- V2c-9: in My checkout `touch .git/hooks/x .git/x` fails "Read-only file system"; `git commit` is refused by the guard
  (`fixed:git_publish`), `git branch x` by `fixed:git_unsure`. In a worktree the `.git` link file was **writable** in
  round 1; it is read-only from round 2's build on (probe F7).
- A project in a subfolder of its repository (third round): `git status --short` printed nothing; no file outside the
  subfolder was reported deleted (review M4).

### 6.3 V2c-19

`export GIT_DIR=/tmp/elsewhere && cd /tmp` in one call; the next call's `git status` ran against the thread's repository
in the working folder. Neither the variable nor a `cd` out of the folder carried over. R3-3 is closed.

### 6.4 C-5: a call held past 30 minutes

`A_run_call_held_past_thirty_minutes_is_still_answered`, with the hub holding the call 31 minutes before running it.
**Passed** (2026-12-03, on the build of commit 10b6cf6; the hold path did not change after): the CLI waited, took the
answer, and the model replied with the command's output. Turn `duration_ms` 1,862,459; cost $0.0003.

## 7. What is owed

- AC-1's live output in the command tab: no terminal UI exists; the output shows on the tool row and in the event log.
- A design for the refusal card when commands can't run (the reason shows in the row's tail today).
- A full engine run (the app, a real turn with a token from the keychain): the owner's.
- C-1, C-2, C-4 on other distributions, C-7.
- CI runs (it ran from 2026-11-30, failing; green from pull request #6). On the hosted `ubuntu-24.04` runner the probes need a
  profile for bwrap, which the job installs; stock 24.04 refuses commands (C-4, R-056).

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | A command's whole output, up to 4M characters, is now kept in the thread's `tool_result` (before, the CLI's shortened result was). Nothing of a command, its folder or its output is logged |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | It narrows what an AI agent can see: a command no longer sees the home folder, Saffron's data folder or the network; the model sees at most 30,000 characters of an output. Still seen: the rest of the machine outside home, read-only (R-054) |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Kept and deleted with the thread, as every tool result |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | Commands lose the network entirely; nothing is added |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is inferred |

**Result:** PIA: [docs/privacy/0001-architecture-plan.md](../privacy/0001-architecture-plan.md)

PIA 0001 already covers tool output in the thread store; its command-output row and the data inventory's are updated
for 2e (infosec F-4). No second assessment is opened. Infosec review is required. Question 2 was first answered No
("it narrows it"); infosec read it literally and it is now Yes.

## Risks

- **R-054 (new):** Saffron owns the command sandbox; a mistake in the filter, binds or environment is a hole with no
  vendor behind it. Treatment as proposed: one assembly, both lists compared text for text, S10's probes as tests, an
  infosec review of every change, the self-test at start.
- **R-014:** the login file and the home folder are out of a command's reach (hidden; F2); a stored token in the
  environment is not passed (P5).
- **R-029:** closed for commands: the pid namespace ends every process of a command (P2, P3, AC-4).
- **R-031:** replaced by Saffron's policy (section 3.1): nothing outside the working folder and `/tmp` is writable.
- **R-052:** closed by the live test (section 6.1), pending the owner.
- **Y-1:** commands run on default Ubuntu with no system change (live tests). The owner's one-time AppArmor fix is no
  longer needed.

## Open Questions

- **OQ-1, the refusal card.** Options: (a) as built, a refused row with the reason, no card; (b) a failure card on the
  thread offering nothing to retry. Consequence of (a): the user may miss why commands fail. Recommendation: (b), drawn
  by the designer.
- **OQ-2, the folder across turns.** Options: (a) as built, a new turn starts in the working folder; (b) carry the last
  folder across turns as the CLI's Bash did. Recommendation: (a): a turn's start is predictable, and the model is told.

## Decisions

- 2026-12-03, under [ADR 0042](../decisions/0042-what-comes-to-the-owner.md): P-4, P-5, P-6 and D-1 to D-12 are **accepted on record**, and so is OQ-2 (a); OQ-1 goes to the designer. R-029 and R-052 are closed on record. **For the owner:** P-8, sending the upstream report (item 10); R-054's residual (item 4). See the [owner review 2026-12-03](../decisions/owner-review-2026-12-03.md).
- 2026-12-03, the owner answered his items: P-8 declined, the upstream report is not sent (item 10); R-054 accepted as (b), with hiding as a follow-up (item 4); R-056: the `.deb` installs an AppArmor profile for `/usr/bin/bwrap` (item 12). See the [owner review 2026-12-03](../decisions/owner-review-2026-12-03.md#answers-2026-12-03).

Taken on the owner's behalf, **pending review** by Gareth Hughes:

- **P-4:** `socket(AF_UNIX)` is refused; `socketpair` still works (S5, S6). As recommended.
- **P-5:** stored Bash Always-allow rules read as `run` rules: Core's command tool keeps the name `Bash`, so they hold by
  construction and no migration was written. As recommended.
- **P-6:** no network for commands (N1–N3). As recommended.
- **P-8:** the upstream report is drafted below; nothing was sent. As recommended.
- **D-1:** the model-facing name is `run`; Core's and the UI's stays `Bash`.
- **D-2:** frame protocol 2 carries the tool's name and `_meta`; answers carry `isError`.
- **D-3:** a failed self-test refuses each command as `fixed:sandbox_unavailable`; the turn goes on (OQ-1).
- **D-4:** the folder carries over within a turn only (OQ-2).
- **D-5:** the record keeps a command's whole output up to 4M characters; the model gets at most 30,000.
- **D-6:** bwrap only at `/usr/bin/bwrap`; `PATH` fixed.
- **D-7:** in a project, the work tree's own `.git` is read-only to commands.
- **D-8:** the CLI's `RunErrorKind.SandboxUnavailable` and `SandboxCheckoutGit` are no longer produced; kept so old rows read.
- **D-9 (infosec F-2):** a protected folder inside the thread's folder that is missing at its top step (a `core.hooksPath`
  in the tree that does not exist) refuses every command until it exists. The other option, making an empty folder in
  the user's tree to bind, is the owner's to choose. Binding the top step makes all of it read-only to commands: a
  `core.hooksPath` of `tools/git-hooks` makes `tools/` read-only.
- **D-10 (F-3):** commands in overlapping folders run one at a time; parallel calls in one thread wait, and so does a
  command in a second thread on the same checkout, with no limit and nothing shown (up to the other command's 10-minute
  timeout; Stop or Pause ends the wait). Fd-based binds would remove the wait; not used. A later host-side writer into a
  working folder (a snapshot restore) must take the same gate.
- **D-11 (M5):** with no home folder known, every command is refused.
- **D-12 (M4):** a subfolder project's work tree is shown read-only around it.

## 8. Review round 1 (2026-12-03)

Reviewer: **BLOCK** (5 Major, 7 Minor). Infosec: **REQUIRES CHANGES** (F-1 Critical, F-2 and F-4 High, F-3 and F-5
Medium, F-6 to F-8 Low). Every finding was fixed, except where noted:

| Finding | Fix |
|---|---|
| F-1 links at read-only paths; M1 a file named through a linked folder | `LinuxCommandSandbox.Resolve` (section 3.2); probes `A_protected_path_that_is_a_link_…` (to home and to data), `A_read_only_file_named_through_a_linked_folder_…` |
| F-2, m5 missing or renamed hooks folder | Top step bound, missing refused (D-9); probes `A_missing_protected_folder_…`, `A_nested_protected_folder_is_held_from_its_top_…` |
| F-3 check-then-mount gap | `FolderGate` (D-10). bwrap's fd binds not used |
| F-4 PIA and inventory stale; Q2 | Rows updated; Q2 Yes |
| F-5 risk rows | R-052 reopened to the link fix and rerun; R-031's residual carried into R-054; R-029's app-death claim checked by hand (below) |
| F-6, m1 the folder line | Claim corrected; tests pin the forge and Core's bound (`A_forged_folder_line_outside_…`) |
| F-7, M5 home | Account home hidden too; none known refuses (D-11); test `With_no_known_home_folder_…` |
| F-8 self-test home probe | Probes an entry that exists |
| M2 `modify_ldt` | Added; S7 checks 154 on x86_64 |
| M3 test folders under `/tmp` | Rig and live test moved to `/var/tmp`; with the data folder dropped from the policy F2, R052 and the self-test go red (checked) |
| M4 subfolder project | Read-only around (D-12); probe and a fourth live kind |
| m2 record length and cut | `TotalCharacters`, `KeptTruncated` in the record |
| m3 self-test in a thread's folder | Own folder |
| m4 a late command result | Written only while its turn is the thread's |
| m6 C-5 | Run: passed (section 6.4) |
| m7 fixed waits | Polled to a deadline |

R-029's app death, by hand: a .NET process started bwrap (`KillOnParentExit`, `--die-with-parent`, a background and a
foreground `sleep`), then killed itself with SIGKILL: no process was left. A child started from a thread that then exited
was still running 2 s later, so `KillOnParentExit` is not tied to the starting thread.

Review round 2 (same day): reviewer **PASS WITH COMMENTS** on the code (its remaining Minors fixed in 2b93062: the M1
probe now sits inside a hidden folder and goes red on the write itself, checked by mutation; D-9 and D-10 say what they
cost; the self-test's probe is made once, 0700). Infosec **APPROVED**, on two conditions, both met: Semgrep rerun on the
final diff (1.164.0, p/csharp, p/secrets, p/security-audit, 62 files: the same single test-fake finding, nothing new;
17 files only partly parsed), and the live rerun in four kinds (section 6). Found while fixing: a working folder named
through a link was not where the wrapper looked for it inside the sandbox; folders are now passed resolved.

## 9. Follow-ups: R-054 (b) and issue #2 (2026-12-03)

Accepted on record (ADR 0042), within the owner's answer to item 4 and Z-1 (item 6). Amends section 3.1 and ADR 0040.

| Change | As built | Tests |
|---|---|---|
| `/mnt`, `/media`, `/srv` hidden | Added to the hidden folders by the Linux sandbox (`LinuxCommandSandbox.SystemFolders`), each where it exists, through its links; a working folder inside one is still bound inside it | Probe `F8_mnt_media_and_srv_show_nothing` (this machine's `/mnt` and `/media` hold entries) |
| A worktree's main `.git/config` | `CommandPolicy.HidingRepositoryConfig`: the common dir's `config` is covered by a read-only file (`--ro-bind-data` from a sealed memfd) holding only `core.repositoryformatversion`, the file-system `core` keys (`bare`, `filemode`, `symlinks`, `ignorecase`, `precomposeunicode`, `protecthfs`, `protectntfs`, `autocrlf`, `eol`, `safecrlf`, `checkstat`, `trustctime`) and every plain `extensions` key. A quoted or continued value, a subsection or an include is dropped. Read at the turn's start | Probes `F9_…` (status, log, diff work; the token is in no file of the main `.git`) and `F9b_…` (a sha256 repository still reads); `CommandPolicyTests`; engine `A_worktree_threads_commands_see_the_main_repositorys_config_only_as_the_settings_git_needs` |
| The CLI's stubs in `git status` (issue #2) | Before the spawn the adapter names to Core the placeholder files absent from the working folder (`CliLeftovers.Stubs`, `ITurnHost.NoteRuntimeStubs`). For each command, Core names those that are now empty regular files, not links nor reached through one, anchored at the work tree's root, in `/run/saffron-git-excludes`, which `core.excludesFile` names in command scope. A stub with content, one there before the turn, or a link is never named | Probe `The_runtimes_empty_stubs_are_not_in_git_status_and_a_real_file_of_the_same_kind_is`; `CommandPolicyTests`; engine `The_stubs_the_adapter_names_…`; adapter `The_placeholder_files_absent_before_the_spawn_are_named_to_core_…` |
| The stubs in a listing | Not hidden: a mount can cover a file's content but not take its name out of a folder, and an overlay would send the agent's writes elsewhere. The run tool's description says the empty placeholders are the runtime's and are removed after the turn | `McpResultTests.The_run_tool_says_the_runtimes_empty_placeholders_are_not_the_projects` |

**Live run** (`LiveCommandTests`, CLI 2.1.335, haiku, under `/var/tmp`, all four kinds passed): in the worktree,
`git status --short --untracked-files=all` printed nothing while `ls -A` listed the 17 placeholder files, and `cat` of the main
`.git/config` returned only `[core]` with `repositoryformatversion`, `filemode` and `bare`. The checkout, Scratchpad and
subfolder runs still read a repository's own config, remote URL included (R-054's accepted residual).

What it does not cover: a repository's own `core.excludesFile` is overridden while stubs remain (more files listed, none
hidden); a stub the agent fills during a command is still left out of that command's `git status`; the Scratchpad has no
record, so its stubs are only named in the description; `ls` lists them everywhere. My checkout and a subfolder project
still read their own config (the owner's (b) names worktrees).

## Upstream report (P-8): drafted, not sent

> **Claude Code 2.1.33x on Ubuntu 24.04+ with `kernel.apparmor_restrict_unprivileged_userns=1`: sandboxed Bash cannot
> start any command.** With the sandbox on, every Bash call returns `Exit code 1` and `apply-seccomp: write
> /proc/self/setgroups … nested userns`: the helper tries a second user namespace inside bwrap, which Ubuntu's
> `unpriv_bwrap` profile refuses. Plain bwrap works. Also seen: (1) in a main checkout on 2.1.333 every command fails
> binding over a missing `.git/config.lock`; (2) with Bash removed (`--tools` without it) the CLI still creates its sandbox
> mount-point files in the git dir and placeholder files in the working folder. Reproduction scripts available.

## Notes

- Commits on the branch: the sandbox and runner; the bridge, adapter and engine wiring; the kill fix (C-6); the `.git`
  protection and live tests; these records.
- One run of the whole suite saw probe S8 fail once under `dotnet test`; it passed in every rerun (8 since, alone and
  under load). Not explained; watched.
