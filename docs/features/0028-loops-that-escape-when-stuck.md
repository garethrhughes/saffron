# Feature 0028: Loops that escape when they are stuck

**Status:** Built (2026-12-15; review rounds 2 to 4 fixed).
**Decision:** [ADR 0069](../decisions/0069-workflow-loops-escape-when-stuck.md).
**Classification:** internal. Test names and command output stay local, are never logged and are not sent anywhere new.

## Why

A Feature cycle ran four build rounds on three failures that had already failed in the accepted baseline. The developer agent could not fix them and kept returning the same change. ADR 0069 has the detail.

## Acceptance criteria

**AC-1. Unchanged rounds stop the loop.**
- At the end of each round, the engine stores a fingerprint of the round in its loop condition event:
  - a hash of the thread's diff;
  - each `run` step's exit code and its sorted `failures`, or a hash of its output with digits removed when `failures_known` is false;
  - each gate's decision and feedback.
- When it equals the previous round's fingerprint, the loop ends as exhausted, with the reason `unchanged`. `on_exhausted: ask` asks the user. The question carries a placeholder line: "Round N changed nothing: the same checks failed." (DQ-235).
- `fail` fails the thread with that reason, retryably.
- `stop_when_unchanged: false` turns this off.
- The parser refuses a non-boolean value, with a line number.

**AC-2. Failing tests are recognised.**
- `RunStepOutput` gains:
  - `failures`, a list of failing test names, distinct, in order, at most 200 and each at most 300 characters, cleaned of hidden characters;
  - `failures_known`, a boolean.
- There is one recogniser per runner format, each with real samples in its tests:
  - xUnit v3 `[FAIL]`;
  - `dotnet test` / MTP `failed <name>`;
  - pytest `FAILED <node>`;
  - Jest and Vitest `✕` / `FAIL <file>` plus the test titles;
  - Go `--- FAIL: <name>`;
  - cargo `test <name> ... FAILED`;
  - `node --test` `not ok N - <name>`.
- An exit code of 0 gives `failures: []` and `failures_known: true`.

**AC-3. Checks are judged against a baseline.**
- `baseline: <step id>` on a `run` step names an earlier `run` step. The parser refuses an unknown id, or one that isn't a `run` step.
- The step also returns:
  - `baseline_failures`;
  - `new_failures`;
  - `new_exit_code`: 0 if the exit code is non-zero, both runs have `failures_known`, and every failure is in the baseline. Otherwise it is the command's own exit code.
- A timeout is never 0.

**AC-4. The shipped workflows and the owner's file use it.**
- `feature-cycle.yml` and `build-with-review.yml` under `src/Saffron.Core/Defaults/workflows` (`feature-cycle.yml` removed by
  [ADR 0071](../decisions/0071-saffron-ships-only-developer-reviewer-and-workflow-author.md); now a test fixture):
  - set the loop's check condition on `checks.new_exit_code == 0`;
  - pass `baseline_failures` and `new_failures` to the developer and reviewer.
- If Build with review has no baseline step, add one in the same way as the Feature cycle.
- The main session updates `~/.saffron/workflows/feature.yml` after the merge. It is the owner's own file, so it is not edited by the developer.

**AC-5. Agents can say they are blocked.**
- `blocked` is a reserved returned field for every agent. It is not declared, is never refused as an extra field, is cleaned, and is at most 2,000 characters.
- The preamble explains it, briefly.
- A non-empty `blocked` ends the enclosing loop with the reason `blocked`; the ask shows the agent's text, as data.
- Outside a loop, the thread goes to needs_you with the same question.
- The developer agents that Saffron ships (and the workflow skill's docs) mention when to use it.

**AC-6. What the user sees.**
- Stages and the step header show the end reason: unchanged, blocked or rounds used.
- The returned block shows `failures`, `new_failures` and `blocked`.
- Placeholders are DQ-235 and DQ-236 (Squirrel note e7f0a65a).

**AC-7. Records.**
- The workflow skill and its examples document `stop_when_unchanged`, `baseline:` and `blocked`.
- A CHANGELOG entry and an As built section.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | Failing test names are drawn from a check's output, which is already stored and given to the thread's agents; a round fingerprint is a hash |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The developer and reviewer already see the check's output |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | It is kept in the thread's events, like a step's other output |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | Nothing leaves the machine that did not before |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It concerns tests and workflow rounds only |

**Result:** No PIA: the workflow's existing data is summarised for the loop, and nothing new leaves the machine or is logged.

## Tests

- Test first.
- Engine tests use the fake provider:
  - a loop whose agent returns the same thing with a failing check stops after round 2 with `unchanged`;
  - a changing diff keeps going;
  - `blocked` stops the loop in round 1;
  - baseline failures alone pass the check condition;
  - a new failure doesn't.
- No timing in tests (ADR 0056).

## As built

- **The round's diff (AC-1).** Measured just before the walk that ends a round with `until` false: Saffron captures the
  thread's tree into its own snapshot store (the capture the commit draft uses, under the snapshot lock, within the
  after-turn budget) and keeps only the tree id. The diff from the fixed baseline is a function of that tree, so no diff
  text is read or stored. The Scratchpad has no diff (an empty diff); a project folder Saffron cannot snapshot (no git),
  or a capture that fails or runs out of time, leaves the round unjudged, so it never ends a loop as unchanged.
- **What is judged.** A round with no diff and no `run` step or gate output in the loop is not judged: a Scratchpad
  writer and critic loop is never stopped as unchanged. A `run` step counts its exit code and sorted failures, or with
  `failures_known` false a hash of its output with every digit removed; a gate its decision and feedback. Only the
  64-character SHA-256 is stored, on the `condition` event (`fingerprint`, and `ended`: `rounds`, `unchanged` or
  `blocked`). A round is compared only with the round just before it.
- **Order.** `blocked` ends the round at once and the loop's `until` is not read for it (round 2: it may hold on an
  earlier round's outputs). Otherwise unchanged, then rounds used.
- **Ending the loop.** All three go through `on_exhausted` and the existing `rounds_exhausted` question; the request
  carries `ended` and the blocked step, so the card is the same after a restart. `fail` fails retryably with the code
  `rounds_exhausted`, `loop_unchanged` or `agent_blocked`. One more round and Retry run another round, which is judged
  against the one before it.
- **Blocked outside a loop.** The walk stops `Held` at the step; the cursor keeps it (`held: true`). The thread needs you
  with the same question: One more round (labelled Try again) runs the step again, Accept as it is goes on past it.
- **Baseline (AC-3).** `baseline: baseline` names Saffron's own check before the change and is allowed only on
  `run: project.commands.check`. A baseline step that was skipped or never ran is unknown, so `new_exit_code` is the
  step's own exit code.
- **`blocked` (AC-5).** Optional in every schema (no `maxLength` since round 2: the engine cuts), never required; a declared field of that name is
  refused. Kept after the declared fields, cleaned of hidden characters, trimmed and cut to 2,000 characters; an
  empty or null value is left out; anything else is refused as "blocked must be text.". The preamble's sentence is
  given to workflow steps only.
- **UI (AC-6).** The rounds card's title and body by reason, the blocked text as a field (DQ-235, DQ-236 placeholders);
  the step header adds "· loop stopped: …"; Stages' "What happened next" is `LoopStopped` with its sentence.

## As built, round 2

The reviewer blocked (1 Blocker, 5 Majors) and infosec blocked (1 High, 1 Medium). Fixed:

- **A pass is never guessed (Blocker; infosec Medium; ADR 0069, point 2).** `failures_known` (and so `new_exit_code` 0)
  needs the output to account for every failure: each runner seen printed its own count and it equals the names read for
  it (xUnit v3's "Failed: N" per assembly, VSTest's and the testing platform's totals, pytest's "N failed", cargo's
  "test result", Jest's "Tests:", Vitest's "Tests", node's "fail N"); no abort marker (xUnit "Catastrophic failure" or an
  "Errors" count, a test host crash, pytest `ERROR` and "Interrupted", Jest "Test suite failed to run", Vitest "Failed
  Suites", a Go `panic:` or `[build failed]`, node "cancelled"); the kept output not cut (the run step's 64 KiB tail;
  its possibly partial first line is left out); no more than 200 names; and as many suites (assemblies, packages,
  binaries, files) reported as the baseline did. Go prints no count: each failed test is tied to its package's
  `FAIL\t<pkg>` line and named "<pkg> <test>", and a FAIL line with no test, or a test with no package line, is unknown.
  A pattern that runs out of time is unknown (infosec LOW-1). pytest names need `::`; Jest names carry their file. The
  recognisers are tested on real output captured from each runner (`tests/Saffron.Core.Tests/Workflows/TestOutputs/`),
  including passing tests that print `[FAIL]`, `not ok`, `FAILED`, `✕` and `●` text. Residual: a test that prints a
  line in Go's `--- FAIL:` shape is named too; that can only add a failure, never make a pass.
- **This repository's `check`** runs every test app, then fails if any failed, so a baseline sees every failing app.
- **`blocked` with stale outputs (Major; infosec High).** A round a `blocked` ended never reads `until`; it always asks,
  or fails under `fail`, and never continues silently under `on_exhausted: continue` (Major). Tested in the walker and the
  engine with the Feature cycle's nesting (outer round 2, the developer blocked after round 1's passing check and review).
- **Gate loops (Major).** A round in which a gate was answered with anything but accept is never judged unchanged.
  "the same checks failed" is said only for a loop with a `run` step; otherwise "Round N changed nothing.".
- **Infosec I-1.** The rounds card names the part of the loop's condition not met: the agent that has not met it
  (infosec, say) or "your sign-off" for a gate (`RoundsCard.Agent` is now that agent, `Gate` the gate; DQ-235 words).
- **Mutants (Major).** Tests for the same feedback with a new decision and the same failures with another exit code.
- **node's spec reporter (Major).** `✖ name (Nms)` lines are recognised; a passing test's printed `not ok` line is not a
  failure, since node's own summary picks the reporter and its count must agree.
- **Minors.** Status Built; `maxLength` dropped from the schema sent to the CLI; OutputText's "…N more characters" marker
  is never part of a name; the gate path's "loop stopped" header shows live (posted once the store holds the answer);
  geometry guards `RoundsUnchanged`, `RoundsBlocked` and `RoundsBlockedMinimum` (the cards and the blocked field row;
  the card's title, sentence and fields now carry design ids).
- **Known residual (infosec LOW-2), [R-081](../risk-register.md).** Each round's capture leaves unreferenced objects in
  the thread's own snapshot store until the thread is deleted; pruning that store when a thread ends is the follow-up.

## As built, round 3

Infosec approved round 2 with comments; the reviewer blocked on two false passes and on guards no test could fail.

- **cargo fail-fast (Major).** cargo's `error: test failed, to rerun pass` with no closing `error: N targets failed:`
  (which only `--no-fail-fast` prints) is an abort, so the default fail-fast run is unknown; tested with the real pair
  (both runs stopped at the first failing binary). pytest's `stopping after N failures` (`-x`) is an abort too.
- **Runners Saffron does not read (Major).** Their failing summaries are abort markers: unittest `FAILED (` and
  `Ran N tests in`, mocha `N failing`, rspec `N examples, M failures` (M not 0), Maven `BUILD FAILURE` and
  `Tests run: …, Failures: ` or `Errors: ` not 0, Gradle `BUILD FAILED` and `N tests completed, M failed`. Only output
  from recognised runners is accounted for (ADR 0069, point 2's As built note; format.md). Tested with real unittest
  output after pytest's, and real-shaped mocha, rspec, Maven and Gradle summaries.
- **Guards no test could fail (Major).** Each now has a case, and each was shown red under its mutation (the line
  replaced by a no-op): Go's three `_goUnaccounted` setters (a package failed with no test, a failed test in a package
  that passed, a test whose package line never came beside another runner), xUnit's per-assembly suite count (a
  baseline with two assemblies, a change with one), the Vitest failed-suite abort beside failing tests, the pytest
  `ERROR` summary line alone, `Interrupted` alone, and the new cargo, unread-runner, hidden-Go-line and xUnit-heading
  rules.
- **A printed xUnit summary (Minor).** Summaries are read only after `=== TEST EXECUTION SUMMARY ===`, at its exact
  3-space indent; `[FAIL]` lines only at xUnit's 4-space indent (or after `[xUnit.net …]`).
- **format.md (Minor)** says a check with a `baseline:` must run every suite, with no fail-fast.
- **Infosec item 6.** A Go fail line after a lone carriage return or an escape sequence on its raw line makes the run
  unknown. The forgeries that remain (a printed Go fail line, a failure-shaped line where a runner does not capture a
  test's output, a printed suite line) are [R-082](../risk-register.md): each needs test code in the diff and is no
  worse than deleting a test.
- **Infosec item 7.** A blocked round's card names the blocked agent and says the steps after it did not run this round;
  it names no part of the condition. The sentence wraps at 960, so `RoundsBlockedMinimum`'s reference was rewritten
  from the build.
- `HeadlessCheckProbeTests.The_geometry_check_passes_inside_the_sandbox` passes on the developer's host (3.4 s).

## As built, round 4

The reviewer blocked on one Major; infosec approved round 3 with two comments. The owner accepted point 2 as narrowed
([ADR 0069's amendment](../decisions/0069-workflow-loops-escape-when-stuck.md#amendment-owner-2026-12-15)): only output
from recognised test runners is accounted for, and a `baseline:` check runs its non-test stages before its tests.

- **Non-test stages (Major).** This repository's `check` now runs restore, build and `dotnet format whitespace` first,
  so a failure there stops the command with no test named (unknown); then every test app and the privacy guard
  (`node --test`, a runner Saffron reads), failing at the end if any failed. `CommandsFileTests` asserts the line.
  format.md and the skill's review checklist say a `baseline:` check runs non-test stages before its tests, or only
  test runners. The engine does **not** judge unrecognised output after the last runner summary: wrappers (`make`,
  `npm`, `yarn`, `just`) print their own failure lines after any failing test run, and node's spec reporter repeats
  each failure with free text after its summary, so that rule would make nearly every check unknown. The ordering rule
  and R-082 stand in its place.
- **Unread runners (Minor).** unittest's `Ran N tests in` is no longer an abort (a passing run prints it); `BUILD
  FAILED` is anchored to the start of a line. A passing unittest stage beside pytest failures stays known.
- **xUnit summaries per app (Minor).** The summary state resets at each app's "xUnit.net v3 In-Process Runner" or
  "Starting:" line, so a line the second app's test prints is not read as the first app's summary.
- **Blocked card (Minor).** A test that the card names no gate when the loop's agent is blocked, shown red with the
  rule removed.
- **Infosec C-1.** These make the run unknown: a line ending ` [FAIL]` that is not where xUnit writes one; a
  summary-shaped `Total: N, Errors: N, Failed: N` line before the summary heading; Go fail text the line pattern did not
  read, in a run with a Go package line (a real fail line written onto a test's unterminated output). Outside a Go run,
  `--- FAIL:` text is another runner's output (the xUnit sample's passing test prints it mid-line, and stays known).
  Checked against this repository's own test apps, run as its `check` runs them (2026-12-15): all 13 summary lines
  follow their heading, no `--- FAIL:` line appears, and the one ` [FAIL]` line (a real failure) is at xUnit's indent.
- **Infosec C-2.** R-082 is corrected: hiding a real Go fail line is closed by C-1; the shipped Feature cycle and
  Build with review now give the reviewer `check_output: check.output`, so the mitigation that the reviewer sees the
  check's output is true; non-test stages are added.
- A test helper that answered an approval or Carry on could read the thread as resting at the NeedsYou the card left
  it in, before the header said it was at work again (it failed under `dotnet test --solution`'s load); after each
  answer it now waits until the view leaves NeedsYou or shows a newer card (24 loaded parallel runs green). Round 5
  found this was not enough and replaced it.

## As built, round 5

Fixes the reviewer's round 5 BLOCK (two Majors, two Minors, one suggestion); infosec approved round 4. Main, with
feature 0027, is merged in.

- **Major 1: a test that ended on "no card shown".** The LoopEscape helper ended when the header said NeedsYou with no
  approval or sign-off card up. The header is projected before the card that comes with it, so it could end while the
  baseline's sign-off was still unanswered. Run alone, `A_new_failure_does_not_pass_and_is_named_to_the_developer`
  failed every time (5 of 5 here before the fix). The helper now ends only on a definite signal of the rest each caller
  expects (ADR 0056):
  - NeedsYou: a rounds card newer than any asked before the call;
  - Failed: Failed, with an `error` event newer than any before the call;
  - Done: Done.

  The `after:` step counts are gone. With the helper fixed but not the exit code, the test passed alone 50 of 50 and
  two other tests failed once each across 70 class runs, both with checks that exit non-zero (Major 2). With both fixes,
  it passes alone 50 of 50 and the class passes 30 of 30.
- **Major 2: a run step recorded `exit 1` as exit 0.** Diagnostics in the stand-in sandbox wrote the shell's own `$?`
  from its EXIT trap beside what `Process.ExitCode` reported. Over 120 class runs, four at once, one command of 3,311 had
  shell status 1 and `Process.ExitCode` 0. No pid was reused. So the wrong 0 comes from .NET's reading of the child's
  exit, not from the engine's mapping or the stand-in. `CommandRunner` takes the exit code from the sandbox process as
  it is, so the real sandbox could produce the same false pass.
  - Not found: the mechanism inside the runtime. Standalone programs that start `bash -c 'exit 1'` with the stand-in's
    redirects gave no wrong code: alone (3,000 runs), beside `Kill(entireProcessTree)` of another child (3,000), and beside
    a thread walking `Process.GetProcesses()` nonstop (2,000). A fourth, the stand-in's whole lifecycle on four threads,
    ran to its 10-minute limit without finishing (each tree kill walks `/proc`), so it settles nothing.
  - The fix: the wrapper's EXIT trap writes the shell's own status (`SAFFRON-EXIT:<n>`) on the control stream before the
    folder line, and `CommandRunner.ExitOf` takes the process's code unless it is 0 and the shell's last status line says
    otherwise. A non-zero from either side wins, so neither a wrong 0 from the runtime nor a line a command forged (it can
    reach the control stream only on purpose, infosec F-6) turns a failure into a pass. A command that removes the trap
    gets the process's code, as before. A timeout still has no exit code.
  - `CommandExitTests` (Core) reproduces it deterministically: the stand-in sandbox can report every program as having
    exited 0 (`ReportsExitZero`), and a command that exits 1 still fails. Red before the fix, green after.
  - Checked in bash: `false`, `true`, `exit 7`, `(exit 9)` and the test's own `printf x >> f; exit 1` keep their status
    through the new trap, and the line carries it.
- **Minor 3.** `SaffronRootTests.The_shipped_reviewer_is_given_the_checks_output` asserts `check_output: check.output` in
  the reviewer's `with:` in both shipped workflows.
- **Minor 4.** `A_passing_test_that_prints_build_failed_mid_line_stays_known`: red with `BUILD FAILED` unanchored.
- **Suggestion 5.** One `_inXunitSummary` reset trigger is kept: xUnit's banner, which starts every test app's output.
  `Each_xunit_test_app_reads_only_its_own_summary` fails with it removed.

## As built, after round 5

Feature 0028 merged on main (a3b6d11) with the reviewer passing round 5 with comments and infosec approving with
comments. This follow-up fixes those comments.

- **Reviewer Minor: the trap could not write in some exits.** A command that ends the shell from inside the wrapper's
  `{ eval "$3"; } 3>&-` group (an `exit` in a function, `kill -TERM $$`, `kill -INT $$`, `kill -HUP $$`) ran the EXIT trap
  with fd 3 still closed, so neither the status line nor the folder line was written, and "Bad file descriptor" leaked into
  the command's output. Reproduced in bash for each.
  - The trap now writes on fd 3 and, when that fails, on fd 10: the copy of fd 3 that bash itself keeps while the group
    runs, to restore it afterwards. Bash places it at the lowest free descriptor from 10, close-on-exec, and the wrapper
    holds none from 10 when the group starts.
  - What the command can reach is unchanged. Bash's own code inside the command can write on fd 10, as it already could
    (infosec F-6; `A_command_that_sets_out_to_can_forge_the_folder_line` pins it). No program the command starts has fd 10,
    because the copy is close-on-exec. The real-sandbox probe lists a child's descriptors as 0, 1, 2 (and `ls`'s own 3).
    No new descriptor is opened. The suggested `exec 4>&2` copy was not used: a copy the wrapper opens itself is inherited
    by every program the command starts (checked: a `{c}>&2` copy at fd 10 showed up in a child), and closing it in the
    group would leave the trap without it again.
  - A command that takes fd 10 for itself has bash move its copy (the line still arrives; checked); one that closes it
    loses only its own lines, and its process's exit code is used. (Corrected after the follow-up: bash does not
    move its copy. A command's own `exec 10>file` does nothing and its fd 10 writes reach the control stream; the
    line arrived only because fd 10 was still bash's copy.)
  - Traps on HUP, INT, QUIT and TERM turn a signal the shell gets into `exit` with the usual 128+n status. Without them
    the EXIT trap saw `$?` 0 after `kill -TERM $$` (the `kill` builtin's own status), so with a wrong 0 from the runtime a
    killed command would have read as a pass. A command can still set its own traps, as before.
  - Tests: `CommandExitTests` runs `f() { exit 1; }; f`, `kill -TERM $$` and `kill -INT $$` with the stand-in reporting
    exit 0, expecting 1, 143 and 130, and checks that the folder line arrives and no "Bad file descriptor" text is kept.
    `SandboxProbeTests.A_command_that_exits_inside_its_group_still_writes_its_lines_on_bashs_copy` proves it in the real
    sandbox. The Core tests were red before the change, and the probe fails with the fd 10 fallback removed. Removing
    the fallback, or the signal traps, fails its own Core tests.
- **Infosec Low.** `ExitOf` takes any non-zero status line, not only the last, so a forged `SAFFRON-EXIT:0` written after
  the shell's real line cannot hide it (test added).
- **Reviewer Minor.** The `ExitOf` theory has a control stream with only a folder line: exit 0 stays 0.

## As built, after the follow-up

The follow-up merged on main (c148c11) with the reviewer passing it with comments and infosec approving it.

- **Reviewer: the trap wrote to the command's own fd 3.** On an exit inside the group, `exec 3>mine.txt; f() { exit 1; }; f`
  put Saffron's two lines in `mine.txt` (bash 5.3 here; the reviewer saw it on 5.2 too), because the trap tried fd 3
  first. The trap now writes on fd 10 when it is open and on fd 3 otherwise. Inside the group, fd 10 is bash's copy of
  the control stream. After the group, fd 10 is closed and fd 3 is the control stream again.
  - The suggested `{ … >&10; } 2>/dev/null || { … >&3; }` does not work. Bash saves a redirected descriptor at the lowest
    free one from 10, so the `2>/dev/null` itself opens fd 10 (a copy of standard error) at top level, and the lines went
    into the command's output on every ordinary end. Checked in bash, and the tests fail that way when it is put back.
  - So the trap asks with `[ -e /dev/fd/10 ]`, which bash answers from its own descriptors without `/proc`, with no
    redirection around the question. Each write puts `2>/dev/null` before its target, so a write that fails says nothing.
  - Checked in bash: a top-level `exit`, the ordinary end, `false`, an exit in a function, each signal, `exec 3>file`
    with each kind of end, and a command that closes fd 10 itself.
- **The `SavedControl` comment is corrected.** Bash keeps its copy at fd 10 and does not move it, so commands cannot use fd
  10. A command's own `exec 10>file` silently does nothing, and what it writes on fd 10 goes to Saffron's control stream,
  never to its file or its output (`A_command_cannot_take_fd_10_for_itself`). The earlier note that bash moves its copy
  was wrong (corrected above).
  - A command that closes fd 10 loses its own lines when it exits inside the group, and its process's code is used. If it
    has also opened its own fd 3, the lines go to that file, a harm only to the command's own file.
- **More signal traps.** USR1, USR2 and ALRM now exit with 138, 140 and 142, and HUP and QUIT are tested with the
  rest.
  - PIPE has no trap. .NET's runtime ignores SIGPIPE and its children inherit it ignored (checked: a child of a
    `dotnet` started with SIGPIPE at its default shows it ignored), and bash cannot trap a signal ignored when it starts.
    A `kill -PIPE $$` is ignored.
  - Pipelines behave as before: `yes | head -1` exits 0 (test added).
  - Found on the way, not changed here: because every command inherits SIGPIPE ignored, `yes | head -1` ends with
    `yes: standard output: Broken pipe` and `PIPESTATUS` 1 instead of a silent end. This was so before feature 0028. (Fixed by issue #34: ADR 0079, amendment 1.)
- **Tests.**
  - `CommandExitTests`: the command's own fd 3 stays empty while the status arrives (red with the old order); fd 10
    cannot be taken; a pipeline exits 0; the HUP, QUIT, USR1, USR2 and ALRM signals (USR1, USR2 and ALRM red before).
  - `SandboxProbeTests.A_command_s_own_fd_3_never_gets_saffrons_lines` covers the fd 3 case in the real sandbox.

## As built, amendment 2 (blocked is for being stuck)

ADR 0069, amendment 2 (owner, 2026-12-15). In the owner's thread a Feature cycle developer did its round's work, then
returned `blocked` over two review findings it left. The loop stopped before the reviewer saw the round.

- **Wording.** `SaffronPreamble.Blocked`, `BlockedField.Description` and the shipped developer now say `blocked` is only
  for when nothing more can be done and another round would repeat the same result. Findings the agent chose not to do,
  or that need a decision, go in its summary.
- **A changed round goes on to review.** When an agent step in a loop returns `blocked`, the engine captures the folder's
  tree (the same capture as the round fingerprint) and compares it with the tree at the round's start. The round's start
  is the newest snapshot as the round's first step begins, kept in memory as `ThreadWorkflow.RoundStart`.
  - Changed: the walker goes on (`IWorkflowValues.BlockedRoundChanged`), so the check and the reviewer run. At the round's
    end the loop ends Blocked and asks (or fails under `on_exhausted: fail`), whatever its `on_exhausted`, with the
    agent's reason on the card. The card says the rest of the round ran (`RoundsCard.RoundRan`), and when the loop's
    condition was met it says the round passed (`RoundsCard.Met`). Both are kept in the `request` event, so a restart
    asks the same way. Accept as it is goes on past the loop.
  - Not changed, or not known: `blocked` ends the round at once, as before. Not known covers the Scratchpad (no folder),
    a capture that failed, and a round whose start was not seen. A restart in the middle of a round forgets its start, and
    a blocked agent then stops the round at once.
- **`until` met in a blocked but changed round: the loop still asks** (review round 2). The owner's amendment says the loop
  asks after review. The first build ended such a loop as passed, a carve-out decided on record that changed what the
  amendment said; it is removed (corrections log, row 131).
- **Each loop keeps its own round's start.** The start is noted for every loop around the step, so an outer loop's round
  starts before its inner loop runs, and an outer agent after the inner loop sees the inner loop's changes.
- **Two blocked agents in one round.** The card names the first in the loop's order, and shows its reason. The second's
  reason is on its own returned block.
- **The reviewer sees what the developer left.** Both shipped workflows give the reviewer `developer_summary` and
  `developer_blocked`, and the shipped reviewer is told to review them. The wording tells the developer that findings it
  leaves go in its summary, so the reviewer must be given it.
- **Tests (engine, fake provider).** In `LoopEscapeTests`:
  - a changed round reaches the check and the reviewer, then asks with the reason (red before the change);
  - a round that changed nothing stops at the developer (a guard, shown to fail when the change test is forced on);
  - a changed round that then passes still asks, and the card says it passed; Accept then goes on past the loop;
  - the question is the same after a restart; under `on_exhausted: fail` a changed round fails with `agent_blocked` after
    its review; an outer loop's agent after an inner loop sees the inner loop's change.
  - In `LoopEscapeWalkerTests`: a blocked output from an earlier round, and one from a branch passed over this round, do
    not end the round. Each of these guards was broken on purpose and its test failed.
  - `SaffronRootTests.The_shipped_reviewer_is_given_the_developers_summary_and_blocked`, red first.
  - Wording tests are in `SaffronPreambleTests` and `ReturnsDeclarationTests`, and the card's sentence is in
    `QuestionCardTests`; each was red first.
- **Placeholders.** The card's new sentences, "The rest of this round ran, then the loop stopped." and "The rest of this
  round ran and passed, but the agent says it is blocked.", wait on the designer with the other blocked sentences (DQ-236).


## Amended by ADR 0069's amendment 3 (issue #60)

A failing check that was cut short is never judged as 0: an exit code of 124 or more, or a runner's, make's or the shell's own sign of it.
The table of runners is in [0069](../decisions/0069-workflow-loops-escape-when-stuck.md). Recorded output is in
`tests/Saffron.Core.Tests/Workflows/TestOutputs`; one case goes through a loop (`LoopEscapeTests`).

## Amended by ADR 0079 (issue #58)

The exit status is no longer written by the command's own shell, as rounds 5 and its follow-up describe, but by a shell of
Saffron's own outside it; the command's shell writes only its folder line. A 0 that no status line confirms is unknown, never a
pass ([0079](../decisions/0079-a-command-whose-exit-status-is-lost-never-passes.md)).

For the designer's note, each a placeholder until answered:

- DQ-270: the sentences for a command whose status was lost. The row and the agent: "Saffron couldn't read how this command ended, so
  it doesn't count as passed. Run it again." The workflow's error card: "Saffron couldn't read how the workflow's command ended, so it
  doesn't count as passed. Retry runs it again." All threads: "stopped, how its command ended couldn't be read".
  And why a check was not judged against its baseline (issue #60), after the step's "Exited 1 after 3 s.": "Not judged against the
  baseline: " and one of "the run may have been cut short", "its output was too long to keep whole", "its failing tests couldn't all be read",
  "the baseline has no result", "the baseline's failing tests couldn't all be read", "fewer test suites than the baseline",
  "fewer tests than the baseline".
- DQ-281 (issue #36): the note at a rounds card. The composer's placeholder: "Add a note to go with One more round" ("Try again" outside a
  loop). The line above it once something is typed: "This goes with One more round. Accept as it is and Stop leave it here, not sent." No
  frame draws the composer under a rounds card with a note in it; it is built with the existing composer and its line.

## Amended by ADR 0069, amendment 5 (issue #36)

One more round takes an optional note, sent to the round's first agent step
([amendment 5](../decisions/0069-workflow-loops-escape-when-stuck.md)). Tests: `RoundNoteTests`, `QuestionCardTests`.
