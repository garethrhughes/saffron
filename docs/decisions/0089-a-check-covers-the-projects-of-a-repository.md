# 0089 — A check covers the projects of a repository

**Date:** 2026-12-30
**Status:** Accepted. Points 7, 9 and 11, the addition to R-084 and the one to PIA 0001 by the owner (Gareth Hughes), 2026-12-30 ("Yes to all"); the rest on record, after infosec's design review (APPROVED WITH COMMENTS, taken in). The direction is the owner's ([0088](0088-the-fixes-from-the-first-real-run-come-before-slice-8.md), part 3 and point 6, "Yes to all", 2026-12-29).
**Amends:** [0074](0074-project-commands-with-no-wiring.md) points 1, 2, 3 and 6 (only the root is looked at; one line of each kind), [0069](0069-workflow-loops-escape-when-stuck.md) point 2 (what a check is judged by).
**Related:** issue #105; feature [0051](../features/0051-a-check-that-covers-the-project.md).

## Context

A repository of six Node projects, each in its own folder, got the commands of one. Its workflow's check passed with the other five never built or tested, and nothing said so. The check also ended with 126 before any work, because the version manager had no version for the project, and read as "the check fails before any change".

## Decision

1. **A project's commands belong to a folder.** A repository's *parts* are its top folder and the folders below it that have marker files of their own. Each part has a folder, a kind and up to `install`, `build`, `lint`, `test` and `check`.
2. **The folder is where the command starts, never text in it.** A part's line is one of ADR 0074's fixed templates, as at the root, so no name from a repository enters a command line. The sandbox's policy is the thread's, unchanged: its working folder, what is writable, its git protection and its lease. The part's folder is only the folder the command starts in, never `SandboxPolicy.WorkingDirectory`. That start is strict: no fallback to another folder.
3. **The parts are found in the last commit,** with `git ls-tree`, within caps. It never reads the index, whose guard stays as it is. So ignored folders are never looked at, and a part is there in every new worktree. A project that isn't committed yet isn't a part. Without git or a commit, a capped walk. The top folder is read as today, untracked files included.
4. **A folder is left to the part above it only when that part has a check and names it.** Where Saffron can't tell that the line above runs its tests, it says "not known to be covered" and never "covered".
5. **One check, several runs.** `project.commands.check` runs each part's check in its own folder, one after the other, all of them even when one fails. Each is judged from its own output, against its own result before the change, and then joined to one result.
6. **Which parts run.** Outside a loop: all. In a loop: those the thread has changed so far, and those whose last result failed. When the loop is about to end as it should, the parts that haven't passed on the tree as it is run once more, as a second execution of the same step in the same round. If one fails, the loop goes on with that result. A workflow file needs no change.
7. **The result says what it covered,** and what it didn't. A part that is lost while the thread works keeps the check from passing until the user accepts it (owner, 2026-12-30).
8. **The user's own `check` for the top folder, and one of the repository's `.saffron/commands.yml`, stand for the whole repository,** as today. Saffron says "this project's own check", how many projects it found, and that it can't tell which of them it covers.
9. **The user can leave a part out** in Settings, Projects (owner, 2026-12-30). It is then said as left out by the user, in every result.
10. **A command that seems not to have started for want of a tool's version says so,** in Saffron's words, with the version the repository names. It changes no code and no judgement. Saffron installs nothing and changes no file for it.
11. **Until part 5, a check of several parts is asked of the user,** with the approving agent on too: its question holds one command and one folder, and a new form of it needs its full live test. Allow for this thread then covers the rounds.

## Consequences

- **Positive:** a passing check says what passed. Nothing to set up.
- **Trade-offs:** the check before the change and the last one run every part, which takes longer than today. A change in one part that breaks another is found at the end of the loop and not in the round.
- **Rejected:** a line such as `cd web && npm test` (a repository's text in a command); `projects:` keys in the workflow file (the user's own workflows would have to be edited); running parts side by side (memory, ports); `git ls-files` (needs a hole in the guard on the index); a block of Saffron's own at the loop's end (another id, which `until` wouldn't read).
- **Risks:** an addition to R-084 (accepted by the owner, 2026-12-30), notes on R-085 and R-082, point 6 (on record). PIA 0001 gets the folder names.
