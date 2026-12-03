# 0026 — Security exception: an exact Always-allow rule can act differently later (R-030)

**Date:** 2026-12-01
**Status:** Accepted by the owner, 2026-12-03 ([owner review](owner-review-2026-12-03.md), item 1: "Accept"). Earlier: For the owner, item 1 of the [owner review](owner-review-2026-12-03.md). Earlier: Proposed. Infosec's final verdict on slice 2b (round 3) is APPROVED WITH EXCEPTION, the
exception being R-030; accepting the risk is the owner's and is **pending review by Gareth Hughes**.
**Decided by:** infosec agent (the verdict); the residual is accepted on the owner's behalf under his
brief acceptance of 2026-12-01, "Accept, run overnight-style", pending his review.
**Amends / Supersedes:** none. Records the residual of
[0025](0025-slice-2b-permissions-and-approval.md) point 2.
**Privacy:** screening all No (no new data; the rule's text is already a `permission_rule` row) ·
**Risks:** R-030 accepted as an exception, pending the owner
**Proposal:** none; feature [0003](../features/0003-slice-2b-permissions.md) section 4.3, section 15
and the review fixes (rounds 2 and 3)

## Context

0025 makes Always allow store the exact text of a plain command, after three review rounds found
prefix rules could be stretched. Exact text still does not name one action. A command can run files
the agent can edit (`npm test` runs `package.json` scripts, `make` a `Makefile`, `./build.sh`
itself), and the CLI keeps the working folder between Bash calls, so after a `cd` in an earlier call
the same `make` or `ls` runs somewhere else. Infosec's third round approved the slice with this as
the one exception.

## Options Considered

### Option A — Exact text for a plain command, residual accepted
- **Summary:** as built; the button says "Always allow this exact command in this thread".
- **Pros:** what is stored is what the user read; per thread; the sandbox bounds writes and network.
- **Cons:** the files the command reads, and its working folder, can change after the answer.

### Option B — No Always allow in 2b
- **Summary:** every command asks, every time.
- **Cons:** the brief's Always allow (AC-3) is dropped.

### Option C — Bind the rule to the files and folder too
- **Summary:** store the working folder and hashes of files the command reads.
- **Cons:** Saffron cannot know which files a program reads; the CLI does not report its working
  folder per call. A partial list would look safer than it is.

## Decision

> Slice 2b ships Always allow as exact text for a plain command, and accepts that the same text can
> run code the agent changed since, or run in another folder after a `cd`.

The exception holds only with 0025's limits in place: exact match, plain commands only, per thread,
the CLI's sandbox on (writes bounded to the working folder, no network), and prefix rules off. It is
revisited when prefix rules come back with a positive allowlist.

Infosec's conditions on the approval:

1. The owner reviews R-028 to R-031 and the departures Y-1 to Y-7.
2. M-B1 to M-B6 are run after the AppArmor fix (Y-1).
3. The full local gates pass on the final head.

## Rationale

The brief asks for Always allow, and no stored form tells Saffron what a program will read or where
the CLI's shell stands. Exact text is the narrowest rule a user can read on the button; within the
sandbox the worst case is a write inside the thread's folder or a read outside `~`, whose output
reaches the model (R-031). Option B removes the feature; Option C promises a binding it cannot keep.

## Consequences

- **Positive:** AC-3 is met with a rule the user can read in full.
- **Negative / trade-offs:** a user who allows `npm test` also allows whatever the agent later writes
  into `package.json` in that thread.
- **Risks:** R-030 (accepted as an exception, pending the owner): what an exact command runs from
  files the agent can change, and where it runs after a `cd`. Review: when prefix rules come back.

## Related Decisions

- [0025](0025-slice-2b-permissions-and-approval.md), [0023](0023-slice-2b-spawn-contract.md)
