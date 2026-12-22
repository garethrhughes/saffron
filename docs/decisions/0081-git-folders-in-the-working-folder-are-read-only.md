# 0081. Every git folder in the working folder is read-only to a command, and no command reads its repository's settings whole

**Date:** 2026-12-23
**Status:** Accepted on record ([0042](0042-what-comes-to-the-owner.md)): each point is stricter than before, and nothing the user approves
changes. The wording in point 6 is provisional.
**Amends:** [0030](0030-git-guard-refuses-commit-and-publish.md) points 1(3), 1(4) and 8, corrected;
[0040](0040-the-run-tool-the-sandbox-policy-and-the-self-test.md) point 3 and its amendment of 2026-12-03 (R-054 option (b), from worktrees to
every thread). **Related:** [0067](0067-the-sandbox-allows-unix-sockets-and-agents-are-told-about-it.md) (the walk),
[0068](0068-commands-may-reach-the-network-per-run-and-registries-through-a-proxy.md) (network runs).
**Privacy:** screening all No: no new data is read into Saffron's store, shown, logged or sent; a command sees less than before. Logs hold
counts only; the path of a `.git` at fault goes to the user's row alone. **Risks:** R-003 rewritten and waiting for the owner, who has not
accepted it as it now reads; R-034 and R-054 narrowed.

## Context

An infosec review, by reading, found two statements in the records that the code did not bear out. Both were reproduced on 2026-12-23
with the real bwrap and throwaway repositories, and are now tests (`NestedRepositoryProbeTests`).

1. 0030 says a command writes to no git folder. Only the thread's own repository's git folders were bound read-only. A separate repository
   inside the working folder, or any repository in a project folder that is not one itself, could be written.
2. 0030 gives "no network" as part of what stops a push. Since 0068 a run the user approves may have the network. In a My checkout or a
   subfolder project's thread, a command also read the repository's `config` whole, where a remote's address can hold a token. A worktree's
   commands already read only the settings git needs.

## Options considered

- **Git folders: refuse a command in a folder that holds another repository.** Simple, and stops ordinary work in any project with
  submodules.
- **Git folders: a second walk for them.** The walk for sockets already lists every entry before every command; a second doubles its time.
- **Git folders: found by the same walk, bound read-only (chosen).**
- **Settings: hide `config`.** Git then takes the wrong format, or reports no repository.
- **Settings: the filter worktrees have (chosen).**

## Decision

1. **Every git folder below the working folder when a command starts is bound read-only.** The walk for sockets finds them:
   each `.git` folder, in any case; each `.git` file, and the folder it names when that is in the working folder (a submodule, a linked
   worktree, a separate git folder); each bare repository, known as git knows one, by `HEAD`, `objects` and `refs`, with any `.git` in it. The working folder
   itself stays writable where its own `.git` is the thread's: git reads that first. The walk's limits and
   refusals are unchanged, and it follows no link. A hidden folder's repositories stay hidden.
2. **Each folder between the working folder and a git folder is bound onto itself**, writable, as the folders above a mask are (0040, amended
   2026-12-10, point 4). Otherwise a command could move a repository away and put another in its place.
3. **What is mounted is what was looked at.** Each git folder and each folder above it is opened step by step from the working folder, no
   step through a link, and bwrap mounts from the open descriptors (`--ro-bind-fd`, `--bind-fd`), which it closes: a command has none of them.
   A folder swapped for a link meanwhile is not followed, and the sandbox is started again from a new look (0080). bwrap older than 0.10.0
   has no such option and mounts by path, with the gap R-065 already records for every other bind.
4. **It fails closed.** The command is refused when a `.git` is a link, when a `.git` file cannot be read or leads through a link in the
   working folder, when a path is not plain text, and past 500 git folders (or 1,800 mounts for them in all).
5. **A repository's settings are shown only as git needs them, in every kind of thread**: its own, in a My checkout and in a subfolder
   project as in a worktree; those of every repository in the folders the walk covers, submodules' included; and those kept in the thread's
   git folder when it is outside the working folder, for which its `modules` and `worktrees` are walked too, within the same limits: a
   submodule with a relative address takes its parent's, token and all. The filter is
   `CommandPolicy.RepositoryConfigKept`, unchanged. `git status`, `diff` and `log` work, with SHA-256 and sparse checkouts too. A file is laid
   only over a place the command sees.
6. **Words (provisional).** `git_folder_unsafe`: "Saffron didn't run this command: it couldn't protect every git repository inside this
   thread's folder. A .git in it is a link, can't be read, or has a name Saffron can't use. The file tools still work." The user's row goes on
   "It is at: " and the path, hidden characters replaced and cut to 120; the agent and the log are not told it (as 0067's socket holder).
   `too_many_git_folders`: "Saffron didn't run this command: this thread's folder holds more git repositories than Saffron can protect (about
   500). The file tools still work." The agents' preamble says that no git folder already in the working folder can be written.
7. **The file tools refuse a git folder that has no `.git` in its path**: a path at or below a folder of the working folder that holds `HEAD`
   and either `objects` and `refs` or a `commondir`, which is all git accepts as one, whether it stands alone or a `.git` file names it.
   Reads too, as for `.git`, and in the same words. A search of a folder above one is not refused, nor ends the turn, for listing it.

## Cost

Measured on 2026-12-23, on a busy machine. The search adds about 50 ms to a walk of 414,686 entries that takes about 860 ms (6%). bwrap
takes longer over each mount than the last, so the mounts cost more than the search. A whole command, median of 5:

| Repositories in the folder | 0 | 1 | 15 | 50 | 100 | 200 | 500 |
|---|---|---|---|---|---|---|---|
| Time | 13 ms | 13 ms | 33 ms | 104 ms | 267 ms | 824 ms | 4.3 s |

## Consequences

- **What an agent sees** when such a write is refused is the program's own error: git's "Unable to create '…/.git/index.lock': Read-only
  file system", or "Device or resource busy" from `mv` and `rm`. The command itself runs.
- **Still works:** a repository made during the run can be committed to, configured, cloned, moved and removed; every other file of a nested
  repository can be written.
- **No longer works in a command:** a tool that updates a repository an earlier command or the user left in the folder (CMake's
  FetchContent, a source install by Composer or SwiftPM, `terraform init -upgrade`), and `rm -rf` of a folder that holds one: a test that
  leaves its repository in the project, not in `/tmp`, cannot remove it next time. The user can. `git submodule update` was refused already.
- A folder above a nested repository cannot be renamed, and a rename or hard link across its edge fails with "Invalid cross-device link";
  `mv` copies instead.
- In My checkout, `git remote -v` lists nothing and `git status -sb` names no upstream, as in a worktree. A tool that reads the remote's
  address from `.git/config` finds none.
- **A project that uses `.git` links by design runs no commands**. The row says which link stopped it.
- An agent can no longer read or edit a bare repository a project keeps as a test fixture with its file tools; a command can read it.
- **What is left, to write** (R-034): a repository planted in a folder that had none; a hooks folder in the tree that a nested repository's
  settings name, or that its `.git/hooks` is a link to.
- **What is left, to read** (R-054): only `config` is filtered. A `config.worktree`, a `config` that is itself a link, a file the settings
  include and a backup of `config` are shown as they are, and so is every other file of a git folder. Checked with git 2.53.0 and an address
  holding a token: `clone`, `fetch` and `pull` take the token out of what they write to `FETCH_HEAD`, the merge message and a clone's reflog,
  but **`git pull <address>` writes the whole address, token included, to the reflog** (`logs/HEAD` and `logs/refs/heads/<branch>`), for a
  fast-forward, a merge and a rebase. A pull by a remote's name does not. A file-tool
  search from a folder above a bare repository reads its files.

## Related Decisions

[0030](0030-git-guard-refuses-commit-and-publish.md), [0038](0038-saffron-runs-commands-in-its-own-sandbox.md),
[0040](0040-the-run-tool-the-sandbox-policy-and-the-self-test.md), [0067](0067-the-sandbox-allows-unix-sockets-and-agents-are-told-about-it.md),
[0068](0068-commands-may-reach-the-network-per-run-and-registries-through-a-proxy.md),
[0080](0080-a-host-socket-that-closes-as-a-command-starts.md)
