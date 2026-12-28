# 0018 — Slice 4c: the workflow strip, the Stages view and Feature cycle

**Date:** 2026-12-14
**Status:** Built (2026-12-14). All four streams are merged: A 575adf4, B b63d517, C c29da28, D c724466. Each had a reviewer pass and the file read had two infosec rounds; R-069 and R-070 accepted by the owner. As built in [ADR 0061](../decisions/0061-slice-4cs-decisions.md)'s amendment. Infosec over the whole part is running. Slice 4's exit is met: the owner's live S4c-1 passed every check on 2026-12-17 (`PHASES=feature check-live.sh`; Feature cycle from the tests' fixture since ADR 0071).
**Source:** Manual: Gareth Hughes, 2026-12-14, "Start 4c". Scope from [ADR 0051](../decisions/0051-slice-4-in-three-parts.md);
decisions in [ADR 0061](../decisions/0061-slice-4cs-decisions.md), accepted on record under [ADR 0042](../decisions/0042-what-comes-to-the-owner.md).
**Related proposal:** [0001](../proposals/0001-architecture-plan.md) §11, §14 (role table), §16
**Builds on:** [feature 0013](0013-slice-4a-workflow-files-and-agent-steps.md) (4a), [feature 0016](0016-slice-4b-the-other-blocks.md) (4b)
**Frames:** `Main` (the strip), `RunView` (Stages), `ThreadHeader` (the ⋯ menu and what gives way), `AgentsMarkdown`
(the Markdown reading look the file view reuses).

## Summary

A workflow thread shows where it is: a strip under the header with a pill per step and the loop it is in. Its Stages view
lists every step execution, round and branch, and opening one shows what it returned (fields and raw JSON), what it was
given, its tool calls, its conversation and the condition that decided what ran next. A path a step returned opens,
read-only, inside Saffron. Saffron ships "Feature cycle", and slice 4's exit runs it from brief to "ready to commit".

## Background / Motivation

4b runs every block Feature cycle needs, but a run with loops and gates is hard to follow in the transcript, and a gate
asking you to accept a feature document cannot open it (ADR 0058 point 12). The plan's pay-back point is Saffron running
`create-feature` on a project folder.

## Scope

**In scope**
- §1 `StagesProjection` (Core) and "what it was given" rebuilt; §2 the strip; §3 the Stages view; §4 opening a returned
  path; §5 the shipped Feature cycle and its four agents; the live scenario S4c-1.

**Out of scope**
- "Run again from here" and the run history (slice 8). `publish` and the Commit panel (slice 5). `call` and the design
  loop in Feature cycle. The side panel's "Agents in this thread" section (`Main`; a later part, no slice owns it yet:
  noted for the plan). Editing a file from the file view. Opening a path with the OS.

## Acceptance Criteria

- **AC-1** `StagesProjection` builds, from a thread's events and its copy, one row per step execution in order: agent,
  gate, run and report steps, and a row per `skipped` event. Rows sit in sections: a loop round ("LOOP · ROUND n"), an
  `if` ("IF · <condition as written>"), and "FINISH" for the report and the Done row (DQ-190 for nested loops). Each row
  carries the step's name, its mark (done, working, needs you, failed, stopped, skipped) and its right label (DQ-191). A
  finished workflow ends with "Done" and "ready to commit". The projection is a pure function of the log and the copy:
  the same log gives the same rows after a restart.
- **AC-2** "What it was given" for an execution is the 4a composer's text over the copy's `with:` and the outputs that
  existed when its `step_started` was written, never later ones. A `thread.diff` value shows "The thread's diff (N
  characters)" from `step_finished`'s `Diff` (as built: `Given` is the whole message's size); nothing is read from the tree. No new event kind is written.
- **AC-3** "What happened next" for an execution names the `condition` event that followed it in the same block, if any:
  the condition as written in the file, its result (`true`/`false`; never a value), and the sentence of what ran next
  (went round again, left the loop, took the branch, passed it over; DQ-192 placeholders).
- **AC-4** The strip shows, for a workflow thread, "WORKFLOW" then a pill per agent, gate and run step in file order,
  joined by the frame's rule; each pill's mark is its latest execution's; the current step's pill is the accent one. When
  the cursor is in a loop, the loop's sentence follows ("<Agent> and <Agent> loop until <condition as written>") and
  "round n of m" (or "round n") sits at the right. (4b put no round in the thread header; the step header row's "Step N · round R" stays.) A one-agent thread has no strip.
  When the pills do not fit, the row scrolls sideways and keeps the current pill in view; nothing is drawn over anything
  (DQ-189).
- **AC-5** Clicking a pill opens Stages at that step's latest execution; "Stages" in the ⋯ menu and Ctrl+Shift+G
  (DQ-188) open it at the current one. In Stages the header holds Conversation | Stages and, once a report is written,
  Open report; Conversation goes back to the thread with its scroll kept.
- **AC-6** Opening a row shows "STEP n · ROUND r" and the agent's name, the Result tab (each returned field as the
  returned block draws it, and the raw JSON beside with "matches the agent's interface"), What it was given, Tool calls
  (the transcript's tool rows for that execution) and Conversation (that execution's messages). A gate row's Result is its
  decision and feedback; a run row's is exit code, summary and output; a skipped row says why ("skipped, condition false" (now "skipped, branch not taken", feature 0047)).
  It updates live while the step runs.
- **AC-7** A `path` or `paths` value in the returned block, on the sign-off card or in Stages is a link. Opening it asks
  the engine for the file: allowed only if it resolves, after links, to a regular file inside the thread's working folder
  or the project's `.saffron/reports/`, of 2 MiB at most. Markdown is drawn as the Agents screen draws it, other text as
  mono text, in a read-only view in the window (DQ-193). A refused path says why (outside the thread's folder, missing,
  too large, not text; DQ-194). Nothing is passed to the OS to open. The report opens the same way from Open report.
- **AC-8** (No longer shipped since [ADR 0071](../decisions/0071-saffron-ships-only-developer-reviewer-and-workflow-author.md).) Saffron's own root holds `workflows/feature-cycle.yml` and agents `feature-intake`, `architect`, `infosec` and
  `decision-log` beside the shipped `developer` and `reviewer`. They load with no problem; a project or home file of the
  same name takes each one's place as today. The workflow is the owner's shape (ADR 0061 point 6) and needs
  `project.commands.check`; without it it is listed with 4b's problem naming `check`. (Amended by
  [ADR 0064](../decisions/0064-a-workflows-check-command-is-optional.md): the check is optional; without one it is skipped
  and the workflow can be chosen in any project, though not in the Scratchpad.)
- **AC-9** Feature cycle runs against the fake provider in an engine test from the task to the Done row: intake, accept at
  the gate, architect and accept, developer, check (exit 0), reviewer `pass`, infosec skipped, decision-log, report. *(Amended 2026-12-14: infosec always runs, the owner's
  decision, and the outer loop ends when it approves; [ADR 0061](../decisions/0061-slice-4cs-decisions.md#amended-after-infosecs-final-review-2026-12-14).)*
- **AC-10** S4c-1 in `scripts/fidelity/check-live.sh` (`PHASES=feature`): Feature cycle on a scratch git project with a
  `check` command, gates answered by hand, to "ready to commit"; the strip and Stages checked on the way.
- **AC-11** Geometry within 1 px against `StagesDetails` (the strip with its switch; it supersedes `Main`'s strip, padding 8) and `RunView` (list and detail), at 1440x900 and the
  minimum window, in the three themes' boxes. New fixtures: `workflow-strip`, `stages-open`.
- **AC-12** Logs gain nothing confidential: no field values, paths a step returned, file text or condition values; the
  file view logs only allowed/refused and the reason's kind.

## 1. `StagesProjection` (Core)

In `src/Saffron.Core/Workflows/`. Input: the thread's events (already loaded for the transcript) and its copy. Output:
contracts records in `Saffron.Contracts` (`StageSection`, `StageRow`, `StageDetail`), so `Saffron.UI` reads them through
the engine as it reads transcript rows. Updates come with the existing batched deltas; the UI thread only applies them.
"Given" uses the 4a composer (`StepMessage`) with an output lookup bounded by the execution's `step_started` sequence.
The step number in "STEP n" is the step's position in file order among agent, gate and run steps, as the strip counts.

## 2. The strip (UI)

A row under the thread header (`Main`; read every size from `Main.dc.html` and `reference/Main.geometry.json`, do not
round them).
Pills are `ContentButton`s with the status marks of `WsStates`. Colours from Generated, sizes in `Metrics`, fonts from
`TextStyles`. The row's view model is fed by `StagesProjection`'s pill list.

## 3. The Stages view (UI)

Replaces the thread's middle and right panes while open (`RunView`): the list at the frame's width, the detail beside it,
the Result tab's fields and the raw JSON block. Tabs are the View segment control already used on Agents. Keyboard:
arrows move in the list, Enter opens, Escape goes back to Conversation. Semantic names on every row (step, round, mark).

## 4. Opening a returned path

Engine: `IThreadFiles.ReadForViewAsync(threadId, path, ct)` returns text or a refusal kind; confinement as AC-7, done
with the same symlink-safe opening the definition store uses (open then check the resolved handle, not check then open).
UI: a `DialogRequest` holding the read-only view (provisional, DQ-193). The plan row in the returned block, the gate card's
shown path and Stages fields use one link control.

As built (stream D): the engine opens with `O_RDONLY|O_NOFOLLOW|O_NONBLOCK|O_NOCTTY|O_CLOEXEC`, checks the open file is
regular, then re-checks where it is through `/proc/self/fd`. Each refusal has its sentence (DQ-194, DQ-199). The text is
one row per line in a virtual list (DQ-198's look); a line past 2,000 characters ends "…1,046,575 more characters".
Measured with the `file-view-large` fixture (2 MiB less a byte: one 1 MiB line, then 80-character lines), headless at
1440x900 from launch to the geometry dump: 3.24 to 3.54 s, against 3.29 to 3.32 s for the ordinary `file-view` fixture,
two runs each. No difference shows at that grain: the rows are cut up off the UI thread and only a screenful is drawn.

## 5. Feature cycle, shipped

> Removed by [ADR 0071](../decisions/0071-saffron-ships-only-developer-reviewer-and-workflow-author.md) (2026-12-15):
> Saffron no longer ships Feature cycle or these four agents. The files are kept as the tests' fixture,
> `tests/Saffron.Engine.Tests/FeatureCycle/`, which `check-live.sh`'s S4c-1 copies into its scratch project.

`src/Saffron.Core/Defaults/workflows/feature-cycle.yml` from `~/.saffron/workflows/feature.yml` (the owner's), minus the
design loop and the `design_plan` inputs. New `src/Saffron.Core/Defaults/agents/` files: `feature-intake.md`,
`architect.md`, `infosec.md`, `decision-log.md`, written fresh and basic like the shipped `developer` and `reviewer`
(no skills, no vendor names, read `AGENTS.md` or `README.md` first, write documents where the project keeps them or under
`docs/`), with proposal 0001 §14's interfaces; `feature-intake` as the owner's (`summary`, `acceptance_criteria`,
`feature_doc`, `trivial`, `privacy_pia`, `questions`). The `.deb` carries them as it carries the others.

## 6. Streams

| Stream | Scope | Depends on |
|---|---|---|
| A | §1 projection and Given, §4's engine read, their tests | — |
| B | §5 shipped files, AC-9's engine test, S4c-1 written | — |
| C | §2 the strip, §3 Stages, the ⋯ menu entry and key, geometry fixtures | A |
| D | §4's UI: the link control, the file view, Open report; geometry where a frame draws it | A, C |

A and B run in parallel. Each stream: developer (test first, in a worktree) → reviewer → fixes → commit to `main`.
Infosec over A+D (the file read) and over the whole part at the end; `decision-log` amends ADR 0061 with what was built.

## 7. Tests (AC traceability)

| AC | Tests |
|---|---|
| AC-1, AC-3 | `StagesProjectionTests` (Core): Build with review and Feature cycle logs, loop rounds, nested loops, if/else and skips, a failed and a stopped step, a restart, a 4a log |
| AC-2 | `StageGivenTests`: outputs after the start are not used, `thread.diff`, a missing earlier step (null), no event written |
| AC-4, AC-5, AC-6 | UI view-model tests: `WorkflowStripTests`, `StagesViewModelTests`; the ⋯ entry and key |
| AC-7 | `ThreadFileViewTests` (engine, temp folder): inside, outside, `..`, a link out, a link in, a FIFO, a folder, 2 MiB + 1, invalid UTF-8, the reports folder; UI: `FileViewTests` |
| AC-8, AC-9 | `SaffronRootTests` extended; `FeatureCycleRunTests` (real SQLite, fake provider, fake sandbox) |
| AC-10 | `check-live.sh` S4c-1, by hand |
| AC-11 | `check-geometry.sh` with the two fixtures |
| AC-12 | log-capture tests as 4a's |

Tests wait on definite signals, never on time ([ADR 0056](../decisions/0056-tests-wait-on-definite-signals.md)).

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | It shows what the log already holds; "Given" is rebuilt, not stored |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The same user sees the same thread's data in another view |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Nothing new is stored |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The shipped agents run through the existing provider, as any agent does |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is inferred |

**Result:** No PIA: the views show data the thread's log already holds, and nothing new is stored or leaves the machine. Data inventory: no change.

## Risks

- **The file view reads a path an agent chose.** Confined to the thread's working folder and the project's reports folder
  after resolving links, regular files only, 2 MiB, read-only, never handed to the OS. A prompt-injected step can at most
  make Saffron show a file from its own working folder, which the agent could already read (R-063's frame).
- **Accepted residual: hard links.** A hard link inside the thread's folder to a file elsewhere passes confinement, as
  a hard link is the file itself. Mitigated: git clones carry none, the kernel's `protected_hardlinks` stops linking to a
  file the user does not own, and only the user sees the text. Infosec over streams A and D, L-3.
- **Accepted residual: a swapped parent folder.** A folder on the way swapped for a link after the path is resolved can
  cause one non-blocking, `O_NOCTTY` open of a device before the `/proc/self/fd` re-check refuses it. Nothing is read
  from it. `openat2` with `RESOLVE_BENEATH` is the later fix.
- Rebuilt "Given" could differ from what was sent if the composer changes between versions; the copy pins the workflow,
  and the composer is versioned with the app. Accepted: the view says it is rebuilt (DQ-195).

## Open Questions

None. The designer answered DQ-188 to DQ-195 on 2026-12-14 ([delta](../design/DELTA-2026-12-14-design-answers.md), frame
`StagesDetails`; the file view and refusals in `WorkflowCards`). **Build the answers, not the placeholders above**, and
where they differ the delta wins over this brief:
- DQ-188: the thread header does not change in Stages. Conversation | Stages sits at the strip's right end after the
  round and a 1 px divider, with Open report beside it once a report exists. Also a pill, "Stages" in ⋯ after Events,
  and Ctrl+Shift+G. Esc goes back. RunView's own header is not built.
- DQ-189: only the pills scroll, with 24 px edge fades; the loop sentence moves into the round's tooltip when it does
  not fit.
- DQ-190: "LOOP · ROUND 1 › LOOP · ROUND 2", outer first, each level indented 12 px more.
- DQ-191: as placeholder, plus "working", "needs you", "not yet", and a run's "timed out".
- DQ-192, DQ-194, DQ-195: the delta's sentences. DQ-193: the dialog is 720 wide, at most 80% of the window's height,
  with the path as its title, "Read-only" and Close; Esc closes it and focus returns to the link.
- DQ-165, DQ-184 to DQ-186 rename Saffron's own root to "Built in" in the UI; that is part of applying the 2026-12-14
  answers, not of 4c.

## Divergences

- None open. Resolved with the designer on 2026-12-14 (DELTA-2026-12-14, "Added later"):
  - DQ-197: "Nothing returned yet." while the step runs, else "Nothing returned.", "No tool calls.", "No messages.", in
    12.5 px text-secondary where the tab's first row would be. Built so.
  - DQ-198: the raw view stands. WorkflowCards' rendered look was the frame's mistake, corrected there. Every file is
    text in the Agents Markdown view look on term-bg at 1.7. Long lines wrap, with no hyphen added (Pango's
    insert-hyphens is turned off for these rows). A line past 2,000 characters (ADR 0033's diff bound; infosec M-3)
    ends with "…" and the count left, on the line itself: "…1,046,575 more characters". For the ADR.
  - DQ-199: permission denied, a folder and a device, socket or pipe each have their own sentence, no longer the
    not-text one.

## Decisions

ADR 0061, accepted on record (ADR 0042), 2026-12-14.
