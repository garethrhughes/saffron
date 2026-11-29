# 0004 — Target .NET 11 and MAUI 11 on all heads

**Date:** 2026-11-30
**Status:** Accepted
**Decided by:** Gareth Hughes, 2026-11-30: "Yes" to "Target .NET 11 and MAUI 11" (D-7), and
"Approved" (proposal 0001).
**Amends / Supersedes:** amends [0002](0002-maui-desktop-shell.md), which says ".NET 10+". The
`AGENTS.md` line becomes ".NET 11".
**Privacy:** screening all No · **Risks:** R-001
**Proposal:** [0001 §3](../proposals/0001-architecture-plan.md#3-system-shape), D-7

## Context

The GTK4 backend's own README names .NET SDK 11.0.100 and targets `net11.0`; it keeps a
`net10.0` lane for compatibility only. Linux is a separate head project and the `maui` workload
is not supported there.

## Options Considered

- **A — `net11.0` everywhere.** The backend's main lane.
- **B — `net10.0` (LTS).** Longer support, but the backend treats it as a compatibility lane.

## Decision

> Every project targets `net11.0`. Windows and Mac Catalyst share one MAUI head; Linux has its
> own GTK4 head project. No `maui` workload is installed on Linux.

## Rationale

The riskiest dependency (R-001) is best followed on the lane its maintainers build first.

## Consequences

- **Positive:** follows the backend's tested configuration.
- **Negative / trade-offs:** .NET 11 is not an LTS release; the SDK has to be installed on every
  dev machine and CI image.
- **Risks:** if a dependency lags on .NET 11, fall back to the `net10.0` lane and revisit this.

## Related Decisions

- [0002](0002-maui-desktop-shell.md), [0003](0003-native-maui-xaml-renderer.md)
