# 0042 — Slice 6c: web servers, and Import a config

**Date:** 2026-12-25
**Status:** Built (2026-12-25), its three streams on one branch, `slice-6c-b`. The infosec review of the engine: APPROVED WITH COMMENTS; of import's engine: approved at `f7580740`, and its last four forms at `c55f0b76`; of 6c as a whole, at `1bc3acd9`: REQUIRES CHANGES on one point, F-1 (a key followed the user's own change of address), fixed; at `8e281e61`: APPROVED. The code review of 6c as a whole at `8e281e61`: BLOCK, on two small Majors (the keyboard was lost after Show the rest, and one clause of AC-38 had no test); both and its Minors are fixed or recorded here; at `febefd13`: PASS WITH COMMENTS. The proof with context7 is still the owner's. The owner accepted R-097, for their own servers and for a project's, and import as designed, and confirmed PIA 0007's rows for 6c (Gareth Hughes, 2026-12-25, "Yea to all").
**Decision:** [ADR 0083](../decisions/0083-connections.md), points 1 to 9 · **Proposal:** [0004](../proposals/0004-connections.md), sections F and G
**Privacy:** PIA [0007](../privacy/0007-connections.md), whose review falls due with this part · **Frame:** `docs/design/Connections.dc.html`
**Builds on:** features 0039 (6a, the engine) and 0040 (6b, the page and a project's file); spike V6, part (d)

## Summary

A connection can be a web server: an https address, and the key it wants, kept in the keychain. Import a config reads the servers out of another
tool's settings file that the user picks, and adds those they choose.

**It ends when** context7 is imported from a file and an agent uses it. That is the exit of proposal 0001 for slice 6. Sign-in through the browser is 6d.

## Scope

**In:** `url:` and `headers:` in `connections.yml`, the user's and a project's; the network rules; the page's choice of stdio or http; import.
**Out:** browser sign-in (6d): a server that wants it says so and isn't usable yet. The older SSE transport. Services (slice 10). Export.

## Acceptance criteria

**The file**
- **AC-1** A connection has either `command:` or `url:`, never both. With `url:` it may have `headers:`, a list of names only, and `tools:` and `agents:`
  as before. `args:`, `env:` and `project_folders:` beside `url:` are a mistake that the page names with its line. A file with only commands reads as today.
- **AC-2** One canonical address is shown, digested, stored and contacted: the same string. It is absolute and https; http only when the host is `localhost`, in `127.0.0.0/8` or `::1`. Refused, each with
  a sentence that never repeats the address: a user name or password in it, a fragment, a control or hidden character, more than 2,048 characters, an IPv4 address in an odd form, `0.0.0.0`, an
  IPv4 address inside IPv6, a trailing dot, and a query with a name that, percent-decoded, looks like it holds a key: one of its words, split where no letter or digit is and where lower case meets upper, is
  `key`, `apikey`, `token`, `secret`, `password`, `passwd`, `passphrase`, `pass`, `pwd`, `credential`, `credentials`, `auth`, `authorization`, `bearer`, `jwt`, `sig`, `signature`, `session`, `sessionid` or `sid`; or the name
  without its separators has `apikey`, `accesskey`, `token`, `secret`, `password` or `credential` in it; or it is `code`, alone or beside `auth`. So `design`, `author`, `monkey` and `language_code` pass. A secret belongs in a header, in
  the keychain. This is a help and not a wall. Beside the field the page says that a key inside the path isn't recognised.
- **AC-3** A header's name is a token of HTTP, at most 64 characters, compared without case, once each, at most 16. Refused: `Host`, `Content-*`, `Accept*`, `Connection`, `Keep-Alive`, `Transfer-Encoding`, `TE`,
  `Upgrade`, `Trailer`, `Expect`, `Via`, `Range`, `If-*`, `Cookie`, `Set-Cookie`, `Origin`, `Referer`, `User-Agent`, `Proxy-*`, `Sec-*`, `Alt-Svc`, `Forwarded`, `X-Forwarded-*`, `X-Real-IP`,
  `X-HTTP-Method-Override`, `X-Original-URL`, `X-Rewrite-URL`, `traceparent`, `tracestate`, `baggage`, `Mcp-*`, `Last-Event-ID`.

**The network**
- **AC-4** Every request goes through one handler that Saffron makes for each connection and never shares. It allows the connection's exact address only, with POST and DELETE only; anything else fails before a connection is
  opened. No redirect is followed, to the same host either. No cookies, default credentials, pre-authentication, trace headers, HTTP/3 or Alt-Svc; response headers are capped. Certificates are checked by the system's
  rules, with no way round, and nothing is fetched for the check: a certificate can name any place for an issuer it lacks. No other `HttpClient` is made in `Saffron.Mcp`, held by a test.
- **AC-5** The last handler adds the headers' values, to its own copy of the request, after AC-4's check: the library never holds one. A value is printable ASCII with no line break and a length cap, checked when it is
  saved and when it is sent. No exception's text is logged or shown, only codes. A canary key is looked for in the logs, the database, errors and the thread.
- **AC-6** The name is resolved once, in the connect step; every address it gives is checked, and the one checked is connected to. A project's address may lead to no loopback, private, link-local, CGNAT, unique-local,
  multicast or unspecified address, nor to an IPv4 form of one in IPv6. The user's own may lead to a private, CGNAT or unique-local one, for company networks and VPNs, but to none of the others. An address typed as an IP follows
  the same rules, but for the loopback AC-2 allows. If any address a name gives is refused, there is no connection. `localhost` is 127.0.0.1 or ::1 and is never looked up.
- **AC-7** The user's proxy settings count for https. AC-6's check is of the site's address, never the proxy's; with a proxy, an address typed as an IP is still checked, by its text, before anything is sent. A connection to this computer uses no proxy.
- **AC-8** 6a's limits hold: 4 MB a message, as JSON or as an event, counted after unpacking; its times, calls at once, tools and pages. One answer also has a cap on all its bytes and events, so that small events can't go on
  for ever. A connect takes at most 10 s. The session's id has a length cap, is kept in memory only and is never logged.
- **AC-9** One approved call leaves Saffron as at most one `tools/call` message, for both kinds of server. A result that asks for more input ends the call with a code and counts as one with no answer, as the server may have begun. A 401 or 403 is an answer (AC-12). A 400 that holds the protocol's own error is an answer too. Once a request was sent, a cut stream, a time limit,
  any 3xx, any other 4xx and a 5xx is a call with no answer, so the tool's next call asks; a 429 says so in a sentence of its own. A redirect also ends the connection (AC-4). Only a failure before anything was sent is "not sent". A counting server proves it for a result that asks for input, with and without a state; a connection closed
  before the answer, and in the middle of an event that had an id; a reused connection that had closed; a 404 with a session id; a 429; a 3xx; a 400 with and without the protocol's error; and a 5xx.
- **AC-10** Only streamable http, over a transport of Saffron's own, as for local servers; the library is the client for the protocol and never makes a request itself. No trying of SSE, no standalone GET stream, no reconnecting or
  resuming, no sign-in, no session taken over; the library is given no header, no session's id, a neutral name in place of the address, and no logger. Before the listing, connecting takes one POST with the newest version, and three
  with the older handshake, which follows when the newest question is refused. Each is proven against a scripted server, not taken from the library's documents.
- **AC-11** The server learns the key, what is sent to it, the tool's name, the user's IP address, the time, and the name Saffron. The protocol's version field holds a fixed word that isn't Saffron's version. No system or machine name, project, thread or user name is sent by Saffron itself. No
  input ever goes into a header, whatever a tool's schema asks, held by a test. `Mcp-Method` and `Mcp-Name` are sent only with a version of the protocol that asks for them (2026-07-28 on); a site's or a proxy's logs can then have the tool's name.
- **AC-12** 401 and 403 have codes of their own: wants a key, wants a browser sign-in (when the answer says so), or refused the key. Nothing in such an answer is followed or fetched in this part.

**When it is contacted**
- **AC-13** As for a process: when an offer needs it or the user presses Connect, never by opening the page, by starting Saffron, or in the background. The end of Saffron, Remove and a
  changed address close the session, within the times 6a has. A connection with a header whose value is missing is not contacted.
- **AC-14** Off, Ask me and Allow, grants, changed tools, the card with the whole input, a project's workflow that always asks: all as for a local server, held by the same tests run over both kinds.

**Keys and the address**
- **AC-15** A value belongs to what it was entered for. The digest of how a connection is run takes its kind, the whole address and the headers' names, in a form that can never equal a command's. Each kept value records its kind and, for
  a web server, its whole address, as the page has to show the old one; those kept before this part count as a command's. The engine, not the page, refuses to read, follow or use again a value for another kind or place. A command's digest stays exactly as it is today, held by a test on a fixed one. If only the path or query of the user's
  own changes, the page shows the old and the new address whole before "Use the kept values". In a project's file no kept value is offered after any change of the address.
- **AC-16** For `Authorization`, the value is trimmed; a pasted `Authorization:` line and a `Bearer` already there are recognised; one with no space in it is kept as `Bearer` and the value. The page says which form will be sent, without the value.
- **AC-17** A connection over http has no `headers:`, in any file. The message says that a local program that needs a key can be added as a command. Beside an http address the page says that whatever listens on that port gets the calls.

**A project's file**
- **AC-18** `url:` in a repository's file is part of the accepted content. Until the user accepts it no address in it is contacted or looked up. The question shows the whole address, its host apart in ASCII and in its readable form;
  after a change the old and the new one, and that a command became an address when it did. Addresses and headers' names count in its limit on length, and letters outside ASCII in them are listed.
- **AC-19** The question says that what an agent sends goes to that site and stays there by its owner's rules, that the project's author chose it, that an agent working in the project can propose another, and that a tool on Allow sends without
  showing. For an address on this computer it has AC-17's sentence too.
- **AC-20** Any change to the accepted file ends the session before anything more is sent, the closing DELETE included. Stop using this file and removing the project do the same. The file is looked at again before the first contact, and the acceptance before each call.

**The page**
- **AC-21** Add has the frame's choice of stdio and http. With http: id, address, and a key with its header's name, `Authorization` unless changed; more headers can be added. A pasted address with a refused part says which part.
  Nothing typed for one kind is lost by looking at the other.
- **AC-22** For a web server the words are Connect, Reconnect, Connected and Not connected. Beside the key the page says where it goes, and that a server can repeat it in an answer (ADR 0083, amendment 4), and that the site sees the user's IP address and when Saffron connects. The rest is 6b's.
- **AC-23** Changing a connection from one kind to the other is not offered: Remove and Add. One changed by hand in the file starts with no value (AC-15).

**Import**
- **AC-24** Import a config opens the system's file picker. Saffron names, looks for and suggests no file. It reads a regular file once, at most 1 MB of JSON, comments and trailing commas allowed, no deep nesting and no key twice, and changes
  nothing in it. A mistake is told by its line, never by its text.
- **AC-25** It takes `mcpServers` or `servers` at the top; the reader drops all else at once, what is under a project's name included. When the file is in a project, a worktree or a Scratchpad, or reached through a link into one, the list
  says first that an agent could have written it.
- **AC-26** It lists each server with its id, the whole command with every argument, or the whole address, hidden characters made visible, and the name of each value, saying that the value comes from the file and isn't shown. None is ticked. One that
  can't be used says why and can't be ticked: SSE, what AC-2, AC-3 or AC-17 refuses, `${…}` in a command, argument or address, a command 6a refuses, a value's name 6b refuses. A part that AC-2 or AC-28 takes for a key is replaced by a mark that says something is hidden: the user can show it in a usable row, and never in a refused address.
- **AC-27** Every value in `env` and `headers` goes to the keychain, whatever its name. For one that is, or has, `${NAME}` Saffron does not read its own environment: the connection is added and says Needs a value.
- **AC-28** A key in an argument is looked for with the Add form's own rules (issue #86), and as `--api-key X`, `--token=X`, `Authorization:` or `Bearer`, a password in an address, and the known shapes of keys. Import looks further than the Add form:
  `"name": "value"` in JSON, its quotes with backslashes too, and there also a number, a list, a set and a name without quotes; `name=value` at the start of an argument or after white space, a quote, `;`, `,` or `=`, with `.` and `-` allowed in the name; `--user me:X`, `-u me:X` and `me:X@host`; the argument after a `bearer` that ends one; and
  in an address any part of the path of 20 or more characters that mixes letters and digits. What is found is hidden as far as the value goes: in an argument that begins with the name and `=` all after the `=` is hidden, in a line for a shell up to the next space when the word is plain or plainly quoted and otherwise to the end of the argument, in an address up to the next `&`, and in a refused address to its end. A name that ends in `-file`, `-env`, `-name` or `-limit` is no
  key's unless its value has the known shape of one, and a plain number of at most 7 digits after a name that ends in `tokens` or `limit` is no key. A key inside a name is not drawn either. Where the Add form can move it to the keychain, that is
  offered first. "Add it as it is" is for one server at a time, off at first, and says that the key will be in plain text in the connections file and can be read by other programs and other accounts on this computer while the server runs. The page says that Saffron can't recognise every key.
- **AC-29** One exact shape is offered as a web server instead: command `npx`, perhaps `-y`, the package `mcp-remote` with nothing, one exact version or one tag after `@`, one address that AC-2 takes, and only `--header "Name: value"` options, split at
  the first colon. Anything else in it, a refused or repeated name, or an alias, git, file or web form of the package, and there is no offer. `${NAME}` is filled only from the same entry's `env`. The row shows both forms, and the command is kept unless the user chooses the other. When the command itself can't be used, for `${NAME}` or another reason of AC-26, the row says so and can be ticked only in its web form, which the user chooses first. An imported value is sent as the file has it: AC-16's `Bearer` is for typed ones.
- **AC-30** An id that isn't allowed is made into one, and one that is taken gets a number; both can be changed before adding. An existing connection is never changed. Past the 64 a file may have, the list says so before anything is written.
- **AC-31** Switches, "always allow" lists, working folders and unknown keys of the other tool don't count, and the row says what was left out. An imported connection has no agent, all its tools on Ask me, and is not started or contacted; what was left of an
  earlier connection of that id is cleared as Add does.
- **AC-32** Adding is one write of the file, under 6b's rules (AC-9 to AC-11 there), then the values. Values left from an earlier connection of that id are deleted before the file is written; if that fails, nothing is added. If a value can't be kept, the connection stays and says Needs a value. What was read is dropped when the list closes.

**Import on the page: infosec's conditions on `4e5e0a2e` (2026-12-25), for stream B, each with a test; AC-47 came later the same day**
- **AC-35** That an agent could have written the file (`AgentsCanWrite`) is said first, before any row.
- **AC-36** The command with each argument apart, or the whole address, is there in full; nothing is cut without saying so (`MoreLeftOut` and `MoreValues` too). A mark is a control of its own, so that text in the file can't imitate one. All of the file's text is plain text, never Markdown or a link.
- **AC-37** The web form shows the host apart from the address, `ReadableHost`, the sentence for this computer, and each header's name with the names it is filled from (`FilledFrom`). The form as written stays chosen unless the user changes it or it is refused.
- **AC-38** Move to keychain is offered first. "Add it as it is" is for one row, off at first, never for all, with AC-28's words. It goes off again when the form or the moves change.
- **AC-39** The sentence that Saffron can't recognise every key is always shown, also when no row has a mark.
- **AC-40** `Show` is asked only on a press. What it gives is not in a screen reader's name before that, is never logged, and is dropped when the list closes.
- **AC-41** `Close` is called on every way out: Cancel, Escape, leaving the page, picking another file, and a reading that ends after the page has gone. Leaving also cancels a reading that still runs.
- **AC-42** After `FileChanged` the group is shown again and the user presses again; nothing is tried again by itself with the new version.
- **AC-43** No row is ticked at first, `Room` is told before adding, a refused row can't be ticked, and 256 rows with long arguments stay usable. Known limit: with every line of 256 servers of 60 arguments each drawn, which takes 31 presses of Show more, the app holds 3.3 GB and the window stands still for up to 0.9 s (measured by the reviewer). What is drawn is let go when the list closes.
- **AC-44** After adding, `NeedsValues`, `Keychain` and `IsDatabaseStopped` are shown, each with its own words; Missing and Unusable have different words. `LeftOut` is on its row.
- **AC-45** The path comes only from the system's picker. Saffron suggests none.
- **AC-46** For an imported web server too, the question before Saffron contacts it compares and shows the address (infosec's M-2 on stream A).
- **AC-47** A row whose command fetches a package says so, as the question about a project's file does (AC-19 of feature 0040): which package and whether its version is fixed, or that Saffron can't tell what is fetched, and that it can change later without Saffron asking (`ImportForm.Code`; the owner's answer on R-095, 2026-12-25). Infosec added two things the same day:
  a row also says when the command holds code itself (`HasCode`, such as `bash -c …`); and "fixed" must not read as safe: it means only that the command names one exact version, and the row says in that case too that what it fetches can change later.

**Everywhere**
- **AC-33** The page meets 6b's criteria on keyboard, screen reader, themes and smallest window.
- **AC-34** The inventory, PIA 0007, R-092, R-093, R-095, R-097 and the changelog are brought up to date before the merge.

## Decided here

- **D-1** `headers:` has names and the keychain the values, as `env:` does.
- **D-2** A redirect to the same host is refused too: simpler to hold, and the user can enter the address it leads to.
- **D-3** Keys in a query are refused, though a few servers want them there: the file isn't the place for a secret, and an address is written to a server's logs.
- **D-4** Import takes the two shapes above, which most tools write, and no TOML.
- **D-5** `mcp-remote` is a local program whose only work is to reach a web server. As a web server the key leaves the command line, where other programs can read it.
- **D-6** No key over http, on this computer either (AC-17). A program that takes the port while the server is down, a command run with the network allowed included, would be sent it with nothing to see. Allowing it would be a security exception for the owner.

## Known limits

- Servers that take their key in the address, that redirect, or that speak only SSE can't be used. A project can't name a server inside the user's private network; the user can add it themselves.
- With a proxy, the proxy resolves the name, so AC-6 can't be checked.
- A server that insists on inputs being copied into headers may refuse the call (AC-11).
- Saffron can't tell who runs a site, or that it changed hands.
- When Saffron crashes, a session isn't closed at the server; the server ends it by its own rules.
- When a project's file changes while a request is on its way, the request is cut off, but what has left can't be taken back.
- A site that closed a kept connection just as a call was sent on it counts as one that didn't answer, so the next call of that tool asks, though the call may not have arrived.
- A site that wants a browser sign-in and doesn't say so looks like one that wants a key.
- Saffron asks for no packed answers, and refuses one that comes packed. It speaks HTTP/1.1 only.
- Whether a query holds a key is told by its name alone (AC-2).
- A start that fails after the older handshake, and a session ended for what the server sent (an answer too large, for one), closes no session at the server; the server ends it by its own rules.
- A site that leaves its intermediate certificate out of the handshake is refused, though a browser may open it: Saffron doesn't fetch the missing one (AC-4).
- A device in the user's network, or this computer, can have a public IPv6 address. AC-6 can't tell it from any other, so a project's name can lead to one.

## Where it goes

- `Saffron.Core/Connections`: the definition of either kind, its file, rules for addresses and headers, import's reader. No network.
- `Saffron.Mcp`: the http client and its handler, the only place either is made; `ConnectionPlacementTests` holds it. `IConnectionServers` stays as it is: callers don't know the kind.
- `Saffron.UI`: the form, the words, the import list. The picker is the platform's, behind the interface Add a file uses.

## Streams

| Stream | What | After |
|---|---|---|
| A | The file, the address and header rules, the client, both kinds behind `IConnectionServers`, a project's file, the engine side of the page | infosec on this design |
| B | The page: the form, the words, the question about a project's address | A |
| C | Import: the reader and its rules in Core first (beside A), then the list on the page | A for the rules it shares; B for the page |

Tests run against a server in the test process, on 127.0.0.1, with http and with https and a certificate of the test's own. The handler takes its name lookup, its dialling and extra trusted roots through an internal constructor only tests can reach; what the app composes passes none of them, held by a test. Another test, with the app's own
settings, shows that a certificate the system doesn't trust is refused. No test contacts a real server. The proof with context7 is the owner's, live.

## As built, stream A

- **Rules** (`Saffron.Core/Connections` and `Saffron.Contracts/Connections`, for import to share): `WebAddress` reads an address into the one canonical text or a fault with a sentence; `WebPlaces` says where one may lead; `ConnectionHeaderNames`
  and `HeaderValue` hold AC-3, AC-5 and AC-16. Refused beside AC-3's names: `Allow`, `Expires`, `Last-Modified`, `X-HTTP-Method` and `X-Method-Override`.
- **The transport** (`WebTransport`): one message is one POST and its answer is that POST's. `EventReader` reads events by the standard, with its limits. `RequestLedger`, which both transports share, lets a call leave once; an answer that comes
  before its request was written is passed over. A body can be written once (`OnceContent`), whatever .NET does with a kept connection.
- **The way out** (`WebGate`): one for each connection; the exact address, POST and DELETE; the keys are added there to a copy of the request. A proxy is decided once; socks4 is not used, as the name would be looked up here, unchecked.
- **Limits:** 16 MB and 12,000 events for one answer, 32 KB of headers, 512 characters for a session's id, 10 s to connect, 15 s that an unused connection is kept.
- **The older handshake:** any refusal of the newest question but a redirect, 401, 403 or 429 is taken for a server that knows only the older one, not just 400 and 404.
- **Nothing was sent** is said only when nothing of the message had left; such a call isn't one that may have taken effect. 401 and 403 are answers, and a listing that fails for any reason of the web ends the session when no call is running, so the next offer starts anew.
- **Values:** the record of a value is written for no place first and for its own place after the keychain has it, so a save that is cut short can give neither the older value to the new address nor the new one to the old, for another path of the same site too.
- A project's file may name this computer openly, as AC-2 and AC-19 have it; ADR 0083, amendment 6, point 2 now says so, decided by the owner.
- **AC-20, each message:** for a project's connection the accepted file is looked at before every message: a reply to the server, a cancel, a listing's next page and the closing DELETE too. A call is asked about by its caller just before.
- **The newest version of the protocol (2026-07-28)** forbids a client to reply over http and has no cancel notice there: closing the call's connection is the cancel. So only requests are sent with it, and what such a server asks is passed over. Older versions still get both.
- **A name with several addresses:** all are checked first; the next is tried beside one that has said nothing for 250 ms, and at once after one that refuses. The first connection is used and any other closed; the 10 s are for all of them together.
- **The certificate check** sets .NET's policy always, with no download and no check for revocation (.NET's default); tests add their roots to it.

## As built, stream C, the engine side

- **Where:** `IConnectionImport` in Contracts (read, show, add, close); in `Saffron.Core/Connections` `ImportFile` (the reader), `ImportKeys` (what looks like a key), `ImportRows` (the list) and `ConnectionImportService`. The fakes have a list with one row
  of each kind (`Fixtures.Import.cs`). No page yet, so nothing of it can be reached in the app.
- **The file** is read where its links lead, as a settings file is often a link itself; the agents' folders are looked for on the whole way there, before and after the reading. At most 1 MB, 64 levels and 256 servers. A key that is there twice refuses the file also
  in a part that is passed over. With both `mcpServers` and `servers`, both count.
- **Values:** a number, `true` or `false` is kept as it is written. One that is empty, or has `${` anywhere in it, is missing; one the keychain or a header can't take is said to be unusable. Either way the connection is added and needs a value.
- **What the page never gets** is a value of `env` or `headers`. What a mark hides it gets from `Show`, on a press, and for a form that can be used only.
- **Keys** are looked for beside AC-28's shapes also in a line for a shell inside one argument, in the program's name, by the name in an address's query, and as a header's line with a key's name. In such a line a mark ends with a plain word, quotes included; with a backslash, a quote in it, a bracket, a brace or a backtick it goes on to the end, as only a shell can say where that word ends. What a mark hides can be more than the key, so the user can press to see it all. In JSON `true`, `false` and `null` are no keys. An argument with a setting further on in it is hidden whole. More is marked than is a key,
  such as the value of `--max-tokens`: the user then says that it is added as it is. A known shape in the path of an address that can be used is marked and asked about in the same way.
- **What is still drawn of a key**: the value of a name in `-file`, `-env`, `-name` or `-limit` that has no known shape; a key as the word after an unknown option or alone, with no known shape; one of at most 7 digits after a name in `tokens` or `limit`;
  what follows a space after a `Bearer` in the middle of an argument; a password with a `/` in it before an `@` where there is no scheme; a password of digits alone after a host in a refused address, which reads as a port;
  and, in a line for a shell, a password with a space in it, unless the address begins right after a quote and that quote next appears at its end: all of it when its first word is digits,
  and what follows the space when its first word has an `@`.
- **In a refused address** all after a `#` is hidden too, all after a key's name with no `=`, or with white space before it or in its place, and all after a host's colon when that is no port and no `${NAME}`.
- **What a command runs** (`ImportForm.Code`) comes from the same rules as for a project's file, with `…` for a key in a package's name.
- **A key can move** only where the Add form moves one, and not when its name is refused, is there already, or is there twice.
- **Known shapes** were checked in the makers' documents for Firecrawl, Tavily, Supabase, Shopify, Grafana, DigitalOcean, age, Replicate (`r8_`) and Notion. Those of Groq, Figma, SendGrid, Atlassian, xAI, Perplexity, PostHog and Sentry are from memory.
- **Names** (of a server, a value, a header, a setting) are drawn with `…` for what looks like a key in them, with nothing to press; such a server is called `server`. A value or header whose name is one refuses the row, as names go into the file. `${NAME}` alone is no key and is drawn. At most 64 names of one list are given, and how many more there are.
- **`null`** is taken for "not set", as other tools write it.
- **One reading counts:** the file picked last, whichever is read first; one that was given up holds nothing. A page that was given a list closes it, also when it is gone by then.
- **When the database stops** after the file is written, the connections stay, no other value is kept, and the result says so apart from the keychain's answer.
- **The fakes' list** is compared with what the engine makes of a made-up file, row by row (`The_fakes_list_is_the_one_the_engine_makes`).
- **`mcp-remote`** has no offer for a version or tag that npm reads as a file, by its ending. Nor when `env` has a value that no header uses. A header's value loses the spaces around it and nothing else.
- **A command** is refused by the rules the file is read with. That a program is in an agent's folder is found when it starts, as for one added in the form.
- **Adding** ends a server that still runs under such a name, deletes old values, forgets agents and tools, writes once, and then keeps the values. After a keychain prompt that was closed no other value is asked for. The list closes once the file has them; anything that stops it
  before that leaves the list open. When the deletion fails after some old values are gone, those stay gone: they were for connections that aren't there.

## As built, stream B, the page

- **Where:** in `Saffron.UI/Settings`. `ConnectionAddressField` and its view (an address, in the form and on a connection's page), `ConnectionWebForm` (the Add form's half for http, with its keys), `ConnectionDetailViewModel.Web.cs`,
  `ConnectionImportViewModel` and `ConnectionImportView`, `ConnectionsViewModel.Import.cs`. `Controls/CheckFace` is the checkbox of a page. What a key can reach is said by `ConnectionWords` in Contracts, as the UI names no provider itself.
- **An address** is read by the engine while it is typed (`CheckAddressAsync`, which contacts and looks up nothing). A pasted one is told at once what is wrong with it; a typed one when the field is left or the form is sent. The canonical form is shown when it isn't what was typed, with how the
  site reads and what a site on this computer means.
- **Keys** are out of their fields as they are handed over, when the user looks at another connection, and when the page closes. A key that left its field that way has to be entered again or taken out: the server is never added without it unnoticed. The first row, `Authorization`, is left out when nothing was entered in it.
  Over http there are no fields for keys, and what was typed in them isn't sent.
- **A changed address** waits for Save; the page says first that it then counts as another server. Kept keys of the same site wait for Use the kept keys, under the old and the new address, both whole.
- **A project's question** has an Address, a Site and, when it differs, a Reads as line for each web server; what a program can do is said when there is one, what a site gets when there is one.
- **The import list** stands where a connection's page stands. It takes the keyboard at its beginning, so that Enter once more chooses nothing. Nothing is ticked, and nothing about a key is chosen for the user, the keychain neither: a row with a key can be added once the user has said for each one that it goes to
  the keychain, or for the whole server that it is added as it is. 50 servers, or as many as have about 500 lines together, and of one 60 lines or 8,000 characters, are drawn at first; one can be ticked once all of it is drawn. A single text of a server that can't be used is cut after 2,000 characters, and says so. A file with a mistake changes nothing on the page but the notice.
- **What is hidden** is a control of its own (AC-36): the text before it, a box with "hidden" and Show, the text after it, one under the other. Its words never say that a key alone is hidden, as a mark can cover other words too. Show fills the box, so the keyboard stays on it.
- **What a command fetches** (AC-47) is said by the same lines as in a project's question, with the end changed, as there is no accepted file that stays the same.
- **After adding**, a notice stays on the page until the user does something else: how many were added, and by name which values each still needs. A keychain that didn't take the values and a database that stopped have each a sentence of their own.
- The list is dropped when it is closed, by Cancel or Escape, when another page or connection is opened, when another file is picked, and when its connections were added. After adding, the first of them is open and the keyboard is on Import a config.
- **Where it leaves the frame:** the transport is only in the Add form (AC-23), so the page of a connection has no field for it. There is no Services group (slice 10). Import has only a button in the frame. The footer says "Keys you enter are kept in your keychain, not in this file.", as "without secrets" isn't true of a setting added as it is, and its last sentence is changed, as the frame's would be untrue with import.
- **After Show the rest, and after the last Show more** in the import list, the keyboard goes to the tick of the server it was for, or to its name or its refusal where it can't be ticked. A refused server's reason is a stop in the Tab order.
- **A key is for the address that was beside its field** (infosec F-1). When the address changes, by the user's own Save too, the field for a key is closed and emptied, and that is said. A key that was being saved, or kept keys that were being used, as the user's new address was written are not kept for that one: the press ends as when the file has changed. Other presses, such as Connect, go on with the new address.
- **Held by:** `ConnectionWebServerTests`, `ConnectionWebFormTests`, `ConnectionWebViewsTests`, `ConnectionImportPageTests`, `ConnectionImportViewTests`, `ProjectConnectionsPageTests`; the scenarios `web` and `import` of `scripts/fidelity/check-connections.sh`, with the real engine
  and a web server on 127.0.0.1, at 1440x900 and 960x640; and geometry guards for the four new states.

## Provisional words, for the designer

| # | Now |
|---|---|
| DQ-372 | The words of a web server: Connect · Reconnect · Connected · Connecting · Not connected · Needs a key, and for its values Keys · "key kept in your system keychain" · "no key yet" · Replace · Delete · Add a key |
| DQ-373 | Its address: "Put no key in it: the address is saved as plain text, and Saffron doesn't recognise a key in its path. A key goes under Keys." · "Saffron uses it in this form:" · "The site is …, which reads as …. Look closely: its letters can look like others." · "This address is on this computer. Whatever program listens on that port gets the calls." · on a change "It counts as another server then: …", with Save and Cancel |
| DQ-374 | Its keys: a header's name over each masked field · what a key can reach, with the site's name · "It will be sent as the word Bearer and the key." or "It will be sent as you typed it." · "A connection over http is sent no key. A local program that needs a key can be added as a command." · Use the kept keys, under Before and Now |
| DQ-375 | The Add form: a Transport switch, stdio and http, under the name; Add and connect; "Saffron connects to this server now, so that its tools can be listed. No agent has it until you pick one. The site sees your IP address and when Saffron connects." |
| DQ-376 | A project's question about a web server: Address, Site, Reads as; "It asks for a key in each of these headers. Each one you enter is sent to this site:"; that a program became a web server, or the other way; what the site gets and who chose it |
| DQ-377 | Import a config: the whole list. Its sentences on top; each server as in a project's question, with what its command fetches; "from the file, not shown", "not in the file: you enter it after" or "can't be used: you enter it after" beside a value; what is hidden as a small box, "hidden" with Show, never as dots in the text; "… can have a key in it.", Keep it in the keychain, Add it as it is with what that means; As a command or As a web server; Name in Saffron; Add this one; Show the rest; how many are chosen and how many there is room for, and Add with their number; after it a notice with what was added and which values are still to be entered; the page's footer, whose "Other tools' MCP settings are not read." in the frame is now "… are read only on import." |

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | A key for a web server; an address that can name an account |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | The server's operator reads what an agent sends it |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | As 6b: Remove deletes the keys |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | Yes | Each web server the user adds or accepts |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It passes calls and results through |

**Result:** PIA [0007](../privacy/0007-connections.md), brought up to date with this part.

## Risks

R-097, new, accepted by the owner (2026-12-25): what a web server's operator gets, and a project's choice of one. R-092 (an import can add a program that runs as the user), R-093 (answers from the web) and R-095 (packages that change) were reviewed with this part the same day.

## For the designer

DQ-372 to DQ-377, above. DQ-328 (feature 0040) is answered in part by this feature: Import a config and http are drawn, the Services group is not.
