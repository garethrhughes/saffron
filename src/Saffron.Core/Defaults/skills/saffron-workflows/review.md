# Reviewing a workflow

Go through these in order. For each, check the file; do not assume. `format.md` has the rules each one rests on.

## 1. It loads

`check_saffron_file`, when you have it, answers this part for a file in the project's `.saffron/workflows/`: its line and reason
are the finding. It gives one problem at a time. When it says that the workflow loads but Saffron would not start it, that
is a finding too, as serious as one that does not load. It never promises a start: whether one is refused can depend on the
task. For a draft, or without the tool, check each of these by hand.

- Every key, block and value is one `format.md` names. Each step has exactly one block key.
- `gate`, `run` and `publish` steps have an `id`. Every id is used once, and none is `inputs`, `thread`, `project`,
  `baseline` or `baseline-gate`.
- Every `<id>` a reference or `is skipped` names is a step in the file; every `inputs.<name>` is declared.
- Strings in conditions are in double quotes: `reviewer.verdict == "pass"`, never `== pass`.
- A `with:` value that is meant as text but has a dot after a word (`v1.2`, `notes.md`) is quoted twice: `'"v1.2"'`.
- It uses no `call` block, unless it is meant for a later version of Saffron: it cannot run yet. A `publish` step's
  `body_from`, if any, is one field of a step before it, which that step returns.

## 2. Every field read is returned

For every `<id>.<field>` in `with:`, `show:`, `if:` and `until:`, open the step's agent file and find the field under
its `returns:`; any agent may also return `blocked`. A gate returns only `decision` and `feedback`; a `report` only
`path`; a `run` step only `exit_code`, `summary`, `output`, `failures` and `failures_known`, and with a `baseline:` also
`baseline_failures`, `new_failures` and `new_exit_code`; a `publish` step only `committed`, `commit`, `pushed`, `remote`,
`branch`, `without_hooks`, `opened` and `pull_request` (its `number` and `url`). Saffron checks this only for a `publish` step's
`body_from` and a report's `headline`: anywhere else a field no step returns reads as none, and a condition on it never
holds, so a loop on it never ends and an `if` on it never runs. The one exception is `== null`, which does hold for a
field that is none: a condition written that way passes, whatever the agent returns.

Check the values too: a `one_of` field compared with a value not in its `values:` never matches.

## 3. Every loop ends

- Every loop has a `max_rounds`. Without one, a loop whose `until` never holds runs until the user stops it.
- Its `until` can hold: it reads a field some step in the loop returns, and a value that field can take.
- `on_exhausted` is chosen on purpose: `ask` for work the user should judge, `fail` when going on would be wrong,
  `continue` only when the loop's result does not matter to what follows.

## 4. A review cannot be skipped on a later step's own claim

A security or review step inside an `if` must not be passed over just because a later step says it is not needed.
Look for a loop whose `until` accepts `<review> is skipped`, around an `if` that runs the review only on what the
builder says about its own change.

This is unsafe. The reviewer asks for changes in round 1; in round 2 the developer says the change no longer touches
security, the `if` passes over `reviewer`, `reviewer is skipped` holds, and the loop ends with the change never passed:

```yaml
name: Unsafe review
steps:
  - loop:
      until:
        any:
          - reviewer is skipped
          - reviewer.verdict == "pass"
      max_rounds: 3
      steps:
        - agent: developer
          with: { findings: reviewer.findings }
        - if: developer.touches_security == true
          steps:
            - agent: reviewer
              with: { diff: thread.diff }
```

Once the check has asked for changes, whether it runs again must not rest only on the checked step's word. Add the
check's own verdict to the `if`:

```yaml
name: Safe review
steps:
  - loop:
      until:
        any:
          - reviewer is skipped
          - reviewer.verdict == "pass"
      max_rounds: 3
      steps:
        - agent: developer
          with: { findings: reviewer.findings }
        - if:
            any:
              - developer.touches_security == true
              - reviewer.verdict == "block"
          steps:
            - agent: reviewer
              with: { diff: thread.diff }
```

The same holds for any condition that lets a check be passed over: it must not rest only on the word of the step
being checked. Trace each round of such a loop by hand, the review's "asks for changes" round first.

An old approval never counts either. A condition reads a step passed over in its latest round as null, so
`reviewer.verdict == "pass"` holds only in a round where the reviewer ran. Do not work around that: an agent given an
old verdict through `with:` sees it under `(from round N of <loop>; passed over since)`, and no step may turn that line back
into a pass (by returning "pass" because the old one said so, say). Look for a step that copies a check's old
verdict into its own field, and for an `until` that reads that field in place of the check's.

## 5. The user signs off before it counts

- A `gate` comes before any step whose result the user must approve: a plan before it is built, a document before it
  is acted on.
- What follows a gate reads its `decision`, or sits in a loop whose `until` does, so `revise` sends the work back.
  A step that reads `<gate>.feedback` gets the user's words.
- The gate's `show:` names the fields the user needs to decide.

## 6. Commands exist and are safe to ask for

- Every `run: project.commands.<name>` has `<name>` in the project's `.saffron/commands.yml`, or is `optional: true`, or
  names `install`, `build`, `lint`, `test` or `check`, which Saffron may find itself. One of those five missing from the
  file is no fault: say that the workflow needs Saffron to have found it.
- A line added to `commands.yml` for one of those five takes the place of the command Saffron found: a finding unless the
  task asked for that command line.
- An optional step's id that a condition tests for success (`check.exit_code == 0`) is also accepted skipped
  (`any: [check.exit_code == 0, check is skipped]`), so a project without the command can still finish.
- A `run` line written in full does one clear thing the user can judge when asked. Prefer a named command.
- A `run` step's result is tested with `exit_code`; it does not stop the workflow on its own.
- A `run` step with a `baseline:` runs a command that runs every test suite (no fail-fast) and runs its stages that
  are not tests (format, lint, type checks) before its tests, or only test runners. Saffron accounts only for output
  from test runners it reads, so a stage that fails after the tests is hidden behind the baseline's failing tests.

## 7. No secrets

No token, password, key or other credential is written into `with:`, an input's `default:`, a `run` line or
`commands.yml`. They are plain files, often checked in, and every value is sent to the agent.

## 8. Names are unique and clear

- Every step id is used once; an agent used twice has ids that say what each run is for.
- The `name:` says what the workflow does; no other workflow the user has has the same `name:`, and the file name is
  not used by another workflow in the same folder.
- A project or home workflow with the file name of one of Saffron's own, or a project workflow with the file name of a
  home one, replaces it there. That is a finding unless the task named it.

## 9. The agents exist where the workflow looks

- A project's workflow finds its agents in the project's `.saffron/agents/`, then `~/.saffron/agents/`, then
  Saffron's own. A home workflow never uses the project's.
- Every agent named is there, and its file loads: a missing or broken agent makes the workflow unusable.
- Each agent has the tools its step needs, and no more: a reviewer that only reads needs no Write or Bash.

## 10. Commands stay in the thread's folder

A `run` command, written in full or named from `commands.yml`, that reaches the network or writes outside the thread's
folder is a finding the user must see, even when the task asked for it: name the step and what the command reaches.
The user is asked before each run, unless they have allowed that project command for the thread, but sees only the command
line, not what it does.
