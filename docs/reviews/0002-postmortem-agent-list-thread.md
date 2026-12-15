# Review 0002: postmortem of the agent-list fix built in Saffron

**Asked for by:** the owner (Gareth Hughes), 2026-12-15: a postmortem "on the build in the actual saffron app".
**Written by:** Claude, from the thread's event log in Saffron's database, the app's log, the thread's report
(`.saffron/reports/2026-12-15-3f720810.md`) and its commit.
**Subject:** the owner's Feature cycle thread "Resolve this issue" (thread `…720810`), on installed build
`0.1.0+202612151018`. It fixed the agent list opening as a 55 px strip, and was committed as `cbce26d`.

## Summary

The thread ended with a correct fix, real tests and a new geometry check for the real GTK window. The reviewer passed
it, and it merged cleanly. But it took three threads and most of a day's attempts to get there.
- **The two earlier threads never reached the work.** One looped on test failures that were not its own, and one had
  its check command refused.
- **The successful thread took 56 minutes, but only about a third of that was productive.**
  - The developer agent twice said it was blocked when it was not. It ran three rounds that did nothing.
  - It waited 11 minutes on a hung test.
  - The owner answered 58 command approvals.
- **The owner had to step in twice** before the agent did the work the reviewer asked for.

## The three attempts

| Thread | When (local time) | Outcome | Why |
|---|---|---|---|
| `…a46ca5` | 14:47 to 15:01 | Stopped | The baseline check failed on three sandbox tests that weren't marked host-only. Every round sent the developer back to failures it couldn't fix. |
| `…087a91` | 21:24 to 21:37 | Failed | The check command was refused as "couldn't tell what this command does with git". Its `[ ]` and `{ }` can't be read by the git guard (issue #35). |
| `…720810` | 21:38 to 22:34 | Committed | This report. |

## Timeline of the thread that worked

| Time | Round | What happened |
|---|---|---|
| 21:38 | Start | The baseline check ran: exit 0 after 129 s. The owner allowed the project command for the thread. |
| 21:40 | Intake | The intake agent wrote the brief with AC-1 to AC-8 in 40 s, and the owner accepted it. It was judged trivial, so there was no proposal or design step. |
| 21:41 | 1 | The developer changed `Popover` to re-measure, with no tests. The check passed. The reviewer **blocked**: no test or geometry check, and the cause was unconfirmed. |
| 21:43 | 2 | The developer fixed the reviewer's minor points, then returned **`blocked`**: it said no layout harness existed and that a GTK driver "can't be run in this step". |
| 21:49 | 3, 4 | The owner chose One more round twice. Each round took about 5 s: "No new changes this round", **`blocked`** again. |
| 21:50 | 5 | The owner stopped the thread and wrote "Why are you blocked? You should implement these tests yourself". The developer then worked for 9 minutes and **found the real cause**. Before layout, `Popover` measured the list at the surface's widest width, not the list's own width, so wrapping rows came back short. It added unit tests. The reviewer **blocked**: AC-4 and AC-5 were unverified. |
| 22:01 | 6 | The developer worked on the AC-4 test. **11 minutes went to a hung UI test run** (issue #33). The reviewer **blocked**: no CHANGELOG entry, and AC-5 unverified. |
| 22:15 | 7 | The developer added the CHANGELOG entry and marked AC-5 "deferred", returning **`blocked`**. |
| 22:19 | 8 | The owner stopped the thread and sent a note saying AC-5 was in scope, naming the project's `ui` command. The developer built the `AgentMenu` and `AgentMenuMinimum` geometry frames and ran them in all three themes. The reviewer passed with comments. |
| 22:32 | Close | Infosec was skipped (the developer said the change doesn't touch security). The decision log wrote no ADR. The final review passed with comments; Semgrep wasn't installed, so it didn't run. A report was written. |
| 22:34 | Commit | The owner committed, waiving review (see finding 6). |

**Cost:** 15 agent turns, about 42 minutes of model time and about 70,000 output tokens.

## What went well

- **The loop escape stopped wasted rounds early.** It stopped the developer as soon as it said `blocked`, so rounds 2,
  3, 4 and 7 cost seconds, not full rounds.
- **The reviewer held the line.** It refused to pass a fix with no test, then refused one with no real-window check. That
  pushed the developer to find the real cause, which round 1 had only guessed at.
- **The final change is well covered.**
  - Unit tests for the height rule.
  - An in-process test of the agent chip.
  - A real-GTK geometry guard, which now runs in `check-geometry.sh`.
- **The project command ran without asking after the first approval**, as intended (ADR 0067 point 6).

## What went wrong

1. **The developer agent stopped instead of building test tooling.** It said `blocked` four times. Each time, what it
   needed already existed: the headless geometry check and the `ui` command. The agent was told `blocked` meant "outside
   your task or you cannot fix it", which was too loose, and nothing told it that writing test tooling is part of the
   job. Fixed since in ADR 0069 amendment 2 (wording, and a changed round is still reviewed); the rest is issue #37.
2. **One More Round could not carry the owner's instruction.** Rounds 3 and 4 repeated the same `blocked` answer in 5 s,
   because the owner had no way to add a note. Stop, then a message, was the only way, and nothing on screen says so
   (issue #36).
3. **58 approvals.** The thread ran under "Ask before commands", so the owner answered every `grep`, `dotnet test` and
   `sed`. Most were reads or test runs in the thread's own worktree. This is most of the time the thread spent waiting
   on the owner.
4. **A test hang cost 11 minutes.** A UI test run hung on `ToolchainFoldersTests` (issue #33) until the agent's command
   gave up.
5. **Commands refused for git.** Three of the agent's commands were refused as `git_unsure`, and one as leaving the
   working folder. The agent recovered each time, but each cost a turn (issue #35 covers part of this).
6. **The commit needed a review waiver.** The report step writes `.saffron/reports/…md` into the worktree *after* the
   final review. The tree committed is then not the tree reviewed, so the Commit panel asks the owner to waive review.
   The report is also committed into the repository, which may not be wanted.
7. **What passed in the thread failed on `main`.**
   - The new field `scrollHeightQueued` breaks the naming rule (IDE1006). The thread's check runs only
     `dotnet format whitespace`, because the full format can't run in the sandbox, so it passed. It failed the full
     format check on merge and was fixed there.
   - The thread named its brief feature 0029, a number already taken on `main`, so it was renumbered to 0030 on merge.
8. **Infosec was skipped.** The owner's own `~/.saffron` Feature cycle runs infosec only when the developer says the
   change touches security. The shipped Feature cycle always runs it (owner, 2026-12-14). The owner's copy predates that
   decision.

## Recommendations

| # | Recommendation | Where it stands |
|---|---|---|
| 1 | Tell the developer agent that building the test tooling a test needs is part of its task, and keep `blocked` for when nothing more can be done. | Wording done (ADR 0069 amendment 2, merged); the agent's own instructions are issue #37 |
| 2 | Let One more round carry a note to the developer. | Issue #36 |
| 3 | Fix the hanging test. | Issue #33 |
| 4 | Read `[ ]` and `{ }` in the git guard. | Issue #35 |
| 5 | Write the report outside the worktree, or before the final review, so a finished thread can commit without a waiver, and don't commit reports by default. | **New: needs an issue** |
| 6 | Make the thread's check as strict as CI's format check (code-style rules included), or run the naming rules in the build. | **New: needs an issue** |
| 7 | Allocate feature numbers so a thread can't reuse one taken on `main`, for example by having intake read `docs/features/` on the default branch. | **New: needs an issue** |
| 8 | Cut the approval load. Offer "Allow for this thread" on read-only and test commands in the thread's own worktree, or suggest the owner switch modes when a Feature cycle starts. | **New: the owner's call** (it changes what is asked) |
| 9 | Update the owner's `~/.saffron` Feature cycle to the shipped one: infosec every round, the reviewer given the check output, the developer's summary and `blocked`. | For the owner; Saffron no longer ships it ([ADR 0071](../decisions/0071-saffron-ships-only-developer-reviewer-and-workflow-author.md)): the file that was shipped is now the tests' fixture, `tests/Saffron.Engine.Tests/FeatureCycle/workflows/feature-cycle.yml` |
| 10 | Install Semgrep where the final review runs, or have the review say clearly that it was skipped. | Minor |
