# 0008 — Process boundaries: engine in-process, UI behind Contracts, one bridge and MCP hub

**Date:** 2026-11-30
**Status:** Accepted
**Decided by:** Gareth Hughes, 2026-11-30: "Approved" (proposal 0001).
**Amends / Supersedes:** settles the "Process boundaries" open decision. Gives the `AGENTS.md`
rule "UI code never touches the filesystem, git, child processes or the network" its mechanism.
**Amended by:** [0024](0024-bridge-and-hub-protocol.md) (refines the bridge and hub: AOT bridge,
per-user socket per data folder, peer checks, a capability spent at claim, failing closed; pending
review)
**Amended by:** [0082](0082-the-assistant-knows-saffrons-own-files.md) (a third bridge tool, `check_saffron_file`)
**Amended by:** [0083](0083-connections.md) (point 4: a port on 127.0.0.1 only while the user signs in to a connection)
**Noted:** [0068](0068-commands-may-reach-the-network-per-run-and-registries-through-a-proxy.md), point 5, as built in
[feature 0025](../features/0025-registries-through-saffrons-proxy.md): a command's registry proxy is a Unix socket Saffron
makes for each run (mode 0600, in the hub's own folder, removed when the run ends), bound into that run's sandbox. Still
no listening port on the host; the forwarder's `127.0.0.1` port is in the command's own network namespace.
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) · **Risks:** R-005, R-009
**Proposal:** [0001 §3](../proposals/0001-architecture-plan.md#3-system-shape),
[§8](../proposals/0001-architecture-plan.md#8-how-an-agent-run-is-driven)

## Context

ADR 0002 removed Electron's main/renderer boundary, so the UI rule has to be held another way.
Agent runs, git, shells and MCP servers are separate programs. Per-tool gating and "nothing is
sent without approval" must be enforced by Saffron, not by a model.

## Options Considered

- **A — Engine in the app process, in UI-free assemblies; the build enforces the UI rule.**
- **B — A separate engine process from day one.** Every streamed token crosses a pipe twice.
- **C — Convention only.** Nothing stops a view opening a file.

## Decision

> The engine runs in the app process in assemblies that do not reference MAUI. `Saffron.UI`
> references `Saffron.Contracts` only; a banned-API analyzer (files, processes, HTTP, sockets,
> SQLite) and an architecture test make a violation a build failure. Child processes: one agent
> run per working step, `git`, shells, MCP servers, and `saffron-bridge`. The agent runtime is
> given exactly one MCP server, the bridge, which reaches an in-app hub over a user-only local
> pipe with a per-run capability. The hub answers permission requests, hosts Saffron's own
> tools, and proxies every granted MCP server. Saffron opens no listening port.

## Rationale

The boundary costs nothing at run time and is checked on every build. One hub means Off / Ask /
Allow per tool is enforced in one place for every provider adapter, and MCP secrets go from the
keychain to a process environment without touching a file or a command line.

## Consequences

- **Positive:** the engine can be hosted in a sidecar later without a rewrite.
- **Negative / trade-offs:** a UI crash takes running threads with it; they come back as
  `failed`, retryable.
- **Risks:** rests on **S4**, not run: if a Mac Catalyst app cannot spawn `git`, the CLI and a
  PTY shell, the engine becomes a sidecar on macOS, or the owner reconsiders Mac Catalyst
  (R-009). Rests on **S3(b)**: a permission request must be able to wait indefinitely through
  the bridge; the fallback is deny-and-resume.

## Related Decisions

- [0002](0002-maui-desktop-shell.md), [0006](0006-provider-interface-claude-code-cli-first.md),
  [0007](0007-secrets-keychain-store.md)
