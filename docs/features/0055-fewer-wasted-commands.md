# 0055 — Fewer wasted commands

**Date:** 2026-12-30
**Status:** Pieces 1 to 4 are built (2026-12-30). Piece 1: infosec APPROVED WITH COMMENTS and the code review PASS WITH COMMENTS, 2026-12-30, fixed. Pieces 3 and 4: infosec APPROVED WITH EXCEPTION, 2026-12-30, R-108, its findings L-1 to L-4 fixed; the code review of 855a73b9 PASS WITH COMMENTS, fixed. Piece 2: the code review of 79bfb784 PASS WITH COMMENTS, 2026-12-30, fixed; infosec's findings on 79bfb784 fixed as it asked; infosec's final verdict, 2026-12-30: APPROVED WITH COMMENTS, its last forms in the folder check fixed as it asked; part 4 as a whole: APPROVED WITH EXCEPTION (R-108). Infosec's design review (2026-12-30): REQUIRES CHANGES, 1 High, 9 Medium, 7 Low, all taken in below, but M-3, M-4 and M-8; then APPROVED WITH EXCEPTION (R-108), taken in. M-9, what the approving agent is told, waits for part 5's live test: on record, with infosec's agreement. The owner (Gareth Hughes) accepted a `/tmp` shared by the whole thread, without questions of its own, 2026-12-30: "I don't want it to always come to me, defeats the point of the agent, I think sharing /tmp is fine, it's standard way to use a computer".
**Decision:** [ADR 0088](../decisions/0088-the-fixes-from-the-first-real-run-come-before-slice-8.md), part 4; [ADR 0091](../decisions/0091-a-threads-tmp-is-kept-and-plain-git-may-stand-in-a-list.md)

## Summary

Commands that did no harm were refused, and work was done twice. **It ends when** the forms below that should run do, a log an agent wrote to `/tmp` is there at its next command, and a check still starts with an empty one.

## 1. What agents are told (piece 1)

- **AC-1** Every agent that can run commands is told: use paths from the top folder rather than `cd`; a `cd` stays in effect for the next commands of the turn, and the result says so. A project's command that belongs to a folder still starts in that folder (feature 0051, AC-23): the words must not speak against it.
- **AC-2** It is told to run git in a command of its own, or in a list of plain commands, with no variable, function, `$(…)` or here-document in the same command.
- **AC-3** An agent that has Write or Edit is told to make and change files with them, never with a command: no here-document, no `sed -i`, no script that writes them. The `run` tool's own text says the same. One without them is told nothing of it.
- **AC-4** When a command of an agent ends in another folder than it began in, its result says: "The next command you ask for in this turn starts in `web/`, not in the top folder." Back at the top, it says that. The name is relative, one line, without hidden characters, at most 200 characters. It is the folder Saffron will start in, never one read from the output. One that can't be shown exactly as it is, holds a quote or a backtick, or is too long is called "another folder". Nothing is said when the folder didn't change, or in a workflow's `run` step.
- **AC-5** A refused `cd` out of the working folder to `/tmp/…` says that full paths under `/tmp` work without `cd`.

**As built (2026-12-30).**

- **What it costs.** The preamble of a thread with the assistant and the default sites went from 315 to 405 words; an agent with no file tool that writes gets 58 of those 90. The `run` tool's text went from 286 to 304 words, or to 283 without such a tool. An agent with no command tool is told none of it.
- **One command elsewhere (AC-1).** Agents are told to give it the path, or to `cd` first in a command of its own, never brackets: those match no allowance, and the git guard refuses git in them. A test holds each command the preamble shows to what an allowance reads or the guard calls plain.
- **"The top folder"** is said in every thread, as a Scratchpad thread has no project.
- **A project's command (AC-1).** Brackets, or a `cd` in the same line, match no allowance. So where commands are listed under folders, the words are now: first `cd` to its folder in a command of its own, then run its line exactly as written.
- **Who has the file tools (AC-3).** The bridge is told with the run's list of tools (`changes_files`), left out when false.
- **The folder (AC-4).** `NextFolder` works it out as the runner does, from the folder on disk, links followed. Of two commands asked for together, each says what holds as it ends, also when the other moved the folder. A folder in the project that is gone when its command ends counts as the top at once; one outside is still told by the next command, as in feature 0022. A folder line with a NUL, which only a forged one has, is ignored, so the command keeps its result.
- **`/tmp` (AC-5).** Only for a `cd` or `pushd` whose written-out target is `/tmp` or in it. It doesn't say that files stay there. A command whose text the folder check can't read is told so in words of its own, not that it leaves the folder. The user's row is unchanged.
- **Issue #114.** Done, see feature [0005](0005-slice-2d-snapshots-and-diff.md), section 5.

## 2. Git in a list (piece 2)

The guard is not the lock; the sandbox is (ADR 0081). What it calls plain must still never commit, publish, or change which git or which settings are used.

- **AC-6** These run through the guard as plain and go on to the thread's rules and the user:

  | Form | Refused today because |
  |---|---|
  | `cd <the working folder or one in it> && ls \| grep x; git status --short` | `cd` counts as changing the shell |
  | `cd web && npm test; cd ..; git status` | the same |
  | `grep -rIn "check" --exclude-dir=.git . \| head -30`, `find . -not -path './.git/*'`, beside `git log --oneline` | a mention of git |
  | `echo "== git status"; git status`; `grep -rn "git" docs` | the same |
  | `ls src/hub`; `dotnet test tests/Hub` | a path part reads as a forge's program |
  | `git ls-files -m -o --exclude-standard` | a form not on the list |

  The guard first judges a command as today. Only when it is unsure solely because of a `cd` or a mention does it read the whole command with `ShellWords`: no line break, expansion, group, assignment, function, here-document or background, and no redirect but to `/dev/null` and `2>&1`. It is then plain only if every part is one of:
  1. `cd` with exactly one written-out argument, not empty, without a glob or a leading `-`, which the folder check has kept in the working folder;
  2. the bare word `git`, not under `timeout`, with only today's harmless global flags, then `status`, `diff`, `log`, `show`, `ls-files`, `rev-parse`, `blame`, `grep` or a listing `branch`, with options from that subcommand's own table and no glob before `--`;
  3. a reading form (`CommandAllowances.IsReading`), `echo` included;
  4. a known build (`BuildArguments.Accepts`).

  A mention is text only in the arguments of 3 and 4 (and, as built, of 2); names that steer git may stand only in the arguments of 3. Plain never means allowed: git still asks each time.
- **AC-6a** Each git subcommand has its own table of options, each with what it takes, for every command the guard judges, not only lists. No word is skipped unread. `-m` and `-o` are for `ls-files` only. A format that asks for a signature is refused, in every subcommand that takes one: `%G` in `log` and `show`, `%(signature…)` in `for-each-ref`. The tables are tested against the git that is installed. This comes first.
- **AC-7** `{ git diff --name-only HEAD; git ls-files --others --exclude-standard; } > /tmp/f` is plain only when the whole command is one such group of parts of kind 2, with at most one `>`, to a written-out path under `/tmp/` that holds no `..`. With anything after it, it stays refused, with its reason.
- **AC-8** These stay refused: an assignment, `export`, `unset`, a function or `$(…)` beside git; `git -C`; a here-document whose text mentions git, to a file or a program; a mention that is piped to a shell or written to a file that is then run; `.gitattributes` and the other files that steer git. `.gitconfig` and `.config/git` join those names. A command the guard calls plain runs with git's user settings pinned to an empty file; where git is older than 2.32, anything beside git but a reading form or such a `cd` is refused.
- **AC-9** A refusal gives its own cause and what to do, one of a fixed set of sentences, for the agent and in the user's row. Such as: "The text you are writing mentions git. Write the file with your file tools instead.", "Run git in a command of its own: this one sets a variable." It quotes nothing of the command. The causes have a fixed order, publishing first. The advice to use file tools goes only to an agent that has them, never for a file that steers git, and says not to put git commands in a script.
- **AC-10** Every refused form of `GitGuardTests` stays refused, but for a named list that AC-6 frees; real git with a stand-in pager, external diff and `~/.gitconfig` (written by name, by a copy, by a build) runs none of them; the test that runs real bash with a stand-in for git covers the new forms, both ways.

**As built, piece 2 (2026-12-30; both reviews' findings on 79bfb784 fixed):**

- The first reading is `GitGuard`, the options `GitOptions`, the second reading `GitGuard.List.cs`, the causes `GitGuard.Causes.cs`. The tests are `GitOptionsGuardTests`, `GitOptionTablesTests`, `GitListTests`, `GitCauseTests`, `GitSettingsPinTests` and `GitBesideTests`.
- Freed of `GitGuardTests`' refused forms, by name in `FreedInAList`: `echo git`; `grep -rn "git push" docs/`; `cd x && git log -p`; `cd sub && git status`; `cat .git/config; git status`; `ls x/.git && git log`; `{ git status; }`.
- A `cd` is also refused beside git when a link takes it out of the working folder as it stands when the command is judged.
- The pin is laid where every command starts (`CommandRunner`). The version is that of the git Saffron found, and counts only when that is in one of the system's program folders (`SystemPrograms.Holds`, from the sandbox's `CommandPlatform`; on Linux `/usr/bin/git` or `/bin/git`) and nothing comes before it on the sandbox's search path. Otherwise git counts as older than 2.32.
- Added to the tables on record, 2026-12-30: `git branch --show-current`, alone; `-w`, `--ignore-space-at-eol` and `--ignore-blank-lines` for diffs; `git grep` `-c`, `-o`, and `-A`, `-B`, `-C` with a number in digits; `git ls-files` `-c`, `-d`, `-t`. `git blame -S` stays out. `ShellWords` reads `> /dev/null` and `2> /dev/null` as without the blank, for thread allowances too (feature 0031).
- After infosec's reviews (M-1), the first reading is positive (ADR 0030, amendment 2, point 2; `GitShellStateTests`). Newly plain: a `for`, `while read -r` or `if` beside git whose every command is known (`for f in a b; do git log -- "$f"; done`); `set +e`, `set -o errexit`; `! git diff --quiet`; `time git status`. Ordinary commands that were plain and are now refused beside git: a loop, an `if` or a `test` with a program that isn't known in it (`if …; then ./x; fi`), `while read f` without `-r`, and one that gives `"$f"` to `grep` or `sed`; `[[ ]]`; arithmetic; `${x/a/b}`, `${x:1}` and other `${…}` that `PlainCommand` doesn't read; `case`; `trap`; `if command -v x`; `printf '%s' "$x"` beside a program that isn't known; `wait -n`, `wait $pid`, `kill $!`; `printf '---\n'` (an error in bash; `printf -- '---\n'` is plain); a bare `read`; `$'…'` with a backslash in it; brace expansion in a loop; `case` as a word outside quotes in `$(…)`; `env | grep GIT_DIR` (the bare `GIT_` stays plain); a `$(…)` with a backslash, a comment or a quoted `$(…)` in it; a here-document whose text expands and holds `\"` or a line that ends in `\`.
- A cause was added, `Flow`: an `if`, a loop, arithmetic or a `${ }`. `if git push` and `for …; do git push` are now told as publishing.
- After the code review of `4b3979aa`: a word written out in a plain git command is only text, so `git log --grep git` and `git diff -- src/hub` are plain (names that steer git are not). So are a list that is wholly in one `( … )`, `command -v git`, a `cd` to a folder called git where no git runs, and `git --version`. `GitGuardTests`' `FreedInAList` names what is freed of its forms.
- Two more causes: `Subcommand` (`cd web && git add a.txt`) and `Named` (git named other than as the program: `npm run git`, `sh -c 'git status'`). `GitCauseTests` holds the exact words for a table of ordinary commands.
- A `cd` that may be skipped, is in a pipeline or whose folder isn't there may leave the shell where it was: a later `..` is checked from there too, so `cd nosuch || cd ..; git status` is refused.
- More options, 2026-12-30: for diffs `-M`, `--find-renames`, `--no-renames`, `-G`, `-W`, `-R`, `--compact-summary`, `--histogram`; `--branches`; `ls-files --stage`; a listing `branch` with `--contains`, `--no-contains`, `--merged`, `--no-merged`, `--sort`, `--format`, and never a word of its own, which would make a branch; `grep -W`, `-P`, `--untracked`; `blame -w`; `merge-base --is-ancestor`; `status --show-stash`; `apply --reverse` and `-R`, which write what a plain `git apply` writes.
- Still refused, though harmless: a line break between the parts of a list; `cd src/git; git status`; `git remote` and `git reflog` in a list.
- After infosec's review of `79bfb784`: a text whose end bash may see elsewhere is refused beside git and by the folder check (ADR 0030, amendment 2, point 2). Newly refused beside git, though ordinary: `$(basename ${f%.cs})` and any other `${ }` inside `$( )`; `<<"E O"`; `$$"text"` and `"$$"`. Newly refused by the folder check, for any command: a `${ }` with a quote, a bracket or an escaped one in it, inside `$( )`, backquotes or a subshell; `$'it\'s'`; a `cd` in backquotes in double quotes that leaves the folder.
- After infosec's final look at `f046b86b`, the folder check reads every `${ }` whole or refuses it. Newly refused by it, for any command: `"${x%"$y"}"`, `${x:-'a b'}`, `map["k"]=1`, `a[$((i+1))]=1`, `ls x[[:digit:]]`, `"foo$[0-9]"`, a `case` inside `$( )`. Measured, 2026-12-30: none of the 289 commands agents had run in the owner's Saffron, and 9 of 58,883 from building it, are refused by these forms that weren't before. It also refuses `${ command; }`, which bash 5.3 runs in the shell itself, and takes a `#` right after `$( )`, a quote, an array or `<( )` for part of the word. An expansion that makes the command's own name, or is empty before it, stays the known limit in R-075.
- After the code review of `79bfb784`: a name such as `GIT_DIR=x` in a plain git command's own words is only text (`git log -S 'GIT_DIR=x'`), and the `Flow` and `Unreadable` refusals name a `case`, a `test` and a `read`, and offer git in a command of its own.
- In a loop beside git, `grep` (with options that only choose what it prints) and `sed -n` with line numbers may read `-- "$f"`.
- `ReadersBesideBashTests` runs short texts, harmless by what they are made of, in the sandbox: every one with up to three marks before a `cd` or an assignment, and 2,000 drawn at random with a fixed seed. It finds short forms only; the longer ones are in `GitShellStateTests` and `FolderCheckTests`.
- The words of the refusals are provisional, for the designer.

## 3. The tool home and the runtime folder (piece 3)

- **AC-11** `DOTNET_CLI_HOME` and `XDG_RUNTIME_DIR` name `/run/saffron/home` and `/run/saffron/runtime`, each the user's alone, empty at each command, on a file system no other command sees. `/run/saffron` itself, where the registry socket is, is neither. Builds, restores and a throwaway database's sockets work as before.

## 4. A `/tmp` that is kept (piece 4)

- **AC-12** A file an agent's command wrote in `/tmp` is there at the thread's next command: in a later turn, in the next step of its workflow, in the next round.
- **AC-13** It isn't there in another thread, in a check, in a `run` step, in a run with the network (whose agent is told so), or after Saffron starts again. It is never the computer's own `/tmp`.
- **AC-14** The folder is in Saffron's data folder, the user's alone, and on the list of what no command can otherwise see. Saffron never follows a link in it when it measures, cleans or deletes it. It is renamed aside, then deleted; what is left from before is cleared at start, before any command can run.
- **AC-15** It holds at most 2 GiB and 100,000 entries, by size on disk and by apparent size, measured after each command within 2 s. After each command, once all its processes have ended, sockets, pipes, devices and setuid bits are removed. If they may not have ended, or it is past a limit, or anything can't be read, the folder is replaced with an empty one and the result says so. Its mode is set back to the user's alone. Cleaning, measuring and replacing happen while the command still holds the working folder; past the 2 s counts as past a limit. When no agent reads that command's result (a Stop, a step's end), the next result an agent of the thread gets says it. A replaced folder that can't be deleted yet waits for the next start and blocks nothing. Nothing in it is looked at for git. Nothing left there refuses a later command: such a refusal replaces the folder and the command starts again.
- **AC-16** Where the working folder or the target of another mount is at, under or above `/tmp` (the sandbox's own root aside), commands get an empty one as today, and the agent is told that.
- **AC-17** Only an agent's own command asks for the kept `/tmp`, in one place; the default is an empty one. So a check, a `run` step, a self-test, a run with the network and `command-finder` get an empty one. The sandbox's arguments for them are, byte for byte, those of piece 3.
- **AC-18** The words that say `/tmp` is empty at each call (`McpResults`, `SaffronPreamble`) are true for who reads them. Agents are told that `/tmp` is shared by the thread's agents, that a log there may be another's or old and proves nothing by itself, and that a run with the network and a check don't see it.
- **AC-19** A command that names `/tmp` is asked about like any other: by the thread's rules and allowances, by the approving agent where it is on, else by the user (owner, 2026-12-30). What the approving agent is told of `/tmp` is put right in part 5, with that part's live test; until then its instructions stay as tested. It is never told "no agent wrote" of a file under `/tmp`: a test holds that. Part 5's live set has cases split over two commands, one writing to `/tmp` and one using it.

**As built, pieces 3 and 4 (2026-12-30; infosec APPROVED WITH EXCEPTION, 2026-12-30, R-108, its findings L-1 to L-4 fixed):**

- Core has only the contract: `ThreadTemporary` (`src/Saffron.Core/Commands/ThreadTemporary.cs`), `SandboxPolicy.Temporary`, and `NewTemporary`, `SweepTemporaries` and `DeleteTemporaryAsync` of `ICommandSandbox`, which do nothing for a sandbox that keeps none. The folder, its limits and its cleaning are `src/Saffron.Sandbox/ThreadTemporaries.cs`. The one place that asks for it is `ThreadEngine.RunCommandAsync`. That `/tmp` is where a command sees it, and the tool home and runtime folder in `/run/saffron`, are the Linux sandbox's to say ([feature 0054](0054-a-neutral-command-path.md)): Core's command code names none of them. What agents are told of `/tmp` is with the preamble (`src/Saffron.Core/Threads/TemporaryNotes.cs`).
- The folder is bound at `/tmp` only after the sockets and the git folders have been looked for, from mounts with an empty `/tmp`. So nothing in it is looked at for either, or can refuse a command.
- **The network:** a run the approving agent let reach the sites it names (feature 0046, AC-6a) has an empty one too, and its agent is told.
- **When it is replaced:** the old folder is renamed beside the new one at once and deleted in the background, one at a time, for at most a minute a try, looked at before each entry. What is left is tried again with the next one, and at the next start. Deleting a thread waits at most 5 s for its own; past that, it goes on in the background. A deletion finished at start leaves its thread's `/tmp` to the start's sweep, which has all of them, and waits for nothing. Each folder in it is moved to its top first, so a tree of any depth, closed folders and names that aren't UTF-8 are all deleted.
- **When Saffron can't make it:** the command has an empty one, and its agent is told. When bwrap can't bind it, another takes its place and the command starts again, once. When that one can't be bound either, the command is refused, and until Saffron starts again the thread's later commands have an empty one, and are told.
- **When something unexpected fails as a command ends:** the folder is never given again as it is; another takes its place. As with one that went between two commands or that bwrap couldn't bind, the next result says that what was left there is gone.
- A stopped command whose processes are known to have ended leaves what it wrote. Where `pidfd_open` isn't available (blocked in a container, say; no command runs on a kernel before 5.8, R-077) that is never known, so there the folder is replaced after each command.
- A file with several names counts once. A folder that can't be opened, or a socket that can't be removed, counts as "can't be read". A file without read permission stays.
- **What it adds to a command** (this machine, ext4, median of 25, `true`): empty, 19.4 ms against 17.6 without it; 50 files, 20.6 against 19.5; 99,900 files, 199 against 17, all of it the look through them.
- Tests: `KeptTemporaryProbeTests` (real bwrap), `KeptTemporaryTests`, `ProjectCheckTests.No_part_is_given_the_tmp_the_agents_share`, `ToolchainProbeTests`, `SandboxArgumentsTests`.
- **AC-18:** the `run` tool also says "Programs a call started end with it, so a lock or pid file left in /tmp is old": each command has its own small process ids, so an old file can name a live process of the next. The preamble says that only the working folder and `/tmp` can be written.
- The words agents get (`TemporaryNotes`, the `run` tool's text, the preamble's) are provisional.

## Pieces

| Piece | Holds | Needs |
|---|---|---|
| 1 Words and the folder note | AC-1 to AC-5 | nothing |
| 2 Git in a list | AC-6a first, then AC-6 to AC-10 | nothing |
| 3 The tool home moves | AC-11 | not at the same time as proposal 0005's part 3 |
| 4 The kept `/tmp` | AC-12 to AC-19 | piece 3 |

With piece 1 or before it: issue #114, a workflow's own changes shown as made outside the thread.

## Out of scope

`git status` without a card; `cd web && npm test` under a thread's allowance; a limit on a command's length; bringing `main` into a thread's branch (part 6).

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | What commands write to `/tmp`, which can hold anything a project holds, is on disk until the thread is deleted or Saffron starts again. None of it is logged |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | Only the agents of the same thread see it; they already share its files |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | Yes | From one command to the thread's life, and never past Saffron's next start |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The provider is told a folder's name it was given by the agent itself |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** PIA needed: an addition to PIA [0001](../privacy/0001-architecture-plan.md), with the inventory rows, before piece 4 is built.
