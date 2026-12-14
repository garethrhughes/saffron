# 0063 — Slice 5, publish and many threads, in four parts

**Date:** 2026-12-14
**Status:** Accepted. The parts, their order and the routine points are accepted on record
([ADR 0042](0042-what-comes-to-the-owner.md)). The points that send data off the machine or are security choices were
put to Gareth Hughes on 2026-12-14. He answered:
- the GitHub token, "This is fine for now, and needs to be a backup option anyway, we will support other git providers
  in future";
- pushing, "it should use the git system credentials";
- the commit-message draft, "That's fine";
- notifications, "That's fine";
- writing this record and 5a's brief, "Yes".

**Related:** proposal 0001 §16, slice 5's row; [ADR 0012](0012-git-snapshots-and-publish.md);
[ADR 0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md); [ADR 0035](0035-the-changes-panel-as-built.md);
[ADR 0052](0052-review-before-commit-and-shipped-defaults.md); [ADR 0058](0058-slice-4bs-decisions.md) point 10.
**Frames:** `WsDone` (the Commit panel), `WsAll` (All threads), `ChangesPanel`, `WsStates`.

## Context

Slice 4 ends with a workflow at "ready to commit", and the commit, push and pull request are done by hand. Slice 5's
scope (proposal 0001 §16):
- the Commit panel;
- push;
- the GitHub connection;
- pull requests;
- the `publish` block;
- waiting for checks;
- All threads;
- the running cap and queue;
- notifications.

Its exit: the cycle ends in an open pull request, and two threads run while a third waits. The commit work goes from
this machine, to the remote, to GitHub's API, each step adding a network call and a credential. The running cap and
the queue touch the engine's scheduling and the launch screen, not git.

## Decision

1. **Four parts.** Each ends in something that runs.

   | Part | Scope | Runs at the end | Depends on |
   |---|---|---|---|
   | **5a Commit** | The project's review rule (ADR 0052). The Commit panel (`WsDone`): when a thread finishes, the right panel switches from Diff to Commit, listing every file the thread changed. A message drafted by one model call over the diff, which you can edit. "Commit without review", which asks and is recorded. The commit, made by Saffron with your git identity in the thread's work tree. The steps-ran summary (0058 point 10). "Run another workflow on this thread" | A finished Feature cycle thread commits from the panel, on this machine | — |
   | **5b `publish` and push** | The `publish` block: it always stops at `needs_you` with the reason `held_publish` and shows the Commit panel. "Push the branch", run by Saffron through your system git credentials. Feature cycle gains a `publish` step | The cycle ends in a commit pushed to its branch, after you approve | 5a |
   | **5c Pull requests and checks** | The host connection, with GitHub as its first adapter. The token, from git's system credentials or else one you paste in. "Open a pull request". Waiting for checks, and their result on the thread. "Remove the worktree once merged" | **Exit, first half:** the cycle ends in an open pull request | 5b |
   | **5d Many threads** | The running cap (a setting, default 2), the Queued state, oldest first, and Start now. All threads (`WsAll`), the screen at launch and when no thread is selected. Desktop notifications | **Exit, second half:** two threads run while a third waits | — |

   5d runs alongside 5a to 5c.
2. **Saffron runs git; the agent never does** (ADR 0012). The commit uses your git identity (`user.name`,
   `user.email`) from your git configuration. It is made in the thread's work tree on the thread's branch. Nothing is
   committed, pushed or opened without you approving it in the panel or at a `publish` stop.
3. **Push uses your system git credentials.** Saffron runs `git push` itself, and git authenticates with whatever the
   machine already has: an SSH key or agent, or the configured HTTPS credential helper. Saffron stores, asks for and
   logs no git credential. If git cannot authenticate, the push fails with a sentence saying so, and nothing is
   retried in a loop. Pushing works with any git host.
4. **Pull requests go through a host interface.** GitHub is the first adapter; GitLab, Bitbucket and others are later
   adapters, with no change to the engine. The host is chosen by the remote's URL.
5. **The host token comes from git's system credentials first, then a token you paste in.**
   - First, Saffron asks git for the remote's host credential (`git credential fill`), the one an HTTPS push uses. With
     Git Credential Manager or `gh` as the helper, that is a token the API accepts, so nothing more needs setting up.
   - If git has none, or the host refuses it, you paste in a token: for GitHub a fine-grained personal access token
     with Pull requests read/write and Checks read on the repositories you choose. Saffron keeps it only in the system
     keyring through `ISecretStore`, with no fallback (ADR 0007).
   - Either way, the token is used only to open a pull request and read checks. It is never logged, written to a file,
     put in a command line or given to an agent. A token from the helper is read when it is needed and not kept.
6. **The commit-message draft is one model call.** It sends the thread's diff to the thread's provider, which has
   already seen the code. It uses the provider's small model, has no tools and is not stored beyond the draft. You
   can edit the message before committing.
7. **Notifications show the thread's title and its state, nothing more.** They never show task text, tool input or
   output, file names or contents, because a notification can appear on the lock screen. They are sent when a thread
   needs you, finishes or fails, while Saffron's window is not focused.
8. **Waiting for checks asks the host every 30 seconds, for at most 60 minutes.** After that it stops and says so; it
   can be started again. These are accepted on record, as the owner did not answer them; they can change on request.

## Consequences

- 5a needs no network. It is useful the day it lands, because today Saffron's own work is committed by hand.
- 5b and 5c each get an infosec review, for the credential paths in points 3 and 5. 5c's privacy screening covers
  data sent to the host: the branch, the title, the body and the checks read back.
- 5d changes the engine's scheduling and the launch screen. It can be built by a second developer alongside the
  others.
- A user whose only git credential is an SSH key pastes a token for pull requests. Pushing still needs nothing.
- R-070's fix rides with slice 5 as a small follow-up: the file view opens through `openat2` with `RESOLVE_BENEATH`,
  with the current opener as the fallback on older kernels (owner, 2026-12-14). Done: 0753cab.

## Alternatives considered

- **A Saffron-held token for everything, push included:** this stores a second copy of a credential the machine
  already has. The owner asked for the system credentials.
- **A GitHub OAuth app:** this needs an app registered for Saffron. It may come with releases (slice 9) as another
  way to get a token.
- **5d first:** it is independent, but the owner's daily need is committing Saffron's own work, so 5a leads.
