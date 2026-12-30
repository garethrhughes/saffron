# 0040 — The run tool, the sandbox policy and the self-test

**Date:** 2026-12-03
**Status:** Accepted, 2026-12-03: on record (ADR 0042), and point 3's residual (R-054) by the owner, option (b) ([owner review](owner-review-2026-12-03.md), item 4): Claude hides the main repository's `.git/config` from a worktree's commands, and `/mnt`, `/media` and `/srv`; until then it stands as built. Earlier: Accepted on record (ADR 0042), 2026-12-03 except point 3's residual (R-054, reads outside the home folder), which is for the owner, item 4 of the [owner review](owner-review-2026-12-03.md). Earlier: Proposed, pending review by Gareth Hughes. Built as slice 2e
([feature 0006](../features/0006-slice-2e-command-sandbox.md)); the design follows ADR 0038 and proposal 0002, which the owner
accepted; the points below are the build's reading of them, taken on the owner's behalf.
**Amends:** [0025](0025-slice-2b-permissions-and-approval.md) (one more fixed rule),
[0030](0030-git-guard-refuses-commit-and-publish.md) (the guard now holds the agent's git alone; no CLI deny rules),
[0008](0008-process-boundaries.md) (the bridge carries a second tool)
**Amended by:** [0059](0059-the-sandbox-mounts-named-toolchain-folders-read-only.md) (2026-12-08, owner: point 3's hidden
home folder gains read-only binds of the toolchain folders the user lists, with a deny list; the environment gains their
PATH entries and tool home variables); this record's own [Amended 2026-12-10](#amended-2026-12-10) section (when the rest
of a work tree is shown, the deny list and masks over every shown folder, the mount order), accepted on record (ADR 0042);
[0081](0081-git-folders-in-the-working-folder-are-read-only.md) (2026-12-23: every git folder in the working folder read-only, and
the filtered `config` in every kind of thread)
**Risks:** R-054 raised; R-029, R-031 narrowed; R-052 and Y-1 closed pending the owner (feature 0006, section 6).
2026-12-10: R-054 narrowed, R-065's mitigations grown, R-066 raised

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

## Amended 2026-12-10

Hardening built on 2026-12-09 and 2026-12-10 (commits 1d28f99, 7204efc, ad7617c, ece1b98, 2388c7e). Each point makes
point 3's policy stricter than before, so each is accepted on record ([ADR 0042](0042-what-comes-to-the-owner.md)). The
text above stands; where it differs, this section wins. "Never shown" below means the sandbox's deny list
([0059](0059-the-sandbox-mounts-named-toolchain-folders-read-only.md)) in `HOME` and in the account's home from the
password file, Saffron's own folder in home (`~/.<channel>`, every known channel) and the provider runtimes' own folders.

1. **When the rest of a work tree is shown (point 3, "a subfolder project sees its work tree read-only").** Not when the
   work tree is, holds or sits inside a never-shown folder; nor when it is or holds the home folder, another folder the
   sandbox hides, or Saffron's data folder (a worktree inside the data folder is still shown); nor when it is or sits
   inside a masked folder (it may hold one). Each check is made on the path as written and as resolved. Core decides
   first, with the sandbox's own lists (`ICommandSandbox.NeverShownAround` and `NotInsideAround`); the sandbox checks the
   same again on its own and does not rely on Core's answer.
2. **No work tree, no repository.** A command whose work tree is not shown has no repository: its git is pinned to a
   folder that never exists (as a Scratchpad's is), and no git folder, and no read-only entry outside the working folder,
   is bound. Git there reports "not a git repository" (R-066).
3. **The deny list and masks over every shown folder.** They are laid over every folder a command is shown (the working
   folder, the rest of the work tree, and the read-only entries), and over the resolved target of any denied or masked
   entry that lies outside every hidden folder and outside the sandbox's own `/tmp`, `/run`, `/dev` and `/proc`. This
   holds whether or not the user lists any toolchain folders: every policy carries the runtimes' folders and the data
   folder.
4. **Mount order.** As before up to and including the working folder; then a writable bind of each folder between the working
   folder and a mask inside it, onto itself, so that folder becomes a mount point that cannot be renamed or removed; the
   read-only entries inside the working folder; the second pass of hidden folders; every mask; and last the policy's own
   files.
5. **Links below the working folder.** A denied or masked path whose written path below the working folder passes
   through a link refuses the command (`ProtectedPathUnsafe`), as a read-only entry there already did.
6. **The self-test** also checks that each mask with something behind it on the host shows nothing inside the sandbox.

Residuals: a project the user chose that is itself a denied folder, or sits inside one, is still shown whole as the
working folder; the folders pinned in point 4 cannot be renamed or removed, but their contents can still be deleted; the
check-then-mount gap stays until bubblewrap 0.10.0 can bind by file descriptor (R-065); a folder moved out of home by a
bind mount rather than a link is not followed (R-054).

## Amended 2026-12-30

Point 3's private `/tmp` is, for an agent's own command without the network, one the thread's agents share, bound from `<data>/tmp/<thread>` ([0091](0091-a-threads-tmp-is-kept-and-plain-git-may-stand-in-a-list.md), points 1, 2 and 4, owner, security exception). The bind takes the place of the empty `/tmp` and changes no other argument. The self-test, a check, a `run` step and a run with the network keep the empty one.

## Related Decisions

[0038](0038-saffron-runs-commands-in-its-own-sandbox.md), [0041](0041-spawn-contract-9.md),
[0011](0011-thread-model.md), [0024](0024-bridge-and-hub-protocol.md)
