# 0005 — Saffron on the Mac, and its command sandbox

**Date:** 2026-12-29
**Status:** Accepted (Gareth Hughes, 2026-12-29), with M-1 to M-5 answered as recommended. Part 1 is built and merged. Part 2 is built, 2026-12-30:
[ADR 0090](../decisions/0090-commands-on-a-mac-run-in-a-seatbelt-sandbox.md) corrects sections B and D below, puts M-1 again and adds M-6 to M-10, all accepted by the owner, 2026-12-30.
**Author:** Claude (Opus 5.6)
**Scope source:** Gareth Hughes, 2026-12-29: "what it would take to get this working on a mac, specifically the sandbox", with
"parity between platforms where possible". Resumes what P-2 of [proposal 0002](0002-saffron-owned-command-sandbox.md) paused.
**Related ADRs:** [0002](../decisions/0002-maui-desktop-shell.md), [0007](../decisions/0007-secrets-keychain-store.md),
[0008](../decisions/0008-process-boundaries.md), [0029](../decisions/0029-slice-2c-spawn-contract-and-isolation-canary.md),
[0038](../decisions/0038-saffron-runs-commands-in-its-own-sandbox.md),
[0040](../decisions/0040-the-run-tool-the-sandbox-policy-and-the-self-test.md),
[0059](../decisions/0059-the-sandbox-mounts-named-toolchain-folders-read-only.md),
[0067](../decisions/0067-the-sandbox-allows-unix-sockets-and-agents-are-told-about-it.md),
[0068](../decisions/0068-commands-may-reach-the-network-per-run-and-registries-through-a-proxy.md),
[0081](../decisions/0081-git-folders-in-the-working-folder-are-read-only.md)
**Issues:** #8, #9, #10, #11, #12, #50

## Problem Statement

The Mac head shows the shell and nothing more. Commands are refused, because there is no sandbox. No turn can start either:

- `SystemProcessLauncher` throws on a Mac, which has no kill when the parent exits.
- File identity, process inspection and socket peers are stubs that refuse.
- `saffron-bridge` is published on Linux only.
- The preflight's `instructions` signal needs a watch on file opens, and fails closed without one (ADR 0029, point 13).

So the sandbox is one part of several, and it can be built and tested before a turn runs.

## Proposed Solution

### A. Seatbelt, behind the same interface

A second `ICommandSandbox` in `src/Saffron.Sandbox` starts commands through `/usr/bin/sandbox-exec` with a profile that begins
with `(deny default)`. Paths are resolved first and passed as parameters, never pasted into the profile. Core's policy stays one
policy for every platform.

### B. What each guarantee becomes

**Replaced by ADR 0090's table**, which found the stand-in git folder as described here wrong for nested repositories, and other programs' environments readable.

"Tried" means run by hand on 2026-12-29 on macOS 27.2.1, arm64, with throwaway profiles. None of it is a test in the
repository yet; part 2 makes it one.

| Guarantee on Linux | On the Mac | Evidence |
|---|---|---|
| Home folder hidden | Same | Tried. Commands need to look up the folders above the project; whether that shows names in home is open |
| No internet by default | Same, by rule rather than by a separate network | Tried with a corrected rule; see C |
| Git folders read-only | Same | Tried: writes, `.GIT` in capitals, renaming a folder above, hard links |
| Filtered git `config` | A stand-in git folder with its own `config`, a copied `HEAD` and `index`, and links to the rest | Tried: status, log, diff and stash work; the real `config` is unreadable; commit is refused |
| Filtered reflogs; nested repositories | No answer yet. A profile can allow or refuse a file, not change what it says | Open |
| Host sockets covered | Refused by rule, so no cover is needed | Tried on the Docker socket |
| No way out through system services | launchd and Apple events refused | Tried |
| Every process of a command ends with it | Weaker: Saffron finds and kills them; see D | Tried on one detached process with an empty environment |
| A network of its own | Weaker: commands reach services on the Mac's own `localhost` | Tried: a listener outside answered |
| A private `/tmp` | Weaker: a folder for each run in `TMPDIR`; a program that writes to `/tmp` itself fails | Tried |
| Start-up within 50 ms | About 19 ms | Tried: 10 runs in 0.19 s |

.NET and clang each built a small project inside such a profile. A program that starts a Seatbelt sandbox of its own fails:
they can't be nested.

### C. The spike's network rule leaks

`spikes/s10-command-sandbox/macos/probe.sh` was run for the first time. Its profile lets a command reach the internet:
`(allow network* (local ip "localhost:*"))` also matches an outgoing connection that isn't bound to an address. These rules
refused the internet and kept loopback:

```
(allow network-outbound (remote ip "localhost:*"))
(allow network-bind network-inbound (local ip "localhost:*"))
```

The spike must not be used as a starting profile until it is corrected.

### D. Ending what a command leaves

**Corrected by ADR 0090, point 4:** one name also matches other programs, so there are two.

There is no pid namespace. Each run's profile allows one made-up service name that no other run has. Saffron asks the system
which processes are sandboxed and allowed that name (`sandbox_check`), and kills those. Children inherit the profile and can't
drop it, so leaving the session or clearing the environment doesn't hide them. The look is repeated until it finds none,
because a process can fork during it.

If Saffron itself crashes, nothing does this until it starts again. A start-up sweep is needed.

### E. Not chosen: a Linux VM

It would reuse the Linux sandbox and come closest to its guarantees. It can't run the Mac's own toolchains, Xcode above all,
and the user's installed tools would be the wrong kind. Windows is a later proposal; part 3 keeps the seam that would let WSL
use the Linux sandbox.

## Parts

Each goes through `create-feature`, with its own brief. Parts 3 to 8 need infosec.

| Part | What it adds | It ends when |
|---|---|---|
| **1, the head on main** ([feature 0052](../features/0052-the-mac-head-on-main.md)) | The first Mac build brought onto main; the data folder (#8) | Main builds and opens on a Mac, with its data in `~/Library/Application Support` |
| **2, the probes and the ADR** ([feature 0053](../features/0053-the-mac-sandbox-probes.md)) | S10 part B corrected and finished; the owner's answers recorded | Each row of B is same, another mechanism or weaker, with a probe for each |
| **3, a neutral command path** ([feature 0054](../features/0054-a-neutral-command-path.md)) | Linux's search path, `/tmp`, `/run`, GNU `env` options and self-test move out of Core | Linux's sandbox arguments are byte for byte as before; the command wrapper's tests pass on the Mac's bash 3.2 too |
| **4, the Mac sandbox** | The profile, hidden folders, no internet, the self-test, ending processes | The shared probes pass; a detached process is gone after Stop; a failed self-test refuses commands |
| **5, git in it** | Git folders, filtered `config` and reflogs, nested repositories, the thread's own repositories | ADR 0081's cases pass on a Mac |
| **6, toolchains** | Homebrew, Xcode, the user's listed folders, a Mac list of credential folders | .NET, Node and clang projects build; no credential folder is readable |
| **7, network runs and registries** | The approved network run; the registry proxy with a port for each run | Two runs restore packages at once; a host not on the list is refused |
| **8, a turn** | #9, #10, processes, socket peers, the bridge, child clean-up, the preflight's watch | A real turn runs one sandboxed command in the app; nothing is left after a forced quit |
| **9, everyday use** | #11, #12, #50, notifications, keys, connections, the shell | To be split when it is reached |

**Order:** 1, 2, 3, 4, then 5, 6 and 7. Part 8 can go beside them after 1. The folder picker (#11) may come forward, as no
project can be opened without it.

**Cautions for the parts**

- **4, trust:** once a sandbox gives the Mac's values, `SystemPrograms` starts to say yes. That turns on the commands a thread may
  allow (ADR 0072), the approval model's downloads, and builds, which need no lookup. All are written from GNU's options, and a Mac's
  tools are BSD's. Add a switch that is off, with a test, and review the git guard's use of the same list.
- **4, what it can't do yet:** refuse a policy that asks for something parts 5 to 7 build (files laid over, read-only folders, stubs,
  the network, toolchains, registries). Ignoring the files would show the tokens in a repository's `config`.
- **4, the home folder:** a run's own `HOME` must not replace the policy's, from which the hidden folders are worked out. `/etc/passwd`
  doesn't list a Mac's users.
- **4, ending:** the runner waits for both output streams with no limit, so the sweep must come before that wait; the folder stays held
  when a sweep fails. The self-test must try a host socket: the interface's default is none.
- **4, the run's folder:** private and random; the programs in it and the exclude file are read-only to commands, and it counts as ahead
  of the system's folders. `CommandPolicy.ForRun` is called once a run.
- **4, the shell's environment:** cleared by the sandbox itself, with no `PERL5OPT`, `PERL5LIB`, `BASH_ENV`, `ENV`, `SHELLOPTS`, `DYLD_*`
  or exported function. The `exit 127` of the signal reset and its test stay.
- **4, the locale:** check `C.UTF-8` on the oldest macOS Saffron supports. Where it is missing, `perl` writes warnings on the control stream.
- **4, what agents and the approval model are told** of the sandbox (`/tmp`, hidden services) is Linux's.
- **4 to 9:** the Mac app registers no sandbox until M-6, M-7, M-9 and the bridge's check of its caller are built.
- **6:** leave a search-path folder a command can write (Homebrew's, when a project is in or around it) off the path, and still count it
  as ahead. `ToolchainFolders` still takes `/tmp` for the sandbox's own.
- **5:** a rule refusing every `.git` by pattern also stops `git init`, which ADR 0081 point 10 allows. List the folders for each run.
- **6:** never make the shared `xcrun` cache writable. The user's own tools read it. Use the toolchain's real folder.
- **7:** a network run's rules name IP only, or Unix sockets such as Docker's, the ssh agent's and Saffron's own open too. Probe it.
- **9:** the port of a connection's browser sign-in can be reached by commands while it lasts.
- **7:** the forwarder's fixed port is on the Mac's own loopback, so two runs would collide.
- **8:** the CLI's token must go through a pipe (ADR 0090, M-6), and the bridge's check of its caller must be real.
- **8:** a file's access time moved when `cat` read it, which may serve as the watch; an open with no read is untested. A small
  ad-hoc-signed Catalyst program could start a process and look up a missing keychain item; saving one is untested (R-009).
- **All:** tests run as macOS and the app runs as Mac Catalyst, so a check for one may miss the other. Each part has one check in the real app.

## Alternatives Considered

- **Keep commands off on the Mac.** File tools alone can't run a project's tests, so the shipped workflow would be of little use.
- **A Linux VM.** Section E.
- **Containers.** They need a VM on a Mac too, and a runtime the user must install.

## Impact Assessment

- **Security:** a second sandbox that Saffron owns (R-054), weaker in the rows ADR 0090 names. Security exceptions are the owner's.
- **Dependencies:** none to install. `sandbox-exec` is deprecated by Apple, and `sandbox_check` is not a public interface.
- **Linux:** part 3 touches its command path; byte-identical arguments hold it.
- **CI:** the Mac job is off (owner, 2026-12-03).

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | With M-1 (a), a command can read from services on the user's own computer, such as a development database, and its output is stored and sent as any command's is |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | Commands start to run on a Mac, so an agent and its provider can see what they print |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Output follows the thread's record, as on Linux |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The same provider and registries as on Linux |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** PIA: [docs/privacy/0001-architecture-plan.md](../privacy/0001-architecture-plan.md)

## Open Questions

All answered by the owner on 2026-12-29: "accept the recommendations", so (a) for each. M-1 to M-4 are security exceptions
([ADR 0042](../decisions/0042-what-comes-to-the-owner.md)); infosec still reviews each part that builds one.

- **M-1, `localhost`.** (a) Commands may reach it, and the approval card and the agent's preamble say so. (b) Refused, except the
  registry proxy; many test suites then fail. The risk in (a) is an agent reaching local databases and tools. **Recommended: (a).**
- **M-2, the registry proxy's port.** (a) A loopback port for each run, with a credential of its own; it departs from "no host
  port" (ADR 0068). (b) No registries on a Mac. **Recommended: (a).**
- **M-3, ending processes.** (a) Accept find and kill, with a sweep at start-up. (b) No commands on a Mac. **Recommended: (a).**
- **M-4, Apple's interfaces.** (a) Rely on `sandbox-exec` and `sandbox_check`; the self-test refuses commands if either stops
  working. (b) A Linux VM. **Recommended: (a).**
- **M-5, Mac CI.** (a) On again with part 4. (b) On with part 1. (c) Off. **Recommended: (a).**

## Risks to raise

Written to the register with part 2's ADR: commands reach local services; processes outlive a
crash of Saffron; the sandbox rests on interfaces Apple may remove.
