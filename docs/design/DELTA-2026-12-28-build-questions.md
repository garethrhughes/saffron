# Delta 2026-12-28: what building the answers brought up, DQ-412 to DQ-485

**As built** means that it stands. **Change** says what is different. Pictures of the changes that need one are in `BuildAnswers.dc.html`, on the
canvas page **Answers 2026-12-28**. Where a text and a frame disagree, **the frame wins**. For what it draws, this sheet wins over older frames.

## What the build has to change

1. **Connections:** a project's name keeps its own letters in a heading (DQ-412); a row shows its reason (DQ-413); a plain card's input has a
   heading and Copy (DQ-421); "allowed once · failed" (DQ-424); "•" for every point (DQ-429).
2. **Tool rows:** 14 above and under a box (DQ-431); a pattern is cut at its end (DQ-432); a call's lines go while it is open (DQ-462).
3. **Threads:** the square in the side panel (DQ-433); the empty Done list's words (DQ-434); "Not drafted yet." under the pull request's fields
   (DQ-437); a notification for a thread that Saffron stopped (DQ-438).
4. **Committing:** two sentences about hooks (DQ-440, DQ-441); "2 earlier commits" (DQ-445).
5. **The terminal:** lines that were let go are a notice (DQ-452); Escape in the menu gives the keys back to the shell (DQ-458).
6. **Selecting:** "> " before a quote (DQ-460); "the whole thread" in the notice (DQ-465); one height in a line (DQ-466); Shift with an arrow can begin
   a selection (DQ-467); Tab goes on from the text that was pressed (DQ-468).
7. **Loops and stages:** the triangle for a review that didn't happen (DQ-478); "What it said" may be higher in a high window (DQ-479); the step's
   own outcome on its header (DQ-484); "Skipped: nothing to commit or push." (DQ-485).

**For infosec first:** DQ-438 (what a notification says), DQ-440 and DQ-441 (that the sentences are true), DQ-458 (the keys go back into a shell), DQ-479 (the
limit that they set).

**Confirmed by the owner** (Gareth Hughes, 2026-12-28: "yes it should notify you"): DQ-438. It changes point 13 of ADR 0077, which needs an amendment.

## Connections

- **DQ-412. Change.** "PROJECT · My Website": the word is in capitals, the name is as it is written, 11 px, weight 600. Capitals can make two names look the same.
- **DQ-413. Change.** The second line is the state, a colon and the short reason of DQ-425, on one line that ends in "…"; the whole in the tooltip. A reason that only
  repeats the state is left out ("Sign in needed").
- **DQ-414, DQ-415, DQ-416. As built.** The chip's cross is how an agent is taken off; the frame lacked it.
- **DQ-417, DQ-418, DQ-419, DQ-420. As built.** With several keys waiting, each has its own Replace.
- **DQ-421. Change.** Yes: "Input" and Copy, on the plain card too.
- **DQ-422, DQ-423. As built.** The rule and 11.5 are right: they are the tool rows' own.
- **DQ-424. Change.** Who allowed it leads, as on a command's row: "allowed once · failed", "always allowed · cut off".
- **DQ-425. As built.** I read all of them. One change: "its site doesn't let you do this" for "its site doesn't allow you this".
- **DQ-426, DQ-427, DQ-428. As built.** The card is what is there now, so it needs no "Now".
- **DQ-429. Change.** "•" everywhere. "·" stands between parts of a line elsewhere, so it is no mark for a point.

## Tool rows

- **DQ-430. As built.** Lines under a call start at 52 in every row, so that they line up.
- **DQ-431. Change.** 14 on both sides. The 16 in the delta was wrong; delta and sheet are corrected.
- **DQ-432. Change.** A pattern is cut at its end: its start is what tells it from others. Only a path is cut at its start.

## Many threads

- **DQ-433. Change.** The square there too. The header's word is "Stopped by you". A thread that Saffron stopped keeps what it has.
- **DQ-434. Change.** The filter stays Done. Its empty list says "No thread has finished or been stopped yet."
- **DQ-435. As built**: two raised buttons, Start now first. `ManyThreads` is corrected.
- **DQ-436. As built.** That the line goes at the first touch is fine; it says why the box is empty until then.
- **DQ-437. Change.** "Not drafted yet." under the fields, with no second link: Draft a message starts both.
- **DQ-438. Change,** confirmed by the owner on 2026-12-28. None for a thread that the user paused: they did it themselves. One for a thread that Saffron stopped, as it now waits
  under Needs you and nothing else says so while the window is out of sight. Its words are "Needs you", so no new one is needed.

## Committing, pushing and pull requests

- **DQ-439. As built.** Enabled: Saffron can't know when it was put right, and a button that stays dimmed is a dead end. This replaces what DQ-220 said of it.
- **DQ-440. Change.** The second part says why there is no button: "It is set in your git settings, so Saffron can't leave it out for one commit. Start a new thread, or
  commit from a terminal." If that isn't the reason, keep the built words and tell me what is.
- **DQ-441. Change.** With the warn triangle: "Nothing was committed yet: the hooks are as they were again." then "There is nothing to leave out. Press Commit again." For a push: "Nothing was
  pushed yet: …" and "Press Push again."
- **DQ-442, DQ-443, DQ-444. As built.**
- **DQ-445. Change.** The last commit, as built, and over it one quiet line for the others: "2 earlier commits". The thread has a row for each.
- **DQ-446, DQ-447, DQ-448. As built.**
- **DQ-449, DQ-450. As built.** The message box is the right thing to keep.

## The terminal

- **DQ-451. As built,** 24. `WsTerminal` is corrected.
- **DQ-452. Change.** A notice in the row of DQ-404, with the info mark: once for each shell, when the first lines go, until it is dismissed. The heading then has only the
  folder and the state.
- **DQ-453, DQ-454, DQ-456, DQ-459. As built.**
- **DQ-455. As built**: no program's name. The sheets and `WsTerminal` are corrected.
- **DQ-457. As built,** 11.5. `TerminalMessages` is corrected.
- **DQ-458. Change.** Escape gives the keys back to where they were when the menu opened, as every menu does. It is the user's own key, so AC-10a of feature 0045 holds. The
  Escape itself, and one that is held, never reach the shell.

## Selecting and copying

- **DQ-460. As built** for bullets, tasks and inner items. **Change:** a quote has "> " before each line, once for each level, or nobody can tell the quoted words from the agent's.
- **DQ-461. As built.**
- **DQ-462. Change.** Yes: the lines under a call go while it is open. An opened call then gives its lines once.
- **DQ-463. As built,** place and time. The look: 8 above the message box and in the middle, `panel-bg`, a 1 px line, corners of 8, 12.5 px. Pointing at it keeps it. A screen reader hears it, and it
  never takes the focus.
- **DQ-464. As built.** The info mark when all was copied; the warn triangle when nothing was, or not all.
- **DQ-465. Change** after Ctrl+A only: "Copied the whole thread, 5,120 lines." Else lines are right.
- **DQ-466. Change.** One height for all that is selected in a line: the line's, 20 in a call.
- **DQ-467. Change.** Yes. With a paragraph in focus and nothing selected, Shift+Right begins at its first letter, Shift+Down takes its first line, Shift+End takes it whole. Nothing shows
  before the first key but the paragraph's focus ring; then the selection shows itself. Up and Left do nothing there.
- **DQ-468. Change.** The window remembers where the press was, and Tab goes to the next stop after it, Shift+Tab to the one before. Nothing in the thread takes the focus from the press itself.
- **DQ-469, DQ-471. As built.**
- **DQ-470. As built.** The terminal keeps its own beside the thread's; the delta is corrected. Ctrl+C is for the one where the keys are.

## The right-click menu

- **DQ-472. As built.** Both are wanted, and the names are right.
- **DQ-473, DQ-475, DQ-477. As built.** The sheet has 240 now.
- **DQ-474. As built**: the words between two calls. The last such part is mostly the answer itself, and Select all or a drag takes the rest.
- **DQ-476. As built.** A code block is better than what the delta said, which is corrected.

## Loops, stages and workflows

- **DQ-478. Change.** Yes, all three have the triangle. Infosec is right: only an approval is without one. In words: "Security review: skipped", "Security review: didn't run" and "Security review: ran, and
  gave no answer"; keep the built words where there are some.
- **DQ-479. Change.** 188 where the window is under 800 high, else 320, as other boxes have. In every size the sentence and the buttons under it have to be in view with it; if they
  aren't, the box gives way.
- **DQ-480. Done.** `RunView` and `StagesDetails` say "skipped, branch not taken".
- **DQ-481, DQ-482, DQ-483. As built.** No count is better than one that may be wrong.
- **DQ-484. Change.** Yes, and "Approved". It is the word that Stages has for the step (DQ-191): an agent's own value, with spaces for underscores and a capital first. `ok` when it met the
  loop's condition, `danger` when its value is marked as danger, `warn` for Blocked, else `text-secondary`. "Handed off" and "Done" stay where an agent gives no such value.
- **DQ-485. Change.** "Skipped: nothing to commit or push."

## Corrected frames

`ManyThreads`, `StagesDetails`, `TerminalDrawer`, `TerminalMessages`, `TextSelection` and `ToolRows` are answer sheets and are in their place. `WsTerminal` and `RunView` are screens, so they wait in
`queued/round-h/` with their references. The app draws both already as they are now.
