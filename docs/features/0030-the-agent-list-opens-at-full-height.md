# 0030 — The agent list opens at full height

**Date:** 2026-12-15
**Status:** Implemented
**Source:** Issue report, installed 0.1.0+202612060423 (2026-12-06): opening the agent chip on a new thread's composer
sometimes shows the list as a strip about 55 px tall. Only the end of the "assistant" row's second line ("every tool.")
and the "EVERY PROJECT" section label show, the agents below are out of view, and a scroll handle sits at the right. At
other times it opens at full height.
**Related proposal:** none (a bug fix in an existing control; no design impact, no new dependency, no security surface).
**Builds on:** feature 0007 (slice 3a, section 5 the agent chip, section 8 "the chip list has no frame").

## Summary

`Popover.ApplyScrollHeight` (`src/Saffron.UI/Controls/Popover.xaml.cs`) gives the rows' scroll view the rows' measured
height, capped at 360 px (less the filter block when there is a filter). It runs when the list is set, when the filter or
width changes, when `Shown` changes (through `Dispatcher.Dispatch`) and when `Rows.SizeChanged` fires. The agent list is
filled after an async read (`NewThreadViewModel.ToggleAgentMenuAsync`), and its rows have a wrapping second line (the
description). A measure taken before the rows are realised, or at the fallback width (`Rows.Width` not yet above 0), can
come back short; once the height is fixed small, nothing measures again unless `Rows` changes size, and `Rows` is
already inside a scroll view that is too short. This feature makes the list measure again once it is laid out, so the
agent chip's list always opens at the height of its rows (up to 360 px), and adds the test and geometry check the report
asks for.

The cause is **likely, not confirmed**: the first step is a failing test that reproduces the short strip, which confirms
or corrects it.

## Background / Motivation

- The project and base lists fill synchronously with mostly one-line rows and have not shown the fault. The agent list
  fills after an async read and wraps descriptions, so it is the one that does.
- Feature 0007 section 8 records that the chip list has no design frame; its height is therefore not covered by the
  geometry guards, and nothing caught this.
- The list sits over the composer's input, above the chips: a strip hides every agent, so the user cannot pick one without
  scrolling inside 55 px.

## Scope

**In**

- `Popover` re-measures its rows and sets the scroll view's height again after the rows have a size: when the rows or the
  popover first get a width, when the rows' content changes while the popover is open, and when the popover opens.
- A unit test of the popover's scroll height for a list filled after it is shown, with wrapping rows, and for a list whose
  first measure happens before the width is known.
- A geometry check (`scripts/fidelity/check-geometry.sh`) of the agent list's open height on the new-thread composer at
  1440×900 and at the minimum window size, judged by rule (the list shows all its rows up to 360 px; it is not a strip),
  as there is no frame to compare with.

**Out**

- Any change to the project, base or workflow lists beyond what the shared control fix gives them.
- A design frame for the chip list (feature 0007 section 8; a designer matter).
- The row design, the 360 px cap, the position of the list over the composer.

## Acceptance Criteria

1. **AC-1.** Given a popover whose list is empty when it opens and is then filled with rows (some with a wrapping second
   line), when the rows have been laid out, then the scroll view's height equals the rows' height, or 360 px (less the
   filter block when the list shows a filter) if the rows are taller.
2. **AC-2.** Given a popover whose first measure is taken before the rows have a width (the fallback width is used), when
   the rows then get their real width and a different height, then the scroll view's height is set again to the new
   measure.
3. **AC-3.** Given an open popover whose rows' content changes (a row is added, removed or its text changes), when the
   change has been laid out, then the scroll view's height follows it.
4. **AC-4.** Given an agent chip list with the "assistant" row, a project agent and an every-project agent, each with a
   wrapping description, when the chip is opened on the new-thread composer, then the list is taller than 55 px, no row
   is under the scroll view's fold unless the list is at its 360 px cap, and the "assistant" row's first line is visible.
5. **AC-5.** Given the agent chip opened in the real GTK window at 1440×900 and at the minimum window size, when the
   geometry check runs, then the list's box is no shorter than its rows' total height (up to 360 px) and no scroll handle
   shows below that cap. The check fails on a list the height of a strip.
6. **AC-6.** Given a list that fits within 360 px, when it is shown and laid out, then no re-measure changes its height
   again afterwards, and the popover raises no further height change on later layout passes (no resize loop).
7. **AC-7.** Given the project list, base list and workflow list (`WorkflowRows`), when each opens, then its height is as
   before this change (the existing popover and geometry tests pass unchanged).
8. **AC-8.** Given a list taller than 360 px, when it opens, then the scroll view is capped at 360 px (less the filter
   block) and scrolls, as before.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | It changes only the height of a list on screen |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The list was already in the user's own window |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Nothing is kept |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | No network call |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It concerns layout only |

**Result:** No PIA: a layout fix on the user's own screen, nothing stored or sent.

## Open Questions

None for the owner. It changes no settled decision, sends nothing off the machine, and the visible behaviour is the one
the report asks for (the list opens at full height).

## Decisions

Accepted on record ([ADR 0042](../decisions/0042-what-comes-to-the-owner.md)):

- **D-1.** The fix is in the shared `Popover`, not the agent chip alone. Option: patch `ToggleAgentMenuAsync` to delay
  opening. Rejected: it hides the race instead of removing it, and the workflow list shares the control.
- **D-2.** The geometry check judges the list by rule, not against a frame, as feature 0007 section 8 says none exists.
  If the designer later draws the chip list, the reference replaces the rule.
- **D-3.** No proposal: no design impact, no new dependency, no security surface. Tests wait on definite signals
  (ADR 0056), never on time.

## Notes

- **Cause confirmed.** `tests/Saffron.UI.Tests/PopoverHeightTests.cs` lays a real `Popover` out with stand-in handlers
  (`LaidOut`, `ManualDispatch`). With the old fallback, a wrapping list measured before any layout was measured at the
  surface's widest width (`Metrics.Popover.MaxWidth`) instead of the list's own, so its wrapping rows came back short:
  `Rows_measured_before_any_layout_wrap_at_the_width_of_the_list` fails on it and passes on the fix. The measure now
  uses the list's width (`RowsWidthBeforeLayout`), and runs again on open, on rows added or removed, and when the
  scroll view gets its size (one queued measure for a burst of rows).
- **AC-4 is covered in-process only.** `AgentChipHeightTests` opens the chip through its command and async read and checks
  the list is taller than a 55 px strip and as tall as its rows (up to 360 px), against the stand-in layout, whose label
  wrapping is a fixed character width, not GTK's. It does not assert that the "assistant" row's first line is visible.
- **AC-5 is covered by the `AgentMenu` and `AgentMenuMinimum` frames** of `scripts/fidelity/check-geometry.sh` (fixture
  `agent-menu`, expectations `tests/fidelity/AgentMenu*.feature0030.json`, references measured at the fix). The real GTK
  window opens the chip through the fixture's read; the check compares the rows' box (`div:popover-rows`, an id added to
  the popover's scroll view) and each row's width and height, at 1440×900 and 960×640, in all three themes. It passes at
  the fix, and fails when the scroll view is forced to 55 px (`div:popover-rows` 55 against 296). It was not run
  against the old code: the race is intermittent, so a pass here does not prove the old code would have failed it. The
  960×640 frame does not sample colours (one sample read 2 off in the one run, not understood, not the list's).

- Code: `Popover.ApplyScrollHeight`, `OnShownChanged`, the constructor's `Rows.SizeChanged` hook;
  `Popover.xaml` lines 181 to 185 (`Scroll`, `Rows`); `NewThreadViewModel.ToggleAgentMenuAsync`.
- Existing tests: `tests/Saffron.UI.Tests/PopoverTests.cs`, `AgentChipTests.cs`, `WorkflowRowsFixtureTests.cs`.
- Likely hazard: the Linux backend's scroll view asks for almost no height of its own (the comment on
  `ApplyScrollHeight`), so a too-small `HeightRequest` is never corrected by the layout.
