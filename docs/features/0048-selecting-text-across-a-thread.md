# 0048 — Selecting and copying text across a thread

**Date:** 2026-12-27
**Status:** Planned. Built after round A of feature 0047 and its tool rows, as both change the same rows. Infosec reads the plan first.
**Asked for by the owner** (Gareth Hughes, 2026-12-27, to the designer): "ideally all text should be highlightable but currently only one row at a time"
**Specification:** [DELTA-2026-12-27-text-selection](../design/DELTA-2026-12-27-text-selection.md) and its answer sheet `docs/design/TextSelection.dc.html`. It replaces feature 0041's known limit that one cell or one block is selected at a time.

## Parts

1. The selection in the thread's content, across replies and calls: pointer, keys, Ctrl+C, Ctrl+A, the look.
2. The menu: Copy, Copy as Markdown, Copy command, Copy output, Copy reply, Select all.
3. Cards, dividers and headers; then the Changes panel, a file, a stage's detail and dialogs, each with a selection of its own.

Each part is built, reviewed and merged by itself.

## Criteria

- **AC-1.** A thread has one selection. Its two ends are places in the content (the item, its part, the letter), never in a view. It runs in reading order through what the delta calls text, and passes over what it names.
- **AC-2.** The pointer and keys do what the delta's table says. A press within 8 px opens a row or asks about a link as today; a longer one selects, and opens nothing.
- **AC-3.** Copy is made from the content, so rows without a view are in it: nothing missing, nothing twice, in the delta's plain form, or as Markdown.
- **AC-4.** What is drawn is what is copied: a hidden character as its code. Copy command gives the whole command, with codes, also when its row cuts it.
- **AC-5.** The selection stays while the thread grows, a row opens, or rows leave the view and return. If the selected text itself changes, the selection goes, and never moves to other text.
- **AC-6.** Selecting on a card isn't reading it: it doesn't count as seen, answers nothing, moves no focus to a button, and starts no wait. The rules of features 0046 and 0047 on what must be seen before Allow stand.
- **AC-7.** A selection never runs from the thread into a panel, the terminal or a dialog, or back. The terminal keeps the rules of features 0044 and 0045.
- **AC-8.** The clipboard is written only on the user's own copy, and Linux's primary selection only by the user's own selecting, never by Saffron or an agent. Nothing selected or copied is logged or stored.
- **AC-9.** The delta's "To check" list passes, with Ctrl+A in a thread of 5,000 items measured. Nothing but view-state deltas runs on the UI thread.
- **AC-10.** The look: `accent` at 28% behind the text only, and one ink, `title-ink` (DQ-343). A screen reader hears how much is selected, and "Copied".

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | A selection is two places in memory, gone with the screen |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | Text goes to the clipboard, or on Linux to the primary selection, only by the user's own act, as it can today for one row |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Nothing is kept |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | No call is added |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** No PIA: it lets the user copy more at once of what Saffron already shows them.
