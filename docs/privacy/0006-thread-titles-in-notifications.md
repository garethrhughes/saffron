# 0006 — Privacy impact assessment: Thread titles in notifications

**Feature:** [0049](../features/0049-leave-it-and-come-back.md), [0037](../features/0037-slice-5d-many-threads.md) · **Proposal:** none
**Date:** 2026-12-22
**Author:** the main session, planning slice 5d
**Screening answers that triggered it:** 1, 2, 3

## What changes

A desktop notification now names the thread with its short title, and says whether it needs the user, finished or failed. Until now it
said only that an agent was waiting, with nothing from the thread.

**Addition, 2026-12-29 ([feature 0047](../features/0047-the-2026-12-27-design-answers.md), round H, DQ-438):** the same notification, "Needs you" with the short title, is also sent when Saffron itself stops a thread
because its next step can't start. None is sent for a thread that the user paused or stopped. The data, its readers and how long it stays are unchanged.
Built 2026-12-29, as a commit by itself: `ThreadEngine.OweNotification`, held by `StoppedNotificationTests`. Gareth Hughes accepted it on 2026-12-29 ("Yes to all").

**Addition, 2026-12-29 ([feature 0049](../features/0049-leave-it-and-come-back.md), AC-6):** the first notification isn't sent while the window has focus. After two minutes without an answer or a press, one reminder is sent even then. The data is the same.
It can now also appear on a screen that is being shared or presented, on the lock screen, or on a paired phone while Saffron is in front. The switch turns it off. The reminder was accepted by the owner (Gareth Hughes), 2026-12-29 ("Yes to all"). Built 2026-12-29.

## Data

Built 2026-12-22: `src/Saffron.Core/Threads/ThreadEngine.Notifications.cs` (what is sent, and when it goes),
`src/Saffron.Platform.Linux/Notifications/GioNotifications.cs` and `LibGio.cs` (the desktop), `OpenThreadAction.cs` (the click). The
risk left is [R-089](../risk-register.md), accepted by the owner, 2026-12-22.

| Field / record | Class | Source | Purpose | Who can read it | Where stored (service, region) | Retention and how it is deleted | Protection |
|---|---|---|---|---|---|---|---|
| The thread's short title | confidential (derived from the task by the small model, PIA 0003) | `thread.title`, only when `title_source` is `named` | to say which thread | the user; anyone who can see the screen, the lock screen or the notification history; programs the desktop lets read notifications | the desktop's notification service, this machine | until Saffron withdraws it (answered, run again, opened, deleted, the switch turned off, or Saffron closing) or the user dismisses it; after a crash or a kill one can stay, as the desktop may not let a later run withdraw it; a history the desktop keeps is its own | at most 60 characters; never a first-line title, nor a model's answer that repeats it or any start of it; not sent while the window has focus, but for one reminder after two minutes (addition of 2026-12-29); a setting turns it off |
| The state, as one fixed sentence | internal | the engine | to say why | as above | as above | as above | no reason, step, agent or command is named |
| The thread's id, as the action's target | internal | `thread.id` | to open the thread on a click | as above | as above | as above | opens a thread; a draft that showing it would send to the model waits until the user acts in the window; already sent today |
| `thread.title_source` | internal | set when the title call names the thread | to keep first-line titles out | the user | `saffron.db`, this machine | goes with the thread's row | `first_line` for every existing thread |

## Necessity and proportionality

- **Why this data:** with several threads running, "an agent is waiting" does not say which.
- **What less would do:** no title, as today. It stays that way for a thread with no short title, and for anyone who turns notifications off.
- **Alternatives considered and rejected:** the first line of the task as the title, because it is the user's own text; the project's name, which
  does not tell threads apart.

## Transparency

- In the UI: "Send a notification" in Settings, General.
- Help or documentation: feature 0037 and ADR 0077.
- Terms or privacy policy: Saffron has none; it runs on the user's machine.
- Changelog: the entry says that a notification shows the thread's title.

## User rights

- **See it:** the notification itself, and the title wherever the thread is shown.
- **Export it:** no export of a thread exists yet (R-013).
- **Correct it:** Saffron has no rename yet.
- **Delete it:** deleting the thread withdraws its notification (`NotificationTests.Deleting_the_thread_withdraws_it`; one still being sent as it is
  deleted, `One_being_sent_as_its_thread_is_deleted_is_not_left_up`; one from an earlier run,
  `One_an_earlier_run_left_on_the_desktop_is_withdrawn_when_its_thread_is_opened_or_deleted`). Because a desktop may refuse that last
  one, closing Saffron takes down all that are up (`Quitting_takes_down_every_notification_and_one_still_on_its_way_is_not_sent`). After a
  crash or a kill, one can outlive its thread until the user dismisses it.

## Harms to individuals

| Harm | Likelihood | Severity | Mitigation |
|---|---|---|---|
| Someone near the screen reads a title on the lock screen | Medium | Low | A few words the model wrote, which can repeat some of the task's; never its first line; the setting; the desktop's own lock-screen setting |
| A title names a person because the task did | Low | Medium | As above; the model is asked for a short name of the task |
| A title stays in the desktop's history | Medium | Low | Withdrawn when it is answered, opened, run again or deleted, and when Saffron closes; not after a crash |
| Exposure to the operator, profiling, insider access | n/a | n/a | No operator, server or shared store; nothing is derived about people |

## Confidentiality checks

- No tool input or output, file name, command or agent's reply is put in a notification, and never the task's first line. The short title is
  the small model's own wording of the task, so it can repeat words from it.
- No title reaches a log: log 2200 carries the kind and what was asked of the desktop only.
- The title leaves Saffron's own store for the desktop's; that is the change assessed here.

## Processors and transfers

The desktop's notification service, on this machine, already in the inventory. Saffron sends nothing off the machine. A desktop may
forward its notifications, title included, to a paired phone (KDE Connect, for example); that is the user's own setup, and a phone's
copy may not go when Saffron withdraws the notification.

## Applicable regimes and lawful basis

legal review needed

## Residual risk and decision

- **Residual risk:** a short title, which can repeat words from the task, can be read by someone who sees the screen, kept in the desktop's
  history, forwarded to a paired phone, and left up after a crash (R-089, proposed).
- **Decision:** proceed with conditions
- **Conditions:** first-line titles never sent (AC-14's canary test); the setting ships with it; infosec reviews 0037; the inventory's
  notification row is updated in the same change.
- **Decided by:** Gareth Hughes accepted title and state on 2026-12-14 ("That's fine", ADR 0063 point 7); this assessment was written on
  Gareth Hughes's behalf and confirmed on 2026-12-22, when they accepted R-089 ("yes, accept").
- **The addition of 2026-12-29:** Gareth Hughes confirmed the behaviour on 2026-12-28 ("yes", ADR 0077 point 13). They accepted this assessment of it on 2026-12-29 ("Yes to all").

## Review

**Review by:** the next release, or 2027-12-22, whichever is sooner; or earlier when the data in the table changes.
