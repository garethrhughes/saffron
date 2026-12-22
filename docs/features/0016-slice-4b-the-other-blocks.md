# 0016 — Slice 4b: the other blocks

**Date:** 2026-12-08
**Status:** In build. Planned 2026-12-08; built through `create-feature` in four streams (§9). **Stream A is built**
(2026-12-08: §1 conditions, §2 the cursor, §3 `if` and `skipped`, §4's engine part and the header's round; `loop` and `if`
run; the review's BLOCK fixed the same day). **Stream B is built** (2026-12-08: §4's rounds card and §5 `gate`, engine,
contracts and UI; `gate` runs; geometry within 1 px on WsRounds and ThreadCards' gate card). **Stream C is built**
(2026-12-08: §6 `run` and `.saffron/commands.yml`, §7 `thread.diff`, §8 `report`; every block but `publish` and `call`
runs). **Stream D is built** (2026-12-10: §9 Saffron's own read-only root with the shipped `developer`, `reviewer` and
Build with review, in the `.deb`; Saffron's preamble on every agent turn, AC-14; the live scenarios S4b-0 to S4b-4,
written, not yet run; the open inner fold's test). Infosec over the whole part and `decision-log` are to come.
**Source:** Manual: Gareth Hughes, 2026-12-08, "okay start 4b with create-feature". Scope from
[ADR 0051](../decisions/0051-slice-4-in-three-parts.md) and [ADR 0052](../decisions/0052-review-before-commit-and-shipped-defaults.md);
decisions in [ADR 0058](../decisions/0058-slice-4bs-decisions.md), accepted on record under [ADR 0042](../decisions/0042-what-comes-to-the-owner.md).
**Related proposal:** [0001](../proposals/0001-architecture-plan.md) §11, [0003](../proposals/0003-review-before-commit.md) B and D
**Builds on:** [feature 0013](0013-slice-4a-workflow-files-and-agent-steps.md) (4a: the parser, the copy, the runner for agent steps)

## Summary

The workflow runner runs every v1 block except `publish` and `call`: conditions over the latest returned JSON, `if` with
the branch taken and `skipped` for the steps it passes over, `loop` with `until`, `max_rounds` and `on_exhausted`, the
`gate` block and its sign-off card, the `run` block through Saffron's sandbox, `thread.diff`, and the `report` block.
Saffron ships its own read-only root with a `developer`, a `reviewer` and a "Build with review" workflow.

## Background / Motivation

4a runs agent steps only, so a workflow with a review loop, a sign-off or a test command is listed as "not yet". The
owner's Feature cycle (`~/.saffron/workflows/feature.yml`, written 2026-12-08 from `create-feature`) uses every block
this part adds. 4c's exit, Feature cycle from brief to "ready to commit", needs them.

## Scope

**In scope**
- §1 Conditions evaluated; §2 the cursor as a path; §3 `if` and `skipped`; §4 `loop`, rounds and the rounds-exhausted card
  (WsRounds); §5 `gate` and its card (DQ-10); §6 `run` and `.saffron/commands.yml`; §7 `thread.diff`; §8 `report`;
  §9 Saffron's own root and its shipped files.
- The thread view: the step header's round, the gate and rounds cards, a row for a skipped step and for a run step.

**Out of scope**
- `publish` (slice 5), `call` (later), the steps-ran summary (slice 5, ADR 0058 point 10).
- The workflow strip, the Stages view and the Feature cycle template (4c). "Take over in the terminal" (slice 7).
- `limits:` enforcement, allow rules on a workflow or project.

## Acceptance Criteria

- **AC-1** A condition is evaluated against the latest execution of each step it names, by ADR 0058 point 2: `==`, `!=`,
  `in`, the four orderings over numbers, `is skipped`, `all`, `any`, nested fields (`a.b.c`), `inputs.<name>`. Nothing is
  evaluated as code. A step that never ran or was skipped gives `null`.
- **AC-2** An `if` whose condition is true runs `steps`; false runs `else` when there is one. A `condition` event records
  the block's path and the result (true or false), never a value. Each agent, gate and run step in the branch not taken,
  at any depth, gets a `skipped` event with its id.
- **AC-3** A `loop` runs its steps, then evaluates `until`; true leaves the loop, false starts the next round. Each step's
  `step_started` carries `Round` (1-based). `context: fresh` (and `fresh_each_round: true`) starts a new session every
  round; `continue` keeps the step's session across rounds.
- **AC-4** At `max_rounds` with `until` false: `ask` sets the thread `needs_you` (`rounds_exhausted`) and shows the
  WsRounds card: **One more round** runs one more round (and asks again if it ends false), **Accept as it is** goes on
  after the loop, **Stop** stops the thread. `fail` fails the thread with code `rounds_exhausted`, retryable: Retry runs
  one more round. `continue` goes on after the loop. No `max_rounds`: no cap.
- **AC-5** A `gate` sets the thread `needs_you` (`gate`) and shows the sign-off card: "Your sign-off: <id>", each `show:`
  field (a path is drawn as the returned block draws it; opening it as the plan row does is deferred to 4c, see §5's
  "As built (stream B)"), Approve, Request changes, Stop. Request changes sends the composer's text as
  `feedback`. The gate's output `{ decision, feedback }` is on its `step_finished`; a later step given
  `<gate>.feedback` is sent that text. Stop stops the thread. A gate answered after a restart works the same.
- **AC-6** A `run` step runs its command (literal, or `project.commands.<name>` from the copy of the project's
  `.saffron/commands.yml`) through `ICommandSandbox` in the working folder, asked for under the thread's permission mode
  as an agent's command is. It completes with `{ exit_code, summary, output }` whatever the exit code; it fails
  (retryable) only when the command cannot be started or the sandbox is unavailable. Stop or pause during a run kills it.
- **AC-7** A workflow naming a project command is listed but cannot be chosen when the project has no such command, the
  file does not parse, or the thread has no project; the reason names the command. Starting a thread copies the commands
  file; editing it afterwards does not change that thread.
- **AC-8** A step given `thread.diff` is sent the whole-thread diff, from the first snapshot to the tree at the step's
  start; with no change, "(none)". A workflow using `thread.diff` is no longer "not yet".
- **AC-9** A `report` writes `<save_to>/<yyyy-MM-dd>-<last 8 of the thread id>.md` in the working folder, listing each
  step execution in order with its round, outcome and returned fields. It returns `{ path }`; `report_written` carries the
  path. A `save_to` that is absolute or leaves the folder is a parse problem.
- **AC-10** Saffron's own root is listed below home, read-only, with its shipped `developer`, `reviewer` and "Build with
  review"; a project or home file of the same name hides the shipped one. Build with review runs on a project with a
  `check` command: developer, check, reviewer, looping until the check passes and the reviewer passes.
- **AC-11** The cursor survives a restart at any depth: a thread recovered inside a loop's round 2 retries the step it
  was on, in round 2. A 4a thread's `{"path":[i]}` still loads and runs.
- **AC-12** Nothing of a condition's values, a gate's feedback, a command, its output or a report's content is logged.
- **AC-13** ADR 0051's exit for 4b: a developer and reviewer loop runs until the reviewer passes or asks when rounds run
  out; a gate loops on Request changes; a test command's exit code decides an `if`; a report is written. Each is a test
  against the fake provider and a scenario in `check-live.sh`.
- **AC-14** Saffron's preamble (ADR 0058 point 11) is on every agent turn, one-agent and workflow step alike: a fixed
  constant in Core with no vendor or CLI words, filled in only with "step N of M"; it comes before the fenced `with:`
  values, and the task stays last. It is never shown to the user and never logged. An agent file cannot remove or
  override it, and an agent file that still carries the old git paragraph, or has it deleted, changes nothing. It
  describes the rules; the git guard and the sandbox still enforce them. A step that a later gate shows is told to put
  questions in its returned fields. (Added 2026-12-08 after the review of streams A and B; infosec I-1.)
- **AC-15** Toolchains in the sandbox (ADR 0059, R-065): the sandbox binds, read-only, the home folders listed in the
  user's own settings (defaults detected: `~/.dotnet`, `~/.nuget/packages`, `~/.asdf`); a project file can't add one; a
  listed folder that is, contains or links into a deny-list folder, or is home itself, is refused with a reason; PATH
  gains their bin folders and tool homes point at sandbox scratch; a write into a listed folder fails; still no network.
  This repository's `project.commands.check` runs through the real sandbox and passes. Built as a follow-up to stream C,
  before stream D. (Added 2026-12-08, owner's decision.)

## 1. Conditions (Core)

`ConditionEvaluator.Evaluate(Condition, IOutputs)` over 4a's tree (`Compare`, `In`, `IsSkipped`, `All`, `Any`).
`IOutputs` resolves a ref to a `JsonElement?` from the outputs rebuilt at load (4a §4.1) plus skips, and inputs. Rules are
ADR 0058 point 2. A field that is missing from the output, or a part of a path that is not an object, is `null`. A string
compared with `>` is false. Pure and table-tested.

**As built (stream A).** `ConditionEvaluator.Evaluate(Condition, IWorkflowValues)` in `Saffron.Core/Workflows`. A value that
is JSON `null` is the same as a missing one. `in` is equality with any listed value, so `x in [null]` is true when `x` is
null. `x != null` is true when `x` has a value (only comparisons *of* a null value are false). Numbers compare as decimals
when both sides fit a decimal exactly, and as doubles otherwise (so `1e-30` is not read as 0). Inputs resolve as strings,
so an ordering on an input, such as `inputs.n > 2`, is always false.

## 2. The cursor

`thread_workflow.cursor` becomes `{ "frames": [ { "i": n, "round": r?, "branch": "then"|"else"? } ... ], "last": [...]? }`.
`{"path":[i]}` from 4a is read as one frame (no migration of data needed; a migration only if the column must change).
The runner walks: after a step ends, advance in the innermost frame; at a frame's end, a loop evaluates `until`, an `if`
pops. `last` stays the path of the last step that ran (4a §4.6). The cursor is written in the same command as the event
that moved it. A cursor that does not resolve against the copy fails the thread closed as 4a's unreadable copy does.

**As built (stream A).** `WorkflowWalker` (Core) is the pure walk; the runner applies its result. A frame's `round` or
`branch` sits on the frame of the loop or if the cursor is inside; the next frame indexes that block's list. Stored:
`{"frames":[{"i":0,"round":2},{"i":1}],"last_ran":[...]}`. The step that ran last is `last_ran`, not `last`, because 4a's
`last` is a list of numbers: 4a's `{"path":[i],"last":[j]}` is read as one frame each and never written again. `last_ran`
is written while no step is at the cursor (after the end, and at a loop whose rounds ran out) and is required then once an
agent step has begun (issue #76: absent while none has; one that is named must be an agent step; Retry there: ADR 0069,
amendment 6). A cursor
resolves when every frame but the last is at a loop (round 1 or more) or an if (with its branch), and the last is at an agent
step, past the top list's end, or at a loop list's end. A start whose walk reaches no step (every step passed over) is
refused: "Nothing in this workflow runs for this task." The start's conditions and skips are written in the thread's own
transaction, after its state change and before its first `step_started`; after a step they go between its `step_finished`
and the `handoff`, tagged with its step execution. `step_started` also carries `round`, `number` (the step's place in file
order, depth first, an if's steps before its else: the header's "Step N", as WsRounds' "Step 3 · round 3") and `frames`; a
4a event's number is its path's first index plus one. A step begun again in a later round is a new execution, told apart by
those frames. The event log shows `condition` as path, kind, result and round, and `skipped` as step and path, a path as
`0@2.1:then.0` (index, `@round`, `:branch`).

## 3. `if` and `skipped`

Evaluated when the cursor reaches it: `condition { path, kind: "if", result }`, then `skipped { step, path }` for each
step id in the branch not taken (written in the same command), then the branch's first step. A branch with no steps
(false and no `else`) advances past the `if`.

**As built (stream A).** A skipped step's output is dropped from the outputs rebuilt at load; a later completed execution
of it brings it back. Gates and run steps in a branch not taken are skipped too, though they run only from stream B and C.

## 4. `loop` and the rounds card

Rounds start at 1. After the last step of a round: `condition { path, kind: "until", result, round }`. False and below
the cap: round + 1, first step. At the cap: `on_exhausted`. The `ask` card follows `WsRounds.dc.html`: title "<N> rounds
used, and <the step whose field the condition names> still <its summary>" is the frame's sentence, written from fixed
words and the step's agent name only (placeholder wording for the general case, DQ-166); "The workflow is set to ask you
when rounds run out. Your choice applies to this thread only."; buttons One more round (filled), Accept as it is, Stop.
"Take over in the terminal" is not drawn until slice 7. Earlier rounds collapse into one row "Rounds 1 and 2" (frame)
that expands; the step header reads "Step N · round R" (frame). The answer is recorded as a `decision` event.

**As built (stream A, the engine).** A round in which no step ran (every step passed over) counts as at its cap, so a walk
never repeats the same round for ever; `on_exhausted` then applies. `ask` moves the thread to `needs_you`
(`rounds_exhausted`) in the command of the step's end; the step's own `step_finished` stays `completed` and its header
reads Done. With the state goes a `request { kind: rounds_exhausted }` in the same command (review fixes of streams A and
B, infosec L-1), whose seq the rounds card carries. The answers are `IThreadService.AnswerRoundsAsync(thread, requestSeq,
RoundsAnswer, ...)`, returning `SendBlock` (None, ThreadBusy when the thread is not waiting for that request, so a stale
answer is refused, or the provider's block when a step would run). Each writes a `decision` with `kind: rounds_exhausted`,
the request's seq, `outcome` `one_more_round`, `accept` or `stop`, `by: user` and no call id (`call_id` is now optional).
Stop leaves the cursor at the loop's end, Stopped; a later message runs one more round. A thread waiting for the answer is
not recovered at a restart, since nothing was running: its card is rebuilt from its last `request`, as a gate's is, and a
thread whose last request is not a loop's is recovered as any other thread that needed the user. `fail` writes an `error` of the new
kind `rounds_exhausted` (code `rounds_exhausted`, retryable; the card's sentence is a placeholder); Retry, or a message,
runs one more round, a Retry's note stored as its message and sent after the step's own. Until stream B adds the rounds card there is no way
out of `needs_you` (`rounds_exhausted`) in the UI: only the engine's entry point answers it.

**As built (stream A review fixes).** An answer, a Retry or a message is shown, logged and run only once the store holds
its command; a command the store refuses (or that throws as the store closes) puts the cursor, outputs, skips, sessions,
state, reason and card back as they were and the failure goes back to the caller, as an approval's answer does. The
snapshot is shared with the handoff's undo (`WorkflowMemory`). Stop does not check the provider, since it runs nothing.
The `fail` card's sentence is DQ-171.

## 5. `gate`

A gate step writes `step_started` (with `Step`, `Path`, `Round`), then the thread goes `needs_you` with reason `gate` and
a `request { kind: gate, step }`. The card is the approval card's shape (ThreadCards, DQ-10). Shown fields are read from
the outputs (§1) and drawn as the returned block draws them (3b); a `null` is "(none)". Answers: Approve → `accept`,
Request changes → `revise` (needs text in the composer; empty is refused with a placeholder line, DQ-167), Stop → `stop`.
The answer writes `decision`, then `step_finished { output: { decision, feedback } }` and advances, in one command.
`stop` also stops the thread (Stopped, reason none) after writing the gate's output. Another answer word is a raised
button with the word (DQ-164). The notification follows the approval card's (DQ-40): no content from the thread.

**As built (stream B).** The walk stops at a gate (`WalkStop.Gate`); a step whose walk reaches one hands off to it (its
header reads Handed off, and a `handoff` event names the gate), and in the same command the gate's `step_started` (step,
path, round, number; no agent or model, so it draws no step header) and its `request { kind: gate, step }` are written,
the thread `needs_you` (`gate`). `IThreadService.AnswerGateAsync(thread, requestSeq, GateAnswer(decision, feedback))`
answers it: ThreadBusy when the thread does not wait at that request or the gate does not list the word (Stop is always
taken); Revise needs feedback (an `ArgumentException` otherwise). One command writes the `decision` (`kind: gate`,
`outcome` the word, `by: user`, `note_chars` the feedback's length, no note), the gate's `step_finished` (output
`{ decision, feedback }`, typed `one_of` and `text`, shown as a returned block) and the walk (conditions, skips, cursor),
then the next step's turn, another gate, the loop's question, or the end. Stop leaves the cursor at the gate, Stopped; a
later message goes to the step that ran last, and when its turn completes the gate asks again with a new `request`. A
workflow whose first step to run is a gate is refused at start ("This workflow asks for your sign-off before any step has
run.", placeholder). At a restart a thread at a gate keeps waiting, its card rebuilt from its last `request`. The log
records only accept, revise, stop or other (event 1107). The sign-off card and the rounds card are
`ThreadSnapshot.Gate` and `.Rounds`, with `GateCardChanged` and `RoundsCardChanged`; both send the approval card's
notification (DQ-40: no thread content), withdrawn on the answer and on delete, not sent again at load.

A store write refused by an answer, a Retry or a message now returns `SendBlock.NotSaved` (it threw before); memory is
put back as it was. The card gives its buttons back with the sentence in its own line, and the composer says it above
itself and can send again (DQ-172). The sign-off card: "Your sign-off: <id>", each `show:` field as the returned block
draws it ("(none)" for null), Approve (filled, with the frame's clear border), Request changes (raised), other words
(raised, the word; DQ-164), Stop (ghost), "The workflow is paused" at the right. Send at a gate is Request changes with
the text; Request changes with an empty composer sends nothing and says so in the card (DQ-167). The rounds card: the
title from fixed words and the agent name (DQ-166), the frame's sentence, One more round, Accept as it is, Stop.

**Deferred to 4c (the Stages view), accepted on record (ADR 0042), 2026-12-08:** a shown path on the sign-off card opening
as the plan row does. No row in the thread opens a file in this build (the returned block draws paths as text, and the
Changes panel opens a diff, not a file), so there is no seam to reuse; one is not invented here. AC-5 says so. The geometry check gains WsRounds (rounds-exhausted fixture) and GateCard
(gate-waiting fixture, against ThreadCards; sizes only).

**Review fixes (stream B, 2026-12-08), accepted on record (ADR 0042) unless marked.** A message after Stop at a gate
records the step's new output, so the gate that asks again shows it, and a restart reads the same. A gate's or rounds
card's question shows no card and takes no answer until its `request` is written (`ThreadEntry.QuestionUnsaved`); a
refused write leaves no card. Pause is not offered at a gate or a rounds card (the thread is not working). Only Request
changes takes the composer's text: Approve, Stop and a gate's own words send no feedback and leave the draft. A refused
answer's line is announced to screen readers. At a rounds card, and at a gate that does not list `revise`, the composer
cannot send and says "Answer the card above first" (placeholder, DQ-176; at a rounds card it takes a note since issue #36, ADR 0069, amendment 5). The earlier rounds fold into one row ("Rounds 1
and 2", "2 rounds"; WsRounds) that opens to show them and folds again; a new round extends it (its wording beyond the
frame's, DQ-175). The sign-off card has the frame's line under its fields in a loop ("Request changes sends your message
to the architect and goes round again: round 1 of 3.", or "round 2." with no cap; `GateCard.Agent`, `Round`,
`MaxRounds`), its title is a heading rather than a name on the card (the Linux head drew the name as a tooltip over the
card), its diamond has no margin, and it sits on `surface`. The geometry check gains the fold row in WsRounds.

**Re-review fixes (stream B, 2026-12-08), accepted on record (ADR 0042) unless marked.** The fold is built from the rows
loaded: with round 1's header above the newest page, it starts at the first row shown, and older rows paged in above it go
into it. Going back it stops where the round rises or at a header of another loop run, so a loop after another folds
only its own rounds (a round may show only a later step, as WsRounds' round 3 does).

**Third-review fixes (stream B, 2026-12-08), accepted on record (ADR 0042).** Each step header carries `Loop`, which
run of its innermost loop it ran in, built from the `step_started` frames (index, and the round and branch of the
frames around that loop). The fold holds one run's headers: a round-1 step that later rounds skipped is folded with its
loop, and another loop's round 1 is not. A round-1 step shown starts the fold, so a step before the loop is never folded.
Only when no round-1 step is shown and older rows are not loaded does the fold start at the window's top. A limit
follows: rows of round 1 above its last shown header stay above the fold until older rows are paged in, because no
header says whose they are. An open fold's first row, replaced, keeps the fold. An item replaced
while folded is replaced in its fold. The hint names the agent of the loop's step given `<gate>.feedback`, or the loop's
first step when none is, not the step that ran last; in the loop's last round it reads "…: round 3 of 3, the last."
(placeholder, DQ-177). With a draft typed while a card waits, the line above the composer says "Answer the card above
first"; without one, the placeholder alone says it.

**Nested loops (review fixes of streams A and B, 2026-12-08; the live rule decided by the coordinator, on record).** An
inner loop's run is named under the outer round it ran in (`<loop>r<n>.<i>`), so its headers count as steps of that outer
round: the outer loop's earlier rounds, inner rounds and all, fold into one row once its round 2 or later has begun, and a
header of another loop with the same round number is not that round's. One fold per loop, as WsRounds draws: only the
newest loop's earlier rounds are folded. Live, an inner loop's earlier rounds fold while it runs; when the newest outer
round's own header arrives, an inner fold inside that round goes back to its rows, so live matches what a thread loaded
then shows and two folds never read "Round 1".

## 6. `run` and `.saffron/commands.yml`

`commands.yml`: `{ <name>: <one-line command> }`, names by the step-id rule, at most 64 entries, each at most 4,096
characters, 64 KiB in all; parsed in `Saffron.Yaml` through `IYamlReader`. Copied into the thread at start as a
`thread_definition` row of a new kind `commands`. A literal `run:` needs no file.

The step: `step_started`, then the command is checked as an agent's `run` tool call is (permission mode, always-allow,
the folder policy); asked if needed (the approval card, title "<workflow> wants to run a command", DQ-168 placeholder);
denied ends the step `failed` with `run_denied`, retryable. Run through `ICommandSandbox` with the same limits as an
agent's command. Output is kept as the last 64 KiB (UTF-16 chars, no split pair). `summary`: "Exited <code>." or "Exited
<code> after <n> s." (DQ-169 placeholder). The thread shows a run row: the command in Geist Mono and the exit, in the
command tab's look (the terminal drawer's command tab is slice 7; the row is a placeholder, DQ-170).

**As built (stream C).** `CommandsFile.Parse` (Core) reads the file over `IYamlReader`'s tree, as every definition is; comment
lines are YAML's own, and this repository's own `.saffron/commands.yml` parses (its `check` now restores with
`--locked-mode` and builds with `--no-restore`, infosec N-1 of streams A and B). A `run:` line shaped like
`project.commands.` that names no valid name is a parse problem, never run as written. The store reads the file from the
project's root whichever root the workflow is in (a home workflow's `LoadWorkflowAsync(…, DefinitionRootKind.Home, …)`
overload), symlink-safe like every definition file; a workflow naming a command the project lacks, a file that does not
parse, or no project (the Scratchpad) is a `Problem` listing on the run step's line whose reason names the command. The
copy is a `thread_definition` row of kind `commands` (migration 0010 rebuilds the table to widen its CHECK); a copy that
lacks a command a run step names fails the thread closed. A run step's command is read only from the copy (infosec I-2).
The step runs inside the turn with no provider: its `step_started` is written as a gate's (no agent, model or `begins`,
so no header row); the command is asked for through the same `DecideAsync` as an agent's `Bash` call, with the resolved
command as the request's command (the card shows it cleaned by `CommandRules`; an always-allow rule matches the resolved
text, never the alias), so the run's row is the command row an agent's command draws. The card's title names the
workflow (`ApprovalCard.Workflow`, DQ-168 placeholder).
**As built (final infosec review).** The workflow's name on the card is cleaned with `HiddenCharacters.Replace` as other
shown names are (L-2). The card carries `ApprovalCard.Source` (`RunCommandSource`: the project command's name, or none
for a literal `run:`, and whose workflow file it is: project, home or Saffron's own) and draws it on its own line under
the command (L-1; placeholder, DQ-187). A run step is asked about every round: `PermissionRules.WorkflowRun` comes after
the fixed rules (the git guard included) and before the thread's rules, with no Always allow, so neither an earlier
Always allow nor one an agent's card stored covers it, since an earlier agent step can change what an approved plain
command such as `./check.sh` runs (L-3). An agent's own command cards are unchanged. It runs in the working folder with `CommandRunner.LongestTimeout`
(10 minutes; the 2-minute default is too short for a build) and a timeout is an outcome (`exit_code` null, "Timed out after
<n> s."). Denied (by the user, a fixed rule or the git guard) ends `failed` with `run_denied` (`RunErrorKind.RunDenied`);
a sandbox that is unavailable or does not start ends `failed` with the sandbox's reason as the code
(`RunErrorKind.RunFailed`); both retryable, and Retry runs the step again with no agent turn. Stop or Pause cancels the turn,
which kills the command; the step ends `interrupted`. **Send is refused at a failed or stopped run or report step** (owner,
Gareth Hughes, 2026-12-08; review of stream C): no agent would read a message there, so none is taken and nothing is
stored. The composer cannot send and the line above it says so (`SendBlock.RetryOwnStep`: "Saffron runs this step itself,
so it takes no message. Use Retry to run it again, or Stop."; `SendBlock.RunOwnStepAgain`: "Saffron runs this step itself, so
it takes no message." with a ghost "Run it again"; placeholders, DQ-183). Run it again is `RetryAsync`, which now also takes
a Stopped thread at a run or report step; at a stopped agent step a message continues it as before. The draft is kept.
Retry and Run it again at a run or report step do not check the provider (re-review of stream C, 2026-12-08), as the
composer does not: the step never uses it. The handoff to the agent step after it is checked as before (infosec I-3), so a
missing credential stops the thread there. The project folder is still checked: a My checkout thread whose folder moved is
refused with ProjectMissing, which the composer shows, and stays Stopped until the folder returns (review of 2720aa5). The
timeout is `EngineOptions.RunStepTimeout` (default `CommandRunner.LongestTimeout`), and a timeout's summary names that
limit. A `with:` on a run step is a parse problem (it was ignored). Between steps the thread's agent (model and
session) is the last agent step's, or before any ran the first in file order; a workflow with no agent step is refused
at start (DQ-181). On this machine `project.commands.check` does not run in the sandbox: `dotnet` (in `~/.dotnet`) and
`node` (an asdf shim) live in the hidden home folder, so the command exits 127 (see the stream C report). With ADR 0059
built (2026-12-08) `dotnet` and the cache are found, but the check still does not pass in the sandbox: the solution's
restore makes no progress until the 10-minute limit (a one-project restore with `-m:1 --disable-build-servers` finishes,
which points at MSBuild's worker nodes, whose pipes are Unix sockets the filter refuses: unconfirmed), and NuGet's
vulnerability audit needs the network (NU1900, a warning made an error). `node` finds no version: the home folder's
`.tool-versions` stays hidden. **AC-15 passes (2026-12-08)**, with this repository's own settings changed, never the sandbox
policy (decided on record: these are the repository's settings, not a security exception). The sandbox refuses Unix sockets,
which MSBuild's build servers and worker nodes, `dotnet test`'s link to its test apps and `dotnet format`'s build host all
use. So `check` restores and builds with `--disable-build-servers -m:1`, restores with `-p:NuGetAudit=false` (CI's restore
keeps the audit), runs each test app directly with `-trait- Category=Host`, and checks whitespace with `dotnet format
whitespace . --folder --exclude spikes` (the build already fails on style and analyzer warnings, `EnforceCodeStyleInBuild`;
CI runs the full format). The tests marked `[HostOnly]` (`Saffron.Testing`, which gives the trait `Category=Host` and names
the reason once) need what the sandbox withholds: a Unix socket (the bridge and hub, the peer reader), bwrap's namespaces
and the network (the sandbox probes), or Saffron's real git, which refuses a git whose files are not root's, as they are
not in the sandbox's user namespace (the Git and integrated engine tests); CI runs them. A repository `.tool-versions`
names Node 24, as CI uses, then 25.8.0, then the system's Node, for a machine without them. Run through the real
`LinuxCommandSandbox` with the detected toolchain folders on a fresh copy of the tree: exit 0 in 123 s, none failed, and
the privacy guard's 73 pass. The count first quoted here, 5,237, did not match a measurement (review of 2720aa5); with
`check`'s filter the 13 test apps run 5,218 tests, and 332 carry the Host trait (5,550 in all), measured on the host on
2026-12-08 after the review of 2720aa5.

## 7. `thread.diff`

From the thread's first snapshot to a snapshot taken at the step's start (4a already snapshots before each step's turn),
through `Saffron.Git`'s existing diff, as unified text, under 4a §4.3's cuts. Binary files show as "Binary file changed".
`WorkflowSupport` stops reporting `thread.diff` as not yet.

**As built (stream C).** An agent step given `thread.diff` has its composed message rebuilt after its before-turn snapshot,
with the diff from the thread's first snapshot row to its newest (the tree at the step's start), read behind the thread's
snapshot gate through `IGitTool.ListChangesAsync`/`ReadPatchAsync`. Text: `diff --git a/<p> b/<p>`, `---`/`+++` (or
`/dev/null`), the hunks; a binary file "Binary file changed", one too large "File too large to show"; reading stops past
64 Ki characters and the message cuts it with 4a's note; files past the list say how many more. No change, or a thread
with no snapshots (the Scratchpad), gives "(none)"; a git failure gives "(The diff could not be read.)". Only a message that
is the step's composed one is rebuilt; `step_started.given` stays the size before the diff.

**Review fixes (stream C, 2026-12-08), accepted on record (ADR 0042).** The diff is given only from a snapshot of this
step's start: the before-turn attempt wrote a row with the step's execution id, or found the tree unchanged since the
newest row. When that snapshot failed, or the thread's first row is not its baseline (a late baseline misses what came
before it), the step is given "(The diff could not be read.)", never "(none)" or an older diff. "(none)" is left for the
Scratchpad, a real empty diff, and a thread whose one row is the baseline with the tree unchanged since. At most 100 files'
patches are read (each read holds the snapshot gate); the text is kept under 64 Ki with room for its trailer, so a cut ends
with "(cut at 64 KiB)" and the "N more files changed." line is never cut off.

## 8. `report`

`save_to` is checked at parse (relative, no `..`, no rooted part). The file is written by the engine through the folder
policy into the working folder; an existing file of that name gets `-2`, `-3`. Content: `# <workflow name>`, the date,
then per execution `## <n>. <step> (round r)`, the agent or block kind, the outcome, and each returned field as 4a §4.3
renders values (fenced). Output `{ path }`. A write the policy refuses fails the step (`report_refused`, retryable).

**As built (final infosec review, N-1).** A `save_to` under `.saffron/agents`, `.saffron/skills` or `.saffron/workflows`
(compared ignoring case) is a parse problem: "save_to is not a folder Saffron reads agents, skills or workflows from."

**As built (stream D, infosec L-3).** A run step is listed with its `exit_code` and `summary` only, never its `output`,
which may hold what a command printed from the machine and the report may be checked in.

**As built (stream C).** A report with no `id` is given one as an agent step is (`report`, `report-2`, …), so its output is
kept. `ReportFile.WriteAsync` (Core) makes `save_to` a folder at a time in the resolved working folder, refusing a link,
a file in the way, a `.git` part or a write-protected folder; the file is made new (never replaced, never through a
link) and must be, as opened, inside the working folder; `-2` to `-100` follow a taken name. Each folder is checked against
the write-protected folders before it is made (review of stream C). The file's name is `<date>-<last 8 of the thread
id>.md`: the random part of the version 7 id, not its first 8, which are the time. No command runs in the
folder while it writes. The executions are read from the thread's events (each `step_started` with a step, its
`step_finished`, each `skipped`); a reply asked for again is the same execution, a Retry a new one; the report's own is
left out. The date is the local date. `report_written { path }` is written with the step's execution id; the event log
row shows no path, and the log line only counts.

## 9. Saffron's own root and the build

**Root.** `DefinitionRootKind.Saffron`, path `AppContext.BaseDirectory/defaults/`, read-only (Save, a new file, Duplicate and
Import never write there; there is no Duplicate of a shipped agent: a file of the same name in the project or at home
replaces it, as built below). Lists after home; the composer's menu and the Agents screen show it
under its own heading "Saffron" (DQ-165). Shipped files live in `src/Saffron.Core/Defaults/` (or a content folder the
heads copy) and are packaged in the `.deb`. The shipped `developer` and `reviewer` are short, generic agents with the
role-table `returns:` (feature 0009 §2), no skills, and no vendor words. `build-with-review.yml`:

```yaml
name: Build with review
description: A developer builds the task, the project's check command runs, and a reviewer reviews it, until both pass.
steps:
  - loop:
      until:
        all:
          - check.exit_code == 0
          - reviewer.verdict in ["pass", "pass_with_comments"]
      max_rounds: 3
      on_exhausted: ask
      steps:
        - id: developer
          agent: developer
          context: continue
          with: { check: check.summary, check_output: check.output, findings: reviewer.findings }
        - id: check
          run: project.commands.check
        - if: check.exit_code == 0
          steps:
            - id: reviewer
              agent: reviewer
              context: fresh
              with: { request: thread.task, diff: thread.diff }
  - report: { from: all, save_to: .saffron/reports/ }
```

Saffron's own repository gets `.saffron/commands.yml` with `check` (build and test, as the PR commands in AGENTS.md).

**As built (stream D).** The files live in `src/Saffron.Core/Defaults/`, copied beside every head as `defaults/` (Core's
content items), so the `.deb` has them under `/usr/lib/saffron/defaults/`; `Saffron.Deb.targets` fails a package without
`defaults/workflows/build-with-review.yml`. The heads and the harness set `EngineOptions.SaffronRoot` to
`EngineOptions.InstalledSaffronRoot`. Roots are project, home, then Saffron; the store's first-root-wins rule is the name
rule, so a project's or a home definition of the same name (a workflow: of the same file name) hides the shipped one,
whose row names the root whose file hides it (placeholders, DQ-184; infosec L-2). Nothing writes there: `CanWrite` refuses the root whatever the folder's
permissions, for Save, a new file, Duplicate, Import and adding a skill to an agent (a shipped agent is not offered).
Saffron's root ships no skills and is never searched for one: a shipped agent loads skills from home only, as a home
agent does. A home or shipped workflow finds its agents in home, then Saffron, never in the project (as infosec M-2 of
4a set for home). Duplicate is a skills action only (feature 0012) and Saffron ships no skill, so there is no Duplicate of
a shipped agent: to change one, the user writes a file of its name at home or in the project, which hides it. A thread's
copy stores the root `saffron` (migration 0011 widens the `thread_definition` and `thread_workflow` root checks, rebuilding
both tables). The chip's menu lists shipped agents after every project's under "Saffron", and shipped workflows last under
the Workflows heading with their own "Saffron" sub-heading (DQ-185); the Agents screen lists them in a "Saffron" section
after the import, apart from the place's Agents count, and one opens in a read-only editor with no Save and a sentence
of its own (DQ-186). Shown paths read `Saffron/agents/<name>.md`. The root is offered only when it resolves neither inside a registered
project nor anywhere in the home folder, Saffron's data folder included, whose Scratchpad folders and worktrees agents
write (infosec L-1; the data-folder exemption was removed in the final review, untested and with no shipped root there).
So a dev build run from this repository with your real HOME lists no Saffron section in the agent chip or the Agents
screen and no Build with review, and neither does an AppImage that extracts itself under the home folder: only a log line
(once, with no path) says the root was not offered. `check-live.sh`, whose HOME is a private folder outside the
repository, and the installed `.deb` (`/usr/lib/saffron/defaults`) show them.

**The preamble, as built (stream D, AC-14).** `SaffronPreamble` (Core) is a fixed text, "## From Saffron", then the git
rule (Saffron owns git; no branch, commit, push or pull request, whatever other instructions say), for a workflow step
"You are step N of M…" (plus "put any question for the user in your returned fields" when a gate later shows the step),
then the refused-command rule; then a rule line, then the message. `RunStepAsync`, the one place a turn request is built,
puts it before the composed message (so before the fenced `with:` values, the task last) after `thread.diff`'s rebuild,
for one-agent threads and steps alike; the ask-again of a malformed return does not carry it. It is never stored (events
keep the message as before) and never logged; no vendor or CLI word is in it, and an agent file's own git paragraph,
kept or deleted, changes nothing.

**Streams**, each through developer (test first) → reviewer → fixes, committed to `main` when green:

| Stream | Content |
|---|---|
| A | §1 conditions, §2 the cursor, §3 `if`/`skipped`, §4 `loop` in the engine (no card), the header's round |
| B | §4's rounds card and §5 `gate`: engine, contracts and UI |
| C | §6 `run` and `commands.yml`, §7 `thread.diff`, §8 `report` |
| D | §9 the root, the shipped files, the live check scenarios; `WorkflowSupport` runs everything but `publish`, `call`; Saffron's preamble on every agent turn (ADR 0058 point 11, AC-14) |

Then infosec over the whole part, its findings fixed, and `decision-log`.

## 10. Tests (AC traceability)

| AC | Tests |
|---|---|
| AC-1 | `ConditionEvaluatorTests` (Core): every operator, nulls, skips, nesting, inputs, missing fields |
| AC-2, AC-3, AC-11 | `WorkflowBlocksRunTests` (engine, real SQLite, fake provider): branch taken, else, skipped events, rounds, sessions per `context`, restart inside round 2, a 4a cursor |
| AC-4 | `RoundsExhaustedTests`: each `on_exhausted`, each answer, Retry on `fail`, the card and its notification; UI: `QuestionCardTests` |
| AC-5 | `GateTests`: each answer, feedback sent to the next round's step, after a restart; UI: `QuestionCardTests` (the card's view model) |
| AC-6, AC-7 | `RunStepTests` with a fake `ICommandSandbox`: exit codes, asked every round with no Always allow, deny, the card's source line, kill on stop; `WorkflowRunPermissionTests`; `CommandsFileTests` |
| AC-8 | `ThreadDiffTests` against a real git repository in a temp folder |
| AC-9 | `ReportStepTests`: content, name clash, refused path |
| AC-10 | `SaffronRootTests`: listing, hiding (the reason names the root), read-only, skills from home only, a root inside a project or the home folder refused; the shipped files load; Build with review runs to the end; UI: `SaffronRootViewTests`; `check-live.sh` S4b-0 |
| AC-12 | log-capture tests as 4a's |
| AC-13 | the above, plus `check-live.sh` scenarios S4b-1 to S4b-4 |
| AC-14 | `SaffronPreambleTests`: once per turn before the message, one-agent and step alike, the step's number and count, none after the workflow ends, no vendor words, an agent file's old git paragraph changes nothing, never stored or logged |

Tests wait on definite signals, never on time ([ADR 0056](../decisions/0056-tests-wait-on-definite-signals.md)).

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | A gate's feedback and a command's output are stored like returned JSON, in the existing database, deleted with the thread; nothing is logged |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | A step's agent is given the diff of its own working folder and earlier fields, which the same provider already reads |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | A report is a file the workflow writes into the user's own folder, at its request, as an agent's edit is |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | Commands run in the sandbox as agents' commands do; nothing new is sent |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is inferred |

**Result:** No PIA: gate, run and report data stays in the user's own database and folder, and nothing new leaves the machine. Data inventory: add the commands copy and the gate and run outputs to the thread rows.

## Risks

- A repository's `.saffron/commands.yml` names commands a home workflow runs. Mitigated: they run in the sandbox and every
  one is asked for, shown as it will run (ADR 0058 point 6): there is no mode that runs a command unasked
  (`PermissionModes` has only `AskBeforeCommands`). A run step's card says where its command came from and offers no
  Always allow, so it asks in every round (infosec L-1 and L-3, final review). See R-067.
- A loop with no cap and no gate can run until stopped; each round is visible and Stop works.

## Open Questions

To the designer (placeholders until answered): DQ-164 gate answers other than the three; DQ-165 the Saffron root's label
in the lists; DQ-166 the rounds card's title for a general condition; DQ-167 Request changes with an empty composer;
DQ-168 the approval card's title for a run step; DQ-169 a run step's summary sentence; DQ-170 the run row in the thread; DQ-171 the
error card's sentence when a loop's rounds ran out with `on_exhausted: fail` (no frame draws it); DQ-172 what a card and
the composer say when Saffron could not save an answer or a message; DQ-173 the refusal of a workflow whose first step is a
gate; DQ-174 the composer's placeholder at a gate ("Say what should change"); DQ-175 what the rounds card's composer does
(Send is refused there now), and whether the earlier rounds' collapsed row needs a summary of its own; DQ-176 the
composer's placeholder while a rounds card, or a gate without Request changes, waits ("Answer the card above first"); DQ-177 the sign-off
card's line in the loop's last round, where Request changes does not go round again; DQ-179 the error card's sentences when
a run step is denied or cannot run; DQ-180 the error card's sentence when a report cannot be written; DQ-181 the refusal of
a workflow with no agent step; DQ-182 the Settings list of toolchain folders commands may read (ADR 0059: where it sits,
each row, Remove, Add by path, a refused folder's reason, the detected note; built as a placeholder card under Tools
Saffron runs from existing controls); DQ-183 the line above the composer at a failed or stopped run or report step, and its "Run it
again" (owner's decision of 2026-12-08: Send is refused there; Run it again and Retry there do not check the provider, which
the step never uses). Built as placeholders in stream C: DQ-168 ("<workflow> wants to run a command"), DQ-169
("Exited 3." / "Exited 3 after 75 s." / "Timed out after 600 s."), and DQ-170 (the run is the command row an agent's
command draws, with no header of its own).

From stream D (placeholders): DQ-184 the reason on a shipped agent or workflow hidden by a project's or a home file of
the same name (naming the root that hides it, infosec L-2: "Hidden by this project's build-with-review.yml." / "Hidden by
your home folder's developer.md."); DQ-185 the "Saffron" sub-heading under Workflows in the agent chip's
menu; DQ-186 the Agents screen's "Saffron" section (after the import, with its count) and the line under a shipped agent's
read-only editor ("Saffron's own file, shipped with the app and read-only here. An agent of the same name in this project
or in your home folder takes its place.").

From the final infosec review (placeholders): DQ-187 the line on a run step's approval card that says where its command
came from, under the command in the rule line's caption style ("From this project's .saffron/commands.yml (check).",
"From the workflow file in this project.", "From the workflow file in ~/.saffron.", "From Saffron's own workflow file."),
and the card's rule line for a run step, which offers no Always allow ("A workflow's command asks every time it runs.").

## Decisions

ADR 0058, accepted on record (ADR 0042), 2026-12-08.
