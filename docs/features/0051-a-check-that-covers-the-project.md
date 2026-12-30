# 0051 — A check that covers the project

**Date:** 2026-12-30
**Status:** Planned. Infosec's design review (2026-12-30): REQUIRES CHANGES, 4 High, 5 Medium, 1 Low, all taken in below; then APPROVED WITH COMMENTS, taken in. The owner (Gareth Hughes) answered all five questions, 2026-12-30 ("Yes to all"): a lost project keeps the check from passing until accepted; a project can be left out in Settings; folder names go to the provider; the addition to R-084; the user is asked until part 5. Being built, in three pieces.
**Decision:** [ADR 0088](../decisions/0088-the-fixes-from-the-first-real-run-come-before-slice-8.md), part 3; [ADR 0089](../decisions/0089-a-check-covers-the-projects-of-a-repository.md) · **Issue:** #105 · **Design:** DQ-552, frame `RunAnswers`

## Summary

A check must cover the repository, or say what it left out. **It ends when**, in a fixture of six Node projects in six folders, a change in two of them runs those two in each round and all six before the thread goes on, and the result names them.

## 1. Finding the parts

- **AC-1** A *part* is a folder with marker files of its own (ADR 0074's table). The top folder is one when it has any. Its folder is a path below the project's folder, `/` between names.
- **AC-2** The files are listed with one `git ls-tree -r -z --name-only` of the last commit, limited to the project's folder, its git folder named, through `Saffron.Git` with every fixed pair and `GIT_NO_LAZY_FETCH`. Saffron filters the names itself; no pattern goes to git. It never reads the index or runs `ls-files`. With no git, no commit or a refused repository: a walk that follows no link. Both skip folders that start with `.`, and `node_modules`, `bin`, `obj`, `dist`, `build`, `out`, `target`, `vendor`, `venv`, `third-party`, `third_party`, `fixtures`, `testdata` and `examples`. Marker files in `build`, `out`, `target`, `vendor`, `third-party`, `third_party`, `fixtures`, `testdata` and `examples` that the last commit holds are counted, and Settings says how many projects were skipped there. The top folder is read as today.
- **AC-3** Caps: 4 folders deep, 16 parts, 512 marker files read, each at most 256 KiB; the list 16 MiB and 5 s; the walk 50,000 entries. A list that was cut, ran out of time or failed is never used in part: only the top folder is looked at, and that is said. A cap that is reached is said with a count, markers that are too deep too. A path that isn't valid UTF-8 is dropped and counted. Each part's files are opened with the part's own folder as the root, and no step on the way may be a link. The order is the path's, ordinal.
- **AC-4** A folder is left out only when the part above has a `check` and names it: a Node folder matched by the `workspaces` or `pnpm-workspace.yaml` patterns, a project file listed in the chosen solution, a member of the Cargo workspace, a module in `go.work`. If the part above has no `check`, or doesn't name it, it is a part of its own. A left-out folder is never under Covered. Where Saffron can't tell that the line above runs its tests (every npm, pnpm and yarn workspace, a Cargo root that is also a package, a module in `go.work`), a change in it is said: "Not known to be covered: packages/api/, a member of the top folder's workspace." Patterns and lists are read by linear scans or with the 1 s limit. A nested Makefile or Python project is a part by the same table as the top folder.
- **AC-5** The fingerprint gets the other parts' marker files only when there are any, so a project of one part isn't detected again and keeps its record of `command-finder`. A changed, new or removed part is found at the next thread's start. Finding them in 50,000 files is measured, runs off the UI thread and has its own time limit at a thread's start; past it the thread starts with the parts it had, and that is said.
- **AC-6** Lines are the fixed templates, the same as at the root. A test holds that no folder's name, file's name (but the solution's, under its rule) or text of a repository is in any line, with folders named `-rf`, `a b`, `$(id)`, `a;b`, `ü`, and one with U+202E.
- **AC-7** A CI file only chooses for the top folder, as now.
- **AC-8** `command-finder` stays as it is, for the top folder only. It runs only when no part has a `check`. When it names one, it is said to cover the top folder.

## 2. Keeping them

- **AC-9** `project_command` and `thread_project_command` get a folder, empty for the top folder, in their key (migration 0021, a rebuild as in 0010). A new table for the project and for the thread's copy holds each part: folder, kind, place in the order, whether the user left it out, and whether a cap was reached. Every row, copy and thread rule is kept. A thread from before it has one part and behaves as it did. The agent set's hash is unchanged, as its set has the top folder only.
- **AC-10** Precedence is by folder and name. The user's own lines in Settings belong to a folder. The repository's `commands.yml` is the top folder's.
- **AC-11** A `check` that is the user's own for the top folder, or the repository's, is the only one that runs: "this project's own check". The result also says how many projects Saffron found, and that it can't tell which of them this check covers. Settings says so where the user types it. A user's own `check` for another folder replaces that part's. A workflow's run of any other command, such as `project.commands.test`, is the top folder's, as today.

## 3. Running the check

- **AC-12** A run of `project.commands.check` runs each part that is to run: its `check`, started in its folder of the thread's working folder, in the parts' order, each with the time a run step has. One that fails doesn't stop the next. Stop and Pause end the one that runs, and no other starts. Just before each part starts, with the lease held, its folder is looked at again: each step below the working folder must be a real folder and no link. There is no fallback, in the runner or in the shell, and the shell checks that `pwd -P` is the folder approved before it runs the line. Otherwise nothing runs for that part. An agent's own commands keep today's fallback.
- **AC-13** **Permission.** One card asks for the run: every line under its folder. Each pair of folder and line is decided by today's rules with that folder as the start; one that is refused refuses the step.
  - All pairs are decided before any runs. The request's event holds every pair, and the answer counts only for those, in one write. The lines are never joined into one shell text.
  - Allow for this thread writes one rule a pair, the folder and the line as separate fields; the top folder keeps today's key. The card shows the pairs not yet allowed, how many more run because they were allowed before, and those when opened.
  - An agent's own call matches a pair only when its resolved start folder is that part's and its text is the line. Allowed before, accepted and refused before are all known by the pair, for the approving agent's history too.
  - Each folder is shown whole, on one line, with every hidden character, line break and tab as its code.
  - Allow once is for one run of the step. After a restart, and for the run at the loop's end, it is asked again.
  - A request with more than one pair goes to the user, with the approving agent on too, until part 5. One pair goes as today, and to the user when its folder has a hidden character.
- **AC-14** **Which parts run.** Outside a loop, and before the change: all. In a loop: the parts with a file that differs from the thread's start, and those whose last result wasn't 0. A file belongs to the deepest part that holds it; both sides of a rename count. It is read from the snapshot taken before the step and the thread's baseline, with no new capture. When no part has a change, or the changes can't be read: all.
- **AC-15** **All of them at the end.** When a loop's `until` holds and its last check didn't cover every part on the tree as it is now, the check runs again in the same round, for the parts that haven't passed on this tree. Then `until` is read again.
  - It is a second execution of the same step, with one flag in the stored cursor, so that a restart begins it again and the loop never goes back to the steps after the check. It happens once for each time `until` holds. Stages shows it as a row that says why.
  - It is decided by AC-13 like any other run. A no fails the step as a denied run does; the loop never ends as passed.
  - A part's pass is stamped with a tree only when the tree was the same before and after it ran. Otherwise it has no stamp, and the part runs once more at the end. If the tree differs after the last part, the result says "Files changed while the check ran", and it doesn't run again for that. If the tree can't be read, all parts run. Nothing of an earlier tree is joined as a pass.
  - It doesn't count as a round and may run in the last one. If it fails there, the loop asks as when its rounds are used up.
  - A loop that ends blocked, is accepted by the user, or carries on when its rounds are used up has no such run; the result says what wasn't covered. An `until` that doesn't read the check still gets the run, and ends as its author wrote.
  - Inside an `if` that wasn't taken this round it doesn't run, and that is said. With a loop in a loop it belongs to the innermost one that holds the check; with two checks, to the one that ran last.
  - Only with more than one part. If it writes files after the review, the review no longer covers the commit, as feature 0020 has it.
- **AC-16** **The result.** `exit_code` is 0 only when at least one part ran, every part that ran ended with 0, and no part was lost; null when one ran past its time; otherwise the first other code in the parts' order. One whose end is unknown fails the step, as ADR 0079 says.
  - **Lost:** its folder was usable at the thread's start and isn't now, or the marker files that gave its line are gone. A lost part makes both codes 1, and `summary` names it: "backend is gone or can't be used, so it wasn't checked." A loop then goes on or asks, and the user can accept it as it is. A part that was never in this thread's folder isn't lost: it is not covered, and is said. When no part ran, both codes are 1, and `summary` says why. Only a part that was to be run can be lost: not one the user left out, one with no `check`, or any when AC-11's own check stands for all.
  - Each part's folder, code, failures, whether they are known, whether its output was cut, its counts of suites and tests, and its tree are kept as fields beside `output`, and judged from its own output. Nothing is read back from the joined `output`.
  - `output` holds each part's under its folder, the failed ones last, sharing today's limit, and the lines an agent and the question are given are shared among the failed parts first.
  - `failures` and `new_failures` have the folder before each name. `summary` says it in one line: "2 of 6 projects ran: backend passed, frontend failed (exited 1)."
- **AC-17** **Against the baseline.** Each part is judged against its own result before the change, by ADR 0069's rules and from the stored counts, and `new_exit_code` is 0 only when each is and none is lost. A part with no result from before is judged by its exit code.
- **AC-18** With one part everything is as today: the same events, words, output and card. Held by the existing tests, unchanged.
- **AC-19** A run and its parts survive a restart: a thread stopped between two parts runs the step again from its first part, as a run step does now.

## 4. Saying what was covered

- **AC-20** The run's row says "Covered: backend/, frontend/." and, in `warn`, "Not covered: the top folder (.NET), which this thread changed." It stays "done". Not covered are: a part with no `check`, one never in this thread's folder, one past a cap, and one the user left out. At each check the parts are looked for again in the thread's folder: one that isn't in the thread's copy is never run, and is named: "Not covered: tools/ (Node), not among this thread's projects." Its files don't count as the part's above it. This look is AC-2's walk in the thread's folder; if it was cut, that is said. A changed file in a skipped folder belongs to no part, not to the one above: "Not covered: examples/, a folder Saffron skips, which this thread changed." Any other changed file of no part is counted: "3 changed files belong to no project."
- **AC-21** An agent step given `check.summary` gets the same facts. The report has them.
- **AC-22** The question before the change says which parts fail: "The check fails before any change in 2 of 6 projects: infra/, mcp/."
- **AC-23** The preamble lists the commands under their folders, and says that each starts in its folder. Folder names are inside the fenced data, on one line each. A folder shown altered isn't promised a thread rule. What is over the limits (20 commands, 8,000 characters) is counted, not dropped silently.
- **AC-24** **Settings, Projects** has a heading for each part, its folder and kind, "Top folder" for the repository's own, as `RunAnswers` draws it. With one part there are no headings. Every row works as today, for its folder. A switch by each heading leaves the part out of the check, for the threads that start after; it is on for every part until the user turns it off. Only the user's press changes it; no agent and no file of a repository can. With every part left out, the project has no check, as a project without one has today.
- **AC-25** Folder names are drawn with codes on cards and in Settings, and with U+FFFD elsewhere. They are in no log, no exception text and no notification. Logged are counts, kinds and codes.

## 5. A missing tool version

- **AC-26** When a command ends with 126 or 127 and its last lines are one of a closed set of forms (asdf's "No version is set for command", asdf's and mise's "version … is not installed", pyenv's and rbenv's "version … is not installed", nvm's "N/A: version", a shell's "command not found"), naming the program of one of the line's own stages, the row and `summary` add: "npm may not have started: its output says no version of it is set." (or "… says the version it needs is not installed.", or "… says the command was not found."; the last sentence of AC-27 is only the first form's). The program's name comes from the line, never from the output. The real code and the output are always beside it. It changes no code, no judgement against the baseline and no choice of parts.
- **AC-27** It adds what the repository names, when that is one plain version (`\A[0-9]{1,4}(\.[0-9]{1,4}){0,2}\z` after a leading `v`): from `.nvmrc`, `.node-version`, `.python-version`, `.tool-versions`, `package.json`'s `engines.node`, and `setup-node`'s `node-version` in CI. "This project names Node 22 in ci.yml. Add a .tool-versions file that says which one to use." Two that differ are both named. A CI file is named only when its name matches `\A[A-Za-z0-9_][A-Za-z0-9._-]{0,99}\z`, otherwise "a CI file". No other text of a file is shown. At most 64 files are read, by the marker reader's rules, with linear scans.
- **AC-28** The question before the change keeps its title, "The check fails before any change", and has the reason as the line under it. Carry on is still there.
- **AC-29** Saffron reads no version from the home folder, installs nothing, writes no file and changes nothing in the sandbox for this.

## 6. Verification

- **AC-30** A fixture repository: six Node parts, one with a workspace, a .NET solution at the top, an ignored folder and a submodule. The engine's tests run against real git and SQLite and the fake sandbox runner.
- **AC-31** Frames in three themes at 1440x900 and 960x640: Settings with three parts, the card with six, the row with Covered and Not covered.
- **AC-32** The shipped workflow, the `FeatureCycle` fixture and one with the check outside a loop run unchanged.
- **AC-33** Infosec's tests:
  1. The policy given to the sandbox for a part equals the thread's but for the start folder. With the real sandbox a part can write in a sibling folder and can't write in `.git`.
  2. Part 1 deletes part 2's folder, makes it a link inside, and a link outside: part 2's line runs nowhere. A folder swapped between the card and the run; a worktree whose commit lacks the folder.
  3. A part renamed, deleted or stripped of its markers in a loop: both codes are 1 and `until` doesn't hold. All parts gone: not 0. A new part in a part: named, not run.
  4. `workspaces: []`; an npm member whose own test fails; `go.work` with no `go.mod`; two solutions with projects below; a project not in the solution; a Cargo root that is a package. None reads as covered.
  5. `GitArgumentsTests` holds the new call, and the guard still refuses `ls-files`. A list over the cap, a timeout, no commit, a name that isn't UTF-8, a submodule, a partial clone with a missing tree (no fetch).
  6. Two folders with the same line: allowing one doesn't allow the other, for a run step, an agent's call and the approving agent. An agent's `npm test` in the top folder doesn't match `backend/`'s rule. Several pairs go to the user.
  7. A card with folders holding a line break, a tab, U+202E and U+200B, and two names that differ only by a hidden character. An answer whose stored pairs were changed allows nothing.
  8. The run at the loop's end asks for a pair not yet allowed; a no never ends the loop as passed; a check that writes a tracked file ends after one more run; the review no longer counts for Commit after such a change; a restart in the middle of it; a part that passes and changes a tracked file as it ends runs again at the loop's end.
  9. A test that prints asdf's line and exits 127 (stays 127, isn't judged 0); the same line with exit 1 says nothing; a hostile CI file name.
  10. Migration: old rows, threads and thread rules behave as before; removing the project or thread removes the folder names; a log capture with a marked folder name holds none of it.

## Pieces, built in this order

| Piece | Criteria | Ends in |
|---|---|---|
| 1 Found, kept and shown | AC-1 to AC-11, AC-23 to AC-29, Settings' frames; AC-13's matching by the pair (thread rules, an agent's own call, the approving agent's facts and history), where a lookup by name alone means the top folder; AC-33 test 6 but for a run step and several pairs | Settings shows the fixture's projects under their folders, and a missing version is said. The check still runs the top folder only |
| 2 Every project runs | AC-12, AC-13, AC-16 to AC-22, the card's and the row's frames | a check of all six in every round, one card, a result that names them |
| 3 The changed ones, and all at the end | AC-14, AC-15, "which this thread changed", AC-32 | the end this brief names |

Piece 3's walker, cursor and Stages half may be built beside piece 1, against a made-up "a check is owed". Piece 2 defines the record of each part with its tree in it, so piece 3 changes no stored format but the cursor's flag.

## As built

**Piece 1 is built** (2026-12-30; infosec REQUIRES CHANGES of `94761703`: four Mediums and the Lows, fixed; the code review of the same commit BLOCK, one Major and the Minors, fixed; neither's second look is in yet). The check still runs the top folder only, and Settings says which check runs, if any, until piece 2.

- **Finding (AC-1 to AC-7).** 50,000 files with 12 parts: 78 to 82 ms, three warm runs, Debug, load average about 5. At a thread's start it has 10 s (`ProjectService.StartLimit`); past it, or when the look fails, the thread starts with the parts from before, which Settings says. A folder whose only sign is `tests/test_*.py` is a part unless a part above runs its tests with pytest. A Makefile and a Python project's file make a part only by what they hold. A folder is left to the part above only when that part's check runs its toolchain, and never when it has Python tests that no part above runs. It is known to be covered only when the tool of that check's test stage is its own: a Cargo workspace that is built and not tested is "not known to be covered". A marker nobody names makes the folder a part only when it gives a command; otherwise the folder is not known to be covered. A project too far down that a part above builds and tests isn't counted. A project that changed is looked through once at a thread's start. A `.sln`'s project counts as tested only with a `.Build.0` line for Debug. A folder of the last commit that isn't on the disk, or that a link stands in for, is counted and said. Files are opened from the project's root with every link refused (`RESOLVE_NO_SYMLINKS`; without `openat2`, each step is looked at first).
- **Kept (AC-8 to AC-11, AC-13).** A part the user left out keeps that when it goes and comes back. Agent-named and repository lines are only ever the top folder's, held by the table. A folder shown with codes (a backslash, a space at the end of a name or one that isn't the plain one too) is offered nothing to keep, a plain line no Always allow either. A line or a left-out choice of a folder that is no part now can be cleared. An earlier decision with no folder and line stored doesn't count for the approving agent's history.
- **Told and shown (AC-23 to AC-25).** More than 20 commands are counted also in a project of one part.
- **Until piece 2:** `command-finder` doesn't run when a part below the top has a `check` (AC-8), but only the top folder's check runs. A project with none there has no check in a workflow for now: a workflow that needs one is refused with that reason, or that Settings leaves the folder out. While a check of the project's own runs, the top folder's switch says that only the detected check is left out.
- **A missing version (AC-26 to AC-29).** The note is one text of its own under the row's last lines, stored with the result and in the step's own `note`. A look for the version that fails or is stopped leaves the result and its code as they are. It is not told to the agent that ran the command; `summary` has it. Read are the output's last 20 lines, and the project's files only then. A version in the folder the command started in goes before the top folder's. With a `.tool-versions` there already, "Add a .tool-versions file" is left out. At most four versions are named, then "and others". pyenv's, rbenv's and nvm's lines name no program: the first of the line's programs that comes with Python, Ruby or Node is named.

## Out of scope

Running parts side by side; working out which part depends on another; `command-finder` naming several folders; versions named in a Dockerfile; the approving agent running known checks without being asked (part 5); databases (issue #106).

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | The names of a repository's project folders are stored and sent; a name can hold a person's or a client's. None is logged |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | The provider and the thread's agents are told the folder names with every turn, and the approving agent's model with a question. Before, only when an agent read the repository |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | The names are in rows and events that go with the project or the thread, as now |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | Yes | No new third party, but the existing calls to the provider carry the folder names |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It derives which folders are projects, not anything about a person |

**Result:** PIA needed: an addition to PIA [0001](../privacy/0001-architecture-plan.md), with the inventory rows, before piece 1 is built.
