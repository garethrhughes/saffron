# 0010 — Privacy impact assessment: Your own commands in Settings

**Feature:** [0047, round D](../features/0047-the-2026-12-27-design-answers.md) · **Proposal:** none
**Date:** 2026-12-28
**Author:** Claude, for Gareth Hughes
**Screening answers that triggered it:** 1, 2, 3

## What changes

Settings › Projects lets the user type a project's build, test, lint, install or check command. The store has had a place for such a line, and agents have been told such lines, since feature 0034 ([ADR 0074](../decisions/0074-project-commands-with-no-wiring.md), points 5, 9 and 10), but no screen could enter one. The page also shows the lines Saffron already holds.

## Data

| Field / record | Class | Source | Purpose | Who can read it | Where stored (service, region) | Retention and how it is deleted | Protection |
|---|---|---|---|---|---|---|---|
| The user's own command line, at most 4,096 characters, by project and name. It can hold a path with an account name, or a secret if the user types one | confidential (may hold personal data) | the user, in Settings | to run it as the project's check, and to tell agents which command to use | the user; the project's agents in every thread that starts afterwards, and so the thread's provider (processor); whatever the command itself reaches | `saffron.db`, table `project_command`, source `user`; the thread's copy in `thread_project_command` | Clear, or removing the project; a thread's copy goes with the thread | shown with hidden characters replaced; refused when it holds one; never logged, nor its name |
| Whether a repository's file or an agent's set was accepted | internal | the user's Accept | to ask once for each content | the user | `saffron.db`, table `project_commands_state` | Withdraw acceptance, new with this page, or removing the project | a hash, never logged |
| Where new threads of a project work | internal | the user | the default of a new thread | the user | `saffron.db`, table `setting` | until changed, or the project is removed | none needed |

**Addition, round I (2026-12-29, completed 2026-12-30), accepted by the owner (Gareth Hughes, 2026-12-30: "Yes"):** Removing a project, from Settings or from the new-thread form, also deletes what Settings and the Commit panel kept by its id: the review rule, the answer about git hooks, and the push, pull request and draft switches. All are internal, and they were left in `saffron.db` before. Those of a project removed before this version stay there until the database is deleted: each is the setting, when it was last changed, and the project's id, which Saffron made and which holds the time the project was added. The project's name and path are not kept with them. A review rule left there has the names of its reviewers, which can be the project's own agents, the conditions they must meet, and the SHA-256 of the last suggestion that was answered. A dialog now asks first in both places. It names, where there are any, the user's own commands, which folders the user left out of its check (feature 0051), the review rule, what the user accepted, the values and sign-ins given to the project's connections, its choices for new threads, git hooks, pushes and pull requests, and a message not sent. The values and sign-ins were deleted already (features 0040 and 0043), but were not named. Of what the user gave or answered, two things that go are not named: what is left of a sign-in after the user signed out (addresses and the project's name, no access), and the SHA-256 of a suggestion the user refused where no rule was set. Nor is what Saffron worked out itself: the project's folders, their detected commands and how they were looked for (feature 0051; rows of the project that went with it already). Nothing new is kept or sent.

## Necessity and proportionality

- **Why this data:** a project whose commands Saffron can't detect needs one that the user names, without a file in the repository.
- **What less would do:** not telling agents. They would then guess another command, which is what the line is there to stop.
- **Alternatives considered and rejected:** writing it into the repository (it would reach other people with the next push).

## Transparency

- Under the field: "One line, used in place of any other of this name from the next thread on. Agents are told it, and you can allow it for a thread."
- At the head of the section: "What workflows run to check this project, and what agents are told to use. A change counts from the next thread."
- By Withdraw acceptance: "You accepted commands from this project's file or an agent. Withdraw takes back both, and the next thread asks again. Threads that have begun keep theirs."
- Changelog: an entry with round D.

## User rights

- **See it, correct it, delete it:** on the same page (Change, Clear). A thread that has begun keeps its copy until the thread is deleted; what the provider holds goes by the provider's own rules. **Export it:** no export exists yet (R-013).

## Harms to individuals

| Harm | Likelihood | Severity | Mitigation |
|---|---|---|---|
| A secret typed into a command reaches the provider | Low | Medium | The page says that agents are told the line. Saffron doesn't look for secrets in it |
| Re-identification, inference, profiling | n/a | n/a | Nothing is derived from it |

## Confidentiality checks

- No name, line or hash reaches a log (D-S9; `ProjectCommandSettingsTests`).
- The row goes with the project (`ProjectCommandsMigrationTests`).

## Processors and transfers

No new processor. The thread's provider, which already receives the thread and the commands listed to its agents, gets the user's own line in the same place. Region and retention: R-013.

## Applicable regimes and lawful basis

legal review needed

## Residual risk and decision

- **Residual risk:** R-013, R-080.
- **Decision:** proceed with conditions
- **Conditions:** infosec's criteria D-S1 to D-S10 pass
- **Decided by:** Gareth Hughes, 2026-12-28 ("1. yes"), asked whether a command typed in Settings may be told to the project's agents, and so to their provider. He was told that a password or key typed into a command would reach the provider and that Saffron doesn't look for secrets; that the command is kept in Saffron's own database, never in the repository; and that threads already begun keep the old one
- **The addition of round I:** accepted by Gareth Hughes, 2026-12-30 ("Yes", asked whether removing a project may delete everything Saffron keeps about it, with the dialog naming it first)

## Review

**Review by:** when a command's line goes anywhere else, or 2027-12-28, whichever is sooner.
