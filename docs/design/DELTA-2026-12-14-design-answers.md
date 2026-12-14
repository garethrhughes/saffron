# Delta 2026-12-14: answers to DQ-153 to DQ-195

Answers to the questions raised while building the 2026-12-08 answers (feature 0015), slice 4b (feature 0016) and
slice 4c (feature 0018). **As built** means the placeholder stands; **Change** says what is different. Where an answer's
text and a frame disagree, **the frame wins**. Sentences are written as they should appear.

New frames, on the canvas page **Answers 2026-12-14** and in this folder:

| Frame | Answers |
|---|---|
| `WorkflowCards.dc.html` | DQ-164, DQ-166 to DQ-172, DQ-174 to DQ-177, DQ-179, DQ-180, DQ-183, DQ-187, DQ-193, DQ-194 |
| `StagesDetails.dc.html` | DQ-153, DQ-154, DQ-157 to DQ-163, DQ-165, DQ-182, DQ-184 to DQ-186, DQ-188 to DQ-192, DQ-195 |

Both are answer sheets. Cards in `WorkflowCards` are drawn at 620 wide, not at the transcript's width, so take sizes and
spacing from them, not widths. No existing frame changes, except one correction to the 2026-12-08 delta (DQ-155).

## What the build has to change

1. **Stages is reached from the strip** (DQ-188): the Conversation | Stages switch moves to the strip's right end, and
   Open report sits beside it. The thread header doesn't change in Stages.
2. **Only the pills scroll** in a long strip, with edge fades; "Workflow", the round and the switch stay (DQ-189).
3. **"Built in", not "Saffron"**, for the app's own agents and workflows, in the lists, the chip menu and the Agents
   screen; the hidden reason names what hides it; the read-only line gets Duplicate (DQ-165, DQ-184 to DQ-186).
4. **The chip menu's Agents section matches Workflows**: top headings, place sub-headings only when there is more than
   one place, models at the right (DQ-159).
5. **File names keep their extension** in a broken or badly named workflow or agent (DQ-157, DQ-158).
6. **Reduced motion stills the spinners and the working dot** (DQ-163).
7. **A general rounds title**, with the condition under it (DQ-166).
8. **Toolchain folders get their own card** on Providers, "Folders commands can read" (DQ-182).
9. **Sentences**: DQ-154, DQ-161, DQ-162, DQ-167, DQ-169, DQ-171 to DQ-173, DQ-177, DQ-179 to DQ-181, DQ-183, DQ-187,
   DQ-190, DQ-192, DQ-194, DQ-195 below.

## From building the 2026-12-08 answers

- **DQ-153.** As built: "Saffron can't open this file: it can't be read."
- **DQ-154.** Change: "Saffron can't open this file: it's larger than 256 KiB.", DQ-138's look.
- **DQ-155.** Confirmed: "two of its agents carry different skills named {name}.", after "The workflow couldn't be
  started:". The 2026-12-08 delta's DQ-148 is corrected here.
- **DQ-156.** Plain is fine: the reason is one string. The frame's Geist Mono is decoration.
- **DQ-157.** Change: the file name **with** `.yml` ("broken.yml"), as its problem line names it.
- **DQ-158.** Change: the file name as it is (hidden characters cleaned), with its extension; the reason "Its file name
  can only use lower-case letters, digits and hyphens."
- **DQ-159.** Change (`StagesDetails`): both sections the same. Top headings Agents and Workflows; the place headings
  (This project, Every project, Built in) stay as sub-headings, 11.5 px 500 `text-secondary`, indented to the names, shown
  only when a section has items from more than one place. Models at the right.
- **DQ-160.** Confirmed.
- **DQ-161.** Change: drop "hidden:": "The workflow couldn't be started: this project has a workflow of the same file
  name."
- **DQ-162.** Change the form to match the rest of the app: the first six, then " and K more".
- **DQ-163.** Yes: with reduced motion a spinner is drawn still (the same ring, not turning) and the working dot is
  solid, not pulsing.

## Slice 4b

- **DQ-164.** As built: a raised button with the word as written (first letter upper case, cleaned), after Request
  changes and before Stop, in the file's order.
- **DQ-165.** Change: **Built in**. "Saffron" names the app, not where a file lives.
- **DQ-166.** Change: "{N} rounds used, and the loop still isn't done", with the condition as written under it in Geist
  Mono `text-secondary`, then the frame's sentence. The frame's specific title stays where the build already writes it.
- **DQ-167.** "Type what should change in the box below first, then Request changes." in the card, `warn`, with the
  info icon; focus moves to the composer; it goes when you type.
- **DQ-168.** As built.
- **DQ-169.** Change: over a minute, minutes and seconds: "Exited 3 after 1 min 15 s." / "Timed out after 10 min."
- **DQ-170.** As built, drawn: in `term-bg`, the terminal icon, the command in Geist Mono, the outcome (check and
  "Exited 0" in `ok`; cross and "Exited 3" or "Timed out" in `danger`), the time, and a chevron that opens the output.
- **DQ-171.** Title "The loop ran out of rounds"; "It ran {N} rounds and its condition still isn't met, so the workflow
  stopped here." Retry and Stop.
- **DQ-172.** Card: "Saffron couldn't save your answer, so nothing changed. Try again." (`danger`, where the hint was).
  Composer: "Saffron couldn't save your message, so it wasn't sent. Your text is still here."
- **DQ-173.** "This workflow can't start: its first step asks for your sign-off before anything has run."
- **DQ-174.** As built.
- **DQ-175.** As built: Send stays refused at the rounds card. The fold row has no summary.
- **DQ-176.** As built.
- **DQ-177.** "Round 3 of 3, the last: Request changes sends your message to the architect, but the loop won't go round
  again." It replaces the "goes round again" line.
- **DQ-179.** Denied: title "The command wasn't run", "You denied it." (or the fixed rule's own sentence). Can't run:
  title "Saffron couldn't run the command", the sandbox's reason as a sentence. Retry and Stop.
- **DQ-180.** Title "Saffron couldn't write the report", the reason as a sentence. Retry and Stop.
- **DQ-181.** "This workflow can't start: it has no agent step."
- **DQ-182.** Change (`StagesDetails`): a card of its own, "Folders commands can read", under Tools Saffron runs. An
  opening sentence: "Commands run in the project's folder and can't see your home folder. These folders are the
  exceptions, read-only, so tools like dotnet and node work." Rows: the path in Geist Mono (home as ~), a "detected" tag,
  a ghost Remove. A path box and Add at the foot, Enter adds; a refused folder's reason under it in `danger`. The last
  line: "Inside these folders, files that hold keys or passwords stay hidden."
- **DQ-183.** One line for both: "Saffron runs this step itself, so it doesn't take a message." with the ghost Run it
  again. Project gone: "This project's folder isn't at {path} any more." with no button.
- **DQ-184.** Change: name what hides it: "Hidden: this project has its own {name}." / "Hidden: your home folder has
  its own {name}."
- **DQ-185.** "Built in" (DQ-165).
- **DQ-186.** Change: the "Built in" section comes last, after Import, with its count, listing every built-in agent.
  The line: "Built into Saffron, so it can't be changed here. An agent called {name} in this project or your home folder
  takes its place." with **Duplicate**, which copies it into this project to change.
- **DQ-187.** The source sits under the command, 12.5 px `text-secondary`: "From check in this project's
  .saffron/commands.yml." / "Written in this project's workflow file." / "Written in Saffron's built-in workflow file."
  The rule line follows: "A workflow's command asks every time it runs." No Always allow.

## Slice 4c

- **DQ-188.** Change: the thread header doesn't change in Stages. The **Conversation | Stages** switch sits at the
  strip's right end, after the round and a 1 px divider; Open report joins it once a report exists. Also: a pill, "Stages"
  in ⋯ after Events, Ctrl+Shift+G (⌘⇧G). Esc goes back to Conversation. RunView's own header is replaced by this.
- **DQ-189.** As built, plus: only the pills scroll; "Workflow", the round and the switch stay. 24 px fades at edges
  with more; the current pill is kept in view. The loop sentence moves into the round's tooltip when it doesn't fit.
- **DQ-190.** Change: "LOOP · ROUND 1 › LOOP · ROUND 2", outer first, each level indented 12 px more.
- **DQ-191.** As built, plus: underscores as spaces; "working", "needs you", "not yet" for rows that are running,
  waiting, or never ran; a run's "timed out".
- **DQ-192.** The condition as written, its result in Geist Mono, then: "The loop went round again: {agent}, round n." /
  "The loop ended. Next: {step}." (or "The loop ended, and so did the workflow.") / "Took this branch: {first step}." /
  "Passed this branch over: {step} was skipped." (several: "{step} and N more were skipped.").
- **DQ-193.** As built: a dialog 720 wide, up to 80% of the window's height, the path as its title, "Read-only", Close.
  Esc closes and focus goes back to the link.
- **DQ-194.** "This file is outside the thread's folder, so Saffron won't open it." / "There's no file at this path any
  more." / "This file is larger than 2 MiB, too large to open here." / "This file isn't text, so Saffron can't show it."
- **DQ-195.** One line above the text: "Rebuilt from the workflow and the earlier steps' results, not a copy of what was
  sent." A diff value is a `text-secondary` line where the diff went: "The thread's diff when this step began: {N}
  characters. The diff itself isn't kept."

## Added later on 2026-12-14: DQ-197 to DQ-199

- **DQ-197.** As built, with one change: while the step is still running, "Nothing returned yet." Otherwise "Nothing
  returned.", "No tool calls.", "No messages.", in 12.5 px `text-secondary` at the top left of the tab, where its first
  row would be.
- **DQ-198.** The raw view stands, and `WorkflowCards` is corrected: it wrongly drew a rendered look that the Agents
  screen doesn't have. Every opened file, Markdown included, is text in the Agents screen's Markdown view look (Geist Mono
  12.5 on `term-bg`, line height 1.7). Change: long lines **wrap** rather than being cut, since a Markdown paragraph is
  one line; only a line past 2,000 characters is cut, ending "…" and the number of characters left. A rendered reading
  look is a separate piece of design work, for later.
- **DQ-199.** Each gets its own sentence: "Saffron isn't allowed to read this file." / "This is a folder, not a file." /
  "This isn't a regular file, so Saffron won't open it." (a device, a socket or a pipe).
