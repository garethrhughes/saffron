# 0027 — A card that waits for you comes into view

**Date:** 2026-12-15
**Status:** Built (2026-12-15), bug fix
**Source:** Gareth Hughes, 2026-12-15: "I have to manually scroll the window to see the prompt when Saffron is waiting
for me". The behaviour below was decided on record ([ADR 0042](../decisions/0042-what-comes-to-the-owner.md)): it
changes no settled decision and sends nothing off the machine.
**Builds on:** feature 0001 (the virtual panel, section 6.3), feature 0003 (the approval card, D-19), feature 0016 (the
sign-off and rounds cards), ADR 0056 (tests wait on definite signals).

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
  alone.
- **The GTK correction**: `Saffron.Platform.Linux/Corrections/ScrollIsClampedBeforeTheExtentArrives.cs`. After the
  backend's `RequestScrollTo`, the correction remembers a scroll that landed short. When the adjustment's extent changes, it
  finishes that scroll, unless the user moved up first. The decision is `ShortScroll`, tested in `ShortScrollTests`.
  Delete the correction when the backend applies a scroll after the content's allocation.
- **Focus**: unchanged. A card never takes focus by itself (feature 0003, D-19), and the reveal moves only the scroll, so a
  user typing in the composer keeps the caret. Tab reaches the card's buttons in the order they are drawn, as before.

## Checks

- `tests/Saffron.UI.Tests/CardIntoViewTests.cs`: the thread's rows drive a real `VirtualList`. The approval, sign-off and
  rounds cards come into view after a scroll up. An ordinary row does not move the view. The same request is not revealed
  twice, and the next request is. A thread opened while it waits shows its card.
- `tests/Saffron.Platform.Linux.Tests/ShortScrollTests.cs`: the correction's decision. Each test was seen failing with
  its rule broken.
- Geometry guards `CardAfterScroll` and `CardAfterScrollMinimum` in `scripts/fidelity/check-geometry.sh`, on the
  `card-after-scroll` fixture. The head scrolls a 40-message working thread to its top with Home, then publishes the
  waiting call, its approval card and Needs you. The card's diamond, reason and three buttons must sit at the bottom of the
  transcript (references in `tests/fidelity/CardAfterScroll*.reference.json`). Before the GTK correction, the buttons were
  at y 996 under a transcript that ends at 789.

## Not done

- A failure card does not reveal itself: its thread is Failed, not waiting on an answer. Nobody reported it.
