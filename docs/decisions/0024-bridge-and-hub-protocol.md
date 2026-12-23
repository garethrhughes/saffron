# 0024 — The bridge and hub protocol: AOT `saffron-bridge`, a per-user socket, a single-use capability

**Date:** 2026-12-01
**Status:** Accepted on record (ADR 0042), 2026-12-03. R-028 is for the owner, item 5 of the [owner review](owner-review-2026-12-03.md). Earlier: Proposed. Taken by the architect and the developer agents while designing and building
slice 2b (O-9, D-1 to D-6, D-22, Y-2, Y-4, Y-5, Y-6, X2b-A1 to X2b-A8, X2b-I2, X2b-I7, review fixes
C and E) and **pending review by Gareth Hughes**.
**Decided by:** Gareth Hughes accepted the brief on 2026-12-01: "Accept, run overnight-style". Two
brief defaults were accepted with it: the bridge is a small separate AOT executable that only talks
to the hub, and Bash is the only new tool. Everything else here is pending review.
**Amended by:** feature [0039](../features/0039-slice-6a-connections-engine.md) (frame protocol 3: a `tools` frame after the welcome holds the tools of
the user's connections the run was offered; the hub refuses any other name).
**Amends / Supersedes:** refines [0008](0008-process-boundaries.md): gives its "user-only local
pipe with a per-run capability" a concrete protocol, adds peer checks the capability alone did not
have, and settles 0008's S3(b) risk (a request waits through the bridge).
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) (new inventory row: the socket and the
capability, never stored or logged) · **Risks:** R-028 raised, Open, pending the owner
**Proposal:** none; feature [0003](../features/0003-slice-2b-permissions.md) sections 2, 11.1
and 12.1

## Context

0008 settles one bridge, an in-app hub and a per-run capability, but not how a connection is proven
to come from the bridge the CLI started. The CLI trusts whatever answers its permission tool, so a
substituted answerer is an unasked command. V2b-1 found that CLI 2.1.332 speaks `server/discover`
rather than `initialize`; V2b-6 that it restarts a dead stdio server; V2b-7 that every command sees
the CLI's environment, the capability included.

## Options Considered

### Option A — A hand-written AOT forwarder; a user-only socket; capability plus peer checks
- **Summary:** about 300 lines of MCP, one image whose digest covers all its code; the hub checks
  uid, parent, image and capability, and the capability is spent at the first verified claim.
- **Pros:** no package added; a leaked capability is worth nothing after the claim; a substituted
  bridge fails at `init` before the model runs.
- **Cons:** native toolchain (clang or gcc, zlib headers) on every dev machine and CI image.

### Option B — The official C# MCP SDK, framework-dependent or self-contained
- **Cons:** two packages (`ModelContextProtocol`, `Microsoft.Extensions.Hosting`) for one forwarded
  tool, AOT status unknown, a larger image to hash at each connect; framework-dependent, the digest
  would not cover the DLL.

### Option C — Capability alone
- **Cons:** V2b-7: every command can read it from its environment.

## Decision

> `saffron-bridge` is a Native AOT executable beside the app, pinned by a build-time digest. It
> speaks a small MCP subset to the CLI and a length-prefixed frame protocol to the in-app hub over a
> per-user Unix socket named per data folder. The hub accepts a connection only from the app's uid,
> a child of the run's CLI, running the pinned image with only root-owned libraries mapped, and
> holding the run's capability, which is spent at that claim. Every failure fails closed.

1. **Projects (D-1).** `src/Saffron.Bridge` (AOT, `InvariantGlobalization`, references
   `Saffron.Bridge.Protocol` only, never writes a file); `src/Saffron.Bridge.Protocol` (frames,
   source-generated JSON); the hub in `src/Saffron.Core/Bridge/`. The bridge knows MCP, not Claude
   Code: the adapter parses the permission tool's arguments and writes its answer.
2. **Build and pin (D-2, O-9, Y-6).** Published AOT in every configuration by the Linux head, copied
   beside the app, its SHA-256 compiled in as `BridgeOptions.Sha256`. Found only at the absolute
   path the head gives. Pinned three times: the file's digest before every spawn (`bridge_changed`);
   the running image `/proc/<pid>/exe` at connect; every file in `/proc/<pid>/maps` the image itself
   or root-owned (kernel pseudo-entries skipped), so an `LD_PRELOAD` of a user-owned library is
   refused.
3. **MCP subset (D-3, Y-2, X2b-A6).** `server/discover` answered with `supportedVersions
   ["2026-07-28"]`; `initialize` kept for a CLI that sends it (echoes `2026-07-28`, `2025-11-25` or
   `2025-06-18`); `tools/list` with one tool, `approve`; `tools/call` forwarded as a `call` frame with
   `notifications/progress` every 60 s while it waits; `notifications/cancelled` forwarded; `ping`;
   anything else `-32601`. Standard error carries at most a short code, never content.
4. **Endpoint (review fix E, X2b-A1, X2b-A2, X2b-I7).** `$XDG_RUNTIME_DIR/saffron/hub-<first 8 hex
   of the SHA-256 of the data folder's path>.sock` when that folder is private and the path fits
   `sun_path`; otherwise `<data>/run/hub.sock`; a path that fits neither fails every turn closed
   (`hub_path_too_long`). Folder 0700, socket bound inside it then set 0600. A socket already there
   is replaced only when nobody answers and it is the user's socket; a live one leaves the hub
   refusing (`hub_in_use`). One hub per app instance. No listening port.
5. **Capability (D-4, Y-5).** 32 random bytes per run, base64url, passed in the CLI's environment and
   from it to the bridge (V2b-7); zeroed when the run is disposed. Commands can read it; it is spent
   at the claim, before the model runs, and the socket's folder is a tmpfs inside the sandbox.
6. **Accepting a connection (D-5, review fix C).** In order, the first failure closing the connection
   and deciding nothing (log 1052): peer uid by `SO_PEERCRED` (`peer_user`); a `hello` within 5 s, at
   most 1 KiB (`hello_timeout`, `protocol`); version 1 (`protocol_version`); the capability matches
   an open run, compared in constant time against every run (`capability`); the peer's parent is the
   run's CLI (`peer_parent`); the image and maps check (`peer_image`); only then, the run not yet
   claimed (`already_claimed`). Then `welcome`, and the capability matches nothing more.
7. **Framing.** 4-byte big-endian length, UTF-8 JSON, at most 16 MiB (`frame_too_large` closes the
   connection and the run fails closed). Six frames: `hello`, `welcome`, `call`, `cancel`, `answer`
   with text, `answer` with error. Calls on one connection run concurrently.
8. **A second bridge (Y-4).** A verified second bridge for a claimed run is refused and the hub
   reports the run lost; the adapter fails the turn `bridge_lost` (1053). A process that merely holds
   the spent capability is refused at the parent or image check and the run goes on.
9. **Failing closed (D-6, X2b-A3 to X2b-A5, X2b-I2).** A bridge that cannot reach the hub, or loses it
   after the welcome, answers every call with an error and, when its group is the CLI's session and
   its input is still open, kills its group (the watchdog). Revoking a run answers waiting calls
   `hub_revoked`. A hub that cannot listen hands out runs that fail at once, so no CLI starts
   (`bridge_unavailable`).
10. **Other platforms (D-22).** Windows and macOS get fail-closed stubs (`UnavailableBridgeHub`,
    `UnavailablePeerCredentialReader`, `UnavailableProcessInspector`) until slice 9; the Windows
    design is a named pipe with a current-user-only ACL.

## Rationale

A capability alone cannot prove the caller, because every command can read it (V2b-7); tying the
claim to the CLI's own child running the pinned image, and spending the capability at that claim,
leaves a substituted bridge nothing to do but fail `init`. AOT gives one image whose digest covers
everything that runs, and the hand-written subset avoids two packages for a forwarder. Naming the
socket per data folder lets two Saffrons on two data folders run side by side.

## Consequences

- **Positive:** AC-7 holds by construction (one Hub test per refusal code); a request can wait as
  long as the user likes (V2b-4 (a): 40 minutes with progress); the same bridge proxies MCP
  connections in slice 6.
- **Negative / trade-offs:** clang (or gcc) and zlib headers on every dev machine and CI image
  (`docs/ci.md`); a revoked run is refused by two locks (the hub forgets it, and its own
  comparison fails once revoked), so breaking the first alone stays green (feature 0003 section 12.1); `server/discover` is a protocol
  revision Saffron now follows by hand.
- **Risks:** R-028 (Open): the race between Saffron's file check and the CLI's start of the bridge,
  by a writer outside the sandbox; and the window between reading the peer's pid by `SO_PEERCRED`
  and its facts from `/proc`, in which the pid can change hands (later fix: `SO_PEERPIDFD` and
  pidfds). The `app.open-thread` action for the notification is not registered (X2b-A9).

## Related Decisions

- [0008](0008-process-boundaries.md) (refined), [0023](0023-slice-2b-spawn-contract.md),
  [0025](0025-slice-2b-permissions-and-approval.md), [0006](0006-provider-interface-claude-code-cli-first.md)
