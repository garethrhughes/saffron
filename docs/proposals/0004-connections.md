# 0004 — Connections: MCP servers an agent can be given (slice 6)

**Date:** 2026-12-23
**Status:** Accepted (Gareth Hughes, 2026-12-23), with C-4 answered against the recommendation. Recorded as
[ADR 0083](../decisions/0083-connections.md). Not built.
**Author:** Claude (Opus 5.6)
**Scope source:** [proposal 0001](0001-architecture-plan.md) section 16, slice 6: "MCP hub for stdio and http servers,
per-tool Off/Ask/Allow, import a config". Its exit: an agent uses context7, Semgrep and Squirrel Notes through Saffron.
**Related ADRs:** [0005](../decisions/0005-app-data-sqlite-and-saffron-files.md) (`connections.yml`, no secrets),
[0007](../decisions/0007-secrets-keychain-store.md) (the keychain only), [0008](../decisions/0008-process-boundaries.md)
and [0024](../decisions/0024-bridge-and-hub-protocol.md) (one bridge, one hub),
[0025](../decisions/0025-slice-2b-permissions-and-approval.md) (approval),
[0074](../decisions/0074-project-commands-with-no-wiring.md) (accept a repository's file once)
**Frame:** `docs/design/Connections.dc.html`

## Problem Statement

An agent in Saffron has the file tools, `run`, and the check of Saffron's own files. It cannot look up a library's
documentation, run a scan through a service, or read the user's notes. The user's agents were written for a setup where
they can. Settled already: a connection is given to an agent by the user, each of its tools is Off, Ask me or Allow, its
definition is a file without secrets, and the model's runtime still sees one MCP server, `saffron-bridge`.

Not in this slice: Gmail and Google Calendar are slice 10. GitHub pull requests are built (5c) and stay as they are.

## Proposed Solution

### A. Four parts

| Part | What it adds | Runs at the end |
|---|---|---|
| **6a, the engine** | `~/.saffron/connections.yml`, written by hand; local (stdio) servers; the hub offers their tools to an agent that was given them; Ask me and Allow; tool rows; stopping and restarting | An agent asks for a Semgrep scan, the user approves it, and the result comes back |
| **6b, the screen** | Settings, Connections: add, remove, restart, the switches, "Agents that can use it", values kept in the keychain; a project's own `connections.yml`, accepted once | Squirrel Notes is added on the screen and an agent searches it |
| **6c, web servers and import** | http servers with a key kept in the keychain; Import a config | context7 is imported and used. **The exit of proposal 0001** |
| **6d, browser sign-in** | OAuth for web servers that need it | A server that takes no key is signed in to from the screen and used. **The slice ends** |

Each part goes through `create-feature`, with a code review and a security review.

**Spike V6 passed** on 2026-12-23 (`spikes/v6-connections/RESULT.md`): the CLI takes a tool list that differs per turn; a name may
be 128 characters in all; the official library publishes as native AOT, runs over streams Saffron opened, and signs in with a
store and a listener of Saffron's own. Sections B, F and H hold what it changed. The CLI was run against a stand-in for the
model, so what the real API accepts is not shown.

### B. How a call travels

1. A turn starts. The hub works out which connections this agent was given, starts the ones not running, and asks each
   for its tools, with a short limit and before the CLI starts. A late server is left out of that turn. Tools set to Off are not
   offered, and a tool with a schema the CLI would refuse is left out.
2. The bridge lists those tools beside its own, as `<connection>__<tool>`. The CLI's `init` line must name all of Saffron's own
   tools and nothing that was not offered; a connection's tool it leaves out is dropped, not a failed turn. The list is fixed
   for the turn. A server's `_meta` and `annotations` are never passed on, as the CLI acts on them.
3. The agent calls one. The permission engine decides, in Saffron: Off refuses, Ask me shows the approval card, Allow
   runs it. The call and its decision are stored before anything is sent.
4. The hub calls the server and returns the result, cut at 30,000 characters, as text from outside. The library caps
   nothing, so Saffron limits messages, tools and schemas too.

The switch is read at each call, so turning a tool off works at once, in threads already running too. A server that is
down gives the agent an error and the row says so; the thread goes on.

### C. The approval card

It shows the connection, the tool, and the exact input, with hidden characters made visible as for commands. A tool's own
description is the server's text, so it is never shown as Saffron's words. The answers are Allow once, Allow this tool in
this thread, and Deny. The second is stored on the thread, shown on it and can be taken back, as in
[ADR 0072](../decisions/0072-allow-reading-and-builds-for-a-thread.md).

### D. Who can use a connection

The grant is on the connection's side, in the user's own settings, as the frame draws it. An agent file cannot give itself
a connection. This matters because a repository can carry agent files: one named `reader` must not get the user's notes
because the user has a `reader` of their own. A grant therefore names the agent and where it comes from. The assistant
with no agent chosen can be added in the same list, and starts with none.

### E. A server's process

- One process per connection, shared by threads, started when first needed and ended with the app.
- Saffron starts it itself, with the same clean-up as an agent's process, so a crash leaves nothing running.
- Its environment is a short fixed list plus the values the user gave it. It never gets the Claude token, the GitHub token
  or another connection's values.
- It starts in an empty folder of its own, not in the project.
- Its error output is not logged: it can hold anything.
- The library's client is used for the protocol only: requests from a server to use the model, ask the user or list
  folders are refused.

### F. Web servers

https only. http is allowed to this computer, and only for a connection that is itself on this computer. A redirect to another host is refused, so a key is never sent on. The key goes in a
header read from the keychain. The library's client gets an `HttpClient` made by Saffron, which holds these rules.

### G. Import a config

The user picks a file; Saffron never looks for one. It lists the servers found and the user chooses. Each `${VAR}`, and
each value that is written out in the file, is put in the keychain, never in `connections.yml`. An imported server starts
with no agent given it.

### H. Signing in through the browser

- The user presses Sign in on the connection. No turn, start-up or background check ever opens a browser: a connection that
  needs signing in again gives the agent an error and says so on the screen.
- Saffron opens the server's sign-in page in the user's browser. While it waits it listens on this computer's own address
  (127.0.0.1) only, on a port the system picks. It stops at the first valid answer, on Cancel, or after five minutes.
- An answer counts only if it carries the secret `state` of this sign-in. Saffron's listener
  ignores any other, so another program cannot end a sign-in. The library uses PKCE, so a code taken by another program is no
  use to it.
- The sign-in page must be https; Saffron checks it, as the library does not. The screen shows which site is opened before it opens.
- The tokens go in the keychain, tied to the address of the server they were given for, and Disconnect deletes them. Signing in
  again starts afresh. In a turn, a connection with no stored token is not contacted.

## Alternatives Considered

- **Give the servers to the CLI directly.** Less to build, but the switches would hold for one provider only, and the keys
  would go through the CLI. It changes ADR 0008. Rejected.
- **Write the MCP client by hand,** as the bridge's server side was. The bridge speaks a few messages to one known client; a client must
  speak to servers of every version, over two transports. The official library (`ModelContextProtocol.Core`, 2.5.0) is
  used, if V6 passes.
- **Name connections in the agent's file.** Easier to read, but section D's reason rules it out.
- **One process per thread.** Cleaner separation, but many copies of each server, and the frame shows one state each.

## Impact Assessment

- **Data leaving the computer:** what an agent sends to a connection. For context7 that is a question about a library;
  for a server that runs here it may be nothing. Saffron cannot know what a server does with what it receives.
- **Text from outside reaches the agent.** A server's answers and tool descriptions can try to steer it, for example to
  read a file and send it through another connection. Ask me is the guard: the user sees the exact input. Allow removes it.
- **Settled decisions:** ADR 0008's "no listening port" gets one exception: section H's, while the user signs in.
- **Spawn contract:** a new version, since the tool list now varies.
- **New risks:** R-092 (a server runs as the user), R-093 (steering through a server's text), R-094 (the sign-in's port).
- **Windows and macOS:** the bridge is Linux only until slice 9, so connections are too.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | A connection's results, such as the user's notes, are stored in the thread; its keys go in the keychain |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | Agents see what a connection returns, and its server sees what they send |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Results are deleted with the thread, as tool output is; Remove deletes a connection's keys |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | Yes | Every server the user connects, and results go on to the model's provider |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It passes calls and results through |

**Result:** PIA [0007](../privacy/0007-connections.md).

## Open Questions

Answered by the owner, 2026-12-23, recorded in [ADR 0083](../decisions/0083-connections.md):

- **C-1. Where does a local server run?** "As you, no sandbox". A security exception (R-092).
- **C-2. A repository's own `connections.yml`.** "Ask you once": nothing in it starts until the user has seen the exact
  commands and addresses and accepted them; it asks again when the file changes.
- **C-3. What is a new tool set to?** "Ask me, always", and back to Ask me when the server changes the tool.
- **C-4. Servers that need a browser sign-in.** "Include it now": part 6d, section H. The recommendation was slice 10.

Accepted on record unless the owner says otherwise: sections B, D, E, F, G and H; the parts and their order.

For the designer: a tool's approval card and row; a project's connections to accept; a server that is down; signing in,
waiting for the browser, and a sign-in that ended; the frame's Gmail and Google Calendar entries, left out until slice 10.

## Acceptance Criteria

1. An agent is offered the tools of the connections it was given and that are not Off, and no others.
2. A tool on Ask me runs only after the user's answer, given on a card with the exact input.
3. A repository can neither start a server nor give an agent a connection without the user's press.
4. No key appears in a file, a log, an event, a process argument or another server's environment.
5. A server that fails, hangs or sends too much ends in an error on its row; the thread goes on, and no process is left.
6. An agent uses context7, Semgrep and Squirrel Notes in a live thread.
7. Saffron listens on a port only between the user's Sign in and its end, on 127.0.0.1, and an answer without that
   sign-in's `state` changes nothing.
