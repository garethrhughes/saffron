# 0011 — Privacy impact assessment: A thread without the sandbox

**Feature:** [0057](../features/0057-a-thread-without-the-sandbox.md) · **Proposal:** none
**Date:** 2026-12-31
**Author:** Claude, for Gareth Hughes
**Screening answers that triggered it:** 1, 2, 4

## What changes

In a thread where the user turns the sandbox off, commands run as the user. They can read any file, login or key the user can, their output is stored with the thread and goes to its provider, and they can send anything to anywhere.

## Data

| Field / record | Class | Source | Purpose | Who can read it | Where stored (service, region) | Retention and how it is deleted | Protection |
|---|---|---|---|---|---|---|---|
| Anything a command reads and prints: files outside the project, other projects and other threads' text, logins, keys, other people's data in them | confidential, pii | the user's computer | what the command is for | the user; the thread's provider and the one set for approvals (processors), under the user's own credential | `saffron.db`, in the thread's events; the provider: PIA 0001 | with the thread; at the provider, by its own rules | the output's limit; never logged |
| Anything a command sends itself | confidential, pii | as above | as above | whoever it is sent to | outside Saffron | outside Saffron | none by Saffron: a command that visibly publishes comes to the user |
| What a command leaves outside the project | confidential | the command | as above | programs of the user | the user's computer | Saffron doesn't know of it and doesn't delete it | none |
| Git's path, the names of git settings that name a program, where they are set, and fingerprints of hooks | internal | the project and the user's git settings | to notice what a command left behind | the user | `saffron.db` | with the project | never a setting's value; never logged |
| Whether the sandbox is off in a thread, when it was turned, and how each command ran | internal | the user | to show it, and to compare checks rightly | the user | `saffron.db` | with the thread | none needed |

## Necessity and proportionality

- **Why this data:** none is wanted for itself. Work with containers, databases and the user's own tools needs their access.
- **What less would do:** single programs outside the sandbox; one such program (Docker) can do all that the user can.
- **Alternatives considered and rejected:** a choice for each command (more questions for the same access).

## Transparency

- In the UI: a warning each time it is turned off, in these terms: "Commands in this thread will run as you, as in your own terminal. They can read your files, keys and logins, Saffron's own included, and what they print goes to <provider>. They can change any file of yours and send anything out. Code that agents wrote earlier, or write in other threads of this folder, then runs as you too. Saffron can bring back most files of this project, but not ones git ignores, git's history, or anything if the command deletes Saffron's own copies." The final words are the designer's (DQ-593); each of these facts stays.
- The chip stays amber while it is off, and each command's row says how it ran.
- Changelog: an entry when it is built.

## User rights

- **See it:** commands and their output are in the thread. **Delete it:** with the thread; not what a command left or sent elsewhere. **Export it:** no export exists yet (R-013). **Correct it:** the switch can be turned on again at any time.

## Harms to individuals

| Harm | Likelihood | Severity | Mitigation |
|---|---|---|---|
| Logins, keys or other people's data reach the provider or a third party | Medium | High | Off only by the user's press, for one thread, after a warning; commands are still asked about, by the user or the approving agent; what visibly publishes always by the user (R-111) |
| Personal files are changed or lost outside the project | Medium | High | As above; no snapshot covers them |
| Re-identification, inference, profiling | n/a | n/a | Nothing is derived |

## Confidentiality checks

- No command, output or path reaches a log, in either state.
- Saffron's own and the provider's names in the environment aren't passed to a command. This doesn't stop a command that looks for them elsewhere.

## Processors and transfers

No new processor of Saffron's own. The thread's provider can get more than before. Where a command itself sends data is the command's.

## Applicable regimes and lawful basis

legal review needed

## Residual risk and decision

- **Residual risk:** R-111, R-013.
- **Decision:** proceed with conditions
- **Conditions:** infosec's design review, and then the owner's own yes to R-111 and this assessment, before piece 4 is built: both met, 2026-12-31
- **Decided by:** Gareth Hughes, 2026-12-31 ("yes"), after infosec's design review; the direction was theirs the same day ([ADR 0093](../decisions/0093-a-thread-can-run-without-the-sandbox.md))

## Review

**Review by:** when it is offered on a Mac, or 2027-12-31, whichever is sooner.
