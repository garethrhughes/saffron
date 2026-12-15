# 0068 — Commands may reach the network: per approved run, and registries through Saffron's proxy

**Date:** 2026-12-15
**Status:** Accepted. Points 1 and 4 are Gareth Hughes's, 2026-12-15. The owner asked "How much effort is it to allow
network? npm and nuget are obviously going to need network access". Claude offered three options: full network always;
full network for one approved run; registry-only access through a proxy. Claude recommended the second now and the third
later as the default, keeping the second as the way out. The owner answered "both". Points 1 and 4 are a security
exception, accepted by the owner. They amend proposal 0002's P-6 ("stays off") and ADR 0038. Points 2, 3 and 5 to 9 are
accepted on record ([ADR 0042](0042-what-comes-to-the-owner.md)). **Re-confirmed by the owner, 2026-12-15:**
after infosec's review of feature 0024 (M-2), Claude asked whether network runs should go ahead now that a network
run could act as the user (the X display's abstract socket where X admits by uid; host loopback services such as an
unauthenticated Docker API or a browser's debug port; cloud metadata), with abstract sockets blocked by Landlock scoping
on kernels 6.12 and later. The owner answered "Confirm". See point 10. **Point 4 re-confirmed by the owner, 2026-12-15:** after infosec's review of feature 0025 (M-1), Claude
corrected its earlier claim that registry access could not publish: a malicious install script or a prompt-injected
command can publish with the attacker's own token (npm to registry.npmjs.org), so any file a command can read can leave
through a listed registry (R-080). Asked whether registry access should be on by default, ask once per thread, or be off
by default, the owner answered "on by default". `crates.io` is dropped from the default list (cargo fetches from
`index.crates.io` and `static.crates.io`).
**Related:** [ADR 0038](0038-saffron-runs-commands-in-its-own-sandbox.md) and proposal 0002 (P-6),
[ADR 0008](0008-process-boundaries.md) (no listening port), [ADR 0059](0059-the-sandbox-mounts-named-toolchain-folders-read-only.md)
(the user's settings, never a project file), [ADR 0067](0067-the-sandbox-allows-unix-sockets-and-agents-are-told-about-it.md)
(the socket cover, the preamble), [feature 0024](../features/0024-network-for-an-approved-run.md),
[feature 0025](../features/0025-registries-through-saffrons-proxy.md).

## Context

Every command runs with `--unshare-all`, so it has its own empty network. `dotnet restore` works only from the
package cache the toolchain binds share. `npm ci`, `pip install` and a NuGet restore of a new package fail inside the
sandbox. Agents then ask the user to run them by hand, or work around the failure.

## Decision

1. **A run the user approves may have the network** (owner, security exception). The `run` tool takes an optional
   `network: true` with the agent's reason. Such a call always comes to the approval card, whatever rules would allow the
   command. The card offers "Allow with network" (this run only), "Run without network" and Deny. "Allow with network" is
   never remembered: no Always allow, no Allow for this thread. That run shares the host's network namespace.
2. **What a network run still keeps.** The same mounts, the hidden folders, the socket cover over path sockets, seccomp,
   and the folder check. What it loses, for that run only:
   - the separation of abstract Unix sockets (these are scoped by network namespace);
   - the separation of the host's loopback services;
   - and it can reach the local network and the internet.
   The card says so in one sentence. R-078 records this.
3. **DNS in a network run.** `/etc/resolv.conf` is often a link into `/run`, which the sandbox replaces with an empty
   tmpfs. The resolved file is bound read-only at its own path for that run, so names resolve. Nothing else under `/run`
   is shown.
4. **Registries through Saffron's proxy, on by default** (owner, security exception). Every command, approved or always
   allowed, may reach the hosts on a registry list over HTTPS and nothing else, through a proxy in the app. The list is in
   the user's own settings, never a project file (as ADR 0059). It starts with the public npm, NuGet, PyPI and crates.io
   hosts (crates.io's index and download hosts only, not its publishing API: feature 0025, round 2). The user can edit the list or turn registry access off in Settings.
5. **How the proxy is reached without a port.** Commands keep their own empty network. The proxy listens on a Unix socket
   that Saffron makes for each run, mode 0600, in its own run folder. That socket is bound into the sandbox, so ADR 0008's
   "no listening port" holds. A small forwarder, Saffron's own binary, runs inside the sandbox. It listens on
   `127.0.0.1:<port>` in the command's own network and forwards each connection to that socket. `HTTPS_PROXY`,
   `HTTP_PROXY`, `NO_PROXY` and npm's own variables point the tools at it.
6. **What the proxy allows.**
   - Only `CONNECT host:443` to an exact name on the list. A `*.suffix` entry matches subdomains.
   - No TLS interception: Saffron never sees the traffic.
   - The proxy resolves the name itself, and refuses an address that is loopback, private, link-local, multicast or
     unspecified, so no DNS answer can reach the user's own network.
   - It connects to the address it checked.
   - Per run: at most 64 open tunnels, a 30 s connect timeout and a 5 min idle timeout. All of the run's tunnels close
     when the run ends.
7. **Record and logs.**
   - The run's row shows the user the hosts it reached and the hosts it was refused.
   - The agent sees only the command's own output.
   - The log keeps counts only. Host names are not logged, because a name can carry data.
8. **The self-test** proves, for a proxied run, that a host not on the list is refused and that a literal private
   address is refused. For a network run, it still proves a host path socket is covered. It no longer claims abstract
   sockets are unreachable.
9. **Order.** Feature 0024 (point 1) is built first, because it is small and unblocks the owner. Feature 0025
   (points 4 to 8) follows. The preamble's sandbox paragraph gains one sentence for each:
   - registries are reachable through the proxy;
   - for anything else, ask with `network: true`, which the user approves each time.

10. **Abstract sockets in a network run** (infosec M-2; owner re-confirmed). Where the kernel offers Landlock's
    `LANDLOCK_SCOPE_ABSTRACT_UNIX_SOCKET` (ABI 6, Linux 6.12), a network run is scoped so it cannot connect to abstract
    sockets made outside it; sockets it makes itself still work. On an older kernel the run goes on without it, and
    the card says so. Host loopback services and the local network stay reachable: that is what sharing the network
    means. R-078 says plainly that a network run can act as the user through them. The agent's reason is shown
    cleaned, capped and apart from Saffron's own sentence (infosec M-1).

    **As built** ([feature 0024](../features/0024-network-for-an-approved-run.md), round 2, accepted on record): Landlock
    restricts the thread that asks and every thread and process it makes after, so a scoped thread inside the app leaked
    the scope into later, unrelated commands (found by the host test). A network run is therefore started through Saffron's
    own binary in a small mode (`--saffron-scoped-exec`, `Saffron.Sandbox.ScopedExec`, checked first in the Linux head's
    `Main`): that process sets no_new_privs, scopes itself to abstract sockets (no file system or network rights handled)
    and execs `/usr/bin/bwrap`, and nothing else; nothing of the app is restricted, and nothing new runs inside the sandbox.
    Only a kernel without ABI 6 leaves abstract sockets reachable, and the card says so (round 3; round 2 also counted a
    missing wrapper, now refused). Landlock refuses with EPERM, which the self-test's probes count as out of reach for
    an abstract socket only. A later helper (feature 0025) can be a second mode beside this one.
    Round 3: where ABI 6 is offered a network run is scoped or refused (`scope_unavailable`), never run unscoped, and it is
    refused (`scope_wrapper_writable`) when the mode's own files lie in a folder a command may write.

## Consequences

- `npm ci`, `dotnet restore`, `pip install` and `cargo fetch` work in the sandbox with no approval, once 0025 is built.
  Anything else on the network needs one approval per run.
- A package's install scripts can reach the registries, and through them could send data out (for example as a
  request path). They cannot publish, because there is no token in the sandbox, and they cannot reach anything else.
  R-080 records this (R-079 went to feature 0026 first).
- A network run is as exposed as the same command in the user's own terminal, apart from the folders the sandbox still
  hides. The user chooses it each time.
- Linux only. macOS and Windows commands are still paused.

**As built, points 4 to 8** ([feature 0025](../features/0025-registries-through-saffrons-proxy.md), accepted on record): the
proxy is in `Saffron.Core` (`Commands/Registry`); the forwarder is a second mode of Saffron's own binary
(`--saffron-forward`, `Saffron.Sandbox.RegistryForward`), listening on `127.0.0.1:39119` in the command's own network. A
run whose forwarder cannot be started safely goes on without registry access, and the log says why by its code.
