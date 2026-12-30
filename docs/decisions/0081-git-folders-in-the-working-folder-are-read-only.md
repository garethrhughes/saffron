# 0081. Every git folder in the working folder is read-only to a command, and no command reads its repository's settings whole

**Date:** 2026-12-23
**Status:** Accepted by the owner (Gareth Hughes), 2026-12-23, point 10 included, as a security exception: "yes to all". It is stricter than
before at each point, and changes what an agent can do in a thread: a repository an earlier command left in the folder cannot be changed or
removed by a later one ([Consequences](#consequences)). **Point 10** takes most of this away for threads in a worktree or the Scratchpad. The
wording in points 6, 10 and 11 is provisional. Point 11 came later the same day and is accepted on record, not by the owner.
**Amends:** [0030](0030-git-guard-refuses-commit-and-publish.md) points 1(3), 1(4) and 8, corrected;
[0040](0040-the-run-tool-the-sandbox-policy-and-the-self-test.md) point 3 and its amendment of 2026-12-03 (R-054 option (b), from worktrees to
every thread). **Related:** [0067](0067-the-sandbox-allows-unix-sockets-and-agents-are-told-about-it.md) (the walk),
[0068](0068-commands-may-reach-the-network-per-run-and-registries-through-a-proxy.md) (network runs).
**Privacy:** screening all No: no new data is read into Saffron's store, shown, logged or sent; a command sees less than before. Logs hold
counts only; the path of a `.git` at fault goes to the user's row alone. **Risks:** R-003 rewritten, and accepted by the owner
as it now reads (2026-12-23); R-034 and R-054 narrowed, with point 10's part accepted the same day.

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
   A folder swapped for a link meanwhile is not followed. One swapped or removed as the command starts, or a settings file or reflog
   that is laid over, starts the sandbox again from a new look, as a closed socket does and only while nothing has run (0080). bwrap older than 0.10.0
   has no such option and mounts by path, with the gap R-065 already records for every other bind.
4. **It fails closed.** The command is refused when a `.git` is a link, when a `.git` file cannot be read or leads through a link in the
   working folder, when a path is not plain text, when a repository's `config` is larger than 1 MiB, and past 500 git folders or 1,800 mounts for git in all.
   Repositories each in a folder of their own are four mounts each, and meet the second limit first, at 450.
5. **A repository's settings are shown only as git needs them, in every kind of thread**: its own, in a My checkout and in a subfolder
   project as in a worktree; those of every repository in the folders the walk covers, submodules' included; and those kept in the thread's
   git folder when it is outside the working folder, for which its `modules` and `worktrees` are walked too, within the same limits: a
   submodule with a relative address takes its parent's, token and all. The filter is
   `CommandPolicy.RepositoryConfigKept`, which now also keeps which submodules are active (`git submodule status` showed an initialised
   one as not initialised). `git status`, `diff` and `log` work, with SHA-256 and sparse checkouts too. A file is laid
   only over a place the command sees.
6. **Words (provisional).** `git_folder_unsafe`: "Saffron didn't run this command: it couldn't protect every git repository inside this
   thread's folder. A .git in it is a link, can't be read, or has a name Saffron can't use. The file tools still work." The user's row goes on
   "A .git in this thread's folder is in the way." and its path, quoted, quote marks and hidden characters replaced, whole up to 1,024 characters and cut at the end past that (ADR 0080, point 7); the agent and the log are not told it (as 0067's socket holder).
   `too_many_git_folders`: "Saffron didn't run this command: this thread's folder holds more git repositories than Saffron can protect (about
   500). The file tools still work." The agents' preamble says that no git folder already in the working folder can be written; point 10 has its words for each kind of thread.
7. **The file tools refuse a git folder that has no `.git` in its path**: a path at or below a folder of the working folder that holds `HEAD`
   and either `objects` and `refs` or a `commondir`, which is all git accepts as one, whether it stands alone or a `.git` file names it.
   Reads too, as for `.git`, and in the same words. A Glob, or a Grep that lists names, of a folder above one is not refused, nor ends the
   turn.
8. **A reflog is shown without the user name and password of any address in it.** `git pull <address>` writes the address whole to
   `logs/HEAD` and `logs/refs/heads/<branch>`. Each reflog of every repository in point 5, linked worktrees' included, is looked through
   before each command, 64 KiB at a time. One with such an address, whatever its scheme, is laid over read-only with a copy that lacks only
   what stands before the last `@` ahead of the first `/`, `?`, `#` or white space, in the message part of its lines (a quote in a password
   ends nothing: git sends it as it stands, checked with git 2.53.0); ids, names, times and the number of lines are the same, so `git reflog`,
   `HEAD@{1}` and `git stash list` work. No other reflog is laid over. One that cannot be read, or is larger than 16 MiB, is shown empty.
   Past 20,000 reflogs, 256 MiB of them, or 200 laid over, and where a reflog's name is not plain text, the repository's whole `logs` folder
   is shown empty. The command is not refused for any of this. One that names `reflog`, `stash` or `@{` while a repository's reflogs are
   shown empty is told so in its result, as `git stash list` would print nothing (provisional): "Saffron hid a repository's history log
   (reflog) from this command, as it couldn't check all of it for passwords. git reflog and git stash list may print nothing, but a stash may
   still exist." A script that runs them is not told.
9. **A Grep does not search git folders.** The CLI's search passes `.git` folders over, but hands the call's `glob` to ripgrep after its own
   rule, and the last match decides: `*`, `**/*` and `src/**` brought them back. Saffron's answer to the permission request may carry a changed
   input, so every Grep with a `glob` is allowed with ` !.git` after it: the search runs, in a clean project too, without git folders.
   Proven with CLI 2.1.332, 2.1.334, 2.1.335 (the three Saffron lists as tested), 2.1.347, 2.1.353, 2.1.354 and 2.1.355, each with its own
   ripgrep and a stand-in for the model on the machine. **On any other version** a Grep with a `glob` that is not of file types only is refused,
   until that version is tried (M-B7, [feature 0003](../features/0003-slice-2b-permissions.md), section 12) and joins the list
   (`ClaudeCodeProvider.LeavesOutGitFolders`). The agent is told (provisional): "Saffron hasn't checked this version of Claude Code for this
   kind of search, so it was refused. Name file types in it, as in **/*.cs." Core decides that input, and
   the call's row shows it: "alpha in * !.git" (provisional); after file types only, where it changes nothing, the row leaves ` !.git` out; of a
   long one the pattern is cut, not the filter. A glob that starts with `!` says what to leave out, and is not refused for naming `.git`. The CLI checks a changed input against the tool's schema and refuses one it can't read. **If a CLI ignored the change**,
   a result that names a file in a git folder is a breach: the turn is killed, the result not shown and the session dropped, as for any call that
   ran outside the policy; not so of a search of one file that may be read, whose lines come without a name. That stops the turn after the
   search; it can't take back what the CLI has already sent to the model.
   A Grep of a folder that holds a bare repository, whose files are searched as any others, is refused when that repository's `config` or
   reflogs hold a user name, a password or an `extraHeader`; one without is a project's own to search. A `glob` of file types (`**/*.cs`)
   reaches neither file and is not looked at. The agent is told (provisional): "This search would reach a git folder, which is out of an
   agent's reach in Saffron. Name file types in it, as in **/*.cs, or search a folder that holds no git folder."
10. **A thread's own repositories stay its own.** In a thread in the Scratchpad or in its whole worktree, later commands may change,
    move and remove a git folder, a `.git` file or a bare repository that one of the thread's commands made (`OwnRepositories`):
    - It is the thread's own if its identity (device, inode, time of birth) was not there when the command started, it was born after that,
      and the command ended by itself with a known status. After a timeout, a Stop, a refusal or a lost status
      nothing that command made is the thread's, then or later, and what was known before it is left exactly as it was: the next start
      compares it as always, so one nothing touched stays the thread's, and one the stopped command touched, even by git refreshing its
      index, is read-only until the user removes it. The same holds when Saffron's own look after a command fails. Where the file system
      keeps no time of birth, the thread has none. No program can set that time, or the time of a change.
    - It stays so only while nothing else changes it: every entry in it by path, kind, mode, device, inode, size, and the times of its content
      and of its last change. No content is read. Looked at after each command before the folder is let go, and again as the next one starts,
      while the folder is held. At most 5,000 entries for all the thread's own together; those past that, in order of path, are protected.
    - **The look comes only once everything the command started has ended** (issue #91, 2026-12-25; accepted on record). bwrap ends with its program, and
      only then does the kernel end what that left in the background, which can still change a repository after the look: the thread's own was then
      protected from it. Seen once, in a test whose git had its automatic maintenance on (`git commit` leaves a `git maintenance run --detach`);
      Saffron turns that off for commands, but any other program can leave something. `SandboxInit` holds the first process of the command's
      namespace by a pidfd and waits for it, 5 s at most, after every command, timed out and stopped ones too. Past that the folder is let go all the
      same, with a warning in the log, and what is left can still change files: a repository it changes is then protected. On a Stop, Saffron holds and kills
      that process first and bwrap after it: a bwrap killed before its program began would leave it to run alone, or waiting for ever. When Saffron
      has not held it within 1 s, bwrap is killed anyway, with a warning in the log, and the command can then, rarely, go on alone in the sandbox. If
      Saffron itself dies in that moment, the command can still go on alone, in the sandbox: the pipe that holds it back closes, which bwrap takes for
      "go" (R-054). About 2 ms a command. Without a pidfd (Linux before 5.3) nothing is held: what was left can go on for a moment, and a Stop just as
      a command starts can leave the command running.
    - Each place is judged by itself: an older repository in a new one stays protected, with the folders above it, and a new `.git` file does not
      make the folder it names the thread's.
    - The thread's own gets no mount at all: its settings and reflogs are as the thread's commands left them.
    - It is known in memory only, for that thread. Another thread, and Saffron started again, protect it.
    - **My checkout and a project in a subfolder of its repository stay strict**: that folder is the user's.
    - Words (provisional). Strict threads' agents are told: "A git repository left in this folder by an earlier command can't be changed,
      moved or removed by a later one. Make and remove it in the same command, or put it in /tmp. Otherwise, ask the user to
      remove it." (since 2026-12-30: `/tmp` is kept, [0091](0091-a-threads-tmp-is-kept-and-plain-git-may-stand-in-a-list.md)) The others' (with `/tmp` since the same day): "Only the working folder and /tmp can be written, and no git folder in it but one that this thread's own commands made
      and nothing else has changed since", and "If a repository this thread made has become read-only, use another folder or ask the user to
      remove it."
11. **A repository that keeps its references outside its git folder is not worked in** (2026-12-23, from the security review; a refusal, so accepted on
    record, [0042](0042-what-comes-to-the-owner.md)). Git 2.54 and later can keep branches, tags and reflogs in any folder:
    `extensions.refStorage` with an address (`files:///path`, `reftable://../path`). Saffron protects the git folder, not that one, which a command could
    write if it is in the working folder, and whose reflogs it would read whole. Until Saffron supports it:
    - **No command runs** where the thread's own repository, or one in a folder the walk covers, is so (`references_elsewhere`), in a subfolder of such a
      repository too, where Saffron has a git it can ask. Looked for in the text of `config`, not as git reads it: any `refStorage` key (at the start of a line, or right after a header), in any case, whose value is not plainly `files` or
      `reftable`, so a value quoted, continued or relative, and one Saffron does not know. A `config` that is a link is read through for this, and
      one that leads to what Saffron cannot read, or to more than 1 MiB, refuses the command as `git_folder_unsafe`.
    - **Saffron's own git does nothing there** (`repository_unsupported`): no worktree is made, and no snapshot, commit or push. The user's own removal of
      a worktree deletes its folder without git and leaves the branch, as for every configuration Saffron refuses.
    - **The file tools refuse such a folder as a git folder**: one with `HEAD` and `refs`, `objects` or not, and one with `reftable/tables.list`.
      Point 7 is so widened. Kept at the project's own top, beside its `.git`, they are refused by name there: `HEAD`, `refs`, `logs`, `packed-refs`,
      `reftable` and `worktrees`.
    - Words (provisional): "Saffron didn't run this command: a git repository here keeps its branches outside its git folder
      (extensions.refStorage with a path), where Saffron can't protect them. The file tools still work." For a repository
      that is not the thread's own, the user's row ends with two lines: "A git repository here keeps its branches outside its git folder." and
      "Its settings file: '…'", the path of the `config`, quoted (issue #31).
    - Files and reftables in the git folder, linked worktrees and submodules work as before (git 2.53.0 and 2.56.1).

## Cost

Measured on 2026-12-23, on a busy machine. The search adds about 130 ms to a walk of 414,851 entries that takes about 900 ms (the main
checkout: 123 git folders; medians of 6), reflogs included. bwrap takes longer over each mount than the last, so the mounts cost more than
the search. A whole command, median of 5, with a reflog laid over in each of the first 15:

| Repositories in the folder | 0 | 15 | 100 | 200 | 300 | 445 |
|---|---|---|---|---|---|---|
| Side by side | 11 ms | 36 ms | 0.3 s | 0.9 to 1.4 s | 1.7 s | 3.4 s |
| Each in a folder of its own | | 42 ms | | | | 5.9 s |

The code review measured 8.5 s for 445 repositories each in a folder of its own; the table is of a machine less busy than that.

A Grep first looks for bare repositories in its folder: 5 ms in a worktree of this repository, 0.2 s in the main checkout (16 cores), and nothing
with a `glob` of file types.

Point 10 looks through the folder once more after each command (medians of 31 to 41 commands that do nothing): no difference in a small
folder (16 ms), and 15 ms more in a worktree of this repository, 50 ms where it was 35 ms. The thread's own repositories then cost less than
protected ones, having no mounts: 20 take 25 ms, not 43 ms; 100 take 75 ms, not 293 ms. One with 4,900 entries takes 41 ms, not 16 ms.

## Consequences

- **What an agent sees** when such a write is refused is the program's own error: git's "Unable to create '…/.git/index.lock': Read-only
  file system", or "Device or resource busy" from `mv` and `rm`. The command itself runs.
- **Still works:** a repository made during the run can be committed to, configured, cloned, moved and removed; every other file of a nested
  repository can be written.
- **No longer works in a command**, for a repository the user left in the folder, or an earlier command did without point 10 or in a strict
  thread: changing it (the first commit after a `cargo new` of an earlier command), and `rm -rf` of a folder that holds one, a test's
  leftover fixture among them. With CMake's FetchContent a second, plain configure fails when `GIT_TAG` is a branch, and `rm -rf build`
  fails (the code review). A source install by Composer or SwiftPM and `terraform init -upgrade` are expected to fail the same way (not
  run). The user can do all of these. `git submodule update` was refused already. **This is the owner's to decide.** With point 10, a
  fixture cleared and made again, a new project committed to, moved and removed, and FetchContent configured twice and its build folder
  removed all work in a worktree or the Scratchpad (`OwnRepositoryProbeTests`, with CMake; `cargo new`'s shape made with `git init`).
- **What point 10 can get wrong.** A repository the user, or another program, clones or makes in the worktree or the Scratchpad while a
  command of the thread runs is taken for the thread's own, and a change they make meanwhile to one that is. **The thread's next command can
  then change or delete that repository, with every commit in it**, not only read its settings and reflogs whole, a token in an address
  included. The same holds of a change made in the moment between Saffron's look and the command's start. The other way round, anything that
  writes to such a repository between commands, such as an editor or a prompt that refreshes git's index, or a local `git clone` of it, which
  links its objects, makes it read-only again until the user removes it.
- **A command can itself leave a `.git` link**, by mistake or on purpose. Every later command of the thread is then refused, and only the user can
  remove the link: the file tools remove nothing.
- A folder above a nested repository cannot be renamed, and a rename or hard link across its edge fails with "Invalid cross-device link";
  `mv` copies instead.
- In My checkout, `git remote -v` lists nothing and `git status -sb` names no upstream, as in a worktree. A tool that reads the remote's
  address from `.git/config` finds none. What else a repository sets in its own `config` is not seen either: without a filter driver's
  `clean`, an unchanged file it applies to can read as modified (checked with git 2.53.0), and `diff.noprefix`, `core.excludesFile` and
  `status.showUntrackedFiles` have no effect there. The user's git, and Saffron's, are as before.
- **A project that uses `.git` links by design runs no commands**. The row says which link stopped it.
- An agent can no longer read or edit a bare repository a project keeps as a test fixture with its file tools; a command can read it.
- **What is left, to write** (R-034): a repository planted in a folder that had none; a hooks folder in the tree that a nested repository's
  settings name, or that its `.git/hooks` is a link to.
- **What is left, to read** (R-054):
  - **A copy lasts until the user's git, or Saffron's own push or branch removal, replaces the file it covers.** Git writes a new `config`
    beside the old and renames it (`git config`, `git remote add`, a branch that tracks, `push -u`), and a reflog so when it expires or drops
    entries. Saffron's own git does so in the shared `config` twice: a branch's first push sets its upstream, and removing a thread's branch
    (`branch -D`) writes the file anew even when it has no section for that branch (both checked with git 2.53.0). Neither waits for a command
    that another thread of the same repository is running. The kernel then takes the cover
    away, and a command that is running sees the new file whole until it ends (checked with bwrap 0.11.1 and git 2.53.0). This has held of
    a worktree's `config` since 2026-12-03. A pull only adds to a reflog: the copy stays, and is old for that command at most. But a reflog
    that had no such address when the command started is not covered, and one added to it meanwhile can be read.
  - Files shown as they are: `config.worktree`; a `config`, a reflog or a `logs` folder that is a link; a file the settings include; a
    backup of `config`; a credential store a user keeps in the git folder; the reflogs of a repository in git's `reftable` format, which is not
    git's default; an `lfs` folder (not checked: git-lfs is not on this machine).
  - Only what stands before the `@` is taken out of a reflog, not a token in an address's query.
  - A Grep for a file type in a folder that holds a bare repository with a reflog of a branch whose name ends as that type.
  - Checked with git 2.53.0 and an address holding a token: `clone`, `fetch`, `pull` (merge, rebase, squash; done, or stopped at a conflict),
    `push`, `gc`, `pack-refs`, and a remote added, renamed and removed. Only `config` and the reflogs kept the token: not `FETCH_HEAD`, `ORIG_HEAD`,
    `MERGE_MSG`, `SQUASH_MSG`, `packed-refs` or the files of a rebase. Git writes no `remotes/`, `branches/` or backup of `config` today.
    With git 2.56.1 the same three files kept it (clone, fetch, pull, push, stash, worktree, gc, `pack-refs`, a remote added and renamed).
    `git submodule add <address>` writes it to `.gitmodules`, which is the project's file.

## Related Decisions

[0030](0030-git-guard-refuses-commit-and-publish.md), [0038](0038-saffron-runs-commands-in-its-own-sandbox.md),
[0040](0040-the-run-tool-the-sandbox-policy-and-the-self-test.md), [0067](0067-the-sandbox-allows-unix-sockets-and-agents-are-told-about-it.md),
[0068](0068-commands-may-reach-the-network-per-run-and-registries-through-a-proxy.md),
[0080](0080-a-host-socket-that-closes-as-a-command-starts.md)
