# Delta 2026-12-27: the terminal, DQ-391 to DQ-411

The third round over the questions open on 2026-12-27: features 0044 and 0045, with their unnumbered items. **As built** means
the build's words and look stand; **Change** says what is different. Where an answer's text and a frame disagree, **the frame
wins**.

Frames, on the canvas page **Answers 2026-12-27: terminal** and in this folder:

| Frame | What it is |
|---|---|
| `TerminalDrawer.dc.html` | The drawer in six states at real height, the colours, the menu and the keys (answer sheet) |
| `TerminalMessages.dc.html` | The questions, the chips, a command's row, the rounds card (answer sheet) |
| `WsTerminal.dc.html` | Corrected, see DQ-397, DQ-402 and DQ-403. A screen, so its geometry is a spec |

## What the build has to change

1. **The bar is 37 high** with its line, whatever is in it; every control in it is 24 high (DQ-402).
2. **A shell tab's × has a box of its own**, 16 px, 8 after the name (DQ-402).
3. **Split has the accent border** while it's on (DQ-403).
4. **Keys to scroll back**: Shift with Page Up, Page Down, Home and End (DQ-399).
5. **Ctrl+Shift+M and the Menu key** open the terminal's menu (DQ-400).
6. **Bright colours differ from the plain ones** (DQ-401).
7. **open in terminal** is its own link in the quiet ink, and shows always only on commands that run or failed (DQ-394).
8. **Several reasons in Run again are points** (DQ-405).
9. **One quiet line on the rounds card** after Take over (DQ-411).
10. **"… 2 more lines"** in a tab's name, not "… +2 lines".

No words about what the shell or an agent can do are changed, so nothing here waits for infosec's words. Two things are theirs to
look at all the same: the keys that no longer reach the shell (DQ-399, DQ-400), and that a reason stays a sentence of the build's
when it becomes a point (DQ-405).

## The drawer

- **DQ-391. As built.** A tab stays until the thread's next command starts, or until it is closed once the user has pressed it.
- **DQ-392. As built**: the sentence in the middle in `text-secondary`, and one raised button, Open a shell.
- **DQ-393. As built**, drawn as the top bar's needs-you mark in a pill, left of Split.
- **DQ-397. As built, 232.** `WsTerminal` draws a drawer that the user has pulled up to 392. Its height is an example, not a
  default.
- **DQ-398. As built.** The hollow box is 7 by 14 with a 1 px line in `text-secondary`. It replaces any shape the program chose.
- **DQ-399. Change.** The bar: a 6 px thumb in `scroll-thumb`, 3 from the edge, no track; it can be dragged. The keys: Shift+Page
  Up and Shift+Page Down for a page, Shift+Home for the oldest line, Shift+End for the end. They are Saffron's only while the
  program uses the ordinary screen; a full-screen program gets them. While scrolled back, Jump to the end shows as in a command's
  tab, and typing goes back to the end too.
- **DQ-400. Change.** Copy, Paste, Select all, then Send selection to thread, which attaches and doesn't send. Right-click opens it
  at the pointer. The Menu key and Ctrl+Shift+M open it at the cursor. Ctrl+Shift with a letter is already Saffron's. The Menu key
  stops reaching the shell. An item with nothing to act on is dimmed. In Settings › Keyboard, "In the terminal" gets these rows
  under Back to the composer: "The menu", "A page back, a page on" and "The oldest line, the end".
- **DQ-402. Change.** Fix the bar's height, not its padding: 36 and the line. At 140 two whole lines fit again.
- **DQ-403. Change.** On: the accent border, as Terminal has in the header. With no shell: dimmed, with the tooltip "Open a shell to
  split". Never two commands, as built.
- **DQ-404. As built**, a row under the heading, 12 in from the sides, on `surface` with a border. Warn triangle when something went
  wrong with the shell, info mark otherwise. × dismisses it. The lost shell's row has no ×, as closing the tab is the way out.
- The heading always has "Your shell" at the left, and the folder and "you type here" at the right. `WsTerminal` had no folder.

## Colours

- **DQ-396. As built**, the roles as in the frame. `term-danger` is 85% `danger` over `title-ink`; it is now in `tokens.css`. Blue and
  cyan are the same in flexoki, which is that theme's own choice.
- **DQ-401. Change.** A bright colour is 80% of its plain role over `title-ink`. The lowest is 5.8 to 1 on `term-bg`, as measured in
  the build. Bright white is `title-ink`. Bright black is `text-secondary`, as built, in a shell only.
- In a command's tab the brights change too, but bright black stays plain text. The quiet ink there is Saffron's own, for the
  command's line, the end line and "The rest of the output wasn't kept.", so a printed line can't look like one of them.
- **One ink for selected lines. As built**, `title-ink`. Red on the selection has 2.8 to 1 in dark. `WsTerminal` is corrected.

## The unnumbered ones

- The end line, and the line about output that wasn't kept: as built, `text-secondary`, no mark.
- The "›" of a line that goes on: as built, in `text-secondary` at the right edge.
- **A command of several lines. Change:** "git add . … 2 more lines", "… 1 more line". Still 32 characters in all.
- The × in the lock's place, the low drawer's one row, half a line under the end line, and the chips' cap of two and a half rows: as
  built.
- "Part of this command is out of view." with Show it, and "It can be pressed once all of it has been shown.": as built (gone since feature 0049, 2026-12-29).

## Rows, chips and questions

- **DQ-394. Change** (revised later the same day, with `ToolRows`). "open in terminal" is a link **before** the outcome, in `text-secondary` and
  underlined, never in the outcome's colour. The outcome stays at the right edge, so that all of them line up. The link always shows on a
  command that runs or failed. On the others it shows under the pointer or the focus, over the end of the command, on `term-bg`, so
  nothing moves. A screen reader always has it.
- **DQ-395. As built.** The chip stands over the words, has no ×, and opens its text.
- **DQ-405. Change.** With one reason, a sentence; with more, a point for each, in the build's words and order. Then the text, wrapped and
  whole, then "It runs only when you press Return there." Codes such as `\u{0430}` are in `warn`.
- **DQ-406. As built**, with the codes in `warn` too.
- **DQ-407. As built.** The reminder stands once under the chips, however many come from a shell, and again in the dialog. The dialog of
  a sent message has no reminder.
- **DQ-408. As built.** A spinner stands before "Ending what runs in your shells…".
- **DQ-409. As built.** Both titles use the same dialog.
- **DQ-410. As built**, in the notice row, with the info mark.
- **DQ-411. Change.** Nothing on the card changes but one quiet line under its buttons, while a shell of this thread is open after the
  press: "Your shell is open below. The workflow waits for your choice here." With the drawer closed: "Your shell is open."

## What `WsTerminal` still draws ahead of the build

`npm run dev` in the background, "1 running" and Stop belong to a part that isn't planned (ADR 0085, point 9). Leave them out of the
comparison.
