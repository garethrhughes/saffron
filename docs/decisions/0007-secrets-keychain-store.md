# 0007 — Secrets go through a per-OS keychain store with no fallback

**Date:** 2026-11-30
**Status:** Accepted
**Decided by:** Gareth Hughes, 2026-11-30: "Approved" (proposal 0001).
**Amends / Supersedes:** settles the "Secrets" open decision in `AGENTS.md`.
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) · **Risks:** R-005
**Proposal:** [0001 §10](../proposals/0001-architecture-plan.md#10-secrets)

## Context

The Claude token, connection credentials and MCP environment values belong in the system
keychain, never in a file or a log. MAUI's `SecureStorage` behaves differently per platform and
packaging, so "never a file" would not be true by construction.

## Options Considered

- **A — A Saffron `ISecretStore` with one implementation per OS.**
- **B — MAUI `SecureStorage`.** Less code; storage on Windows depends on packaging.
- **C — An encrypted file with a key derived from a passphrase.** A file, and a prompt.

## Decision

> `ISecretStore` in `Saffron.Platform`: macOS Keychain, Windows Credential Manager, Linux Secret
> Service through libsecret. If the keychain is locked or absent, Saffron says so and stays
> disconnected. There is no plaintext or file fallback.

## Rationale

One interface, three native stores, and the rule holds everywhere without relying on a
framework default.

## Consequences

- **Positive:** secrets are in one place per OS; a test can search every other store for a
  seeded token.
- **Negative / trade-offs:** a Linux session with no Secret Service provider cannot connect a
  provider at all. No frame draws that state yet.
- **Risks:** rests on **S5** (libsecret on GNOME and KDE, clean failure when locked) and **S4**
  (Keychain from a Mac Catalyst dev build), neither run. S5 failing changes the documentation,
  not the rule. S4 failing moves the engine to a sidecar ([0008](0008-process-boundaries.md)).

## Related Decisions

- [0006](0006-provider-interface-claude-code-cli-first.md), [0008](0008-process-boundaries.md)
