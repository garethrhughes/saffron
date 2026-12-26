# Delta 2026-12-27: loops, stages and workflows

The fifth round over the questions open on 2026-12-27: DQ-207 to DQ-209, DQ-235, DQ-236, DQ-281, DQ-283, DQ-284 and DQ-287. **As
built** means the build's words and look stand; **Change** says what is different. Where an answer's text and a frame disagree,
**the frame wins**.

New frame, on the canvas page **Answers 2026-12-27: loops and stages** and in this folder: `LoopsAndStages.dc.html`, an answer sheet. No
existing frame changed, so nothing has to be queued.

## What the build has to change

1. **"The infosec agent"**, not "The infosec", on every loop card (DQ-235, DQ-236).
2. **One more round isn't filled** on a card for a round that changed nothing, or for a blocked agent (DQ-235, DQ-236).
3. **What a blocked agent said comes first**, labelled "What it said" (DQ-236).
4. **A security review that required changes** has the warn triangle on the Done row (DQ-207).
5. **The strip's Skipped pill says why** in its tooltip and accessible name (DQ-209).
6. **A workflow that can't be chosen** has the triangle, and its reason at full strength (DQ-208).
7. **A workflow that can never start** is such a row too, in the menu and in the lists (DQ-284).

## Answers

- **DQ-207. As built**: "ready to commit" at the right, and the headline as a second line that wraps. **Change:** with "requires changes" the
  line has the warn triangle and `text-primary`. Not `danger`, and the row keeps its tick: the workflow did end. "Approved" stays in
  `text-secondary` with no mark.
- **DQ-208. Change.** The triangle, as for an agent (DQ-57), and the reason in `text-primary`. Only the name and the step count are quiet, in
  `text-secondary`. No opacity on the row: it made the one line that matters the hardest to read.
- **DQ-209. As built**, the open ring, "skipped, no command" and the note. **Change:** the pill's tooltip, "Skipped: no check command, so no
  tests ran." Other skips say theirs in the same place: "Skipped: its condition was false."
- **DQ-235. As built**, the titles and the bodies, but for "The {agent} agent still hasn't met the loop's condition." "{N} rounds used, and the
  {agent} agent still hasn't met the loop's condition" goes the same way. **Change:** no filled button. On the card for rounds used up One
  more round stays filled. Take over in the terminal stands where the rounds card has it.
- **DQ-236. Change.** "The developer agent says it is blocked"; then the box "What it said", drawn as data, as built; then the body without the
  sentence "What the agent said is below." The other bodies lose it too: a round whose rest ran, one that ran and passed, and a step outside
  a loop. Buttons as in DQ-235; outside a loop, Try again.
  **As built:** what the step header adds, in `text-secondary` after the outcome, and the sentences in Stages.
- **DQ-281. As built**, the placeholder and the line over the composer.
- **DQ-283. As built.** "loads" in `ok`, "doesn't load" in `danger`, and the reason as a tail line under it, where there is one.
- **DQ-284. Answered.** Such a workflow isn't ready, so it is drawn as DQ-208's row and can't be chosen. The same triangle and line stand under
  its name in Workflows and in Agents and skills, where it can still be opened and edited. The sentences:
  - "It has no agent step, so there is nothing to start with."
  - "It begins with a sign-off. Put an agent step first."
  - "Its agents carry two different skills named {name}."

  Whether it can start is worked out where the file is read, by the rule the start uses, so the two can't disagree. The start keeps its
  own check, as a file can change in between.
- **DQ-287. As built.**
