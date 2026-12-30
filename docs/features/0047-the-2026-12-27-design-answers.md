# 0047 — The design answers of 2026-12-27

**Date:** 2026-12-27
**Status:** In build. The answers come in rounds, one area at a time; each round is a part here, built, reviewed and merged by itself. Rounds are built one after the other, in the order they came (owner, 2026-12-27: "commit them but queue them up after the first set of answers"). Later that day: "Start what you can in parallel". So B, C and F are built side by side, each on its own branch; D, E and G touch the same thread rows as feature 0048 and wait for it.
**Asked for by the owner** (Gareth Hughes, 2026-12-27): "Design answers are being dropped into the codebase, can you handle them as they come in"
**Specification:** each round's delta in `docs/design/`, and its frames. Where the two disagree, the frame wins, except where the delta says otherwise.

| Round | Delta | Questions | Status |
|---|---|---|---|
| A, connections | [DELTA-2026-12-27-connections-answers](../design/DELTA-2026-12-27-connections-answers.md) | DQ-289 to DQ-342, DQ-345 to DQ-353, DQ-372 to DQ-390 | Built 2026-12-27; code review PASS WITH COMMENTS, infosec APPROVED, both of 0bdf1dd2: see "As built" below |
| B, committing, pushing and pull requests | [DELTA-2026-12-27-commit-answers](../design/DELTA-2026-12-27-commit-answers.md) | DQ-200 to DQ-206, DQ-210 to DQ-225, DQ-240, DQ-243 to DQ-259, DQ-271, DQ-277 to DQ-280, DQ-285, DQ-288 | Built 2026-12-27; code review BLOCK (three Majors) and infosec REQUIRES CHANGES (words), both of c4c4ba53, fixed; both again of f9d986f6, 2026-12-28: PASS WITH COMMENTS, APPROVED WITH COMMENTS, infosec's three points fixed: see "Round B: as built" below |
| C, the terminal | [DELTA-2026-12-27-terminal-answers](../design/DELTA-2026-12-27-terminal-answers.md) | DQ-391 to DQ-411 and the unnumbered items of 0044 and 0045 | Built 2026-12-27; code review PASS WITH COMMENTS, infosec APPROVED WITH COMMENTS, both of 66cef7d1, their points fixed: see "As built" below |
| D, commands, the sandbox and the network | [DELTA-2026-12-27-commands-answers](../design/DELTA-2026-12-27-commands-answers.md) | DQ-226 to DQ-234, DQ-237 to DQ-239, DQ-241, DQ-242, DQ-270, DQ-272 to DQ-276, DQ-282, DQ-286 | Built 2026-12-28; code review BLOCK (one Blocker, five Majors) and infosec REQUIRES CHANGES (documents), both of 1d30af1d, fixed; both again: infosec APPROVED WITH COMMENTS, code review of the last change BLOCK (one Major: a dead folder held up every project's review rule), fixed in e6e936ef: see "Round D: as built" below |
| E, loops, stages and workflows | [DELTA-2026-12-27-loops-answers](../design/DELTA-2026-12-27-loops-answers.md) | DQ-207 to DQ-209, DQ-235, DQ-236, DQ-281, DQ-283, DQ-284, DQ-287 | Built 2026-12-28; code review PASS WITH COMMENTS, infosec APPROVED (499b2b46) |
| F, many threads | [DELTA-2026-12-27-threads-answers](../design/DELTA-2026-12-27-threads-answers.md) | DQ-260 to DQ-269 | Built 2026-12-27; code review PASS WITH COMMENTS, infosec APPROVED, both of c892495e: see "As built" below |
| G, replies as Markdown | [DELTA-2026-12-27-markdown-answers](../design/DELTA-2026-12-27-markdown-answers.md) | DQ-343, DQ-344, DQ-360 to DQ-371 | Built 2026-12-28; code review BLOCK (two Majors) and infosec APPROVED WITH COMMENTS, both of aa692fbf, their points fixed; then code review PASS WITH COMMENTS and infosec APPROVED WITH COMMENTS, both of 1d61cb73: see "Round G: as built" below |
| H, what building the answers brought up | [DELTA-2026-12-28-build-questions](../design/DELTA-2026-12-28-build-questions.md) | DQ-412 to DQ-485 | Built 2026-12-29 in two halves: reviewer and infosec passed both; the notification of DQ-438 is a commit of its own, merged once the owner accepted the addition to PIA 0006 (2026-12-29) |
| I, selecting, commands, Markdown and the approving agent | [DELTA-2026-12-29](../design/DELTA-2026-12-29-first-run-and-approvals.md) | DQ-486 to DQ-540, and DQ-440 and DQ-441 again. DQ-484, DQ-536, DQ-537 and DQ-541 to DQ-545 are built in [feature 0050](0050-see-the-changes.md); DQ-526 to DQ-532 and DQ-548 with part 5 of [ADR 0088](../decisions/0088-the-fixes-from-the-first-real-run-come-before-slice-8.md), DQ-552 with part 3, DQ-546, DQ-547 and DQ-551 with part 6, DQ-549 and DQ-550 with part 7 | Built 2026-12-30; code review BLOCK (one Major, the dialog that removes a project), fixed, then PASS WITH COMMENTS of 365b2505, its points fixed; infosec APPROVED WITH COMMENTS of 4559d202, its points fixed; PIA 0010's addition accepted by the owner, 2026-12-30: see "Round I: as built" below |
| Tool rows | [DELTA-2026-12-27-tool-rows](../design/DELTA-2026-12-27-tool-rows.md) | none: a fault from the owner's screenshot | Built 2026-12-27; code review PASS WITH COMMENTS, infosec APPROVED WITH COMMENTS, their points fixed: see "As built" below |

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

**As built** (2026-12-27):

- **The sign-in dialog** is 520 wide, as drawn, and 600 only where its details would get too little height. The warnings of who gets the access are never something to scroll to (feature 0043, infosec B-1 and B-3).
- **A dialog's button outside the window is a defect in every frame**, listed or not: `check-geometry.sh` fails it.
- **What counts as seen is what was drawn.** A box's scroller had a colour, which GTK painted over 40 px at each of its ends, and its height counted room GTK doesn't scroll to. The drive `connection-read` (`check-slice2b.sh`)
  reads 60 numbered lines by Page Down, Show it and the wheel, and in an opened row, at both sizes: each line has to have been whole in the pixels before anything allows.
- **A title has to be seen only on a connection's card**, where it names the agent and the connection. A command that is whole in view isn't held for its title.
- **An opened call says who allowed it**, also where nothing of it was kept.
- **A connection's opened row is as high as its boxes**, whose texts wrap; every other tool row's height is still counted, never measured.

**Open questions for the designer, DQ-412 to DQ-429** (built as said here):

- The page
  - **DQ-412.** A project's name in a list heading is in capitals, as the heading is. Is that right for a name?
  - **DQ-413.** A list row gives its reason in its accessible name only. Is that enough?
  - **DQ-414.** Left over's page stays open, with "Nothing is left over any more."
  - **DQ-415.** An agent's chip keeps its cross, which the frame doesn't have.
  - **DQ-416.** A tool's description folds at 125 characters or two lines.
- Add, and values
  - **DQ-417.** The keyboard begins in Name, though Transport stands first.
  - **DQ-418.** Each refused folder has a warned card, and the reason line above them is hidden then.
  - **DQ-419.** "Enter a key" shows only when exactly one kept key waits.
  - **DQ-420.** The client id is entered in a second card, under the sign-in card.
- In a thread
  - **DQ-421.** DQ-313 gives each box a heading and Copy; the frame's plain card has neither on its input. Should it?
  - **DQ-422.** "The project's whole name: …" is the build's sentence, for a name cut at 30 characters.
  - **DQ-423.** An opened row's boxes are indented in the block. Its tail keeps the command rows' rule and 11.5; the frame has no rule and 12.5.
  - **DQ-424.** "failed" and "cut off" don't say who allowed the call; the opened row does.
  - **DQ-425.** The 45 short reasons (`ConnectionCodes.Reason`) are the build's words.
- A project's file, and Import
  - **DQ-426.** "Before, as you accepted it" stands at the end of the card, and there is no "Now" heading.
  - **DQ-427.** "Undo", "… goes to your keychain when you add this one." and "… is added as it is." are the build's words.
  - **DQ-428.** The room said to be left is what remains after what is chosen.
  - **DQ-429.** Points are marked "·", and "•" in a warned box.

## Round B: committing, pushing and pull requests

- **B-1.** First the files in [`docs/design/queued/round-b`](../design/queued/README.md) go to their place, with the workflow strip at 46 and `WsDone` as corrected, since its reference has changed; then the other changes of the delta.
- **B-2.** The words under "Words that need a second look" wait for infosec (AC-5).
- **B-3.** Commit without hooks and Push without hooks (item 2, issue #72): accepted by the owner, 2026-12-27 ("Yeah"). They are built as [ADR 0075, amendment 8](../decisions/0075-slice-5b-publish-and-push.md) says, its five points each with a test.
- **B-4.** Nothing here changes when Commit, Push or a pull request is offered, what a review has to cover, or what is refused.
- **B-5.** The review rule's editor writes what the text box wrote, in the user's own settings. A project's own agent never counts without the user's own choice, as today.
- **B-6.** No setting's value, address, token or message is logged. A refusal shows a setting's name, and its value only where it does today.

### Round B: as built

Built 2026-12-27, its reviews' points fixed 2026-12-28. Every item of the delta is built; the Review rule row in Settings › Projects came with its page, in round D.

- [x] The files in their places (B-1).
- [x] Amendment 8: Commit without hooks, Push without hooks (B-3; delta 2).
- [x] A refusal in three parts, with Read them again; the worktree refusals: new thread, delete, merged and kept (delta 1, 12).
- [x] The review rule in rows, Add it / Don't add (delta 3, 4). Its row in Settings › Projects came with round D.
- [x] The waiting strip, the warnings' strip, the publish stop's strip, the progress in the footer (delta 5, 6, 10).
- [x] The switches, the pull request's fields, the saved token's line, the token dialog, "This branch" (delta 7, 8, 9, 11).
- [x] The workflow strip at 46 and WsDone's geometry (delta 13).
- [x] The guards of the frames that moved, pinned again (`tests/fidelity/*.reference.json`).
- [x] The final checks: solution tests, geometry in three themes, 960 by 640, the keyboard.

**The reviews of c4c4ba53, 2026-12-28.**

- **Infosec: REQUIRES CHANGES.** The mechanism of ADR 0075, amendment 8 is approved. What had to change were words, and:
  - [x] L-1: while changed hooks are refused, no line says that hooks run.
  - [x] L-2: a project's own reviewer is marked "project" wherever the rule is said.
  - [x] L-3: a held key can't press Commit or Push without hooks.
  - [x] L-4: "without hooks" and "without review" are in the warning colour in "This branch" too.
  - [x] A publish step's output (`without_hooks`), its row in Stages and its report say when the hooks were left out; a guard finds any other place that sets it.
- **Code review: BLOCK, three Majors.**
  - [x] A commit without hooks asks for the tree that was refused, not one read since: held by a test, with and without review.
  - [x] A push without hooks opens no pull request, whatever the switch says: held by a test, and by the engine too.
  - [x] At 960 by 640 the fullest publish stop left the body 31 px, and none with the GitHub Actions warning. The body now keeps 134, the whole message box, and the warnings, the
    waiting line and the refusal scroll together above that. Their lines are still whole (DQ-225). A refusal is brought into view as it comes, and a publish step's two answers never
    scroll. Nothing in the panel waits for a line to have been in view, so nothing counts as read by it.
  - [x] Found in its drive: each key typed in the message sent the panel back to its top, with the box out of view. The correction that puts a composer's scroller back
    (`EditorDoesNotGrowWithItsText`) took the whole panel for the box's own scroller. It now takes only one around the editor alone, in every page with a box of many lines.
  - [x] Minors: unsaved rows of the rule are kept by Add it, Don't add and Change; Push without hooks is disabled where the state read after the refusal has nothing to push; Why, Add,
    Remove and Choose start a held draft, as every press on the panel.

**Found, not fixed (from feature 0036):** on Linux nothing raises `Focused` or `Unfocused` for a text field, so a pull request's title and body aren't drafted again when the
message box is left or the title is entered; `KeyboardFocus.SetLeft` would do it for the first.

**The words (AC-5)** are the frame's, changed as infosec settled them. There is one set of them: the switches of `SecurityWords` and the built forms are gone.
Always visible, without a press: that nothing was done, the setting's name, git-lfs's host, the way out, what Commit or Push without hooks leaves out, and that hooks run in a terminal.
Behind Why: where the program or the file lies and that git would run it as the user, the PATH folders left out, git's own reason, and the special cases of the settings file.

**Decided on the way:**

- **A commit without hooks never pushes, and a push without hooks opens no pull request** (ADR 0075, amendment 8). The user presses for each.
- **A refusal is a part of the strip over the footer**, as wide as the panel, not a card 420 wide with a corner radius: over the footer there is no room beside it.
- **The review rule stands above the switches while it isn't met**, where it holds the commit up, and under them once it is.
- **`ReviewRuleEditor` knows nothing of the Commit panel**: it is given the rule, a list of agents and what Save and Cancel do, so round D can put it in the opened project (D-7). Settings ›
  Projects still says "Not in this version yet.", so its row waits for that round.
- **Only an agent chosen under "This project" is the project's own (B-5).** An agent that can't start now can still be named in a rule, with its reason in the list. The assistant and workflows aren't listed.
- **A condition is checked by the engine's own rule as it is typed** (`IReviewRules.CheckAsync`, which reads and changes nothing); Save waits for the answer about what the rows say now.
- **A suggestion shows each reviewer's condition**, with the agent's name before it when there are several, as what is accepted must be read first (feature 0020, AC-1).
- **A refused worktree names the git setting at fault** to the user only (`hook.lint.command`). It isn't logged, stored or given to an agent.
- **`check-commit-panel.sh`** goes through the panel, the rule, the hooks refusal and the pull request's fields from the keyboard, at both sizes,
  and the fullest publish stop: typing in the message, the strips from the keyboard, Commit without hooks from either side.

**Open questions for the designer, DQ-439 to DQ-450** (built as said here):

- **DQ-439.** After "no name or email" Commit stays enabled, as Saffron can't see that it was put right. Should it be dimmed?
- **DQ-440.** Where a changed hook sits in git's settings, no button to go without it is offered. Should the refusal say why?
- **DQ-441.** What should it say when the hooks turn out to be as they were, so that nothing is left out?
- **DQ-442.** The refusal is a part of the strip over the footer, as wide as the panel, not a card 420 wide. Is that right?
- **DQ-443.** The review rule stands above the switches while it isn't met, under them once it is, and is hidden with nothing to commit. Is that right?
- **DQ-444.** The saved token's line stays in the body when an offer button stands in the footer. Is that its place?
- **DQ-445.** "This branch" lists only the thread's last commit. Should it list more?
- **DQ-446.** The row Remove the worktree is hidden when there is nowhere to push. Is that right?
- **DQ-447.** A new reviewer's row says "Choose an agent" before one is chosen.
- **DQ-448.** Several suggested reviewers' conditions are shown as "agent: condition", one to a line.
- **DQ-449.** At 960 by 640 with every strip shown, the body keeps the message box (134 high), and the warnings, the waiting line and the refusal scroll together above it. Is that the right thing to give way?
- **DQ-450.** "The workflow waits for you to publish" wraps beside its two buttons at that size. Is that acceptable?

## Round C: the terminal

- **C-1.** First the files in [`docs/design/queued/round-c`](../design/queued/README.md) go to their place, with `term-danger` taken out of the generator's derived roles. Its colours don't change.
- **C-2.** The ten changes of the delta, in its order. `npm run dev`, "1 running" and Stop in `WsTerminal` are left out of the comparison (ADR 0085, point 9).
- **C-3.** Infosec looks at the keys that no longer reach the shell (DQ-399, DQ-400) and at reasons drawn as points (DQ-405) before they are built. A full-screen program still gets the scroll keys.
- **C-4.** Send selection to thread attaches and never sends. A code such as `\u{0430}` is coloured from positions Core gives, not by looking for it in the text.
- **C-5.** No key, selection, clipboard text or shell output is logged.

**As built** (2026-12-27). Done, each with its tests:

- [x] C-1, the files and `term-danger` (now a role of `tokens.css`, the same values)
- [x] 1 and 2, the bar 36 high and its line, so 37, and the × in its own box; Split's look when on, and dimmed with "Open a shell to split" (DQ-402, 403)
- [x] 3, "Waiting for you" as a pill left of Split (DQ-393)
- [x] 4, scrolling back by key, the thumb and Jump to the end in a shell (DQ-399)
- [x] 5, the shell's menu by right click, the Menu key and Ctrl+Shift+M (DQ-400)
- [x] 6, the bright colours (DQ-401)
- [x] 7, "open in terminal" before the outcome (DQ-394), and 10, "… 2 more lines"
- [x] 8, several reasons as points, and codes in `warn` (DQ-405, 406)
- [x] 9, the line on the rounds card (DQ-411)
- [x] the notice under its own shell's heading, and the lost shell's row without × (DQ-404, 410)
- [x] Code review of 66cef7d1: PASS WITH COMMENTS, its eight points fixed. However the user comes back to the prompt, a Return waits as for a command just seen; with every entry of the menu dimmed the keys wait on the bar; the rest are tests that held too little, and the bar's height above.
- [x] Infosec over 66cef7d1: APPROVED WITH COMMENTS, both points fixed. Select all in a shell is no longer on the primary selection (L-1), and a line of a dialog says nothing of its text by name (L-2). Closed on 9bbc6b1f. Then L-3 (Low), fixed: a Return between the arrival of the picture with the prompt and its painting is dropped too.
- [ ] "In the terminal" in Settings › Keyboard: that page isn't built, so its three rows wait for it

What the "as built" answers' frames had and the build lacked was added too: a spinner before "Ending what runs in your shells…" (DQ-408), "Selected in Shell 1" on a chip, and the reminder in the dialog of its lines (DQ-407).

- **The keys that no longer reach a shell** are Shift with Page Up, Page Down, Home and End while its program uses the ordinary screen, Ctrl+Shift+M, and the Menu key. A full-screen program still gets the first four. The engine, which knows
  the screen, decides at the moment the key is handled, not the view (infosec, IS-1).
- **A code's place comes from what puts it there**: `ShellText` in Core, `SeenText` in the UI. The places go along with each insertion, line end and row cut. A place that holds no code colours nothing, and never costs a character (IS-8).
- **In Run again only the command scrolls.** The reasons, "It runs only when you press Return there." and the buttons are in view at 960 by 640 with every reason and the longest text (IS-7).
- **The rounds card's line** shows while a shell runs that the card's button opened or showed. It goes for good when the last one ends, and isn't on the next card (IS-11).
- **"Selected in Shell 1" isn't sent or kept.** The agent is told what it was told before.
- The words that carry a security fact are the build's, all of them (AC-5).

**Open questions for the designer, DQ-451 to DQ-459** (built as said here):

- **DQ-451.** A control in the drawer's bar is 24 high in `TerminalDrawer` and 25.5 in `WsTerminal`; 24 is built.
- **DQ-452.** "The oldest lines were let go: …" is long. It stands in the heading before the folder, and goes first where there is no room. Is a notice better?
- **DQ-453.** The heading of an ended shell is its folder, then "Ended with code 1 at 14:02.". In a narrow place "you type here" goes first, then the state, never the folder. A screen reader always has all of it.
- **DQ-454.** With Split on, one shell and no command, the other place offers to open a shell.
- **DQ-455.** The foot has "shell: fish" in the sheet. No program's name is shown (feature 0045, AC-13a), so it isn't built.
- The delta says that the lowest bright colour has 5.0 to 1; it is 5.8.
- **DQ-456.** At 140 high only a shell's text gets less room above it. A command's tab is as it was.
- **DQ-457.** "open in terminal" is 12.5 px in `TerminalMessages` and 11.5 in `ToolRows`; 11.5 is built.
- **DQ-458.** Escape in the shell's menu puts the keys on the shell's heading, not in the shell (feature 0045, AC-13); a choice in the menu gives them back. The delta doesn't say.
- **DQ-459.** The dialog of a sent shell's lines says "2 lines", as the shell's number isn't kept.

## Round D: commands, the sandbox and the network

- **D-1.** The twelve changes of the delta. `SettingsProjectCommands` and `SettingsSandbox` are new screens, compared by `check-geometry.sh`.
- **D-2.** The words under "Words that need a second look" wait for infosec (AC-5). What the agent reads of a refusal doesn't change.
- **D-3.** A project's commands in Settings (DQ-242) follow ADR 0074: the order of the sources, nothing written into the repository, and a repository's file or an agent's set accepted only on the card at a thread's start. A command the user enters is theirs, kept in Saffron's own store.
- **D-4.** The Sandbox page moves the registries and folders out of Providers; what they do, their checks and their deny list stay. The switch writes the setting the page writes today.
- **D-5.** On the network card no button is filled, and Run without network comes first. The 250 ms rule for what has to be read holds, for each point of the list too.
- **D-6.** A path in a refusal is shown to the user only, never sent to the agent or logged.
- **D-7.** Round B's review rule editor is the one the opened project shows (DQ-200). If round B put it in the project's card, it moves into this frame's place.

### Round D: words and criteria (infosec, 2026-12-28, before it is built: REQUIRES CHANGES, all taken in here)

Line numbers are of main at 128be8cd. Where a word below differs from the delta, the word below is built and the designer is told.

**Decided on record:** Withdraw acceptance is built with this round. The owner accepted R-085 "for now" on 2026-12-21, with it to come with this page. It clears the stored acceptance of the repository's file or the agent's set; the next thread asks again; threads that have begun keep their copy. The frame doesn't draw it, so its look is a question for the designer. `check` isn't joined across sources, and no default host is added.

Per AC-5, the built words stand wherever this says "Replace", until the replacement is used.

#### Network card
Source: `src/Saffron.Core/Permissions/PermissionEngine.cs`:170-177.

| Designer's words | Answer |
|---|---|
| "This command asks for the network." / "The agent says:" | Confirmed |
| "With the network it can reach:" the internet / your local network / services on this computer, which may let it act as you | Confirmed |
| "The folders the sandbox hides stay hidden." | Confirmed |
| The abstract sockets point | **Replace:** "abstract sockets on this computer, such as the display's, which may let it act as you" (R-078 (a)) |

- The abstract sockets point shows only when `NetworkRunsScopeAbstractSockets` is false (`ThreadEngine.Permissions.cs`:1027-1033).
- The frame leaves out "Starts in …". It stays whenever it applies.

#### "Allow for this thread" card (DQ-230)
- "allowed for this thread · done": confirmed for a project command allowed for the thread. A rule from "Always allow this exact command" keeps its own words.
- The frame leaves out the rule line, the allowance line, the start folder and the last-commit notes (`PermissionEngine.cs`:158, :183, :190, :193). The delta says "As built", so **all of them stay**.

#### Refused rows
Source: `src/Saffron.Core/Commands/ICommandSandbox.cs`:344-566 unless another file is named.

| Case | Answer |
|---|---|
| Outside the folder: "It names a path outside this thread's folder." / "An agent's commands stay inside it." | **Replace both:** "It leaves this thread's folder, or Saffron can't tell where it goes." / "Commands run inside it: use paths inside this thread's folder." Why: `src/Saffron.Core/Permissions/FolderCheck.cs`:5-20 does **not** refuse an absolute path that isn't a `cd` target. It does refuse `popd`, a `cd` to a variable, and text it can't read, none of which need name an outside path. |
| Git unsure, one line (`PermissionEngine.cs`:227) | Confirmed. By my count it is just over the 74-character limit, so let it wrap, never cut it. |
| Git publish (:221) | Confirmed |
| Every DQ-282 socket pair (:449-515) | Confirmed. The session, Saffron-command, .NET, "others" and too-many variants each keep **their own** second line. "Close process N" must never replace "don't close it". |
| Sockets kept closing; check took too long | Confirmed |
| Check keeps running out of time | First line confirmed. **Replace the second:** "The first command 5 minutes after the last check tries it again." (:383) |
| The same, network runs | First line confirmed. **Replace the second:** "Run it without the network, or try again 5 minutes after the last check." (:387) |
| No program known | Confirmed only when there is no socket detail. A known socket with no visible holder keeps :483-484. |
| `.git` in the way, with its path | Confirmed. With no path: "Saffron couldn't protect a git repository inside this thread's folder." / "A .git there is a link, can't be read, or has a name it can't use." |
| Too many repositories, "about 500" | "About 450" since 2026-12-30 (infosec, I-4). It was confirmed as 500 (`src/Saffron.Sandbox/GitFolderSearch.cs`:16; a mount limit at :22 can stop it a little earlier) |
| Branches outside the git folder | Confirmed. "Its settings file: …" stays in the opened text. |
| Request not saved / "Ask the agent to try again." | Confirmed |
| Status unknown | Confirmed. That command **did run**, so it must not be drawn as one Saffron refused. |

These reasons have **no designed pair** and keep the built words:
- protected path unsafe
- folder too large
- scope unavailable
- scope wrapper writable
- sandbox missing, too old or unsupported
- home unknown
- denied by the user

Bring any new pair for them back to infosec.

#### Accept card
- "Accepted commands are listed to this project's agents and can be allowed for a thread.": confirmed.
- "Not now goes on without them and asks again in the next thread.": **untrue, and untrue as built** (`src/Saffron.UI/Threads/RunSentences.cs`:492-493). A workflow still runs a command that wasn't accepted, asking each time (`src/Saffron.Core/Projects/ProjectCommands.cs`:107-108; ADR 0074 point 7). **Replace:** "Not now leaves them unlisted. A workflow can still run them, asking you each time, and the next thread asks you again."
- "The source stands once over the list": one card can hold the file **and** an agent's set (`ThreadEngine.CommandsCard.cs`:299-307). So use one source heading per group. The "Not used while…" notes stay.

#### Settings › Sandbox
- The line under the switch shows while it is on too, so "Off, …" can be read as the current state. **Replace:** "When this is off, new commands reach none of them, and a restore needs the network. One that is already running keeps them until it ends." (its second sentence is infosec's of 2026-12-28, over 1d30af1d)
- Footer "A command can't reach anything else.": untrue for a run allowed the network. **Replace:** "Unless you allow a command the network, it can't reach anything else." I also recommend adding, from R-080, that commands can send data to these hosts too.
- The folders sentence and the page's subtitle: confirmed. The built sentences for defaults, an empty list and an unreadable setting stay.

#### Settings › Projects
- "What workflows run to check this project. A change counts from the next thread.": incomplete. **Replace:** "What workflows run to check this project, and what agents are told to use. A change counts from the next thread."
- The own-line field. **Replace:** "One line, used in place of any other of this name from the next thread on. Agents are told it, and you can allow it for a thread."
- `check`, "Joined from the ones above": **false**. Each name is resolved separately (`ProjectCommands.cs`:275-320), so a detected `check` ignores the user's own `test`. Show its real source. If it needs explaining: "Joined from the stages Saffron detected. Your own commands above aren't in it."
- "…, not accepted yet", in `warn`: confirmed.

#### The rest
- The four sources, including "Yours, from Settings", the gate's sentence, "network", "Refused:", "The rest of the output wasn't kept." and the finder's rows: confirmed.
- "Add one in Settings › Projects, …" only once that page ships.
- "not in .git": confirmed, but only from the adapter's own record that it added the exclusion (`src/Saffron.Providers.ClaudeCode/Tools/FolderToolPolicy.cs`:48). An agent can type the same pattern.

**Criteria (infosec)**

**Project commands in Settings**
- **D-S1.** Set, Change, Clear and Detect again write only to Saffron's store. A test compares the repository tree before and after each: byte-identical, `.saffron/` included.
- **D-S2.** Settings has no Accept control. Opening a project accepts nothing, starts nothing and runs no agent. Acceptance happens only through the card at a thread's start.
- **D-S3.** The accept card keeps its guards. Accept counts only when every line has been in view, and hashes that don't match the copy accept nothing (`MatchesItsLines`, `ThreadEngine.CommandsCard.cs`:289). Accept is raised and Not now is ghost.
- **D-S4.** The user's own line passes `ProjectCommandSets.IsUsable`, and hidden or bidirectional characters are refused with a reason. It gets no privilege: sandbox, git guard, folder check and approval all still apply.
- **D-S5.** Clear brings back the next source by ADR 0074's order. If that source isn't accepted, it returns as not accepted.
- **D-S6.** Detect again replaces only detected rows. User rows, agent rows and stored acceptances are unchanged.
- **D-S7.** A thread that has started keeps its copy after any change in Settings.
- **D-S8.** The page reads the repository's file through the existing bounded loader. Names and lines are drawn with hidden characters replaced. A bad file shows its problem.
- **D-S9.** No name, line or hash is logged. A write that fails says so and leaves the shown value unchanged.
- **D-S10.** In the review rule, a reviewer from the project's own files is marked "project".

**Settings › Sandbox**
- **D-S11.** The page uses the same services and setting keys as today (`sandbox.registry_access`, `sandbox.registry_hosts`, `sandbox.toolchain_folders`). Existing settings survive the upgrade unchanged.
- **D-S12.** `RegistryHosts.Check`, the shared-suffix refusals and the 7 defaults (`src/Saffron.Core/Commands/Registry/RegistryHosts.cs`:19-142) are unchanged. The frame's `*.pythonhosted.org` and `proxy.golang.org` are examples and **must not** become defaults.
- **D-S13.** `DeniedInHome` and `MaskedInHome` (`src/Saffron.Sandbox/ToolchainFolders.cs`:55-75) are unchanged. Folders are checked on entry **and** again each time mounts are built. A test adds a denied folder, and one that becomes a link after it was added.
- **D-S14.** The switch controls registry access only, and its accessible name says so. Nothing on the page turns the sandbox off or suggests it can.
- **D-S15.** When off, every command that starts from then on gets an empty list, including one that was waiting for approval (`ThreadEngine.Commands.cs`:92-95). The hosts are kept. Turning it on runs the registry self-test before any proxy is given (:97-108).
- **D-S16.** An unreadable setting reads as off, with its problem shown. A failed save leaves the switch where it was.
- **D-S17.** Both cards are gone from Providers, so there is one place to change each setting.

**Network card**
- **D-S18.** The order is Run without network, Allow with network (both raised), Deny (ghost). None is filled, none has the focus by default, and nothing is remembered for the next run.
- **D-S19.** Each point, "The folders the sandbox hides stay hidden.", the reason and the start folder are all in the card's `asked` list (`src/Saffron.UI/Threads/TranscriptRowTemplate.Approval.cs`:222).
- **D-S20.** Neither run button counts until all of D-S19 has stayed in view for `CardWatch.LongEnough` (250 ms). The 400 ms press guard stays. Test at 960x640 with the fourth point showing. Deny is never held.
- **D-S21.** After the reorder, tests press each button by pointer and by key and check the stored answer. Run without network must never store `network: true`.
- **D-S22.** Core sends the fourth point as a fact of its own. The UI doesn't take it from the sentence.

**Refused rows**
- **D-S23.** Core chooses the two lines from the reason code, never from a command's text or output. The Geist two-line look is used only for a row Saffron itself refused, so output can't imitate it.
- **D-S24.** A path, a socket's name, a program's name or a process id is in the user's row only. Tests assert it is absent from `CommandReply.Text`, the logs, and anything else sent to a provider: a workflow's handoff, the thread's name, the approvals checker. The row's tail **is** stored in Saffron's local record (`ThreadEngine.cs`:2195-2206), so nothing that builds a prompt may read `Tail`.
- **D-S25.** What the agent is told is byte-identical to today for every reason. A test holds this.
- **D-S26.** Other programs' words keep `Quoted`, `PathLine` and `LongestProgramName` (:401-441). The first line never holds them, except in the built process pair.
- **D-S27.** A refused row opens to the whole text even when that is two lines or fewer.

**Output**
- **D-S28.** The foot stands outside the scrolled output. "unknown" is in `warn` and is never counted as done or passed.
- **D-S29.** The gate's command and last lines are drawn as cleaned, plain data.

**Privacy**
- **D-S30.** Do round D's own privacy screening before code. It covers storing the user's own command lines and telling them to agents, and so to the provider.

**Not verified by infosec, for the builder to check**

- Whether a command **already running** keeps registry access after the switch goes off: `RegistryProxy` wasn't read. The page shouldn't claim either way until the builder checks.
- ADRs 0038, 0059 and 0072 weren't read in full. I judged against the code, the register and AGENTS.md.
- Where "Output cut at 4 MiB." comes from.
- Whether every point fits and can be reached at 960x640.

### Round D: privacy screening

Made before its code, 2026-12-28 (D-S30).

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | The user can type a command of their own, and it can hold a path with their name. The store has had its row since feature 0034, but nothing could fill it |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | Agents, and so the provider, are told the user's own line, as ADR 0074 settled. The refused rows add nothing: what the agent is told stays as it is |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | Yes | Two new ways to delete: Clear deletes the user's line, and Withdraw acceptance clears both hashes. Removing the project deletes both, as before |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | No call is added, and no host is added to the default list |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** PIA [0010](../privacy/0010-your-own-commands-in-settings.md).

### Round D: as built

2026-12-28:

- [x] The delta's twelve changes: rows, cards, output, sources, the finder's rows (D-1).
- [x] Refusals in two lines, chosen by Core from the reason (D-2, D-6). What the agent is told is byte for byte as it was (D-S25, `AgentIsToldTests`).
- [x] The network card: a list, no button filled, Run without network first (D-5).
- [x] Settings › Sandbox; both cards are gone from Providers (D-4).
- [x] Settings › Projects: place of new threads, review rule, commands, Withdraw acceptance (D-3, D-7).

| Criterion | Test |
|---|---|
| D-S1, D-S2, D-S4 to D-S9 | `ProjectCommandSettingsTests` (engine); the page: `ProjectsPageTests` |
| D-S3 | `CardSeenWholeTests.Nothing_allows_until_every_part_has_been_in_view`, `QuestionCardTests`, `ProjectCommandsTrustTests` |
| D-S10 | `ProjectsPageTests.A_reviewer_from_the_projects_own_files_is_marked` |
| D-S11, D-S12 | `RegistrySettingsTests.What_the_three_settings_held_before_the_move_is_what_the_sandbox_page_reads`, `RegistrySettingsTests`, `RegistryHostsTests`, `ToolchainSettingsTests` |
| D-S13 | `ToolchainFolderTests.A_folder_that_becomes_a_link_into_a_denied_one_after_it_was_added_is_no_longer_bound`, `ToolchainSettingsTests` |
| D-S14, D-S17 | `SandboxPageTests` |
| D-S15 | `RegistrySettingsTests.Access_turned_off_while_a_command_waits_applies_to_that_command`, `…Access_turned_on_while_a_command_waits_gets_its_self_test_before_a_proxy`, `RegistryAccessTests.Off_keeps_every_entry_listed_at_half_strength` |
| D-S16 | `RegistrySettingsTests.An_unreadable_switch_is_off_with_a_problem`, `RegistryAccessTests.A_change_that_could_not_be_saved_says_so_and_keeps_the_list_shown` |
| D-S18, D-S22 | `NetworkCardTests`, `NetworkCommandTests` |
| D-S19 to D-S21 | `CardSeenWholeTests.Each_run_button_of_the_network_card_waits_for_every_point_and_stores_its_own_answer`, `…The_network_cards_run_buttons_are_held_until_all_of_it_was_there_for_250_ms`, `…Deny_on_the_network_card_is_never_held_and_denies` |
| D-S23, D-S26 | `RefusalLinesTests`, `CommandTests.A_command_that_ran_never_has_lines_of_saffrons_whatever_it_prints` |
| D-S24 | `CommandTests.What_only_the_user_is_told_of_a_refusal_is_in_its_row_and_nowhere_that_leaves_saffron`, `RunStepTests.What_only_the_user_is_told_of_a_refused_run_step_is_not_handed_to_the_next_agent`, `RowWordsPlacementTests`. The approving agent's half is feature 0046's: its request must not hold a row's own lines (`WhyLines`) |
| D-S25 | `AgentIsToldTests` against `AgentIsTold.txt` |
| D-S27, D-S28 | `CommandAnswersRowTests` |
| D-S29 | `QuestionCardTests` |
| D-S30 | the screening above, PIA 0010, `scripts/__tests__/privacy-screening.test.mjs` |

**Where the words differ from the delta** (infosec's are built): the outside-folder pair; the second line of the two "keeps running out of time" pairs; the `.git` pair without a path; the abstract sockets point; what Not now does; the line under the registries' switch; the registries' sentence, which also says that commands can send data there; the Projects intro; the sentence under the user's own line; `check` shows its real source; one source heading for each group on the accept card. Kept though the frames leave them out: the start folder, the rule line, the allowance line and the last-commit notes.

- **"Use my own" starts empty for a repository's or an agent's line** (ADR 0074, amendment point 3): Save would otherwise make a line the user never accepted their own.
- **Withdraw acceptance is the last row of the opened project's commands**, shown only while something is accepted. It takes back the file's and the agent's together, for this project only, and says so in infosec's words (C-2). The designer hasn't drawn it.
- **A reviewer the repository suggests isn't offered on this page.** DQ-201 puts Add it there; D-S2 says that Settings has no Accept. The Commit panel still offers it.
- **New threads in** sets where the new-thread form starts; both places stay offered there. The setting is Saffron's own, for each project. A form already open on the project follows it.
- **A project's folder has 5 seconds to answer** (infosec, N-1): a look at a network folder that is gone may never end. The page then says "Couldn't read this project's settings.", or that it couldn't look for commands, what is in Saffron's own store is shown and changed all the same, and the next request goes on.
  A review rule is read and changed at once; the repository's suggestion is looked for beside it, under the same limit, so one project's folder never holds up another's rule (code review, `ProjectFolderNeverAnswersTests`). A
  suggestion whose folder didn't answer says so, in the Commit panel, and is never taken for none. The rule a commit is checked against is read from Saffron's store alone, as before.
- **Remove… asks once**, with DQ-52's words, and Cancel has the focus.
- **Infosec's open points.** (1) A command already running keeps its registry access after the switch goes off: `RegistryProxy` keeps the list it was made with. The page says so (infosec, C-1). (2) ADRs 0038, 0059 and 0072 weren't read in full here either. (3) "Output cut at 4 MiB." isn't in the code: the row's foot is "The rest of the output wasn't kept.", for the record's cap of 4 MiB or 100,000 lines. (4) At 960x640 the network card's four points and its buttons show together (the render of `NetworkApprovalMinimum`).

**The owner's answer** (Gareth Hughes, 2026-12-28, "1. yes"): a command typed in Settings may be told to the project's agents, and so to their provider ([PIA 0010](../privacy/0010-your-own-commands-in-settings.md)). The lawful basis still needs legal review, and R-085 stays open.

**Geometry** (2026-12-28, three themes): every compared box of SettingsProjectCommands and SettingsSandbox is within 1 px, but the text-sized Change button at 1.5 px in x (3 px are allowed). The rows under a sentence that infosec made longer are judged from an anchor, or by x, width and height. Judged without their height position: on SettingsProjectCommands, Detect again, build's Change and Clear (1.3 px off from lint's field), lint's field, Cancel and Save, install's Set, check's Use my own, and Open squirrel-notes; on SettingsSandbox, the registries' switch, the field for a registry, and the folders' section with its heading. In the full run 9 of the 489 results didn't pass: three from a wrong anchor on SettingsProjectCommands (40 of 40 in each theme after), and six known ones, WorkflowStrip and StagesStrip in each theme. Both pages and the network card have a regression guard at 960x640; `NetworkCard` and `CommandsCard` compare the cards' buttons with CommandCards.

**Lesson:** a page's column is held to 760 by the space at its right, never by a width asked for: the GTK backend measures at the width there is, and a sentence that wraps only at the smaller one lies over what is under it. The first render of both pages showed it.

**Open questions for the designer, DQ-497 to DQ-513** (built as said here):

- **DQ-497.** Withdraw acceptance has no drawing. Built: a last row under the commands, "You accepted commands from this project's file or an agent. Withdraw takes back both, and the next thread asks again. Threads that have begun keep theirs."
- **DQ-498.** Infosec's sentences are longer than the frames': the switch's and the Commands heading's now take two lines. Shorter ones that say the same?
- **DQ-499.** `check` shows its real source, and "Joined from the stages Saffron detected. Your own commands above aren't in it." while the user has a line of their own, in place of "Joined from the ones above".
- **DQ-500.** "Use my own" starts with an empty field for a repository's or an agent's line. Should it say why?
- **DQ-501.** Does the repository's reviewer suggestion (DQ-201) belong in the project's card, when Settings accepts nothing?
- **DQ-502.** What does "New threads in" offer for a folder that is no repository, where New worktree isn't possible? Built: both places.
- **DQ-503.** The words of the Remove… dialog, and of an empty list ("No projects yet. Open a folder to add one.").
- **DQ-504.** Where does the error of a project's change stand? Built: under its row, in danger.
- **DQ-505.** Sandbox: where do the defaults, detected and empty sentences stand? Built: in the switch's row, and as the folders' first row.
- **DQ-506.** The refusals with no drawn pair show Saffron's whole sentence, wrapped. Pairs for them?
- **DQ-507.** "Saffron couldn't tell what this command does with git, so it didn't run it." is over 74 characters and wraps in the row. A shorter one?
- **DQ-508.** Does the row of an unknown result get the same two Geist lines as a refusal?
- **DQ-509.** A row that git's guard refused opens to the text the agent read. Is that right?
- **DQ-510.** The accept card has two source headings when it holds the file's and an agent's commands. Is that wanted?
- **DQ-511.** The finder's row: what does it say when commands were found and the required check wasn't? Built: "Found N" counts the named commands without the joined check.
- **DQ-512.** A search row that is too long is cut at its end. Or in its middle?
- **DQ-513.** The network card keeps its start folder and last-commit note, which the frame leaves out. Where should they stand?

## Round E: loops, stages and workflows

- **E-1.** The seven changes of the delta.
- **E-2.** Whether a workflow can start (DQ-284) is worked out by the one rule the start uses; the start keeps its own check.
- **E-3.** What a blocked agent said is drawn as data in its box, never as a sentence of Saffron's.

### Round E: as built

2026-12-28:

- [x] "The {agent} agent" on a loop's cards (DQ-235, DQ-236).
- [x] One more round is filled only when the rounds ran out.
- [x] A blocked agent's words first, in "What it said" (E-3).
- [x] The Done row's headline has the warn triangle when the review ended against the change (DQ-207).
- [x] The strip's Skipped pill says why (DQ-209).
- [x] A workflow that can't be chosen: name and step count quiet, the reason at full strength after the triangle, no 55% (DQ-208).
- [x] A workflow that can never start says so in the menu (DQ-284, E-2).
- [x] The answers marked "As built" beside the sheet (AC-2). One differed: "· loop stopped: no change" had the outcome's colour; it is in `text-secondary` now.
- [x] Code review of 499b2b46: PASS WITH COMMENTS (DQ-485; one line that is hard to read). Infosec: APPROVED. A blocked agent's text need not have been scrolled to its end before an answer counts, as before: these answers approve no command (infosec).

- **"What it said" is at most 188 high and scrolls in itself.** At 960x640 a long text would otherwise put Saffron's sentence and the buttons out of view. Infosec made this a condition of the card
  (`A_long_text_of_a_blocked_agent_scrolls_in_its_box_and_never_pushes_the_buttons_away`, guard `RoundsBlockedLong`). Hidden characters are codes, and the text is kept to 2,000 characters.
- **Whether a workflow can start (E-2).** `StartProblem` is the one rule: the start asks it with the task, the menu and `check_saffron_file` with no task. What a condition on the task decides is left out of both, so such a workflow is offered.
  The menu's answer is no permission: the start still asks. The store is given the rule by the engine, so it has none of its own.
- **The refusal at the start and the check's answer use the menu's words**, as they are the same rule's. A sign-off that only this task led to keeps "This workflow asks for your sign-off before any step has run.", as "It begins with a sign-off." would be untrue there.
- **"The same line in the lists" (DQ-284) has no list yet**: the Workflows page isn't built, and Agents and skills lists no workflow. It goes in with that page.
- **An agent that can't be chosen has the same look** as a workflow, as both are rows of one menu. `WorkflowMenu` compares `broken.yml`'s width only: the triangle takes a line's end, so its reason wraps once more than the older frame.
- **Selecting and copying (feature 0048):** the cards' words and "What it said" are passed over by the thread's selection, as cards are; the box selects by itself. A step header's "· loop stopped: …" is passed over with its header. The Stages headline, the strip and the menu aren't in the thread.

**The words (AC-5)**, each put to infosec with both forms and answered on 2026-12-27:

| Built before | Now | Infosec |
|---|---|---|
| The infosec still hasn't met the loop's condition | The infosec agent still hasn't met the loop's condition | confirmed |
| The developer says it is blocked | The developer agent says it is blocked | confirmed |
| Saffron's sentence first, ending "What the agent said is below." | The agent's words first, then the sentence without that ending | confirmed, with the limit above and its test |
| No check command; no tests ran. | Skipped: no check command, so no tests ran. | confirmed; the other places keep theirs |
| No lint command; it did not run. | Skipped: no lint command, so it did not run. | confirmed |
| skipped, condition false | "Skipped: its branch wasn't taken."; in Stages "skipped, branch not taken" | "its condition was false" was refused: untrue for an `else` and for an `if` in an `if` |
| A workflow needs at least one agent step. | It has no agent step, so there is nothing to start with. | confirmed |
| This workflow asks for your sign-off before any step has run. | It begins with a sign-off. Put an agent step first. (The old one stays where the task led there.) | confirmed |
| Two of its agents carry different skills named {name}. | Its agents carry two different skills named {name}. (An agent is told "of one name", without the name.) | confirmed |
| Nothing in this workflow runs for this task. | None of its steps would run, whatever the task. (The old one stays where the task led there.) | confirmed |

**Open questions for the designer, DQ-478 to DQ-485** (built as said here):

- **DQ-478.** The headline's triangle stands for "Requires changes", a value marked as danger, and rounds that ran out. Should a skipped review, one that never ran, or one with no value, have it too? Built: no. Infosec would mark them: a security review that never happened deserves at least the notice of one that asked for changes.
- **DQ-479.** "What it said" is at most 188 high and scrolls. Is that right at 1440x900 too, or only in a small window?
- **DQ-480.** RunView and StagesDetails still draw "skipped, condition false". The app says "skipped, branch not taken". Please redraw them.
- **DQ-481.** A workflow whose steps never run, whatever the task, has no sentence on the sheet. Built: "None of its steps would run, whatever the task."
- **DQ-482.** A workflow with a mistake in its file has no step count, as it wasn't read to its end; the sheet draws a count on every row. Is none right?
- **DQ-483.** The sheet writes "It needs a check, and this project has no command for it."; the app names the file, the line and the command, as answered in DQ-145. Is the app's right?
- **DQ-484.** The sheet's step headers say "Changes requested" and "Blocked"; the app knows Handed off, Done and Failed. Are the two new ones wanted?
- **DQ-485.** A skipped publish step's tooltip says "Nothing to commit or push."; every other skip begins with "Skipped". Should it be "Skipped: nothing to commit or push."?

## Round F: many threads

- **F-1.** First the files in [`docs/design/queued/round-f`](../design/queued/README.md) go to their place; then the five changes of the delta.
- **F-2.** A thread the user stopped is listed under Done and leaves the "needs you" count (DQ-261). Only where it is listed changes: its stored state, its events and what can be done with it stay (ADR 0011). One that failed, one Saffron stopped and one the user paused stay in Needs you.
- **F-3.** Draft a message is the user's press. A notification alone still asks for no draft (DQ-268).

**Round F: as built** (2026-12-27):

- [x] The files of `queued/round-f` in their places.
- [x] A thread the user stopped, under Done (DQ-261).
- [x] Resume as a link (DQ-269).
- [x] "Settings, General" in the footer as a link; the group is Notifications (DQ-267).
- [x] "Not drafted yet." and Draft a message (DQ-268).
- [x] The answers marked "As built" beside the sheet (DQ-260, DQ-262 to DQ-266).
- [x] Code review of c892495e: PASS WITH COMMENTS, its three points fixed (a message that couldn't be saved forgot who had stopped the thread; two tests that checked too little).
- [x] Infosec over c892495e: APPROVED.

- **Who stopped a thread is worked out, not stored (DQ-261).** The store has the same `stopped` for the user's Stop and for a thread Saffron couldn't take to its next step. The engine knows which as it happens, and
  when Saffron opens reads it from the thread's events: the user stops one that failed or that waits for an answer; Saffron stops one from work, or right after a handoff. Anything unclear counts as Saffron's and
  stays in Needs you. Only All threads reads it. To undo the answer, take out the one line of `AllThreadsGroups.Of` that names `StoppedByUser`.
- **The top bar counted no stopped thread before either**: it counts `needs_you` only (ADR 0077, point 12).
- **The Queued heading is as high as any other (DQ-269)**: 14.5 and 6 under it, as `WsAll` draws it; the sheet and the delta say 20. When Resume goes, no row moves, so a press on one is taken at once. A row that does move is still guarded.
- **Resume has no warning to read first**, as before: it starts what the user queued themselves.
- **A held draft is offered only while there is one to make (DQ-268)**: not once something is typed, with nothing to commit, or while the thread works. The line stands where the line that says who drafted the message comes.
- **Guards:** `HeldDraft` and its Minimum are new; `AllThreadsPaused` has a thread the user stopped and was taken again, as its rows moved up. `WsAll` and `SettingsGeneral` are compared with the corrected frames.
- **Confirmed by infosec (AC-5):** the notification setting's line now begins "When a thread needs you, finishes or fails, while Saffron's window isn't focused." (built: "Only when Saffron's window isn't focused."). The sentence that carries
  the privacy fact, "It never includes what the agent said.", is unchanged. No other sentence of this kind changed.

**Open questions for the designer, DQ-433 to DQ-438** (built as said here):

- **DQ-433.** A stopped thread's mark in the side panel, and its word in the thread's header, are as before for both kinds; the answer speaks of All threads only. Should the side panel have the square too?
- **DQ-434.** The filter Done, and "No thread is done yet.", now cover a thread the user stopped. Is "done" the right word for that empty list?
- **DQ-435.** In a paused thread's own view the sheet draws Resume queue without an outline and before Start now; built are two outlined buttons, Start now first. DQ-269 says "as built", so nothing was changed. Which one is meant?
- **DQ-436.** Any key or press in the window starts a held draft (as built), so with a mouse or the keyboard "Not drafted yet." goes at the first touch, before the link is reached. The link mostly serves accessibility tools. Is that what is wanted?
- **DQ-437.** While the pull request's draft is held too, its title and body are empty and say nothing. Should they have the same line?
- **DQ-438.** Threads that Saffron stopped or the user paused stand under Needs you but send no notification (ADR 0077, point 13). Is that right?

## Round G: replies as Markdown

- **G-1.** The six changes of the delta.
- **G-2.** Infosec looks at "Image:" and at the site shown for a link before they are built (DQ-344, DQ-369). The host is the one the dialog shows, from the same place, in ASCII. Nothing is fetched, on a hover either.

### Round G: words and criteria (infosec, 2026-12-28, before it is built: APPROVED WITH CONDITIONS)

**Decided on record:** an image's address stays on the screen, as ADR 0084 point 4 says. The frame drops it; the designer is told.

- **"Image:" (DQ-344): confirmed as written**, in `text-secondary`, outside the link.
- **The image's address.** The frame drops it. The build shows it (`src/Saffron.Core/Text/InlineParser.cs`:712-731), and ADR 0084 point 4 says "An image is shown as its text and address, as a link." **Keep it** until the owner answers (G3).
- **The site shown (DQ-369): confirmed.** It is the host in ASCII, plus the port when it isn't the usual one, and nothing else of the address.
- **The dialog's title, sentences and "The link's text names another site: "**: confirmed as built. The not-encrypted line, the local-network line and "Reads as …" stay, though the frame doesn't draw them.
- **"Your browser couldn't be opened. You can copy the address instead."**: confirmed.
- **"Copied"**: confirmed, shown only after the clipboard has taken the text.

**Criteria (infosec)**

**Image**
- **G-S1.** Core adds "Image:" from the parsed structure. It isn't in the link's span, `OtherHost`'s comparison or the dialog's "Link text".
- **G-S2.** An agent can type "Image:" itself, so nothing may treat the word as proof of anything.
- **G-S3.** The address always shows when it was refused, when links can't be opened, and when the image has no text. This holds whatever the owner answers in G3.
- **G-S4.** An image inside a link stays part of the outer link. Its site is the outer link's.

**Site**
- **G-S5.** One function gives the site, from `TextLink.Host` and `TextLink.Port`, to the tooltip, the dialog's line and the dialog's spoken text. Today the line is built inline (`src/Saffron.UI/Threads/ReplyLinkDialog.cs`:55), and the spoken text (:76) **leaves out the port**. Fix that here.
- **G-S6.** The site is never taken from the link's text, its title or a second parse. The Unicode form is never shown alone, and the tooltip never shows it.
- **G-S7.** The whole host shows, wrapped and never cut, up to 253 characters. `github.com.evil.example` must be readable to its end.
- **G-S8.** No word, colour or icon says that a site is safe.
- **G-S9.** Tests on the shown site:

| Input | Expected |
|---|---|
| `https://github.com@evil.example/` | not a link |
| full-width `＠` or `／` in the host, a `%`-encoded host, a backslash | not a link |
| U+202E or a zero-width character in the address | not a link |
| a Cyrillic lookalike of a known host | `xn--…` |
| an IPv4 lookalike (short, hex or octal) | not a link |
| `https://example.com:443/` | `example.com` |
| `https://example.com:8443/` | `example.com:8443` |
| `[::1]:8080` over http | bracketed, with its port |
| trailing-dot host | the same in tooltip and dialog |
| link text `github.com`, address elsewhere | the real host; the dialog still warns |

**Tooltip**
- **G-S10.** It follows the link under the pointer (`PartAt`, `src/Saffron.UI/Threads/LinkStops.cs`:96) or the focused stop, in tables too. Two links on one line each show their own site.
- **G-S11.** It goes when the row is rebound, scrolled or changed by streaming, so an old site never stands over a new link.
- **G-S12.** It is plain text, takes no press and is never logged. Pressing the link still opens the dialog, never the browser.

**Nothing fetched**
- **G-S13.** Drawing, hover, focus and opening the dialog make no DNS lookup, connection, favicon, preview or preconnect. `Saffron.UI` still references `Saffron.Contracts` only. A test with a fake opener shows no call until Open in browser is pressed.

**Dialog and copy**
- **G-S14.** Open in browser becomes raised (today `Filled`, :64). Cancel keeps the first focus.
- **G-S15.** After a failure, Copy address has the focus. A key still held from the failed Open must not press it. The site, the address and every warning stay visible.
- **G-S16.** Open and Copy use the exact canonical `TextLink.Address`. The opener's own re-check stays (`src/Saffron.Platform.Linux/Links/Gtk4ReplyLinkOpener.cs`:43).
- **G-S17.** "Copied" never shows or speaks the copied content. A failed copy doesn't say "Copied".

**Privacy**
- **G-S18.** Do round G's own privacy screening. I expect no new data: nothing new is stored, logged or sent.

**Not verified by infosec, for the builder to check**

- How a GTK tooltip behaves for part of a label, by pointer and by keyboard, and whether it wraps a 253-character host.
- `DialogHost`'s focus order after a failure.
- The G-9 results are what I expect from reading `src/Saffron.Core/Text/LinkAddress.cs`. None was run. For the trailing-dot host I state only that the two places must agree.

### Round G: privacy screening

G-S18, 2026-12-28, before it was built.

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | "Image:" and a link's site are drawn from what Core already parsed. Neither is stored or logged, and "Copied" says nothing of what was copied |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The site is shown to the user alone, in the window; a table's copy goes to the user's own clipboard at their keys, as before |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Nothing is kept: a site goes with its tooltip |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | Nothing is looked up or fetched while a link is drawn, hovered or focused, or while its dialog is open. What opening a page sends is as it was ([PIA 0008](../privacy/0008-links-in-replies.md)) |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** No PIA. PIA 0008 still says what opening a link sends; round G changes none of it.

### Round G: as built

2026-12-28.

| What | Where | Held by |
|---|---|---|
| "Image: " before an image, outside its link (G-S1 to G-S4) | `InlineParser.Writer`, as a span of its own with `SpanStyle.Quiet`; so is the bracketed address beside words that are no link | `ReplyInlineTests`, `LinkFactsTests`, `MarkdownWriterTests` |
| The site (G-S5, G-S6, G-S9) | `TextLink.Site`, the only place that puts host and port together | `LinkFactsTests`, with the table above |
| The site under the pointer or with the keyboard (G-S7, G-S8, G-S10 to G-S12) | `LinkStops` tells the tooltip of the link's own stop; `Tooltip.IsLiteral` draws it in Geist Mono 11.5 | `ReplyLinkSiteTests`, `HoverOnPartTests` |
| Nothing is opened or fetched before the press (G-S13) | the opener is asked by `ReplyLinkDialog` only | `ReplyLinkSiteTests`, `ReplyLinkPlacementTests` |
| Open this link? (G-S14 to G-S16; DQ-370, DQ-371) | `ReplyLinkSentences`, `DialogHost`; the failure is `DialogRequest.Problem`, over the buttons | `ReplyLinkDialogTests` |
| "Copied" on a table (G-S17; DQ-367) | `AgentBlockRow.IsCopied`, set by `ThreadSelection` once the clipboard has taken it | `ThreadSelectionTests`, `ReplyBlockViewTests` |
| A quote's bar, a rule, the line under a header (DQ-361, DQ-364, DQ-366) | the derived role `reply-line`, `text-secondary` at 40% | `ReplyBlockViewTests`, the generator's tests |
| One ink for selected text (DQ-343) | GTK gives the selection's ink over a tag's by itself: nothing had to change | `EditorSelectionInkTests`, from the pixels |

- **The tooltip is Saffron's own**, drawn in the window, not GTK's, so it can follow a part of a label and wraps by character: a site of 253 characters and its port is whole at 960 by 640.
- **When a site goes (G-S11).** With its link's text (also one still waited for), at a press, and when anything above it scrolls or moves it. The pointer's goes; the keyboard's goes with its link, because the focus
  itself scrolls the link into view, and isn't drawn while the link is out of view.
- **The spoken text did have the port.** G-S5 says that it left it out; it read the same line as the dialog. Both now take `TextLink.Site`.
- **What a screen reader hears.** After a failure the button with the focus, Copy address, has the spoken text; before that Cancel has it.
- **An image inside a link has no "Image:"**: the outer link is what is pressed, and G-S4 makes the image part of it.
- **"Copied" isn't said twice.** The thread already says it to a screen reader at every copy, so the mark on the table is silent.
- **Found by the app runs, not by the unit tests:** "Copied" was never drawn on a live table, as nothing had it given its place, and the address box still had an edge, as GTK draws one for a thickness of 0. Both are fixed.
- **The dialog is 1.75 px higher than the sheet's** (324.25 for 322.5). GTK makes a line of text a whole number of pixels; the two lines of the sentence, the site and the warning add up. Each is within 1 px. The guards `ReplyLink*`,
  `ReplySite*`, `ReplyCopied*` and `ReplySheet*` hold what was measured; the sheet's own boxes are used for widths and sizes.
- **Where there is no room for the sheet's dialog** (a site of 250 characters with everything to warn of, at 960 by 640), its parts stand 10 apart and the address has 48 at least; where that still isn't enough, the dialog is
  832 wide instead of 600. The site, its other reading, each warning, why it wasn't opened and the buttons are in the window for the longest link there can be; only the address scrolls. A larger window gives the sheet's layout back.
  `ReplyLinkDialogTests` and the guards `ReplyLinkFull*` hold it.
- **The sheet's reply as a fixture is what Core makes of its Markdown**: `ReplySheetTests` compares the two, styles and links included.
- **A site has no mark of being safe**: a known host, one in another script and one that isn't encrypted are drawn alike, in the tooltip and in the dialog.
- **A button that moves under a resting pointer** has its tooltip after another wait. Only a link's doesn't come back by itself, as nothing says that the pointer left a part of a text.
- **Kept, though the frame leaves it out:** an image's address, in the link with its words (ADR 0084, point 4), and in the dialog the lines about encryption and the local network and "Reads as".
- **Seen with a real pointer** on a private display (no script is kept for it): the site under each link, nothing at once on the next link, nothing beside one, gone after a scroll and back on the next move, gone at a press, and
  Return right after the press cancels the dialog. No address was opened.

For the designer:

- **DQ-514.** The site in Open this link? is drawn at 600 in the first dialog and at 400 in the second. Built is 600 in both. Which is meant?
- **DQ-515.** The sheet leaves out an image's address in brackets; ADR 0084 (point 4) keeps it on the screen. Built, it follows the image's words inside the link, so it has the link's colour and line and opens with it. Is that right as drawn, or should it be quieter or stand elsewhere?
- **DQ-516.** An image inside a link has no "Image:", as the outer link is what is pressed. Should its words say that it was an image?
- **DQ-517.** A site stands under its link's first line. Where a link wraps over two lines, it then lies over the second. Should it stand under the last line instead?
- **DQ-518.** "Copied" stands at the right end of the row, inside the focus ring. A narrow table ends far to the left of it. Should it stand at the table's own right edge, where it can cover a header's word?
- **DQ-519.** Without an edge, the address box can hardly be told from the dialog in flexoki, and little in light: `term-bg` is close to `panel-bg` there. Keep it so, or give it back its edge?
- **DQ-520.** The lines that the sheet doesn't draw stay: "Reads as", the local network and "This connection isn't encrypted." Built are a row like Site, a plain line and a warning. Is that right?
- **DQ-521.** After a failure the sheet has no Link text. Built keeps it, as it is one of the things to know. Is it left out on purpose?
- **DQ-522.** The other site's name in the warning is Geist Mono as built; the sheet has it in Geist. Which?
- **DQ-523.** The sheet's message box draws `@session.ts` in `link`. The build's message box colours no words. Is that asked for, or only there to show the selection's ink?

## Round H: what building the answers brought up

Queued. The delta's list "What the build has to change" has seven parts: connections, tool rows, many threads, committing, the terminal, selecting and copying, loops and stages.

- **H-1.** The changes of the delta, with `BuildAnswers` as its sheet. `WsTerminal` and `RunView` move out of `docs/design/queued/round-h/` with the round's first commit.
- **H-2.** Infosec first (AC-5): DQ-438 (what a notification says), DQ-440 and DQ-441 (whether the sentences are true), DQ-458 (the keys go back into a shell), DQ-479 (the limit that they set).
- **H-3.** DQ-438 changes [ADR 0077](../decisions/0077-slice-5d-many-threads.md), point 13. Confirmed by the owner (Gareth Hughes, 2026-12-28: "yes"). The ADR says so already; it is built with this round, once infosec has looked at what the notification says (H-2).
- **H-4.** DQ-460, DQ-462 and DQ-465 to DQ-468 change what feature 0048 built. Its criteria on cards and dialogs (AC-6, AC-11 to AC-26) hold for them too: a selection that Shift with an arrow begins (DQ-467) never begins on a card's button, never answers and never counts as reading.

### Round H: infosec's conditions (design review, 2026-12-29)

**APPROVED WITH CONDITIONS**, by reading only; Semgrep waits for the code. The designer's sentences for DQ-440 and DQ-441 aren't true in every case, so the ones below are built.

**DQ-438, a thread that Saffron stopped.** Two stops are new: the next step can't start after a handoff (`ThreadEngine.Workflows.cs:1251`), and the same after a publish step (`ThreadEngine.Publish.cs:398`). A turn that failed closed, a loop's end, a pause, the user's Stop, closing Saffron, deletion and a queued thread stay as they are.

- **H-S1.** `OweNotification` gives `NeedsYou` for `Stopped` only with reason `None` and `StoppedByUser` false. A test for each kind of stop named above.
- **H-S2.** `StoppedByUser` is set before `OweNotification` is asked, on every path; tests for gates and rounds too.
- **H-S3.** The body is exactly "Needs you": no provider, folder, step or reason.
- **H-S4.** A title that is still the task's first line gives "Saffron" and the sentence only. The canary test covers this kind.
- **H-S5.** Sent only once the state is stored, never while the window has focus or with the switch off. It goes when the thread is opened, runs again or is deleted, when the switch is turned off, and when Saffron closes.
- **H-S6.** Opening Saffron sends none for threads stopped in an earlier run.

**DQ-440, no button to go without hooks.** The first sentence stays as built. The second, for a commit: "Saffron won't run them. Git's settings have a hook too, which Saffron can't leave out, so you can't commit without hooks here. Look at what changed, then start a new thread or commit from a terminal, where they run." For a push: "…so you can't push without hooks here. … or push from a terminal, where they run."

- **H-S7.** Only for `HooksChanged` with `OffersWithoutHooks` false; with it true the built words stand. All of it is in view, nothing behind Why. Tests for commit and push, with the hook set in the user's and in the repository's configuration.

**DQ-441, nothing to leave out**, with the warn triangle:

| Cause | First sentence | Second sentence |
|---|---|---|
| No changed hook is left | Nothing was committed yet: there is no changed hook to leave out any more. | Press Commit again. Any git hooks will run. |
| The project's answer about hooks changed | Nothing was committed yet: this project's answer about git hooks changed. | Press Commit again. It goes by the answer as it is now. |

For a push: "Nothing was pushed yet: …" and "Press Push again. …".

- **H-S8.** The two causes have codes of their own, from Core to the panel. A test for each, for commit and push.
- **H-S9.** Nothing is retried by itself. The refused press's permission to skip hooks is gone; the next press is an ordinary one, judged afresh.
- **H-S10.** The sentence names the button that is there: "Commit without review" when that was refused.

**DQ-458, Escape in the shell's menu.** Confirmed.

- **H-S11.** Where the keys were is noted before `OpenMenu` moves them. They go back there: to the shell only if that shell had them, else to where they were, and only if the menu, or the bar where they wait for it, still has them; what else has them keeps them, and if nothing has, they wait on the bar.
- **H-S12.** The shell gets them only if it is the same shell, still running and in view, with no dialog open. Otherwise they wait on the bar.
- **H-S13.** Only Escape does this. A press beside the menu, the menu closing by itself or a change of tab keeps today's rule (the bar).
- **H-S14.** The shell gets 0 bytes from the Escape's press, its repeats and its release, with an input method on too. A new Escape after the release reaches it. Tested with a program that prints each byte, and once with real GTK keys.
- **H-S15.** An Escape held since before the menu opened neither closes it nor moves the keys.

**DQ-479, "What it said".** Confirmed, and what must be in view decides.

- **H-S16.** The limit is 320 when the window is 800 or higher, else 188; then lowered to what the thread's own view has left after the rest of the card, never under three lines.
- **H-S17.** With 2,000 characters, the sentence and every button are in view with the box at 960x640, 1440x799, 1440x800 and 1440x900, the last also with the drawer open. If three lines still don't fit, the sentence and buttons win and the thread scrolls.
- **H-S18.** When the limit changes while the card shows, the card is armed again (400 ms). The text keeps its place, hidden characters stay codes, and all of it can be reached by scrolling.

**The others.** Confirmed: the words of DQ-413, 424, 425, 467 and 478; DQ-484 with limits.

- **H-S19 (DQ-413, DQ-425).** A row's reason comes from `ConnectionCodes.Reason(code)` only, not from `Row.Problem` cut short: never a server's text, a path, an address or a value. The state comes first and is never cut. The whole reason is in the tooltip, by keyboard too, and in the accessible name. An unknown code says "it didn't work".
- **H-S20 (DQ-424).** Who allowed it ("allowed once", "always allowed", "allowed for this thread") is said only when that decision is recorded, never for a denied, refused or undecided call. The outcome is never the part that is cut. "May have taken effect" stays.
- **H-S21 (DQ-467).** Shift with an arrow begins a selection only when the focus is on a paragraph of a message or reply. On a card, its box, a button, link, toggle or field, or under a dialog or menu, the key does what it did before.
- **H-S22 (DQ-467).** While Shift is down the list counts as selecting (AC-12 of feature 0048): nothing counts as read, no card can be answered, and the 250 and 400 ms begin anew. AC-13's test covers Shift+End and every allowing button with nothing selected.
- **H-S23 (DQ-478).** "ran, and gave no answer" only when the step completed without that field. A failed or interrupted run, and a value of another kind, keep "no value", with the triangle.
- **H-S24 (DQ-478).** `blocked` and values that mean "needs you" get the triangle too. Nothing claims that a value without one is an approval.
- **H-S25 (DQ-484).** An agent's word is drawn on a header only for a completed step, and only from a declared `one_of` field that the loop's `until`, another condition or the report's headline reads, or whose value is `blocked`; not simply the first `one_of`, which for an imported developer is `privacy_pia`. Otherwise "Handed off" and "Done" stay. "Failed" as an outcome is Saffron's alone. One line, hidden characters replaced, and the accessible name says that the agent said it.
- **H-S26 (DQ-484).** Colour, in this order: `danger` when marked, and always for `requires_changes`; `warn` for Blocked; `ok` only when this step's own value met the loop's condition; else `text-secondary`. It changes nothing in the review rule or in what Commit offers, and is the same after a restart.

**Not verified by infosec, for the builder to check:** that GTK never delivers a held Escape as a new press after the focus moves (H-S14); how much room the rest of the card takes at each size (H-S17); what `Row.Problem` can hold for each code.

### Round H: privacy screening

Made before its code, 2026-12-29.

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | A thread's short title goes to the desktop on one new occasion: when Saffron itself stops the thread between two steps (DQ-438). The data is the same as before |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The same readers as PIA 0006 names |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Such a notification goes at the same moments as the others |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The desktop's notification service, as before |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** an addition to PIA [0006](../privacy/0006-thread-titles-in-notifications.md), accepted by the owner, 2026-12-29 ("Yes to all"). The part was built last in the round.

### Round H: as built, the first half (connections, tool rows, many threads, committing)

2026-12-29. DQ-438 is a commit by itself, the last one, merged once the owner accepted the addition to PIA 0006 the same day.

| What | Where | Held by |
|---|---|---|
| A project's name in its own letters in a heading (DQ-412) | `ConnectionRow.HeadingProject`, styles `Text.HeadingName` and `Text.HeadingMark` | `ConnectionsViewTests`, `TextStylesTests` |
| The reason in a row (DQ-413, DQ-425; H-S19) | `ConnectionCodes.Reason(code)`, which Core sends as `ConnectionRow.ShortProblem` | `ConnectionSettingsServiceTests`, `ConnectionsPageTests`, `ConnectionsViewTests` |
| "Input" and Copy on the plain card (DQ-421) | `ApprovalCardView`; the heading is a part of the card's text, so it can be selected | `ApprovalCardViewTests`, `CardSelectionTests` |
| Who allowed a call leads (DQ-424; H-S20) | the call's outcome word, only from a recorded decision | `ConnectionCallViewTests` |
| "•" for every point (DQ-429) | `PointList` | `ConnectionsViewTests` |
| 14 above and under a box (DQ-431) | `Metrics.ToolBox.GapUnder` | `ToolRowTests` |
| A pattern is cut at its end (DQ-432) | `FolderToolPolicy` says how long a search's pattern is, with or without a filter | `FolderPolicyTests`, `ToolRowTests` |
| A call's lines go while it is open (DQ-462) | `ToolCallRow.TailLines` | `CommandOutputRowTests`, `ConnectionCallViewTests` |
| The square in the side panel, "Stopped by you" in the header (DQ-433) | `StoppedByUser` on the thread's row and header, from the one place that All threads reads | `AllThreadsRows` (gate, rounds, publish, a failed thread's Stop; now and after a restart), `PublishInThreadTests` |
| The empty Done list's words (DQ-434) | `AllThreadsSentences` | `AllThreadsViewModelTests` |
| "Not drafted yet." under the pull request's fields (DQ-437) | `CommitViewModel.PullRequestHint` | `PullRequestPanelTests` |
| A notification for a thread that Saffron stopped (DQ-438; H-S1 to H-S6) | `OweNotification`: `Stopped`, no reason, not by the user; the sentence is the one there was, "Needs you" | `StoppedNotificationTests` (a handoff, the store's order, the title, every way it goes, the switch, a restart, closing, a gate's Stop), `PublishTests`, `RoundsExhaustedTests`; pause, deletion, a queued thread, the window's focus as before in `NotificationTests`, `QueueNotificationTests` and `GioNotificationsTests` |
| Why there is no way without hooks (DQ-440; H-S7) | `CommitRefusals` | `CommitRefusalsTests`; `CommitTests` and `PushTests` of Saffron.Git, with the hook in the user's and in the repository's settings |
| Nothing left to leave out (DQ-441; H-S8 to H-S10) | `HooksAnswerChanged` beside the refusal there was, from the engine to the panel | `CommitTests` and `PublishTests` of the engine, `CommitPanelTests`, `PushPanelTests` |
| "2 earlier commits" (DQ-445) | `CommitState.EarlierCommits` | `CommitPanelTests` |

- **What `Row.Problem` can hold, infosec's open point.** Only a sentence of Saffron's own: `ConnectionCodes.Sentence(code)`, or for a sign-in `SignInCodes.Sentence`. A code that neither knows gives "It didn't
  work.". It never has a server's text, a path, an address or a value. It is empty for a server that starts, runs or isn't running, also when its code says that the file changed or wasn't accepted.
- **A row's reason is left out** where it only repeats the state: a value or a key that is missing, and a sign-in. A project's file that changed says so in the row's accessible name.
- **The sentence about hooks follows its button (infosec over 42441341, L-2).** It is made again when the button's name changes, and goes once a read says that the button is gone: Commit without review when the rule is met, Push
  when files change. Refused with the button gone already, it says what happened and names no button.
- **An open call's lines go only when they are the very ones** that Saffron made of the answer's last lines (L-3): "It didn't work." stays, whatever the server wrote.
- **"always allowed · done" replaces "allowed · done"** in a connection's call, as in a command's row.
- **A pattern in a thread from before this change** is cut as it was: its record doesn't say how long the pattern is.
- **An open call keeps what its opened part doesn't have:** "may have taken effect", and the two lines of a refusal.
- **DQ-435 and DQ-436** are as built; nothing was changed.
- **The square in the side panel is named "Stopped by you"** to a screen reader; on All threads it stays "Stopped", as the frame has it, with the words beside it.
- **Frames.** Older ones that the answers change, none drawn again: `ConnectionsServers` (the headings in capitals, rows without a reason), `ConnectionsUse` ("allowed · done", the plain card without its heading) and
  `ManyThreads` (the empty Done list). The guards of `tests/fidelity` that moved with them: `ConnectionApproval`, `ConnectionRows` and `WsTerminalMinimum` (2 px, DQ-431), `ConnectionRows` (22 more, the plain card's heading),
  `ConnectionsSignInDialogLongest` (8 more, the longest name there can be, over 13 lines) and `AllThreadsEmpty` (a longer sentence). `RunView` and `WsTerminal` moved out of `docs/design/queued/round-h/` with the other half.

For the designer:

- **DQ-533.** With nothing to commit there is no message box, so "Not drafted yet." under the pull request's fields has no "Draft a message" beside it to start both. What should start the pull request's text there?
- **DQ-534.** A refused call keeps its two lines (why, and what to do) while its row is open, as the opened part doesn't have the second. Should they go too, and the opened part say both?
- **DQ-535.** A connection's row has "always allowed · done" where the sheet of the round before had "allowed · done". Is the longer word right when nothing went wrong?

### Round H: as built, the terminal, selecting and copying, loops and stages

2026-12-29. The other four parts have their own section. Nothing changed for DQ-451, 453 to 457, 459, 461, 469 to 477 and 480 to 483: the app drew them already.

| What | Where | Held by |
|---|---|---|
| A shell's oldest lines are gone (DQ-452) | `ShellTabItem.SaysCut`; the heading has the folder and the state | `ShellPageTests`, `ShellsViewModelTests` |
| Escape in the shell's menu (H-S11 to H-S15) | `ShellsViewModel`, `TerminalDrawer`; `TerminalTyping.Released`: an input method hears nothing of the release of a key that was pressed elsewhere (tested without a display; that GTK's signal gets there, `check-shell-page.sh` holds) | `ShellPageTests`, `TerminalInputTests`, `check-shell-page.sh` |
| "> " before a copied quote (DQ-460) | `PlainText`, `RowTexts` | `PlainTextTests` |
| The notice (DQ-463 to DQ-465) | `CopyNotice`, `SelectionSentences` | `ThreadSelectionTests`, `WholeThreadTests` |
| One height in a line (DQ-466) | `SelectableLabel.InItsLine`, `SelectionEndsWithItsLabel` | `SelectedLabelTests`, `check-text-selection.sh` in the pixels |
| Shift with an arrow begins (H-S21, H-S22) | `ThreadSelector.Begins`, `HoldByKeys` | `ThreadSelectorTests`, `CardSelectionTests`, `check-text-selection.sh` |
| Tab after a press (DQ-468) | `ThreadSelector.OnTab`, `TabBeginsAtTheFirstStop` | `TabFromAPressTests`, `check-text-selection.sh` |
| The headline's words and triangle (H-S23, H-S24; DQ-485) | `StagesProjection.HeadlineWarns`, `SkipReasons` | `StagesProjectionTests` |
| "What it said" (H-S16 to H-S18) | `QuestionCardView.FitWhatItSaid`, `ReadBox.MostHeight` | `WhatItSaidTests`, `check-said-box.sh` |
| The agent's own word (H-S25, H-S26) | `StepWords`, a pure function of the thread's copy of the workflow and of what the step returned | `StepWordsTests`, `WorkflowBlocksRunTests`, `LoopEscapeTests`, `StepHeaderRowTests` |

**What infosec had not verified:**

- **A held Escape after the focus moves (H-S14).** With real keys on X11 (KWin), an Escape held 1.5 s after it closed the menu gives the shell nothing: not its press, a repeat or its release. A new Escape after it arrives. Only
  the release could have reached an input method, which is told of it no more. On Wayland it is held by the unit tests alone, and no run had an input method of its own (GTK's simple one).
  **Owed, by hand:** a held Escape on Wayland, and one with a real input method.
- **The room that the rest of the card takes (H-S17)**, from the title to the buttons, without what the box has. With it the title, the sentence and every button are in view in each:

| Window | The thread's view | The rest | The box |
|---|---|---|---|
| 960x640 | 429 | 148 | 188 |
| 1440x799 | 588 | 126 | 188 |
| 1440x800 | 589 | 126 | 320 |
| 1440x900 | 689 | 126 | 320 |
| 1440x900, the drawer open | 457 | 126 | 285 |

**Decided on the way:**

- **Where the delta and infosec differ, infosec's is built.** Not the first `one_of` field is the word, but one that the workflow reads; "gave no answer" is said only for a step that completed.
- **"Blocked" is drawn for the reserved field `blocked` too** (ADR 0069), which every agent has and which ends the loop, not only for a value `blocked`: it is the same outcome in the loop's card. Its reason is never on the header.
- **Only the step's own share of a condition decides on `ok`**: with `all: [reviewer.verdict == "approved", check.exit_code == 0]` an approval is an approval, also when the check of that round failed. So the word never waits for a later step, nor changes with it.
- **"Handed off" beside a word.** The word takes its place; the check mark stands only before one in `ok`.
- **A fault of feature 0048, fixed: Shift+Down and Shift+Up were stuck in a paragraph of several lines.** GTK's letters are lower than their line (18.2 of 21.7 px), and the key looked 1 px beside the letter,
  which is still in that line: it stayed where it was. This round's first correction made that worse, going on to the next paragraph instead (found by its review). Now it looks half a line further, and takes a
  place only if it is drawn on another line (code in a sentence has a lower place in the same line). The column is kept while Shift is down, as before. Where the label breaks a line itself, the place after its last letter is drawn on the next line: past such a line's end it is the letter before. The tests' stand-in for a label
  has the gap now, and `drive_key_selection.py` goes both ways through three lines, a wrapped paragraph, a heading, code, code in a sentence, one from right to left, an empty one, a table and a message.
- **The shell's menu closes at a press anywhere outside it, and as the keys leave it** (code review of this round, a security fault of its first build: Escape took the keys out of the message box into a live shell). Covers lie over the
  thread and its panels, as for the ⋯ menu; for the side panel, `KeyboardFocus.Moved` tells of it. Escape gives the keys back only if the menu has them as it comes: what else has them keeps them, and if nothing has, they wait on
  the bar. The other menus over a shell can't do it: a terminal takes the keyboard only by its own way (`SetFocusable`), so the ⋯ menu, the thread's text menu, the permission list and a dialog never give it to one. A shell's tab has no menu. The menu goes with its drawer
  too, and when another thread comes.
- **Part of a quote** that is selected by itself has no "> "; all of a quoted paragraph has it.
- **DQ-468 isn't applied in a dialog**, which has its own round of stops.
- **Older frames that this changes:** `RoundsBlockedLong` (its box is 320 for 188). The words of a step's header, of the headline and of the notice change in the frames that show them, `WorkflowRows`, `Main`, `RunView`, `StagesDetails`
  and `ThreadStates`, only where an agent gives such a value; the fixtures that measure those have none.

For the designer:

- Which mark stands before an agent's word that isn't an approval? Built is none; the check is `ok`'s alone.
- An agent whose own value is "failed" has "Handed off" or "Done", as "Failed" is Saffron's to say. Should its word be shown in another way?
- Should a part of a quote that is copied by itself have "> " before it?
- Should Tab go on from a pressed text in a dialog too?

## Tool rows: one box for each run

A fault in what is built, from the owner's screenshot of 2026-12-27: consecutive calls are drawn with lines and gaps between them.

- **T-1.** The delta's rule: one run of calls is one box, with nothing between its rows; only something drawn ends it. A reply without words takes no room and splits nothing, while it streams and when the thread is loaded again.
- **T-2.** Each row draws only its own part (Only, First, Middle, Last), on whole device pixels, at 100, 125 and 150%.
- **T-3.** The cause of the gaps is found and named, not covered up. A test holds it.
- **T-4.** The delta's "To check" list, in the pixels: a column down the middle of a box has one colour but for text.
- **T-5.** Inline code in a reply is `title-ink`. "open in terminal" before the outcome (DQ-394) stays in round C, and the new words of a refused row in round D.

**As built** (2026-12-27):

- **The cause of the gaps (T-3).** The list was told of new rows before they had their place in the box, and it measures a row as it is told of it. So every new call was measured as a box of its own, 56 high, and
  drawn 23 (or 34, or 45) high in the middle of that room: 16.5, 33 and 22 px of nothing between rows. A place given afterwards was measured again only for rows that were there before. A step's Tool calls
  tab in Stages had the same fault. Now `ToolRuns` places the rows before the list hears of them (`VirtualRows.Placing`); `ToolRunTests` holds it.
- **The cause of the lines.** Each row drew a whole outline and covered it again where rows met; a tail line of 17.25 put the cover between two pixels.
- **A reply without words** after a call draws nothing, its model line and its dots too, until its first word. After anything else it shows both, as before. Code, a table, a rule, a bullet and "Interrupted" count as drawn.
- **T-2 is met at 100%.** At 125 and 150% a row lies 1 px over the one before (its fill 2), instead of having its edges rounded to device pixels: which pixel an edge falls on changes with every scroll. No line shows between
  rows; the half-covered second pixel of a side line is up to 9 of 255 off for up to 3 px where rows meet. `check-tool-rows.sh` measures it.
- **What a call was for is one line (infosec over 8b530fac, L-1; older than this work).** A Grep pattern with a line end was drawn over the rows beside it, and U+202E turned `fdp.exe` round to read
  `exe.pdf`. Core now makes every row's target with the approval cards' escaping (`ServerText.OnOneLine`), so the thread, Stages, the tooltip and the spoken name have the same text. The event keeps it as it
  came.
- **A turn's model line is always drawn.** Every agent turn begins with a drawn row (the message, "Retried", a step's header or "asked again"), so its first reply never follows a call.
- **A tool's name (infosec over e79b6919, L-3; older than this work).** A tool there is none of has the name the agent wrote. The row and the event log show it on one line with the same escaping, at most
  64 characters; the event keeps it whole, and everything that decides by a name reads that one. In the row a name of over 5 characters makes its own column wider than the frames' 40, up to 12 characters,
  the longest of the CLI's own; past that it is cut, whole in its tooltip. "WebFetch" ran over its target before.
- **A hidden row at the very top (code review of 8b530fac).** With the call above it gone, a model line to be drawn got no view: rows of no height lie above the first row of the range.
  `VirtualListLayout.Range` now begins at the first of them that is to be measured. `ToolRunRandomTests` changes rows at random from fixed seeds and compares them with a plain walk.
- **For the designer, DQ-430:** no frame has a name of over 5 characters: is a wider column in that row alone right? Under such a name the tail and the opened output still start at 52, not
  under the target.
- **For the designer, DQ-431:** 16 are under a box, as the delta's table says, but 14 stay above one, the transcript's own gap; the frames that draw a box have 14 on both sides.
- **For the designer, DQ-432:** a long search pattern is cut at its start, as a path is; the delta says that a long command ends in "…". Which is right for a pattern?

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | Round D only: the user can type a project's command. The rest draws what Saffron already shows in another form |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | Round D only: agents are told that command, as ADR 0074 settled. Copy puts a text on the user's own clipboard, at their press |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Left over shows and deletes what the two lists did |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | No call is added |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** PIA [0010](../privacy/0010-your-own-commands-in-settings.md), for round D, whose own screening is under that round. The rest of the feature changes how Saffron draws and words what it already shows, and each new round is screened again when it is added.

## Round I: infosec's words and criteria (2026-12-29)

Infosec's design review of the answers DQ-440 to DQ-552, before any of it was built: REQUIRES CHANGES in the words and criteria, nothing to redesign. The words here replace the delta's where they differ. DQ-541 and DQ-544 are in [feature 0050](0050-see-the-changes.md). The approving agent's go
into part 5's brief, DQ-552 into part 3's and DQ-551 into part 6's (ADR 0088); the rest is round I. The owner said yes to DQ-545 (2026-12-29: "Yeah implement the long scroll"), built in feature 0050. So did DQ-515 and DQ-551 (2026-12-29: "Yes to both"): ADR 0084 point 4 and ADR 0063 are amended. R-071 gets its addition when DQ-551 is built.

### Round I

**DQ-440: CONFIRMED,** commit and push. No fact is lost. It is used only when no "without hooks" button is offered, and the built title "Nothing was committed: …" stays above it.

**DQ-441: CONFIRMED,** all four.

**DQ-500: correct (Low).** While the field is open the row with the line is hidden (`ShowsLine`), so there is no "line above". "Paste" also invites the user to copy the very line the empty field protects them from. Use:
> "It starts empty, as that line isn't yours. What you save here counts as yours: no thread asks you to accept it first."

Shown only when the line comes from the repository or an agent; a detected line is still filled in. The built sentence under the field stays.

**DQ-506: correct four rows, add one (Medium).** `CommandRunner.MayPass` doesn't run the check again for a missing or old bwrap or libseccomp.

| Reason | What to do |
|---|---|
| Sandbox missing | Install it, then restart Saffron. The file tools still work. |
| Sandbox too old | Update it, then restart Saffron. The file tools still work. |
| libseccomp | Install or update it, then restart Saffron. The file tools still work. |
| Protected path unsafe | See what changed: it must be there, and not be a link. (Corrected by infosec, 2026-12-30; "The file tools still work." went, as both are over 74 characters: the opened row says it.) |

- "Then try again" is right only if `MayPass` also takes those three reasons, with a test.
- "Put it back" can be wrong: a hooks folder named in the settings may never have existed.
- **Missing pair, sandbox couldn't start:** "Saffron's sandbox couldn't start." / "The file tools still work."
- The others are CONFIRMED. They no longer say that no command can run on this machine, or that other commands still do. That is acceptable only while the opened row keeps the whole text (DQ-534).

> **Criterion:** the pairs are the row's only. What the agent is told (`SandboxMessages.For(string)`) doesn't change. A reason with no pair keeps its whole built sentence.

**DQ-507: CONFIRMED.** The agent's own text stays as it is.

**DQ-515: CONFIRMED for an image alone; not for an image inside a link (Medium).** In `[![logo](https://good.com/x.png)](https://evil.com)` the link's words now include the image's address, so `OtherHost` warns that the text names another site. Moved out of the link, that address would read as the link's own and the warning would go.

> **Criterion:** the address in brackets is the whole canonical address, plain text that can't be pressed. For an image inside a link the brackets say whose it is: "(image: https://good.com/x.png)". The link's dialog still compares its site with the image's address, and warns when they differ. Test: the example above.

ADR 0084, point 4 needs its amendment, with the owner's yes.

**DQ-534: CONFIRMED on a condition (Low).** Some rows hold words only the user is told: a process, a path (`ForUserOnly`).

> **Criterion:** the box holds the text the agent was told, whole, and every fact of the two lines that isn't in it. What only the user is told stands apart and is never described as read by the agent. "Refused for you: …" stays in view when the row is open.

---

### The approving agent

**DQ-527: CONFIRMED.** Every built fact is in the four points. Conditions:

> The provider's name is the thread's own. "besides your package registries" is there only when there are registries. The points are whole whenever a yes is asked for: while the switch is off, and also while it is on but needs the user's yes again. They fold only while a model really answers. "What it answered" is there only with at least one answer.

**DQ-529: CONFIRMED.** Keep the model's own note ("This model …") as a line under the points when there is one, Cancel's description, and the built `Danger` look of "Use it anyway"; the frame draws it as an ordinary button.

**DQ-530: order CONFIRMED, one title to correct (Low).** "Refused for you before this" drops who gave the reasons, and those lines have no rule at their left. Keep the built title: **"Refused for you before this, with the model's reasons:"**

> **Criterion:** in such a thread the agent's reason always begins "The agent says:"; today only a network card has it. Nothing else leaves the card: where it starts, its source, its rule, what the network reaches, and the built sentence on why it is the user's. A refused command that is cut says so.

**DQ-531: CONFIRMED.** Without registries: "It could reach api.github.com." The line is there only for an allowed command that asked for the network, with all its sites.

**DQ-532: correct (Medium).** Compared with `ApprovalRouting`:
- "Always" is untrue for a line that can be accepted, a project's workflow step (asked until allowed once in the thread), and a long message.
- "It runs a script" is untrue: the rule is that the command names the skill's folder.
- "From this repository … haven't accepted" is untrue for a command an agent named, and for one that was accepted but isn't in the last commit.

Use the lead **"This one is yours to answer: "** and:

| `UserAskReason` | Words |
|---|---|
| AskingSkill, or the skill rule | it names a skill that asks before its scripts run. |
| LineNotAccepted | it is a listed command that you haven't accepted, or that isn't in your last commit. |
| ProjectsRunStep | it is a workflow's command that you haven't allowed in this thread yet. |
| Publishes | it may publish something, or sign in to do so. |
| Sends | it may send something out. |
| TooLong, HiddenCharacters | it is too long, or holds characters shown as codes. |
| NetworkFormNotListed | Saffron can't tell all that it would reach. |
| StartsElsewhere | of the folder it starts in. |
| MessageCut | your messages here are too long to be sent whole. |
| any other | the line is only "This one is yours to answer." |

**Does it help an agent get round the check?** Little, and only if the user pastes it. It names a kind, never the word or limit that matched. What an agent could gain is a reworded command that goes to the model instead of the user, which is R-100's known residual.

> **Criterion:** the words come from the closed set by its code, never from the command. They are on the user's card only: never in what the agent is told (a Deny included), a tool's result, the question to the model, or an attachment. The log keeps its code alone. A test holds that every `UserAskReason` has words, and that the text the agent gets is the same with and without the line.

ADR 0088, points 4 and 5 change this routing in part 5: check the table again then.

---

### DQ-551: CONFIRMED on conditions (High: A.5.3, A.8.28, A.8.15)
It changes what a commit is, so it needs the owner's yes and an amendment to ADR 0063. Today `CommitRequest` holds only a tree, coverage is judged on the whole folder's tree, and the next list is counted from `ReviewedTree`. So a left-out file would never be offered again, and the record could call a part reviewed.

Criteria, all in Core:

> 1. The request names the files left out, by their ids in the state of that exact tree. An unknown id, or another tree, refuses with `TreeChanged`. A rename is one tick for both its paths.
> 2. With anything left out the review is **not met**, whatever the reviewers returned. `CommitAsync` refuses with `ReviewRequired`; only Commit without review goes on. The UI's dimmed button is not the rule.
> 3. Such a commit is stored as made without review: no reviewer is named for it, and no step is said to have run on it. The same holds in the thread's row, a push, a publish step and a pull request's text.
> 4. The second look (`StillTheTree`) stays on the whole folder. What git has staged is checked against the ticked paths only.
> 5. What was left out is recorded, and is in the next commit's list. Test: leave one of three out, commit, restart; it is still offered.
> 6. A later commit counts as reviewed only if nothing is left out and every path the thread changed is then, in the commit, as the review saw it. A hook that changed a file means it isn't.
> 7. It doesn't complete a publish step, and it doesn't push.
> 8. The notes on hooks, `.gitattributes` and the project's commands look at **all** changed files, as a left-out `.gitattributes` still acts on the commit. The drafted message is made from the ticked files only.
> 9. Files beyond the 500 listed can't be unticked: "and N more files, which all go in".
> 10. A file that appears later comes ticked, and the count says so. With none ticked both commit buttons are dimmed, and Core refuses with `NothingToCommit`.

**Words**
- "reviewer passed all 3 files together, not these 2 alone." is true only when that reviewer's status is Passed for the whole tree and no commit was made since its review. After a commit: "reviewer passed all the changes together, not these files alone." In any other status the built sentence stays.
- For several left out: "2 files stay changed in the folder."
- "They don't hold a commit back" is true only of findings in a review that met the rule's condition.

### DQ-552: CONFIRMED on conditions (Medium: A.8.28)
"Done" is right for the row, as the command did end with 0. It must not read as "the checks passed" anywhere else.

> 1. "Covered" and "Not covered" come from which projects' commands Saffron ran and which files changed, never from an agent or a command's output.
> 2. If the round's changes aren't known (a snapshot failed), the line is: "Saffron can't tell what changed in this round, so other projects may not be covered." If a command's project isn't known, nothing is called covered.
> 3. After a failed or unknown run it says "Ran for: web/.", not "Covered".
> 4. The step's result has what wasn't covered as a field of its own. The developer and the reviewer are given it, and Commit and a pull request's text say it wherever they name the check.
> 5. The run of all projects at the end (ADR 0088, point 6) must have covered every changed project before a workflow says that its checks passed.
> 6. A baseline is compared project by project. A project with no baseline is not judged as passed (ADR 0069).
> 7. Folder names are drawn with hidden characters replaced.

### Round I: privacy screening

Written with the as-built notes, 2026-12-29: the round began from infosec's design review, which had no table of its own.

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | A refused command's record keeps what the agent was told and what only the user is told as two values, `told` and `apart`. Both were in that record already, as one text. What a field would copy is asked as yes or no; its text is never read |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | What only the user is told stands apart in the opened row, and is in nothing the agent, the next step or the log gets |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | Yes, shorter | Removing a project takes its settings too: its review rule, its answer about hooks and its switches. They were left behind in the store before; those of a project removed earlier stay there |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | An image's address is drawn, never fetched. "Draft it" starts the draft that any key or click in the window starts, with the same model |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** an addition to PIA [0010](../privacy/0010-your-own-commands-in-settings.md), accepted by the owner, 2026-12-30: data is kept for less long, and nothing else changes. The deletion is tested (`ProjectCommandSettingsTests`).

### Round I: as built

2026-12-29. In the round: DQ-440, 441, 486 to 525, 533 to 535 and 538 to 540. Nothing changed for DQ-441, 487, 489, 490, 493, 497 to 499, 504, 505, 508 to 510, 514, 520 to 525, 535, 538 and 540: they say "As built".

| What | Where | Held by |
|---|---|---|
| The model line of a message is text (DQ-486) | `CallTexts`, `RowTexts` | `SaidTextTests`, `LongViewDrawnTests` |
| Ctrl+A in Changes takes the diff, in a file's dialog the file (DQ-488, DQ-495) | `ThreadSelection.AllIs` | `ChangesSelectionTests`, `LongViewDrawnTests`, `DialogSelectionTests` |
| "@@ line 214" for a gap in a copied diff (DQ-491), "- " for a copied point (DQ-496) | `DiffLineRow.PassedAs`, `RowPart.CopiedAs` | `ChangesSelectionTests`, `DialogSelectionTests`, `PlainTextTests` |
| Ctrl+C in a dialog's field (DQ-492): the field's when something in it is selected, and always in a password field | `KeyboardFocus.FieldInPlatform`, `Saffron.Platform.Linux/Input/WhatAFieldWouldCopy.cs` | `DialogSelectionTests`; `WhatAFieldWouldCopyTests` on an X display |
| The notice at the window's upper edge over a dialog (DQ-494); Tab from a dialog's text (DQ-539) | `DialogHost` | `DialogSelectionTests` |
| Why the field is empty (DQ-500), no suggestion in Settings (DQ-501), text and no list for a folder that is no repository (DQ-502), what Remove… takes (DQ-503) | `ProjectSentences`, `ProjectsSettingsViewModel`, `ProjectSettingsService`, `ProjectService.RemoveAsync`, `ProjectBelongingsReader`, `RemovingProjects` | `ProjectsPageTests`, `ProjectsTests`, `CommitPanelTests`, `ProjectCommandSettingsTests`, `ProjectConnectionTurnTests` |
| Two lines for each of Saffron's refusals (DQ-506, DQ-507) | `RefusalLines` | `RefusalLinesTests`; that the agent is told what it was, `CommandTests` |
| An opened refusal says all of it once (DQ-534) | `ToolResultPayload.Told` and `Apart`, `ToolCallRow.OpenReason` and `OpenApart` | `RefusalLinesTests`, `CommandTests`, `RunStepTests`, `CommandAnswersRowTests`; the frame `RefusedOpened` |
| "Found 3, no check" (DQ-511); a search cut at its pattern's end, a long path in its middle (DQ-512) | `StepHeaderRow`, `CallTexts.TargetAndWhere` | `CommandAnswersRowTests`, `DrawnTextTests` |
| Where a network command starts, and the note on the last commit, under the command (DQ-513) | `ApprovalCardRow.StartFolderLine`, `CommitNote` | `NetworkCardTests`; the frame `NetworkFolder` |
| An image's address stands after its link and isn't pressed (DQ-515); "Image: " before an image inside a link (DQ-516) | `InlineParser` | `ReplyInlineTests`, `LinkFactsTests`, `MarkdownWriterTests`, `ReplyBlockViewTests`; the frame `ReplySheet` |
| A site under its link's last line (DQ-517), "Copied" beside its table (DQ-518), the address box's edge (DQ-519) | `Tooltip.Under`, `ReplyBlockView`, `DialogHost` | `ReplyLinkSiteTests`, `ReplyBlockViewTests`, `ReplyLinkDialogTests`, `SelectableLabelTests` of the Linux head |
| "Draft it" beside "Not drafted yet." (DQ-533) | `CommitViewModel.ShowsPullRequestDraftOffer` | `PullRequestPanelTests`; the frame `HeldPullRequest` |
| No way without hooks: the fact at 600, then two points (DQ-440) | `RefusalText.Strong` and `Points`, `CommitRefusals` | `CommitRefusalsTests`, `RefusalViewTests`; the frame `WsDoneNoWayOut` |

**Decided on the way:**

- **"Draft it" is there only with nothing to commit.** With changes, the pull request's text is drafted from the commit's message (feature 0036, AC-5), so it can't be started alone, and "Draft a message" starts both.
- **What stands apart in an opened refusal can say a fact again.** The agent's text on a protected folder doesn't say that it may have moved; the user's line does, so all of that line stands apart (DQ-534's criterion: no fact is lost).
- **A row from before this round** has neither value: opened, it shows its whole text, and under it whichever of its two lines isn't in it.
- **The network card's note keeps its built words,** "This line is not in the last commit's commands.yml.". It can also be "This project has no commit to check this line against.". It speaks only when one of them is so; "In your last commit" would be a claim that nothing checks. The lead stays at 600 without a mark (M-1 of round D).
- **A link with words and an image** has "Image: " before the whole link, and the address after all of it. An image without words gives the link its own address as its words.
- **Removing a project now deletes its settings too:** the review rule, the answer about hooks and the switches, which removal used to leave in the store. It does so for the project being removed; nothing cleans up after projects removed earlier.
- **The dialog names all that goes** (infosec, M-1), read at the press, and all of it when that can't be read: also "The values and sign-ins you gave its connections", whether or not their file is still accepted, "Its choices for new threads, git hooks, pushes and pull requests", and "The message you haven't sent" (infosec, L-3), also when it was typed too recently to be saved. Two things that go are not named: what is left of a sign-in after signing out, and the SHA-256 of a refused suggestion where no rule was set. It never reads a value: Saffron's own list says that there is one.
- **"Remove from list" and "Remove project" in a new thread's form show the same dialog** (infosec, L-1). DQ-51 only names the button, and DQ-52 says that removing asks once.
- **Tests let go of a thread on the UI's thread** (`Harness.End`). One whole run failed in `WholeWindowKeyboardTests` as a thread was let go of. That it was let go of on another thread is inferred, not proven: 25 runs without the change stayed green.
- **Two of infosec's lines are corrected** (L-2, I-4): "See what changed: it must be there, and not be a link.", as a worktree's `.git` is a file; and "about 450" repositories, the limit that separate ones meet first. What the agent is told still says "about 500", and that a protected folder "needs a real folder" (D-S25), and the opened row shows it. Both of the agent's sentences change together later, with the text that `AgentIsToldTests` holds.
- **Where git is missing, or a repository has no commit,** "New threads in" still has its list: only a folder that git says is no repository has the text.
- **Frames.** `CommitMessages`, `CommandCards` and `ReplySheet` are older than `RunAnswers`, which wins. New guards after it, a sheet: `WsDoneNoWayOut`, `HeldPullRequest`, `NetworkFolder` and `RefusedOpened`, each at both sizes, and `ProjectRemoving`, the dialog that removes a project with all its points (six then; seven since feature 0051 added the folders left out of the check), whose buttons are in the window at 960 by 640. Four older guards moved with their answers: `ReplyCopiedMinimum` ("Copied" beside its table, DQ-518), and `ReplyLinkFull`, `ReplyLinkFailedMinimum` and `ReplyLinkWarningMinimum` (the dialog is 2 px higher from the address box's edge, DQ-519).
- **The drives.** `check-text-selection.sh` still expected what round H (DQ-462, a connection card's "Input"), feature 0049 (no read check, R-102) and feature 0050 (a long file comes folded) had changed; it now expects what they built, and this round's.

For the designer:

- With the keyboard in the list of changed files, Ctrl+A takes the diff alone too. Keep?
- A file's first part that doesn't begin at line 1 has no "@@ line" in a copy, as no divider is drawn there. Keep?
- The dialog that removes a project has three points more, in infosec's words, for its connections' values and sign-ins, for its choices and for a message not sent. Are the words and their order right?
- Where git is missing, or a repository has no commit, should "New threads in" say so in text, with the reason the new-thread form gives?
- A suggested reviewer shows only after Change is pressed, and nothing hints at it before. Keep, or a small count beside Change?
- The network card's note keeps its built words, and says nothing when the last commit lists the line. `RunAnswers` has "In your last commit" there. Is silence right?
- "Draft it" stands only where there is nothing to commit. With changes, "Draft a message" starts both. Right?
