# 0091 — A thread's /tmp is kept, and plain git may stand in a list

**Date:** 2026-12-30
**Status:** Points 1 to 6 are built, 2026-12-30 (feature 0055, pieces 2 to 4; for pieces 3 and 4, infosec APPROVED WITH EXCEPTION, 2026-12-30, R-108, its findings L-1 to L-4 fixed; for piece 2, infosec APPROVED WITH COMMENTS, 2026-12-30, fixed); 7 and 8 are piece 1, built the same day. The direction is the owner's ([0088](0088-the-fixes-from-the-first-real-run-come-before-slice-8.md), part 4, "Yes to all", 2026-12-29). Point 1 accepted by the owner (Gareth Hughes), 2026-12-30, as a security exception: "I don't want it to always come to me, defeats the point of the agent, I think sharing /tmp is fine, it's standard way to use a computer". The rest is on record, after infosec's design review.
**Amends:** [0038](0038-saffron-runs-commands-in-its-own-sandbox.md), 0040 and [0059](0059-the-sandbox-mounts-named-toolchain-folders-read-only.md) (an empty `/tmp` for every command; where the tool home is), 0030 (what may stand beside git).
**Related:** feature [0055](../features/0055-fewer-wasted-commands.md); [0072](0072-allow-reading-and-builds-for-a-thread.md), [0081](0081-git-folders-in-the-working-folder-are-read-only.md), [0090](0090-commands-on-a-mac-run-in-a-seatbelt-sandbox.md).

## Context

In the first real run, 14 commands were refused and 18 more failed. The refusals came mostly from what stood beside git, not from git: a `cd` to the thread's own folder, a variable, a function, `--exclude-dir=.git`. A test log written to `/tmp` was gone at the next command, so a 90 second suite ran twice. After `cd frontend`, three commands looked for `frontend/frontend`. Two changes to files came as scripts of 5,393 and 11,794 characters for the user to read.

## Decision

1. **An agent's `/tmp` is kept from one of its commands to the next.** It is a folder of Saffron's own, in its data folder, mounted at `/tmp`. The whole thread shares it: its turns, and the steps of its workflow. No other thread sees it, and it is not the computer's own `/tmp`. It goes when the thread is deleted and when Saffron starts.
2. **A check, a workflow's `run` step, a self-test, `command-finder` and a run with the network always get an empty `/tmp`,** as every command does today, so nothing an agent left there can sway a check.
3. **The tool home and the runtime folder leave `/tmp`** for `/run`, which stays empty for every command. Otherwise a file kept in `/tmp` could steer a later command's tools.
4. **What an agent leaves in `/tmp` never stops a later command.** Past its limit, or when it can't be read, it is replaced with an empty one, and the agent is told.
5. **A literal `cd`, and text that only mentions git, may stand beside plain read-only git.** Assignments, `export`, functions, substitution and `git -C` stay refused beside it. A here-document that mentions git stays refused.
6. **A refusal says which part was in the way,** and what to do instead.
7. **The result of a command says when the next one starts in another folder.**
8. **Agents are told before, not only after:** paths from the top folder rather than `cd`; git in a command of its own; files changed with the file tools.

**As built (points 1 to 4):** a run the approving agent let reach the sites it names ([0086](0086-a-small-agent-answers-approvals.md)) counts as a run with the network. Where a folder a command is shown is at, in or around `/tmp`, such as a project there, `/tmp` stays empty at each command and the agent is told. The rest is in [feature 0055](../features/0055-fewer-wasted-commands.md), section 4.

## Not chosen

- **An empty `/tmp` for each step, and commands that name `/tmp` always asked of the user** (infosec's M-3, M-4 and M-8). The owner chose against it: it would bring back the questions the approving agent is there to answer. What stays open: a step can leave the next one a file that no change shows, and a script kept there can change after it was allowed.
- **The runtime folder or a tmpfs kept alive.** The first can fill the user's session; the second needs a process that outlives commands.
- **`git status` in ADR 0072's Reading.** A repository can still choose a filter that git runs. Exact forms under Builds and tests are possible later, with the owner's yes.
- **`cd /tmp/…`.** It stays refused (ADR 0066); the refusal says that full paths under `/tmp` work.
- **A shorter limit on a command's length.** The words are tried first.

## Consequences

- **Positive:** fewer refusals, fewer repeated runs, fewer long scripts to read.
- **Trade-offs:** what commands write to `/tmp` is on disk until the thread or Saffron's run ends, where it was in memory for one command.
- **Risks:** a script kept in `/tmp` isn't in the changes, and an exact rule could run it after it changed (R-030). All of it is R-108.
- **The Mac:** points 1 to 3 change the Linux command path. They land wholly before proposal 0005's part 3, or wholly after it. Point 5's reasoning is checked again for a Mac.
