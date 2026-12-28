# 0048 — Selecting and copying text across a thread

**Date:** 2026-12-27
**Status:** Part 1 is built and reviewed (2026-12-27, at 7a22b0e2: code review PASS WITH COMMENTS, infosec APPROVED; the comments are taken up with part 2). Part 2, the menu, is built and reviewed (2026-12-28, at e6551ae3: code review PASS WITH COMMENTS, infosec REQUIRES CHANGES with 1 Medium and 3 Low; all fixed, and re-checked at 6b2ebc56: infosec APPROVED, code review PASS WITH COMMENTS). Part 3 is being built in two steps: a, the cards, dividers, headers and returned blocks, is built (2026-12-28, at e96db821: infosec APPROVED WITH COMMENTS, code review BLOCK with 3 Major and 4 smaller, all fixed after it); b, the Changes panel, files, a stage's detail and dialogs, is built and reviewed (2026-12-28, at cb6a5b65 and 720a33dd; at 537a90c4 code review PASS WITH COMMENTS, both Majors and all Minors closed; infosec's re-check APPROVED WITH COMMENTS, all code findings closed); what came after 537a90c4, the dialogs' focus and the merge with round D of feature 0047, is reviewed too (at 429f72d4: code review PASS WITH COMMENTS, infosec APPROVED WITH COMMENTS; what they leave comes as a small change of its own). The owner accepted part 3's words in PIA 0001 (2026-12-28: "Yes to all 3"). Built after round A of feature 0047 and its tool rows, as both change the same rows. Infosec's design review, 2026-12-27: REQUIRES CHANGES (1 High, 5 Medium, 2 Low), all taken into the criteria below.
**Asked for by the owner** (Gareth Hughes, 2026-12-27, to the designer): "ideally all text should be highlightable but currently only one row at a time"
**Specification:** [DELTA-2026-12-27-text-selection](../design/DELTA-2026-12-27-text-selection.md) and its answer sheet `docs/design/TextSelection.dc.html`. It replaces feature 0041's known limit that one cell or one block is selected at a time.

## Parts

1. The selection in the thread's content, across replies and calls: pointer, keys, Ctrl+C, Ctrl+A, the look.
2. The menu: Copy, Copy as Markdown, Copy command, Copy output, Copy reply, Select all.
3. Cards, dividers and headers; then the Changes panel, a file, a stage's detail and dialogs, each with a selection of its own.

Each part is built, reviewed and merged by itself.

## Criteria

- **AC-1.** Each place has one selection (a thread, the Changes panel, a file, a stage's detail, a dialog), and the window shows one at a time, but for the terminal's (DQ-470). Its two ends are places in the content (the item, its part, the letter), never in a view. It runs in reading order through what the delta calls text, and passes over what it names.
- **AC-2.** The pointer and keys do what the delta's table says. A press within 8 px opens a row or asks about a link as today; a longer one selects, and opens nothing.
- **AC-3.** Copy is made from the content, so rows without a view are in it: nothing missing, nothing twice, in the delta's plain form, or as Markdown.
- **AC-4.** What is copied is the string that is drawn, never the text it was made from. It is as drawn in that place. In a command, an output, and a card's command, input, server description, tool name, folder and reason, a hidden character is its code (`\u{XXXX}`). A diff draws, and gives, its tag. Returned values, a gate's fields, files, commit rows and a remote's name draw U+FFFD. In a reply it is U+FFFD, and the joiners, variation selectors and soft hyphens that replies keep are kept. In the user's own message hidden characters are drawn, and so copied, by the reply's rule. A "…" or a cut marker is copied as drawn.
- **AC-4a. Copy command** gives the command from `ToolCallItem.Run`, as the approval card drew it, never `Target`: without "$ ", status or output, and with no line end at its end; line ends inside stay as LF. It is offered only for a command that ran or runs, not for one that was denied or refused; that one's text can still be selected. A command too long to be held whole isn't copied in part: the entry is dimmed and says why.
- **AC-4b. More than was seen.** After a copy that holds a command of several lines, or text that wasn't on screen, Saffron says so where the user looks, such as "Copied 12 lines, more than the row shows." (Infosec offered this or a dialog before each such copy; the line is chosen, as copying runs nothing.)
- **AC-4c. Copy as Markdown** is made in Core, from the text after hidden characters were replaced, never from the raw message; the UI neither builds nor parses it. Beyond what is drawn it holds only Markdown's own marks, a code block's language, and a link's title and address: the canonical address that the link's dialog shows, copies and opens. A target that can't be opened stays the text that is drawn. A test over replies with comments, raw HTML, reference links, entities and hidden characters checks that every character is drawn, a mark, or one of those three.
- **AC-4d. Outputs, tables, size.** A closed row gives only what it draws. An opened one gives all the lines it holds, with Saffron's notes and cut markers, also those scrolled out of view. Copy output of a closed row reads the kept output off the UI thread; a late result is dropped if something else was copied since; if the output was cut, the text says so. For a running command it is what is held at the press, and lines that leave the live window leave the selection. A selection has a stated upper size; above it Saffron says so and copies nothing. It never cuts silently.
- **AC-5.** The selection stays while the thread grows, a row opens, or rows leave the view and return. If the selected text itself changes, the selection goes, and never moves to other text.
- **AC-6.** Selecting never answers a card and never counts as reading it.
  - While a button is down for a selection, nothing is added to what has been seen of any card, whether the thread scrolls by itself or not. When it comes up, a part still in view starts its 250 ms from then. The same holds for a scroll made by Shift with an arrow, and Ctrl+A adds nothing.
  - Scrolling made by a selection restarts the 400 ms of every card button it moves or uncovers.
  - A press that began as a selection never presses a button or a link where it ends. A press that began on a button never selects. The second and third press of a double or triple press never press anything.
  - If the pointer's grab breaks, the window loses focus or the button's release is never seen, the drag is over and nothing is pressed.
  - Selecting never moves focus to a card's button. Enter and Space answer a card only when the user has moved focus there. An open menu over a card counts as a cover.
- **AC-6a.** With a selection in the place on top (AC-20), Escape only lets go of it: it doesn't deny a card, close a dialog or panel, or stop a thread. A held Escape does nothing more; the next press does its usual work.
- **AC-7.** A selection never runs from the thread into a panel, the terminal or a dialog, or back. The terminal keeps the rules of features 0044 and 0045. A password field, a value typed in one, and a part of an imported file shown with Show are never in a selection, in Ctrl+A, in this menu or in the primary selection. In a dialog only what it draws as text can be selected, never a field or its value. The Settings pages stay as they are and are outside this feature.
- **AC-8.** The clipboard is written only on the user's own copy. Linux's primary selection gets only what the user took by dragging, by a double or triple press or with Shift, once, when the button or key comes up; Ctrl+A doesn't write it. When the selection goes, Saffron clears it if it is still Saffron's. Both get plain text only.
- **AC-8a.** Nothing selected or copied is stored. No log, exception or `ToString` holds it; an error in copying logs its type only; a screen reader is told a count, never the text. A test with a canary string holds this.
- **AC-9.** The delta's "To check" list passes, with Ctrl+A in a thread of 5,000 items measured. Nothing but view-state deltas runs on the UI thread.
- **AC-10.** The look: `accent` at 28% behind the text only, and one ink, `title-ink` (DQ-343). A screen reader hears how much is selected, and "Copied".

### Part 2's own (infosec, 2026-12-27, with part 1's approval at 7a22b0e2)

**Copy command**

- **AC-4a.1.** Core says whether `CommandRun.Text` is the whole command, in a field of its own. It is not whole when it was cut, when the call's input is missing or can't be read, or when the row's target stands in for it. Copy command is then dimmed and says why. The UI never works this out from the text.
- **AC-4a.2.** Tests: a command whose input is in a blob, live and after a restart; one cut at the blob's cap; one over the shown limit; one with a damaged input; one denied; one refused; one that still waits for an answer. Only the whole text of a command that began is ever copied.
- **AC-4a.3.** A command that holds a hidden character is copied with its code, and the notice says that the copy holds codes and isn't the command as it ran.

**Copy as Markdown**

- **AC-4c.1.** What was drawn as plain text stays plain text when the copy is read as Markdown: characters that would begin a mark, a link, an image, HTML or an autolink are escaped. This holds too for a partly selected block and for the user's message.
- **AC-4c.2.** A call, its output and a connection's result are put in a code block whose fence is longer than any run of the fence's character inside it. Nothing in them can close it.
- **AC-4c.3.** The copy never holds a Markdown image or raw HTML of its own making. An image in a reply is copied as the text that is drawn, or as a link to the address that Saffron would open.
- **AC-4c.4.** A link's text, title and address are escaped so that none can end the link early or add another. A code block's language is one word of letters, digits and `+ - # . _`, or is left out.
- **AC-4c.5.** A test reads the copy again with Saffron's own parser: it has the same drawn text, and no link or image that the original didn't have. It includes hostile replies, outputs with fences and backticks, and table cells with `|` and line ends.

**All the menu's copies**

- **AC-4e.** Every entry goes through the one path that Ctrl+C uses: the size limit, the last copy wins, the notice when more is copied than was shown, "Couldn't copy. The clipboard is unchanged.", and the log of a type name only. Nothing calls `SetText` around it.
- **AC-4f.** An entry acts on what the menu was opened on, by its item and not by its place on the screen. If that has gone or its selected text has changed by the press, nothing is copied and Saffron says so. For a running command, Copy output takes what is held at the press.
- **AC-4g.** Copy output gives what the opened row would show, cleaned the same way, with its notes and cut markers. If it was cut, the notice says so too. Reading it opens no row.

**The menu itself**

- **AC-6b.** While the menu is open the thread counts as covered: no card is seen and no card takes a press or a key. When it closes, the 250 ms and the 400 ms begin anew. A press that closes the menu presses nothing under it.
- **AC-6c.** A right-click never presses, opens, answers or starts a drag, and gives no card's button the focus. When the menu closes, focus goes back where it was; if that has gone, to the thread and never to a card's button.
- **AC-6d.** Escape with the menu open only closes the menu: the selection stays, no card is denied and no thread stops. A held Escape does nothing more.
- **AC-6e.** The menu closes, and does nothing, when the thread is switched or hidden or a dialog opens.
- **AC-7a.** Replaced by AC-17 (part 3). In part 2 the menu opened only on the thread's own text and rows, never on a card.
- **AC-8b.** Opening the menu or choosing an entry never writes the primary selection, and Select all here is the same as Ctrl+A. A right-click outside the selection lets go of it, which clears the primary selection if it is Saffron's; one on the selection changes nothing.
- **AC-8c.** The entries' names, tooltips and accessible names are fixed words and never hold the text, the command or an address. Why an entry is dimmed is told to a screen reader too. The canary test covers the menu, its notices and the log.

### Part 3's own (infosec, 2026-12-28, before it is built)

The severity is what breaking one would be.

**Cards**

- **AC-11 (High). No answer from selecting.** A press, drag, or double or triple press that begins on a card's text never answers it, never moves focus to one of its buttons, and never presses the button it ends on. One that begins on a button, link, toggle or Copy never selects.
  - *Test:* every card kind (command, network, connection, commands to accept, gate, sign-off, rounds). Release over each allowing button and over Deny.
- **AC-12 (High). No reading from selecting.** Nothing is added to what was seen while a selection is made in or across a card. This covers a drag, Shift with an arrow, Ctrl+A, autoscroll, and a box in the card scrolled by the drag. Afterwards the 250 ms and the 400 ms begin anew.
  - Drawing or clearing a highlight changes no card's measured size, and neither completes nor resets `CardSight`.
  - *Test:* a command longer than the window, selected end to end by a drag, still can't be allowed. A connection's box scrolled to its end by a drag isn't read.
- **AC-13 (High). Keys beside Allow.** With focus on an allowing button, Ctrl+C, Ctrl+A, Shift with an arrow, the Menu key and Shift+F10 don't press it, don't move focus to another button, and don't count as reading.
  - Enter and Space answer only on a button that the user moved focus to and that is itself in view (the part 2 rule).
  - The first Escape lets go of the selection. Only a new press denies.
- **AC-14 (High). What a card gives.** A selection gives exactly the strings the card draws, in reading order, with the labels that say who wrote what.
  - Commands, inputs, server descriptions, tool names and folders keep their codes. No bidirectional or invisible character is copied raw. When the copy holds a code, the notice says so (as AC-4a.3).
  - It never holds the raw request, a part the card doesn't show, or a button's label.
  - *Test:* U+202E, U+200B and a tag character in the command, input, description, tool name, folder and reason.
- **AC-15 (Medium). Long card text.** Text over 2,000 lines is either selected and copied whole or can't be selected, and Saffron says which. It is never copied in part without saying so, and it still has to be read before it can be allowed.
- **AC-16 (Medium). A card that changes.** If a card is answered, replaced or withdrawn, a selection in it stays only if the selected text is unchanged. It never moves to the next request's text. The row's identity includes the request.
- **AC-17 (Medium). The menu on cards, dividers, headers and returned blocks** (replaces AC-7a). It either doesn't open, or offers only Copy, Copy as Markdown and Select all.
  - It never offers an answer. It never offers Copy command for a command that hasn't begun (AC-4a). It never offers "Copy message" for something that isn't a message.
  - Each row kind is named in the code. An unknown kind gets no entry of its own.
  - It still never opens on a password or text field, or in the terminal.

**Every place**

- **AC-18 (High). Drawn is copied.** Each place's parts are the same strings its labels are given.
  - Where a line is cut, the cut is made in the content and "…" is copied. A label never cuts text that is part of a selection.
  - *Test:* a long commit message, branch, path, dialog title and link title. The copy equals the drawn string.
- **AC-19 (Medium). One selection, never across.** Starting a selection in the thread, Changes, a file, a stage's detail or a dialog lets go of the others.
  - Hiding, switching or closing a place lets go of its selection and drops its text. A copy still being made from it is dropped too.
  - The terminal keeps its present rule (DQ-470).
- **AC-20 (Medium). Keys belong to the place on top.** While a dialog shows, Ctrl+C, Ctrl+A, Shift with an arrow, Escape and the Menu key never act on what is under it.
  - With no selection in the dialog, Ctrl+C copies nothing and Escape cancels as today.
  - In a text field these keys are the field's own.

**Dialogs**

- **AC-21 (High). Secrets.** A field, its value, its placeholder and its dots are never in a selection, Ctrl+A, the menu or the primary selection, whether or not it is a password field. The same goes for an imported value shown with Show.
  - A dialog's parts come from an allowlist of the kinds it draws, never from walking its views.
  - *Test:* a canary in the GitHub token field, then Ctrl+A and Ctrl+C with focus in the field, on a button and nowhere, and a drag from the title past the field to the buttons.
- **AC-22 (High). A dialog isn't answered by selecting.** A selecting press never chooses a button, never changes `FocusIndex`, never turns the checkbox and never opens a finding.
  - A drag that ends on Push, Open link, Paste or Allow does nothing. This must hold for plain `Button`s.
  - When a selection ends, the wait before any button but Cancel begins anew, for the pointer and for Enter.
- **AC-23 (Medium). Addresses and text to be read.** A link's address is copied exactly as drawn, which is the string that is opened. "Site" and "Reads as" keep their captions.
  - A text shown before a paste, or a file, is copied with its codes or U+FFFD as drawn. A line split over rows comes out as one line, and an empty line as empty.

**Changes, a file, a stage's detail**

- **AC-24 (Medium). Diffs and files.** The markers and line numbers are left out. A hidden character is copied as the tag that is drawn, and the notice says the copy holds codes.
  - Ctrl+A takes what that place holds and reads nothing more from disk or git. Where the file, the diff or a line was cut, or files aren't listed, the copy holds the cut marker or note.
  - The 10 million character limit applies, and the text is put together off the UI thread.
  - A drag that begins on a path link or a file row selects nothing.

**Privacy and logs**

- **AC-25 (High if text is stored or logged, otherwise Medium). Primary selection, clipboard, logs.** AC-8, AC-8a and AC-4e hold in every place.
  - No label in a card, a divider, a header, a returned block, Changes, a file, a stage or a dialog uses GTK's own selection any more, because GTK writes the primary selection by itself. A guard test fails on a plain `SelectableLabel` outside a named list.
  - The canary test covers a card's command and input, a returned value, a diff line, a file line, what a stage was given, and a dialog's text and address. It also covers every new record's `ToString`.
- **AC-26 (Medium). Copy as Markdown from the new rows.** A command, input, returned value, JSON, diff or file goes in a code block under AC-4c.2. A card's other words are escaped under AC-4c.1. AC-4c.5's read-back test includes them.

**What it changes in the criteria above, for part 3** (their own text above has the changes)

- **Unchanged:** AC-2, 3, 5, 6, 8, 8a, 9, 10; AC-4a with 4a.1 to 4a.3; AC-4b, 4c with 4c.1 to 4c.5, 4d, 4e, 4f, 4g; AC-6b to 6e; AC-8b, 8c. The part 2 rule that a key counts only while its button is in view also stays.
- **Amended:**
  - **AC-1:** each place has one selection, and the window shows one at a time (apart from DQ-470).
  - **AC-4:** "a card" gives codes only where codes are drawn. Returned values, gate fields, files, commit rows and remotes draw U+FFFD, and a diff draws tags. The rule is "as drawn in that place".
  - **AC-6a:** Escape acts on the place on top (AC-20).
  - **AC-7:** "In a dialog only Saffron's own labels" conflicts with the delta, because the file, link and paste dialogs show text from outside. Say "only what the dialog draws as text, never a field or its value". The rest of AC-7 stays.
- **Replaced:** AC-7a, by AC-17.

**Where today's code would go wrong if simply extended** (read, not run; each needs a failing test first; paths under `src/Saffron.UI/`)

1. **Menu on a card.** `Selecting/ThreadSelector.Menu.cs:178`: the `default` case gives "Copy message" for any row that isn't a call or a reply. Once cards and dividers have `HasText`, they fall into it. `RowForKeys` (97-103) would also pick a card.
2. **Ctrl+C and Escape under a dialog.** In `Selecting/ThreadSelector.cs`, `OnCopy` (416) and `OnEscape` (378) don't look at `Dialogs.Current`. `OnArrow` and `OnSelectAll` do, through `IsForThread`. Both are registered first, so with a dialog open they can act on the thread's selection underneath it.
3. **Buttons in dialogs.** `IsOnButton` (348) finds only `ContentButton`. A dialog's answers are plain `Button`s (`Controls/DialogHost.cs:792`), and its field is an `Entry`.
4. **Focus in dialogs.** `LeaveOthers` takes focus away in the platform, but `DialogPresenter.FocusIndex` stays. Enter would still answer with that button. The dialog's guard is armed only when it opens.
5. **Text cut by the label itself.** The model string is longer than what is drawn in these places, so copying it would copy unseen text:
   - commit row: first line, branch and steps
   - push, pull request and merge rows
   - file list paths
   - dialog titles
   - a link's text and title (`DialogHost.Beside`)
6. **Diff lines.** `DiffLineRow.Text` includes the "+ ", "- " or "  " marker and has U+FFFD where the screen shows a `U+200B` tag. What is drawn is in `Runs`.
7. **Dialog text rows.** `DialogText.Of` splits a line over 1,000 characters into several rows, so joining rows with line ends would add line breaks. `FileLineRowTemplate` draws a space for an empty line.
8. **Very long commands.** A card's text over 2,000 lines has GTK selection turned off (`Threads/TranscriptRowTemplate.Approval.cs:260`).

## Known limits

- Every program that can read the desktop's primary selection can read what is selected, without a copy. A clipboard manager may keep what is copied.
- Saffron doesn't look for passwords or keys in what is selected.
- Output pasted into the message box is sent as the user's own words, without the marker lines an attachment has (R-098).
- What a reply or the user's message keeps for emoji and some scripts is copied with it: joiners, variation selectors and soft hyphens in its prose. They draw as nothing by themselves.
- Where the desktop changes the keyboard's layout with Alt and Shift, Shift may come up unseen while it moves a selection. The thread then goes on counting nothing as read, and no card takes a press, until Shift is
  pressed and let go of again, the button is pressed, or the window is left. It fails closed.

## Part 1, as built

2026-12-27, on 16e93406. The code review and infosec over a6c0f7fe asked for one round of fixes, which this describes too.

**How it is drawn, and why.** A label that is part of the selection is a subclass of GtkLabel (`Corrections/SelectionEndsWithItsLabel.cs`) that selects nothing itself. It is told which of its letters are
selected, draws the accent at 28% behind each run of them on each line, at whole pixels and as high as the line, and draws its own layout twice: in its own colours outside those boxes, in `title-ink` inside. The letter
under the pointer and the boxes come from the label's own Pango layout, so wrapped lines, right-to-left words, wide characters, emoji and joined letters are where they are drawn. Tried in a real window and left:

- GTK's own selection (`gtk_label_select_region`): one label has it at a time, it is in GTK's colours, and **GTK puts it on the primary selection by itself** (infosec's question: yes, confirmed).
- Pango background attributes: the text is shaped again for each step of a drag (6 ms for a block of 200 lines, 300 ms for one of 2,000; drawing it twice takes 2.6 and 26 ms), and a run's colour can't end inside a joined letter.

**How it works**

- **The selection** (`Saffron.UI/Selecting`): `ThreadSelection` holds two places (row, part, letter). `RowText` says what a row draws as parts, and is what the labels are given too, so what is copied is what is drawn (AC-4). A row
  that is cut is cut by reckoning with Geist Mono's width, a wide character as two, never by the label; so a tool's name of wide characters is cut earlier than before.
- **What the text is held against (AC-5).** For a row whose text can change, what it drew is kept while it is selected and compared at each change. A start that only grows is kept; anything else in the selected letters lets go.
  A change of the window's width that cuts a selected line lets go too.
- **The pointer.** A gesture in GTK's capture phase is told of a press first and takes it once it moved past 8 px (`Input/APressOnTextIsTheWidgets.cs`); from then no button, row or link hears that it ended. A press on
  a card, or on a button inside a row, is never its business. It ends without selecting further when the grab breaks, the window is no longer the active one, or a move comes with the button up; the press is then taken
  from what is under it, so that a release that comes later opens no row and asks about no link.
- **Cards (AC-6).** `VirtualList.IsSelecting` is on from the first selected letter until the button is up, and through a scroll made by a key. While it is, no card is watched and none takes a press; when it ends, the 250 ms and
  the 400 ms begin anew.
- **Keys** are the thread's only where no text field, dialog, menu or other stop has the keyboard; Ctrl+C and Escape also from the message box, as long as nothing is selected in it.
- **Copying** reads the rows' text on the UI thread, as references, and puts it together off it. A copy that is overtaken by another is dropped. The limit is 10 million characters; above it nothing is copied, and Saffron says so,
  as it is selected ("That is more than 10 million characters, too much to copy. Select less of it.") and as it is copied.
- **What fails is said.** When an older page can't be read, all of the thread isn't there: Ctrl+A says "Couldn't load the whole thread, so not all of it is selected.", Ctrl+C copies nothing and says "Couldn't copy. The
  clipboard is unchanged.", and the next try asks for the page again. The same is said when the clipboard refuses. The log has the exception's type and nothing else (event 2106).
- **Ctrl+A and the primary selection.** What began as all of the thread is never put there, also after Shift has changed it, until a new selection begins.
- **Hidden characters (AC-4).** The user's own message is drawn by the reply's rule from here on, and the last lines of a failed or denied call as codes, live and read again; the message is stored and sent as it was written.
- **"Copied 12 lines, more than the screen shows."** stands over the message box for 6 s when some of the copy wasn't on the screen, or a cut line or an opened output held more.

**Measured** (this machine, a Debug build, Xvfb, cairo; the UI thread's longest absence is from a 1 ms timer):

| | |
|---|---|
| Ctrl+A in 4,998 items, 206 of them loaded | What is loaded is marked at once; 0.21 s until all older pages are in and "17,548 words selected" is said; 0.47 s with the machine at a load of 20 |
| The UI thread in that time | 24 turns of about 17 ms, one for each page of 200, as when scrolling up; the selection's own part is 0.4 to 2 ms of each. The longest is 29 to 34 ms over three runs |
| Ctrl+C of it (125,207 characters) | 70 to 85 ms until "Copied"; at most 14 ms of it on the UI thread |
| Drawing one block with a selection | 2.6 ms for 200 lines, 26 ms for 2,000; the boxes alone 0.15 and 1 ms |

The first figures here were 0.93 s and a longest turn of 150 to 170 ms, which this brief put down to the runtime collecting its oldest objects. That was wrong, as the reviewer measured. For each page the list also made and
measured views for the rows at the old scroll offset, to keep what is still on the screen; but a page that comes in above pushes that down with its rows, so those were new rows nobody sees. An insertion above the view now
leaves them out. The long drive fails when a turn of the UI thread is longer than 100 ms.

**The Copy buttons**, and Ctrl+C on a table's stop, are as they were; since part 2 they have the size limit and the "Couldn't copy" of any other copy.

**What differs from the delta**

- A drag after a double press goes on by words, after a triple press by paragraphs, as in other apps. The delta doesn't say.
- A press on the empty part of a row with text counts as a press on that text.
- A call whose status changes inside the selection lets go of it: "running" is then no longer what is drawn.
- An opened call gives its last line and then all lines, as both are drawn.
- In a word of Geist Mono only the characters of paths, options and addresses go together: `s/^/x/` is two.

**Open questions for the designer** (built as said here)

- Copying
  - DQ-460: A bullet is copied as "- ", a task as its box as it is drawn (`☐ `, `☑ `), an inner item two spaces further in. A quote has no mark. Is that right?
  - DQ-461: A code block's language, the headings of an opened call's boxes ("Input", "Result") and an attachment's chip are passed over. "network" on a call is copied. Is that right?
  - DQ-462: An opened call has its last line twice, as it is drawn twice. Should the line in the row go while it is open?
- The look
  - DQ-463: The notice of a copy stands over the message box, at the bottom of the thread, for 6 s. No frame draws it.
  - DQ-464: The notice also says what failed, and that a selection is too large, in the words under "How it works". Are they right?
  - DQ-465: The notice counts lines. Is that what the user needs after Ctrl+A?
  - DQ-466: A selection shows on two texts of one line at two heights, as the status is smaller than the command. Is that right?
- Behaviour
  - DQ-467: With the keyboard alone, part of a reply can no longer be selected: Shift with an arrow moves the end of a selection, and starts none. Before, a paragraph in focus took it. Should it begin one there, and what shows where?
  - DQ-468: A press on text takes the focus from what is outside the thread, the message box too, as before; Tab then begins at the window's first stop. Is there a better place?
  - DQ-469: Ctrl+C with a paragraph in focus and nothing selected does nothing.
  - DQ-470: A selection in the terminal stays drawn beside the thread's, as features 0044 and 0045 say, though the delta gives the window one at a time.
  - DQ-471: A change of width lets go of the selection where a line of it is cut elsewhere than before. Is that felt?

**Review record**

- Infosec: APPROVED at 7a22b0e2 (2026-12-27), with the criteria for part 2 above. Code review: one round of findings, fixed at 7a22b0e2; then PASS WITH COMMENTS, taken up with part 2:
  - Shift with an arrow or a press while Ctrl+A was still loading stopped the loading, and Ctrl+C then copied from the oldest row that was there and said "Copied". The older rows are now wanted for as long as the selection begins
    where the thread does. This holds for the menu's Select all too.
  - A page is put in only once what it leaves behind is noted, so that a fault while it is shown doesn't have it put in twice.
  - The drive's `copied()` gives what is on the clipboard when its time runs out, not the mark it had put there.
- Semgrep 1.164.0, run locally with metrics off; packs `p/owasp-top-ten`, `p/secrets`, `p/csharp` and `p/github-actions`; the files under `src`, `tests`, `scripts` and `.github` that differ from main (73191a0a), so part 1's
  and part 2's together. ERROR: 104 rules on 99 files, 0 findings. WARNING: 129 rules on 99 files, 0 findings, so none was left out or waived.

## Part 2, as built

2026-12-27, on part 1 at 7a22b0e2 with main at 73191a0a.

**How it works**

- **What opens it.** `ThreadSelector` (`Selecting/ThreadSelector.Menu.cs`) alone: a press of the second button (GTK's click gesture in the capture phase, `Input/ASecondPressIsTheWidgets.cs`, which takes the press from what is
  under it), the Menu key, or Shift+F10. On a selected letter the selection stays and the menu is the selection's; beside it, it is let go of first. On a card, a divider, a header or empty room no menu opens and the press goes on.
- **With the keys** it is the selection's, below the end that was moved last; else that of the row with the keyboard, below that row; with the keyboard nowhere, that of the newest text in view.
- **What is in it** (`ThreadTextMenu`, drawn by the app's own `PopupMenuView`). On a selection: Copy, Copy as Markdown, Select all. On a command: Copy command, Copy output, Select all. On a reply: Copy reply, Copy reply as
  Markdown, Select all. On the user's message: Copy message, Select all. On another call: Copy call, Select all.
- **An entry that can't be used** is dimmed, with why under its words and in its accessible name. It keeps its place among the keys, as a disabled button couldn't be reached to hear it; pressed, it says why again and does nothing.
  "The command hasn't run." for one that waits, was denied or was refused; "The whole command isn't kept." when it was cut, or its input is missing or can't be read.
- **What an entry copies** (`ThreadCopies`) is looked up by its item as it is pressed. If that is gone or is another text: "Not copied: the text has changed." All of it goes through one path in `ThreadSelection` (AC-4e), the
  Copy buttons too.
- **The command** is `CommandRun.Text`, and Core says in `IsWhole` and `HoldsCodes` what is known of it (AC-4a.1). Said after a copy: "Copied 12 lines, more than the row shows.", "Copied the whole command, more than the row shows."
  and "It holds codes for hidden characters, so it isn't the command as it ran."
- **The output** is what the opened row shows or would show. A finished command's is read and laid out off the UI thread. When some was cut: "The output was cut: some of it isn't in the copy." With none: "Not copied. No output."
- **Markdown** is written in Core (`Text/MarkdownWriter.cs`) from the blocks as they were parsed. Each block is read again with Saffron's own parser as it is written; if it isn't the same text with the same links, it is
  written more plainly, in the end as escaped text. Calls are in a code block whose fence is longer than any in it.
- **Cards (AC-6b).** The list itself is told that its menu is open, not the view, so it counts as covered whoever draws the menu. No card is watched or takes a press or a key; both waits begin anew when it closes.
- **As it closes** the keyboard goes back where it was before the menu is hidden, as with a dialog; if that is gone, nothing has it. When the user has taken it elsewhere, as to the side panel, it stays there. The thread stays where it is, also when what had
  the keyboard was scrolled past; a dialog that closes does the same from here on. Escape closes it alone, and a held one does nothing more. It closes too when the thread is
  switched or hidden, or a dialog opens. Enter or Space still held from choosing an entry presses nothing else.
- **A card out of view.** As nothing scrolls then, a button of a card can have the keyboard while nobody sees it. A key on a button that lets something go on counts only while that button itself is in view, on
  the approval card and on the question cards; otherwise it answers nothing and brings the card into view, whose wait begins again. Deny, Not now and Stop answer from anywhere, as before.

**What differs from the delta**

- Calls are in a code block when copied as Markdown; the delta says "the same as in Copy". Infosec's AC-4c.2 asks for it: as plain lines, a command's output could become headings, links and images where it is pasted.
- Copy message and Copy call are extra: without them a right-click there would offer only Select all, less than GTK's small menu gave.
- The menu is the app's own, 240 wide with key caps, where the sheet draws 236.
- A dimmed entry says why on a second line; the delta only dims it.
- AC-6c says that focus goes to the thread when its place has gone. As built nothing has it then: the thread's list is no stop of its own, and a key goes to the window, as Ctrl+C and Escape need.
- The size of a call's copy is asked before its parts are joined (`ThreadCopies.cs`) only to save memory: the one way to the clipboard asks again, so no test turns red without it.

**Where each criterion is held** (`tests/Saffron.UI.Tests/Selecting/ThreadTextMenuTests.cs` unless named)

| Criterion | Test |
|---|---|
| AC-4a, 4a.1 to 4a.3 | `CommandTabTests` (Engine: blob live and after a restart, cut, damaged, lost, denied, refused, waiting); `Copy_command_is_the_whole_command_...`, `Copy_command_is_dimmed_...`, `A_copied_command_with_codes_...` |
| AC-4c, 4c.1 to 4c.5 | `MarkdownWriterTests` (Core), `MarkdownPartsTests` |
| AC-4e | `The_last_copy_wins`, `Too_much_is_not_copied`, `MarkdownPartsTests.A_boxs_text_goes_the_same_way`, `ThreadSelectionTests` |
| AC-4f, 4g | `An_entry_is_for_what_the_menu_was_opened_on`, `Copy_output_reads_a_closed_rows_output_and_opens_nothing`, `Copy_output_of_a_running_command_...` |
| AC-6b | `A_card_under_the_menu_is_not_seen_and_waits_again`, `A_card_that_comes_under_the_menu_is_not_read`, the drive |
| AC-6c | `A_right_press_during_a_drag_is_nobodys`, `The_keyboard_goes_back_where_it_was`, `The_keyboard_isnt_given_to_a_view_that_shows_another_row`, the drive |
| AC-6d, 6e | `Escape_closes_the_menu_alone_...`, `It_closes_when_the_thread_goes_or_a_dialog_comes` |
| AC-7a, 8b, 8c | `It_opens_on_text_alone`, `A_right_press_on_the_selection_keeps_it_...`, `Select_all_is_Ctrl_A_...`, `Nothing_of_the_menu_says_the_text` |

**Checked** at 9586cefc (2026-12-28): the solution's tests (20,243 passed, 29 skipped, none failed); the drive at 1440x900 and 960x640 in the three themes; 4,998 items: Ctrl+A 233 ms, copy 81 ms, the UI thread away 32 ms at most;
the geometry of the thread's frames (87 comparisons, 0 outside, 0 missing). Found by the drive and fixed: a menu with a dimmed entry opened far above the press, and the thread moved as the keyboard went back to a row that was
scrolled past.

**Checked again** after the reviews' points and the merge of round B (2026-12-28): the UI, Core, Engine, Platform.Linux, Terminal and Architecture tests, none failed; the drive as above, with 4,998 items: Ctrl+A 203 ms, copy 81 ms, the
UI thread away 18 ms at most; `check-tool-rows.sh` at two sizes, three themes and three scales; `check-shell-page.sh`; the geometry of the thread's frames (87 comparisons, 0 outside, 0 missing). The whole solution's tests were not run
on the merge.

**Review record**

- **Infosec** at e6551ae3 (2026-12-28): REQUIRES CHANGES. All four are done, each with its test:
  - M-1: where a reply's styles couldn't be written, `<` at the end of one span and `img src=...` at the start of the next were copied as an image tag. It was real, as were a split `www.` and a split entity name.
    `A_copy_holds_no_image_no_html_and_no_bare_address` now runs on every reply, also those with code, and
    `A_made_up_reply_is_copied_with_no_image_no_html_and_no_bare_address` on 8,000 more.
  - L-1: Enter on a card's button that was out of view allowed. `A_key_on_a_button_out_of_view_shows_the_card_and_answers_nothing`, `A_button_out_of_view_beside_one_in_view_takes_no_key`,
    `A_key_on_a_button_that_refuses_answers_also_out_of_view`, and the drive with a real Enter.
  - L-2: the colon of `ftp://` is escaped, in any letter case (the tests of M-1). L-3: the known limit below, and the words of PIA 0001 and the inventory, accepted by the owner (2026-12-28: "Yes to both").
- **Code review** at e6551ae3 (2026-12-28): PASS WITH COMMENTS. Done:
  - On a switch of thread the view forgot how to tell where the keyboard is before the menu closed: `The_menu_of_a_thread_that_is_left_takes_the_keyboard_from_itself_alone`.
  - Copy address in a link's dialog went round the one way to the clipboard: `A_slow_copy_does_not_take_the_place_of_a_links_address`.
  - A held Enter that chose an entry opened and closed the row under it, four times in two seconds in the drive: `The_key_that_chose_an_entry_presses_nothing_else_while_it_is_held`, the drive.
  - The two notes under "What differs from the delta".
- **The re-checks** at 6b2ebc56 (2026-12-28): infosec APPROVED, code review PASS WITH COMMENTS. Done since:
  - Infosec L-4 (Low): a shell's menu, placed a frame after it opens, took the keyboard from a dialog that opened in that frame: `A_menu_placed_under_a_dialog_does_not_take_the_keyboard`.
  - Code review: `ShellHostTests` wrote its stand-in shells itself, and running one could fail with "Text file busy"; a child process writes them now.
- **With main's round C** (0d2d5c31): a command's words were cut for a link that takes no room, with every test green; `A_commands_words_have_all_the_room_the_link_leaves_them`.
- **A shell's menu** (features 0045 and 0047) was measured before it was laid out too: in a low drawer it opened 67 px higher and up to 39 px further left than a press beside it. It is now placed as the thread's is, after a frame unseen:
  `The_menu_is_placed_once_it_is_laid_out`, and `check-shell-page.sh` at three heights.
- **A call's status** stood a pixel under the command's line since part 1, as a label that is no stop passed over the height its style asks for: `A_line_that_is_no_stop_is_as_large_as_a_plain_labels`, and `check-tool-rows.sh`.
- **With main's round B** (1dbeae95): only the changelog conflicted. Commit and push rows are passed over, so their new marks change no copy; the thread stays put for its own scroller alone, so the Commit panel still brings a refusal into view.

**Known limits of the copies**

- Markdown is checked with Saffron's own parser. Another program may read more into plain text, such as a link in a bare e-mail address;
  `mailto:` and `xmpp:` addresses, and on GitHub `@name`, `#123` and `$math$`, in prose; commands and their output are always in a code block.
- Copy reply is the text between two calls, as each such text is a reply of its own in the thread.

**Open questions for the designer** (part 2; built as said here)

- DQ-472: Are Copy message and Copy call wanted, and are they named right?
- DQ-473: With the Menu key and nothing in focus, the menu is that of the newest text in view. Is that expected, or should it do nothing?
- DQ-474: "Copy reply": is it the text between two calls, or everything the agent said since the user's message?
- DQ-475: The reason under a dimmed entry, and the words of the notices above: are they right?
- DQ-476: Calls as a code block in Copy as Markdown: does that need saying anywhere?
- DQ-477: The menu is the app's own, 240 wide, where the sheet draws 236. Is that right?

## Part 3, as built

2026-12-28, on main at 4da0734e. Step a: e96db821, d3282ff3 and, after its reviews, 5aa35e5e. Step b: cb6a5b65 and 720a33dd.

**How it works**

- **Any place, one selection.** `SelectablePlace` is a thread, the Changes panel, a tab of Stages or a dialog: its rows, its selection, its menu and what may lie over it. The window's places know each other, and one that begins to select lets go of
  the others. A place that is hidden, alone or with what it is in, lets go too. A file is shown in a dialog, so it is the dialog's.
- **What a row says is said once.** `CardTexts`, `RowTexts` and `DialogWords` give each text as a part, and the label gets its text from the part. A part says whether it is code, whether it may hold codes of Saffron's, and how it
  is joined to the one before. A dialog has no list of views to walk: a text that nobody gave to `DialogWords` is in no copy, which is how a field, its value, the findings and the buttons stay out.
- **Cut in the content.** `DrawnCells` (Geist Mono) and `DrawnLetters` (Geist) reckon what fits, never less than is drawn, and the "…" is part of the text.
- **Nothing selects by itself.** `SelectableLabel` has no switch for it any more, and GTK's own selection is off for each. One that is given to no place can't be selected at all.
- **One copy in the window.** The last one that was asked for wins, whichever place it is of. One that is still being made when its place is hidden, closed or switched is dropped; switched means another tab or another thread, as a copy that was asked for before another file is opened in Changes still comes.
- **A large copy doesn't hang the app.** GTK 4.22.4 waited for itself for ever once another program read a large text from the app's clipboard, over X11 (from some 256 KB) and Wayland. GTK's own fields still do. The text is there as bytes now, for the clipboard, the primary selection and the terminal (`ClipboardWriting.cs`, `ClipboardWritingTests`; seen with 20,000 lines in the drive).
- **A dialog isn't answered.** Its presenter is told while a button is down or its text menu is open; until 400 ms after that only Cancel answers, by pointer or key. Selecting leaves the keyboard where it was.
- **The button with the keyboard answers, and its ring shows it.** GTK moves the keyboard by itself, with an arrow or a press, and tells nobody: a dialog answered Enter with the button it had last given it to, so that after Tab and Left the ring was on Cancel and Enter pushed. The dialog now asks what has the keyboard before a key, a press or its menu is dealt with. When none of its stops has it, Enter and Space answer nothing and the keyboard goes to the button that says no; while a shell keeps its keys from a dialog nobody asked for, they stay the shell's; when it ends under one, the keyboard goes to the no and not to the dialog's field, and the wait before an answer begins again, as what is typed on was for the shell. A press anywhere on the dialog comes for it and takes the keys. After it closes, with that shell's bar gone too, nothing has the keyboard, so that a text and a second Return typed on are not sent as a message; the message has it only when the user pressed in the dialog. With the window at the back it is the same: a dialog that opens then leaves the keyboard to the shell that gets it again as the window comes forward (`ShellTerminal.Holder`), and when that shell ends meanwhile the no has it. All four arrows are the dialog's own: Left and Right go between the buttons, Up and Down between them and what is over them, or scroll; none goes round or leaves. What is behind a dialog can't have the keyboard at all (`KeyboardIsKeptOut.cs`), so nothing typed gets there. A press of an answer that is dragged off gives the keyboard back. A key that moves it draws the ring and keeps it for as long as the dialog shows (GTK takes it away after 3 s), as does a give-back where it was drawn before the press; in a dialog where no key was used yet, none is drawn. Older than this feature, and in every dialog with more than one button. A card has no such memory: Enter and Space on its buttons are GTK's own.
- **The menu** in all of these places and on cards has Copy, Copy as Markdown and Select all, on a selection only. A right-click on a card or a panel with nothing selected opens nothing.

**Where each criterion is held** (`tests/Saffron.UI.Tests/Selecting` unless named)

| Criterion | Test |
|---|---|
| AC-11 | `CardSelectionTests.No_button_of_a_card_is_pressed_by_a_selection_nor_selects`, `Several_presses_on_a_cards_text_...`, `A_press_on_a_button_of_the_failure_card_...`; the cards' drive, over each button of seven cards |
| AC-12 | `CardSelectionTests.A_command_that_a_drag_scrolls_through_is_not_seen`, `A_box_that_a_drag_scrolls_to_its_end_is_not_seen`, `What_comes_by_while_a_selection_is_held_is_not_read`, `A_highlight_changes_no_size_...`; the cards' drive with 5,000 lines |
| AC-13 | `CardSelectionTests.The_keys_of_a_selection_answer_no_card` |
| AC-14 | `SaidTextTests.A_row_copies_what_it_says_...`, `A_copy_that_holds_a_code_says_so`, `What_only_looks_like_a_code_...`, `What_an_agent_wrote_as_a_code_...`; `EventProjectionTests`, `NetworkCommandTests`, `ProjectCommandsTrustTests` (Engine) |
| AC-15 | The long command is copied whole: the cards' drive. That it still has to be read: the same, and AC-12's tests |
| AC-16 | `CardSelectionTests.A_card_made_again_for_the_same_request_...`, `A_card_that_says_another_thing_or_is_gone_...`, `Another_request_that_says_the_same_...` |
| AC-17 | `CardSelectionTests.The_menu_has_the_selections_entries_on_a_card_...`, `Every_kind_of_row_says_whether_it_has_entries_of_its_own`, `ChangesSelectionTests.Its_menu_...`, `DialogSelectionTests.Its_menu_...` |
| AC-18 | `SaidRowsTests.A_row_gives_each_text_it_draws_...`, `What_does_not_fit_is_cut_in_the_content`, `DrawnLettersTests`, `ChangesSelectionTests.What_is_copied_of_all_of_the_panel_...`, `ReplyLinkDialogTests`; the drives ask each label whether it cuts |
| AC-19 | `ChangesSelectionTests.One_place_of_the_window_...`, `Another_file_or_a_closed_panel_lets_go_...`, `A_copy_still_being_made_is_dropped_as_the_panel_is_hidden`, `An_older_copy_of_one_place_never_takes_the_place_of_a_newer_one_of_another` (AC-4e), `StagesSelectionTests.Another_tab_or_the_way_back_...`, `DialogSelectionTests.One_place_of_the_window_...`, `A_new_dialog_has_nothing_of_the_one_before` |
| AC-20, 6a | `CardSelectionTests.Under_a_dialog_copy_and_Escape_are_not_the_threads`, `StagesSelectionTests.The_tab_that_shows_has_the_keys_...`, `DialogSelectionTests.Escape_lets_go_of_the_selection_and_the_next_press_cancels` |
| AC-21 | `DialogSelectionTests.What_is_typed_in_a_field_is_in_no_copy`, `A_press_on_the_field_is_the_fields`, `OwnSelectionGuardTests.No_page_of_Settings_has_a_selection` (an imported value shown with Show stands on such a page) |
| AC-22 | `DialogSelectionTests.A_press_on_a_button_a_finding_or_the_checkbox_selects_nothing`, `Selecting_moves_no_focus_...`, `Nothing_but_Cancel_is_answered_while_a_selection_is_made_nor_for_a_moment_after`, `A_press_that_lets_go_of_a_selection_begins_the_wait_again`, `Cancel_is_answered_at_any_time`; `DialogKeysTests` (UI) and the drive: Enter and Space answer with the button that has the keyboard, and nothing when none has; the arrows stay in the dialog; `ShellPageTests.Keys_that_the_shell_loses_under_a_dialog_go_to_the_dialog`, `What_is_typed_on_as_a_shell_ends_under_a_dialog_is_not_the_fields`, `A_press_on_a_stop_of_a_dialog_takes_the_keys_from_the_shell`, `A_press_anywhere_on_a_dialog_...`, `After_a_dialog_the_keys_of_a_shell_that_is_gone_go_to_its_bar_or_nowhere`, `The_keyboard_is_left_before_the_dialog_that_has_it_is_hidden`, `A_dialog_that_opens_while_the_window_is_at_the_back_...`, `A_shell_that_ends_while_the_window_is_at_the_back_...`; the shell page's drive (`last`, `away`); `DialogKeyboardTests` (Platform.Linux) |
| AC-23 | `DialogSelectionTests.A_links_address_is_copied_as_it_is_opened_...`, `A_text_to_read_is_copied_line_for_line_...`, `A_file_is_copied_with_its_name_...`, `FileLineRowTests` |
| AC-24 | `ChangesSelectionTests.A_drag_over_the_diff_...`, `A_copy_with_no_tag_...`, `A_press_or_a_drag_that_begins_on_a_files_row_selects_nothing`, `StagesSelectionTests` |
| AC-25, 8a | `OwnSelectionGuardTests` (no label selects by itself; its one named file is the handler that turns it off; no record prints text, a dialog's and a file's by a canary in each), `SaidTextTests.Nothing_that_names_itself_...`, `ChangesSelectionTests.No_name_of_a_row_holds_its_text`, `SaidRowsTests.No_text_is_in_a_name` |
| AC-26 | `SaidTextTests.As_Markdown_...`, and the `As_Markdown_...` test of `ChangesSelectionTests`, `StagesSelectionTests` and `DialogSelectionTests` for what is code and what is text; `MarkdownWriterTests` (Core) for the fences, the escapes and reading it back |

**Checked** at 9addcb95 (2026-12-28), before the merge with round D: the UI tests (5,269), those of Platform.Linux and Architecture, none failed; the drive in the thread, the cards, Changes, Stages, a file and dialogs at 1440x900 and 960x640 in the three themes. All of it held but one: at 960x640 a stage's values have no room to be drawn, with and without this feature (issue #100). Measured there:

| What | The UI thread away |
|---|---|
| Ctrl+A in 4,998 items (223 ms until it is said) | 18 ms |
| Their copy (81 ms) | 13 ms |
| Ctrl+A and copy of a diff of 20,000 lines | 55 to 86 ms |
| A drag over a command with 5,000 lines of output | 23 ms at most on a quiet machine, in every part of the drag (idle 4 ms, the wheel alone 16 ms); up to 273 ms while the machine was busy with other work |

The eight places where the code would have gone wrong, each with a test that was red first:

| Place | Test |
|---|---|
| 1, the menu on a card | `Every_kind_of_row_says_whether_it_has_entries_of_its_own` |
| 2, keys under a dialog | `Under_a_dialog_copy_and_Escape_are_not_the_threads` |
| 3, plain buttons and the field | `A_press_on_a_button_a_finding_or_the_checkbox_selects_nothing`, `A_press_on_the_field_is_the_fields` |
| 4, the dialog's focus and wait | `Selecting_moves_no_focus_and_turns_and_opens_nothing`, `Nothing_but_Cancel_is_answered_...` |
| 5, text cut by the label | `What_does_not_fit_is_cut_in_the_content`, `What_is_copied_of_all_of_the_panel_is_what_it_draws`, `A_file_is_copied_with_its_name_as_it_is_cut_...` |
| 6, the markers of a diff | `A_drag_over_the_diff_copies_its_lines_without_their_markers_...` |
| 7, split and empty lines | `FileLineRowTests.A_long_line_is_copied_as_one_and_an_empty_one_is_kept` |
| 8, commands over 2,000 lines | The cards' drive: all 5,000 lines are copied, and a press on Allow once afterwards allows nothing |

**Where the delta and a criterion disagree** (the criterion holds)

- A drag that begins on a link: the delta selects. AC-11 selects nothing from a link on a card, and AC-24 nothing from a path link or a file's row. A link in a reply does select, as the delta says.
- Copy as Markdown: the delta gives a call as in Copy. AC-26 puts commands, inputs, returned values, diffs and files in a block of code.
- The menu: the delta names entries for a command and a reply. AC-17 gives a card, a divider, a header, a returned block, a panel and a dialog the selection's entries alone.
- Escape and Ctrl+C: the delta says the window's selection. AC-20 gives them to the place on top, so under a dialog the thread's selection has neither.
- Hidden characters: the delta copies each as its code. By AC-4 and AC-24 a diff gives its tag, and returned values, files and names U+FFFD where that is drawn.

**Known limits**

- Selecting tells each selected row that it is, on the UI thread: Ctrl+A in a file of 100,000 lines, about the most that Saffron reads, takes 18 to 41 ms there and the copy 6 to 20 ms (a debug build on a busy machine, without a window; one Ctrl+A of six took 126 ms). The code review measured 32 to 78 ms for Ctrl+A in a release build (12 runs, busy machine) and 60 to 260 ms in a debug build. The texts are put together off it. A selection held as a range instead would change every row and view that draws one, and how a selection follows rows that come and go: not done.
- Another file in the Changes panel lets go of the selection, but a copy asked for before it still comes.
- A text that is reckoned to be too long for its line is cut up to about 3% earlier than GTK would have.
- When a shell ends under a dialog that only tells something, the next Return can close it unread: what was typed on was for the shell, and the dialog's one button has the keyboard.
- After a dialog under which a shell ended with its bar, whoever used only keys in it finds the keyboard nowhere: Tab begins at the window's first stop. A Tab can be the shell's completion typed on, so it is no sign that the user came to the dialog.
- A stage's conversation has replies and commands too, but its menu has the selection's entries alone: no Copy reply and no Copy command there.

**Open questions for the designer** (part 3; built as said here)

- DQ-486: The line that says which model answers, and the line that folds a loop's rounds, are passed over in the thread. Are they text?
- DQ-487: "It holds codes in place of hidden characters." is what the notice says after a copy with a code or a tag. Are these the words?
- DQ-488: Ctrl+A in Changes takes the status, the file list with its M, A and D, the notes and the diff. Should it take the diff alone?
- DQ-489: The findings of a push or import dialog, their names too, are the words of a button that opens them, so they can't be selected. Should they be?
- DQ-490: The header of an opened stage, a dialog's mark beside its title ("Read-only") and tags are passed over. Is that right?
- DQ-491: "Line 214" between two parts of a diff is passed over, and leaves an empty line in the copy. Should the copy show that lines are missing there?
- DQ-492: Ctrl+C with the keyboard in a dialog's field is the field's, also when text of the dialog is selected. In the thread the message box gives it to the thread's selection. Should a dialog do the same?
- DQ-493: A panel and a dialog have a menu on a selection only. Should a right-click beside one offer Select all?
- DQ-494: The notice of a copy from a dialog stands at the window's lower edge, over the scrim. Is that its place? In the smallest window (960x640) it lies over the Cancel button of a tall dialog, such as a link's.
- DQ-495: Ctrl+A in a file takes the path in its title too. Should it take the file alone?
- DQ-496: The points of a dialog's list are copied with their "•", a reply's with "- ". Should they be the same?

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | A selection is two places in memory, gone with the screen |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | On Linux the user's other programs can read the primary selection without a copy. Today that is one row's text; with this it can be a long part of a thread, some of it scrolled out of view |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Nothing is kept |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | No call is added |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** one Yes (Q2), covered by [PIA 0001](../privacy/0001-architecture-plan.md), brought up to date with this feature and accepted by the owner, 2026-12-27 and 2026-12-28. Part 3 (2026-12-28) stays a Yes on Q2: its words are in PIA 0001, accepted by the owner, 2026-12-28 ("Yes to all 3").
