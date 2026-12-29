# 0049 — Leave it and come back

**Date:** 2026-12-29
**Status:** Planned. Waits for infosec's look at sections 2 to 4.
**Decision:** [ADR 0088](../decisions/0088-the-fixes-from-the-first-real-run-come-before-slice-8.md), part 1 · **Risk:** R-102 · **Privacy:** PIA [0001](../privacy/0001-architecture-plan.md), addition of 2026-12-29

## Summary

A thread that waits for the user must survive the wait and say that it waits. In the first real run neither held. **It ends when** a thread with an approval left for hours goes on after the answer, and a notification was seen on the owner's desktop.

## 1. The timeout after a long wait

A turn had two calls open. The first waited hours for an approval. When it ended, the second, still in line and never handed to Core, was counted from when it arrived (`TurnClock.DeadlineHeld`), so the turn failed with `tool_timeout` at once.

- **AC-1** A call that has not been handed to Core has no ceiling of its own while another call is waiting or running. Its time runs from when its turn comes.
- **AC-2** With two or more calls open and a wait longer than the ceiling, the turn goes on after the answer, and the second call runs. Tested for allow, deny, and an answer by the approving agent.
- **AC-3** What the clock is for still holds: a call the hub never sees at all, with nothing before it, still ends the turn at the ceiling; an allowed call that never returns does too.

## 2. Notifications

Every attempt failed with `no_application` (`LibGio.TryGetApplicationId`: `g_application_get_default` gives nothing), or was skipped because the window had the focus. None was ever sent on the owner's machine. The cause is not known; find it first, on the real head, and write it down here.

- **AC-4** The installed app sends a notification when the window doesn't have the focus. Held by a test on the real GTK head under a private session bus that records what is sent, not only by a fake of `IGioNotificationApi`.
- **AC-5** When notifications can't work at start, one log line says why, once, with a code. No title in a log.
- **AC-6 The reminder.** A thread that needs the user and has had no answer for two minutes sends its notification even while the window has the focus, once for each request. The two minutes begin again when the user presses a key or a pointer button in Saffron's window. It holds for every reason a thread needs the user. An answer, Pause or Stop before that means none is sent. The switch in Settings turns it off with the rest.
- **AC-7** Everything else of a notification is as PIA 0006 has it: the same title, sentence and withdrawal. No polling and no wall clock: `TimeProvider`, and tests that move it.

## 3. Agents know the user's sites

Agents are told that the list is "npm, NuGet, PyPI and Rust's crates unless they changed it", so they ask for the network for a site that is on it. After the font sites were on the list, the project's check built without the network three times while the developer's own build still asked for it.

- **AC-8** The sandbox text names the hosts of the user's list as it is when the turn starts, and says that a command which needs only those must not ask for the network. With the switch off, it says that no site can be reached.
- **AC-9** Hosts are listed as Saffron has checked them (ADR 0068), at most 40, then "and N more". Nothing else of the user's settings goes in.
- **AC-10** The approving agent's question names the same list, in the same words, and its rules don't change. Its instructions are not reworded beyond the list: a change of its rules needs a new full test (ADR 0086).

## 4. The read check goes

- **AC-11** On every approval card (commands, a connection's tools, a changed list or text) the buttons that allow answer at once, however much of the text has been on screen. "Part of this command is out of view." and Show it go.
- **AC-12** What guards against a press that wasn't meant stays: a button that has just appeared or moved, a card that is settling, a selection or a menu open (`CardSight.MayMove` and `Places`). What isn't used any more is removed.
- **AC-13** A card whose text is higher than its box says how long the text is, in lines and characters. Command cards have the line too.
- **AC-14** A waiting card still comes into view (feature 0027).

## 5. The commit message

The message is drafted when the panel is shown. In a thread that was paused (a draft was made), sent on and finished without being left, no draft was started; leaving the thread and coming back started one.

- **AC-15** That sequence is reproduced by a test first; then a draft is made at the end of the thread whenever the box holds nothing the user typed.
- **AC-16** What the user typed is never replaced. A log line says when a draft is not started, with a code and no text.

## Out of scope

A card's own way to run without the network, the network decided by the approving agent, and the list of answers: part 5.

## Streams

A engine and adapter (sections 1, 3, AC-6's engine part) · B window (sections 4, 5) · C Linux (section 2). Each is a commit of its own, test first.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | The names of the sites on the user's own list go to the model provider with each turn; one can name an employer or a private registry |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | The list was the user's and Saffron's alone; now the agent and its provider read it |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | The list stays where it is; the provider keeps a turn as before |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The same provider, in the same call. The reminder uses the desktop's notification service, with the data PIA 0006 names |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived. That a key was pressed is held in memory as a moment, for the two minutes only |

**Result:** an addition to PIA [0001](../privacy/0001-architecture-plan.md): site names only, never a path, a user name or a key. Telling agents the list was accepted by the owner, 2026-12-29 ("Yes to all").
