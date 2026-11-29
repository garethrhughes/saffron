# 0013 — Terminal: .NET pseudo-terminal, native view, ANSI log view for command tabs

**Date:** 2026-11-30
**Status:** Accepted
**Decided by:** Gareth Hughes, 2026-11-30: "Yes" to "xterm.js in a plain WebView is acceptable
for the shell tab only if S7 fails" (D-6), and "Approved" (proposal 0001). Building the shell
tab at slice 7 was not asked separately; it is in the approved build order.
**Amends / Supersedes:** settles the proposed "Terminal" item in `AGENTS.md`. Supersedes the
handoff's node-pty and xterm.js build note.
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) · **Risks:** R-001
**Proposal:** [0001 §9](../proposals/0001-architecture-plan.md#9-terminal), D-6

## Context

The drawer has two kinds of tab. A command tab shows one agent command's output, read-only. The
shell tab is the user's login shell and needs a PTY and a real VT emulator. ADR 0003 allows no
web view.

## Options Considered

- **A — Native: an ANSI log view for command tabs, a custom-drawn VT view for the shell.**
- **B — xterm.js in a web view for both.** About a fifth of the work; the only web view in the
  app, plus WebKitGTK 6 and a JavaScript bundle.

## Decision

> Command tabs are a native ANSI log view (SGR colours, virtualised lines, selection). The shell
> tab is a pseudo-terminal driven from .NET with a native VT view, built at slice 7 after spike
> S7. If S7 fails, the shell tab alone may use xterm.js in a plain MAUI `WebView`, not Blazor;
> any JavaScript there follows the typescript overlay. Terminals belong to the thread, outlive
> the drawer, cap scrollback at 10,000 lines a tab and are never logged.

## Rationale

Command tabs are not a terminal, so they are cheap to do natively and are needed early. The
shell tab is the one place a web view was worth pricing; the owner prefers native and accepted
the fallback only for that view.

## Consequences

- **Positive:** no web view on the path to running `create-feature`.
- **Negative / trade-offs:** an estimated three to five weeks for a good native VT view. Until
  it exists, "Take over in the terminal" opens the user's own terminal in the worktree.
- **Risks:** rests on **S7**, not run (a PTY package on three OSes, 60 fps drawing under heavy
  output, raw key input). Its failure triggers the fallback above and nothing else.

## Related Decisions

- [0003](0003-native-maui-xaml-renderer.md)
