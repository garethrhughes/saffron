# 0003 — Slice 2b: the agent asks before a command

**Date:** 2026-12-01
**Status:** Draft. Brief accepted by Gareth Hughes, 2026-12-01 ("Accept, run overnight-style"):
design, build, review and infosec proceed without stopping; decisions taken on the owner's behalf
are marked pending review.
**Source:** Manual (slice 2 part b, [decision 0019](../decisions/0019-slice-2-in-four-parts.md))
**Related proposal:** [docs/proposals/0001-architecture-plan.md](../proposals/0001-architecture-plan.md)
(accepted), section 8. No new proposal, following features 0001 and 0002.
**Builds on:** [feature 0002](0002-slice-2a-tools.md) (slice 2a), on branch `slice-2a-tools`, not yet
merged. This branch, `slice-2b-permissions`, starts from it.

## Summary

A Scratchpad agent can run shell commands, but only after asking. Every tool call outside 2a's fixed
policy goes through `saffron-bridge` to the in-app hub, where the permission engine decides from
rules or asks the user on the approval card. The user answers Allow once, Always allow (this
thread only) or Deny.

## Background / Motivation

`create-feature` needs a shell with permission prompts (plan section 8). Slice 2a turned on file
tools inside the Scratchpad with a fixed policy and no prompts, and left several items for the part
that brings the bridge: the binary's content hash before Bash (R-024), "a tool call is durable
before it runs" (R-025, ADR 0011), the process group and job object (D-12), and a decision made
before a call runs rather than a tripwire after it (infosec F12, R-023). R-014 (a shell command runs
as the user) is first exercised here.

## Scope

**In scope**

- `saffron-bridge`: the one stdio MCP server the CLI is given (`--strict-mcp-config`). In 2b it
  exposes only the permission tool. It reaches the app's hub over a per-user Unix domain socket or
  Windows named pipe, with a random per-run capability that dies with the run. No listening port
  ([ADR 0008](../decisions/0008-process-boundaries.md)).
- The hub and the permission engine in `Saffron.Core`: fixed rules first (2a's folder policy, the
  denied tools, refusing `dangerouslyDisableSandbox`), then the thread's Always-allow rules, then
  ask the user.
- Bash offered in the Scratchpad. Every Bash call asks unless one of the thread's Always-allow rules
  matches; read-only commands ask too. Web tools, Agent, Task, Skill and the rest stay denied.
- The approval card (`WsApproval.dc.html`): the tool, its exact input, the agent's reason, and the
  rule that caught it. Allow once, Always allow (a rule on this thread only), Deny with the note
  typed in the composer.
- `needs_you` with its reason, the diamond in the side panel, and a system notification. No timeout:
  the idle and tool timers are suspended while a request waits.
- Events for permission requests and decisions; a `tool_call` saved before its answer is returned
  (ADR 0011, R-025).
- R-024: a content hash of the pinned binary at resolve and checked at start, before Bash is on.
- D-12: a process group on Unix and a job object on Windows for the CLI's tree; Stop and crash kill
  it all.
- Command output stored like 2a's tool output (events and blobs); the tool row shows its last lines.
- The PIA and data-inventory rows this makes real.

**Out of scope**

- Project folders, worktrees, git, deny rules for `git commit`, `git push`, `gh pr` (2c).
- Shadow snapshots and the diff panel (2d).
- The terminal drawer and command tabs (slice 7).
- MCP connections and their Off / Ask / Allow switches (slice 6).
- All threads and the running cap (slice 5); the diamond there comes with it.
- A rules editor in Settings; rules other than the thread's Always allow.
- The API key path and `--bare` (slice 9).

## Acceptance Criteria

- **AC-1** Given a Scratchpad thread, when the agent calls Bash and no rule covers the call, then the
  step pauses, the thread is `needs_you` with the approval card showing the tool, exact input,
  reason and catching rule, the side panel shows the diamond, and a system notification is sent.
- **AC-2** Given a pending request, when the user chooses Allow once, then that command runs once,
  and the next identical command asks again.
- **AC-3** Given a pending request, when the user chooses Always allow, then a rule is stored on this
  thread only, a later matching command runs without asking, and another thread still asks.
- **AC-4** Given a pending request, when the user chooses Deny, then the agent receives a refusal
  carrying the user's note if one was typed, and the turn continues.
- **AC-5** Given a pending request, when no answer comes for any length of time, then no idle or
  tool timeout fires; when the app quits and reopens, the request is either still answerable or the
  step is Failed with a Retry, never silently lost.
- **AC-6** Given 2a's policy, then reads and edits inside the thread's folder still run without
  asking, edits outside it are still denied, and no tool call reaches execution without a decision
  from the hub or the fixed policy.
- **AC-7** Given a running bridge, when a connection arrives without the run's capability, or from
  another OS user, then it is refused and nothing is decided.
- **AC-8** Every `tool_call` is saved before its permission answer is returned; requests and
  decisions are events in the log.
- **AC-9** When the user stops the thread, or the app dies, then the whole process tree ends,
  including commands the agent started.
- **AC-10** The pinned binary's content hash is taken at resolve and checked at start; a mismatch
  refuses the run as 2a refuses a changed pin.
- **End state** In the Scratchpad, the agent asks before a command and the user answers.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | Command inputs and command output are stored as events and blobs for the first time, with the user's permission answers and notes |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | A command the user allows can read anything the user can; its output reaches the agent and through it Anthropic |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Same stores as 2a; thread deletion already removes events, blobs and the folder |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | Same processor and CLI call; the bridge talks only to the app over a local socket |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Rules and decisions record what the user chose; nothing is inferred |

**Result:** PIA: [docs/privacy/0001-architecture-plan.md](../privacy/0001-architecture-plan.md)

PIA 0001 already assesses command output, the approval flow and the bridge; no second assessment is
opened. Infosec review is required (any Yes).

## Open Questions

To be filled by the architect. The owner chose to run without stopping: each question gets a
recommendation, which is taken and marked pending review.

## Decisions

- Gareth Hughes, 2026-12-01: brief accepted, "Accept, run overnight-style".
- Bash is the only new tool in 2b; every Bash call asks unless an Always-allow rule matches
  (brief default, accepted with the brief).
- The bridge is a small separate AOT executable that only knows how to talk to the hub (brief
  default, accepted with the brief).

## Notes

- Designer questions continue from DQ-34 (feature 0002) and go in the Squirrel Notes note.
- Unverified CLI behaviour (the permission tool's input, a long wait, the scrub's interaction with
  MCP) is checked before building, as 2a's section 9 did.
