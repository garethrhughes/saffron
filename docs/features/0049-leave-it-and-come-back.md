# 0049 — Leave it and come back

**Date:** 2026-12-29
**Status:** Built 2026-12-29. Code review: BLOCK (two small Majors) at 6af06780, then PASS WITH COMMENTS at 1601b6eb, 2026-12-29. Infosec: APPROVED WITH EXCEPTION (R-102, accepted) at both, 2026-12-29. The last three points were fixed the same day. No notification has been seen on the owner's own desktop yet. Infosec's design review (2026-12-29): REQUIRES CHANGES, 2 High, 5 Medium, 4 Low, all taken into the criteria below.
**Decision:** [ADR 0088](../decisions/0088-the-fixes-from-the-first-real-run-come-before-slice-8.md), part 1 · **Risk:** R-102 · **Privacy:** PIA [0001](../privacy/0001-architecture-plan.md), addition of 2026-12-29

## Summary

A thread that waits for the user must survive the wait and say that it waits. In the first real run neither held. **It ends when** a thread with an approval left for hours goes on after the answer, and a notification was seen on the owner's desktop.

## 1. The timeout after a long wait

A turn had two calls open. The first waited hours for an approval. When it ended, the second, still in line and never handed to Core, was counted from when it arrived (`TurnClock.DeadlineHeld`), so the turn failed with `tool_timeout` at once.

- **AC-1** Each open call has one ceiling, and its time only adds up; nothing sets it back. No call's time counts while Core holds a request. The time of a call not yet handed to Core also doesn't count while a call that is both open in the stream and allowed by Core runs. An id Core allowed that isn't open in the stream stops nobody's time. The idle limit counts no time while Core holds a request.
- **AC-2** After a wait longer than the ceiling the turn goes on, for allow, deny, and an allow or refusal by the approving agent, each with: (a) one call, its result arriving late; (b) a second call still in line, which then runs; (c) another call allowed before the wait and still open.
- **AC-3** The turn still ends with `tool_timeout` when the counted time reaches the ceiling, for: a call the hub never sees; an allowed call that never returns; a call in line that is never handed over after the one before it ended; a hidden call while the runtime opens and refuses others by itself; a hidden call while Core has allowed an id that never appears in the stream. Text, new calls and results never give a call more time. Pause and Stop end the turn at any moment, also while a request waits.

## 2. Notifications

Every attempt failed with `no_application` (`LibGio.TryGetApplicationId`: `g_application_get_default` gives nothing), or was skipped because the window had the focus. None was ever sent on the owner's machine.

**The cause** (found on the real head, 2026-12-29): at start Saffron makes a `Gio.Application` only to ask whether another Saffron runs (`Gtk4SingleInstance`). GLib makes the first application of a process its default, and never the next while that one is there. So the default was this launcher, and nothing once the garbage collector took it; the window's own application was never it. Notifications, `present` and `open-thread` all go through the default. Proof: with the launcher kept alive the code changed to `send_queued`, still nothing reached the bus, and GLib said that the application isn't registered; with the launcher let go of at once, both services got the notification. It follows that a second launch did not bring the window forward either; that was not tried on its own.

- **AC-4** The installed app sends a notification when the window doesn't have the focus. Held by a test on the real GTK head under a private session bus that records what is sent, not only by a fake of `IGioNotificationApi`. The fix exports only the actions there are today (`present`, `open-thread`); a test lists them on the private bus. A malformed or unknown id only raises the window, and nothing opens under a dialog. If the cause leads away from `GApplication`, the title goes only in the summary, never in a body that can hold markup. The test uses made-up titles, never the user's own bus, and fails rather than skips in CI when it can't run.
- **AC-5** When notifications can't work, one log line says so, once in a run, with a code from a closed set (such as `no_application`, `no_application_id`, `not_registered`, `no_bus`). Never a title, a thread's text, a bus address, a path or GLib's own error text. A reminder is logged as `reminder_queued` with its kind only.
- **AC-6 The reminder.** A thread that needs the user and has had no answer for two minutes sends its notification even while the window has the focus, for every reason a thread needs the user. The two minutes begin again when the user presses a key or a pointer button in Saffron's window. It is sent at most once for each request, and only if none is up for it. Just before sending, under the thread's lock, these are checked again: it still needs the user for that request, the switch is on, it isn't deleted, and Saffron isn't closing. The title is read then: the short title, or "Saffron". An answer, Pause, Stop, deletion or turning the switch off before that means none is sent. That a key or button was pressed reaches the engine as a bare signal: no key, no place, no text; it is neither stored nor logged.
- **AC-7** The title, the sentence and what a click does are as PIA 0006 has them. The priority is never raised, so Do not disturb and the lock screen's own setting hold. A reminder is withdrawn as any other is, and also at the next key or button press in the window while its thread is shown. A withdrawn or answered id can never be shown again; a skipped one can, once. No polling and no wall clock: `TimeProvider`, and tests that move it.

## 3. Agents know the user's sites

Agents are told that the list is "npm, NuGet, PyPI and Rust's crates unless they changed it", so they ask for the network for a site that is on it. After the font sites were on the list, the project's check built without the network three times while the developer's own build still asked for it.

- **AC-8** The sandbox text names the entries of `RegistrySettingsService.Current` as the turn starts, and says that a command which needs only those must not ask for the network. It keeps "usually": it promises nothing. `*.name` is said to mean the names under it, not the name itself. When `Current` is empty, for whatever reason (switch off, empty list, unreadable setting), it says that no site can be reached without an approved network run. The text grants nothing: the proxy goes on reading the live list for each command.
- **AC-9** Entries are listed only as `RegistryHosts.Check` returns them, in the user's order, in a fenced block marked as names from the user's settings and not instructions. At most 40 entries and 2,000 characters, whole entries only, then "and N more". Nothing else of the settings goes in, and no entry is logged. Tests: an entry that spells an instruction stays inside the fence; a stored value that fails the check gives an empty list; a list changed between two turns shows in the second.
- **AC-10** The approving agent's question doesn't change: no site of the list is in it, and `InstructionsId` stays 9cbe1c95dc6e. A test holds the whole message for fixed inputs, with a list that has a private name on it. Naming the list there belongs to part 5, with its full test.
- **AC-10a** Settings, Sandbox says that the names on the list are told to agents, and so go to the model's provider.

## 4. The read check goes

- **AC-11** On every approval card (commands, a connection's tools, a changed list or text) the buttons that allow answer at once, however much of the text has been on screen. "Part of this command is out of view." and Show it go.
- **AC-12** These stay, for the buttons that allow and for Deny:
  - `CardPointerGuard` whole: 400 ms from the paint, `Arm`, `Restart`, `PressAge`, and no held key (`IsRepeat`); `KeepGuardOf` on both rows.
  - `CardSight.IsSettling`, `IsSelecting`, `MayMove` and `Places`, kept per request and content in `ThreadMemory.SightOf`.
  - In `CardWatch`: `Follow`/`Unfollow` for every card, `InView` (both), `IsInView`, `ShowsCard`, `LookAtPlaces`, `AskForPlaces`, `OnButtonRowChanged`.
  - `FocusGiven = row.Restart`, `TryTakeAnswer`, and `ContentButton`'s check at both the start and the end of a press.
  - `HasRequestToSee`, rewritten without `OutOfView`: a panel over the thread still closes for an approval or a commands card.

  `AllowsPointerPress` and `AllowsKeyPress` become `AcceptsPointerPress` and `AcceptsKeyPress`; they are never set to null. Only these go: `IsWhole`, `IsHeld`, `Hold`, the tracks and sightings, `LookUnderCover`, `ShowNextUnseen`, `HeldLine`, `HeldSentence`, `OutOfView` and their sentences. `CardSight.Edge` stays, as `ReadBox` pages by it.

  Tests, each for a pointer and a key: no answer within 400 ms of the paint after (a) the card appears, (b) the next request takes its place, (c) a row above it grows, (d) a dialog, menu or panel over it closes, (e) its button is scrolled into view. None while text is selected or its menu is open. A key on an allowing button out of view answers nothing and shows the card.
- **AC-13** A line directly over the buttons says how long the text is, in characters and lines, whenever it may not all be on screen at once: its box scrolls, or the card is higher than the thread's view. It holds for a command, a connection's input, a server's text and a list of commands (with how many). It is there from the first paint; when in doubt it is shown. It counts the text as drawn, codes included; a text with no line breaks isn't called short. It states length only. It never says or suggests that the text was read, seen, checked or is safe, that all of it is on screen, or that Saffron will hold the button. "Read all of it before you allow it." may stay, as advice. A screen reader gets the line before the buttons.
- **AC-14** A waiting card still comes into view (feature 0027).

## 5. The commit message

The message is drafted when the panel is shown. In a thread that was paused (a draft was made), sent on and finished without being left, no draft was started; leaving the thread and coming back started one.

- **AC-15** That sequence is reproduced by a test first; then a draft is made at the end of the thread whenever the box holds nothing the user typed. The draft starts only while that thread's panel is shown, and still waits where it waits today (`_draftsHeld`: opened from a notification, until the user acts). A thread that ends in the background drafts nothing. Tested.
- **AC-16** What the user typed is never replaced. A log line says when a draft is not started, with a code from a closed set (such as `not_shown`, `typed`, `held`, `no_changes`, `awaiting_read`) and `threadId`, once for each change of reason and never for each key. Never the message, a file, a branch, a tree id or an exception's message.

## As built (2026-12-29)

- **The timeout (AC-1 to AC-3).** Each open call's counted time only adds up; the clock's tests and a turn of the fake CLI with a wait longer than the ceiling hold it. The turn failed with `tool_timeout` before.
- **Notifications (AC-4, AC-5).** GLib gives notifications to the first `GApplication` a process makes. That was the one that looks for another Saffron at start, which is never the window's, so nothing reached the desktop. It is now let go of first. `scripts/fidelity/check-notifications.sh` shows it on the real head, on a private bus with a recorder of both services; CI runs it, and a missing tool fails it, as does a run without a log. A second launch says that the running Saffron was asked to come forward: the desktop decides whether it does. The exported actions are exactly `present` and `open-thread`.
- **The reminder (AC-6, AC-7).** One for each wait, after two minutes without a press, while the thread still waits. It has an id of its own, so even a notification that was skipped is never shown again by it. While one is up, none more is sent. A thread opened just as its reminder is asked for waits its two minutes again. A gate left waiting from an earlier run sends none when Saffron opens (ADR 0077). A thread that Saffron itself stopped (DQ-438) sends one as any that waits.
- **The site list (AC-8 to AC-10a).** At most 40 names and 2,000 characters, then how many more. Settings, Sandbox says that the names go to the model's provider.
- **The read check (AC-11 to AC-14).** Gone as listed. The length stands in one place for every card, directly over the buttons, where "Part of this command is out of view." was; a connection's input and a server's text had theirs under the boxes before. The card is measured before the list lays it out, without the line, so it is right in the first paint and the line itself never makes a card too high, and again when the room for the thread changes. Until a card was measured the line shows. A sign-off's and a round's card have none: they allow no text. The words for a command and a list are provisional: "The command is 1,160 characters on 90 lines. Read all of it before you allow it."; "The list is 20 commands, 422 characters on 20 lines. Read all of it before you accept it."
- **The commit message (AC-15, AC-16).** The panel is told of its offer when that differs from what it was last told. Before, a workflow's report that came during the second run made the offer true without a word, and no draft started. A panel that was closed had the same fault from before this feature: with a report there already, the end of the run did not open it. It is now opened by what the read begun at the thread's end says, or one that overtakes it, once, and never by a later change of the offer. A draft that did start is no reason to log. **The sequence of section 5 alone, with no report, did not show the fault**, in the view model or in the real head: it isn't known whether the thread in the first run had one.

## Out of scope

A card's own way to run without the network, the network decided by the approving agent, and the list of answers: part 5.

## Streams

A engine and adapter (sections 1, 3, AC-6's engine part) · B window (sections 4, 5) · C Linux (section 2). Each is a commit of its own, test first.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | The names of the sites on the user's own list go to the model provider with each turn; one can name an employer or a private registry |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | The list was the user's and Saffron's alone; now the agent and its provider read it. The reminder can put a thread's short title on a screen that is shared, on the lock screen or on a paired phone while Saffron is in front |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | The list stays where it is; the provider keeps a turn as before |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The same provider, in the same call. The reminder uses the desktop's notification service, with the data PIA 0006 names |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived. That a key was pressed is held in memory as a moment, for the two minutes only |

**Result:** additions to PIA [0001](../privacy/0001-architecture-plan.md) and PIA [0006](../privacy/0006-thread-titles-in-notifications.md) (the reminder). For 0001: site names only, never a path, a user name or a key. Telling agents the list was accepted by the owner, 2026-12-29 ("Yes to all").
