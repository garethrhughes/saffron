# 0058 — Slice 4b's decisions: conditions, loops, gates, run, report and Saffron's own root

**Date:** 2026-12-08
**Status:** Accepted on record ([ADR 0042](0042-what-comes-to-the-owner.md)). Each point follows the approved format
([ADR 0010](0010-workflow-format-v1.md), proposal 0001 §11), the thread model ([ADR 0011](0011-thread-model.md)), ADR 0052
or the designer's DQ-10 answer. None of them sends data off the machine, adds a security exception or changes a settled
decision. Asked for by Gareth Hughes, 2026-12-08: "okay start 4b with create-feature".
**Feature:** [0016](../features/0016-slice-4b-the-other-blocks.md) · **Amends:** [0051](0051-slice-4-in-three-parts.md) (the
steps-ran summary moves to slice 5)
**Privacy:** screening all No (feature 0016).

## Context

4a ([feature 0013](../features/0013-slice-4a-workflow-files-and-agent-steps.md)) parses every v1 block and runs agent steps
top to bottom. 4b runs the rest except `publish` (slice 5) and `call` (later). ADR 0052 also put Saffron's own read-only
root, its shipped `developer` and `reviewer`, and the "Build with review" workflow in 4b.

## Decision

1. **The cursor is a path of frames**, one per nested block, each with its index and, for a loop, its round; for an `if`,
   the branch taken. It is written in the same command as each event that moves it (`step_finished`, `condition`,
   `skipped`). A thread written by 4a (`{"path":[i]}`) reads as a path of one frame.
2. **A reference means the latest execution, and a skip is an execution.** A step passed over by an `if` gets a `skipped`
   event; `<id> is skipped` is true when its latest execution is a skip. A step that never ran or was skipped gives `null`
   for every field. `== null` is true for it; every other comparison with `null` is false. `>`, `<`, `>=`, `<=` compare
   numbers only. Equality is by JSON value (`1 == 1.0`).
3. **A loop is do-until:** its steps run, then `until` is evaluated. No `max_rounds` means no cap. At the cap with `until`
   still false, `on_exhausted` decides: `ask` sets `needs_you` (`rounds_exhausted`) with WsRounds' card (One more round,
   Accept as it is, Stop; Take over waits for slice 7); `fail` fails the thread (`rounds_exhausted`, Retry runs one more
   round); `continue` leaves the loop and goes on. "Accept as it is" goes on after the loop.
4. **A gate is `needs_you` with reason `gate`**, drawn as the approval card's shape (DQ-10): "Your sign-off: <id>", the
   shown fields, **Approve** (`accept`), **Request changes** (`revise`; the composer's text is the feedback), **Stop**
   (`stop`, the thread stops). A gate whose `answers` name other words shows each as a raised button (placeholder,
   DQ-164). The answer is the gate's output, `{ decision, feedback }`, kept on its `step_finished` like returned JSON
   and never logged.
5. **`run` runs through Saffron's sandbox** (ADR 0038) in the thread's working folder, under the thread's permission mode:
   it is asked for like an agent's command, and an always-allow rule for the exact command applies. A non-zero exit is
   an outcome, not a failure; the step fails only when the command cannot run. It returns
   `{ exit_code, summary, output }`: `summary` is Saffron's own sentence, `output` the last 64 KiB of what it printed.
   Neither the command nor its output is logged.
6. **`project.commands.<name>` lives in the project's `.saffron/commands.yml`**, a map of names to one-line commands,
   copied into the thread when it starts, as its agents are. A workflow that names a command the project lacks, or that
   is started in the Scratchpad, cannot be chosen, with the reason. The project's commands are shown as they will run
   when asked for (point 5), so a repository cannot run one without the user seeing it in Ask mode.
7. **`thread.diff` is the whole-thread diff** from the thread's first snapshot to the tree at the step's start, as unified
   text from `Saffron.Git`, sent under 4a's 64 KiB cut.
8. **`report` writes `<save_to>/<yyyy-MM-dd>-<thread id's last 8>.md`** (amended 2026-12-08, see below) in the working folder, through the folder
   policy (`save_to` relative, no `..`). It lists each step execution in order: step, agent or kind, round, outcome and
   its returned fields. It returns `{ path }` and logs `report_written` with the path only.
9. **Saffron's own root** is a third, read-only root below project and home: files installed with the app (`defaults/`
   beside the binary), listed with the root "Saffron". A project or home file of the same name hides it. It ships
   `developer`, `reviewer` and `build-with-review.yml` ("Build with review": developer, a `run` of
   `project.commands.check`, reviewer in a loop until pass, then a report). How the root is labelled in the lists is a
   placeholder (DQ-165).
10. **The steps-ran summary** (proposal 0003, C) moves to slice 5 with the Commit panel and `publish`, the only places it
    is shown. The data it needs (step events) is already logged.
11. **Saffron adds a fixed preamble to every agent turn**, written in Core, never in an agent file. It tells every agent
    that Saffron owns git: it never creates a branch, commits, pushes or opens a pull request. A workflow step also hears
    that it is step N of a workflow and works on the tree as it is. A step that a later gate shows is also told to put
    questions in its returned fields. Like 4a's data line, the preamble is Saffron's agent-facing wording: it is not
    shown to the user and never logged. It explains the rules; the git guard and the sandbox enforce them. The agents
    stop carrying that text themselves, and an agent file with the paragraph deleted loses nothing. Asked for by Gareth
    Hughes, 2026-12-08 ("Would it make more sense to have this as part of the harness so this can't be removed from an
    agent?" … "Yes"). Built in stream D.
12. **Opening a path a gate shows is deferred to 4c** (the Stages view): the sign-off card draws a shown path as the
    returned block does, as text. No row in the thread opens a file yet, so there is no seam to reuse, and one is not
    made for one card. Decided in stream B's review, 2026-12-08; feature 0016's AC-5 says so.

## Consequences

- The runner becomes a walk over a tree; 4a's flat index is a one-frame path, so existing threads keep running.
- `condition` and `skipped` join the event kinds ADR 0011 lists; `report_written` is used for the first time.
- `.saffron/commands.yml` is a new file kind under Saffron's own folder (ADR 0005); repositories may check it in.
- New designer questions DQ-164 to DQ-170 are placeholders until answered.

## Amended 2026-12-08

- **Point 8**, a correction of fact: as built, a report's name uses the **last** 8 characters of the thread id, not the
  first. The record said "first 8"; point 8 now says "last 8". Accepted on record ([ADR 0042](0042-what-comes-to-the-owner.md)).
