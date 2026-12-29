# Design delta, 2026-12-29: selecting, commands, Markdown, a model that answers, and the first real run

Answers DQ-486 to DQ-552, and DQ-440, DQ-441 and DQ-484 again. Each is **As built** or **Change**.

Frames: `AnsweredForYou`, `Findings`, `RunAnswers` (answer sheets) and `ChangesWindow` (a screen, 1440 by 900). All four are new, so nothing the app is
measured against has changed and nothing waits in `queued/`. Where a text and a frame disagree, the frame wins. One exception: in DQ-440 the first sentence
is the built one, whatever the frame has.

## What the build has to change

1. **Selecting:** the model line is text (486); Ctrl+A takes the diff alone (488) and the file alone (495); the gap in a diff is marked in a copy (491); Ctrl+C in a
   dialog's field (492); the copy notice moves up while a dialog is open (494); "- " for every list (496); Tab in a dialog (539).
2. **Settings, Projects:** a line under the empty field (500); no reviewer suggestion in the card (501); one place for a folder without git (502); the Remove dialog (503).
3. **Refusals:** pairs (506); a shorter git sentence (507); the opened row says all of it, once (534).
4. **Commands:** "Found 3, no check" (511); how a long search is cut (512); the network card's quiet line (513).
5. **Markdown:** the image's address (515); "Image:" for one inside a link (516); the tooltip (517); "Copied" (518); the address box's edge (519).
6. **Answered for you:** the chip's border and marks (526); its list in points, folded once on (527); the warning in points (529); the card's order (530); the
   sites line (531); why it always asks (532); the list of answers (548).
7. **Steps and commits:** marks before the word (536); "Says it failed" (537); "Draft it" for a pull request alone (533); the hooks refusal in points (440).
8. **The first real run:** the whole window (541, 545), the file view's switch (544), findings (546, 547), the waiting message (549), tokens (550), a tick for each file (551),
   commands for each project (552).

## Infosec first

These say something about safety. The words are proposals until infosec confirms them: **DQ-440, 441, 500, 506, 507, 515, 527, 529, 531, 532, 534, 541, 544, 551, 552.**
The ones to look at hardest:

- **DQ-551.** Leaving a file out means the review no longer covers the commit. Nothing may treat a part of a reviewed tree as reviewed.
- **DQ-544.** A formatted file can look different from its source. So what a person judges opens on Source.
- **DQ-541.** A request is never answered from the bar in the whole window.
- **DQ-527, 529.** Every fact of the built text is kept; only its shape changed.

## For the owner

- **DQ-551** changes what a commit is: until now it was everything the thread changed.
- **DQ-544** changes DQ-198, which kept every opened file as raw text.
- **DQ-545** changes the Changes panel too, not only the whole window.
- **DQ-515** changes how ADR 0084, point 4 is drawn. The address stays on the screen.

## Selecting text in cards, Changes, files, stages and dialogs

- **DQ-486. Change, in part.** The model line is text, as it tells you something you may want to paste. The line that folds rounds is a button and stays passed over.
- **DQ-487. As built.**
- **DQ-488. Change.** With the keyboard in the diff, the diff alone, with each file's name line. The status and the notes can still be dragged over.
- **DQ-489. As built.** A name that opens something is a button. What it opens is text.
- **DQ-490. As built.**
- **DQ-491. Change.** The copy has a line `@@ line 214` there. An empty line looks like code that is all there.
- **DQ-492. Change.** As in the thread: the field has it when something in the field is selected, otherwise the dialog's selection has it. Never for a password field: there it
  copies nothing.
- **DQ-493. As built.** Ctrl+A does it.
- **DQ-494. Change.** While a dialog is open, the notice stands at the window's upper edge, 12 px in, so it never lies over a button at the foot. Same words, same 6 seconds.
- **DQ-495. Change.** The file alone. The path can be dragged over.
- **DQ-496. Change.** "- " in both. It is what other programs read as a list.

## Commands, the sandbox, the network and Settings

- **DQ-497. As built,** words included. Frame: `RunAnswers`.
- **DQ-498. As built.** Two lines are fine; the facts matter more.
- **DQ-499. As built.**
- **DQ-500. Change.** Yes, under the field: "It starts empty, as the line above isn't yours. Type or paste what you want to run."
- **DQ-501. Change.** No. Settings accepts nothing, so a suggestion there leads nowhere. It stands where the review rule is chosen, behind Change.
- **DQ-502. Change.** "My checkout" as plain text, with no list, and "New worktree needs a git repository." under it.
- **DQ-503. Change for the dialog;** the empty list is as built. Title: "Remove saffron from Saffron?" with the project's own name. "The folder and its files stay." Then what
  goes, one point each: "Your own commands for it", "Its review rule", "What you accepted for it". Leave out any that isn't there. Cancel has the focus; Remove is a
  `danger` outline.
- **DQ-504. As built.**
- **DQ-505. As built.**
- **DQ-506. Change.** Pairs, 74 characters at most each. The opened row keeps the whole text.

  | Reason | What is in the way | What to do |
  |---|---|---|
  | Protected path unsafe | A protected folder in this thread's folder is a link, missing or moved. | Look at what changed it, and put it back. The file tools still work. |
  | Folder too large | Saffron couldn't check this thread's folder for sockets: it is too large. | It holds over 1,000,000 files, or folders nested deeper than 256. |
  | Scope unavailable | Saffron couldn't keep a network run from this computer's desktop sockets. | Run it without the network. |
  | Scope wrapper writable | Saffron's own files are in a folder commands can write. | Run it without the network. |
  | Sandbox missing | bubblewrap (bwrap) isn't installed. | Install it, then try again. The file tools still work. |
  | Sandbox too old | The installed bubblewrap (bwrap) is too old. | Update it, then try again. The file tools still work. |
  | libseccomp | libseccomp isn't installed, or is too old. | Install or update it, then try again. The file tools still work. |
  | Namespaces off | The system doesn't allow user namespaces. | The file tools still work. |
  | Unsupported system | Saffron doesn't run agent commands on this system yet. | The file tools still work. |
  | Check failed | Saffron's sandbox failed its check. | The file tools still work. |
  | Home unknown | Saffron doesn't know the home folder, so it can't hide it. | The file tools still work. |

  Denied by the user has no pair: the word "denied" says it.
- **DQ-507. Change.** "Saffron couldn't tell what this does with git, so it didn't run it." 67 characters.
- **DQ-508. As built, yes:** the same two lines, with the word "unknown". It ran, so nothing may say that it didn't.
- **DQ-509. As built.**
- **DQ-510. As built.** The two come from different places, and that is what you judge.
- **DQ-511. Change.** "Found 3, no check", in `warn` when the workflow needs one, with the second line that `CommandRows` has. Otherwise "Found 3".
- **DQ-512. Change.** The pattern is cut at its end; "in *.cs" and "not in .git" after it stay whole. A long path is cut in its middle, as every path is.
- **DQ-513. As built, with a place:** one quiet line right under the command, 12 px `text-secondary`: where it starts, then the commit note. Frame: `RunAnswers`.

## Replies as Markdown

- **DQ-514. As built,** 600 in both. The second drawing was a slip.
- **DQ-515. Change.** The address stands after the link, not in it: Geist Mono 12, `text-secondary`, in brackets, whole. Only the words are pressed. Frame: `RunAnswers`.
- **DQ-516. Change.** Yes: "Image: " in `text-secondary` before the link, outside what is pressed, as for any other image.
- **DQ-517. Change.** Under the link's last line.
- **DQ-518. Change.** Outside the table, 8 px right of its own edge. Where the table leaves less room than the word needs, at the right end of the row, as built.
- **DQ-519. Change.** The edge comes back: 1 px `border-color`, in every theme. My sheet was wrong to leave it out.
- **DQ-520. As built.**
- **DQ-521. As built.** It wasn't left out on purpose.
- **DQ-522. As built,** Geist Mono, as every site name.
- **DQ-523. As built.** It was only there to show the selection's ink. The message box colours no words.
- **DQ-524. As built.**

## Three answers again

- **DQ-440. Change, in shape only.** You're right that my reason was untrue. The built first sentence stays, then "You can't commit without hooks here." at 600, then two points: "Saffron
  won't run them, and git's settings have a hook too, which Saffron can't leave out." and "Look at what changed, then start a new thread or commit from a terminal, where
  they run." For a push: "push" in both places. All in view, nothing behind Why.
- **DQ-441. As built,** both pairs, and the same for Push. They say what happened and what a press does now.
- **DQ-484. As built, your rule.** Only a value that the workflow reads, or "Blocked"; otherwise "Handed off" and "Done". Green only when it met the condition. **Stages uses
  the same rule and the same words.**

## A model that answers command approvals

Frame: `AnsweredForYou`.

- **DQ-525. As built,** all three names. They say what happens without naming a thing the user has never heard of.
- **DQ-526. Change.** The chip is enough if it can be seen without reading it: while it is on, its border is `accent`. "not tested" is in `warn`. "Asks you · …" has the
  warn triangle before it and the plain border, as nothing is answered for you then. "Saffron is still saving your choice." as built.
- **DQ-527. Change.** The order is right. The explanation is four points, whole while the switch is off, as that is when it is read. Once on, it folds under "What is sent, and
  what it can't do", and "What it answered: 14" stands under that.
- **DQ-528. As built.**
- **DQ-529. As built,** title, words and buttons. Change: what can happen is two points.
- **DQ-530. Change, the order:** the command, what the agent says, why it is yours (the info icon), what the model says, "Refused for you before this". Both quotes have the
  rule at their left, so neither reads as Saffron's words. Each refused command has its reason under it.
- **DQ-531. Change, one line.** "deciding for you" in `warn` with the working dot. The sites: "It could reach api.github.com, and your package registries." in `text-secondary`.
  "Refused for you: …" as built.
- **DQ-532. Change.** Yes, one line with the info icon, only while the switch is on: "This kind of request always comes to you: " and one of
    - "it runs a script of a skill."
    - "it is a command from this repository that you haven't accepted."
    - "it may publish something."
    - "it may send something out."
    - "it is too long, or holds characters shown as codes."
    - "Saffron can't tell all that it would reach."

  Never which rule in detail: the agent doesn't see the card, but the user may paste it.

## From building the answers of 2026-12-28

- **DQ-533. Change.** "Draft it" stands beside "Not drafted yet.", as a link, and starts the pull request's text alone.
- **DQ-534. Change.** Open, the two lines go, and the box says all of it: the text the agent read, whole, then what to do. Nothing is said twice and nothing is lost.
- **DQ-535. As built.** The first word says who decided, also when all went well.
- **DQ-536. Change.** The mark goes with the colour: the check before `ok`, the cross before `danger`, the triangle before `warn`, none before `text-secondary`.
- **DQ-537. Change, where the workflow reads that value:** "Says it failed", with the triangle, in `warn`. Elsewhere as built.
- **DQ-538. As built.** Part of a quote is just words.
- **DQ-539. Change.** Yes, as in a thread.
- **DQ-540. As built.**

## From the first real run

- **DQ-541.** Frame: `ChangesWindow`. The rail stays; the side panel, the thread and the composer make room. The header holds "Changes", the thread's name, the scope, Commit and the
  button back. The list of files is 300 wide at the left. The button is the last one in the panel's header, 30 px, no edge, with its key in the tooltip. Escape goes back, to
  where the thread was, unless a menu, a dialog or a selection takes it first.
  **A waiting request** is a bar under the header: the diamond, its title, one line of what it is about, and "Show it", which goes back to the thread with the card in view.
  It is never answered from the bar. At 960 wide the list is 220.
- **DQ-542. As built.** The cross. The pill keeps its name; its tooltip and accessible name say "Reviewer, round 1: changes requested". Once the next round begins it is an open
  ring again. Frame: `Findings`.
- **DQ-543. As built.**
- **DQ-544. Change.** Formatted and Source at the right of the title. The text is a reply's: its styles, 720 at most, in the middle; Source takes the whole
  width. Links ask as they do in a reply, and no picture is loaded. **An agent, a skill, or any file shown so that you can judge it opens on Source.** The choice lasts
  until the dialog closes.
- **DQ-545. Change.** One long view, in the panel and in the whole window: all files under each other, each with a header that stays at the top while its file is in view, and
  folds it. The list marks the file in view, and a press jumps. A deleted file and one over 1,000 lines start folded, the long one with its count. A file is read
  when it comes near.
- **DQ-546. Yes, as rows in one box,** not a card each: ten cards would bury the thread. Frame: `Findings`. The count on top, by severity. High in `danger`, medium in `warn`,
  low in `text-secondary`, always as a word. The file is pressable and opens in Changes at its line, or in the file view if it didn't change. All that are high
  or for you show, and three at least; then "Show 2 more". An agent whose list has no such fields gets today's look.
- **DQ-547.** One card: "The reviewer has 2 questions for you", numbered, each with its file and its own box. The button counts: "Send 1 of 2 answers", "Send 2 answers". It is
  dimmed until there is one. An empty one goes back as "not answered". Stop is ghost.
- **DQ-548.** Frame: `AnsweredForYou`. A third view of the right panel, "Answers", there once something was answered, and opened from the chip's list. On top the count
  by outcome and the model. All, Refused, Left to you, Network. Each row: time, mark, command, reason, and the sites if any. A press goes to the command.
- **DQ-549.** Frame: `RunAnswers`. A row over the box, "Goes in after this step", the words on one line, Edit and Remove. Edit puts them back in the box. The button says
  "Send next" while the agent works. Several go in in order, each its own row; past three, the rows scroll. If the step stops, they wait there and nothing is lost.
- **DQ-550.** Frame: `Findings`. In the header "1.24M tokens", 11 px mono in `text-secondary`, the first thing to give way. Pressed, it lists the steps, their rounds and models, and
  "Answered for you" on its own line. In Stages the number is at the right of its row. "about $3.10" after the total only with an API key.
- **DQ-551.** Frame: `RunAnswers`. A tick for each file, all on. Under them "2 of 3 files. package-lock.json stays changed in the folder." The review: "reviewer passed all 3 files
  together, not these 2 alone.", with the triangle, and Commit is dimmed as after a change, with Commit without review beside it. Open review comments are a line there with "Show
  them"; they don't hold a commit back. With no file ticked, Commit is dimmed: "Tick a file to commit."
- **DQ-552.** Frame: `RunAnswers`. A heading for each project, its folder and its kind; the repository's own is "Top folder". With one project there are no headings. A check
  says "Covered: web/." and, in `warn`, "Not covered: the top folder (.NET), which changed in this round." It stays "done": nothing failed, but it isn't hidden either.
