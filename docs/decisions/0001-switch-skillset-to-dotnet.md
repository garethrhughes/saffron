# 0001 — Switch the active skillset to dotnet

**Date:** 2026-11-30
**Status:** Accepted
**Decided by:** Gareth Hughes, 2026-11-30: "Use project-bootrap agent to switch this
from typescript to .net". The desktop shell was settled in
[0002](0002-maui-desktop-shell.md).
**Amends / Supersedes:** none (first ADR). Changes the `## Active Skillset` line in
`AGENTS.md` from `typescript` to `dotnet`.
**Privacy:** screening all No · **Risks:** none raised

## Context

`AGENTS.md` pinned the `typescript` overlay while nothing was built. The owner wants
the app written in C#. Saffron is a local desktop app with no server, so the dotnet
overlay's ASP.NET Core, EF Core production-migration, request-middleware and cloud
secrets-manager rules do not apply as written. The settled "Electron desktop app" and
the proposed "node-pty + xterm.js" terminal were chosen with a Node stack in mind.

## Decision

> The active skillset is `dotnet` (`.claude/rules/dotnet.md`). How the desktop shell
> fits with .NET is an open decision for the owner.

## Consequences

- **Positive:** one language (C#) for the main process, providers, storage and git
  work; the overlay's nullable, warnings-as-errors and async rules apply from day one.
- **Negative / trade-offs:** the Electron decision now needs a .NET story: Electron
  with a .NET backend process (Electron.NET or a sidecar), or a .NET-native shell
  (Avalonia, MAUI, Photino). The renderer framework and the node-pty/xterm.js terminal
  proposal depend on that choice. Overlay tools (Serilog, xUnit, FluentAssertions,
  NSubstitute) stay defaults until the architect's plan picks them. Secrets stay in the
  system keychain, not a cloud secrets manager.
- **Risks:** if the owner keeps Electron with a Node main process, most code is
  TypeScript again and this decision should be revisited.
- The privacy guard stays a `node --test` script; CI needs Node alongside the .NET SDK.

## Related Decisions

- [0002](0002-maui-desktop-shell.md): settles the desktop shell as .NET MAUI.
