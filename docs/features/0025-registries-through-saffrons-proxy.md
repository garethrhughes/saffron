# 0025 — Registries through Saffron's proxy

**Date:** 2026-12-15
**Status:** Built. Reviewer passed with comments and infosec approved with comments in round 2; their comments are fixed in round 3.
**Source:** Manual: Gareth Hughes, 2026-12-15, "both" (see feature 0024). Decisions:
[ADR 0068](../decisions/0068-commands-may-reach-the-network-per-run-and-registries-through-a-proxy.md) points 4 to 9.
**Builds on:** feature 0024, feature 0023 (the socket cover, the preamble), ADR 0059 (the user's settings), ADR 0008.

## Summary

Every command can reach the package registries on the user's list over HTTPS, and nothing else, without asking. It
goes through a proxy inside Saffron that it reaches over a Unix socket, so commands still have no network of their own.
`npm ci`, `dotnet restore`, `pip install` and `cargo fetch` just work.

## Scope

- **Core:** a registry list in the user's settings (`IToolchainSettings`' neighbour) and the proxy (`src/Saffron.Core/Commands/Registry`
  or its own UI-free project; decide, keep the layering guards).
- **Sandbox:** the per-run socket bind and the forwarder's start.
- **The forwarder:** Saffron's own binary in a helper mode, or a small AOT helper shipped beside it; decide.
- **Environment:** the proxy variables.
- **UI:** the row's "reached" and "refused" hosts, and a Settings section for the list.
- **Also:** the self-test, the preamble, the records.

## Acceptance criteria

### The list

- **AC-1** The registry list is in the user's own settings, never in a project file. These entries are on by default:
  `registry.npmjs.org`, `api.nuget.org`, `globalcdn.nuget.org`, `pypi.org`, `files.pythonhosted.org`, `index.crates.io` and
  `static.crates.io` (`crates.io` itself dropped in round 2, below).
  - An entry is an exact host name, or `*.` followed by a name, which matches its subdomains only.
  - IP literals, ports, schemes, paths and a bare `*` are refused when saved, with the reason.
  - Settings has a switch, "Let commands reach package registries", on by default, and the editable list.

### The proxy

- **AC-2** Each command run gets its own proxy socket in Saffron's run folder (`HubEndpoint`'s folder or a sibling), mode
  0600, removed when the run ends. Nothing listens on TCP on the host.
- **AC-3** The proxy accepts only `CONNECT host:443 HTTP/1.1`.
  - Anything else gets a 405, and any other port a 403.
  - The request line and headers are capped at 8 KiB; above that the request is refused.
  - The host must match the list. It is compared lower-cased, after IDNA conversion, with no trailing dot.
- **AC-4** The proxy resolves the name itself and refuses if any resolved address is loopback, private (RFC 1918, ULA),
  link-local, CGNAT (100.64/10), multicast, unspecified, or IPv4-mapped to any of these. It connects to a checked address,
  never by name again.
- **AC-5** Limits per run: 64 tunnels at once, a 30 s connect timeout and a 5 min idle timeout. The run's tunnels close
  when the run ends or is cancelled. Bytes are copied without being looked at. There is no TLS interception.

### In the sandbox

- **AC-6** The run's socket is bound read-only into the sandbox at a fixed path under `/run` (for example
  `/run/saffron/registry.sock`). The socket cover leaves out exactly this bind: it is Saffron's own and the walk never
  sees it.
  - The forwarder starts first, inside the sandbox. It listens on `127.0.0.1:<port>` in the command's own network,
    starts the command, forwards each connection to the socket, and exits with the command's exit code.
  - Loopback is up in the sandbox (bwrap brings it up; a test proves it).
- **AC-7** The environment sets these, with the forwarder's address:
  - `HTTPS_PROXY`, `https_proxy`, `HTTP_PROXY` and `http_proxy`;
  - `NO_PROXY` and `no_proxy` as `localhost,127.0.0.1,::1`;
  - `npm_config_proxy` and `npm_config_https_proxy`.

  A project file cannot change these. The command line can, which is harmless: anything other than the proxy has no
  network.
- **AC-8** When registry access is off, or the list is empty, no socket, forwarder or variable is added, so the run is
  exactly as today.
- **AC-9** A network run (feature 0024) uses no proxy and no forwarder.

### What is shown and recorded

- **AC-10** The run's row shows the user "Reached: registry.npmjs.org, …" and "Refused: example.com, …", each list
  distinct and capped at 10 names plus "and N more". Names are cleaned of hidden characters, as the program name is in
  0023. The agent's tool result is only the command's own output.
- **AC-11** Logs keep counts only: tunnels opened, refused and bytes per run. No host names.
- **AC-12** The self-test, for a run with registry access, proves three things through the forwarder:
  - `CONNECT` to a host not on the list gets a 403;
  - `CONNECT 10.0.0.1:443` gets a 403;
  - a direct TCP connect to a public address fails (no network).

  It needs no internet. The self-test cache is keyed by registry access.
- **AC-13** The preamble's sandbox paragraph says that package registries on the user's list are reachable over HTTPS
  through a proxy the environment already sets. Anything else needs `network: true`.
- **AC-14** These records are written:
  - R-079: install scripts can reach the listed registries and send data out through them; there is no publish token in
    the sandbox; accepted by the owner, ADR 0068 point 4.
  - ADR 0008 is noted: a Unix socket per run, no port.
  - A CHANGELOG entry.
  - DQ-233 (the reached and refused lines) and DQ-234 (the Settings section).

## Tests

Written first:
- the list's parsing and matching, IDNA conversion and the wildcard rule;
- the proxy against a fake resolver and a fake upstream: every refusal, the limits, closing at the end of a run;
- the address checks, one per range;
- the environment variables;
- the bwrap arguments with the bind and the forwarder;
- the cover leaving out exactly the proxy bind;
- the row text;
- the preamble.

Host-only:
- `curl -sI https://registry.npmjs.org/` succeeds through the proxy in the sandbox, and `https://example.com/` is refused
  (skipped with a reason offline);
- `dotnet restore` of a small project with an empty package cache succeeds in the sandbox (skipped offline).

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | The run's row keeps the host names reached and refused, shown only to the user; the log keeps counts only |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | A command reaches only the registries the user lists, as the same command in a terminal would; Saffron forwards bytes it never reads |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | The host lists are kept with the run |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | Saffron itself makes no call. It lets a command reach registries the user lists, and the tools' own requests are unchanged |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It concerns commands only |

**Result:** No PIA: Saffron forwards, without reading, only the requests a command makes to registries the user lists.

## Designer questions

- **DQ-233** The "Reached" and "Refused" lines on a run's row.
- **DQ-234** The Settings section: the switch and the editable registry list.

## As built

Decided on record ([0042](../decisions/0042-what-comes-to-the-owner.md)), 2026-12-15:

- **Where the proxy lives: `Saffron.Core`, `Commands/Registry`.** Not a project of its own. It needs no new package (plain
  sockets, `Dns`, `IdnMapping`), Core already owns the hub's Unix socket listener, and it is UI-free. A separate project
  would add a lockfile and a composition step without fencing off any dependency. No `HttpClient`: the proxy reads one
  `CONNECT` head and copies bytes, with explicit timeouts on a `TimeProvider`.
- **AC-1.** The switch and the list are two settings, `sandbox.registry_access` (JSON `true`/`false`, absent is on) and
  `sandbox.registry_hosts` (a JSON array, absent is the defaults), in the settings table (`RegistrySettingsService`). Each
  entry is saved as Saffron compares it: lower case, IDNA (`UseStd3AsciiRules`), one trailing dot dropped. A stored entry is
  checked again when read. A list that cannot be read gives commands none, with a problem in Settings; a switch that cannot
  be read is off, with a problem. Refusals have one sentence each (empty, a bare `*`, a scheme, a path, a port, an address, a
  `*` not at the start, a single label, `localhost`/`.localhost`/`.invalid`, not a name). An IP literal is refused, and so is
  a name whose last label is all digits.
- **AC-2 and AC-5.** Each run with a list, no network and a usable forwarder gets `registry-<16 hex>.sock`, 0600, in the
  hub's own folder (`HubEndpoint.Directory`: `$XDG_RUNTIME_DIR/<channel>` or `<data>/run`, 0700). It is opened by
  `CommandRunner` around the run and the self-test, and disposed in a `finally`, so it closes on the end, a timeout or a
  cancel. Disposing cancels every tunnel, waits for each and removes the socket. Statuses: 400 (not plain ASCII, not three
  words, not `HTTP/1.1`, no port, a bracketed host), 405 (not `CONNECT`), 403 (another port, a name not on the list, any
  resolved address refused), 408 (no full head within 30 s), 431 (8 KiB without the end of the head), 502 (no address, or
  no address answered), 503 (64 tunnels open), 504 (the 30 s connect deadline passed). A tunnel closes when either side
  ends; an idle timer of 5 min, re-armed on each chunk, closes it too. Early bytes after the head are forwarded.
- **AC-4.** `RegistryAddresses.IsReachable` refuses, besides the brief's ranges, 0/8, 192.0.0/24, the documentation and
  benchmark ranges, 6to4 relay, 240/4, broadcast, `::/96`, Teredo and `2001:db8::/32`, and any IPv6 outside `2000::/3`.
  NAT64 (`64:ff9b::/96`) and 6to4 (`2002::/16`) are judged by their embedded IPv4. The proxy connects to the first reachable
  address in order, only after every one resolved was checked (any refused address refuses the request).
- **AC-6, the forwarder is a second mode of Saffron's own binary**, `--saffron-forward NAME=VALUE ... -- /bin/bash args`
  (`Saffron.Sandbox.RegistryForward`), checked in the Linux head's `Main` right after the scoped mode. The argument check is
  pure: plain variable names, each once, then `--`, then exactly `CommandRunner.Shell`. It listens on **127.0.0.1:39119** in
  the command's own network, a fixed port (nothing else listens in that namespace before it), starts the shell with the
  command's environment, forwards each connection to `/run/saffron/registry.sock`, and exits with the shell's code. A refusal
  writes one `saffron: forward:` line and exits 126, which the sandbox reads as `start_failed`. bwrap's own environment is
  only `DOTNET_EnableDiagnostics=0`; the command's comes as arguments.
  - **How it starts.** A framework-dependent build is started by its runtime's host (`<root>/dotnet <app>.dll`), so no
    `DOTNET_ROOT` reaches the command. A self-contained build is started by its own program. The folders it loads (the
    app's, the host, `host/` and the runtime's version folder) are bound read-only at their own paths, as toolchain binds,
    so the socket cover covers them like any other shown folder.
  - **The cover.** The cover is worked out from the mounts without the run's socket. The socket's `--ro-bind` is the last
    mount, after the covered sockets and before `--chdir`. Its own host path is covered like any other host socket, so
    commands reach it only at `/run/saffron/registry.sock` (tested in the real sandbox).
  - **Deviation: a forwarder that cannot be used turns registries off for that run, not the run.** Codes:
    `forwarder_missing`, `forwarder_writable` (the forwarder's files in the working folder or a folder the toolchain request
    names as writable, as `scope_wrapper_writable`), `forwarder_denied` (in, or holding, a folder no command may see), and
    `registry_socket_failed`. The log says which (1131, a code only). Refusing the run would refuse every command of a dev
    build working in its own repository. Without registries the run is exactly as before (AC-8).
- **AC-7.** The eight variables are set over the policy's environment, pointing at `http://127.0.0.1:39119`, with
  `NO_PROXY` `localhost,127.0.0.1,::1`.
- **AC-9.** A network run's policy has no list, and the runner opens no proxy for one.
- **AC-10.** `ToolResultPayload` keeps `reached`/`refused` (the first 10 cleaned names) and `reached_more`/`refused_more`;
  `ToolCallItem.Registries` (`RegistryUse`) carries them; the row draws "Reached: …" and "Refused: …" under the tail, and
  adds them to its accessible name (placeholder look, DQ-233). The agent's tool result is the output alone.
- **AC-11.** One log line per run when the proxy closes (1130): tunnels opened, refused and failed, bytes each way.
- **AC-12.** The self-test cache has three keys: ordinary, network, registries. A registries self-test runs through its own
  proxy and forwarder. It passes `--registry` first, and its script asks the forwarder for
  `CONNECT saffron-self-test.invalid:443` and `CONNECT 10.0.0.1:443` with bash's `/dev/tcp` and needs a 403 for each. The
  `/dev/tcp/1.1.1.1` check still proves no network. No internet is needed (`.invalid` can never be an entry).
- **AC-13.** The preamble's sandbox paragraph says the user's registries are reachable through the proxy the environment
  sets, while the user allows it; "Commands have no other network".
- **AC-1's switch** is drawn as a state line and a Turn off / Turn on button: there is no switch control (DQ-234).
- **AC-14.** The install-scripts residual is **R-080**, because R-079 went to feature 0026 first. ADR 0068's consequence
  now points to it.

Host demonstration (Ubuntu, kernel 7.0, 2026-12-15, `RegistryProbeTests`): curl through the sandbox got 200 from
`registry.npmjs.org` and was refused `example.com`. `dotnet restore` of a `netstandard2.0` project with Newtonsoft.Json and
an empty package folder succeeded. `npm ci --ignore-scripts` of `is-number@7.0.0` succeeded, with npm from `~/.asdf`. The
registries self-test passed.

## As built, round 2

Reviewer round 1 (BLOCK on test gaps) and infosec round 1 (APPROVED WITH COMMENTS), fixed test first on 2026-12-15. The
owner keeps registry access on by default and re-confirmed ADR 0068 point 4 after M-1. Decided on record
([0042](../decisions/0042-what-comes-to-the-owner.md)) unless marked:

- **The guards are tested through the real sandbox** (`RegistryForwarderGuardTests`, host only). A forwarder copied into the
  working folder gives `forwarder_writable`; one whose shown paths hold the home folder, or lie inside the data folder, gives
  `forwarder_denied`. Each run then has no proxy variables, no socket in the sandbox, no listener and no socket left behind.
  `Start` refuses a proxy socket with the network, or one the sandbox cannot forward to. Each guard's line was broken once
  and its test failed.
- **A tunnel ends when both ways have** (proxy and forwarder). One side's end is passed on as a half-close, so a request
  whose sender ends its side still gets its reply. A failed copy, the idle timer or the run's end still closes both.
- **A forwarder that fails at run time takes registry access away, never commands.** When the self-test with registries
  fails, the runner logs 1131 `forwarder_failed`, the ordinary self-test is the gate, and every later run goes without a
  proxy (1131 again). Only a failed probe or a start failure counts as the forwarder's; a self-test refused for a host
  socket or the platform refuses commands as before. Without a socket folder no run can have a proxy, so there is no
  separate self-test with registries. The forwarder's mode writes a `saffron: forward:` line for any failure at run time too. Tested with
  `/usr/bin/env false` as the forwarder, in the real sandbox and in the engine.
- **The list is read when each command runs**, not when the turn began: access turned off, or a host removed, while a
  command waits on its card applies to that command.
- **The log lines are tested with a capturing logger:** 1130 carries the counts and no host; 1131 the code only.
- **Bounded waits.** Every wait in the proxy tests has a 30 s bound linked to the test's token, so a broken proxy fails the
  test instead of hanging the run (checked by mutation).
- **Item 12: `crates.io` is off the default list.** `cargo fetch` of `itoa 1.0.11` succeeded in the sandbox with only
  `index.crates.io` and `static.crates.io` listed (host test), so the publishing API is not needed to fetch.
- **L-1.** A `*.` entry over a shared suffix is refused when saved, with its sentence: two-label country forms (`co`, `com`,
  `net`, `org`, `ac`, `gov`, `edu`, `ne`, `or`, `go`, `ltd`, `plc`, `me`, `gob`, `mil`, `nom`, `sch` under a two-letter code)
  and the shared hosts the review named. It is a built-in list, not the public suffix list. An exact name under one
  (`example.github.io`) may still be listed.
- **L-2.** Names are resolved with a trailing dot, so no search domain is tried. **L-4.** The head is searched only from
  three bytes before the newest read. **L-5.** Any exception in a connection counts as failed and closes it, so the run's close always completes.
- **L-3: the forwarder is shown only the files it loads, never its folder.** `RegistryForwarder.AppFilesOf` reads the app's
  `.deps.json` and lists the assembly, the manifest, the runtime config, and each listed asset (runtime, native, resources
  by locale, runtime-specific) that is in the folder; a framework-dependent build adds the runtime's host, `host/` and its
  version folder as before. A missing or unreadable manifest means no forwarder, so no registries. Chosen over refusing a
  folder with "foreign" files because the app's folder legitimately holds fonts, defaults, icons and symbols that no rule
  could tell from a stranger's file.
- **I-2: the preamble says registries are "usually reachable"**, that the user can turn this off and a run can go without
  it, and to say so rather than retry. Chosen over a note per tool result: the result stays the command's output alone (AC-10).
- **I-3** needed no change: the lines already use the tail's style, Geist Mono 11.5. **I-4:** stale `registry-*.sock` files
  in the run folder are removed at start, once the data folder's lock is held.
- **UI evidence.** Regression guards `RegistryRow`, `RegistryRowMinimum`, `RegistryCard` and `RegistryCardMinimum` in
  `check-geometry.sh`, written from the build (DQ-233 and DQ-234 stand provisionally). The row lines now have their own ids,
  `span:tool-reached` and `span:tool-refused`; the card has `section:registries`, its label, the access button, the field
  and Add.
- **Start-up cost.** A run with registries starts the forwarder (the runtime's host and the app's assembly) before the shell:
  about 180 ms per command on the development machine. Recorded in ADR 0017's budgets note.

## As built, round 3

Reviewer round 2 (PASS WITH COMMENTS) and infosec round 2 (APPROVED WITH COMMENTS), fixed test first on 2026-12-15.
Decided on record ([0042](../decisions/0042-what-comes-to-the-owner.md)); registry access stays on by default:

- **The fallback is tested through its real routes.** A registries self-test whose forwarder wrote its `saffron: forward:`
  line (`start_failed`) leaves commands running without a proxy; one refused for a host socket refuses commands. Dropping
  `start_failed` from the rule, or widening it to any reason, each turns a test red.
- **A run gets a proxy only once the registries self-test has passed** in this session. Until then (not run, still running,
  or failed) the run goes without registries and logs 1131 with `registries_unchecked`, or the failure's code. When access
  is turned on while a command waits on its card, the engine runs that self-test (cached, once a session) before the
  command; a refusal there refuses the command as any self-test does.
- **`proxy_failed`.** When the self-test's forwarder ran but the proxy let through a request it should refuse
  (`FAIL:registry-refusal`), 1131 logs `proxy_failed`, not `forwarder_failed`. Registry access is off for the session;
  commands run.
- **The forwarder's half-close is unit tested.** `RegistryForward.ForwardAsync` takes the proxy's address, so
  `RegistryForwardCopyTests` drives it between two Unix sockets: a sender that ends its side still gets the reply.
  `WhenAny` in place of `WhenAll` turns it red.
- **The manifest cannot name a file outside the app's folder.** `AppFilesOf` refuses a rooted or `..` asset name, and
  checks each listed file's real path (links followed); any outside the folder means no forwarder, so no registries.
- **Shared suffixes (R2-3).** Added `amazonaws.com`, `githubusercontent.com`, `googleapis.com`, `googleusercontent.com`,
  `azureedge.net`, `azurefd.net`, `fastly.net`, `akamaized.net`, `r2.dev`, `on.aws`, `fly.dev`, `onrender.com`,
  `ngrok-free.app`, `ngrok.io`, `trycloudflare.com`, `readthedocs.io` and `blogspot.com`. A `*.` base is refused when it is
  a listed parent or ends with `.` and one (`*.s3.eu-west-1.amazonaws.com`, `*.someone.github.io`); exact names under them
  stay allowed.
- **The 503 test reads without sending**, since the proxy answers and closes before reading (no timing).
- **R-080's wording (R2-1):** the dev-build risk is a command in Saffron's own repository rewriting the build other
  projects' runs start as their forwarder; only `npm publish` reaches a default host.
