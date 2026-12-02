# 0023 — Slice 2b: the spawn contract with the bridge, `ask` rules and the sandbox

**Date:** 2026-12-01
**Status:** Accepted on record (ADR 0042), 2026-12-03. Its open risks R-024, R-028 and R-033 are for the owner, item 5 of the [owner review](owner-review-2026-12-03.md). Earlier: Proposed. Taken by the architect and the developer agents while designing and building
slice 2b (O-1, O-3, O-6, O-8, D-7, D-8, D-14, D-16, Y-1, Y-5, Y-7, X2b-B1, X2b-B6, X2b-B7, X2b-I2,
X2b-I6) and **pending review by Gareth Hughes**.
**Decided by:** Gareth Hughes accepted the brief on 2026-12-01: "Accept, run overnight-style". That
is permission to design, build and review without stopping, not an answer to any point below; every
point is pending review.
**Amends / Supersedes:** supersedes [0020](0020-slice-2a-spawn-contract-pin-and-preflight.md) points
1 to 3 (the interim contract); fulfils its point 8; its points 4 to 7 stand (the tripwire, the pin,
the override, the preflight), with point 5 gaining the content hash below. Amends
[0006](0006-provider-interface-claude-code-cli-first.md): its S3 amendment's bridge contract comes
back, with every granted tool asking.
**Superseded in part by:** [0029](0029-slice-2c-spawn-contract-and-isolation-canary.md) (contract
version 8; points 1 and 3 gain the git environment, the git pin, the project policy, `denyWrite` and
the git deny rules; points 2 and 4 to 10 stand; pending review)
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) (the policy's `denyRead` narrows what a
command can read) · **Risks:** R-024 treated, R-014 first exercised, R-031 raised, R-017 widened;
all pending the owner
**Proposal:** none; feature [0003](../features/0003-slice-2b-permissions.md) sections 3, 11.1 and
15, under [0019](0019-slice-2-in-four-parts.md)

## Context

Slice 2b offers Bash in the Scratchpad, and every Bash call must ask first. 2a's interim contract
had no bridge and denied anything that would prompt (`--permission-prompts none`), so the CLI was the
only fence and Saffron saw a call only after it ran (R-023). R-024 left the binary's content unchecked
between Saffron's check and the CLI's start. The pre-build checks V2b-1 to V2b-19 (feature 0003
section 11.1, CLI 2.1.332, Linux) confirmed the prompt tool works under the scrub and found that the
sandbox cannot start any command on the owner's machine (Y-1).

## Options Considered

### Option A — The bridge as the only MCP server and the prompt tool, `ask` for every granted tool
- **Summary:** 0006's contract: `--permission-prompt-tool` names the bridge's tool and the policy asks
  for all six tools, so every call reaches Saffron before it runs.
- **Pros:** one place decides every call before it runs (R-023 F12); the bridge is built anyway
  ([0008](0008-process-boundaries.md)); V2b-2 saw every call reach the bridge once.
- **Cons:** one local round trip and one flushed write per file call; if the bridge is down nothing
  runs.

### Option B — Only Bash asks; file tools keep 2a's allow rules (O-1 a)
- **Summary:** the smallest change.
- **Cons:** file tools stay on the after-the-fact tripwire (R-023, R-027) and 0011's "durable before
  it runs" stays broken for them.

### Option C — The CLI's host control channel (`--permission-prompts host`)
- **Summary:** answer `control_request` lines on the stream; no socket, no second executable.
- **Cons:** the protocol is the SDKs' and undocumented for other hosts; 0008's bridge is needed for
  slice 6 anyway. Kept as the fallback had the prompt tool failed under the scrub (it did not, V2b-1).

## Decision

> A turn with tools runs the CLI with `saffron-bridge` as its only MCP server and its permission
> tool, an `ask` rule for each of the six tools, and the CLI's sandbox on with no network; `init`
> must show the bridge connected, the sandbox on and the run claimed; the running image is hashed
> against the pin before the message is written. `SpawnContract.Version` is 5.

1. **Environment.** Slice 1's, with the scrub kept, plus `SAFFRON_BRIDGE_ENDPOINT` and
   `SAFFRON_BRIDGE_CAPABILITY` per run ([0024](0024-bridge-and-hub-protocol.md)). Neither is ever an
   argument, a file or a log entry.
2. **Arguments.** As 2a's, with `--mcp-config` holding one stdio entry for `saffron-bridge` (its
   absolute path from the head, `serve --progress-seconds 60`, `timeout` 2,147,483,647),
   `--tools "Read,Grep,Glob,Edit,Write,Bash"`, and `--permission-prompt-tool
   mcp__saffron-bridge__approve` in place of `--permission-prompts none` (nothing passed for
   `--permission-prompts`; any `control_request` fails the turn `stream_unexpected_control`, V2b-15).
3. **Policy** (built per spawn by `SpawnContract.Policy(PolicyPaths)`, compared byte for byte by a
   test): `ask` for all six tools (O-1 b); 2a's `allow: Edit(*), Write(*)` removed; 2a's deny list
   minus Bash, plus `mcp__saffron-bridge__approve`; both `block…OutsideWorkingDirectories` keys;
   `disableAllHooks`; `sandbox` with `enabled`, `failIfUnavailable`, `allowUnsandboxedCommands:
   false`, `autoAllowBashIfSandboxed: false`, `filesystem.denyRead` for the data folder and
   `~/.claude` with the working folder carved back (O-6), and no `network` keys, so commands have no
   network (O-3).
4. **`init` checks.** `mcp_servers` exactly one entry, `saffron-bridge`, `connected`
   (`init_mcp_servers`); `tools` exactly the six (V2b-14: the bridge's tool is not listed);
   `permissionMode` `default`; `sandbox_enabled` true (`init_sandbox`); and the hub's claim by a
   verified peer complete by then (`bridge_unverified`). A mismatch kills the tree at once.
5. **Order in `Launch`.** 2a's pin, placeholder and managed-settings checks; the bridge file's digest
   (`bridge_changed`); open the hub run (a hub that cannot listen fails the turn
   `bridge_unavailable` before anything starts, X2b-I2); spawn with `StartDetached` and
   `KillOnParentExit` (a platform without both refuses, `process_isolation_unsupported`); record the
   process ([0025](0025-slice-2b-permissions-and-approval.md) point 9); tell the hub the CLI's pid;
   hash the running image; then write the user message.
6. **Content hash (R-024, O-8, D-14, X2b-B7).** `RuntimePin` gains `Sha256`, taken at resolve and
   checked at every app start (`IProvider.VerifyRuntime`). After every spawn the adapter hashes
   `/proc/<pid>/exe` and kills the tree on a difference (`runtime_changed`, `RuntimeNotTrusted`)
   before the message is written. The per-spawn file check refuses a pin with no hash but does not
   hash the 402 MB file again (V2b-12: about 200 ms). A pin stored before 2b shows Changed until
   Check again.
7. **The sandbox cannot start a command (Y-1, X2b-I6).** A Bash `tool_result` starting `Exit code
   1\napply-seccomp:` ends the turn with the new `RunErrorKind.SandboxUnavailable`
   (`sandbox_unavailable`, not retryable); the card points at the one-time AppArmor fix in
   `docs/ci.md` and offers Stop the thread only. Saffron never needs root or changes a system setting;
   `enableWeakerNestedSandbox` and `allowNestedUserNamespaces` are not used.
8. **Text-only turns keep 2a's contract (X2b-B1):** no bridge, `--permission-prompts none`, no own
   session. Nothing can be called, so nothing needs asking.
9. **Preflight.** Unchanged in shape; it opens a hub run and also fails on `preflight_bridge` (no
   verified claim) and on `mcp_servers`. With the contract version at 5, every pin's preflight runs
   again. It still cannot exercise the permission path without a token.
10. **Failure codes (X2b-B6).** `bridge_unavailable`, `bridge_changed`, `bridge_unverified`:
    RuntimeNotTrusted. `bridge_lost`, `stream_unexpected_control`, `process_isolation_unsupported`,
    `process_unreadable`: RuntimeIncompatible. None retryable.

## Rationale

Option A is the only one in which every call, file tools included, is decided by Saffron before it
runs, which is what R-023 and 0011 asked of this slice, and it is the contract 0006 and S3 already
chose. Hashing the running image rather than the file closes the check-then-exec gap for everything
after the spawn, at a cost V2b-12 measured under O-8's 300 ms bar. Making the AppArmor case its own
failure keeps the agent from retrying a command that cannot start and points the user at the real
fix.

## Consequences

- **Positive:** no call runs without a hub answer; a dropped bridge, a dropped sandbox or a swapped
  binary fails the turn before the model runs; commands have no network and cannot read Saffron's
  data or the CLI's login.
- **Negative / trade-offs:** each turn waits for the image hash (about 200 ms warm, slower on a cold
  cache); package installs fail in the Scratchpad (no network); on Ubuntu with the AppArmor
  user-namespace restriction no command runs until the owner applies the fix (root, once).
- **Risks:** R-024 (treated, residual): the token is in the environment of whatever the `execve`
  started, for the length of the hash. R-031 (Open): the sandbox is the CLI's, read from its `bwrap`
  options and not measured (Y-1); `/tmp`, `/var`, `/opt`, `/run`, `/mnt`, `/root`, `/home` are
  writable (Y-7), so R-017's residue can be anywhere there. R-014: the CLI sources `~/.bashrc` outside
  the sandbox once per session (Y-7). The policy is per CLI version: M-B6 reruns V2b-1 to V2b-18
  before a version joins `TestedVersions`.

## Related Decisions

- [0020](0020-slice-2a-spawn-contract-pin-and-preflight.md) (superseded in part),
  [0006](0006-provider-interface-claude-code-cli-first.md) (amended),
  [0024](0024-bridge-and-hub-protocol.md), [0025](0025-slice-2b-permissions-and-approval.md),
  [0026](0026-exception-r-030-exact-always-allow.md), [0007](0007-secrets-keychain-store.md)
