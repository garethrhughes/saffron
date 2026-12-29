# 0090 — Commands on a Mac run in a Seatbelt sandbox, weaker than Linux's in named places

**Date:** 2026-12-30
**Status:** Accepted by the owner (Gareth Hughes), 2026-12-30, as a security exception: "Yes,accept", to (a) for each of M-1 and M-6 to M-10. Points 1 to 5 rest on M-1 to M-5 of [proposal 0005](../proposals/0005-saffron-on-the-mac.md), accepted by the owner
(Gareth Hughes) on 2026-12-29. M-1 was put again, in stronger words, and M-6 to M-10 are new. Nothing is built.
**Amends, for a Mac only:** [0038](0038-saffron-runs-commands-in-its-own-sandbox.md) (macOS was paused),
[0040](0040-the-run-tool-the-sandbox-policy-and-the-self-test.md), [0067](0067-the-sandbox-allows-unix-sockets-and-agents-are-told-about-it.md),
[0068](0068-commands-may-reach-the-network-per-run-and-registries-through-a-proxy.md) (no host port; with M-7, registries are asked for),
[0081](0081-git-folders-in-the-working-folder-are-read-only.md) (how settings are hidden). With M-6,
[0020](0020-slice-2a-spawn-contract-pin-and-preflight.md) (how the CLI gets its token).
**Evidence:** [spike S10, part B](../../spikes/s10-command-sandbox/RESULT.md), 51 probes on macOS 27.2.1, arm64. Probe ids are in brackets.
**Risks:** R-103 to R-107.

## Context

macOS has no namespaces, no mounts for an ordinary user and no bwrap. It has Seatbelt: rules on what a process and its children may do.
A rule allows or refuses; it can't show a file with other contents. The proposal's table came from checks by hand. The probes repeat
them with controls, and correct it in several places. The code and security reviews of 2026-12-30 then found holes in the first profile, now closed and probed:
the project folder could be moved away from its rules, a worktree's `.git` file written, a git folder carried off by cloning it whole, and other terminals read.

## Decision

1. **`/usr/bin/sandbox-exec` with a profile that starts from `(deny default)`**, paths passed as parameters. It imports Apple's `system.sb`, which
   Apple may change; the self-test refuses commands when what it relies on stops holding (M-4).
2. **What a command gets, against Linux:**

   | Guarantee | On a Mac | Probes |
   |---|---|---|
   | Home hidden | **Weaker (M-7):** no file is read and no folder listed, but a guessed name can be told to exist or not | H1 to H4 |
   | `HOME` | **Another way:** a folder of the run. With the real one, git stops at `~/.gitconfig` | H5 |
   | Only the project is writable | Same for what was tried. `system.sb` also allows core dumps in `/cores` | H6 |
   | Reads outside home | The system's shared folders can be read; Homebrew's `var`, where databases are kept, is hidden | R1 |
   | No internet, no name lookup | Same, by rule, but anything on `localhost` that passes requests on is a way out (M-1) | N1, N2, N5 |
   | A network of its own | **Weaker (M-1):** it reaches programs on `localhost`, and its own servers can listen on every address of the Mac | N3, N4, N6 |
   | Host sockets covered | **Another way:** refused by rule | U1 |
   | Private `/tmp` | **Weaker (M-8):** a folder of the run in `TMPDIR`; writing to `/tmp` fails, and so does a plain `mktemp` | T1 to T4 |
   | Other terminals out of reach | **Another way:** a command can use only those it opens | D1 |
   | No way out through system services | Same for the keychain, Apple events, clipboard, screen, preferences, and adding (also from a file), restarting, stopping, unloading or removing launchd jobs | S1 to S4 |
   | | **Weaker (M-7, M-10):** the user's launchd jobs can be read, with their environment, and switched off | S5 to S7 |
   | Other programs unseen | **Weaker (M-6, M-7):** they can't be signalled, but the arguments of all and the environment of most can be read | P1, P5 to P8 |
   | Git folders read-only | Same, for the ways tried: by name, `.GIT`, link, hard link, and moving any folder above. A new repository can be committed to | G1 to G3 |
   | Git settings and reflogs filtered | **Another way:** point 3 | C1 to C7 |
   | Every process ends with its command | **Weaker (M-3, accepted):** point 4 | P2 to P4 |
   | Start-up within 50 ms | Same: about 15 ms more than without | A5 |
   | A sandbox inside the sandbox | Refused, as on Linux. A tool that starts its own must have it turned off | X1 |

   Files a command writes in the project and the user, or a tool of theirs, later runs outside the sandbox are as on Linux (R-034).
3. **Rules go by path, so every folder on the way to a protected one is pinned**: it can't be moved or removed. That covers the project, the worktree, the run's folder
   and each folder above a nested repository.
   Cloning files is refused, as it copies a folder in one step and checks only the top one [C7]; ordinary copying works, but `cp -c` and any tool that clones with no fallback fail.
   **The real git settings and reflogs are refused by rule; a `git` of Saffron's, first on the command's path, picks a stand-in git folder for
   each repository**: the settings ADR 0081 keeps, reflogs without passwords, and links to the rest. The rules are the protection; the wrapper only makes git work.
   The proposal's single `GIT_DIR` was wrong: git in a nested repository then acts on the outer one [C4]. The wrapper works in the top folder, a subfolder, a nested
   repository and a worktree [C2], and for a git that git starts, through a program folder of the run's own [C6]. A program that runs git by its full path, or reads
   `.git/config` itself, fails; it doesn't leak [C5]. By hand, not in the probes: `dotnet build` works without the file; cloning a protected repository from inside a command fails.
   **Not shown yet, for part 5:** submodules' and bare repositories' stand-ins, and ADR 0081's filter itself (the probe takes out one planted password).
4. **A run's processes are found by two names, not one.** The run's profile allows a service name made for it and refuses a second, given to nobody.
   The proposal's single name also matched some fifteen programs that weren't Saffron's [P4], several of them the user's: **it would have killed those.**
   Only a plain "refused" for the second name counts, never an error. Ended means 200 looks in a row that find nothing. If the sweep can't finish in 5 s, the folder stays
   held, no further command runs in it, and the user is told. Both names are random, kept in Saffron's store before the command starts, and swept when Saffron starts.
   Part 4 also checks that a process id still is the same process before ending it.
5. **The registry proxy listens on a port of its own for each run, with a credential** (M-2), which must not be in the command's environment or arguments in a form
   another run can use. Mac CI is on again with part 4 (M-5).

## The owner's answers

All accepted as recommended, (a) for each, on 2026-12-30. The questions as they were put, in short:

- **M-1, `localhost`, put again.** It was put as "local databases and tools", which was too mild. A program on `localhost` that takes orders without a password, such as
  a Docker address, a debugger's port or a notebook server, lets a command **act as you, outside the sandbox**. On Linux that takes a network run you approved; on a Mac it would be every command.
  A program there that passes requests on, such as a proxy, gives a command **the internet**. A command you allowed for the thread or for good shows no card, so no warning either.
  A server a command starts can also listen on every address, so others on your network may reach it (not tried from another machine; macOS's firewall may ask or refuse).
  (a) Accept it, and say so on the approval card and to agents. (b) Refuse `localhost` but for an approved network run and the registry proxy; many test suites then need that approval. **Recommended: (a)**, as test
  suites that start a server are common. (b) is the safer choice if you run such programs.
- **M-6, the Claude token.** Saffron hands the CLI its token in an environment variable. On a Mac a sandboxed command can read that [P5], and none of the rules tried stops it [P7].
  The CLI also takes a token from a pipe, which leaves none to read in it or in its folder (2.1.358, with a made-up token and a stand-in server,
  `macos/cli_token.py`). **Not shown: what the CLI hands to a program it starts**, as none was running (corrected 2026-12-30, after the owner's answer; the code review).
  The preflight check below is the first proof of that, and part 8 can't end without it. That setting is **not in Anthropic's documentation**, so a new CLI version could drop it.
  (a) Use the pipe on a Mac for every start of the CLI; the preflight checks it for each version, with a bridge and a child running, and no turn starts if it fails.
  (b) No commands on a Mac. **Recommended: (a).** Handing over the token as now is not offered. The bridge's own secret is readable too, so the hub's check of who is calling,
  a stub on a Mac today, must be real before commands are on; so must a proxy address with a password in it be kept out.
- **M-7, your other programs' secrets.** The same holds for what you run: a key typed on a command line, and a password or key in the environment of an editor, a development server
  or a launchd job, often there because your shell exports it. What a command prints is stored and goes to the provider. **It can also leave with no approval and no card:** every command may
  reach the package registries, so a hostile package's install script could read a secret and publish it there.
  (a) Accept the reading, and on a Mac ask once per thread before a command may reach the registries. (b) Accept both, with registries as on Linux.
  (c) No commands on a Mac. **Recommended: (a).** The question is yours to answer, never the approval model's (ADR 0086). It narrows the way out; it doesn't close it, as output still goes to the provider.
- **M-8, `/tmp`.** (a) A program that writes to `/tmp` itself fails, and so does a script's plain `mktemp`; agents are told to use `TMPDIR`, and part 4 tries a `mktemp` of Saffron's as for git.
  (b) Open the Mac's shared folders, where a command could read and change what other programs left. **Recommended: (a).**
- **M-9, keys for local connections.** A local server gets its key in its environment, or in its command where Saffron doesn't know it (R-092). A command could read either.
  (a) While any local server runs, no command runs on a Mac, and the other way round. (b) Accept it. **Recommended: (a).** Local servers don't start on a Mac yet, so it costs nothing now; part 9 looks for a better way.
- **M-10, launchd.** A command can switch off a background job of yours, such as a sync, backup or security program, or switch on one you had switched off, and it stays so after a restart [S7]. No rule tried stops it.
  (a) Accept it; Saffron compares the list before and after each command, tells you what changed meanwhile, without saying for certain who did it, and offers to undo it. (b) No commands on a Mac. **Recommended: (a).**

## Consequences

- **Order:** M-6 is part of proposal 0005's part 8 (a turn), and commands must not be on in a build that lacks it. Part 5 builds the wrapper and part 4 the sweep.
- **Open, and to be probed before part 4 ends:** what a command can do through the services `system.sb` allows (`trustd`, which might fetch an address for it; `logd`; notifications; helper services
  that run outside the sandbox, refused by a rule whose effect isn't shown), with a self-test that notices when `system.sb` isn't the version probed; listening, from a second machine; app bundles, `.command` files and locked files left in the project; set-user-id programs.
- **For part 5 as well:** swapping two folders in one step (`renamex_np`; refused by hand for the project), repositories several folders deep, and the pin for a thread with no repository.
- **Not covered:** the approved network run, the registry proxy and the user's toolchain folders (parts 6 and 7); Intel; other versions of macOS.
  A small Catalyst program could start `sandbox-exec` and query it [K1]; the app itself is checked in part 4.
- **To watch:** four `dotnet build` runs in the sandbox took 22 s each and four later ones 1 to 2 s. By hand, and not explained; part 6 measures it again.
- **Rejected:** a message filter for launchd, which macOS refuses to programs that aren't Apple's [S6]; profile versions 2 and 3, which started nothing (by hand); a Linux VM (proposal 0005, section E); one `GIT_DIR` for the run.
