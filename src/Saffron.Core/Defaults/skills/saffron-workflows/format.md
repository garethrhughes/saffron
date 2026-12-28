# The workflow format

This is the format as Saffron reads and runs it. Saffron refuses a file with any key, block or value not named here,
and says which line.

Saffron ships three agents: `developer`, `reviewer` and `workflow-author`. The snippets here use the first two; a
workflow that names any other agent needs that agent's file in the project's or the home `.saffron/agents/`. A snippet
whose first line starts `# Refused:` shows what Saffron refuses, with the reason it gives.

## The file

A workflow is one YAML file. Its top keys are:

- `name`: the title shown to the user, one line, at most 80 characters. Required.
- `description`: one line, at most 1,024 characters.
- `inputs`: named values the steps can read as `inputs.<name>`, at most 32. Each has one of two keys: `from`, whose only
  value is `task`, the thread's first message (`{ from: task }`); or `default`, a fixed line of text
  (`{ default: tests }`). One with neither is read as none.
- `steps`: the list of blocks, run from the top. Required, and not empty.

```yaml
name: Review a change
description: The reviewer reviews the change the thread's task describes.
inputs:
  request: { from: task }
  focus: { default: tests }
steps:
  - agent: reviewer
    with:
      request: inputs.request
      focus: inputs.focus
```

Names (an input, a `with:` entry, a returned field) are lower-case letters, digits and underscores, starting with a
letter. A step id is lower-case letters, digits, hyphens and underscores, starting with a letter or digit; `inputs`,
`thread`, `project`, `baseline` and `baseline-gate` are not allowed as ids. A step id is at most 64 characters,
as are these names, a command's name and a `body_from`. Every id is used once. YAML anchors, aliases, tags
(`!name`) and directives (a first line that starts with `%`) are refused.

Limits: the file is at most 256 KiB, with at most 200 blocks, nested at most 8 deep.

## Blocks

Each item of a `steps` list is one block, chosen by the one key it has of these:

| Block | What it does | Runs today |
|---|---|---|
| `agent` | One turn of an agent, which returns the fields its file declares | yes |
| `loop` | Runs its steps in rounds until a condition holds | yes |
| `if` | Runs its steps when a condition holds, else its `else` steps | yes |
| `gate` | Waits for the user's answer, showing fields from earlier steps | yes |
| `run` | Runs one command in the thread's folder, after the user allows it; it takes no `with` | yes |
| `report` | Writes a Markdown record of every step into the thread's folder | yes |
| `publish` | Stops for the user to commit, push and, with `pull_request`, open the pull request | yes |
| `call` | Runs another workflow | no |

`call` is read and checked, but this version of Saffron cannot run it: a workflow that has one is listed and cannot be
chosen.

A step whose `id` is given can be read by later steps as `<id>.<field>`. `gate` and `run` steps must have an `id`
(and so must `publish`). An `agent` step with no `id` takes its agent's name: `developer`, then `developer-2`,
`developer-3` for later ones. A `report` with no `id` is `report`, then `report-2`.

### `agent`

```yaml
name: Build it
steps:
  - id: build
    agent: developer
    context: continue
    with:
      brief: thread.task
      focus: '"tests first"'
    limits: { turns: 40, budget_usd: 2 }
```

- `agent`: the agent's name, its file name without `.md`. Required.
- `id`: optional; see above.
- `with`: what the step is given, by name. Each value is a reference (see References), a line of text, or a list of
  either. At most 32 entries. A value is one line.
- `context`: `fresh` (the default) starts the agent afresh each time the step begins; `continue` keeps its
  conversation from its last run of the same step, so in a loop it remembers earlier rounds.
- `fresh_each_round`: the older spelling, `true` for `fresh` and `false` for `continue`. Use `context` instead; a
  step may not have both.
- `limits`: `turns` (1 to 1,000) and `budget_usd` (above 0, at most 1,000). Read and checked; not applied yet.

The step is sent its `with:` values first, each under its name and marked as data, then the thread's task last. A
reference to a step that has not run, or did not return that field, is sent as `(none)`. A reference to a step passed
over in the latest round gives the fields of the round it last ran in, after a first line `(from round N of <loop>;
passed over since)`, so the agent knows they are old. Conditions never read those old fields. The agent
runs with its own tools and model, and must return the JSON its `returns:` declares.

### `loop`

```yaml
name: Review until it passes
steps:
  - loop:
      until: reviewer.verdict in ["pass", "pass_with_comments"]
      max_rounds: 3
      on_exhausted: ask
      steps:
        - agent: developer
          context: continue
          with: { findings: reviewer.findings }
        - agent: reviewer
          with: { diff: thread.diff }
```

- `until`: a condition (see Conditions), checked after each round. Required. The steps always run at least once.
- `max_rounds`: 1 to 100. Without it there is no limit: always give one.
- `on_exhausted`: what happens when `max_rounds` rounds ran and `until` still does not hold. `ask` (the default) asks
  the user: one more round, accept it as it is and go on, or stop. `fail` fails the thread; Retry runs one more round.
  `continue` goes on after the loop.
- `stop_when_unchanged`: `true` (the default) or `false`. When a round ends with `until` false and changed nothing
  since the round before (the same thread diff, the same exit code and failing tests from each `run` step, each gate
  accepted with the same feedback), the loop ends as if its rounds were used, and `on_exhausted` decides, saying the
  round changed nothing. A round in which a gate was answered with anything but accept is never judged unchanged: the
  user asked for another round. `false` turns this off, for a loop whose rounds are meant to repeat.
- `steps`: the blocks of one round. Required.
- `id`: optional.

In each round a step's fields are those of its latest run. In round 2, `reviewer.findings` above is round 1's.

An agent step in the loop that returns `blocked` (see Returns) ends the loop at once when the round changed nothing,
and `until` is not read for that round (it may still hold from an earlier round). When the round did change the project's
files, the rest of it (its checks and its review) runs first, and the loop ends after that. The user is always asked, with
the agent's words shown, whatever `on_exhausted` says, except that `fail` fails the thread: a blocked agent never goes on silently.

### `if`

```yaml
name: Look again when it touches security
steps:
  - id: build
    agent: developer
    with: { brief: thread.task }
  - if: build.touches_security == true
    steps:
      - loop:
          until: security_ok.decision == "accept"
          max_rounds: 5
          on_exhausted: ask
          steps:
            - id: security_review
              agent: reviewer
              context: continue
              with: { request: thread.task, diff: thread.diff, focus: '"security"', feedback: security_ok.feedback }
            - id: security_ok
              gate:
                show: [security_review.verdict, security_review.findings]
                answers: [accept, revise, stop]
    else:
      - agent: reviewer
        with: { request: thread.task, diff: thread.diff }
```

- `if`: a condition. Required.
- `steps`: what runs when it holds. Required.
- `else`: what runs when it does not. Optional.
- `id`: optional.

Every `agent`, `gate` and `run` step of the branch not taken is passed over: `<id> is skipped` holds until it runs
again, and a condition reads its fields as null. Only `with:` still gives them, marked with the round they are from:
a developer in round 4 is sent the findings of a reviewer that ran in round 2 and was passed over in round 3, under
`(from round 2 of developer; passed over since)`, the loop named by its first step's id (or `the loop` when that step has
none). In a loop inside another loop every round is given, innermost first:
`(from round 2 of developer, in round 1 of planner; passed over since)`. A `report` in that branch is not passed over; it just does not run.

### `gate`

```yaml
name: Sign off the change
steps:
  - loop:
      until: change_ok.decision == "accept"
      max_rounds: 5
      on_exhausted: ask
      steps:
        - id: change
          agent: developer
          context: continue
          with: { brief: thread.task, feedback: change_ok.feedback }
        - id: change_ok
          gate:
            show: [change.summary, change.files_changed]
            answers: [accept, revise, stop]
  - agent: reviewer
    with: { request: thread.task, diff: thread.diff, developer_summary: change.summary }
```

- `id`: required.
- `show`: at most 16 `<id>.<field>` references to show the user with the question. Only step fields: not `thread.*`
  or `inputs.*`.
- `answers`: at most 8 lower-case words the user chooses from. The default is `accept`, `revise`, `stop`.

The gate returns `decision`, the word chosen, and `feedback`, the user's text or none.

What an answer does:

- `stop` stops the thread at the gate. It is always accepted, whether or not `answers` lists it.
- Every other answer goes on to the next step. The gate itself does nothing with the word: the workflow acts on an
  answer only where a later `if` or `until` reads `<id>.decision`.
- So a gate that offers `revise` belongs at the end of a loop whose `until` is `<id>.decision == "accept"`, as above:
  `revise` runs the loop again, and the step before the gate reads the user's words as `<id>.feedback`. Without that,
  `revise` goes on exactly as `accept` does.
- `revise` needs the user's text; the other answers do not.

A workflow may not reach a gate before any step has run.

### `run`

```yaml
name: Build and test
steps:
  - agent: developer
  - id: test
    run: project.commands.test
  - agent: reviewer
    with: { test_result: test.summary, test_output: test.output }
```

- `id`: required.
- `run`: a command, one line, at most 4,096 characters; or `project.commands.<name>`, one of the project's
  commands, from its `.saffron/commands.yml` or kept in Saffron (see commands.yml).
- `optional`: `true` or `false`, the default. Only for `run: project.commands.<name>`; on a command written in full it
  is a problem. An optional step whose command the project does not have (see commands.yml) does
  not run: it is skipped, as an `if` passes a step over, so `<id> is skipped` holds and its fields read none. Stages, the report and the event log say why, for `check` "No check command; no tests ran." and for another
  name "No <name> command; it did not run.", and the report's headline adds ", no tests ran" (", no <name> command"
  for another name). A `commands.yml` that is there and cannot be used (a folder, a link, unreadable) is still a
  problem, and with no project at all (the Scratchpad) a project command cannot be used, optional or not.
- `baseline`: optional; the `id` of an earlier `run` step, or `baseline` for Saffron's own check before the change
  (only on `run: project.commands.check`). The step then also returns `baseline_failures` and `new_failures` (lists)
  and `new_exit_code`, which is `0` when the only failing tests are ones that already failed in the baseline, and the
  step's own `exit_code` otherwise. Saffron never guesses a pass: it is `0` only when the output names every failing
  test (the test runner's own count agrees, nothing aborted, the output was not cut) and reports as many test suites as
  the baseline did, and never when the check may have been cut short (an exit code of 124 or more: timed out, not
  started, or ended by a signal). For `node --test` and dotnet test's testing platform, fewer tests than the baseline is
  not judged as passed either. When a failing step was not judged, its `summary` says why. Only output from the runners Saffron reads is accounted for (xUnit and dotnet test, pytest, Jest,
  Vitest, Go, cargo test and `node --test`); another runner's failing summary (unittest, mocha, rspec, Maven, Gradle)
  makes the step's failures unknown. A check with a `baseline:` must run every test suite, with no fail-fast (for
  example `cargo test --no-fail-fast`, no `pytest -x`, and every test project run before the command fails): when
  both runs stop at the same first failure, a new failure after it cannot be seen. It must also run its stages that
  are not tests (format, lint, type checks) before its tests, or be only test runners: a stage that fails after the
  tests is not a test Saffron can name, so behind the baseline's failing tests it would not be seen. Loop on `<id>.new_exit_code == 0` so failures that were there before the change do
  not keep the loop going.
- It takes no `with`: the command is all it runs.

A condition that asks for an optional check to pass should accept it skipped too, or the loop can never end in a
project with no check command:

```yaml
name: Build with an optional check
steps:
  - loop:
      until:
        all:
          - any: [check.exit_code == 0, check is skipped]
          - reviewer.verdict == "pass"
      max_rounds: 3
      steps:
        - agent: developer
        - id: check
          run: project.commands.check
          optional: true
        - if:
            any: [check.exit_code == 0, check is skipped]
          steps:
            - agent: reviewer
```

The user is asked before the command runs, each time it runs, unless they have allowed that project command for the
thread. It runs in the thread's folder, in Saffron's own sandbox.
On macOS and Windows commands are paused for now: there a `run` step fails when it is reached, and the thread can
be retried.
It returns `exit_code` (a number, or none when it ran out of time), `summary` (Saffron's one line, such as
`Exited 1.`), `output` (what it printed), `failures` (the failing tests' names Saffron recognised in the output, for
xUnit, dotnet test, pytest, Jest, Vitest, Go, cargo and node --test) and `failures_known` (`false` when it recognised
none in a run that failed). A non-zero exit is a result, not a failure: test it with a condition.
An agent step given `output` through `with:` is sent its last 200 lines, after a first line "(N earlier lines left out)"
when there were more; the run's own record, the stage list and the report keep it whole.

### `report`

```yaml
name: Build with a record
steps:
  - agent: developer
  - report: { from: all }
```

- `from`: `all`, the only value, and the default.
- There is no `save_to`: a workflow that has one does not load. The report is kept in Saffron's own store, never in the
  project, so writing it does not change the files a review covered. The thread shows it (Open report).
- `headline`: optional; a `title` and a `field`, a `one_of` or boolean field of an agent step, such as
  `reviewer.verdict`, or a gate's `decision`. The report's first line, and a line under the Done row in Stages, then
  say `<title>: <the field's last value>`, its underscores as spaces. When the loop holding that step ran out of rounds
  with the field's own part of its `until` false, it adds `, accepted at the round limit` (`on_exhausted: ask`) or
  `, rounds ran out` (`on_exhausted: continue`). It says `skipped` when an `if` passed the step over, `not run` when it
  never ran, and `no value` when it ended without the field. The title is
  at most 64 characters, and may not hold a character that draws as nothing.
- `id`: optional.

The report lists every step run so far, in order, with its round, its outcome and the fields it returned; for a `run`
step only `exit_code` and `summary`, never its output. It is written as `<date>-<8 characters>.md` in the thread's
folder of Saffron's store; a name already taken gets `-2`, `-3`. It never replaces a file. It returns `path`, the file
written.

### `publish`

```yaml
name: Publish it
steps:
  - agent: developer
  - id: pr
    publish:
      pull_request: { body_from: developer.pr_draft }
```

- `id`: required.
- `pull_request`: optional, with `body_from`: one field of an earlier step, `<id>.<field>`, which that step returns (an
  agent's declared field, a gate's `decision` or `feedback`, a run's fields, a report's `path`, a publish step's). A
  workflow whose `body_from` names anything else does not load. With `pull_request`, the step also opens the pull request
  on GitHub.com once the branch is pushed: the Commit panel shows its title and body (the commit message, then that
  field's text) for the user to edit, and sends exactly what they leave there. The step ends only once the pull request is
  open, or found already open; it never waits for the checks.

The thread stops at the step, needing the user, with the Commit panel open. Saffron never commits or pushes by itself,
and an agent never does: the user commits, commits and pushes, pushes what is already committed, finishes without
publishing, or stops the thread. The push goes to the branch's remote with the user's own git sign-in, never forced. A
commit, a push or "Finish without publishing" ends the step and the workflow goes on; a push git refuses leaves the
stop where it is. When there is nothing to commit and nothing to push (or no remote), the step is passed over and the
workflow goes on; Stages says `skipped, nothing to publish`.

The step returns `committed`, `pushed`, `opened` and `without_hooks` (booleans; the last is true when the user pressed Commit without hooks or
Push without hooks at this stop; false doesn't say that hooks ran: the project may skip them, or have none), `commit`, `remote` and `branch` (text; none when nothing was committed or pushed), and `pull_request` (none when no pull request was opened): `pull_request.number` (a number) and
`pull_request.url` (text, the pull request's page). The remote is its name, such as `origin`, never its address. Put it
before a `report` so the report says what was published, or test `pr.opened == true` in an `if`.

### `call`

```yaml
# Refused: Uses a call block, which this version of Saffron can't run yet.
name: Call another
steps:
  - agent: developer
  - call: build-with-review
    with: { brief: thread.task }
```

- `call`: the other workflow's file name, without `.yml`.
- `with`: as an agent step's.
- `id`: optional.

Parsed, not run yet.

## References

A reference is read from what has run so far:

- `<id>.<field>`: a field of that step's latest run. Up to three fields deep (`<id>.a.b.c`) into a returned object.
- `inputs.<name>`: an input the file declares.
- `thread.task`: the thread's first message.
- `thread.diff`: everything the thread changed, from its start to the start of this step, as a unified diff. Given only
  to an agent step's `with:`. A thread with no project folder has none.

Where each may appear:

- `with:` takes any of them.
- `show:` takes `<id>.<field>` only.
- A condition reads `<id>.<field>` or `inputs.<name>`, never `thread.*`.

Every id and input a reference names must be in the file, or Saffron refuses it. For a `publish` step's `body_from`
and a report's `headline` Saffron also checks that the step returns the field, and a workflow with a wrong one does not
load. Anywhere else a field the step does not return reads as none. Check that yourself (review.md).

In `with:` a plain value with a dot whose first part could be an id is read as a reference. To give such text as it is,
quote it twice: `'"v1.2"'`. A value with no dot, or a sentence ending in a full stop, is text.

## Conditions

`if:` and `until:` take a condition: one line, or `all:` or `any:` with a list of conditions.

| Form | Holds when |
|---|---|
| `==` | The value equals the literal |
| `!=` | The value is there and does not equal the literal |
| `>` | Both are numbers, and the value is greater |
| `<` | Both are numbers, and the value is less |
| `>=` | Both are numbers, and the value is greater or equal |
| `<=` | Both are numbers, and the value is less or equal |
| `in` | The value equals one of the literals in `[` and `]` |
| `is skipped` | The step was passed over by an `if`, or is an optional `run` whose command the project lacks, and has not run since |
| `all:` | Every condition in its list holds |
| `any:` | At least one condition in its list holds |

A literal is a string in double quotes (`"pass"`), a number (`0`, `-1.5`), `true`, `false` or `null`. A bare word is
not a string: write `reviewer.verdict == "pass"`, not `== pass`.

A condition reads a step whose id starts with a letter: one starting with a digit (`2nd.verdict`) is read as a number,
and refused. Give a step a condition reads an id that starts with a letter.

A value that is missing, none, or from a step that has not run or was passed over in its latest execution is null,
so an old pass can never end a loop. `== null` holds for it;
every other test, `!=` included, does not. `is skipped` takes a step id with no field: `reviewer is skipped`.

```yaml
name: Conditions
steps:
  - agent: developer
  - id: check
    run: project.commands.check
  - if:
      all:
        - check.exit_code == 0
        - any:
            - developer.touches_security == true
            - developer.tests in ["failed", "not_run"]
    steps:
      - agent: reviewer
```

Limits: a condition is at most 1,000 characters; `all:` and `any:` hold at most 32 conditions and nest at most 4 deep;
`in` lists at most 32 values.

## Returns

What an agent returns is declared in its own file, under `returns:`. Each field has a `type:` and may have `shows:`, a
line saying where the user sees it. Every field is required in the agent's reply, and no others are allowed. An agent
with no `returns:` returns `summary`, text.

| Type | Value |
|---|---|
| `text` | A string, not empty |
| `number` | A number |
| `boolean` | `true` or `false` |
| `one_of` | One of the strings in its `values:` list |
| `path` | A path relative to the thread's folder |
| `paths` | A list of such paths |
| `list` | A list of strings |
| `objects` | A list of objects, each with the `fields:` it declares, one level deep |

```markdown
---
name: checker
description: Checks a change and says whether it passes.
tools: [Read, Grep, Glob]
returns:
  verdict:  { type: one_of, values: [pass, fail], shows: The step's verdict }
  summary:  { type: text, shows: The step's one-line summary }
  problems:
    type: objects
    fields:
      where: { type: text }
      what:  { type: text }
---

Check the change you are given, and return pass or fail with each problem.
```

A workflow reads `checker.verdict`, `checker.summary` and `checker.problems`; a gate and a `run` step return the fields
their sections name.

Every agent may also return `blocked`, text, beside its declared fields: why nothing more can be done and another round
would repeat the same result. Findings it chose not to do, or that need a decision, go in its summary instead. Test
tooling that is missing is the agent's to build, and a reviewer counts an untested change as a finding. It is never
declared (a field of that name is refused) and is left out when there is nothing blocking. In a loop it ends the loop and
asks the user (see `loop`); outside one the thread asks the user whether to run the step again or go on.

## Where files live

A workflow's file is in one of three folders:

1. the project's `.saffron/workflows/`;
2. the home folder's `~/.saffron/workflows/`, offered in every project;
3. Saffron's own, shipped with the app and read-only.

Two files of the same name: the project's wins, then the home one. The others are listed as hidden.

Saffron never loads a file from a project's `.saffron/drafts/`. A workflow kept there is a draft, to be moved into a
`workflows/` folder.

Its agents are found by name, the first folder that has one winning:

- a project's workflow: the project's `.saffron/agents/`, then `~/.saffron/agents/`, then Saffron's own;
- a home or Saffron workflow: `~/.saffron/agents/`, then Saffron's own; never the project's.

A workflow whose agent cannot be found or loaded is listed with that problem and cannot be chosen.

## commands.yml

A `run` step that names `project.commands.<name>` runs the project's command of that name, whichever folder the workflow is
in. Saffron takes the first of these that has the name:

1. the project's `.saffron/commands.yml`;
2. one an agent of Saffron's own found in the project;
3. one Saffron detected from the project's build files.

Only `commands.yml` is a file you can read: Saffron keeps the others itself, and only under the names `install`, `build`,
`lint`, `test` and `check`. So one of those five may have a command though the file does not have it, and adding it to the
file takes the place of the one Saffron has. Any other name must be in the file.

A new or changed file is shown to the user to accept, and only the user accepts it. Until then its commands are not listed
to agents, and the user is asked on every run.

The file maps names to one-line commands:

```yaml
# .saffron/commands.yml
check: make check
test: make test
```

A name is lower-case letters, digits, hyphens and underscores. At most 64 commands, each at most 4,096 characters; the
file at most 64 KiB. A workflow naming a command the project has from none of these, or run where there is no project, is
listed with that problem and cannot be chosen, unless every step that names it is `optional: true`: then, in a project,
those steps are skipped. For `check`, Saffron's own agent may first look for the project's commands when the thread
starts. A file that cannot be used is a problem either way.

## The thread's copy

When a thread starts, it copies the workflow, every agent it names, their skills and the project's commands.
The thread runs from that copy: changing the files later changes only threads started after.
So a thread started with no check command keeps skipping its optional check: add `check` to `commands.yml`, and
the next thread runs it.

## Before the first step

Saffron refuses to start a workflow:

- with no agent step;
- whose first step reached is a gate;
- in which no step would run for the task;
- two of whose agents carry different skills of the same name, as a thread's copy holds one skill per name.

Such a workflow still loads. When no task could start it, the list of agents and workflows says why and does not offer it, and
`check_saffron_file` says so too; what a condition on the task decides, both leave out.
