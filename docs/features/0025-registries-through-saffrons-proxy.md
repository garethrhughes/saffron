# 0025 — Registries through Saffron's proxy

**Date:** 2026-12-15
**Status:** Planned. It is built after feature 0024.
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
  `registry.npmjs.org`, `api.nuget.org`, `globalcdn.nuget.org`, `pypi.org`, `files.pythonhosted.org`, `crates.io`,
  `index.crates.io` and `static.crates.io`.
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
