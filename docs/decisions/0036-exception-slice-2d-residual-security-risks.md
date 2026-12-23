# 0036 — Security exception: three residual risks of snapshots and the diff (R-051, R-052, R-046)

**Date:** 2026-12-01
**Status:** Accepted by the owner, 2026-12-03 ([owner review](owner-review-2026-12-03.md)): (c) R-046 accepted, item 3, on infosec's condition that no snapshot or diff content goes to an agent or a provider until the gaps are fixed; (a) R-051 changed, item 2: git 2.35.2 or newer runs without a prompt, an older or unrecognised git shows a warning with "Use this git anyway"; (b) R-052 closed, accepted on record (ADR 0042). Earlier: For the owner: (a) R-051 is item 2 and (c) R-046 is item 3 of the [owner review](owner-review-2026-12-03.md). (b) R-052 is closed by the live test of feature 0006 section 6.1, accepted on record (ADR 0042), 2026-12-03. Earlier: Proposed. Infosec's first verdict on slice 2d was REQUIRES CHANGES at `c394fb6`; its
findings F-1 to F-10 were treated in review round 1 (feature 0005 section 14.2). The re-audit at
`89f3ece` is APPROVED WITH EXCEPTION: it confirmed the three exceptions below (E-1, E-2, E-3) on
the terms written here, conditional on the decision records being corrected to match the code. This
text is that correction, and infosec's confirmation pass at `eb02c9f` confirmed the three exceptions.
If a later slice makes a turn or a publish step depend on a snapshot succeeding, the FIFO residual
below must be rated again. Accepting each
risk is the owner's and is **pending review by Gareth Hughes**. Nothing here is the owner's
acceptance.
**Decided by:** the infosec agent names the residuals and their terms; the lead recorded them here
on the owner's behalf. Gareth Hughes said "Continue with 2d" on 2026-12-01, which is permission to
design, build and review without stopping, not acceptance of any risk. Pending review.
**Amends / Supersedes:** none. Records the residuals of
[0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md) points 5 and 8 and
[0032](0032-how-a-snapshot-is-made-and-when.md) points 1, 3, 4 and 5, and of
[0028](0028-saffron-runs-git-against-untrusted-repositories.md) point 10 as it applies to store
calls. Touched by the departures X2d-R1 (the refresh), X2d-R3 (no user or system configuration on
a store call) and X2d-R4 (an exclude file that is not honoured).
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) (under (c), bytes of a file outside
the working folder could be stored in the thread's store and drawn in the panel; seen by the user
only; no new recipient while the condition holds. The system journal's record of a crashed git is
a place outside Saffron's data folder: below) · **Risks:** R-051 and R-052 raised and R-046
amended in `docs/risk-register.md` in review round 1, each as an exception pending the owner.
**Proposal:** none; feature [0005](../features/0005-slice-2d-snapshots-and-diff.md) sections 3, 4,
11.3, 13.1 (V2d-17 to V2d-24, "Still owed"), 14.1 ("Not run") and 14.2; the infosec review of
slice 2d at `c394fb6` and its re-audit at `89f3ece`

## Context

Slice 2d runs Saffron's git, outside any sandbox, over a tree an agent wrote, and keeps the result
in the data folder. Three things about its safety cannot be closed inside the slice. Every check
and test of snapshot and diff safety ran on git 2.53.0; no 2.35.2 build was to hand and CI has
never run. The claim that no agent can read or alter `<data>/snapshots` rests on the spawn
contract's deny rules, and commands cannot run in the sandbox on the owner's machine (feature 0003,
Y-1), so it has not been seen live. And Saffron's `lstat` of a path, and git's own, both come
before git opens the file; since review round 1 there is also one command, the refresh, in which
git reads tracked files Saffron has not looked at.

## Options Considered

### (a) Git versions
- **Accept until CI proves the floor (taken).** Snapshots and diffs run on any git at or above
  2.35.2.
- **Build a version gate now.** Snapshots only on git versions the hostile tests have passed on.
  Today that is 2.53.0 alone, so most machines would record nothing; and
  [0028](0028-saffron-runs-git-against-untrusted-repositories.md) weighed and declined a
  tested-versions list for git.
- **Raise the floor to 2.53.0.** The same effect for worktrees and projects as a whole, and it
  would say nothing about a git newer than 2.53.0.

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
> on the terms the re-audit and its confirmation pass at `eb02c9f` confirmed, if the owner accepts
> them.

1. **(a), E-1: proven on git 2.53.0 only, with no version gate (R-051).** Snapshot and diff safety
   (no filter, hook or driver runs; content is byte-exact; nested repositories and links are not
   opened or followed) is shown by tests and checks on git 2.53.0 only. So are four things review
   round 1 added, each a claim about that one git: the NTFS-name predicate and the words "Ignoring
   path" that the count reads from git's standard error (V2d-17); the refresh opening no special
   file and nothing behind a link (V2d-24); and `GIT_CONFIG_GLOBAL=/dev/null` with
   `GIT_CONFIG_NOSYSTEM=1` keeping the user's and the system's configuration out of a store call
   (V2d-18). No gate is built, so any git other than 2.53.0 at or above the floor 2.35.2, older or
   newer, runs untested and unsandboxed against an agent-written tree.
   **Closed when** CI's first green run includes the floor version, with the hostile-repository,
   snapshot and user-configuration tests in it; **and no later than** the first build offered to
   anyone but the owner.
2. **(b), E-2: the store's protection from agents has not been run live (R-052).** "No agent can
   read or alter `<data>/snapshots`" rests on the spawn contract's deny rules, by configuration. It
   has never been run live, because commands cannot run in the sandbox on the owner's machine
   (feature 0003, Y-1). **Closed by** a live test once Y-1 is fixed, before slice 3 starts. It must
   try three routes, each to read and to write, and each must fail: a command; a file tool; and
   the agent's own git pointed at `<data>/snapshots/<thread>/store.git`. What a writer there could
   do that `store_changed` does not catch: set a stat key in the store's own config
   (`core.checkStat`, `core.trustctime`, `core.ignoreStat`: the scan refuses only an include,
   `core.worktree` and a filter driver there), so that a changed file is missed; and put a FIFO or
   a link at the store's `info/exclude`, which blocks git's listing until its timeout or brings in
   patterns from elsewhere (V2d-20). Saffron replaces or removes that file before every capture,
   so the second needs a writer that acts between that and the listing.
3. **(c), E-3: git's `lstat` then `open` race, and the refresh (R-046, amended).** A file swapped
   for a link to a file outside the tree, between git's `lstat` and its `open`, has that file's
   bytes stored in the thread's store and drawn in the panel. Separately, the refresh (command 5a,
   `update-index --refresh`, run once when a listing passes a bound; X2d-R1) opens tracked files
   Saffron has not vetted, a file over the size bound among them, and stores nothing.
   **Accepted for 2d only, on condition that** no diff or snapshot content is handed to an agent or
   a provider until git no longer opens work-tree paths itself; **and that**, before any diff or
   snapshot content reaches an agent or a provider, an ignore file that cannot be honoured fails
   the capture or withholds that content. Today a user's `info/exclude` that is a link, a special
   file or over 1 MiB is read as "the user has none" and what it ignores is recorded (X2d-R4): it
   fails open, which is tolerable only while the content goes to the user alone. The reviewer's
   diff (slices 3 and 4) and any restore are bound by both.

**Raised by the re-audit from reading, measured by shell on git 2.53.0 (V2d-26, V2d-19), and left
as residuals of R-046.** A FIFO named
`.gitignore` in the work tree blocks git's untracked listing until its 60 s timeout, so an agent
can make a capture end `timed_out`; a FIFO named `.gitattributes` blocks the same way wherever
git has to hash or compare a file (the add command when a file is added; the index commands for a
racy entry), check V2d-26. No turn changes, and it
is one more way an agent can switch recording off (R-047, infosec F-5). And the system journal
keeps more of a crashed git than its command line (V2d-19): its environment, working directory,
open files and memory map. The environment holds Saffron's config pairs and the private index's
path; the command line names the work tree, the store and, for a diff, a file's path. The
core-file limit of 0 kept the memory's contents out, not that entry. Since 2026-12-23 the limit is one byte
(feature 0040, AC-13), at which Linux starts no crash handler it pipes to, so there is no entry either. Two cases
are left: a handler reached by a socket, and a hard limit that was already 0, which can't be raised.

The exception holds only with the rest of 0031 and 0032 in place: the store in the 0700 data
folder, the pinned git and environment of 0028, Saffron's own look at every path git stores (the
refresh reads tracked files without it and stores nothing), and content shown to the user alone.

## Rationale

Each residual is real and none can be closed by more work inside the slice today. For (a), the
tests exist and are written to run per git version; what is missing is a machine that runs them on
the floor, which is CI's first run. The backstop is there because CI has never run: without it the
exception has no end if CI stays unbuilt. For (b), the rule is the same one that already keeps
agents out of the rest of the data folder, and the missing proof waits on one fix on the owner's
machine; three routes, because each is held by a different rule. For (c), within 2d the bytes go
only to the user's own data folder and the user's own screen, and the user could read that file
anyway; the harm begins when a diff or a snapshot is handed to an agent or sent to a provider,
which is what the condition forbids until the race is gone. The same holds for an ignored file
recorded because its ignore file was not honoured: on the user's screen it is a surprise, in a
provider's hands it is a disclosure.

## Consequences

- **Positive:** the slice can be reviewed and merged with its limits written down, and the three
  conditions are checks a later slice can be held to.
- **Negative / trade-offs:** slice 3 cannot start until (b)'s live test has passed on all three
  routes; slices 3 and 4 cannot hand a diff to a reviewer agent until both of (c)'s conditions are
  met; no build can be offered to anyone but the owner until (a) is closed; until then a machine
  with any git other than 2.53.0 takes snapshots on trust.
- **Risks:** R-051: an untested git at or above the floor; review at CI's first green run with the
  floor git, and before any build goes to anyone else. R-052: the deny rules unproven live; review
  when Y-1 is fixed, before slice 3. R-046 (amended): the `lstat` then `open` race, the refresh's
  unvetted read, a FIFO named `.gitignore` (60 s) or `.gitattributes` (up to 120 s), the journal's record of a
  crash; review before any
  slice hands diff or snapshot content to an agent or a provider. All three as exceptions,
  confirmed by the re-audit and its confirmation pass, pending the owner.

## Related Decisions

- [0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md),
  [0032](0032-how-a-snapshot-is-made-and-when.md), [0033](0033-the-diff-and-its-bounds.md),
  [0028](0028-saffron-runs-git-against-untrusted-repositories.md),
  [0029](0029-slice-2c-spawn-contract-and-isolation-canary.md),
  [0026](0026-exception-r-030-exact-always-allow.md) (the form of this record)
