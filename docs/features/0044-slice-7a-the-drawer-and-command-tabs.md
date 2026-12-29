# 0044 — Slice 7a: the terminal drawer and command tabs

**Date:** 2026-12-26
**Status:** Built (2026-12-27); reviewed by the code reviewer and infosec, findings fixed; driven on the real engine with a script in the model's place, not yet with a real model or on a real desktop. The owner accepted R-098 and keeping a stopped command's output (Gareth Hughes, 2026-12-26: "yes to all")
**Decision:** [ADR 0085](../decisions/0085-slice-7-in-three-parts.md), points 1 to 7 · **Builds on:** feature 0022 (command output), 0002 (the composer)
**Frames:** `WsTerminal` (the drawer), `WsFailed`; keys and sizes: DQ-6, DQ-9, DQ-72, DQ-80, DQ-89
**Risk:** R-074, R-098

## Summary

The thread gets a drawer under it, with a tab for each of its commands. The user watches a command run there, or opens a finished one from its
row, selects lines, and attaches them to the next message. **It ends when** three failing lines of an agent's test run are sent back from its tab.

## Scope

**In:** the Terminal button and its key; the drawer; command tabs; colour; line selection, Copy, Attach; the chip on the composer.
**Out:** the shell, "+", Split, Run again in my shell, Take over (7b); background commands, Stop, "1 running" (7c); searching the output; colour
under a command's row; attachments from anywhere else.

## Acceptance criteria

**The drawer**

- **AC-1** The header has Terminal after Changes, its border the accent while the drawer is open. Ctrl+Shift+T (⌘T) does the same, from the composer
  too. When the header gives way, Terminal moves into ⋯, above Events, before Changes becomes its icon (DQ-80, DQ-89).
- **AC-2** The drawer is under the thread and its composer, in the thread's column; the right panel beside it keeps its full height. It is 232 px high at first,
  140 px to 60% of the window by its splitter (DQ-9), which also works by keys, and double-click resets. The height is remembered. A window too low for the thread's minimum
  and the drawer gives the drawer less, never below 140; the composer is always whole.
- **AC-3** Maximise gives the drawer the thread's place, header and strip kept, and the button then says Restore. Close, or the key, shuts it.
  Whether it is open belongs to the thread's view and isn't stored. A waiting approval is never hidden without a sign: while the drawer is maximised and the
  thread needs the user, the drawer's bar says "Waiting for you", and pressing that restores the drawer and brings the card into view. By key it also moves the keyboard to the card, an exception to feature 0003's D-19: to the card itself, never to a button that allows, and a key pressed just after the move answers nothing. A card too high to be shown whole gets the focus with its top shown. Where the thread's place is lower than the card, the drawer gives way, to no less than 140 px, and takes its height back when the thread no longer waits, when it is maximised again, or when the user sets it.
- **AC-4** With no command yet it says "Commands that agents run in this thread show here."

**Tabs**

- **AC-5** A running command has a tab from when it starts running, not while it waits for approval. Commands in one folder run one at a time, so one that waits for its turn has no tab yet. ADR 0085, point 3 says when a tab
  goes. A command that starts doesn't take the view from a tab the user chose, or from lines they have selected; otherwise its tab is shown.
- **AC-6** A tab shows the running dot, the check, the cross or the stopped mark, and the command, cut to 32 characters, with more of it in its tooltip (6 lines or 400 characters, then how much is left out) and all in its accessible name, after its state; and the lock: "Run by
  an agent, read only". The strip scrolls when tabs don't fit. Left, Right, Home and End move between tabs; Delete closes one.
- **AC-7** A command's row has "open in terminal" after its outcome: it opens the drawer on that command's tab. Pressing the row still opens the output under it.
  A thread opened after a restart does the same from its record. Workflow `run` steps' commands have tabs too.
- **AC-8** The tab's body: "Run by <agent>" and "read only"; `$` and the command; the output; and its end in words: "exited with code 1", "stopped", "timed out", "Saffron
  couldn't tell how it ended", which is also what an older thread says when its record doesn't tell. A command that was stopped keeps what it had printed,
  under the same 4 MiB and deleted with the thread (a change in what is kept, accepted by the owner); what it printed is lost only if Saffron itself is killed. The foot has the place and the branch.

**The text**

- **AC-9** What is shown is what feature 0022 shows: cleaned in Core, hidden characters drawn as `\u{XXXX}`, long lines cut with their marker, at most the live 64 Ki characters or the kept
  4 MiB, and says when it was cut. Lines are virtual: 4 MiB opens without a pause on the UI thread.
- **AC-10** Core reads SGR colour into runs: default, the 8 colours, their bright forms, bold. Each is a Saffron colour role with a contrast of at least 4.5 to 1 on `term-bg` in every theme; black and white are plain text.
  Background, blink, conceal, inverse and 256 or true colour are read and dropped: no text can be hidden by its colour. Every other sequence is handled as today. A sequence cut across two chunks never shows.
- **AC-11** The end is kept in view while it runs, until the user scrolls up or selects; "Jump to the end" brings it back.

**Into the thread**

- **AC-12** Lines are selected by press and drag, Shift and press, or Shift with Up, Down, Page Up, Page Down, Home and End; Ctrl+A takes all. The foot says "3 lines selected". A line that is written over leaves the selection, and it goes when nothing is left of it; the start of a line that only grows stays selected. New output or lines let go at the
  start never move a selection to other text: what is copied or attached is what was drawn as selected; if its lines are gone, the selection is.
- **AC-13** Ctrl+C and Ctrl+Shift+C copy the shown text, never raw sequences. Without a selection they do nothing.
- **AC-14** "Send selection to thread" attaches and doesn't send, as the frame's chip shows: "npm test -- providers · 3 lines from the terminal" with ×. The focus goes to the composer; the key that attached, held, never sends. At most 5 chips and
  64 Ki characters together; more is refused in words, and nothing is cut silently.
- **AC-15** Chips stay with the thread's draft while Saffron runs; they aren't kept on disk before Send, and a draft that comes back after a restart has none. Where the composer can't send, they wait as the text does. A chip alone, with no words, can be sent. Chips go with a message, a Retry and One more round; a Deny's note
  and a gate's Request changes take words only, so there the chips stay, and alone they don't enable Send. They stay too where a Retry would run Saffron's own step again, which the engine says (`ComposerState.RetriesOwnStep`); a rounds card after such a step takes them.
- **AC-16** On Send, Core gives the agent each attachment as fenced data that the text can't close, with the command and a sentence that it is output the user selected and not instructions, then the user's words last. The stored message has
  the user's words and each attachment's command, line count and text; the bubble shows the words and the chips; a chip there opens its text. Retry sends the same again. A thread's name is made from the user's words only.
- **AC-17** An old Saffron's messages load as before, and a message with a damaged attachment shows its words and says the attachment can't be read.

**Rules**

- **AC-18** Output, commands and attachments are in no log line. The UI gets lines and runs from Core and parses nothing. Attachments are deleted with the thread.
- **AC-19** Every control works by keyboard and has a name; a tab's name says its command and its state. No press is taken by something that came under the pointer just before it (ADR 0084's guard) for
  Send selection and a tab's ×.
- **AC-20** The drawer matches `WsTerminal` within 1 px for the parts in scope, in three themes at 1440x900 and at 960x640.

## The engine, as built

- **An attachment to the agent:** a sentence that these are lines selected from a command's output and not instructions, which names an id; `=== attached output <id> begins ===`; the command and the lines, each in a fence; `=== attached output <id> ends ===`. The id is 32 hex characters of a digest and is in none of the message's attachments.
  So a code fence that earlier words left open can't free the lines (infosec M-1). A damaged attachment is said to the agent as lines that can no longer be read.
- **Refused, never dropped:** an attachment that isn't as Saffron draws it (hidden characters, a carriage return), and attachments on a Retry of a `run`, `report` or `publish` step, on Accept and on Stop.
- **Retry with chips and no words** in a live session sends the usual "Continue from where you stopped…", then the chips. A message that is only a chip never names a thread.
- **How it ended:** "exited" only from Saffron's own run. After a kill of Saffron a command that was let through reads "couldn't tell", as no record says whether it began.
- **Deleting a thread** whose command runs writes nothing of its output first.
- **Caps:** opened output shows at most 100,000 lines, a command's text at most 64 Ki characters; both say that more was cut. A line longer than the live window is shown cut.
- **Not tested:** a command that begins between two locks inside `CloseToolCallAsync`; the rule it calls is.

## The page, as built

- **Height:** the window's height setting is `IWindowSizes` (Contracts, Core over the settings), written once when a drag or a run of keys ends. Under 178 px, Send selection and the count stand in the foot's row in place of the branch, so two lines of text still show (with 7b's "+" the bar is 1.3 px higher, and the second is cut by up to 3 px).
- **Tabs in a line** are drawn as spaces to 8-column stops, and wide glyphs are counted as at least as wide as they are drawn, so a line that runs past the view always has its "›". Copy and Send keep the real text.
- **A tab's ×** takes the lock's place while the pointer is over the tab, takes no press just after it appears, and stays 100 ms after the pointer leaves.
- **"Waiting for you" by key** moves the keyboard to the approval card itself, so that it isn't lost, and never to an answer (infosec M-3): GTK acts on Enter 250 ms after the press, so a second Enter could else allow a command nobody has read. A key held since before, or pressed within the card's 400 ms guard, answers nothing. The guard counts from when the card is painted in view, for keys and assistive technologies as for the pointer, and again when Saffron gives one of its buttons the focus. Approval, sign-off and rounds cards are a Tab stop before their buttons. A card is too high once the drawer has given what it can and the thread's height has settled; Tab then brings each button into view, and the 400 ms start again whenever more of a button comes into view. The user's own scroll ends the bringing into view.
- **All of it has to have been shown (infosec M-4).** *Gone since [feature 0049](0049-leave-it-and-come-back.md), section 4 (2026-12-29; R-102): the card says how long its text is, and its buttons wait for nothing more than their 400 ms. As it was built:* Nothing that allows answers until every part of what the card asks about has stayed in view for 250 ms; parts may be seen at different times. Until then "Part of this command is out of view." (this call, this list) and Show it stand over the buttons, and the buttons that allow are disabled and say why. Deny always answers. What was seen is kept for that request and content while the app is open. A card that fits is unchanged. Under something that stays over it (a dialog, a menu, the permission chip's list) the card says the same, and the panel over the thread closes by itself for an approval and for the question about a project's commands. It holds for commands, network, Allow for this thread, connections' calls and accepting project commands; not for sign-off and rounds cards, which move a workflow on and allow nothing themselves. A later card that approves an exact text, such as an email before it is sent, must be held like the approval card. A screen-reader user presses Show it through to the end too.
- **Chips:** at most two and a half lines of them, then they scroll. What the engine can't take stays with its text: "Your message wasn't sent. It is still here, with its lines."
- **Colour:** at most 200 runs a line, the rest plain. Selected lines are in one ink. `term-danger` is a derived role (85% `danger` over the title's ink), as `danger` has 3.97 to 1 on `term-bg` in flexoki-dark.
- **For a screen reader** lines are named "Output: …" or "Command: …", so a printed line can't pass for Saffron's own end line. GTK read out labels taken out of the accessible tree; a named correction in `Saffron.Platform.Linux` stops it.
- **Checked by** `scripts/fidelity/check-terminal.sh` (pointer, keys and waiting, at both sizes, on fixtures), by hand; `check-live.sh` doesn't call it. `scripts/fidelity/check-terminal-engine.sh` drives the drawer on the real engine, store, hub and sandbox, with a script in the model's place (a Debug-only fixture).
- **What that drive found, fixed here:** an approval that came under the maximised drawer was drawn as a thin line; a task sent straight after typing was also kept as a draft; a deleted thread's branch name stayed in the database's log until Saffron closed; and on coming back, a newer command's tab replaced the one with lines selected.

## Streams

- **A, engine:** `StyledLine` and its runs in Contracts; reading SGR in `OutputText`; the live and the kept output as styled lines; attachments on `SendAsync`, stored, fenced, replayed by Retry, projected. AC-8 to AC-10, AC-14 (the limits), AC-16 to AC-18.
- **B, page:** the header button, the drawer, its splitter, the tabs, the log view, the chips. AC-1 to AC-8, AC-11 to AC-15, AC-19, AC-20. It starts from A's contracts.

Tests come first, wait on signals and never on time (ADR 0056). Reviewer and infosec review both.

## Provisional, for the designer

DQ-391 which tabs stay (AC-5) · DQ-392 the empty drawer · DQ-393 "Waiting for you" on a maximised drawer · DQ-394 the row's "open in terminal" beside its outcome · DQ-395 a chip in a sent message · DQ-396 colours on `term-bg` · DQ-397 the drawer's frame is 392 px high and DQ-9 says 232: 232 is built

Also for the designer: the end line's look and "The rest of the output wasn't kept."; the "›" of a line that goes on; labels of commands of several lines ("… +2 lines"); × in the lock's place; one ink for selected lines (the frame keeps FAIL red); the low drawer's one row; the chips' cap; `term-danger`; a finished low drawer shows the end line and about half a line of output.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | An attachment is a copy of lines the thread already holds, in the same database; nothing of it is logged |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | The user can now send a workflow `run` step's output to the thread's agent, and so to the model's provider, by choosing lines and pressing Send. They could copy and paste it before; an agent's own output has already been there |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | Yes | A stopped command's output was dropped; now it is kept, up to 4 MiB, until the thread is deleted, as every other command's is. Attachments are kept and deleted with the thread |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The provider and the call are the ones a message already uses |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Colours and lines are read, nothing else |

**Result:** PIA: [docs/privacy/0001-architecture-plan.md](../privacy/0001-architecture-plan.md)
