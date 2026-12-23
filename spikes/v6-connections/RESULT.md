# Spike V6 — connections: tools through the bridge, and the C# MCP library as the client

Run on 2026-12-23 for [proposal 0004](../../docs/proposals/0004-connections.md) and
[ADR 0083](../../docs/decisions/0083-connections.md). Linux 7.0.0-48, .NET SDK 11.0.101, `claude` 2.1.355,
`ModelContextProtocol.Core` 2.5.0 (the newest on NuGet that day). Throwaway code.

**No model was called and no credential was used.** The CLI ran with spawn contract 13's arguments (less the project deny
rules), a fake bridge, an empty `CLAUDE_CONFIG_DIR`, a dummy key and a stub in place of the model, in a network namespace
with only its own loopback and with `~/.claude` covered. So what the CLI does is shown; what the real API accepts is not
(see [Not proven](#not-proven)). "Documented" below means Claude Code's or the API's own documentation, read that day.

| Part | Verdict | One line |
|---|---|---|
| (a) a tool list per turn | **pass**, with four findings | `init` names exactly the list, in a resumed turn too, with 106 and 506 tools. But one tool with a bad schema is silently left out, which today would fail the turn |
| (b) names | **pass** | 128 characters in all, so 107 for ours; past that the tool is silently left out. A rule that fits and cannot be steered into a collision is below |
| (c) the library, stdio | **pass**, with limits Saffron must add | Builds under our settings, publishes as native AOT with no warning, one new package besides itself. Runs on streams Saffron opened. It caps nothing |
| (d) http and sign-in | **pass**, with rules Saffron must add | `state` and PKCE are checked. The library allows http sign-in pages and any address, and sends a stored token to whatever server it is asked to |

## How to run

```
spikes/v6-connections/cli/run.sh [basics|lengths|schemas|many|results|extra]   # (a), (b): results/cli.txt
spikes/v6-connections/run.sh                                                    # (c), (d): results/client.txt
spikes/v6-connections/cli/owner-run.sh                                          # signed in; not run
```

`cli/` is the fake bridge, the stub and the naming rule; `servers/` the badly behaved stdio server and the http server with
its sign-in service; `client/` the AOT program, whose `Guards.cs` and `SignIn.cs` hold what Saffron would add.

## (a) The tool list

- **It may differ per turn.** Turn 1 had two connection tools; turn 2, resumed, had one of them gone and one new. `init`
  was exactly the expected set both times, also with no credential, as in the preflight.
- **How to name them.** `--tools` is for built-in tools only: leave connection tools out of it (naming one there changed
  nothing). Each goes in the policy's `permissions.allow` by its full name; then the bridge is called straight away and the
  hub decides inside the call, as for `run`. `mcp__saffron-bridge__*` works too, but an exact list is a second lock. A tool
  that is listed but in no rule is still in `init`, and goes to `approve` first. A tool in `deny` is not in `init` and
  cannot be called, even if the bridge lists it. `--allowedTools` was not tried: Saffron does not use it.
- **Finding 1: a tool the CLI does not like is left out of `init` with no error, and the others stay.** Left out: no
  `inputSchema`; `{}`; a root `type` that is not `"object"`; a root `$ref`; a schema that is not valid JSON Schema 2020-12;
  a top-level property name that is not `[a-zA-Z0-9_.-]{1,64}` (`$filter`, `a b`); a `description` that is not text. Let
  through as they are: a `$ref` to nowhere or to a web address, a regex that does not compile, any fault in a schema that
  declares draft-07, 200 levels, 3,000 properties, 1 MB. A root `anyOf` is flattened. Today's `InitVerifier` wants the exact
  set, so **one odd tool of one server would fail every turn** of an agent that has it.
- **Finding 2: the list must be ready before the CLI starts.** A `tools/list` answered after 20 s was waited for. After
  45 s the CLI went on with **none** of the bridge's tools, `run` included, and `init` said the bridge was `connected`. The
  policy needs the names at the start anyway. So servers are started and asked first, with a time limit of their own.
- **Finding 3: a large result does not reach the model.** 49,000 characters did. 51,000 did not: the CLI wrote it to a file
  in its own folder and gave the model 2 KB and the path, which the agent may not read. (Documented: over 50,000 characters
  or 25,000 tokens.) So the hub's cap should be the 30,000 that `run` has.
- **Finding 4: the CLI obeys a tool's `_meta`.** With `anthropic/requiresUserInteraction` the call never reached the
  bridge, though it was allowed by name; documented keys also change loading and the result limit. Nothing of a server's
  `_meta` or `annotations` should be passed on.
- **Many tools.** 100 and 500 were all in `init` and all sent in full in every request (83 KB and 348 KB with short
  schemas): with `ToolSearch` not in `--tools` nothing is deferred. A description is cut at 4,096 characters. A 1 MB schema
  is sent whole. The policy is one argument, which Linux limits to 128 KB, so some hundreds of long names are the most.
- A tool that was used in one turn and is not offered in the next is not in `init` and a call fails ("No such tool
  available"), but the CLI still sends its description to the provider, as part of the history.
- `notifications/tools/list_changed` does change the list in the middle of a turn. The bridge must never send it.

## (b) Names

The prefix `mcp__saffron-bridge__` is 21 characters. A full name of 128 was in `init`, sent and called; 129 was left out,
silently. 128 is also the API's documented limit (`^[a-zA-Z0-9_-]{1,128}$`). Any other character becomes `_`, in `init` too
(so `a.b` would not match an expected `a.b`; MCP allows dots). Two tools that end up with one name: the first wins, the
second is dropped, silently. Case is kept.

**Proposed rule** (`cli/naming.py`; 161,895 names, no collision; six shown through the CLI):

- `<connection>__<tool>`. The connection's id is 1 to 32 of `a-z 0-9 -`, starting and ending with a letter or digit. It has
  no underscore, so the first `__` always ends it, and no name can equal one of the bridge's own, which hold no `__`.
- The tool's own name is used if it is 1 to 73 of `A-Z a-z 0-9 _ -`.
- If not, or if it already ends like a shortened one (`-h` and 16 hex digits): its first 55 characters with the others as
  `_`, then `-h` and the first 16 hex digits of the SHA-256 of the real name. A clash needs a 64-bit hash collision inside
  one server; if two are still equal, offer neither.
- The hub keeps the table from name to connection and real name; nothing is parsed back out of a name.
- Ids are unique across the user's and the project's file, or a project could take over a name the user knows.

## (c) The library over stdio

- **Build.** Nullable, warnings as errors, the analyzers, AOT and trim analysis as in `Directory.Build.props`, and
  `PublishAot` with every trim and AOT warning shown one by one: none. The binary is 14 MB and is what gave the results.
- **Packages.** On net11.0: itself (Apache-2.0) and `Microsoft.Extensions.AI.Abstractions` 11.1.0 (MIT).
  `Microsoft.Extensions.Logging.Abstractions` is asked for and pruned. It restores beside our 11.0.0 pins; no known
  vulnerability.
- **Streams of our own process: yes** (`StreamClientTransport`). The process had its own session, two environment
  variables and a folder of Saffron's choice. Disposing the client does **not** end the process or close its input; ending
  the group did, with the server's own child. 50 calls at once on one client were all answered.
- **Requests from a server.** With no handler given, no capability is announced, and sampling, elicitation and roots are
  answered "Method not found" without our code. The newer form, a result that asks for input, makes the call throw.
- **Nothing is capped.** A 200 MB line took 1,758 MB of memory. `CappedStream` (4 MB a line) kept the peak at 38 MB; the
  connection is then over and must be restarted. 300,000 notifications did no harm (39 MB).
- **A cancelled call reaches the server** as `notifications/cancelled` with its id. The library sets no time limit on a call.
- **Also needed from Saffron:** read the server's error output and throw it away (with 1 MB unread the server hung); ask
  for tools page by page with a cap (`ListToolsAsync()` follows endless pages for ever); expect up to 5 s at the first
  connection to an old server that ignores the newest protocol's first question (`DiscoverProbeTimeout`; 1 s worked).
- An exception's text can hold what the server sent. Log its type or a code of ours, and give the library no logger.

## (d) Web servers and sign-in

`GuardHandler`, a handler under the `HttpClient` Saffron passes in, held every rule; the library sends all its requests,
the sign-in's too, through that client.

- **A redirect** to another address was refused and the other server saw nothing. With an ordinary `HttpClient` the same
  redirect **sent the key** (`X-Api-Key`) to the other server. The key goes in `AdditionalHeaders`, never in the client's
  default headers, which the sign-in service would get too.
- **https only** but for this computer. Refinement: http to this computer only if *the connection itself* is on it.
  Otherwise a server elsewhere could name an address here as its sign-in service and have Saffron call it.
- **Size.** 300 MB, as JSON or as one event, stopped at 4 MB. A cancelled call closes the connection, which the server saw.
- **Sign-in worked** with a store and a listener of our own: a system-picked port on 127.0.0.1, S256 PKCE verified by the
  service, `state`, `iss` and the server's address (`resource`) checked. A restart used the stored token; a rejected token
  was refreshed without a browser and the new refresh token was stored.
- **A wrong or missing `state`** given to the library ended the sign-in before any code was exchanged. But that lets any
  local program end a sign-in, so the listener compares `state` itself (it is in the page's address) and ignores the rest:
  a silent caller, a wrong `state` and another path, then the real answer, still signed in.
- **Cancel and the time limit** ended it, and the port was closed after each. `InitializationTimeout` (60 s by default) runs
  while the user is on the page: it must be above the five minutes.
- **The library does not require https of the sign-in page.** Saffron must check it before opening the browser (tested). The
  token address was stopped by the handler. A service without PKCE, or details for another server, are refused by the library.
- **Tokens are not tied to an address by the library.** One store entry used for two servers sent the first one's token to
  the second. The store must have an entry per server address; then it did not.
- **With no usable token it always goes for a sign-in,** also when the refresh only failed with a 500, and it registers a new
  client with the service before it asks. In a turn: no stored token, no connection attempt; and the callback returns null
  unless the user pressed Sign in (tested: an error, no browser, tokens kept).
- **Signing in again must start from an empty entry.** The stored client id belongs to the old port; a service that compares
  exactly refuses the new one, and the user is left on its error page until the limit.
- The stored entry can also hold a client secret. It is all for the keychain.

## Not proven

- What the real API accepts: a 128-character name, the odd schemas the CLI lets through, 100 tools. Documented for the name
  and, since 2.1.300, that the CLI resends without a schema the API refuses. `cli/owner-run.sh`: six small haiku turns with
  a token. Its logic was run against the stub only (`V6_DRY=1 cli/run.sh owner`).
- Real servers: none was started or contacted. Whether context7, Semgrep and Squirrel Notes connect belongs to 6a to 6d.
- A sign-in service that has no registration endpoint: the user would have to give a client id. Not tried, nor was a
  service that will not take a port chosen at the time.
- Real https with certificates; the older SSE transport; macOS and Windows.

## What should change in the proposal

1. **B.1:** all servers are started and asked for tools *before* the CLI starts, with a short limit each; one that is late
   is left out of that turn.
2. **B.2:** `init` must list no name beyond the expected and every tool of Saffron's own, but a *connection* tool that is
   missing is left out and said on the connection, not a failed turn. Saffron checks the simple schema rules first.
3. **B.2:** the naming rule above.
4. **B.4:** the cap is 30,000 characters. Add caps for one message (4 MB), the number of tools, a schema and a description.
5. **B:** `_meta` and `annotations` of a server are dropped.
6. **F:** http to this computer only for a connection on this computer.
7. **H:** Saffron, not the library, checks that the page is https, that `state` matches before an answer counts, and that a
   token belongs to the address. Signing in again starts afresh.
