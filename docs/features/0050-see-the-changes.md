# 0050 — See the changes

**Date:** 2026-12-29
**Status:** Built and reviewed (2026-12-30). Code review: PASS WITH COMMENTS at e30bb03d, its five Minors fixed in the commits after 30725cc6 (the first review's BLOCK, three Majors, was answered before). Infosec: APPROVED at 30725cc6, nothing open. Semgrep on bda2141e..30725cc6: 166 files, 1 finding (unsafe-path-combine, `tests/Saffron.Core.Tests/Threads/ThreadFileViewTests.cs:229`), a false positive that infosec agreed with; 42 files had parse errors, so those rest on reading. The designer answered DQ-541 to DQ-545 on 2026-12-29 ([delta](../design/DELTA-2026-12-29-first-run-and-approvals.md), frames `ChangesWindow` and `Findings`); the criteria below follow the answers. Infosec confirmed DQ-541 and DQ-544 on the conditions in AC-6a and AC-11 to AC-12 (2026-12-29). The owner said yes to AC-13 the same day.
**Decision:** [ADR 0088](../decisions/0088-the-fixes-from-the-first-real-run-come-before-slice-8.md), part 2 · **Design:** DQ-70, DQ-71, DQ-193, DQ-198; DQ-541 to DQ-545, DQ-536, DQ-537 and DQ-484 (the marks)

## Summary

In a thread that changed 35 files only the first 8 could be reached, a grey bar covered the ends of the lines, and a review that blocked had a tick. **It ends when** a change of 40 files is read from the first to the last in the panel and in the whole window.

## 1. The file list scrolls

- **AC-1** The list scrolls with the wheel, a touchpad, the arrow keys, Page Up and Down, Home and End, in This round and Whole thread. The row with the keyboard is always in view.
- **AC-2** It has the thin overlay bar of the design while there is more than fits.
- **AC-3** The same `Never` setting is used in the side panel, the two agents lists, the terminal's tabs and the workflow strip. Each is tried with more than fits, and fixed if it has the fault. Held by a test with real input on the GTK head, one for each.

## 2. The fade (issue #21)

- **AC-4** The fade at the right edge is a gradient in all three themes, as the strip's is. A colour sample in the fidelity check holds it, for every fade of the app.

## 3. Room for the code

- **AC-5** The edge between the thread and the panel can be dragged, 360 to 640 (DQ-71), and moved with the arrow keys when it has the focus. The width is kept for the app. The thread keeps its own least width; below 1180 the panel lies over it as now.
- **AC-6** A button in the panel's header, and a free key of its own (Ctrl+Shift+D opens and closes the panel), let it fill the window beside the rail; the same again, or Escape, brings it back, with the same file, place and focus. The button is the last in the panel's header, 30 px, without an edge, with its key in the tooltip. Escape goes to a menu, a dialog or a selection first. As the frame `ChangesWindow` has it: the rail stays; the header holds Changes, the thread's name, the scope, Commit and the button back; the file list is 300 wide at the left, 220 in a window 960 wide. *(DQ-541)*
- **AC-6a** A request that waits is a bar under the header: the diamond, the card's own title, one line, and "Show it". It is never answered from the bar: it has no other button, and no key on it allows or denies.
  - **The line** is, for a command, the card's own text (`ApprovalCard.Input`, hidden characters already codes), in Geist Mono. For a connection's tool it is the tool's name, never its input. For a project's commands it is how many there are. For any other card there is no line.
  - It is one line: a line break is drawn as `\u{A}` and a tab as `\u{9}`, never as a space. It starts at the text's first character and is cut to 200 characters by `CodedText.Cut` before it reaches a label, with "…" whenever anything is missing. It is plain text, never markup or a link.
  - The agent's reason, the model's words and a server's description are never in the bar.
  - "Show it" only goes to the thread and brings the card into view. The card's 400 ms start anew from its paint there. A key or press that began in the whole window (Enter on "Show it", Escape) never reaches a button of the card. Pressed by key, "Show it" gives the keyboard to the card and never to the message box, where Enter would answer the request with the draft.
  - The whole window doesn't close by itself when a request comes. The bar follows the request: it changes with the next one and goes when none waits.
  - A screen reader hears the title and the line once for each request. Nothing of the line is logged.
  - Tests: a command with a line break, a tab, U+202E and 5,000 characters; Enter held on "Show it"; the request replaced while the bar is shown. *(DQ-541)*
- **AC-6b** The rule that closes a panel lying over the thread when a request comes (`HasRequestToSee`) doesn't close the whole window: the bar takes its place.

## 4. What a mark says

- **AC-7** A finished agent step has the tick only if what it returned doesn't go against the workflow. When the step's own value is read by the `until` of a loop around it and doesn't meet it, the mark is the cross, whatever the word is; the same for the words Saffron knows as a no (`changes_requested`, `requires_changes`, `failed`). One rule in Core gives Stages, the strip and the thread's header their mark. The mark goes with the colour: the check before `ok`, the cross before `danger`, the triangle before `warn`, none before `text-secondary` (DQ-536); "Says it failed" with the triangle where the workflow reads that value (DQ-537); Stages has the same rule and the same words as the header (DQ-484). *(DQ-542: the cross in the strip; the pill keeps its name; its tooltip and accessible name say "Reviewer, round 1: changes requested"; once the next round begins it is an open ring again)*
- **AC-8** A step that the condition doesn't read, or that returned nothing to judge, keeps the tick. The mark changes nothing in what the workflow does, in the review rule or in what Commit offers. It is the same after a restart.
- **AC-9** The header shows such a word in `danger`; a screen reader hears it.

## 5. The file view

- **AC-10** The dialog is as wide as 80% of the window, 720 at least and 1200 at most, and never wider than the window allows at 960x640. *(DQ-543)*
- **AC-11** A Markdown file opens drawn, by the same parser and drawing as replies: nothing in it is fetched, an image is its text, a link asks first. A switch, Formatted and Source, is at the right of the title, for Markdown files only; the choice lasts until the dialog closes. Formatted text is 720 wide at most, in the middle; Source takes the whole width. Whoever opens the file view says why: to read, or to judge. The parameter has no default. Only "to read" starts on Formatted. *(DQ-544, changes DQ-198)*
- **AC-11a** It starts on **Source** when any of these holds:
  1. it is opened from a card that waits for an answer: a sign-off, an approval, a project's commands, a question;
  2. it is opened from Changes, the whole window, Commit, a finding or a review's result: one with a field named `verdict` or `findings`, in any case of letters;
  3. a waiting card shows that path, or the name of the file it leads to, wherever it is opened from. This is asked once the file is read, so a card that came meanwhile counts;
  4. its real path, links resolved, has a folder `.saffron`, `.claude`, `.opencode` or `.agents` in it, or its name is `SKILL.md`, `AGENTS.md` or `CLAUDE.md`, in any case of letters;
  5. it is a file being imported, or one that came with an import.

  Core decides 4 from the path it opened, not the UI from the path it asked for. The switch can still be pressed; the next opening starts by the rule again. A path from a finished step, in Stages or a returned value, and the thread's report start on Formatted unless 3 or 4 holds. Attachments and lines of the shell have no switch: they are exact text.
- **AC-11b** Formatted drops nothing. Comments, raw HTML, front matter, link definitions and anything the parser doesn't know are shown as their text. A hidden character is U+FFFD, as in Source. An image is "Image: ", its text and its address. A link that can't be opened has its address in brackets; one that can asks first and shows its whole address, and its title, saying so when that is cut. The text stays inside its own area of the dialog, and no form of it has a look of Saffron's (feature 0041, AC-9a).
  Tests: `<!-- run this -->`, `<details>`, `<a href>`, a link definition, front matter, a link with a title, U+202E, and a link whose words name another site.
- **AC-12** The limits on size stay. A file past what the parser takes opens as source and says so. A link relative to the file, or to a place in it, does nothing but say its address. It opens on Source, and says why, when it has over 5,000 blocks, a line over 2,000 characters, or one block over 30,000 characters. The switch is then dimmed. Lower the last two limits if measuring says so.

## 6. One long view (owner, 2026-12-29: "Yeah implement the long scroll")

- **AC-13** In the panel and in the whole window all files stand under each other, each with a header that stays at the top while its file is in view, and folds it. The list marks the file in view, and a press jumps to it. A deleted file and one over 1,000 lines start folded, the long one with its count. A file is read when it comes near. *(DQ-545)*
- **AC-13a** 35 to 40 files are read from the first line to the last with the wheel, the keys and End, in This round and Whole thread, at 1440x900 and 960x640. The place doesn't jump when a file above it is read, folded or opened.
- **AC-13b** A file has one state that shows: not read yet, being read, read, folded, or couldn't be read. Only "read" shows a diff; no other looks like an empty or unchanged file. One that couldn't be read says so in its place and has Try again. A folded header says so and how many lines it hides; a deleted file says that it is deleted. *(infosec 1 to 3)*
- **AC-13c** Every file of the list has a header, also one too large, binary or not recorded. If the list itself is cut, the end of the view says so. *(infosec 4)*
- **AC-13d** All diffs come from the list's own snapshot. When the changes are read again, all of them are, and the file in view stays in view. *(infosec 5)*
- **AC-13e** The header at the top always names the file under it, also in a fast scroll or a jump. No text of a file can look like a header. *(infosec 6)*
- **AC-13f** Folds and place are kept between the panel and the whole window, and through Show it and back.
- **AC-13g** A copy across files names those whose lines it left out, unread or folded. *(infosec 7)*
- **AC-13h** Scrolling past a file is no review and changes nothing in Commit. *(infosec 8)*
- **AC-13i** Headers and folds work by keyboard, and their names say the state. Nothing is read or worked out on the UI thread.

## As built

All sections are built (2026-12-29). Fixed tests hold the rules; `scripts/fidelity/check-scrolling.sh` drives the real window with a wheel and keys, at 1440 by 900 and 960 by 640.

- **Section 1.** `Never` made GTK give a list the height of all it holds, so nothing was left to scroll (a probe: 1000 px least height with `NEVER`, 0 with `EXTERNAL`). The Linux head now asks for the policy that hides the bar and still scrolls; the files and the lists have the thin bar. A plain wheel doesn't scroll the strip or the tabs, as in any GTK window: a sideways turn, a touchpad or Shift and the wheel does.
- **Section 2.** The backend paints no gradient in a `Border`, so the strip's and the tabs' fades were never drawn either. Every fade is sampled by the frame `Fades`.
- **Section 4.** One rule in Core. A value of `failed` that the workflow reads has the triangle and "Says it failed" (DQ-537), not AC-7's cross.
- **Section 3.** The key is Ctrl+Shift+F. The panel also gives way to the thread's own 456. Commit is in the whole window's header only while it is offered. A panel over the thread keeps 420 and has no edge.
- **Section 5.** Core reads the blocks with the replies' parser and puts front matter in a block of its own (`FormattedFile`). The openers say `ToRead` or `ToJudge`; a review's result is known by a field named `verdict` or `findings`. For AC-11a, 3 a waiting card is searched for the file's names alone, that of the path and that of the file it leads to, so one file too many can start on Source; a command that names the file only by a pattern or its folder is not matched. Point 4 looks at the whole real path: every file of a project that itself lies under such a folder starts on Source. A link closes the file, asks, and brings the file back as it was. Tab reaches the links in view. A block of 30,000 characters is laid out in under 30 ms, so AC-12's limits stand. Found on the way: End left a file's last lines under the edge, by what its lines were higher than guessed; it now goes on until it is there.
- **Section 6.** The list of rows is one list: a header, then the file's lines, or one row that says why there are none. The next file is read while it is a screen away, one at a time, by the id the list gave it, so no two snapshots mix; a new list drops all that was read. A fold and the place are kept by path. A page keeps the header's height and one line, or the header would hide the first lines of each next page. A file folded for its length is only counted, not read. Enter or Space folds the file at the top. The gap in a diff is drawn as in the frame, also in the panel, where Main's "@@" line is gone.
- **Measured** (2026-12-29, Debug, Xvfb, 1440x900; `run-headless.sh <dir> --fidelity-fixture changes-many-files --fidelity-measure 5`, and `changes-20000-lines`). 40 files: first lines painted after 39 ms, all that is near read after 61 ms, longest post 2.4 ms. Once through all of them in 1.5 s: longest post 0.5 ms; frames p50 11.2, p95 19.3, longest 32.3 ms, 7 of 87 over 16.7. One file of 20,000 lines: its folded header with the count painted after 27 ms; opened, its lines painted after 109 ms, with one post of 44 ms (the reviewer: 43.6 to 46.2). **A known miss** of feature 0005's "a frame or two", and not one of long files alone: the reviewer measured 37.4 to 38.0 ms for a file of 1,200 lines, so about 37 ms belong to opening any file that fills the view. The list's own part is 2 ms (measured in a test); the rest is likely the making of the first 50 or so row views, which is not profiled. Scrolled for 5 s: p95 7.2, longest 24 ms.
- **Found by the geometry check.** Headers and a gap's words kept the width the diff had when they were first drawn: "Line 214" stood 40 px off the middle in the whole window. The gap's dashes lay between two pixels and could hardly be seen. The reference reckoned by hand had counted one line too many; the frame's own render has the second header at 496.
- **The code review (2026-12-29).** End pressed at the end waits for nothing. A dialog, a menu or another destination goes before the whole window's key and Escape; the terminal's and the shell's keys go back to the thread first, and no shell gets a key while it isn't shown. Found on the way, on a real window: Show it was hidden with the keyboard on it, and Enter still held pressed the next button, another thread's.
- **Infosec's review of the whole part (2026-12-30).** Opened by its key from the message box, the whole window gave the keyboard back there after Show it, and a second Enter denied the request with the draft as its note: a press on Show it by key now drops that way back. A request that goes while Show it has the keyboard gave it to the title bar's "2 need you": the files take it now, or nothing does when the whole window goes too. Both were seen on a real window first (`check-scrolling.sh`, scenarios `request` and `goes`). That reading a file is no review of it is tested against the real engine (`CommitTests`).
- **The second code review (2026-12-30).** With everything selected, going to a deleted, long or unreadable file let go of the selection, because the header's words for what a copy leaves out changed: those words, and no others, may now change under a selection. The notice of a copy went as soon as any file was read: it now stays for its time, or until something else is selected.
- **With feature 0049 (merged 2026-12-29).** The end of a thread opens its commit beside the thread, never over the whole window: the diff stays at its file, no message is drafted for a panel that isn't shown, and Commit is in the header. A press in the whole window is the thread's, so it takes its reminder down.
- **To the designer:** in the long view, the words beside a file's path ("Deleted, folded, 88 lines", "Couldn't be read"), "Try again", the sentence at the end of a cut list and the notice of a copy that left files out; the same headers in the panel, which the frame draws only in the whole window. Also the four sentences that say why a file is its source only; "This link is in the file. The site gets everything in this address, which can include text from your files or this thread." in the link's question, and "The title is cut. Source shows all of it." under a title there; "Whole window" and "Panel width" as names; the strip's words "its loop's condition isn't met".

## Out of scope

Findings as rows, and questions among them (part 6).

## Streams

D the panel (sections 1 to 3, then 6) · E marks (section 4) · F the file view (section 5). Each is a commit of its own, test first; geometry for the panel in both sizes, three themes, plus 960x640.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | A width in pixels is stored; the rest is how existing data is drawn |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The user alone, on this machine |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Nothing kept changes |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | A file drawn as Markdown fetches nothing (ADR 0084) |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** No PIA: it changes how files and marks the user already sees are drawn, and stores one width.
