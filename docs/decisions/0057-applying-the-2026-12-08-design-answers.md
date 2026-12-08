# 0057 — Applying the 2026-12-08 design answers: unopenable skill files, workflow rows, sentences, the geometry check

**Date:** 2026-12-08
**Status:** Accepted on record (ADR 0042). Nothing here is a security exception, a change to a settled decision or
data leaving the machine.
**Decided by:** Claude, on the owner's behalf, on record (ADR 0042), pending review.
**Amends:** feature 0011 and 0012 (an unopenable skill file's one reason, the files listing, Import from Git's Cancel),
feature 0013 (a workflow's step agents in the chip list, the step header row's outcomes), ADR 0054 (the placeholder
sentences DQ-128 to DQ-144 are answered; DQ-128's Reload now asks first), the geometry check of ADR 0015 (3 px on x and
w for text-sized controls).
**Privacy:** screening all No (feature 0015). The export path is announced to the local screen reader only. Nothing new
is logged: no path, file name, skill name or reason text. **Risks:** none raised; infosec 0015-A L-1's residual
(point 2) is accepted by infosec in this record.
**Proposal:** none. [Feature 0015](../features/0015-the-2026-12-08-design-answers.md), from
[DELTA-2026-12-08-design-answers.md](../design/DELTA-2026-12-08-design-answers.md) (DQ-108 to DQ-152); where the
delta's text and a frame disagree, the frame wins.

## Context

The designer's 2026-12-08 answers cover the Skills screen and manager (features 0011, 0012), the placeholder sentences of
the slice 3 review (ADR 0054), and workflows in the composer and transcript (feature 0013). Most change only the UI. These
are the choices the build made where the answers left room, the contract changes the engine needed, and the changes to
how fidelity is checked. Built in two streams, A (Skills) and B (workflows, header, panel, sentences).

## Decision

### Engine and contracts

1. **An unopenable skill file carries one reason** (DQ-138). `SkillFileUnreadableReason`: not text, a link, not a
   regular file, a folder Saffron can't read, a name Saffron doesn't open, can't be read. The sixth, "can't be read",
   reads "Saffron can't open this file: it can't be read." until the designer answers (DQ-153). A file over 256 KiB
   keeps its sentence, with the warn look (DQ-154).
2. **Listing a skill's files** resolves the folder once, reads each file only inside the real folder, and checks each
   subfolder again before entering it: a link is listed as a Link row, a folder outside as FolderUnreadable. No project
   lease is taken while listing, since a page would wait behind long commands; the worst case is wrong names on screen
   for one refresh, and no contents are ever read (infosec 0015-A L-1, accepted by infosec).
3. **Badly named definition and workflow files are listed, unavailable** (DQ-158), under the name cleaned of hidden
   characters and cut to 64 characters without splitting a surrogate pair, with "The file name isn't lower-case
   letters, digits and hyphens." `DefinitionProblem.File`, workflow titles and agent and workflow descriptions are
   cleaned with `HiddenCharacters.Replace` (infosec 0015-B L-1, N-1).
4. **A listed workflow carries its steps' agents** (`WorkflowListing.StepAgents`, `AgentChoice.StepAgents`). The row
   shows the first 6, then "+K more" (infosec L-2; DQ-162); "N steps" keeps the full count.
5. **Sentences.**
   - DQ-148 follows the frame: "Two of its agents carry different skills named {name}.", because the reason only ever
     follows "The workflow couldn't be started:". Where the name isn't known: "…of the same name."
   - DQ-149: "The workflow couldn't be loaded.", and its twin for an agent, "The agent couldn't be loaded."
   - DQ-151: a reason after the colon starts lower case, unless it starts "Saffron" or a word in capitals
     (`RefusalReason.AfterColon`).
   - No slice names in the UI: a block not run yet reads "Uses a {kind} block, which this version of Saffron can't run
     yet.", and NotYet rows show the bare reason, without file and line.
6. **Import from Git can be cancelled** (DQ-116). `ISkillSources.ImportFromGitAsync` gains a `previewed` callback and a
   `CancellationToken`. Cancel kills the clone and removes its folders; leaving the Agents destination cancels it; a
   preview made after Cancel is discarded unseen.

### UI

7. **One disabled look for popover rows**: words at 55%, trailing text and icon at 100% (`ButtonVariant.PopoverRow`),
   in every popover. A line that isn't a choice is a plain line: `PopoverItemKind.Empty` for "Every agent here carries
   it." (12.5 px, padding 8 × 9) and `Note` for the no-Read line (DQ-118).
8. **The agent chip's list is 340 wide** (`WorkflowRows`); other chip lists stay 240 to 360 by content.
9. **Closing the panel moves focus once** (DQ-114): the close raises the focus return before it closes. Focus goes to
   Changes, to ⋯ when Events came from that menu, or to where it was when a shortcut opened the panel.
10. **Save mine over it** (DQ-128) reads the disk version again, then runs the ordinary save with its checks; a file
    deleted on disk gives the save's "Not saved: the file is no longer there." The line with unsaved changes follows
    SkillsDetails' strip; the line without keeps AgentsSheet's.
11. **The New file box** (DQ-109): empty, it cancels when focus leaves; with text, it stays. Esc is handled only while
    the page is shown and the box has focus, and is released on Hide.
12. **Import from Git** (DQ-116): Cancel during a fetch keeps the boxes and their text; a refusal keeps them open; From a
    file or folder closes the Git item and waits for the fetch to end; the fetching Import is a drawn box with the
    spinner.
13. **Unopenable skill file rows can be reached by keyboard**, with the reason in the app's tooltip and the semantic
    description; choosing one does nothing.
14. **The Add list's agent model** (DQ-118) comes from the side panel's rows, in Geist Mono 11.

### Fidelity

15. **Text-sized controls** (DQ-111): the geometry check allows 3 px on x and w of controls marked `textSized`; y and h
    stay at 1 px, and the summary says so. GTK's whole-pixel text stays.
16. **AC-12 is narrowed**: only `WorkflowRows` and `Skills` are geometry specs; `SkillsDetails`, `ThreadHeader` and
    `Details` are answer sheets, checked by UI tests and the screens that carry them. New runs: WorkflowMenu (row w and
    h), WorkflowRefused (chip, cross), ThreadMoreMenu (240, against Details; its colour sample is skipped because the
    menu's shadow covers the sampled button). The step header's width isn't compared (1088 against the frame's 760).

## Rationale

The frame wins over the delta's text (feature 0015), so DQ-148 takes the frame's composed sentence. Where the answers were
silent the build chose the plainest behaviour that keeps an earlier record true: Save mine over it uses the existing save
so its refusals are unchanged; one disabled look replaces three; the listing reads nothing outside the real folder. The
geometry check's 3 px applies only where GTK rounds text to whole pixels, and only on the axes text moves.

## Consequences

- **Positive:** every answered DQ's placeholder is gone; no UI string names a slice; Import from Git can be stopped; an
  unopenable file says why.
- **Negative / trade-offs:** the contracts change (additive, plus the `previewed` callback and token on
  `ImportFromGitAsync`). Text-sized controls are checked to 3 px on x and w, not 1. The step header's width and the
  ThreadMoreMenu colour sample are not checked.
- **Risks:** the listing may show wrong names for one refresh while a command changes the folder (point 2). Sentences
  for DQ-153 and DQ-154 may change when the designer answers.
- **Sent to the designer** as DQ-153 to DQ-163 (the Squirrel Notes designer note): the skill name inside the refusal is
  plain text where the frame sets it in Geist Mono (the engine's reason is one string); "broken" against "broken.yml";
  the Agents section of the chip list; disabled agent rows; the sentence for a chosen workflow that is hidden; spinners
  and reduced motion (an app-wide gap that predates this feature); and the two sentences of point 1.
- **Reviews:** stream A reviewer BLOCK, then PASS WITH COMMENTS; infosec APPROVED WITH COMMENTS, then APPROVED. Stream B
  reviewer BLOCK, then PASS WITH COMMENTS; infosec APPROVED WITH COMMENTS, then APPROVED. Commits on `main`
  2b468fd..ab20b96, and a last test commit.

## Related Decisions

- [0049](0049-applying-the-2026-12-07-design-answers.md): the previous design answers, same shape.
- [0054](0054-fixing-slice-3s-code-review-the-minors-and-nits.md): the placeholder sentences answered here.
- [0042](0042-what-comes-to-the-owner.md): why this is on record.
- [0015](0015-design-fidelity.md): the geometry check.
- [0055](0055-slice-4as-decisions.md): workflow steps and their agents.
