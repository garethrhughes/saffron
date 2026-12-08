# 0040 — The run tool, the sandbox policy and the self-test

**Date:** 2026-12-03
**Status:** Accepted, 2026-12-03: on record (ADR 0042), and point 3's residual (R-054) by the owner, option (b) ([owner review](owner-review-2026-12-03.md), item 4): Claude hides the main repository's `.git/config` from a worktree's commands, and `/mnt`, `/media` and `/srv`; until then it stands as built. Earlier: Accepted on record (ADR 0042), 2026-12-03 except point 3's residual (R-054, reads outside the home folder), which is for the owner, item 4 of the [owner review](owner-review-2026-12-03.md). Earlier: Proposed, pending review by Gareth Hughes. Built as slice 2e
([feature 0006](../features/0006-slice-2e-command-sandbox.md)); the design follows ADR 0038 and proposal 0002, which he
accepted; the points below are the build's reading of them, taken on his behalf.
**Amends:** [0025](0025-slice-2b-permissions-and-approval.md) (one more fixed rule),
[0030](0030-git-guard-refuses-commit-and-publish.md) (the guard now holds the agent's git alone; no CLI deny rules),
[0008](0008-process-boundaries.md) (the bridge carries a second tool)
**Amended by:** [0059](0059-the-sandbox-mounts-named-toolchain-folders-read-only.md) (2026-12-08, owner: point 3's hidden
home folder gains read-only binds of the toolchain folders the user lists, with a deny list; the environment gains their
PATH entries and tool home variables)
**Risks:** R-054 raised; R-029, R-031 narrowed; R-052 and Y-1 closed pending the owner (feature 0006, section 6)

## Context

ADR 0038 moved every command into a sandbox Saffron owns. The build had to fix how a command reaches Core, how it is
decided, what the sandbox lets it see, and what happens where the sandbox cannot run.

## Options Considered

- **The CLI asks `approve` for `run`, then calls it.** Two round trips per command and a decision outside the call.
- **The policy allows `run`; Core decides inside the call (chosen).** C-3 showed the CLI never calls `approve` for an
  allowed tool; the call carries the tool-use id in `_meta`, so the tripwire still ties it to the stream.
- **A failed self-test fails the turn** (as 0023 point 7 did) **or refuses each command (chosen):** file tools keep
  working, the agent is told why.

## Decision

1. The bridge offers `run` (`command`, `description`, `timeout`) beside `approve`; frame protocol 2 carries the tool's
   name, the call's `_meta` and `isError`. Core's command tool keeps the name `Bash`, so stored Always-allow rules hold
   (P-5) and the UI is unchanged.
2. Core decides a `run` call as any call, with `fixed:sandbox_unavailable` after the verdict and flag rules and before
   the git guard and the thread's rules. On allow it runs the command through `ICommandSandbox`.
3. The policy: the working folder writable, a private `/tmp`; the git dir, common dir, tree hooks and (in a project) the
   work tree's `.git` read-only; the home and data folders hidden; a fixed environment with slice 2c's git pin; no
   network (P-6); no `AF_UNIX` sockets (P-4); the pid namespace ends every process of a command. A protected path inside
   the working folder is never followed through a link and is bound from its top step; a link or a missing top refuses
   the command (`protected_path_unsafe`). Commands in overlapping folders run one at a time. A subfolder project sees its
   work tree read-only. With no home folder known, no command runs.
   Residual: reads outside the home folder stay open, read-only (R-054).
4. The folder carries over within a turn; nothing else does. The record keeps the whole output up to 4M characters;
   the model gets at most 30,000.
5. A self-test once per app session; a failure refuses every command with the reason in words and asks for no system
   change. macOS and Windows have no sandbox: every command is refused (`unsupported_platform`).
6. Supersedes [0023](0023-slice-2b-spawn-contract.md) point 7: `RunErrorKind.SandboxUnavailable` is no longer produced
   and there is no AppArmor fix to point at.

## Rationale

The decision path, card and rules are slice 2b's unchanged; the sandbox is a step after allow. Refusing per command keeps
a thread useful on a machine without bwrap.

## Consequences

- **Positive:** commands run on default Ubuntu (live tests, feature 0006 section 6). Stop ends every process.
- **Negative:** Saffron owns the filter and binds (R-054). Output is not yet live in a command tab.
- **Owed:** C-1, C-2, C-4 on other distributions, C-7; the refusal card's design.

## Amendment, 2026-12-03: R-054 option (b) and issue #2 built

Point 3's policy gains three things, accepted on record (ADR 0042); the owner chose (b) for R-054 (item 4):
`/mnt`, `/media` and `/srv` are hidden like the home folder where they exist; in a worktree thread the main repository's
`config` is covered by a read-only file holding only its format version, the file-system `core` settings and the
`extensions`, so git status, log and diff still work and no remote URL is readable; and the CLI's empty placeholder files
made this turn are left out of the agent's `git status` through `core.excludesFile` (command scope) naming a read-only file
in the sandbox's `/run`. A listing still shows them: the run tool's description says they are the runtime's
([feature 0006](../features/0006-slice-2e-command-sandbox.md), section 9).

## Related Decisions

[0038](0038-saffron-runs-commands-in-its-own-sandbox.md), [0041](0041-spawn-contract-9.md),
[0011](0011-thread-model.md), [0024](0024-bridge-and-hub-protocol.md)
