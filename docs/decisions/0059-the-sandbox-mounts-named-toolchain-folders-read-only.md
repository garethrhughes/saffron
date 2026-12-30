# 0059 — The sandbox mounts named toolchain folders from the home folder, read-only

**Date:** 2026-12-08
**Status:** Accepted, owner decision: a security exception ([ADR 0042](0042-what-comes-to-the-owner.md), kind 1). Built
2026-12-08 (commits ea47c47, edd28e8, 2ddaf43), as amended below.
**Decided by:** Gareth Hughes, 2026-12-08: chose "Expose toolchains read-only" over "system installs only", "run checks
outside the sandbox" and "decide later". The points below (where the list comes from, the deny list, PATH and the tool
home variables) were designed by the main session and are accepted on record within his choice (ADR 0042).
**Amends:** [0038](0038-saffron-runs-commands-in-its-own-sandbox.md) (a command no longer sees nothing of the home
folder: it sees the folders the user listed, read-only) · [0040](0040-the-run-tool-the-sandbox-policy-and-the-self-test.md)
point 3 (the policy's "the home and data folders hidden" gains the exception below; the fixed environment gains PATH
entries and tool home variables) · **Amended by:** this record's own
[Amended 2026-12-08](#amended-2026-12-08) section (what was built: where the list is stored, masks, writable folders
refused, the deny list grown, the environment), accepted on record (ADR 0042) ·
[Amended 2026-12-10](#amended-2026-12-10) (masks grown, PATH entries that resolve into writable folders left out, masks
mounted last), accepted on record (ADR 0042)
**Privacy:** screening all No: no new data class, no new processor, nothing new leaves the machine by Saffron's own
action. Noted: files in the folders the user lists become readable by agent commands, and a command's output reaches the
model and the provider as any command's does (ADR 0040, point 4), so a command that prints a listed file sends it there.
**Risks:** R-065 raised and accepted by the owner; R-054 widened by this exception (its residual "reads outside home"
now has a user-chosen part inside home too)
**Feature:** [0016](../features/0016-slice-4b-the-other-blocks.md) (stream C found it)

## Context

Slice 4b stream C built workflow `run` steps, which run a project command (`project.commands.<name>` from
`.saffron/commands.yml`, [0058](0058-slice-4bs-decisions.md) points 5 and 6) through Saffron's command sandbox: bwrap and
seccomp, the home folder hidden, no network, a fixed PATH. Run once on this repository, `project.commands.check`
(`dotnet restore --locked-mode && dotnet build --no-restore && dotnet test …`) exited 127, "dotnet: command not found":
`dotnet` is `~/.dotnet/dotnet`, node is an asdf shim under `~/.asdf`, and the NuGet cache `~/.nuget/packages` is hidden
too. So the shipped "Build with review" workflow cannot run its check on a typical developer's machine, and an agent's
own `run` tool call cannot build either.

## Options Considered

### Option A — System installs only
- **Summary:** Keep the home folder hidden; commands find only toolchains installed under `/usr` or `/opt`.
- **Pros:** No change to the policy; nothing in home is ever readable.
- **Cons:** Most developers install .NET, node and the like per user (`~/.dotnet`, asdf, nvm, rustup); the check fails
  for them, and the shipped workflow is broken out of the box.

### Option B — Run checks outside the sandbox
- **Summary:** A workflow `run` step runs as the user, unsandboxed.
- **Pros:** Everything the user's shell finds is found.
- **Cons:** A repository's `commands.yml` and its build scripts (`Makefile`, `package.json`, MSBuild targets) run with
  the user's full rights, network included; the one-sandbox rule of ADR 0038 breaks.

### Option C — Expose named toolchain folders read-only (chosen)
- **Summary:** The sandbox binds folders the user lists from the home folder, read-only; the rest of home stays hidden.
- **Pros:** The check runs; writes stay held to the thread's folder; no network; one sandbox for every command.
- **Cons:** Agent commands can read what is in the listed folders (SDKs, package caches, possibly private packages).

### Option D — Decide later
- **Summary:** Leave the gap open.
- **Cons:** "Build with review" stays unusable on the owner's own machine.

## Decision

> The sandbox may bind named toolchain folders from the user's home folder into every command, read-only. The list
> comes only from the user's own settings; a deny list of credential and Saffron folders can never be bound.

1. **Where the list comes from.** Only the user's own settings (Saffron's settings, stored under `~/.saffron`). Never a
   project file: a project's `commands.yml`, or any other file in a repository, cannot add a folder, so a cloned
   repository cannot bind `~/.ssh`. Saffron detects and offers defaults: `~/.dotnet`, `~/.nuget/packages` and `~/.asdf`
   (with its shims), where they exist. They are shown to the user, who can remove any of them or add others.
2. **How they are bound.** Read-only bind mounts only, each at its own path. Everything else in the home folder stays
   hidden; there is still no network; the thread's folder (and the private `/tmp`) is still the only writable place. A
   link inside a listed folder that points elsewhere in home resolves inside the sandbox, where its target is hidden.
3. **The deny list.** These can never be bound, even if listed: `~/.ssh`, `~/.gnupg`, `~/.aws`, `~/.config`, `~/.docker`,
   `~/.kube`, `~/.netrc`, `~/.git-credentials`, the keyrings (`~/.local/share/keyrings`), `~/.claude` (the CLI's
   credentials, R-014), `~/.nuget/NuGet` (feed credentials in `NuGet.Config`), `~/.npmrc`, Saffron's own data folder and
   `~/.saffron` (each per channel, from `AppIdentity`, [0044](0044-build-channel.md)), and the home folder itself. A listed
   folder that is one of these, contains one, or is (or passes through) a link that resolves into one is refused with a
   reason the settings show. Paths are resolved and checked when each command's mounts are built, not only when the
   list is saved. The deny list lives in `src/Saffron.Sandbox` and may grow by record; it never shrinks without the owner.
4. **The environment.** PATH inside the sandbox gains the listed folders' bin directories (for example `~/.dotnet` and
   the asdf shims) ahead of the fixed system PATH. Tool home variables point at writable scratch inside the sandbox
   (for example `DOTNET_CLI_HOME`). `NUGET_PACKAGES` names the read-only cache; no writable fallback package folder is
   given, so a restore that needs a package not in the cache needs the network and fails, as it did before.
5. **Scope.** It applies to every command the sandbox runs, an agent's `run` tool call and a workflow `run` step alike:
   they share one sandbox and one policy.
6. **Where it is built.** Slice 4b, stream D or a stream C follow-up. The bind arguments, the deny list and the path
   checks stay in `src/Saffron.Sandbox`, the only place bwrap arguments appear (`SandboxPlacementTests`). The settings
   screen that shows and edits the list is UI work against the design; until the designer answers, the list is the
   detected defaults, shown as a placeholder.

## Rationale

The owner chose to make the check runnable without weakening the sandbox's two strongest properties: no network, and
writes held to the thread's folder. Only reads widen, and only to folders the user named, never ones a repository named,
which is the line between this and R-057's untrusted project files. The deny list makes the worst listing mistakes
(binding home, or a folder holding keys) impossible rather than discouraged.

## Consequences

- **Positive:** `project.commands.check` and an agent's builds can run on a machine with per-user toolchains; "Build with
  review" works out of the box where `~/.dotnet` and a filled package cache exist.
- **Negative / trade-offs:** agent commands can read the listed folders; what they print reaches the model and the
  provider. A restore that needs a package missing from the cache still fails (no network). Toolchains in a folder on
  the deny list (for example one under `~/.config`) cannot be bound and must be moved or installed elsewhere. asdf finds
  a version from `.tool-versions` in the working folder and its parents; the user's `~/.tool-versions` stays hidden, so a
  project with no `.tool-versions` of its own may find no version.
- **Risks:** R-065 (reads of the listed folders, a package cache's private packages among them). A deny-list miss (a
  credential store not named) is bound if the user lists a folder holding it; the reason the list is user-set only. A
  link swapped between the check and bwrap's mount is a check-then-use gap, narrowed by resolving at each command's mount
  time and by the folders being the user's own. The probes must cover: a listed deny-list folder, a folder containing
  one, a link into one, home itself, and a write into a listed folder (all refused).

## Amended 2026-12-08

What was built (commits ea47c47, edd28e8, 2ddaf43). The owner's decision above stands as written; these points correct
it to match the build. Each is stricter than the owner's choice of 2026-12-08 or a correction of fact, so each is
accepted on record by the orchestrator ([ADR 0042](0042-what-comes-to-the-owner.md)).

1. **Storage (corrects point 1).** The list is not stored under `~/.saffron`: settings live in app data and `~/.saffron`
   holds definitions ([0005](0005-app-data-sqlite-and-saffron-files.md)). It is the SQLite `setting` table in the
   app-data folder, key `sandbox.toolchain_folders`. Unset means the detected defaults (`~/.dotnet`, `~/.nuget/packages`,
   `~/.asdf`, those that exist), looked for on each read. Once the user changes the list it stays explicit, even when
   empty. A stored value that cannot be read gives no folders and a problem shown in Settings, never the defaults. It is
   still never a project file.
2. **Masks (new).** Inside any listed folder these are hidden, on both the listed and the resolved form of the path: the
   folder `~/.dotnet/corefx` (the .NET user certificate store, private keys included; infosec found it as a High in the
   default list) by an empty tmpfs, and the files `.cargo/credentials`, `.cargo/credentials.toml`,
   `.gradle/gradle.properties`, `.m2/settings.xml`, `.m2/settings-security.xml`, `.terraform.d/credentials.tfrc.json`,
   `.gem/credentials`, `.pub-cache/credentials.json`, `.android/adbkey` and `.android/debug.keystore` by an empty
   read-only file. A listed folder inside a masked one is refused. The mask list lives in `src/Saffron.Sandbox`
   (`ToolchainFolders`) and may grow by record. Residual: asdf's per-version npm global config
   (`~/.asdf/installs/nodejs/<version>/etc/npmrc`) is not masked.
3. **Folders commands can write (new).** A listed folder that is, is inside, leads into or holds a registered project
   folder, the worktree root, the Scratchpad or the command's working folder is refused, so a read-only bind can never
   cover a place commands write. The check-then-mount (TOCTOU) gap of *Consequences → Risks* stays open: closing it with
   `--ro-bind-fd` needs bubblewrap 0.10.0 (0.6.3 backport), newer than Saffron's 0.5.0 minimum. Refusing writable
   folders narrows it: a command cannot swap a link inside a folder it cannot write.
4. **The deny list (adds to point 3).** Also denied: `~/.azure`, `~/.pki`, `~/.password-store`, `~/.mozilla`,
   `~/.thunderbird`, `~/.var/app`, `~/snap`, `~/.microsoft`, `~/.minikube`, `~/.oci`, `~/.vault-token`; Saffron's own
   folders for every known channel, not only the running one (`~/.saffron`, `~/.saffron-dev`, `~/.local/share/<channel>`,
   each channel's data folder). `~/.claude` is not named in the sandbox, because vendor words stay in the provider
   adapter: it is denied through the adapter's runtime folders, `SpawnContract.LoginDirectories`, under both `$HOME` and
   the password file's home. A path containing `:` is refused. Only folders strictly inside the home folder may be
   listed. A refused folder is left out, with its reason shown in Settings, and the command still runs.
5. **The environment (makes point 4 exact; the two folders moved, 2026-12-30 below).** With any folder bound: `DOTNET_CLI_HOME=/tmp/saffron-tool-home`,
   `XDG_RUNTIME_DIR=/tmp/saffron-runtime` (mode 0700, made by bwrap; .NET's named-mutex files need it),
   `DOTNET_CLI_TELEMETRY_OPTOUT=1`, `DOTNET_NOLOGO=1`, `DOTNET_GENERATE_ASPNET_CERTIFICATE=false`. `DOTNET_ROOT` is set
   to a listed folder that holds `dotnet`; `NUGET_PACKAGES` to a listed `~/.nuget/packages`. PATH gains, for each listed
   folder in list order, the folder itself if it holds a program, then its `shims` and `bin`, all ahead of the fixed
   PATH.
6. **The self-test and other heads.** The sandbox self-test runs with the user's list. The Windows and macOS head does
   not register the toolchain settings (commands are paused there, [0038](0038-saffron-runs-commands-in-its-own-sandbox.md)).
7. **Status (replaces point 6's "where it is built").** Built 2026-12-08. Feature 0016's AC-15, this repository's
   `check` in the sandbox, passes. It needed changes to this repository's own `.saffron/commands.yml` (commit 2012f4d:
   no MSBuild nodes, NuGet audit off in the sandboxed restore only, `Category=Host` tests left out, a whitespace-only
   format check; CI keeps the full set) and a repository `.tool-versions`. Neither is a change to the sandbox policy.

## Amended 2026-12-10

Part of the sandbox hardening of 2026-12-09 and 2026-12-10 (commits 1d28f99, 7204efc, ad7617c, ece1b98, 2388c7e; the
policy points are in [ADR 0040's Amended 2026-12-10](0040-the-run-tool-the-sandbox-policy-and-the-self-test.md#amended-2026-12-10)).
The 2026-12-08 points stand; these make them stricter, so each is accepted on record
([ADR 0042](0042-what-comes-to-the-owner.md)).

1. **Masks (adds to 2026-12-08 point 2).** Also masked: the files `.cargo/config`, `.cargo/config.toml`,
   `.gradle/init.gradle` and `.gradle/init.gradle.kts`, and the folder `.gradle/init.d`. **User-visible:** the user's own
   user-wide Cargo and Gradle settings no longer apply inside commands; a build that relies on them (a registry, a
   mirror, an init script) behaves as it would without them.
2. **PATH (narrows 2026-12-08 point 5).** A listed folder's `shims` or `bin` that resolves into a folder commands can
   write, or holds one, or cannot be resolved, is left off PATH.
3. **Mount order.** Masks are laid over every folder a command is shown, not only the listed toolchain folders, and are
   the last of the mounts but for the policy's own files, so no later bind can uncover one. The self-test checks each mask
   that has something behind it on the host.

Residuals, carried in R-065: asdf's per-version npm global config is still not masked; the check-then-mount gap stays
until bubblewrap 0.10.0.

## Amended 2026-12-30

`DOTNET_CLI_HOME` and `XDG_RUNTIME_DIR` (2026-12-08, point 5) name `/run/saffron/home` and `/run/saffron/runtime`, each made by bwrap with mode 0700 and empty for every command ([0091](0091-a-threads-tmp-is-kept-and-plain-git-may-stand-in-a-list.md), point 3). `/tmp` is now kept for a thread's agents, and what one left there must not steer a later command's tools.

## Related Decisions

[0038](0038-saffron-runs-commands-in-its-own-sandbox.md), [0040](0040-the-run-tool-the-sandbox-policy-and-the-self-test.md),
[0058](0058-slice-4bs-decisions.md), [0042](0042-what-comes-to-the-owner.md), [0044](0044-build-channel.md),
[0005](0005-app-data-sqlite-and-saffron-files.md)
