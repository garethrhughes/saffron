# 0041 — Replies drawn as Markdown

**Date:** 2026-12-25
**Status:** Planned
**Source:** Issue #87; the owner, 2026-12-24.
**Decision:** [ADR 0084](../decisions/0084-replies-are-drawn-as-markdown.md)
**Builds on:** feature 0001, section 6.5 (the subset, the splitter), feature 0033 (the virtual list), feature 0036 (the link opener)

## Summary

An agent's reply is drawn with its tables, links, nested and task lists, quotes, rules and strikethrough, where these show as raw
text today. Threads that are there already get it too.

## Scope

**In:** the set below, in every agent message: a single agent's, a workflow step's, one that was interrupted.
**Out:** the user's own messages, tool rows, cards and returned values; syntax colours in code; footnotes, maths, diagrams, HTML; a
Copy button for a reply; the file view, which shows source on purpose (DQ-198).

| Drawn | Written as |
|---|---|
| Table | header row, delimiter row (`---`, `:--`, `--:`, `:-:`), rows; `\|` in a cell; inline styles in cells |
| Link | `[text](address)`, with or without a title; `<https://…>`; a bare `http://` or `https://` address |
| Image | `![text](address)`: its text and address, as a link; never fetched |
| List | bullets and numbers, nested, with paragraphs and code inside an item; `- [ ]` and `- [x]` |
| Quote | `>`, nested, with other blocks inside |
| Rule | `---`, `***`, `___` |
| Heading | `#` to `######`, and a line underlined with `===` or `---` |
| Code | fences of backticks or tildes, of any length from three; a block indented by four, outside a list |
| Inline | code, strong and emphasis with `*` and `_`, `~~strikethrough~~`, backslash escapes, the common HTML entities, a hard line break |

## Streams

- **A, the parser** (Core and Contracts): splitter, block and inline parser, contract.
- **B, the view** (UI and platform): drawing, links, keyboard, geometry. After A.

## Acceptance criteria

### A, the parser

- **AC-1** Each row of the table above parses to blocks and spans that say what it is; a test per form, with the awkward ones: a `|` in
  a code span in a table, `snake_case_name`, `2 * 3 * 4`, an address with brackets or ending a sentence, a list item with a fence in it.
- **AC-2** However a text is cut into deltas, the blocks are the same as for the whole text (the existing property, for every new form).
- **AC-3** Nothing is lost: what is not understood is shown as its source. The existing test's rule covers the new forms.
- **AC-4** Time and memory grow linearly with the text. Inputs made to be bad (100,000 of `[`, `*`, `_`, `>`, `` ` ``, `|`, or nested
  lists) finish within a fixed count of steps, counted and not timed (ADR 0056). Nesting deeper than 8 is drawn at 8.
- **AC-5** A block still streaming is plain source text. A table is one from its delimiter row on; the header line that was streaming as
  a paragraph becomes part of it.
- **AC-6** A link carries its address apart from its text. The parser marks it as openable only when the address is absolute `http` or
  `https`, has no user name or password, no control, bidirectional or invisible character, and is at most 2,048 characters. Any other
  link shows its text and its address as text.
- **AC-7** A table of more than 200 rows or 20 columns is shown as its source, as code.
- **AC-8** Messages stored before this are drawn the new way, with no migration.

### B, the view

- **AC-9** Each form is drawn at 1440x900 and 960x640 in three themes, with colours from the tokens and sizes from `Metrics`.
- **AC-10** A table's columns share the thread's width and its cells wrap. When they can't fit at a smallest column width, the table
  scrolls sideways in itself: the thread never does. The wheel over a table still scrolls the thread.
- **AC-11** Pressing a link opens nothing. It shows a dialog with the whole address in Geist Mono, wrapped and never shortened, the host
  marked, and Open in browser, Copy address and Cancel; Cancel has the focus. A host not in ASCII is also shown in its `xn--` form.
- **AC-12** When the link's text looks like an address and its host is another one, the dialog says so.
- **AC-13** Only the address the dialog showed is opened, by a new opener that checks AC-6 again. It is never logged. Nothing in a reply is
  opened, looked up or fetched without that press; a test's opener and a network guard hold it.
- **AC-14** A link is reached with Tab and pressed with Enter, and a screen reader is told "link" and its text. A table's cells are read
  with their column's name; a task's box says done or not done, and can't be changed.
- **AC-15** Text can be selected and copied as today, in table cells too.
- **AC-16** A block that closes and changes its height keeps the reader's place: at the end the thread stays at its end; further up,
  what is on screen doesn't move.
- **AC-17** The performance step of `check-slice1.sh` stays in budget on a reply with 20 tables and 200 links, and no more closed rows
  are measured again than on `main` (issue #90).
- **AC-18** The user's own messages, tool rows, cards and returned values are drawn as before.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | It draws text that is there already; an address is never logged |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The reply is in the user's own window. A site the user chooses to open gets the address they were shown |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Nothing new is kept |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | Saffron makes no network call. The user's browser opens an address on their press, after they saw all of it |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It concerns drawing only |

**Result:** No PIA: drawing of text already on the user's screen. Infosec checks this with the design.

## Provisional words and looks, for the designer (from DQ-360)

DQ-344 asks for a drawing of all of it. Until then the build chooses, close to the thread's own type sizes and the tokens.

## Decisions

- **D-1** Emphasis with `_` needs a word's edge on both sides, so that names in code stay whole.
- **D-2** A single line break in a paragraph stays a line break, as the thread has it today.
