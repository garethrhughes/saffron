# 0061 — Slice 4c's decisions: the strip, the Stages view, opening a file and the shipped Feature cycle

**Date:** 2026-12-14
**Status:** Accepted on record ([ADR 0042](0042-what-comes-to-the-owner.md)). Each point follows the approved plan
(proposal 0001 §11, §16), [ADR 0051](0051-slice-4-in-three-parts.md), [ADR 0052](0052-review-before-commit-and-shipped-defaults.md)
or the `RunView` and `Main` frames. None of them sends data off the machine, adds a security exception or changes a settled
decision. Asked for by Gareth Hughes, 2026-12-14: "Start 4c".
**Feature:** [0018](../features/0018-slice-4c-strip-stages-feature-cycle.md)
**Amended:** 2026-12-14, as built (streams A to D; points 2 to 8 and the Risks; see [As built](#as-built-2026-12-14)).
**Privacy:** screening all No (feature 0018). · **Risks:** R-069 and R-070 raised and accepted by the owner (2026-12-14).

## Context

4a and 4b run every v1 block but `publish` and `call`, and the event log already holds what a Stages view needs:
`step_started` (`Step`, `Path`, `Round`, `Begins`, `Given`), `step_finished`, the returned output, `condition`, `skipped`,
`handoff`, `report_written`. What 4c adds is mostly reading: the workflow strip in the thread header, a read-only Stages
view, a way to open a path a step returned, and a shipped "Feature cycle". Its exit is slice 4's: Feature cycle runs on a
project folder from brief to "ready to commit".

## Decision

1. **The Stages view is a projection of the event log**, built in Core (`StagesProjection`), never stored. One row per
   step execution (agent, gate, run, report), plus a `skipped` row per skip; a section per loop round and per `if`. It is
   rebuilt from the log on open and updated from the same batched deltas the transcript uses. No new event kind.
2. **"What it was given" is rebuilt, not stored** (as ADR 0055 left it): the step's `with:` from the thread's copy,
   each reference resolved against the outputs that existed when that execution's `step_started` was written. Rebuilt with
   the 4a composer, so it is the same text. `thread.diff` is not rebuilt (the tree has moved on): the row says the step was
   given the thread's diff, with its size from `Given`. Nothing new is written to the log.
3. **The strip is drawn from the copy and the cursor**: one pill per agent, gate and run step in file order (`if` and
   `loop` contribute their inner steps; a report is not a pill). A pill's mark is its latest execution's (done, working,
   waiting on you, failed, skipped, not yet). Beside it, the innermost loop the cursor is in, as "<agents> loop until
   <condition as written>", and "round n of m" at the right (4b's header round moves here). One-agent threads have no strip.
4. **Stages is reached** from a pill (it opens at that step's latest execution), from the ⋯ menu ("Stages") and with a
   key. Its header shows Conversation | Stages and Open report (RunView), Open report only once a `report_written` exists.
   "Run again from here" is not drawn (slice 8).
5. **A returned path opens in Saffron, read-only.** A file named by a `path`/`paths` field (the returned block, the
   sign-off card's shown fields, a Stages field) opens in a read-only file view drawn in the window: Markdown drawn as the
   Agents screen draws it, any other text as text. It is never handed to the OS to open, so nothing an agent wrote can
   run. Engine-side: the path must resolve, after links, to a regular file inside the thread's working folder or the
   project's `.saffron/reports/`; 2 MiB at most; not valid UTF-8 says so. The UI asks the engine for the text; it never
   reads the file. This closes ADR 0058 point 12.
6. **Saffron ships "Feature cycle"** in its own read-only root, beside Build with review: the owner's `feature.yml`
   shape without the design loop (`call: design-direction` waits for `call`, ADR 0051), and four more basic agents,
   `feature-intake`, `architect`, `infosec` and `decision-log`, with the interfaces of proposal 0001 §14's role table. The
   shipped agents carry no skill (the owner's `engineering-rules` is his own); each is told to read the project's
   `AGENTS.md` or `README.md`. Like the other shipped files, a project or home file of the same name takes their place. (Amended by [ADR 0071](0071-saffron-ships-only-developer-reviewer-and-workflow-author.md): no longer shipped; the files are the tests' fixture.)
7. **The workflow needs `project.commands.check`.** Without it in the project's `.saffron/commands.yml` the
   workflow is listed with 4b's problem on the run step's line (the reason names `check`) and cannot be chosen; Feature
   cycle's description says it needs one. No new refusal. (Amended by [ADR 0064](0064-a-workflows-check-command-is-optional.md):
   the check is `optional: true`; in a project without one it is skipped, the reviews decide, and every summary says no
   tests ran. The description says a check command is recommended, not needed. In the Scratchpad it still cannot be chosen.)
8. **Slice 4's exit is a live scenario**, S4c-1 in `check-live.sh`: Feature cycle on a scratch git project with a
   `check` command, answered by hand at each gate, to the Done row "ready to commit". Run by the owner with a real token.

Placeholders until the designer answers: DQ-188 to DQ-195 (feature 0018, Open Questions).

## Consequences

- **Positive:** a run can be followed and inspected without reading the transcript; the exit scenario runs the plan's
  pay-back point; ADR 0058 point 12 is closed with no way for agent output to launch anything.
- **Negative / trade-offs:** "What it was given" cannot show the diff a step saw. Shipped agents are basic and will drift
  from the owner's own (R-008); his home copies take their place on his machine.
- **Risks:** the file view reads agent-chosen paths: confined to two roots after resolving links, size-capped, read-only
  (feature 0018 Risks). No new risk-register entry. (Corrected as built: two residuals were raised, R-069 and R-070;
  see below.)

## As built (2026-12-14)

Streams A to D of [feature 0018](../features/0018-slice-4c-strip-stages-feature-cycle.md), merged to `main` as 575adf4
(A), b63d517 (B), c29da28 (C) and c724466 (D), with their reviews, infosec's over A and D, and the designer's answers
DQ-188 to DQ-199 ([delta](../design/DELTA-2026-12-14-design-answers.md)). The points above are kept; where a line below
differs from them, this section holds. Each is accepted on record ([ADR 0042](0042-what-comes-to-the-owner.md)): each
follows a design answer, makes the engine stricter or settles a detail the record left open, and none sends data off the
machine, adds a security exception or changes a settled decision. The two residuals it leaves, R-069 and R-070, are the
owner's.

**The engine (points 1 and 2)**

- **Correction to point 2:** the size of the diff a step was sent does not come from `Given`, which is the size of the
  whole message. `step_started` is written before the step's snapshot, so the diff is read after it. `step_finished` now
  carries `Diff`, the diff's size in characters (never the diff), or `DiffNone` when the step was sent "(none)" (nothing
  changed, or the thread takes no snapshot). These are two optional fields on an existing event, not a new kind. A step
  sent "(none)" shows "(none)"; DQ-195's line shows only where a diff was sent, or where the log does not say.
- Stages' sections: an `else` branch is headed "Else · <condition as written>" beside "If · …"; report rows carry no step
  number (only agent, gate and run steps are counted); a condition written with `all:` or `any:` is shown joined with "and"
  or "or", nested parts in brackets. A loop that ended with nothing after it inside an outer loop, whose own condition decides
  what comes next, says "The loop ended." (DQ-192 had only "Next: {step}" and "and so did the workflow").
  A reference to an earlier step that has not run, was passed over or did not return the field is shown "(none)", as the
  composer sends it. *Amended by [feature 0026](../features/0026-workflow-rounds-that-work-and-ui-checks-in-the-sandbox.md)
  (2026-12-15, on record): Stages shows what the composer sent, by the same rule (`GivenValues`): a step passed over since
  it ran gives its last fields under "(from round N of <loop>; passed over since)", and a run step's `output` is cut to its last 200
  lines.*

**The strip and Stages (points 3 and 4)**

- **Point 4, as DQ-188 has it:** the thread header does not change in Stages. The Conversation | Stages switch sits at
  the strip's right end, after the round and a 1 px divider, with Open report beside it once a report is written. Stages is
  reached from a pill, from "Stages" in ⋯ after Events, and with Ctrl+Shift+G (⌘⇧G); Escape goes back. RunView's own
  header is not built.
- Stages, its ⋯ entry and Ctrl+Shift+G are on workflow threads only. A thread that stops being a workflow thread while
  Stages is open goes back to Conversation.
- The strip's padding is 8 (by 20), from `StagesDetails`, which supersedes `Main`'s strip.
- A completed agent row whose label the returned block calls Danger (changes requested, failed) draws the danger cross,
  as `RunView` and `StagesDetails` draw it. Pills and gate rows keep the outcome's tick: no frame draws a pill with the
  cross.
- Stages' empty tabs (DQ-197): "Nothing returned yet." while the step runs; otherwise "Nothing returned.", "No tool
  calls." and "No messages.".

**Opening a returned path (point 5)**

- **Opening.** The engine opens the resolved path with `O_RDONLY|O_NOFOLLOW|O_NONBLOCK|O_NOCTTY|O_CLOEXEC` and `fstat`
  must say a regular file before anything is read; it then re-checks where the open file really is through
  `/proc/self/fd` (inside the root, outside any `.git` folder). Since R-070's fix (slice 5, 0753cab) the open is beneath
  the root: the root is opened `O_PATH|O_DIRECTORY` with `RESOLVE_NO_SYMLINKS` (it is a real path already), then the file
  with `openat2` and `RESOLVE_BENEATH|RESOLVE_NO_MAGICLINKS`, so a folder swapped for a link out of the root opens
  nothing and is refused as outside the thread. `RESOLVE_NO_SYMLINKS` is not used for the file: a link inside the root is
  followed and confined, as before, and the `/proc/self/fd` re-check is what keeps `.git` out. `open(2)` on the whole
  path is the fallback only when the root's `openat2` is missing (ENOSYS) or refused by a seccomp filter (EPERM); the
  reader remembers that and logs one warning. Once a root has opened, the file's own error is the answer: a file-level
  EPERM is NotAllowed and never falls back. Only where `openat2` is unavailable (kernels before 5.6, or a seccomp policy on Saffron's own process refusing it) does the original one-open window remain; the file's type and real place are still checked before anything is read. Ubuntu 24.04 ships 6.8. `IFileIdentityReader.OpenRegularFile` has no default: every
  reader says how it opens, so none can fall back to looking first and opening after. Where it cannot be done, every file
  is refused.
- **Roots.** Only the base the user chose (the project folder) is resolved through links; a folder below it on the way to
  `.saffron/reports/` that is a link makes that root void (corrections log row 75).
- **Paths.** A path holding a control character is refused. A `save_to` holding a hidden character is a parse problem; a
  report path from an event written before that rule is shown with its hidden characters drawn visibly. Only lines that are
  paths become links (`ReturnedField.PathLines`), never a count line such as "And 10 more.".
- **Text.** A byte-order mark is dropped, line ends become line feeds and every other hidden character is drawn visibly
  (U+FFFD); a NUL is "not text".
- **Refusals.** Seven kinds, each with its own sentence (DQ-194, DQ-199): Missing, OutsideThread, TooLarge, NotText,
  NotAllowed, Folder and NotAFile (a device, socket or pipe: "This isn't a regular file, so Saffron won't open it.").
- **One open at a time.** A second link opened while a file is being read or shown is ignored.
- **The view, as DQ-198 has it.** Point 5's "Markdown drawn as the Agents screen draws it, any other text as text" is
  replaced: every file, Markdown included, is shown in the Agents screen's Markdown view look, Geist Mono 12.5 at 1.7 on
  `term-bg`. The text is cut into one row per line off the UI thread and drawn in a `VirtualList`, so only a screenful has
  views. Lines wrap, with GTK's inserted hyphens turned off; a line past 2,000 characters (ADR 0033's diff bound) is cut
  and ends "…N more characters" on the line itself. Page Up, Page Down, Home, End and the arrows scroll it.
- **Geometry.** The file view and its refusal are compared with `WorkflowCards` by size only (colours are not sampled under
  the scrim), plus the `FileViewMinimum` guard written from DQ-193: the box's 720 width, the 80% cap and the text's
  height (corrections log row 78).

**Feature cycle (points 6 to 8)**

- **The security review always runs** in the shipped Feature cycle, every round (Gareth Hughes, 2026-12-14, "Always", answering infosec's final review, M-1). Its verdict is named in the report and on the Done row. (Amended by [ADR 0071](0071-saffron-ships-only-developer-reviewer-and-workflow-author.md): no longer shipped; the files are the tests' fixture.)

- The run step's id is `check`, so `check.exit_code` and the other steps' references read as the workflow means.
- Infosec runs when the latest developer says it touches security, when the intake flags a privacy assessment, when the
  architect's `privacy_pia` is `updated` or `new`, or when infosec itself asked for changes in an earlier round. So once it
  has asked for changes, a later step's own claim cannot skip it and end the loop unapproved (corrections log row 76).
- The `feature` phase (S4c-1) is kept out of `check-live.sh`'s default phases: it runs the shipped agents and costs the
  most of the launches, so it runs only when `PHASES` names it.

**Risks**

- The Consequences' "No new risk-register entry" is corrected. Infosec over streams A and D left two residuals, both
  accepted by the owner (Gareth Hughes, 2026-12-14, "Yes"; R-070 to be fixed in slice 5): [R-069](../risk-register.md), a hard link inside the thread's folder to a file
  elsewhere passes confinement (possible fix: refuse `st_nlink > 1`); and [R-070](../risk-register.md), a parent folder
  swapped for a link between resolving and opening can cause one non-blocking, `O_NOCTTY` open of a device, refused before
  anything is read (fix later: `openat2` with `RESOLVE_BENEATH`; fixed in slice 5, 0753cab).

### Amended after infosec's final review (2026-12-14)

- **The security review always runs.** Feature cycle's infosec step is in no `if`: it runs every round after the reviewer,
  and the outer loop ends when infosec approves. The reviewer is settled by the inner loop, or by the user's Accept at its
  limit, which the outer loop does not overrule (review of 3206997, Major 1; corrections-log row 80). Decided by the owner, Gareth Hughes, 2026-12-14,
  answering "Should the built-in Feature cycle always run its security review?": "Always". This replaces point 6's
  condition and the paragraph above on when infosec runs. `developer.touches_security` and the privacy flags stay, given
  to infosec as context. Corrections-log row 79.
- **The outcome is shown.** A `report` may have a `headline:` (`title`, `field`, a `one_of` or boolean field, or a gate's
  decision, checked at load): the report's first line, and a line under the Done row's name, name the field's last value.
  The Done row's right label stays "ready to commit" (review of 3206997, Major 2; the line's look is provisional, with
  the designer). It adds ", accepted at the round limit" (or ", rounds ran out" with `on_exhausted: continue`) only when
  the loop holding the step ran out with the field's own clause false. Feature cycle's names `infosec.verdict`; its
  intake sign-off shows `intake.trivial` and `intake.privacy_pia`. Accepted on record.
- **Untrusted text.** The shipped agents treat the project's files, the diff and their values as data; infosec is given
  `developer.files_changed` and the proposal and reads every changed file when the diff was cut. A hidden character is
  refused in a condition's string and a `one_of` value, and replaced wherever Stages draws a condition, a label or what a
  step was given. What it was given is one row per line, each cut at 2,000 characters, in a virtual list.

## Related Decisions

[0010](0010-workflow-format-v1.md), [0011](0011-thread-model.md), [0051](0051-slice-4-in-three-parts.md),
[0052](0052-review-before-commit-and-shipped-defaults.md), [0055](0055-slice-4as-decisions.md),
[0058](0058-slice-4bs-decisions.md).
