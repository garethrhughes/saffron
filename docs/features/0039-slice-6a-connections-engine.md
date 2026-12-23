# 0039 — Slice 6a: an agent uses a local MCP server

**Date:** 2026-12-23
**Status:** Planned. [PIA 0007](../privacy/0007-connections.md) confirmed by the owner, 2026-12-23. In build: stream A is built (see
[As built](#as-built-stream-a-the-file-and-the-server-2026-12-23)), not yet reviewed.
**Decision:** [ADR 0083](../decisions/0083-connections.md) · **Proposal:** [0004](../proposals/0004-connections.md)
**Evidence:** spike V6, `spikes/v6-connections/RESULT.md`
**Builds on:** features 0003 (approval), 0006 (`run` through the bridge), 0031 (allowed for a thread), 0038 (a third bridge tool)

## Summary

The user writes a local MCP server into `~/.saffron/connections.yml` and names the agents that may use it. Such an agent is
offered the server's tools; a call asks first, and its result comes back into the thread.

## Scope

**In:** the file and its checks; starting, sharing and ending a server; its tools in a turn; Off, Ask me and Allow; the card and
the row; limits.
**Out:** any screen for connections, values in the keychain and a project's own `connections.yml` (6b); web servers and import
(6c); sign-in (6d); a grant to a project's agent (6b: it has to name the project). A `connections.yml` in a project is not
read, and nothing says it is.

## The file

```yaml
connections:
  semgrep:
    command: semgrep
    args: [mcp]
    tools:
      semgrep_scan: allow
      deploy: off
    agents: [assistant, saffron:reviewer, home:architect]
```

- The id is 1 to 32 of `a-z 0-9 -`, starting and ending with a letter or digit.
- `command` is an absolute path, or a name found on the user's own `PATH`. There is no shell.
- `tools` holds `off`, `ask` or `allow`. A tool not named is on `ask`.
- `agents` names the assistant (`assistant`), Saffron's own agents (`saffron:`) or the user's (`home:`). A project's agent of the
  same name is another agent and gets nothing.
- `env` lists the names of values the server needs. Until 6b there is nowhere to enter one, so such a connection does not start and
  says why.
- `project_folders` lists the folders in a project, a worktree or a Scratchpad this server may be given, as absolute paths, 64 at most
  (ADR 0083, amendment 1). Without it a server that is given one does not start, and says what to add.
- Unknown keys, anchors and too much nesting are refused, as in every file of Saffron's. One bad connection does not stop the others.

## Acceptance criteria

**What an agent is offered**
- **AC-1** An agent named in `agents` is offered the connection's tools that are not `off`; every other agent, the title and commit
  message calls and `command-finder` are offered none. In a workflow each step's own agent counts.
- **AC-2** A repository's agent with the name of a granted one is offered nothing.
- **AC-3** Tools are named by V6's rule (`<id>__<tool>`, 107 characters at most). The hub keeps the table; two that end up equal are
  both left out.
- **AC-4** Servers are started and asked for tools before the CLI starts, side by side, at most 10 seconds each. A late or failed one is
  left out of that turn, and the thread says so in one line.
- **AC-5** `init` must list all of Saffron's own tools and nothing that was not offered, or the turn fails closed as today. A connection's
  tool that `init` leaves out is dropped from the turn, not a failure.
- **AC-6** A tool whose schema breaks V6's simple rules is not offered. A server's `_meta` and `annotations` are never passed on.

**Deciding a call**
- **AC-7** A tool on `ask` shows the approval card: the connection, the tool, and its exact input with hidden characters made visible.
  Answers: Allow once, Allow this tool in this thread, Deny. The call and its decision are stored before anything is sent.
- **AC-8** Allow this tool in this thread is shown on the thread and can be taken back, as in feature 0031.
- **AC-9** The switch and the grant are read again at each call: `off`, or a grant taken away, refuses the next call in a running turn.
- **AC-10** A tool on `allow` whose description or schema differs from when it was first seen on `allow` asks, and the card says it changed.
  Changing that connection in the file starts again from what is there then.
- **AC-11** Allowing one tool, always or in a thread, covers no other tool, connection or command.

**The server's process**
- **AC-12** One process per connection, shared by threads, in its own session and an empty folder of its own. Its environment is `PATH`,
  `HOME`, the user's name, language and time zone, and nothing else: no token, proxy setting or bridge value.
- **AC-13** No process is left after Quit, a crash of Saffron or of the server. A server that ended is started again at the next turn that
  needs it, not in a loop.
- **AC-14** Its error output is read and thrown away. Its requests to use the model, ask the user or list folders are refused.
- **AC-15** Changing or removing the connection in the file ends its process once no call is running.

**Limits and results**
- **AC-16** At most 4 MB a message, 100 tools a connection, 32 KB a schema, 4,096 characters a description, 30,000 characters a result (cut,
  and said), 8 calls at once a connection, 10 minutes a call. Past a message's limit the connection ends with an error on its row.
- **AC-17** The result reaches the agent as text from outside, fenced. An image or a file in a result is named, not passed on.
- **AC-18** Stop ends the call and tells the server. A call cut off by a crash is not made again by itself.
- **AC-19** The row shows the connection, the tool and whether it worked; opened, the input and result, both shown as text.

**Secrets and logs**
- **AC-20** The log holds a number for the connection, a code, sizes and times: no id, tool name, input, result, command or error text. The
  library gets no logger. A mark put in each of these is looked for in every log.

## Streams

- **A, the file and the server:** the parser (`Saffron.Yaml`, Core), the process, the client and its limits, in a new project,
  `src/Saffron.Mcp` (references Core only; the only place the library appears). AC-12 to AC-16, and the file.
- **B, the turn:** the hub's tool list, the bridge, the spawn contract (14) and preflight, `init`. AC-1 to AC-6.
- **C, the decision:** the permission engine, the card, the row, the thread's allowance, events and the log. AC-7 to AC-11, AC-17 to AC-20.

A first; B on A; C on B. Each is reviewed; infosec reviews the whole. A test server of our own stands in for a real one. New words are
provisional, from DQ-289 on.

**Live, by hand:** the assistant runs a Semgrep scan of a small project from the installed app.

## As built: stream A, the file and the server (2026-12-23)

`src/Saffron.Core/Connections` (the file, the names, the interface) and `src/Saffron.Mcp` (the process and the client). The Linux head
composes it; the other heads get Core's `UnavailableConnectionServers`, which refuses every connection.

**What stream B is given:** `IConnectionServers`. `OfferAsync(ids)` reads the file, starts what is not running and gives, for each
connection, its tools (own name, offered name, description, schema, definition, version) or a code of `ConnectionCodes`, whose
`Sentence` says it to the user. `CallAsync(id, tool, version, input, refusal)` gives
`ConnectionAnswer` (text, whether the tool failed, how much was cut), `ConnectionCallFailed(code)` or `ConnectionCallCancelled`. It knows
nothing of grants or switches; those are in `ConnectionsStore.ReadAsync`. The answer's text is not fenced.

**Decided while building** (each the safer reading where the brief was silent):

- *AC-15:* only a change to `command`, `args` or `env` ends the process. A switch or an agent is not the process's and is read at each
  call, so changing one takes hold at once and cuts nothing off. The file is watched while a server runs, so a removed connection's server
  ends then and not at the next turn.
- *AC-13:* only `OfferAsync` starts a server; a call never does, so there is no loop. A new process is recorded before it is sent anything;
  one that cannot be recorded is ended.
- *Time:* a turn waits 10 seconds for a connection, then goes on without it. The server has 60 seconds to answer for the first time, so one
  that fetches itself on its first run is ready for a later turn. A server that does not list its tools within 10 seconds is ended, unless
  a call is running in it.
- *AC-16:* a call's 10 minutes include its wait for one of the 8 places. A list is followed for at most 100 pages. A tool is left out,
  counted, when its name is over 256 characters, its name, description or schema is not what the protocol says, its schema is over 32 KB,
  or another has its name. Whether a runtime takes a schema or name (AC-6) is stream B's.
- *The file:* at most 256 KiB, 64 connections, 128 arguments of 8,192 characters, 500 tools. No problem repeats what is under `env`, where a
  value may have been written by mistake. A link is not followed.
- *Folder:* `<data>/connections/<id>`, deleted when the server ends, and all of them when Saffron starts.
- *`ProcessTree`* moved from the CLI's adapter to Core, as both use it. It no longer takes note of the children of a pid that was reused.

**After the security review** (F-1 to F-5):

- *Where agents write* is one list, `AgentFolders`: the projects, the worktree root and the Scratchpad root.
- *The file:* when one of those is Saffron's folder in the home folder, holds it or is inside it, links followed, the file gives one problem
  and no connections, and running servers end. Such a folder can't be added as a project (any channel's); one added before stays.
- *The program:* one that is in those folders, or reached through a link in them, is not started (`agents_can_change`). The same holds for each
  path among its arguments, each argument that names a program on `PATH`, and what a script's first line runs. `ProgramRule` is the one
  place this is decided, at each start.
- *A call* gives back the tool's `Version`, and is answered `changed` when the server was started again, its command changed, or the server
  now describes the tool in another way. A listing or call never reaches a tool by its name alone. `Definition` is the same across restarts: it is what a thread's allowance is tied to.
- *A result* shows at most 1,000 parts; the rest are counted.

**After the code review:**

- *The lines to a server* are Saffron's own (`ServerTransport`, which the library has a place for): the library's reads without a limit
  and drops what it can't read. While 16 replies to a server's requests wait to be written, nothing more is read; after 20 seconds of that
  the server is ended (`too_many_requests`). A server's own cancel of a request is passed over.
- *Half a character* (`\ud83d` alone) in what a server sends becomes U+FFFD, so a call that was done never reads as failed. A tool with
  one in its name or schema is left out. An input with one is not sent.
- *JSON nested deeper than 64* ends the connection (`message_too_deep`), so a call does not wait 10 minutes.
- *A listing* is followed to 4 MB in all.
- *A mistake in the file* refuses calls (`file_problem`) and keeps the server. One whose connection is gone or differs is sent no call,
  and ends when a second read of the file for it, half a second later, says the same: an editor that writes in place empties the file first. Where agents can write the file, every server ends at once.
- *The end* is gentle when Saffron closes or a connection changes: the input is closed, the server has a second, then it is killed. Closing
  waits at most 5 seconds for all servers together; the system ends the rest.
- *A folder* a server left without write rights is given them back before it is deleted; no link is followed.
- *The watch* covers `~/.saffron` being made, or moved away and made again.

**After the second security review:**

- *A server's `PATH`* has no entry that is where agents write, or is reached through a link there, and no relative or empty one; with none
  left it has no `PATH`. The rule for the program still reads the whole `PATH`, so the user is told `agents_can_change` and not that there
  is no such program. A link in another folder of `PATH` that leads into a project is not looked for.
- *A call's last check:* `refusal` is asked once the call has its place, just before it is sent, and can take time. It gives null, or the
  code that is then the answer (`not_allowed` when the tool was turned off or the connection taken away), and nothing is sent. One that
  throws refuses. A change to the file or the tool while it runs still counts.
- *A bad name in the file* is a problem of its own (`IsBadName`), not one of the whole file, so it keeps no other connection's server.
- *The library, 2.5.0*, read at the commit its assembly names: it connects a transport once for each client, also when it falls back to the
  older handshake, and writes one reply to each request. When a reply can't be written it tries a second, so `ServerTransport` makes
  room only for one that was written. `ServerTransportTests` holds this against the package.

**Refuse programs, ask about folders** (owner, 2026-12-23; ADR 0083, amendment 1; confirmed the same day, once told what an agent could do
through such a folder: "Yes, when I approve"):

- *`folder_not_allowed`* is the code for a folder that is not in `project_folders`; its sentence says what to add and repeats no path.
  `folder_may_be_code` is for a folder no entry can allow, because of how the command is written. `agents_can_change` stays for a
  program, a script, a file and a path that is not there.
- *`Launchers`* names the interpreters, package runners and build tools, and the plain form of a few: `npx -y <package> …`,
  `uvx --from <package> <command> …`, `node <script> …`, `python -m <module> …`. What follows the package or the script can be allowed.
  `uv --directory <x> run …` is read too, with `<x>` as code, and `deno run --allow-read=<folder> <script>` can be allowed. With any other
  option, every folder in the command is refused and can't be allowed: the command has to be written in a plain form. Refused on
  purpose is `--registry=…`, which chooses where the code comes from. The same goes for a tool with no plain form: `npm`, `cargo`, `dotnet`, `dnx`,
  `go`, `make`, `dx`, `pnx`, `pkgx`, and plain `uv`, `bun` and `deno`.
- *A launcher named among another program's arguments* counts too, except as the value of `--language` or `--lang`. When it is in one
  argument with more words (`--command "npx -y"`), every argument after it may be code. A folder is no launcher, whatever its name
  (`~/code/go`).
- *Where the entries come from:* each tool's own documentation, help or source. Not checked, as none was at hand: that `zsh`, `ksh`,
  `mksh`, `ash` and `doas` run the file or command that is their first word. No option of theirs is read, so with one, everything is refused.
- *A repository's address* (`git+file://…`) is decoded and read as the folder it names. One below a project with a revision after
  it (`git+file:///project/repo@main`) is refused and can't be allowed. A path with a space in it is found inside a list too.
- *An argument with several paths* (`/project:/data`) needs an entry for each folder. A path that is there is taken whole, with the spaces and
  commas in it, up to 32 of them; one with more is refused. `/project/data,x`, when nothing has that name, is read as the folder `/project/data`; once an agent makes a
  file of that name, the next start is refused.
- *Taking a folder back* ends the server only if it was started with it. Writing the entry in another way counts as taking it back.
  New calls are refused at once, and the server ends when a call already running does, within ten minutes.

**What 6b must do** (from the security review): once a value can be entered for a name under `env:`, one that leads into a folder agents
can change goes through `ProgramRule` as code, since `PYTHONPATH` or `NODE_OPTIONS` there would run an agent's file.

**What streams B and C must do** (from the security review):

- B offers only what this exact agent, with its root, was granted; a tool that is off is left out.
- B keeps the table from offered name to connection, tool and version in the hub, and checks names across connections and against the
  bridge's own.
- B applies V6's schema rules and a limit on the total size (the policy argument holds at most 128 KB), and never sends
  `tools/list_changed`.
- B: the hub refuses any name that is not in this turn's table.
- B writes the changelog entry: until an agent is offered a tool there is nothing to see.
- C reads the grant and the switch again after the answer, just before sending, as `CallAsync`'s `refusal`; stores the call before it sends it; and sends exactly what
  the card showed.
- C fences the whole result, with `CutNotice` outside the fence.
- C ties a thread's allowance to the connection, the tool and its `Definition`. AC-10's "differs from when it was first seen" uses `Definition` too.
- C never retries a call that was cut off.
- 6b: `Definition` covers the names under `env` once their values can be entered.
- Neither logs a problem's reason or gives it to an agent.

**Known limits:** Saffron cannot tell what a program loads by itself, as `python -m x` does, nor what it reads from its own settings
(R-092). A folder on a network that does not answer holds up its own connection only. A tool a server changes is noticed when it is listed again, at the next turn, not before. a process a server puts in a session of its own is ended only if Saffron saw it as the server's child, looked for after
the start, each listing and each call (as R-029 for the CLI). When Saffron is killed, the system ends the server; what the server had
started is ended at Saffron's next start. The newest protocol's first question costs 5 of the 10 seconds with an old server that drops it.
A flood of 4 MB messages costs 1 to 2 GB of memory while it is read; it is not a leak. A server's `PATH` is settled when it starts, so one
that runs keeps it when a project is added afterwards. A link in your `PATH` that leads into a project is not looked for, and a server
already running when you add a project is not checked again until it next starts. A tool `Launchers` does not name is not known to run code
from a folder it is given (`docker build <folder>`). A server given a folder may run what it finds there, as git does. A folder below a project can be changed for a link after the check and before the
server opens it. A folder that holds a project, as `~/code`, is not asked about.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | A server's results are stored in the thread and can be about people |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | The server sees what an agent sends it |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Inputs and results go with the thread |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | Yes | A server the user adds may send what it gets anywhere |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It passes calls and results through |

**Result:** PIA [0007](../privacy/0007-connections.md).

## Risks

R-092 (a server runs as the user): accepted by the owner, 2026-12-23. R-093 (a server's text can steer an agent): open, for the owner after
infosec's review.
