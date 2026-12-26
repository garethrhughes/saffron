# 0027 — A card that waits for you comes into view

**Date:** 2026-12-15
**Status:** Built (2026-12-15), bug fix
**Source:** Gareth Hughes, 2026-12-15: "I have to manually scroll the window to see the prompt when Saffron is waiting
for me". The behaviour below was decided on record ([ADR 0042](../decisions/0042-what-comes-to-the-owner.md)): it
changes no settled decision and sends nothing off the machine.
**Builds on:** feature 0001 (the virtual panel, section 6.3), feature 0003 (the approval card, D-19), feature 0016 (the
sign-off and rounds cards), ADR 0056 (tests wait on definite signals).
**Round 2 (2026-12-15):** the reviewer passed round 1 with comments and infosec approved it with comments; their items
are fixed below.
**Round 3 (2026-12-15):** the reviewer blocked on focus from a click holding a card back, and infosec raised the stale
keyboard flag (L-4); both are fixed below, with the reviewer's minors.

## Acceptance criteria

1. **AC-1.** An approval, sign-off or rounds card that arrives while the user has scrolled up comes wholly into view,
   aligned to the bottom of the transcript.
2. **AC-2.** This happens once per request. The same request shown again (its "more waiting" count changed, say) does not
   pull back a reader who scrolled away. An approval and a question with the same request number are each revealed.
3. **AC-3.** An ordinary row follows only a list that is already at the bottom.
4. **AC-4.** A thread opened while it waits shows its card.
5. **AC-5.** In the real GTK window, the card's buttons sit inside the transcript after a scroll up, at 1440×900 and at the
   minimum window size (the `CardAfterScroll` geometry guards).
6. **AC-6.** The GTK correction applies only to the transcript: a `VirtualList` that follows its end and is marked
   `FinishesClampedScrolls`. Any other scroll view is left alone.
7. **AC-7.** A scroll that landed short is finished at the next change of extent, and only that one. A move up made
   before then, in any size of step (including steps under half a pixel), cancels it.
8. **AC-8.** Focus does not move to the card (D-19; one exception since [feature 0044](0044-slice-7a-the-drawer-and-command-tabs.md), AC-3: "Waiting for you" pressed by key), and the card is not held back by it. A transcript row that holds
   keyboard focus (a button or a keyboard stop in it, from the keyboard or a click) is kept shown, bound and placed where
   its row is while the card scrolls the view away from it, so the focus stays on that row. Once focus leaves it, the
   list's next change lets it go.
9. **AC-9.** A card's buttons ignore a pointer press for 400 ms after the card is first painted for its request (as first
   built: bound; feature 0041, D-37), and again whenever a reveal brings it into view. A "more waiting" update or a rebuild of the same request does not start the
   400 ms again. A focused button activated with Space or Enter answered at once until slice 7a; since [feature 0044](0044-slice-7a-the-drawer-and-command-tabs.md), AC-3, keys and assistive technologies wait the same 400 ms; a pointer click after a stray activate is
   still a pointer click. The 400 ms is measured on a monotonic clock.
10. **AC-10.** A list given other rows is not moved by a card in the rows it showed before.

**Accepted on record (ADR 0042), reversible:** a card pulls a reader who scrolled up back once per request. The owner was
told this and did not object.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | It changes only where the transcript scrolls to; nothing is stored or logged |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The card was already in the user's own window |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Nothing is kept |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | No network call |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It concerns scrolling only |

**Result:** No PIA: a scroll position on the user's own screen, nothing stored or sent.

## The cause: two of them

1. **GTK clamps the scroll before it has the new extent (the main cause).** The transcript asks to scroll to its new
   bottom after a batch, then again when its canvas has its new size. Both requests run once MAUI has laid the canvas out
   but before GTK has allocated it. So the scrolled window's adjustment still has the old `upper`, and GTK clamps the scroll
   to the old bottom. The backend never asks again. While rows keep streaming, a later batch scrolls the rest of the way.
   A card is the last change before the thread waits, so the view stopped one change short, with the card under the fold.
   A trace of the `card-after-scroll` scenario shows it: the scroll asked for 2212.5, landed at 1943 (the old bottom), and
   the second request was clamped to 1943 again. This only shows in the real GTK layout, which is candidate (b) of the bug
   report. It also happens when the user never scrolled.
2. **Nothing brought a card into view once the user had scrolled up (candidate (c)).** The list follows its end only while
   `StickToBottom` is set, and a scroll up clears it. A card is an ordinary row there.
   `CardIntoViewTests` failed on this (no scroll asked for) before the fix.

Candidates (a) and (d) were ruled out. Streaming 5,000 rows on `long-thread` ends with `stickToBottom` and `atBottom`
true. A card that replaces another, at the bottom, follows like any other row.

## What changed

- **The list**: `IVirtualListSource.EndRevealed`, through `VirtualRows.RevealEnd()`. The list goes to its end, which puts
  the last row wholly in view at the bottom, and follows the end again. Ordinary rows keep today's rule: they follow only a
  list that is already at the bottom.
- **The thread**: `ThreadViewModel` reveals the end when an approval, sign-off or rounds card is added for a request it
  has not revealed yet. That includes the snapshot a thread opens with. The same request shown again, for example when the
  "more waiting" count changes, does not pull back a user who scrolled up to read. A scroll up after the reveal is left
  alone. The memo is kept per kind of card (approval, question).
- **The GTK correction**: `Saffron.Platform.Linux/Corrections/ScrollIsClampedBeforeTheExtentArrives.cs`. After the
  backend's `RequestScrollTo`, the correction remembers a scroll that landed short. When the adjustment's extent changes, it
  finishes that scroll, unless the user moved up first. The decision is `ShortScroll`, tested in `ShortScrollTests`.
  Delete the correction when the backend applies a scroll after the content's allocation.
  - *Scope (round 2, infosec L-2):* the head passes `VirtualList.FinishesShortScrolls`, and the correction returns early for
    any view it does not accept. Only a `VirtualList` with `FollowsTail` and `FinishesClampedScrolls` is accepted, and only
    the transcript in `ThreadView.xaml` sets the mark.
  - *One shot (round 2, infosec L-2):* a scroll still owed is dropped at the first change of extent after the request,
    whether or not that change reached it. So a resize much later cannot jump the view. This was chosen over "drop only
    after a change that grew the extent", because the geometry guards still pass with it.
  - *A move up (round 2, reviewer item 3):* any fall of more than 0.5 px below the highest value since the request cancels
    it. A slow or kinetic move up in steps under half a pixel adds up and is seen.
- **Focus (round 2, reviewer item 6; rounds 3 and 4)**: a card never takes focus by itself (feature 0003, D-19). Scrolling
  a focused row away would let the list release it (hide it and reuse its view), and GTK drops the focus of a hidden widget.
  Round 2 skipped the reveal then. Round 3 deferred it, which both reviewers blocked: a bare flag fired on any focus
  event, after the card was answered, after a reset, and when tabbing from row to row. **Round 4 pins instead**, and the
  deferral is deleted.
  - The reveal always runs.
  - `VirtualList.FocusedRow` finds the realised row whose view holds `ContentButton.KeyboardFocused` or `KeyboardStop.Focused`.
    `ReleaseOutside` keeps it, and the canvas places it where its row is even outside the view's range, so rows inserted
    above move it with them.
  - When focus leaves it, the list's next change releases it.
  - Focus from a click is kept the same way, so the focus-visible distinction and its plumbing from round 3 are gone.
  - Focus events never scroll anything.
  - Round 5 (reviewer Major): the kept row's index is tracked through inserts and removals (no scan of the rows). A kept
    row that leaves the rows is let go at once: a card answered or rebuilt for "more waiting" after a click focused its
    button left its view drawn, bound to the dead row, under new rows, or two card views on top of each other. GTK then
    moves the focus on, as before round 4. When the card is rebuilt for the same request, focus is not moved to the new
    card's matching button; a keyboard user on the card loses it then, as before round 4.
- **Since feature 0044** a card's wait starts again when a button comes into view or moves on the screen by anything but the user's own scroll, not when the list follows its end and the card stays where it was. A card that came while the thread was hidden, itself or with the whole workspace, is measured when it is shown again. Nothing that allows answers until all it asks about has been shown, and the panel over the thread closes for the question about a project's commands too.
- **The pointer guard (round 2, infosec L-1)**: `CardPointerGuard`. A card's buttons ignore a pointer press for 400 ms
  after the card's view is first bound for its request (since feature 0041's D-37: first painted, by the frame clock). Round 3: a rebind, or a "more waiting" update of the same request
  (a new row that keeps the old row's guard), does not start it again. Round 4 (infosec R3-1, R3-2): a reveal restarts
  it (`Restart`), and it measures with `TimeProvider.GetTimestamp` and `GetElapsedTime`, so a system clock set back cannot
  hold presses back. With no deferral, a reveal always comes with a new row whose guard starts at its first bind, so the
  thread's two `Restart` calls are defensive: equivalent mutants, not tested behaviour. `CardPointerGuardTests` tests
  `Restart` itself. Why 400 ms: the reveal lands within a frame or
  two, but a click already on its way when the card moved arrives up to a reaction time later (about 250 ms), plus the
  press itself (about 100 ms). Reading a card and deciding takes well over a second, so a deliberate press is never held
  back. The keyboard was not guarded here; since [feature 0044](0044-slice-7a-the-drawer-and-command-tabs.md), AC-3, keys and assistive technologies wait the same 400 ms. GTK emits `activate` for Space, Enter and the accessible activate action before
  `clicked`, and `ContentButtonHandler` sends that click to `ContentButton.ActivateFromKeyboard`. Round 3 (infosec L-4):
  that decision is `ClickOrigin` (tested in `ClickOriginTests`). An activate counts for one click only. A pointer press,
  seen by a capture-phase `Gtk.GestureClick` that claims nothing, clears it, as do unrealize and `DisconnectHandler`. Only a focused button
  answers from the keys, and focus never jumps to a card (D-19), but for the exception in AC-8. The time comes from the thread's `TimeProvider`, and the
  tests move a manual clock.

## Checks

- `tests/Saffron.UI.Tests/CardIntoViewTests.cs` (AC-1 to AC-4, AC-8, AC-10): the thread's rows drive a real `VirtualList`.
  - The approval, sign-off and rounds cards come into view after a scroll up.
  - An ordinary row does not move the view.
  - The same request is not revealed twice, and the next request is. So are an approval and a question with the same number.
  - A thread opened while it waits shows its card.
  - With focus on a row (from the keyboard, a click, or a keyboard stop): the card comes into view, and the row is kept
    shown and bound with the focus on it. The kept row moves with its row when rows come in above. Once focus leaves, the
    next change lets it go. Moving focus from row to row scrolls nothing. Focus outside the transcript: a scroll.
  - A kept row that leaves the rows is let go, and a kept row moves with rows removed above it. The reviewer's probes: a
    focused card that is answered leaves no view behind, and a focused card rebuilt for "more waiting" is drawn once.
  - The pointer guard: kept when a sign-off card is rebuilt for the same request; a card a reset brings back takes no
    press at once.
  - After `Source` changes, the old rows' card does not scroll the list.
- `tests/Saffron.Platform.Linux.Tests/ShortScrollTests.cs` (AC-7): the correction's decision, including the reviewer's
  probe (200 steps of 0.4 px up, then the extent arrives: nothing). `ShortScrollGateTests` and
  `tests/Saffron.UI.Tests/ShortScrollMarkTests.cs` (AC-6): the gate, the mark, and that the transcript sets it.
- `tests/Saffron.UI.Tests/CardPointerGuardTests.cs` (AC-9): with a manual clock, at 399 ms and at 400 ms, after a rebind
  and after `Arm`, for the approval, sign-off and rounds cards; the keyboard path answered at once until feature 0044. `Restart`, and a
  system clock set back an hour while the monotonic clock moves on.
- **Mutants run in round 2.** Round 1 said each ShortScroll test was seen failing with its rule broken. That was not so:
  `A_scroll_once_finished_is_not_applied_again` passed with its own rule removed, because the move-up rule held it. That
  test is replaced. Each rule below was broken on its own, and each time a test failed:
  - no drop on a move up: 3 tests failed;
  - the last value used, not the highest: 2;
  - no one-shot: 2;
  - a newer request does not replace: 1;
  - the move-up drop and the one-shot broken together: 6.

  On the UI side:
  - one memo for both kinds: 1 test failed;
  - no focus skip: 1;
  - hidden rows counted as focus: 1;
  - the guard always accepts: 4;
  - no arm on rebind, approval: 1;
  - no arm on rebind, sign-off: 1;
  - question buttons left unguarded: 1;
  - the mark ignores `FollowsTail`: 1;
  - the keyboard sent through the guard: 1.

  The `ContentButtonHandler` split of `activate` and `clicked` is GTK-only. Its decision (`ClickOrigin`) has unit tests,
  but the wiring does not; a pointer click in the live app is the check still owed. Likewise, that the GTK mapper calls
  `Corrects` before acting is covered only by the `CardAfterScroll` geometry guards (an unmarked list would still land),
  not by a unit test (round 3, item 5).
- **Mutants run in round 5.** Each was broken on its own, and each time a test failed:
  - the kept row's index not moved on an insert: 1;
  - the index not moved on a removal above: 1;
  - a kept row not let go when its row is removed: 1;
  - a kept row kept after focus leaves: 1;
  - the removed span's end taken as inclusive (`<=`): 1, by a removal ending just before the kept row (reviewer Minor).

  Tracking focus inside the insert and removal handlers as well was tried and removed: its mutant survived, because the
  refresh that follows reads each row through the rows as they are.
- **Mutants run in round 4.** Each was broken on its own, and each time a test failed:
  - no pin: 4 tests failed;
  - a focused stop not pinned: 1;
  - a pin kept after focus leaves: 1;
  - a kept row not placed at its row: 1;
  - the question guard not kept on a rebuild: 1;
  - `Restart` doing nothing: 1;
  - the wall clock read in place of the timestamp: 1.

  Not killed: the thread not calling `Restart` on a reveal, an equivalent mutant (see the pointer guard, above).
- **Mutants run in round 3**, on the round 3 code; the deferral they covered is deleted in round 4. Each was broken on its
  own, and each time a test failed:
  - focus counted without focus-visible, button: 3 tests failed;
  - the same for a stop: 1;
  - a held-back reveal dropped: 3;
  - an owed reveal not cleared after it ran: 1;
  - an owed reveal kept across a change of rows: 1;
  - each reveal memo not reset on a reset: 1 each;
  - no event when focus stops being shown: 1;
  - no event when focus leaves: 1;
  - the guard not kept on an update: 1;
  - the guard re-armed for the same request: 3;
  - an unarmed guard accepting a press: 1;
  - `ClickOrigin`'s three clearing rules: 1 each.

  The reviewer's reset case (a reset whose snapshot still has the request) cannot fail through the memo, because a reset
  starts the layout again at the end. The test is built instead so the request returns after the reset, and only the memo
  decides.
- Geometry guards `CardAfterScroll` and `CardAfterScrollMinimum` in `scripts/fidelity/check-geometry.sh`, on the
  `card-after-scroll` fixture. The head scrolls a 40-message working thread to its top with Home, then publishes the
  waiting call, its approval card and Needs you. The card's diamond, reason and three buttons must sit at the bottom of the
  transcript (references in `tests/fidelity/CardAfterScroll*.reference.json`). Before the GTK correction, the buttons were
  at y 996 under a transcript that ends at 789. If Home does not reach the top before the card arrives, the head writes
  `home-missed` and check-geometry fails the frame (round 2, reviewer item 7). The marker found that round 1's wait never
  ended: it waited for 0, but Home lands at the transcript's top padding (20), since `VirtualList` restores row 0's anchor
  plus `TopInset`. The wait now uses `TopInset`, and a trace showed Home at 20 before the card arrived.
  Round 3: the guard failed twice in about 15 runs, by 3 to 4 px. The reply input's startup height race (issue #7, 26 px
  instead of 22) moved the transcript's bottom edge, and the card with it. The card's boxes are now judged from the reply
  input's top (`anchor`), which moves with that edge, and the transcript's h is not judged. Both failing dumps pass when
  compared again, and a dump with the card moved 200 px under the fold still fails 5 of 6 boxes.

## Not done

- A failure card does not reveal itself: its thread is Failed, not waiting on an answer. Nobody reported it.
