# Feature 0029: a small model names each thread

**Status:** Planned (2026-12-15). **Decision:** [ADR 0070](../decisions/0070-a-small-model-names-each-thread.md).
**Asked for by the owner:** "Do a small model call to name the threads instead of just taking the first line".

## What changes

A new thread starts with its first-line title, as now. Straight after it starts, Saffron asks the thread's provider's
smallest model for a title of a few words, and replaces the first-line title with it when it arrives.

## Acceptance criteria

- **AC-1.** A new thread, in a project or in the Scratchpad, single agent or workflow, starts at once with its
  first-line title (unchanged) and is never delayed by the title call.
- **AC-2.** Once the thread has started, Saffron asks the provider for a title, once per thread. When it comes back
  usable, the stored title and every place it is shown (side panel, thread header, window title, delete dialog)
  change to it without a restart.
- **AC-3.** The provider operation is optional in `IProvider`. Only the adapter names the model (Haiku for the Claude
  Code adapter) and the CLI flags. The call has no tools, no MCP bridge, no session kept or resumed, no project files
  and an empty working folder of Saffron's own. It uses the provider's existing credentials.
- **AC-4.** The answer is treated as data. One line, plain text, no surrounding quotes, markdown or control
  characters, at most 60 characters, and used only if non-empty. Otherwise the first-line title stays.
- **AC-5.** Failure, timeout (a short limit, about 20 s), a blocked or unconnected provider, or cancellation all leave
  the first-line title, with nothing shown to the user. Deleting the thread cancels the call. A late answer for a
  deleted thread changes nothing.
- **AC-6.** A title the user has set is never replaced. If Saffron has no rename yet, say so in the As built section.
- **AC-7.** Logging: one event with an outcome code and duration. No task text, no title, no model output.
- **AC-8.** Tests run against the fake provider. They cover: success, each failure kind, sanitising (quotes, newlines,
  markdown, a 300-character answer, an empty answer), a provider without the operation, and a deleted thread. They
  also cover the adapter's spawn arguments (model, no tools, no bridge, no session persistence), checked as data, not
  by a live call.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | The title is derived from the user's own task text and stored where the first-line title is stored now; nothing about the title is logged |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The task text already goes to the same provider and account when the thread runs |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | The title replaces the stored title and is deleted with the thread |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | One extra request carries the task text to the same provider and account that already receive it; the owner asked for it (ADR 0070) |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | A title summarises the task, not the person |

**Result:** No PIA: the task text goes only to the provider that already receives it, and the title is stored like today's title.
