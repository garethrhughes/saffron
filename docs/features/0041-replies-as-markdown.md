# 0041 — Replies drawn as Markdown

**Date:** 2026-12-25
**Status:** Built and merged, 2026-12-25. The design was reviewed by infosec before stream B (2026-12-25: REQUIRES CHANGES, 8 Medium, 4 Low; all taken into the criteria below; then APPROVED WITH COMMENTS, also in). Stream A is built. Stream B is built: the drawing, then the links, their dialog and the opener. The owner accepted R-096 and confirmed PIA 0008 on 2026-12-25. The links were reviewed (infosec: APPROVED WITH COMMENTS; code review: BLOCK on where the keyboard goes after the dialog); the findings are fixed. Re-checked at 216c4de6: code review PASS WITH COMMENTS, infosec APPROVED WITH COMMENTS. Not tried: a real browser, touch, a screen reader by ear.
**Source:** Issue #87; the owner, 2026-12-24.
**Decision:** [ADR 0084](../decisions/0084-replies-are-drawn-as-markdown.md) · **Privacy:** PIA [0008](../privacy/0008-links-in-replies.md) · **Risk:** R-096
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
- **AC-3** Nothing is lost: what is not understood is shown as its source. The existing test's rule covers the new forms. By name: a row
  with more cells than its header makes the table source; a link's title is carried; a link or image with no text shows its address; the
  words after a fence are carried whole, as its language or as the first line of the code (AC-9a).
- **AC-3a** Hidden characters: in code, link text, titles and info words all are replaced, as `HiddenCharacters.Replace` does, line breaks
  and tabs kept. In prose, controls, bidirectional controls, tag characters, the variation selectors' supplement and the characters that
  draw as nothing are (D-14 lists them); joiners that emoji and some scripts need stay, and so does a soft hyphen. An
  entity that would give one stays as its source. The prose rule holds for a block still streaming too, and for text shown as its source
  under AC-4 and AC-7.
- **AC-4** Time and memory grow linearly with the text. Inputs made to be bad (100,000 of `[`, `*`, `_`, `>`, `` ` ``, `|`, or nested
  lists, or a quote, list or table left open to the end) finish within a fixed count of steps for each character, counted and not timed
  (ADR 0056), over the whole stream cut into single characters. Nothing recurses by the input's depth. A block that can't be parsed is
  shown as its source, and never breaks its thread. Nesting deeper than 8 is drawn at 8.
- **AC-5** A block still streaming is plain source text. A table is one from its delimiter row on; the header line that was streaming as
  a paragraph becomes part of it.
- **AC-6** A link carries, apart from its text, one canonical address: ASCII, the host as `xn--`, the rest percent-encoded and never
  decoded for display; with the ASCII host, the readable host when it differs, and the title. That exact string is what is shown, copied
  and opened. It is openable only when it is absolute `http` or `https` with a host, and has no backslash, white space, control,
  bidirectional or invisible character, no `@` in the host part, no `%` in the host, and at most 2,048 characters, as written and as
  canonical. Entities are decoded before the check. Any other link shows its text and its address as text. The rule is one function.
- **AC-7** A table of more than 200 rows, 20 columns, 1,000 cells or 30,000 characters in its cells is shown as its source, as code; so
  is a block of more than 200 links or 2,000 spans, as text. Beyond 5,000 blocks in a message, the rest is shown as one plain paragraph of
  its source (D-17). The numbers may go down by measuring; one that goes up has its measurement here. The characters came with stream B
  (measured below): they are counted as written, without the bars and the white space round a cell.
- **AC-8** Messages stored before this are drawn the new way, with no migration.

### B, the view

- **AC-9** Each form is drawn at 1440x900 and 960x640 in three themes, with colours from the tokens and sizes from `Metrics`.
- **AC-10** A table's columns share the thread's width and its cells wrap. When they can't fit at a smallest column width, the table
  scrolls sideways in itself: the thread never does. The wheel over a table still scrolls the thread.
- **AC-9a** A reply can't pass for Saffron's own words: it never uses a card's fill, border or radius, a button's look, Saffron's icons, or
  the warn, danger and ok colours. A quote has a bar at its left only, a table thin lines only; a rule doesn't look like the Retried or
  interrupted line, nor a heading like a step's header. A task's box is a mark in the text and takes no focus. All of it stays in the
  reply's own column. Checked in the renders. One exception, accepted by infosec: code has the fill of the tool box's code, with none of the
  box's edge, round corners or tool name. The line above code is drawn as a label, so it is only ever one language's name: 1 to 20 ASCII
  letters, digits, `+`, `#`, `-`, `.` or `_`, and all there is after the fence. Anything else is the first line of the code.
- **AC-11** Pressing a link opens nothing. It shows a dialog with:
  - the host on a line of its own, in ASCII, with its readable form when that differs and the port when it isn't the usual one; not marked
    by colour alone;
  - the whole address in Geist Mono, wrapped and never shortened. A long one scrolls in its own area, with the number of its characters,
    while the host, the sentence and the buttons stay in view;
  - always: "The agent wrote this link. The site gets everything in this address, which can include text from this thread.";
  - the link's text and title when they differ from the address, labelled, plain and cut;
  - for `http`: "This connection isn't encrypted."; for localhost, loopback, private and link-local addresses, `.local` and a name without
    a dot, that it is on this computer or the local network, told from the text with no lookup;
  - Open in browser, Copy address and Cancel. Cancel has the focus.
- **AC-12** When the link's text looks like an address (it has `http://`, `https://` or `www.`, or a dotted name at its end or before `/` or
  `:`) and its host, compared in ASCII, is another one, the dialog says so. One leading `www.` makes no other host, where what is left
  still has a dot. Nor does a file's name that the address's path ends in, but only one that isn't a site's or isn't read as one:
  `Program.cs`, `README.md`, `block_parser.rs`, or a relative path as the whole text (D-15). `docs.rs` and `good.com` always warn.
- **AC-13** (The inventory's row for the browser gets the file and test that hold this.) Only the exact string the dialog showed is opened, by an opener of its own (an interface in Contracts, a class in the platform's
  `Links` folder), which refuses a string that isn't its own canonical form. `Gtk4LinkOpener`, its rule and its tests stay as they are.
  Architecture tests: `Gtk.UriLauncher` only in that folder; only the dialog calls the new opener. It logs opened, failed or refused, and
  never the address; a canary address holds it. Nothing in a reply is opened, looked up or fetched without the press.
- **AC-13a** GTK opens nothing by itself: no link markup, no `LinkButton`, and reply text is never handed over as markup unescaped. Tested
  with a reply that has `<a href=…>` and `&` in it, by press and by context menu.
- **AC-13b** The address is fixed when the link is pressed, whatever streams in after. A press that began before the dialog was drawn
  doesn't count for Open in browser.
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
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | A site the user chooses to open gets the address, which can carry text of the thread |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Nothing new is kept |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | Yes | The user's browser opens an address the agent wrote, on the user's press, after they saw all of it. Saffron makes no call itself |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It concerns drawing only |

**Result:** PIA [0008](../privacy/0008-links-in-replies.md).

## Known limits

- The browser is normally started with the address among its arguments, so other accounts on this computer may read it for a moment.
- A copied address can hold `;`, `$` or `&`, which mean something when pasted into a shell.
- An encoded address looks like any other long one (R-096).
- A table is a keyboard stop, and its cells' lines follow their column's alignment, on Linux only.
- Text is selected in one cell or one block at a time, as it was in one block; [feature 0048](0048-selecting-text-across-a-thread.md) replaces this in the thread. Ctrl+C on a table's stop copies all of it.
- A table that wraps is measured again for each new width while the window is resized.
- A link that wraps has its focus ring on its first line only, and a pressed one gives no sign but the dialog.
- Where the desktop first asks which program is to open a link, closing that question reads as a failure, and the dialog comes back to say so.
- A touch of a link probably does nothing: a press is the mouse's primary button. Tab and Enter work.
- Links can be pressed on Linux only; on Windows and macOS they stay text with their address.
- Joiners, variation selectors and soft hyphens stay in a table copied with Ctrl+C, as in prose, also where a code cell shows U+FFFD for one.

## Provisional words and looks, for the designer (from DQ-360)

DQ-344 asks for a drawing of all of it. Until then the build chooses, close to the thread's own type sizes and the tokens.

**Answered 2026-12-27** (DQ-343, DQ-344, DQ-360 to DQ-371) and built in [feature 0047, round G](0047-the-2026-12-27-design-answers.md#round-g-as-built); the table is what was built before that.

| Question | What is built |
|---|---|
| DQ-360 Headings | Level 1 is 17 px, level 2 15.5 px, the others the thread's 14 px, all 600 in `title-ink` |
| DQ-361 Quotes | A 3 px bar in `border` at the left of each level, 12 px before the words, unbroken from block to block |
| DQ-362 Lists | 22 px a level; a number too long for that moves its words, not the list; 4 px between items, and the thread's 14 px before what comes after the list |
| DQ-363 Tasks | "☑" and "☐" in place of the bullet, or before the words of a numbered item; read as "Done" and "Not done" |
| DQ-364 Rules | A line of 120 by 1 px in `border` at the left, so that it isn't the Retried or interrupted line |
| DQ-365 Code | `term-bg` with square corners and no edge, so that it isn't a tool box (until now it had a border and a 10 px radius), and what the reply calls it in 11 px mono above |
| DQ-366 Tables | A bold header, a 1 px line under each row, no edge or fill; cells padded 10 by 6 px; columns share the width, none under 120 px unless its text is; a wider one scrolls sideways, with the thread's thin bar under it, in 10 px of its own, always there |
| DQ-367 A table's focus | One stop with the focus ring round it, named "Table, 3 columns, 12 rows: File, Why, Risk" (200 characters at most). Left and Right scroll a wide one 60 px, Ctrl+C copies its Markdown; nothing says that it was copied |
| DQ-368 Links that can't be pressed (one that is refused, or a head with no opener) | The text, then the address in brackets, with the title for a head with no opener |
| DQ-369 Links | The words in `link`, underlined; code never is underlined unless it is in a link. Pointing at one shows a hand. The focus ring is round what is on its first line |
| DQ-370 The link's dialog | 600 wide, "Open this link?". Site, then Reads as, the local network note, the warnings with the Dialogs frame's mark, Address in `term-bg` with 10 lines at most and "2,048 characters" under one that scrolls, the sentence, then Link text and Title, one line each. Cancel, Copy address, Open in browser |
| DQ-371 The browser can't be opened | The dialog comes back with "Your browser couldn't be opened. You can copy the address instead." |

## Decisions

- **D-1** Emphasis with `_` needs a word's edge on both sides, so that names in code stay whole.
- **D-2** A single line break in a paragraph stays a line break, as the thread has it today.
- **D-3** The blocks of a reply are a flat list. Each says what it sits in, outermost first (`Within`: quote, list item), at most 8.
  An item that begins with another block is an item with no text, then that block.
- **D-4** A block's kind changes only when it closes: a paragraph to a table, a heading or code, a table to code. A table's header under
  other lines of a paragraph moves to a block of its own. The view replaces the row of a block that changed its kind.
- **D-5** What a line starts is decided at its first character that can't be part of a marker, or at its end. A line of digits and signs
  only, and one that begins with a fence, wait for their end; prose never does.
- **D-6** An underline is three signs or more under a paragraph of one line. Under a longer one, or in a list item's first paragraph,
  `---` is a rule: an agent that writes it there means one. GitHub makes all the lines a heading.
- **D-7** A bullet indented by two is inside a numbered item, where GitHub asks for three; agents write it so.
- **D-8** Only a bullet with text, or the number 1, interrupts a paragraph, as on GitHub. Until now any number did.
- **D-9** In a table row with too many cells a `|` inside a code span is text. GitHub would cut the code there and drop the last cell.
- **D-10** Only a link that may be opened is a `TextLink`. Any other is plain spans, its address after its text in brackets, so a view
  can't open one by mistake.
- **D-11** Refused beside AC-6's list, because programs read them differently: a host that ends in a dot, an IPv4 address in any form but
  four plain numbers, an empty port, port 0, a host with any sign but letters, digits, `-`, `_` and dots after it was mapped. The canonical
  form drops the usual port, works out `.` and `..`, and encodes quotes, brackets, braces, `|`, `^`, a stray `%` and a second `#`.
- **D-12** An image inside a link is part of the link's text, with its own address shown.
- **D-13** A live reply whose splitter throws becomes one plain paragraph, its source so far, and grows as that; the splitter isn't used
  again. When it ends it is read again whole, as a stored reply is, and that shows its source if it fails too (infosec S-1).
- **D-14** Prose also loses what draws as nothing and no script needs: U+200B, U+2028, U+2029, U+2060 to U+2064, U+206A to U+206F, U+FEFF, U+FFF9 to
  U+FFFB and U+E0100 to U+E01EF (S-4). The last pick a written form of some Japanese and Chinese characters: such a character is kept,
  with U+FFFD after it. A soft hyphen stays.
- **D-15** For AC-12 a link's text is read as it is shown, full-width letters as plain ones. Looked for anywhere in it: what follows
  `http://` or `https://`, and a name that begins with `www.`. Two dots in a row end a name. A dotted name counts at the text's end or
  before `/`, `:`, `?`, `#` or a sign that looks like a slash, but not in the path of an address. Something after `https://` that can't be
  read as a host counts as another host, and so does a name with a replaced character in it. A text that is the address itself never does.
  **What is quiet** (infosec's rule at `100de695`): whoever writes the link also chooses its path, so a name the path ends in is quiet
  only when no site can have it or nobody reads it as one. That is (a) an extension that is no top-level domain, by a list in `NamedFiles`
  checked against IANA's version 2026122400, so never `md`, `rs`, `py` or `sh`; (b) sixteen well-known names, such as `README.md` and
  `main.rs`; (c) a name of two labels with an underscore inside the first (`block_parser.rs`, not `_good.com` or `good.com.sign_in.rs`);
  (d) a relative path as the whole text, with a folder first that has no dot or colon. For (a) to (c) the name is the whole last part of
  the path, and for (d) the path ends in the whole text at a `/`: case-sensitive, as written or percent-decoded once, never in the query
  or fragment. A name before `/`, `?`, `\` or a sign that looks like a slash isn't quiet, nor is one with `http://`, `https://`, `www.` or
  a replaced character. A line number or `#` after it is fine. The rest of the text is still looked at: `README.md https://good.com`
  warns. So `guide.md` alone warns too, as it can't be told from a site.
- **D-16** "On this computer or the local network" also takes in `*.localhost`, `0.0.0.0`, `::`, `fc00::/7` and IPv4 addresses inside IPv6.
- **D-17** Beyond 5,000 blocks in a message the lines that follow are one plain paragraph of source, live and stored, at any cut (review,
  s-1). A reply of 5,000 blocks is about 100 KB of short list items, past what a model writes in one answer. No line is cut in two, so
  the count can be one more than that before the rest.
- **D-18** A lone carriage return ends a line, as `\r\n` does (review, s-2). Until now it was dropped, and `10%\r50%` read as `10%50%`.

## As built, stream A

`BlockSplitter` cuts and nests, `InlineParser` styles and links, `TableParser` cells, `LinkAddress.Read` is AC-6's one rule (public in
Core, for the opener), `HtmlEntities` the entities, `StepCount` the count for AC-4. The contract is in `ThreadItems.cs`.

- The worst bad input takes 40 steps for each character (`[a](` repeated: an address may open 32 brackets before it is given up), the
  others at most 20 (lines indented under eight nested items), the same at 8,000, 100,000 and 200,000 characters. The test's bound is 24, and
  45 for that family.
- AC-7's numbers are as planned; nothing was measured in the view. Stream B measures.
- Until stream B, `InterimBlockText` showed the new forms as text: a quote's marks, a task's box, tildes, and a link's address after it.
- `LiveMessage` holds a streaming reply and guards the splitter (D-13); `ReplyReader` gives it the splitter and is told of a failure. The log
  has one line for each message (event 1315) with the exception's type only, live and for a stored message that can't be read. The splitter
  comes from `EngineOptions.NewSplitter`, which a test replaces.
- For stream B: `TextLink` says what the dialog needs (`Port`, `IsEncrypted`, `IsLocal`, `OtherHost`), so the view judges no address. The
  opener still reads the address again: `LinkAddress.Read(address)?.Address == address`.
- A library's call isn't counted in steps, so its input is bounded (review M-2): normalising a link's text takes 256 characters at once, a
  host 253 before it is mapped or read as an IPv6 address, and an address 2,048 before .NET reads it.
- A message with no row yet, as after every tool call, now shows its replacement (review M-1b). That fault was there before this feature.
- `TextLink`, `TextSpan`, `TableCell`, `TextBlock`, `SplitBlock` and `SplitEvent` print only their type's name (S-5).

## As built, stream B: the drawing

`ReplyBlockView` draws a block, `ReplyText` its spans, `ReplyTableFrame`, `ReplyTable` and `ReplyTableLayout` a table. Fixtures:
`reply-forms`, `reply-tables`, `reply-nested` and `reply-long`.

- **D-19** A block that closes as another kind takes its row's place as one change (`Replaced`), which keeps the reader's place (AC-16). A
  replacement for a message that isn't loaded is not shown.
- **D-20** A list that follows its end works from the end, not from its anchor: as a reply streamed, closed rows were measured again (issue #90).
- **D-21** A table is measured whole and drawn in part. A view for each cell took 0.6 s for 1,000 cells, so only rows near what is shown have
  views, which are used again. `VirtualList` tells a row that asks for it (`IPartlyShown`) which part that is; no other row is told anything.
- **D-22** Each column is measured as one text, for its width and once more for its rows' heights: Pango says where each line of it starts,
  the top of the line itself, as the line height goes half over the words. Every
  column is, as a line of a tall script (Tibetan, Thai) was lost among a long column's others and its row came out too low. The sizes are kept with the row, so that nothing is measured again as it comes and goes. On Linux a cell's size comes from Pango itself: GTK
  first wraps a label as narrow as it can be, which doubled the time.
- **D-23** Cells are no stops. They take the focus from a press, which copying needs, and lose it as it leaves. The table's scroller is the same,
  as GTK makes one a stop of its own.
- **D-24** A long address or path wraps inside itself, with no hyphen added. It ran out of the thread before.
- **D-25** What follows a list has the difference between the two gaps over it, in its own row. The last item is closed by then, and a closed row
  is never measured again. An open block doesn't say yet whether it is inside the item, so it has the gap unless it is an item too.
- **D-26** The bar under a wide table is GTK's own, not drawn over the table, so that it is there without the pointer. The scroller has none for up and
  down, so the wheel can never stop in it.
- **D-27** A wheel that turns up or down over a wide table's bar moves the thread. GTK's bar took it for its own way, sideways, and stopped the thread
  at the table's end. Its own wheel controller is off, so the scroller round it decides, as it does over the cells: a tilt or Shift is the table's.
- **D-28** `VirtualList` measures outwards from where the view is, the end or the reader's row, and looks up after each row what is still near it. Before,
  every row that a 60 px guess put in view was measured, seventeen tables for one that fills the window. A table says how high it will be, about, from its
  number of rows. While a scroll is on its way the rows at the old place are drawn too, so opening a thread at its end measures its top as well.
- **D-29** A view used again asks for its place among the others (`SiblingOrder`), rows of the thread and of a table alike: a screen reader takes them in the
  widgets' order. The labels that only measure are not shown, so they are in no tree.
- **D-30** GTK scrolls what takes the focus into view, and of something higher than the view showed the far end: Tab to a table of a hundred rows went to its end,
  and past any link before it. The thread now shows such a thing from the side it was reached from, and leaves it when it fills the view. For that, the rows after and before
  one higher than the view have views too, as Tab goes only to what has one. Only where the view is going: the place a scroll is leaving gets none.
- **D-31** A heading's level is known as it closes. Until then it has the thread's heading size and no level. One that closes as level 1 or 2 is drawn larger, by a view
  made in that size: its row is replaced, as in D-19. A label given another style was measured at its new line height with its old font, 2 to 5 px off, so no view
  changes its size. A heading is as high streamed, loaded and scrolled back to.
- An open table, and one whose cells can't be had, is its source. A pooled view keeps nothing of the row it had, a
  table's cells and their descriptions included.

**Measured** (2026-12-25, load average 2 to 5 on 16 cores, no display; Debug, and before the last improvements Release was the same):

| What | Time |
|---|---|
| 995 ordinary cells, 12 characters each, one in three code | 103 ms (80 ms before every column's rows were measured) |
| 995 cells of 30 characters, every one styled: at both of AC-7's limits, the worst | 138 to 142 ms (135 to 138 ms before) |
| 980 of the same in 20 columns, which wrap | 124 ms |
| 300 cells of 100 characters, every one styled and wrapped | 78 to 81 ms |
| 995 cells of 60 characters, twice the limit | 153 ms, once: beyond this it is the number of styled cells that costs, not their text |
| Before each column was measured in one go: 996 cells of 100 characters, styled and wrapped | 340 ms (790 ms one by one through GTK) |
| Opening a thread of 40 tables, 294 styled cells each: longest stall | 880 to 950 ms (1.3 s before D-28, 640 to 680 ms before D-30): the table before the last is made too, for the keyboard; about half of it makes the first cells' views |
| Switching back to it, its tables measured again as their rows are new | 145 to 170 ms (580 to 690 ms before D-28, 105 to 135 ms before D-30) |
| The same with 40 plain tables of 24 rows and 4 columns, opened | 285 to 320 ms (350 to 390 ms before D-28) |
| The same with 40 pairs of short paragraphs, opened | 150 ms, before and after |
| `check-slice1.sh`'s performance step, 5,000 items at 100 tokens a second | p95 5.3 to 6.9 ms, longest 32 ms, no closed row measured again |
| The same for a reply of 20 tables and 200 links under another such, at 400 tokens a second | p95 7.8 to 8.9 ms, longest 41 ms, no closed row measured again |

The step now runs both. Its rule that every added row was measured once leaves out the last one only when the app says it is still open.

## As built, stream B: the links

`LinkStops` holds a label's links, `ReplyLinkDialog` the dialog and its words, `DialogHost` draws it, `Gtk4ReplyLinkOpener` opens. On Linux
`LabelPartsCannotBePressed` finds the link under the pointer. Fixture: `reply-links`; no fixture opens a page, each writes the address to a file.

- **D-32** A press counts when it begins and ends on the same link within 8 px. The label isn't told to give the press up, so text is selected across links.
  Only the primary button's release ends it. A press whose release never came by is over once the pointer moves with the button up, its grab breaks or another button goes down.
- **D-33** The keyboard has a stop for each link: a button with no look but its ring, named with the link's text, that a screen reader is told is a link. It has no content: an empty one cost a fifth to a half of what links add to opening a thread. They
  are in a layout as large as their label and right after it, so Tab and a screen reader come to them in reading order, in a table cell by cell.
- **D-34** The native label is given no address, only which characters can be pressed. The link is the object the row held when it was pressed (AC-13b).
- **D-35** A view that is let go hides its stops, calls them "Link" and drops their links.
- **D-36** In a long table the row of the next link and of the one before have views, wherever they are, and so has the row that holds the focus.
- **D-37** What the user has not had 400 ms to see takes no press (AC-13b). One guard (`CardPointerGuard`) holds for:
  - every button of a dialog but Cancel, by pointer or key, a repeat of a held key included. Such a press leaves the keyboard where it was;
  - a card's buttons, All threads' rows and Start now, by pointer. Their keys answer at once (feature 0027, D-19: focus never moves to a card), as does a screen reader's action; since [feature 0044](0044-slice-7a-the-drawer-and-command-tabs.md), AC-3, keys and assistive technologies wait the same 400 ms on a card's buttons;
  - the Commit panel's primary button, by pointer. Commit, Push and Open pull request take turns in one place, so the wait starts again whenever it becomes another button or the panel is opened: a second click meant for Commit had been able to push.

  The wait starts when the first frame that holds the button was painted (`IPressTiming.AfterPaint`, the window's frame clock), and again when a card is moved into view. A window that is hidden paints nothing, and nothing in it takes a press; the wait
  starts once it is seen. A head with no frame clock starts it at once. The 400 ms are counted to when the press was made, as the display says (`IPressTiming.PressAge`), not to when Saffron handled it, and a press counts by how it began, however long it is
  held. A press whose age isn't known, or is over 60 s, is refused and the clock is read anew for the next.
  A display with a clock of its own (X over a network) is measured by its soonest event. If that clock falls behind, presses look too old and are refused until the events of three moments, a second apart, were all as late. A window that stood still once makes no such row.
  Known limits (infosec, 2026-12-25, both Low): a window that is slow by the same amount for over two seconds, with no fresh event, can make such a row; a press that much too early then counts, until the first event that is less late.
  And a key on the Commit panel doesn't wait: "Commit" and "Commit and push" are one button, so Enter pressed just as its text changes does what the new text says. The text changes when the user turns the push switch.
  Reviewed 2026-12-25 at 8db79ebb: code review PASS WITH COMMENTS, infosec APPROVED WITH COMMENTS.
- **D-38** The dialog's whole worst case fits 960x640: the longest host, its readable form, every warning and 2,048 characters. The address gives way first,
  down to two lines.
- **D-39** A dialog that gives the focus back to a label restores its selection. GTK selects all of a label's text as it takes the focus.
  A table's cell takes the focus only by a press, so it is let take it again first.
- **D-40** The opener's answer is true when the desktop took the address. False brings the dialog back (DQ-371).
- **D-41** The focus starts on Cancel, so a screen reader hears the title and that button. Its description says the site and every warning, never the address.
- **D-42** Every dialog remembers what the focused view showed, its row and its link, not only the view: a list uses its views again while the dialog is open. If
  it still shows that when the dialog closes, it has the focus again. Otherwise the message box has it, and the thread stays where it is. A page with no
  message box gives it back to the view, as before.

`check-slice1.sh`'s `links` part drives it: the pointer, Tab and Shift+Tab through a table's rows far apart, Enter, the context menu, a quick second press,
and what was opened; the dialog's worst case at 960x640, and the keys that scroll its address; and a dialog left open while the reply streams on.

Longest stall on opening a thread, Debug, two to four runs each:

| Thread | Before the links | With them |
|---|---|---|
| 200 links in one paragraph | 180 ms | 235 to 270 ms |
| 20 tables of 12 rows, two links in a row | 195 ms | 245 to 255 ms, one of 300 |
| 3 tables of 180 rows, two links in a row | 870 to 885 ms | 840 ms; one of 1.86 s, as other work ran beside it |

If that is too long, a paragraph's stops could be made after its first frame. They are not: until then Tab would pass the links by.
