# 0085 — Slice 7, the terminal drawer, in three parts

**Date:** 2026-12-26
**Status:** Accepted on record ([ADR 0042](0042-what-comes-to-the-owner.md)): the parts, their order and points 1 to 7. Gareth Hughes asked
for the next slice on 2026-12-26 ("lets crack on with the next"), and answered what was theirs the same day ("yes to all"): see [The owner's answers](#the-owners-answers).
Point 8 is a security exception (R-099).
**Related:** proposal [0001](../proposals/0001-architecture-plan.md) §9 and §16; [ADR 0013](0013-terminal.md);
[ADR 0066](0066-command-output-you-can-see-and-commands-stay-in-the-folder.md) (the output under a command's row).
**Frames:** `WsTerminal`, `WsFailed`, `WsRounds`; DQ-6, DQ-9, DQ-72, DQ-80, DQ-89.

## Context

The drawer has two kinds of tab that share a frame and little else. A command tab shows text Saffron already has: the live output of a running
command, and the kept output of a finished one. The shell tab is a real terminal, which rests on spike S7 (passed the same day, ADR 0013 amendment 1). The frame also shows an agent's dev
server running in the background, which Saffron refuses today (`fixed:background`).

## Decision

1. **Three parts.** Each ends in something that runs.

   | Part | Scope | Runs at the end | Depends on |
   |---|---|---|---|
   | **7a The drawer and command tabs** | The Terminal button and Ctrl+Shift+T; the drawer, its size, Maximise and close; a tab for each command that runs or is opened from its row; colour; selecting lines, copying them and attaching them to the next message | An agent's tests run in a tab, and three failing lines go into the next message | — |
   | **7b Your shell** | The user's login shell in the thread's folder; more than one; Split; Run again in my shell; Take over in the terminal | The `WsTerminal` frame, but for the background command | S7, 7a, point 8 |
   | **7c Background commands** | An agent's long-running command, its Stop, and "1 running" | A dev server an agent started | 7a, point 9 |

2. **A command's output still opens under its row** (ADR 0066). The row gains a second way in, "open in terminal".
3. **Tabs don't pile up.** A running command has a tab by itself. When it ends, the tab stays until the thread's next command starts, unless the
   user has pressed it or opened it from its row: then it stays until they close it. Closing a tab never stops a command.
4. **Selection is by whole lines** in a command tab, as the frame draws it. This needs no text layout across virtual rows (issue #25).
5. **Colour is the theme's.** The 8 basic colours and their bright forms are drawn with Saffron's own colour roles, never the program's numbers;
   256 and true colour are drawn as plain text. Commands keep `TERM=dumb`, so most print none: what an agent reads does not change for the screen's sake.
6. **What is attached is the user's to send.** Selected lines become a chip on the composer; nothing goes before Send. They are stored with the
   message and given to the agent as fenced data, before the user's own words.
7. **Nothing of a tab is logged,** and closing the drawer or changing thread loses nothing: a finished command's text is read from the thread's record.
   So a stopped command's output is kept as every other's is; until now it was dropped. That changes how long data is kept, so it was the owner's to confirm (answer 1). A view opened while a command runs gets its live output at once.
   Both amend ADR 0066, point 3.
8. **Accepted by the owner (answers 3 to 6):** the shell is the user's own terminal, outside the sandbox, in a folder agents write to. What the shell itself reads
   there (a prompt's git status, a `direnv` file) can have been written by an agent, and so can what the user's own command runs (`npm test`, `make`). Lines sent from a shell go to the model's provider.
9. **Background commands are left out for now** (answer 7), so 7c isn't planned. The sandbox has a network of its own, so a dev server in it can't be
   opened in the user's browser without a way out of the sandbox, which would be a new security exception.

    The draft of 7b is [feature 0045](../features/0045-slice-7b-your-shell.md), with R-099.

## The owner's answers

Gareth Hughes, 2026-12-26, to seven questions put together: "yes to all".

1. Saffron may keep what a stopped command had printed, until the thread is deleted (R-074).
2. Attached lines go to Claude on Send. Their text could influence the agent, and a workflow `run` step's output may be new to Claude (R-098).
3. The shell runs as the user, outside the sandbox: `npm test`, a prompt or Tab can run files an agent changed, and a connection's local server could read it or type in it (R-099, security exception).
4. "Run again in my shell" is wanted.
5. Lines attached from the shell go to Claude and stay in the thread. Saffron reminds the user to check them and doesn't look for secrets.
6. The user's own changes in the folder can't be told from the agent's, a repository they clone there included ([ADR 0081](0081-git-folders-in-the-working-folder-are-read-only.md)).
7. Background commands (7c) are left out for now.

## Rationale

7a needs neither the spike nor an answer, and gives most of the frame. 7c is a change to the sandbox and the permission engine that happens to be
drawn in this frame; holding the drawer for it would gain nothing.

## Consequences

- **Positive:** the drawer comes first, with little new leaving the machine: an agent's own output has already been to the provider. A workflow `run` step's may not have been, and goes when the
  user attaches lines of it and presses Send.
- **Negative:** until 7b the drawer has no shell, no "+" and no Split; they are left out, not drawn inert.
- **Risks:** R-098, text a command printed is attached to a message and steers the agent.
