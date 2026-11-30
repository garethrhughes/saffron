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

## Amendment, 2026-11-30: spike S5

Measured in `spikes/s5-keychain/RESULT.md` on the owner's machine (KDE Plasma, where
gnome-keyring-daemon owns the Secret Service; KWallet as the provider is untested).

- **Mechanism.** `ISecretStore` on Linux is P/Invoke to `libsecret-1.so.0`: no child process,
  works as a NativeAOT binary, 11 to 21 ms an operation. Items carry `service=saffron`, `kind`
  and `id`.
- **A third outcome.** The interface reports found, not found, or unavailable. A locked
  collection makes libsecret answer "no such item" with no error, so the store checks for
  locked matches before saying a token is absent. It checks for a session bus before calling
  the library. No bus and no provider each fail cleanly with no file written. There is still
  no fallback store.
- **Reach from an agent command (R-014).** Without `CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1` an
  agent's shell command reads a stored secret with one command and no prompt. With it, on
  Linux, the command has no bus socket and cannot. That behaviour is observed on CLI 2.1.332
  and undocumented, so the adapter requires the variable and a probe test runs against each
  CLI version Saffron accepts. The Secret Service has no per-application access.
- **Not closed.** The user's own `~/.claude/.credentials.json` stays readable by agent
  commands, and an approved command can write to the home folder and run later with full
  access. Running the CLI inside bubblewrap closed the first in a wrapper test. macOS and Windows
  are untested (S4).
- **Scrub only; the bubblewrap wrapper is not adopted.** The owner's token run
  (`spikes/s5-keychain/owner-r014.sh`, 2026-11-30) showed the two do not nest: inside the
  wrapper the scrub cannot create its own namespace and every agent command fails. The wrapper
  alone blocks the keychain and the login file but leaves the CLI's environment, and so the
  token, in the command's namespace. The scrub protects everything Saffron stores; the login
  file is no more exposed than when Claude Code runs on the same machine. Gareth Hughes,
  2026-11-30: "Agree". A wrapper that permits the nested namespace is a possible later spike,
  after slice 2.
