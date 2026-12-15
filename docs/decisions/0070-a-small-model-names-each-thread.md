# 0070. A small model names each thread

**Status:** Accepted, by the owner (Gareth Hughes), 2026-12-15: "Do a small model call to name the threads instead of just taking the first line".
**Feature:** [0029](../features/0029-a-small-model-names-each-thread.md).

## Context

A thread's title is the first line of its task, cut to 60 characters (`ThreadEngine.TitleOf`). Tasks often start with
a pasted path, a greeting or a long sentence, so the side panel shows several threads with the same or unhelpful names
(for example two "Resolve this issue").

## Decision

1. **The first line stays the title until a better one arrives.** A thread starts at once with it, as now.
2. **Then Saffron asks the thread's provider for a short title**, through a new optional provider operation
   (`IProvider.TitleAsync`, or the adapter's equivalent). Only the adapter chooses the model: the provider's smallest
   and fastest. For the Claude Code adapter that is Haiku. Core and the UI never name a model.
3. **The call has no tools, no project, no session to resume and no files.** It is sent only the task text, cut to a
   few thousand characters, with fixed instructions to return a title of a few words. Its working folder is an empty
   folder of Saffron's own, never the project.
4. **The answer is data.** Saffron keeps one line of plain text, removes quotes, markdown and control characters, cuts
   it to 60 characters, and uses it only if something is left. Otherwise, and on any failure, timeout or cancel, the
   first-line title stays. Nothing is shown to the user about a failed title call.
5. **It runs once per thread, after the thread starts, and never delays it.** The title is stored and shown the moment
   it arrives. A title the user set themselves is never replaced. The call is cancelled when the thread is deleted.
6. **Nothing new leaves the machine.** The task text already goes to the same provider, on the same account, when the
   thread runs. The title call costs one small extra request per thread.
7. **Logging:** an event id with an outcome code and duration only. Never the task text or the title.

## Consequences

- Threads get short names that say what they are about.
- A provider without the operation keeps the first-line title.
- One extra small request per thread is billed to the user's account or subscription.
