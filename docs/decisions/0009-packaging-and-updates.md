# 0009 — Packaging and updates: unsigned GitHub releases with an in-app update check

**Date:** 2026-11-30
**Status:** Accepted
**Decided by:** Gareth Hughes, 2026-11-30, on signing (D-9): "Leave as is for now, I'm not
currently signing squirrel notes, I will do at a later date if needed". "Approved" (proposal
0001).
**Amends / Supersedes:** settles the "Packaging and updates" open decision. Replaces the
`AGENTS.md` Posture wording "signed eventually as the Squirrel Notes desktop builds are".
**Amended by:** [0039](0039-drop-the-flatpak-target.md) (no Flatpak target, 2026-12-03)
**Privacy:** screening all No · **Risks:** R-012
**Proposal:** [0001 §12](../proposals/0001-architecture-plan.md#12-cross-cutting), D-9

## Context

Releases are on GitHub for Linux, macOS and Windows. The GTK4 backend ships AppImage, `.deb` and
Flatpak targets. The owner is not signing Squirrel Notes today and plans no signing work here.

## Options Considered

- **A — Self-contained builds per OS, update check behind `IUpdateService`.**
- **B — Store or MSIX packaging.** Needs signing to install at all.
- **C — No updater.** Users find releases themselves.

## Decision

> GitHub Actions builds self-contained packages on a tag and attaches them to a GitHub Release
> with checksums: AppImage and `.deb` on Linux, an unpackaged installer on Windows, a `.dmg` on
> macOS. Builds are unsigned and not notarised. The app checks GitHub Releases for a newer
> version behind `IUpdateService`; Velopack applies updates if spike S8 passes, otherwise the
> app says a new version is available and links to it.

## Rationale

It matches the owner's posture (GitHub only, no signing yet) and keeps the updater replaceable.

## Consequences

- **Positive:** no certificates or store accounts needed to ship.
- **Negative / trade-offs:** Windows SmartScreen and macOS Gatekeeper warn on unsigned builds
  (R-012). GTK 4.12+ stays a system dependency on Linux.
- **Risks:** rests on **S8**, not run (packaging per OS, Velopack fit, NativeAOT or ReadyToRun
  plus trimming on Linux and Windows). Its failure changes the mechanism, not this decision.
  Signing is revisited when the owner asks.

## Related Decisions

- [0004](0004-target-dotnet-11.md), [0017](0017-performance-budgets.md)
