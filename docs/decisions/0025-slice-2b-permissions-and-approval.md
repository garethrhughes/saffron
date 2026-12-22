# 0025 — Slice 2b: the permission engine, exact Always allow, durable before it runs, the approval card

**Date:** 2026-12-01
**Status:** Accepted, 2026-12-03: on record (ADR 0042), and points 2, 5 and 10 by the owner ([owner review](owner-review-2026-12-03.md), items 1 and 8). Earlier: Accepted on record (ADR 0042), 2026-12-03 except point 2 (exact Always allow, item 1) and points 5 and 10 (new events and quit with a request waiting, item 8), which are for the owner: see the [owner review](owner-review-2026-12-03.md). Earlier: Proposed. Taken by the architect and the developer agents while designing and building
slice 2b (O-1, O-2 as changed in the second review round, O-4, O-5, O-7, D-9 to D-13, D-15, D-17 to
D-21, D-23, D-24, Y-3, X2b-A7, X2b-A8, X2b-B2, X2b-B3, X2b-B5, X2b-C4, X2b-C5, X2b-I1, review fixes
A, B, D and rounds 2 and 3) and **pending review by Gareth Hughes**.
**Decided by:** Gareth Hughes accepted the brief on 2026-12-01: "Accept, run overnight-style", and
with it the brief's default that every Bash call asks unless an Always-allow rule matches. Everything
else here is pending review.
**Amends / Supersedes:** amends [0011](0011-thread-model.md): restores "a tool call is durable before
it runs" for every call the hub decides, gives `request` and `decision` their payloads and
`needs_you` its `approval` behaviour. Supersedes [0021](0021-slice-2a-tool-calls-failure-and-retry.md)
point 1 for every hub-decided call (on arrival stays only for calls the CLI refuses itself); its
points 2 to 6 stand.
**Amended by:** [0030](0030-git-guard-refuses-commit-and-publish.md) (point 1: the git guard's fixed
rules run before thread rules in every thread; pending review);
[0033](0033-the-diff-and-its-bounds.md) (point 7's list of escaped characters is now the one rule
by Unicode category the diff shares, `HiddenCharacters`, which also escapes separators, private-use
and unassigned code points and the fillers; what "Always allow" is offered for, `IsPlain`, is
unchanged; feature 0005, X2d-R2; pending review)
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) (approvals, denials and the deny note
real; new inventory rows `permission_rule` and `live_process`; the notification daemon a local
processor) · **Risks:** R-025 and R-023 F12 treated, R-027 reduced, R-029 and R-030 raised (R-030
accepted as an exception in [0026](0026-exception-r-030-exact-always-allow.md)); all pending the
owner
**Proposal:** none; feature [0003](../features/0003-slice-2b-permissions.md) sections 4 to 7 and 9,
and the review fixes

## Context

With [0023](0023-slice-2b-spawn-contract.md) every call reaches the hub before it runs, so Saffron
must decide it, record it, and ask the user when no rule covers it. A request can wait indefinitely,
the app can quit while one waits, and the CLI's commands leave its session (V2b-8), so stopping a
turn must reach them. The first design of Always allow stored a prefix of words; three review rounds
found ways to stretch it into running other code.

## Options Considered

### Option A — Fixed rules, then exact thread rules, then the user; prefix rules deferred
- **Summary:** Always allow stores the exact command, offered only for a plain command.
- **Pros:** a rule names exactly what the user saw; no shell parser or denylist to keep right.
- **Cons:** the agent asks again for commands the user thinks are covered; the frame's "Always allow
  `npm install`" cannot be offered (DQ-47).

### Option B — Prefix rules on plain commands, with denylists (the first design, O-2 a)
- **Cons:** leaked in each review round: builtins evaluating quoted text, one-word rules matching any
  arguments, options that name a command, names the lists missed (feature 0003 section 4.3;
  corrections log 16 and 18).

### Option C — Prefix rules on each part of a compound command, as the CLI does (O-2 b)
- **Cons:** a second shell parser that must agree with the CLI's; a disagreement is an unasked
  command.

## Decision

> The hub's permission engine decides every call in a fixed order: fixed rules, then the file tools
> inside the folder, then the thread's exact Always-allow rules for a command, then the user. The
> `tool_call` and its `decision` are flushed before any answer returns. Asking puts the thread in
> `needs_you` with the approval card and a content-free notification, with no timer. Quit or crash
> with a request waiting leaves the thread Failed with Retry. Stop and every turn's end kill the
> CLI's whole tree.

1. **Order (D-9, O-1, O-5, D-24).** Not granted, or a bridge tool: `fixed:not_granted`. 2a's verdict
   not Allowed: `fixed:outside_folder` or `fixed:protected`. `dangerouslyDisableSandbox` set:
   `fixed:unsandboxed`. `run_in_background` set: `fixed:background`. A read or write in the folder:
   allowed, `fixed:folder`. A command: a matching thread rule allows; otherwise ask the user
   (`ask:every_command`, "Every command asks first in this thread."). Each fixed deny tells the agent
   one plain sentence from Core.
2. **Always allow stores the exact command only (O-2 c, D-10).** `{tool: Bash, kind: exact, text}`,
   matched ordinally, never passed to the CLI. It is offered only for a plain command: not blank; no
   control, bidirectional, zero-width or BOM character but a tab; no `$` or backtick anywhere, single
   quotes included; outside quotes none of `` ; & | < > ( ) \ { } [ ] * ? ~ ! # ``; inside double
   quotes no `\` or `!`; every quote closed. A command that is not plain gets Allow once and Deny only.
   Prefix rules are deferred until a positive allowlist of safe forms is designed; a stored prefix
   rule is read and never matches. Why: three review rounds found the prefix design stretched each
   time a denylist was extended.
3. **A rule joins the thread only after its write succeeded (infosec N3).** An answer whose write
   fails denies the call ("Saffron could not record your answer, so nothing ran.") and rethrows
   (review fix B).
4. **Durable before it runs (D-11; R-025).** On a request Core takes the thread's lock, writes the
   `tool_call` if the stream has not (one row per call id, whichever channel arrives first), and
   flushes it with the `decision` (by rule) or with `request` and `state_changed` to `needs_you`
   (asking). The user's answer writes `decision`, the rule (Always allow) and `state_changed` back to
   working in one flushed write, then answers.
5. **Events.** `request`: call id, tool, reason `approval`, rule, offer. `decision`: call id, request
   seq, outcome, by (`fixed`, `thread_rule`, `user`, `stopped`, `expired`, `app_closed`), rule (a
   fixed code or the rule id, the new rule's id for an Always allow, X2b-B3), scope, note length,
   note. The event log panel shows names and counts, never a command, note or input.
6. **Migration `0003_permissions.sql`.** Tables `permission_rule` (per thread, cascade on delete,
   `match_kind` `prefix` or `exact`) and `live_process` (no foreign key). An applied script is never
   edited, so `prefix` stays in its check constraint.
7. **Waiting (D-12, D-23, O-7, D-18 to D-20).** While a request waits there is no idle or tool
   deadline; the tool ceiling runs from the allow. If the CLI gives up, the request is recorded
   `expired` and the call shows Denied. Requests queue oldest first; the card shows one and "N more
   waiting". The card is a projection (`ApprovalCard`), drawn as the transcript's last row; it never
   takes focus and has no shortcut; it takes one answer (X2b-C5); Send while waiting is a Deny with
   that text as the note. The command is shown with every control, bidirectional, format (Cf) and
   variation-selector character, unbased combining mark and lone surrogate escaped (review round
   3). The notification says "A thread is waiting for you." and nothing else, and is withdrawn when
   answered.
8. **Command rows (D-17).** A command row shows its last two non-empty lines for every outcome; file
   rows keep 2a's rule.
9. **The process tree (2a's D-12; D-15, Y-3, X2b-A7, X2b-A8, X2b-I1, review fix D).** Spawned as a
   session leader with `KillOnParentExit` ([0023](0023-slice-2b-spawn-contract.md)). Stop, failure,
   breach and every turn's end kill the CLI's group, then each session a descendant leads and the
   descendant, and check no descendant is left. A group or session whose leader pid now names a newer
   process is spared; no signal is ever sent to 0, 1, a negative id or the app. A `live_process` row
   is flushed after the spawn and before the message and removed when the tree is gone; at the next
   start the sweep kills what remains in a recorded session from this boot, then recovery runs.
   Deleting a thread kills its recorded tree first. For the app's death: `PR_SET_PDEATHSIG`, the
   bridge's watchdog, and the CLI's own chain for a command (fd-7 pipe, `--die-with-parent`, PID
   namespace).
10. **Quit or crash with a request waiting (O-4, D-13, X2b-B2).** The request is answered deny at
    once; its `decision` (`stopped`, or `app_closed` on quit) is written in the turn's end
    transaction with 2a's `interrupted` closes and the retryable `app_exited` error; the thread is
    Failed with "Saffron was closed while the agent was waiting for you. Retry asks again." Recovery
    does the same for a thread left `needs_you` or working. *As built after issue #55 (2026-12-23):* a
   request still being saved as its turn ends is decided only once the store has it, in a write of its
   own. A quit in that moment can close the store first, so the log may hold a request with no
   decision. Nothing runs: the call is answered deny at the turn's end, and no answer to it is taken.
11. **The tripwire stays (D-21, X2b-B5).** A success for a call the hub never allowed, or denied, is
    a breach (`policy_breach`); the hub's answers are kept per call id in order.

## Rationale

One engine in Core decides before anything runs, so the tripwire becomes a backstop and 0011's rule
holds again. Exact-only rules trade convenience for a rule that cannot match something the user did
not see: every denylist that kept prefix rules safe leaked in review. Failing the thread on quit is
honest where a request lives in a process that cannot outlive the app, and Retry makes the model ask
again.

## Consequences

- **Positive:** AC-1 to AC-9 hold as read in feature 0003 section 12; a crash never loses a request
  silently; no command outlives Stop or its turn in the CLI's tree.
- **Negative / trade-offs:** the user answers more often; the frame's prefix button is not offered
  (DQ-47); a waiting request is lost on quit (Retry asks again); `needs_you` frees no slot until
  slice 5.
- **Risks:** R-025 (treated, residual): the CLI writes a finished call to its transcript late
  (V-9), so a resumed turn can make the last call again; it now asks again. R-029 (Open): a command
  that leaves the session itself or escapes the CLI's chain survives; pid-to-signal windows remain
  (later fix: pidfds). R-030: accepted as an exception, [0026](0026-exception-r-030-exact-always-allow.md).
  End state and AC-2 not seen live: M-B1 to M-B5 are owed after the AppArmor fix (Y-1).

## Related Decisions

- [0011](0011-thread-model.md) (amended), [0021](0021-slice-2a-tool-calls-failure-and-retry.md)
  (superseded in part), [0023](0023-slice-2b-spawn-contract.md),
  [0024](0024-bridge-and-hub-protocol.md), [0026](0026-exception-r-030-exact-always-allow.md),
  [0022](0022-blobs-per-thread.md)
