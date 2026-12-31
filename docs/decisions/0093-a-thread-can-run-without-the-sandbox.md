# 0093 — A thread can run without the sandbox

**Date:** 2026-12-31
**Status:** Direction accepted by the owner (Gareth Hughes), 2026-12-31, as a security exception: "ability to bypass the sandbox for whole threads, add as a toggle in here", then "Yes to all, also allow git commits and other commands if sandbox is disabled". Residual risk (R-111) and PIA 0011 accepted by the owner after infosec's design review, 2026-12-31 ("yes"). Not built, but for point 9, in review.
**Amends:** [0038](0038-saffron-runs-commands-in-its-own-sandbox.md) (every agent command runs in the sandbox), [0012](0012-git-snapshots-and-publish.md) (agents never commit), [0030](0030-git-guard-refuses-commit-and-publish.md), [0066](0066-command-output-you-can-see-and-commands-stay-in-the-folder.md), [0081](0081-git-folders-in-the-working-folder-are-read-only.md), [0088](0088-the-fixes-from-the-first-real-run-come-before-slice-8.md) (the order), [0092](0092-what-the-approving-agent-answers-and-what-runs-without-it.md) point 1.

## Context

Some work can't be done in the sandbox: tests that need Docker or a database, tools that need the user's own settings, the open network. The owner wants to choose, for one thread, to run commands as in their own terminal.

## Decision

1. **A thread has a sandbox switch, on when it starts,** as a chip beside the permission chip in the message box. Only the user turns it, at any time; no agent, workflow, project file or setting can.
2. **Off covers the whole thread:** every agent, step, `run` step and check.
3. **With it off, commands run as the user,** with their home folder, network and programs.
4. **The refusals that exist only because of the sandbox and the working folder go too:** commits and other git, leaving the folder, asking for the network. Such a command is asked about like any other, not refused.
5. **What publishes still comes to the user,** `git push` and opening a pull request from a command included, as it does today with the approving agent on. Saffron's own Commit, Push and pull request stay as they are.
6. **The approving agent may answer, and is told that there is no sandbox** and what that means. Builds, tests and listed commands go to it; only plain reading inside the project runs unasked.
7. **One warning each time it is turned off.** After that the chip is amber, and nothing else nags.
8. **The wording for the approving agent goes in with feature 0056's piece 5,** so that the owner runs the full live test once. The switch is built after part 5 and before part 6.
9. **Commits Saffron didn't make are named before a push, in every thread, sandbox or not,** whoever made them, and while there are any, Commit and Push are two presses. Only commits since the thread's recorded start count: what came before can't be its own agents' and is mostly the user's; as another thread's agent may have made it, its number is named too, with no press of its own. On record (0042), 2026-12-31.

## Not chosen

- **For one command:** more questions, and a thread that needs Docker needs it for most commands.
- **Only listed programs outside the sandbox:** a list to keep, and one such program (Docker) is as good as all.

## Consequences

- **Positive:** work that needs services, logins or the user's tools can be done in Saffron.
- **Trade-offs:** a command can read the user's keys and logins, Saffron's own data included, change files anywhere the user can, and send anything out. Snapshots cover the project only. A script can commit or push without Saffron seeing it.
- **Risk:** R-111. Privacy: [PIA 0011](../privacy/0011-a-thread-without-the-sandbox.md). Built as feature [0057](../features/0057-a-thread-without-the-sandbox.md).
