# 0075. Slice 5b: the `publish` step, and pushing the thread's branch

**Status:** Accepted. The owner (Gareth Hughes) said "go for it" for 5b on 2026-12-21, and answered its three questions the same
day:
- "Same answer", for hooks on push (point 6);
- "Add it", for Build with review's publish step (point 8);
- "Off, remembered", for the push switch (point 4).

Points 3 and 6 build on the owner's earlier answers in [ADR 0063](0063-slice-5-in-four-parts.md) (points 3 and 9). The rest
is accepted on record ([0042](0042-what-comes-to-the-owner.md)).
**Built** 2026-12-21 ([feature 0035](../features/0035-slice-5b-publish-and-push.md); merge 0644602, infosec fixes 9992112), and
[amended as built](#amendment-as-built-2026-12-21). Infosec APPROVED WITH EXCEPTION. With the owner: R-086, R-087, PIA 0004, and
the amendment's decisions (a) and (b).
**Amends:**
- [0063](0063-slice-5-in-four-parts.md) point 1: 5b's row, where the Feature cycle gains its publish step. Saffron no longer
  ships the Feature cycle ([0071](0071-saffron-ships-only-developer-reviewer-and-workflow-author.md)), so Build with review
  gains it.
- [0063](0063-slice-5-in-four-parts.md) point 9: the hooks question now covers pushes.
- [0010](0010-workflow-format-v1.md): `publish` runs, and its `pull_request:` part waits for 5c.

**Builds on:** [0012](0012-git-snapshots-and-publish.md) (Saffron runs git and agents never push),
[0065](0065-slice-5a-stream-as-decisions.md) and feature 0020 (the Commit panel).

## Context

5a lets a finished thread commit from the Commit panel, and its three switches are drawn off. Pushing is still done by hand
in a terminal. A workflow with a `publish` step is refused when it loads ("can't run yet"). Saffron's git calls are walled
off from the network and from credentials by design: every call carries `protocol.allow=never` and an empty
`credential.helper`, and only `PATH`, `HOME` and `XDG_CONFIG_HOME` reach git. A push has to open exactly that door, and
only for the push.

## Decision

1. **`publish` runs.**
   - A workflow reaching a `publish` step stops at `needs_you` with the reason `held_publish`. The thread's Commit panel opens
     with the step's offer.
   - The user commits (as in 5a, under the review rule), or commits and pushes, or pushes commits already made. Once that is
     done the step completes and the workflow carries on. *Finish without publishing* completes the step with nothing sent.
     *Stop* stops the thread.
   - The step returns `committed`, `commit`, `pushed`, `remote` and `branch`, so later steps and conditions can read them.
   - When the thread has nothing to commit and nothing to push, the step is skipped with the reason `nothing_to_publish`.
   - A `publish` with `pull_request:` loads and runs, with "Open a pull request" still off until 5c. `body_from` is now
     checked as a reference when the workflow loads.
2. **What is pushed: the thread's branch, to one remote, never forced.**
   - The remote is chosen in this order:
     1. the branch's upstream (`branch.<name>.remote`), pushed to its `merge` ref;
     2. otherwise, the only remote;
     3. otherwise, `origin`, to a branch of the same name.
   - With several remotes, no upstream and no `origin`, push is unavailable, and a sentence says to set an upstream.
   - *Amended while building (2026-12-21, decided on record; confirmed by the owner 2026-12-22, "Keep"):* an upstream whose `merge` branch has
     another name than the local branch (for example `feature` tracking `origin/main`) makes push unavailable
     (`upstream_name_differs`), as git's own `push.default=simple` refuses it. Saffron never pushes to a branch of another
     name. An upstream that is the repository itself (`.`) or a URL is passed over. The reviewer of stream A found the
     rule as first written would push a My checkout branch onto `main`.
   - The first push sets the branch's upstream, only when the branch has no `branch.<name>.remote` at all; an upstream the
     user set is never overwritten.
   - The refspec is explicit (`refs/heads/<branch>:refs/heads/<dest>`). Saffron never passes `--force` in any form, a `+`
     refspec, `--mirror`, `--all` or tags.
   - A rejected push (non-fast-forward, a protected branch, a hook) fails with a sentence and is never retried.
   - A My checkout thread pushes its own branch the same way. The panel names the remote and branch before anything is sent.
3. **The push alone gets the network and the user's credentials** (ADR 0063 point 3, "use the git system credentials").
   - For this one call, Saffron drops its fixed `protocol.allow=never` and `credential.helper=` pairs, so the user's own
     protocol, credential helper, `url.*.insteadOf`, `pushurl` and `core.sshCommand` settings apply.
   - It passes through what those need to reach the user's session: `SSH_AUTH_SOCK`, `DISPLAY`, `WAYLAND_DISPLAY`,
     `DBUS_SESSION_BUS_ADDRESS` and `XDG_RUNTIME_DIR`.
   - It keeps `GIT_TERMINAL_PROMPT=0`, runs with stdin closed and no controlling terminal, and so a helper or ssh that needs a
     terminal fails rather than hangs. A graphical prompt from the user's own helper or askpass is allowed: it is the user's
     system asking.
   - Every other git call keeps today's walls.
   - Saffron stores, asks for and logs no credential.
   - The reason shown for a failure has any `user:password@` removed from URLs, is at most 300 characters, and is never
     logged.
   - The push has a 10-minute limit and can be cancelled from the panel.
4. **The push switch is off at first, then remembered per project (owner, "Off, remembered").**
   - Off the first time in each project. After that it starts as the user last left it in that project, kept in Saffron's
     own settings, never in the repository.
   - With it on, the button reads "Commit and push". With nothing to commit but commits not yet pushed, the panel offers
     "Push".
5. **Agents still never push.** GitGuard's refusal of `push` and other publishing subcommands is unchanged. Only the user's
   press in the panel pushes.
6. **One hooks answer covers commits and pushes (owner, "Same answer").**
   - The per-project answer of ADR 0063 point 9 now also decides `pre-push` (and `reference-transaction` during a push).
     The question reads "Run my git hooks on Saffron's commits and pushes?".
   - When the answer is no, Saffron pushes with `--no-verify` and its `core.hooksPath=/dev/null`.
   - The panel says when a pre-push hook will run outside the sandbox.
   - An answer given before 5b still applies. It was asked as commits only, which the panel's hooks line makes visible.
7. **A push is an event.** The event `branch_pushed` records the remote's name (never its URL), the branch, the destination,
   the commit and whether hooks ran. The thread shows a row for it, and the event log a line.
8. **Build with review ends in a `publish` step (owner, "Add it").** A finished Build with review thread stops at
   `needs_you` with the Commit panel open, instead of finishing. The saffron-workflows skill documents `publish` as running.
9. **Logs** record outcome codes, the remote's name and durations only: never a URL, a credential, git's own output or a hook's
   output.

## Consequences

- A thread can go from task to a pushed branch without a terminal. 5c adds the pull request on top.
- The pushed branch carries the commit's author name and email, and the code, to the user's remote. PIA 0004 covers this.
- `GitArgumentsTests` gains `push`, so push arguments appear only in `src/Saffron.Git`. `LogEventIdTests` gains the
  Saffron.Git and Saffron.Sandbox assemblies, whose ids are not checked today.
- R-086 is new: the push runs as the user, outside the sandbox, with their credentials and their git configuration, and may
  run their pre-push hook.

## Alternatives considered

- **Push inside Saffron's sandbox:** the sandbox's only network is the registry proxy (ADR 0068). Giving it the user's SSH agent
  and credential helper would hand them to every command. The push stays a Saffron git call.
- **Force-with-lease on rejection:** rewriting a remote branch is the user's call, made outside Saffron.
- **Holding a token for push:** the owner chose the system credentials (ADR 0063 point 3).

## Amendment (as built, 2026-12-21)

These were decided while building feature 0035 (streams A, B and C, their reviews, and infosec). Point 2's
`upstream_name_differs` amendment is above, in its place.

### Decided on record, user-visible; confirmed by the owner (Gareth Hughes, 2026-12-22: "Keep" for both)

- **(a) Commit without review never pushes,** whatever the push switch says. After such a commit the panel offers Push, with
  its destination, as a separate press. This is enforced in the panel and in Core: a commit made without review never starts
  a push, even when the request asks for one (`ThreadEngine.Commits.cs`; infosec L-3; corrections log row 148).
- **(b) Every warning line in the Commit panel always stays wholly in view.** The file list and the message body scroll
  together and give way instead. The geometry guards check this with two new relations, `above` and `below`, on the frames
  WsDoneWarningsPush, WsDoneWarningsStop and WsDoneWarningsStopFull, each at 1440×900 and the minimum size (stream C reviews).

### Accepted on record ([0042](0042-what-comes-to-the-owner.md))

1. **The push runs under `/usr/bin/setsid --wait`.** This gives git a session of its own with no controlling terminal (point 3).
   .NET cannot call `setsid()` between fork and exec. `setsid` comes from that fixed path, never from PATH. Cancel and the
   10-minute limit kill git's whole process group (`ProcessGroups`), so a helper or ssh it started dies with it. To make that
   call, `Saffron.Git` now allows unsafe blocks.
2. **Every git call gets a 2 s grace on its pipes** after git exits. Standard output that has not reached its end by then
   fails the run (`GitRun.OutputIncomplete`), never a partial read taken as whole. This covers every call, the commit's
   included.
3. **More refusal codes** (`Saffron.Core/Git/Pushes.cs`). Push (`PushCodes`): `branch_moved`, `hooks_changed`,
   `git_unavailable` (git or `setsid` cannot start) and `repository_unsupported`. Destination (`PushUnavailableCodes`):
   `upstream_name_differs`, `not_on_branch`, `no_commits`, `invalid_name`, `git_unavailable`, `repository_unsupported`,
   `timed_out` and `failed`. The panel's contract adds its own refusals: `NothingToPush`, `ThreadWorking`, `HooksNotAnswered`,
   and the unavailable reason `NoCommitPlace`. The call takes `PushOptions(RunHooks, HooksBaseline)` in place of a bare
   `runHooks`, so the in-tree hooks fingerprint is checked as for the commit.
4. **`--set-upstream` is passed only when the branch has no upstream at all** (no `branch.<name>.remote`). An upstream the user
   set is never overwritten (point 2, as built).
5. **Build with review's `publish` step sits before its `report`,** so the report can say what was published (point 8; brief
   AC-13 allowed either place).
6. **The switch's caption shows where git really pushes.** Its shape is "To origin (github.com), as saffron/…", or "a folder on
   this computer" for a local remote. The host comes from `git remote get-url --push --all`, after `pushurl`, `insteadOf` and
   `pushInsteadOf` apply, and not from `remote.<r>.url` (infosec L-4; corrections log rows 149, 150).
7. **Hooks set in configuration count as hooks** (infosec M-1; corrections log row 143). git-hook(1) runs hooks from
   `hook.<name>.command`/`.event`, which neither `--no-verify` nor `core.hooksPath=/dev/null` stops. Any such `hook.*` key outside
   the command scope asks the hooks question and refuses Skip. On Run, a hook whose command reaches into the work tree is refused.
8. **A program or path in the work tree is refused** (infosec M-2; corrections log row 144). Before the push, a pre-scan
   (`config --show-origin`, `remote get-url --push`) refuses any setting the push would use that names a program or file inside
   the agent-writable work tree. This covers a config file read from the tree, includes, credential helpers, `core.sshCommand`,
   `core.askPass`, `core.gitProxy`, `receivepack`/`uploadpack`, `gpg.program`, `ext::` commands, and an effective push URL that
   is a folder inside the tree.
9. **Pushes are serialised with turns** (infosec L-1; corrections log row 146). A push takes the commit-folder hold and the
   Working checks. Every turn start (a Send, a gate answer, another thread's turn in the same folder) refuses while the push gate
   is held, so nothing can change the tree or the hooks between the fingerprint check and git's run.
10. **Every non-push git call carries `protocol.<name>.allow=never` for `file`, `git`, `ssh`, `http`, `https` and `ext`, and
    `GIT_NO_LAZY_FETCH=1`,** on top of `protocol.allow=never` (`GitEnvironment`). Git reads the per-protocol key first, so a
    user's global `protocol.https.allow=always` would otherwise have let a non-push call reach the network (infosec, R-087;
    corrections log row 145). The skill clone keeps https, its one protocol, from its own command line. The push alone drops
    them all (point 3).
11. **A push's reason is redacted after control and format characters are dropped,** and query tokens such as
    `?access_token=` are redacted as well as `user:password@` (infosec L-2; corrections log row 147).

R-086 now records M-1 and M-2 and what is left after them. R-087 is new: a remote-helper protocol outside the six named ones
could still beat `protocol.allow=never`, though no non-push call fetches today. Both accepted by the owner, 2026-12-22. Follow-ups: #47 (the commit gains the tree-reach check) and #48 (config hooks on the other git calls).

## Amendment 2 (accepted on record, 2026-12-23): the commit is checked as the push is (issue #47)

1. **The commit runs the push's scan** (`ScanUserConfigurationAsync`, each setting with its origin), so it is refused when the user's
   configuration reads a file inside the work tree or names a program there (point 8 above).
2. **More keys are programs,** for both: `filter.<name>.clean`, `smudge` and `process`, and `gpg.ssh.defaultKeyCommand`, which git runs
   for an SSH signature with no `user.signingKey`. The plain arguments of git-lfs and git-crypt (`clean`, `smudge`, `filter-process`) are
   not taken for files, so a project with a file named `clean` still commits. Any other filter is read as every command is; `sed`
   with one substitution is known since amendment 4.
3. **A configuration file inside the tree has its own code,** `configuration_in_tree`, and its own sentence, for the commit and the push. It
   is what a user's include of a project file meets, and a project that is the home folder: that one could commit until now and no longer
   can, from My checkout nor, since amendment 4, from a worktree. Accepted by the owner, 2026-12-23.
4. **The address is compared again before git pushes:** another host, repository or number of push URLs than the destination just read
   refuses with `destination_changed`. A folder on this computer is compared as "a folder" only: its path is not kept.

## Amendment 3 (accepted on record, 2026-12-23): hooks in the configuration, at a worktree's making and removal (issue #48)

1. **Making a worktree, its checkout, its removal and its branch's deletion are refused when a hook of the user's configuration
   (`hook.<name>.command`) reaches into the project's checkout or the worktree,** with `hooks_reach_tree`. Any event counts: which events
   git fires where differs by version, so the reading fails closed. A hook outside both runs as the user set it. This holds on every git
   version, also one without such hooks.
2. **Nothing is half done.** The check comes before the first change. If only the new worktree's configuration shows the hook (an
   `includeIf`), the worktree and branch just made are removed. A refused removal touches nothing, and a removal already asked for stays
   pending and is tried again at the next start.
3. **The user is told what to change:** under the new thread's chips, in the delete question (which then offers only to keep the
   worktree), and on a merged thread's line. The words are provisional.
4. **`update-ref` runs only in Saffron's snapshot store,** which reads neither the user's configuration nor the system's, so their hooks
   cannot fire there. A `hook.*` key in the store's own configuration refuses it as `store_changed`.
5. **The preflight canary is exempt:** its repository holds only what Saffron planted. Since amendment 7 no hook of the user's runs there.
6. **Proven against real git since amendment 7** (2.56.1); git 2.53, on the machine this was built on, has no hooks in configuration. A repository whose git folder is not named `.git` in its checkout has only its worktree looked at on removal.

## Amendment 4 (accepted on record, 2026-12-23; point 9 accepted by the owner, 2026-12-23): what a git call runs is looked for wherever an agent can write

1. **Every folder of the repository counts,** not the thread's own alone: the project's checkout and each worktree git lists, since another
   thread may write there. This holds for the commit, the push, the credential fill, and making, checking and removing a worktree. A hooks
   folder in any of them, or a hook linked into one, is held to the fingerprint taken at the thread's start.
2. **A program that takes its code from the folder it runs in is refused** as one in the tree is: Python with `-m`, `-c` or a script on
   standard input and neither `-I` nor `-P`; `node`, `perl` and `ruby` told to load from a relative path; and runners that read a project file (`npx`,
   `npm`, `make`, `uv`, `cargo`, `dotnet` and the like). Git's children also get `PYTHONSAFEPATH=1`, but not the user's own hooks.
3. **How a command is read:** `sed` with `-E`, `-r`, `-u` or `-e` and one `s` script (flags `g`, `I` and digits) names no file. In
   `--option=/path`, and in `NAME=/path` before the command, the value alone is the path; a variable that changes what is loaded (`PATH`,
   `PYTHONPATH`, `LD_PRELOAD`, `NODE_OPTIONS`, `BASH_ENV` and the like) is refused when its value is relative or in a tree.
4. **The refusal names the setting** (`filter.x.clean`), never its value, on the panel and in the log: `program_in_tree`.
5. **Git's children get a `PATH` without its relative and empty entries and without folders an agent can write.** When git then does not
   find a program, the refusal says that folders were left out: `program_left_out`.
6. **Filters are checked where they run without a press.** A checkout runs `smudge` and `process`; `status`, and a removal that is not forced,
   run `clean` and `process`. One an agent could change refuses the new worktree; a look for changes says they were not checked; a merged
   thread's worktree is kept (`filters_reach_tree`). A forced removal, the user's own delete, runs no filter and still works. Snapshots
   and diffs run in Saffron's store and run none.
7. **A worktree that could be neither finished nor removed** keeps its pending record, so a later start removes it.
8. **What the panel showed is what is done:** the remote, branches, host and "a folder", and the pull request's host and repository, come
   back with the press. A difference refuses with `destination_changed` before anything is sent.
9. **A project that is the home folder** (accepted by the owner, 2026-12-23: "yes to all") cannot commit or push from a worktree either, as `~/.gitconfig` is then a file of
   the checkout, which a My checkout thread can write. Nor does it get a worktree (since amendment 7, point 7, whatever that file holds). To let a worktree
   commit there, point 1 would have to be loosened for that one file. Refusing stays; the sentence
   suggests a folder inside it that has its own repository (a plain folder inside is still the same repository), or a terminal.
   **A dotfiles project whose `gitconfig` is what `~/.gitconfig` links to** is refused in the same way, for the same reason. Its way out,
   which the sentence gives: make `~/.gitconfig` a real file outside the project.
10. **Not covered** is listed in R-086.

## Amendment 5 (accepted on record, 2026-12-23): a filter's file name, lists of paths, and where git-lfs sends files

1. **`%f` is a file name an agent chooses.** Git writes it in its own single quotes and hands the line to a shell. It is refused inside quotes or
   after a backslash, as the command itself, after `-c` (but not that of gzip, bzip2, xz or zstd, which takes no command), and in a line with a
   command substitution or a program the shell works out as it runs (`$P`). After a shell, an interpreter (Python, perl, ruby, node, php, lua, awk) or a word that starts another
   command (`timeout`, `sudo`, `if`), it is allowed only behind a script or program named in full right after that word, and after `sed` only
   behind `-e script --`: `perl -pe s,a,b, %f` would run a file named `x|`, and `sed -e s,a,b, %f` one named `--expression=1e x`. So
   `python -I -m tidy %f` and `awk '{print}' %f` are refused too. Any other program may take a plain `%f`, as in `git-lfs clean -- %f`.
   This reads the line's words, not what the shell does with them: a name that reaches an interpreter by another route is not seen. R-086 lists the
   forms known, and a new one is added there.
2. **A list of paths in one value** is judged as a whole and part by part, at `:`, `,` and `;`. The variables that decide what is loaded
   now include `HOME`, `XDG_CONFIG_HOME`, `GNUPGHOME`, `ENV`, `GIT_CONFIG_SYSTEM`, `LUA_PATH`, `DOTNET_STARTUP_HOOKS`, `JDK_JAVA_OPTIONS`, and `GIT_SSH` and
   `GIT_SSH_COMMAND`, which are read as commands: a bare `ssh` stays allowed.
3. **Where git-lfs sends large files is compared before a push with hooks on.** Git-lfs reads `.lfsconfig` from the folder, else the index,
   else `HEAD`, and for each key the user's own configuration wins (its documentation and source; not run here). It uploads to `lfs.pushurl`, else
   `lfs.url`, else the remote's `lfspushurl` (never from this file), else its `lfsurl`. When the project's file decides, its address settings must be
   those of the thread's base commit, or of a My checkout thread's first snapshot; else the push is refused with `lfs_address_changed`,
   naming the host alone. Comments and line ends do not count. `lfs.gitprotocol`, the scheme git-lfs gives a `git://` address, is compared by
   itself whoever set the address. No other key git-lfs takes from the file moves an upload.
   Nothing is compared when no `pre-push` hook would run, in the hooks folder or the configuration.
4. **Refused, changed or not:** a file with an `include`, which git-lfs follows and Saffron does not; a link; one git cannot read. With no
   base to compare with, an address refuses too. A file unchanged since the base is used as in a terminal.

## Amendment 6 (accepted on record, 2026-12-23): ordinary settings are not refused, and a refusal says what works

1. **A commit does not look at `core.sshCommand`, `core.askPass` or `credential.*.helper`,** unless a hook of the user's runs in it. It
   can run none of them itself: `GIT_NO_LAZY_FETCH=1` keeps a partial clone from fetching (tried with git 2.53, whose `git add` does run ssh there
   without it), and git-lfs 3.7.1, run as `clean` and as `filter-process`, started only `git config` and `git rev-parse`. A hook may call a server, so
   with one they are checked. Another filter that itself reads `core.sshCommand` is not seen. The push and the credential fill check them always,
   and making a worktree checks `core.sshCommand` and `core.askPass` when a `smudge` or `process` filter is set, as git-lfs may fetch a file there.
2. **`ssh` is read as ssh reads it:** `-i<path>` and the value of `-o NAME=value` are paths, with `~`, `%d` and `$HOME` the user's home;
   `ProxyCommand`, `LocalCommand`, `RemoteCommand`, `KnownHostsCommand`, `XAuthLocation` and `Match` are judged as commands; `-F`, `-I`, `PKCS11Provider`,
   `SecurityKeyProvider` and `Include` as files ssh loads. A line with anything else a shell acts on is read as any other command.
3. **Credential helpers:** a space after a backslash is part of its word. The name after `pass show` is no file: pass 1.7.4 looks for it only in
   its own store (read in its source). That holds for this one subcommand with one plain name and no `PASSWORD_STORE_*` in the line; an argument with a `/` to any
   program Saffron does not know may be a file it reads, so it stays refused.
4. **`python -m` stays refused,** nbstripout's installer form too, and Python is not run to learn its version. The sentence names `-P` (3.11 or
   later), `-I`, or the tool's own command.
5. **The way out follows the cause.** A program found only in a PATH folder left out: install it outside the project, or give the full path of one that is.
   Hooks that changed: start a new thread, whose own start is then what they are compared with, or use a terminal. No button does this now.
   `%f` in quotes: remove the quotes.
6. **One reading of a shell line** serves every check (`ShellLine`): quotes and backslashes as the shell has them, so a quoted path with a space is one
   word. A quoted argument that is itself a line is read again. A line that ends inside quotes is refused.

## Amendment 7 (accepted on record, 2026-12-23): what git 2.54 to 2.56 changed, tried with git 2.56.1

Points 1 to 3 and 6 to 11 are places that did not hold what this record promises (6 to 11 from the reviews). Each is fixed with a test that failed first.

1. **A worktree's making reads the configuration where git reads it.** Git makes it from the project's own checkout, but Saffron looked at the
   repository's common git folder alone. A hook of the user's in a conditional include that matches only the checkout (`includeIf "worktree:"`,
   new in git 2.56, or `gitdir:` when the project is itself a linked worktree) was not seen, and ran, also one in the project's folder. Both are read now,
   and amendment 3 point 1 holds for either: the common folder is what the removal reads.
2. **A group of remotes with the remote's name refuses the push** (`repository_unsupported`). Git 2.55 and later takes `git push <name>` for the group
   `remotes.<name>` before the remote, so it would send elsewhere than the panel showed (amendment 4, point 8). Refused on every git version.
3. **The preflight canary's git reads neither the user's configuration nor the system's,** as the snapshot store's does not. From git 2.54 a hook of the
   user's ran in the canary's repository, and one that failed there would have blocked the CLI. It no longer reads the user's `safe.directory`
   either: with the data folder on a mount that reports another owner, git refuses the canary's repository and the preflight fails.
4. **What holds, seen on 2.56.1 with a hook for each event that leaves a mark:** no look of Saffron's (probe, bases, status, tip, names, destination),
   snapshot, prune or skill clone runs one; a commit or push with hooks skipped is refused with none run; several hooks for one event are each looked at.
   A hook switched off (`enabled = false`, for itself or its event) still refuses: a later file could switch it on. One outside the folders runs as the user set it.
5. **A git-lfs installed for the whole system** counts as a filter that is set (amendment 6, point 1), so `core.sshCommand` in the project refuses a new
   worktree there even when the project has no git-lfs file. Unchanged: which files a checkout filters is not worked out first.
6. **The call that makes a worktree is given the git folder Saffron looked at** (`--git-dir`, `--work-tree`), and no longer finds it. Where the project's
   `.git` is a link, git matches a `gitdir:` condition against the path it found as well as the real one, and a hook shown only by that ran unseen.
   Such a condition written with the link's path now has no effect on making a worktree, as it had none on removing one.
7. **A project that holds the user's git settings gets no worktree** (owner, Gareth Hughes, 2026-12-23: "Refuse them"; `settings_in_project`).
   Such a file could gain a hook, or a filter, between Saffron's look and git's run: a `smudge` for the checkout, a `clean` for the `status` of a
   worktree. The filter needs no new git (2.53 has it too), and another thread's command could write the file over and over, so an agent could win
   the race. It is closed, not accepted:
   - **One rule for commits, pushes, the credential fill and worktrees:** a user or system settings file, or one it includes (under a condition that
     does not hold now too, and one not there yet), is in one of the project's folders. A new thread there works in My checkout; the text typed is kept.
   - **A worktree already there:** it is not looked at (its changes are "not checked", never "none"). The user's removal deletes the folder without git
     and leaves the branch, and the dialog says so before the press. The removal after a merge keeps it. Keep works as before.
   - **An empty settings file counts** (`~/.gitconfig`, `~/.config/git/config`), found by its place, as git's listing does not name it. **So does a link on the way**
     to one, which an agent could point elsewhere.
   - **A place with no file is not a refusal,** so a project such as `~/.config` with the settings in `~/.gitconfig` is unchanged. Calls that can run the
     user's programs are told which file to read (`GIT_CONFIG_GLOBAL`), so one made there a moment later is not read. A git before 2.32 does not know that variable.
   - **Looks still read those settings** (probe, bases, tip, names, the snapshot's scan). They run no program of the user's. Git's own trace
     (`trace2.normalTarget` and the like) could make one add an agent's text to any file of the user's; it is off for them.
   - **Not looked at:** the system settings file's own place when it is empty. It is in a project only if git itself is installed there.
8. **A hook the repository's own configuration sets** (`.git/config` or `config.worktree`) **refuses them too.** Saffron switches off the repository's
   `.git/hooks` and filters on these calls, and git has no such switch for this one. The user keeps their work: the thread can be deleted with its
   worktree and branch left as they are, My checkout works, and their hook still runs on a commit when the hooks answer is Run. The three
   sentences (new thread, delete, merged) now name where a hook is set as well as what it runs (provisional).
9. **The log names a credential helper's setting as `credential.*.helper`:** its key can hold the address of a server the user signs in to. The panel
   shows it whole.
10. **A remote with `remote.<name>.vcs` refuses the push** (`repository_unsupported`): git, on every version, hands it to the program
    `git-remote-<vcs>`, whatever address the panel shows. An address written `<helper>::https://host/...` names that host only for git's own
    helpers (`http`, `https`, `ftp`, `ftps`); for another the panel names none, as for `ext::`. The same goes for a scheme git does not know
    (`elsewhere://host/...`, and `HTTPS://`, which git compares as written): only those four, `ssh`, `git`, `git+ssh` and `ssh+git` name a host. The rest of what git reads of a remote (`remote.c`, 2.56.1) was
    gone through: `pushurl`, `insteadOf` and `pushInsteadOf` are in the address shown, `receivepack` is checked, `mirror` with a branch
    named is refused by git, and a proxy changes the way, not the place.
11. **A path git finds in a way of its own counts as one an agent can write.** Saffron read `~name/x` (below that user's home), `%(prefix)/x` (below git's own
    folder) and `:(optional)x` as relative paths, and took `link/../x` apart as text, while git leaves it to the kernel. All four were followed for
    `core.hooksPath` by git 2.53 and 2.56.1; an include takes all but `:(optional)`. A hooks folder so named was taken to be missing, or outside the
    project, before and after an agent wrote a hook there, and the hook ran (seen on a commit of Saffron's with all but `%(prefix)`). Now such a hooks path refuses the commit and the push (`repository_unsupported`; `link/../x` only where the two readings differ), and
    such an include or program (`core.askPass`, `core.sshCommand`, `gpg.program`, a credential helper, a filter) is refused as one in the project,
    wherever it leads. `link/../x` is followed as the kernel does. `core.excludesFile` is handed to git as written.

## Amendment 8 (accepted by the owner, 2026-12-27; built the same day): one commit or push without hooks, when the hooks changed (issue #72)

Asked whether Saffron should offer "Commit without hooks" and "Push without hooks" when a repository's hooks have changed since the
thread started, the owner (Gareth Hughes) said "Yeah". It amends point 6. Until now such a thread could commit or push only from a terminal,
since the hooks question is asked only while it is unanswered.

1. **Only the hooks-changed refusal offers it**, for the commit or push that was refused. No other refusal does.
2. **It holds for that one commit or push**, runs no hook, and leaves the project's answer as it is. The next one is judged afresh.
3. **Everything else is checked as before**: the review rule, what git would run besides hooks, the branch and the remote.
4. **It is the user's press only.** No agent, workflow or setting can choose it, and nothing remembers it.
5. **The thread says so**: the commit's or push's row has "without hooks" in the warning colour, as a skipped hook may be the user's own check, for example for secrets.

Built with round B of [feature 0047](../features/0047-the-2026-12-27-design-answers.md). Infosec approved the mechanism on 2026-12-28 and settled the words, which are built. As built, decided on record: a commit without
hooks is never pushed by the same press, whatever the push switch says, as for Commit without review, and at a `publish` stop the step then waits for the push. A push without
hooks opens no pull request, which the engine holds too, and a publish step's output says `without_hooks`. A hook in the git configuration (`hook.<name>.command`) can't be left out by git, so neither is offered while there is one. git-lfs uploads
large files from its own `pre-push` hook, so a push without hooks sends their pointers and not the files: the refusal says so before the press. What is left is in the risk register,
R-071 and R-086, accepted by the owner (Gareth Hughes, 2026-12-28: "Yes") as a security exception.
