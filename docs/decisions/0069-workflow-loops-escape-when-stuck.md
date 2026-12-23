# 0069. Workflow loops escape when they are stuck

**Status:** Accepted, by the owner (Gareth Hughes), 2026-12-15: "Yes, do all 3".
**Amends:** [0010](0010-workflow-format-v1.md) (the workflow format gains one loop option and one reserved returned field),
[0058](0058-slice-4bs-decisions.md) (what a `run` step returns).
**Feature:** [0028](../features/0028-loops-that-escape-when-stuck.md).

## Context

On 2026-12-15 a Feature cycle thread ran its build loop round after round with nothing changing.
- The project's `check` failed on three tests that had already failed in the baseline the owner accepted.
- The developer agent returned the same change each round, because the failures were outside its task.
- The loop had no way to see that it was stuck, and the agent had no way to say so.

The only escape was `max_rounds`, which spends every round first.

## Decision

1. **A loop stops when a round changes nothing.**
   - At the end of each round the engine records:
     - the thread's working tree, as its diff;
     - each `run` step's exit code and failing tests;
     - each gate's answer.
   - If that record equals the previous round's, the loop ends as if its rounds were used, and `on_exhausted` decides what happens (`ask` or `fail`).
   - The question the user sees says why: the round changed nothing and the same checks failed.
   - The loop option is `stop_when_unchanged`. It is on by default for every loop, and a workflow may set it to `false`.
2. **A `run` step reports its failing tests, and a check can be judged against a baseline.**
   - A `run` step's output gains `failures`: the failing test names Saffron recognises in the output of common runners, such as xUnit, dotnet test, pytest, Jest and Vitest, Go, cargo test and `node --test`.
   - It also gains `failures_known`, which is false when nothing in the output was recognised.
   - A `run` step may name an earlier `run` step as its `baseline:`. It then also returns:
     - `new_failures`: failures not in the baseline;
     - `new_exit_code`: 0 when every failure was already in the baseline, otherwise the command's own exit code.
   - Without recognised failures, both fall back to the command's own result. Saffron never guesses a pass.
   - *As built (feature 0028, review rounds 2 and 3):* only output from the runners Saffron reads (xUnit v3 and dotnet
     test on VSTest or the testing platform, pytest, Jest, Vitest, Go, cargo test and `node --test`) is accounted for.
     The failures are known only when each runner's own count agrees with the names, nothing aborted or stopped early
     (cargo's default fail-fast, pytest `-x`, a crash, a collection error), the output was not cut, and as many suites
     ran as in the baseline. The failing summary of a runner Saffron does not read (unittest, mocha, rspec, Maven,
     Gradle) makes the run unknown. A check judged against a baseline must run every suite (an early stop in both runs
     looks the same), and its non-test stages (format, lint, type checks) before its tests: a failure after the tests
     hides behind the baseline's test failures. This is point 2 as narrowed by the owner's [amendment](#amendment-owner-2026-12-15).
     Known residuals are R-082.
   - The shipped Feature cycle and Build with review, and the owner's own `~/.saffron` Feature cycle, judge their checks by `new_exit_code` against the accepted baseline. The developer and reviewer are told which failures were there before.
3. **An agent can say it is stuck.**
   - Every agent may return the reserved field `blocked` (text) in addition to its declared fields. Saffron's hidden preamble tells agents when to use it: when the remaining problem is outside their task or cannot be fixed by them.
   - A non-empty `blocked` ends the enclosing loop as in point 1, and the question shows the agent's reason.
   - Outside a loop, the thread asks the user with the reason.

## Consequences

- No loop spends its rounds repeating itself.
- A failure that was already there before the work began no longer holds up the cycle, and it is still shown to the developer and reviewer.
- Recognising test output is heuristic. An unrecognised runner falls back to the exit code, as today.
- The workflow skill and its examples document the new option and fields.

## Amendment (owner, 2026-12-15)

Point 2 is narrowed. The reviewer found that a check which runs non-test stages (format, lint, type checks, a privacy guard) after its tests can pass on baseline test failures with those stages never run or never seen. Claude asked whether the owner accepts the narrower rule: only output from test runners Saffron reads is accounted for, and other stages must run before the tests. The owner answered: "Yes, accept".

So `new_exit_code` is 0 only when the output from recognised runners fully accounts for the failures. A `baseline:` check must run its non-test stages before its tests (or only test runners). Saffron's own check and the shipped workflows follow that order. The residual is recorded in the risk register (R-082). Zero-wiring project commands (issue #28) should order detected stages this way.

## Amendment 2 (owner, 2026-12-15): `blocked` is for being stuck, and a changed round is still reviewed

A Feature cycle developer did a round's main work, then returned `blocked` because two review findings needed new test
tooling. The loop stopped before the reviewer saw the change. Claude asked whether to narrow `blocked`; the owner
answered "Yes".

1. **The wording agents are given** (the preamble and the field's schema description): say `blocked` only when nothing
   more can be done and another round would repeat the same result. Findings the agent chose not to do, or that need a
   decision, go in its summary for the reviewer and the user, not in `blocked`.
2. **A round that changed the working tree goes on to review.** When an agent returns `blocked` but the round changed
   the thread's tree, the rest of the round (its checks and review) still runs, and the loop ends and asks only after
   that, with the agent's reason on the card. `blocked` ends a round at once only when the round changed nothing.

## Amendment 3 (accepted on record, 2026-12-22): a failing check that was cut short is never judged as 0

Issue #60. Point 2 says a crash or an early stop is never judged. It was, when the runner had already accounted for its known
failures: `pytest` finished and the shell, a later stage or `pytest` itself was then killed (137, 139); and `go test` exits 1 when a
test kills its own process, so a new failure that never ran was judged 0. This narrows what passes; it lets nothing new pass.
It is about non-zero exit codes only: a run that ends with 0 passes, as before, even one a test ended itself with 0.

1. **An exit code of 124 or more is never judged as 0.** `timeout` uses 124 and 125, a shell 126 and 127 for a program it could not
   start, and 128 and more for one a signal ended. No runner Saffron reads uses any of them for a failed test. The issue asked for
   128; the four below it also mean that something did not run to its end. A script's `|| exit -1` gives 255, so it is not judged as
   passed either.
2. **Each runner's own sign that it was cut short makes the failures unknown.** Checked on 2026-12-22 against each runner's
   documentation or source, and by running each with a test that kills or exits its process:

| Runner | Exit code for a failed test | What it prints when cut short |
|---|---|---|
| Go 1.26 | 1, for everything | `signal: killed`; and, for `os.Exit` in a test too, no `FAIL` between the failed tests and the package's line: a line of its own, or the end of the line right before the package's |
| pytest 9 | 1 (0 to 6 documented) | Its banner of `!`, by its own texts or its full width; `Fatal Python error:`, `INTERNALERROR>`, or an xdist `node down:`; killed outright, no count at all |
| cargo 1.94 | 101 | `process didn't exit successfully:`, or a `running N tests` with no `test result:` |
| `node --test` 25 | 1 | A file as its own failure, `'test failed'`. **Nothing** when a test in that file had already failed: only its count of tests is lower |
| Jest 30 | 1 (`testFailureExitCode` may change it) | `Test suite failed to run` for a lost worker; with `--bail`, counts that do not add up to the total |
| Vitest 4 | 1 | `Unhandled Errors` for a lost worker; with `--bail`, counts that do not add up to the total |
| dotnet test, testing platform | 2 (0 to 14 documented) | The app's `Exit code:` and the run's own, anything but 2. **Nothing** when a test ends the app with 2: only the total is lower |
| dotnet test, VSTest | 1 (0 and 1 documented) | `Test Run Aborted`, `Catastrophic failure`, `[FATAL ERROR]` (already read) |
| xUnit v3's own runner | 1 | Its banner with no summary heading after it |

3. **Fewer tests than the baseline is not judged,** for node and the testing platform, the two that can lose tests and not say so. A
   change that removes tests while others still fail from before therefore keeps the check's own exit code.
4. **make's and the shell's own line about a signal** (`make: *** [Makefile:2: check] Killed`, `... Error 137`,
   `check.sh: line 2: 4021 Killed ...`, `Killed`) makes the failures unknown: they turn a killed stage's 137 into their own 1 or 2.
   `Terminated` is read from make only. For a background program the check stops itself, `sh` (dash) prints it when the check then waits
   for it (`kill $p; wait $p`), and such a check did run to its end; bash 5.3 prints nothing there, nor for a plain `kill`. So a
   later stage ended by SIGTERM under a shell script that then exits 1 is not seen.
5. **Go's `FAIL` may end another line.** A passing test that prints with no line end has it written straight after its text, so the end
   of the line right before the package's counts too. An indented line (four spaces or a tab) does not: that is what a test logs, and
   Go ends it itself, so a known failure's "want PASS, got FAIL" is not the end of its package. What is lost: a test that prints a
   line ending in `FAIL` itself, not indented, and then calls `os.Exit` is taken for a package that ended; and a run whose last test
   printed an indented text with no line end is not judged.
6. **A count must be ASCII digits and fit.** One that does not fit counts as cut short; totals stop at the largest number.
7. **The step says why it was not judged.** A failing check with a `baseline:` that was not judged ends its `summary`, which the shipped
   workflows give their agents as `check`, with "Not judged against the baseline: " and one of seven fixed reasons (placeholders,
   DQ-270, listed in feature 0028). Nothing from the output is in it.

A check that ran to its end with only known failures is still judged as 0; each runner has a test for it on recorded output. A test
that prints one of the cut-short lines itself makes the run unknown, which never passes. What is still not seen is in R-082 (4) and (5).

## Amendment 4 (accepted on record, 2026-12-23): missing test tooling is not being stuck (issue #37)

The shipped `developer` builds the harness, fixture or check a test needs, and never says `blocked` for it; a test whose command cannot run
at all is still written, and named in the summary. The shipped `reviewer` counts a behaviour changed with no test as a finding, `major`
where the project has tests, so the next round writes it. The `saffron-workflows` skill now says what `blocked` means in amendment 2's
words. Only Saffron's own files change: a user's own agents are theirs to edit.

## Amendment 5 (accepted on record, 2026-12-23): One more round takes a note

Issue #36, asked for by the owner. The card's answers could carry no words, so steering the next round meant Stop, then a message.
It adds no setting and changes no workflow file.

1. **One more round takes an optional note** (Try again too, the same button at a blocked step outside a loop), whichever of the three
   reasons ended the loop. It is what is in the composer, taken by the button or by Send, as Retry's note is. White space only is none.
2. **It goes to the next agent step to run,** after what that step is given and its task, as the user's own words and never in the fenced
   data. That is the round's first agent step. When the round begins with a command or a sign-off, the note waits for the agent after it.
   When a round runs no agent at all, it goes on to the next agent step that does run, even after the loop: the transcript shows it as
   sent, so it is not dropped. Two such notes both go, oldest first. When the workflow ends with no agent step after it (the last loop runs
   commands alone, or an `if` passes its agent over), it goes ahead of the next message to the agent that ran last, and is done with in the write
   that records that agent's session; until then a Retry sends it again, with the message. At a sign-off that was stopped the workflow
   can still go on: a message there goes to the last agent alone, and the note waits. A workflow always has an agent step (a start
   without one is refused), so there is always one to send to; at a stopped or failed command or report a message is refused, in words,
   as before. The next agent may be a reviewer after the loop: the note reaches it like any other, and its review still counts for the
   commit rule.
3. **One write.** The `decision` (with `note_chars`, never the text), the user's `message`, the cursor and the step's start are one
   command. The cursor names the message by its seq (`notes`) until the step it went to completes, and says `notes_given` once that
   step's session has begun. So a step begun again in a session without the note (a kill, a quit, a lost session) is sent it again, and
   one whose session has it is not, and a note in a turn the user stopped is dropped (amendment 7, point 8). Memory goes back with a refused write. A message or a Retry that runs one more round does the same.
   Left open: a kill after Saffron stored the session and before the CLI stored the message loses it to that session, mainly with
   `context: continue`, whose session is already there. Any message has that window. The transcript still shows the words.
4. **Accept as it is and Stop send no note,** and leave the text in the composer. After Stop, sending it runs one more round, as before.
   The line above the composer says which answer sends it as soon as something is typed.
5. The user's notes follow the task, so the task is not always last in what a step is sent (ADR 0055, point 5). They are the user's own
   words, as the task is, and nothing of the message's layout follows either.
6. This replaces "Answer the card above first" at a rounds card (DQ-176, answered "As built"); a gate that takes no Request changes keeps it.

Found on the way and fixed: at a loop that begins with a command or a report, One more round, Retry and a message were always refused with
"Saffron couldn't save that"; at one that begins with a sign-off, a message's or a Retry's words were neither stored nor sent; and
the last step's header was shown a second time when a sign-off went on to a command.

## Amendment 6 (accepted on record, 2026-12-23): Retry repeats what failed

Issue #76. An older build could not read a workflow that asked before any agent had run, and left it Failed. Retry there would have
sent the task to the first agent ahead of the sign-off. **No task starts before the sign-off that stands before it.**

What Retry does on a Failed thread whose cursor is at a question, read from the cursor and the loop's own `on_exhausted`, never from the
newest error:

| Where | Messages typed since the question failed | Nothing of the user's waits |
|---|---|---|
| A gate | Sent again, the words alone, to the agent they went to; then the gate asks again | The gate asks again; no agent starts |
| A loop that asks, or a blocked step outside a loop | One more round with their words, as a message itself does; the question comes after it | It asks again; no round runs |
| A loop with `on_exhausted: fail` | One more round with their words | One more round |

1. As elsewhere, an agent whose session has begun is sent the fixed text and not the message. A message the unreadable copy refused never
   reached a session. Such messages are sent, oldest first, but only those newer than the last turn that began, or may have (changed
   2026-12-23 with amendment 7, point 2; before, every one was sent until a Retry that carried them had run). An agent with no session is
   sent those, and the newest message even when it isn't known whether it was had. A refused message is not sent if the user types a new
   one instead of pressing Retry: the new one goes alone. A turn that failed before its session began is amendment 7.
2. A note typed with Retry goes with what is sent again. When the question is asked again it is the user's message and waits for the next
   agent step (amendment 5, point 2).
3. The older build's card says the copy can't be read. Where it now reads and the cursor is at a question, the card offers Retry.
4. Retry answers that the thread is busy when it is no longer at the place first read, for example because its push ended meanwhile.
   Asking again is one write: message, cursor, request and state. No card shows and no answer is taken for a question the store does not
   hold yet, whichever move led to it (a turn's end, an answer, Finish at a publish step, Retry).
5. Nothing is reopened when Saffron starts: such a thread stays Failed until Retry. A message at a gate after Stop still goes to the agent
   that ran last, or to the first in the file when none has (feature 0016, section 5), as the words alone.

## Amendment 7 (accepted on record, 2026-12-23): Retry sends again what the agent never had, in every thread

Issue #80. A message to an agent with an earlier session could fail before the CLI gave a session line (`connect_timeout`). Retry then sent
only the fixed text, so the agent never had the message, though the thread shows it.

1. **What is recorded.** `step_finished` says `session_began: false` when an agent's turn ended before its session began. Nothing is
   written when it did begin, when it can't be known (a kill; a runtime that failed its start-up check, which may have taken the message
   first), or for a step Saffron runs itself. A field, not a migration: a log without it reads as not known, and keeps the fixed text.
   (Since the same day a workflow's step that began and did not complete says `session_began: true`: ADR 0065, point 4. Retry reads it as before.)
   `stopped: true` beside `false` says that the user stopped that turn. Saffron closing is not the user's Stop and writes no such mark.
2. **What Retry sends.** Every message and every note typed with an earlier Retry that no session had, oldest first, then the note typed
   now; but **only words newer than the last turn that began, or may have**. Once a newer message has reached the agent the user has moved
   on, and an older one arriving after it would mislead (the same words typed again went twice). This holds for messages an older build
   refused too, so it changes amendment 6, point 1. With no such words, the session is sent the fixed text. Retry looks back to the last step that completed, or the question if that is later.
3. **A workflow step** whose session never had what the step is given (a later round with `context: continue`) is given it again, with the
   words after it. A step with no session is now sent a message that failed with it, too. The task is never sent as a message, and at a
   sign-off only the words go: amendment 6 holds.
4. **An agent with no session** is sent every message known not to have been had, not the newest alone. Where that isn't known, the newest.
5. **A turn's start the store refused** is written with the turn's end, so the message shown is also stored, and Retry finds it. Left open:
   if the store refuses both, or only the end, nothing is recorded and Retry sends the fixed text.
6. Retry answers that the thread is busy when another turn has failed since it read the thread, so two presses never send words twice. At
   a loop with `on_exhausted: fail` too, where a second press could start another round.
7. **A message typed instead of Retry** goes without the messages before it, as in amendment 6. To a step whose session never had its round,
   or that has not begun because the thread stopped between two steps, it goes after all the step is given: its values, `thread.diff` and
   the task (issue #81). They go once: a Retry after a message that took them, and whose session began, sends only what is missing. At a
   sign-off the words still go alone. When it isn't known whether the session had the round (a kill), the words go alone, as with Retry.
8. **What the user stopped is never sent again.** Words whose own turn, or a Retry that carried them, the user stopped before the session
   began are not sent by a later Retry, anywhere. That includes a One more round note in the stopped turn: it is dropped in the write that
   ends the turn, which narrows amendment 5, point 3. The step's own values and task still go, since it never had its round. An older
   message that failed by itself, and that the stopped turn did not carry, still waits. A thread stopped by an earlier build has no mark:
   its words are sent as before. If the store refuses the end of a stopped turn, the thread is Failed, and Retry there sends its words.

## Amendment 8 (accepted on record, 2026-12-23): a question that can't be saved is not asked

Issue #67. A turn that ended by asking the user (a sign-off, a loop's question, the publish stop, the project commands card) and whose save
the store refused left the thread at Needs you with no card, no Pause and no way on but a restart. Amendment 6's work had already closed
the same hole for a question asked by an answer, a Retry or a message, and made sure no answer is taken before the question is stored.

1. **The step goes back, and the thread fails there.** The workflow is put back to the step that ran, and the thread ends as Failed
   (`storage_failed`) with Retry in a second write, as a handoff the store refuses already does. That write also holds what the agent said and
   did, whose rows were already closed. If it is refused too, the thread still shows Failed with Retry; after a restart, Retry is offered at the same step.
2. **Retry runs that step again.** What the agent returned was never stored, so it can't be asked about. An agent is told to go on in the
   same session; a command runs again; the publish step stops again, and nothing was committed or pushed by it. Keeping the answer in memory
   and asking again without the agent was rejected: a restart would run the step again, so the two would differ.
3. **An open view is shown what a step returned with the question**, once both are stored.
4. **An end that throws as it is made** is made again as Failed (`interrupted`, `turn_threw`) with Retry; if that throws too, the thread is
   shown so and nothing is written. No input is known to cause it. Past the end, an exception leaves the thread as it ended.
   Between the two ends no answer is taken, at a sign-off, a loop, the commands card or the publish stop.
5. A write refused after the question was stored (the token's status) no longer takes the question away.
