# 0059 — The sandbox mounts named toolchain folders from the home folder, read-only

**Date:** 2026-12-08
**Status:** Accepted, owner decision: a security exception ([ADR 0042](0042-what-comes-to-the-owner.md), kind 1). Not yet
built: slice 4b, stream D or a stream C follow-up.
**Decided by:** Gareth Hughes, 2026-12-08: chose "Expose toolchains read-only" over "system installs only", "run checks
outside the sandbox" and "decide later". The points below (where the list comes from, the deny list, PATH and the tool
home variables) were designed by the main session and are accepted on record within his choice (ADR 0042).
**Amends:** [0038](0038-saffron-runs-commands-in-its-own-sandbox.md) (a command no longer sees nothing of the home
folder: it sees the folders the user listed, read-only) · [0040](0040-the-run-tool-the-sandbox-policy-and-the-self-test.md)
point 3 (the policy's "the home and data folders hidden" gains the exception below; the fixed environment gains PATH
entries and tool home variables)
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

## Related Decisions

[0038](0038-saffron-runs-commands-in-its-own-sandbox.md), [0040](0040-the-run-tool-the-sandbox-policy-and-the-self-test.md),
[0058](0058-slice-4bs-decisions.md), [0042](0042-what-comes-to-the-owner.md), [0044](0044-build-channel.md),
[0005](0005-app-data-sqlite-and-saffron-files.md)
