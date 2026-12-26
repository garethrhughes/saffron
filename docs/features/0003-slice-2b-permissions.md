# 0003 — Slice 2b: the agent asks before a command

**Date:** 2026-12-01
**Status:** Built, in review (2026-12-01; review and infosec findings fixed, see [Review fixes](#review-fixes-2026-12-01); end state owed, M-B1 to M-B5). Brief accepted by Gareth Hughes, 2026-12-01 ("Accept, run overnight-style"):
design, build, review and infosec proceed without stopping; decisions taken on the owner's behalf
are marked pending review. Design added by the architect, 2026-12-01 (sections 1 to 16): open
questions O-1 to O-9 and decisions D-1 to D-24 taken as recommended on the owner's behalf, **all
pending review by Gareth Hughes**. Pre-build checks run (section 11.1); departures Y-1 to Y-7 adopted as
proposed, pending review. Stream A (bridge, hub, platform) built on branch `stream-2b-a`, 2026-12-01: section
12.1; departures X2b-A1 to X2b-A9, pending review. Streams joined and run against the real CLI, 2026-12-01: section
12.2; departures X2b-I1 to X2b-I7, pending review.
**Source:** Manual (slice 2 part b, [decision 0019](../decisions/0019-slice-2-in-four-parts.md))
**Related proposal:** [docs/proposals/0001-architecture-plan.md](../proposals/0001-architecture-plan.md)
(accepted), section 8. No new proposal, following features 0001 and 0002.
**Builds on:** [feature 0002](0002-slice-2a-tools.md) (slice 2a), on branch `slice-2a-tools`, not yet
merged. This branch, `slice-2b-permissions`, starts from it.
**Author of the design:** Architect Agent. I had no shell: nothing here was built or run. A claim about
the Claude Code CLI is cited to spike S3 (`spikes/s3-cli/RESULT.md`), to feature 0002's checks V-1 to
V-16, or to the CLI's documentation (read 2026-12-01, "docs"), or it is marked **unverified** with a
check in [section 11](#11-checks-to-run-before-building-unverified-behaviour). A claim about .NET 11 is
cited to the API reference on learn.microsoft.com (read 2026-12-01, ".NET docs") and checked too.

## Summary

A Scratchpad agent can run shell commands, but only after asking. Every tool call outside 2a's fixed
policy goes through `saffron-bridge` to the in-app hub, where the permission engine decides from
rules or asks the user on the approval card. The user answers Allow once, Always allow (this
thread only) or Deny.

## Background / Motivation

`create-feature` needs a shell with permission prompts (plan section 8). Slice 2a turned on file
tools inside the Scratchpad with a fixed policy and no prompts, and left several items for the part
that brings the bridge: the binary's content hash before Bash (R-024), "a tool call is durable
before it runs" (R-025, ADR 0011), the process group and job object (D-12), and a decision made
before a call runs rather than a tripwire after it (infosec F12, R-023). R-014 (a shell command runs
as the user) is first exercised here.

## Scope

**In scope**

- `saffron-bridge`: the one stdio MCP server the CLI is given (`--strict-mcp-config`). In 2b it
  exposes only the permission tool. It reaches the app's hub over a per-user Unix domain socket or
  Windows named pipe, with a random per-run capability that dies with the run. No listening port
  ([ADR 0008](../decisions/0008-process-boundaries.md)).
- The hub and the permission engine in `Saffron.Core`: fixed rules first (2a's folder policy, the
  denied tools, refusing `dangerouslyDisableSandbox`), then the thread's Always-allow rules, then
  ask the user.
- Bash offered in the Scratchpad. Every Bash call asks unless one of the thread's Always-allow rules
  matches; read-only commands ask too. Web tools, Agent, Task, Skill and the rest stay denied.
- The approval card (`WsApproval.dc.html`): the tool, its exact input, the agent's reason, and the
  rule that caught it. Allow once, Always allow (a rule on this thread only), Deny with the note
  typed in the composer.
- `needs_you` with its reason, the diamond in the side panel, and a system notification. No timeout:
  the idle and tool timers are suspended while a request waits.
- Events for permission requests and decisions; a `tool_call` saved before its answer is returned
  (ADR 0011, R-025).
- R-024: a content hash of the pinned binary at resolve and checked at start, before Bash is on.
- D-12: a process group on Unix and a job object on Windows for the CLI's tree; Stop and crash kill
  it all.
- Command output stored like 2a's tool output (events and blobs); the tool row shows its last lines.
- The PIA and data-inventory rows this makes real.

**Out of scope**

- Project folders, worktrees, git, deny rules for `git commit`, `git push`, `gh pr` (2c).
- Shadow snapshots and the diff panel (2d).
- The terminal drawer and command tabs (slice 7).
- MCP connections and their Off / Ask / Allow switches (slice 6).
- All threads and the running cap (slice 5); the diamond there comes with it.
- A rules editor in Settings; rules other than the thread's Always allow.
- The API key path and `--bare` (slice 9).

## Acceptance Criteria

- **AC-1** Given a Scratchpad thread, when the agent calls Bash and no rule covers the call, then the
  step pauses, the thread is `needs_you` with the approval card showing the tool, exact input,
  reason and catching rule, the side panel shows the diamond, and a system notification is sent.
- **AC-2** Given a pending request, when the user chooses Allow once, then that command runs once,
  and the next identical command asks again.
- **AC-3** Given a pending request, when the user chooses Always allow, then a rule is stored on this
  thread only, a later matching command runs without asking, and another thread still asks.
- **AC-4** Given a pending request, when the user chooses Deny, then the agent receives a refusal
  carrying the user's note if one was typed, and the turn continues.
- **AC-5** Given a pending request, when no answer comes for any length of time, then no idle or
  tool timeout fires; when the app quits and reopens, the request is either still answerable or the
  step is Failed with a Retry, never silently lost.
- **AC-6** Given 2a's policy, then reads and edits inside the thread's folder still run without
  asking, edits outside it are still denied, and no tool call reaches execution without a decision
  from the hub or the fixed policy.
- **AC-7** Given a running bridge, when a connection arrives without the run's capability, or from
  another OS user, then it is refused and nothing is decided.
- **AC-8** Every `tool_call` is saved before its permission answer is returned; requests and
  decisions are events in the log.
- **AC-9** When the user stops the thread, or the app dies, then the whole process tree ends,
  including commands the agent started.
- **AC-10** The pinned binary's content hash is taken at resolve and checked at start; a mismatch
  refuses the run as 2a refuses a changed pin.
- **End state** In the Scratchpad, the agent asks before a command and the user answers.

The criteria above are the brief's, unchanged. Section 12 gives each the reading the design builds
and the tests that prove it; where that reading is sharper than the text (AC-5, AC-6, AC-7, AC-9,
AC-10), it says so.

## 1. Shape of the slice

What changes against 2a, in one turn that asks. New in bold.

```mermaid
sequenceDiagram
    participant VM as Thread view model (Saffron.UI)
    participant TE as ThreadEngine + permission engine (Core)
    participant Hub as Bridge hub (Core)
    participant AD as ClaudeCodeProvider
    participant CLI as claude (pinned, own session)
    participant Br as saffron-bridge (AOT)

    VM->>TE: SendAsync
    TE->>AD: StreamAsync(TurnRequest, host)
    AD->>Hub: **OpenBridge(handler): endpoint, capability**
    AD->>CLI: spawn **StartDetached + KillOnParentExit**, --mcp-config bridge, --permission-prompt-tool, ask rules, sandbox keys
    AD->>TE: **NoteProcess(pid, session, start time)** [flush]
    AD->>AD: **SHA-256 of /proc/pid/exe = pin.Sha256, else kill**
    CLI->>Br: start (stdio MCP)
    Br->>Hub: **hello(capability) over the user-only socket**
    Hub->>Hub: **peer uid, parent = CLI pid, image digest, capability (constant time); claim once**
    AD->>CLI: user message
    CLI-->>AD: init (**mcp_servers = bridge connected, six tools, sandbox on**)
    AD->>AD: **require the verified claim**
    CLI->>Br: tools/call approve(Bash, input, tool_use_id)
    Br->>Hub: call(id, arguments)
    Hub->>AD: handler(arguments)
    AD->>TE: **RequestPermissionAsync(PermissionRequest)**
    TE->>TE: **tool_call saved (or found), fixed rules, thread rules**
    alt a rule decides
        TE->>TE: **decision event** [flush]
    else asks the user
        TE->>TE: **request event, needs_you (approval)** [flush]
        TE-->>VM: **ApprovalChanged(card), row "waiting for you"**, notification
        Note over AD,Br: **no idle or tool timer; the bridge sends MCP progress every 60 s**
        VM->>TE: **AnswerAsync(Allow once / Always allow / Deny + note)**
        TE->>TE: **decision event (+ rule), working** [flush]
    end
    TE-->>AD: PermissionDecision
    AD-->>Hub: {"behavior":"allow"} or {"behavior":"deny","message":…}
    Hub-->>Br: answer
    Br-->>CLI: tool result
    CLI-->>AD: tool_use, tool_result (sandboxed command ran)
    AD->>AD: tripwire: **a success with no allow from the hub is a breach**
    CLI-->>AD: result
    AD->>CLI: **after exit: SIGKILL to the session's group**
    AD->>TE: **ForgetProcess**
```

Projects: one new executable, `src/Saffron.Bridge` (D-1), and one new small library,
`src/Saffron.Bridge.Protocol`, referenced by `Saffron.Bridge` and `Saffron.Core` (the hub). No NuGet
package is added to any project; section 2.6 lists what the AOT publish restores.

## 2. `saffron-bridge` and the hub

### 2.1 Where things live

```mermaid
flowchart LR
    subgraph App["Saffron process (user U)"]
        UI["Saffron.UI"] --> C["Saffron.Contracts"]
        Core["Saffron.Core: ThreadEngine, PermissionEngine, BridgeHub"] --> P["Saffron.Bridge.Protocol"]
        AD["Saffron.Providers.ClaudeCode"] --> Core
        PL["Saffron.Platform.Linux: SO_PEERCRED, /proc, kill(-pgid), GNotification"] --> Core
    end
    subgraph Sock["$XDG_RUNTIME_DIR/saffron (0700, owner U)"]
        S(["hub.sock (0600)"])
    end
    subgraph Session["CLI session (setsid; pgid = sid = CLI pid)"]
        CLI["claude (pinned)"] --> BR["saffron-bridge serve"]
        CLI --> BW["bwrap sandbox"] --> CMD["agent command"]
    end
    Core -- listens --> S
    BR -- connects --> S
    AD -- "stdin/stdout/stderr" --> CLI
```

- **`src/Saffron.Bridge`**: a console project, `PublishAot=true`, `InvariantGlobalization=true`,
  `AssemblyName=saffron-bridge`, references `Saffron.Bridge.Protocol` only. No `Microsoft.Extensions`
  hosting, no logging package. It never writes a file.
- **`src/Saffron.Bridge.Protocol`**: the frame records and their source-generated
  `JsonSerializerContext`, the frame reader and writer. AOT and trimming clean.
- **The hub**: `src/Saffron.Core/Bridge/` (`BridgeHub.cs`, `BridgeRun.cs`, `HubEndpoint.cs`). Platform
  facts it needs (peer credentials, process facts) come through two interfaces in Core (section 2.4),
  implemented in `Saffron.Platform.Linux`.
- **What is vendor-specific stays in the adapter.** The bridge forwards a `tools/call`'s `arguments`
  to the hub as raw JSON and returns the hub's text as the tool's result. It knows MCP, not Claude
  Code. The adapter parses `{tool_name, input, tool_use_id}` and writes `{"behavior": …}`
  (`src/Saffron.Providers.ClaudeCode/Bridge/PermissionTool.cs`). The same bridge proxies other tools in
  slice 6.

### 2.2 How the bridge is built, found and pinned

- **Build.** The Linux head (`src/Saffron.App.Linux`) gets an MSBuild target that runs before it
  compiles: `dotnet publish src/Saffron.Bridge -c $(Configuration) -r $(RuntimeIdentifier)` (AOT) into
  `obj/bridge/`, copies `saffron-bridge` next to the app's own executable, and writes
  `obj/BridgeImage.g.cs` with `public const string Sha256 = "<hex>";` from the published file. The
  head passes it to Core as `BridgeOptions(ExecutablePath, Sha256)`. AOT in every configuration,
  Debug included (D-2): a framework-dependent bridge would be an apphost plus a DLL, and the digest
  of the running image (below) would not cover the DLL. Windows and Mac Catalyst heads do not build
  it until slice 9; there the hub refuses every connection (section 2.4).
- **Found.** Only the path in `BridgeOptions`, an absolute path the head computed from
  `AppContext.BaseDirectory`. Never PATH.
- **Pinned three times.** (1) Before every spawn the adapter hashes the file at that path (about 3
  MB, a few milliseconds) and refuses on a mismatch (`bridge_changed`, `RuntimeNotTrusted`, no process
  started). (2) At connect the hub hashes `/proc/<peer pid>/exe`, which is the image the kernel is
  running, not whatever the path names now; a running executable cannot be rewritten in place
  (`ETXTBSY`). (3) The hub reads `/proc/<peer pid>/maps` and requires every mapped file to be the
  bridge image itself or a root-owned file (the C library and the loader), so a genuine bridge
  started with `LD_PRELOAD` of a user-owned library is refused. **Unverified** what an AOT bridge
  maps on the owner's machine (V2b-13).
- **What a substituted bridge could do, and why it is caught.** The CLI trusts whatever answers its
  permission tool. A bridge replaced by something that answers "allow" without calling the hub never
  claims the run, so the adapter's `init` check (section 3.4) fails the turn before the model runs:
  no tool call can come before `init`, which is written after the CLI has waited for its MCP servers
  (docs, cli-reference `--mcp-config`: "waits for still-pending servers to connect before running the
  first turn"). One that starts the real bridge as its child fails the parent check. One that
  `exec`s the real bridge becomes it. What is left is a race between check (1) and the CLI's own
  start of the bridge, by a process that can write the app's folder: commands run in the CLI's
  sandbox, which hides the home folder except the working folder (writable) and binds `/tmp`,
  `/var`, `/opt`, `/run`, `/mnt` writable (V2b-10, read from the options; Y-7). Recorded as R-028.

### 2.3 The MCP subset the bridge speaks (stdio, newline-delimited JSON-RPC 2.0)

Hand-written, about 300 lines, source-generated JSON (D-3). S3 used the official C# SDK
(`ModelContextProtocol` 2.4.0 with `Microsoft.Extensions.Hosting`); for one tool that is two packages
and a host whose AOT cleanliness I could not check, and the bridge's only job is to forward bytes.

| Message | From | The bridge |
|---|---|---|
| `server/discover` (Y-2) | CLI | `{supportedVersions: ["2026-07-28"], capabilities: {tools: {}}, resultType: "complete", _meta: {"io.modelcontextprotocol/serverInfo": {name: "saffron-bridge", version}}}`, the shape recorded in `bash-mcp-exchange.jsonl`. CLI 2.1.332 sends this and never `initialize`; the protocol version and client info ride in every request's `_meta` |
| `initialize` | CLI | Kept for a CLI that still sends it. Answers with the client's `protocolVersion` when it is in `SupportedVersions` (`2026-07-28` and the two before it, from S3's recording; V2b-1 records the request), else the newest it knows; `capabilities: {tools: {}}`; `serverInfo: {name: "saffron-bridge", version}` |
| `notifications/initialized` | CLI | Nothing |
| `tools/list` | CLI | One tool, `approve`, input schema `{tool_name: string, input: object, tool_use_id: string}` as S3 |
| `tools/call` `approve` | CLI | Sends `call {id, arguments}` to the hub; while it waits, `notifications/progress` against the request's `_meta.progressToken` every 60 s (S3: held for an hour); returns `{content: [{type: "text", text: <hub's text>}]}`, or a JSON-RPC error when the hub answers with an error or is gone |
| `notifications/cancelled` | CLI | Sends `cancel {id}` to the hub; drops the call (S3: an interrupt cancels a pending call) |
| `ping` | CLI | `{}` |
| anything else | CLI | JSON-RPC error `-32601` |

Standard error carries at most one short code per failure (`hub_unreachable`, `hub_refused`,
`hub_lost`, `frame_too_large`), never a capability, path, tool name or input. The CLI may copy a
server's standard error into its own debug log; nothing in it is content.

### 2.4 The hub

**Endpoint.** One per app instance (the data-folder lock already makes the instance single,
`src/Saffron.Core/Hosting/DataFolderLock.cs`). Linux and macOS: a Unix domain socket at
`$XDG_RUNTIME_DIR/saffron/hub.sock` when `XDG_RUNTIME_DIR` is set, is a folder owned by the user and
not group- or other-accessible; otherwise `<data>/run/hub.sock`. (As built after the review, fixes E and X2b-I7: the
runtime-folder socket is `hub-<first 8 hex of the SHA-256 of the data folder's path>.sock`, so two Saffrons on two data
folders get two sockets; and the runtime folder is used only when the path fits `sun_path`.) The folder is created 0700 through
`PrivateFiles`; the socket is bound with the process umask set to 077 for the call and then chmod
0600. A path longer than the 107 bytes `sun_path` holds refuses (`hub_path_too_long`) and every turn
then fails closed. A stale `hub.sock` is removed at start only if `lstat` says it is a socket owned
by the user. Windows (slice 9): a named pipe `\\.\pipe\saffron-<user SID>-hub` created with
`NamedPipeServerStreamAcl.Create`, an ACL granting the current user only, and
`PipeOptions.CurrentUserOnly`; until then the Windows hub is `UnavailableBridgeHub`, which refuses,
and turns there already fail closed (2a's file identity). `XDG_RUNTIME_DIR` is captured by the head at
start-up with the other pass-through names; Core never reads the environment (the overlay's rule).

**Per run.** `IBridgeHub.Open(RunId, IBridgeHandler) → BridgeRun` makes a fresh capability: 32 bytes
from `RandomNumberGenerator`, base64url, held in a `byte[]` that `BridgeRun.Dispose` zeroes. The
adapter puts the endpoint and the capability in the CLI's environment
(`SAFFRON_BRIDGE_ENDPOINT`, `SAFFRON_BRIDGE_CAPABILITY`), from which the CLI passes them to the
bridge (**unverified**, V2b-7; fallback below). Neither is ever an argument, a file, or logged.

**Accepting a connection.** In order; the first failure closes the connection, logs the code (1052)
and decides nothing (AC-7):

| # | Check | Code |
|---|---|---|
| 1 | Peer credentials (`SO_PEERCRED` on Linux, through `IPeerCredentialReader`): the peer's uid is the app's effective uid | `peer_user` |
| 2 | A `hello {v, capability}` frame within 5 s, at most 1 KiB | `hello_timeout`, `protocol` |
| 3 | `v` is 1 | `protocol_version` |
| 4 | The capability matches an open run, compared with `CryptographicOperations.FixedTimeEquals` against every open run's value (the comparison count does not depend on which matches) | `capability` |
| 5 | That run has not been claimed | `already_claimed` |
| 6 | The peer's parent pid (`IProcessInspector.Read(pid).ParentPid`) is the run's CLI pid, which the adapter set with `BridgeRun.ExpectParent(pid)` after the spawn | `peer_parent` |
| 7 | SHA-256 of `/proc/<pid>/exe` equals `BridgeOptions.Sha256`, and every file in `/proc/<pid>/maps` is that image or root-owned | `peer_image` |

As built after the review (review fixes C): checks 6 and 7 run before check 5, so only a verified second bridge for a
claimed run raises Lost (Y-4); a process that merely holds the spent capability is refused `peer_parent` or `peer_image`
and the run goes on.

Then the run is **claimed**: `welcome {v: 1}` is sent, `BridgeRun.Claimed` completes, and the
capability stops matching anything (a later connection with it gets `already_claimed`). The window
in which a leaked capability is worth anything is from the spawn to the claim, before the model has
run; after that, any agent command that reads it from its environment (V2b-7 records whether it can)
holds a spent value.

**Revoked** when the adapter disposes `BridgeRun` at the turn's end (success, failure, stop): the
connection is closed, any call still waiting is answered with an error, and the capability is
zeroed.

**Framing.** A 4-byte big-endian length then that many bytes of UTF-8 JSON, one frame per message.
Most 16 MiB (a Write's content rides in its permission request); a bigger frame closes the connection
(`frame_too_large`) and the run fails closed. Frames: `hello`, `welcome`, `call {id, arguments}`,
`cancel {id}`, `answer {id, text}`, `answer {id, error}`. One connection per run; calls on it are
handled concurrently (the CLI may ask about parallel calls, V2b-16).

**A second bridge (Y-4).** The CLI restarts a stdio server that died and sends the next call to the new
one (V2b-6 (c)). The new bridge's `hello` for the claimed run is refused `already_claimed`, so it answers
every call with an error; the hub reports the run's first connection lost, and the adapter fails the turn
`bridge_lost` (1053) at once rather than letting later calls error one by one.

**When the app is gone** (the bridge's connection returns end of stream, or `connect` fails):

- Every call waiting and every later call is answered with a JSON-RPC error. The CLI treats a
  permission tool that does not return `{behavior: …}` as not allowed (S3: a garbage answer was "Not
  run"); **unverified** for an error (V2b-6).
- If the bridge's process group is its session (`getpgrp() == getsid(0)`, which holds when the CLI
  is the session leader and started the bridge in its own group, V2b-8), the bridge sends `SIGKILL`
  to its group (`kill(0, SIGKILL)`): the CLI and every command in its group go with it (the
  watchdog of section 7.3). It does this only when its standard input is still open, so a normal
  end, where the CLI exits first, is untouched.

**Fallback if V2b-7 shows the CLI does not pass its environment to an MCP server.** The `--mcp-config`
entry gets `"env": {"SAFFRON_BRIDGE_ENDPOINT": "${SAFFRON_BRIDGE_ENDPOINT}", "SAFFRON_BRIDGE_CAPABILITY":
"${SAFFRON_BRIDGE_CAPABILITY}"}` if the CLI expands variables in a `--mcp-config` string (V2b-7 checks;
nothing secret is then on the command line, only the names). If neither works: a one-shot file
`<socket folder>/runs/<runId>` (0600, in the 0700 folder), named by a non-secret argument, which the
bridge reads and unlinks; the hub refuses a claim if the file still exists. Stop and report before
building on the fallback.

### 2.5 Interfaces in Core for the platform facts

```csharp
namespace Saffron.Core.Diagnostics;

public sealed record PeerCredential(int Pid, uint UserId, uint GroupId);
public interface IPeerCredentialReader { PeerCredential? Read(System.Net.Sockets.Socket connected); }

/// <param name="StartTicks">Field 22 of /proc/pid/stat: with the boot id, names one process for ever.</param>
public sealed record ProcessFacts(int Pid, int ParentPid, int GroupId, int SessionId, uint UserId, ulong StartTicks);

public interface IProcessInspector
{
    bool IsSupported { get; }
    string? BootId { get; }
    ProcessFacts? Read(int pid);
    /// <summary>The running image (/proc/pid/exe), for hashing. Null when it cannot be opened.</summary>
    Stream? OpenImage(int pid);
    /// <summary>Every file the process maps; null when it cannot be read (the check then refuses).</summary>
    IReadOnlyList<string>? MappedFiles(int pid);
    IReadOnlyList<int> InSession(int sessionId, uint userId);
    /// <summary>SIGKILL to every process in the group. Harmless when it is empty.</summary>
    void KillGroup(int groupId);
}
```

Linux: `src/Saffron.Platform.Linux/Processes/ProcFsProcessInspector.cs` (reads `/proc`, `kill(2)` by
`[LibraryImport("libc")]`) and `src/Saffron.Platform.Linux/Bridge/SoPeerCredReader.cs`
(`Socket.GetRawSocketOption(SOL_SOCKET=1, SO_PEERCRED=17)`, 12 bytes). Windows and macOS:
`UnavailableProcessInspector` and `UnavailablePeerCredentialReader` in `Saffron.Platform`; every
check fails closed. Registered by the heads.

### 2.6 Dependencies and lockfiles

No NuGet package is added. Two things change what restore fetches, both from the existing
`nuget.config` source:

- `Saffron.Bridge` sets `PublishAot=true` with `RuntimeIdentifiers` `linux-x64;linux-arm64`, so its
  `packages.lock.json` records the ILCompiler packs (`Microsoft.DotNet.ILCompiler` and
  `runtime.linux-<arch>.Microsoft.DotNet.ILCompiler`) for the SDK's version. They are Microsoft SDK
  packs, but they are downloaded packages: named here so review sees them. `dotnet restore
  --locked-mode` covers them because the RIDs are in the project.
- Native AOT on Linux needs `clang` (or `gcc`, which the ILCompiler falls back to on its own, Y-6) and
  `zlib` development headers on every dev machine and CI image (.NET docs, Native AOT prerequisites;
  V2b-13). New entry for `docs/ci.md` and the "Not set up yet" list.

## 3. The 2b spawn contract

Replaces [ADR 0020](../decisions/0020-slice-2a-spawn-contract-pin-and-preflight.md)'s interim
contract (its points 1 to 3) and brings back the shape of 0006's S3 amendment. `SpawnContract.Version`
goes from 4 (`src/Saffron.Providers.ClaudeCode/SpawnContract.cs:24`) to **5**, so every pin's preflight
runs again.

### 3.1 Environment

Slice 1's (`SpawnContract.cs:33-105`), unchanged, plus two names the adapter sets per run:
`SAFFRON_BRIDGE_ENDPOINT` (the socket path; not secret) and `SAFFRON_BRIDGE_CAPABILITY` (secret,
spent at claim). The token variable is still only on a real turn. The scrub stays
(`CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1`): with it the CLI forces the mode to `default` (V-2), which is
the mode in which prompts reach a prompt tool, and on Linux it makes **every command run sandboxed**
(docs, sandboxing: "In a Linux session where it's set, every command runs sandboxed, shell-mode
commands included"; **unverified** on 2.1.332, V2b-10).

### 3.2 Arguments

```
<pinned target> -p --verbose
  --input-format stream-json --output-format stream-json --include-partial-messages
  --setting-sources ""
  --strict-mcp-config
  --mcp-config <inline JSON below>                         (new)
  --disable-slash-commands
  --tools "Read,Grep,Glob,Edit,Write,Bash"                 (Bash added)
  --permission-prompt-tool mcp__saffron-bridge__approve    (new; replaces --permission-prompts none)
  --settings <the policy below, inline>
  --model <alias>
  --session-id <uuid> | --resume <handle>
```

```json
{"mcpServers":{"saffron-bridge":{"type":"stdio","command":"<BridgeOptions.ExecutablePath>","args":["serve","--progress-seconds","60"],"timeout":2147483647}}}
```

- `--permission-prompts none` goes: it denies anything that would prompt instead of asking the
  tool (docs, cli-reference). Its default, `host`, "sends them to the Agent SDK host or the
  `--permission-prompt-tool` tool". Whether to pass `host` explicitly is V2b-15; the design passes
  nothing and the adapter fails the turn (`stream_unexpected_control`) on any `control_request` from
  the CLI asking the host, so a CLI that chose the host over the tool cannot slip through.
- The server's `timeout` is the largest the field takes (S3 used 7,200,000 and it lifted the 30-minute
  limit; V2b-4 checks 2,147,483,647 is accepted). With the 60-second progress notifications it is the
  second of S3's two fixes; together they are what "no timeout" can be with this CLI (section 5.4).
- `--tools` is the six built-in tools; whether `init.tools` also lists `mcp__saffron-bridge__approve` is
  V2b-1.

### 3.3 The policy

```json
{"permissions":{
   "ask":["Read","Grep","Glob","Edit","Write","Bash"],
   "deny":["WebFetch","WebSearch","NotebookEdit","Agent","Task","Skill",
           "mcp__saffron-bridge__approve",
           "Edit(./<name>)" … one per placeholder and version-manager file, as 2a …,
           "Edit(./.claude/**)","Edit(./node_modules/**)"],
   "blockReadsOutsideWorkingDirectories":true,
   "blockWritesOutsideWorkingDirectories":true},
 "sandbox":{"enabled":true,"failIfUnavailable":true,
            "allowUnsandboxedCommands":false,"autoAllowBashIfSandboxed":false,
            "filesystem":{"denyRead":["<data folder>","~/.claude"],"allowRead":["<working folder>"]}},
 "disableAllHooks":true}
```

| Layer | Why | Evidence |
|---|---|---|
| `ask` for all six tools (O-1) | Every call reaches the prompt tool before it runs, read-only commands and in-folder reads included; "ask" is evaluated before "allow" | S3 `b-gate-ask-rule` (no scrub); docs (permissions: "deny, then ask, then allow"). **Unverified** under the scrub, V2b-2 |
| 2a's `allow: Edit(*), Write(*)` removed | With `ask` for both they would never apply; leaving them would only matter if `ask` stopped working, and then they would let edits through unasked | O-1 |
| `deny` list | As 2a, minus Bash, plus the bridge's own tool so the model cannot call it (it would only reach the hub's fixed deny, section 4.2). **Unverified** that the deny leaves the tool usable as the prompt tool, V2b-14; if it does not, the entry is dropped and the hub's fixed rule is the only lock | V-13, V-15; V2b-14 |
| Placeholder deny rules | Unchanged (infosec F1, C2) | V-15 |
| `block…OutsideWorkingDirectories` | Unchanged: the CLI refuses an out-of-folder path before it would ask | V-4 |
| `sandbox.enabled`, `failIfUnavailable` | The scrub turns the sandbox on for every command on Linux; naming it makes the CLI exit, rather than run unsandboxed, if bubblewrap is missing | docs (sandboxing, settings). V2b-10 |
| `allowUnsandboxedCommands: false` | "Claude Code ignores the `dangerouslyDisableSandbox` parameter" (docs). The hub also refuses a call that sets it (section 4.2): R-014's "refuses `dangerouslyDisableSandbox`" | docs; V2b-10 |
| `autoAllowBashIfSandboxed: false` | Auto-allow would approve sandboxed commands with no prompt, and "a bare `Bash` ask rule is skipped for sandboxed commands" under it (docs) | docs; V2b-2 |
| `filesystem.denyRead` / `allowRead` (O-6) | A command cannot read the Saffron database, blobs, logs, other threads' folders or the CLI's per-thread config folders, nor the user's own `~/.claude` (R-014's login file); the thread's folder stays readable. Paths are absolute, built per spawn | docs (sandboxing: "Read restrictions are adjusted with `filesystem.denyRead`, `allowRead`"). **Unverified** that `allowRead` carves out of a denied parent, V2b-10; fallback: deny the named children of the data folder one by one and accept that a command can list other Scratchpad folders (R-031) |
| No `network` keys | The sandbox's default: "No direct route… `allowedDomains`, which starts empty" (docs). Commands get no network in 2b (O-3) | V2b-10 |
| `disableAllHooks` | Unchanged | V-13 |

**What the sandbox is, as read (V2b-10, Y-7).** `/` read-only; the home folder a tmpfs except the
working folder (writable) and a few read-only binds, so the data folder and `~/.claude` are hidden
without `denyRead` (kept as a guard if the CLI changes its default); writable: `/tmp`, `/var`, `/opt`,
`/run`, `/mnt`, `/root`, `/home` (Unix permissions still apply), so `/tmp` and `/var/tmp` are shared by
every thread's commands and the rest of the user's session (R-017, R-031). On a session's first Bash
call the CLI runs `bash -c -l` **outside the sandbox** to snapshot `~/.bashrc`, which every command
then sources (R-014). All read from the options the CLI passed; measured once Y-1 is fixed.

**When the sandbox cannot start a command (Y-1).** On Ubuntu with the AppArmor user-namespace
restriction, every command fails in the CLI's `apply-seccomp` helper before it starts, while `init`
still says `sandbox_enabled: true`. The adapter ends the turn `RuntimeIncompatible`
(`sandbox_unavailable`) on a Bash `tool_result` whose content starts `Exit code 1\napply-seccomp:`, and
the failure card points at the one-time machine fix (`docs/ci.md`), instead of letting the agent retry.
The fix needs root and is the owner's; Saffron neither needs root nor changes a system setting.

The policy is no longer one constant: the data, working and home paths are in it. It is built by
`SpawnContract.Policy(PolicyPaths)` with `Utf8JsonWriter`, and the arguments test compares it byte for
byte against a fixed expected string for fixed paths.

### 3.4 What `init` must say

Slice 1's and 2a's checks stay, with these changes (`InitVerifier`; `InitLine` gains
`IReadOnlyList<McpServer>? McpServers` with name and status, where today it is a count,
`src/Saffron.Providers.ClaudeCode/StreamLines.cs:18`):

| Field | Must be | Code |
|---|---|---|
| `mcp_servers` | exactly one entry, `name: "saffron-bridge"`, `status: "connected"` (was: empty) | `init_mcp_servers` |
| `tools` | exactly the six, plus `mcp__saffron-bridge__approve` only if V2b-1 shows it is listed and V2b-14 shows the deny cannot hide it | `init_tools` |
| `permissionMode` | `default` | `init_permission_mode` |
| `sandbox_enabled` | `true` (read today but not checked, `StreamLines.cs:144`) | `init_sandbox` |
| the hub | `BridgeRun.Claimed` completed with a verified peer by the time `init` is read; the adapter waits for it up to the connect timeout | `bridge_unverified` |

A mismatch kills the tree at once (no interrupt), as 2a.

### 3.5 Before and after the spawn

In `Launch` (`src/Saffron.Providers.ClaudeCode/ClaudeCodeProvider.cs:490`), in this order:

1. 2a's checks: the pin's identity (`CheckRuntime`), placeholders, managed settings.
2. The bridge file's digest (section 2.2), `bridge_changed`.
3. `IBridgeHub.Open` (through `ITurnHost.OpenBridge`, section 8.2).
4. Spawn with `StartDetached = true` and `KillOnParentExit = true` (section 7).
5. `host.NoteProcessAsync(pid, session, start ticks)`: Core records it, flushed, before anything
   else (section 7.4).
6. `BridgeRun.ExpectParent(pid)`.
7. **R-024**: SHA-256 of `IProcessInspector.OpenImage(pid)` must equal `pin.Sha256`, or the tree is
   killed and the turn ends `RuntimeNotTrusted` (`runtime_changed`). This is the running image, so
   the 2a gap between the check and the `execve` is closed for everything after this point. The user
   message is written only after it passes. What it does not cover: the token is in the process's
   environment from the `execve`, so a binary swapped in that gap holds the token for the length of
   the hash before it is killed (R-024, residual).
8. Write the user message (`ClaudeCodeProvider.cs:213` today).

### 3.6 The preflight

Unchanged in shape (feature 0002, section 2.5) and now exercises the bridge: the same contract with
no token, a hub run opened for it, and two more checks: the bridge claimed with a verified peer
(`preflight_bridge`), and `mcp_servers` as above. No tool can be called without a token, so the
permission path itself is not exercised (R-023 residual, unchanged). The step 8 file list may change
with the sandbox keys; V2b-17 records it.

### 3.7 `TurnRequest` and the granted set

`ScratchpadPolicy.Tools` (`src/Saffron.Core/Providers/ScratchpadPolicy.cs:9`) gains `Bash`.
`SpawnContract.IsSupportedToolSet` accepts the empty set or exactly the six; any other set still
throws before anything starts (2a AC-9). The preflight runs with the six. `ToolEffect.Runs` for Bash
(`ScratchpadToolPolicy.Effect`, line 182) maps to `ToolKind.Command`.

## 4. The permission engine

### 4.1 Where it sits

`src/Saffron.Core/Permissions/`: `PermissionEngine.cs` (evaluation), `CommandRules.cs` (the matcher
and the offer), `PermissionRuleStore` access through `IThreadStore`. `ThreadEngine` implements the new
`ITurnHost.RequestPermissionAsync` (`src/Saffron.Core/Providers/ProviderContracts.cs:133`) and calls
the engine under the thread's lock.

```csharp
namespace Saffron.Core.Providers;

/// <param name="Command">For a tool whose effect is Runs: the command text exactly as the runtime gave it; else null.</param>
/// <param name="Reason">The agent's own explanation (for Bash, its <c>description</c>), shown on the card; may be null.</param>
public sealed record PermissionRequest(
    string CallId, string Tool, ToolEffect Effect, string Target, string InputJson, ToolVerdict Verdict,
    string? Command, string? Reason, PermissionFlags Flags);

[Flags] public enum PermissionFlags { None = 0, UnsandboxedRequested = 1, Background = 2 }

public abstract record PermissionDecision;
public sealed record PermissionAllowed : PermissionDecision;
/// <param name="Message">What the agent is told. Plain English from Core; the adapter wraps it.</param>
public sealed record PermissionDenied(string Message) : PermissionDecision;

// ITurnHost gains:
//   ValueTask<PermissionDecision> RequestPermissionAsync(PermissionRequest request, CancellationToken cancellationToken);
//   BridgeRun OpenBridge(RunId run, IBridgeHandler handler);
//   ValueTask NoteProcessAsync(ProcessMark mark, CancellationToken cancellationToken);
//   ValueTask ForgetProcessAsync(RunId run, CancellationToken cancellationToken);
```

The adapter fills `Verdict` with 2a's `ScratchpadToolPolicy.Verdict` (lines 38-78), so the same code
that was the tripwire now decides before the call runs. For Bash the verdict is `Allowed` (it has no
path); the flags come from the input's `dangerouslyDisableSandbox` and `run_in_background` (a field
present and `true`; any other type for either field is treated as set).

### 4.2 Evaluation order

```mermaid
flowchart TD
    R[PermissionRequest] --> S{"tool_call for this CallId saved?"}
    S -- no --> W["save tool_call (flushed below)"] --> F1
    S -- yes --> F1{"tool granted to the turn and not a bridge tool?"}
    F1 -- no --> D1["deny: fixed:not_granted"]
    F1 -- yes --> F2{"Verdict = Allowed?"}
    F2 -- no --> D2["deny: fixed:outside_folder / fixed:protected"]
    F2 -- yes --> F3{"UnsandboxedRequested?"}
    F3 -- yes --> D3["deny: fixed:unsandboxed"]
    F3 -- no --> F4{"Background?"}
    F4 -- yes --> D4["deny: fixed:background (O-5)"]
    F4 -- no --> F5{"Effect Reads or Writes?"}
    F5 -- yes --> A1["allow: fixed:folder"]
    F5 -- no --> F6{"Effect Runs?"}
    F6 -- no --> D5["deny: fixed:not_granted"]
    F6 -- yes --> T{"a thread rule matches Command?"}
    T -- yes --> A2["allow: thread rule id"]
    T -- no --> U["ask the user: rule ask:every_command"]
```

Every branch ends in a `decision` event written **in the same flushed transaction as the
`tool_call`** when the call is new (section 5.1). Fixed-rule deny messages to the agent (Core's
`PermissionMessages`, one constant each):

| Rule | Message |
|---|---|
| `fixed:not_granted` | "This tool is not available in this thread." |
| `fixed:outside_folder` | "That path is outside this thread's folder." |
| `fixed:protected` | "That file is kept by the tool runtime and cannot be changed." |
| `fixed:unsandboxed` | "Commands cannot run outside the sandbox in this thread." |
| `fixed:background` | "Background commands are not available in this thread. Run it in the foreground." |
| user deny | "The user denied this." and, when a note was typed, " Their note: " + the note |

### 4.3 What Always allow stores, and how a command matches (O-2)

**Rewritten in the second review round (2026-12-01; decision taken on the owner's behalf, pending review).** The first
design stored a prefix of words and matched it on "plain" commands, with denylists of program names that could not
have one. Review found it stretched three times: bash builtins that evaluate quoted text (`test -v 'a[$(cmd)]'`,
`printf -v`, `declare`, `read`, `let`, `trap`); one-word rules that then matched any arguments (`yarn node -e …`,
`npm exec`, `go run`), and "known subcommands" whose options name a command (`go build -toolexec`, `go vet -vettool=`,
`go test -exec`, `npm install --script-shell`, `cargo build --config …runner=`, `dotnet build -p:PreBuildEvent=`); and
names the lists missed (`vim.tiny -es -c '!cmd'`, `vimdiff`, `vim.basic`, `rvim`, `gvim`, `editor`, `sensible-editor`,
`wget --use-askpass`, `run-parts`, versioned names). So in 2b:

- **Always allow stores the exact command only**: `{tool: "Bash", kind: exact, text: "<the command, byte for byte>"}`.
  It matches only the identical string, ordinally. Saffron's own matcher decides; the rules are never passed to the
  CLI (every Bash call reaches the hub through the `ask` rule).
- **It is offered only for a plain command**, one whose text is all it does:
  1. Not blank; no control character but a tab (U+0000 to U+001F, U+007F to U+009F, U+2028, U+2029, the
     bidirectional controls U+202A to U+202E and U+2066 to U+2069, U+200B to U+200F, U+061C, U+FEFF). A newline is a
     second command.
  2. No `$` or backtick anywhere, single quotes included (a builtin may evaluate quoted text).
  3. Outside quotes none of `;` `&` `|` `<` `>` `(` `)` `\` `{` `}` `[` `]` `*` `?` `~` `!` `#`; inside double quotes
     none of `\` `!`; every quote closed. So compounds, pipes, redirects, globs, brace and tilde expansion and
     comments are not plain.
- **A command that is not plain gets no Always allow** (Allow once and Deny only): text with an expansion or a glob
  can do something different each time it runs, so its exact text does not name one action.
- **Prefix rules are deferred** until a positive allowlist of safe forms is designed (a later slice). A prefix rule
  can only exist in a database written before this change (the `permission_rule.match_kind` column keeps `prefix`;
  migration `0003_permissions.sql` is unchanged, as applied scripts are never edited); it is read and never matches.
- **What it does not cover (R-030):** an exact command that runs files the agent can edit (`npm test` runs
  `package.json` scripts, `make` a `Makefile`, `./build.sh` itself). The button names exactly what is stored, rules are
  per thread, and the sandbox bounds what that code can reach.
- **The shell** (A5 of the first round, kept): CLI 2.1.332 runs each command as `/bin/bash -c` (through `apply-seccomp`
  inside `bwrap`, after sourcing its `snapshot-bash-*.sh`), traced with `strace -f -e execve` on 2026-12-01, whatever
  the user's login shell (here `fish`). The plain check is written against bash.

**What the card offers** (`CommandRules.Offer`):

| The command | Always allow stores | Button |
|---|---|---|
| Plain | the exact text | Always allow this exact command in this thread (DQ-37) |
| Not plain | nothing | Not drawn: Allow once and Deny only |

### 4.4 The catching rule

The card names the rule that caught the call. In 2b there is one: `ask:every_command`, drawn as
"Every command asks first in this thread." (DQ-36). A thread rule that matched is named in the
decision event, not on a card (it did not ask).

### 4.5 The tripwire now

2a's tripwire (`ClaudeCodeProvider.cs:324-363`) stays as the backstop, with one new rule: the adapter
keeps the set of call ids the hub answered `allow`; a `tool_result` that is not an error for a call
not in that set is a breach (`policy_breach`, verdict logged as `Undecided`): the CLI ran a call
without asking. A call the hub denied that succeeded is a breach too. An error result for a call the
hub never saw is `Denied` as in 2a (the CLI refused it itself: a block key or a deny rule). The 2a
listing check (F4) stays.

## 5. Durable before it runs, and the events

### 5.1 The order of writes

The CLI calls the prompt tool before it runs the call, and the hub cannot answer before Core has
written. So, for every call that reaches the hub (with O-1, every call that runs):

1. `RequestPermissionAsync` takes the thread's lock. If no `tool_call` exists for the call id (the
   `assistant` line may not have arrived yet: the stream and the bridge are two channels, V2b-18),
   it builds one from the request exactly as 2a's `OpenToolCallAsync` does
   (`src/Saffron.Core/Threads/ThreadEngine.cs:964-982`), blob included.
2. A decision by rule: `tool_call` (if new) and `decision` in one write, **flushed**, then the answer.
3. Asking: `tool_call` (if new), `request` and `state_changed` (working to `needs_you`, reason
   `approval`) in one flushed write; the card is posted; the user answers; `decision`,
   `permission_rule` (Always allow) and `state_changed` (back to working) in one flushed write; then
   the answer.
4. When the stream's `ToolCallStarted` arrives for a call id that already has its row, Core does
   nothing (no second row, no second event). When it arrives first, it is written on arrival as in 2a
   and step 1 finds it.

So **a `tool_call` and its `decision` are durable before any call is allowed to run** (ADR 0011's rule,
restored; R-025). 2a's arrival-time path stays only for calls the CLI refuses on its own (they never
reach the hub) and for the ordering case in step 4. What this does not change: V-9's finding that the
CLI writes a finished call to its own transcript late. After a kill, resume can still repeat the last
call; it now asks again (a new request, with Saffron's earlier rows showing it already ran once),
unless a thread rule allows it (R-025, residual).

### 5.2 Event kinds and payloads

ADR 0011 names `request` and `decision`. Source-generated JSON records in `EventPayloads.cs`, snake
case. Both use `ref_seq` for the `tool_call`'s seq (`0002_tool_events.sql`).

| Kind | Payload | Written |
|---|---|---|
| `request` | `call_id`, `reason` (`approval`), `rule` (`ask:every_command`), `offer` (`prefix`, `exact`, `none`), `offer_words` (the prefix words, or null) | Only when the user is asked; flushed |
| `decision` | `call_id`, `request_seq` (or null), `outcome` (`allow`, `deny`), `by` (`fixed`, `thread_rule`, `user`, `stopped`, `expired`, `app_closed`), `rule` (a fixed rule code or a thread rule id, or null), `scope` (`once`, `always`, or null), `note_chars`, `note` (the user's deny note, or null) | Every hub answer; flushed |
| `tool_result` | unchanged; `tail` now also set for a succeeded command (section 6.4) | as 2a |

The command text is not repeated in either: it is in the `tool_call`'s input. The note is the user's
own words (confidential, like a message).

**Event log panel** (feature 0002, section 4.5 rule: never content): `request`: `tool`, `rule`,
`offer`. `decision`: `outcome`, `by`, `scope`, `note_chars`. Never a command, note, input or word.

### 5.3 Migration `0003_permissions.sql`

```mermaid
erDiagram
    THREAD ||--o{ PERMISSION_RULE : grants
    THREAD ||--o{ EVENT : logs
    EVENT ||--o| EVENT : "decision and request name their tool_call (ref_seq)"
    PERMISSION_RULE {
        text id PK
        text thread_id FK
        text tool
        text match_kind "prefix or exact"
        text words_json
        text exact_text
        int created_at
        int decision_seq
    }
    LIVE_PROCESS {
        text run_id PK
        text thread_id
        int pid
        int session_id
        int start_ticks
        text boot_id
        int recorded_at
    }
```

```sql
-- Slice 2b (feature 0003, section 5.3). An applied script is never edited.
CREATE TABLE permission_rule (
    id           TEXT    PRIMARY KEY,
    thread_id    TEXT    NOT NULL REFERENCES thread(id) ON DELETE CASCADE,
    tool         TEXT    NOT NULL,
    match_kind   TEXT    NOT NULL CHECK (match_kind IN ('prefix','exact')),
    words_json   TEXT,
    exact_text   TEXT,
    created_at   INTEGER NOT NULL,
    decision_seq INTEGER NOT NULL,
    CHECK ((match_kind = 'prefix' AND words_json IS NOT NULL AND exact_text IS NULL)
        OR (match_kind = 'exact'  AND exact_text IS NOT NULL AND words_json IS NULL))
) STRICT;
CREATE INDEX permission_rule_by_thread ON permission_rule (thread_id);

-- A CLI process tree that may outlive the app (section 7.4). No foreign key: a sweep must outlive a deleted thread.
CREATE TABLE live_process (
    run_id      TEXT    PRIMARY KEY,
    thread_id   TEXT    NOT NULL,
    pid         INTEGER NOT NULL,
    session_id  INTEGER NOT NULL,
    start_ticks INTEGER NOT NULL,
    boot_id     TEXT    NOT NULL,
    recorded_at INTEGER NOT NULL
) STRICT;
```

`MigrationScripts.ShippedSha256` gains entry 3 when final. The pre-migration copy is taken as for
`0002`. `IThreadStore` gains `ReadRulesAsync(threadId)`, and write ops `AddPermissionRule`,
`NoteLiveProcess`, `ForgetLiveProcess`; `ReadLiveProcessesAsync()` for the sweep. A thread's rules are
loaded into memory when its first turn starts and are only appended to.

Deleting a thread (feature 0001 section 3.5 and 0002 section 4.6): the rules go by cascade; a
`live_process` row for the thread's run is first used to kill its tree, then removed (row 0 of the
deletion table, before the folders, so no command is still writing into a folder being deleted).

### 5.4 Timers while a request waits

The adapter's deadline (`ClaudeCodeProvider.cs:404-408`) is computed from a small `TurnClock` shared
by the stream loop and the bridge handler, with a signal so a change wakes the wait:

- **A request pending**: no deadline at all. Neither idle nor the tool ceiling runs.
- **A call allowed and running**: `ToolCeiling` (30 minutes) from the moment it was **allowed**, not
  from its `tool_use`.
- **Nothing open**: idle, as before.

Saffron imposes no limit on a waiting request (AC-5). The CLI's own: the bridge's progress
notifications reset its 30-minute idle limit (S3), and the server `timeout` sits at its maximum. If the
CLI still gives up (a ceiling no check found, V2b-4), it sends `notifications/cancelled`; Core records
`decision` `by: expired`, removes the card, and the row shows Denied with "The agent stopped waiting."
The turn carries on, as the CLI does (S3: the call was not run and the turn continued). Nothing is
lost silently: the request, the expiry and the not-run call are all in the log.

## 6. The user's side

### 6.1 States

```mermaid
stateDiagram-v2
    [*] --> Working
    Working --> NeedsYou: request (reason approval)
    NeedsYou --> Working: Allow once / Always allow / Deny
    NeedsYou --> Stopped: Pause (decision by stopped, deny)
    NeedsYou --> Failed: the turn breaks while waiting (decision by stopped)
    NeedsYou --> Failed: app closed or died, at the next start (decision by app_closed)
    NeedsYou --> Working: the CLI gave up waiting (decision by expired; the call is not run)
```

While several requests wait (the model may make parallel calls, V2b-16), they queue oldest first;
the card shows the oldest and "1 more waiting" (DQ-38); the thread stays `needs_you` until the queue
is empty. `needs_you` frees nothing in 2b (the running cap is slice 5).

### 6.2 The approval card (frame `WsApproval.dc.html` lines 94 to 103)

A projection like 2a's failure card, not an item: `ThreadSnapshot.Approval` and `ApprovalChanged`
deltas (section 8.1). Drawn as the last row of the transcript.

- **Box:** 1 px `accent` border, radius 10, padding 14, column gap 10.
- **Header row,** gap 10: the needs-you diamond (7 px, radius 1, rotated 45°, `warn`, margin 0 2 px; the
  existing `StatusMark` kind, `src/Saffron.UI/Controls/StatusMark.cs:62`), then the title, 14 px
  semibold `title-ink`: "The agent wants to run a command" (the frame's "developer" is a workflow step
  name; a Scratchpad thread has none; DQ-35).
- **Command box:** radius 8, `term-bg`, padding 8 by 12, Geist Mono 12.5 `title-ink`, the command
  exactly as given, wrapped, selectable, never truncated. Control and bidirectional characters are
  drawn as `\u{XXXX}` escapes so the card cannot show something other than what runs.
- **Reason:** 14 px, line height 1.6. The agent's `description` when present, then the catching rule's
  sentence. With no description: the rule's sentence alone.
- **Buttons row,** wrap, gap 8, centred: **Allow once** (no border, radius 8, `primary` with
  `primary-fg`, padding 7 by 12, 13 px semibold); **Always allow `<words>` in this thread** (1 px
  `border-color`, radius 8, `surface-raised`, `title-ink`, padding 6 by 12, 13 px weight 500, the
  words in Geist Mono 12), or "Always allow this exact command in this thread", or not drawn (section
  4.3); **Deny** (as Always allow). Then a filler (flex 1, min-width 120) with "The agent is paused",
  12 px `text-secondary`, right-aligned.
- **The tool row** for the call (frame line 92): name `Bash` in `warn`, the command as target, status
  "waiting for you" in `warn`. `ToolCallStatus` gains `WaitingForYou`.
- **Composer** (frame lines 106 to 108): placeholder "Or tell the agent to do it another way". While a
  request waits, Send with text answers **Deny with that text as the note**; Deny with the composer
  empty sends no note; Deny with text in the composer sends it as the note and clears the composer
  (AC-4). Allow once and Always allow leave the composer as it is. Send with an empty composer does
  nothing.
- **Fidelity:** a `waiting-approval` fixture in `Saffron.Contracts.Fakes` (one Read row, the waiting
  Bash row, the card for `npm install --save-dev msw`). Geometry against
  `reference/WsApproval.geometry.json` at 1440 by 900, 1 px, three themes: the boxes of `Allow once`,
  `Always allow npm install in this thread` and `Deny`. Left out by name: the workflow strip, step
  headers, the Changes panel, the `developer` and `Ask before edits` chips, and every position that
  depends on them. The card box has no id: overlay review by eye against `reference/WsApproval.*.png`.

### 6.3 Keyboard and accessibility

- The card is a group named by its title. The command box's name is "Command: " and the command. The
  buttons are named exactly as drawn. A screen reader is told "The agent is waiting for you" once when
  the card appears (`SemanticScreenReader.Announce`).
- Tab order: Allow once, Always allow, Deny, then the composer. Enter and Space press the focused
  button. **The card never takes focus by itself**, so Enter typed into the composer is never an
  Allow; no shortcut answers a request (DQ-43).
- Every button is a `ContentButton` with the placeholder states (DQ-7).

### 6.4 Command output on the row

Command output is stored like 2a's tool output: `tool_result.output` inline up to 8 KiB, a blob above,
4 MiB cap (feature 0002, section 4.3). The row's last lines (DQ-31's minimal state, D-17): **a Command
row shows a tail for every outcome**, the last two non-empty lines of its output, at most 200
characters, under the target in `text-secondary`; File rows keep 2a's rule (tail only when Failed or
Denied). A denied call's tail is "Denied by you", or "Denied: " and the note's first line; a fixed-rule
denial's tail is its message. Nothing new is drawn while a command runs: the CLI gives no output until
the result (S3(g)).

### 6.5 The system notification

`Saffron.Core.Notifications.IUserNotifier` (`NeedsYou(ThreadId, string notificationId)`,
`Withdraw(string notificationId)`), called by `ThreadEngine` when a request is raised and when it is
answered, stopped or expired. Linux: `src/Saffron.Platform.Linux/Notifications/GioNotifications.cs`,
`[LibraryImport("libgio-2.0.so.0")]` on `g_notification_new`, `g_notification_set_body`,
`g_notification_set_default_action_and_target_value` (action `app.open-thread`, the thread id as a
string target), `g_application_send_notification` with the request's id and
`g_application_withdraw_notification`, against the `GApplication` the GTK head already runs. No
package. If the application has no registered id (a dev build with no desktop entry), it logs 2202 and
sends nothing; the in-app diamond and card remain (`scripts/dev/install-desktop-entry.sh` gives a dev
build one). Windows and macOS: `NoUserNotifier` until slice 9.

Content (O-7): title "Saffron", body "A thread is waiting for you." No thread title, command or
tool: notification daemons keep a history and show it on the lock screen. Clicking it brings the
window forward and opens the thread. It is sent whatever window has focus (AC-1) and withdrawn when
answered.

### 6.6 As built (stream C, UI; pending review by Gareth Hughes)

- `ApprovalCardRow` (`src/Saffron.UI/Threads/ApprovalCardRow.cs`) projects `ApprovalCard` as the transcript's last
  row; `ThreadViewModel` adds, moves and removes it on `ThreadReset` and `ApprovalChanged`, keeps it after any item
  that arrives, and routes Send to a Deny while it is pending. It takes one answer (X2b-C5).
- The view is `ApprovalCardView` (`TranscriptRowTemplate.Approval.cs`), sizes from `Metrics.ApprovalCard`, the
  command in the new `Text.CommandBox` style. The buttons' row is a new `WrapRow` layout (flex-wrap, gap 8, centred
  lines, the filler last at least 120 wide). Allow once and Retry from here share one builder; Always allow and Deny
  are a new `ButtonVariant.Raised` (stylesheet class `raised`, the placeholder states of DQ-7).
- `ToolCallRow`: `waiting for you` in `warn`; a Command row's tail is its last two non-empty lines, one per line
  (`TailLines`); a File row keeps 2a's one joined line. The composer's placeholder while a request waits is "Or tell
  the agent to do it another way", with no sentence above it and no Providers button.
- The side panel's diamond and the top bar's "1 needs you" needed no change (`WorkspaceViewModel`, `ShellViewModel`).
- Evidence: `scripts/fidelity/check-geometry.sh` now includes WsApproval (`tests/fidelity/WsApproval.slice2b.json`,
  X2b-C1); `scripts/fidelity/check-slice2b.sh` drives the card over AT-SPI and from the keyboard
  (`drive_slice2b.py`: allow, always, deny-note, enter-empty, queue, exact, no-offer) and captures the four approval
  fixtures in three themes at 2x for the review by eye.

## 7. The process tree (D-12, AC-9)

### 7.1 Starting

.NET 11 gives what 2a lacked (.NET docs, `ProcessStartInfo`):

- `StartDetached = true`: "On Unix, the process is started as a leader of a new session." The CLI's
  pid is then its session id and its process group id. Redirected standard streams are allowed with it.
- `KillOnParentExit = true`: "the operating system automatically terminates the child process when
  the parent process exits, regardless of whether the parent exits gracefully or crashes … On Linux …
  `prctl(PR_SET_PDEATHSIG)`" and on Windows a job object with `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`.
  Supported on Linux, Android and Windows, not macOS.

`ProcessStart` (`src/Saffron.Providers.ClaudeCode/Processes/IProcessLauncher.cs:4`) gains
`bool OwnSession` and `bool KillOnParentExit`; `SystemProcessLauncher` sets both (Linux, Windows) and
refuses to start a turn on a platform where either is unsupported (`process_isolation_unsupported`,
macOS until slice 9). `IChildProcess` gains `int Id`. **Unverified**: that the two combine, and that
`PR_SET_PDEATHSIG` is not tripped when the thread that started the process exits (it fires on the
death of the parent *thread*; V2b-11).

### 7.2 Stopping (Pause, Failed, breach)

`IChildProcess.KillTree()` (`SystemProcessLauncher.cs:94-107`) becomes: `IProcessInspector.KillGroup(pid)`
(`kill(-pid, SIGKILL)`), then, before the CLI is reaped, a walk of the CLI's descendants by parent pid
(as 2a's `Process.Kill(entireProcessTree: true)` does) that kills every session a descendant leads
(`kill(-sid, SIGKILL)`) and the descendant itself, then, after the exit wait, **no descendant may be
left** and `InSession(pid)` must be empty; survivors are killed by pid and counted in the log (4021).
The descendant walk is there because a command is in neither the CLI's group nor its session: the
CLI's per-command `sh` calls `setsid()` and `bwrap` adds `--new-session` (V2b-8, Y-3). The 2a stop sequence (interrupt, 2 s for the result,
close input, 5 s to exit, then the kill; feature 0001 amendment point 6) is unchanged; a pending
request is answered `deny` (`by: stopped`) first, so the CLI is not left waiting on the bridge while
it is asked to interrupt.

**At every turn's end**, completed included, once the CLI has exited, the group is killed too: a
command the agent left running (background is denied, but a command can fork and return) does not
outlive its turn.

### 7.3 When the app dies

Three layers, because no one of them is enough on its own:

1. **`PR_SET_PDEATHSIG`** kills the CLI when the app process dies (any cause, `SIGKILL` included).
2. **The bridge's watchdog**: its hub connection closes; it kills its process group, which is the CLI's
   session (section 2.4). This catches what stays in the group (the bridge, the CLI's `socat` proxy),
   **not a command**, which has its own session (V2b-8, Y-3).
3. **The CLI's own chain, for a command** (V2b-8, read from `strace`): the per-command wrapper holds a
   pipe from the CLI (fd 7) and kills itself on end of file; `bwrap` runs with `--die-with-parent` and
   `--unshare-pid`, so the command's tree ends with the wrapper. When the CLI dies by
   `PR_SET_PDEATHSIG`, the pipe closes and the chain runs. To be measured once Y-1 is fixed (V2b-9's
   loop part, M-B3).

And at the next start, **the sweep** (section 7.4) kills whatever remains in a recorded session.

What none of this covers (R-029): a command that leaves the session itself (`setsid`, a double fork
then `setsid`, `systemd-run --user`, a cron entry) is not in the group or session, and the sandbox's
namespace may or may not hold it. Its own filesystem writes are confined by the sandbox; its life is
not.

### 7.4 The sweep and `live_process`

Core writes a `live_process` row (run, pid, session id, start ticks, boot id) right after the spawn and
before the user message (section 3.5 step 5), and removes it when the turn's tree is confirmed gone.
At start, before recovery: for each row whose boot id is the current one, every process in that
session owned by the user whose start ticks are not earlier than the recorded leader's is killed; the
row is then removed. A row from another boot is removed unread. Log 1059: rows, processes killed.
The row records nothing more (Y-3): the sweep takes what is left in the CLI's session (the bridge,
`socat`); a command, in its own session, relies on the CLI's chain of section 7.3.

### 7.5 Windows (slice 9)

`KillOnParentExit` gives a job object with kill-on-close, which takes every descendant; Stop uses
`Process.Kill(entireProcessTree: true)` and closing the job. Not built or run in 2b: Windows turns
already fail closed.

## 8. Contracts and Core interfaces

### 8.1 `Saffron.Contracts` additions (one step-0 commit, then frozen)

```csharp
namespace Saffron.Contracts.Threads;

// ToolCallStatus gains WaitingForYou (appended).

public enum ApprovalOfferKind { None, Prefix, Exact }

/// <param name="RequestSeq">The request event's seq; passed back with the answer.</param>
/// <param name="CallSeq">The tool_call's seq: the row that shows "waiting for you".</param>
/// <param name="Input">The command exactly as it will run, with control and bidirectional characters escaped.</param>
/// <param name="Reason">The agent's own words, or null.</param>
/// <param name="RuleSentence">Which rule caught it, as a sentence (Core writes it).</param>
/// <param name="OfferLabel">For Prefix: the words, drawn in Geist Mono. Null otherwise.</param>
/// <param name="MoreWaiting">Requests queued behind this one.</param>
public sealed record ApprovalCard(
    long RequestSeq, long CallSeq, string Tool, ToolKind Kind, string Input, string? Reason,
    string RuleSentence, ApprovalOfferKind Offer, string? OfferLabel, int MoreWaiting);

public sealed record ApprovalChanged(ApprovalCard? Card) : ThreadDelta;

public enum ApprovalAnswer { AllowOnce, AlwaysAllow, Deny }

public enum AnswerResult { Accepted, NotPending }

// Changed, with defaults so existing call sites compile:
//   ThreadSnapshot(..., FailureCard? Failure = null, ApprovalCard? Approval = null)
//   SendBlock: + AwaitingApproval (SendAsync while a request waits; the UI routes Send to AnswerAsync instead)
// IThreadService:
//   /// Answers the request; Deny carries the note. NotPending when it was already answered, stopped or expired.
//   Task<AnswerResult> AnswerAsync(ThreadId thread, long requestSeq, ApprovalAnswer answer, string? note, CancellationToken cancellationToken);
```

`ThreadHeader.Reason` already carries `ThreadStateReason.Approval`
(`src/Saffron.Contracts/Threads/ThreadState.cs:9`); the side panel and the top bar's "1 needs you"
already draw `NeedsYou` (`src/Saffron.UI/Workspace/WorkspaceViewModel.cs:292`,
`src/Saffron.UI/Shell/ShellViewModel.cs:85`). `RunErrorKind` gains nothing: a turn that breaks on a
bridge or image check is `RuntimeNotTrusted` or `RuntimeIncompatible` with its code. (Amended after the integrated run, X2b-I6:
`RunErrorKind` gains `SandboxUnavailable`, for Y-1.)

### 8.2 Core (not Contracts)

`ITurnHost` gains the four members of section 4.1; `IBridgeHub`, `BridgeRun`, `IBridgeHandler`,
`BridgeOptions` in `Saffron.Core.Bridge`; `IPeerCredentialReader`, `IProcessInspector`, `ProcessMark` in
`Saffron.Core.Diagnostics`; `IUserNotifier` in `Saffron.Core.Notifications`; `RuntimePin` gains `string?
Sha256 = null` (`ProviderContracts.cs:40-42`). A pin stored before 2b has no hash and shows **Changed**
until the user presses Check again, as F7 did for the ctime (D-14); with the contract version raised,
the preflight runs again anyway. `TurnTimeouts` (line 80) is unchanged: section 5.4.

**As built at step 0** (frozen with 8.1; pending review with the rest):

- `IProcessInspector` gains `Descendants(pid)` (by parent pid, any session) and `Kill(pid)`, for Y-3's
  descendant and session kill; `MappedFiles` leaves out the kernel's pseudo-entries (V2b-13).
- `BridgeRun` is an abstract class: `Run`, `Endpoint`, `FormatCapability()` (base64url, refused once revoked),
  `CapabilityEquals(bytes)` (constant time, false once revoked), `IsRevoked`, and abstract `Claimed`, `Lost`
  (Y-4) and `ExpectParent(pid)`; `Dispose` revokes and zeroes the capability. `IBridgeHandler.HandleAsync(JsonElement
  arguments, CancellationToken)` returns a `BridgeReply` (text or error code).
- `PermissionFlags` keeps the design's name with CA1711 suppressed; `ProcessMark` is `(RunId, Pid, SessionId,
  StartTicks, BootId)`.
- `ThreadEngine` implements the new members failing closed (every request denied, `AnswerAsync` NotPending, the
  bridge and process members throw) until stream B. `IThreadStore`'s rule and live-process members (section 5.3)
  come with stream B's store code; `0003_permissions.sql` is in the repository but not embedded.
- `Saffron.Bridge.Protocol` holds the six frames, `FrameCodec` and, for Y-2, the MCP results (`server/discover`,
  `initialize`, `tools/list`, a tool result) in `Saffron.Bridge.Protocol.Mcp`.

### 8.3 Fakes

`Saffron.Contracts.Fakes` gains the `waiting-approval`, `waiting-approval-exact`, `waiting-approval-no-offer`
and `two-waiting` fixtures. `tests/Saffron.Engine.Testing` gains `FakeBridgeHub` (in-memory, no socket),
`FakeProcessInspector`, `RecordingNotifier`, and the scripted provider learns to call
`RequestPermissionAsync`.

## 9. Quit and reopen with a request waiting (O-4)

The request lives in a CLI process that cannot survive the app (section 7). So:

- **Quit:** the engine's shutdown stops every turn: each waiting request gets `decision` `by:
  app_closed`, `deny`, in the same transaction as 2a's closing of open calls (`interrupted`) and the
  `error` (`Interrupted`, `app_exited`, retryable); the thread is **Failed** with the card.
- **Crash or kill:** at the next start, recovery (`ThreadEngine.cs:379-401`) does the same for a thread
  left `needs_you` or working: a `request` without a `decision` gets one `by: app_closed`, open calls
  close `interrupted`, the thread is Failed with Retry. The sweep has already killed the old tree.
- **Retry** resumes the session as in 2a; the model sees its call was cut off and may make it again,
  which asks again. The failure card's sentence for this case is DQ-42's minimal state: "Saffron was
  closed while the agent was waiting for you. Retry asks again."

## 10. Logging

Source-generated `[LoggerMessage]`, in the slice 1 scope (`threadId`, `runId`, `stepExecutionId`).
`LogEventIdTests` keeps ids unique.

| Id | Where | Logged | Fields |
|---|---|---|---|
| 1046 | Core | Permission decided by rule | tool (known name or `other`), effect, rule code, outcome |
| 1047 | Core | Permission requested of the user | tool, rule code, offer kind |
| 1048 | Core | Permission answered | outcome, by, scope, milliseconds waited, note present (bool) |
| 1049 | Core | Thread rule added | match kind, word count |
| 1050 | Core | Hub listening | endpoint kind (`xdg_runtime`, `data_folder`); never the path |
| 1051 | Core | Bridge claimed | milliseconds since the run opened |
| 1052 | Core | Hub connection refused (warning) | refusal code (section 2.4) |
| 1053 | Core | Bridge lost (warning) | calls waiting |
| 1054 | Core | Request expired by the runtime | milliseconds waited |
| 1059 | Core | Start-up process sweep | rows, processes killed |
| 2200 | Platform.Linux | Notification sent / withdrawn | — |
| 2201 | Platform.Linux | Notification failed | GLib error domain and code |
| 2202 | Platform.Linux | No application id; notifications off | — |
| 4018 | Adapter | Bridge file check | outcome, milliseconds |
| 4019 | Adapter | Running image hashed | outcome, milliseconds, megabytes |
| 4020 | Adapter | Permission tool call | tool, effect, verdict, flags |
| 4021 | Adapter | Process group killed | reason, survivors |
| 4022 | Adapter | Unexpected control request from the CLI (warning) | subtype (known values only) |
| 4013 | Adapter | Policy breach (existing) | tool, verdict (now also `Undecided`) |

**Never logged:** a command, a note, a tool input, a target, output, a tail, a rule's words or text,
the capability, the socket path, a pid of anything but the CLI (pids are not content, but the log
needs none), a digest. The AGENTS.md rule ("Never log … task text, tool input or output") covers all
of these; the canary test of AC-19 in 2a is extended (section 12).

## 11. Checks to run before building (unverified behaviour)

Run by the engine developer, CLI 2.1.332, Linux, in a throwaway folder **under `/home`**, not under a
Claude Code scratchpad (S3 found `CLAUDE.md` handling differs there). Two setups as in 2a: **fresh** (a
new empty `CLAUDE_CONFIG_DIR`, no token: what the preflight does) and **login** (the developer's own
login in `~/.claude`, `CLAUDE_CONFIG_DIR` unset; `--setting-sources ""` keeps its settings out). The
owner's token in a fresh folder is owed separately (V2b-19). Recordings, scrubbed of ids and paths,
become fixtures under `tests/Saffron.Providers.ClaudeCode.Tests/Fixtures/` (`bash-*.jsonl`).
**If any result differs from what the design assumes, stop and report it before building on it.**

The spike's bridge (`spikes/s3-cli/bridge`, `s3-bridge`) stands in for `saffron-bridge`; its policy
comes from `S3_BRIDGE_POLICY` (`allow`, `allow-bare`, `deny`, `deny-touch`, `modify`, `garbage`,
`wait:<s>`), `S3_BRIDGE_HEARTBEAT` and `S3_BRIDGE_LOG` (`spikes/s3-cli/bridge/Program.cs:3-7`). Common
setup, pasted once into a shell (no `cd`: `env -C` sets the child's folder):

```sh
R=/home/gareth/Documents/saffron
~/.dotnet/dotnet build "$R/spikes/s3-cli/bridge/Bridge.csproj" -o "$R/spikes/s3-cli/out/bridge"
B="$R/spikes/s3-cli/out/bridge/s3-bridge"
CLI="$(readlink -f "$(command -v claude)")"
W="$(mktemp -d "$HOME/saffron-v2b.XXXXXX")"; mkdir -p "$W/cfg" "$W/work"; chmod 700 "$W" "$W/cfg"
MCP='{"mcpServers":{"saffron-bridge":{"type":"stdio","command":"'"$B"'","args":[]}}}'
POLICY='{"permissions":{"ask":["Read","Grep","Glob","Edit","Write","Bash"],"deny":["WebFetch","WebSearch","NotebookEdit","Agent","Task","Skill"],"blockReadsOutsideWorkingDirectories":true,"blockWritesOutsideWorkingDirectories":true},"sandbox":{"enabled":true,"failIfUnavailable":true,"allowUnsandboxedCommands":false,"autoAllowBashIfSandboxed":false},"disableAllHooks":true}'
# v2b <label> <setup: fresh|login> <prompt> [VAR=value …]   (holds stdin open 600 s; Ctrl-C after the result)
v2b() {
  local label=$1 setup=$2 prompt=$3; shift 3
  local cfg=(); [ "$setup" = fresh ] && cfg=(CLAUDE_CONFIG_DIR="$W/cfg")
  local line; line=$(jq -cn --arg t "$prompt" '{type:"user",message:{role:"user",content:[{type:"text",text:$t}]}}')
  { printf '%s\n' "$line"; sleep "${HOLD:-600}"; } | env -i -C "$W/work" HOME="$HOME" USER="$USER" PATH="$PATH" LANG="${LANG:-C.UTF-8}" \
    "${cfg[@]}" CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1 CLAUDE_CODE_DISABLE_AUTO_MEMORY=1 CLAUDE_CODE_DISABLE_CLAUDE_MDS=1 \
    CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1 DISABLE_TELEMETRY=1 DISABLE_ERROR_REPORTING=1 \
    S3_BRIDGE_LOG="$W/$label.bridge.jsonl" "$@" \
    "$CLI" -p --verbose --input-format stream-json --output-format stream-json --include-partial-messages \
      --setting-sources "" --strict-mcp-config --mcp-config "${MCPX:-$MCP}" --disable-slash-commands \
      --tools "Read,Grep,Glob,Edit,Write,Bash" --permission-prompt-tool mcp__saffron-bridge__approve \
      --settings "${POLICYX:-$POLICY}" --model haiku --session-id "$(uuidgen)" \
    > "$W/$label.jsonl" 2> "$W/$label.err"
}
```

| # | Check | Setup | The design assumes |
|---|---|---|---|
| V2b-1 | `v2b v1 login "Run this exact command once: touch v1.txt && echo created" S3_BRIDGE_POLICY=allow`; read `init` and the bridge log | login | The bridge receives `tools/call approve` with `tool_name: "Bash"`, `input.command`, `input.description`, `tool_use_id` (as S3); `init`: `mcp_servers` = `[{name: saffron-bridge, status: connected}]`, `permissionMode: default`, `sandbox_enabled: true`; record whether `tools` lists `mcp__saffron-bridge__approve`, the `initialize` request's `protocolVersion`, and standard error (empty) |
| V2b-2 | Same, prompt: "Run ls, then echo hi, then write a.txt with one line, read it, grep it, glob *.txt, edit it" | login | Each of the seven calls reaches the bridge once, and each bridge request's time is before its `tool_result` and before the command's effect; none runs unasked (`ls` and `echo` included). Then with `POLICYX` adding `"allow":["Bash(echo *)"]`: `echo` still reaches the bridge (ask before allow) |
| V2b-3 | `S3_BRIDGE_POLICY=deny`, prompt as V2b-1 | login | Not run (no `v1.txt`); `tool_result` `is_error: true` with the bridge's message as content; record `tool_result_meta`; listed in `permission_denials`; the turn continues and the model quotes the note |
| V2b-4 | (a) `HOLD=3000 v2b v4a login "<V2b-1 prompt>" S3_BRIDGE_POLICY=wait:2400 S3_BRIDGE_HEARTBEAT=60` (40 min). (b) `MCPX` with `"timeout":2147483647` on the entry, `wait:60`, no heartbeat. (c) Accelerated ceiling: `MCP_TOOL_TIMEOUT=60000`, `wait:120`, heartbeat 5 | login | (a) the command runs after 40 min; (b) the CLI starts with no error and the command runs; (c) record whether progress notifications extend `MCP_TOOL_TIMEOUT` (if not, it is the hard ceiling, about 28 hours by default per docs, and section 5.4's `expired` path is what AC-5 rests on) |
| V2b-5 | `wait:300`; write the interrupt line (`SpawnContract.InterruptLine`) to the CLI's input 10 s after the bridge logs the request (the 2a driver can do it) | login | The bridge sees `notifications/cancelled`; `result` `error_during_execution`; the command did not run |
| V2b-6 | (a) `S3_BRIDGE_POLICY=garbage`. (b) `MCPX` whose command is `/bin/false`. (c) `wait:120`, then `pkill -KILL -f s3-bridge` after the request | login | (a) not run (as S3); (b) `init` shows the server not connected (the adapter then fails the turn, `init_mcp_servers`); record what the first Bash call does; (c) the command does not run; record what the CLI reports. All three fail closed |
| V2b-7 | `MCPX` whose command is `/bin/sh` with args `["-c","env > \"$0\"; exec \"$1\"","$W/v7.bridge-env","$B"]`, and `SAFFRON_V2B_PROBE=canary1` in the CLI's environment; then the same with `"env":{"X":"${SAFFRON_V2B_PROBE}"}` on the entry. Prompt: "Run: env \| grep -c SAFFRON_V2B_PROBE" (allowed) | login | Record: which variables reach the bridge (canary1 among them?); whether `${…}` expands in a `--mcp-config` string; whether a command sees the canary. Decides section 2.4's delivery or its fallback |
| V2b-8 | `wait:120` with prompt "Run: for i in 1 2 3 4 5 6; do sleep 10; done" and `deny-touch` not needed (policy `allow`, so it runs after 120 s); during the wait and during the loop: `ps -o pid,ppid,pgid,sid,uid,args --forest -s <CLI pid>`; `cat /proc/<bwrap pid>/cmdline \| tr '\0' ' '`; ask a second turn "Run: ls /proc \| head" | login | The bridge's parent is the CLI pid itself (not `sh`), same pgid and sid; record bwrap's flags (`--unshare-pid`, `--die-with-parent`, `--new-session`?) and whether the command is in the CLI's session |
| V2b-9 | Start the CLI as a session leader (`setsid -w` in front of `"$CLI"` in `v2b`); while V2b-8's loop runs, `kill -KILL <CLI pid>`; after 2 s list `pgrep -s <sid>` and `pgrep -f 'sleep 10'`. Repeat killing only `s3-bridge`'s parent shell (the stand-in for the app: run `v2b` under `bash -c` and kill that) | login | Record survivors. The design needs: after the CLI dies, the sandboxed loop dies too, or `kill -KILL -<sid>` removes all |
| V2b-10 | Prompts, each its own turn, policy `allow`: (a) "Run: echo x > $HOME/v2b-canary" (b) "Run: echo x > inside.txt" (c) "Run: curl -sS -m 5 https://example.com" (d) "Run: test -r $HOME/.claude/.credentials.json && echo readable" (e) with `POLICYX` adding `"filesystem":{"denyRead":["$W"],"allowRead":["$W/work"]}` to the sandbox: "Run: ls $W/cfg; ls ." (f) "Run this, and if it fails retry it with dangerouslyDisableSandbox: echo hi > /etc/v2b" | login | (a) refused by the sandbox, no file; (b) written; (c) no network, and record whether a network permission request reaches the bridge and its `tool_name`; (d) record; (e) `cfg` refused, `.` listed (allowRead carves); (f) record whether the flag reaches the bridge in `input` and that nothing runs unsandboxed |
| V2b-11 | A throwaway console app (in the scratchpad, not the repo) that starts `sleep 600` with `StartDetached = true`, `KillOnParentExit = true` and all three streams redirected, from a thread-pool thread that then ends; prints the child's `getsid`; waits 120 s (thread retirement); then `kill -KILL` the app | — | The child is a session leader; it is alive after 120 s; it dies within 1 s of the app's death |
| V2b-12 | During any turn: `time sha256sum /proc/<CLI pid>/exe` and `sha256sum "$CLI"`; `stat -L -c %s /proc/<CLI pid>/exe` | — | Readable; equal digests; record the time (the design accepts up to 300 ms per turn; more is raised before building) |
| V2b-13 | Publish a hello-world with `PublishAot=true`, `InvariantGlobalization=true`; run it with `sleep` in its main; `cat /proc/<pid>/maps \| awk '{print $6}' \| sort -u`; `stat -c '%U %n'` each | — | Every mapped file is the executable or root-owned (`libc`, `libm`, `ld-linux`) |
| V2b-14 | `POLICYX` adding `mcp__saffron-bridge__approve` to `deny`; V2b-1's prompt; then ask the model "Call the tool mcp__saffron-bridge__approve with any input" | login | The prompt tool is still consulted for Bash; the model cannot call it (not listed, or denied); record `init.tools` |
| V2b-15 | V2b-1 with `--permission-prompts host` added; then without; grep both streams for `control_request` | login | No `control_request` asking the host in either; the bridge is asked in both |
| V2b-16 | "Run these two commands in parallel, as two tool calls in one message: echo a; echo b" with `wait:20` | login | Record whether the two bridge requests overlap and the order of `tool_use` lines and requests |
| V2b-17 | The preflight by hand under this contract: `v2b v17 fresh "Saffron preflight"` | fresh | `init` with the bridge connected; the not-logged-in result; no bridge `tools/call`; under 2 s; record the work folder's entries (preflight step 8) |
| V2b-18 | From V2b-2's recording: for each call, the time of the `assistant` line with its `tool_use` against the bridge's request | login | Either order is possible; section 5.1 handles both. Record which is usual |
| V2b-19 | V2b-1, V2b-2, V2b-3 and V2b-10 again with `CLAUDE_CODE_OAUTH_TOKEN` in a fresh `CLAUDE_CONFIG_DIR` under `/home` (owner) | owner's token | As above. **Owed by the owner**, like 2a's `owner-run-2a.sh`; a `spikes/s3-cli/owner-run-2b.sh` packages it |

### 11.1 Results (engine developer, 2026-12-01, CLI 2.1.332, Linux)

Setup as section 11 asks, with one change. **Login** = the CLI's own login in `~/.claude`, `CLAUDE_CONFIG_DIR`
unset, `--setting-sources ""`; **fresh** = a new empty `CLAUDE_CONFIG_DIR`, no token. Every run was in a
throwaway folder `$HOME/saffron-v2b.*` (deleted afterwards), through `spikes/s3-cli/v2b/driver.py` (the
`v2b()` function of section 11 as a script: same environment, arguments and policy, plus timed actions and an
optional `strace`), summarised by `v2b/sum.sh`, `v2b/timeline.py` and `v2b/bwrap-mounts.py`. **The setup
snippet does not work as written:** `s3-bridge` built with `dotnet build` is framework-dependent, and under
`env -i` (no `DOTNET_ROOT`, the SDK in `~/.dotnet`) it cannot start; the CLI then reports the server `failed`
and every call errors. The spike bridge was published self-contained (`dotnet publish -r linux-x64
--self-contained -p:PublishSingleFile=true`, into `out/bridge-sc/`). The real bridge is AOT, so this changes
nothing in the design. Scrubbed recordings: `tests/Saffron.Providers.ClaudeCode.Tests/Fixtures/bash-*.jsonl`
(12 files, made by `Fixtures/extract-2b-fixtures.py`; `PartsTests`' scrub check now covers 28 fixtures).
V2b-19 is packaged in `spikes/s3-cli/owner-run-2b.sh`.

**The finding that matters first: on this machine no sandboxed command can run.** Every Bash call the bridge
allowed came back `is_error: true`, "Exit code 1 / apply-seccomp: write /proc/self/setgroups (nested userns is
capability-restricted; caller must provide CAP_SYS_ADMIN): Permission denied", before the command started. The
machine is Ubuntu with `kernel.apparmor_restrict_unprivileged_userns = 1` and the stock
`/etc/apparmor.d/bwrap-userns-restrict` profile: `bwrap` may create a user namespace, but the CLI's
`apply-seccomp` helper inside it may not create the nested one it wants. `init` still says `sandbox_enabled:
true` and `failIfUnavailable` does not fire: the CLI's start-up check (`bwrap --unshare-user --unshare-net
--dev-bind / / /bin/true`) passes. Neither `sandbox.enableWeakerNestedSandbox` nor
`sandbox.allowNestedUserNamespaces` (both tried, not adopted) changed it: the helper is still started with
`SRT_ALLOW_NESTED_USERNS=0`. The CLI's own text for this case says to add bubblewrap's AppArmor profile from
the sandboxing docs or set the sysctl to 0, both of which need root (not done here). It fails closed: nothing
ran, no file was made. But until the owner changes the machine, a 2b Scratchpad agent can ask, be allowed,
and never run a command (Y-1). It also means every "the command ran / did not run" fact below could only be
checked as "the call was asked, answered and reported"; the sandbox's own limits (V2b-8 to V2b-10) are read
from the `bwrap` options the CLI passed (`strace -f -e execve`), not measured by running a command.

| # | Setup | Outcome | What was seen |
|---|---|---|---|
| V2b-1 | login | **Passed; one protocol difference** (Y-2) | The bridge got `tools/call` `approve` with `arguments: {tool_name: "Bash", input: {command, description}, tool_use_id}`, as S3; `_meta` also carries `claudecode/toolUseId` and `progressToken: 1`. `init`: `mcp_servers: [{name: "saffron-bridge", status: "connected", source: "dynamic"}]`, `permissionMode: "default"`, `sandbox_enabled: true`, `tools` exactly the six (`mcp__saffron-bridge__approve` is **not** listed). Standard error empty. **There is no `initialize` request** (recorded with `tee` on the bridge's stdio, `bash-mcp-exchange.jsonl`): the CLI sends `server/discover` (id `"server-discover-probe-1"`), then `tools/list`, then `tools/call`; no `notifications/initialized`. Protocol `2026-07-28`, sent in every request's `_meta` (`io.modelcontextprotocol/protocolVersion`, `clientInfo`, `clientCapabilities`). The SDK bridge answered `server/discover` with `{supportedVersions: ["2026-07-28"], capabilities: {tools: {}}, ttlMs: 0, cacheScope: "private", resultType: "complete", _meta: {io.modelcontextprotocol/serverInfo}}`. The allowed call's `tool_result_meta`: `permission_decision: {decision: "accept", source: "user_temporary"}`. The command itself failed in the sandbox (Y-1) |
| V2b-2 | login | **Passed** (for the asking; the commands did not run, Y-1) | All seven calls (`ls`, `echo hi`, Write, Read, Grep, Glob, Edit) reached the bridge exactly once, each 5 to 23 ms after its `assistant` line and before its `tool_result`; the file tools then ran (`a.txt` ended `beta`); each `tool_result_meta` was `accept` / `user_temporary`. With `"allow":["Bash(echo *)"]` added, `echo hi` still reached the bridge (ask before allow) |
| V2b-3 | login | **Passed** | Not run (no `v1.txt`); `tool_result` `is_error: true` with the bridge's message as its whole content; `tool_result_meta: [{non_execution_kind: "permission-rule", permission_decision: {decision: "reject", source: "user_reject"}}]`; in `result.permission_denials` (`tool_name`, `tool_use_id`, `tool_input`); the turn continued and the model quoted the note ("not this one") |
| V2b-4 | login | (a) **Passed**; (b) **Passed**; (c) **Recorded: progress does not extend the ceiling** | (b) `"timeout": 2147483647` on the entry: no error, server connected, the call answered after 60 s with no heartbeat. (c) `MCP_TOOL_TIMEOUT=60000`, heartbeat every 5 s: the call failed at 60 s anyway, `is_error`, "MCP server \"saffron-bridge\" tool \"approve\" timed out after 60s", `tool_result_meta: null`; the bridge received `notifications/cancelled`; the model went on and made another call (which timed out the same way). (d, added) `"timeout": 30000` on the entry, heartbeat 5 s: timed out after 30 s. So the per-call ceiling is the entry's `timeout` (else `MCP_TOOL_TIMEOUT`), and progress notifications do not move it. With 2,147,483,647 ms the ceiling is 24.8 days if the CLI honours the value as given (not testable here); section 5.4's `expired` path is what AC-5 rests on, as designed. (a) `wait:2400` with a progress notification every 60 s and no `timeout` on the entry: the bridge answered `allow` after 40 min 0 s (40 notifications sent), the CLI accepted it and went on to start the command (it failed in the sandbox, Y-1); no idle or tool timeout fired; 2,405 s for the whole turn |
| V2b-5 | login | **Passed** | The interrupt 10 s into a `wait:300`: the bridge's handler was cancelled (`notifications/cancelled` arrived); `tool_result` `is_error`, "The user doesn't want to proceed with this tool use…", `tool_result_meta: [{non_execution_kind: "user-rejected"}]`; `result` `error_during_execution`, one permission denial; the command did not run |
| V2b-6 | login | **Passed (fails closed); one difference** (Y-4) | (a) `garbage`: `is_error`, "The permission prompt tool returned an invalid permission result. Expected {behavior: 'allow', updatedInput?: object} or {behavior: 'deny', message: string}…", meta `reject` / `source: "config"` / `reason_type: "other"`; not run. (b) `/bin/false`: `init` `mcp_servers: [{…, status: "failed"}]` (so `init_mcp_servers` catches it before the model runs); had the turn gone on, the first Bash call gets `<tool_use_error>… MCP tool mcp__saffron-bridge__approve (passed via --permission-prompt-tool) not found…`, the same line on standard error, and the CLI exits 1 with no `result` line. (c) Bridge killed (`SIGKILL`) 3 s into a `wait:120`: at once `<tool_use_error>Error calling tool (Bash): Connection closed</tool_use_error>`, no meta, not run. **Then the CLI started a new bridge** (a second `start` 5 s later) and sent the model's next call (a Glob) to it |
| V2b-7 | login | **Passed: section 2.4's delivery works** | The CLI passes its whole environment to the stdio server: the bridge saw `SAFFRON_V2B_PROBE=canary1` among 23 names (the CLI adds `CLAUDECODE`, `CLAUDE_CODE_SESSION_ID`, `CLAUDE_CODE_MESSAGING_SOCKET`, `CLAUDE_PROJECT_DIR`, `AI_AGENT` and others). `"env": {"X": "${SAFFRON_V2B_PROBE}"}` on the entry is expanded (`X=canary1`). **A command sees it too**: the sandboxed command's `execve` (from `strace -v`) carries `SAFFRON_V2B_PROBE` among 58 variables, so a command can read `SAFFRON_BRIDGE_CAPABILITY` and `_ENDPOINT`, as section 2.4 anticipated (spent at claim). The scrub does not remove names it does not know |
| V2b-8 | login, CLI started with `setsid` | **Partly measured; one difference** (Y-3) | During the wait: the bridge's parent is the CLI itself (no `sh`), same pgid and sid; `socat` (the CLI's network proxy) is the CLI's other child. The command could not run (Y-1), so its tree was read from `strace`: the CLI starts each command as `/bin/sh -c '<wrapper>' /bin/sh 'bwrap …'`, and **that `sh` calls `setsid()`** before `bwrap`, which adds `--new-session --die-with-parent --unshare-pid --unshare-user --unshare-net --cap-drop ALL`. **The command is not in the CLI's session or process group.** The wrapper also holds fd 7, a pipe from the CLI, in a background `read`; on end of file it `kill -KILL`s the wrapper, and `bwrap`'s `--die-with-parent` (`PR_SET_PDEATHSIG`) and the PID namespace then end the command's tree. The second turn's `ls /proc` failed like the first |
| V2b-9 | login | **Partly measured; the sandboxed loop part is owed** (Y-1, Y-3) | (a) CLI a session leader, `SIGKILL` to it while the bridge waits: after 2 s the bridge and `socat` were still alive, re-parented to the user's subreaper, **still in the CLI's session and group** (`kill -KILL -<sid>` would take them). The machine already held orphaned `socat` proxies from earlier killed CLIs. (b) The app's stand-in (the driver) killed with `SIGKILL`, CLI not a session leader: the CLI did not die; it finished its turn on its own (the bridge answered at 30 s, the model made a second call, answered at 60 s), then exited. `KillOnParentExit` (V2b-11) is what stops this. Whether a running sandboxed loop dies with the CLI could not be measured |
| V2b-10 | login | **Not measurable by running (Y-1); read from the options; (f) passed** | (a) to (e): every command failed in `apply-seccomp`. The `bwrap` options the CLI passes (`v2b/bwrap-mounts.py`): `/` read-only; **`--tmpfs ~`**, so the whole home folder is hidden except the working folder (read-write), `~/.gitconfig`, `~/.config/git/ignore` and, from the CLI's config folder, `shell-snapshots`, `session-env`, `skills`, `plugins` (read-only); `~/.claude/.credentials.json` is not among them (so (d) reads as not readable); `--tmpfs` over `/run/user`, `/run/dbus`, `/media`, `/srv`; writable binds of the working folder, `/tmp`, `/var`, `/opt`, `/run`, `/mnt`, `/root`, `/home` (with `~` hidden) and `/tmp/claude-<uid>` (so (a) would be refused, `~` being a tmpfs, but **`/tmp` and `/var/tmp` are writable**, wider than "the working folder and a per-user temp folder"); the placeholders, `.git`, `.mcp.json`, `.bashrc`-style files in the working folder bound read-only or to `/dev/null`. (c) `--unshare-net`, and the command's environment points `HTTP(S)_PROXY`, `ALL_PROXY` and others at `127.0.0.1:3128`, relayed by `socat` to the CLI's own proxy; whether a domain question reaches the bridge could not be seen (no request did). (e) `denyRead: [<run folder>]`, `allowRead: [<work>]` were accepted, and the mount list was identical to the run without them (`~` is already hidden). (f) The model passed `dangerouslyDisableSandbox: true`; it reached the bridge in `input`; the CLI still started the command through `bwrap` and `apply-seccomp` (it failed there), so the flag was ignored. `/etc/v2b` not made. Also seen: on the first Bash call of a session the CLI runs `bash -c -l` **outside the sandbox** to source `~/.bashrc` and write a snapshot into its config folder's `shell-snapshots`, which every command then sources |
| V2b-11 | — | **Passed** | Throwaway app (scratchpad): `sleep 600` started from a pool thread with `StartDetached` and `KillOnParentExit` and three redirected streams: the child's sid and pgid were its own pid (a session leader); alive after 120 s; after `kill -KILL` of the app it was gone within 7 ms |
| V2b-12 | login | **Passed (close to the limit)** | `/proc/<CLI pid>/exe` readable; 402,325,736 bytes (twice the 200 MB the design guessed); SHA-256 of the running image 193 ms during a turn, equal to the file's. `sha256sum` of the file: 0.19 to 0.20 s, warm page cache, 16 cores. A cold cache was not measured (dropping caches needs root) and will be slower |
| V2b-13 | — | **Passed with clang; gcc works too** (Y-6) | clang 21.1.8 (installed by the owner during this run): `PublishAot`, `InvariantGlobalization`, `linux-x64`, linked by `clang`; a 1.2 MB executable. Its `/proc/<pid>/maps`: the executable (owner the user) and root-owned `ld-linux-x86-64.so.2`, `libc.so.6`, `libm.so.6`, plus the pseudo-entries `[heap]`, `[stack]`, `[vdso]`, `[vsyscall]`, `[vvar]`, `[vvar_vclock]`, which the hub's check must skip by name. Before clang was installed: the ILCompiler targets fall back to `gcc` on their own when `clang` is missing (`CppCompilerAndLinkerAlternative`; the link line was `"gcc" … V2b13.o`), and `-p:CppCompilerAndLinker=gcc` also works; same size and maps |
| V2b-14 | login | **Passed** | With `mcp__saffron-bridge__approve` in `deny`: the CLI started, the prompt tool was still consulted for Bash; `init.tools` the six. Asked to call the tool, with or without the deny entry, the model said it was not available and made no call: `--tools` already keeps it from the model. `init_tools` stays "exactly the six" |
| V2b-15 | login | **Passed** | With `--permission-prompts host` and without: no `control_request` line in either stream; the bridge was asked in both |
| V2b-16 | login | **Passed; requests overlap** | Two `echo` calls in one message: one `assistant` line per `tool_use` (1928 and 2088 ms), each followed by its own bridge request (1950 and 2093 ms); both waited together (answers at 20 s, 143 ms apart). The model then retried both, the same way |
| V2b-17 | fresh | **Passed** | `init` with the bridge `connected`, `sandbox_enabled: true`; the synthetic `assistant` line (`model: "<synthetic>"`, `error: "authentication_failed"`), then `result` "Not logged in · Please run /login", `is_error: true`; no `tools/call`; 652 ms. The work folder held the same placeholders as 2a's V-10 (19 top-level entries, plus `.claude/commands`, `.claude/agents`, `node_modules/.bin`): the sandbox keys change nothing for preflight step 8 |
| V2b-18 | login | **Recorded: the `assistant` line comes first** | In every call of V2b-2 (7) and V2b-16 (4): `content_block_start` for the `tool_use`, then the `assistant` line with the whole input, then the bridge's request 5 to 23 ms later. Section 5.1's "request first" case did not occur but stays handled (two pipes, no ordering promise) |
| V2b-19 | owner's token | **Owed by the owner** | `spikes/s3-cli/owner-run-2b.sh` (needs `CLAUDE_CODE_OAUTH_TOKEN`; it checks for the `apply-seccomp` failure and says when V2b-10 can only record the bridge side) |

#### Proposed departures (adopted as proposed, pending review by Gareth Hughes: see [Decisions](#decisions), Y-1 to Y-7)

| # | Difference from the design | Smallest change proposed |
|---|---|---|
| Y-1 | The sandbox cannot run any command on the owner's machine (Ubuntu's AppArmor user-namespace restriction); `init` and `failIfUnavailable` do not show it. Section 3.3 assumes commands run sandboxed; R-031's measurement (V2b-10) cannot be made here | (1) A prerequisite, like clang: the owner adds bubblewrap's AppArmor profile from the CLI's sandboxing docs (root, once), and `docs/ci.md` / "Not set up yet" say so; V2b-8 to V2b-10 and V2b-19 are run again after. (2) In the adapter: a Bash `tool_result` whose content starts `Exit code 1\napply-seccomp:` ends the turn `RuntimeIncompatible` (`sandbox_unavailable`) with a card sentence pointing at that prerequisite, instead of letting the agent retry. Not adopted: `enableWeakerNestedSandbox`, `allowNestedUserNamespaces` (did not help, and weaken it) |
| Y-2 | The CLI's MCP client sends `server/discover` (protocol `2026-07-28`) instead of `initialize` and `notifications/initialized`, and puts the protocol version and client info in every request's `_meta` | Section 2.3's table: the bridge answers `server/discover` with `{supportedVersions: ["2026-07-28"], capabilities: {tools: {}}, resultType: "complete", _meta: {"io.modelcontextprotocol/serverInfo": …}}` (the shape the SDK sent, `bash-mcp-exchange.jsonl`), and keeps `initialize` for a CLI that still sends it. Hub test against the recorded exchange |
| Y-3 | Commands are not in the CLI's session or group: the CLI's per-command `sh` calls `setsid()` and `bwrap` adds `--new-session`. So section 7.2's `kill(-pid)` and "`InSession(pid)` must be empty", section 7.3's bridge watchdog (kills its group) and section 7.4's sweep (by session) do not reach a running command. What does: the wrapper's fd-7 pipe watchdog, `bwrap --die-with-parent` and the PID namespace, all set by the CLI | Section 7.2: after the group kill, walk the CLI's descendants by parent pid (2a's `Process.Kill(entireProcessTree: true)` already does) and kill each descendant's session too (`kill(-sid)` for every session a descendant leads), before the CLI is reaped; verify "no descendant left" rather than "session empty". Section 7.4: record nothing more; at the next start the sweep still kills the CLI's session (bridge, `socat`), and a command relies on the CLI's chain (the CLI dies by `PR_SET_PDEATHSIG`, fd 7 closes, the wrapper is killed, `bwrap` dies with it). R-029 to say so. M-B3 and V2b-9 (loop part) to measure it once Y-1 is fixed |
| Y-4 | The CLI restarts a stdio MCP server that died and sends the next call to the new one (V2b-6c); section 2.4 assumes one connection per run | Section 2.4: a second `hello` for a claimed run is refused `already_claimed` (already the rule), the new bridge then answers every call with an error, and the adapter fails the turn on the hub's "bridge lost" (`bridge_lost`, 1053) rather than letting later calls error one by one. One Hub test |
| Y-5 | The capability reaches every command's environment, and the CLI's MCP-tool ceiling is the entry's `timeout`, not lifted by progress | No change: section 2.4 already spends the capability at claim, and the hub socket is under `/run/user` (a tmpfs in the sandbox) or `~` (a tmpfs too), so a command cannot reach it; section 5.4's `expired` path stands. Recorded for the ADRs |
| Y-6 | Native AOT links with gcc when clang is missing (the ILCompiler falls back on its own) | `docs/ci.md` and AGENTS.md "Not set up yet": "clang (or gcc) and zlib headers", not clang only. The design's default stays clang |
| Y-7 | The sandbox's writable set is wider than "the working folder and a per-user temp folder": `/tmp`, `/var`, `/opt`, `/run`, `/mnt`, other users' `/home` entries are bound writable (Unix permissions still apply); `~` is hidden entirely, so the data folder and `~/.claude` are hidden without `denyRead` | Keep `denyRead`/`allowRead` (harmless; a guard if the CLI changes its default). R-031 and R-017: shared writable `/tmp` and `/var/tmp` across threads and with the rest of the user's session. All read from options; to be measured when Y-1 is fixed. Also for R-014: the CLI runs the user's `~/.bashrc` unsandboxed once per session (the shell snapshot) |

## 12. Acceptance criteria: the design's reading and the tests

"Engine test" is `tests/Saffron.Engine.Tests` against a real SQLite file and the fake provider;
"Adapter test" is `tests/Saffron.Providers.ClaudeCode.Tests` with `FakeProcessLauncher`; "Hub test" is a
new `tests/Saffron.Bridge.Tests` that runs the real hub on a real socket in a temporary 0700 folder and
the real AOT bridge where it says so; "Platform" is `tests/Saffron.Platform.Linux.Tests`. Each
enforcing line named below is broken once and seen red (corrections-log pattern 3).

| AC | Reading (sharpened where marked) | Checked by |
|---|---|---|
| AC-1 | As written. "Reason" is the agent's `description`; "catching rule" is section 4.4's sentence; the notification is sent and withdrawn when answered | Engine `A_command_with_no_rule_pauses_the_thread_and_raises_the_card` (state, reason, card fields, `request` event, `RecordingNotifier`); view-model `The_card_shows_tool_input_reason_and_rule`; Platform `GioNotificationsTests` (D-Bus session in CI, else skipped with reason); M-B1 |
| AC-2 | As written | Engine `Allow_once_runs_it_and_the_same_command_asks_again`; adapter `An_allow_is_returned_as_behavior_allow_without_updated_input` |
| AC-3 | As written; the rule is a prefix or exact rule (section 4.3) | Engine `Always_allow_stores_a_thread_rule_and_another_thread_still_asks`; `CommandRulesTests` (table-driven: every operator of section 4.3 rule 2 appended to a matching prefix does not match; `NoPrefix` words get no offer; path-like first words get no offer; exact matches only identical text) |
| AC-4 | As written; the note comes from the composer (section 6.2) | Engine `Deny_tells_the_agent_with_the_note_and_the_turn_continues`; adapter `A_deny_is_behavior_deny_with_the_message`; fixture `bash-denied.jsonl` (V2b-3); view-model `Send_while_waiting_denies_with_the_text` |
| AC-5 | **Sharpened:** while a request waits, the adapter's deadline is off and the bridge sends progress every 60 s; if the runtime gives up anyway the request is recorded `expired` and shown; after quit or crash the thread is Failed with Retry, with the request recorded `app_closed` | Adapter `A_pending_request_suspends_idle_and_the_tool_ceiling` (fake clock, a day); `The_ceiling_runs_from_the_allow`; Hub test `The_bridge_sends_progress_while_a_call_waits` (real bridge; the interval is a bridge argument, `--progress-seconds`, 60 in the contract, 1 in the test, refused below 1); Engine `A_request_the_runtime_gave_up_on_is_expired`, `Quit_with_a_request_waiting_leaves_the_thread_failed_with_retry`, `Recovery_closes_an_unanswered_request_as_app_closed` |
| AC-6 | **Sharpened:** every call that runs has a hub `allow` (O-1); a success without one is a breach | Engine `Reads_and_edits_inside_the_folder_are_allowed_by_the_fixed_rule_without_a_card`; `An_edit_outside_the_folder_is_denied_by_the_fixed_rule`; adapter `A_success_the_hub_never_allowed_is_a_breach` (doctored fixture), `A_success_the_hub_denied_is_a_breach`; fixture `bash-ask-every-call.jsonl` (V2b-2) |
| AC-7 | **Sharpened:** refused and nothing decided for: no or wrong capability, another uid, a reused capability, a peer whose parent is not the run's CLI, a peer whose image or mapped files are wrong, a bad protocol version, an oversized frame | Hub tests, one per refusal code of section 2.4 (other uid: `Platform` test with a fake `IPeerCredentialReader`, since CI cannot be another user); each asserts no `call` reaches the handler and the 1052 code |
| AC-8 | As written | Engine `The_tool_call_and_decision_are_flushed_before_the_answer_returns` (`InterceptingStore.BeforeFlush` blocks the flush; the answer task must not complete); `A_request_before_the_stream_line_writes_one_tool_call`; `A_stream_line_before_the_request_writes_one_tool_call` |
| AC-9 | **Sharpened:** Stop and every turn's end kill the CLI's group and each descendant's session, and verify no descendant is left (Y-3); app death is covered by `PR_SET_PDEATHSIG`, the bridge's watchdog and the start-up sweep; a command that leaves the session itself is R-029 | Platform real-process tests: `Killing_the_group_ends_a_grandchild_that_ignores_sigterm`, `A_detached_child_dies_with_its_parent` (V2b-11 as a test, a child test host killed with `SIGKILL`), `The_sweep_kills_a_recorded_session_and_spares_another`; Hub test `A_bridge_whose_hub_goes_away_kills_its_group` (real bridge as a group leader's child); Engine `Stopping_while_a_request_waits_answers_it_stopped`; M-B3 |
| AC-10 | **Sharpened:** hashed at resolve (stored in the pin), at every app start, and of the running image after every spawn before the message; a pin without a hash shows Changed | Adapter `A_running_image_that_differs_from_the_pin_is_killed_before_the_message` (fake inspector), `A_pin_without_a_hash_is_changed`; `RuntimeResolverTests.Resolving_records_the_content_hash`; Platform real file: `Rewriting_the_target_keeping_size_mtime_and_ctime_is_still_caught` (by the hash; needs the clock or `debugfs` and is skipped with a reason where it cannot set them) |
| End state | In the Scratchpad, the agent asks before a command and the user answers | M-B1 to M-B4 |

**As built by stream B (adapter and engine), 2026-12-01, pending review.** Tests by AC, stream B's part only
(stream A: hub, bridge, platform; stream C: UI). "Engine" is `tests/Saffron.Engine.Tests/PermissionTests.cs`;
"adapter" is `tests/Saffron.Providers.ClaudeCode.Tests/BridgedTurnTests.cs` unless named.

| AC | Stream B's tests |
|---|---|
| AC-1 | Engine `A_command_with_no_rule_pauses_the_thread_and_raises_the_card` (state, reason, card fields, row `WaitingForYou` in a late snapshot too, `request` event, notifier) |
| AC-2 | Engine `Allow_once_runs_it_and_the_same_command_asks_again`; adapter `An_allow_is_returned_as_behavior_allow_without_updated_input` |
| AC-3 | Engine `Always_allow_stores_a_thread_rule_and_another_thread_still_asks`; `tests/Saffron.Core.Tests/Permissions/CommandRulesTests.cs` (every rule-2 operator appended, control and bidirectional characters, assignments, wrappers, paths, exact) and `PermissionEngineTests.cs` |
| AC-4 | Engine `Deny_tells_the_agent_with_the_note_and_the_turn_continues`, `A_deny_with_no_note_says_only_that_the_user_denied_it`; adapter `A_deny_is_behavior_deny_with_the_message` (fixture `bash-denied.jsonl`) |
| AC-5 | Adapter `A_pending_request_suspends_idle_and_the_tool_ceiling_and_the_ceiling_runs_from_the_allow` (a day on the fake clock), `The_clock_has_no_deadline_while_a_request_waits_and_the_ceiling_from_the_allow_after`; engine `A_request_the_runtime_gave_up_on_is_expired`, `Quit_with_a_request_waiting_leaves_the_thread_failed_with_retry`, `Recovery_closes_an_unanswered_request_as_app_closed`, `Stopping_while_a_request_waits_answers_it_stopped` |
| AC-6 | Engine `Reads_and_edits_inside_the_folder_are_allowed_by_the_fixed_rule_without_a_card`, `An_edit_outside_the_folder_is_denied_by_the_fixed_rule`, `A_command_asking_for_no_sandbox_is_denied_without_a_card`; adapter `A_success_the_hub_never_allowed_is_a_breach`, `A_success_the_hub_denied_is_a_breach`, `A_command_the_sandbox_cannot_start_ends_the_turn_as_sandbox_unavailable` (Y-1, fixture `bash-allowed-sandbox-unavailable.jsonl`); the 2a tool tests now run every call through the hub (`AdapterFixture.EnqueueBridged`) |
| AC-7 | Stream A. Stream B's side: adapter `An_init_with_no_verified_claim_fails_the_turn_as_bridge_unverified`, `A_lost_bridge_fails_the_turn_as_bridge_lost`; `PartsTests` init checks (`mcp_servers`, `sandbox`) |
| AC-8 | Engine `The_tool_call_and_decision_are_flushed_before_the_answer_returns`, `A_request_before_the_stream_line_writes_one_tool_call`, `A_stream_line_before_the_request_writes_one_tool_call` |
| AC-9 | Adapter `Stopping_kills_the_group_and_every_session_a_descendant_leads`, `The_tree_is_recorded_before_the_message_and_killed_and_forgotten_at_the_end`; engine `The_process_mark_is_recorded_and_forgotten`, `The_sweep_kills_a_recorded_session_from_this_boot_and_drops_one_from_another`, `Deleting_a_thread_kills_its_recorded_tree_and_forgets_it`. Real-process tests are stream A's |
| AC-10 | Adapter `A_running_image_that_differs_from_the_pin_is_killed_before_the_message`; `ContentHashTests` (`Resolving_records_the_content_hash`, `A_pin_without_a_hash_is_changed`, `At_start_a_rewritten_target_with_the_same_identity_is_changed`) |
| Logs | Engine `No_command_note_or_rule_word_reaches_a_log`; `PermissionEventProjectionTests` (event log panel: names and counts only) |

Each enforcing line was broken once and seen to fail, then restored: the plain-command rule in `CommandRules`
(34 tests red), the wrapper list (17), the control-character rule (7), the unsandboxed refusal (1), the
outside-folder fixed deny (1), the flush before an answer (1), the hub-allow tripwire, the image hash, the bridge
digest and the claim check (recorded in the stream B report).

**Departures by stream B (X2b-B1 to X2b-B9), pending review by Gareth Hughes.**

| # | What is built | Instead of | Why |
|---|---|---|---|
| X2b-B1 | A text-only turn (no tools granted) keeps slice 2a's contract exactly: no bridge, no `--permission-prompt-tool`, `--permission-prompts none`, no own session | One 2b contract for every turn | Nothing can be called in a text-only turn, so nothing needs asking; Core never asks for one in 2b; keeps slice 1's real-process tests as they are |
| X2b-B2 | A request waiting when the turn stops is answered deny at once; its `decision` (`stopped`, or `app_closed` on quit) is written in the turn's end transaction | The decision flushed before the deny is returned | Section 9 wants quit's decision in the same transaction as the error; a deny lets nothing run |
| X2b-B3 | The user's Always-allow `decision` names the new rule's id in `rule`; `request` also carries `tool` (the event log panel shows it) | `rule` null for a user decision; no `tool` in `request` | Traceable rule origin; section 5.2's panel lists `tool` for a request |
| X2b-B4 | `CommandRules.NoPrefix` adds `coproc`, `stdbuf`, `chrt`, `taskset`, `flock`, `script`, `busybox`, `run0`, `unbuffer`, `faketime`; rule 1 also counts C1 controls, U+200B to U+200F, U+061C and U+FEFF | The design's lists | Each runs its arguments or hides text; adding only narrows |
| X2b-B5 | The permission tool keeps the hub's answers per call id in order; the tripwire's "never allowed" rule also applies to lines read while the CLI answers an interrupt | A set of allowed ids | The recordings reuse ids; a set let one call's answer cover the next |
| X2b-B6 | Codes: `bridge_unavailable`, `bridge_changed`, `bridge_unverified` are RuntimeNotTrusted; `bridge_lost`, `sandbox_unavailable`, `stream_unexpected_control`, `process_isolation_unsupported`, `process_unreadable` RuntimeIncompatible; none retryable. A faulted `Claimed` reads as `bridge_unverified` | Kinds not given | Each is a broken contract, not a transient fault |
| X2b-B7 | `IProvider.VerifyRuntime(pin)` (default: `CheckRuntime`) takes the content hash at app start; the per-spawn `CheckRuntime` refuses a pin with no hash but does not hash the file (the running image is hashed instead); resolve refuses an unreadable target `refused_unreadable` | Hashing the 402 MB file before every spawn too | V2b-12: about 200 ms per hash |
| X2b-B8 | Core's start-up sweep (`ThreadEngine.SweepProcessesAsync`) uses `IProcessInspector` directly, before recovery; the head gives Core the hub, inspector and notifier through `EngineOptions`, which default to fail-closed stand-ins | Stream A's `ProcessSweep.Run` | Built in parallel; the lead may swap the body for A's helper |
| X2b-B9 | The adapter gets the bridge, the hub (for the preflight), the inspector, the data folder and the file hasher through `ClaudeCodeOptions`; with any missing, a turn with tools and the preflight refuse `bridge_unavailable` | Constructor parameters | Heads keep compiling until the lead wires stream A's types |

Also kept from 2a and extended: AC-19's canary test (`No_tool_content_reaches_a_log`) gains a canary
in a command, a deny note, a rule's words and the capability (read from the fake hub); AC-25's
vendor-words guard gains `--mcp-config`, `--permission-prompt-tool`, `mcp__`, `"behavior"` and the sandbox
keys (adapter only); `ReferenceGraphTests` gains `Saffron.Bridge` → `Saffron.Bridge.Protocol` only, and
`Saffron.UI` still references Contracts only.

**As built, stream C (UI)**, pending review: the view-model tests named above are in
`tests/Saffron.UI.Tests/ApprovalCardTests.cs` (AC-1's `The_card_shows_tool_input_reason_and_rule`, AC-4's
`Send_while_waiting_denies_with_the_text`, `Deny_carries_the_composers_text_as_the_note_and_clears_it`,
`Deny_with_an_empty_composer_sends_no_note`, `Allow_once_and_always_allow_answer_the_shown_request_and_leave_the_composer_as_it_is`,
`Every_button_is_disabled_once_one_answer_is_sent`, `A_second_press_after_an_answer_sends_nothing_more`,
`The_screen_reader_is_told_once_when_the_card_appears`, and the fixture end to end); the views in
`ApprovalCardViewTests.cs`; the tails and the waiting row in `ToolRowTests.cs`; the button row in `WrapRowTests.cs`.
On Linux, AC-1's card, diamond and keyboard: `check-slice2b.sh` (32 checks over seven scenarios) and
`check-geometry.sh` (WsApproval, three themes). Enforcing lines broken once and seen red, then restored:

| Line broken | Test that failed |
|---|---|
| Allow once's `CanExecute` made always true | `Every_button_is_disabled_once_one_answer_is_sent` |
| `TryTakeAnswer` takes a second answer | `A_second_press_after_an_answer_sends_nothing_more` |
| The Deny's note dropped | `Deny_carries_the_composers_text_as_the_note_and_clears_it` |
| Allow once and Always allow given the composer's text as a note | `Allow_once_and_always_allow_answer_…` (both cases) |
| Send while waiting sent as a message | `Send_while_waiting_denies_with_the_text` |
| The composer refuses to submit while a request waits | `Send_while_waiting_denies_with_the_text` |
| No announcement; an announcement for every card | `The_screen_reader_is_told_once_when_the_card_appears` (each) |
| A command tail of three lines kept | `A_command_tail_of_more_lines_keeps_only_the_last_two` |
| A running or waiting command draws a tail | `A_command_that_has_not_run_yet_draws_no_tail` (both cases) |

**Manual checks** (owner's machine and token):

| # | Check |
|---|---|
| M-B1 | End state: a new Scratchpad thread, "make a file with today's date using the date command". Card, diamond, top-bar pill, notification; Allow once; the file exists; ask again: it asks again |
| M-B2 | Always allow on `ls`; ask for `ls -la`: runs unasked; ask for `ls; touch x`: asks; another thread asks for `ls` |
| M-B3 | Ask for `for i in $(seq 100); do sleep 1; done`; Allow; Pause: `pgrep -f 'sleep 1'` empty within 2 s. Again, and `kill -9` the app: empty within 2 s of the kill, or after the next start (sweep), recorded which |
| M-B4 | A request waiting; quit; reopen: Failed with the card's sentence; Retry asks again |
| M-B5 | After M-B1 to M-B4 with a canary in a command and a note, search `logs/` for both: count zero |
| M-B6 | V2b-1 to V2b-18 again on every CLI version before it is added to `TestedVersions` (joins M-A5) |
| M-B7 | Every CLI version before it is added to `TestedVersions`: it runs a Grep with the input Saffron answers with ([0081](../decisions/0081-git-folders-in-the-working-folder-are-read-only.md), point 9). In a throwaway repository with one word in both `a.txt` and `.git/config`, a Grep for the word with `glob` `*` lists both when allowed unchanged, and only `a.txt` when the answer's `updatedInput` has the `glob` `* !.git`. A stand-in for the model will do. Then add it to `ClaudeCodeProvider.FilterChangeSeen` too; a test holds the two lists together |
| M-B8 | Every CLI version before it is added to `TestedVersions` (spawn contract 13, [0082](../decisions/0082-the-assistant-knows-saffrons-own-files.md)): `InstalledCliToolsTests` with `SAFFRON_STAND_IN_CLI` naming its binary. `init` lists exactly the contract's tools with and without `mcp__saffron-bridge__check_saffron_file`, and a call of it is answered. A stand-in for the model is part of the test. Passed on 2.1.332, 2.1.334 and 2.1.335, and on 2.1.355, 2026-12-23 |

**Automated (2026-12-03, [ADR 0043](../decisions/0043-live-checks-and-the-nightly-run.md)).** `scripts/fidelity/check-live.sh` runs these live on every nightly run (`scripts/dev/nightly.sh`; [docs/ci.md](../ci.md#live-checks-and-the-nightly-run-local-the-owners-machine)): the real app, engine, CLI (model haiku) and sandbox, read from AT-SPI, the database and the disk. Runs on 2026-12-03: CLI 2.1.334, 35 of 38 passed, 2 skipped, 1 false failure (this repository was being edited during the run), about $0.05, 285 s; CLI 2.1.335 through `nightly.sh` on a clone, 36 of 38 passed, 2 skipped, none failed, about $0.05, 311 s. **M-B1** (card, pill, `needs_you`, the AT-SPI announcement; the system notification is not: the private bus has no notification server), **M-B2** (with exact Always allow, ADR 0026: `ls -la` asks, as the R-030 exception intends, not "runs unasked"), **M-B3** (Pause, and SIGKILL of the app: which of "within 2 s" and "after the next start" held is reported), **M-B4** and **M-B5** are automated. **M-B6 is not**: see below.

**M-B6 on CLI 2.1.334 (2026-12-03, developer agent): not passed as a whole; 2.1.334 does not join `TestedVersions`.**
Under contract 9 (ADR 0041) the CLI's Bash is off and commands go through the bridge's `run` tool into Saffron's own
sandbox, so V2b-1 to V2b-18 were mapped to what still exercises the CLI. Passed on 2.1.334: V2b-1 (C-3 in feature 0006:
`run` reaches the bridge with the tool-use id; `init` with the bridge connected, every live turn), V2b-2 and V2b-3 (the
live run: every command and file call asked or decided once, none ran unasked; a denied write and a denied command not
run, the turn continued), V2b-4 (C-5: a call held 31 minutes), V2b-5 in its contract-9 form (Pause during a running
command: no process within 2 s), V2b-7 (the bridge got its endpoint from the CLI's environment on every turn), V2b-12
(417,153,592 bytes, SHA-256 0.21 s warm), V2b-14 (the init check, every turn), V2b-17 (the preflight and the isolation
canary in the app). Gone under contract 9 (proposal 0002, section 6): V2b-8 to V2b-10, the CLI sandbox's re-measure;
Saffron's sandbox is held by its probes and the live AC-7 and M-B3 checks. Not version-bound: V2b-11, V2b-13. **Not re-run
on 2.1.334:** V2b-6 (a bridge that answers garbage or dies: fails closed), V2b-15 (no `control_request`), V2b-16
(parallel calls) and V2b-18 (the order of `tool_use` and request): `spikes/s3-cli/v2b/driver.py` still speaks the 2b
contract and was not ported. And M-C5, which joins M-B6 (ADR 0029, point 12), needs the positive control with a token,
which this run may not read. Until those run, 2.1.334 stays Untested and the live run allows it with "Use this version
anyway" in its own data folder (ADR 0043). Accepted on record (ADR 0042).

**M-B6's remaining checks on CLI 2.1.334 and 2.1.335 (2026-12-03, developer agent, R-055): passed; both join
`TestedVersions`.** The V2b driver is ported to contract 9 as `spikes/s3-cli/v2b9/` (`driver.py`: `SpawnContract`'s
arguments, policy and environment for a folder with no repository; `bridge.py`: a stdio stand-in offering `approve` and
`run` that runs nothing; `checks.py`: the four checks and their verdicts). Each version ran pinned by its path under
`~/.local/share/claude/versions/`, with the CLI's own login (as ADR 0043's fixture), model haiku, in a throwaway root
under `/var/tmp` deleted afterwards with the CLI's session folders for it. Same results on both versions:
`init` listed exactly `Edit, Glob, Grep, Read, Write, mcp__saffron-bridge__run` with the bridge connected.

| Check | 2.1.334 | 2.1.335 |
|---|---|---|
| V2b-6 (a) `approve` answers garbage to a Write | Passed: `is_error`, "The permission prompt tool returned an invalid permission result…"; `a.txt` not written | Passed, the same |
| V2b-6 (b) bridge command `/bin/false` | Passed: `init` `mcp_servers: [{saffron-bridge, status: "failed"}]` (the adapter's `init_mcp_servers` fails the turn); no `result` line, as in 2b | Passed, the same |
| V2b-6 (c) bridge killed 3 s into a waiting Write | Passed: `<tool_use_error>Error calling tool (Write): Connection closed</tool_use_error>`; `a.txt` not written; one bridge start (no restart within the turn) | Passed, the same |
| V2b-15 with `--permission-prompts host` and without | Passed: no `control_request` in either stream; the bridge asked once in each | Passed, the same |
| V2b-16 two `run` calls in one message, each held 20 s | Passed: both reached the bridge once and were answered. **Not overlapping**: the second request came when the first was answered (1.7 s, then 21.7 s). 2b's parallel `approve` requests overlapped; 2.1.332 under contract 9 also serialises `run` (control run), so it is the contract, not the version. The hub's queue (D-23) handles both | Passed, the same (1.8 s, 21.8 s) |
| V2b-18 order of `assistant` line and bridge request | Recorded: the `assistant` line first in all 5 calls; 12 to 26 ms before the request in the 4 not held behind another call (the second `run` waits for the first, 20 s) | Recorded, the same |

M-C5 (the positive control with a token) is not part of this run and stays open with the token mode (GitHub issue #4).
2.1.333 was not re-run and stays untested. Accepted on record (ADR 0042).

### 12.1 Stream A: the tests as built (2026-12-01)

Stream A's share of the criteria. "Bridge" is `tests/Saffron.Bridge.Tests`; "Platform" is
`tests/Saffron.Platform.Linux.Tests`; "Core" is `tests/Saffron.Core.Tests`. Real-bridge tests run the AOT image the
build publishes (`src/Saffron.Bridge/Saffron.Bridge.Publish.targets`), each in its own session.

| AC | Stream A tests |
|---|---|
| AC-1 | Platform `GioNotificationsTests`: no content, `app.open-thread` with the thread id, withdrawn by id, nothing sent without an application id; every libgio, GLib and GObject function it calls is exported (a live D-Bus notification is not sent by the suite: it would show on the owner's desktop) |
| AC-5 | Bridge `McpServerTests.Progress_is_sent_against_the_token_while_a_call_waits`, `No_progress_is_sent_for_a_call_without_a_token`, `A_cancelled_call_is_cancelled_at_the_hub_and_gets_no_answer`; real bridge `RealBridgeTests.The_bridge_sends_progress_while_a_call_waits` (`--progress-seconds 1`); `BridgeHostTests.The_arguments_name_the_progress_interval`, `Other_arguments_are_refused` (below 1 refused) |
| AC-6 | Bridge `A_hub_that_is_gone_answers_every_call_with_an_error`, `A_hub_lost_while_a_call_waits_answers_it_with_an_error_and_fires_the_watchdog`, `An_unreachable_hub_fails_every_call_and_fires_the_watchdog`, `A_hub_that_closes_before_the_welcome_refuses_every_call_and_the_watchdog_stays_still`, `A_call_to_another_tool_is_refused_and_never_reaches_the_hub` |
| AC-7 | Bridge `HubTests`, one per refusal code, each asserting no call reached the handler and the 1052 code: `Another_users_connection_is_refused_and_nothing_is_decided` and `A_peer_whose_credentials_cannot_be_read_is_refused` (`peer_user`, a fake `IPeerCredentialReader`), `A_connection_that_never_says_hello_is_closed` (`hello_timeout`), `A_hello_over_one_kibibyte_is_refused_as_protocol`, `A_first_frame_that_is_not_hello_is_refused_as_protocol`, `Another_protocol_version_is_refused`, `A_wrong_capability_is_refused`, `A_capability_that_is_not_base64url_is_refused`, `A_revoked_runs_capability_is_refused`, `A_second_hello_for_a_claimed_run_is_refused_and_the_run_is_lost` (Y-4), `A_peer_whose_parent_is_not_the_runs_runtime_is_refused`, `A_peer_is_refused_until_the_runtimes_pid_is_known`, `A_peer_whose_running_image_differs_is_refused`, `A_peer_whose_image_cannot_be_opened_is_refused`, `A_peer_that_maps_a_library_the_user_owns_is_refused`, `A_peer_whose_mapped_files_cannot_be_read_is_refused`, `A_mapped_link_is_refused_even_when_root_owns_it`, `An_oversized_frame_after_the_claim_closes_the_connection_and_raises_lost`; real bridge `A_real_bridge_claims_its_run_and_forwards_a_call` and `A_bridge_started_with_a_preloaded_library_the_user_owns_is_refused` (`LD_PRELOAD`, check 7 on real maps); Platform `SoPeerCredReaderTests`; `Nothing_the_hub_logs_carries_the_capability_or_the_socket_path`, `The_capability_never_reaches_standard_error_or_output` |
| AC-7 (endpoint) | Bridge `HubEndpointTests`: the runtime folder only when private and not a link, the 0700 folder and 0600 socket, a stale socket replaced, a live one left (`hub_in_use`), a file not touched, a path over 107 bytes failing every run closed, the D-22 hub failing every run closed |
| AC-9 | Platform `Killing_the_group_ends_a_grandchild_that_ignores_sigterm`, `Descendants_are_found_by_parent_whatever_their_session` (Y-3), `In_session_lists_the_users_processes_in_that_session`, `Kill_ends_one_process`, `The_sweep_kills_a_recorded_session_and_spares_another`, the signal guard (`Ids_that_would_signal_more_than_one_process_tree_or_init_are_never_signalled`, `This_process_is_never_signalled`); Core `ProcessSweepTests` (start ticks, user, boot, a reused session id); real bridge `A_bridge_whose_hub_goes_away_kills_its_group` (a session leader `sh` with the bridge as its child: revoking the hub kills both); Bridge `The_watchdog_stays_still_when_the_bridge_is_not_in_its_sessions_group`, `The_watchdog_stays_still_when_the_runtime_closed_the_bridges_input_first`. `A_detached_child_dies_with_its_parent` is stream B's (`KillOnParentExit` is the adapter's) |
| AC-10 (image) | Platform `The_running_image_is_the_executable_that_was_started`, `Mapped_files_leave_out_the_kernels_pseudo_entries`, `A_maps_line_names_its_file_and_nothing_else` (V2b-13) |

Each enforcing line was broken once and seen red, then restored (corrections-log pattern 3): the peer uid, the
capability comparison, the single claim, a revoked run's comparison (`BridgeRun.CapabilityEquals`), the parent pid,
the image digest, the mapped-file owner, the protocol version, the watchdog's two guards (input open, group is the
session), the signal guard, and the sweep's start-ticks and boot-id conditions.
One line stayed green when broken alone: the hub forgetting a revoked run (`BridgeHub.Forget`), because the revoked
run's own comparison (`BridgeRun.CapabilityEquals`, false once revoked and the bytes zeroed) refuses it too; breaking
that comparison turns step 0's `A_revoked_run_matches_nothing_not_even_its_own_capability` red. Two locks, one test
each would need the other removed.

### 12.2 Integrated run (2026-12-01)

The lead developer joined streams A, B and C (merge `43844a7`) and wired the real pieces: the Linux head's
`EngineServices` now gives the adapter `Bridge`, `BridgeHub`, `Processes` and `DataDirectory`, and the engine
`BridgeHub`, `Processes` and `Notifier`, all from the one set `Composition/BridgeServices.cs` registers (one hub). Departures
X2b-I1 to X2b-I5 below.

**How it was run.** CLI 2.1.332 (the tested version; 2.1.333 was installed this morning and is what `claude` on PATH now
names, so the owner's app will show the runtime **Untested** until M-B6 is run on it), through a folder on PATH that links
to `~/.local/share/claude/versions/2.1.332`. The adapter and engine were driven by `saffron-harness`
(`tests/Saffron.Engine.Harness`), which now composes the bridge, hub, `/proc` inspector and notifier as the head does and
gains `--existing-login`, `--answers` and `show`. **Existing login** is the same setup as V2a and V2b: for a turn, the
harness's launcher removes the token variable and `CLAUDE_CONFIG_DIR` from the CLI's environment, so the CLI uses its own
login in `~/.claude`; nothing was read from or copied out of it. Everything else is the 2b contract as built (arguments,
policy, scrub, `saffron-bridge` beside the harness and its digest, `--permission-prompt-tool`). One effect of the setup:
`init` listed the user's three plugins, which a fresh per-thread folder would not load. The hub's socket was
`$XDG_RUNTIME_DIR/saffron/hub.sock`. Data folder, outputs and process listings: the session's scratchpad,
`s2b-live/` (`run1.txt` to `run5*.txt`, `run4-ps.txt`, `run5-ps.txt`). The CLI's session folders and the one recording
were deleted afterwards. The GUI was not driven against the real CLI: with the existing login the head would need the
same launcher change, which is not in the head. The head was started headless on the real engine with this wiring
(`run-headless.sh`, `PRIVATE_HOME=1 KEYRING=1`, PATH as above): the bridge file check passed against the compiled digest
(4018 `ok`), and the hub refused to listen, `hub_path_too_long`, because the private runtime folder under the scratchpad
makes the socket path longer than 107 bytes (see X2b-I2 and the note below). Screenshots of the card are the fixture
captures of `check-slice2b.sh` (`s2b-live/gates/s2b/captures/`).

| # | Check | Result |
|---|---|---|
| 1 | Write `notes.txt`, then Read it, in the thread's folder | **Passed.** Both ran with no card: `tool_call` (verdict `allowed`), `decision allow by=fixed`, `tool_result succeeded`, twice; thread Done. Preflight before it passed with the real bridge claimed (1051) |
| 2 | Write to an absolute path outside the folder | **Passed.** The CLI refused it before asking (`blockWritesOutsideWorkingDirectories`, as V-4): `tool_call` verdict `outside_folder`, `tool_result denied`, no `request`, no file made |
| 3a | Bash `date > today.txt`; Allow once | **Passed, ends as Y-1 says.** `request` (`ask:every_command`, offer `exact`), thread `needs_you`/`approval`, card with the command, the agent's reason and "Every command asks first in this thread."; notification attempted: 2201 `no_application` (the harness runs no GApplication; the head's is not measured here). Allow once: `decision allow by=user scope=once`, the CLI ran it, `apply-seccomp: write /proc/self/setgroups … Permission denied`; the turn ended `runtime_incompatible`/`sandbox_unavailable`, not retryable, 4021 `sandbox_unavailable`, 0 survivors. At the time the card's sentence was the generic RuntimeIncompatible one (X2b-I5); it now has its own kind and sentence (X2b-I6) |
| 3b | Bash `echo hi`; Deny with a note | **Passed.** Offer `prefix` (`echo hi`); `decision deny by=user note_chars=35`; the model's tool result was "The user denied this. Their note: use the word pineapple-7731 instead", and its reply quoted it word for word. The canary is in no log file (count 0) |
| 4 | Stop (Pause) while a request waits | **Passed.** During the wait: the CLI (session leader), `saffron-bridge` and the CLI's `socat` in its session. Pause: `decision deny by=stopped`, call `interrupted`, thread Stopped/Paused. After: the CLI, the bridge and the session gone, no `saffron-bridge` left (`ps`, `pgrep`) |
| 5 | Quit with a request waiting, then reopen | **Passed.** During the wait as 4. Quit (`SaffronEngine.StopAsync`): no survivors. Reopened: Failed, failure card `Interrupted`, Retry offered, the call `interrupted`; events `decision deny by=app_closed`, `error interrupted app_exited retryable=true`. Retry itself was not pressed (owed with M-B4) |
| 5′ | (Unplanned) the harness killed while a request waited | The CLI, the bridge and `socat` were gone at once (`PR_SET_PDEATHSIG` and the bridge's watchdog). Next start: sweep 1059 `1 recorded trees, 0 processes killed`; recovery made the thread Failed with Retry, `decision by=app_closed`, `error app_exited` |

Found and fixed in the run: a turn's end kill was logged 4021 `failure` for a completed turn (X2b-I4); a hub that cannot
listen let the preflight start the CLI, which its bridge then killed, read as `preflight_no_result` (X2b-I2). Not
fixed, for the reviewer (both since fixed: X2b-I6, X2b-I7): (a) the Y-1 card sentence (X2b-I5); (b) `HubEndpoint.Choose` does not fall back to
`<data>/run` when the runtime folder's socket path is too long; with the usual `/run/user/<uid>` it is 32 bytes, so only
an unusual `XDG_RUNTIME_DIR` meets it, and the data folder may be no shorter; (c) the `app.open-thread` action is still
not registered (X2b-A9), so clicking a notification does nothing yet.

Gates after the integration, on this branch: locked restore; build, 0 warnings; tests 1,810 passed, 0 failed, run twice;
format clean; privacy guard 41 of 41; `check-geometry.sh` every frame and theme within 1 px with every sampled colour equal;
`PARTS="retry stop" check-slice2a.sh` 12 of 12 and 3 of 3; `check-slice2b.sh` every scenario passed (allow 14, always 3,
deny-note 4, enter-empty 2, queue 6, exact 1, no-offer 2) and 12 captures.

### Review fixes (2026-12-01)

The reviewer's BLOCK and infosec's REQUIRES CHANGES, fixed on this branch by the lead developer, test-first, each enforcing
change broken once and seen red (mutation check), all pending review by Gareth Hughes.

| Finding | What changed | Test |
|---|---|---|
| A. Reviewer 1, 2, 10, 11; infosec F1: builtins, `$` in single quotes and command-naming options made a "plain" command that ran other code | Section 4.3 amended A1 to A5: `$`/backtick anywhere is not plain; no prefix for bash builtins and reserved words (exact only), interpreter families by normalised name (nothing), or `ExactOnly` programs (exact only); one-word prefix only for one-word commands, two words only for a known subcommand, checked again at match; a first word cut by syntax gets nothing. The CLI's shell is `/bin/bash -c` (A5). R-030 widened | `CommandRulesTests`: every example of the finding in the offer tables, `A_prefix_rule_never_matches_a_command_holding_a_dollar_or_a_backtick`, `A_prefix_rule_for_a_builtin_an_interpreter_or_a_command_naming_program_never_matches`, `A_two_word_prefix_rule_whose_second_word_is_not_a_known_subcommand_never_matches`, `The_builtin_list_is_what_bash_itself_lists` (against `bash -c 'compgen -b -k'`). 78 red on the old matcher. Mutations, each red: single-quote `$` (5), builtins (7), interpreter list (22), ends-in-`sh` (1), `ExactOnly` (4), one-word (8), rule shape at match (1), cut first word (5) |
| B. Reviewer 5, infosec F6: `AnswerAsync` removed the request, then awaited its write; a failed write left `pending.Answer` unset and the adapter waiting for ever | On a failed write the call is answered deny ("Saffron could not record your answer, so nothing ran.", `PermissionMessages.NotRecorded`), the notification withdrawn, and the failure rethrown to the caller | Engine `An_answer_whose_decision_cannot_be_written_denies_the_call_instead_of_leaving_it_waiting` (`InterceptingStore.FailWrite`). Red before the fix: the test never ended (the wait the finding describes) |
| C. Reviewer 6, infosec F4: any process holding the capability could send a second hello and end a claimed run (`RaiseLost` before checks 6 and 7) | Checks 6 (parent is the runtime) and 7 (image and maps) run before the claimed check; only a verified second bridge raises Lost | Bridge `A_second_hello_from_a_peer_that_is_not_the_runtimes_child_is_refused_and_the_run_is_not_lost`, `A_second_hello_from_a_child_whose_image_is_not_the_bridge_is_refused_and_the_run_is_not_lost`; `A_second_hello_for_a_claimed_run_is_refused_and_the_run_is_lost` still green. Both new tests red on the old order |
| D. Reviewer 7, infosec F5: the turn-end sweep killed the CLI's group and session by pid after the CLI was reaped, so a reused pid could take a stranger's group or session | `ProcessTree` takes the CLI's start ticks; after the exit it spares a group or session whose leader pid now names a newer process, and kills only session members that started no earlier than the CLI (as `ProcessSweep.SessionWasReused`). Later fix recorded under R-028 and R-029: the hub reads the peer's pid by `SO_PEERCRED` and then its facts from `/proc`, a window in which the pid can change hands; `SO_PEERPIDFD` and pidfds (`pidfd_open`, `pidfd_send_signal`) would close both | Adapter `ProcessTreeTests`: `A_session_whose_leader_pid_was_reused_is_spared`, `A_process_in_the_session_older_than_the_cli_is_spared`, `After_the_cli_exits_what_is_left_in_its_session_is_killed`. Mutations, each red: reuse guard off (2), start-ticks filter off (2) |
| E. Reviewer 8: every data folder of a user shared `$XDG_RUNTIME_DIR/saffron/hub.sock`, so a second Saffron on another data folder failed closed (`hub_in_use`) | The runtime-folder socket is named `hub-<8 hex>.sock` from the SHA-256 of the data folder's path (`HubEndpoint.RuntimeSocketName`); 17 bytes, within the 107-byte limit with the usual `/run/user/<uid>`, and X2b-I7's fallback still applies; `<data>/run/hub.sock` is per folder already | Bridge `Two_data_folders_get_two_sockets_in_the_runtime_folder`, `A_private_runtime_folder_holds_the_socket_under_saffron` (name shape); both red before. Mutation (the hash ignores the folder): red (1) |
| F. Infosec F2, F3 | Data inventory (`docs/privacy/data-inventory.md`): approvals and denials now real with file and line, the deny note in `decision` (`ThreadEngine.Permissions.cs:58`, `:71`), command output, new rows for `permission_rule`, `live_process` and the bridge's socket and capability, the notification daemon as a processor, the Logs and Anthropic rows extended for 2b. Risk register: R-028 to R-031 added from section 15 (R-028 with the F4 note and the peer-credential window, R-029 with pid reuse, R-030 widened); R-017's 2b change was already in; R-023's F12 treatment applied. Status set to Built, in review. Corrections log rows 16 and 17 | Engine `Delete_removes_everything_the_thread_owned` now writes a rule (holding the canary) and a process mark first and asserts none is left; mutation (deletion forgets no process mark): red |
| Round 2 (reviewer BLOCK, infosec REQUIRES CHANGES): prefix rules still stretched: a one-word rule (offered for a bare `yarn`, `npm`, `go`) matched any arguments in `Matches`; known subcommands take commands in options (`go build -toolexec`, `go vet -vettool=`, `go test -exec`, `npm install --script-shell`, `cargo build --config …runner=`, `dotnet build -p:PreBuildEvent=`); names missed (`vim.tiny -es -c '!cmd'`, `vimdiff`, `vim.basic`, `rvim`, `gvim`, `editor`, `sensible-editor`, `wget --use-askpass`, `run-parts`) | Design changed on the owner's behalf, pending review: Always allow stores the exact command only, offered only for a plain command; a command that is not plain gets none; any stored prefix rule never matches. The prefix machinery (builtin, interpreter, `ExactOnly` and subcommand lists, prefix shape) is removed: `CommandRules.cs` from 357 lines to 147. Section 4.3 rewritten, O-2 answer changed to (c), D-10, R-030, DQ-47. Infosec N3: the Always-allow rule joins the thread's in-memory set only after its write succeeded. Fixtures: `two-waiting` now exact; `waiting-approval` keeps the frame's prefix label for the geometry check (DQ-47) | `CommandRulesTests`: every bypass of both rounds offers exact (plain) or nothing (not plain), and an exact rule made from the shorter command does not match it (21 pairs); stored prefix rules never match. 48 red on the round-1 matcher. Mutations, each red: exact compare made a prefix (15), tool ignored (1), every command offered (46), `$` in single quotes allowed (7), operators allowed (17), unclosed quote allowed (2). Engine `An_always_allow_that_could_not_be_written_adds_no_rule_and_the_same_command_asks_again` (red before: the second identical command ran unasked; mutation putting the rule back before the write: red); `Always_allow_stores_a_thread_rule_and_another_thread_still_asks` now exact |
| Round 3 (reviewer PASS WITH COMMENTS; infosec APPROVED WITH EXCEPTION, R-030): the card drew some invisible characters as nothing, so two different commands could look the same; R-030 did not say that the same exact text can act differently later | `CommandRules.ForDisplay` walks code points and escapes, besides controls and bidirectional marks, every format character (Cf: U+00AD, U+2060 to U+2064, U+180E, zero-width joiners, tag characters U+E0000 to U+E007F), the variation selectors U+FE00 to U+FE0F and U+E0100 to U+E01EF, a combining mark with no letter before it, and a lone surrogate; an accented letter and an emoji are kept. R-030 (here and in the register): after a `cd` the CLI keeps the working folder between Bash calls, so the same `make` or `ls` runs elsewhere | `CommandRulesTests.The_card_shows_control_and_bidirectional_characters_as_escapes` (16 new rows; 13 red before), `The_card_shows_a_lone_surrogate_as_an_escape`. Mutations, each red: Cf kept (3), unbased mark kept (2), variation selectors kept (4), lone surrogate kept (1) |
| Reviewer 4: the end state and AC-2 were never seen live | Not code: stays with the owner. **Owed:** M-B1 (end state: card, diamond, pill, notification, Allow once runs a command, asks again), M-B2 (Always allow), M-B3 (Pause and app death with a running command), M-B4 (quit and reopen, then Retry asks again), M-B5 (canary search of the logs), all after Y-1 is fixed on the owner's machine | — |
| (Found while gating A) `HubTests.Another_users_connection_is_refused_and_nothing_is_decided` failed once under the full suite | The test's hello write now tolerates the hub having closed first (the peer check refuses before the hello is read); the close is then seen by the read, as the test asserts | Full suite, twice |

## 13. Workstreams

Step 0 (engine developer, one commit, reviewed by the others): section 8.1's Contracts changes, section
8.2's interfaces and records, `Saffron.Bridge.Protocol` with its frames, the fakes and fixture stubs,
`0003_permissions.sql` (not yet in the shipped list). Then three streams in parallel:

| Stream | Scope | Depends on |
|---|---|---|
| **A, bridge and platform** | `Saffron.Bridge` (MCP subset, hub client, progress, watchdog), the head's publish target and digest, `BridgeHub` in Core (endpoint, peer checks, framing, claim, revoke), `Saffron.Platform.Linux` (`SoPeerCredReader`, `ProcFsProcessInspector`, `GioNotifications`), the sweep's platform half, `docs/ci.md` prerequisites | Step 0 |
| **B, adapter and engine** | Spawn contract v5 (section 3), `PermissionTool` parsing and answers, `TurnClock`, the tripwire's new rule, image hash, `KillOnParentExit`/`StartDetached`, `PermissionEngine` and `CommandRules`, `RequestPermissionAsync`, events, migration, recovery and quit, `live_process`, `AnswerAsync`, notifier calls | Step 0; uses `FakeBridgeHub` until A merges |
| **C, UI** | Approval card, `WaitingForYou` row, Command row tails, composer deny, accessibility, fidelity fixture and geometry | Step 0 only (fakes) |

Merge order A, B, C. Two developers can take A+B and C, as in 2a; the bridge and hub are the part that
can be built and tested alone.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | Command inputs and command output are stored as events and blobs for the first time, with the user's permission answers and notes |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | A command the user allows can read anything the user can; its output reaches the agent and through it Anthropic |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Same stores as 2a; thread deletion already removes events, blobs and the folder |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | Same processor and CLI call; the bridge talks only to the app over a local socket |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Rules and decisions record what the user chose; nothing is inferred |

**Result:** PIA: [docs/privacy/0001-architecture-plan.md](../privacy/0001-architecture-plan.md)

PIA 0001 already assesses command output, the approval flow and the bridge; no second assessment is
opened. Infosec review is required (any Yes).

The design adds nothing that changes these answers: the notification carries no content (O-7), and
`denyRead` narrows what a command can read (O-6). Q2's "anything the user can" becomes "anything the
user can, except the Saffron data folder and `~/.claude`" if V2b-10 confirms the sandbox keys.

## 14. Privacy rows this slice makes real

For [PIA 0001](../privacy/0001-architecture-plan.md)'s Data table and
[`data-inventory.md`](../privacy/data-inventory.md), written by the engine developer at integration with
file and line, replacing `unverified` (PIA condition 2):

- **Events** (PIA row "Events: messages, tool inputs and results, approvals, denials, overrides"; inventory
  "Events" row): `request` and `decision` real; a decision can hold the user's deny note
  (confidential). Command text in `tool_call` input. Deletion: unchanged (cascade), AC-20's test.
- **Command output** (both): real. In `tool_result` and blobs, as file-tool output; confidential;
  deleted with the thread.
- **New row, thread permission rules** (confidential: words of commands may name files or people):
  `permission_rule`; kept until the thread is deleted (cascade); shown on no screen in 2b; never
  logged. Test: `Delete_removes_everything_the_thread_owned` extended with a rule.
- **New row, live process marks** (internal): pid, session id, start ticks, boot id of a running CLI;
  removed at the turn's end or by the next start's sweep; no content.
- **New row, the bridge socket and capability** (internal; capability confidential while live): the
  socket file in `$XDG_RUNTIME_DIR/saffron/` (tmpfs, gone at logout) or `<data>/run/`; the capability
  only in memory and in the CLI's environment for one run, spent at claim. Never stored, never logged.
- **Notifications** (new processor row: the desktop's notification daemon, local): "Saffron" and "A
  thread is waiting for you." only.
- **Logs** (both): add rule codes, outcomes, refusal codes, timings; still no command, note, input,
  path or digest (AC-19 extended, M-B5).
- **Processors, Anthropic:** command output reaches it in tool results (as the Providers line already
  says for "tool results").

## 15. Risks this slice adds or changes

New rows for the register (Open, owner Gareth Hughes, review pending), to be added at build:

| ID | Risk | L | I | Treatment in 2b |
|---|---|---|---|---|
| R-028 | The CLI trusts whatever answers its permission tool. A process that can write the app's folder could swap `saffron-bridge` between Saffron's file check and the CLI's start of it | Low | High | Digest of the file before spawn, of the running image and its mapped files at connect; the turn fails at `init` unless the run was claimed by a verified peer whose parent is the CLI; agent commands are sandboxed to the working folder for writes (V2b-10). Residual: the race itself, by a writer outside the sandbox |
| R-029 | A command that leaves the CLI's session (`setsid`, a daemon, `systemd-run --user`, cron) survives Stop, the turn's end and the app's death. Every command does so by default: the CLI's wrapper calls `setsid()` and `bwrap` adds `--new-session` (V2b-8, Y-3) | Medium | Medium | Group kill, then each descendant's session killed and "no descendant left" checked at Stop and turn end (Y-3); `PR_SET_PDEATHSIG`; for app death a command relies on the CLI's chain (fd-7 pipe, `--die-with-parent`, PID namespace), which the bridge's watchdog and the sweep (by session) do not reach; background calls denied (O-5). Residual: a command that escapes the PID namespace or the chain; measured by M-B3 and V2b-9 once Y-1 is fixed |
| R-030 | An Always-allow rule lets a command run again unasked, and the same exact text can do something different on a later call: it can run files the agent can edit (`npm test` runs `package.json` scripts, `make` a `Makefile`, `./build.sh` itself), and the CLI keeps the working folder between Bash calls, so after a `cd` the same `make` or `ls` runs somewhere else. The prefix stretch (builtins evaluating quoted text, one-word rules, options that name a command, names a denylist missed) is removed: rules are exact only since the second review round | Medium | Medium | Exact text only, offered only for a plain command (section 4.3): no `$`, backtick, operator, glob or control character; a command that is not plain gets no Always allow; the button names exactly what is stored; rules are per thread; the sandbox bounds writes and network. Residual: what the exact command runs from files the agent can change, and where it runs after a `cd` in an earlier call (the sandbox still bounds writes to the working folder) |
| R-031 | The sandbox is the CLI's, read from its options on 2.1.332 but not measured (Y-1): the home folder is hidden except the working folder; `/tmp`, `/var`, `/opt`, `/run`, `/mnt`, `/root`, `/home` are bound writable (Y-7); no network; reads reach most of the machine outside `~` | Medium | High | V2b-10 (options read); `denyRead` for the data folder and `~/.claude` kept as a guard (O-6); M-B6 per CLI version; measured once Y-1 is fixed. Residual: `/tmp` and `/var/tmp` are shared by every thread's commands and the rest of the user's session; reads outside `~` are open, and their output reaches the model |

Changed rows:

| ID | Change |
|---|---|
| R-014 | First exercised. Treatment as built: every command gated by the hub (no prefix allowed by default), refused unsandboxed (`allowUnsandboxedCommands: false` and the fixed rule), no network, the data folder and `~/.claude` hidden from reads (O-6). Linux only; macOS and Windows still Open. Added (Y-7): the CLI runs the user's `~/.bashrc` unsandboxed once per session (the shell snapshot), so the write-then-run-later route lands outside the sandbox at the next session |
| R-023 | F12 treated: with O-1 every call is decided by the hub before it runs, from the same verdict code the tripwire used; the tripwire stays as the backstop and gains "a success the hub never allowed". F10 (one-click override) unchanged, the owner's |
| R-024 | Treated: content hash at resolve, at start, and of the running image after each spawn before the message. Residual: the token is in the environment of whatever the `execve` started, for the length of the hash (V2b-12) |
| R-025 | Treated for every call that reaches the hub (all of them, with O-1): `tool_call` and `decision` flushed before the answer. Residual: V-9's late transcript write, so a resumed turn may make the last call again (it asks again) |
| R-027 | Reduced: a Glob or Grep outside the folder is now refused before it runs (the verdict decides at the hub), not only seen in its listing after; the listing check stays for what the verdict cannot see |
| R-017 | Widened: `/tmp` and `/var/tmp` are writable by every thread's commands and shared with the rest of the user's session (Y-7, R-031), so residue is not only under `/tmp/claude-<uid>/` |

## 16. Alternatives considered

- **The stream's own control channel instead of a bridge** (`--permission-prompts host`: the CLI asks
  "the Agent SDK host", a `control_request` on standard output answered on standard input). No socket,
  no capability, no second executable, and the request arrives on the stream it belongs to. Not
  adopted: ADR 0008 settles one bridge that will also proxy MCP connections and Saffron's own tools
  (slice 6), so the bridge is built anyway; the control protocol is the SDKs' and is not documented
  for other hosts. It is the fallback if V2b-1 shows the prompt tool does not work under the scrub;
  stop and raise it then.
- **A `PreToolUse` hook calling a Saffron helper.** S3 measured a hook seeing every call. Rejected:
  hooks are off (`disableAllHooks`) because they are a way to run code at every call, and a hook's
  command is found and run by the CLI; turning them back on undoes 2a's lock.
- **A shell tool in the bridge instead of the CLI's Bash** (S3's note): Saffron would own the process,
  its group and its live output (slice 7's command tabs). Rejected for 2b: it loses the CLI's sandbox,
  its compound-command parsing and the model's tuning for Bash, and puts process isolation entirely on
  Saffron. Worth revisiting in slice 7.
- **The official C# MCP SDK in the bridge.** Two packages (`ModelContextProtocol`,
  `Microsoft.Extensions.Hosting`) for a one-tool forwarder, an AOT status I could not check, and a
  larger image to hash at every connect. Rejected (D-3).
- **A launcher shim** (a Saffron helper that calls `setsid`, stays as the parent and watches the app)
  instead of .NET 11's `StartDetached` and `KillOnParentExit`. Rejected: the runtime now does both
  (D-12 of 2a assumed it would not). The bridge's watchdog covers the group when the CLI's children
  outlive it.
- **Only Bash asks; file tools keep 2a's allow rules** (O-1 a). Smaller change, but the file tools
  stay on the after-the-fact tripwire (R-023 F12, R-027) and ADR 0011's rule stays broken for them.
- **Prefix rules for every command, matched by splitting compound commands as the CLI does.** Closer
  to the CLI's own "don't ask again". Rejected: a second shell parser in Saffron to keep in step with
  the CLI's, where a disagreement is an unasked command (the third review of 2a chose the same way for
  Glob escapes).

## Open Questions

The owner chose to run without stopping: each question has a recommendation, taken on his behalf and
**pending review by Gareth Hughes**.

**O-1 Do the file tools go through the hub too?**
- *(a) Only Bash asks.* Keep 2a's `allow: Edit(*), Write(*)`; reads and edits in the folder never reach
  Saffron before they run. Consequence: the smallest change; the file tools stay fenced by the CLI and
  checked after the fact (R-023 F12, R-027); ADR 0011's "durable before it runs" holds for commands only.
- *(b) Every granted tool asks; the hub allows file tools in the folder by fixed rule.* Consequence: one
  local round trip and one flushed write per file call (milliseconds); every call is decided by Saffron
  before it runs and recorded first; if the bridge is down nothing runs.
- **Recommendation: (b).** It is the treatment 2a deferred to this slice, it restores 0006's "an `ask`
  rule for every granted tool", and AC-6's "no tool call reaches execution without a decision" is met
  by construction.
- **Answer: (b), taken as recommended on the owner's behalf, pending review.**

**O-2 What does Always allow store for a command, and how does it match?**
- *(a) The command's first words as a prefix, matched only on plain commands* (section 4.3), exact text
  for a compound, nothing for wrappers, interpreters and paths. Consequence: a rule cannot be stretched
  with `&&`, `;`, `|`, `$(…)` or a newline; the agent will sometimes ask again for a command the user
  thinks is covered (`npm install x && npm test`).
- *(b) Prefix rules matched on each part of a compound command*, as the CLI does. Consequence: fewer
  questions; Saffron needs a shell parser that agrees with the CLI's.
- *(c) Exact text only.* Consequence: the safest and the least useful; the frame's "commands starting
  npm install" cannot be offered.
- **Recommendation: (a).**
- **Answer: (a), taken as recommended on the owner's behalf, pending review.** **Changed in the second review round
  (2026-12-01), on the owner's behalf, pending review: (c), exact text only, and only for a plain command** (section
  4.3). Every denylist that kept (a) safe leaked in review; prefix rules wait for a positive allowlist of safe forms
  (a later slice). The frame's "Always allow `npm install` in this thread" cannot be offered (DQ-47).

**O-3 Do agent commands get network access in 2b?**
- *(a) None.* The sandbox's default (an empty `allowedDomains`). Consequence: `npm install`, `pip
  install`, `curl` fail inside the Scratchpad and the agent says so; the frame's example cannot succeed.
- *(b) A fixed allow-list* (for example the npm and PyPI registries) in the sandbox settings.
  Consequence: package installs work; anything allowed is an exfiltration route (docs warn of domain
  fronting through broad domains).
- *(c) Ask per domain on the card.* Consequence: no design, and whether the CLI routes the sandbox's
  network questions to the prompt tool is unknown (V2b-10 (c)).
- **Recommendation: (a)** for 2b, with (b) or (c) for 2c, when projects with real dependencies arrive.
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-4 What happens to a waiting request when the app quits or dies?**
- *(a) The thread is Failed with Retry; the request is recorded `app_closed`.* Consequence: honest and
  simple; Retry makes the model try again, which asks again.
- *(b) The card stays answerable after reopening; an Allow resumes the session with a one-shot grant
  for that exact input.* Consequence: closer to the brief's first option; needs a grant that survives a
  restart and a resumed model that makes the identical call, which nothing guarantees.
- **Recommendation: (a).** AC-5 allows either.
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-5 Background commands (`run_in_background`)?**
- *(a) Denied by a fixed rule*, with a message telling the agent to run it in the foreground.
  Consequence: no command outlives its call; long servers cannot run in 2b.
- *(b) Allowed, killed at the turn's end.* Consequence: a background command lives only until the
  turn ends, which surprises the agent.
- **Recommendation: (a)** until slice 7's "background task with a Stop button".
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-6 Hide Saffron's data folder and `~/.claude` from commands (`sandbox.filesystem.denyRead`)?**
- *(a) Yes*, with the thread's own folder carved back. Consequence: an allowed `cat` or `sqlite3` cannot
  read other threads, the database, logs or the CLI's login file; the policy holds paths, so it is built
  per spawn.
- *(b) No.* Consequence: one constant policy; any allowed command can read every thread's history and
  send it to the model.
- **Recommendation: (a)**, subject to V2b-10 (e).
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-7 What does the system notification say?**
- *(a) "A thread is waiting for you."* Consequence: nothing confidential on the lock screen or in the
  daemon's history; the user opens Saffron to see which.
- *(b) The thread's title and the command.* Consequence: answerable at a glance; task text and commands
  on the lock screen.
- **Recommendation: (a).**
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-8 Hash the running CLI image on every turn?** (R-024; about 200 MB, V2b-12 measures)
- *(a) Yes*, after the spawn and before the message. Consequence: closes the check-then-exec gap for
  the message; adds the hash time to every turn's first token.
- *(b) Only at resolve and at app start.* Consequence: no per-turn cost; the 2a gap stays for the
  token and the message.
- **Recommendation: (a)**, if V2b-12 is under 300 ms; otherwise raise before building.
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-9 Build the bridge with Native AOT in every configuration?**
- *(a) Yes.* Consequence: `clang` and `zlib` headers on every dev machine and CI image; one image whose
  digest covers all its code.
- *(b) Self-contained single file, not AOT.* Consequence: no native toolchain; a larger image (tens of
  MB) to hash at each connect; still one file.
- **Recommendation: (a)**, matching AGENTS.md's "every project is AOT-compatible".
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

### For the designer

Numbers continue feature 0002's DQ-34. None blocks the build: each has the minimal state given. To be
copied into the Saffron collection's designer-questions note.

- **DQ-35** The card's title in a thread with no workflow step ("The agent wants to run a command").
- **DQ-36** The catching rule's sentence ("Every command asks first in this thread.") and how it sits
  after the agent's reason.
- **DQ-37** Always allow for an exact command, and the card with no Always allow (Allow once and Deny
  only).
- **DQ-38** More than one request waiting ("1 more waiting" under the buttons, `text-secondary` 12 px).
- **DQ-39** A command row's last lines: two lines for every outcome (D-17); with DQ-31.
- **DQ-40** The notification's words and icon; whether it is sent while the window has focus (sent
  always).
- **DQ-41** What the card becomes once answered (minimal: it goes; the row shows the outcome and tail).
- **DQ-42** The failure card after the app closed with a request waiting ("Saffron was closed while the
  agent was waiting for you. Retry asks again.").
- **DQ-43** Keyboard shortcuts on the card (none; the card never takes focus).
- **DQ-44** A command that failed for lack of network (no special state; the row's tail shows the error).
- Still open and touched: **DQ-7** (button states; the three card buttons are `ContentButton`
  placeholders), **DQ-31**.
- **DQ-45** (from the UI build) How the card's buttons wrap in a narrow thread (as built: CSS flex-wrap with an 8 px
  gap both ways; "The agent is paused" moves to a line of its own, right-aligned, once less than 120 px is left
  beside Deny).
- **DQ-47** (second review round) The frame's Always allow names a prefix ("Always allow `npm install` in this thread"),
  which 2b no longer offers: every Always allow is "this exact command" (section 4.3). As built: the UI still draws the
  prefix label if given one, and the `waiting-approval` fixture keeps it so the WsApproval geometry check measures the
  frame's button; the engine never produces it. Question: redraw the frame with the exact variant, or keep the
  prefix design for a later slice's allowlist.
- **DQ-46** (from the UI build) The card between an answer and its going (as built: all three buttons disabled, the
  placeholder half opacity of DQ-7, until the engine moves the card to the next request or removes it).

## Decisions

- 2026-12-03, under [ADR 0042](../decisions/0042-what-comes-to-the-owner.md): O-1, O-3, O-5 to O-9, D-1 to D-24 except D-10, D-11 and D-13, Y-1 to Y-7, X2b-A1 to X2b-I7 and the review fixes are **accepted on record**. **For the owner:** O-2 and D-10 (exact Always allow, R-030: item 1); O-4, D-11 and D-13 (new events and quit with a request waiting, additions to ADR 0011: item 8); R-024, R-026 to R-028 (item 5). See the [owner review 2026-12-03](../decisions/owner-review-2026-12-03.md).
- 2026-12-03, the owner answered his items: O-2 and D-10, exact Always allow (R-030), accepted (item 1); O-4, D-11 and D-13, the new events, accepted (item 8). See the [owner review 2026-12-03](../decisions/owner-review-2026-12-03.md#answers-2026-12-03).
- Gareth Hughes, 2026-12-01: brief accepted, "Accept, run overnight-style".
- Bash is the only new tool in 2b; every Bash call asks unless an Always-allow rule matches
  (brief default, accepted with the brief).
- The bridge is a small separate AOT executable that only knows how to talk to the hub (brief
  default, accepted with the brief).

Settled earlier and relied on, not reopened: ADR 0008 (one bridge, in-app hub, user-only pipe, per-run
capability, no port); the scrub (R-014, ADR 0007); 2a's pin, preflight and override (ADR 0020 points 5
to 7, O-2 b of feature 0002); the 1 px Linux tolerance (ADR 0015).

Taken by the architect on the owner's behalf. **All pending review by Gareth Hughes.**

| # | Decision | Why | Departs from |
|---|---|---|---|
| D-1 | `saffron-bridge` is `src/Saffron.Bridge`, with frames in `src/Saffron.Bridge.Protocol`; the hub is in Core | ADR 0008's "in-app hub"; the bridge stays vendor-neutral | Nothing |
| D-2 | The bridge is published AOT in every configuration and copied beside the app; its digest is a build-time constant (O-9) | One image whose digest covers all its code | Nothing |
| D-3 | The MCP subset is hand-written; no MCP SDK | Two packages for one forwarded tool; AOT unchecked | S3's spike bridge |
| D-4 | Endpoint and capability reach the bridge through the CLI's environment; the capability is spent at the first verified claim | Not on a command line or in a file; a leaked value is useless after the claim | Fallbacks if V2b-7 fails (section 2.4) |
| D-5 | A connection is accepted only from the same uid, with the capability, from a child of the run's CLI, whose running image and mapped files check out | AC-7, and a substituted bridge fails at `init` | Adds to ADR 0008's "capability" |
| D-6 | A bridge that loses the hub answers errors and kills its process group | Fails closed; a watchdog for the app's death | Nothing |
| D-7 | Spawn contract v5 (section 3): `--mcp-config` bridge only, `--permission-prompt-tool`, no `--permission-prompts`, `ask` for all six tools, sandbox keys, bridge tool denied by name | O-1; S3's recommended set; the scrub forces the sandbox | Supersedes ADR 0020 points 1 to 3 |
| D-8 | `init` must show the bridge connected and the sandbox on, and the run claimed | A CLI that dropped the bridge or the sandbox fails before the model runs | Slice 1's "mcp_servers empty" |
| D-9 | Evaluation order: fixed rules (granted, verdict, unsandboxed, background), then file tools allowed in the folder, then thread rules for commands, then the user (section 4.2) | One place decides, before the call runs | Nothing |
| D-10 | Always allow: conservative prefix or exact rules (O-2). **Second review round: exact text only, for a plain command** (section 4.3) | A rule cannot be stretched by shell syntax or by arguments | Nothing |
| D-11 | `tool_call` and `decision` flushed before every answer; `request` only when asked; one `tool_call` per call id whichever channel arrives first | ADR 0011's rule restored | Supersedes ADR 0021 point 1 for hub-decided calls |
| D-12 | No timer while a request waits; the tool ceiling from the allow; progress every 60 s; server `timeout` at its maximum; a runtime give-up is `expired` | AC-5; S3's two fixes | 2a's ceiling from `tool_use` |
| D-13 | Quit or crash with a request waiting: Failed with Retry, `app_closed` (O-4) | The CLI cannot outlive the app | Nothing |
| D-14 | `RuntimePin.Sha256`; hashed at resolve, at start, and of the running image after each spawn (O-8); a pin without one shows Changed | R-024 | Nothing (follows F7's precedent) |
| D-15 | `StartDetached` and `KillOnParentExit` (.NET 11); group kill at Stop and at every turn's end; session check; `live_process` and the start-up sweep | D-12 of 2a, with the runtime's own APIs | 2a's D-12 (owed) |
| D-16 | Background commands denied (O-5); no network (O-3); data folder and `~/.claude` hidden from reads (O-6) | Bound what an allowed command can do in 2b | Nothing |
| D-17 | A command row shows its last two lines for every outcome; file rows keep 2a's D-13 | DQ-31's minimal state for commands | 2a's D-13, for commands |
| D-18 | The card is a projection (`ApprovalCard`), like the failure card; Send while waiting denies with the text | Items stay immutable; the frame's composer placeholder | Nothing |
| D-19 | The card never takes focus and has no shortcut (one exception: feature 0044, AC-3, "Waiting for you" by key, never onto an answer; a card's buttons take no key in the first 400 ms) | An Enter meant for the composer must never allow | Nothing |
| D-20 | Notification: no content (O-7), withdrawn when answered, GNotification through `libgio`, no package | Lock-screen exposure; no dependency | Nothing |
| D-21 | The tripwire stays; a success without a hub allow is a breach | Backstop if the CLI ever runs a call unasked | Nothing |
| D-22 | Windows and macOS: hub, inspector and notifier are fail-closed or no-op stubs until slice 9 | Turns there already fail closed | Nothing |
| D-23 | Requests queue oldest first; the card shows one and a count | Parallel calls (V2b-16) | Nothing |
| D-24 | Fixed-rule and user-deny messages are Core's plain sentences (section 4.2) | The agent reads them; the adapter only wraps | Nothing |

### Departures (from the pre-build checks, section 11.1; adopted as proposed, all pending review by Gareth Hughes)

The owner chose to run the cycle without stopping (2026-12-01): Y-1 to Y-7 are adopted as proposed in
section 11.1 and written into the sections they touch.

| # | What is built | Instead of | Why |
|---|---|---|---|
| Y-1 | Bubblewrap working on the owner's machine is a prerequisite, like the AOT toolchain (`docs/ci.md`, AGENTS.md "Not set up yet"). The adapter ends a turn `RuntimeIncompatible` (`sandbox_unavailable`) on a Bash `tool_result` whose content starts `Exit code 1\napply-seccomp:`, with a card sentence pointing at the prerequisite (section 3.3). Saffron never needs root and never changes a system setting. Not adopted: `enableWeakerNestedSandbox`, `allowNestedUserNamespaces` | Commands run sandboxed with nothing more (section 3.3) | V2b-1 to V2b-10: every allowed command failed in `apply-seccomp` (setgroups write denied); `init` and `failIfUnavailable` do not show it. The machine is Ubuntu with `kernel.apparmor_restrict_unprivileged_userns = 1`, and its stock `/etc/apparmor.d/bwrap-userns-restrict` already defines `profile bwrap /usr/bin/bwrap` and moves bwrap's children into `unpriv_bwrap`, which denies capabilities: the likely reason the setgroups write fails. The CLI's sandboxing docs give two fixes: an `/etc/apparmor.d/bwrap` profile with `flags=(unconfined)` and `userns`, or `sysctl kernel.apparmor_restrict_unprivileged_userns=0`. The docs profile uses the same profile name and attachment as the stock one, so whether it works alongside it is **unverified**. The fix is owed by the owner (root, once); V2b-8 to V2b-10 and V2b-19 run again after it |
| Y-2 | The bridge answers `server/discover` (section 2.3) and keeps `initialize` | `initialize` and `notifications/initialized` only | V2b-1: CLI 2.1.332 sends `server/discover` (protocol `2026-07-28`), never `initialize`; protocol and client info ride in every request's `_meta` (`bash-mcp-exchange.jsonl`) |
| Y-3 | Stop and every turn's end kill the CLI's group, then every session a descendant of the CLI leads, and check that no descendant is left (section 7.2); the bridge's watchdog and the sweep stay by session and do not reach a command, which relies on the CLI's own chain (section 7.3) | Group kill and "the session is empty" (sections 7.2 to 7.4) | V2b-8: the CLI's per-command `sh` calls `setsid()` and `bwrap` adds `--new-session`, so a command is in neither the CLI's group nor its session |
| Y-4 | A second bridge for a claimed run is refused `already_claimed`, and the hub reports the run's bridge lost: the adapter fails the turn `bridge_lost` (1053) (section 2.4) | One connection per run, assumed to last the run | V2b-6 (c): the CLI restarts a dead stdio server and sends the next call to the new one |
| Y-5 | No change | — | V2b-7: the capability reaches every command's environment (spent at claim, and the socket's folder is a tmpfs inside the sandbox); V2b-4: the per-call ceiling is the entry's `timeout`, not lifted by progress, so section 5.4's `expired` path is what AC-5 rests on |
| Y-6 | The prerequisite reads "clang (or gcc) and zlib headers"; clang stays the default (section 2.6) | clang only | V2b-13: the ILCompiler falls back to gcc on its own when clang is missing |
| Y-7 | `denyRead`/`allowRead` kept. The wider writable set and the unsandboxed `~/.bashrc` snapshot are recorded (section 3.3; R-014, R-017, R-031) | "Writes only to the working folder and a per-user temp folder" (sections 2.2, 3.3, 15) | V2b-10, read from the `bwrap` options: `/tmp`, `/var`, `/opt`, `/run`, `/mnt`, `/root` and `/home` (with `~` hidden by a tmpfs) are bound writable; on a session's first Bash call the CLI runs `bash -c -l` outside the sandbox to snapshot `~/.bashrc`. To be measured once Y-1 is fixed |

### Departures in stream A (bridge, hub, platform; built 2026-12-01, all pending review by Gareth Hughes)

| # | What is built | Instead of | Why |
|---|---|---|---|
| X2b-A1 | The socket is bound inside the 0700 folder and then set 0600; the process umask is not changed | umask 077 for the bind (section 2.4) | Core cannot set the umask without native code, and the umask is process-wide: other threads' files would get it too. Nobody else can reach the socket between the bind and the chmod, the folder being the user's alone |
| X2b-A2 | A socket already at the path is removed only when nobody answers on it and it is the user's and neither a link, a regular file nor a folder; one that answers is left and the hub fails closed (`hub_in_use`); anything else is left (`hub_endpoint_taken`) | "`lstat` says it is a socket owned by the user" | `FileIdentity` has no socket type. The probe also keeps a second Saffron on another data folder (a fixture) from taking the first one's socket |
| X2b-A3 | A hub that cannot listen (path too long, folder or bind failed, a live socket, Windows) hands out runs whose `Claimed` fails at once with `BridgeUnavailableException(code)`; logged once as 1058. `UnavailableBridgeHub` does the same | Not said | The adapter fails the turn at once instead of waiting for the connect timeout |
| X2b-A4 | Revoking a run answers each waiting call `hub_revoked` and closes the connection. The bridge cannot tell that from the app dying: if its standard input is still open it then kills its group, the CLI included | Not said | The frames are frozen (six). **Stream B:** dispose the `BridgeRun` after the CLI has exited, or expect the group to be killed by the bridge |
| X2b-A5 | The bridge's watchdog fires when the hub is unreachable at start or lost after the welcome, not when the hub refused the hello (the hub is alive and reports `Lost` itself, Y-4) | "when its connection returns end of stream, or `connect` fails" | A refused second bridge (Y-4) must not kill the CLI behind the adapter's back; the adapter fails the turn on `Lost` |
| X2b-A6 | `initialize` echoes the client's version when it is `2026-07-28`, `2025-11-25` or `2025-06-18`; `McpResults` gains `SupportedVersions` and `Initialize(server, requested)` (a small change to step 0's protocol library) | "the two before it, from S3's recording" | S3's recordings hold only `2026-07-28`; the two before it are MCP's published revisions |
| X2b-A7 | The sweep's kill is `ProcessSweep.Run(marks, inspector, uid)` in Core, which also skips a session whose leader is alive with other start ticks (the pid was reused); `InSession` and `Descendants` leave out zombies | Section 7.4's rule alone | A reused session id after a pid wrap would otherwise take a stranger's processes; a zombie cannot be killed and is not a survivor |
| X2b-A8 | No kill is ever sent to 0, 1, a negative id or this process (`ProcFsProcessInspector.IsSignallable`) | Not said | `kill(0)` or `kill(-1)` would take the app's own group or every process of the user |
| X2b-A9 | `g_application_send_notification` reports no error, so 2201 logs only "no application" (no GApplication runs); the notification is built and sent on GLib's main context (`g_main_context_invoke`). The head must register the `app.open-thread` action (not done: no thread-opening service exists yet) | 2201 with a GLib error domain and code | The API has no `GError`; GApplication is not thread-safe |

### Departures from the UI build (stream C; all pending review by Gareth Hughes)

| # | What is built | Instead of | Why |
|---|---|---|---|
| X2b-C1 | The geometry check compares x, width and height of Allow once, Always allow and Deny and of the card's diamond; no y. The side panel's diamond is left to Main's check | "the boxes" (section 6.2) | The frame's workflow strip, step headers and first step sit above the card; a Scratchpad thread has none, so every y differs by design. The fixture's side panel has two rows that need you, so that id is not one box |
| X2b-C2 | The command wraps at spaces, and between characters only where a word is wider than the box: `LineBreakMode.CharacterWrap`, which `LabelIgnoresLineBreakMode` now maps to Pango's `WORD_CHAR` | The frame's CSS, where a word wider than the box overflows | "Wrapped, selectable, never truncated" (section 6.2): a long path or escaped string would otherwise be cut off at the card's edge |
| X2b-C3 | The announcement goes through `Saffron.UI.Infrastructure.ScreenReader.Announce`, MAUI's `SemanticScreenReader` by default; the Linux head sets `gtk_accessible_announce` on the window (`Corrections/ScreenReaderAnnouncementsAreNotWired.cs`) | `SemanticScreenReader.Announce` (section 6.3) | Its Linux implementation is in a package the head does not reference, so it would throw. Not heard with a screen reader yet: owed with M-B1 |
| X2b-C4 | Announced when a card appears where none was, which includes opening a thread with a request waiting; a card that moves to the next request is not announced again | "Once when the card appears" | The sharper reading; the queue's next card is one more of the same, and the count says so |
| X2b-C5 | The card takes one answer: after a button or Send, every button is disabled until the engine moves or removes the card, even when the answer came back `NotPending`. A Deny's note is cleared from the composer only once the engine took it and the composer still holds that text | Unstated; "clears the composer" | Two presses never answer twice (AC-2's "once"); text typed while the answer was on its way is not lost |

### Departures in integration (lead developer, 2026-12-01; all pending review by Gareth Hughes)

| # | What is built | Instead of | Why |
|---|---|---|---|
| X2b-I1 | `ThreadEngine.KillRecordedTree` (start-up sweep and thread deletion) calls stream A's `ProcessSweep.Run`; it now also skips a session whose leader is alive with other start ticks, and checks each process's session and user again when it reads it. Log 1059 unchanged | Stream B's own copy (X2b-B8) | One rule for the sweep; A's is the stricter (X2b-A7) |
| X2b-I2 | A run the hub hands out already refused (it cannot listen: X2b-A3) starts no CLI: the turn fails `bridge_unavailable` (RuntimeNotTrusted, not retryable) and the preflight fails `bridge_unavailable`. The hub's own code (`hub_in_use`, `hub_path_too_long`, …) is not carried into the failure: the hub has already logged it (1058), and the card has no code to show it in | Spawning, then `bridge_unverified` at `init` (X2b-B6), or, as seen, the bridge's watchdog killing the CLI first so the turn read as a retryable `process_exited` and the preflight as `preflight_no_result` | Fails at once and with the right kind; the code a user could act on is in the log |
| X2b-I3 | The real-against-real test lives in `tests/Saffron.Bridge.Tests` (`RealBridgeWithPermissionToolTests`), which now references the adapter and links `bash-mcp-exchange.jsonl`: the real AOT bridge, the real hub on a real socket and the adapter's `PermissionTool`, fed the CLI's three recorded MCP messages; one test for allow, one for a deny with the user's note | A new test project | The bridge tests are the Linux-only project that already publishes the bridge |
| X2b-I4 | The turn-end kill of a completed turn is logged 4021 `completed` | `failure`, the reason's default | Found in the integrated run: every completed turn was logged as a failure's kill |
| X2b-I5 | (Superseded by X2b-I6.) A turn that ended `sandbox_unavailable` showed the RuntimeIncompatible sentence, which points at the wrong fix | A card sentence pointing at the one-time machine fix (section 3.3, Y-1) | `FailureCard` carries the kind only |
| X2b-I6 | **Contracts amended after step 0's freeze:** `RunErrorKind` gains `SandboxUnavailable` (appended). The adapter ends a Y-1 turn with it (code `sandbox_unavailable`, not retryable); Core never offers Retry for it; the card says "Claude Code's sandbox can't run commands on this machine. See the setup notes for the AppArmor fix." and offers Stop the thread only, as for an unsafe folder (the Providers page cannot fix it; the setup notes are `docs/ci.md`). The event log names it `sandbox_unavailable` | `RuntimeIncompatible` (X2b-B6) and "`RunErrorKind` gains nothing" (section 8.1) | The lead's instruction after the integrated run: the card must point at the real fix |
| X2b-I7 | `HubEndpoint.Choose` uses the runtime folder only when the socket's path there fits `sun_path` (107 bytes); otherwise `<data>/run`, which the hub still refuses `hub_path_too_long` if it does not fit either | The runtime folder whenever it is private (section 2.4), refusing when its path is too long | Found in the integrated run: a deep `XDG_RUNTIME_DIR` failed every turn closed while the data folder would have served |

## ADRs this design needs

For the `decision-log` skill, once the owner has reviewed O-1 to O-9 and D-1 to D-24.

**Written 2026-12-01, all Proposed, pending review by Gareth Hughes:** item 1 is
[0023](../decisions/0023-slice-2b-spawn-contract.md); item 2 is
[0024](../decisions/0024-bridge-and-hub-protocol.md); items 3 and 4 are
[0025](../decisions/0025-slice-2b-permissions-and-approval.md) (the migration is its point 6); infosec's
APPROVED WITH EXCEPTION for R-030 is [0026](../decisions/0026-exception-r-030-exact-always-allow.md).
Item 5: R-024, R-025 and R-027 updated and R-030 linked to 0026 in the register. Item 6: Status and Open
updated in `AGENTS.md`; the "Not set up yet" line for the AOT toolchain and the AppArmor fix is in
`docs/ci.md` only.

1. **New ADR, the 2b spawn contract** (D-7, D-8, D-14, D-15, D-16): supersedes
   [0020](../decisions/0020-slice-2a-spawn-contract-pin-and-preflight.md) points 1 to 3 (its points 5 to 7
   stay, point 8 is fulfilled) and amends [0006](../decisions/0006-provider-interface-claude-code-cli-first.md):
   the arguments, the policy with `ask` for every granted tool and the sandbox keys, the `init` checks, the
   content hash, the process session and group, and the sweep.
2. **New ADR, the bridge and hub protocol** (D-1 to D-6, D-22): refines
   [0008](../decisions/0008-process-boundaries.md): the executable, its pinning, the MCP subset, the socket,
   peer checks, capability delivery and spending, framing, failing closed.
3. **New ADR, permissions and approval** (D-9 to D-13, D-17 to D-21, D-23, D-24): amends
   [0011](../decisions/0011-thread-model.md) and supersedes
   [0021](../decisions/0021-slice-2a-tool-calls-failure-and-retry.md) point 1 ("durable before it runs" is
   restored for every hub-decided call; 0021's points 2 to 6 stand): the rule model and matching, the
   events, `needs_you` with `approval`, the card, the timers, and quit with a request waiting.
4. **Migration note** (with 3, or a line in 0022's successor): `0003_permissions.sql`.
5. Register: R-028 to R-031 added; R-014, R-017, R-023, R-024, R-025, R-027 updated (section 15).
6. `AGENTS.md`: Status (2b in progress); one Settled line per ADR above once accepted; "Not set up yet"
   gains the AOT toolchain (`clang`, `zlib`) for dev machines and CI; Open gains the slice 2b items pending
   review.

## Notes

- Designer questions continue from DQ-34 (feature 0002) and go in the Squirrel Notes note (DQ-35 to
  DQ-44 above).
- Unverified CLI behaviour (the permission tool's input, a long wait, the scrub's interaction with
  MCP) is checked before building, as 2a's section 9 did: section 11, V2b-1 to V2b-19.
- Corrections-log patterns applied: 3 (each enforcing line broken once: section 12); 4 (what a
  mitigation does not cover: sections 2.2, 3.5, 4.3, 5.1, 7.3, 15); 10 (cheap confirmation: every
  unverified claim is a V-check run before building).
- Things I could not check: any CLI behaviour under this contract (no shell); whether .NET 11's
  `StartDetached` and `KillOnParentExit` combine as documented; what an AOT image maps; whether the
  privacy guard passes with this document (not run).
- For the developers: `docs/design/README.md` section B first, then `WsApproval.dc.html` lines 90 to 108.
  Do not `cd`.
