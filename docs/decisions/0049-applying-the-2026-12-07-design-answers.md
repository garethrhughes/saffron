# 0049 — Applying the 2026-12-07 design answers: what changes outside the UI

**Date:** 2026-12-07
**Status:** Accepted on record (ADR 0042). Nothing here is a security exception, a change to a settled decision or
data leaving the machine.
**Amends:** feature 0005 (O-10 rename detection is now on; O-11 now also draws a line in the thread; D-15's
`--no-renames`), feature 0008 (the returned block is no longer a placeholder, DQ-86), features 0009 and 0010 (the import
dialog and Save's place are no longer placeholders, DQ-87, DQ-88), ADR 0045 (git's two new refusals).
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md). No new data class. The agent's returned JSON was already
stored in the thread's events; it is now also shown raw, read-only, in the transcript. Nothing new is logged.
**Proposal:** none. [DELTA-2026-12-07-design-answers.md](../design/DELTA-2026-12-07-design-answers.md) and its
[build plan](../design/DELTA-2026-12-07-build-plan.md).

## Context

Most of the designer's 2026-12-07 answers change only the UI. These are the ones the engine had to know or do
something new for, so the earlier records they amend stay true.

## Decision

1. **Renames are detected** (DQ-65). The list is `diff-tree --raw -M -l1000`; a rename is one entry with both paths
   (`ChangeKind.Renamed`, `ChangedFile.OldPath`) and its patch names both (`GitCommands.RenamePatch`). Past 1,000
   candidates git stops looking and a rename is a D and an A, as before. A pure rename opens as `RenamedOnly`.
2. **The diff carries more.** Each hunk its first old and new line (DQ-69); tabs are 4 columns and each hidden or
   direction-changing character its code point (`DiffLine.Hidden`, DQ-74); a symbolic link opens as `Link` with its
   target, read from the store and never followed (DQ-68); a list says which round it ends at (`ChangesSnapshot.Round`,
   DQ-82).
3. **A turn whose changes weren't recorded is a transcript item** (DQ-75, `ChangesNotRecordedItem`), made from the
   failed `after_turn` snapshot event, live and on reload.
4. **The returned block** (DQ-86): fields come in declaration order with absent ones marked; a `one_of` value's meaning
   comes from a fixed table (approved, done, passed; changes_requested, failed; needs_info, needs_input, needs_you);
   the reply's JSON is sent with the item, cut at 400 lines. `AskedAgainItem` has its time. A second miss's
   `FailureCard` names the agent, so the card can open it.
5. **Git's refusals** gain `GitState.Script` and `GitState.NoVersion`. Use this git anyway still applies only to an
   older or unknown version (ADR 0045).
6. **Agent files and import**: a refused save names its line (`DefinitionNotSaved.Line`); the import preview reports
   flagged lines per file (`ImportNoticeKind.ConflictingLines`) and the shared skill.
7. **Two derived colour roles**: `warn-tag` (warn at 16%) and `term-bg-clear` (term-bg at 0%).

## Consequences

- The contracts change; all changes are additive but the `DiffButton*` names, which are now `ChangesButton*`.
- Not built, and asked of the designer: DQ-77's composer line (a start does not wait for the baseline), the count in
  "Too many files changed to list" (the engine stops reading before it knows one).
