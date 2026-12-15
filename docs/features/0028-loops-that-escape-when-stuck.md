# Feature 0028: Loops that escape when they are stuck

**Status:** Planned (2026-12-15).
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
- `feature-cycle.yml` and `build-with-review.yml` under `src/Saffron.Core/Defaults/workflows`:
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
- **Order.** `blocked` ends the round at once; the loop's `until` is still evaluated first, and when it holds the loop
  ends as it would have. Otherwise blocked, then unchanged, then rounds used.
- **Ending the loop.** All three go through `on_exhausted` and the existing `rounds_exhausted` question; the request
  carries `ended` and the blocked step, so the card is the same after a restart. `fail` fails retryably with the code
  `rounds_exhausted`, `loop_unchanged` or `agent_blocked`. One more round and Retry run another round, which is judged
  against the one before it.
- **Blocked outside a loop.** The walk stops `Held` at the step; the cursor keeps it (`held: true`). The thread needs you
  with the same question: One more round (labelled Try again) runs the step again, Accept as it is goes on past it.
- **Baseline (AC-3).** `baseline: baseline` names Saffron's own check before the change and is allowed only on
  `run: project.commands.check`. A baseline step that was skipped or never ran is unknown, so `new_exit_code` is the
  step's own exit code.
- **`blocked` (AC-5).** Optional in every schema (`maxLength` 2000), never required; a declared field of that name is
  refused. Kept after the declared fields, cleaned of hidden characters, trimmed and cut to 2,000 characters; an
  empty or null value is left out; anything else is refused as "blocked must be text.". The preamble's sentence is
  given to workflow steps only.
- **UI (AC-6).** The rounds card's title and body by reason, the blocked text as a field (DQ-235, DQ-236 placeholders);
  the step header adds "· loop stopped: …"; Stages' "What happened next" is `LoopStopped` with its sentence.
