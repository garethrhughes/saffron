# 0091 — A thread's /tmp is kept, and plain git may stand in a list

**Date:** 2026-12-30
**Status:** Planned. The direction is the owner's ([0088](0088-the-fixes-from-the-first-real-run-come-before-slice-8.md), part 4, "Yes to all", 2026-12-29). Point 1 waits for infosec's design review and then the owner's answer; the rest is on record, unless infosec calls a point a security exception.
**Amends:** [0038](0038-saffron-runs-commands-in-its-own-sandbox.md), 0040 and [0059](0059-the-sandbox-mounts-named-toolchain-folders-read-only.md) (an empty `/tmp` for every command; where the tool home is), 0030 (what may stand beside git).
**Related:** feature [0054](../features/0054-fewer-wasted-commands.md); [0072](0072-allow-reading-and-builds-for-a-thread.md), [0081](0081-git-folders-in-the-working-folder-are-read-only.md), [0090](0090-commands-on-a-mac-run-in-a-seatbelt-sandbox.md).

## Context

In the first real run, 14 commands were refused and 18 more failed. The refusals came mostly from what stood beside git, not from git: a `cd` to the thread's own folder, a variable, a function, `--exclude-dir=.git`. A test log written to `/tmp` was gone at the next command, so a 90 second suite ran twice. After `cd frontend`, three commands looked for `frontend/frontend`. Two changes to files came as scripts of 5,393 and 11,794 characters for the user to read.

## Decision

1. **An agent's `/tmp` is kept from one of its commands to the next.** It is a folder of Saffron's own, in its data folder, mounted at `/tmp`. Each workflow step begins with an empty one; a thread with one agent keeps its own across turns. It goes when the step hands over, when the thread is deleted and when Saffron starts.
2. **A check, a workflow's `run` step and a self-test always get an empty `/tmp`,** as every command does today, so nothing an agent left there can sway a check.
3. **The tool home and the runtime folder leave `/tmp`** for `/run`, which stays empty for every command. Otherwise a file kept in `/tmp` could steer a later command's tools.
4. **What an agent leaves in `/tmp` never stops a later command.** Past its limit, or when it can't be read, it is replaced with an empty one, and the agent is told.
5. **A literal `cd`, and text that only mentions git, may stand beside plain read-only git.** Assignments, `export`, functions, substitution and `git -C` stay refused beside it. A here-document that mentions git stays refused.
6. **A refusal says which part was in the way,** and what to do instead.
7. **The result of a command says when the next one starts in another folder.**
8. **Agents are told before, not only after:** paths from the top folder rather than `cd`; git in a command of its own; files changed with the file tools.

## Not chosen

- **One `/tmp` for a whole workflow.** A developer could leave a reviewer a false log that no change shows.
- **The runtime folder or a tmpfs kept alive.** The first can fill the user's session; the second needs a process that outlives commands.
- **`git status` in ADR 0072's Reading.** A repository can still choose a filter that git runs. Exact forms under Builds and tests are possible later, with the owner's yes.
- **`cd /tmp/…`.** It stays refused (ADR 0066); the refusal says that full paths under `/tmp` work.
- **A shorter limit on a command's length.** The words are tried first.

## Consequences

- **Positive:** fewer refusals, fewer repeated runs, fewer long scripts to read.
- **Trade-offs:** what commands write to `/tmp` is on disk until the step, the thread or Saffron's run ends, where it was in memory for one command.
- **Risks:** a script kept in `/tmp` isn't in the changes, and an exact rule could run it after it changed (R-030). Rows are written with infosec.
- **The Mac:** points 1 to 3 change the Linux command path. They land wholly before proposal 0005's part 3, or wholly after it. Point 5's reasoning is checked again for a Mac.
