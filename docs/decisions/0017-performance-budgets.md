# 0017 — Performance budgets are targets, fixed after spike S2

**Date:** 2026-11-30
**Status:** Accepted
**Decided by:** Gareth Hughes, 2026-11-30 (D-10): "Accept these targets", and "Approved"
(proposal 0001). He did not name a reference machine; his Linux development machine is the reference
machine: confirmed by Gareth Hughes, 2026-11-30 ("Confirming the above").
**Amends / Supersedes:** none.
**Privacy:** screening all No · **Risks:** R-001
**Proposal:** [0001 §6](../proposals/0001-architecture-plan.md#6-performance), D-10

## Context

The owner made performance a first-class requirement. The budgets in the proposal are proposed
numbers, not measurements, and nothing has been built to measure.

## Options Considered

- **A — Adopt the table as targets and fix the numbers once S2 has measured the GTK4 list.**
- **B — Set no numbers until the app exists.** Nothing to design against.

## Decision

> The budget table in proposal 0001 §6 stands as the target (cold start 1.0 s on Linux and
> Windows, token to pixel p95 50 ms, p95 frame time 16.7 ms while streaming, and the rest). The
> design rules that serve it are binding from the first commit: AOT-ready code on every
> project, nothing but batched view-state deltas on the UI thread, streamed text coalesced to at
> most 30 flushes a second with only the tail block mutable, and a single-writer store whose
> appends are an enqueue. The numbers are measured on the reference machine and fixed in an
> amendment after S2.

## Rationale

Budgets shape the design only if they exist before it; fixing them before any measurement would
be a guess recorded as a fact.

## Consequences

- **Positive:** a performance test per budget from slice 1.
- **Negative / trade-offs:** NativeAOT is documented for Mac Catalyst only; Windows and Linux use
  ReadyToRun and trimming until S8 says otherwise.
- **Risks:** rests on **S2**, not run. If a `CollectionView` on GTK4 cannot meet the frame budget,
  the thread view becomes a Saffron virtual panel, and if that fails, a custom-drawn transcript;
  the budgets themselves change only by amendment.

## Related Decisions

- [0003](0003-native-maui-xaml-renderer.md), [0009](0009-packaging-and-updates.md)

## Amendment, 2026-11-30: first measurements

Measured in `spikes/s1-s2-gtk4/RESULT.md`. An empty GTK4 app measured 0.92 to 0.99 s cold start (target 1.0 s), 2.2 to 2.8% of a core
idle (target 0%; the backend ticks continuously) and 265 to 313 MB (target 250 MB). The owner's
display refreshes faster than 60 Hz, so 16.7 ms is a ceiling, not its frame interval. Gareth
Hughes, 2026-11-30: "Sure" to keeping the start and frame targets and revisiting idle CPU and
memory once the backend's idle tick is understood.

**Noted, 2026-12-15 (feature 0025):** a command run with registry access starts Saffron's forwarder before its shell, about
180 ms more per command on the development machine (the runtime's host loading the app's assembly). There is no budget for a
command's start; this is recorded so one can be set against it.
