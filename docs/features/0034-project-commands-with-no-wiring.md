# 0034 — Project commands with no wiring

**Date:** 2026-12-21
**Status:** Implemented (2026-12-21). Reviewer and infosec passed; R-084 and R-085 accepted and ADR 0074 point 6 confirmed by the owner, 2026-12-21
**Source:** Issue #28 and its three comments. The owner, 2026-12-15: "I want to be able to open saffron on any repo and for it
to be able to work without anyone having to manually wire up any commands". The owner's answers of 2026-12-21: "Only to
choose" (CI files) and "Accept once" (agent-named commands).
**Decision:** [ADR 0074](../decisions/0074-project-commands-with-no-wiring.md). Its residual risk, R-084, is for the owner
after infosec.
**Builds on:**
- ADR 0058 point 6 (`project.commands.<name>`);
- ADR 0064 (an optional check);
- feature 0023 (the starting check AC-8 to AC-10, the preamble AC-6, Allow for this thread AC-11);
- feature 0026 AC-4 (an agent's exact call of a listed line);
- features 0024 and 0025 (network and registries);
- ADR 0069's amendment (non-test stages first);
- feature 0020 (the Commit panel);
- feature 0031 (thread allowances, unchanged).

## Summary

Saffron finds a project's build, lint and test commands on its own, keeps them in its own database, and uses them as
`project.commands.<name>`. When it finds none, a read-only agent of Saffron's own names them, and the user accepts them once.
A repository's own `.saffron/commands.yml` still wins over what Saffron finds, but it is listed to agents and offered Allow
for this thread only once the user has accepted that content. Nothing is written into the repository, and no setup screen is
needed.

## Scope

**In**
- Detection from fixed templates (ADR 0074 points 1 to 3), and storing it with a marker-file fingerprint (point 4).
- Precedence and the thread's copy, with each command's source (points 5 and 8).
- The `command-finder` step, when a workflow needs `check` and none is known (point 6).
- Trust on first use for a repository's file and for an agent-named set: the acceptance card (point 7).
- The source on run rows, approval cards and the starting check's gate. The Commit panel's callout for
  `.saffron/commands.yml` (point 9).
- The outer round in `GivenValues.PassedOverFormat` for nested loops.
- Each project's commands removed with the project.

**Out**
- The Settings, Projects "Project commands" section (point 10). It is a later feature, after the designer. The store's user
  overrides are built and tested here, with no UI to set them.
- Folders below the root (monorepos). The `command-finder` fallback covers them.
- macOS and Windows (commands are paused there).
- Any change to feature 0031's allowances, the sandbox, the network rules or the git guard.

## Detection (ADR 0074 points 1 to 3)

A pure function in Core (`Saffron.Core/Projects/CommandDetection` or similar). It takes a read-only view of the project
root's marker files and returns `{install?, build?, lint?, test?, check?}` and a fingerprint. Reading is capped: each file at
most 256 KiB, symlinks refused, only the files named below. All of it is tested against fixtures, with no process run.

| Marker at the root | Lines (Saffron's text only) |
|---|---|
| exactly one `*.slnx` or `*.sln` with a safe name, or none but exactly one `*.csproj`/`*.fsproj` | `build`: `dotnet build [<sln>]`; `test`: `dotnet test [--solution <sln>]` when a test project is referenced (a `*Tests*.csproj`, or a project referencing `Microsoft.NET.Test.Sdk` or the testing platform). Which `dotnet test` form applies follows `global.json`'s `test.runner`, as Saffron's own check does |
| `package.json` and the lockfile that picks the manager (`package-lock.json` npm, `pnpm-lock.yaml` pnpm, `yarn.lock` yarn; none means npm) | `install`: `npm ci`, `pnpm install --frozen-lockfile` or `yarn install --immutable`; `build`, `lint`, `test`: `<pm> run build`, `<pm> run lint` (or `typecheck`, both when both exist, lint first), `<pm> test`, each only when that script name exists. A `test` script equal to npm's default placeholder (`echo "Error: no test specified" && exit 1`) counts as absent |
| `Cargo.toml` | `build`: `cargo build`; `test`: `cargo test` |
| `go.mod` | `build`: `go build ./...`; `lint`: `go vet ./...`; `test`: `go test ./...` |
| `pyproject.toml`, `setup.cfg`, `pytest.ini` or `tox.ini` naming pytest, or a `tests/` folder with `test_*.py` | `test`: `uv run pytest` when `uv.lock` exists, else `python -m pytest` |
| `Makefile` with a `test` or `check` target (its rule lines are matched by a pattern, its recipe never read) | `test`: `make test`; `check`: `make check`, which takes the place of the joined line |
| `.github/workflows/*.yml` | chooses only: the package manager when there is no lockfile; the solution when several are safe-named and exactly one is named in a CI file |

When several toolchains match, the first row in table order wins for each name. A name never mixes two toolchains. A line
is never built from repository text, apart from a safe-named solution file. A test feeds hostile names, script bodies and CI
steps and shows that none of their text reaches a line.

`check` is `install && build && lint && test`, leaving out the stages not found. It exists only when `test` does (or a
Makefile `check` target). It is one line, as `CommandsFile` requires.

*As built (streams A1 and E; reviewer and infosec rounds; accepted on record):*
- The safe solution-name rule is `\A[A-Za-z0-9_][A-Za-z0-9._-]*\.slnx?\z`, at most 255 characters: stricter than ADR 0074's, so a
  name cannot start with `-` (an option) or end in a newline. More than one safe solution: the one exactly one CI file names,
  and above 16 safe solutions none. No safe name but exactly one solution or project file: `dotnet build`/`dotnet test` with no
  argument.
- `dotnet test --solution <sln>` when `global.json`'s `test.runner` is `Microsoft.Testing.Platform`, else `dotnet test <sln>`
  (no code read `global.json` before; this is the rule now).
- Installs: `npm ci`, `pnpm install --frozen-lockfile`, `yarn install --immutable` with a lockfile; with none, `npm install
  --no-package-lock`, `pnpm install --no-lockfile`, and no install for yarn (berry has no way not to write one), so a yarn
  project with no lockfile may fail its check on a fresh clone. A CI file chooses pnpm or yarn only when there is no lockfile.
- Lint is `<pm> run lint && <pm> run typecheck` when both exist. A `package.json` with a BOM is read.
- Each stage of `check` comes from the first row that has it, so `check` can join stages of two toolchains; an `install` joins
  it only when another stage of the same toolchain does. `make check` takes the joined check's place.
- Reading is capped: a listing stops at 4,096 entries (a root over it detects nothing, so `command-finder` runs), at most 256
  names of a kind are opened (an overflowing kind is not detected), 64 are read, each at most 256 KiB. Makefile rules and test
  projects in a solution are found by linear scans, never a backtracking pattern, and every pattern has a 1 s timeout.

## Storage

Migration `0013_project_commands.sql`, `STRICT`. Add its SHA-256 to `MigrationScripts.ShippedSha256`.
- `project_command(project_id REFERENCES project(id) ON DELETE CASCADE, name, command, source CHECK IN ('detected','agent','user'), position, PRIMARY KEY (project_id, name, source)) WITHOUT ROWID`. *As built:* each source keeps its own rows side by side; detection, an agent set and a user override each replace only their own rows, and precedence is resolved when a thread starts, so clearing an override brings the agent's or the detected line back (accepted on record, reviewer A2 round 1).
- *As built:* the thread's copy is two tables, `thread_project_commands` (a marker that the thread took a copy) and `thread_project_command(thread_id, name, command, source, accepted, position)`, both removed with the thread.
- `project_commands_state(project_id PRIMARY KEY REFERENCES project(id) ON DELETE CASCADE, fingerprint, detected_at, accepted_file_sha256, accepted_agent_sha256)`.

Add new `WriteOp`s and reads on `IThreadStore`. `DeleteProject` has to remove both tables' rows. Check that foreign keys are
on, or delete explicitly; a test proves it either way.

## Behaviour and acceptance criteria

- **AC-1. Detect on add.** Adding a project runs detection off the UI thread and stores the result. Adding never fails or
  waits on detection. A detection error is logged, by event id and code only, and leaves no commands.
- **AC-2. Detect again on change.** A thread's start in a project compares the fingerprint and detects again only when it
  differs. Detection replaces `detected` rows only. `agent` and `user` rows are kept.
- **AC-3. Precedence.** By name: `user`, then the repository's file, then `agent`, then `detected`. The run step, the
  starting check (`StartingCheck.Applies`), `optional:` (ADR 0064) and `RequiredProjectCommands` all read the effective set.
  A workflow whose required command is still missing fails closed, as today.
- **AC-4. The copy.** A thread's start copies the effective set, with each name's source and acceptance, into the thread
  (the existing `commands` copy plus the sources). Loading reads only the copy. A restart in the middle of a thread uses the
  same commands even after the store or file changes. Threads stored before this feature load with every command as
  `repository`, accepted only if the file's hash is now accepted. They never fail to load.
- **AC-5. The preamble.** It lists `detected`, `user`, and accepted `repository` and `agent` commands. It never lists an
  unaccepted one. The fence and the "run it exactly" line are unchanged.
- **AC-6. Allow for this thread.** It is offered for a project command, whether a run step's or an agent's exact call of a
  listed line, only when that command's source is `detected` or `user`, or `repository` or `agent` and accepted. Feature
  0026's last-commit rule still applies to `repository` lines. Otherwise the card offers Allow once and Deny. *As built:* that holds for a run step; an agent's call of a line that is not listed is an ordinary command, asked as one under features 0003 and 0031 (a plain line can still be kept by its exact text, as any command can). A thread rule for a listed command is keyed by its name and exact line and consulted only for a listed command, so it never covers the same line from an unaccepted source. A test covers
  each source in both states.
- **AC-7. The acceptance card.** At a thread's start in a project, the card appears when the repository's file is present
  and its SHA-256 is not the accepted one, or when the copy holds `agent` commands whose set hash is not accepted. It comes
  before the starting check and lists the commands (name and line, fenced as data). Accept stores the hash for the project.
  Not now carries on with the commands unaccepted for this thread and asks again on the next thread. The card does not
  appear when the workflow uses no project command and the thread is an agent thread with no project commands to list.
  Under a permission mode that never asks, the card still appears. Acceptance is about listing and allowing, not about
  running.
- **AC-8. `command-finder`.** When a workflow needs `project.commands.check` (or its starting check applies) and the
  effective set has none, Saffron puts one agent step before everything, including the starting check. The agent is
  `command-finder`, with Read, Grep and Glob only. Its task asks for the build and test commands, with lint and install if
  found, as plain one-line commands, and treats the repository as data. It returns `build`, `test`, `lint` and `install`
  (text, empty when unknown) and `blocked`.
  - Saffron checks each line with `CommandsFile`'s rules: one line, at most 4,096 characters, not empty.
  - It builds `check` (ADR 0074 point 3) and stores the commands with source `agent`.
  - Then the acceptance card (AC-7) and the starting check follow.
  - If it returns nothing usable, or `blocked`, the workflow carries on with no check, as ADR 0064's optional check does.
    The row says why.
  - The agent is not in Saffron's root or any agent list. Its definition is embedded in Core, as the title call's text is.
  - It runs once per project until a check is known. A later thread finds the stored commands.
  - *As built (stream C; reviewer rounds 1 to 3, infosec C-1; accepted on record):*
    - An optional check gets the step too (where finding one helps most), except when the check is the workflow's first step.
    - A required check gets the step as well, so the workflow now loads with its check missing while the finder may run (it
      was refused at load before). If the check is still missing afterwards, the thread fails closed before any workflow step,
      with `no_check_found`, not retryable. This follows ADR 0074 point 6's "no dead end"; it is put to the owner with
      point 6's confirmation.
    - "Once per project" is once per marker-file fingerprint: `project_commands_state.finder_fingerprint` (migration 0014).
      After it found nothing it does not run again until the marker files change.
    - `blocked` keeps nothing, even with lines. When nothing usable came back, the starting check after the finder is skipped.
    - A line holding `;`, `&`, `|`, a backtick, `<`, `>`, `$(` or `$'` is dropped, as is one with a hidden character, so the
      joined check's `&&` is the only operator in the outer shell. A nested interpreter (`bash -c …`, `python3 -c …`) can still
      chain or mask a failure; the line is shown whole on the acceptance card and on every run's card, which stay the control.
    - Its card asks only about the agent set; a file answered Not now at the start is not asked again in the same thread.
    - Its model is the one any step without `model:` gets (`settings.DefaultModelAlias`). Its key is `saffron:command-finder`;
      a project's own agent of that name is never used for it. Its log is event 1270: outcome, names and counts.
- **AC-9. Sources shown.** The run row, the approval card and the starting check's gate show the command's source: one
  sentence per source, as provisional constants under a DQ number, the way DQ-187's sentence was done. This replaces
  `RunSentences`'s single "From this project's .saffron/commands.yml" sentence.
- **AC-10. The Commit panel's callout.** `CommitState` gains `TouchesProjectCommands` when a changed path is
  `.saffron/commands.yml` at the work tree's root. The panel shows a warning line beside the hooks warning: a provisional
  sentence under a DQ number. *As built:* the path matched is the project's own file, `<project folder>/.saffron/commands.yml`
  (the work tree's root, or the folder of it the project opened), the file `DefinitionStore` reads and feature 0026's
  last-commit rule checks (`CommandsFile.ProjectCommandsPath`). A deletion or a rename away is flagged too.
- **AC-11. Nested rounds.** In a loop nested inside another, the mark gives both rounds, for example "(from round 2 of
  Review, in round 1 of Build; passed over since)". The wording is provisional under a DQ number. A single loop is
  unchanged.
- **AC-12. Logging.** The log records the detection outcome, the toolchain and the command names. It never records a
  command's line, a file's content or a script's body. `command-finder`'s output is never logged.
- **AC-13. Saffron's own repository** keeps working as today. Its own `.saffron/commands.yml` wins. On the owner's machine
  it is accepted once on the first thread after the upgrade, which is expected and noted in the changelog.

## Tests

- **Detection.** A fixture per toolchain row, with mixed toolchains, unsafe solution names, the npm placeholder test, a
  Makefile with only a `build` target, symlinked markers, oversized files, and hostile text in script bodies and CI steps
  that never reaches a line.
- **Store.** The migration, the writes and reads, deleting a project, and the fingerprint.
- **Engine, against a real SQLite file and the fake provider.** AC-2 to AC-8 and AC-11, each through the engine. The
  starting check runs a detected `check`. The `command-finder` step runs before the starting check. A restored thread keeps
  its copy.
- **Permission engine.** The AC-6 matrix.
- **UI.** The source sentences, the acceptance card, and the Commit panel's warning. Geometry is checked within 1 px
  against the nearest existing frame (the gate card and the Commit panel's warning) until the designer draws the new ones.

## Designer questions

In the designer's note as DQ-237 to DQ-242 (2026-12-21). Every sentence is provisional until answered.
- DQ-237: the acceptance card (AC-7);
- DQ-238: the four source sentences (AC-9);
- DQ-239: the "Find this project's commands" row and its no-result sentence (AC-8);
- DQ-240: the Commit panel's callout (AC-10);
- DQ-241: the nested-round mark (AC-11);
- DQ-242: the Settings, Projects section (the later feature).

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | It stores command lines from Saffron's templates or an agent, a fingerprint of marker files and accepted-content hashes, per project, on the user's machine; the log has outcome codes and command names only, never a line or a file's content |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | `command-finder` reads the repository as any agent of the thread does, through the thread's own provider and credential; detection reads marker files locally and sends nothing |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | The per-project rows are removed with the project; a thread's copy is kept and deleted with the thread, as today |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | No new provider, model or network call; `command-finder` is an agent step on the thread's existing provider |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It reads build files to choose commands, nothing about people |

**Result:** No PIA: per-project command rows on the user's own machine (data class `internal`, to be added to the data
inventory with the build), nothing new sent or logged.

## Risk

**R-084** (new; for the owner after infosec). Saffron's detected commands can be allowed for a thread without acceptance, and
they run the repository's own scripts and build files: a `package.json` `test` script, a Makefile recipe, MSBuild targets.
A cloned repository therefore controls what an allowed `npm test` or `make test` does. Feature 0031's Builds and tests
already allows the same kind of command (R-083), and the sandbox, the network rules and the git guard still hold.
`make test` and `make check` are new: R-083's list does not cover them.

## As built

Built 2026-12-21 in six streams, each reviewed by `reviewer` before it merged to `main`:
- A1: detection (`CommandDetection`, `MarkerFileReader`). Reviewer BLOCK (catastrophic backtracking), then PASS WITH COMMENTS.
- A2: the store, precedence and the thread's copy (migration 0013). BLOCK (test gaps), then PASS WITH COMMENTS.
- D1: the Commit panel callout (DQ-240) and the nested-round mark (DQ-241). PASS WITH COMMENTS.
- B: listing and Allow for this thread by source, the acceptance card (DQ-237), sources shown (DQ-238). BLOCK (Accept trusted
  lines the card never showed), then PASS WITH COMMENTS.
- C: `command-finder` (DQ-239; migration 0014). BLOCK (an untested restart path), then PASS WITH COMMENTS over four rounds.
- E: infosec's fixes (caps, no lockfile written, the card checked against what it showed).

Infosec: APPROVED WITH EXCEPTION over the whole part (R-084 reworded, R-085 added). Decisions taken while building are in
[ADR 0074's amendment](../decisions/0074-project-commands-with-no-wiring.md) and the *As built* notes above. The full suite
passed 8,944 tests at the final merge; Semgrep (p/csharp, p/secrets, p/security-audit) found nothing on the 49 changed source
files. Every sentence added is provisional under DQ-237 to DQ-241. The Settings, Projects section (point 10, DQ-242) is the
later feature.
