# 0028 — Saffron runs git itself against repositories it does not trust

**Date:** 2026-12-01
**Status:** Accepted on record (ADR 0042), 2026-12-03. R-032's residual is for the owner, item 3 of the [owner review](owner-review-2026-12-03.md). Earlier: Proposed. Taken by the architect and the developer agents while designing and building
slice 2c (O-2, O-3, D-6 to D-8, D-34, X2c-A3, X2c-A6, X2c-A12, X2c-A13, X2c-B6, X2c-I2, X2c-I7,
review fixes A1 to A3, A6 and R2-4) and **pending review by Gareth Hughes**.
**Decided by:** Gareth Hughes accepted the brief on 2026-12-01: "Accept, run overnight-style". That
is permission to design, build and review without stopping, not an answer to any point below; every
point is pending review.
**Amends / Supersedes:** refines [0012](0012-git-snapshots-and-publish.md) ("the app runs the `git`
CLI itself"): which git, with what environment and configuration, and the one place its arguments
appear. Departs, for 2c, from the plan's Alternative F ("hooks as in a terminal"): Saffron's git runs
no hook.
**Amended by:** [0032](0032-how-a-snapshot-is-made-and-when.md) (for calls on a thread's snapshot
store only: point 3's "system and global config stay" does not hold there. Since review round 1 of
slice 2d (X2d-R3, infosec F-4) a store call reads neither, with `GIT_CONFIG_GLOBAL=/dev/null` and
`GIT_CONFIG_NOSYSTEM=1`: Option B below, rejected here for the user's repositories, is adopted for
store calls alone, with the user's `core.excludesFile` handed over as a pair so their excludes are
not lost. Every filter driver in any scope is still emptied and every conversion off. Point 8's
runner gains standard input, a cap per call and the private index. Calls on the user's own
repository are unchanged; pending review)
**Amended by:** feature [0012](../features/0012-slice-3e-skills-manager.md), section 3 (the Git import of a skill, 2026-12-07;
infosec review of 3e step 2, M-1 and L-2). That clone is the one place Saffron's git reaches the network, and "no transport"
below does not hold for it alone. Its hardening: Core's check passes only a public `https://` address (no user or password);
git is told `protocol.allow=never` with only `https` allowed, no redirect, no credential helper, no hook, fsmonitor, submodule,
LFS smudge or template, `core.symlinks=false` and `transfer.fsckObjects=true`; shallow, one branch, no tags; neither the
global nor the system config is read, and `HOME` and `XDG_CONFIG_HOME` are an empty folder of Saffron's own beside the clone,
so neither `~/.gitconfig` nor curl's `~/.netrc` is found; a git older than 2.32 (which reads `~/.gitconfig` whatever
`GIT_CONFIG_GLOBAL` says) never clones, whatever the user's "Use this git anyway"; 60 s, 64 MiB and 10,000 files and folders;
the `.git` folder removed before anything reads the clone. The clone runs outside the command sandbox (R-061, for the owner).
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) (git's output is never logged; no
transport, so nothing leaves the machine) · **Risks:** R-032 raised (with its review-fix residuals),
R-037 touched; all pending the owner
**Proposal:** none; feature [0004](../features/0004-slice-2c-projects.md) sections 3 and 4.5,
checks V2c-7, V2c-8, V2c-12, and review fixes 12.3 (A1 to A3, A6, R2-4)

## Context

From 2c Saffron runs git on the user's repositories, outside any sandbox, as the user. A repository
is untrusted: its `.git/config`, the files that config includes, `config.worktree` and its
`.gitattributes` can name programs git runs (`core.fsmonitor`, hooks, filter drivers, submodules,
`diff.external`), and an agent can write into a worktree or a checkout between Saffron's git calls.
The review found three routes the first build left open: a conditional include that the top-level
scan never saw ran a filter in `worktree add` (corrections log 22); `status` descended into a nested
repository an agent planted; and git followed a `.git` link the agent could rewrite (log 24).

## Options Considered

### Option A — The user's system and global config, the repository's neutralised (O-3 a)
- **Summary:** environment from nothing; override pairs for every key that runs a program in the
  commands Saffron uses; local filter drivers emptied; includes refused.
- **Pros:** git behaves as in the user's terminal for LFS and line endings; the repository's own
  config runs nothing (V2c-7, with a positive control).
- **Cons:** a key a later git adds is not covered until listed; the user's own global config is
  trusted.

### Option B — No config at all (`GIT_CONFIG_GLOBAL=/dev/null`, `GIT_CONFIG_NOSYSTEM=1`) (O-3 b)
- **Cons:** LFS files come out as pointers, line-ending settings and the user's excludes are lost,
  for no gain against an untrusted repository, whose config is local. (Adopted later for calls on
  a snapshot store only, where content is byte-exact anyway and the excludes file is handed over:
  [0032](0032-how-a-snapshot-is-made-and-when.md) point 4.)

### Option C — Git as a terminal runs it (O-3 c)
- **Cons:** a hostile repository runs code when Saffron makes a worktree.

### Pinning: light (O-2 a), the CLI's full pin (O-2 b), or PATH each time (O-2 c)
- The full pin (stored pin, preflight, tested versions) is weight without need: git holds no secret
  in 2c and Saffron runs a handful of fixed commands. PATH each time lets an agent-writable PATH
  entry choose the program.

## Decision

> Saffron's git is one pinned binary, run only from `Saffron.Git`, with an environment built from
> nothing, the repository's configuration overridden for every key that could run a program, any
> include refused, no hook, no transport, and every command on a worktree naming its git folder and
> work tree explicitly after checking the link between them.

1. **One place (D-6, X2c-B6).** `src/Saffron.Git` (references Core only) holds every git argument
   list (`GitCommands`); `GitArgumentsTests` fails if git arguments appear elsewhere, with `GitGuard` exempt by name because it must recognise git's options in an agent's
   command and starts no process. `IGitTool` is Core's interface; the heads wire `GitTool`, Linux only
   in 2c (X2c-A6).
2. **The light pin (D-7, O-2 a, X2c-I7, D-34, X2c-I2).** Found on the captured PATH at every start,
   before the provider settings so the first preflight has git, and on the Providers card's **Check
   again**; the CLI's link-chain refusals (`FileChain`, now in Core); version 2.35.2 or later (the
   `safe.directory` fix); SHA-256 at resolve, kept in memory; the file's identity read again before
   every spawn, and a change stops all git (`git_changed`) until Check again or a restart. Nothing is
   stored. No git, or a refused one, makes every project My checkout only, with the reason.
3. **Environment and overrides (D-8, O-3 a).** Built from nothing: `PATH`, `HOME`, `XDG_CONFIG_HOME`
   when set, `LC_ALL=C`, `GIT_TERMINAL_PROMPT=0`, `GIT_NO_REPLACE_OBJECTS=1`, `GIT_EDITOR=true`,
   `GIT_OPTIONAL_LOCKS=0` on reading commands; never an inherited `GIT_*`. As
   `GIT_CONFIG_COUNT`/`KEY_n`/`VALUE_n` pairs (which beat every file): `core.hooksPath=/dev/null`,
   `core.fsmonitor=false`, `submodule.recurse=false`, `diff.ignoreSubmodules=all`, `gc.auto=0`,
   `maintenance.auto=false`, `protocol.allow=never`, `credential.helper=`, and since issue #57
   `worktree.useRelativePaths=false` (point 6 needs the absolute link); and for every filter
   driver defined in local or worktree scope, `smudge`, `clean` and `process` emptied and
   `required=false` (without it git fails the checkout). More than 64 local drivers is
   `repository_unsupported`. `--no-pager` on every call. System and global config stay (Git LFS),
   except on a call on a snapshot store (see **Amended by**).
4. **Includes refused (review A1).** Any `include.*` or `includeIf.*` key in local or worktree scope
   makes the repository `repository_unsupported` (`config_includes`): at the probe, and in the scan
   that runs before every command that could start a program (`status`, `worktree add`, `worktree
   remove`; X2c-A12). A failing scan refuses the command. A scan holds only where it is evaluated,
   and a conditional include is evaluated per worktree and branch.
5. **No checkout, then scan again (review A2).** `worktree add --no-checkout`; the new worktree's
   configuration is read with `--git-dir=<common>/worktrees/<id> --work-tree=<root>`, its drivers
   neutralised with the top level's; only then `reset --hard` fills the folder. Defence in depth
   behind point 4.
6. **Explicit folders and an intact link (review A3, R2-4).** Every command on a worktree names
   `--git-dir` and `--work-tree`; `status` runs with `--no-optional-locks --ignore-submodules=all`.
   Before inspecting or removing, `LinkIntact` checks the worktree is a folder (not a link), its
   `.git` a regular file naming its administrative folder, and that folder's `gitdir` naming it back;
   otherwise no git runs there ([0027](0027-projects-and-worktrees.md) point 6: changes unknown,
   removal by Saffron).
7. **Unsupported repositories.** Bare, `core.worktree` set, git's dubious-ownership refusal (V2c-8),
   includes, too many local drivers: My checkout only. No commits: New worktree not offered.
8. **The runner (X2c-A13).** `ArgumentList` (no shell), output capped at 1 MiB, standard error read
   only for a fixed code and never carried, logged or shown. Timeouts 5 s, `worktree add` and
   `remove` 120 s; git is killed on timeout. `KillOnParentExit` is not set: a git left by a dying app
   ends with its own command (residual for review).
9. **Saffron's only commit (X2c-A3).** The preflight canary's, in Saffron's own throwaway repository
   under the data folder, with a fixed identity, `--no-verify` and `--no-gpg-sign`. Never in a user's
   repository in 2c.
10. **No tested maximum git version (review A6).** A runtime self-test would plant and run scripts on
    the user's machine at every git upgrade; instead the hostile-repository tests
    (`A_hostile_config_runs_nothing` and the include and link tests) run per git version in CI.

## Rationale

The repository is the attacker's ground and Saffron's git is unsandboxed, so the rule is that
nothing the agent or the repository can write steers it: not its configuration (overrides, no
includes, no hooks), not which repository it reads (explicit folders, the link checked), not what
lies beneath the work tree (submodules ignored). Keeping system and global config keeps git working
as the user knows it, and the user's own config is the user's choice, as in a terminal. A light pin
gives the property that matters, that the program run is the one checked, without a second
tested-versions list.

## Consequences

- **Positive:** V2c-7's hostile repositories (hooks, `core.hooksPath`, `core.fsmonitor`, an included
  `core.fsmonitor`, required filters) run nothing through any 2c command; the review's include,
  nested-repository and rewritten-link plants run nothing; no command can reach the network.
- **Negative / trade-offs:** a repository that uses includes, `core.worktree`, or a bare layout gets
  My checkout only; Saffron's git runs no hook, so a repository relying on `post-checkout` sees a
  worktree without it; Windows and macOS get git in slice 9.
- **Risks:** R-032 residuals: a key a later git adds that runs a program; programs in the user's
  global config; a distribution git older than its version number says; no tested maximum version;
  the identity-check-to-`execve` gap and git's helpers in `exec-path`, as 2a's pin. R-037: a large
  repository's checkout cost.

## Related Decisions

- [0012](0012-git-snapshots-and-publish.md) (refined), [0027](0027-projects-and-worktrees.md),
  [0029](0029-slice-2c-spawn-contract-and-isolation-canary.md),
  [0030](0030-git-guard-refuses-commit-and-publish.md),
  [0020](0020-slice-2a-spawn-contract-pin-and-preflight.md) (the pin rules reused)
