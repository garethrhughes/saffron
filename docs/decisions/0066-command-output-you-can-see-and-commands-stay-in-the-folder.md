# 0066 — Command output you can see, and commands stay in the folder

**Date:** 2026-12-14
**Status:** Accepted. Points 1, 2 and 5 are Gareth Hughes's, 2026-12-14: "it's quite hard to see what's going on when an
agent is doing something, displaying the output from the commands somewhere from std out would be good", then "yes
please" to the plan, and "can we disallow cd ../../../../ style traversal". Points 3, 4 and 6 to 8 are accepted on record
([ADR 0042](0042-what-comes-to-the-owner.md)).
**Related:** feature 0003 D-17 and DQ-31/DQ-39 (a command row's two-line tail), [ADR 0038](0038-saffron-runs-commands-in-its-own-sandbox.md)
(the sandbox), proposal 0002 section 2 (the remembered folder), [feature 0022](../features/0022-command-output-and-staying-in-the-folder.md).

## Context

On first real use of the Feature cycle the owner could not tell what an agent was doing. A command row draws nothing
while its command runs and only its last two lines when it ends (D-17, DQ-39); a two-minute `dotnet build` is a row
with a dot. The full output is already kept (up to 4 MiB, in the tool result's blob) but there is no way to see it. The
same screen showed the status word "waiting for you" cut off at the row's right edge, and a step's command output
shown as one JSON string with every line end drawn as `\n`.

Agents also climb out of the project with `cd ../../..`. The sandbox shows nothing of value there (home and the data
folder are empty, the rest read-only), but the agent gets lost, the next command starts in the folder it ended in, and
it reads as an attempt to leave the project.

## Decision

1. **A running command shows its output as it arrives.** Its row draws its last lines live, at most every 100 ms,
   through the batched view-state deltas; nothing new runs on the UI thread. This replaces D-17's "nothing new is
   drawn while it runs".
2. **A finished command's whole output can be opened.** Pressing a command row (or Enter on it) opens its kept output
   under the row, read-only, selectable, in Geist Mono, its lines virtualised so 4 MiB never becomes one label; a second
   press closes it. Pressing a running row opens the live output and follows its end until the user scrolls up.
3. **The live output is not an event.** Chunks are held in memory for the running call only, at most the last 64 Ki
   characters (`OutputTail`), and dropped when the call ends; what the record keeps is unchanged (the tool result's
   blob). Nothing of it is logged. A thread reopened after a restart shows the kept output, never a live one.
   *Amended by [ADR 0085](0085-slice-7-in-three-parts.md), point 7 (2026-12-26): a stopped command's output is kept too, and a view opened while a
   command runs gets the live output at once.*
4. **Output is drawn safely.** Terminal escape sequences are removed, carriage-return overwrites keep the last write of
   the line, and every hidden or direction-changing character is drawn as `\u{XXXX}`, by the rule the approval card and
   the diff share (`CommandRules.ForDisplay`).
5. **A command that leaves the working folder is refused**, before it is asked about or run. Saffron reads the command
   text: a `cd` or `pushd` whose target is outside the thread's working folder (resolved from the folder the command
   starts in, `..` included), whose target is home (`cd`, `cd ~`), the previous folder (`cd -`) or cannot be known from
   the text (an expansion, a substitution, a glob), and any word with a `..` segment that climbs above the working
   folder, are refused. The row says "refused" and the agent is told: "Saffron refused this command: it leaves the
   project folder. Commands run inside the project folder; use paths inside it." Absolute paths that are only read
   (`/usr/include`, `/bin/ls`) are not refused: the sandbox already decides what they can see.
6. **The remembered folder never leaves the working folder.** If a command ends outside it anyway (a script that
   changes folder, text the check could not read), the next command starts in the working folder, and the agent is told
   so in that command's result: "Started in the project folder; the last command ended outside it."
7. **The status word always fits.** It is never cut: the row's target gives way to it.
8. **A step's text output is shown as text.** A string value whose content has line ends is drawn as its lines, never as
   a JSON string with `\n` escapes, wherever a returned value or a run step's output is shown in the transcript.
9. **How much of a long text is drawn** (the coordinator, on the review of c90393f, M2, on record). A run step's `output`
   value is a command's: it is cleaned as a command row's output is, and drawn as its last 50 lines, with "And N earlier
   lines." above them in the note style, never as a line of the value. Any other text field (an agent's prose) is drawn
   whole up to 400 lines, then cut from the end with "And N more lines.", as lists are. The Stages Result tab's box beside
   the fields is titled "Returned": it draws a string with line ends as its lines between its quotes, a quote in them
   escaped, so the text cannot pass for another field (infosec L-4).
10. **A command the check cannot read to its end is refused** (on record, review of 476eff0): an open quote, `(`, `$(`
    or `((`, a heredoc whose end line never comes, or a substitution inside arithmetic. The agent gets point 5's sentence;
    a separate reason was not added, so the agent-facing text is unchanged.

## Consequences

- D-17 and DQ-39 are amended for running commands and for opening the output; the look of the opened output and of
  the live lines are new designer questions (DQ-226 to DQ-228). The build follows the existing tool row tokens until the
  designer answers.
- Point 5 is a text check and can be fooled by a command that hides its target; it is defence in depth, not the
  boundary. The boundary is still the sandbox (ADR 0038), and point 6 catches what the text check misses.
- An agent that legitimately needs a sibling folder (a monorepo's neighbour) cannot reach it by `cd`; the project should
  be added at the folder that holds both.
- The risk register gains R-074 (live output on screen) and R-075 (the folder check's limits).
