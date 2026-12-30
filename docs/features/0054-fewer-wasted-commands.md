# 0054 — Fewer wasted commands

**Date:** 2026-12-30
**Status:** Planned; infosec's design review comes first. Pieces 1 and 2 need no answer from the owner unless infosec says so; piece 4 does.
**Decision:** [ADR 0088](../decisions/0088-the-fixes-from-the-first-real-run-come-before-slice-8.md), part 4; [ADR 0091](../decisions/0091-a-threads-tmp-is-kept-and-plain-git-may-stand-in-a-list.md)

## Summary

Commands that did no harm were refused, and work was done twice. **It ends when** the forms below that should run do, a log an agent wrote to `/tmp` is there at its next command, and a check still starts with an empty one.

## 1. What agents are told (piece 1)

- **AC-1** Every agent that can run commands is told: use paths from the project's top folder rather than `cd`; a `cd` stays in effect for the next commands of the turn, and the result says so. A project's command that belongs to a folder still starts in that folder (feature 0051, AC-23): the words must not speak against it.
- **AC-2** It is told to run git in a command of its own, or in a list of plain commands, with no variable, function, `$(…)` or here-document in the same command.
- **AC-3** An agent that has Write or Edit is told to make and change files with them, never with a command: no here-document, no `sed -i`, no script that writes them. The `run` tool's own text says the same. One without them is told nothing of it.
- **AC-4** When a command of an agent ends in another folder than it began in, its result says: "The next command you ask for in this turn starts in `web/`, not in the project's top folder." Back at the top, it says that. The name is relative, one line, without hidden characters, at most 200 characters. Nothing is said when the folder didn't change, or in a workflow's `run` step.
- **AC-5** A refused `cd` out of the working folder to `/tmp/…` says that full paths under `/tmp` work without `cd`.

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

  `cd` counts only with one argument, written out, that stays in the working folder. Beside it only git's reading commands are plain: `status`, `diff`, `log`, `show`, `ls-files`, `rev-parse`, `blame`, `grep`, and listing branches. A mention counts as text only as an argument of `echo`, of a reading form (ADR 0072) or of a known build, when every command in the line is one of those, plain git, or such a `cd`.
- **AC-7** `{ git diff --name-only HEAD; git ls-files --others --exclude-standard; } > /tmp/f` is plain if the guard can read a brace group without loosening anything else. If it can't, it stays refused with its reason, and the brief says so.
- **AC-8** These stay refused: an assignment, `export`, `unset`, a function or `$(…)` beside git; `git -C`; a here-document whose text mentions git, to a file or a program; a mention that is piped to a shell or written to a file that is then run; `.gitattributes` and the other files that steer git. `.gitconfig` and `.config/git` join those names.
- **AC-9** A refusal gives its own cause and what to do, one of a fixed set of sentences, for the agent and in the user's row. Such as: "The text you are writing mentions git. Write the file with your file tools instead.", "Run git in a command of its own: this one sets a variable." It quotes nothing of the command.
- **AC-10** Every refused form of `GitGuardTests` stays refused, but those named in AC-6; the test that runs real bash with a stand-in for git covers the new forms, both ways.

## 3. The tool home and the runtime folder (piece 3)

- **AC-11** `DOTNET_CLI_HOME`, the other tool homes and `XDG_RUNTIME_DIR` name folders under `/run/saffron`, empty at each command, on a file system no other command sees. Builds, restores and a throwaway database's sockets work as before.

## 4. A `/tmp` that is kept (piece 4)

- **AC-12** A file an agent's command wrote in `/tmp` is there at its next command, also in a later turn of a thread with one agent.
- **AC-13** It isn't there in another thread, in the next step of a workflow, in the same step's next round, in a check, in a `run` step, or after Saffron starts again.
- **AC-14** The folder is in Saffron's data folder, the user's alone, and on the list of what no command can otherwise see. Saffron never follows a link in it when it measures or deletes it.
- **AC-15** It holds at most 2 GiB and 100,000 entries, measured after each command. Past that, or when it can't be read, the next command gets an empty one, and the result says so. No socket, pipe or device is kept. Nothing left there refuses or delays a later command by more than its measuring, at most 2 s.
- **AC-16** Where the working folder or another mount lies under `/tmp`, commands get an empty one as today, and the agent is told that.
- **AC-17** A network self-test, a check and a `run` step get an empty `/tmp` by policy, never by leaving something out. The sandbox's arguments for them are, byte for byte, those of piece 3.
- **AC-18** The words that say `/tmp` is empty at each call are true for who reads them.

## Pieces

| Piece | Holds | Needs |
|---|---|---|
| 1 Words and the folder note | AC-1 to AC-5 | nothing |
| 2 Git in a list | AC-6 to AC-10 | infosec's design review |
| 3 The tool home moves | AC-11 | infosec's design review; not at the same time as proposal 0005's part 3 |
| 4 The kept `/tmp` | AC-12 to AC-18 | piece 3; the owner's answer |

With piece 1 or before it: issue #114, a workflow's own changes shown as made outside the thread.

## Out of scope

`git status` without a card; `cd web && npm test` under a thread's allowance; a limit on a command's length; bringing `main` into a thread's branch (part 6).

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | What commands write to `/tmp`, which can hold anything a project holds, is on disk for a step, a thread or until Saffron starts again. None of it is logged |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | Only the same agent, in the same step or thread, sees it, as it could within one command |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | Yes | From one command to a step or a thread, and never past Saffron's next start |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The provider is told a folder's name it was given by the agent itself |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** PIA needed: an addition to PIA [0001](../privacy/0001-architecture-plan.md), with the inventory rows, before piece 4 is built.
