# Delta 2026-12-27: selecting and copying text

The owner, 2026-12-27: "ideally all text should be highlightable but currently only one row at a time". Until now no frame said how selecting
works; feature 0041 lists "one cell or one block at a time" as a known limit. This replaces that limit.

Frame, on the canvas page **Selecting text** and in this folder: `TextSelection.dc.html`, an answer sheet.

## The rule

**A thread has one selection, and it runs through everything.** It goes from the letter where the press began to the letter under the
pointer, in reading order, across replies, tool calls, cards and dividers.

## What is text

- **Selected and copied:** the user's messages; replies, with code, lists, quotes and table cells; a call's name, target, status and lines; an
  opened output; what cards, errors, dividers and step headers say.
- **Passed over:** labels of buttons, "open in terminal", chips, menus, tabs, marks and icons.
- **A selection of its own**, by the same rules: the Changes panel (without line numbers and + or -), a file, a stage's detail, a dialog. The
  terminal keeps what features 0044 and 0045 say. A selection never runs from one of these into another, and the window has one at a time, beside the terminal's own (DQ-470).

## With the pointer and the keys

| | |
|---|---|
| Press and drag | Letter to letter. Past the top or bottom edge the thread scrolls, faster further out |
| Double press | The word. In Geist Mono a path, an option or an address is one word |
| Triple press | The paragraph, the cell, or the call's line |
| Shift and press | Moves the nearer end to there |
| Shift with an arrow | Moves the end that was moved last, by a letter or a line. With a paragraph in focus and nothing selected it begins one there (DQ-467) |
| Ctrl+A (⌘A) | The whole thread, with what isn't on screen. In the message box, its text |
| Ctrl+C (⌘C) | Copies the window's selection; with none it does nothing |
| Escape, or a press on text | Lets go of it. Escape does its other work only when nothing is selected |

- **A press isn't a drag.** A command's row opens, and a link asks, only when the button comes up on it within 8 px of where it went down (as D-32
  of feature 0041). Further, it is a selection, and nothing opens. A double press on a command's row selects the word and leaves the row as
  it was.
- **A drag that begins in a box that scrolls** (an opened output, a wide table) stays in it and scrolls it. One that begins outside and passes
  over takes all of its text, also what is scrolled out of view there.
- **Pressing in the message box** keeps the thread's selection, so Ctrl+C still copies it, until something in the box is selected.
- On Linux the user's own selection also goes to the primary selection, for a middle press, as in other apps.

## The menu

Right-click, the Menu key or Shift+F10. In the thread:

- On a selection: **Copy**, **Copy as Markdown**, Select all.
- On a command with nothing selected: **Copy command**, **Copy output**, Select all.
- On a reply with nothing selected: **Copy reply**, **Copy reply as Markdown**, Select all.

A right-click outside the selection lets go of it first. An item with nothing to copy is dimmed. These are also how one row is copied without
a pointer: Tab to it, then the Menu key.

## What is copied

- **Plain text, as it reads.** An empty line between blocks; "- " and "1. " before items, "> " before a quote (DQ-460); a call on one line with two spaces between its parts,
  its lines indented by two; a table's row on one line with tabs between its cells.
- **Copy as Markdown** gives the source of replies. A block that is only partly selected gives its plain text. Calls are in a code block (DQ-476).
  Ctrl+C on a table's own stop still copies its Markdown (DQ-367).
- **What is drawn is what is copied**: a hidden character as its code (`\u{200B}`), and "…" where a row cuts its command.
- **Copy command** gives the whole command, also when the row cuts it, with codes for hidden characters. The row's tooltip shows the same
  text.

## While things happen

- The selection stays while a reply streams, rows are added, a row opens, or the thread is scrolled away and back.
- While the button is down the thread doesn't follow its end. Afterwards it does, as before.
- If the selected text itself changes, the selection goes; it never moves to other text. The start of a text that only grows stays selected
  (as AC-12 of feature 0044).
- Another thread or screen lets go of it.
- Selecting a card's text isn't reading it, and never answers it, moves the focus to a button or starts its 250 ms.

## The look

`accent` at 28%, and one ink, `title-ink`, for all selected text (DQ-343). It lies behind the text only, as high as the line: not between the
parts of a call, and not in the space between rows.

## For the build

- **Keep the selection in the thread, not in its views.** The two ends are places in the content: the item, its part, and the letter. The list
  has views only for what is near the screen, so a selection kept by a label can't reach past that label. Each view that is drawn is told
  which of its letters are selected, and draws only those.
- **Copy from the content too**, so that rows with no view are copied as well.
- The labels then stop selecting by themselves, or two selections show at once.
- A screen reader hears how much is selected when the drag or the key ends, "42 words selected", and "Copied" after Ctrl+C.
- **If it comes in parts:** first the selection across replies and calls, with Ctrl+C and Ctrl+A; then the menu; then cards, and the panels
  beside the thread.
- Nothing selected or copied is logged.

**For infosec:** Copy command, as it can hold more than its row shows; a drag over an opened output, which also takes what is scrolled out of
view; and that selecting on a card leaves the rule about reading it as it is.

## To check

- A drag down over 200 rows, and up again, then Ctrl+C: nothing is missing and nothing is twice.
- The same while a reply streams.
- A drag that begins on a command's row, on a link, and in an opened output.
- Ctrl+A in a thread of 5,000 items: no pause that can be felt, and the copy is complete.
- Text with emoji, combined letters and right-to-left words.
- At 960 by 640, in three themes.
