# 0030 — The git guard: agents' commits, pushes and pull requests are refused, and so is anything Saffron cannot read

**Date:** 2026-12-01
**Status:** Accepted on record (ADR 0042), 2026-12-03. Earlier: Proposed. Taken by the architect and the developer agents while designing and building
slice 2c (O-11, D-23 to D-25, X2c-B1, X2c-B2, review fixes B1, B2, R2-1, R2-2, R3-1, R4-2) and
**pending review by Gareth Hughes**.
**Decided by:** Gareth Hughes accepted the brief on 2026-12-01: "Accept, run overnight-style", and
with it the brief's default: refuse `git commit`, `git push` and `gh pr` when unsure. The definition
of "unsure" below is pending review.
**Amends / Supersedes:** amends [0025](0025-slice-2b-permissions-and-approval.md) point 1: a fixed
rule (`fixed:git_publish`, `fixed:git_unsure`) runs after the unsandboxed and background checks and
before the thread's rules, in every thread, so an exact Always-allow rule cannot let a commit
through. Refines [0012](0012-git-snapshots-and-publish.md)'s "agents are denied `git commit`, `git
push` and `gh pr` by rule" and records R-003's treatment.
**Corrected:** 2026-12-23, by [0081](0081-git-folders-in-the-working-folder-are-read-only.md): the lines on network and on git folders are
true of the sandbox as it now is. Commands had no network when this was written; since
[0068](0068-commands-may-reach-the-network-per-run-and-registries-through-a-proxy.md) a run the user approves may have it.
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) (no new data; a refused command is
recorded as 2b's denials are) · **Risks:** R-003 changed; R-034 touched; all pending the owner
**Proposal:** none; feature [0004](../features/0004-slice-2c-projects.md) section 6, check V2c-10,
12.1, and review fixes 12.3 (B1, B2, rounds 2 to 4)

## Context

[0012](0012-git-snapshots-and-publish.md) says agents never commit or push. AC-5 asks that `git
commit`, `git push` and `gh pr` be refused in any spelling (compound, `-C`, `--git-dir`, `sh -c`, an
alias) with no Allow offered, and refused when Saffron cannot tell. 2b learned that lists of
dangerous names leak: three review rounds stretched its prefix rules (corrections log 16, 18, 19). 2c's
first guard was a denylist of subcommands with everything else asked, and four review rounds found
it leaking the same way: `export GIT_DIR=…; git` (log 23), `PATH=…`, `HOME=…`, shell functions and
`./git` (27), pointing git at an agent-written repository with `-C`, `--git-dir` or `cd` (29), and an
agent-made `.git` where there is no repository (30).

## Options Considered

### Option A — A positive list: only provably plain git goes on to the user; the rest is refused
- **Summary:** a command that mentions git or a forge CLI must be a plain built-in git command, with
  options from a known-safe list, or it is refused.
- **Pros:** an unknown form fails closed; false refusals are cheap (the agent rephrases or uses a
  file tool); the sandbox, not the guard, is the lock.
- **Cons:** refuses harmless commands (`grep -rn "git push" docs/`, `git -C sub log`).

### Option B — A denylist of publishing subcommands; everything else asks (the first build)
- **Cons:** each review round found a new spelling; the user can be asked to allow a form that runs
  another program.

### Option C — A shell parser that agrees with bash in full
- **Cons:** a second interpreter that must match the CLI's shell; any disagreement is a command run
  unasked. Rejected as 2b rejected one for rules.

## Decision

> `GitGuard`, pure code in Core, reads every command an agent asks to run. If it mentions `git`,
> `gh`, `hub` or `glab`, each mention must be a plain built-in git command with known-safe options;
> a publishing or commit-making one is refused `fixed:git_publish`, anything else it cannot prove
> plain is refused `fixed:git_unsure`. Neither offers Allow or raises a card. The sandbox's read-only
> git folders, the git pin and, for a run without the network, having none are the lock; the guard tells
> the agent plainly and records the attempt.

1. **Four layers.** (1) The guard, in the hub, every thread, before thread rules. (2) The CLI's deny
   rules `Bash(git commit:*)`, `Bash(git push:*)`, `Bash(gh pr:*)` (V2c-10: they catch plain and
   compound forms before the hub; `git -C . push` reaches the hub, where the guard refuses it). (3)
   No writes to any git folder from a command, in any spelling
   ([0029](0029-slice-2c-spawn-contract-and-isolation-canary.md) point 3): the thread's own repository's, and since
   [0081](0081-git-folders-in-the-working-folder-are-read-only.md) every one that is below the working folder when the command starts,
   except one an earlier command of the same thread made, in a worktree or the Scratchpad (0081 point 10); not one
   the command makes itself. (4) No network for commands (O-11), but for two ways out the owner accepted in
   [0068](0068-commands-may-reach-the-network-per-run-and-registries-through-a-proxy.md): the package registries on the user's list, and a
   run the user approves with the network. Such a run can reach a forge, and Saffron does not limit the hosts it reaches: what stops a
   push there is only that the sandbox hides the home folder's credentials and a repository's remotes; one it finds elsewhere it can
   use (R-003). Layers 1 to 3 hold for it as for any other.
2. **Mentions (step 1, X2c-B1).** With every `'`, `"` and `\` removed, a run of word characters
   mentions git when its last `/`-part is `git`, starts `git-`, or is `gh`, `hub` or `glab`. No
   mention: the guard says nothing and 2b's path continues.
3. **Plain (step 2; B1, R2-1, R3-1, R4-2).** With a mention anywhere in the command, it is unsure
   unless every mention is the command word of a simple command at top level or in a `( … )`
   subshell (not in `$( )`, backticks, process substitution, braces, quotes, a here-document, or as an
   argument of `env`, `xargs`, `sh -c`, `timeout`, `sudo`, `find -exec` and the like), spelled
   literally `git` (not a path, not a dashed form), and none of these appears anywhere in it: an
   assignment, leading or alone; `export`, `declare`, `typeset`, `readonly`, `local`, `unset`,
   `source`, `.`, `hash`, `alias`, `enable`, `builtin`, `command`, `shopt`, `eval`, `exec`,
   `function`, a `name()` definition; `cd`, `pushd`, `popd`; a word with a path part `.git`,
   `.gitattributes` or `.gitmodules` (any case; `.gitignore` and `.github` are fine). A command word
   holding `$`, a backtick, `*`, `?`, `[` or `{` is unsure.
4. **Global options.** Only the inert ones are plain: `--no-pager`, `-P`, `--no-replace-objects`,
   `--literal-pathspecs`, `--glob-pathspecs`, `--noglob-pathspecs`, `--icase-pathspecs`,
   `--no-optional-locks`. `-C`, `--git-dir`, `--work-tree`, `--namespace`, `--super-prefix`,
   `--exec-path`, `--config-env`, `-c` and `--bare` make it unsure; their value is skipped so a
   publishing subcommand behind them is still `git_publish`.
5. **Subcommands: a positive list (X2c-B2 as replaced by B2, R2-2).** Only listed read-mostly
   built-ins go on to the thread's rules and the user; `branch`, `reflog` and `remote` in their
   listing forms only; each listed subcommand only with options on its known-safe list (excluded,
   for example: `checkout -b/-B/-p`, `switch -c/-C`, `add -p/-e/-i`, `restore -p`, `hash-object -w`;
   unsure everywhere: `--ext-diff`, `--textconv`, `--filters`, `--exec`, `--output`, `grep -O`,
   `--show-signature`, anything unrecognised, an expanding argument before `--`). `config`, `reset`,
   `symbolic-ref`, `init`, `help`, `sparse-checkout`, `verify-commit`, `verify-tag` are not listed.
   An unlisted subcommand, including an alias, is unsure. A test checks the list against the
   installed git.
6. **Refused set (step 3, D-24, X2c-B1, X2c-B2), `fixed:git_publish`.** `gh`, `hub` and `glab` with
   any arguments; git's `commit`, `commit-tree`, `merge`, `pull`, `push`, `rebase`, `cherry-pick`,
   `revert`, `am`, `stash`, `send-email`, `request-pull`, `subtree`, `filter-branch`, `filter-repo`,
   `replace`, `notes`, `update-ref`, `tag`, and the plumbing and bridges that commit or push by
   another name (`send-pack`, `http-push`, `fast-import`, `replay`, `imap-send`, `quiltimport`,
   `archimport`, `cvsimport`, `cvsexportcommit`, `svn`, `p4`).
7. **Messages (Core's `PermissionMessages`).** `git_publish`: "Saffron never lets an agent commit,
   push or open a pull request. Leave your changes in the folder; the user publishes them."
   `git_unsure`: "Saffron could not tell what this command does with git, so it did not run. Run git
   on its own as `git <subcommand> …`, with nothing around it." The turn continues.
8. **What the guard guarantees, and what it does not.** It guarantees that a command it lets through
   names git only as a plain listed command whose program, configuration and repository the command
   itself does not change. It does not see a command that reaches git without naming it (a script,
   `make publish`, `npm run release`, a variable set in an earlier call), the CLI's starting
   environment, or earlier commands in the session (V2c-19). Those are held by layers 3 and 4 and the
   git pin, while the sandbox holds and the command has no network. This record said that a slice that
   gives commands network must exclude the forge and revisit R-003. 0068 did not exclude it, and R-003 was
   rewritten on 2026-12-23: approving a run with the network is approving that it may reach a forge.

## Rationale

Every list of dangerous forms in 2b and 2c leaked under review, each time by a spelling that changed
which program runs, what it reads, or which repository it reads. A positive list inverts the burden:
the guard needs to know only the forms it lets through, and a form nobody thought of is refused. The
cost is false refusals, which tell the agent what to do instead, against a guarantee that holds
without the guard: the sandbox makes the repository read-only and gives commands no network, unless
the user approves a run with it.

## Consequences

- **Positive:** AC-5 holds as read in feature 0004 section 12 (`GitGuardTests`, built from section
  6.3 and every review round's rows, each enforcing line mutated and seen red); a refused attempt is
  recorded with no card to dismiss.
- **Negative / trade-offs:** `git -C sub log`, `cd sub && git status`, `grep -rn "git push"` and
  `GIT_PAGER=cat git log` are refused; agents must run git plainly from the working folder.
- **Risks:** R-003 (treated as above; residual: a route that does not name git, held by the sandbox
  while it holds, and in a run approved with the network only by the credentials it cannot find; M-C3 and the sandbox layers owed after Y-1). R-034's V2c-19.

## Related Decisions

- [0025](0025-slice-2b-permissions-and-approval.md) (amended),
  [0012](0012-git-snapshots-and-publish.md) (refined),
  [0026](0026-exception-r-030-exact-always-allow.md),
  [0029](0029-slice-2c-spawn-contract-and-isolation-canary.md),
  [0028](0028-saffron-runs-git-against-untrusted-repositories.md)

## Amendment 1 (accepted on record, 2026-12-23): `[ … ]` and `{ …; }` are read

Issue #35. Point 3's rule on command words also refused any command with a `[ … ]` test or a `{ …; }` group, with no git in it, the
owner's own check among them. Now:

1. **With a mention of git, nothing changes.** Such a command beside a test or in a group is refused as it was, even
   `{ git status; }`.
2. **With no mention, a command with a test or a group is let through only when a second, small reader (`PlainCommand`) reads all of
   it and every part is on its list.** Anything not listed stays unsure, as before. The first version of this amendment listed what
   to refuse instead, and its review found some forty commands past it.
3. **What is on the list:**
   - Text: plain characters, single and double quotes, comments outside `$( … )`, `$name`, `$1`, `$?`, `$#`, `$@`, `$*`, `${name}`, `${1}`,
     `${?}`, `${#}`, `${#name}`, a plain default or pattern (`${x:-a}`, `${x%b*}`), `${PIPESTATUS[0]}` with a number, and `$( … )` read the
     same way. No backslash but a line continuation after a blank and `\n` in double quotes; no backquotes, `$(( ))`, `${x@P}`, `${!x}`, `$' '`, here-document, `<( )`, function, array or `case`.
   - Structure: `;`, line breaks, `&`, `&&`, `||`, `|`, `( )`, `{ }`, `if`, `while`, `until`, `for … in`, redirections to or from a
     file, and `2>&1`, `>&2` and `1>&2`; no other `>&`, no `|&`.
   - Assignments: on their own, to a lower-case name, as no such name but `histchars` and `auto_resume` is a setting of bash's (those, `npm_…` and upper-case names are unsure); never
     before a command, as MSBuild reads any variable as a property.
   - `[` and `test` with one, two or three words after any `!`, the operator written out, no `-v`, `-R`, `-a` or `-o`, and each operand
     one word. bash does not evaluate an operand there, even of `-eq`. `printf` with its format written out, no option, no `%n`.
   - `echo`, `true`, `false`, `:`, `cd`, `pwd`, `exit`, `return`, `break` and `continue` with nothing, a number or `$?`,
     `set -euo pipefail`, and `cat`, `head`, `tail`, `wc`, `ls`, `cut`, `tr`, `basename`, `dirname`, `realpath`, `readlink`, `stat`, `date`, `sleep`, `seq`, `mkdir`, `rmdir`, `touch`, `rm`, `tee` and
     `mktemp` with any arguments; the other reading programs only in the forms
     [0072](0072-allow-reading-and-builds-for-a-thread.md) lists; `cp`, `mv`, `ln` and `chmod` with plain words. Any listed command may
     follow `timeout <duration>`.
   - `dotnet` (build, test, restore, format, run, a `.dll`), `npm` (ci, install, test, run, ls), `cargo` (build, test, check,
     clippy, fmt, run), `go` (build, test, vet, fmt, run), `node` (also `--test` or `--check`) with a file written with a `.` or `/`,
     `pytest` without its debugger, and `make` with targets and `-j<n>` only. Not `npx`, which runs any package. Their arguments are single words of letters, digits and `_ . / : = , @ + -`: no expansion, no
     space, no `%`, so none holds a command with arguments. The one that may expand is `dotnet`'s
     program, one word that ends in a written `.dll`: no option or command of dotnet's ends so, though `@x.dll` is a file of arguments.

   So `bash build.sh`, `python3 x.py`, `npm test -- "$name"` and `N=1; [ … ]` are still refused beside a test or in a group, wrongly but
   safely.
4. **The limits accepted.** The reader sees the command, not what a listed program goes on to run: a project's own scripts, targets and
   packages; packages it fetches (`npm install x`, `go run x@latest`); a program or setting named in an option (`go test -exec=x`,
   `npm test --node-options=x`); a file the command itself wrote and then ran (`printf … > a.mjs; node a.mjs`); a program file that is itself an
   interpreter and runs its input (`dotnet` with `fsi.dll`, `node` with `npx-cli.js`); or git, when a listed
   program runs it itself (`npm install` of a git address, `go build`). A command with neither a test nor a group is
   read exactly as before, so `env $G push` alone still says nothing.
5. **The guard is not the lock.** It says what a command is about; the sandbox is the lock: git folders are read-only to a
   command as point 1(3) of the decision says ([0081](0081-git-folders-in-the-working-folder-are-read-only.md)), and, the package
   registries aside, it has no network unless the user approves it for that run, which may then reach a forge (point 1(4), R-003).

The allowance for reading and builds (0072) has a reader of its own, which refuses both forms; it is unchanged, so such a command is
still asked about each time.

Checked by `GitGuardTests`, which holds every form the review found, puts every command the guard refuses beside a test and in a group,
and so holds those forms fixed. By hand, 3,534 commands newly let through, made by cutting up and joining those forms, were run three times
each in bash with a stand-in `git`, and none reached it; of those the first version let through, 329 did. The build programs themselves were not started with a stand-in, so what is said of their
arguments is from how they read them. The random comparison made for the first version is no evidence for any of this: it did not
build the forms that got through.

## Amendment 2 (accepted on record, 2026-12-30): a table for each subcommand, and git in a list

Feature [0054](../features/0054-fewer-wasted-commands.md), AC-6a to AC-10; [0091](0091-a-threads-tmp-is-kept-and-plain-git-may-stand-in-a-list.md) points 5 and 6.

1. **Each subcommand has a table of its own** (`GitOptions`): the options it may carry and what each takes. Every word before `--` is read.
   A value given as a word of its own may not start with `-`, and a format may not ask for a signature. The tables are compared with the installed git by
   `GitOptionTablesTests`.
2. **Two readings, both positive.** The first calls a command plain only when nothing in it sets a variable, changes the shell or names a `GIT_` or `GH_` variable, and one of these holds.
   (a) It is straight: no reserved word but `!` and `time`, no test, no arithmetic, no `${…}` but the plain forms, and every argument of a bash builtin written out (but for `echo`, `:`, `true`,
   `false`, `pwd` and `wait $!`). Other programs may be given anything.
   (b) `PlainCommand` reads it whole and lists every command in it, or the command is git in a plain form, a `for`, a `read -r` (with `-d ''`, after `IFS=`) or a `set`; the names set are lower-case
   ones that nothing reads as a setting. So a loop or an `if` may stand beside git when all it runs is known. In both, `set` may only turn `e`, `u`, `x` and `pipefail` on or off.
   Text whose end bash and the reader might see at different places is unreadable: a backslash in `$'…'`; a comment, a nested quote, `${` or `$[` in `$(…)`; `$$` right before what a dollar
   opens; `>&-` with a word right after it; a here-document whose word isn't letters, digits, `_`, `.` and `-`, or whose line goes on in a quote; a comment that ends in a backslash. The folder check
   refuses the same, but reads the plain forms of `${ }`, of `$'…'` and of a joined line in a here-document. `ReadersBesideBashTests` compares both with real bash, in the sandbox.
   `branch`, `reflog` and `remote` take no `--`: what follows it there is a branch to make or a command, not a path. `blame` and `annotate` read options after a `--`, so no word there may start with a dash or expand.
   A positive rule replaced a list of what changes the shell, which leaked at each review.
   The second: a command it refuses only for a `cd`, a mention of git or the name of a file that steers it is read whole
   by `ShellWords`. It is plain when every part is a `cd` to one written-out folder that stays in the working folder with links followed, a listed git
   command, `command -v`, a reading form ([0072](0072-allow-reading-and-builds-for-a-thread.md)) or a known build; one `( … )` around it all changes nothing. In a plain git command a word that is written out is only text, whatever it names, but for the files that steer git. One `{ …; }` of listed git commands, alone, may
   write to a path under `/tmp/`. Everything else is refused as before.
3. **Git's user settings are pinned to an empty file** for a run of a command the guard calls plain (`GIT_CONFIG_GLOBAL`, git 2.32). `.gitconfig` and `.config/git` are among the names
   that steer git. Where the sandbox's git isn't the system's own at 2.32 or later, only reading forms and such a `cd` may stand beside it: there a command such as
   `npm test; git status`, plain until now, is refused.
4. **A refusal has a cause** (`GitCause`), in one order with publishing first, and one fixed sentence each for the agent and for the user's row.
5. **On a Mac** the reason a `cd` is safe must be checked again: on Linux every run has git's repository pinned
   ([0090](0090-commands-on-a-mac-run-in-a-seatbelt-sandbox.md)).
   The same goes for a folder or link that a command changes after the guard looked. A `cd` that may be skipped or fail is checked from where the shell may still be
   (`StaysInside`); one that is there but can't be entered counts as entered. On Linux git's repository, work tree and settings are pinned whatever the folder, and the sandbox shows only the folders it was given.
6. **A command that only mentions git runs no git by its own words,** so a thread allowance, a rule or the approving agent may answer for it.

Plain still never means allowed, and the guard is still not the lock.
