# 0006 — Privacy impact assessment: Thread titles in notifications

**Feature:** [0037](../features/0037-slice-5d-many-threads.md) · **Proposal:** none
**Date:** 2026-12-22
**Author:** the main session, planning slice 5d
**Screening answers that triggered it:** 1, 2, 3

## What changes

A desktop notification now names the thread with its short title, and says whether it needs the user, finished or failed. Until now it
said only that an agent was waiting, with nothing from the thread.

## Data

Planned; the code is named when it is built.

| Field / record | Class | Source | Purpose | Who can read it | Where stored (service, region) | Retention and how it is deleted | Protection |
|---|---|---|---|---|---|---|---|
| The thread's short title | confidential (derived from the task by the small model, PIA 0003) | `thread.title`, only when `title_source` is `named` | to say which thread | the user; anyone who can see the screen, the lock screen or the notification history; programs the desktop lets read notifications | the desktop's notification service, this machine | until Saffron withdraws it (answered, run again, opened, deleted) or the user dismisses it; a history the desktop keeps is its own | at most 60 characters; never a first-line title; not sent while the window has focus; a setting turns it off |
| The state, as one fixed sentence | internal | the engine | to say why | as above | as above | as above | no reason, step, agent or command is named |
| The thread's id, as the action's target | internal | `thread.id` | to open the thread on a click | as above | as above | as above | opens a thread and nothing else; already sent today |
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
  deleted, `One_being_sent_as_its_thread_is_deleted_is_withdrawn_again`; one from an earlier run,
  `One_an_earlier_run_left_on_the_desktop_is_withdrawn_when_its_thread_is_opened_or_deleted`).

## Harms to individuals

| Harm | Likelihood | Severity | Mitigation |
|---|---|---|---|
| Someone near the screen reads a title on the lock screen | Medium | Low | A few words, never the task's own text; the setting; the desktop's own lock-screen setting |
| A title names a person because the task did | Low | Medium | As above; the model is asked for a short name of the task |
| A title stays in the desktop's history | Medium | Low | Withdrawn when it is answered, opened, run again or deleted |
| Exposure to the operator, profiling, insider access | n/a | n/a | No operator, server or shared store; nothing is derived about people |

## Confidentiality checks

- No task text, tool input or output, file name, command or agent's words reach a notification.
- No title reaches a log: log 2200 carries the kind and the outcome only.
- The title leaves Saffron's own store for the desktop's; that is the change assessed here.

## Processors and transfers

The desktop's notification service, on this machine, already in the inventory. Nothing leaves the machine. Some desktops can forward
notifications to a paired phone (KDE Connect, for example); that is the user's own setup.

## Applicable regimes and lawful basis

legal review needed

## Residual risk and decision

- **Residual risk:** a short title can be read by someone who sees the screen.
- **Decision:** proceed with conditions
- **Conditions:** first-line titles never sent (AC-14's canary test); the setting ships with it; infosec reviews 0037; the inventory's
  notification row is updated in the same change.
- **Decided by:** Gareth Hughes accepted title and state on 2026-12-14 ("That's fine", ADR 0063 point 7); this assessment on Gareth Hughes's
  behalf, pending their review.

## Review

**Review by:** the next release, or 2027-12-22, whichever is sooner; or earlier when the data in the table changes.
