# 0088 — The fixes from the first real run come before slice 8

**Date:** 2026-12-29
**Status:** Accepted by the owner (Gareth Hughes), 2026-12-29: "Yes to all" (the order and the seven answers below), "we'll do this before the next slice".
**Amends:** [0072](0072-allow-reading-and-builds-for-a-thread.md) (point 4), [0068](0068-commands-may-reach-the-network-per-run-and-registries-through-a-proxy.md) and [0086](0086-a-small-agent-answers-approvals.md) (point 5), [0077](0077-slice-5d-many-threads.md) point 13 (point 2).
**Related:** [0087](0087-slice-8-in-four-parts.md), which waits for this.

## Context

The owner ran a feature of a real project of several parts through Saffron, from request to pull request. The workflow worked. Of 6 h 38 min, 70 minutes were work and 324 were a wait for an approval, and
no notification was shown. No log on that machine since 2026-12-14 has one that was sent. Twenty findings came of it.

## Decision

1. **Seven parts, in this order.** Each ends in something that runs, and goes through its own brief, infosec's look and a named reviewer. 1 and 2 are built side by side.

   | Part | Scope | Brief |
   |---|---|---|
   | 1 Leave it and come back | the timeout after a long wait; notifications that are shown, and a reminder; agents know the user's sites; the read check goes; the commit message is drafted | [0049](../features/0049-leave-it-and-come-back.md) |
   | 2 See the changes | the file list scrolls; the fade; full screen and a width of the user's; no tick on a review that blocks; a wider file view, Markdown drawn | [0050](../features/0050-see-the-changes.md) |
   | 3 A check that covers the project | commands for each project of a repository (issue #105); a missing tool version said plainly | [0051](../features/0051-a-check-that-covers-the-project.md) |
   | 4 Fewer wasted commands | one `/tmp` for a thread; the folder said when it changed; `git status` in a list; edits through the file tools | [0055](../features/0055-fewer-wasted-commands.md) |
   | 5 The approving agent | points 4 and 5; its answers in a list, in the thread | [0056](../features/0056-the-approving-agent.md) |
   | 5b The sandbox switch | a thread can run without the sandbox (owner, 2026-12-31; [0093](0093-a-thread-can-run-without-the-sandbox.md)) | [0057](../features/0057-a-thread-without-the-sandbox.md) |
   | 6 Reviews that finish, and the hand-over | earlier findings to the reviewer; what is the user's asked of the user; findings as cards; a file left out of a commit; a fuller pull request text; `main` brought into a thread's branch on the user's press (owner, 2026-12-29; its shape is still to be agreed) | to be written |
   | 7 While it works | a message without a pause; tokens in the thread | to be written |

2. **A reminder.** When a thread has waited two minutes for the user, a notification is sent even while the window has the focus. "Needs you" is also sent when Saffron itself stops a thread (PIA 0006).
3. **The read check goes** from every approval card (owner: "That's annoying, we'll remove that read check"; "if people want to approve without reading its on them"). A security exception: infosec's condition M-4 of feature 0044.
4. **With the approving agent on, plain reading commands and the project's known builds and tests run without asking it.** Same forms as ADR 0072.
5. **The approving agent may decide a request for the network.** The agent that asks names the sites. A yes opens those and the user's own list, for that one command; never the whole network. Built only after infosec's design review and a live test that the owner starts.
6. **The check runs the projects that changed in each round, and all of them once at the end.**
7. **A pull request's text gets the tests, the reviews' verdicts and the documents.** Open security findings go in only when the user chooses it.
8. **Saffron doesn't run databases or containers for a thread for now** (issue #106).
9. **Agents are told which sites are on the user's list.** The names go to the model provider with every turn (PIA 0001, addition of 2026-12-29).

## Consequences

- **Positive:** a run can be left alone, and what stops it is seen.
- **Trade-offs:** slice 8 starts later. A part of a long command can be allowed without having been on screen.
- **Risks:** R-102 (the read check). Points 4 and 5 get their rows with their part.
