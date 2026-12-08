# 0015 — The 2026-12-08 design answers

**Date:** 2026-12-08
**Status:** Built (2026-12-08). Decisions: [ADR 0057](../decisions/0057-applying-the-2026-12-08-design-answers.md).
**Source:** Manual: Gareth Hughes, 2026-12-08, "the designer has provided updates use create-feature on them". The requirement
is [DELTA-2026-12-08-design-answers.md](../design/DELTA-2026-12-08-design-answers.md) (DQ-108 to DQ-152) and its frames. Where
the delta's text and a frame disagree, the frame wins. Decisions below are taken on the owner's behalf and accepted on record
under [ADR 0042](../decisions/0042-what-comes-to-the-owner.md): none is a security exception, a change to a settled decision
or data leaving the machine.
**Related proposal:** None. A design-answers pass: UI, sentences and one contract detail (DQ-138's reason); no architecture,
module boundary, schema or security posture change, so no proposal (create-feature, "Skip this step"). Same shape as
[ADR 0049](../decisions/0049-applying-the-2026-12-07-design-answers.md).

## Summary

Build the designer's answers of 2026-12-08: the Skills screen and manager (features 0011, 0012), the slice 3 review's
placeholder sentences (ADR 0054), and workflows in the composer and transcript (feature 0013). New frames `SkillsDetails`
and `WorkflowRows`; corrections to `ThreadHeader`, `Details` and `Skills`.

## Scope

**In scope:** every answer marked **Change** in the delta, and a check of every answer marked **As built** against `src/`.
An "As built" answer the code does not match is built as a change and named in the stream's report.

**Out of scope:** new behaviour beyond the answers; slice 4b's blocks; the colour sampling and pixel diff of ADR 0015.

## Streams

Two streams that touch different files. Each one is built test first by the `developer` agent, reviewed by `reviewer` and
`infosec`, and committed to `main`.

### A. Skills screen and manager

Frames: `SkillsDetails`, `Skills`, `AgentsSheet` (the editor's line). Files mostly `src/Saffron.UI/Agents/`,
`src/Saffron.Core/Threads/ThreadEngine.SkillFiles.cs`, the skill-file contract, `src/Saffron.UI/Threads/ImportSentences.cs`.

| Answer | Change |
|---|---|
| DQ-109 | Add a file is a labelled box "New file" in its place, focused, Geist Mono 12, with "Enter adds it, Esc cancels." under it (11 px `text-secondary`). Enter makes the empty file and opens it; Esc, or focus leaving an empty box, cancels. No buttons. |
| DQ-110 | Files column 220. A long path is cut in the middle so the file name shows; the whole path in a tooltip. SKILL.md first, then by path. |
| DQ-116 | Check against the frame: accent border, Address (focused, placeholder) and Folder in the repository, the sentence, Cancel and Import (filled, unavailable while the address is empty), Enter imports; while fetching boxes read-only, "Fetching…" with the spinner, Cancel stops; one import item open at a time. |
| DQ-117 | No dialog on success: the button reads "Exported" with a 12 px `ok` check for 3 s, the screen reader is told "Exported to {path}.". A refusal: dialog "The skill wasn't exported", its reason, Close. |
| DQ-118 | The Add popover's last line under a divider names agents left out for having no Read, singular and plural as written; "Every agent here carries it." with nothing to add. |
| DQ-119, DQ-120, DQ-122 | Check as built. |
| DQ-121 | The switch is 36 × 20 everywhere; off is `surface-raised`, thumb left; off adds "Its scripts run without asking." |
| DQ-128 | With unsaved changes, a change on disk reads "The file changed on disk, and you have unsaved changes here." with **Save mine over it** (ghost; the usual save path) and **Reload…** (raised), which asks "Reload and lose your changes?" / "`{file}` changed on disk. Reloading shows that version, and the changes you made here are gone." with Cancel (focused) and Reload (danger). Without unsaved changes, Reload at once as now. |
| DQ-138 | One reason, the one that applies (five sentences as written); the row `text-secondary` with an 11 px warn triangle. The engine says which reason; the contract carries it. |
| DQ-139 | "An imported skill can carry code. Saffron couldn't read all of this one's files, so it can't say whether it has any." |
| DQ-140 | The box keeps its text, border `danger`, the sentence under it in 11 px `danger`. Check. |
| DQ-141 | The plural forms as written. Check. |
| DQ-108, DQ-133, DQ-135, DQ-136, DQ-137, DQ-143, DQ-144 | As built; DQ-133's dialog is titled "The import stopped part way". Drop the "placeholder" comments for every answered DQ. |

### B. Workflows, thread header, right panel and engine sentences

Frames: `WorkflowRows`, `ThreadHeader`, `Details`. Files mostly `src/Saffron.UI/Threads/`, `src/Saffron.UI/Changes/`,
the shell, `src/Saffron.Core/Definitions/`, `src/Saffron.Core/Workflows/`, `src/Saffron.Core/Threads/ThreadEngine.Workflows.cs`
and `.Agents.cs`, `scripts/fidelity/check-geometry.sh`.

| Answer | Change |
|---|---|
| DQ-124 | The chip's Workflows section: a divider, heading "Workflows", rows with the 13 px workflow icon (`text-secondary`), the name, the agents joined by → as a second line (12 px `text-secondary`), "N steps" in Geist Mono 11 at the right; chosen: accent check and `surface-active`; one that can't run is listed at 55%, unavailable, its reason as the second line and its tooltip. Chosen, the chip shows the icon and name; the model chip reads "per step" in `text-secondary`, no chevron, not a button, tooltip "Each step uses its agent's model". |
| DQ-150 | Done is Handed off's look with "Done"; Failed is the 12 px cross and "Failed" in `danger`; no outcome, nothing after the rule. |
| Handoff row | `from → to` only, at ThreadSingle's sizes. Check. |
| DQ-112 | The ⋯ menu is 240. |
| DQ-113 | The overlaid right panel is `surface`, as docked. |
| DQ-114 | Closing the panel returns focus to the Changes button (or ⋯ when Changes is in it); opened by its shortcut from elsewhere, focus goes back there. |
| DQ-115 | Short arrays one value per line. Check. |
| DQ-111 | The geometry check compares y and h for header controls whose width comes from text, and allows 3 px on their x and w. GTK's whole-pixel text stays. |
| DQ-129 | "Add Read to tools: the agent needs it to read its skills." |
| DQ-130 | "This provider doesn't offer the model {name}." |
| DQ-146 | "A step uses thread.diff, which this version of Saffron can't give yet." No slice names in the UI anywhere. |
| DQ-148 | "Two of the workflow's agents carry different skills named {name}." where the name is known. |
| DQ-149 | "The workflow couldn't be loaded." |
| DQ-151 | "The workflow couldn't be started: {reason}" and "The agent couldn't be started: {reason}", the reason starting lower case. |
| DQ-131, DQ-132, DQ-134, DQ-142, DQ-145, DQ-147, DQ-152, DQ-125–127 | As built. Drop the "placeholder" comments. |

## Acceptance Criteria

- **AC-1** Given the skill's files column, when Add a file is chosen, then a focused "New file" box takes its place; Enter
  with a relative path makes the empty file and opens it; Esc, or leaving it empty, cancels; no buttons are drawn.
- **AC-2** Given a long file path, when it is listed, then the column is 220 wide, the middle of the path is cut so the
  file name shows, and the tooltip holds the whole path.
- **AC-3** Given Export, when it works, then no dialog opens, the button reads "Exported" with the `ok` check for 3 s and
  the screen reader hears "Exported to {path}."; when refused, a dialog "The skill wasn't exported" gives the reason.
- **AC-4** Given agents without Read, when the Add popover opens, then its last line names them in the singular or plural
  sentence; with nothing to add it reads "Every agent here carries it.".
- **AC-5** Given a skill file Saffron can't open, when the files are listed, then the row gives the one reason that applies.
- **AC-6** Given unsaved changes and a change on disk, when the editor's line shows, then it offers Save mine over it and
  Reload…; Reload… asks first, Cancel focused; without unsaved changes Reload acts at once.
- **AC-7** The switch is 36 × 20 in every place it is drawn.
- **AC-8** Given workflows in the agent chip's list, then each row has the icon, name, agents line and "N steps"; one that
  can't run is dimmed to 55%, unavailable, with its reason; chosen, the model chip reads "per step", is not a button, and
  has the tooltip.
- **AC-9** Given a step header row, then Handed off, Done, Failed and no outcome are drawn as `WorkflowRows`.
- **AC-10** The ⋯ menu is 240 wide, the overlaid right panel is `surface`, and closing the panel returns focus as DQ-114.
- **AC-11** Every sentence the delta writes appears in the app exactly as written, and no UI string names a slice.
- **AC-12** `check-geometry.sh` passes for the `WorkflowRows` rows (at real size) and the re-rendered `Skills`, within 1 px
  (3 px on x and w for the text-sized header controls, DQ-111). `SkillsDetails`, `ThreadHeader` and `Details` are answer
  sheets, not geometry specs (the delta names only `WorkflowRows` as one): their answers are checked by UI tests and by
  the screens that carry them (amended 2026-12-08 after stream A's review).
- **AC-13** Nothing new is logged: no path, file name, skill name or reason text.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | Sentences and layout only; the export path is announced to the local screen reader, on the user's own machine |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | Nothing reaches a provider or another party that did not before |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Export writes the same zip; Save mine over it is the existing save |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | No network change; the Git import is as built |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is inferred |

**Result:** No PIA: the answers change sentences and layout only, and no data is stored, logged or sent anywhere new.

## Open Questions

None. Any frame the build can't match is recorded in the stream's report and goes to the designer as a new DQ in the
Squirrel Notes designer note.

## Decisions

Taken on the owner's behalf, accepted on record (ADR 0042); recorded by `decision-log` when the streams are done.

- **DQ-148** uses the frame's wording, "Two of its agents carry different skills named {name}.", because the reason is
  only ever shown after "The workflow couldn't be started:", which is where the frame draws it (stream B review).
- **One disabled look for popover rows:** a row that can't be chosen dims its words to 55% (DQ-124's look) in every
  popover; a line that isn't a choice ("Every agent here carries it.") is a note, not a disabled row.
- **AC-12** is narrowed to the frames that are geometry specs (above).

## Divergences

- The skill name inside DQ-148's refusal sentence is plain text; the frame sets it in Geist Mono. The engine's reasons
  are one string, and marking a literal inside one is not built.
- Two sentences the delta doesn't write go to the designer: a skill file that exists but can't be read ("Saffron can't
  open this file: it can't be read.") and one over 256 KiB ("Larger than 256 KiB: too large to open here.").

## Notes

- Sentences are used as the delta writes them, contractions included. Vendor words stay in the adapter.
- Save mine over it goes through the existing save path, so a save's refusals and checks are unchanged.
