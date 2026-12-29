# 0050 — See the changes

**Date:** 2026-12-29
**Status:** In build. The designer answered DQ-541 to DQ-545 on 2026-12-29 ([delta](../design/DELTA-2026-12-29-first-run-and-approvals.md), frames `ChangesWindow` and `Findings`); the criteria below follow the answers. The words of DQ-541 and DQ-544 wait for infosec. AC-13 waits for the owner.
**Decision:** [ADR 0088](../decisions/0088-the-fixes-from-the-first-real-run-come-before-slice-8.md), part 2 · **Design:** DQ-70, DQ-71, DQ-193, DQ-198; DQ-541 to DQ-545, DQ-536, DQ-537 and DQ-484 (the marks)

## Summary

In a thread that changed 35 files only the first 8 could be reached, a grey bar covered the ends of the lines, and a review that blocked had a tick. **It ends when** a change of 40 files is read from the first to the last in the panel and in the whole window.

## 1. The file list scrolls

- **AC-1** The list scrolls with the wheel, a touchpad, the arrow keys, Page Up and Down, Home and End, in This round and Whole thread. The row with the keyboard is always in view.
- **AC-2** It has the thin overlay bar of the design while there is more than fits.
- **AC-3** The same `Never` setting is used in the side panel, the two agents lists, the terminal's tabs and the workflow strip. Each is tried with more than fits, and fixed if it has the fault. Held by a test with real input on the GTK head, one for each.

## 2. The fade (issue #21)

- **AC-4** The fade at the right edge is a gradient in all three themes, as the strip's is. A colour sample in the fidelity check holds it, for every fade of the app.

## 3. Room for the code

- **AC-5** The edge between the thread and the panel can be dragged, 360 to 640 (DQ-71), and moved with the arrow keys when it has the focus. The width is kept for the app. The thread keeps its own least width; below 1180 the panel lies over it as now.
- **AC-6** A button in the panel's header, and a free key of its own (Ctrl+Shift+D opens and closes the panel), let it fill the window beside the rail; the same again, or Escape, brings it back, with the same file, place and focus. The button is the last in the panel's header, 30 px, without an edge, with its key in the tooltip. Escape goes to a menu, a dialog or a selection first. As the frame `ChangesWindow` has it: the rail stays; the header holds Changes, the thread's name, the scope, Commit and the button back; the file list is 300 wide at the left, 220 in a window 960 wide. *(DQ-541)*
- **AC-6a** A request that waits is a bar under the header: the diamond, its title, one line of what it is about, and "Show it", which goes back to the thread with the card in view. It is never answered from the bar: the bar has no other button, and no key on it allows or denies. *(DQ-541)*

## 4. What a mark says

- **AC-7** A finished agent step has the tick only if what it returned doesn't go against the workflow. When the step's own value is read by the `until` of a loop around it and doesn't meet it, the mark is the cross, whatever the word is; the same for the words Saffron knows as a no (`changes_requested`, `requires_changes`, `failed`). One rule in Core gives Stages, the strip and the thread's header their mark. The mark goes with the colour: the check before `ok`, the cross before `danger`, the triangle before `warn`, none before `text-secondary` (DQ-536); "Says it failed" with the triangle where the workflow reads that value (DQ-537); Stages has the same rule and the same words as the header (DQ-484). *(DQ-542: the cross in the strip; the pill keeps its name; its tooltip and accessible name say "Reviewer, round 1: changes requested"; once the next round begins it is an open ring again)*
- **AC-8** A step that the condition doesn't read, or that returned nothing to judge, keeps the tick. The mark changes nothing in what the workflow does, in the review rule or in what Commit offers. It is the same after a restart.
- **AC-9** The header shows such a word in `danger`; a screen reader hears it.

## 5. The file view

- **AC-10** The dialog is as wide as 80% of the window, 720 at least and 1200 at most, and never wider than the window allows at 960x640. *(DQ-543)*
- **AC-11** A Markdown file opens drawn, by the same parser and drawing as replies: nothing in it is fetched, an image is its text, a link asks first. A switch, Formatted and Source, is at the right of the title, for Markdown files only; the choice lasts until the dialog closes. Formatted text is 720 wide at most, in the middle; Source takes the whole width. **An agent, a skill, or any file shown so that the user can judge it opens on Source.** *(DQ-544, changes DQ-198)*
- **AC-12** The limits on size stay. A file past what the parser takes opens as source and says so. A link relative to the file, or to a place in it, does nothing but say its address.

## 6. One long view (waits for the owner's yes)

- **AC-13** In the panel and in the whole window all files stand under each other, each with a header that stays at the top while its file is in view, and folds it. The list marks the file in view, and a press jumps to it. A deleted file and one over 1,000 lines start folded, the long one with its count. A file is read when it comes near. *(DQ-545)*

## Out of scope

Findings as rows, and questions among them (part 6).

## Streams

D the panel (sections 1 to 3, then 6) · E marks (section 4) · F the file view (section 5). Each is a commit of its own, test first; geometry for the panel in both sizes, three themes, plus 960x640.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | A width in pixels is stored; the rest is how existing data is drawn |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The user alone, on this machine |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Nothing kept changes |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | A file drawn as Markdown fetches nothing (ADR 0084) |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** No PIA: it changes how files and marks the user already sees are drawn, and stores one width.
