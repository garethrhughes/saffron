# 0006 — Agent runs go through an agent-turn provider interface; Claude Code CLI adapter first

**Date:** 2026-11-30
**Status:** Accepted
**Decided by:** Gareth Hughes, 2026-11-30. On the token (D-1): "Both, subscription token first
as that's what I use". "Yes" to "the first adapter may depend on an installed Claude Code CLI"
(D-3). On Anthropic's third-party note: "This is fine, i'll cross that bridge if I come to it,
it's mostly for personal use". "Approved" (proposal 0001).
**Amends / Supersedes:** settles the "How an agent run is driven" open decision. Keeps the
settled lines "works with a Claude token first" and "every model call behind a provider
interface".
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) · **Risks:** R-002, R-004, R-005,
R-006
**Proposal:** [0001 §8](../proposals/0001-architecture-plan.md#8-how-an-agent-run-is-driven)

## Context

`create-feature` needs file edit, shell and MCP tools with permission prompts, soon. There is an
official C# SDK for the Messages API but no .NET Agent SDK; the documented route for other
languages is the Claude Code CLI as a subprocess. Only the CLI accepts a subscription token, and
only without `--bare`.

## Options Considered

- **A — `Anthropic` C# SDK, Saffron owns the tool loop.** One record, no external binary, API key
  only; several slices before a good coding agent.
- **B — Claude Code CLI as a child process over streamed JSON.** Tools, permissions, MCP and
  structured output built in; a binary and stream format Saffron does not control.
- **C — Managed Agents, or a Python/TypeScript sidecar.** Not local-only, or a second runtime.

## Decision

> Core defines one provider interface at the level of an agent turn (`ModelsAsync`,
> `StreamAsync`, `CompleteAsync`, a credential scheme) with no vendor types. The first adapter
> drives the user's installed Claude Code CLI. The subscription token from `claude setup-token`
> is the first credential, so the CLI runs without `--bare`; a Console API key with `--bare` is
> the second. The C# SDK with a Saffron-owned loop is a later adapter. A vendor SDK, CLI flag or
> model id appears only inside an adapter.

## Rationale

It is the shortest path to running `create-feature`, and the only verified way to use the
credential the owner has. The interface is shaped so option A is another adapter and Bedrock is
"a new adapter and no core change" either way.

## Consequences

- **Positive:** a capable coding agent from the first adapter.
- **Negative / trade-offs:** the CLI's session file is a second record of a conversation; the
  Providers screen needs a row for the CLI.
- **Risks:** rests on **spike S3**, which has not run. If the CLI cannot be driven or resumed
  (parts a, f), there is no verified subscription path and the choice returns to the owner. If
  isolation from a project's `.claude/` and `CLAUDE.md` is incomplete (part d), slice 2 waits on
  **D-4, which is open** and has no ADR. If an agent's command can read the token (part e),
  there is no verified second route for a subscription token (R-005). A public release that
  offers the subscription path is deferred by the owner, not settled (R-006).

## Related Decisions

- [0007](0007-secrets-keychain-store.md), [0008](0008-process-boundaries.md),
  [0010](0010-workflow-format-v1.md)
