# 0035 — The Changes panel as built against the frame: no Commit bar, undrawn states, one open flag, three keyboard stops

**Date:** 2026-12-01
**Status:** Accepted on record (ADR 0042), 2026-12-03. DQ-65 to DQ-85 stay with the designer. Earlier: Proposed. Taken by the architect while designing slice 2d (O-11, O-12, D-19 to D-24), by
developer C while building the panel (X2d-C1 to X2d-C10), by developer B for one state (X2d-B7), by
the integrating developer (X2d-I10) and by the developer in review round 1 (X2d-R6, X2d-R9,
X2d-R10; the review's R4 and R9, infosec's F-7), and **pending review by Gareth Hughes**. This
record describes the code at `89f3ece` (feature 0005 section 14.2). Designer questions
DQ-65 to DQ-85 are pending: every state, sentence and number below that no frame draws is a
placeholder until they are answered.
**Decided by:** Gareth Hughes said "Continue with 2d" on 2026-12-01. That is permission to design,
build and review without stopping, not an answer to any point below. Leaving the Commit controls
out is the brief's default, written by the lead and not shown to the owner before the work started.
Every point is pending review.
**Amends / Supersedes:** no decision record. Records divergences from the frame
(`docs/design/Main.dc.html:189-223`) under [0015](0015-design-fidelity.md), which is not changed.
The settled 1 px Linux tolerance is not widened: the two lines that did so were removed in review
round 1 (point 11).
**Privacy:** screening all No for the panel itself (it draws what
[0033](0033-the-diff-and-its-bounds.md) sends and stores nothing; PIA
[0001](../privacy/0001-architecture-plan.md) already assesses diffs) · **Risks:** none raised; R-050
touched (a long line is clipped at the panel's edge, as the frame draws it)
**Proposal:** none; feature [0005](../features/0005-slice-2d-snapshots-and-diff.md) section 10, the
designer's list under Open Questions, 14.1 ("Seen and not fixed"), 14.2 (review fixes) and section
15 (stream C as built)

## Context

`Main.dc.html` draws the right panel in one state: a working thread with three changed files, one
open, and a Commit bar at its foot. Slice 2d builds the panel without the Commit controls (slice 5)
and must also show every state the frame does not: no repository, nothing recorded yet, a failed
recording, files that cannot be rendered, cut lists and cut files. The frame gives no height for a
long file list, no D mark, no behaviour at the minimum window, and no keyboard model. The panel is
reused by later frames (`WsDone.dc.html`, `WsRounds.dc.html`).

## Options Considered

### Option A — Build what the frame draws, leave the Commit bar out, give every undrawn state a plain sentence
- **Pros:** the slice ends in something that runs; nothing is invented beyond one or two lines of
  secondary text per state; each is a named designer question.
- **Cons:** the panel ships with copy and sizes no designer has seen.

### Option B — Draw the Commit bar disabled
- **Cons:** controls that do nothing, and a sentence ("Commits wait for the reviewer") that is not
  yet true.

### Option C — Wait for the designer before building undrawn states
- **Cons:** AC-7 and AC-9 need those states to exist.

### The open flag: one for the window, in memory (O-12 a), or per thread, stored (O-12 b)
- Per thread needs a home for view state, which the settings slice gives.

### "Changes could not be recorded": in the panel, the button's name and the event log (O-11 a), or also a row in the thread (O-11 b)
- A new kind of thread row has no frame (DQ-75). With (a) and the panel closed, a sighted user sees
  nothing until they open it.

## Decision

> The panel is built as three parts that later slices reuse: the frame with its header row, the
> file list, and the diff list. The Commit bar is left out. States the frame does not draw say what
> they are in one or two plain lines. The panel opens and closes on one in-memory flag for the
> window, and is three keyboard stops.

1. **Parts (D-20).** The panel's frame and header row (the title "Changes" and the scope group),
   `ChangedFileList`, and the diff list. Slice 5 swaps the header's slot and the body and adds the
   Commit bar; it undoes nothing.
2. **Left out.** The Commit bar: "Commits wait for the reviewer", Commit and Open PR (slice 5). The
   diff area runs to the foot. The Terminal button (slice 7). Both are left out of the geometry
   check by name. The panel starts 46 px higher than the frame because there is no workflow strip
   (slice 3).
3. **Width (D-23).** 420, narrowing to 300 where the thread column would otherwise drop under 356:
   420 from a window 1,080 wide, 300 at the minimum window. Provisional (DQ-71).
4. **The file list (D-24).** At most eight rows in view, then it scrolls (DQ-66). The D mark, which
   no frame draws, is in `danger`, as A is in `ok` (DQ-65). A path too long for its row is cut in
   its middle, so the file's name stays (X2d-R10, infosec F-7). The frame cuts the end; this
   departs from it, pending the designer (DQ-78). A list cut at 2,000 files ends with a row "and N more files" that cannot be selected.
   The first file is selected when a list arrives.
5. **The diff area.** Rows of 20.4 px placed on whole pixels (20 or 21 px drawn). The first line is
   `@@ <path>`, drawn when the file is selected; a later hunk's line is git's own (DQ-69). A long
   line is clipped at the row's edge (DQ-70). The title uses the existing 13 px semibold style and
   the line fills use the existing `diff-add-bg` and `diff-del-bg` roles (X2d-C1).
6. **States the frame does not draw (D-21, X2d-B7, X2d-C8, X2d-C9, X2d-R9).** A panel with no list says why
   in the diff area: the Scratchpad has no repository; the folder is not a git repository Saffron
   can use; Saffron cannot run git; "Recording the starting point…"; "Changes appear when this turn
   ends."; "Nothing has been recorded for this thread yet."; "No changes in this round." or "No
   changes yet."; "These changes can no longer be read."; "Too many files changed to list." Two
   are made by the view model, not sent by the service, because the Contracts are frozen:
   "Reading changes…" when a list has not arrived 300 ms after it was asked for (a list that
   arrives sooner never shows it; a placeholder, DQ-85), and "These changes can no longer be
   read." when the list's stream ends with an exception; a file whose stream does says the same
   as a line under its `@@` line. One
   line above the file list says a round is still running ("Showing the last finished round."), a
   snapshot is being taken, or, in `danger`, that the last turn's changes could not be recorded.
   Notes under the list, one line each: changes before a time were not recorded; changes made
   outside this thread are included; earlier unrecorded turns are included; what was skipped; and
   in My checkout, "Everything that changed in this folder since the thread began." A file that is
   not rendered says so as a line of the diff under its `@@` line: binary with sizes, too large with
   its size, mode changed, symbolic link, nested repository, empty file, only line endings changed,
   and "N more lines not shown." The exact sentences are in `ChangesSentences`; all are DQ-67,
   DQ-68, DQ-73, DQ-82 and DQ-85. One is owed: `NoRoundYet` on an idle thread with only a late baseline
   shows "Changes appear when this turn ends.", which does not fit.
7. **How AC-7's "the thread says" is read (D-19, O-11).** A line in the panel, the Diff button's
   accessible name ("Diff, changes could not be recorded"), and a failed `snapshot` event in the
   event log. No row in the thread, and no visible mark on the button (DQ-72, DQ-75).
8. **The Diff button, Ctrl+D and the open flag (D-22, O-12, X2d-C2, X2d-C4).** A button in the
   thread header after Pause, with the key cap from the keyboard service ("Ctrl D" on Linux) and an
   `accent` border while the panel is open. It is drawn for every thread, so a Scratchpad thread
   can say why its panel is empty. The chord is registered while a thread is shown. Open or closed
   is one flag for the window (`ChangesPanelState`), in memory, closed at start. The panel asks the
   service for nothing until it is opened. Ctrl+D never moves focus when it opens the panel; closing
   it from inside puts focus in the composer.
9. **Keyboard (X2d-C3, X2d-C5).** Three Tab stops, in order: the scope group, the file list, the
   diff. In the scope group Left is This round, Right is Whole thread, and Space or Enter presses
   the other. In the file list Up, Down, Home and End move the selection, and the diff follows
   after 150 ms of rest so a held key does not start a git per row. In the diff Up and Down move a
   line, Page Up and Page Down a page, Home and End to the ends. Escape puts focus in the composer
   and leaves the panel open. Nothing inside a stop takes Tab; a click on a row does not move
   keyboard focus to the list. The focus ring is the placeholder (DQ-83).
10. **Accessibility.** The panel is a group named "Changes"; the scope group "Diff scope"; a file row
    is named "Modified, <path>"; a diff line starts with its kind ("Added: …"). A state sentence is
    announced when it replaces the list. Rows not in view are not in the accessible tree, and text
    cannot be selected across rows: the virtual list's recorded gaps.
11. **Fidelity (X2d-C6 as changed by X2d-R6, X2d-C7, X2d-C10).** Geometry at 1440 by 900 in three
    themes with the panel open: 33 of 34 boxes within 1 px. The one outside is `span:Needs you`,
    which is slice 2c's and still with the designer. As first built it was 31 of 34, with the scope
    group and "This round" listed in `tests/fidelity/known-design-defects.tsv`; the review read
    that as widening the 1 px tolerance (R4), and the two lines are gone. The gap between the two
    scope buttons is now 1 px (`Metrics.DiffPanel.ScopeGap`), where the markup says 2 and the
    reference's boxes say 1.5: the only whole-pixel layout within 1 px of all three boxes (DQ-79
    stands: 1.5 or 2?). The Diff button is judged on height only, because
    "Ctrl D" is wider than the frame's key cap. The minimum window is judged against the rule of
    point 3 written as boxes, since no frame draws 960 by 640; every edge of the scope group's
    three boxes is judged there too. `VirtualList` gained what a list read
    from its top needs.
12. **Seen and left (X2d-I10).** With a real thread's title and branch, the header's chip is drawn
    under Diff, Events and Delete at 1440 wide, and at the minimum window the header overlaps and
    the composer's last chip runs under Send. What gives way is the designer's (DQ-80, DQ-81).

## Rationale

The frame is one state of a panel that has many, and two acceptance criteria are about the others,
so the undrawn states had to be built before a designer could draw them. Each is kept to plain
secondary text, with its sentence in one file, so that an answer changes copy and not structure.
Leaving the Commit bar out, rather than drawing it disabled, keeps the app from showing controls
and a sentence that are not true yet, and the three-part split means slice 5 adds to the panel
instead of rebuilding it. One stop per group keeps Tab short in a panel that can hold 2,000 rows.

## Consequences

- **Positive:** AC-3, AC-7 and AC-9 hold in the UI as read in feature 0005 section 14; the real
  head showed a real thread's changes, the scope switch and the keys (14.1 check 9, 16 of 16); the
  keyboard and accessible-tree checks passed in the isolated session (58 of 58 over six scenarios).
- **Negative / trade-offs:** copy, the D mark, the eight-row cap, the narrowing rule, the tab width,
  the scope gap, the path cut in its middle and the focus ring are all placeholders; hover and pressed looks are the existing placeholders
  and were not looked at; with the panel closed a failed recording is not visible to a sighted
  user; Ctrl+D will mean end of input in the terminal drawer (DQ-76); diff rows are 20 or 21 px
  tall in place of 20.4.
- **Risks:** none raised. Not verified: a screen reader itself (the tree it reads was checked); the
  overlay and pixel diff of 0015, which are not built; the Windows and Mac Catalyst head, which has
  never been built and where nothing makes a keyboard stop. Review: when DQ-65 to DQ-85 are
  answered, and again when slice 5 adds the Commit bar.

## Related Decisions

- [0015](0015-design-fidelity.md), [0033](0033-the-diff-and-its-bounds.md),
  [0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md),
  [0032](0032-how-a-snapshot-is-made-and-when.md), [0003](0003-native-maui-xaml-renderer.md),
  [0017](0017-performance-budgets.md), [0012](0012-git-snapshots-and-publish.md)
