# 0041 — Spawn contract 9: no Bash, the bridge's run allowed

**Date:** 2026-12-03
**Status:** Accepted on record (ADR 0042), 2026-12-03. Earlier: Proposed, pending review by Gareth Hughes. Built as slice 2e
([feature 0006](../features/0006-slice-2e-command-sandbox.md), section 3.6).
**Amends:** [0023](0023-slice-2b-spawn-contract.md), [0029](0029-slice-2c-spawn-contract-and-isolation-canary.md)
(the contract's tools, policy and `init` check); supersedes 0023 point 7.
**Amended by:** [0082](0082-the-assistant-knows-saffrons-own-files.md) (contract 13: a third bridge tool, `check_saffron_file`); [0083](0083-connections.md) (contract 14: the tools of the user's connections).

## Context

With commands in Saffron's sandbox (ADR 0038, 0040) the CLI must not offer its own Bash, must not configure its own
sandbox, and must let the model call `run` without an `approve` round trip.

## Decision

- `--tools Read,Grep,Glob,Edit,Write`. The policy `ask`s the five file tools, `allow`s `mcp__saffron-bridge__run`, and
  `deny`s the 2b list, `Bash` and `mcp__saffron-bridge__approve`; reads and writes outside the folder stay blocked; hooks
  off. No `sandbox` keys and no Bash deny rules.
- `init` must list exactly the five tools and `run` with the bridge connected; `sandbox_enabled` is not checked.
- The stream maps `mcp__saffron-bridge__run` to Core's `Bash`, and the CLI's own `Bash` to `Bash (CLI)`, which is never
  granted: an ask for it is refused, a success is a breach.
- The contract version is 9, so every pin's preflight runs again. The CLI-sandbox failure paths (helper failure, Z-3's
  `config.lock`) are removed; their error kinds stay so old rows read.

## Consequences

- **Positive:** Z-3 closed: My checkout runs commands (C-3).
- **Negative:** Z-1 is not stopped: the CLI 2.1.334 still writes its mount-point entries with Bash off; the tidy-up stays.

## Related Decisions

[0038](0038-saffron-runs-commands-in-its-own-sandbox.md), [0040](0040-the-run-tool-the-sandbox-policy-and-the-self-test.md),
[0020](0020-slice-2a-spawn-contract-pin-and-preflight.md)
