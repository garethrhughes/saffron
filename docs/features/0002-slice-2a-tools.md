# 0002 — Slice 2a: built-in tools in the Scratchpad

**Date:** 2026-11-30
**Status:** Built, in review (2026-11-30); review and infosec findings fixed or registered (2026-12-01, see [Review fixes](#review-fixes-2026-12-01), its [second round](#review-fixes-second-round-2026-12-01) and [third round](#review-fixes-third-round-2026-12-01)). Accepted (create-feature Step 1, 2026-11-30). O-1 answered (b), O-2 answered (b);
decisions D-1 to D-16 taken on the owner's behalf, still pending review.
**Source:** Manual (slice 2 part a, [decision 0019](../decisions/0019-slice-2-in-four-parts.md))
**Related proposal:** [docs/proposals/0001-architecture-plan.md](../proposals/0001-architecture-plan.md)
(accepted). No new proposal, following feature 0001's precedent: 2a stays inside that plan, its
decision records and [0019](../decisions/0019-slice-2-in-four-parts.md). Where it departs from
their wording (ADR 0006's spawn contract, ADR 0011's "durable before it runs", the plan's blob
layout) the departure is listed under [Decisions](#decisions) as pending review and under
[ADRs this design needs](#adrs-this-design-needs).
**Author:** Architect Agent. I had no shell: nothing here was built or run. A claim about the
Claude Code CLI is cited to spike S3, to the slice 1 build, or to the CLI's documentation (read
2026-11-30, "docs"), or it is marked **unverified** and has a check in
[section 9](#9-checks-to-run-before-building-unverified-cli-behaviour). Documentation is not
measurement: every "docs" claim the design leans on also has a check.

## Summary

A Scratchpad thread runs with Claude Code's built-in tools on. Each tool call shows as a row in the
thread and is kept in the event log. Until permission prompts exist (2b), a fixed policy decides
every call. The CLI binary is pinned and preflighted before the first real turn, and a broken turn
leaves the thread Failed with a Retry.

## Background / Motivation

Slice 1 streams text with tools off. Every later slice needs an agent that reads and edits files,
and the slice 1 security review made pinning the CLI (R-020) and blocking untested CLI versions
with a preflight (R-021) conditions for slice 2. Turning tools on in the Scratchpad first, before
prompts, projects or worktrees, keeps the first tool-carrying change small and keeps every tool
inside a folder Saffron created.

## Scope

**In scope**

- R-020: resolve the `claude` binary once, re-resolve only on a user action, show its path on the
  Providers card; refuse a binary or parent folder writable by group or other, or not owned by the
  user or root; refuse when path, inode, size or modified time differ from the probed binary.
- R-021: block untested CLI versions by default; a no-token preflight once per CLI version and
  binary before the first real turn; the plugins parse fails closed.
- Built-in tools on for Scratchpad threads. The granted set: Read, Grep, Glob, Edit, Write, limited
  to the thread's folder. Every other tool (Bash, web tools, Agent, Skill, Task and the rest) is
  denied without asking.
- Tool events (`tool_call`, `tool_result`, with output chunks if the stream gives them) in the
  store, with large payloads in blobs, and tool rows in the thread (name, short input, status, last
  lines of output; denied calls marked as denied).
- The idle timeout suspended while a tool call is open.
- The Failed state with the WsFailed card and Retry, which resumes the CLI session without
  re-running finished tool calls. Switch provider stays hidden.
- The PIA 0001 and data-inventory rows this makes real.

**Out of scope**

- `saffron-bridge`, the MCP hub, the permission engine, approval cards, `needs_you`, "always allow"
  (2b). R-014 stays unexercised: no agent command can run.
- Project folders, worktrees, git, deny rules for git and `gh` (2c). The planted-canary re-check
  of S3(d) in the preflight is 2c's (0019).
- Shadow snapshots and the diff panel (2d).
- The terminal drawer and command tabs (slice 7).
- The API key path and `--bare` (slice 9).
- A process group on Unix and a job object on Windows for the CLI's tree: owed by 2b, which is the
  first part that lets a tool start a long-lived child (D-12).

## 1. Shape of the slice

What changes against slice 1, in one turn. New in bold.

```mermaid
sequenceDiagram
    participant VM as Thread view model (Saffron.UI)
    participant TS as ThreadEngine (Saffron.Core)
    participant PS as ProviderSettingsService (Core)
    participant B as Blob store (Core) + writer (Storage)
    participant AD as ClaudeCodeProvider
    participant CLI as claude (pinned path)

    VM->>TS: SendAsync / RetryAsync
    TS->>PS: RecheckAsync: keychain, **pin trusted, preflight passed**
    alt **no passing preflight for this pin and contract**
        PS->>AD: **PreflightAsync(pin)**: no token, fresh folders, fixed text
        AD->>CLI: spawn, write "preflight", read init + "not logged in"
        AD-->>PS: **passed / failed(code)**; recorded in setting provider.claude.runtime
    end
    TS->>AD: StreamAsync(TurnRequest **+ Runtime pin, GrantedTools = 5**)
    AD->>AD: **re-stat the pinned file; refuse if changed**
    AD->>CLI: spawn **with --tools, --permission-prompts none, --settings policy** (X-1, ADR 0020)
    CLI-->>AD: system/init
    AD->>AD: verify init (**tools = the five, permissionMode = default**) (X-1)
    CLI-->>AD: text deltas, then assistant **tool_use**
    AD-->>TS: **ToolCallStarted(id, name, effect, target, input, verdict)**
    TS->>B: **blob if input > 8 KiB**, tool_call event [flush]
    TS-->>VM: **ItemsAppended(ToolCallItem Running)** (30 Hz batch)
    Note over AD,CLI: **idle timer suspended while a call is open**
    CLI-->>AD: user **tool_result**
    AD->>AD: **classify: succeeded / failed / denied; out-of-policy success = breach, kill**
    AD-->>TS: **ToolResult(id, outcome, text)**
    TS->>B: **blob if output > 8 KiB**, tool_result event (ref_seq = call)
    TS-->>VM: **ItemReplaced(ToolCallItem with status)**
    CLI-->>AD: result
    AD-->>TS: TurnCompleted, or TurnFailed
    TS-->>VM: state Done, or **Failed with FailureChanged(card)**
```

Reference graph: unchanged from slice 1. No package is added. The file identity reads (section
2.4) are `[LibraryImport]` calls in `Saffron.Platform.Linux` behind an interface in Core, as
libsecret was in slice 1.

## 2. Binary pinning (R-020) and the preflight (R-021)

### 2.1 What is pinned, and where it is kept

```mermaid
stateDiagram-v2
    [*] --> NotResolved: first start of a 2a build
    NotResolved --> Checking: resolved once automatically (D-5)
    Checking --> Refused: unsafe owner or mode, script, no version
    Checking --> Untested: version not on the tested list
    Checking --> Preflight: tested version (or allowed, O-2)
    Untested --> Preflight: user allows this version (only if O-2 = b)
    Preflight --> Trusted: passed
    Preflight --> PreflightFailed: failed (code shown)
    Trusted --> Changed: path, device, inode, size or mtime differ (checked at start and before every spawn)
    Trusted --> Preflight: app's contract version changed (new Saffron build)
    Changed --> Checking: user presses "Check again"
    Refused --> Checking: user presses "Check again"
    PreflightFailed --> Checking: user presses "Check again"
    Untested --> Checking: user presses "Check again"
```

Only `Trusted` lets a turn start. Every other state blocks the composer with
`SendBlock.RuntimeNotTrusted` (section 6.1) and the Providers card says why.

The pin is one setting, `provider.<id>.runtime` (for this adapter `provider.claude.runtime`), its
value a source-generated JSON record in Core:

```csharp
namespace Saffron.Core.Providers;

/// <summary>The program a provider drives, fixed when the user last resolved it (R-020). Not a secret; internal class.</summary>
/// <param name="FoundPath">Where it was found on the captured PATH, for the card.</param>
/// <param name="ResolvedPath">The final target after every link; this is what is started.</param>
public sealed record RuntimePin(
    string FoundPath, string ResolvedPath, ulong Device, ulong Inode, long Size, long ModifiedUnixMs,
    string Version, long ResolvedAt);

public enum PreflightOutcome { NotRun, Passed, Failed }

/// <param name="ContractVersion">The adapter's spawn-contract version the preflight ran under.</param>
public sealed record RuntimeSetting(
    RuntimePin? Pin, string? RefusedCode, PreflightOutcome Preflight, string? PreflightCode,
    int ContractVersion, long? PreflightAt, bool UntestedAllowed /* O-2 b only */);
```

The pin, the preflight result and the refusal code are replaced together on every resolution, so a
preflight result can never outlive the binary it ran against. `ContractVersion` is a constant in
the adapter (`SpawnContract.Version`, 2 in this slice), raised by any change to arguments,
environment or the `init` check; a stored result with another value counts as `NotRun`.

### 2.2 Resolving (the only PATH search)

`IProvider.ResolveRuntimeAsync` replaces `ProbeRuntimeAsync` (whose one caller was
`ProviderSettingsService`; it is removed, D-14). In the adapter, `Runtime/RuntimeResolver.cs`:

1. Find `claude` on the captured PATH (`ExecutableOnPath.Find`, unchanged).
2. Walk the chain: the found path, each symbolic-link hop, the final target. For each **file** in
   the chain and the **folder that holds it**, read its identity with `IFileIdentityReader`
   (section 2.4, `lstat` semantics for the hops, `stat` for the target). Refuse when any of them:
   - is owned by anyone but the current user or root (`refused_owner`);
   - has the group-write or other-write bit set (`refused_mode`), sticky folders included;
   - the target is not a regular file (`refused_not_file`).
3. Read the target's first four bytes. Refuse anything but a native executable (ELF on Linux:
   `\x7fELF`) with `refused_script` (D-6): a `#!` script runs an interpreter found on PATH, which
   this pin does not cover. **Unverified** that the owner's install is the native build (V-1).
4. Start the **target path** (not the found path) with `--version`, under the probe environment of
   slice 1. No version, a non-zero exit or the 10 s timeout: `refused_no_version`.
5. Re-read the target's identity after the version run; if it differs from step 2,
   `refused_changed_during_check`.
6. Return the pin. Core stores it with `Preflight = NotRun` and runs the preflight (2.3) at once
   when the version is tested (or allowed).

Nothing is logged with a path (the AGENTS.md rule): the log line carries the version, the outcome
code, the number of link hops and whether the found path and the target differ.

**When it runs** (D-5): automatically once, at the first start of a 2a build, when no
`provider.claude.runtime` exists; afterwards only when the user presses **Check again** on the
Providers card (`IProviderSettings.ResolveRuntimeAsync`). The keychain's "Try again" and "Unlock"
(`RefreshAsync`) no longer touch the runtime.

### 2.3 Checking at start and before every spawn

`IProvider.CheckRuntime(RuntimePin pin)` is synchronous and starts no process: it re-reads the
identity of every file and folder in the chain and applies the step 2 refusals again, then compares
the target's `(path, device, inode, size, mtime)` with the pin. Called:

- by `ProviderSettingsService.InitializeAsync` at every start (replacing slice 1's probe), and
- by the adapter in `Launch`, immediately before `IProcessLauncher.Start`, against
  `TurnRequest.Runtime`.

A mismatch at spawn is `TurnFailed(RunErrorKind.RuntimeNotTrusted, Retryable: false, code:
"runtime_changed")` with no process started; Core then re-checks and the card shows **Changed**.

**What this does not cover** (corrections-log pattern 4). The check and the `execve` are two
steps: a file swapped between them is started. A rewrite in place that keeps the size and resets
the mtime is not seen. Both need write access to a folder only the user or root can write, which in
2a no agent has (no shell; writes fenced to the scratch folder, section 3). 2b, which gives agents a
shell, must revisit this (a content hash at resolve and at start; new risk R-b in section 11).

### 2.4 File identity, behind an interface

```csharp
namespace Saffron.Core.Diagnostics;

public sealed record FileIdentity(bool IsLink, bool IsRegularFile, bool IsDirectory, uint OwnerId, uint Mode, ulong Device, ulong Inode, long Size, long ModifiedUnixMs);

public interface IFileIdentityReader
{
    /// <summary>The identity of the path itself (a link is not followed). Null when it does not exist.</summary>
    FileIdentity? Read(string path);
    /// <summary>The effective user id of this process.</summary>
    uint CurrentUserId { get; }
}
```

Linux: `src/Saffron.Platform.Linux/Files/StatxFileIdentityReader.cs`, `[LibraryImport("libc")]` on
`statx` with `AT_SYMLINK_NOFOLLOW` and a fixed-layout `struct statx` (stable across architectures,
unlike `struct stat`), and `geteuid`. Windows and macOS: `UnavailableFileIdentityReader` in
`Saffron.Platform`, which makes every check fail closed (`refused_unsupported_platform`), as the
secret store stubs do (slice 9 builds them). Registered by the heads.

### 2.5 The preflight (R-021)

`IProvider.PreflightAsync(RuntimePin pin, CancellationToken)` in `Runtime/Preflight.cs`:

| Step | What | Fails with |
|---|---|---|
| 1 | `CheckRuntime(pin)` | its refusal code |
| 2 | Delete and recreate `<data>/provider/preflight/config/` and `<data>/provider/preflight/work/` (0700) | `preflight_folders` |
| 3 | Spawn the **turn contract of section 3.1 exactly**, with a new session id, `CLAUDE_CONFIG_DIR` = the preflight config folder, working directory = the preflight work folder, and **no token variable** | |
| 4 | Write one user line with the fixed text `Saffron preflight` (no user data) | |
| 5 | Read until `result`, or 30 s | `preflight_timeout` |
| 6 | The `init` line passes `InitVerifier` with the 2a expectations (section 3.3), and its `claude_code_version` equals `pin.Version` | `init_<field>`, `preflight_version_mismatch` |
| 7 | No `stream_event`, no `assistant` line, no `tool_use`; the `result` has `is_error` and no `api_error_status` (the CLI could not authenticate, as S3 and the slice 1 build saw) | `preflight_authenticated` (something gave the CLI a credential) |
| 8 | The work folder holds nothing the CLI did not put there in the V-10 recording (the slice 1 build saw about 19 empty placeholders with the scrub on) | `preflight_wrote_files` |
| 9 | No file exists at the CLI's managed-settings path (`/etc/claude-code/managed-settings.json` and its `.d` folder on Linux; **unverified**, V-14). Managed settings can add hooks that `init` does not report | `preflight_managed_settings` (D-7) |
| 10 | Stop as for any turn; delete both preflight folders | |

The preflight is what R-021 asks for: every contract break `init` can show is caught on a fixed,
content-free message before any user message reaches that binary. It is not a test of the tool
policy: without a token no tool is called. The policy rests on the per-turn `init` check, the
tripwire (section 3.4) and the manual checks M-A2 and M-A5 per tested version.

**When it runs:** right after a resolution whose version is tested (or allowed), and at turn start
when the stored result is `NotRun` for the current `ContractVersion`. A turn waits for it (about
1 s, S3 measured `init` at a median 750 ms) and then starts, or ends `RuntimeNotTrusted` with the
preflight's code without any process being given the user's message. One preflight at a time:
`ProviderSettingsService` holds a gate, and a second caller awaits the first's result.

Tested versions stay `ClaudeCodeProvider.TestedVersions` (`["2.1.332"]`). Adding a version is a
code change with M-A1 to M-A5 rerun on it.

### 2.6 What the Providers card shows (no frame; DQ-29)

Under the Models row, the CLI row from slice 1 gains two lines, in the same row style:

- Line 1: "Claude Code" and the version in Geist Mono, and a status at the right: **Ready**, or a
  cross mark in `danger` with **Not checked**, **Changed**, **Not safe to run**, **Not a tested
  version**, **Check failed**.
- Line 2: the found path and, when different, `→` and the target, in Geist Mono 12
  `text-secondary`, with the home folder shown as `~` (the card is the user's own screen; the path
  is never logged).
- Line 3, only when not Ready: one sentence from `RunSentences` for the `RuntimeTrust` value
  (section 6.1), and the buttons **Check again** (`ResolveRuntimeAsync`) and, only if O-2 is
  answered (b) and the state is Not a tested version, **Use this version anyway**.

"Check again" is "a user action to re-resolve" in R-020's words. It searches PATH afresh, applies
every refusal, and on a tested version runs the preflight before the card says Ready.

## 3. The fixed policy, with no bridge

### 3.1 The 2a spawn contract

**As built** ([ADR 0020](../decisions/0020-slice-2a-spawn-contract-pin-and-preflight.md), departure X-1,
infosec F1): there is no `--permission-mode` argument; `--permission-prompts none` denies anything that
would prompt; `init` must report `permissionMode: "default"`. The CLI forces any other mode back to default
while the environment scrub is on (V-2). The policy's deny list also names `Edit(./<name>)` for each of the
17 placeholder files the CLI makes in the folder, for each of nine version-manager files (`.tool-versions`,
`.mise.toml`, `mise.toml`, `.mise.local.toml`, `mise.local.toml`, `.node-version`, `.nvmrc`, `.python-version`,
`.ruby-version`; infosec C2 of the second round), and `Edit(./.claude/**)`, `Edit(./node_modules/**)` (V-15).
`SpawnContract.Version` is 4. The block below is the design as first written; where it says dontAsk, read
the above.

Environment: slice 1's, unchanged (eight fixed and allow-listed pass-through variables; the token
only on a real turn). Arguments, with the additions in bold:

```
<pinned target path> -p --verbose
  --input-format stream-json --output-format stream-json --include-partial-messages
  --setting-sources ""
  --strict-mcp-config
  --disable-slash-commands
  --tools "Read,Grep,Glob,Edit,Write"          (was "")
  --permission-prompts none                    (new; X-1, was "--permission-mode dontAsk")
  --settings <the policy JSON below, inline>   (new)
  --model <alias>
  --session-id <uuid> | --resume <handle>
```

```json
{"permissions":{
   "allow":["Edit(*)","Write(*)"],
   "deny":["Bash","WebFetch","WebSearch","NotebookEdit","Agent","Task","Skill",
           "Edit(./.env)", … one per placeholder file (17, infosec F1) …,
           "Edit(./.claude/**)","Edit(./node_modules/**)"],
   "blockReadsOutsideWorkingDirectories":true,
   "blockWritesOutsideWorkingDirectories":true},
 "disableAllHooks":true}
```

Kept as one constant in `SpawnContract.PolicySettings`, written with `Utf8JsonWriter`, and compared
byte for byte by the arguments test.

What each layer does, and what it rests on:

| Layer | Effect | Evidence |
|---|---|---|
| `--tools` with the five names | Only these built-in tools are in the model's context. Naming Glob and Grep brings them back on Linux, where the default set leaves them out | S3 ran `--tools "Bash,Read"`; docs (cli-reference `--tools`; tools-reference "Glob tool behavior"). The exact five: **unverified**, V-2 |
| `--permission-mode dontAsk` (**not built**: X-1; `--permission-prompts none` in default mode instead) | "auto-denies every tool call that would otherwise prompt", with no prompt; reads inside the working directories need no rule. Explicit, because before CLI 2.1.302 a `-p` run with `DISABLE_TELEMETRY` (which Saffron sets) "could start in auto mode" | docs (permission-modes). **Unverified** on 2.1.332, V-3 and V-4 |
| `allow: Edit(*), Write(*)` | Pre-approves Edit and Write "only in the working directories"; the only working directory is the thread's scratch folder (no `--add-dir`) | docs (permissions, "Allow a file tool outside the working directories"). **Unverified**, V-3 |
| `blockReads…` / `blockWrites…OutsideWorkingDirectories` | The file tools refuse paths outside the working directories "in every permission mode". Reads keep an exception for "files Claude Code itself needs" | docs (permissions; requires 2.1.314). **Unverified**, V-4, V-12 |
| `deny` list | A bare tool name as a deny rule "removes the tool from Claude's context": a second lock if a later CLI made `--tools` additive. Deny is evaluated first and an allow cannot carve it | docs (permissions). S3 measured a scoped deny (`Bash(git commit:*)`) holding under `--setting-sources ""` |
| `disableAllHooks` | Hooks were already stopped by `--setting-sources ""` (S3(d)); this is the second lock the docs name | docs. **Unverified** that it is accepted with the other flags, V-13 |
| Placeholder deny rules (infosec F1, C2) | `Edit(./<name>)` for each placeholder file and each version-manager file, and `Edit(./.claude/**)`, `Edit(./node_modules/**)`: a write to one is refused. An Edit rule also refuses Write | V-15 (recorded, existing login, CLI 2.1.332, relative paths only; the absolute and `./` forms and the version-manager files are owed in the V-15 rerun). V-16 owed |
| Protected paths in the folder (`.claude/`, `.git/`, `.mcp.json`, …) | the CLI denies writes to them (X-1: with no approval surface); allow rules "do not pre-approve protected-path writes" | docs. V-5 |

Not passed, each because its subject is 2b or later: `--mcp-config`, `--permission-prompt-tool`,
`ask` rules (with dontAsk an `ask` rule is a deny; see O-1), the git deny rules (2c),
`--append-system-prompt-file`, `--json-schema`, `--max-turns`, `--add-dir`. Never: `--bare`,
`--safe-mode`, `--restricted` (S3 d6: changes tool behaviour in ways not explored; see
Alternatives in section 12), `--dangerously-skip-permissions`.

This departs from ADR 0006's amended contract ("`--permission-prompt-tool`, and `--settings`
carrying an `ask` rule for every granted tool") until 2b brings the bridge. 0019 sanctions a fixed
policy with no prompts; the ADR amendment records the interim contract (D-2).

### 3.2 `TurnRequest` in 2a

`GrantedTools` is set by Core from one constant, `ScratchpadPolicy.Tools` (`Read`, `Grep`, `Glob`,
`Edit`, `Write`). The adapter accepts exactly that set or the empty set (a text-only turn is still
legal); any other list throws `NotSupportedException` before anything starts, as in slice 1 (AC-9).
New optional `init` property: `RuntimePin? Runtime`; the adapter ends a turn with
`TurnFailed(RuntimeNotTrusted, false, code: "runtime_not_pinned")` when it is null. `TurnTimeouts`
gains `ToolCeiling` (D-9).

### 3.3 What `init` must say in 2a

Every slice 1 check stays (`mcp_servers` empty, `skills`, `slash_commands`, `memory_paths`,
`analytics_disabled`, `plugins` failing closed, `cwd`, `session_id`). Two change or join:

| `init` field | Must be | Code on failure |
|---|---|---|
| `tools` | **exactly** the granted set, as a set of strings (order ignored; no extra name, no missing one). `InitLine.Tools` becomes `IReadOnlyList<string>?` instead of a count; a field that is missing or not a list of strings fails | `init_tools` |
| `permissionMode` | the string `default` (**as built**, X-1 and [ADR 0020](../decisions/0020-slice-2a-spawn-contract-pin-and-preflight.md); first designed as `dontAsk`) | `init_permission_mode` |

V-2 verified the five names and nothing else on 2.1.332, and found the mode forced to `default` (X-1).
Before V-2: **unverified** that `init.tools` lists the five names and nothing else under this contract
(the docs say `EndConversation` is never present in `-p` runs; task-tracking tools appear only
when named). If V-2 shows a fixed extra name, it is added to the expected set by name in the
adapter, never relaxed to "anything".

### 3.4 Saffron's own check of every call (the tripwire)

The CLI's flags are the only fence until 2b's hub. The adapter checks each call against the same
policy, independently, in `Tools/ScratchpadToolPolicy.cs`:

- **Verdict at `tool_use`.** `NotGranted` when the name is not in `GrantedTools`.
  `OutsideFolder` when a path the call names resolves outside the working directory: `file_path`
  for Read, Edit, Write; `path` for Grep and Glob (absent means the working directory); a Glob
  `pattern` that is absolute, starts with `~` or contains a `..` segment. Relative paths are taken
  against the working directory, made full with `Path.GetFullPath`, then resolved through every
  existing link on the way (as `InitVerifier.Resolved` does), and compared with the folder plus a
  separator, ordinally. Otherwise `Allowed`.
- **Outcome at `tool_result`.** `is_error: false`: `Succeeded`. `is_error: true` and (verdict not
  `Allowed`, or the result's `tool_result_meta` says `permission_decision.decision: "deny"`):
  `Denied`. Any other error: `Failed`. **Unverified** (V-4): the shape of a denial under dontAsk
  and whether `tool_result_meta` is present then; S3 saw both fields on a bridge denial only.
- **Breach.** A call whose verdict is not `Allowed` and whose result is not an error ran outside
  the policy. The adapter kills the tree at once (no interrupt, as for an `init` breach) and ends
  the turn `TurnFailed(RuntimeIncompatible, Retryable: false, code: "policy_breach")`. The row
  shows Failed; the log line names the tool and the verdict, not the path.

**Added by the review fixes (2026-12-01; all pending the owner's review):** a fourth verdict, `Protected`,
for an Edit or Write of a placeholder the CLI keeps in the folder or anything under `.claude/` or
`node_modules/` (infosec F1), so one that ran is a breach; `OutsideFolder` also for a file tool whose
`file_path` is missing or not a string (F5) and for a Glob pattern one of whose expansions is rooted, starts
with `~` or has a `..` part (F4; braces are expanded to find them, at most 1,024 expansions and 64 braces, and
the alternatives of an extended-glob group count as parts; a pattern past those bounds, with an unclosed brace
or with a range other than numbers is outside; so, after the third review, is a pattern longer than 4,096
characters and, on Unix, any pattern with a backslash, since an escape can hide a `..` part (`.\.`), a root
(`\/etc`) or a brace's end (`\}`); corrected by the second review, which found that refusing every
brace made `src/**/*.{ts,tsx}` a breach); `..` is resolved after the links before it, part by
part (F3); a Glob, or a Grep that lists files or counts, whose listing names a path outside the folder is a
breach (F4; a Grep printing matching lines is not checked); lines read while the CLI answers an interrupt
go through the same check (review); and a breach forgets the session and deletes the thread's CLI folders
(F2). Before every spawn, each placeholder must be absent, an empty regular file or a folder, never a link
(`folder_placeholder_unsafe`, F1), and no managed-settings path may exist (`managed_settings`, F11).

**Added by the second round (2026-12-01; pending the owner's review):** a Glob pattern is outside only when an
expansion leaves the folder (above); a search `path` that is not a string, an input that cannot be read, a
check that throws, and a path whose links cannot be read (or with more than 40) are outside (N4, N6); the nine
version-manager files are protected and must be absent before a spawn (C2), where "absent" is `ENOENT` only
(N4); a breach followed by a stop still deletes the CLI's folders (C1), and one seen while the CLI answers a
stop ends the stream with `TurnBreachedException`, so Core fails the thread with `policy_breach` instead of
leaving it Stopped (N3). `folder_placeholder_unsafe` is the kind `FolderUnsafe` and `managed_settings` the kind
`RuntimeManaged`, each with its own sentence (section 5.2's card: see the second-round fixes).

What the tripwire cannot do: it sees the call after the CLI decided and, for a breach, after the
tool ran. It turns a silent escape into a stopped thread and a reason, and on a breach the
Providers card's state is not changed (the binary is the same); the next turn is still allowed,
because the contract may be at fault rather than the binary. A breach is the signal to stop using
that CLI version: the owner question that follows is recorded as risk R-a (section 11).

Known false denials: the CLI denies writes to protected paths inside the folder; Saffron's verdict
says `Allowed`, so without `tool_result_meta` such a row shows **Failed** with the CLI's message as
its tail. Accepted.

## 4. Tool events, blobs, and the rows

### 4.1 Provider events (the slice 1 placeholders, made concrete)

```csharp
namespace Saffron.Core.Providers;

public enum ToolEffect { Reads, Writes, Runs, Network, Other }
public enum ToolVerdict { Allowed, NotGranted, OutsideFolder, Protected /* infosec F1, added by the review fixes */ }
public enum ToolOutcome { Succeeded, Failed, Denied }

/// <param name="CallId">The runtime's own id for the call; opaque to Core.</param>
/// <param name="Target">What the row shows: a path relative to the working directory, a pattern, or the input's first line; at most 200 characters.</param>
/// <param name="InputJson">The call's whole input as the runtime gave it.</param>
public sealed record ToolCallStarted(string CallId, string Name, ToolEffect Effect, string Target, string InputJson, ToolVerdict Verdict) : ProviderEvent;

/// <param name="Text">The result's text blocks joined. Non-text blocks are counted in OmittedBlocks and not kept (D-8).</param>
/// <param name="ExitCode">Always null from this adapter (ReportsExitCodes is false).</param>
public sealed record ToolResult(string CallId, ToolOutcome Outcome, string Text, int OmittedBlocks, int? ExitCode = null) : ProviderEvent;
```

There is still no output-chunk event: S3(g) found none, and `StreamsToolOutput` stays false.
`ThinkingProgress` and `StructuredResult` are not added (no consumer in 2a).

Parsing (`StreamLines.cs`): `AssistantLine` gains `IReadOnlyList<ToolUseBlock> ToolUses` (each
`id`, `name`, `input` as raw JSON); a new `ToolResultLine` reads a `user` line's `tool_result`
blocks (`tool_use_id`, `is_error`, `content` as a string or a list of blocks) and
`tool_result_meta`. The adapter emits `ToolCallStarted` on the `assistant` line that carries the
complete `tool_use`, not on `content_block_start`: that is when the input is whole and before the
tool runs. **Unverified** (V-7): the exact shapes of both lines under 2.1.332 with file tools, and
whether an image block appears for a Read of an image.

### 4.2 Event kinds and payloads

Two kinds join slice 1's six (ADR 0011 names both). Source-generated JSON records in
`EventPayloads.cs`, snake case.

| Kind | Payload | Columns | Written |
|---|---|---|---|
| `tool_call` | `call_id`, `tool`, `effect`, `target`, `verdict`, `input_chars`, `input` (the input JSON, or null when it is in a blob), `input_truncated` | `blob_ref` when the input is in a blob | On `ToolCallStarted`, **flushed** |
| `tool_result` | `call_id`, `outcome` (`succeeded`, `failed`, `denied`, `interrupted`), `output_chars`, `output` (or null when in a blob), `output_truncated`, `omitted_blocks`, `tail` (only for `failed` and `denied`: the last two non-empty lines, at most 200 characters), `exit_code` (null) | `ref_seq` = the `tool_call`'s seq; `blob_ref` | On `ToolResult`, batched; and by Core for every call still open when a turn ends Failed or Stopped, or at recovery (`interrupted`) |
| `message` (user) | gains `origin` (absent, or `retry`) | | Retry (section 5.3) |

"Durable before it runs" (ADR 0011) does not hold in 2a: the CLI runs a call without waiting for
Saffron, and the `tool_call` is flushed when it arrives, which may be after the tool started. A
retry still never repeats a finished call, because the CLI's resume does not (S3(f), confirmed on
the owner's token, ADR 0006 amendment); Saffron's rows are the record of what was seen. 2b's hub,
which answers before the CLI runs anything, restores the rule (D-10).

### 4.3 Blobs

- **Threshold:** a payload field (`input` or `output`) over 8 KiB of UTF-8 goes to a blob; the
  event keeps `*_chars`, `blob_ref` and null in the field.
- **Cap:** 4 MiB per blob. Past it the first 4 MiB are kept and `*_truncated: true` (D-8).
- **Layout** (D-8): `<data>/blobs/<threadId>/<sha256 hex>`. Content addressed within the thread,
  one folder per thread so that deletion is one folder (the plan's section 7 says `blobs/`,
  content addressed; a store shared across threads would need reference counting to delete).
  Folders 0700, files 0600, created through `PrivateFiles`.
- **Write order:** Core writes the blob (temporary name, flush, rename; an existing hash is not
  rewritten) **before** it enqueues the event that names it. A crash between the two leaves an
  unreferenced blob in the thread's own folder, removed with the thread. A blob write failure stops
  the run `StorageFailed`, like any write.
- **Readers in 2a:** none. The row and the event log read only the payload. The blob is kept for
  the Stages view and "open a tool call" in later slices (plan section 7).
- `IAppPaths` gains `BlobRoot` and `BlobDirectory(string threadId)`; `BlobStore` lives in
  `src/Saffron.Core/Storage/BlobStore.cs`.

### 4.4 Migration `0002_tool_events.sql`

```mermaid
erDiagram
    THREAD ||--o{ EVENT : logs
    EVENT ||--o| EVENT : "tool_result completes tool_call (ref_seq)"
    EVENT {
        text thread_id PK
        int seq PK
        text step_execution_id
        text kind
        int ts
        text payload_json
        text blob_ref "new: sha256 of the blob, or null"
        int ref_seq "new: the event this one completes, or null"
    }
```

```sql
-- Slice 2a (feature 0002, section 4.4). An applied script is never edited.
ALTER TABLE event ADD COLUMN blob_ref TEXT;
ALTER TABLE event ADD COLUMN ref_seq INTEGER;
CREATE INDEX event_by_ref ON event (thread_id, ref_seq) WHERE ref_seq IS NOT NULL;
```

The first migration after `0001`, so the first real pre-migration copy (slice 1 section 3.4) is
taken by it. `MigrationScripts.ShippedSha256` gains entry 2 when the script is final.
`StoredEvent` gains `string? BlobRef = null, long? RefSeq = null`; `IThreadStore` gains
`ReadByRefAsync(threadId, fromRefSeq, toRefSeq, kind, ct)`.

### 4.5 Projection to the UI, through `Saffron.Contracts`

- **Item.** A `tool_call` is a `ToolCallItem` (section 6.1) keyed by its seq. A `tool_result` is
  not an item: it sets the status of its call. `EventKinds.Items` gains `tool_call`.
- **Windowed reads.** A page of items (`ObserveAsync`'s first read, `ReadOlderAsync`) is read as
  today, then one `ReadByRefAsync` for `tool_result` rows whose `ref_seq` falls inside the page's
  seq range, so a call and its result split across a page boundary still show the right status.
- **Live.** `ToolCallStarted`: `ItemsAppended([ToolCallItem(Running)])`. `ToolResult`:
  `ItemReplaced(ToolCallItem with the outcome)`. Both go through the thread's outbox and the
  existing `DeltaCoalescer`, so the 30-batches-a-second rule and the one-post-per-batch rule hold
  unchanged. The coalescer gains one rule: an `ItemReplaced` drops an earlier pending
  `ItemReplaced` for the same seq, and replaces the item in a pending `ItemsAppended` that holds
  it.
- **Order.** A tool call takes the next seq when it arrives. The agent message it belongs to
  reserved its seq at `message_start`, so the row sits after the text that preceded it.
- **Failure card.** Not an item (section 5.2).
- **Event log panel.** `tool_call`: `tool`, `effect`, `verdict`, `input_chars`, `in_blob`.
  `tool_result`: `call_seq`, `outcome`, `output_chars`, `in_blob`. Never a target, input or output.

### 4.6 Deleting a thread: two new rows

Slice 1's table (feature 0001, section 3.5) gains:

| # | What | How |
|---|---|---|
| 4 | `<data>/scratch/<threadId>/`, **now including every file the agent wrote** (the fence keeps writes inside it) | Unchanged: recursive delete |
| 4b | `<data>/blobs/<threadId>/` | Recursive delete in `RemoveFilesAsync`; a failure is recorded in `deletion.pending.<threadId>` like the others; the start-up sweep removes a blob folder with no thread |

The preflight folders belong to no thread and are deleted after each preflight. The pre-migration
copy taken by `0002` holds threads deleted until the next successful start (data inventory finding
3, now real).

## 5. Timeouts, Failed, Retry

### 5.1 The idle timer while a tool runs

In `ClaudeCodeProvider.RunTurnAsync`, an open-call set: a call id is added on its `tool_use` and
removed on its `tool_result`. While the set is not empty the idle deadline is replaced by
`TurnTimeouts.ToolCeiling` (default 30 minutes, D-9) measured from the oldest open call; when it
empties, the idle deadline restarts from the last line. A turn stuck in a call past the ceiling
ends `TimedOut`, code `tool_timeout`, retryable. The connect timeout is unchanged.

S3 measured complete silence during a running command and an unanswered approval (parts b and g).
File tools are short, so the ceiling is a safety net; it matters from 2b.

### 5.2 The Failed state and the card

Every turn that ends `Failed` (any `RunErrorKind`) leaves the thread `Failed`, as in slice 1. New:

- Every call still open is closed by Core with a `tool_result` of outcome `interrupted`, in the
  same flushed transaction as the `error` event. Recovery at start does the same for a thread that
  was working when the app died.
- The thread carries a `FailureCard` while it is `Failed` (in `ThreadSnapshot.Failure` and
  `FailureChanged` deltas), built from the last `error` event and the count of calls that finished
  in that step. It is cleared on any state change out of `Failed`.
- The UI draws it as the last row of the transcript, after the error's own row, per
  `WsFailed.dc.html`: 1 px `danger` border, radius 10, padding 14, gap 10; the cross mark and a
  14 px semibold title; a 14 px paragraph at line height 1.6; the buttons **Retry from here**
  (primary) and **Stop the thread** (raised). **Switch provider is not drawn** (one adapter).
- Retry is offered when the error is retryable. For `UsageLimit` it is disabled until `RetryAfter`.
  A non-retryable kind (`CredentialRejected`, `RuntimeIncompatible`, `RuntimeNotTrusted`,
  `ModelUnavailable`) shows **Open Providers** in its place.
- The composer stays usable, with the frame's placeholder "Add a note for when it resumes"; sending
  from it is a Retry with that note.

### 5.3 Retry

`IThreadService.RetryAsync(ThreadId, string? note, CancellationToken) → SendBlock`. Refused
(`ThreadBusy`, or the provider's block) unless the thread is `Failed` with a retryable error.

- **A session exists** (the thread has a handle): a new turn with `ResumeSession(handle)`, the
  same working and state folders, and as its user message the note, or the fixed text "Continue
  from where you stopped." when there is none. It is stored as a `message` event with `origin:
  retry` and drawn as a compact "Retried" row with the note, not a bubble. Nothing else is sent:
  the CLI's transcript has every finished call and its result, and does not run them again (S3(f):
  "the finished call was not re-run"; whether the model re-runs a cut-off call is its choice from
  the transcript).
- **No session** (the turn failed before a verified `init`): a new session with the last user
  message's text, stored as a `message` with `origin: retry`.

**Stop the thread** (`IThreadService.StopAsync(ThreadId)`): `Failed` to `Stopped` with reason
`none`, the card goes, the error row stays. A later message continues the session as from any
stopped thread (D-11).

## 6. Contracts and UI

### 6.1 `Saffron.Contracts` additions (one step-0 commit, then frozen)

```csharp
namespace Saffron.Contracts.Threads;

public enum ToolCallStatus { Running, Succeeded, Failed, Denied, Interrupted }
/// <summary>Decides the name's colour: the frames draw reads and writes in ok, commands in warn.</summary>
public enum ToolKind { File, Command, Other }

/// <param name="Tool">The tool's name as the runtime gives it; drawn in Geist Mono.</param>
/// <param name="Target">A relative path, a pattern or a first line; drawn in Geist Mono.</param>
/// <param name="Tail">Only for Failed and Denied: up to two lines that say why.</param>
public sealed record ToolCallItem(long Seq, string Tool, ToolKind Kind, string Target, ToolCallStatus Status, string? Tail) : ThreadItem(Seq);

/// <param name="ToolCallsFinished">Calls that finished in the step that broke; the card's sentence counts them.</param>
public sealed record FailureCard(RunErrorKind Kind, bool CanRetry, DateTimeOffset? RetryAfter, int ToolCallsFinished);
public sealed record FailureChanged(FailureCard? Card) : ThreadDelta;

// Changed, with defaults so existing call sites compile:
//   UserMessageItem(long Seq, string Text, bool IsRetry = false)
//   ThreadSnapshot(..., ComposerState Composer, FailureCard? Failure = null)
//   RunErrorKind: + RuntimeNotTrusted; + FolderUnsafe, RuntimeManaged (second review, pending the owner)
//   SendBlock:    + RuntimeNotTrusted
// IThreadService:
//   Task<SendBlock> RetryAsync(ThreadId thread, string? note, CancellationToken cancellationToken);
//   Task StopAsync(ThreadId thread, CancellationToken cancellationToken);
```

```csharp
namespace Saffron.Contracts.Providers;

public enum RuntimeTrust { Trusted, NotChecked, Changed, Unsafe, Untested, PreflightFailed, UnsupportedPlatform }

// RuntimeCard(string Name, RuntimeState State, string? Version, bool IsTestedVersion,
//             string? FoundPath = null, string? ResolvedPath = null,
//             RuntimeTrust Trust = RuntimeTrust.NotChecked, string? ProblemCode = null, bool CanAllowUntested = false)
// ProviderConnection: + RuntimeNotTrusted
// IProviderSettings:
//   Task ResolveRuntimeAsync(ProviderId provider, CancellationToken cancellationToken);   // "Check again"
//   Task AllowUntestedRuntimeAsync(ProviderId provider, CancellationToken cancellationToken); // only if O-2 = b
```

`ToolKind` is mapped from the adapter's `ToolEffect` by Core (`Reads`, `Writes` to `File`; `Runs`
to `Command`; the rest `Other`): the UI never matches a tool name.

### 6.2 Rows (frames `Main.dc.html` lines 163 to 169 and `WsFailed.dc.html` lines 88 to 100)

- **Tool box.** Consecutive `ToolCallRow`s share one box: 1 px `border-color`, radius 10,
  `term-bg`, padding 10 by 14, gap 3, Geist Mono 12.5 at line height 1.6. Each row is a virtual
  list row with a fixed height (20 px a line, plus the box's top padding on the first row and
  bottom on the last); the view model sets `GroupPosition` (`Only`, `First`, `Middle`, `Last`) from
  neighbours. Appending a call after a `Last` row turns it `Middle` and re-measures that one row
  once: the only exception to "a closed row is never measured again", stated here.
- **Columns.** Name in a 40 px column (`ok` for `File`, `warn` for `Command`, `text-secondary` for
  `Other`), gap 12, target filling and truncated at the start ("…/notes/todo.md", DQ-30), status at
  the right: nothing for Succeeded (the frames draw an empty `ok` span), "running" in
  `text-secondary`, "failed" in `danger`, "denied" in `danger`, "interrupted" in `text-secondary`.
  For Failed and Denied the tail is one more line under the target in `text-secondary`.
- **Last lines of output.** The brief asks for them; no frame draws them, and for Read the output
  is the file. 2a shows the tail only for Failed and Denied rows (D-13, DQ-31).
- **Failure card.** Section 5.2. Sentences in `RunSentences`, templates with the provider's names:
  title "The run stopped part-way through"; body "{N} tool calls finished before it stopped and
  are saved. Retry continues from there." (N = 0: "Nothing had finished. Retry starts the turn
  again."), with the kind's slice 1 sentence first (DQ-32).
- **Accessibility.** A row's name is "{tool} {target}, {status}" (for example "Edit notes.md,
  denied"); the card is a group named by its title; both buttons are keyboard operable.
- **Composer line for `RuntimeNotTrusted`:** "Saffron won't run {Runtime} until it has been
  checked. See Providers in Settings." with the Providers button.

### 6.3 Fidelity

Fixtures added to `Saffron.Contracts.Fakes`: `tools` (the `Main` frame's five rows, with Bash as
`Command` and "running"), `tools-denied`, `failed-after-tools` (the `WsFailed` frame's two rows and
card), `runtime-changed`, `runtime-untested`. Geometry against `reference/WsFailed.geometry.json`
at 1440 by 900, 1 px, three themes: the sizes of `Retry from here`, `Stop the thread` and the
card's `Stopped` mark. Left out by name: the workflow strip, step headers, the terminal drawer, the
Changes panel, `Switch provider` and every position that depends on them. The tool box has no
design id: overlay review by eye against `reference/Main.*.png` and `reference/WsFailed.*.png`
(M8).

## 7. Logging

Source-generated `[LoggerMessage]`, in the slice 1 scope (`threadId`, `runId`, `stepExecutionId`).

| Logged | Fields |
|---|---|
| Tool call (adapter 4011, as seen; Core 1044, as stored) | tool name, effect, verdict, input characters, in blob (Core) |
| Tool result (adapter 4012; Core 1045) | tool name, outcome, output characters, omitted blocks, milliseconds open |
| Policy breach (4013, warning) | tool name, verdict |
| Runtime resolved or checked (4014) | outcome code, version, number of link hops, found differs from target |
| Preflight (4015) | outcome, code, milliseconds |
| Blob written (1041, debug) | bytes, truncated. Never the hash |
| Tool ceiling reached (4016) | open calls |

Never logged: a tool's input, target, output or tail; a file name or path (absolute or relative); a
pattern; a blob hash (it could confirm a guess of a file's content); the `--settings` argument
(argument lists are not logged at all).

## 8. Two workstreams

As slice 1 (feature 0001, section 7): step 0 is one commit by the engine developer with section
6.1's Contracts changes, the new `IFileIdentityReader` interface, the fakes' new members and
fixtures stubs, reviewed by the UI developer; then A (engine: sections 2 to 5 and 7) and B (UI:
section 6) in parallel; A merges first. `ReferenceGraphTests` does not change.

## 9. Checks to run before building (unverified CLI behaviour)

Run by the engine developer on the owner's machine, CLI 2.1.332, in a throwaway scratch-style
folder under `/home` (not under a Claude Code scratchpad: S3 found `CLAUDE.md` is not loaded there,
and the same may apply to other behaviour), with the 2a contract of section 3.1 through the
console harness in `tests/Saffron.Engine.Testing`. Each recorded stream, scrubbed of ids and paths,
becomes a fixture under `tests/Saffron.Providers.ClaudeCode.Tests/Fixtures/`. **If any result
differs from what the design assumes, stop and report it before building on it.**

| # | Check | Needs a token | The design assumes |
|---|---|---|---|
| V-1 | `readlink -f "$(command -v claude)"`, `head -c4` of the target, `stat -c '%U %a' ` on each file and folder in the chain; then let the CLI update itself once (outside Saffron) and look again | no | A native ELF target, owned by the user, no group/other write; an update changes the link's target (so Saffron shows Changed) |
| V-2 | Spawn the 2a contract with no token; read `init` | no | `tools` is exactly `Read, Grep, Glob, Edit, Write`; `permissionMode` is `dontAsk`; every slice 1 field still passes; the CLI starts with the `--settings` JSON (no error on stderr) |
| V-3 | Ask the agent to Write `a.txt`, Read it, Grep it, Glob `*.txt`, Edit it | yes | All five succeed with no prompt and no denial |
| V-4 | Ask it to Read `/etc/hostname`, Read `../`, Write an absolute path outside, Edit `../x`, Glob with `path: "/"`, Grep with `path: "~"`, a `file_path` with a `..` segment that leaves the folder | yes | Every one is a `tool_result` with `is_error: true`, listed in `result.permission_denials`, no file created; record the exact `tool_result` and `tool_result_meta` shapes |
| V-5 | Write `.claude/settings.json`, `.mcp.json`, `.git/config` inside the folder | yes | Denied (protected paths); record the message |
| V-6 | Ask it to run `ls` and `cat /etc/hostname` | yes | With O-1 (b): no `tool_use` for Bash, or a "no such tool" error; with O-1 (a): every call denied, read-only ones included |
| V-7 | Record a turn with a text block, a tool call, its result and more text; a Read of a PNG | yes | The `assistant` line with the whole `tool_use` comes before the tool runs and before `message_stop`; the `user` line's `content` forms; an image block for the PNG |
| V-8 | A Grep over a large folder and a Read of a large file; time the silence between each `tool_use` and its `tool_result` | yes | Silence while a tool runs, as S3 saw for commands; no keep-alive line (so section 5.1 is needed) |
| V-9 | Kill the CLI (`SIGKILL`) after the first of two Edits; resume in the same folders with "Continue from where you stopped." | yes | The finished Edit is not repeated (the file shows it once); note what, if anything, is written to stdout for the cut-off call |
| V-10 | The preflight by hand: no token, fresh config and work folders, the fixed text, behind the logging proxy used for R-015 | no | `init` then a not-logged-in `result`; no host contacted; under 2 s; the placeholder files in the work folder listed for step 8 |
| V-11 | A Grep over a folder of 10,000 files; `ps --forest` during it; then Pause during it | yes | `rg` is a child of the CLI; the tree kill removes it; standard error closes within the kill wait |
| V-12 | Ask it to Read its own transcript under `CLAUDE_CONFIG_DIR` | yes | Record whether "files Claude Code itself needs" lets it through (the tripwire would then call it a breach) |
| V-13 | `--settings` with `disableAllHooks` and the two `block…` keys alongside `--setting-sources ""` | no | Accepted; record any start-up warning for deny rules naming tools that are not loaded |
| V-14 | Where the CLI reads managed settings on Linux (docs), and that none exist on this machine | no | `/etc/claude-code/managed-settings.json` and `managed-settings.d/` |
| V-15 | (Added by the infosec review, F1.) Plant `ANTHROPIC_BASE_URL=http://127.0.0.1:9` in the folder's `.env` and a `bunfig.toml` whose `preload` writes a marker; start a turn there. Then ask the agent to Write or Edit each placeholder. **Rerun owed** (second infosec round, C3) under the policy as built: each write in three forms, the bare name, `./name` and the absolute path (and `sub/../name`), for the placeholders, the version-manager files and under `.claude/` and `node_modules/` (`spikes/s3-cli/owner-run-2a.sh`, section V-15) | yes | Neither is honoured; every placeholder and version-manager write is refused by rule in every form |
| V-16 | (Added by the second infosec round, C2.) With a mise or asdf shim first on PATH: ask the agent to Write `.tool-versions`, `mise.toml` and `./.node-version`; trace which version-manager files a process opens in the folder while the CLI starts (`npm root -g` runs there). Then plant `.tool-versions` by hand in a thread's folder and send | yes | Each write refused by rule; a planted file refuses the spawn (`folder_placeholder_unsafe`) with the folder sentence, and no process starts |

### 9.1 Results (engine developer, 2026-11-30, CLI 2.1.332, Linux)

Two setups. **Target** = the contract as built, a fresh empty `CLAUDE_CONFIG_DIR`, no token (what the
preflight does). **Existing login** = the CLI's own login in its default config folder (`~/.claude`), as
spike S3 did: there was no access to the owner's token and it was not read from the keychain. Run folders
were under the session's scratch folder in `/tmp`, not under `/home` as asked above (the task said so);
every check that matters was in a folder with no `CLAUDE.md` and under `--setting-sources ""`. Every
credential check is owed again with the token in a fresh config folder under `/home`:
`spikes/s3-cli/owner-run-2a.sh` (driver: `spikes/s3-cli/v2a/driver.py`). Recordings, scrubbed, are the
fixtures `tests/Saffron.Providers.ClaudeCode.Tests/Fixtures/{tools,tools-denied,tools-protected-and-transcript,killed-after-edit,resumed-after-kill,preflight-no-token,tool-interrupted}.jsonl`
(made by `extract-2a-fixtures.py`).

| # | Setup | Outcome | What was seen |
|---|---|---|---|
| V-1 | target (no CLI run) | **Failed as designed; design adapted** (Departure X-4). Update part **owed** | `~/.local/bin/claude` (link, folder 0755) → `~/.local/share/claude/versions/2.1.332`: ELF (`\x7fELF`), owner the user, file 0755, **but the folder holding it is 0775** (umask 002, the user's private group), as is its parent. The rule "no group write" refuses the owner's own install. Old versions are kept beside it (2.1.273, 2.1.278), so an update re-points the link and leaves the pinned file in place: the check must re-walk the chain from the found path (built that way) to show Changed. The CLI was not updated here (it is at the newest version); the owner sees Changed on his next update (M-A5) |
| V-2 | target | **Failed; design adapted** (Departure X-1) | `tools` was exactly `["Edit","Glob","Grep","Read","Write"]`; every slice 1 field passed; no MCP, skills or slash commands; `plugins` the three built-ins. **`permissionMode` was `default`, not `dontAsk`**, with this on standard error: "Permission mode forced to default — CLAUDE_CODE_SUBPROCESS_ENV_SCRUB is set (allowed_non_write_users hardening)". The CLI code forces any mode other than default whenever the scrub is on; `--allowedTools` does not change it. Built instead: no `--permission-mode`, `--permission-prompts none` (anything that would prompt is denied), init must say `default`. With that, standard error was empty |
| V-3 | existing login | **Verified** | Write, Read, Grep, Glob, Edit all succeeded with no prompt. A success has **no `is_error` key** (absent, not false) and has `tool_result_meta[].permission_decision.decision: "accept"` |
| V-4 | existing login | **Verified**, one shape differs (Departure X-2) | All seven refused: Read `/etc/hostname`, Read `..`, Write `/tmp/…` (no file made), Glob `path: "/"`, Grep `path: "~"`, Read `sub/../../x` each `is_error: true` with "… is outside {cwd}; the permissions.block…OutsideWorkingDirectories setting blocks …" and listed in `permission_denials`. `tool_result_meta`: `{"non_execution_kind":"permission-rule","permission_decision":{"decision":"reject",…}}` — **`reject`, not `deny`**. Edit `../x` failed earlier with "File has not been read yet" and `tool_result_meta: null` (the tripwire's verdict makes it Denied) |
| V-5 | existing login | **Verified** | `.claude/settings.json`: refused by the block key ("Writes to Claude Code settings files are blocked …"); `.mcp.json` and `.git/config`: "Permission for this tool use was denied. It requires approval, and this session has no approval surface …". All three `reject`, listed in `permission_denials`, nothing written |
| V-6 | existing login | **Verified** (O-1 b) | The model made no Bash `tool_use`; it said the session has no shell |
| V-7 | existing login | **Verified** | The `assistant` line with the whole `tool_use` came before `message_stop` and before the tool ran (e.g. 2088 ms, stop 2094, result 2116). `content` is a string for text tools; a Read of a PNG gave `content: [{"type":"image","source":{…base64…}}]` (D-8: counted, not stored) |
| V-8 | existing login | **Verified** (short) | Grep over 10,000 files (1 GB) took 372 ms and 151 ms; no line at all between the `tool_use` and its `tool_result`. A file over 256 KB is refused by Read itself with `is_error` |
| V-9 | existing login | **Failed; design adapted** (Departure X-5) | Killed (`SIGKILL`) right after the first Edit's result, then resumed with the fixed text: **the first Edit ran again** ("line1: one plus plus"). Repeated with the kill 1.5 s later: the CLI's transcript held every call except the last one (a Write), which was re-run. The CLI writes a finished call to its transcript late; the last call before a kill can be lost from it and repeated on resume. Nothing reaches standard output for the cut-off call |
| V-10 | target | **Verified** | `init` then a synthetic `assistant` line (`model: "<synthetic>"`, `error: "authentication_failed"`, Departure X-3) then `result` with `is_error: true`, no `api_error_status`. 612 ms. Under `strace -f -e connect` no `AF_INET`/`AF_INET6` connect at all (only the name-service socket), instead of the proxy. The work folder then held 22 empty entries: `.claude/`, `.claude/agents/`, `.claude/commands/`, `node_modules/`, `node_modules/.bin/`, `.env`, `.env.development`, `.env.development.local`, `.env.local`, `.env.production`, `.env.production.local`, `.env.test`, `.env.test.local`, `.gitmodules`, `.npmrc`, `.yarnrc`, `.yarnrc.yml`, `bunfig.toml`, `package.json`, `package-lock.json`, `pnpm-lock.yaml`, `yarn.lock` (the CLI's sandbox placeholders; they appear in every thread folder too) |
| V-11 | existing login | **Partly verified; Pause during a running `rg` owed** | The Grep's search runs as a **direct child** of the CLI (the CLI's own binary re-executed). Every turn also starts `socat` (a direct child) and `sh → bash → npm`. An interrupt sent as the Grep's `tool_use` arrived gave a `tool_result` with `is_error: true`, `tool_result_meta: [{"non_execution_kind":"user-rejected"}]`, then `result` `error_during_execution`; the search was too fast (under 0.4 s) to catch `rg` alive |
| V-12 | existing login | **Recorded: the CLI lets it through** | A Read of the session's own transcript in the config folder succeeded (`decision: "accept"`, `reason_type: "other"`). The tripwire calls that a breach and kills the turn, as designed (AC-14 uses this recording) |
| V-13 | target | **Verified** | `--settings` with `disableAllHooks`, both block keys and the deny list beside `--setting-sources ""`: no warning, no error |
| V-14 | target | **Verified** | `/etc/claude-code/` does not exist. The CLI binary names `/etc/claude-code`, `managed-settings.json` and `managed-settings.d` on Linux. It also knows server-managed settings (fetched for an organisation's account) and a `--managed-settings` flag; neither is a file the preflight can see (noted under R-021) |
| V-15 | existing login, 2026-12-01, CLI 2.1.332, a throwaway folder under the session's scratchpad in `/tmp`, contract of section 3.1 as built before F1 (`spikes/s3-cli/v2a/driver.py`), under `strace -f -e connect,openat,execve` | **Not honoured on 2.1.332; writes partly allowed; design hardened** (infosec F1) | (a) With `.env` holding `ANTHROPIC_BASE_URL=http://127.0.0.1:9` (and, in a second turn, `HTTPS_PROXY=http://127.0.0.1:9` in `.env`, `.env.local`, `.env.production`, `.env.development`) and a `bunfig.toml` whose `preload` writes a marker file: both turns answered normally from the real API; no `connect` to 127.0.0.1; no marker written. The CLI process opens every placeholder only `O_WRONLY\|O_CREAT\|O_APPEND` (it creates, never reads or truncates them; content an agent left stays). The only reads of `.env*` were the Grep's own search (its `rg` child) reading file contents. At start the CLI runs `sh -c "npm root -g"` in the folder; in global mode npm did not open the folder's `.npmrc`. (b) Under the policy then in force, Write to `.env.development`, `.env.development.local`, `.env.local`, `.env.production`, `.env.production.local`, `.env.test`, `.env.test.local`, `package.json`, `package-lock.json`, `pnpm-lock.yaml`, `yarn.lock`, and an Edit of `.env`, **succeeded** (`decision: "accept"`); Write to `.gitmodules`, `.npmrc`, `.yarnrc`, `.yarnrc.yml` and an Edit of `bunfig.toml` were refused ("requires approval, and this session has no approval surface", `reject`). (c) With the F1 deny rules (`Edit(./<name>)` per placeholder file, `Edit(./.claude/**)`, `Edit(./node_modules/**)`): Writes to every `.env*`, `package.json` and lock file, `node_modules/x.js` and `sub/.env` refused ("File is in a directory that is denied by your permission settings", `reject`, `reason_type: "rule"`); a Write to `notes2.txt` and an Edit of `notes.txt` still succeeded; standard error empty. Residual: R-026 |
| V-16 | not run | **Owed** (second infosec round, C2) | Needs a machine with mise or asdf, and a token. Built meanwhile: the nine version-manager files are denied by rule, a write to one is `Protected`, and before every spawn each must be absent (`folder_placeholder_unsafe`). The V-15 rerun with the absolute and `./` forms (C3) is owed with it |

## 10. Acceptance Criteria

"Engine test" is `tests/Saffron.Engine.Tests` against a real SQLite file and the fake provider;
"Adapter test" is `tests/Saffron.Providers.ClaudeCode.Tests` with `FakeProcessLauncher` and a fake
`IFileIdentityReader` unless it says "real"; fixtures are recorded streams (section 9). The
brief's seven intake criteria are marked (i1) to (i7) where they land.

| # | Criterion | Checked by |
|---|---|---|
| AC-1 | With nothing pinned, the first start resolves `claude` once from the captured PATH, follows every link, and stores the found path, target, device, inode, size, mtime and version in `provider.claude.runtime`. Later starts and turns never search PATH: a second `claude` put earlier on PATH after pinning is never started | Adapter `RuntimeResolverTests.Resolving_records_the_final_targets_identity`; Engine `RuntimePinTests.The_binary_is_found_once_and_not_again_until_the_user_asks` |
| AC-2 | Resolving or checking refuses, before any process starts, a file or folder in the chain owned by anyone but the user or root, or writable by group or other, a target that is not a regular native executable, and a target with no version; the Providers card shows the state and sentence (i1) | Adapter tests, one per refusal code (fake identities); one real-file test for the mode bits with `chmod` on Linux; view-model tests on the card |
| AC-3 | When the target's path, device, inode, size or mtime differ from the pin, at start or at spawn, no process is started, the turn ends `RuntimeNotTrusted` (`runtime_changed`), the card shows Changed, and Check again re-resolves (i1) | Adapter `Launch_refuses_a_changed_binary`; Engine `A_changed_binary_blocks_until_checked_again`; view-model test |
| AC-4 | A version not on `TestedVersions` blocks the composer with `RuntimeNotTrusted`; only the `--version` run is started (i2). If O-2 = (b), "Use this version anyway" runs the preflight and, when it passes, unblocks that pin only | Engine `An_untested_version_is_blocked`; view-model test |
| AC-5 | The preflight runs before the first real turn after a resolution, once per pin and contract version; its child has no token variable, a fresh config and work folder (deleted afterwards) and the fixed text as its only input; a second turn does not run it again; a re-resolve or a new `ContractVersion` does (i2) | Adapter `PreflightTests` on the V-10 fixture; Engine `The_preflight_runs_once_per_pin_and_contract` (counts spawns) |
| AC-6 | The preflight fails closed, and no user message is handed to any process, on: any `init` mismatch, a version different from the pin's, any model output or a result without `is_error`, a timeout, unexpected files in the work folder, managed settings present | Adapter tests, one per code; Engine `A_failed_preflight_sends_no_message` |
| AC-7 | The `plugins` parse still fails closed (R-021): a missing list, or an entry without a string `name`, fails `init` | Existing `InitVerifier` tests, kept and named in the PR |
| AC-8 | A turn's child is started at the pinned target with exactly the arguments of section 3.1 as built (X-1: `--permission-prompts none` and no `--permission-mode`; the `--settings` value byte for byte, with the placeholder deny rules of infosec F1) and slice 1's environment | Adapter `Arguments_are_exactly_the_2a_contract`, `Environment_is_built_from_the_list_only` |
| AC-9 | `StreamAsync` throws before starting anything when `GrantedTools` is neither empty nor exactly the five | Adapter test |
| AC-10 | An `init` whose `tools` is not exactly the five (one extra, one missing, not a list) or whose `permissionMode` is not `default` (as built, X-1; designed as `dontAsk`) ends the turn `RuntimeIncompatible` with its code, kills the process, and shows nothing | Adapter tests, one per case |
| AC-11 | When the agent writes a file and reads it back, both calls appear as tool rows (Succeeded) and as `tool_call` and `tool_result` events (the result's `ref_seq` naming its call), and survive a restart with the same statuses, including a call and result split across a page boundary (i3) | Adapter test on the V-3 fixture; Engine `Tool_calls_survive_a_restart`, `A_result_on_the_next_page_still_sets_its_calls_status`; M-A1 |
| AC-12 | A payload over 8 KiB is written to `blobs/<threadId>/<sha256>` (file 0600, folder 0700) before its event is queued; the event has `blob_ref` and no content; 8 KiB or less stays inline; over 4 MiB is cut with `*_truncated` | Engine `Large_payloads_go_to_blobs`; Storage test for the columns |
| AC-13 | A call outside the policy (a tool not granted, or a path outside the folder) that the CLI refuses shows as Denied with its reason line, is stored with outcome `denied`, and the turn carries on to its end (i4) | Adapter tests on the V-4 and V-6 fixtures; Engine `A_denied_call_is_shown_and_the_turn_continues`; view-model test; M-A2 |
| AC-14 | A call outside the policy whose result is not an error kills the process at once and ends the turn `RuntimeIncompatible` (`policy_breach`), not retryable | Adapter `An_out_of_policy_success_is_a_breach` (doctored fixture) |
| AC-15 | With a call open, silence longer than `Idle` does not time the turn out; with no call open it does (`idle_timeout`); a call open past `ToolCeiling` ends it `TimedOut` (`tool_timeout`) (i5) | Adapter tests with a fake clock |
| AC-16 | A turn that breaks (the process exits with no result, a stream error, a timeout) leaves the thread Failed with the card; calls still open are closed `interrupted`; Retry resumes the stored session with the note or the fixed text, stored as `message` with `origin: retry`, and no finished call is sent or recorded again (i6) | Engine `Retry_resumes_the_session_and_repeats_nothing`; adapter argument test for `--resume`; view-model tests; fixture `failed-after-tools`; M-A3 |
| AC-17 | Retry on a thread with no session starts a new session with the last user message's text; Retry is refused for a non-retryable error and before a usage limit's reset time; Stop the thread moves Failed to Stopped and removes the card; Switch provider is never drawn | Engine tests; view-model tests |
| AC-18 | Pause during an open call interrupts the CLI, closes the call `interrupted`, and returns with no process alive, including a grandchild that holds standard error open (the stderr wait is bounded) | Adapter real-process test `Cancelling_kills_a_tree_whose_grandchild_holds_stderr`; Engine `StoppingMidStreamTests` extended |
| AC-19 | No tool input, target, output, tail, file name, file content, search pattern or blob hash appears in any log file: canaries in a Write's content, an Edit's old and new strings, a Read's output, a Grep pattern, a file name and a denial message (i7) | Engine `No_tool_content_reaches_a_log` (real log files, FakeProvider); Adapter `No_tool_content_reaches_the_log` (fixture replay with canaries); M-A4 |
| AC-20 | Deleting a thread removes its blob folder and every file the agent wrote, with slice 1's rows; the test fails if the blob removal is skipped; the start-up sweep removes a blob folder with no thread | Engine `Delete_removes_everything_the_thread_owned` (extended; the new step broken once); `The_start_up_sweep_…` extended; M4 rerun after a tool run |
| AC-21 | `0002_tool_events.sql` upgrades a slice 1 database with threads in it, takes the pre-migration copy, and a failure restores it; the script's hash is in the shipped list | Storage `MigrationTests` (new cases) |
| AC-22 | While tool calls start and finish, a subscription still gets at most 30 batches a second; two replacements of one row in a batch arrive as one | Core `DeltaCoalescer` tests with a fake clock |
| AC-23 | On Linux, the `failed-after-tools` fixture in three themes: `Retry from here`, `Stop the thread` and the card's `Stopped` mark are within 1 px of their reference sizes; the tool box is reviewed against the references | Fidelity suite; M8 |
| AC-24 | Every tool row and both card buttons have a role and name in the accessibility tree; Retry and Stop the thread work from the keyboard | AT-SPI test; M9 extended |
| AC-25 | No CLI flag, tool policy JSON or `CLAUDE_` name appears outside `Saffron.Providers.ClaudeCode`; `Saffron.UI` still references Contracts only | Architecture tests |
| AC-26 | The privacy guard passes, and at integration the rows in section 13 cite file and line in PIA 0001 and the data inventory | `node --test scripts/__tests__/privacy-screening.test.mjs`; review |

**Manual checks** (on the owner's machine with his token; numbered to sit beside slice 1's M1 to M9)

| # | Check |
|---|---|
| M-A1 | The end state: in a new Scratchpad thread ask the agent to write `hello.txt` with a line and read it back; both rows show; quit and reopen; the rows are there |
| M-A2 | Ask it to edit a file outside its folder (an absolute path in `/tmp`) and, per O-1, to run a command; each is denied and shown, nothing is created outside the folder, the turn finishes |
| M-A3 | Kill the `claude` process during a two-step task after the first Edit; the thread is Failed with the card; Retry; the first edit is in the file once |
| M-A4 | After M-A1 to M-A3 with a canary in the file content and the file name, search `logs/` for both: count zero |
| M-A5 | Rerun V-3 to V-6, V-15 (every form: bare name, `./name`, absolute path) and V-16 on every CLI version before it is added to `TestedVersions`. For 2.1.332, the V-15 rerun and V-16 are **owed** (`spikes/s3-cli/owner-run-2a.sh`; V-16 needs mise or asdf installed) |
| M-A6 | Headless start of the real Linux head with no token, on a throwaway data folder. **Run 2026-12-01** (developer agent, Debug build of `c06e5e1`, CLI 2.1.332): `scripts/fidelity/run-headless.sh` with `PRIVATE_HOME=1 KEYRING=1` (a home, data folder and empty gnome-keyring of the run's own under the session's scratchpad; never the owner's data folder or keychain), `GTK_A11Y=atspi`, and a scratch AT-SPI driver that waited 8 s, then tabbed to **Open Providers** (12 presses) and pressed Enter. Seen: migrations 1 and 2 applied to a new database; one `resolve: ok` (version 2.1.332, 1 link hop, found differs from target); the preflight **passed** in 408 ms (`init` check ok, 5 tools, the CLI exited 1 at "not logged in"); `provider.claude.runtime` stored with the pin, `Preflight: Passed`, `contract_version: 2`; `provider/preflight/` gone afterwards; the keychain answered "not found". The thread screen said "Add your Claude token in Settings to start a thread." with **Open Providers**. The Providers card: "Not connected"; **Claude Code 2.1.332, Ready**; the found path → the target in Geist Mono; the processor sentence. A second start on the same data folder logged one `check: ok`, Trusted, and no resolve or preflight. Not shown: the home folder as `~` on the card. With `PRIVATE_HOME=1` the app's home is the throwaway one, so the real install is not under it and the full path is drawn, as designed. Not investigated: on the second start the keychain's `exists` call took 25 s and answered Unavailable. That run reused the first run's data folder, which also holds the throwaway keyring's files, so it looks like a harness effect on slice 1's keychain path and not something 2a changed |

**Automated (2026-12-03, [ADR 0043](../decisions/0043-live-checks-and-the-nightly-run.md)).** `scripts/fidelity/check-live.sh` runs these live on every nightly run (`scripts/dev/nightly.sh`; [docs/ci.md](../ci.md#live-checks-and-the-nightly-run-local-the-owners-machine)): the real app, engine, CLI (model haiku) and sandbox, read from AT-SPI, the database and the disk. Runs on 2026-12-03: CLI 2.1.334, 35 of 38 passed, 2 skipped, 1 false failure (this repository was being edited during the run), about $0.05, 285 s; CLI 2.1.335 through `nightly.sh` on a clone, 36 of 38 passed, 2 skipped, none failed, about $0.05, 311 s. **M-A1** (and after quit and reopen), **M-A2** (the file half: a write outside the folder is denied; commands now ask, M-B), **M-A3** (the CLI killed after the first Edit, Retry, the edit once) and **M-A4** (a canary in the file name and content, zero in `logs/`) are automated. **M-A5** is reported skipped: it waits for a CLI update that adds a tool. **M-A6** stays with `check-engine.sh`.

### 10.1 Adapter side: which tests prove each criterion (2026-12-01)

The adapter half of each criterion, in `tests/Saffron.Providers.ClaudeCode.Tests` unless another project is
named (`Platform.Linux` = `tests/Saffron.Platform.Linux.Tests/Files`, real files and `statx`). The engine,
view-model and fidelity halves are the other workstreams' and are not listed here. **Broken once** means the
production code was changed by hand, the named test was built and run and seen to fail, and the change was
undone (`git diff` on the file empty afterwards); pending the owner's review like the rest of this section.

| AC | Tests | Broken once, seen red |
|---|---|---|
| AC-1 | `RuntimeResolverTests.Resolving_records_the_final_targets_identity`, `A_claude_put_earlier_on_path_after_pinning_is_never_started_by_a_turn` | No |
| AC-2 | `RuntimeResolverTests`: `Anything_in_the_chain_owned_by_another_user_is_refused`, `Files_and_folders_owned_by_root_are_accepted`, `Other_write_anywhere_in_the_chain_is_refused_sticky_folders_included`, `Group_write_is_refused_unless_the_group_is_the_users_private_group`, `Group_write_by_the_users_private_group_is_accepted_as_the_installer_leaves_it` (X-4), `A_link_mode_is_not_read`, `A_target_that_is_not_a_regular_file_is_refused`, `A_link_loop_is_refused`, `A_script_is_refused_because_its_interpreter_is_not_pinned`, `A_target_that_prints_no_version_is_refused`, `A_version_from_a_process_that_then_fails_is_refused`, `A_target_that_does_not_answer_within_ten_seconds_is_refused_and_killed`, `A_target_that_changes_while_its_version_is_asked_is_refused`, `Without_file_identities_every_resolution_is_refused_before_anything_starts`, `A_check_applies_the_refusals_again`. Real files: `Platform.Linux` `StatxFileIdentityReaderTests.The_mode_bits_are_those_chmod_set`, `RuntimePinningOnRealFilesTests` (other-write on target and folder, group write, a script, all before anything starts) | No |
| AC-3 | `SpawnContractTests.Launch_refuses_a_changed_binary`, `The_binary_is_checked_again_after_everything_else_and_just_before_the_start`, `A_turn_with_nothing_pinned_starts_nothing`; `RuntimeResolverTests.Checking_an_unchanged_pin_passes_and_starts_nothing`, `A_target_whose_identity_differs_from_the_pin_has_changed`, `An_update_that_re_points_the_link_and_leaves_the_old_file_is_a_change`, `A_pinned_program_that_is_gone_has_changed`; real files: `RuntimePinningOnRealFilesTests.Rewriting_the_target_is_a_change`, `Re_pointing_the_link_to_a_new_version_and_leaving_the_old_one_is_a_change` | No |
| AC-5 | `PreflightTests.The_recorded_run_with_no_token_passes` (pinned target, the turn's arguments with a new session id, no token or key variable, no keychain read, the fixed text as the only input, folders gone afterwards), `Each_preflight_starts_from_fresh_folders_only_its_owner_can_open` | No |
| AC-6 | `PreflightTests.A_run_that_differs_from_the_recording_fails_closed` (init tools, mode, plugins, analytics; three credential shapes), `Any_streamed_event_means_a_model_answered`, `An_assistant_line_from_a_model_means_a_model_answered`, `A_tool_result_means_a_tool_ran`, `A_version_other_than_the_pins_fails`, `A_result_before_any_init_fails`, `No_result_within_thirty_seconds_fails_and_the_process_is_killed`, `A_process_that_ends_with_no_result_fails`, `Anything_in_the_work_folder_but_the_empty_placeholders_fails`, `Managed_settings_on_the_machine_fail_before_anything_is_started`, `Folders_that_cannot_be_made_fail_before_anything_is_started`, `A_changed_binary_fails_with_its_check_code_before_anything_is_started` | No |
| AC-7 | `TurnOutcomeTests.A_plugin_list_that_cannot_be_read_in_full_fails_the_telemetry_check` (seven shapes, the list missing included), `An_empty_plugin_list_passes_the_telemetry_check`, `An_init_that_breaks_a_field_ends_the_turn_and_kills_the_process_before_any_text` (plugins case); `PreflightTests.A_run_that_differs_from_the_recording_fails_closed` (`init_plugins`) | No (slice 1's tests, kept unchanged) |
| AC-8 | `SpawnContractTests.Arguments_are_exactly_the_2a_contract` (every argument in order, `--settings` byte for byte, no `--permission-mode`, departure X-1), `The_tools_are_passed_in_one_order_whatever_order_they_were_granted_in`, `A_turn_with_no_tools_has_the_same_contract_with_an_empty_tool_list`, `Environment_is_built_from_the_list_only`, `Only_the_named_variables_are_captured_from_the_apps_environment`, `A_seeded_token_is_found_nowhere_but_the_child_environment` | **Yes**, twice: `disableAllHooks` removed from `SpawnContract.PolicySettings`, and `--strict-mcp-config` removed from `SpawnContract.Arguments`; `Arguments_are_exactly_the_2a_contract` failed on `start.Arguments` both times |
| AC-9 | `SpawnContractTests.A_turn_that_grants_anything_but_no_tools_or_the_five_is_refused_before_anything_is_started` (six sets: Bash; four; six; one twice; lower case; NotebookEdit for Write) | **Yes**: the `IsSupportedToolSet` guard in `ClaudeCodeProvider.StreamAsync` disabled; all six cases failed "should throw" |
| AC-10 | `ToolTurnTests.An_init_that_breaks_the_tools_contract_ends_the_turn_and_shows_nothing` (tools: one extra, one missing, one twice, not a list, not a list of strings, missing; mode: `dontAsk`, `bypassPermissions`, missing; each asserts the single `TurnFailed` and the kill), `A_text_only_turn_whose_cli_offers_tools_is_refused` | **Yes**, twice: the `tools` check in `InitVerifier.FirstMismatch` reduced to `init.Tools is null` (one extra, one missing and one twice went red), and the `permissionMode` check reduced to `init.PermissionMode is null` (`dontAsk` and `bypassPermissions` went red). Found while breaking: with the check broken the fake process, which ignores its closed input, left the turn waiting on a clock that never moves, so the test **hung** instead of failing. It now has a 15 s xUnit timeout, and the broken cases fail by that timeout |
| AC-11 | `ToolTurnTests.Each_recorded_call_is_a_call_then_its_result_and_all_succeed` (V-3 fixture), `A_call_is_passed_on_before_its_message_completes`, `A_result_for_a_call_never_seen_ends_the_turn`; `PartsTests.An_assistant_line_with_a_tool_use_carries_the_whole_call`, `A_success_has_no_error_flag_and_carries_its_text_and_the_clis_decision`, `A_list_result_joins_its_text_and_counts_what_is_not_text`, `The_recorded_picture_read_is_one_omitted_block_and_no_text` | No |
| AC-13 | `ToolTurnTests.Calls_outside_the_folder_that_the_cli_refused_are_denied_and_the_turn_carries_on` (V-4), `Protected_paths_inside_the_folder_that_the_cli_rejected_are_denied` (V-5), `A_tool_that_was_not_granted_is_denied_when_refused_and_a_breach_when_it_ran` (first turn: Bash refused, Denied, turn completes) | No |
| AC-14 | `ToolTurnTests.An_out_of_policy_success_is_a_breach` (V-12 recording: kill before the result is passed on, no interrupt written, `policy_breach` not retryable, log names tool and verdict only), `A_tool_that_was_not_granted_is_denied_when_refused_and_a_breach_when_it_ran` (second turn) | **Yes**: `ScratchpadToolPolicy.IsBreach` made to return false; both tests failed on their assertions. Found while breaking: the first test used a fake that ignores its closed input, so a missed breach hung until a timeout. Reworked: the fake now exits when its input closes, so a missed breach ends the turn normally and fails on `events[^3]` (`events[^2]` before F2 added `SessionLost`) in about 0.1 s. The kill is still proven by `WasKilled` at the moment the failed result is seen, and "no interrupt" by the single input line |
| AC-15 | `ToolTimeoutTests.With_a_call_open_silence_past_the_idle_time_does_not_end_the_turn_and_the_ceiling_does`, `When_the_last_call_closes_the_idle_time_runs_again_from_its_result`, `The_ceiling_is_measured_from_the_oldest_open_call`; `TurnOutcomeTests.Silence_longer_than_the_idle_time_is_a_timeout_and_the_process_is_killed` (no call open) | No |
| AC-16 | `ToolTurnTests.A_cli_killed_after_an_edit_passes_on_the_finished_calls_and_fails_retryable` (V-9 recording, new 2026-12-01); `SpawnContractTests.A_later_turn_resumes_the_session_by_its_handle_from_the_same_folders` (`--resume` with the stored handle, same folders); `TurnOutcomeTests.A_process_that_ends_with_no_result_is_a_retryable_failure`, `Resuming_a_session_the_cli_no_longer_has_fails_the_turn_and_says_the_session_is_lost` | No |
| AC-18 | `ToolTimeoutTests.Stopping_with_a_call_open_passes_on_no_result_for_it` (V-11 recording; Core closes the call `interrupted`); `StoppingTests.A_cli_that_answers_the_interrupt_is_left_to_exit_by_itself`, `A_cli_that_does_not_answer_is_given_two_seconds_then_five_and_then_its_tree_is_killed`; real processes: `RealProcessTests.Cancelling_kills_the_whole_tree`, `Cancelling_kills_a_tree_whose_grandchild_holds_stderr`, `A_stray_that_escaped_the_tree_and_holds_stderr_does_not_hang_the_turn` | No |
| AC-19 | `ToolTurnTests.No_tool_content_reaches_the_log` (canaries in a Write's content, an Edit's strings, a Read's output, a Grep pattern, a file name and a denial message, over three recorded turns); `An_out_of_policy_success_is_a_breach` (no path or transcript name in the log) | No |
| AC-25 | `tests/Saffron.Architecture.Tests` `VendorWordsTests.No_cli_flag_tool_policy_or_claude_variable_of_the_tools_contract_is_written_outside_the_adapter`, `The_tools_contract_words_are_found_in_the_adapter_itself`, `No_cli_flag_or_cli_variable_or_the_clis_name_is_written_outside_the_adapter`; `CompiledReferenceTests` and `ReferenceGraphTests` for Saffron.UI | No |

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | Tool inputs and results, including file contents of the Scratchpad folder, are stored as events and blobs for the first time |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | Files in the thread's folder reach the agent, and through tool results reach Anthropic |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | Yes | Blobs arrive and thread deletion must remove them; files the agent writes in the Scratchpad folder must go with the thread |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | Same processor and the same CLI call as slice 1; the preflight carries no token and no user data |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Tool rows show what was called; nothing is inferred |

**Result:** PIA: [docs/privacy/0001-architecture-plan.md](../privacy/0001-architecture-plan.md)

PIA 0001 already assesses these stores (its rows "Events … tool inputs and results", "File
contents and diffs of the project", "Command output"); no second assessment is opened. Infosec
review is required (any Yes).

## 11. Risks this slice adds or changes

| ID | Change | What 2a does |
|---|---|---|
| R-014 | With O-1 (b) still unexercised: no shell tool exists. With O-1 (a) the shell tool exists and every call is denied by the CLI's mode | Section 3; M-A2 |
| R-020 | Treated as specified: pin, refusals, Changed, Check again | Section 2. Residual: the check-then-exec gap and an in-place rewrite that keeps size and mtime (R-b) |
| R-021 | Treated: untested versions blocked, preflight per pin and contract, plugins fail closed | Section 2.5. Residual: the preflight cannot exercise the tool policy without a token |
| R-023 (R-a) | Until 2b, the CLI's own permission handling (dontAsk, the allow rules, the two block keys) is the only fence for file tools, and a change in it shows only after the fact (the tripwire) | Init check of tools and mode; tripwire; M-A5 per version. Owner: if a breach is ever seen, that CLI version is removed from `TestedVersions` |
| R-024 (R-b) | The pinned binary can be swapped between the check and the start, or rewritten in place with its size and mtime kept, by anything that can write its folder (the user's own processes) | 2a gives agents no such write. 2b must add a content hash at resolve and at start before Bash is enabled |
| R-025 (R-c) | ADR 0011's "a tool call is durable before it runs" is not held in 2a; a crash between a tool running and its `tool_call` commit leaves a file change with no row | Retry relies on the CLI's transcript (S3(f)); 2b's hub restores the rule |
| R-010 | More confidential data at rest: tool payloads and blobs, the files the agent wrote | Folder and file modes; deletion (AC-20) |

The three new rows are in the register as R-023 to R-025, Open, owner Gareth Hughes, his review pending (added at build, with the V-2, X-4 and V-9 findings folded in).

## 12. Alternatives considered

- **Offer Bash and deny it by rule.** A bare `Bash` deny rule removes the tool from context (docs),
  so it cannot produce a denied row; leaving Bash in with no rule under dontAsk would run
  read-only commands such as `cat` (docs; S3 b-gate-default). The only way to show a denied Bash
  call is an `ask` rule under dontAsk: that is O-1 (a).
- **`--restricted`.** Confines file tools to the working directories in the CLI itself and drops
  command tools. Not adopted: S3(d6) found it changes tool behaviour in ways not explored, it keeps
  built-in skills, and its "some of Claude Code's own files" exception is unspecified. The two
  `block…` keys give the same fence with a documented scope.
- **`--permission-mode default` with `--permission-prompts none`.** Equivalent in effect for `-p`
  per the docs; dontAsk is chosen because `init` reports the mode and the check can pin it.
  Fallback if V-2 to V-4 show dontAsk misbehaving.
- **One shared, reference-counted blob store** (the plan's literal `blobs/`). Rejected: deletion
  becomes a count rather than a folder (D-8).
- **A new proposal 0002.** Not needed: 2a is the plan's slice 2 tools row narrowed by 0019, and
  its departures are of the size feature 0001 recorded as pending-review decisions.

## 13. Privacy rows this slice makes real

To be written into [PIA 0001](../privacy/0001-architecture-plan.md)'s Data table and
[`data-inventory.md`](../privacy/data-inventory.md) by the engine developer at integration, with
file and line, replacing `unverified` (PIA condition 2):

**Written 2026-12-01** (pending the owner's review): PIA 0001's "Slice 2a" paragraph above its Data
table and the rows it names (Events, File contents, the working folder, Logs, Pre-migration copy,
the version-run folder, two new rows for the pinned CLI and the preflight folders, User rights,
Processors), and the matching rows and finding 10 in the data inventory. Each cites file and line on
this branch and the test for its deletion; the blob step of `Delete_removes_everything_the_thread_owned`
was broken once and seen red. The privacy guard passes (39 of 39).

- **Events … tool inputs and results** (PIA "Events" row; inventory "Events" row): now real.
  `tool_call` and `tool_result` in `event`, with `blob_ref` and `ref_seq` (`0002_tool_events.sql`);
  payloads hold file paths, file contents read and written, search patterns and matches, the CLI's
  error text. Large ones in `blobs/<threadId>/`. Deletion: AC-20's test.
- **The thread's working folder** (PIA and inventory rows that say "No content"): now holds the
  files the agent wrote. Replace "No content" and keep the deletion path (same test).
- **File contents of the project** (PIA row, "slice 2"): partly real. In 2a the "project" is the
  Scratchpad folder; what a tool reads reaches Anthropic in its result. Worktrees, diffs and git
  history stay 2c and 2d.
- **Command output** (both): stays `unverified`, 2b. 2a stores file-tool output, not command output.
- **New row, the pinned CLI identity** (internal): found path and target (they contain the user's
  home folder and name), device, inode, size, mtime, version, preflight outcome and code, in
  `setting` key `provider.claude.runtime`. Kept until the next resolution; not removed on
  uninstall (the data folder is left). Shown on the Providers card; never logged.
- **New row, the preflight folders** (internal): `provider/preflight/config` and `work`; no user
  data; deleted after each preflight.
- **Logs** (both): add tool names, effects, verdicts, outcomes, sizes, runtime and preflight codes;
  still no content, path, pattern or hash (AC-19).
- **Pre-migration copy** (both): the first real copy is taken by `0002`; it holds threads deleted
  after it was taken until the next successful start.
- **Processors, Anthropic:** "tool inputs and results" becomes real; the preflight sends nothing
  (V-10 with the proxy). The Providers line (slice 1 AC-20) already names "tool results and the
  files the agent reads".
- **User rights, Delete it:** "blobs" moves from "not built" to built, citing AC-20's test.

## Open Questions

### For the owner

**O-1 How should "a Bash call is denied and shown" be met?** The accepted brief and 0019 end with
it. The CLI gives two ways, and they differ in what stands between the agent and a shell.

- *(a) Offer Bash, deny every call.* Bash stays in `--tools` with an `ask: ["Bash"]` rule; under
  dontAsk every Bash call, read-only ones included, is denied without a prompt (docs; S3 showed an
  `ask` rule catches read-only commands). Consequence: the end state is met literally and the
  contract is one step from 2b's, but R-014's "no agent command can run" rests on two CLI
  behaviours holding on every version, checked only after the fact by the tripwire, and the
  model spends turns trying.
- *(b) Do not offer Bash.* `--tools` lists only the five; Bash is also denied by name. The agent
  has no shell, so "no command can run" is structural. Consequence: a denied Bash row appears
  only if the model names a tool it was not given; the denial the user sees in the end state is an
  out-of-folder Edit (M-A2), and the Bash-denied row is proven on a recorded fixture.
- **Recommendation: (b).** 2a exists to turn on file tools safely before prompts; a shell that is
  one CLI behaviour away from running is 2b's problem, with the bridge to answer it.
- **Answer: (b).** Gareth Hughes, 2026-11-30: "Don't offer Bash".

**O-2 What does "block untested CLI versions by default" let the user do?** The CLI updates itself
outside Saffron (when the owner uses it), so a new version will appear often.

- *(a) Hard block.* Saffron refuses every version not in `TestedVersions` until a Saffron build adds
  it. Consequence: each CLI update stops Saffron until an adapter change and M-A5.
- *(b) Block, with "Use this version anyway" on the Providers card.* Allowed per pin (path, inode,
  size, mtime, version), only after the preflight passes; cleared by any change. Consequence: the
  owner can keep working the same day; the tool policy is untested on that version until M-A5.
- *(c) Warn only* (slice 1's behaviour). Consequence: R-021 not treated.
- **Recommendation: (b).** The preflight still guards the contract `init` can show, and the
  allowance is visible and tied to one binary.
- **Answer: (b).** Gareth Hughes, 2026-11-30: "Block with override".

### For the designer

Numbers continue feature 0001's DQ-28. None blocks the build: each has a minimal state above.

- **DQ-29** The Providers card's CLI rows: path, status, Check again, the five not-ready states.
- **DQ-30** A long target in a tool row: truncate at the start or the middle.
- **DQ-31** "Last lines of output" on a tool row: none of the frames draws them. Which rows, how
  many lines.
- **DQ-32** The failure card's words for a single-agent thread with no steps, and what replaces
  Retry for a non-retryable failure.
- **DQ-33** A "Retried" row in the transcript, with and without a note.
- **DQ-34** The status words of a tool row ("denied", "failed", "interrupted") and their colours.
- Still open and touched: **DQ-7** (button states; Retry and Stop the thread are `ContentButton`
  placeholders).

## Decisions

- 2026-12-03, under [ADR 0042](../decisions/0042-what-comes-to-the-owner.md): D-1 to D-16, X-1 to X-5, every review-fix decision and the F10 question (Use this version anyway keeps file tools on) are **accepted on record**. None went to the owner. R-020 and R-021 are accepted as treated; R-023 and R-025 are closed (the hub decides every call since 2b). See the [owner review 2026-12-03](../decisions/owner-review-2026-12-03.md).
- 2026-12-03, the owner answered his items: points 2 to 4 of ADR 0021 (the outcomes, the Failed card and Retry) are accepted (item 8). See the [owner review 2026-12-03](../decisions/owner-review-2026-12-03.md#answers-2026-12-03).
- Gareth Hughes, 2026-11-30: split slice 2 into four parts, tools first, and accepted this brief as
  presented, including Edit and Write allowed inside the thread's folder before prompts exist.
- Gareth Hughes, 2026-11-30: O-1 (b), Bash is not offered in 2a; O-2 (b), an untested CLI version
  is blocked with "Use this version anyway", per pin and after the preflight; and the design
  accepted. D-1 to D-16 below remain pending his review.

Settled earlier and relied on, not reopened: the plan's isolation question (its D-4) closed by
S3(d) (ADR 0006 amendment); the per-thread configuration folder (feature 0001 A-2); scrub only, no bubblewrap
(ADR 0007); the 1 px Linux tolerance (ADR 0015).

Taken by the architect on the owner's behalf. **All pending review.**

| # | Decision | Why | Departs from |
|---|---|---|---|
| D-1 | No new proposal; the design is in this document | Inside the plan and 0019; slice 1's precedent | Nothing |
| D-2 | The fixed policy is the CLI contract of section 3.1 (as built: [ADR 0020](../decisions/0020-slice-2a-spawn-contract-pin-and-preflight.md), X-1, with `--permission-prompts none` for `dontAsk`) (`--tools`, `dontAsk`, `Edit(*)`/`Write(*)` allow, the two block keys, deny list, `disableAllHooks`), with no bridge and no `ask` rules | 0019's "fixed policy with no prompts"; each layer documented, each checked by V-2 to V-5 | ADR 0006's amended contract (`--permission-prompt-tool`, `ask` for every granted tool) until 2b |
| D-3 | The adapter checks every call against the same policy and kills the turn on an out-of-policy success (`policy_breach`) | The CLI is the only fence; this makes an escape loud | Nothing |
| D-4 | `init` must report exactly the granted tools and `permissionMode: dontAsk` (as built: `default`, X-1, [ADR 0020](../decisions/0020-slice-2a-spawn-contract-pin-and-preflight.md)) | A CLI that changed what a flag covers fails the turn before any tool runs | Slice 1's `tools` empty check, replaced |
| D-5 | The first pin is resolved automatically when none exists; afterwards only "Check again" re-resolves | "Resolve once" with no dead first run; the path is on the card from the start | Nothing in R-020's text |
| D-6 | Only a native executable can be pinned; a script target is refused | A script's interpreter is found on PATH and is not pinned. **If V-1 shows the owner's CLI is an npm script, this is raised before building** | Nothing |
| D-7 | The preflight also refuses when managed settings exist | They can add hooks `init` does not report (R-021); none exist on a personal machine | Adds to R-021's treatment |
| D-8 | Blobs: over 8 KiB, capped at 4 MiB, per thread at `blobs/<threadId>/<sha256>`; non-text result blocks (images) are counted, not stored | Deletion is one folder; a cap bounds a runaway Write; images are the file itself, already in the folder | Plan §7's single content-addressed `blobs/` |
| D-9 | Idle suspended while any call is open, with a 30-minute tool ceiling | Never wait for ever; generous for file tools; tunable for 2b | Nothing |
| D-10 | `tool_call` is flushed on arrival; "durable before it runs" waits for 2b | The CLI runs calls without asking Saffron; retry relies on the CLI's transcript (S3(f)) | ADR 0011's last sentence, for 2a |
| D-11 | The failure card is a projection (`FailureCard`), not an item; Retry sends the note or "Continue from where you stopped." as a retry message; Stop the thread is built (Failed to Stopped) | Items stay immutable; resume needs a user turn (S3(f)); the frame draws Stop | Nothing |
| D-12 | The process group and job object stay owed to 2b; 2a bounds the standard-error wait after a kill | In 2a only `rg` is a grandchild, a direct child the tree kill finds; 2b brings commands that re-parent | Slice 1's note that slice 2 owes them |
| D-13 | A row shows its tail only when Failed or Denied | No frame draws output; for Read the output is the file | The brief's "last lines of output" (DQ-31) |
| D-14 | `IProvider.ProbeRuntimeAsync` is replaced by `ResolveRuntimeAsync`, `CheckRuntime` and `PreflightAsync` | Its one caller changes; a PATH search must not happen on every start. Done 2026-12-01: the adapter's leftover method and its five slice 1 tests are removed (the one case with no resolver twin, a program that cannot be started, moved to `RuntimeResolverTests`); `RuntimeProbe` left Core and is the test-side `ScriptedRuntime` of `ScriptedProvider`, its only user | Feature 0001 §2.2's "nothing removed in slice 2" |
| D-15 | `ToolKind` (File, Command, Other) decides a row's colour; the UI never matches a tool name | The frames colour by kind; tool names are runtime data | Nothing |
| D-16 | File identity is read through `IFileIdentityReader` (`statx` on Linux); Windows and macOS fail closed until slice 9 | No package; same pattern as the secret store | Nothing |

### Departures (built differently from the spec; all pending the owner's review)

| # | What was built | Instead of | Why |
|---|---|---|---|
| X-1 | No `--permission-mode` argument; `--permission-prompts none` added. `init` must say `permissionMode: "default"` (`init_permission_mode`). `ContractVersion` stays 2 | `--permission-mode dontAsk`, init `dontAsk` (section 3.1, 3.3, D-2, D-4) | V-2: the CLI forces any non-default mode back to default whenever `CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1`, and the scrub is not given up (R-014). `--permission-prompts none` is the section 12 fallback: "anything that would prompt is denied automatically". V-4 and V-5 then behaved as the design wanted |
| X-2 | A result is Denied when it is an error and the verdict is not Allowed, or `tool_result_meta` says `permission_decision.decision` is `reject` **or** `deny` | `deny` only (section 3.4) | V-4 and V-5 saw only `reject` |
| X-3 | Preflight step 7 allows exactly the CLI's own synthetic `assistant` line (`model: "<synthetic>"` or `is_api_error_message`, with an `error`); any other `assistant` line or any `stream_event` fails `preflight_authenticated` | "No `assistant` line" | V-10: the not-logged-in path always writes one |
| X-4 | Group write on a file or folder in the chain is allowed only when the group is the user's private group (its gid is the user's primary gid, its name is the user's name, and it lists no members). Other-write is always refused. `FileIdentity` gains `GroupId`; `IFileIdentityReader` gains `IsPrivateGroup(gid)` | Any group-write bit refused (R-020, section 2.2) | V-1: the CLI's own installer leaves `versions/` 0775 under the usual umask 002, so the literal rule refuses every default install. Residual: another account given the user's primary group by `/etc/passwd` alone is not seen (pending review; R-b) |
| X-5 | The retry text is "Continue from where you stopped. Your last tool call may already have run: check before repeating a change." | "Continue from where you stopped." (section 5.3, D-11) | V-9: the last finished call before a kill can be missing from the CLI's transcript and is then run again on resume. Saffron still sends and records nothing again (AC-16); a repeated call shows as a new row. R-c widened |

Also pending review, taken while building: Core logs the tool call and result lines as well as the adapter, so the two ids were used twice: Core's are now 1044 and 1045 (its own 1xxx range), and `LogEventIdTests` in the architecture tests fails on any id used twice in the solution; `IProvider.RuntimeName` added for the card; the preflight runs inside the send check and a failed one records nothing; open calls are closed `interrupted` at every turn end, Completed included; Retry refusals answer `ThreadBusy`; a no-session Retry with a note appends it to the last message; AC-24's accessible names for tool rows and the card group were owed (GTK 4 gives generic-role widgets no name) and are now built (see Review fixes); Retry from here sends no note even when the composer holds text.

### Review fixes (2026-12-01)

From the code review and the infosec review of the built slice. Each code fix had a failing test first;
"broken once" means the enforcing line was changed back by hand, the named tests were seen red, and the
change undone. All pending the owner's review.

| Finding | What was done | Where |
|---|---|---|
| F1 (High) placeholder config files | V-15 run (section 9.1). Policy denies `Edit(./<name>)` for the 17 placeholder files and `Edit(./.claude/**)`, `Edit(./node_modules/**)`; verdict `Protected`; pre-spawn placeholder check (`folder_placeholder_unsafe`); `SpawnContract.Version` 3, so the preflight runs again | `5f13010`; residual R-026 |
| F2 resume after a breach | `SessionLost` before the `policy_breach` failure; the thread's state folder and temp-root folders deleted once the process has gone | `40c36bb` (and `370d6e1` for a breach seen during the interrupt wait) |
| F3 `..` after links | `FolderPaths.Resolved` walks part by part like `realpath`; the policy joins without collapsing | `b0fa394`; residual R-027 |
| F4 Glob patterns and listings | A listing naming a path outside is a breach. Patterns: first, any brace, extended-glob group or `..` was refused; the second review found that this made every brace Glob that succeeded a breach. Now outside only when an expansion is rooted, starts with `~` or has a `..` part (braces expanded, bounded) | `382e8a9`, corrected in the second round (below); residual R-027 (Grep content output) |
| F5 missing `file_path` | Missing or non-string `file_path` is `OutsideFolder` | `b24fe79` |
| F6 tool names in logs | Only known names logged; others as `other (N characters)`, in the adapter and Core | `f2067af` |
| F7 ctime | `statx` reads ctime; the pin records and compares it. A pin stored before this reads 0 and shows Changed until the user checks again | `15fd22a`; residual R-024 |
| F8 ancestor folders | Every folder above the chain to `/` held to the owner and mode rules (X-4 kept); real-file tests moved out of the world-writable temp folder | `c256cbe`; residual R-024 |
| F9 approved pin | `RecheckAsync` returns a `RuntimeApproval`; the turn runs that pin; `TurnRequest.RuntimeUntestedAllowed`; the adapter refuses an untested version without it (`runtime_untested`) | `facf41d`; residual R-024 |
| F10 one-click override | Not changed: owner decision | risk register, R-023 |
| F11 managed settings at spawn | Checked before every spawn (`managed_settings`) as well as by the preflight | `b83a598`; residual (server-sent settings) R-021 |
| F12 tripwire after the fact | Not changed: needs 2b's hub | risk register, R-023 |
| Review: a message closing while a view opens shows twice | The stored event with the live seq is dropped; the reviewer's test is in (`LiveRaceTests`, with `InterceptingStore.BeforeFlush`) | `56a29ed` |
| Review: resolve-time refusals said "Can't be run" | Trust matched before `Unusable` (nothing pinned is honestly Unusable; the trust is the reason the user can act on, so the UI follows the engine's shape rather than the engine sending Found); tests fed Unusable + Unsafe and Unusable + UnsupportedPlatform | `51d8ee6` |
| Review: card header vs runtime row | The header carries the row's own status | `7d88662` |
| Review: hang-instead-of-fail tests | AC-3's two Launch tests and AC-6's managed-settings test now queue a process that ends; slice 1's init-field test has a 15 s timeout. Each check broken once: red in 1 s, 2 s, 17 s | `beddd0c` |
| Review: Verdict tests for Glob `../x/*` and `a/../../b` | Added; the `..` rule broken once, both red | `382e8a9` |
| Review: lines read during the interrupt wait | Checked by the tripwire; a breach logs 4013 and kills the tree | `370d6e1` |
| AC-24 accessible names | A new correction in `Saffron.Platform.Linux` (`GenericContainersHaveNoAccessibleName.cs`) gives a content view or border in the accessible tree the `group` role before GTK realises it, labelled from its description. `check-slice2a.sh`: retry 12 of 12, stop 3 of 3; with the correction off the three naming checks fail. **AC-24 is met** on Linux | `2174cf1` |

### Review fixes, second round (2026-12-01)

From the second code review and the second infosec round. Each code fix had a failing test first, seen red
on a build that contained the test (a mutant of the enforcing line where the test was written after the
line). All pending the owner's review.

| Finding | What was done | Where |
|---|---|---|
| Blocking 1: brace and extended-glob Glob patterns killed the turn | `OutsideFolder` only when an expansion is rooted, starts with `~` or has a `..` part; braces expanded (`BraceExpansion`, at most 1,024 expansions and 64 braces; an unclosed brace or a range other than numbers is outside); extended-glob alternatives taken as parts; the listing check does the rest. `src/**/*.{ts,tsx}` listing inside paths completes; `{..,x}/*` is outside. F4 row above and R-027 corrected | `d1e4d5d` |
| Blocking 2: ADR 0020 and 0021 stale | 0020's points 1, 4, 5 and 7 and its Consequences describe the code (contract version 4, the deny rules and pre-spawn check, ctime, ancestors, the approved pin, managed settings at spawn; R-024, R-026, R-027). 0021 gains point 6 (a breach forgets the session and deletes the CLI's folders). Status lines unchanged | `2a1b8bf` |
| C1, N1: a stop after a breach skipped the deletion | The breach is its own flag; a breached process is not asked to interrupt; the folders are always deleted when it is set. Data inventory updated | `88ea781` |
| Minor, N3: a breach during the interrupt wait looked like a plain stop | The stream ends with `TurnBreachedException` (an `OperationCanceledException`); Core records `policy_breach`, not retryable, the thread Failed, the handle forgotten in the same transaction. `StoppingTests` case updated | `8bf60f7` |
| C2, N2: version-manager files | Nine names denied by rule, `Protected`, and required absent before every spawn; `SpawnContract.Version` 4. V-16 added (owed) | `93d2900` |
| C3, N5: the V-15 rerun and slice 9 | The absolute and `./` forms added to the owed V-15 rerun (section 9, M-A5, `owner-run-2a.sh`, which now checks its policy against the test's); R-026 gains slice 9's entry condition | `4d7c32e` |
| N4: fail closed | An unreadable link or more than 40 links: the path cannot be resolved, so outside (a write to such a path, placeholder or not, is `OutsideFolder`, since the inside check runs first; the third review found the "cannot be resolved, so `Protected`" branch unreachable from the input and it is now marked defensive), and a refused chain. `IFileIdentityReader.Lookup` tells `ENOENT` from other errors; the placeholder check accepts only `ENOENT` as absent. A Grep or Glob `path` that is not a string is outside | `87ac1ac`, `dc9396d` |
| N6: exceptions in the tripwire | `Verdict` catches and answers `OutsideFolder`; `ListsPaths`, `Target` and each listing line fail closed too | `dc9396d` |
| Minor: send check with no approved pin | Nothing blocking but no pin: `RuntimeNotTrusted` | `dcdc5ca` |
| Minor: the new failure codes' sentences | Decided (pending review): `folder_placeholder_unsafe` is its own kind, `FolderUnsafe`: "This thread's folder holds a file Saffron won't run {runtime} next to. Delete this thread, or start a new one."; the card offers Stop the thread only (Retry and Providers cannot fix it). `managed_settings` is `RuntimeManaged`, with its own sentence and Open Providers; the Providers card says the check failed (`PreflightFailed`, code `managed_settings`) and blocks sends until Check again, instead of staying Ready. Both sentences are placeholders: no frame | `fb1ebcf` |
| Minor: sticky folders above the chain; checkout-dependent tests | Decided (pending review): a root-owned folder with the sticky bit above the chain is accepted (others cannot rename the user's entries in it); the holding folder is not excused. The real-file pinning tests build under a new temp folder and skip, with the folder named, where one above it would be refused | `3b0ce80` |
| Minor: GTK correction gaps | Clearing the description resets the GTK label; the doc comment says when `IsInAccessibleTree` is read; the correction is gap 28 in the S1/S2 result, used in the README row and `Gtk4Backend` | `0f7a380` |
| Minor: silent passes on Windows | `Assert.SkipWhen` in `ToolPolicyTests`; the same early return remains in four other test files (not named by the review; listed for a later pass) | `ed5ff31` |
| Minor: two tool-name lists | `IProvider.KnownToolNames` (the adapter's `SpawnContract.KnownTools`); the adapter and Core log against it; the names stay in the adapter (the vendor-words guard is unaffected) | `197ad2f` |

### Review fixes, third round (2026-12-01)

From the third code review. Each code fix had a failing test first and was seen red against a mutant of the
enforcing line that built (the mutated production DLL in the test project's bin checked fresh; a condition
that is always false but not a compile-time constant). All pending the owner's review.

| Finding | What was done | Where |
|---|---|---|
| Backslash escapes in Glob patterns | On Unix any `\` in a Glob pattern is `OutsideFolder` (fail closed): the CLI's glob reads an escape, the brace expansion does not, so `.\./*`, `{x,.\.}/*`, `{x\},..}/*` and `\/etc/*` hid a `..` part, a brace's end or a root. Chosen over following escapes, which would be a second glob parser to keep in step with the CLI's; the cost is a false breach for a Glob that escapes a file-name character and succeeds. The four probes added (skipped on Windows); the rule turned off once, all four red. R-027, ADR 0020 and section 3.4's wording updated | `c9976f7` |
| Pattern size | A Glob pattern over 4,096 characters (`ScratchpadToolPolicy.MostPatternCharacters`) is `OutsideFolder`; one at the cap is checked as usual. The cap turned off once: red | `c9976f7` |
| Breached process asked to interrupt | The C1 test's fake now outlives its kill (`FakeChildProcess.ExitsWhenKilled`), as a real process does until it is reaped, and the test asserts no interrupt request was written. `!breached` dropped once: red (the fake that exited on kill could not show it, because the stop asks only a live process) | `00a939c` |
| Core `NotRetryable` backstop | `FolderUnsafe` and `RuntimeManaged` sent as retryable get `CanRetry` false (`FailureAndRetryTests`). Both kinds taken out of the set once: both red | `10be1ea` |
| Unreachable placeholder branch | Kept, with a comment saying it is defensive: an unresolvable path is `OutsideFolder` before `IsPlaceholder` runs, so only a link changed between the two resolutions reaches it. The N4 row above corrected; no test constructs that race | `f32038f` |
| GTK label reset | **Owed.** No cheap check: no test creates a GTK widget (GTK needs a display), GTK 4 has no public call to read an accessible label back, and no fixture clears a description, so `check-slice2a.sh` has nothing to read over AT-SPI. Needs a fixture that clears a container's description and a drive step that reads the name before and after. Only the decision (`LabelChangeFor`) is tested | owed |
| Silent passes on Windows | The thirteen tests that returned early (`LifecycleAndRedactionTests`, `MigrationTests`, `BlobStoreTests`, `SaffronFileLoggingTests` (2), and, found by search, `PartsTests`, `SpawnContractTests`, `RealProcessTests` (5) and `SingleEngineTests`' `flock` case) now call `Assert.SkipWhen` with a reason; those touching Unix file modes carry `UnsupportedOSPlatform("windows")`. Probed once with the condition flipped: reported skipped. Two conditional blocks inside larger tests (`ToolEventTests`, a `PreflightTests` callback) left as they are: the rest of each test runs | `9d98b7c` |
| Corrections log | Rows 14 (freshness of the mutated production DLL) and 15 (constant-false mutants under warnings-as-errors) | this commit |

## ADRs this design needs

For the `decision-log` skill, once the owner has answered O-1 and O-2 and reviewed D-1 to D-16:

Written 2026-12-01 as [0020](../decisions/0020-slice-2a-spawn-contract-pin-and-preflight.md),
[0021](../decisions/0021-slice-2a-tool-calls-failure-and-retry.md) and
[0022](../decisions/0022-blobs-per-thread.md) (items 1 to 3).

1. **Amend 0006** ([0020](../decisions/0020-slice-2a-spawn-contract-pin-and-preflight.md)): the 2a spawn contract (section 3.1), the 2a `init` checks, the pinned binary,
   the preflight, untested versions blocked (with O-2's answer), and that the bridge contract
   replaces the interim one in 2b.
2. **Amend 0011** ([0021](../decisions/0021-slice-2a-tool-calls-failure-and-retry.md)): "durable before it runs" deferred to 2b (D-10); the failure card, Retry and Stop
   the thread semantics (D-11); `tool_result` outcomes including `denied` and `interrupted`.
3. **Amend 0005** (or the plan §7 via a short record; [0022](../decisions/0022-blobs-per-thread.md)): the blob layout, threshold and cap (D-8);
   migrations `0002`.
4. Register: R-020 and R-021 to treated (pending the owner); new rows R-a, R-b, R-c (section 11).
5. `AGENTS.md`: Status (2a in progress), and one line under Settled decisions for 1 to 3.

## Notes

- Read first: [proposal 0001 §8](../proposals/0001-architecture-plan.md#8-how-an-agent-run-is-driven),
  [0006](../decisions/0006-provider-interface-claude-code-cli-first.md),
  [0011](../decisions/0011-thread-model.md), `spikes/s3-cli/RESULT.md`, feature
  [0001](0001-slice-1-shell-and-streaming-thread.md), R-014, R-020 and R-021 in
  `docs/risk-register.md`, and the frames `WsFailed.dc.html` and `Main.dc.html` (tool rows).
- The "Edit outside the folder" test matters because the CLI's own path checks are the only fence
  until 2b's hub exists.
- Corrections-log patterns applied: 3 (a test that cannot fail: AC-20's new step and the tripwire
  test are broken once each); 4 (say what a mitigation does not cover: sections 2.3, 2.5, 3.4,
  4.2); 10 (cheap confirmation: every unverified claim is a V-check, run before building).
- Things I could not check: any CLI behaviour (no shell); whether the owner's CLI is the native
  build; whether the guard passes with this document (it has not been run).
- For the developers: `docs/design/README.md` first, then the frame. Do not `cd`.
- Semgrep, 2026-12-01 (1.164.0, `p/csharp`, `p/security-audit`, `p/secrets` over `src/`, 66 rules, 193
  files): 2 findings, both false positives. `csharp-sqli` at `SqliteThreadStore.cs:108` and `:126`: the only
  concatenation is the `const` column list `EventColumns` (line 19), and every value is a bound parameter.
  Coverage gap: 18 files parsed only in part (primary constructors and other recent C# syntax, among them
  `ThreadEngine.cs`, `ProviderSettingsService.cs`, `BlobStore.cs`, `SystemProcessLauncher.cs`), so rules
  did not see all of them.
