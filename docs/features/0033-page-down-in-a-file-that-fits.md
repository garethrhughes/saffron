# 0033 — Page Down in a file that fits leaves it as it was

**Date:** 2026-12-17
**Status:** Implemented (2026-12-17)
**Source:** The owner's live default run, 2026-12-17, S4c-D2 (`workflows/s4c-file-view.png` against `s4c-file-view-paged.png`):
in the file view, Page Down on a report that fits the view blanked its first row and moved nothing.
**Related proposal:** none (a bug fix in an existing control; no design impact, no new dependency, no security surface).
**Builds on:** feature 0018 stream D (returned paths open read-only in the file view; its re-review item 10, Page Down).

## Summary

Paging keys in the file view must scroll a file longer than the view and do nothing to one that fits. Today, on a file that
fits, Page Down releases the first row's view while it is still on screen, so the row goes blank.

## Background / Motivation

The triage of the live run found likely causes in `src/Saffron.UI/Controls` (not yet proven by a test):
- `VirtualList.Realise` raises `RowMeasured` before `_layout.SetHeight`, so `DialogHost.FitFileText` sizes the list from an
  extent that still holds the estimate for the row just measured, leaving a scroll range of a pixel or so.
- `HandleKey` pages with `Height` (insets included) against `BottomOffset`, while `Refresh` and `UserScrolledTo` use
  `Viewport`; on a list that fits, `StickToBottom` can be set on a list that does not follow its tail, and `Refresh` takes
  its range from the layout rather than the `ScrollY` the platform reached.
- `ReleaseOutside` then lets row 0 go while it is on screen; GTK clamps the scroll, so nothing moves and the row is blank.

## Scope

**In:** `VirtualList` paging and realisation, `DialogHost`'s file-view sizing; tests.
**Out:** the file view's look; the transcript's list (it follows its tail; keep its behaviour, with a test).

## Acceptance Criteria

- **AC-1** A `VirtualList` with `FollowsTail = false` whose rows fit: Page Down, Page Up, End, Home, Line Down and Line Up
  leave `ScrollY` at 0, every row realised, and `StickToBottom` false.
- **AC-2** A list whose platform scroll is clamped (the host reports the old `ScrollY`) keeps every row in
  `[ScrollY, ScrollY + Viewport]` realised after any paging key.
- **AC-3** In the file view, once every row is measured, the list's height request equals its measured extent (capped as
  today).
- **AC-4** A file longer than the view still pages by the view's height and shows new rows (the existing tests pass; one
  more for Page Down then Page Up returning to the top).
- **AC-5** The transcript's list (`FollowsTail = true`) still sticks to its bottom as before (existing tests pass).

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | It changes scrolling in a list on screen |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The file was already in the user's own window |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Nothing is kept |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | No network call |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It concerns scrolling only |

**Result:** No PIA: a scrolling fix on the user's own screen, nothing stored or sent.

## Open Questions

None.

## Decisions

None yet.

## As built

**What the tests showed.** Each lead in Background was given a red test before any code changed.

| Lead | Real? | Test |
|---|---|---|
| `Realise` raises `RowMeasured` before `SetHeight`, so `FitFileText` reads an extent that still holds the last row's estimate | **Yes.** Ten 22 px lines against the 21.25 estimate gave a height request of 247.25 for an extent of 248: a 0.75 px scroll range in a file that fits | `FileViewTests.Once_every_line_is_measured_the_text_is_as_tall_as_its_lines` |
| `HandleKey` pages with `Height` against `BottomOffset(Height)`, mixing the scroll view's space (insets in) with the rows' space | **Yes**, on a file longer than the view: Page Up and Home stopped at 12 px (the top inset), not 0; End stopped 28 px (both insets) short of the end; Page Down paged by the whole height, passing over the rows under the insets | `VirtualListPagingTests`: `Page_Down_then_Page_Up_returns_a_long_list_to_its_top`, `Home_returns_a_long_list_to_its_top`, `End_shows_the_last_row_and_the_space_under_it`, `Page_Down_moves_a_long_list_by_the_height_its_rows_are_seen_through` |
| `StickToBottom` set on a list that does not follow its tail | **No.** `VirtualListLayout.StickToBottom` already reads false whenever `FollowsTail` is false; every key on a list that fits leaves it false | `A_key_never_sets_a_list_whose_rows_fit_to_stick_to_its_bottom` (green before the fix; kept as a guard) |
| `Refresh` takes its range from the layout (the anchor still to be scrolled to), not from the `ScrollY` the platform reached | **Yes**, when the platform clamps a scroll and reports nothing (GTK raises no change for a value it leaves as it was): the next refresh realised the rows at the target and let go the 11 to 14 rows still on screen after Home and End. A platform that reports its old offset was already handled | `A_key_the_platform_clamps_without_a_word_leaves_every_row_in_view_realised_when_the_list_next_refreshes` (red for Home and End); `A_key_the_platform_clamps_leaves_every_row_in_view_realised` (green before; a guard) |
| `ReleaseOutside` lets go an on-screen row | **Yes**, as the consequence of the lead above, not on its own | the same tests |

**What changed** (`src/Saffron.UI/Controls/VirtualList.cs` only; `DialogHost` is unchanged, it now reads the right extent):

- `Realise` sets the row's height in the layout, then raises `RowMeasured`.
- `HandleKey` computes the target in the scroll view's space against `BottomOffset(Viewport)`, which is `Extent - Height`, and pages
  by `Viewport`, the height the rows are seen through, so the row under the bottom edge comes to the top and none is passed over in
  the insets. Above the first row the anchor keeps how far into the top inset it is (`AnchorAtScroll`), so Home and Page Up reach 0.
- `Refresh` also realises the rows at the offset the platform last reported (`_reached`) while they lie outside the range it is
  scrolling to; they are kept, placed and searched for focus like the range's rows, and go once a scroll lands and the range is taken
  again from there.
- `IsRealised(int)` is new, for the tests.

**How each criterion is met** (`tests/Saffron.UI.Tests/VirtualListPagingTests.cs`; the stand-in platform moves the view as far as the
extent allows, reports the offset it had, or says nothing):

- **AC-1.** `A_key_leaves_a_list_whose_rows_fit_at_its_top`, `A_key_leaves_every_row_of_a_list_whose_rows_fit_realised` and
  `A_key_never_sets_a_list_whose_rows_fit_to_stick_to_its_bottom`, each for all six keys. These were green before the fix with a list
  laid out at its extent: the live symptom needs the scroll range that AC-3's defect left, and AC-3's fix removes it.
- **AC-2.** The two clamped-platform theories above, all six keys, on a 100-line list paged twice first.
- **AC-3.** `FileViewTests.Once_every_line_is_measured_the_text_is_as_tall_as_its_lines`, through the real `DialogHost`.
- **AC-4.** `Page_Down_moves_a_long_list_by_the_height_its_rows_are_seen_through`, `Page_Down_shows_the_rows_under_the_view`,
  `Page_Down_then_Page_Up_returns_a_long_list_to_its_top`, `Home_returns_a_long_list_to_its_top`,
  `End_shows_the_last_row_and_the_space_under_it`; the existing `FileViewTests` scroll-key tests pass. "The view's height" is read as
  the height the rows are seen through (`Viewport`), not the list's whole height: paging by the whole height skipped 28 px of rows.
- **AC-5.** `A_list_that_follows_its_tail_still_follows_rows_added_after_End`, and every existing transcript test
  (`CardIntoViewTests`, `VirtualListPlaceTests`, `VirtualListLayoutTests`) passes unchanged.

**Left as it is.** End on a long file whose rows below the view are still estimates lands where the estimates put the end; the rows
it then measures can leave the end a few pixels under the fold until End is pressed again (a list read from its top does not follow
its end). Not in this brief's criteria. `BringIntoView` keeps its own arithmetic; no file view key uses it.

**Not proven live.** The tests stand in for GTK; the owner's S4c-D2 check in `scripts/fidelity/check-live.sh` is the proof on the
platform.
