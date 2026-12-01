# 0036 — Security exception: three residual risks of snapshots and the diff (R-051, R-052, R-046)

**Date:** 2026-12-01
**Status:** Proposed. Infosec's verdict on slice 2d is REQUIRES CHANGES at `c394fb6`; fixes in
progress; exception to be confirmed by the re-audit. The three residuals below are what that review
is expected to leave once its findings are fixed. Nothing here is approved. Accepting each risk is
the owner's and is **pending review by Gareth Hughes**.
**Decided by:** the infosec agent names the residuals and their terms; the lead recorded them here
on the owner's behalf. Gareth Hughes said "Continue with 2d" on 2026-12-01, which is permission to
design, build and review without stopping, not acceptance of any risk. Pending review.
**Amends / Supersedes:** none. Records the residuals of
[0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md) point 8 and
[0032](0032-how-a-snapshot-is-made-and-when.md) points 3 and 5, and of
[0028](0028-saffron-runs-git-against-untrusted-repositories.md) point 10 as it applies to store
calls.
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) (under (c), bytes of a file outside
the working folder could be stored in the thread's store and drawn in the panel; seen by the user
only; no new recipient while the condition holds) · **Risks:** R-051 and R-052 to be raised, R-046
to be amended, each as an exception pending the owner. None of the three is in
`docs/risk-register.md` on this branch yet.
**Proposal:** none; feature [0005](../features/0005-slice-2d-snapshots-and-diff.md) sections 3, 4,
11.3, 13.1 ("Still owed") and 14.1 ("Not run"); the infosec review of slice 2d at `c394fb6`

## Context

Slice 2d runs Saffron's git, outside any sandbox, over a tree an agent wrote, and keeps the result
in the data folder. Three things about its safety cannot be closed inside the slice. Every check
and test of snapshot and diff safety ran on git 2.53.0; no 2.35.2 build was to hand and CI has
never run. The claim that no agent can read or alter `<data>/snapshots` rests on the spawn
contract's deny rules, and commands cannot run in the sandbox on the owner's machine (feature 0003,
Y-1), so it has not been seen live. And Saffron's `lstat` of a path, and git's own, both come
before git opens the file.

## Options Considered

### (a) Git versions
- **Accept until CI proves the floor (taken).** Snapshots and diffs run on any git at or above
  2.35.2.
- **Build a version gate now.** Snapshots only on git versions the hostile tests have passed on.
  Today that is 2.53.0 alone, so most machines would record nothing; and
  [0028](0028-saffron-runs-git-against-untrusted-repositories.md) weighed and declined a
  tested-versions list for git.
- **Raise the floor to 2.53.0.** The same effect for worktrees and projects as a whole.

### (b) The store out of agents' reach
- **Accept by configuration until Y-1 is fixed (taken).**
- **Hold slice 2d until a live test can run.** The fix is the owner's one-time AppArmor change; the
  slice would wait on it.

### (c) The `lstat` then `open` race
- **Accept for 2d, with a condition on who may receive the content (taken).**
- **Close it now.** Saffron would open each file itself without following links and hand git the
  content, so git never opens a work-tree path. A change to how every snapshot is made, after the
  checks of feature 0005 section 13 were run on the present design.

## Decision

> Slice 2d ships with three residual risks accepted as exceptions, each with its closing condition,
> if the re-audit confirms them and the owner accepts them.

1. **(a) Proven on git 2.53.0 only, with no version gate (R-051).** Snapshot and diff safety (no
   filter, hook or driver runs; content is byte-exact; nested repositories and links are not
   opened or followed) is shown by tests and checks on git 2.53.0 only. No gate is built, so an
   untested git at or above the floor 2.35.2 runs unsandboxed against an agent-written tree.
   **Closed when** CI's first green run includes the floor version, with the hostile-repository
   and snapshot tests in it.
2. **(b) The store's protection from agents has not been run live (R-052).** "No agent can read or
   alter `<data>/snapshots`" rests on the spawn contract's deny rules, by configuration. It has
   never been run live, because commands cannot run in the sandbox on the owner's machine (feature
   0003, Y-1). **Closed by** a live test once Y-1 is fixed, before slice 3 starts: an agent's
   command that tries to read and to write under `<data>/snapshots` must fail.
3. **(c) Git's `lstat` then `open` race (R-046, amended).** A file swapped for a link to a file
   outside the tree, between git's `lstat` and its `open`, has that file's bytes stored in the
   thread's store and drawn in the panel. **Accepted for 2d only, on condition that** no diff or
   snapshot content is handed to an agent or a provider until git no longer opens work-tree paths
   itself. The reviewer's diff (slices 3 and 4) and any restore are bound by it.

The exception holds only with the rest of 0031 and 0032 in place: the store in the 0700 data
folder, the pinned git and environment of 0028, Saffron's own look at every path, and content shown
to the user alone.

## Rationale

Each residual is real and none can be closed by more work inside the slice today. For (a), the
tests exist and are written to run per git version; what is missing is a machine that runs them on
the floor, which is CI's first run. For (b), the rule is the same one that already keeps agents out
of the rest of the data folder, and the missing proof waits on one fix on the owner's machine. For
(c), within 2d the bytes go only to the user's own data folder and the user's own screen, and the
user could read that file anyway; the harm begins when a diff or a snapshot is handed to an agent or
sent to a provider, which is what the condition forbids until the race is gone.

## Consequences

- **Positive:** the slice can be reviewed and merged with its limits written down, and the three
  conditions are checks a later slice can be held to.
- **Negative / trade-offs:** slice 3 cannot start until (b)'s live test has passed; slices 3 and 4
  cannot hand a diff to a reviewer agent until (c)'s condition is met; until CI runs, a machine with
  a git between 2.35.2 and 2.53.0 takes snapshots on trust.
- **Risks:** R-051 (new): an untested git at or above the floor; review at CI's first green run.
  R-052 (new): the deny rules unproven live; review when Y-1 is fixed, before slice 3. R-046
  (amended): the `lstat` then `open` race; review before any slice hands diff or snapshot content
  to an agent or a provider. All three as exceptions, pending the re-audit and the owner.

## Related Decisions

- [0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md),
  [0032](0032-how-a-snapshot-is-made-and-when.md), [0033](0033-the-diff-and-its-bounds.md),
  [0028](0028-saffron-runs-git-against-untrusted-repositories.md),
  [0029](0029-slice-2c-spawn-contract-and-isolation-canary.md),
  [0026](0026-exception-r-030-exact-always-allow.md) (the form of this record)
