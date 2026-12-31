# 0057 — A thread without the sandbox

**Date:** 2026-12-31
**Status:** Planned. Infosec's design review, 2026-12-31: REQUIRES CHANGES, 2 High, 9 Medium, 6 Low, taken in below. In two places not as it asked, since the owner wants commands allowed here: a git command Saffron doesn't know, and a command that names Saffron's own data, are asked about with a fact for the approving agent, not refused (M-6, M-8). The owner accepted R-111 and PIA 0011, 2026-12-31 ("yes"). Piece 1 is built (2026-12-31; reviewer PASS WITH COMMENTS and infosec APPROVED WITH COMMENTS, fixed); piece 3 is in review. Built after feature 0056 and before part 6. The owner (Gareth Hughes) decided the direction, 2026-12-31 (ADR 0093).
**Decision:** [ADR 0093](../decisions/0093-a-thread-can-run-without-the-sandbox.md)

## Summary

Tests that need Docker or a database, and tools that need the user's own settings, can't run in the sandbox. **It ends when** the user turns the sandbox off for a thread in the message box, an agent there runs a test against a local container and commits its work, and Saffron's own Commit, Push and removal of the worktree still tell the truth.

A rule for all of it: with the sandbox off, no command but a push, a pull request or another publish gets a new reason to come to the user.

## 1. Saffron tells the truth about an agent's commits (piece 1; useful by itself)

- **AC-1** The Commit panel lists what differs from HEAD as well as from the first snapshot: a file already committed as it stands isn't offered. When all is committed, the panel offers Push, and a workflow's `publish` step goes on to it. A commit is refused, and the list read again, when HEAD, the branch or the list changed since the panel was read. A changed file that no snapshot holds (ignored but tracked, too large) is never committed, and named when Saffron sees that it changed: not one that was too large or ignored from before the thread and that no commit touched, nor after Saffron's own next commit; git still shows it.
- **AC-2** Beside Push, one line says how many of the commits to be sent weren't made by Saffron, and that no review looked at them. A line, not a question; it opens the list of those commits with their files, and says when one holds something that the final state doesn't. "Made by Saffron" goes by the commit ids in Saffron's own events, never by author or message. In My checkout, when the first snapshot came late, Saffron says it can't tell. Only commits since the thread's recorded start count: what came before can't be this thread's agents', and is mostly the user's own. Another thread's agent may have made it, though, so when a push also sends earlier commits that Saffron didn't make, the line says how many more, as a fact, with no press of its own. The remote-tracking ref isn't trusted for it, as a command could move it; so what a pull or merge brought in since the start counts too. How many a push sends in all is shown only when it sends every one of those. When there is one, files marked `assume-unchanged` or `skip-worktree` are named as not checked. Only the newest 50 commits are looked into, and it says so when there are more. An agent's commit never counts as reviewed, and while there is one, Commit and Push are two presses.
- **AC-3** A worktree is removed after a merge only when its HEAD is on the recorded branch or holds nothing that branch lacks; otherwise it is kept and the thread says why. The question before a thread is deleted counts commits that would be lost that way, and says so when they can't be counted. For AC-2 and AC-3, the repository's grafts, shallow file and commit-graph can't hide a commit.

## 2. The switch (pieces 2 and 6)

- **AC-4** On when a thread starts, unless the user turned it off in the new thread's box, where the warning comes too. Only the user's press turns it; `SandboxSwitchPlacementTests` holds who may name the setter. It is stored with the thread, with an event of its own. A new thread never takes it over from another. All threads marks each thread whose sandbox is off.
- **AC-4a** While Saffron runs, what is in memory decides for this switch, the approving agent's switch and allowances; rules are loaded before the first command without the sandbox. After each such command, and before the next one of any thread, Saffron looks whether another program wrote to its database (SQLite's `data_version`, proven by a test, also after a checkpoint). If so, every thread's sandbox goes on, every approving agent's switch goes off, and one line says why. At start, a thread whose stored state and last switch event disagree starts with the sandbox on. This misses a write to the file itself, one while Saffron is closed, and a program that writes both.
- **AC-5** Off counts only once it is stored. On counts at once; when it couldn't be stored, a line says that the next start would be off again, and Saffron tries again. Turned on, the chip's words say: "Programs a command left running, and changes outside the project, stay."
- **AC-6** It is read for each command, under the thread's lock, not once a turn, and the value that decided is the one handed to the host. Every stored yes but reading carries the state it was given in and counts only there, the one to a project workflow's text included; a denial counts in both. Cards that wait are worked out again from the start, not from their stored offer. A check of several projects holds this for each line. A command under way ends as it began.
- **AC-7** Turning it off shows one warning, each time: commands run as you; what they can read, Saffron's own data and logins included, change and send; "Code that agents wrote earlier, or write in other threads of this folder, then runs as you too."; "Saffron can bring back most files of this project, but not ones git ignores, git's history, or anything if the command deletes Saffron's own copies." After that the chip is amber, and nothing else asks. Each command's row and event keep how it ran.
- **AC-8** It isn't offered where the platform has no host for it (a Mac, for now).

## 3. Running a command (piece 3)

- **AC-9** Another host for commands, a type of its own, chosen by the switch alone. It is never "a sandbox with everything permitted". No failure of either host starts the other, with a test for each way and a placement test.
- **AC-10** Output, its limit, the time limits, Stop, and ADR 0079's exit status hold as they do in the sandbox. One command at a time in a folder.
- **AC-11** The command has a session of its own, made as it is started. When its shell ends, by Stop, by the time limit, by itself or because Saffron closes, every process with that session id is ended, by whole process groups, until two looks in a row find none, so a server left in the background can't hold the command or outlive it. What couldn't be ended within 5 s, or known, is said to the agent and in the command's row, also after a Stop. A program built to dodge this can still get away (R-111). What starts a session of its own, or is started by another service (a container), stays. After a crash a leftover is ended only when its process id, start time and the computer's boot id match what was recorded; the children of a shell that is already gone are left alone.
- **AC-12** The environment is the user's own shell's (feature 0045), without Saffron's or the provider's names and without the git names that turn it to another repository or other settings (`GIT_DIR`, `GIT_WORK_TREE`, `GIT_CONFIG*`, `GIT_INDEX_FILE`, `GIT_COMMON_DIR`, `GIT_NAMESPACE` and those of the object folders). `SSH_AUTH_SOCK` and the session bus stay, so a command can use the user's SSH agent and unlocked keychain. `PATH` is as their login shell gives it, asked once for each start of Saffron, by the first such command, with a time limit and no terminal, as a login shell but not an interactive one (a `PATH` set only in `.bashrc` isn't seen); if that fails, the one Saffron started with, and a line says so with each command. `TERM` is `dumb`, and git asks for nothing on a terminal. No question for a password on the terminal. Handles aren't passed on.
- **AC-13** The next command starts in the folder the last one ended in, also outside the project. When that folder is gone or can't be entered, the command doesn't run and the agent is told; the one after starts in the project's top folder. An `rm -rf *` meant for a folder that went must never run in the project. `/tmp` is the computer's own.

## 4. What is asked (piece 4)

- **AC-14** Commits and other git that only touches this computer, git that Saffron can't read, leaving the folder, and the network are asked about like any command.
- **AC-15** What visibly publishes comes to the user: `git push`, `send-pack`, `subtree push`, `lfs push`, `svn dcommit`, `send-email` and their like, an alias that stands for one, `gh`, `hub` and `glab`, and today's publishing and sending forms, also where git's command can't be read but names one. A git command Saffron doesn't know is asked about like any other, with the fact that it may push. `curl` to this computer isn't sending only when Saffron reads the whole command, every address is literally `localhost`, `127.0.0.0/8` or `[::1]`, and it has no `-L`, `--proxy`, `--resolve`, `--connect-to`, `-K`, `--next`, `--unix-socket` or proxy variable.
- **AC-15a** Deploys and copies to another computer (`kubectl`, `terraform`, `aws`, `gcloud`, `scp`, `rsync`, `ssh`; a closed list) go to the approving agent with the fact "This can send data to, or change, another computer". Its instructions refuse them unless the user's own words call for it.
- **AC-16** Plain reading that stays in the project runs unasked while the approving agent answers, and where the user allowed reading for the thread. "In the project" is stricter than in the sandbox: each operand, and each option value that names a file, resolves with its links followed to a place in the working folder, and not to a git folder, `~`, `/tmp`, `/proc` or Saffron's data; no option that follows links in a walk, no file that lists names, no pattern that matches a link. It runs with the system's folders as its whole `PATH`, and without `BASH_ENV`, `ENV`, shell functions, `LD_*` or a program's own settings variables. What fails this goes to the approving agent; with that off, it is asked about as today. Builds, tests and listed commands go to the approving agent: 0056's AC-6 to AC-8 run none of them unasked here.
- **AC-17** An "Allow for this thread" for reading, given in either state, covers only AC-16's reading while the sandbox is off. One for builds and tests, or for an exact command, holds only in the state it was given in.
- **AC-18** A command whose text names Saffron's own data, settings folder or keychain entry, the thread's own worktree or scratch folder aside, is asked about like any other, and the approving agent is told so: it refuses unless the user's own words call for it. A check of the text, not a wall.
- **AC-19** A skill that asks, a command an agent asks to run in the background, and an agent's own wish to leave the sandbox: as today.
- **AC-20** Read, Edit, Write and search stay in the working folder.

## 5. Steps, checks and what agents are told (pieces 5 and 6)

- **AC-21** Every agent step, `run` step and check follows the switch. A run keeps the state it ran in. A baseline from the other state isn't compared: "No comparison: the sandbox was switched since."
- **AC-22** The preamble, the tool's text and the refusals say what holds in the present state. A switch in the middle of a turn is told with the next command's result.
- **AC-23** With the sandbox off, the approving agent's facts on the sandbox, the network and `/tmp` are replaced, not added to: the command runs as the user; the network is open, and Saffron can neither limit nor see it; `/tmp` is the computer's; which files snapshots miss; whether the command can be read whole; whether another thread works in the folder; which build and install files agents changed (0056, AC-30a). Taken at the moment of the question. `network` and `sites` are accepted and change nothing, and 0056's AC-18 gives nothing back. The exact texts are frozen in 0056's piece 5; if building this changes one, the pass is void.

## 6. What a command leaves behind (piece 7, before the chip)

- **AC-24** Before the first command without the sandbox in any thread, Saffron records for each project a fingerprint of the hooks folder in effect (`.git/hooks` included) and every git setting that names a program, hook, include or hooks path, with where it is set, and git's own path. They stay until the user accepts a change; a new thread doesn't replace them.
- **AC-25** From then on, in every thread of every project, a difference stops Commit, Push, making and removing a worktree, and the credential fill. It names the setting, never its value. One press, "Use them as they are now", goes on; hooks also have today's "without hooks". Nothing is asked when nothing changed. A look that would run a changed filter says "not checked"; a quiet check runs nothing and shows nothing.
- **AC-26** Git found at another path than recorded, in a folder the user can write, isn't used until the user presses Check again and sees the path.
- **AC-27** Tests: `.git/hooks`; `core.hooksPath` outside the project; a filter and a `credential.helper` in the user's git settings; an include; git in `~/.local/bin`. Each with the switch on again, and in a second thread.

## Pieces

| # | Piece | Needs |
|---|---|---|
| 1 | An agent's commits (AC-1 to 3) | nothing |
| 2 | The switch's state and storage (AC-4, 4a, 5, 6); migration 0024 | 0056's pieces 1 and 2 |
| 3 | The host (AC-9 to 13) | nothing |
| 4 | What is asked (AC-14 to 20) | 2, 3; 0056's piece 5 |
| 5 | Steps, checks and texts (AC-21 to 23) | 4 |
| 7 | What a command leaves behind (AC-24 to 27) | 3 |
| 6 | The chip and the warning (AC-7, 8); last, so that nothing half built can be switched off | all; DQ-592, DQ-593 |

Each piece gets a named reviewer and infosec.

## Out of scope

- One command without the sandbox; file tools outside the folder; commands that go on after their call; a Mac; containers that Saffron runs itself (issue #106).

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | Commands can read whatever the user can, and their output is stored with the thread and goes to its provider |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | The thread's agents, and so its provider, can see any file of the user's; a command can send it anywhere |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | With the thread, as today. What a command leaves elsewhere is outside Saffron |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | Yes | Any place a command reaches |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** PIA needed: PIA [0011](../privacy/0011-a-thread-without-the-sandbox.md).
