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
**Amended by:** [0020](0020-slice-2a-spawn-contract-pin-and-preflight.md) (slice 2a's interim
spawn contract, the pinned binary and the preflight; partly pending review);
[0023](0023-slice-2b-spawn-contract.md) (slice 2b: the bridge contract back, `ask` for every
granted tool, the sandbox keys, the content hash; pending review)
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

## Amendment, 2026-11-30: spike S3

Measured in `spikes/s3-cli/RESULT.md`, first on the owner's existing login and then on his
subscription token under a Saffron-style config directory (`spikes/s3-cli/owner-run.sh`, run by
him the same day). The adapter decision stands. The API key `--bare` control was not run.

- **Session, permission round trip, kill and resume: pass on the token.** A finished tool call
  is not re-run. A command running when the CLI is killed carries on, so the adapter kills the
  process tree.
- **Isolation: pass on the token.** With no flags a project's hooks, allow rule, skill, agent,
  command, `.mcp.json` server and every `CLAUDE.md` load, and an ancestor folder's `.mcp.json`
  too. With the flag set below none did: one MCP server (the bridge), no skills or commands, no
  canary text, no marker file, no auto-memory path, and every shell command reached the bridge.
  The premise of D-4 does not arise, and it is closed: Gareth Hughes, 2026-11-30: "I'm happy to close the isolation decision".
- **Spawn contract.** Environment built from a known list: `CLAUDE_CONFIG_DIR`,
  `CLAUDE_CODE_OAUTH_TOKEN`, `CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1`,
  `CLAUDE_CODE_DISABLE_AUTO_MEMORY=1`, `CLAUDE_CODE_DISABLE_CLAUDE_MDS=1`. Arguments:
  `--setting-sources ""`, `--strict-mcp-config` with the bridge as the only server,
  `--disable-slash-commands`, an explicit `--tools` list, `--permission-prompt-tool`, and
  `--settings` carrying an `ask` rule for every granted tool plus the git and PR deny rules.
  The adapter checks each `init` event against this and fails the step on a mismatch.
- **Every tool call is gated only with `ask` rules.** Without them read-only shell commands and
  reads inside the working folder run without a request.
- **An unanswered approval is dropped after 30 minutes** and the turn still ends "success". The
  bridge sets a `timeout` on its MCP entry or sends progress heartbeats; both held for 60
  minutes.
- **Failure is not in `subtype`.** A schema miss is `success` with no `structured_output`;
  logged out, unknown model and the usage limit are `success` with `is_error` set.
- **The token.** Without the scrub variable an agent command reads the token from the CLI's
  environment through `/proc` (confirmed with the real token). With it, on Linux, the command
  sees three processes and no token. macOS and Windows are untested (S4). An agent command can
  still read the user's own `~/.claude/.credentials.json` if Claude Code is logged in on the
  machine (R-014).
- **No live command output.** It arrives with the tool result, so command tabs fill on
  completion. `ProviderEvent` gets no output chunks, no numeric exit code and no thinking text
  from this adapter.
- **Built-in plugins, one named telemetry, and the built-in agents load under every flag set.**
  Not investigated (R-015).

## Amendment, 2026-11-30: slice 1 as built

1. **Three more fixed variables on every spawn**, for risk R-015:
   `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1`, `DISABLE_TELEMETRY=1`,
   `DISABLE_ERROR_REPORTING=1`. The second and third are set by name so that a narrowing of the
   first does not turn them back on. This replaces "Not investigated" above.
2. **Two more enforced `init` checks.** A turn fails with `RuntimeIncompatible`
   (`init_analytics_disabled`, `init_plugins`) unless `analytics_disabled` is `true` and `plugins`
   is a list in which every entry is an object with a string `name` and none is
   `cc-plugin-telemetry`. A missing field, or a list that cannot be read in full, fails: the check
   fails closed, and a CLI that drops either field fails every turn until the adapter is changed.
3. **What the `init` check is.** The CLI writes `init` after it has read the user's message, so
   the check detects a broken contract after the first message of that turn has been handed to
   the CLI; it does not prevent that turn. Preventing it needs a start with no message, checked
   first; that is a slice 2 entry condition (R-021).
4. **Environment by allow-list.** The child's environment is built from a named list of
   pass-through variables plus the fixed ones, `CLAUDE_CONFIG_DIR` and the token; nothing is
   inherited. A variable the CLI turns out to need is added by name.
5. **A config directory per thread** (`provider/claude/threads/<threadId>/`), not one shared
   directory, so deleting a thread deletes one folder (the feature brief's A-2).
6. **Immediate kill on a contract breach.** A process that fails an `init` check or stops
   answering is not sent an interrupt and is not given the grace period: its tree is killed at
   once. A normal stop is: interrupt, 2 s for the result, close standard input, 5 s to exit, then
   kill the tree, and up to 5 s to see it gone. The adapter never retries a turn by itself.
7. **"Not logged in" is recognised.** A result with `is_error` and no API status that says the
   CLI is not logged in maps to `CredentialMissing`, not to a provider error.
8. **A lost session is recognised.** On resume, an error result with no API status before any
   verified `init` is reported as `SessionLost` with a retryable failure; the engine forgets the
   handle and the next message starts a new session.
9. **Unverified.** All of the above was observed with no token (CLI 2.1.332) or from spike S3's
   recordings. No turn has been run under this contract with a real token, and the CLI's traffic
   during one has not been measured.

