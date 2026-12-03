# Owner review, 2026-12-03: what slice 2 still needs from you

**For:** Gareth Hughes
**Why this page:** [ADR 0042](0042-what-comes-to-the-owner.md). Slice 2 left more than 300 items "pending the owner's
review". Claude went through all of them. Routine ones are now **accepted on record (ADR 0042)**: still reversible,
no longer waiting. The ten below are the ones the rule sends to you:

1. **security exceptions:** a known risk left open, or a finding not fixed;
2. **changes to a settled decision:** an Accepted ADR, or a line under "Settled decisions" in `AGENTS.md`;
3. **what users see or what leaves the machine:** behaviour the design doesn't settle, or new data, party or
   network call.

Already settled, so not here: P-1, P-2, P-3 and P-7 (you answered them); the design answers of ADR 0037 (from the
designer and you); slice 2's end state, which you saw live on 2026-12-03 (M-B1 to M-B5, a worktree edit, the diff,
a refused commit); R-052, closed by a live test.

Each item is several records grouped by subject, so you can answer once per subject.

## Security exceptions

### 1. Always allow remembers the exact command only (R-030)

When you press Always allow, Saffron saves the exact text of that one command, such as `npm test`. The same text
can do something different later: the agent may have edited the script it runs, or a `cd` may have moved it to
another folder.

- **Why you:** kind 1. Infosec approved slice 2b with this as its one exception
  ([0026](0026-exception-r-030-exact-always-allow.md)). It also means Always allow can't offer "commands starting
  `npm install`" as the WsApproval frame shows ([0025](0025-slice-2b-permissions-and-approval.md) point 2, 2b O-2).
  Every prefix design leaked in review.
- **Options:** (a) accept as built: exact text, plain commands only, per thread, inside the sandbox with no
  network; (b) remove Always allow until prefix rules are built on a list of known-safe forms.
- **Recommendation: (a).** The sandbox limits what a re-run command can reach. Prefix rules come back later as
  their own proposal.

Accept

### 2. Snapshot safety is proven on one git version only (R-051)

Snapshots and the diff were tested on git 2.53.0 only. Saffron accepts any git from 2.35.2 up and has no check
that refuses an untested version.

- **Why you:** kind 1, infosec's exception (a) in [0036](0036-exception-slice-2d-residual-security-risks.md).
- **Options:** (a) accept until CI runs the tests on 2.35.2, and in any case before a build goes to anyone else;
  (b) refuse every git but 2.53.0 now.
- **Recommendation: (a).** CI is being set up now. (b) would block anyone on a distribution's older git.

Git doesn't change that much between versions, I don't want to add a lot of work here, can we assume any patch version of 2.35? And also allow people to use any version with a warning / button similar to the claude code situation?


### 3. Saffron's own git reads files an agent wrote (R-046, R-047, R-032)

To take a snapshot, Saffron runs git, outside the sandbox, over a folder an agent controls. Saffron neutralises
everything in git that could run a program, but some small gaps remain:
- a file swapped for a link while git reads it can put a file from outside the folder into the snapshot;
- a pipe named `.gitignore` can stall a snapshot for 60 to 120 seconds;
- the system journal keeps a crashed git's command line and environment;
- an agent can stop its changes being recorded, for example by making 20,001 files (R-047).

A related choice ([0032](0032-how-a-snapshot-is-made-and-when.md) point 1): if your `.git/info/exclude` is a link
or over 1 MiB, Saffron ignores it, so files it would hide are recorded in the thread's store, on your machine only.
The other choice is to fail the snapshot.

- **Why you:** kind 1, infosec's exception (c) in [0036](0036-exception-slice-2d-residual-security-risks.md), and
  the leftover gaps of R-032 and R-047.
- **Options:** (a) accept for now, on infosec's condition: no snapshot or diff content goes to an agent or a
  provider until these are fixed; keep recording past a bad exclude file; (b) the same, but fail the snapshot when
  the exclude file can't be honoured.
- **Recommendation: (a).** Today the content goes only to you, in the panel. The condition makes sure it is fixed
  before slices 3 and 4 hand a diff to a reviewer agent.


Why does it ignore it if it's over 1mb? Not sure what the fix is here? 

### 4. Commands can read the machine outside your home folder (R-054)

Saffron's own sandbox (slice 2e) hides your home folder and Saffron's data, and allows writes only in the thread's
folder and `/tmp`. Commands can still read the rest of the machine, read-only: `/mnt`, `/media`, `/opt`, projects
kept outside home, and from a worktree the main repository's `.git/config`. Anything a command reads can reach the
model, and so Anthropic.

- **Why you:** kind 1 (a known risk left open), and kind 3 (what can leave the machine). It replaces R-031 and
  narrows R-014.
- **Options:** (a) accept as built; (b) also hide the main repository's `.git/config` from worktree threads, and
  `/mnt`, `/media` and `/srv`, before slice 3.
- **Recommendation: (b), as a small follow-up.** A `.git/config` can hold a token in a remote URL, and the other
  folders are rarely needed by a build. Accept (a) until then.

Accept this. 

### 5. Leftover risks from trusting the Claude Code CLI (R-024, R-026, R-027, R-028, R-033, R-036, R-041)

Saffron pins the CLI binary, hashes it, checks every call it reports, and runs a canary check before trusting a new
version. Small gaps remain:
- a process running as you could swap the CLI or `saffron-bridge` between Saffron's check and the start (R-024,
  R-028);
- Saffron's own "inside the folder" check can disagree with what a tool touched, for example through a changed
  link (R-027);
- a later CLI could start reading files an agent can edit, or a new project file the canary doesn't plant (R-026,
  R-036);
- the CLI runs git itself with the repository's config (R-033);
- My checkout threads in one project share the CLI's cache folder, which isn't deleted with a thread (R-041).

- **Why you:** kind 1. Each is a known risk left open.
- **Options:** (a) accept as a group, reviewed again at each CLI version Saffron adds; (b) take any one out to be
  fixed first.
- **Recommendation: (a).** Each one needs something already running as you, or a future CLI change that the
  per-version checks are there to catch.


Accept

### 6. What Saffron, the CLI and agents leave in your repository (R-034, R-035, R-037, R-038, R-039, Z-1)

A New worktree thread adds a branch, `saffron/<title words>-<6 hex>`, and a worktree record to your repository
(R-037, R-038). The CLI writes empty files into `.git` and, in My checkout, appends a block to `.git/info/exclude`
at every start. Saffron removes exactly those after each turn, which means Saffron edits your `.git` (Z-1, R-039).
An agent can also leave code that your own tools run later, such as a `Makefile` or a `.husky` hook (R-034). In My
checkout, agents edit your real files beside your own work, edits don't ask, and two threads can work in one
checkout at once (R-035, 2c O-10, O-15).

- **Why you:** kind 1 (R-034, R-039) and kind 3 (behaviour the design doesn't settle).
- **Options:** (a) accept as built; (b) stop tidying `.git` and leave the CLI's entries there; (c) make My checkout
  edits ask, like commands.
- **Recommendation: (a).** Agents can't write to `.git` and can't commit. Snapshots (slice 2d) now record what
  changed in My checkout, and New worktree is the default.


Implications of not being able to write to git? Does this mean that there couldn't be a step in the process which commits / pushes to git and opens a PR? Long term I want this to be software factory-ish where minimal input is required when enabled. 


## Changes to a settled decision

### 7. Snapshots live in Saffron's own store, kept until the thread is deleted (2d O-1, O-13; R-043, R-048)

ADR 0012 put snapshots in your repository under `refs/saffron/…`. Slice 2d keeps them in a store per thread in
Saffron's data folder, so nothing is written into your repository
([0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md)). They are kept, with no size or age limit, until
the thread is deleted ([0034](0034-the-snapshot-record-and-retention.md) point 5). The store is a second,
unencrypted copy of the folder's changing files, secrets included when git doesn't ignore them (R-043), and it only
grows (R-048).

- **Why you:** kind 2, it amends Accepted ADR 0012 and the `AGENTS.md` line about shadow snapshots; the retention
  is kind 3.
- **Options:** (a) accept both; (b) snapshots in your repository, as 0012 first said; (c) accept the store, but
  add a cap by age or size.
- **Recommendation: (a).** Nothing in your repository can be pushed by accident, and a deleted thread takes its
  snapshots with it. A cap can come with the settings slice.

Accept

### 8. New events, states and outcomes in the thread model (ADR 0011)

ADR 0011 fixes the thread states, the reasons a thread needs you and the event kinds. Slice 2 added to them:
- the `tool_result` outcomes and the Failed card with Retry ([0021](0021-slice-2a-tool-calls-failure-and-retry.md)
  points 2 to 4);
- the `request` and `decision` events, and quitting while a request waits leaving the thread Failed with Retry
  ([0025](0025-slice-2b-permissions-and-approval.md) points 5 and 10);
- the `workspace` event ([0027](0027-projects-and-worktrees.md) point 7) and the `snapshot` event
  ([0034](0034-the-snapshot-record-and-retention.md) point 3).

Nothing is removed, and "a tool call is durable before it runs" holds again since slice 2b.

- **Why you:** kind 2, additions to Accepted ADR 0011. The additions from the design answers (ADR 0037) are
  already yours and the designer's, so they are not here.
- **Options:** (a) accept the additions; (b) say which to change.
- **Recommendation: (a).** Each one is drawn or implied by a frame, and old events still read.

Not really sure what the ask is here? If it's juts new events that's accepted.

## What users see, or what leaves the machine

### 9. Git folder names can reach Anthropic from My checkout (R-042)

In a My checkout thread, a file listing (Glob) can include names of things under `.git`: branch names, hook names,
object ids. Those names go to the model and so to Anthropic. The contents of `.git` are still refused.

- **Why you:** kind 3, data leaving the machine.
- **Options:** (a) accept: names only, never contents; (b) end the turn when a listing names anything under
  `.git`, as worktree threads do.
- **Recommendation: (a).** (b) would end turns on ordinary searches such as `**/*`. Branch names are rarely
  sensitive.

Accept

### 10. Send the bug report to Anthropic (P-8)

The CLI's own sandbox can't start any command on default Ubuntu, and on 2.1.333 not in a main checkout either. A
short report is drafted in [feature 0006](../features/0006-slice-2e-command-sandbox.md) ("Upstream report"). Nothing
has been sent.

- **Why you:** kind 3, a report to an outside party, in your name.
- **Options:** (a) send it as drafted, from your account; (b) don't send.
- **Recommendation: (a).** It holds no personal data or project content: versions, error text and the steps to
  reproduce.

Don't send

### 11. No CLI version after 2.1.332 is trusted yet (R-055)

The installed CLI updates itself (2.1.334, then 2.1.335 on 2026-12-03). Saffron shows each new version as
untested until you press "Use this version anyway". The live run passed on both versions, but five of M-B6's
checks weren't re-run: four because the old spike driver uses the 2b contract, and M-C5 because it needs a token.

- **Why you:** kind 1, a known risk left open for now.
- **Options:** (a) keep the risk open while Claude ports the driver to contract 9 and runs the four checks, then
  add the new versions, with M-C5 following the token mode (issue #4); (b) trust 2.1.334 and 2.1.335 now on the
  live run's evidence.
- **Recommendation: (a).** Until then you press "Use this version anyway" once per new version, as you did today.


Accept

### 12. No agent commands on stock Ubuntu 24.04 (R-056)

Ubuntu 24.04 LTS blocks the user namespaces Saffron's sandbox needs, and ships no exception for bwrap (24.10 and
later do). There every command is refused: the agent is told why and the file tools still work, but nothing tells
the user how to fix it. Every fix needs root.

- **Why you:** kind 3 (what users see) and a change to proposal 0002's rule that Saffron changes nothing on the
  system.
- **Options:**
  - (a) show the user a one-time message naming the cause and the fix (the AppArmor profile below, or upgrading),
    and change nothing on the system;
  - (b) as (a), and the `.deb` installs an AppArmor profile that lets `/usr/bin/bwrap` create user namespaces (what
    CI does); the AppImage can't, so AppImage users still get (a);
  - (c) leave it as it is: commands are refused, with the reason given to the agent only.
  - Not offered: switching the restriction off for the whole machine (`sysctl`), which weakens every program.
- **Recommendation: (a) now, (b) later.** The message costs nothing and keeps the no-system-change rule. The
  `.deb` profile is worth it once releases exist, because 24.04 is the most common Ubuntu for years yet.

Lets just do B now.

## Your answer

Reply with one line, for example: **"Accept all recommendations"**, or **"Accept all except 4 (a), 6 (c)"**.

I have replied in-line.

## Answers, 2026-12-03

Gareth Hughes answered inline above, and confirmed items 3 and 6 in chat: "Yes, those are accepted now".

1. R-030: accepted, (a). [0026](0026-exception-r-030-exact-always-allow.md) is Accepted.
2. R-051: changed. Git 2.35.2 or newer runs without a prompt (2.35.2 carries the safe.directory fix); an older or
   unrecognised git shows a warning with "Use this git anyway", like the CLI's untested-version card, because
   for example Ubuntu 22.04 ships 2.34.1 with the fix backported. No requirement to test every version.
   Follow-up: Claude.
3. R-046, R-047, R-032: accepted, (a), on infosec's condition that no snapshot or diff content goes to an agent or a
   provider until the gaps are fixed. A bad exclude file is treated as none and recording carries on.
4. R-054: accepted, (b). Follow-up: Claude hides the main repository's `.git/config` from a worktree's commands,
   and `/mnt`, `/media` and `/srv`; (a) stands until then.
5. CLI leftover risks (R-024, R-026, R-027, R-028, R-033, R-036, R-041): accepted, (a).
6. Your repository (R-034, R-035, R-037, R-038, R-039, Z-1): accepted, (a). His note: long term he wants a
   "software factory" with minimal input. Agents not writing git doesn't block that, because Saffron's own
   `publish` step ([0010](0010-workflow-format-v1.md)) commits, pushes and opens PRs. An opt-in to publish
   without asking would amend [0012](0012-git-snapshots-and-publish.md) and comes to the owner when the publish
   slice is built.
7. Snapshots in Saffron's store (R-043, R-048): accepted, (a).
   [0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md) is Accepted.
8. Thread model additions: accepted, (a): "if it's just new events that's accepted".
9. R-042: accepted, (a).
10. P-8: declined. The bug report is not sent.
11. R-055: accepted, (a). Follow-up: Claude ports the V2b driver to contract 9 and runs the checks.
12. R-056: (b) now. The `.deb` will install an AppArmor profile for `/usr/bin/bwrap`, which amends proposal 0002's
    no-system-change rule for the `.deb` only. No `.deb` build exists yet, so the profile and its install step are
    prepared for the first release build. AppImage and dev-build users get a one-time message naming the cause and
    the fix. Follow-up: Claude.

## Appendix: accepted on record (ADR 0042), 2026-12-03

Counted by record. Items that went to the owner are not in these counts.

| Source | Accepted on record | Went to the owner |
|---|---|---|
| ADRs | 0018, 0020, 0022, 0023, 0024, 0028, 0030, 0033, 0035, 0037, 0041 in full (11); 0021, 0025, 0027, 0029, 0032, 0034, 0036, 0040 except the points named (8) | 0026 and 0031 in full; points of the 8 partly accepted |
| Feature 0002 (2a) | D-1 to D-16, X-1 to X-5, the review-fix decisions, the F10 question (21 and the review fixes) | none |
| Feature 0003 (2b) | O-1, O-3, O-5 to O-9; D-1 to D-24 except D-10, D-11, D-13; Y-1 to Y-7; X2b-A1 to I7 (65) | O-2 and D-10 (item 1); O-4, D-11 and D-13 in item 8 |
| Feature 0004 (2c) | O-1 to O-15 except O-5, O-10, O-15; D-1 to D-34 except D-9, D-10, D-33; Z-2 to Z-6; X2c (40) (88, and the review fixes) | Z-1, O-5, O-10, O-15, D-9, D-10, D-33 (item 6); R-042 (item 9) |
| Feature 0005 (2d) | O-2 to O-16 except O-13; D-2 to D-30 except D-14, D-26; Z2d-1 to 8; X2d (70) except X2d-R4 (118) | O-1, D-1, O-13, D-26 (item 7); D-14 (item 8); X2d-R4 (item 3) |
| Feature 0006 (2e) and proposal 0002 | P-4, P-5, P-6; D-1 to D-12; OQ-2 (16). OQ-1 is with the designer | P-8 (item 10) |
| Risk register | R-014, R-016, R-020, R-021, R-023, R-025, R-029, R-031, R-040, R-044, R-045, R-049, R-050, R-052, R-053 (15) | 21 rows, all Open (items 1 to 7 and 9) |
| Owner's note | the design-answer follow-ups (DQ-62: follow the frame; DQ-24: Download from the release page of ADR 0009; block window shortcuts behind a dialog); git memory limit and `core.bigFileThreshold`; engine tests' GTK lockfile; the lost minor finding R11; the unmeasured cold-cache snapshot time | items 1 to 10 |

The other routine ones were already named in the records. Claude's reading of the rule: an amendment that keeps
what a settled decision promises (a file name, a folder layout, a step of the spawn contract) is routine and is
noted in its record; one that changes the promise comes here.
