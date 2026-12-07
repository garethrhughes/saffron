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

1. **Renames are detected** (DQ-65). The list is `diff-tree --raw -M -l100`; a rename is one entry with both paths
   (`ChangeKind.Renamed`, `ChangedFile.OldPath`) and its patch is the two blobs' (`GitCommands.RenamePatch`). Git compares
   each deleted file with each added one only while those pairs number at most the limit's square, 10,000 (and one side
   has at most 100); past that it pairs only exact renames, and the rest are a D and an A, as before. A list whose search
   still runs past the diff's 10 s is listed again with `--no-renames`, and that pair of snapshots keeps that form. A pure
   rename opens as `RenamedOnly`.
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
- A `description` may be 1,024 characters for agents and skills, and the import cuts at 1,024 (was 500), to match the
  Agent Skills standard (changed 2026-12-07, after the owner's long `SKILL.md` was refused).
- Not built, and asked of the designer: DQ-77's composer line (a start does not wait for the baseline), the count in
  "Too many files changed to list" (the engine stops reading before it knows one).
- Fixed after the infosec review of 2026-12-07 (PASS WITH COMMENTS): the rename search is bounded at 10,000 pairs and
  falls back to `--no-renames` on a timeout (M-1; this record said "past 1,000 candidates", but `-l1000` let a million
  pairs through); a patch is refused when it holds another file's section, and a rename's patch diffs the two blobs (L-1);
  a link whose target is not one line drawn exactly as it is (more than one line, a carriage return, a hidden character,
  a tab, a cut) opens as its lines, with their tags (L-3); the returned block's names and values are cleaned in Core by
  `HiddenCharacters.Replace`, and `one_of` still matches the raw value (L-4); the import preview's folder, names and
  details are cleaned the same way before they enter the contract, and the dialog cuts by code point (L-5); the editor's
  changed lines are compared as line ids, worked out once typing pauses, off the UI thread (L-2).

## Third round (DELTA-2026-12-07-design-answers-3.md)

- DQ-95: `ChangesOptions.MostListedFiles` (20,000) is the wording's threshold, applied after the list is read: a list
  of more files is shown as too many to list, and `ChangesSnapshot.MostListed` carries that number for the sentence.
  It does not bound the read; the read is bounded by git's 32 MiB output cap, and a listing past that cap carries 0
  and keeps "Too many files changed to list." (infosec review of the third round, I-1).
- DQ-105: `IProviderSettings.WithdrawGitAsync` ("Stop using it") clears the `git.consent` setting and resolves git with
  no say-so, so an older git chosen by you asks again (ADR 0045); a git nobody chose is answered as it is. Check again,
  Use this git anyway and Stop using it take one gate in `ProviderSettingsService` across the setting and the resolve;
  inside it Allow goes ahead only while the same git (path, version, digest) still asks, and Stop using it only while
  it is still chosen anyway; `GitRuntime` keeps only the latest-started resolve (infosec review, L-1).
- DQ-91, a deviation (infosec review of the third round, M-1): the panel over the thread would hide the right of a
  waiting approval card while Allow once and Always allow stay live. So while a request waits in the shown thread,
  the panel over the thread closes and the screen reader is told "Changes closed so you can see the request" (or
  "Events ..."); opening it over the thread while the request waits closes it again with the same sentence (the
  plainest of the two choices: a window under 1180 has no room to dock it). It never reopens by itself. "Clicking the
  thread doesn't close it" is unchanged: only a waiting request closes it, and the docked panel is left open.
- DQ-92 (infosec review, L-3): the location chip's tooltip, drawn, is at most 360 wide and wraps (design question:
  the designer's maximum width); the base branch and folder in it are cleaned of hidden characters in Core.
- DQ-104's JSON view (infosec review, I-2) shows at most 64 KiB of characters, then "And N more characters."
