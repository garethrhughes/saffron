# 0074. Project commands with no wiring: detected, proved by use, and a repository's own file accepted once

**Status:** Accepted, by the owner (Gareth Hughes). The direction is the owner's, in issue #28's comments of 2026-12-15:
"I want to be able to open saffron on any repo and for it to be able to work without anyone having to manually wire up any
commands". The owner answered the two trust questions on 2026-12-21, choosing "Only to choose" (CI files) and "Accept once"
(agent-named commands). Points 4, 8 and 9 are accepted on record ([0042](0042-what-comes-to-the-owner.md)). Point 6 adds a
step row the user sees, so it is flagged for the owner's confirmation. The residual risk (R-084) is for the owner to accept
after infosec reviews the build. **Built** ([feature 0034](../features/0034-project-commands-with-no-wiring.md),
2026-12-21). The owner confirmed point 6, with the required-check change that goes with it ("Yes, keep it"), and accepted
R-084 ("Accept") and R-085 ("Accept for now") on 2026-12-21 ([risk register](../risk-register.md)).
**Amended:** 2026-12-21, as built (points 2, 4 to 9 and the risks; see
[Amendment (as built, 2026-12-21)](#amendment-as-built-2026-12-21)).
**Amends:** [0058](0058-slice-4bs-decisions.md) point 6 (`project.commands.<name>` comes only from `.saffron/commands.yml`),
[0064](0064-a-workflows-check-command-is-optional.md) point 5 (offering a check found in the repository "was proposed and not
taken up"), feature 0023 AC-6 (the preamble lists the file's commands), and feature 0023 AC-11 and feature 0026 AC-4 (Allow
for this thread for a listed line, decided by the last commit).
**Builds on:** [0068](0068-commands-may-reach-the-network-per-run-and-registries-through-a-proxy.md) (registries through the
proxy, so a fresh clone restores in the sandbox) and [0069](0069-workflow-loops-escape-when-stuck.md)'s amendment (a
baseline check runs its non-test stages before its tests).

## Context

Every project command a workflow can use comes from `.saffron/commands.yml`, which nothing writes. Only Saffron's own
repository has one, written by hand. Everywhere else:

- Build with review skips its check and says no tests ran (ADR 0064);
- the preamble lists no commands;
- Allow for this thread for a project command never applies.

A repository can also bring its own file, and its lines are trusted more than an agent's own commands. Issue #28 proposed
detecting commands and having the user approve the exact file. The owner replaced that step: Saffron should work on any
repository with nobody wiring anything up.

## Decision

1. **Saffron detects a project's commands and keeps them in its own store, never in the repository.** Detection reads only
   marker files at the project's root. It needs no agent and no network. It produces up to five named commands: `install`,
   `build`, `lint`, `test` and `check`. They are kept per project in Saffron's database, and nothing is written into the
   project's folder.
2. **Every detected line is Saffron's own text (owner, 2026-12-21: "Only to choose").** Each line is chosen from a fixed
   template. A repository's files decide only which template applies. They decide which program runs (`dotnet`, `npm`,
   `pnpm`, `yarn`, `cargo`, `go`, `python -m pytest`, `uv run pytest`, `make`) and which of Saffron's fixed script or target
   names exist (`build`, `lint`, `typecheck`, `test`, `check`). No text from a repository is copied into a line: no script
   body, no CI step, no Makefile recipe. The one exception is a solution file's name. It is used only when it matches
   `\A[A-Za-z0-9_][A-Za-z0-9._-]*\.slnx?\z` and is at most 255 characters (corrected as built: the rule first written here,
   `^[A-Za-z0-9._-]+\.slnx?$`, let a name start with `-` and end in a newline; see the
   [amendment](#amendment-as-built-2026-12-21)); otherwise the line has no file argument, or the solution is not detected. CI files under
   `.github/workflows` only help choose: which package manager the CI runs, and which solution file it names (under the same
   name rule). A line in them never becomes a command.
3. **`check` runs the non-test stages first, then the tests** (ADR 0069's amendment). It is the detected `install` (when the
   toolchain needs one before a fresh build, such as `npm ci`), then `build`, then `lint`, then `test`, joined with `&&`. A
   stage that was not detected is left out. When nothing gives a `test`, there is no `check`.
4. **Detection runs when a project is added and again at each thread start if the marker files changed.** There is no
   watcher. A fingerprint of the marker files (their names, sizes and contents) is stored with the result. A thread's start
   compares it and detects again only if it differs. *Accepted on record:* the owner asked for detection "again when its
   marker files change", and a thread's start is the only time the commands are read, so checking then gives the same result
   with no file watching.
5. **Precedence, by name:** first the user's own override (point 10), then the repository's `.saffron/commands.yml`, then
   agent-named commands, then detected ones. The repository's file still wins over Saffron's guesses, as the owner asked. The
   user's own choice wins over everything.
6. **No detection, no dead end: an agent names them, and the user accepts them once (owner, 2026-12-21: "Accept once").**
   When a workflow needs `project.commands.check` and the project has none, Saffron adds one step of its own before the
   workflow's first step, "Find this project's commands". It is an agent of Saffron's own, `command-finder`, with `Read`,
   `Grep` and `Glob` only. It is kept out of Saffron's own root and out of every agent list, as the title call is (feature
   0029), so [0071](0071-saffron-ships-only-developer-reviewer-and-workflow-author.md)'s three shipped agents are unchanged. It reads the repository and returns `build`, `test` and, if it finds them, `lint` and `install`, as declared
   output. Saffron builds `check` from them as in point 3 and stores them as *named by an agent*. Then the starting check
   (feature 0023) runs them. Each run asks under the usual rules. Agent-named commands are offered Allow for this thread only
   after the user has accepted that exact set once, as for a repository's file (point 7). *For the owner's confirmation:* the
   owner's note said the workflow's first agent step would name them. A step of Saffron's own does the same before the
   baseline, so the starting check still runs before any change.
7. **Trust on first use: a repository's file, and an agent-named set, are accepted once per content.**
   - Before acceptance, the commands still run, each one asked for, but they are not listed to agents and are not offered
     Allow for this thread.
   - Acceptance is one card on the thread, at its start, before the starting check. It lists the commands and offers
     Accept or Not now.
   - Saffron keeps the accepted content's SHA-256 per project in its own store and asks again whenever the content changes,
     whoever changed it, Saffron's own agents included (the owner's comment on feature 0026's review).
   - Saffron's own detected commands need no acceptance (point 2), and neither do the user's overrides.
   - Feature 0026's last-commit rule for a listed line stays as well. Acceptance is added on top of it and replaces nothing.
8. **A thread keeps the commands it started with** (ADR 0011). The effective set is copied into the thread at its start,
   each command with its source (`detected`, `agent`, `repository` or `user`) and whether it was accepted. The thread never
   reads the live store or file again. The existing `commands` copy carries the lines, and the sources go with it. *Accepted
   on record.*
9. **The thread says where a command came from.** A run row, the approval card and the starting check's gate name the
   source: detected by Saffron, named by an agent, from this project's `.saffron/commands.yml`, or yours. The Commit panel
   calls out a change to `.saffron/commands.yml`, because a committed line can earn Allow for this thread (the owner's
   comment on feature 0026's review). *Accepted on record;* the sentences are the designer's.
10. **Editable, not required.** A "Project commands" section under Settings, Projects shows each project's commands with
    their sources. It lets the user override or clear one, and Detect again. It is built as a second part once the designer
    has drawn it. No step ever requires the user to visit it.
11. **The rest is unchanged.** Detection grants nothing by itself. Every run is still asked for, or allowed for the thread,
    under the permission rules of features 0003, 0023, 0026 and 0031. The sandbox (ADR 0038), the network rules (ADR 0068)
    and the git guard decide first, as today. A project with no folder (the Scratchpad) has no project commands.

## Consequences

- Build with review runs a real check on most repositories, and agents are told the project's commands.
- A detected `npm test` or `make test` runs the repository's own script, just as an agent's `npm test` under feature 0031's
  Builds and tests does. Detected commands can be allowed for a thread with no acceptance. This is R-084.
- A repository's committed `commands.yml` loses its implicit trust until accepted once, which is stricter than today.
- One migration adds the per-project tables. Removing a project removes its commands.

## Amendment (as built, 2026-12-21)

[Feature 0034](../features/0034-project-commands-with-no-wiring.md) built this record in streams, each with its reviewer
rounds and infosec's review. The points above are kept; where a line below differs from them, this section holds. Each
item is accepted on record ([ADR 0042](0042-what-comes-to-the-owner.md)): it makes a rule stricter or settles a detail
the record left open, and sends nothing off the machine. The exceptions are marked **for the owner**: point 6's
confirmation, with the required-check change, and the two residuals.

**Detection (points 1 to 3)**

1. **The solution-name rule is tightened** to `\A[A-Za-z0-9_][A-Za-z0-9._-]*\.slnx?\z`, at most 255 characters. The
   first rule let a name start with `-`, which `dotnet` would read as an option, and its `$` let a trailing newline through.
   Point 2 is corrected in place.
2. **The details the brief left open:**
   - The `dotnet test` form follows `global.json`'s `test.runner`: `dotnet test --solution <sln>` under
     `Microsoft.Testing.Platform`, else `dotnet test <sln>`. It is the rule Saffron's own check follows.
   - Installs with a lockfile are `npm ci`, `pnpm install --frozen-lockfile` and `yarn install --immutable`. With none they
     are `npm install --no-package-lock` and `pnpm install --no-lockfile`, so nothing is written into the repository
     (infosec L-4). Yarn gets no install with no lockfile, because yarn berry has no way not to write one. Such a project's
     check may fail on a fresh clone.
   - A CI file chooses pnpm or yarn only when there is no lockfile. With more than 16 safe-named solutions, no CI choice is
     made.
   - `check` joins each stage from the first row that has it, so it can mix toolchains. An `install` joins only when another
     stage of its toolchain did. `make check` still takes the joined line's place.
   - Reading is capped: 4,096 entries per listing (a root over it detects nothing), 256 names of a kind opened, 64 read,
     each at most 256 KiB. A kind that overflows is not detected (infosec L-3).
   - Makefile rules and a solution's test projects are found by linear scans, and every pattern has a 1 s timeout. The
     reviewer blocked an earlier pattern that could backtrack.

**Storage (points 4 and 8)**

3. `project_command` keeps one row per project, name and source. Detection, an agent set and a user override each replace
   only their own rows, so an override never destroys an agent's or a detected line, and clearing it brings that line back.
   Precedence (point 5) is resolved when a thread starts. The thread's copy is two tables: `thread_project_commands`, a
   marker that the thread took a copy, and `thread_project_command`, its lines with source and acceptance. Migration 0014
   adds `finder_fingerprint` to `project_commands_state` (item 5).

**The acceptance card (point 7)**

4. - A file and an agent set needing acceptance at once share one card.
   - The card lists every line each hash covers, and marks a line another source overrides. Before this, Accept could
     trust lines the card had not shown (reviewer Major).
   - The request event stores the lines shown. Accept is refused, and recorded as Not now (log event 1139), unless the
     hashes and the thread copy's commands match those lines (infosec I-3). This holds for a card restored after a restart.
   - Accept before a run step does not need the provider.
   - The preamble is rebuilt each turn, so commands accepted mid-thread are listed on the next turn.
   - After `command-finder`, the card asks only about the agent set. A file answered Not now at the start is not asked
     again in the same thread.

**`command-finder` (point 6)**

5. - An optional check gets the step too, unless the check is the workflow's first step.
   - A required check gets the step as well. Such a workflow now loads with its check missing, where it was refused at load
     before. If the check is still missing after the finder, the thread fails closed before any workflow step, with
     `no_check_found`, not retryable.
   - It runs once per marker-file fingerprint (`finder_fingerprint`), not once per project. After finding nothing it does
     not run again until the marker files change.
   - `blocked` keeps nothing, even with lines.
   - A line holding `;`, `&`, `|`, a backtick, `<`, `>`, `$(` or `$'`, or a hidden character, is dropped (infosec C-1).
     This covers the outer shell only: a nested interpreter (`bash -c …`, `python3 -c …`) can still chain. The line is
     shown whole on the acceptance card and on every run's card, and those cards stay the control.
   - Its model is the default any step without `model:` gets. Its key is `saffron:command-finder`; a project's own agent
     of that name is never used.
   - **For the owner:** point 6 was already flagged for confirmation, because it adds a step row the user sees. The
     required-check change is user-visible too (a workflow loads where it was refused, then fails closed), so it goes with
     that confirmation.

**Sources and rounds (point 9)**

6. The Commit panel's callout matches the project's own file, `<project folder>/.saffron/commands.yml`, so a project
   opened at a subfolder of its repository is covered. A deletion or a rename away is flagged too. The nested-round mark
   gives every enclosing round, innermost first.

**Allow for this thread (feature 0034 AC-6)**

7. For a run step, an unlisted command gets Allow once and Deny only. An agent's call of a line that is not listed is an
   ordinary command, asked as one under features 0003 and 0031. A thread rule for a listed command is keyed by its name
   and exact line and consulted only for a listed command, so it never carries across sources.

**Risks**

8. **For the owner (security exceptions):** infosec reworded R-084. It covers more than `make`: `npm run *`, every `pnpm`
   and `yarn` line, `uv run pytest`, the install lines and the joined `check`. R-085 is added: an accepted file or agent
   set stays accepted until the project is removed, and nothing withdrew it until the Settings, Projects section
   (point 10) was built (the amendment of 2026-12-28, point 2). Both are in the [risk register](../risk-register.md).

## Amendment (Settings, Projects, 2026-12-28)

Built with [feature 0047](../features/0047-the-2026-12-27-design-answers.md), round D, accepted on record except where it says otherwise. It builds point 10.

1. **Settings › Projects** shows each project's `build`, `test`, `lint`, `install` and `check`, then its other names, each with the line the next thread would use and its source. The user can set, change
   and clear their own line, and Detect again. Everything is written to Saffron's store; nothing is written into a repository. A thread that has begun keeps its copy.
2. **Withdraw acceptance** forgets the accepted hashes of both the repository's file and the agent's set. The next thread asks again; threads that have begun keep their copy, and other projects their acceptance. The owner asked for it on 2026-12-21 with R-085.
3. **Settings accepts nothing.** The page has no Accept, and "Use my own" starts empty when the shown line is a repository's or an agent's: saving a prefilled one would adopt a line the user had not accepted.
4. **`check` isn't joined across sources.** A detected `check` holds only the detected stages, and the page says so when the user has a command of their own.
5. **A line is refused** when it is empty, has a line break, is over 4,096 characters, or has a character that can't be seen; the page says which.
6. **Where new threads start** is remembered per project in Saffron's store (`workspace.my_checkout.<project>`): New worktree until the user chooses My checkout. Both stay offered in the new-thread form.

## Parts

- **Feature 0034** builds the engine and the thread side: detection, storage, precedence, the copy, `command-finder`, the
  acceptance card, sources on rows and cards, the Commit panel callout, and the outer round in nested loops' "(from round N
  of …; passed over since)" mark (`GivenValues.PassedOverFormat`; the owner's third item on the issue).
- **Feature 0047, round D** builds the Settings, Projects section (point 10; the amendment of 2026-12-28).
