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
