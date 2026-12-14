# 0022 — Command output you can see, and commands stay in the folder

**Date:** 2026-12-14
**Status:** Built (2026-12-14), merged 85ffde6: reviewer passed with comments after three rounds, infosec approved with
comments ([ADR 0066](../decisions/0066-command-output-you-can-see-and-commands-stay-in-the-folder.md)). Follow-up: a test that
drives `VirtualList` itself keeping the reader's place after rows are removed above it (carried into feature 0023).
**Source:** Manual: Gareth Hughes, 2026-12-14, feedback on the 5a build (screenshot of a Feature cycle thread): "it's quite
hard to see what's going on when an agent is doing something, displaying the output from the commands somewhere from
std out would be good, also those texts 'waiting' are often out of position", then "yes please" and "can we disallow
cd ../../../../ style traversal". Decisions: [ADR 0066](../decisions/0066-command-output-you-can-see-and-commands-stay-in-the-folder.md).
**Builds on:** feature 0003 (command rows, D-17, the approval card, `CommandRules`), feature 0006 (the sandbox, the
remembered folder), feature 0016 (`OutputTail`, run steps).
**Frames:** `Main` (tool rows, lines 163 to 169), `States` (the status word and marks). No frame has the opened output yet.

Note: feature 0021 is taken by work in one of the owner's own Saffron threads; this brief is 0022.

## Summary

A running command shows its last lines as they arrive, and any command row opens to show its whole output. The status
word is never cut off. A step's text output reads as lines, not an escaped JSON string. A command that `cd`s or climbs
with `..` out of the thread's working folder is refused before it runs, and if one ends outside it anyway the next
command starts back in the folder.

## Scope

**In scope:** the five points below. **Out of scope:** the terminal drawer and command tabs (ADR 0013), colour from ANSI
codes, searching the output, file tools (already held beneath the root), the CLI's own tools.

## Acceptance criteria

### Live and full output

- **AC-1** While a command runs, its row shows its last two non-empty lines of output as they arrive (the same tail
  lines it shows when it ends), updated at most every 100 ms through the thread's batched view-state deltas. A row
  waiting for approval still shows nothing new.
- **AC-2** The live text is held in memory per running call, as an `OutputTail` of at most 64 Ki characters, and is
  dropped when the call ends. No new event kind is written; the stored record (the tool result and its blob) is unchanged.
  A test proves nothing of the output reaches a log sink.
- **AC-3** Pressing a command row, or Enter or Space on it when focused, opens its output under the row; pressing again
  closes it. A finished call shows its kept output (from the tool result's blob, up to 4 MiB, with "Output cut at 4 MiB."
  when `KeptTruncated`); a running call shows the live text and keeps its end in view until the user scrolls up. The
  opened output is read-only and selectable, Geist Mono, at most 320 high with its own scroll, and its lines are
  virtualised (as `GivenLineRowTemplate` / the file view's lines) so a large output never becomes one label. Opening is
  per row, not stored, and survives the row being recycled while scrolled away.
- **AC-4** The row's accessible name says whether it is open ("output shown"); the open output is in the accessible tree
  as one text region.
- **AC-5** Output is cleaned before it is drawn, in Core, not the UI: ANSI CSI and OSC sequences removed; a carriage
  return not followed by a line end keeps only the text written after it on that line; hidden and direction-changing
  characters drawn as `\u{XXXX}` by `CommandRules.ForDisplay`'s rule. Tests cover each, and a sequence cut across two
  chunks.
- **AC-6** A file call's row is unchanged: it does not open.

### The status word

- **AC-7** The status word ("waiting for you", "allowed once · done", "denied by you", ...) is never cut and never drawn
  past the row's right edge, at the design size and the minimum window size, including when a row's status changes
  while it is shown (running → waiting for you → allowed once · done) and when a recycled row view is given a row with a
  longer word. The target column gives way to it. A geometry or layout test holds it.

### Text output as text

- **AC-8** Wherever the conversation shows a step's returned value or a run step's output (the screenshot: the checks
  step's output given to the developer's second round, drawn as one JSON string ending `\n"` and `}`), a string with line
  ends is drawn as its lines. The developer finds where this block is drawn and states it in the hand-back. The raw JSON
  toggle, where one exists, still shows JSON.
  - As built: the block is the `checks` run step's returned value (the returned block in the thread, and the Stages
    Result tab's box beside the fields). Rule ([ADR 0066](../decisions/0066-command-output-you-can-see-and-commands-stay-in-the-folder.md),
    point 9): a run step's `output` is cleaned and drawn as its last 50 lines under "And N earlier lines." in the note
    style; any other text field is drawn whole up to 400 lines, then "And N more lines.". The Stages box is titled
    "Returned" and keeps a multi-line string's lines between its quotes, a quote in them escaped.
    Only a quote is escaped in those lines, so a run step's `\u{1B}…` marker is drawn once, not as `\\u{1B}…`. Finished
    output (an opened row, the stored tail, a run step's `output`) that ends inside a terminal sequence ends with the marker;
    live output drops it, as the rest may still arrive.

### Staying in the folder

- **AC-9** Before a command is asked about or run, Core's permission engine refuses it, with the reason
  `leaves_working_folder`, when its text has any of:
  - a `cd` or `pushd` (as a command word, including after `;`, `&&`, `||`, `|`, `(`, or a newline) whose target, resolved
    lexically from the folder the command starts in, is outside the thread's working folder;
  - a `cd` with no target, `cd ~`, `cd ~user`, `cd -`, `popd`, or a target containing `$`, a backtick, `*`, `?` or `[`;
  - any word (quoted or not) with a `..` path segment that, resolved from the start folder, climbs above the working folder.
  Absolute paths that are not a `cd`/`pushd` target are not refused. A `cd` within the folder (`cd src`, `cd ../x` from a
  subfolder that stays inside) is allowed.
- **AC-10** A refused command's row says "refused"; the agent's result is: "Saffron refused this command: it leaves the
  project folder. Commands run inside the project folder; use paths inside it." The approval card is never shown for it,
  and an Always-allow rule cannot allow it.
- **AC-11** If a command ends in a folder outside the working folder (the control stream's last folder), the remembered
  folder is not updated to it: the next command starts in the working folder and its result begins "Started in the
  project folder; the last command ended outside it." A remembered folder already stored outside (an old thread) is
  treated the same way.
- **AC-12** The working folder is the one the command policy is built from (`CommandPolicy.For`'s `workingDirectory`),
  compared after resolving links (`FolderPaths.Resolved`); the check is a pure function with table tests covering at least
  the cases above, quoting, `cd` inside a `$(...)`, and a folder name with spaces.
  - As built, after the review of c90393f: redirections and their targets are not arguments (`cd >/dev/null /`, `2>`,
    `&>`); a backslash before a line end joins the lines; a heredoc's body is not command text; inside double quotes a
    backslash is kept unless it comes before `$`, a backtick, `"`, `\` or a line end. Also refused: a `cd` target with
    `{`, any `CDPATH` assignment, `eval`, `builtin`/`command`/`exec` before `cd` or `pushd`, and `sh`/`bash`/`dash -c`
    whose script leaves by the same check or cannot be read. The command runs from the folder the check read.
  - After the re-check of 476eff0: text the check cannot read to its end is refused (a quote, `(`, `$(` or `((` left
    open, a heredoc whose word never comes); `<<` inside `$((…))` or `((…))` is a shift, not a heredoc; a heredoc's word is
    read with its quoting (`<<"E O"` ends at the line `E O`).
  - A workflow's `run` step from `.saffron/commands.yml` that does `cd ..` out of the folder is now refused, as an agent's
    command is.

### Records

- **AC-13** Risk register: R-074, live and full output on screen (confidential text shown, never logged or stored beyond
  the existing blob); R-075, the folder check is textual and can be got round by a command that hides its target, with
  AC-11 and the sandbox behind it. Data inventory and PIA 0001 updated if the output handling changes what is kept (it
  should not). DQ-226 (the opened output's look), DQ-227 (live lines' look), DQ-228 (the refused row's sentence) added
  here and to the designer note.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | Command output is already kept in the tool result's blob and shown as a tail; this shows more of it on screen. The live text is held in memory only while the call runs and is never logged or stored |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | Only the user, on their own screen; the agent already receives the output |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | No new store; the live copy is dropped when the call ends |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | Nothing leaves the machine |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It shows a command's output; it infers nothing |

**Result:** No PIA: command output is already kept and shown on this machine only, and this part adds no new store, recipient or log.

## Designer questions

- **DQ-226** The opened output under a command row: its background, border, height cap (320 built), and the cut line.
  Built: selection is per line (each line is its own selectable label; the region's text is in its child lines, which a
  screen reader reads one by one). Every command row is now a tab stop (Enter or Space opens it), except a refused or
  denied one, which has nothing to open. The Stages Result tab's box beside the fields is retitled "Returned" (it was
  "RETURNED JSON"): it no longer shows JSON, but the reply with a string's lines between its quotes.
- **DQ-227** A running command's live lines: the same tail style as a finished one (built), or dimmer while running.
- **DQ-228** A command refused for leaving the folder: the status word ("refused", built) and whether the row says why.

## Checks

The commands in AGENTS.md, plus `scripts/fidelity/check-geometry.sh` for the tool row frames.
