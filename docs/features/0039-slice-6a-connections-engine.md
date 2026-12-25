# 0039 — Slice 6a: an agent uses a local MCP server

**Date:** 2026-12-23
**Status:** Built and reviewed, 2026-12-23; infosec for the whole of 6a: APPROVED WITH EXCEPTION (R-092, R-093 and the project folder rule, accepted by the owner). [PIA 0007](../privacy/0007-connections.md) confirmed by the owner, 2026-12-23. Stream A is built (see
[As built](#as-built-stream-a-the-file-and-the-server-2026-12-23)) and reviewed; stream B is built (see
[As built](#as-built-stream-b-the-turn-2026-12-23)) and reviewed (reviewer PASS WITH COMMENTS, infosec APPROVED WITH EXCEPTION; fixed); stream C is built (see
[As built](#as-built-stream-c-the-decision-2026-12-23)) and reviewed (reviewer PASS WITH COMMENTS, infosec APPROVED; fixed). The live scenarios are written, not run.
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
  message calls and `command-finder` are offered none. In a workflow each step's own agent counts. In a workflow that comes from a
  project such an agent keeps its connections, but every call asks, also of a tool on `allow`; `off` stays off (owner, 2026-12-23, "Always ask
  me"; ADR 0083, amendment 2).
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
- **AC-20** The log holds a code, sizes and times, and a number for the connection where the server is spoken to (event 9011; the engine's 1312 needs none): no id, tool name, input, result, command or error text. The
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
- *A request is sent once* (2026-12-25). The library sends the same request again, up to ten times, when a result asks for more
  (`resultType: "input_required"`). `ServerTransport` writes a request only when `ServerRun` expects it, once, under the number it was
  given. By itself the library may send only `initialize`, `server/discover` and `ping`, its notifications and its replies.
- *Only a finished result is an answer.* A result whose `resultType` is there and isn't the text `complete` is no answer, whatever the
  word is, and the library is given an error in its place. The call ends with `asks_for_more`: it was sent and not answered, so the
  tool's next call in that thread asks (AC-18). A listing has that code too.
  Only the first answer to a number counts: the library takes messages side by side, so a second could win.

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
- C writes the changelog entry: until a call can be made there is nothing to use.
- C reads the grant and the switch again after the answer, just before sending, as `CallAsync`'s `refusal`; stores the call before it sends it; and sends exactly what
  the card showed.
- C fences the whole result, with `CutNotice` outside the fence.
- C ties a thread's allowance to the connection, the tool and its `Definition`. AC-10's "differs from when it was first seen" uses `Definition` too.
- C never retries a call that was cut off.
- 6b: `Definition` covers the names under `env` once their values can be entered.
- Neither logs a problem's reason or gives it to an agent.

**And, for C** (from the security review of stream B):

- In a project's workflow every call asks (ADR 0083, amendment 2). The table gives the switch already worked out; a switch read again goes
  through `ConnectionGrant.Effective` too. No thread allowance skips the question there, and none is offered on that card.
- Read the grant again for `ConnectionGrant.Agent`, never for the thread's agent of the moment, which can be the next step's.
- A connection's tool never goes in `granted` and never gets the effect Reads or Writes: `PermissionEngine` allows those without asking.
  Today's effect, Other, is denied there.
- A workflow's steps share a turn. Under the thread's lock, check that the turn is the current one, not cancelled, and the thread not deleted;
  and honour the call's own token.
- Show, store and send the bridge's `InputJson` (`ConnectionToolCall`), never the stream's copy, which can differ.
- `tool_call` has the verdict `allowed` for a refused call, and no `decision` event is written yet: C writes one.
- `refusal` returns null or one of `ConnectionCodes`, nothing else.

**Known limits:** Saffron cannot tell what a program loads by itself, as `python -m x` does, nor what it reads from its own settings
(R-092). A folder on a network that does not answer holds up its own connection only. A tool a server changes is noticed when it is listed again, at the next turn, not before. a process a server puts in a session of its own is ended only if Saffron saw it as the server's child, looked for after
the start, each listing and each call (as R-029 for the CLI). When Saffron is killed, the system ends the server; what the server had
started is ended at Saffron's next start. The newest protocol's first question costs 5 of the 10 seconds with an old server that drops it.
A flood of 4 MB messages costs 1 to 2 GB of memory while it is read; it is not a leak. A server's `PATH` is settled when it starts, so one
that runs keeps it when a project is added afterwards. A link in your `PATH` that leads into a project is not looked for, and a server
already running when you add a project is not checked again until it next starts. A tool `Launchers` does not name is not known to run code
from a folder it is given (`docker build <folder>`). A server given a folder may run what it finds there, as git does. A folder below a project can be changed for a link after the check and before the
server opens it. A folder that holds a project, as `~/code`, is not asked about.

## As built: stream B, the turn (2026-12-23)

A granted agent is offered its connections' tools. In this stream every call was refused; stream C makes them.

- *Who* (`ThreadEngine.Connections.cs`, `TurnConnections.GrantedTo`): an agent is its name and the root its copy came from. With no
  agent it is the assistant. A project's agent, `command-finder` and an agent whose copy can't be read have none. The title and commit
  message calls carry none.
- *Whose workflow:* the table keeps the agent the tools were offered to and whether the workflow came from the project (`ConnectionGrant`), and
  holds `ask` for `allow` there.
- *Before the CLI starts* (`TurnConnections.Choose`): `OfferAsync` for the granted ids only; without one no server is asked and the turn
  is as before. Left out and counted: a schema or name no runtime takes, two equal names (one that is off counts for this), a name of the
  bridge's own, a schema nested deeper than 32 or with a hidden character anywhere in it, and what is past 500 tools or 256 KiB of names, descriptions and schemas in a turn. 500 of the
  longest names keep the policy argument under Linux's 128 KB. A tool that is off is left out and not counted.
- *Hidden characters* in a description become U+FFFD (a line end and a tab stay; `\r\n` becomes `\n`). `Definition` stays that of the server's
  own text. In a schema one can't be replaced without changing a name or value, so the tool is left out; this also takes out a schema with a joined emoji.
- *What the thread says* is an event, `connection_left_out` (the connection's id, a code, a number), and one row. A connection that was
  late or failed is said every turn. Tools left out, and a file with a problem, are said once in a thread until that changes, or Saffron
  is restarted; a turn the connection was late for changes nothing. If the servers can't be asked at all, each connection is `unavailable` and the
  turn goes on. The file's line is only for an agent that could have a connection.
- *Between Core and the provider:* `TurnRequest.ConnectionTools` (`OfferedTool`: name, description, schema), `ITurnHost.CallConnectionToolAsync`
  and `DropConnectionToolsAsync`. Only the adapter knows the CLI's names.
- *The bridge* gets the turn's tools in a frame of its own right after the welcome (frame protocol 3), before the CLI is answered at all.
  It never sends `tools/list_changed`. The hub refuses a name that is not in the run's list; Core's table, `ConnectionToolTable`, does again, and says which
  connection, tool, definition, version and switch a name is.
- *Spawn contract 14:* the tools are allowed by name in the policy, never in `--tools`. `init` must list all of Saffron's own tools and
  nothing that was not offered. A connection's tool it lacks is dropped from the turn, and the
  thread says how many of the connection's tools are left out in all, in a second row when some were left out before. That thread is not offered
  the tool again until it is described in another way or Saffron is restarted. The CLI's own schema check is not copied. An agent with a connection and no tools of its own gets the
  bridge. The preflight offers none: a tool the CLI does not take is dropped, not failed, so there is nothing to prove.
- *An input* with a key twice, half a character, or that is not an object is refused before Core is asked.
- *Logs:* counts, bytes, codes and times (events 1310 to 1313, 4027).

**The seam for stream C:** `ThreadEngine.DecideConnectionCallAsync(entry, turn, stepExecutionId, grant, call)`: whose turn it was, the call's id, the `ConnectionTool` (connection,
tool, definition, version), the switch as it counted when the turn began and the exact input. It is the only place that would call `CallAsync`.

**Provisional words:** DQ-289 "Connection notes left out." and the code's sentence; DQ-290 "Connection notes: 2 of its tools aren't offered.";
DQ-291 "The connections file has a problem, so a connection may be missing."; DQ-292 is gone with stream C; DQ-293 "Saffron could not read this request. Nothing was sent."; DQ-294 the row (the warn triangle, the sentence, the time).

**Differs from the brief:** A turn waits up to 10 seconds for a late
server and the thread only says Working meanwhile. A server's descriptions and schemas go to the model's provider with the turn.

## As built: stream C, the decision (2026-12-23)

`ThreadEngine.ConnectionCalls.cs` is the one place that calls `CallAsync`.

**Deciding a call**, in this order:

1. The file is read again. Off, or a grant taken away, refuses (`not_allowed`); so does a file that can't be read (`file_problem`), and a
   connection with another command than the one the tool was offered by (`changed`).
2. An earlier call of the tool in the thread was cut off: it asks, also on Allow.
3. The tool is on Allow and described as when it was first seen so: it goes.
4. The thread allows the tool, described as it was then: it goes.
5. Anything else asks. An input of more than 64 Ki characters as drawn is refused, as nobody could read it on a card.

In a project's workflow every call asks, the card offers only Allow once and Deny, and an answer that says more counts as once.

- *The last check* (`refusal`, just before sending) reads the file again. A call that went on Allow needs Allow still; one that went on the thread's
  allowance needs that allowance and a switch that isn't Off, as its usual switch is Ask; one the user answered on a card needs a switch that isn't Off. All need
  the grant, the same command, and that the thread, turn and step are current and the runtime has had no result for the call.
- *Stored first:* the call, its request and its decision are written before anything else happens, and a row of `thread_connection_call`
  just before the call is sent. If either write fails, nothing is sent.
- *Never twice* (AC-18): that row goes only when the server's answer has reached the agent, or when nothing was sent. If it stays (Stop, a time-out,
  a server that ended, a crash), the row in the thread says the call may have taken effect, and so does the card the tool's next call
  asks with, until the user allows one (owner, 2026-12-23: "Ask me"). This holds from the moment the agent is told, not from the runtime's
  result: a call of the tool that was let through already and waits for its place is not sent, whatever let it through, and a card already
  waiting says so from then on. It is then another card: Allow pressed on the one before is not taken, Deny is. A code from a call that was sent is never told as "nothing was sent", unless the server itself
  answered with an error. A call id is served once in a turn.
- *A changed tool* (AC-10): how a tool on Allow was described when first seen is kept as a digest in Saffron's database (`connection_definition`),
  never in the user's file. When it differs, the card says which changed, the description, what the tool takes, or both,
  shows the server's description as it is now and as the server's words, and what the tool takes (its schema, laid out in lines) unless only the
  description is known to have changed, as the model reads the texts in it too. It has one more button, **Allow from now on** (kept by the owner,
  2026-12-23, "Keep the button"), which accepts the tool as it was when the card was made, for every thread: its description whole up to the 4,096 characters the agent gets, and the schema where it is shown. How many characters and lines there are is always said by the buttons, and three blank lines or more, or over 100 spaces in a row, are named in brackets, there and in the input. A tool that changed again meanwhile asks
  again. Allow once doesn't accept it. The description is on the card only: a card doesn't outlive Saffron, so nothing stores it. With another command, or once taken off Allow, a tool starts again.
- *A thread's allowance* (AC-8) is in the list under Ask before commands with Remove. It ends when the tool or its connection changes or is gone.
- *What the user sees:* the card has the connection, the tool and the whole input, hidden characters as codes. Over 2,000 characters it says how long
  the input is and its lines, by the buttons. The row opens to the input and the server's answer, as text, whole: a line over 2,000 characters goes on in the next. No text from outside gets a hyphen where it wraps. One of over 2,000 lines can't be selected on the card: GTK needs seconds and gigabytes to select it, which it does when Tab reaches it. The agent gets the answer in a fence it can't close.
- *Rows* are made from what Saffron was asked, not from the CLI's copy. A call the bridge refused by itself has a row too.
- *Deleting:* a thread's inputs, answers, allowances and marks go with it. What is kept of a deleted connection goes when Saffron next
  starts with a file that has no problem, not at once: an editor can leave the file empty for a moment while it saves.
- *Logs:* code, sizes and times (1312, 1314). A request's and an allowance's rows in the event log say `connection_tool`, never which.

**After security's review of stream C** (622752d1, REQUIRES CHANGES): the description on the card (M-1); a server's error in the row begins with
"The server says:" (L-1); only tools named with `A-Z a-z 0-9 _ - . /` are offered, the others are counted as left out (L-2). The CLI gives the
model an answer of 30,000 characters whole, of any kind: it cuts past 50,000 characters, and reckons tokens as a quarter of the characters
against a limit of 25,000 (2.1.355, `InstalledCliToolsTests`).

**After the code review and security's second reading** (622752d1, 87db6154): the points above on a cut-off call, the schema, blank lines, hyphens and long
lines. A store that refuses to forget a gone connection's tools no longer keeps Saffron from starting: it logs a code and tries again at the next start.

**Tooltips** (2026-12-23): the Linux head showed every accessible name as a native tooltip once it changed, which covered this card's words. Now only a
button with nothing but an icon does, and whatever sets a tooltip on purpose. `check-slice2b.sh` rests the pointer on the card.

**After the reviews of 8864107b:** what came of a call is known to the thread before its place is another call's, so one that waited is not sent when the
one before it was cut off (security, L-5). Gaps of any horizontal white space, and of the empty Braille pattern, are marked like those of spaces. The line on a
long input says its lines too. A button's accessible description now follows its name: the Linux head's button mapped a change of the name to its label only, so any
button whose name was bound late kept the first, empty or half made. The footer's name is made once, whole, and says "connected", which its mark shows by
colour alone. A text of thousands of lines is drawn whole and is read from end to end with Page Up (`connection-long`).

**Known limits:** a server that says it did something and did not, or the other way round, is believed. A tool that changed its behaviour but not its description is not noticed. If
Saffron dies between a server's answer and the write of it, the tool asks once more than it needs to.

**Provisional words:** DQ-295 the card's line for a tool that asks, and in a project's workflow; DQ-296 its line for a cut-off call and a changed tool;
DQ-297 the sentence before an answer's fence; DQ-298 "Cut off. It may have taken effect."; DQ-299 "The server answered, but the agent didn't get it.";
DQ-300 to DQ-302 what the agent is told of an input too long, a call cut off and a call id used twice; DQ-303 the card's title, names and input;
DQ-304 "Allow this tool in this thread"; DQ-305 "Allow from now on"; DQ-306 the line on a long input; DQ-307 the row's name "Tool", "Input",
"Result" and "Cut here. There was more."; DQ-308 "The server describes it as:" and the lines about that description; DQ-309 "The server says:"
before a server's own error in the row; DQ-308 also "What the tool takes, as the server gives it:", "[3 blank lines]" and "[101 spaces]"; DQ-310 the connection's and
the tool's names in the lines on a long input and on the server's text; DQ-311 what the agent is told of a call not sent as another was cut off; DQ-312 "connected" in the footer's accessible name. No frame shows any of it; the guards `ConnectionApproval` and `ConnectionApprovalMinimum` hold the build's own boxes.

**Question for the designer, DQ-313:** a text of over 2,000 lines on the card can't be selected, as GTK takes seconds and gigabytes to select it. Should such a
text have a Copy button?

**Tried with a real server, 2026-12-23:** `semgrep mcp` 1.164.0 behind the built `McpConnectionServers`, from a throwaway program, with an empty home folder and no
Semgrep login. Ready in 1.1 s; its seven tools were all offered and all pass the schema rules; `semgrep_scan` of a made-up file answered in 0.7 s with findings; a
wrong input came back as the tool's error; nothing was left running after the close. No model, card or window was part of it.

**Not proven:** a real model using a connection. The live scenarios S6a-1 to S6a-3 (`PHASES=connections`) wait for the owner's login.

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

R-092 (a server runs as the user): accepted by the owner, 2026-12-23. R-093 (a server's text can steer an agent): accepted by the owner, 2026-12-23
("Accept"), with the advice to keep tools that write files, run commands or send things on Ask me. The card says so of Allow this tool in
this thread; **6b's screen has to say it beside the switches**.
