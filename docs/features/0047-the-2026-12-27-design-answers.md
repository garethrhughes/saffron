# 0047 — The design answers of 2026-12-27

**Date:** 2026-12-27
**Status:** In build. The answers come in rounds, one area at a time; each round is a part here, built, reviewed and merged by itself.
**Asked for by the owner** (Gareth Hughes, 2026-12-27): "Design answers are being dropped into the codebase, can you handle them as they come in"
**Specification:** each round's delta in `docs/design/`, and its frames. Where the two disagree, the frame wins, except where the delta says otherwise.

| Round | Delta | Questions | Status |
|---|---|---|---|
| A, connections | [DELTA-2026-12-27-connections-answers](../design/DELTA-2026-12-27-connections-answers.md) | DQ-289 to DQ-342, DQ-345 to DQ-353, DQ-372 to DQ-390 | In build |

## For every round

- **AC-1.** Every answer marked **Change**, and every numbered item under "What the build has to change", is built as the delta and the frame say.
- **AC-2.** Every answer marked **As built** is checked against the frame that draws it; a difference in look is fixed, a difference in words goes by the delta.
- **AC-3.** A new screen frame is compared by `check-geometry.sh`, within 1 px (3 px on x and w of text-sized controls), in all three themes and with its colours. An answer sheet's parts get a regression guard where the build draws them, and are looked at beside the sheet.
- **AC-4.** The minimum window (960 by 640) and the keyboard work for everything changed, with accessible names.
- **AC-5.** A sentence that carries a security fact changes only once infosec has confirmed the new form; until then the built words stand. No answer weakens a rule: what must be read before Allow, what is
  drawn as codes, and which choices are offered stay as they are.
- **AC-6.** What an answer can't settle, or what the build finds, goes to the designer as a new question, built provisionally.

## Round A: connections

- **A-1.** The nine changes of the delta, in its order.
- **A-2.** The words are those of [infosec's review](../reviews/0003-infosec-the-words-of-0047-round-a.md) of 2026-12-27: REQUIRES CHANGES to the frames' words, 19 of its 38 rows. Its four answers (Copy, filled buttons, boxes that scroll, warn rows) are criteria too.
- **A-3.** `ConnectionsServers` replaces `Connections` as the target for the list and an MCP server's page. `Connections` stays the target for slice 10.
- **A-4.** 7a's rule holds on the approval card: Allow counts only once everything that has to be read has been in view for 250 ms, inside the boxes of at most 320 too. Copy never counts as reading.
- **A-5.** **Open it** and **Why** lead to the connection, or to the project's file, with that part in view. They change nothing by themselves.
- **A-6.** Left over deletes nothing without the press it needs today. Its count is what is still kept, not what was.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | It draws what Saffron already shows in another form |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | Copy puts a text on the user's own clipboard, at their press |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Left over shows and deletes what the two lists did |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | No call is added |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** No PIA: it changes how Saffron draws and words what it already shows, and each new round is screened again when it is added.
