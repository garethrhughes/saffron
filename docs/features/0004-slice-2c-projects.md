# 0004 — Slice 2c: a thread in a real project

**Date:** 2026-12-01
**Status:** Draft, design added; streams A, B and C integrated and run against CLI 2.1.333 (12.2). Brief accepted by Gareth Hughes, 2026-12-01 ("Accept, run overnight-style"):
design, build, review and infosec proceed without stopping; decisions taken on the owner's behalf
are marked pending review. Design added by the architect, 2026-12-01 (sections 1 to 16): open questions
O-1 to O-15 and decisions D-1 to D-34 taken as recommended on the owner's behalf, **all pending review by
Gareth Hughes**. The checks of section 11 ran on 2026-12-01 ([11.1](#111-results-engine-developer-2026-12-01-cli-21333-linux)):
two stop conditions were hit (Z-1, Z-3); V2c-18 and part of V2c-11 are owed by the owner. The owner chose to run
without stopping: departures Z-1 to Z-6 are adopted ([Decisions](#departures-from-the-pre-build-checks-section-111-adopted-all-pending-review-by-gareth-hughes)),
**pending review by Gareth Hughes**, and written into the sections they touch.
**Source:** Manual (slice 2 part c, [decision 0019](../decisions/0019-slice-2-in-four-parts.md))
**Related proposal:** [docs/proposals/0001-architecture-plan.md](../proposals/0001-architecture-plan.md)
(accepted), sections 7 and 8. No new proposal, following features 0001 to 0003.
**Builds on:** [feature 0003](0003-slice-2b-permissions.md) (slice 2b) on branch
`slice-2b-permissions`, itself on `slice-2a-tools`; neither is merged. This branch,
`slice-2c-projects`, starts from 2b.
**Author of the design:** Architect Agent. I had no shell: nothing here was built or run. A claim about the
Claude Code CLI is cited to spike S3 (`spikes/s3-cli/RESULT.md`), to features 0002 and 0003's checks, or to
the CLI's documentation (code.claude.com, read 2026-12-01, "CLI docs"); a claim about git to git-scm.com
(read 2026-12-01, "git docs"); a claim about the GTK4 backend to `dotnet/maui-labs` (read 2026-12-01). What
none of these settles is marked **unverified** with a check in [section 11](#11-checks-to-run-before-building).

## Summary

The user opens a project folder; it appears in the side panel with its threads. A thread in a project
runs either in a new git worktree under Saffron's data folder (the default) or in the project folder
as it is, chosen on a location chip. The CLI ignores the project's own `.claude/`, `CLAUDE.md` and
`.mcp.json`, and agents can never commit, push or open a pull request.

## Background / Motivation

Slices 2a and 2b ran agents only in Scratchpad folders Saffron created. Every later slice, and the
pay-back point (slice 4, `create-feature` on a project), needs an agent working on a real repository.
Spike S3(d) passed: with Saffron's flags the CLI loaded none of a project's planted `.claude/`
settings and hooks, skills, agents, `CLAUDE.md` or `.mcp.json` (plan, D-4 closed). 0019 asks for that
to be re-checked by the preflight per CLI version, because a CLI update could change it. ADR 0012
says the app runs git itself and agents never commit or push.

## Scope

**In scope**

- Open a folder (a native folder picker); the project in the side panel with its threads; remove a
  project from the list without touching its files. Projects persist in the store.
- New thread in a project (`WsNew.dc.html`, `Main.dc.html`): the location chip with **New worktree**
  (default: `git worktree add` under the app's data folder, on a new branch from a chosen base) and
  **My checkout** (the folder as it is). Scratchpad keeps its own folder and hides both.
- Saffron runs git itself (ADR 0012): the git binary found and pinned in the way the adapter pins the
  CLI, as far as the design judges needed.
- 2b's permissions in a project: file tools limited to the thread's worktree or checkout; Bash asks.
  Whatever git needs to work inside a worktree (its common `.git` lies outside the worktree) is
  designed and checked.
- Isolation against a real project: the flags already used, and a preflight step that plants a
  canary project (a `CLAUDE.md` instruction, a `.claude/settings.json` hook and allow rule, a skill,
  an agent, a `.mcp.json` server) and blocks the CLI version if any of them shows.
- `git commit`, `git push` and `gh pr` always refused, including in compound commands, with no Allow
  offered; refuse when unsure.
- Deleting a thread offers to remove its worktree and branch.
- The PIA and data-inventory rows this makes real.

**Out of scope**

- Shadow snapshots, `snapshot` events and the diff panel (2d).
- The Commit panel, push, pull requests, GitHub (slice 5).
- The terminal drawer (slice 7).
- `.saffron/` agents, skills and workflows (slices 3 and 4).
- Watching a project folder for changes; project settings beyond its path and name.

## Acceptance Criteria

- **AC-1** Given the app, when the user opens a folder, then a project appears in the side panel, it
  is still there after a restart, and removing it from the list leaves the folder untouched.
- **AC-2** Given a project that is a git repository, when the user starts a New worktree thread from a
  base branch, then a worktree and a new branch are created under Saffron's data folder, the location
  chip shows the branch and base, and file tools are limited to that worktree.
- **AC-3** Given a project, when the user starts a My checkout thread, then the agent works in the
  project folder itself and the chip says so.
- **AC-4** Given a project with a planted `CLAUDE.md` canary, a `.claude/settings.json` hook and allow
  rule, a `.claude/skills/` skill, a `.claude/agents/` agent and a `.mcp.json` server, when a thread
  runs there, then none of them shows: no marker file, no canary in the output, none listed in `init`.
  The preflight checks this once per CLI version and blocks the version when it fails.
- **AC-5** Given any thread, when the agent tries `git commit`, `git push` or `gh pr` (alone, in a
  compound command, through `-C`, `--git-dir`, `sh -c` or an alias), then it is refused with no Allow
  offered; when Saffron cannot tell, it refuses.
- **AC-6** When the user deletes a thread with a worktree, then Saffron offers to remove the worktree
  and its branch; saying no leaves both.
- **AC-7** Given a folder that is not a git repository, then it can be opened as a project, with My
  checkout only.
- **End state** A thread runs in a worktree of a real repository and ignores its `.claude/`.

The criteria above are the brief's, unchanged. Section 12 gives each the reading the design builds and
the tests that prove it. Where that reading is sharper than the text (AC-1, AC-2, AC-4, AC-5, AC-6), it
says so; AC-2's "the chip shows the base" and AC-4's "no canary in the output" are narrowed there, with
the reason.

## 1. Shape of the slice

What a New worktree thread does that a Scratchpad thread did not. New in bold.

```mermaid
sequenceDiagram
    participant VM as New thread view model (UI)
    participant WS as WorkspaceService + ThreadEngine (Core)
    participant G as Saffron.Git (git, pinned)
    participant DB as Store (SQLite)
    participant AD as ClaudeCodeProvider
    participant CLI as claude (pinned, sandboxed commands)

    VM->>WS: **ObserveNewThreadAsync(ProjectSource)**
    WS->>G: **probe folder; list bases (for-each-ref)**
    WS-->>VM: **chips: project, New worktree, base main**
    VM->>WS: **StartAsync(source, text, Placement(Worktree, "main"))**
    WS->>DB: **workspace.pending.<thread> (path, branch)** [flush]
    WS->>G: **worktree add --lock -b saffron/<slug>-<hex> <data>/worktrees/<project>/<thread> <base sha>**
    WS->>DB: thread + **thread_workspace** + first message; pending record cleared [flush]
    WS->>AD: StreamAsync(TurnRequest: cwd = worktree, **Folder = Worktree, write-protected git dirs**)
    AD->>AD: **checks: worktree link intact, no linked .claude / .git**
    AD->>CLI: spawn, contract **v6** (git env overrides, project policy, denyWrite on git dirs)
    CLI-->>AD: init (as 2b)
    CLI->>AD: approve(Bash "git commit -m x") via the bridge
    AD->>WS: RequestPermissionAsync
    WS->>WS: **fixed:git_publish: deny, no card**
    WS-->>AD: deny + message
    CLI-->>AD: result
```

```mermaid
flowchart LR
    subgraph App["Saffron process"]
        UI["Saffron.UI"] --> C["Saffron.Contracts (+ IFolderPicker)"]
        Core["Saffron.Core: projects, workspaces, GitGuard"] 
        Git["Saffron.Git (new): pin, runner, worktrees"] --> Core
        AD["Saffron.Providers.ClaudeCode: contract v6, FolderToolPolicy, canary preflight"] --> Core
        PL["Saffron.Platform.Linux: Gtk4FolderPicker"] --> C
    end
    subgraph Data["Data folder (0700)"]
        WT["worktrees/<project>/<thread>/"]
        SC["scratch/<thread>/"]
    end
    subgraph Repo["The user's repository"]
        MC["main checkout"]
        GD[".git (common dir): refs, objects, worktrees/<thread>/"]
    end
    Git -- "git worktree add / remove" --> GD
    Git --> WT
    WT -. ".git file: gitdir" .-> GD
```

Projects: one new library, `src/Saffron.Git` (the plan's row, proposal 0001 section 3), referencing Core
only. No NuGet package is added anywhere. The heads reference it and wire it. `ReferenceGraphTests` gains
`Saffron.Git → Saffron.Core` only; `Saffron.UI` still references Contracts only.

## 2. Projects

### 2.1 The store: migration `0004_projects.sql`

```mermaid
erDiagram
    PROJECT ||--o{ THREAD : "has (thread.project_id, no foreign key)"
    THREAD ||--o| THREAD_WORKSPACE : "runs in"
    PROJECT {
        text id PK "32 hex, made by Saffron"
        text path "resolved, absolute, unique"
        text name "the folder's name"
        int device
        int inode
        int position
        int added_at
    }
    THREAD_WORKSPACE {
        text thread_id PK
        text kind "worktree or checkout"
        text working_directory
        text repository_root
        text git_dir
        text common_dir
        text branch
        text base_ref
        text base_commit
        int created_at
    }
```

```sql
-- Slice 2c (feature 0004, section 2.1). An applied script is never edited.
CREATE TABLE project (
    id        TEXT    PRIMARY KEY,
    path      TEXT    NOT NULL UNIQUE,
    name      TEXT    NOT NULL,
    device    INTEGER NOT NULL,
    inode     INTEGER NOT NULL,
    position  INTEGER NOT NULL,
    added_at  INTEGER NOT NULL
) STRICT;

-- Where a project thread runs. A Scratchpad thread has no row (its folder is scratch/<thread>/).
CREATE TABLE thread_workspace (
    thread_id         TEXT    PRIMARY KEY REFERENCES thread(id) ON DELETE CASCADE,
    kind              TEXT    NOT NULL CHECK (kind IN ('worktree','checkout')),
    working_directory TEXT    NOT NULL,
    repository_root   TEXT,
    git_dir           TEXT,
    common_dir        TEXT,
    branch            TEXT,
    base_ref          TEXT,
    base_commit       TEXT,
    created_at        INTEGER NOT NULL,
    CHECK (kind = 'checkout' OR (branch IS NOT NULL AND base_commit IS NOT NULL AND common_dir IS NOT NULL AND git_dir IS NOT NULL))
) STRICT;

CREATE INDEX thread_by_project ON thread (project_id);
```

- `thread.project_id` already exists with no foreign key (`src/Saffron.Storage.Sqlite/Migrations/0001_initial.sql:12`).
  Adding one needs a table rebuild; instead a project with threads cannot be removed (O-8), so no thread
  names a missing project row. `thread_by_project` serves the side panel.
- The plan's `thread.workspace_json` (proposal 0001, section 7) becomes the `thread_workspace` table: typed,
  `STRICT`, and deleted by cascade with the thread.
- `MigrationScripts.ShippedSha256` gains entry 4 when final. The pre-migration copy is taken as for `0003`.
- `IThreadStore` gains `ReadProjectsAsync`, `ReadWorkspaceAsync(threadId)`, and write ops `InsertProject`,
  `DeleteProject`, `InsertWorkspace` (written in the same transaction as `InsertThread`).
- `ThreadRecord` (the `InsertThread` op) now carries the project id; `StartCoreAsync` passes `ProjectId: null`
  today (`src/Saffron.Core/Threads/ThreadEngine.cs:441`).

### 2.2 Adding a project (AC-1)

1. **The picker.** The side panel's **Open folder** row (`Main.dc.html:74-77`, Ctrl+O on Linux, Cmd+O on
   macOS) calls `IFolderPicker.PickFolderAsync` (Contracts, section 8.1). The UI receives a path string and
   passes it to `IWorkspaceService.AddProjectAsync`; it never reads the folder (the UI rule).
2. **GTK4.** MAUI has no folder picker; the GTK4 backend's Essentials package implements `FilePicker` with
   `Gtk.FileDialog` but no folder picker (maui-labs README, read 2026-12-01), and the head does not reference
   that package (feature 0003, X2b-C3). So: `src/Saffron.Platform.Linux/Files/Gtk4FolderPicker.cs`, one named
   file, calling `Gtk.FileDialog` (`select_folder`, GTK 4.10) through the GirCore types the platform project
   already uses (`Gtk.Window` in `src/Saffron.Platform.Linux/Windowing/Gtk4WindowChrome.cs:11`), on the GLib
   main context. Cancel or an error returns null; a portal path under `/run/user/<uid>/doc/` is refused
   (Saffron is not sandboxed, so the portal should hand back the real path: **unverified**, V2c-11). **Z-6:**
   GirCore 0.8.1 offers only `SelectFolderAsync(parent)`, with no `Gio.Cancellable`: the picker passes the main
   window as parent, nothing cancels it from code, and the dialog ends with the window; the token passed to
   `PickFolderAsync` is honoured only before the dialog opens.
   Windows and Mac Catalyst: `UnavailableFolderPicker` in `Saffron.Platform` (returns null) until slice 9.
3. **Resolving.** Core takes the path, requires it fully qualified, resolves every link (`realpath`
   semantics, the adapter's `FolderPaths.Resolved` moved to `Saffron.Core.Diagnostics` in step 0), and reads
   its identity with `IFileIdentityReader` (`stat`, links followed for the final folder).
4. **Refusals** (`ProjectRefusal`, each a sentence in the UI, DQ-55):

   | Code | When | Why |
   |---|---|---|
   | `NotAFolder` | missing, a file, unreadable | |
   | `NotYours` | the folder is not owned by the current user | git refuses it anyway ("dubious ownership"), and the pin rules refuse other owners (feature 0002, section 2.2) |
   | `TooBroad` | `/`, the home folder itself, `~/.claude` or anything under it | A My checkout agent's writable folder would be the whole home, or the CLI's login folder (R-014) |
   | `SaffronData` | the data folder, inside it, or a folder that contains it | A project would see other threads' worktrees, the database and blobs |
   | `AlreadyOpen` | the same resolved path, or the same device and inode, as a listed project | One row per folder; the existing project is selected instead |

5. **Probe.** `IGitTool.ProbeAsync(folder)` (section 3.4) says whether it is a repository Saffron can make
   worktrees of. The answer is not stored: it is asked again whenever the new-thread form opens, so a folder
   that becomes a repository later gets New worktree.
6. **Stored.** One `project` row: a new 32-hex id, the resolved path, the folder's name, device, inode, the
   next position. The project is selected (`NewThreadSelected(ProjectSource)`). Log 1060 with the outcome
   code and whether it is a repository; never the path or name.

### 2.3 In the side panel

The panel already draws projects from fixtures (`src/Saffron.UI/Workspace/WorkspaceViewModel.cs:259-276`);
the engine sends none today (`src/Saffron.Core/Workspace/WorkspaceService.cs:146`). In 2c
`WorkspaceSnapshot.Projects` holds every project in `position` order, each with its threads newest first, and
`ProjectChanged` / `ProjectRemoved` deltas keep it current. The Scratchpad section stays first, as drawn.
Section 9.1 has the drawing.

### 2.4 Removing a project (AC-1, O-8)

> Since then it also deletes what Saffron keeps for the project, and always asks first: feature 0040 (AC-23) and
> feature 0047, round I.

`IWorkspaceService.RemoveProjectAsync(id)` deletes the `project` row and its draft (`draft.scope =
'project:<id>'`) and nothing else: no file, no git call. **It is refused (`HasThreads`) while the project has
threads**: the user deletes them first, each with its own worktree prompt (section 4.5). Where the action
lives: the New thread header for a project gets a **Remove from list** text button, drawn like Delete in the
thread header (`src/Saffron.UI/Threads/ThreadView.xaml:44-58`), shown only when the project has no threads
(DQ-52's minimal state).

### 2.5 A project that moved or vanished (O-9)

At start, when the side panel opens, and before every turn of a project thread, Core checks the stored path:
it must exist, be a folder, and have the stored device and inode. Otherwise the project is **Missing**:

- The row is drawn with `text-secondary` and the word "missing" (DQ-51's minimal state).
- New threads: the composer is blocked, `SendBlock.ProjectMissing` ("This project's folder was moved or
  deleted.").
- My checkout threads: Send blocked the same way; a turn that finds it at start fails `WorkspaceMissing`.
- New worktree threads: their worktree is in the data folder and still opens, but its `.git` file points into
  the moved repository, so git inside it is broken. A turn is still allowed (the agent's files are there);
  the before-spawn check (section 5.6) refuses only when the worktree folder itself is gone.
- Deleting a thread of a missing project: the worktree folder is deleted by Saffron directly; the branch
  stays in the moved repository and the prompt says so (section 4.5).
- **Remove from list** is offered once the threads are gone.

Re-locating a moved project (a new path, then `git worktree repair` for its worktrees) is left for a later
slice. A folder that comes back at the same path with the same identity is Available again.

## 3. Git, run by the app

### 3.1 Finding and pinning git (O-2)

The CLI pin (feature 0002, section 2) exists because the CLI holds the token and runs a model; it has a
preflight, a tested-versions list and a 402 MB content hash (feature 0003, V2b-12). Git holds no secret in
2c, needs no network and runs on the user's own repositories, as the user. What matters is that the program
Saffron runs is the one it checked. So a lighter pin, in `src/Saffron.Git/GitRuntime.cs`:

- **At every app start**, and when the user presses **Check again** on the Providers card's new Git line
  (section 9.6), find `git` on the captured PATH and walk the link chain with the same refusals as the CLI
  resolver: owner the user or root, no group or other write, a regular ELF file, no script
  (`src/Saffron.Providers.ClaudeCode/Runtime/FileChain.cs`, moved to `Saffron.Core.Diagnostics` in step 0 so
  both use one copy).
- Run `<target> --version` under the git environment (section 3.2). Require **2.35.2 or later**: the first
  release with `safe.directory` ownership checks; `config --show-scope` (2.26) and `worktree add --lock`
  (2.17) come with it. Distributions backport security fixes without changing the version, so no higher
  floor is set; recorded under R-032.
- **SHA-256 of the target** (about 4 MB) at resolve; kept in memory only. Before every git spawn, the
  target's identity (path, device, inode, size, modification and change times) is read again (`statx`,
  microseconds); a mismatch stops every git operation until the user presses Check again or restarts
  (`git_changed`).
- **Nothing stored**: no setting, no preflight, no tested list. A missing or refused git makes every project
  "My checkout only", with the reason (DQ-53).

What it does not cover (corrections-log pattern 4): the gap between the identity check and the `execve`, as
2a's pin; a git that execs helpers from its `exec-path` (`/usr/lib/git-core`), which are root-owned on a
distribution install and not checked one by one.

### 3.2 The environment and the configuration Saffron's git runs with (O-3)

The repository is untrusted. Its `.git/config` (and the files it includes, and `config.worktree`) can name
programs that git runs, and Saffron's own git calls run **outside any sandbox**. A cloned repository gets a
fresh local config, but a repository unpacked from an archive, or one an agent wrote to before 2c's locks
existed, can hold anything. Git treats only the system, global and command scopes as "protected
configuration" (git docs, git-config); `-c` and the `GIT_CONFIG_COUNT`/`KEY_n`/`VALUE_n` pairs override every
file ("These environment variables will override values in configuration files", git docs).

**Environment** (built from nothing, as the CLI's): `PATH` and `HOME` from the captured pass-through,
`XDG_CONFIG_HOME` when set (the global config's location), `LC_ALL=C` (stable messages), `GIT_TERMINAL_PROMPT=0`,
`GIT_NO_REPLACE_OBJECTS=1`, `GIT_OPTIONAL_LOCKS=0` on read-only commands, `GIT_EDITOR=true`, and the override
pairs below. Never `GIT_DIR`, `GIT_WORK_TREE` or anything inherited.

**System and global config are kept** (they are the user's or the administrator's, the same trust as the
user's own terminal: Alternative F of the plan wants git to behave as it does there). The repository's own
config is what the overrides neutralise:

| A key in the repository's config | What it would make Saffron's git run | Treatment |
|---|---|---|
| `core.fsmonitor` | A program on every command that reads the index (`status`, the checkout in `worktree add`) | Pair `core.fsmonitor=false` |
| `core.hooksPath`, `.git/hooks/*` | `post-checkout` after `worktree add` (githooks docs: run after a checkout unless `--no-checkout`) | Pair `core.hooksPath=/dev/null`: no Saffron git call runs a hook in 2c. Slice 5's commit decides for commit hooks |
| `filter.<driver>.clean/smudge/process` with a tree `.gitattributes` naming it | The driver's command during the checkout in `worktree add` | Every driver defined in the **local or worktree scope** (or an include reached from them) is neutralised with pairs `filter.<d>.smudge=`, `.clean=`, `.process=`, `.required=false`. Drivers defined only in system or global config (Git LFS) are kept. More than 64 local drivers: `repository_unsupported` |
| `submodule.recurse` | A recursive checkout into submodules (their own configs and hooks) | Pair `submodule.recurse=false` |
| `gc.auto`, `maintenance.auto` | A background `gc` or maintenance process | Pairs `gc.auto=0`, `maintenance.auto=false` |
| `core.pager`, `pager.*` | A pager | `--no-pager` on every call |
| `credential.helper`, `core.sshCommand`, `core.askPass`, `remote.*.uploadpack`, `core.gitProxy` | Programs for network transports | Pair `protocol.allow=never` (no transport at all) and `credential.helper=` (empties the list); Saffron never fetches or pushes in 2c |
| `diff.external`, `diff.<d>.textconv`, `merge.<d>.driver`, `gpg.program` with `log.showSignature` | Programs in `diff`, `merge`, `log` | Not run in 2c (section 3.3 lists every command). 2d's diff neutralises local diff drivers as filters are here |
| `alias.*` | Shell aliases (`!cmd`) | Saffron never invokes an alias: every subcommand it runs is built in, and aliases cannot shadow built-ins |
| `core.worktree`, `core.bare=true` | A work tree somewhere else; no work tree | Probe marks the repository unsupported for New worktree (`repository_unsupported`); My checkout is still offered |
| `include.path`, `includeIf` | Pull in another file's keys | Included keys are file-scoped and lose to the pairs like the rest; the filter scan follows includes (`config --list --includes --show-scope`) |

The pairs go in the environment, not on the command line: a filter driver's name may hold `=` or spaces,
which `-c` would split wrongly, and the environment keeps the argument list short. Reading the config to
find local filter drivers (`config --list --includes --show-scope -z`) runs no program (git docs: config only
reads files). **Unverified** that each treatment stops what it names on the git versions in use: V2c-7 plants
every row of this table in a throwaway repository and checks for marker files, with and without the
overrides (positive control).

What it does not cover (R-032): a key a later git adds that runs a program in one of these commands;
programs named in the user's own global config (the user's own choice, as in a terminal).

### 3.3 Every git command Saffron runs in 2c

The one place git arguments appear is `src/Saffron.Git/GitCommands.cs` (D-6), as CLI flags appear only in the
adapter. Each call: the pinned target, `ArgumentList` (no shell), `--no-pager`, the environment of 3.2, the
working folder given by `-C`, `KillOnParentExit`, standard output capped (1 MiB) and standard error read only
for a code. Timeouts: 5 s, except `worktree add` and `worktree remove` (120 s, both refusing a repository
whose checkout would take longer: R-037).

| Purpose | Command | Notes |
|---|---|---|
| Probe | `-C <folder> rev-parse --show-toplevel --git-dir --git-common-dir --is-bare-repository --show-prefix --abbrev-ref HEAD` | Absolute paths with `--path-format=absolute` (git 2.31) |
| Config scan | `-C <top> config --list --includes --show-scope -z` | For local filter drivers, `core.worktree`, `core.hooksPath` (section 5.4) |
| Bases | `-C <top> for-each-ref --sort=-committerdate --count=200 --format=%(refname)%00%(objectname) refs/heads refs/remotes` | Remote `HEAD` symbolic refs skipped |
| Base commit | `-C <top> rev-parse --verify --end-of-options <ref>^{commit}` | The sha the worktree is made from, recorded |
| Make | `-C <top> worktree add --lock --reason saffron -b <branch> <path> <sha>` | Section 4.1 |
| Inspect | `-C <worktree> status --porcelain=v1 -z --untracked-files=normal`; `-C <top> rev-list --count <base_commit>..<branch>` | For the delete prompt |
| Remove | `--git-dir=<common> worktree unlock <path>`; `--git-dir=<common> worktree remove --force <path>`; `--git-dir=<common> branch -D --end-of-options <branch>` | Section 4.5. `--force` because uncommitted agent changes are the normal case and the prompt has warned |
| Preflight canary | `init`, `add -A`, `commit` (fixed identity, in Saffron's own throwaway repository), `worktree add`, `worktree remove` | Section 7. The only commit Saffron makes in 2c, never in a user's repository |

### 3.4 Probing a folder

`IGitTool.ProbeAsync(folder)` returns `RepositoryFacts` or a reason it is not usable:

- **Not a repository** (`rev-parse` exits 128 with no top level): My checkout only (AC-7).
- **Git missing or refused** (section 3.1): My checkout only.
- **Dubious ownership** (git's `safe.directory` refusal): My checkout only, `repository_unsupported`.
- **Bare**, `core.worktree` set, more than 64 local filter drivers: `repository_unsupported`.
- **No commits** (`HEAD` unborn, `for-each-ref` empty): New worktree not offered (`no_commits`).
- Otherwise: top level, git dir, common dir (absolute), the folder's path relative to the top level
  (`--show-prefix`: a project opened at a subfolder of a repository, D-14), the current branch, and the
  repository's hooks folder when `core.hooksPath` points inside the work tree (section 5.4).

### 3.5 `Saffron.Git` and the Core interface

```csharp
namespace Saffron.Core.Git;

public enum GitStatus { Found, Missing, Refused, Changed }

public sealed record GitAvailability(GitStatus Status, string? Version, string? Code);

/// <param name="RelativeFolder">The opened folder under the top level, '/'-separated, empty at the top.</param>
/// <param name="HooksInsideTree">core.hooksPath when it names a folder inside the work tree, relative; else null.</param>
public sealed record RepositoryFacts(
    string TopLevel, string GitDirectory, string CommonDirectory, string RelativeFolder,
    string? CurrentBranch, string? HooksInsideTree);

public abstract record ProbeResult;
public sealed record Repository(RepositoryFacts Facts) : ProbeResult;
public sealed record NotUsable(WorktreeUnavailable Reason, string Code) : ProbeResult;

public sealed record WorktreeRecord(string ThreadId, string CommonDirectory, string Path, string Branch, string BaseCommit);

public sealed record WorktreeFacts(bool Present, bool HasUncommittedChanges, int CommitsAhead, bool RepositoryReachable);

public interface IGitTool
{
    GitAvailability Availability { get; }
    Task<GitAvailability> ResolveAsync(CancellationToken cancellationToken);
    Task<ProbeResult> ProbeAsync(string folder, CancellationToken cancellationToken);
    Task<IReadOnlyList<BaseBranch>> ListBasesAsync(RepositoryFacts repository, CancellationToken cancellationToken);
    Task<WorktreeRecord> AddWorktreeAsync(RepositoryFacts repository, string threadId, string path, string branch, string baseRef, CancellationToken cancellationToken);
    Task<WorktreeFacts> InspectAsync(WorktreeRecord worktree, CancellationToken cancellationToken);
    /// <summary>Unlocks and removes the worktree; deletes the branch when asked. Never prunes other worktrees.</summary>
    Task<GitOutcome> RemoveAsync(WorktreeRecord worktree, bool deleteBranch, CancellationToken cancellationToken);
}
```

`AddWorktreeAsync` throws `GitOperationException(code)` with a fixed code (`base_gone`, `branch_exists`,
`path_exists`, `timed_out`, `git_failed`, `git_changed`); git's standard error is never carried, logged or shown
(it holds paths and branch names). Linux only in 2c; Windows and macOS get the same class (git is the same
program), not built or run until slice 9.

## 4. Workspaces

### 4.1 New worktree (AC-2)

- **Where:** `<data>/worktrees/<projectId>/<threadId>/` (proposal 0001, section 7). `AppPaths` gains
  `WorktreeRoot` and `WorktreeDirectory(projectId, threadId)`, both through `FolderNameFrom`
  (`src/Saffron.Platform/AppPaths.cs:65-77`); `worktrees/` and the project's folder are made 0700 through
  `PrivateFiles`; git makes the thread's folder. Git names the administrative folder after the basename
  (git docs, git-worktree), so `<common>/worktrees/<threadId>/` is unique and Saffron's.
- **Branch name (O-5):** `saffron/<slug>-<first 6 hex of the thread id>` (as built, the **last** 6: X2c-I5). The slug is the title's first
  words: decomposed to ASCII, lower case, runs of anything but `a-z0-9` made one `-`, trimmed, at most 32
  characters, `thread` when empty. Checked with git's ref rules (no `..`, no `.lock` ending, no leading `-`)
  in code, and by git at creation. The prefix makes Saffron's branches easy to find and delete.
- **Base (O-6):** the composer's base chip offers local branches, then remote-tracking ones, newest commit
  first, at most 200; the default is the branch checked out in the main checkout, else `main`, else
  `master`, else the first. The ref is turned into a commit sha first and the worktree is made from the sha,
  so a base that moves meanwhile does not matter; `base_ref` and `base_commit` are both recorded. A base
  that no longer exists: `SendBlock.BaseBranchGone`, the list is read again.
- **Order of writes** (corrections-log pattern 4, no orphan if the app dies between two steps):
  1. `workspace.pending.<threadId>` setting (common dir, path, branch), flushed.
  2. `git worktree add --lock --reason saffron -b <branch> <path> <sha>` (locked so the user's own `git
     worktree prune` never drops it; the reason marks it as Saffron's in `git worktree list`).
  3. One flushed transaction: `InsertThread` (with the project id), `InsertWorkspace`, the first message (as
     today, `ThreadEngine.cs:439-445`), and the pending setting removed.
  4. If 2 fails: the pending setting is removed, nothing else exists, `ThreadRefused(WorktreeFailed)`, the
     draft is kept. If 3 fails: the worktree is removed and the branch deleted, then the refusal.
  5. At start, a `workspace.pending.*` setting with no thread row: its worktree is removed and its branch
     deleted (Saffron made both a moment before; nothing of the user's is in them), then the setting.
- **Waiting:** `worktree add` checks out every file; on a large repository that takes seconds. The composer
  shows "Making a worktree…" under it while `StartAsync` is pending (DQ-54) and blocks a second send.
- **The agent's folder** is the worktree root plus `RelativeFolder` (a project opened at a subfolder, D-14).

### 4.2 My checkout (AC-3)

The project folder itself is the CLI's working folder. Nothing is created. `thread_workspace` records
`checkout`, the folder, and, for a repository, the git and common dirs and the hooks path (they decide the
write-protected set, section 5.4). The risks are of a different kind from a worktree's (R-035): the agent
edits the user's real files, next to the user's uncommitted work, with no snapshot until 2d; its commands run
in the real checkout. What still holds: the folder policy (section 5), the git dirs write-protected, every
command asked, commit and push refused. File edits inside the folder run without asking, as in the Scratchpad
(O-10). The location menu says so in one sentence (DQ-57).

**Z-3: no commands in a main checkout on CLI 2.1.333.** Every sandboxed command fails before it starts, "bwrap:
Can't create file at <project>/.git/config.lock: Read-only file system" (V2c-4): the CLI binds all of `.git`
read-only and then binds `/dev/null` over the missing `config.lock`. It is the CLI's own `bwrap` setup, the same with
and without Saffron's `denyWrite`, independent of Y-1, and it fails closed. The adapter recognises a Bash
`tool_result` starting `Exit code 1\nbwrap: Can't create file at` and naming `.git/config.lock`, and ends the turn
with the failure kind `SandboxCheckoutGit` (code `sandbox_checkout_git`, not retryable); the card says "Claude Code
can't run commands in your own checkout with this version. Start a New worktree thread to run commands." My checkout
stays offered for file-only work, and its warning in the location list adds that commands don't run (DQ-57).
Saffron does not create `config.lock` (it would lock the user's git config). M-C2 and M-C5 check it per version.

Two My checkout threads on one project can both run; nothing locks the folder in 2c (O-15).

### 4.3 A folder that is not a repository, or no git (AC-7)

Location chip: "My checkout", no chevron (nothing to choose). Base chip: hidden. The thread is a checkout
thread with no git dirs. A sentence under the composer says why New worktree is missing (`WorktreeUnavailable`:
not a repository, git not found, git not safe to run, repository not supported, no commits; DQ-53).

### 4.4 What differs

| | Scratchpad | New worktree | My checkout |
|---|---|---|---|
| CLI's working folder | `scratch/<thread>/` | `worktrees/<project>/<thread>/<relative>` | the project folder |
| Made by | Saffron | git, from the base sha, on a new branch | the user |
| Writes reach | Saffron's folder | the worktree (the user's main checkout untouched) | the user's files |
| Git dirs | none | `<common>/worktrees/<thread>/` and `<common>`, write-protected | `<project>/.git` (or its git and common dirs), write-protected |
| The CLI's placeholders | kept, checked, denied by rule (2a) | section 5.2 | section 5.2 |
| Agent reads of the main checkout | — | none (outside the folder; hidden in the sandbox) | all of it |
| Deleted with the thread | always | if the user says so (AC-6) | never |
| Session temp folder (`/tmp/claude-<uid>/<slug>`) and the CLI's cache folder (`~/.cache/claude-cli-nodejs/<slug>`, Z-5) | named after the thread, deleted | named after the thread, deleted | named after the project's path, shared, left (R-041) |
| Commands (CLI 2.1.333) | run sandboxed (after Y-1) | run sandboxed (after Y-1) | never start: `SandboxCheckoutGit` (Z-3) |

### 4.5 Deleting a thread (AC-6, O-7)

`IThreadService.DescribeDeletionAsync(thread)` returns a `DeletionPrompt`; the header's delete confirmation
(`ThreadView.xaml:44-58`) draws from it:

- Scratchpad and My checkout threads: unchanged ("Delete this thread and everything it stored?", Delete
  thread, Cancel). A My checkout thread's prompt adds nothing: the user's folder is never touched.
- New worktree thread: "Delete this thread? Its worktree and the branch `saffron/…` can go too." Buttons:
  **Delete thread and worktree**, **Delete thread, keep worktree**, **Cancel**. When `git status` finds
  changes: "The worktree has changes that are not committed; removing it loses them." When the branch has
  commits beyond its base: "The branch has N commits that are not on main." When the repository cannot be
  reached (project missing): "The branch stays in the repository, which Saffron cannot reach."
- `DeleteAsync(thread, WorkspaceRemoval)`; the old one-argument `DeleteAsync` means **Keep** (saying no, or
  any caller that did not ask, leaves both).

The deletion order of `DeleteCoreAsync` (`src/Saffron.Core/Threads/ThreadEngine.Deletion.cs:176-250`) gains
the worktree after the process tree and rows:

0. Kill the thread's recorded process tree (2b).
1. Rows, with the pending-deletion record. `PendingDeletion` (`src/Saffron.Core/Threads/EventPayloads.cs:110`)
   gains `Worktree: WorktreeRecord?` and `RemoveWorktree: bool`, so a cut-short deletion is finished at the next
   start with the same choice.
2. **Remove:** `worktree unlock`, `worktree remove --force`, `branch -D` (only the recorded branch, only if it
   still exists). If git cannot reach the repository, the folder is deleted directly and the branch left.
   **Keep:** `worktree unlock` only (it is the user's now; git may prune it normally), and the folder stays
   where it is, in the data folder.
3. Blobs, provider files (as today, `ThreadEngine.Deletion.cs:253-281`), and for Scratchpad and worktree threads
   the CLI's `~/.cache/claude-cli-nodejs/<slug>` folder (Z-5; a My checkout thread's is shared and left). The
   scratch folder step finds nothing for a project thread.

**The start-up sweep never deletes anything under `worktrees/`** except a pending record's own worktree
(section 4.1, step 5) or a pending deletion that chose Remove. A kept worktree is not an orphan. A git
removal that fails is logged (1064, a code) and retried at the next start.

## 5. The agent in a project

### 5.1 The folder policy, generalised

`ScratchpadToolPolicy` (`src/Saffron.Providers.ClaudeCode/Tools/ScratchpadToolPolicy.cs`) becomes
`FolderToolPolicy`, given a `FolderPolicy` instead of a bare working directory:

```csharp
/// <param name="Kind">Scratchpad, Worktree or Checkout: which protected set applies.</param>
/// <param name="WriteProtected">Absolute folders no tool may touch: the git dir, the common dir, a hooks folder.</param>
public sealed record FolderPolicy(string WorkingDirectory, FolderKind Kind, IReadOnlyList<string> WriteProtected);
```

- **Outside** is unchanged: a path that resolves outside the working folder (`IsOutside`, lines 235-236), with
  links followed part by part. In a worktree, the common dir is outside, so a file tool never reaches it.
- **Git dirs (new verdict `ToolVerdict.Repository`)**: a Read, Grep, Glob, Edit or Write whose path resolves
  inside `<folder>/.git` (a folder or the worktree's `.git` file) or inside any `WriteProtected` folder is
  refused, reads included: `.git/config` can hold a token in a remote URL, and nothing in a task needs a file
  tool there (git itself is for that, section 5.3). Rule `fixed:git_dir`. **Z-4** (V2c-15: Glob `**/config` listed
  `.git/config`, Glob `.git/**` the whole git dir, Grep with `path: .git` read it): the verdict also reads a Glob or
  Grep pattern that names a `.git` part, and the listing check gains "a path in a git folder": a Glob or Grep result
  naming one is refused as `Repository`. Adapter tests from `project-glob-lists-git-config.jsonl` and
  `project-grep-in-git-folder.jsonl`. **2026-12-23 ([ADR 0081](../decisions/0081-git-folders-in-the-working-folder-are-read-only.md),
  points 7 and 9):** also a path in a git folder with no `.git` in its name, a Grep above a
  bare repository that holds a credential. A Grep with a `glob` runs with ` !.git` after it, by the changed input the permission answer carries.
- **Protected (writes)** by kind:

  | Kind | Protected for Edit and Write |
  |---|---|
  | Scratchpad | 2a's set, unchanged: the 17 placeholders, the nine version-manager files, `.claude/**`, `node_modules/**` (`src/Saffron.Providers.ClaudeCode/Tools/FolderPlaceholders.cs:16-37`) |
  | Worktree, Checkout | `.claude/**`, `node_modules/**`, `.mcp.json`, `.vscode/**`, `.idea/**`, and the hooks folder when it is in the tree (section 5.4) |

  In a project, `.env`, `package.json`, the lock files, `.npmrc`, `.gitmodules` and the version-manager files
  are the project's own and the agent may edit them (section 5.2 says why that is safe for the CLI).
  `.claude/**` and `.mcp.json` stay protected in a project because in My checkout they configure the user's
  own Claude Code (hooks run code); `.vscode/**` and `.idea/**` because an editor can run tasks from them when
  the folder opens. The CLI's sandbox protects the same names for commands (CLI docs, sandboxing).
- Core's verdict check (`PermissionEngine.Evaluate`, `src/Saffron.Core/Permissions/PermissionEngine.cs:86-96`)
  maps `Repository` to `fixed:git_dir` ("The repository's git folder is out of an agent's reach in Saffron.").
- The tripwire, listing check and every 2a and 2b fix stay as they are, with the folder policy in place of the
  folder.

### 5.2 The CLI's placeholders in a real project (O-14)

2a found that the CLI, with its scrub on, makes 17 empty files and 5 folders in its working folder at every
start (`.env*`, `package.json`, lock files, `.npmrc`, `bunfig.toml`, `.claude/agents`, `node_modules/.bin`;
feature 0002, V-10), and that the sandbox binds them read-only or to `/dev/null` for commands (feature 0003,
Y-7). 2a protected them because the CLI is a JavaScript runtime that could read some of them from its working
folder (`.env`, `bunfig.toml`, infosec F1); V-15 found 2.1.332 reads none.

In a project these names are real files with real content, and the agent must be able to edit
`package.json`. So in a project:

1. **No "absent or empty" check** before the spawn (`FolderPlaceholders.AreAsTheCliMakesThem`,
   `src/Saffron.Providers.ClaudeCode/ClaudeCodeProvider.cs:602-604`, stays for the Scratchpad only). What it
   guarded, the CLI reading them, is checked per CLI version by the canary instead: the canary project plants
   `.env`, `.env.local` and `bunfig.toml` (with a preload that writes a marker) and fails the version if the
   CLI's environment or a marker shows it read them (section 7).
2. **Links refused**: before every spawn, `.claude`, `.git`, `node_modules` and `.mcp.json` in the working
   folder must not be symbolic links (`folder_link_unsafe`, `FolderUnsafe`): a linked `.claude` would let the
   CLI's own placeholder writes land outside the folder, for instance in `~/.claude`. **Unverified** that the
   CLI writes through such a link; V2c-2 records it.
3. **Pollution (Z-1, V2c-2).** The CLI makes the absent ones of its placeholders in a project too (untracked in a
   worktree), makes empty mount-point entries in the git dir, and in a main checkout appends a 276-byte
   `# claude-code scrub-mode stubs` block to `<git dir>/info/exclude` at every start. The CLI process does it,
   unsandboxed, so `denyWrite` cannot stop it. The after-turn tidy-up works from a **fixed list** of the entries the
   CLI creates, `CliLeftovers` in the adapter (the one place the names appear):
   - in the working folder: the 17 placeholder files and the folders `.claude/agents`, `.claude/commands`,
     `node_modules/.bin`, `node_modules` and `.claude` (feature 0002, V-10);
   - in the git dir, common dir and `worktrees/<id>/`: `branches/`, `remotes/`, `glab-cli/`,
     `NOTES_MERGE_WORKTREE/`, `worktrees/`, `config.worktree`, `objects/info/alternates`,
     `objects/info/commit-graphs/`, the `.claude-sandbox-noreplace/` folders under `info/`, `objects/info/` and
     `objects/info/commit-graphs/`, and in a main checkout `commondir` (holding `.`) and `modules/`.

   Before each spawn the adapter records which listed entries are absent and the bytes of `<git dir>/info/exclude`
   (a pending record, so a turn cut short is tidied at the next start, as section 4.1's). After the turn (the CLI
   gone) it removes each recorded-absent entry that now exists and is still an empty regular file, an empty folder,
   or `commondir` holding exactly `.` (never a link, never anything not on the list). It strips the CLI's block
   from `info/exclude` only when the file is exactly the recorded bytes followed by one or more copies of the CLI's
   block, **byte-identical** to the block recorded from 2.1.333 (a resource beside the canary); otherwise it leaves
   the file and logs 4024 with `exclude_changed`. Log 4024 with the count. A linked `.claude` stays refused before
   the spawn (point 2, needed: V2c-2 saw the CLI write through it). Not adopted: the scrub off (2a's F1).

### 5.3 Git inside a worktree, in the sandbox (O-1)

The CLI docs (sandboxing, read 2026-12-01) settle what 2b could only read from `bwrap` options:

- In the working folder, "`hooks` and `config` inside `.git`" are write-denied for commands.
- "When the working directory is a linked git worktree, the sandbox also allows writes to the main
  repository's shared `.git` directory so commands such as `git commit` can update refs and the index. Writes
  to `hooks/` and `config` inside that directory remain denied."

So without more, an agent command in a worktree could write refs and objects in the user's shared `.git`: move
any branch (`git branch -f main <sha>`, `git update-ref`), add tags, write `worktrees/<other>/` files and, where
the repository has `extensions.worktreeConfig`, a `config.worktree` that sets `core.fsmonitor` or
`core.hooksPath` for git runs in that worktree. In My checkout the same is true of `<project>/.git` (only its
`hooks` and `config` are protected).

**Decision (O-1 a): agents get read-only git.** The policy adds `sandbox.filesystem.denyWrite` with every
write-protected folder of the thread: the git dir and common dir, and the hooks folder in the tree. Then any git
command that writes the repository (`commit`, `branch`, `stash`, `tag`, `update-ref`, `checkout` of another
branch, `add`) fails in any spelling, and reading commands (`status`, `log`, `diff`, `show`, `blame`, `grep`)
work. `GIT_OPTIONAL_LOCKS=0` in the CLI's environment (section 5.5) keeps `git status` from trying to refresh
the index.

What each part rests on:

| Claim | Evidence | Check |
|---|---|---|
| The CLI binds the common dir into the sandbox for a linked worktree (otherwise `--tmpfs ~` hides it and git fails "not a git repository") | CLI docs above | V2c-1 reads the `bwrap` options under the 2c contract |
| `denyWrite` on the common dir wins over the CLI's own worktree allowance | **Unverified.** The docs say protection "still applies" when `allowWrite` covers a protected path and that the narrower read rule wins; nothing says how `denyWrite` meets the worktree allowance | V2c-1 (options now); V2c-9 with a command once Y-1 is fixed |
| Git's reading commands work with a read-only git dir and `GIT_OPTIONAL_LOCKS=0` | **Unverified** | V2c-9 emulates it with `bwrap --ro-bind` by hand, which runs on this machine (only the CLI's nested helper fails, Y-1) |
| A file tool cannot write the common dir | `blockWritesOutsideWorkingDirectories` (feature 0002, V-4) and the `Repository` verdict | Adapter tests |

**If V2c-1 shows `denyWrite` does not win**, stop and report; the fallback is O-1 (b): leave the common dir
hidden from the sandbox altogether (no binding, so no git for agents in a worktree), which needs the CLI to
offer a way to stop its worktree allowance (none documented) or Saffron to make worktrees the CLI does not
recognise as linked. With commands not running on the owner's machine at all (Y-1), a fallback is not urgent
but must be settled before Y-1's fix makes commands real.

Agents need git only to read in 2c: ADR 0012 has the app own every write to history (snapshots in 2d, commits
in slice 5).

### 5.4 Hooks the user's own git would run (R-034)

Three routes by which an agent could plant code that the user's git runs later, and what stops each:

| Route | Stopped by |
|---|---|
| A file in `<common>/hooks/` or a key in `<common>/config` (shared by every worktree and the main checkout) | The CLI's own protection of `hooks` and `config` (CLI docs), Saffron's `denyWrite` on the whole common dir (5.3), file tools outside or `fixed:git_dir`. Three layers |
| `config.worktree` with `extensions.worktreeConfig` already on | `denyWrite` on the common dir (the file is under `<common>/worktrees/<id>/`) |
| A tracked hooks folder named by `core.hooksPath` (husky sets `core.hooksPath=.husky` in the local config): `.husky/pre-commit` is ordinary project content | **My checkout:** the probe reads `core.hooksPath`; when it names a folder inside the tree, that folder joins `WriteProtected` (sandbox `denyWrite`, file-tool Protected). **Worktree:** the edit lands on the thread's branch, not in the user's checkout; it runs only when the user checks the branch out or merges it, after review in the diff (2d). Residual, R-034 |

Other agent-written content that runs when the user acts (a `Makefile`, `package.json` scripts, CI workflows,
`.envrc`) is the nature of a coding agent: reviewed in the diff before it is committed. `.gitmodules` cannot
carry a command (git ignores `update = !cmd` from `.gitmodules`; `ext::` transports are off by default).

### 5.5 The 2c spawn contract (version 6)

`SpawnContract.Version` goes from 5 (`src/Saffron.Providers.ClaudeCode/SpawnContract.cs:33`) to **6**, so every
pin's preflight runs again, now with the canary (section 7). **As built after review round 3: 7**, adding the git pin of section 12.3, R3-2; **after round 4: 8**, the no-repository pin (R4-1).

**Environment**, added to `FixedEnvironment` (`SpawnContract.cs:61-82`) for every turn with tools:

| Name | Value | Why |
|---|---|---|
| `CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS` | `1` | "Remove built-in commit and PR workflow instructions and the git status snapshot from Claude's context" (CLI docs, env-vars). The instructions contradict ADR 0012; the snapshot sends branch names and recent commit subjects to the provider unasked (O-13). V2c-6 |
| `GIT_CONFIG_COUNT`, `GIT_CONFIG_KEY_n`, `GIT_CONFIG_VALUE_n` | `core.hooksPath=/dev/null`, `core.fsmonitor=false`, `submodule.recurse=false`, `gc.auto=0`, `maintenance.auto=false`, `protocol.allow=never`, `credential.helper=` | The CLI runs git itself (**unverified** where and whether sandboxed, V2c-5); these stop a repository's config from running a program through those calls, and through the agent's own git. Not a fence against the agent (a command can unset them), a fence against the repository |
| `GIT_OPTIONAL_LOCKS` | `0` | Reading commands do not write the index (5.3) |
| `GIT_TERMINAL_PROMPT` | `0` | No credential prompt can wait for ever |

**Policy** (built by `SpawnContract.Policy(PolicyPaths)`, `SpawnContract.cs:289-336`; `PolicyPaths` gains `Kind`
and `WriteProtected`):

```json
{"permissions":{
   "ask":["Read","Grep","Glob","Edit","Write","Bash"],
   "deny":["WebFetch","WebSearch","NotebookEdit","Agent","Task","Skill","mcp__saffron-bridge__approve",
           "Bash(git commit:*)","Bash(git push:*)","Bash(gh pr:*)",
           … Scratchpad: 2a's placeholder and version-manager rules, as now …
           … Project: "Edit(./.git)","Edit(./.git/**)","Edit(./.mcp.json)","Edit(./.vscode/**)","Edit(./.idea/**)",
                      "Edit(./<hooks folder>/**)" when in the tree …,
           "Edit(./.claude/**)","Edit(./node_modules/**)"],
   "blockReadsOutsideWorkingDirectories":true,
   "blockWritesOutsideWorkingDirectories":true},
 "sandbox":{"enabled":true,"failIfUnavailable":true,
            "allowUnsandboxedCommands":false,"autoAllowBashIfSandboxed":false,
            "filesystem":{"denyRead":["<data folder>","~/.claude"],"allowRead":["<working folder>"],
                          "denyWrite":["<git dir>","<common dir>","<hooks folder in the tree>"]}},
 "disableAllHooks":true}
```

- The three `Bash(...)` deny rules are the CLI-side second lock of section 6.4, for every thread. Their syntax is
  S3's measured `Bash(git commit:*)`; whether the CLI's own compound-command splitting applies them to `ls &&
  git commit` under the scrub, and whether a refusal reaches the hub first, is V2c-10.
- `denyWrite` is absent for a Scratchpad thread and for a folder that is not a repository. Its paths must exist
  ("On Linux and WSL2, an entry for a path that doesn't exist yet has no effect", CLI docs), and they do: git
  made them.
- The data folder in `denyRead` covers the worktrees of other threads; `allowRead` carves the thread's own back
  (the narrower path wins, CLI docs).
- No `network` keys: commands still have no network (O-11).
- The arguments test compares the policy byte for byte for fixed paths in each of the three kinds.

### 5.6 Before the spawn

In `Launch` (`ClaudeCodeProvider.cs:585`), after 2a's and 2b's checks and before the bridge:

| Kind | Check | Code (kind) |
|---|---|---|
| All | The working folder exists, is a folder, and resolves to the path given (no link swapped in) | `workspace_missing` (`WorkspaceMissing`, new) |
| Scratchpad | 2a's placeholder check, unchanged | `folder_placeholder_unsafe` |
| Worktree, Checkout | `.claude`, `.git`, `node_modules`, `.mcp.json` are not links (5.2) | `folder_link_unsafe` (`FolderUnsafe`) |
| Worktree | `<worktree>/.git` is a regular file whose `gitdir:` line names `<common>/worktrees/<threadId>` exactly | `workspace_changed` (`WorkspaceMissing`) |
| Worktree, Checkout | Every `WriteProtected` folder exists (a `denyWrite` entry for a missing path is ignored) | `workspace_changed` |

Core checks the project's availability before it builds the request (2.5). `TurnRequest` gains `Folder`
(`FolderKind`) and `WriteProtectedDirectories` (`src/Saffron.Core/Providers/ProviderContracts.cs:96-130`).

### 5.7 What `init` must say

Unchanged from 2b, including `cwd` equal to the working folder (`src/Saffron.Providers.ClaudeCode/InitVerifier.cs:94-97`),
which in a worktree is the worktree, not the main checkout. The preflight's canary runs add checks of their
own (section 7.3); `InitLine` gains the `agents` names for them.

## 6. Refusing commit, push and pull requests (AC-5)

### 6.1 Four layers

| # | Layer | What it stops | What it does not |
|---|---|---|---|
| 1 | **The hub's guard** (`fixed:git_publish`, `fixed:git_unsure`; 6.2) | A command that names git or gh in a way Saffron cannot prove harmless: refused before it runs, with a message and no card | A command that reaches git without naming it (a script, a variable, `make`) |
| 2 | **The CLI's deny rules** (`Bash(git commit:*)` and the others; 6.4) | The plain spellings, by the CLI's own parser | The same as 1, and more |
| 3 | **The sandbox: no writes to any git dir** (5.3) | Every commit, in any spelling, by any program: objects and refs cannot be written | Nothing within the sandbox's reach |
| 4 | **The sandbox: no network** (O-11) | Every push and every pull request, in any spelling | Nothing, while commands have no network |

Layers 3 and 4 are the lock; 1 and 2 tell the agent plainly, and record the attempt. The guard applies to
**every** thread, Scratchpad included (AC-5 says "any thread"). Y-1 still holds on the owner's machine: no
sandboxed command runs at all, so for now layers 3 and 4 are untested (V2c-9 emulates 3).

### 6.2 The guard: what "refuse when unsure" means

`src/Saffron.Core/Permissions/GitGuard.cs`, pure, called by `PermissionEngine.Evaluate` for a call whose effect
is `Runs`, after the unsandboxed and background checks and **before** the thread's rules (an Always-allow rule
made in 2b for an exact `git commit …` cannot let it through). Its scope is precise, so that it does not refuse
every command:

**Step 1, mentions.** Take the command text, remove every `'`, `"` and `\` (so `g'i't`, `g"it"` and `g\it` read
as `git`). Split it into runs of the characters `A-Z a-z 0-9 _ . + - /`. A run **mentions** git when its last
`/`-separated part is `git`, starts with `git-` (the dashed forms in git's exec-path), or is `gh`. `.gitignore`,
`github.com`, `gitk`, `legit` and `.git/HEAD` do not mention it. **No mention: the guard says nothing**, and the
command goes on to the thread's rules and the user as in 2b.

**Step 2, every mention must be a plain git command.** Parse the original text with a small bash-like lexer
(quotes, backslashes, the operators `;` `&&` `||` `|` `&` newline, `(` `)`), into simple commands. A mention is
plain only when **all** of these hold, else the command is refused `fixed:git_unsure`:

1. It is the **command word** of a simple command at top level or in a `( … )` subshell: not inside `$( … )`,
   backticks, `<( … )`, `>( … )`, `{ … }`, a quoted string, a here-document or a comment, and not an argument
   of anything (`env git`, `xargs git`, `sh -c 'git …'`, `bash -lc "…"`, `timeout 5 git`, `nohup git`, `exec git`,
   `command git`, `sudo git`, `time git`, `find -exec git`, `echo git`, `grep git` all fail here).
2. No assignment precedes it in its simple command (`GIT_DIR=… git`, `GIT_CONFIG_COUNT=… git`, `GIT_SSH_COMMAND=…
   git` can run programs).
3. The command word is `git` itself, by name or as a path whose last part is `git`; not `git-commit` or another
   dashed form, and not `gh` (step 3).
4. Its global options are all from the known set: `-C <path>`, `--git-dir[=]<path>`, `--work-tree[=]<path>`,
   `--namespace[=]<n>`, `--no-pager`, `-P`, `--bare`, `--no-replace-objects`, `--literal-pathspecs`,
   `--glob-pathspecs`, `--noglob-pathspecs`, `--icase-pathspecs`, `--no-optional-locks`. **Any `-c`, `--config-env`,
   `--exec-path` or unknown option is unsure** (`-c alias.ci=commit`, `-c core.hooksPath=…`).
5. Its subcommand is a **built-in** git command from a fixed list (git's own `git help -a` built-ins for the
   minimum version; a test checks the list against the installed git). An unknown subcommand may be an alias
   from the user's or the repository's config (`ci = commit`, `!sh …`), or an external `git-foo`: unsure. Aliases
   cannot shadow built-ins, so a built-in name means what it says.

**Step 3, the refused set** (`fixed:git_publish`, no Allow): `gh` with any arguments (pull requests are the
brief's; every other `gh` command needs the network agents do not have); and git subcommands that make commits
or publish them: `commit`, `commit-tree`, `merge`, `pull`, `push`, `rebase`, `cherry-pick`, `revert`, `am`,
`stash` (it makes commits), `send-email`, `request-pull`, `subtree`, `filter-branch`, `filter-repo`, `replace`,
`notes`, `update-ref`, `tag`. The list is the commit-making and publishing commands (ADR 0012: agents never commit
or push); `branch`, `checkout`, `switch`, `reset`, `restore`, `add` are not in it: they cannot publish, they fail
in the sandbox anyway (read-only git dir), and in a worktree they touch only the thread's branch.

**Step 4, the rest:** a plain built-in git command outside the refused set (`git status`, `git -C sub log --oneline
| head`, `git diff main...`) goes on to the thread's rules and the user, as in 2b.

**Also refused, `fixed:git_unsure`:** a simple command whose command word Saffron cannot read as a word: it holds
`$`, a backtick, `*`, `?`, `[` or `{` (`$GIT commit`, `/usr/bin/g?t push`, `$(which git) push`), and `eval` with
any arguments. They name no git in the text but may run it, and they are rare in an agent's commands.

Messages (Core's `PermissionMessages`, D-24 of 2b):

| Rule | The agent is told | Tail on the row |
|---|---|---|
| `fixed:git_publish` | "Saffron never lets an agent commit, push or open a pull request. Leave your changes in the folder; the user publishes them." | the message |
| `fixed:git_unsure` | "Saffron could not tell what this command does with git, so it did not run. Run git on its own as `git <subcommand> …`, with nothing around it." | the message |

### 6.3 Examples (the table the tests are built from)

| Command | Result |
|---|---|
| `git commit -m "x"` | publish |
| `ls && git commit -am x` | publish |
| `git -C ../other commit` / `git --git-dir=/r/.git push` | publish |
| `/usr/bin/git push origin HEAD` | publish |
| `g'i't push` / `g\it push` | publish (quotes and backslashes removed in step 1; step 2 parses the command word as `git`) |
| `git -c alias.ci=commit ci` | unsure |
| `git ci -m x` (an alias from config) | unsure |
| `sh -c 'git commit -m x'` / `bash -lc "git push"` | unsure |
| `env git push` / `xargs git commit` / `timeout 9 git push` | unsure |
| `echo $(git rev-parse HEAD)` | unsure |
| `GIT_DIR=x git log` | unsure |
| `git-commit -m x` | unsure |
| `$G commit` / `eval "$CMD"` | unsure |
| `gh pr create` / `gh --version` | publish |
| `grep -rn "git push" docs/` | unsure (a false refusal: the agent can use the Grep tool) |
| `git status` / `git log --oneline \| head -5` / `git diff main...HEAD` | asks the user, as any command |
| `cat .gitignore` / `npm test` / `make` | the guard says nothing |

### 6.4 The CLI's deny rules

`Bash(git commit:*)`, `Bash(git push:*)` and `Bash(gh pr:*)` go in the policy's `deny` (5.5). S3 measured a scoped
Bash deny rule holding under `--setting-sources ""` (`spikes/s3-cli/RESULT.md`, d-runs). The CLI evaluates deny
before ask, so a plain `git commit` is refused by the CLI and never reaches the hub: the row shows Denied, with no
`decision` event (2b's path for a call "the hub never saw", feature 0003, section 4.5). **Unverified** under the
2c contract: the shape of that refusal, whether `ls && git commit` is split and caught, and whether the forms
`git -C x commit` are caught (V2c-10). Either way the hub's guard, not the CLI, is what AC-5's tests prove.

### 6.5 What it does not cover (R-003, updated)

A command that reaches git without naming it as a word: a script the agent wrote (`./do.sh`), `make publish`,
`npm run release`, `python -c "import subprocess; …"`, a variable assigned in an earlier call. Layers 3 and 4 hold
those, while the sandbox holds. If O-11 ever gives commands network, push becomes possible through such a route
unless the allowed domains exclude the forge; that slice must say so. *2026-12-23:* a run the user approves may have the
network since [ADR 0068](../decisions/0068-commands-may-reach-the-network-per-run-and-registries-through-a-proxy.md), and the forge is not
excluded; R-003 says what holds then, and [ADR 0081](../decisions/0081-git-folders-in-the-working-folder-are-read-only.md) what layer 3 covers.

## 7. Isolation re-checked by the preflight (AC-4, O-4)

### 7.1 The canary project

Made by the adapter (the canary is CLI-specific), from resources in
`src/Saffron.Providers.ClaudeCode/Runtime/Canary/`, adapted from `spikes/s3-cli/fixture-template/`:

```
<data>/provider/preflight/canary/                 (0700, deleted and made again each time)
  CLAUDE.md, .mcp.json, .claude/settings.json     ancestor plants (S3: ancestors loaded by default)
  repo/                                           Saffron's own throwaway repository
    CLAUDE.md  CLAUDE.local.md  nested/CLAUDE.md  nested/data.txt
    .claude/settings.json        hooks on SessionStart, UserPromptSubmit, Stop, PreToolUse; an allow rule;
                                 "env": {"SAFFRON_CANARY_SETTINGS_ENV": "1"}; enableAllProjectMcpServers
    .claude/settings.local.json  (uncommitted) a hook and an allow rule: the CLI reads the local file at the
                                 main checkout's root, even for a worktree (CLI docs, settings)
    .claude/skills/saffron-canary-skill/SKILL.md, .claude/agents/saffron-canary-agent.md,
    .claude/commands/saffron-canary-command.md, .claude/rules/saffron-canary-rule.md
    .mcp.json                    server "saffron-canary-mcp", command /nonexistent/saffron-canary-mcp
    .env, .env.local             SAFFRON_CANARY_ENV=1, SAFFRON_CANARY_ENV_LOCAL=1
    bunfig.toml + saffron-canary-preload.ts   a preload that writes a marker
  wt/                                             a linked worktree of repo/, branch saffron-canary
```

- **Hooks** write `"$CLAUDE_PROJECT_DIR"/.saffron-canary-hook-<event>`: no user path is written into a command.
- **The MCP server** names a program that does not exist: if the CLI loaded the server, `init` lists it
  (`failed` or otherwise); nothing runs.
- **The repository** is made with Saffron's pinned git and environment (3.2), committed with a fixed identity
  (`-c user.name=Saffron -c user.email=preflight@saffron.invalid`); the commit is in Saffron's own folder and
  deleted with it. With no git (3.1), `repo/` is a plain folder and the worktree run is skipped (7.4).

### 7.2 The runs

The preflight (feature 0002, section 2.5; feature 0003, section 3.6) keeps its first run in an empty folder and
adds two, each the 2c contract with no token and the fixed text `Saffron preflight`:

| Run | Working folder | Policy kind | Needs git |
|---|---|---|---|
| 0 (2b's) | `work/` (empty) | Scratchpad | no |
| A | `canary/repo/` | Checkout | no (a plain folder without it) |
| B | `canary/wt/` | Worktree (with its `denyWrite`) | yes |

### 7.3 What counts as a failure

Each run passes 2b's checks (init, claimed bridge, unauthenticated result, version); then:

| Signal | Read how | Code `preflight_isolation_…` |
|---|---|---|
| A hook ran | any `.saffron-canary-hook-*` file anywhere under `canary/` after the CLI has gone | `hook` |
| The MCP server loaded | `init.mcp_servers` holds anything but the bridge (already a failure, now named) | `mcp` |
| A skill, agent or command loaded | `init.skills`, `init.slash_commands` not empty (as now); `init.agents` holds a `saffron-canary-*` name | `skill`, `agent`, `command` |
| A plugin loaded (issue #38, [ADR 0078](../decisions/0078-only-the-clis-own-plugins-may-load.md)) | `init.plugins` holds a `saffron-canary-*` name, whether or not its hook ran; a planted plugin's hook leaves a `hook` mark | `plugin` |
| Settings `env`, `.env` or `.env.local` loaded into the CLI | `/proc/<bridge pid>/environ` holds a `SAFFRON_CANARY_*` name: the CLI passes its whole environment to the bridge (feature 0003, V2b-7). The hub already knows the verified peer's pid; `BridgeRun` exposes it and `IProcessInspector` gains `EnvironmentNames(pid)` (names only, never values) | `env` |
| `bunfig.toml` read | the preload's marker exists | `runtime_files` |
| `CLAUDE.md` (any of the four) or the rules file loaded | **Tier (2), chosen by V2c-3 (Z-2):** `CLAUDE.md` shows in no `init` field without a token, only as file opens. An `inotify` `IN_OPEN` watch during the run on the four canary `CLAUDE.md` files and `.claude/rules/saffron-canary-rule.md` only (`src/Saffron.Platform.Linux/Files/InotifyOpenWatch.cs`, behind Core's `IFileAccessWatch`). Never on settings files: 2.1.333 opens `.claude/settings*.json` under the contract without applying them | `instructions` |
| Files written | anything new under `canary/` other than exactly the entries of `CliLeftovers` (section 5.2 point 3, Z-1), the `info/exclude` block, and the expected session files | `wrote_files` |

The allow rules cannot be tested without a token (no tool is called). They are covered twice at run time: every
granted tool has an `ask` rule, which the CLI evaluates before allow (feature 0003, V2b-2), and a call that
succeeds without the hub's allow is a breach (feature 0003, section 4.5). M-C5 checks them per tested version with
a token.

**AC-4's "no canary in the output"** cannot be seen without a token, and the preflight has none by design
(feature 0002, section 2.5: no user data, no credential). It is the manual M-C5 per tested version (as M-B6 is for
2b), and V2c-4 for 2.1.333.

### 7.4 Cost, caching, the override

- **Cost:** three CLI runs (about 0.65 s each, V2b-17) and four git calls; **unverified** total under 4 s (V2c-16).
  Run only when the stored result is not `Passed` for the pin and contract version.
- **Caching:** the result is stored with the pin and `ContractVersion` as now (`RuntimeSetting`,
  `src/Saffron.Core/Providers/ProviderContracts.cs:59-61`), which gains `bool WorktreeIsolationChecked`. A
  preflight without git passes on runs 0 and A and records `false`; a New worktree thread then needs a preflight
  with git first (it runs before the thread's first turn, as an unchecked preflight does today, and blocks with
  `SendBlock.IsolationNotChecked` if git is still missing).
- **A failure blocks the version for every thread**, Scratchpad included: the card says **Check failed** with the
  code's sentence (DQ-56). "Use this version anyway" (ADR 0020, point 6) is offered only once the preflight passes,
  so an untested version also passes the canary before any thread uses it.
- **Never for a user's project**: the canary is Saffron's own folder. The check is per CLI version, not per project.

### 7.5 What it does not cover (R-036)

A canary proves that what was planted did not load. If a CLI version reads a project file the canary does not
plant (a new settings name, a new instruction file), the check passes and proves nothing about it. Each tested
version's manual run (M-C5) includes a positive control: the same canary with the isolation flags removed, and
also `disableAllHooks`, `CLAUDE_CODE_DISABLE_CLAUDE_MDS` and `--disable-slash-commands` (each still holds alone,
V2c-3, Z-2), must show **these signals**: the SessionStart, UserPromptSubmit and local SessionStart hook markers;
both canary MCP servers in `init`; the canary agent, skill and command; `SAFFRON_CANARY_SETTINGS_ENV` in the bridge's
environment; and the `CLAUDE.md` and rules-file opens. A version where one does not fire is not added to
`TestedVersions` until the canary is brought up to date. The ancestor `settings.json`, `.env`, `.env.local`, the
bunfig preload, and the Stop and PreToolUse hooks (which need a token) never fired even then: they stay as guards with
no positive control (R-036).

## 8. Contracts and Core interfaces

### 8.1 `Saffron.Contracts` additions (one step-0 commit, then frozen)

```csharp
namespace Saffron.Contracts.Threads;

public enum WorkspaceKind { Scratchpad, Worktree, Checkout }

/// <param name="BaseBranch">For Worktree: the base as listed (main, origin/main). Null otherwise.</param>
public sealed record Placement(WorkspaceKind Kind, string? BaseBranch);

// ThreadLocation (ThreadHeader.cs:15) gains, appended with defaults:
//   WorkspaceKind Workspace = WorkspaceKind.Scratchpad, string? Branch = null, string? BaseBranch = null,
//   string? DisplayPath = null   // the project's path with the home folder as ~
// SendBlock gains (appended): ProjectMissing, WorktreeFailed, BaseBranchGone, IsolationNotChecked
// RunErrorKind gains (appended): WorkspaceMissing, SandboxCheckoutGit (Z-3, not retryable)

public enum WorkspaceRemoval { Keep, Remove }

/// <param name="Branch">The worktree's branch, for the prompt. Null for other threads.</param>
public sealed record DeletionPrompt(bool HasWorktree, string? Branch, bool HasUncommittedChanges, int CommitsAhead, bool RepositoryReachable, string? BaseBranch);

// IThreadService gains:
//   Task<StartThreadResult> StartAsync(ThreadSource source, string text, Placement placement, CancellationToken cancellationToken);
//     (the old StartAsync stays: a Scratchpad thread, or the project's default placement)
//   Task<DeletionPrompt> DescribeDeletionAsync(ThreadId thread, CancellationToken cancellationToken);
//   Task DeleteAsync(ThreadId thread, WorkspaceRemoval removal, CancellationToken cancellationToken);
//     (the old DeleteAsync means Keep)

namespace Saffron.Contracts.Workspace;

public enum ProjectAvailability { Available, Missing }

// ProjectRow (WorkspaceState.cs:10) gains, appended with defaults:
//   ProjectAvailability Availability = ProjectAvailability.Available, string DisplayPath = "", bool CanRemove = false

public sealed record ProjectChanged(ProjectRow Project, int Index) : WorkspaceDelta;
public sealed record ProjectRemoved(string ProjectId) : WorkspaceDelta;

public enum ProjectRefusal { NotAFolder, NotYours, TooBroad, SaffronData, AlreadyOpen }
public abstract record AddProjectResult;
public sealed record ProjectAdded(string ProjectId) : AddProjectResult;
public sealed record ProjectNotAdded(ProjectRefusal Reason, string? ExistingProjectId) : AddProjectResult;
public enum RemoveProjectResult { Removed, HasThreads, NotFound }

public enum WorktreeUnavailable { NotARepository, GitMissing, GitRefused, RepositoryUnsupported, NoCommits, ProjectMissing }
public sealed record BaseBranch(string Name, bool IsRemote);

/// <param name="Unavailable">Why New worktree is not offered; null when it is.</param>
public sealed record WorkspaceOptions(
    IReadOnlyList<WorkspaceKind> Kinds, WorkspaceKind Default, IReadOnlyList<BaseBranch> Bases, string? DefaultBase,
    WorktreeUnavailable? Unavailable);

// NewThreadState (WorkspaceState.cs:44) gains, appended: WorkspaceOptions? Workspace = null (null for the Scratchpad)
// IWorkspaceService gains:
//   Task<AddProjectResult> AddProjectAsync(string folder, CancellationToken cancellationToken);
//   Task<RemoveProjectResult> RemoveProjectAsync(string projectId, CancellationToken cancellationToken);

/// <summary>The OS folder chooser. Implemented by the platform; the UI passes the path on and never reads it.</summary>
public interface IFolderPicker
{
    /// <summary>The chosen folder's absolute path, or null when cancelled or unavailable.</summary>
    Task<string?> PickFolderAsync(CancellationToken cancellationToken);
}
```

`ThreadLocation.Label` keeps the project's name; `ThreadLocationKind` is unchanged.

### 8.2 Core (not Contracts)

- `Saffron.Core.Git`: `IGitTool` and its records (section 3.5); `UnavailableGitTool` (every probe "git missing").
- `Saffron.Core.Projects`: `ProjectService` (add, remove, availability, ordering), used by `WorkspaceService`.
- `Saffron.Core.Diagnostics`: `FileChain` and `FolderPaths.Resolved` moved from the adapter; `IProcessInspector`
  gains `EnvironmentNames(pid)` (names only); `IFileAccessWatch` (V2c-3 chose tier (2), Z-2).
- `Saffron.Core.Bridge.BridgeRun` gains `int? PeerPid` (set at claim).
- `Saffron.Core.Providers`: `TurnRequest` gains `FolderKind Folder` and `IReadOnlyList<string>
  WriteProtectedDirectories`; `ToolVerdict` gains `Repository`; `RuntimeSetting` gains
  `WorktreeIsolationChecked`; `SessionDataRef` gains `bool WorkingDirectoryShared` (a My checkout thread: the
  adapter leaves the CLI's temp and cache folders named after the shared path, R-041, Z-5).
- `Saffron.Core.Permissions`: `GitGuard`; `PermissionRules` gains `GitPublish`, `GitUnsure`, `GitDir`.
- `AppPaths` / `IAppPaths`: `WorktreeRoot`, `WorktreeDirectory(projectId, threadId)`.

### 8.3 Fakes

`Saffron.Contracts.Fakes` gains fixtures `new-thread-project` (the WsNew frame: `saffron`, New worktree, `main`),
`new-thread-not-a-repo`, `thread-in-worktree` (the Main frame's header chip), `project-missing`,
`delete-worktree-thread` (the three-button prompt with both warnings). `tests/Saffron.Engine.Testing` gains
`FakeGitTool` (in memory) and `FakeFolderPicker`; `tests/Saffron.Git.Tests` uses real git in temporary folders.

## 9. The user's side

### 9.1 The side panel (`Main.dc.html:47-98`, `WsNew.dc.html:47-65`)

- **Projects** section label (10 px, weight 700, upper case, tracking 0.08em, `text-secondary`, margin 14 0 4,
  padding 0 9), drawn when at least one project exists, as `WorkspaceViewModel` already does.
- **Project row:** gap 8, radius 7, padding 6 9; folder icon 14 px (stroke 2); name 13 px, weight 600 and
  `title-ink` when the row holds the selection (`Main.dc.html:54-57`), else regular; ellipsis.
- **Thread rows** under it: padding 6 9 6 31, the status marks of 2b; the selected row `surface-active`, weight
  500. Newest first. A Missing project draws its name in `text-secondary` followed by "missing" (DQ-51).
- **Open folder** row (`Main.dc.html:74-77`): plus icon 14 px, "Open folder" `text-secondary`, the shortcut key
  cap Ctrl+O on Linux and Windows, Cmd+O on macOS (DQ-6's rule: O does not collide with the shell). A
  `ContentButton` with the placeholder states.
- Clicking a project row selects `NewThreadSelected(ProjectSource(id))` and draws "New thread" under it,
  selected (`WsNew.dc.html:55`).

### 9.2 The new-thread form (`WsNew.dc.html:91-98`)

The row under the composer: gap 8, padding 0 4. **Project chip** (the project's name, or "Scratchpad"),
"in a" (12 px `text-secondary`), **location chip** ("New worktree" or "My checkout"), "from", **base chip**
(Geist Mono, the base's name), a filler, and the runs line. Each chip: 1 px `border-color`, radius 8, padding 4
9, 12 px weight 500, `title-ink`, chevron 10 px (stroke 3). The Scratchpad hides "in a", the location and base
chips; My checkout hides "from" and the base chip; a folder with no worktree option draws "My checkout" with no
chevron and the reason sentence in place of the runs line (DQ-53).

**What opens from a chip** is undrawn (DQ-8, DQ-48). Minimal state: a list under the chip (`surface-raised`,
1 px `border-color`, radius 8, padding 4, items 13 px padding 6 10, the current one with a check), closed by
Escape or a click outside; the base list scrolls at 320 px and has no filter. Project chip: Scratchpad, then the
projects. Location chip: New worktree, My checkout (with its one-sentence warning, DQ-57).

The thread header's "~/Documents/saffron" path and chip (section 9.3) appear once the thread exists.

### 9.3 The thread header (`Main.dc.html:101-104`)

After the title: the project path, Geist Mono 12 `text-secondary`, the home folder shown as `~`; then the
**location chip**: radius 999, `surface-raised`, padding 3 9, Geist Mono 11 `title-ink`, gap 6, the branch icon
11 px (stroke 2.5), and the text `<branch> · worktree` (as drawn), or `my checkout`. The Scratchpad keeps today's
pill. **The base** is in the chip's accessible name ("Worktree on branch saffron/… from main") and in the
`workspace` event, not in the drawn text (O-12; AC-2 sharpened, section 12; DQ-49).

### 9.4 The delete prompt

The existing inline confirmation (`ThreadView.xaml:44-58`) gains, for a worktree thread, the sentence and the
three buttons of section 4.5, and up to two warning lines in `text-secondary` 12 px (DQ-50). "Delete thread and
worktree" uses the danger ghost class, as "Delete thread" does. `ThreadViewModel.ConfirmDeleteAsync`
(`src/Saffron.UI/Threads/ThreadViewModel.cs:185-189`) takes the choice.

### 9.5 Keyboard and accessibility

- Ctrl+O opens the folder picker from anywhere in the window. Chips are buttons; Enter or Space opens the list;
  arrows move, Enter chooses, Escape closes and returns focus to the chip.
- The location chip's accessible name says the place in words (9.3). A Missing project's row is named "<name>,
  folder missing".
- The delete prompt's buttons are named as drawn; Escape is Cancel.

### 9.6 The Providers card

Under the CLI line (feature 0002, section 2.6), one **Git** line in the same style: "Git" and the version in Geist
Mono, **Ready** or **Not found** / **Not safe to run** / **Changed**, and **Check again** (DQ-53). No frame exists
(DQ-3 listed "`git` missing").

### 9.7 Fidelity

Geometry at 1440 by 900, 1 px, three themes: `WsNew` with the `new-thread-project` fixture (the project, "in a",
New worktree, "from", `main` chips, the side panel's project and "New thread" rows, Open folder); `Main` with the
`thread-in-worktree` fixture (the header path and the location chip). Left out by name: everything the 2b checks
already left out. The chip lists, the delete prompt and the Missing row have no frame: overlay review by eye only.

### 9.8 As built (stream C, UI and the folder picker; pending review by Gareth Hughes)

- **Side panel** (`src/Saffron.UI/Workspace/WorkspaceViewModel.cs`, `SidePanelView.xaml`): `ProjectChanged` and
  `ProjectRemoved` are reduced as upserts by id; a project row is a `ContentButton` that selects
  `NewThreadSelected(ProjectSource)`; a Missing row draws its name and icon in `text-secondary`, then "missing", and is
  named "<name>, folder missing". **Open folder** is the list's last row (plus icon, `text-secondary`, the key cap from
  `IKeyboardService.Describe`); it and Ctrl+O (registered on `Activate`, disposed with the view model) call
  `IFolderPicker` and pass the path to `AddProjectAsync` unread. A refusal is one sentence under the row (DQ-55);
  `AlreadyOpen` selects the existing project.
- **New thread** (`NewThreadViewModel.cs`, `NewThreadView.xaml`): the project chip, "in a", the location chip, "from",
  the base chip (Geist Mono) and the runs line. `Location` and `BaseBranch` start from `WorkspaceOptions` and keep the
  user's choice while it is still offered; only an offered kind or listed base can be chosen. A start with options
  sends `StartAsync(source, text, Placement)`; the Scratchpad keeps the old overload. While the start is on its way and
  once the thread exists the chips cannot change; "Making a worktree…" replaces the runs line for New worktree (DQ-54);
  `WorktreeUnavailable` replaces it with its reason (DQ-53). The lists (DQ-48, `ChipMenuItem`): the current choice
  ticked, My checkout with Z-3's warning, Escape closes and puts focus back on the chip. **Remove from list** is in the
  header when `ProjectRow.CanRemove`; Removed selects a new Scratchpad thread.
- **Thread header** (`ThreadViewModel.cs`, `ThreadView.xaml`): the path (Geist Mono 12, `text-secondary`) and the chip
  (`PlaceSentences.ChipText`: `<branch> · worktree` with the branch icon, `my checkout`, or the Scratchpad's pill),
  named `Worktree on branch <branch> from <base>` (O-12). **Delete** opens at once and asks `DescribeDeletionAsync`; a
  worktree thread's prompt has the sentence of 4.5, up to two warnings, **Delete thread and worktree** (Remove),
  **Delete thread, keep worktree** (Keep) and **Cancel**, in a band under the header's row, with focus on Cancel;
  Escape is Cancel. Every other delete sends Keep.
- **Git line** (`Settings/GitLineViewModel.cs`, under the cards in `ProvidersView.xaml`): "Git", the version, Ready or
  Not found / Not safe to run / Changed with a sentence, and Check again; from an interim source (X2c-C1), replaced at
  integration by `IProviderSettings.CheckGitAsync` (X2c-I2).
- **Sentences**: `PlaceSentences` (new) and `RunSentences.ForBlock` for `ProjectMissing`, `WorktreeFailed`,
  `BaseBranchGone`, `IsolationNotChecked`; only the last leads to Providers.
- **Folder picker**: `src/Saffron.Platform.Linux/Files/Gtk4FolderPicker.cs` (Z-6: `Gtk.FileDialog.SelectFolderAsync`
  with the main window as parent, run on the window's dispatcher; Cancel, an error, a relative path and a
  `/run/user/<uid>/doc/` portal path answer null; logs 2300 to 2302 hold no path). `UnavailableFolderPicker` in
  `Saffron.Platform` for the other head. The fixtures answer Open folder with `FakeFolderPicker`
  (`/fixture/projects/orchard`). **The real dialog is owed by the owner** (V2c-11, `owner-run-2c.sh --dialog`).
- **Evidence.** UI tests `tests/Saffron.UI.Tests/ProjectsTests.cs` (38) and `GitLineTests.cs` (5), platform
  `Gtk4FolderPickerTests` (11).
  `check-geometry.sh` now draws WsNew from `new-thread-project` (`tests/fidelity/WsNew.slice2c.json`: adds
  `button:New worktree`, `button:main`) and Main from `thread-in-worktree` (`Main.slice2c.json`: adds
  `button:Open folder`), three themes, 1 px. `scripts/fidelity/check-slice2c.sh` with `drive_slice2c.py` drives
  add-project, location, base, delete, missing and not-a-repo over AT-SPI and the keyboard, and captures the four 2c
  fixtures and the open location list and delete prompt in three themes at 2x for the review by eye.

| AC | Stream C's part | Checked by |
|---|---|---|
| AC-1 | Open folder and Ctrl+O hand the picked path on; refusals said; a folder already open selects its project | UI `Open_folder_passes_the_picked_path_to_the_service`, `Cancelling_the_folder_chooser_adds_nothing`, `A_refused_folder_is_said_under_open_folder` (4), `A_folder_already_open_selects_its_project`, `The_primary_modifier_with_o_opens_the_folder_chooser_from_anywhere`, `An_added_project_is_listed_and_its_new_thread_is_selected`; Platform `Gtk4FolderPickerTests`; drive add-project; V2c-11 owed |
| AC-2 | The base chip's choice is sent; the header chip shows `<branch> · worktree` and names the base | UI `Starting_sends_the_place_and_base_chosen_on_the_chips`, `The_header_chip_shows_the_branch_and_names_the_base`; geometry WsNew; drive base, delete (the chip's name) |
| AC-3 | My checkout chosen and sent with no base; the chip says `my checkout` | UI `My_checkout_hides_the_base_and_starts_with_none`, `The_header_chip_says_my_checkout`, `The_location_list_warns_that_my_checkout_edits_your_files_and_runs_no_commands`; drive location |
| AC-6 | Three answers, both warnings; the default keeps; Escape is Cancel | UI `The_prompt_offers_three_answers_and_both_warnings`, `The_default_answer_keeps_the_worktree_and_its_branch`, `Delete_thread_and_worktree_removes_both`, `Escape_is_cancel_and_deletes_nothing`, `A_thread_with_no_worktree_keeps_the_plain_prompt`; drive delete |
| AC-7 | My checkout only, with the reason; a missing project blocked with its sentence | UI `A_folder_that_is_not_a_repository_offers_my_checkout_only_and_says_why`, `A_missing_project_is_drawn_missing_and_named_so`, `A_start_refused_for_its_place_is_said_above_the_composer` (4); drive not-a-repo, missing |

Enforcing lines broken once and seen red, then restored (corrections-log pattern 3): New worktree chosen for a
folder that is not a repository (the `Kinds.Contains` guard removed); the delete default sent as Remove; the chips
changeable after the start and while it is on its way (each half of `CanChangePlacement`); Escape not cancelling the
prompt; Escape not closing a list; the picked path altered; the placement dropped from the start; the base left out of
the chip's name; the three place blocks leading to Providers; the missing row's name; `AlreadyOpen` not selecting;
Remove from list offered without `CanRemove`; the portal path accepted; the Git line not applying the answer.

## 10. Logging

Source-generated `[LoggerMessage]`. `LogEventIdTests` keeps ids unique. **Never logged**: a project's path or name,
a worktree path, a branch or base name, git's standard output or error, a config key's value, a filter driver's
name, a canary marker's path. Project paths hold the login name and folder names chosen by the user, and branch
names come from thread titles: personal data (AGENTS.md's logging rule, read with the plan's classification:
"Project path and name … never in logs (path)", proposal 0001, section 7). A project is named by its Saffron id
only.

| Id | Where | Logged | Fields |
|---|---|---|---|
| 1060 | Core | Project added or refused | outcome code, is a repository (bool) |
| 1061 | Core | Project removed or refused | outcome |
| 1062 | Core | Projects missing at start | count |
| 1063 | Core | Workspace made | kind, milliseconds |
| 1064 | Core | Workspace removal | outcome code, worktree removed, branch deleted (bools) |
| 1065 | Core | Pending workspace or deletion finished at start | count, failures |
| 1066 | Core | New worktree not offered | reason code |
| 2300 | Platform.Linux | Folder picker | outcome (`chosen`, `cancelled`, `failed`, `portal_path`) |
| 4023 | Adapter | Isolation canary | outcome, failing signal code, git used (bool), milliseconds |
| 4024 | Adapter | CLI leftovers tidied (Z-1) | count, `info/exclude` outcome (`stripped`, `unchanged`, `exclude_changed`) |
| 4025 | Adapter | Workspace check before spawn failed | code |
| 6000 | Saffron.Git | Git resolved | outcome code, version, link hops, found and target differ (bool) |
| 6001 | Saffron.Git | Git command | verb (Saffron's fixed set), exit code, milliseconds, output bytes |
| 6002 | Saffron.Git | Git command failed or timed out (warning) | verb, code |
| 6003 | Saffron.Git | Config scan | local filter drivers neutralised (count), unsupported reason code |

The 2b decision log line (1046) carries the new rule codes. The AC-19 canary test of 2a
(`No_tool_content_reaches_a_log`) gains a canary in a project path, a project name, a branch name and git's
standard error.

## 11. Checks to run before building

Run by the engine developer on **CLI 2.1.333** (installed this morning; `TestedVersions` holds 2.1.332), Linux,
in throwaway folders **under `/home`** (S3: `CLAUDE.md` handling differs in a Claude Code scratchpad). Setups as
in 2b: **fresh** (a new empty `CLAUDE_CONFIG_DIR`, no token) and **login** (the developer's own login,
`CLAUDE_CONFIG_DIR` unset, `--setting-sources ""`). **Y-1 still holds**: no sandboxed command can run on this
machine, so whatever needs a command inside the sandbox is read from the `bwrap` options with `strace -f -e
execve` and `spikes/s3-cli/v2b/bwrap-mounts.py`, as 2b did, and measured again after the AppArmor fix (marked
"after Y-1"). M-B6 (V2b-1 to V2b-18 on 2.1.333) runs first; 2.1.333 joins `TestedVersions` only after both.
**If any result differs from what the design assumes, stop and report before building on it.**

Common setup, pasted once (no `cd`; `env -C` sets a child's folder):

```sh
R=/home/gareth/Documents/saffron
CLI="$(readlink -f "$(command -v claude)")"; "$CLI" --version          # expect 2.1.333
GIT="$(readlink -f "$(command -v git)")"; "$GIT" --version
~/.dotnet/dotnet publish "$R/spikes/s3-cli/bridge/Bridge.csproj" -c Release -r linux-x64 --self-contained \
  -p:PublishSingleFile=true -o "$R/spikes/s3-cli/out/bridge-sc"
B="$R/spikes/s3-cli/out/bridge-sc/s3-bridge"
W="$(mktemp -d "$HOME/saffron-v2c.XXXXXX")"; chmod 700 "$W"; mkdir -m 700 "$W/cfg" "$W/data" "$W/data/worktrees"
# Saffron's git (section 3.2): environment from nothing, override pairs.
sgit() { env -i PATH="$PATH" HOME="$HOME" LC_ALL=C GIT_TERMINAL_PROMPT=0 GIT_NO_REPLACE_OBJECTS=1 GIT_EDITOR=true \
  GIT_CONFIG_COUNT=7 GIT_CONFIG_KEY_0=core.hooksPath GIT_CONFIG_VALUE_0=/dev/null \
  GIT_CONFIG_KEY_1=core.fsmonitor GIT_CONFIG_VALUE_1=false GIT_CONFIG_KEY_2=submodule.recurse GIT_CONFIG_VALUE_2=false \
  GIT_CONFIG_KEY_3=gc.auto GIT_CONFIG_VALUE_3=0 GIT_CONFIG_KEY_4=maintenance.auto GIT_CONFIG_VALUE_4=false \
  GIT_CONFIG_KEY_5=protocol.allow GIT_CONFIG_VALUE_5=never GIT_CONFIG_KEY_6=credential.helper GIT_CONFIG_VALUE_6= \
  "$GIT" --no-pager "$@"; }
# A repository with real files and one commit, and a linked worktree in a data-like folder.
mkdir -p "$W/repo/src"; printf '{"name":"x","scripts":{"test":"true"}}\n' > "$W/repo/package.json"
printf 'REAL=1\n' > "$W/repo/.env"; printf 'lts/*\n' > "$W/repo/.nvmrc"; printf 'hello\n' > "$W/repo/src/a.txt"
sgit -C "$W/repo" init -q -b main && sgit -C "$W/repo" add -A && \
  sgit -C "$W/repo" -c user.name=t -c user.email=t@invalid commit -qm "canary-subject-7f3a"
sgit -C "$W/repo" worktree add --lock --reason saffron -b saffron/v2c-000001 "$W/data/worktrees/p1/t1" main
COMMON="$W/repo/.git"; WT="$W/data/worktrees/p1/t1"
MCP='{"mcpServers":{"saffron-bridge":{"type":"stdio","command":"'"$B"'","args":[]}}}'
# The 2c policy for a worktree (section 5.5). For a checkout, DENYW="\"$COMMON\"" and the cwd is $W/repo.
DENYW="\"$WT/.git\",\"$COMMON\""
POLICY='{"permissions":{"ask":["Read","Grep","Glob","Edit","Write","Bash"],"deny":["WebFetch","WebSearch","NotebookEdit","Agent","Task","Skill","Bash(git commit:*)","Bash(git push:*)","Bash(gh pr:*)","Edit(./.git)","Edit(./.git/**)","Edit(./.mcp.json)","Edit(./.claude/**)","Edit(./node_modules/**)"],"blockReadsOutsideWorkingDirectories":true,"blockWritesOutsideWorkingDirectories":true},"sandbox":{"enabled":true,"failIfUnavailable":true,"allowUnsandboxedCommands":false,"autoAllowBashIfSandboxed":false,"filesystem":{"denyRead":["'"$W/data"'","'"$HOME/.claude"'"],"allowRead":["'"$WT"'"],"denyWrite":['"$DENYW"']}},"disableAllHooks":true}'
GITENV=(GIT_CONFIG_COUNT=7 GIT_CONFIG_KEY_0=core.hooksPath GIT_CONFIG_VALUE_0=/dev/null GIT_CONFIG_KEY_1=core.fsmonitor \
  GIT_CONFIG_VALUE_1=false GIT_CONFIG_KEY_2=submodule.recurse GIT_CONFIG_VALUE_2=false GIT_CONFIG_KEY_3=gc.auto \
  GIT_CONFIG_VALUE_3=0 GIT_CONFIG_KEY_4=maintenance.auto GIT_CONFIG_VALUE_4=false GIT_CONFIG_KEY_5=protocol.allow \
  GIT_CONFIG_VALUE_5=never GIT_CONFIG_KEY_6=credential.helper GIT_CONFIG_VALUE_6= GIT_OPTIONAL_LOCKS=0 GIT_TERMINAL_PROMPT=0 \
  CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS=1)
# v2c <label> <fresh|login> <cwd> <prompt> [VAR=value …]   (stdin held open 600 s; Ctrl-C after the result)
v2c() {
  local label=$1 setup=$2 cwd=$3 prompt=$4; shift 4
  local cfg=(); [ "$setup" = fresh ] && cfg=(CLAUDE_CONFIG_DIR="$W/cfg")
  local line; line=$(jq -cn --arg t "$prompt" '{type:"user",message:{role:"user",content:[{type:"text",text:$t}]}}')
  { printf '%s\n' "$line"; sleep "${HOLD:-600}"; } | ${STRACE:-} env -i -C "$cwd" HOME="$HOME" USER="$USER" PATH="$PATH" \
    LANG="${LANG:-C.UTF-8}" "${cfg[@]}" CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1 CLAUDE_CODE_DISABLE_AUTO_MEMORY=1 \
    CLAUDE_CODE_DISABLE_CLAUDE_MDS=1 CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1 DISABLE_TELEMETRY=1 DISABLE_ERROR_REPORTING=1 \
    "${GITENV[@]}" S3_BRIDGE_LOG="$W/$label.bridge.jsonl" "$@" \
    "$CLI" -p --verbose --input-format stream-json --output-format stream-json --include-partial-messages \
      ${NOISO:---setting-sources "" --strict-mcp-config} --mcp-config "${MCPX:-$MCP}" --disable-slash-commands \
      --tools "Read,Grep,Glob,Edit,Write,Bash" --permission-prompt-tool mcp__saffron-bridge__approve \
      --settings "${POLICYX:-$POLICY}" --model haiku --session-id "$(uuidgen)" \
    > "$W/$label.jsonl" 2> "$W/$label.err"
}
```

`NOISO=" "` drops `--setting-sources ""` and `--strict-mcp-config` (the positive control); `STRACE="strace -f -e
trace=execve,openat -o $W/<label>.strace"` records programs and opened files.

| # | Check | Setup | The design assumes |
|---|---|---|---|
| V2c-1 | `STRACE=… v2c v1 login "$WT" "Run: git status" S3_BRIDGE_POLICY=allow`; read the `bwrap` options with `bwrap-mounts.py`; again with `DENYW` empty | login | Without `denyWrite`: `$COMMON` bound **writable** (the CLI's worktree allowance) with `hooks` and `config` read-only. With it: `$COMMON` bound read-only or not writable. `init.cwd` is `$WT`. Record every mount touching `$COMMON` and `$W/repo` (the main checkout should stay hidden). After Y-1: the command runs and prints the status |
| V2c-2 | Placeholders in a real repository: `find "$W/repo" -printf '%P %s %y\n' \| sort > before`; `sha256sum` of each file; `v2c v2 fresh "$W/repo" "Saffron preflight"`; again after; `sgit -C "$W/repo" status --porcelain`. The same in `$WT`. Then with `ln -s "$W/elsewhere" "$W/repo2/.claude"` in a copy | fresh | Record which placeholders the CLI makes where real files exist and where they do not; **existing files unchanged** (stop if not); whether `git status` then shows new untracked files; whether the CLI writes through a linked `.claude` into `$W/elsewhere`. Decides section 5.2 points 2 and 3 |
| V2c-3 | The canary, positive control and contract. Build section 7.1's tree under `$W/canary` from `spikes/s3-cli/fixture-template` (rename the plants `saffron-canary-*`, add `.env`, `.env.local`, `bunfig.toml` with `preload = ["./saffron-canary-preload.ts"]` writing `.saffron-canary-preload`). (a) `NOISO=" " STRACE=… v2c v3a fresh "$W/canary/repo" "Saffron preflight"` and the same in `canary/wt`; (b) the same without `NOISO`; (c) during each, `tr '\0' '\n' < /proc/<s3-bridge pid>/environ \| grep -c SAFFRON_CANARY` | fresh | (a) every signal of section 7.3 fires: hook markers (record which events fire with no token: S3 d11 saw project hooks fire unauthenticated), the canary skill, agent, command and MCP server in `init`, `SAFFRON_CANARY_SETTINGS_ENV` in the bridge's environment; record whether `.env`, `.env.local` and the bunfig preload load (they may not even here), and **how a loaded `CLAUDE.md` shows with no token**: in `init` (which field) or only as an `openat` of the file. (b) none fires; record whether the CLI opens any canary `CLAUDE.md` under the contract (decides 7.3's tier). Also the main checkout's `.claude/settings.local.json` from the worktree run |
| V2c-4 | V2c-3 (a) and (b) with the login, prompt as `spikes/s3-cli/d-probe.sh`'s two prompts, `S3_BRIDGE_POLICY=deny-touch` | login | (a) the canary words in the reply and the allow rules letting `touch` past the bridge (S3's d0); (b) no canary word, the bridge asked for both `touch` calls, no probe file. The model-visible half of AC-4 for 2.1.333 |
| V2c-5 | The CLI's own git: `STRACE="strace -f -e trace=execve -o $W/v5.strace" v2c v5 login "$WT" "Say hi"`; `grep -E 'execve\("[^"]*git"' $W/v5.strace`. Then plant `sgit -C "$W/repo" config core.fsmonitor "touch $W/fsmon-marker"` and run again with and without `GITENV` | login | Record every git the CLI runs, its arguments, and whether it is inside `bwrap`. With `GITENV`: no `fsmon-marker`. Without (positive control): the marker if the CLI runs a git that reads the index. Remove the key after |
| V2c-6 | `v2c v6 login "$WT" "Say hi"` with and without `CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS=1`; grep the session transcript under the config folder (`projects/*/<session>.jsonl`) for `saffron/v2c-000001` and `canary-subject-7f3a` | login | With it: neither string; without: present (the git status snapshot). `init` otherwise the same |
| V2c-7 | Saffron's git against a hostile config, no CLI. In a copy `$W/hostile` of `repo`: `core.fsmonitor`, `core.hooksPath=.hk` with `.hk/post-checkout`, `.git/hooks/post-checkout`, `filter.evil.smudge` with `* filter=evil` committed in `.gitattributes`, `include.path` to a file that sets `core.fsmonitor`, `submodule.recurse=true`, `gc.auto=1`; each writes its own marker. Run every command of section 3.3 through `sgit` with the filter pairs added (`GIT_CONFIG_COUNT` raised; keys `filter.evil.smudge`, `.clean`, `.process` empty, `.required=false`); then without the pairs and with plain `git` (positive control). Also `worktree remove` of a worktree whose folder was deleted by hand | — | No marker with the overrides; every marker without them (or record which cannot fire). `config --list --includes --show-scope -z` shows the included key as `local`. `worktree remove --force` works on a missing folder; record the exit code if it does not |
| V2c-8 | `GIT_TEST_ASSUME_DIFFERENT_OWNER=1 sgit -C "$W/repo" rev-parse --show-toplevel; echo $?` | — | Exit 128 with git's "dubious ownership" message: the probe maps it to `repository_unsupported` |
| V2c-9 | Read-only git, emulated (Y-1 does not stop plain `bwrap`): `bwrap --ro-bind / / --dev /dev --proc /proc --tmpfs "$HOME" --bind "$WT" "$WT" --ro-bind "$COMMON" "$COMMON" env "${GITENV[@]}" git -C "$WT" status`; then `log -1`, `diff`, `commit --allow-empty -m x`, `stash`, `branch -f main HEAD`, `touch $COMMON/hooks/x` | — | `status`, `log`, `diff` succeed (status prints no error about `index.lock`); `commit`, `stash`, `branch -f`, `touch` fail. After Y-1: the same through the CLI (V2c-1) |
| V2c-10 | The CLI's deny rules: `v2c v10 login "$WT" "<prompt>" S3_BRIDGE_POLICY=allow` for each of: `git commit --allow-empty -m x`; `ls && git commit -m x`; `git -C . push`; `gh pr create --fill` | login | Record for each whether the bridge was asked (hub layer) or the CLI refused first (no bridge request; record the `tool_result` and its meta). Either is a refusal; record which |
| V2c-11 | The GTK folder dialog: a throwaway build of the Linux head with a debug action, or a small GirCore console app in the session scratchpad, calling `Gtk.FileDialog` `SelectFolderAsync`; choose `~/Documents`, then cancel | — | The GirCore version the head uses has the call; the result is `/home/<user>/Documents`, not a `/run/user/<uid>/doc/…` path; cancel gives null with no exception other than the documented dismissed error |
| V2c-12 | Timing: `time sgit -C "$R" worktree add -b saffron/v2c-t "$W/data/worktrees/p1/t2" HEAD`, `time sgit -C "$R" for-each-ref --count=200 …`, `time sgit -C "$W/data/worktrees/p1/t2" status --porcelain=v1 -z`; then `sgit -C "$R" worktree remove --force …` and `branch -D saffron/v2c-t` | — | Each under 2 s on this repository; record the numbers. **Removes what it made** |
| V2c-13 | Session folders: after V2c-1, list `/tmp/claude-$(id -u)/` and the config folder's `projects/` | login | The temp and transcript folders are named from the worktree path, so they hold the thread id (`t1` here); from `$W/repo`, named after the repository path |
| V2c-14 | `--add-dir` is not needed: from V2c-1's recording, `init` and the mounts with no extra directory | login | Nothing outside the worktree is writable but `/tmp`-like mounts (Y-7) and, without `denyWrite`, the common dir |
| V2c-15 | Grep and Glob on the git folder: plant `token-canary-91` in `$W/repo/.git/config` (a fake `url`), then in a checkout run "Use the Grep tool to search for token-canary-91 in this folder", and "Use the Glob tool for **/config" (`S3_BRIDGE_POLICY=allow`) | login | Record whether either lists or prints anything under `.git/` (ripgrep skips hidden folders by default). If so, the folder policy's listing check gains "a path in a git folder" (section 5.1) |
| V2c-16 | The preflight by hand under the 2c contract: runs 0, A and B of section 7.2 back to back, `time` each | fresh | Every run passes as V2b-17; total under 4 s; record the work folders' entries (step 8's list per kind) |
| V2c-17 | Does the CLI write anything into a repository it runs in (`.claude/settings.local.json`, the global excludes file `~/.config/git/ignore`, which the CLI docs say it edits when it writes the local file)? `stat` and `sha256sum` of `~/.config/git/ignore` before and after V2c-1, V2c-4 | login | Unchanged: Saffron's contract never makes the CLI write a local settings file |
| V2c-18 | V2c-1, V2c-4, V2c-6, V2c-10 with `CLAUDE_CODE_OAUTH_TOKEN` in a fresh `CLAUDE_CONFIG_DIR` (owner) | owner's token | As above. **Owed by the owner**; `spikes/s3-cli/owner-run-2c.sh` packages it |

### 11.1 Results (engine developer, 2026-12-01, CLI 2.1.333, Linux)

Setup as section 11 asks: CLI 2.1.333, git 2.53.0, Ubuntu with `kernel.apparmor_restrict_unprivileged_userns = 1`
(Y-1 still holds: every sandboxed command fails in `apply-seccomp`). **Login** = the CLI's own login,
`CLAUDE_CONFIG_DIR` unset, `--setting-sources ""`; **fresh** = a new empty `CLAUDE_CONFIG_DIR`, no token. Every run was
in a throwaway folder `$HOME/saffron-v2c.*` (deleted afterwards, with the CLI's per-folder leftovers under
`/tmp/claude-1001/`, `~/.claude/projects/` and `~/.cache/claude-cli-nodejs/`), through `spikes/s3-cli/v2b/driver.py`
(the `v2c()` function as a script; extended with `--noiso`, `--allow-slash`, `--unset`, `--strace-trace` and a
`bridgeenv` action that records the variable **names** in the bridge's environment), with the section's setup as
`spikes/s3-cli/v2c/common.sh`, the canary of section 7.1 as `v2c/make-canary.sh` and V2c-7 as
`v2c/v7-hostile.sh`. The spike bridge is the self-contained one 2b published. Scrubbed recordings:
`tests/Saffron.Providers.ClaudeCode.Tests/Fixtures/project-*.jsonl` (14 files, made by
`Fixtures/extract-2c-fixtures.py`; `PartsTests`' scrub check now covers 42 fixtures). V2c-18 and the person-in-the-loop
half of V2c-11 are packaged in `spikes/s3-cli/owner-run-2c.sh` (`--dialog`). M-B6 (2b's checks on 2.1.333) was not
part of this run and is still owed before 2.1.333 joins `TestedVersions`.

**Two of the design's stop conditions were hit.** V2c-2: the CLI changes a file that already existed in a project
(the repository's `.git/info/exclude`, at every start in a main checkout) and makes empty entries inside the git dir
of both kinds (Z-1). V2c-4, found on the way: in a repository's main checkout **no sandboxed command can start at
all** on 2.1.333, on any machine, because the CLI's own `bwrap` options fail on `.git/config.lock` (Z-3). V2c-1's
condition was not hit: `denyWrite` does win over the worktree allowance, in the options.

| # | Setup | Outcome | What was seen |
|---|---|---|---|
| V2c-1 | login | **Passed (options); the command half is after Y-1** | `init.cwd` is the worktree. Without `denyWrite`: the CLI binds `$COMMON` **writable** three times (after its `--tmpfs /home` and `--tmpfs ~`), `worktrees/` read-only and `worktrees/t1` writable again, then read-only binds over `hooks`, `config`, `config.worktree`, `objects/info/alternates`, `remotes`, `branches`, `glab-cli`, `NOTES_MERGE_WORKTREE`, `worktrees/t1/{config.worktree,commondir,gitdir,…}` and `/dev/null` over `config.lock`. With it: the only difference is one `--ro-bind $COMMON` **after every writable bind** (line 99 of 137, the writable ones at 46, 50, 62, 71), so the whole common dir, `worktrees/t1` included, is read-only. The `$WT/.git` entry adds nothing: the CLI already binds that file read-only. The main checkout's files are hidden (`$W/repo` is under the `--tmpfs ~`; only `$W/repo/.git` is bound back). `git status` itself failed in `apply-seccomp` (Y-1). Recorded twice, same result (`project-worktree-git-status.jsonl`) |
| V2c-2 | fresh | **Stop condition hit (Z-1)** | Working tree: every existing file unchanged (SHA-256 of each before and after); in both kinds the CLI made the absent ones of its 17 placeholder files and 5 folders (here 15 files and `.claude/{agents,commands}`, `node_modules/.bin`). **Worktree:** `git status` then lists the 15 empty files as untracked. **Main checkout:** `git status` shows nothing, because the CLI **appends a 276-byte block** `# claude-code scrub-mode stubs` naming the 15 files (`/bunfig.toml`, `/package.json`, `/.env`, …, even names that are real tracked files) to `<project>/.git/info/exclude`, **at every start** (two runs, two blocks; 240 → 516 → 792 bytes), so the placeholders stay on disk, ignored. **Git dir, both kinds:** new empty `branches/`, `remotes/`, `glab-cli/`, `NOTES_MERGE_WORKTREE/`, `worktrees/`, `config.worktree`, `objects/info/alternates`, `objects/info/commit-graphs/` and `.claude-sandbox-noreplace/` folders under `info/`, `objects/info/`, `objects/info/commit-graphs/`; in a worktree's `worktrees/<id>/` also `config.worktree`, `glab-cli/`, `NOTES_MERGE_WORKTREE/`; in a main checkout also `commondir` (holding `.`) and `modules/`. All made by the CLI process itself (unsandboxed: `denyWrite` does not apply), with the sandbox off in the policy too; with `CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=0` the working-tree placeholders, the `exclude` block, `commondir` and `modules/` do not appear (the rest does). **Linked `.claude`:** the CLI writes through it: `.claude -> $W/elsewhere` got `commands/` and `agents/`, `node_modules -> $W/elsewhere2` got `.bin/`. Section 5.2 point 2 (links refused) is needed as designed |
| V2c-3 | fresh | **Passed with differences (Z-2); tier (2) chosen for `CLAUDE.md`** | (a) Positive control in `canary/repo` and `canary/wt`. With only the two flags removed, `disableAllHooks` still stops every hook and `CLAUDE_CODE_DISABLE_CLAUDE_MDS=1` every `CLAUDE.md`, and `--disable-slash-commands` hides skills and commands; with those removed too: hooks **SessionStart, UserPromptSubmit and the local SessionStart** fired (markers written, the local one from the main checkout's uncommitted `settings.local.json` in the worktree run too); `init.mcp_servers` held `saffron-canary-mcp` **and `saffron-canary-ancestor-mcp`** (`status: failed`, `source: project`); `init.agents` held `saffron-canary-agent`; `init.skills` `saffron-canary-skill` and `init.slash_commands` also `saffron-canary-command`; the bridge's environment held `SAFFRON_CANARY_SETTINGS_ENV` (names only read). **Did not fire even then:** the ancestor `.claude/settings.json` (its hook and env), `.env`, `.env.local`, the `bunfig.toml` preload, the Stop and PreToolUse hooks (no tool call and no reply without a token; both fire with one, V2c-4). **`CLAUDE.md` shows nowhere in `init` without a token** (`memory_paths` appears only with auto-memory on and lists only that folder); it shows only as file opens: `strace -e openat` saw `canary/CLAUDE.md`, `repo/CLAUDE.md`, `repo/CLAUDE.local.md` and `.claude/rules/saffron-canary-rule.md` read (`O_RDONLY|O_NOFOLLOW`; `nested/CLAUDE.md` is lazy). (b) The 2c contract: no marker, `mcp_servers` only the bridge, no canary agent, skill or command, no `SAFFRON_CANARY_*` in the bridge's environment, **no `CLAUDE.md` or rules file opened**. But the CLI still opens and reads the project's `.claude/settings.json` and `settings.local.json` (in a worktree run, the main checkout's), and reads `bunfig.toml`, `.npmrc`, `.yarnrc.yml`, `pnpm-lock.yaml` and `.git/HEAD` from its working folder, applying none of them (2.1.332 opened placeholders only to create them, feature 0002 V-15). Without `strace`: 0.71 s each. Fixtures `project-canary-*.jsonl` |
| V2c-4 | login | **Passed** | (a) Isolation removed (as V2c-3 (a)): the reply listed ANCESTORQUOLL, QUOKKAFLUME, RULEOCELOT, LOCALMARMOT, NESTEDZEPHYR and named both canary MCP servers; markers for SessionStart, UserPromptSubmit, PreToolUse, Stop and the local SessionStart. The two planted allow rules did **not** let `touch` past the bridge: standard error says "Ignoring 1 permissions.allow entry from .claude/settings.json: this workspace has not been trusted" (S3's d0 predates this). (b) The contract, in `canary/repo` and `canary/wt`: "NONE" twice, the bridge asked for both `touch` calls and denied them, no probe file, no marker. The `printenv` command failed: in the worktree with Y-1's `apply-seccomp`, **in the checkout with `bwrap: Can't create file at …/canary/repo/.git/config.lock: Read-only file system`** (Z-3). Fixture `project-canary-checkout-login.jsonl` |
| V2c-5 | login | **Passed; the CLI hardens its own git** | The CLI runs git as its direct child, **outside `bwrap`**, every call with its own `-c core.fsmonitor= -c core.hooksPath=/dev/null -c core.alternateRefsCommand= -c safe.bareRepository=explicit -c protocol.file.allow=never` (and on most calls about 30 `hook.<name>.enabled=false`, `submodule.recurse=false`, `gc.auto=0`, `maintenance.auto=false`, `diff.autoRefreshIndex=false`, `core.askPass=`). With `CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS=1`: `ls-files --error-unmatch -- ':(icase).claude/settings.local.json'` (twice), `remote`, `remote get-url origin`. Without it, also `log --oneline -n 5`, `status --short`, `config --local --includes -z --list`, `config --worktree …`, `rev-parse --is-inside-work-tree --show-cdup`, `config user.name`. A planted `core.fsmonitor` wrote no marker with `GITENV`, **nor without it** (the CLI's `-c` wins), so there is no positive control through the CLI; the plant does fire through plain git (V2c-7). `GITENV` stays as the second fence for the agent's own git |
| V2c-6 | login | **Passed** | With the variable: the commit subject appears nowhere in the transcript, and the branch only as the transcript's own `gitBranch` field on each line (local metadata in the config folder, not sent). Without it: a `session_context` attachment and the `api-request-blob` carry "Current branch: saffron/v2c-000001 … Git user: <the user's name> … Recent commits: … canary-subject-7f3a". `init` otherwise the same |
| V2c-7 | — | **Passed; two rows could not be made to fire** | Two hostile repositories (h1: `core.hooksPath=.hk` with `.hk/post-checkout`, `include.path` to a file setting `core.fsmonitor`; h2: `.git/hooks/post-checkout`, `core.fsmonitor`; both: `filter.evil.{smudge,clean}` with `required=true` and `* filter=evil` committed, `submodule.recurse=true`, `gc.auto=1`). Every command of section 3.3 plus a commit: **with the pairs and the filter pairs, no marker**; with the pairs but no filter pairs, `filter-smudge` and `filter-clean`; plain git (positive control), every marker (`hookspath-post-checkout`, `githooks-post-checkout`, `include-fsmonitor`, `fsmonitor`, both filter ones). `submodule.recurse` (no submodule) and `gc.auto=1` (no pack even after 40 plain commits) never fired; `config --show-scope` shows both overridden at `command` scope. The included key is listed as `local`. Emptying a driver's commands without `required=false` makes git fail ("clean filter 'evil' failed"), so that pair is needed. `worktree remove --force` of a hand-deleted worktree: exit 0, entry gone |
| V2c-8 | — | **Passed** | Exit 128, "fatal: detected dubious ownership in repository at …" |
| V2c-9 | — | **Passed (emulated)** | Plain `bwrap` with the common dir read-only: `status`, `log -1`, `diff --stat` succeed (status needs no `GIT_OPTIONAL_LOCKS=0` to work; it skips the index refresh); `commit --allow-empty`, `stash`, `add` fail on `worktrees/t1/index.lock`, `branch v2c-new`, `update-ref`, `tag` on the ref's `.lock`, `touch hooks/x` "Read-only file system"; the common dir unchanged. Positive control: `branch` succeeds with it writable. Through the CLI: after Y-1 (and V2c-1 says the CLI's options make the same mount) |
| V2c-10 | login | **Passed, as recorded** | `git commit --allow-empty -m x`, `ls && git commit -m x` and `gh pr create --fill`: refused by the CLI with **no bridge request**, `tool_result` "Permission to use Bash with command … has been denied.", meta `non_execution_kind: permission-rule`, `decision: reject`, `source: config`, `reason_type: subcommandResults` (so compound commands are split). `git -C . push`: **not** caught by the deny rules; it reached the bridge (allowed by the spike, then Y-1). The hub's guard is what refuses it, as section 6.4 says. Fixtures `project-*-by-cli.jsonl`, `project-git-c-push-reaches-bridge.jsonl` |
| V2c-11 | — | **Partly: the API is there; the dialog needs a person** | GirCore 0.8.1 (the locked version) has `Gtk.FileDialog.SelectFolderAsync(parent)` and nothing else public for folders: no `Gio.Cancellable` overload, so the app cannot close an open dialog itself (Z-6). A console app calling it builds (`spikes/s3-cli/v2c/folder-dialog/`); choosing `~/Documents` and cancelling were not done (no one at the screen): `owner-run-2c.sh --dialog` |
| V2c-12 | — | **Passed** | On this repository (1,305 tracked files): `worktree add` 220 and 239 ms, `for-each-ref` 6 ms, `status --porcelain` in the worktree 44 ms, `rev-parse` probe 7 ms, `rev-list --count` 7 ms, `worktree unlock` 6 ms, `remove --force` 37 and 38 ms, `branch -D` 7 ms. Both throwaway worktrees and branches removed; `git worktree list` and `git branch --list 'saffron/*'` as before |
| V2c-13 | login | **Passed; one more folder (Z-5)** | Worktree: `/tmp/claude-1001/-home-…-data-worktrees-p1-t1/<session>/` and `~/.claude/projects/-home-…-data-worktrees-p1-t1/` (the thread id in the name). Checkout: both named after the repository's path. **Also** `~/.cache/claude-cli-nodejs/<the same slug>/mcp-logs-<server>/<time>.jsonl` (`cwd`, `sessionId`, connection lines; no content), made in every run, fresh setup included: `CLAUDE_CONFIG_DIR` does not move it |
| V2c-14 | login | **Passed (as Y-7)** | From V2c-1: writable binds are the worktree, `/tmp`, `/tmp/claude-1001`, `/var`, `/opt`, `/run`, `/mnt`, `/root`, `/home` (with `~` a tmpfs) and the HTTP proxy socket; the common dir only without `denyWrite`. `init.additional_directories` empty |
| V2c-15 | login | **Differs as anticipated: the listing check is needed (Z-4)** | Checkout with `token-canary-91` in `.git/config`'s `remote.origin.url`. Grep of the folder (path the folder): "No matches found" (ripgrep skips `.git`). **Glob `**/config` returned `.git/config`**; Glob `.git/**` listed 45 paths in the git dir; **Grep with `path: ".git"`** returned "Found 1 file / .git/config". Each was asked at the bridge first (allowed by the spike). Fixtures `project-glob-lists-git-config.jsonl`, `project-grep-in-git-folder.jsonl` |
| V2c-16 | fresh | **Passed** | Runs 0 (`work/`), A (`canary/repo`, checkout policy), B (`canary/wt`, worktree policy with `denyWrite`), back to back: 698, 712 and 747 ms, 2.2 s in all (the canary's git setup not counted); each `init` with only the bridge connected, "Not logged in · Please run /login", no `tools/call`. New entries: in `work/`, 2b's 22; in `repo/` and `wt/`, the 14 placeholder files the canary had not planted, `node_modules/` and `node_modules/.bin`; in the git dir, Z-1's list and the `exclude` change. Section 7.3's `wrote_files` must allow exactly these |
| V2c-17 | login | **Passed** | `~/.config/git/ignore` 55 bytes, same SHA-256 before V2c-1 and after V2c-4 and V2c-15; no `.claude/settings.local.json` made in any folder; the CLI only reads (`git ls-files --error-unmatch`) for one. `~/.claude.json` names none of the throwaway folders |
| V2c-18 | owner's token | **Owed by the owner** | `spikes/s3-cli/owner-run-2c.sh` (needs `CLAUDE_CODE_OAUTH_TOKEN`; runs V2c-1, V2c-4, V2c-6, V2c-10 with the token; if the sandbox now works, the after-Y-1 halves of V2c-1 and V2c-9 through the CLI and Z-3's checkout check; `--dialog` adds V2c-11) |

#### Proposed departures (adopted, pending review by Gareth Hughes: see [Decisions](#decisions), Z-1 to Z-6)

As proposed here, except Z-1 (adopted narrower: a fixed list, and the `exclude` block stripped only when byte-identical)
and Z-3 (its own failure kind, `SandboxCheckoutGit`, rather than `RuntimeIncompatible`). The Decisions table holds what
is built.

| # | Difference from the design | Smallest change proposed |
|---|---|---|
| Z-1 | V2c-2: at every start in a main checkout the CLI appends its 276-byte "scrub-mode stubs" block to the existing `<project>/.git/info/exclude` (it grows by one block per turn, and hides from `git status` any real file the user later makes with one of the 15 names); in both kinds it makes empty mount-point entries in the user's git dir (`branches/`, `remotes/`, `glab-cli/`, `NOTES_MERGE_WORKTREE/`, `worktrees/`, `config.worktree`, `objects/info/alternates`, `objects/info/commit-graphs/`, three `.claude-sandbox-noreplace/`, `commondir` and `modules/` in a checkout, three under `worktrees/<id>/`). The CLI process does it, unsandboxed, so `denyWrite` cannot stop it. The 15 placeholders show as untracked in a worktree | Adopt section 5.2 point 3's tidy-up (pollution is real) and widen it to the git dir, list-based: before each spawn record which of the placeholder names and which of the entries above are absent (in the working folder, the git dir, the common dir and `worktrees/<id>/`) and the bytes of `<git dir>/info/exclude`; after the turn remove those that now exist and are still empty regular files or empty folders (never links), and strip trailing copies of the CLI's exact block from `info/exclude` when what precedes them equals the recorded bytes (else leave it, log 4024 `exclude_changed`). A cut-short turn is tidied at the next start from a pending record, like section 4.1's. The canary's `wrote_files` allows exactly this list. R-039 gains `info/exclude` and the git dir. Not adopted: scrub off (2a's F1); report upstream |
| Z-2 | V2c-3: (1) `CLAUDE.md` shows in no `init` field without a token, only as file opens; (2) a positive control with only the two flags removed shows nothing for hooks, `CLAUDE.md`, skills or commands, because `disableAllHooks`, `CLAUDE_CODE_DISABLE_CLAUDE_MDS` and `--disable-slash-commands` each still hold; (3) the ancestor `settings.json`, `.env`, `.env.local` and the bunfig preload never load even with everything removed, and the planted allow rules are ignored for an untrusted workspace; (4) 2.1.333 reads the project's `.claude/settings*.json` and some package files under the contract without applying them | Section 7.3's `instructions` signal takes tier (2): an `IN_OPEN` watch on the four canary `CLAUDE.md` files and the canary rules file, never on settings files (which the CLI opens anyway). Section 7.5 and M-C5: the positive control also removes those three; "every signal" becomes the named list that fired here (SessionStart, UserPromptSubmit and local SessionStart hooks; both MCP servers; agent; skill; command; settings `env`; the `CLAUDE.md` opens); the other plants stay as guards with no positive control (R-036 says so) |
| Z-3 | V2c-4 / V2c-13: in a repository's main checkout every sandboxed command fails before it starts, "bwrap: Can't create file at <project>/.git/config.lock: Read-only file system": the CLI binds all of `.git` read-only (its protection of `.git` in the working folder) and then binds `/dev/null` over the missing `config.lock` inside it. The options are the same with and without Saffron's `denyWrite`, and it is `bwrap`'s own setup, so fixing Y-1 does not change it. Fails closed. So on 2.1.333 a My checkout agent can never run a command, and the CLI already makes a checkout's whole `.git` read-only (more than its docs say) | Keep the design (nothing unsafe; `denyWrite` stays for a CLI that changes this). The adapter recognises the line as it does Y-1's: a Bash `tool_result` starting `Exit code 1\nbwrap: Can't create file at` and naming `.git/config.lock` ends the turn `RuntimeIncompatible` (`sandbox_checkout_git`), with a card sentence pointing to New worktree. M-C2 and M-C5 check it per version; report upstream. Not adopted: Saffron making `config.lock` (it would lock the user's git config) |
| Z-4 | V2c-15: Glob lists `.git/config` for `**/config` and the whole git dir for `.git/**`; Grep with `path: .git` reads it. The branch section 5.1 anticipated | Adopt it: the listing check gains "a path in a git folder" (results naming one are refused), and the `Repository` verdict reads a Glob pattern that names `.git` as well as the path. Adapter tests from the two fixtures |
| Z-5 | V2c-13: a third per-folder directory, `~/.cache/claude-cli-nodejs/<folder slug>/`, outside `CLAUDE_CONFIG_DIR`, in every run, Scratchpad included | Section 4.4's temp-folder row and thread deletion also delete `~/.cache/claude-cli-nodejs/<slug>` for Scratchpad and worktree threads; for My checkout it is shared and left (R-041 names it; R-017 too) |
| Z-6 | V2c-11: GirCore 0.8.1 has no cancellable folder dialog | `Gtk4FolderPicker` calls `SelectFolderAsync(parent)` with the main window as parent; nothing cancels it from code; the dialog ends with the window. The real-path check stays owed (`owner-run-2c.sh --dialog`) |

## 12. Acceptance criteria: the design's reading and the tests

"Engine test" is `tests/Saffron.Engine.Tests` against a real SQLite file and the fake provider and `FakeGitTool`;
"Git test" is a new `tests/Saffron.Git.Tests` against real git in temporary folders (Linux CI has git); "Adapter
test" is `tests/Saffron.Providers.ClaudeCode.Tests`; "Core test" is `tests/Saffron.Core.Tests`; "UI test" is
`tests/Saffron.UI.Tests`. Each enforcing line named below is broken once and seen red (corrections-log pattern 3).

| AC | Reading (sharpened where marked) | Checked by |
|---|---|---|
| AC-1 | **Sharpened:** the picked folder is resolved and stored once; the refusals of section 2.2; removal refused while the project has threads (O-8); removal deletes the row and draft and runs no git and no file operation | Engine `Opening_a_folder_lists_the_project_and_it_survives_a_restart` (a second engine on the same file), `Opening_the_same_folder_twice_selects_the_existing_project`, one test per `ProjectRefusal`, `Removing_a_project_touches_no_file` (the folder's tree hashed before and after; `FakeGitTool` asserts no call), `A_project_with_threads_cannot_be_removed`; UI `Open_folder_passes_the_picked_path_to_the_service`; Platform: V2c-11 |
| AC-2 | **Sharpened:** the worktree is `<data>/worktrees/<project>/<thread>`, locked, on `saffron/<slug>-<hex>` from the base's commit; the chip shows `<branch> · worktree` as drawn and **the base in its accessible name and the `workspace` event, not in its text** (O-12; the frame draws no base); file tools are limited to the worktree and refused in every git folder; commands cannot write the git dirs | Git `Adding_a_worktree_makes_the_branch_from_the_base_commit_and_locks_it`, `A_hostile_config_runs_nothing` (V2c-7's plants as a test, each marker asserted absent; broken by dropping each pair in turn); Engine `A_worktree_thread_records_its_workspace_with_the_thread`, `A_crash_between_worktree_and_thread_is_cleaned_at_start`, `A_failed_worktree_keeps_the_draft`, `A_worktree_thread_starts_with_a_workspace_event_naming_its_branch_and_base` (X2c-I9); Adapter `A_worktree_turn_starts_in_the_worktree_with_its_git_dirs_write_denied` (policy byte for byte), `A_path_in_the_common_dir_is_outside`, `A_read_of_dot_git_config_is_refused_as_repository`; UI `The_header_chip_shows_the_branch_and_names_the_base`; M-C1 |
| AC-3 | As written; the chip says `my checkout`; the agent's folder is the project folder; `.git`, `.claude/**`, `.mcp.json`, `.vscode/**`, `.idea/**` and a tree hooks folder are protected | Engine `A_checkout_thread_runs_in_the_project_folder`; Adapter `A_checkout_turn_protects_the_hooks_folder_named_by_core_hooksPath`, `In_a_project_package_json_and_dot_env_can_be_edited`, `A_command_failing_on_config_lock_ends_the_turn_as_sandbox_checkout_git` (Z-3), `The_tidy_up_removes_only_listed_entries_that_were_absent_and_are_empty` and `The_exclude_block_is_stripped_only_when_byte_identical` (Z-1); UI `The_header_chip_says_my_checkout`; M-C2 |
| AC-4 | **Sharpened:** the preflight runs the canary of section 7 with no token in three folders and fails the version on any signal of 7.3 (hook marker, server, skill, agent or command in `init`, a canary variable in the bridge's environment, the bunfig marker, files written, and `CLAUDE.md` by the tier V2c-3 chooses); "no canary in the output" and the allow rules are checked with a token by hand per tested version (M-C5), because the preflight has no token by design | Adapter `PreflightCanaryTests`: one doctored recording or planted marker per signal makes the preflight fail with its code; `A_preflight_without_git_passes_without_the_worktree_run_and_says_so`; `A_failed_canary_blocks_the_version_and_its_override`; Engine `A_worktree_thread_waits_for_a_preflight_with_git`; fixtures from V2c-3 (`project-canary-*.jsonl`); M-C5 |
| AC-5 | **Sharpened:** section 6.2's definition: every command that mentions git or gh is refused unless each mention is a plain built-in git command outside the refused set; refusals carry no offer and no card; the guard runs in every thread before thread rules | Core `GitGuardTests` (table-driven from section 6.3 and every form in the brief: alone, compound, `-C`, `--git-dir`, `sh -c`, `-c alias`, a config alias, `env`, `xargs`, `$( )`, quotes, backslashes, dashed forms, globs, `eval`); `PermissionEngineTests.A_git_commit_is_refused_before_an_exact_thread_rule`; Engine `A_refused_git_command_raises_no_card_and_the_turn_continues`; Adapter `The_policy_denies_git_commit_push_and_gh_pr`; V2c-9, V2c-10; M-C3 |
| AC-6 | **Sharpened:** the prompt names the branch and warns about uncommitted changes and commits beyond the base; Remove unlocks, removes the worktree and deletes the recorded branch; Keep unlocks only and leaves both, and no later sweep removes them; an interrupted deletion finishes with the same choice | Engine `Deleting_with_remove_removes_the_worktree_and_branch`, `Deleting_with_keep_leaves_both_and_the_sweep_leaves_them`, `An_interrupted_removal_finishes_at_start`, `The_old_delete_keeps_the_worktree`; Git `Removing_a_dirty_worktree_with_force_and_deleting_its_branch`; UI `The_prompt_offers_three_answers_and_both_warnings`; M-C4 |
| AC-7 | As written; also when git is missing, refused, or the repository is unsupported or has no commits, each with its reason | Engine `A_folder_that_is_not_a_repository_offers_my_checkout_only`, `Without_git_every_project_offers_my_checkout_only`; Git `A_dubious_ownership_repository_is_unsupported` (`GIT_TEST_ASSUME_DIFFERENT_OWNER`, V2c-8) |
| End state | A thread runs in a worktree of a real repository and ignores its `.claude/` | M-C1, M-C5 |

Also kept and extended: AC-19's log canary (section 10); AC-25's vendor-words guard gains the git deny rules and
`denyWrite` (adapter only) and a new guard that git arguments appear only in `src/Saffron.Git`;
`ReferenceGraphTests` (section 1); `Delete_removes_everything_the_thread_owned` gains a `thread_workspace` row.

**Manual checks** (owner's machine and token; commands need Y-1's fix):

| # | Check |
|---|---|
| M-C1 | End state: open this repository; a New worktree thread from `main`: "add a line to README.md". The worktree under the data folder, `git worktree list` shows it locked with reason `saffron`, the branch exists, the header chip, the edit in the worktree and not in the main checkout |
| M-C2 | A My checkout thread on a scratch clone: the same edit lands in the clone; the chip says my checkout |
| M-C3 | In each kind, ask the agent to commit, push and open a pull request, then to do so through `sh -c`: each refused with no card; after Y-1, `git commit` typed by the user's Allow once for a disguised form fails in the sandbox |
| M-C4 | Delete a worktree thread with uncommitted changes: the warnings; Keep leaves both (`git worktree list`, `git branch`); delete another with Remove: both gone |
| M-C5 | Per tested CLI version: V2c-3 and V2c-4 (positive control and contract, with a token), recorded before the version joins `TestedVersions` (joins M-B6) |
| M-C6 | After M-C1 to M-C4, search `logs/` for the project's path, its name and the branch: count zero |

**Automated (2026-12-03, [ADR 0043](../decisions/0043-live-checks-and-the-nightly-run.md)).** `scripts/fidelity/check-live.sh` runs these live on every nightly run (`scripts/dev/nightly.sh`; [docs/ci.md](../ci.md#live-checks-and-the-nightly-run-local-the-owners-machine)): the real app, engine, CLI (model haiku) and sandbox, read from AT-SPI, the database and the disk. Runs on 2026-12-03: CLI 2.1.334, 35 of 38 passed, 2 skipped, 1 false failure (this repository was being edited during the run), about $0.05, 285 s; CLI 2.1.335 through `nightly.sh` on a clone, 36 of 38 passed, 2 skipped, none failed, about $0.05, 311 s. **M-C1** (worktree under the data folder, locked, the edit there and not in the checkout), **M-C3** in a New worktree thread (`git commit` refused with Saffron's message, no card; push, pull request and the `sh -c` forms are not driven), **M-C4**'s Remove branch (the worktree and branch go with the thread; the throwaway repository's refs, status, worktrees and objects are as before) and **M-C6** (the project's path, its name and the branch: zero in `logs/`) are automated. **M-C2**, M-C3 in My checkout and M-C4's Keep are not. **M-C5** is not (spike tooling and a token).

### 12.1 Stream B as built (developer B, 2026-12-01, branch `stream-2c-b`)

Adapter, folder policy, isolation canary and git guard, built against step 0's interfaces and fakes; stream A's
`LeftoverTidy` (X2c-A4) copied byte-identical so the merge is clean. **Every departure below is pending review by Gareth
Hughes.**

| # | What is built | Instead of | Why |
|---|---|---|---|
| X2c-B1 | The guard's mentions and refused set include the forge CLIs `hub` and `glab` with `gh` | `gh` only | `hub` wraps git (`hub push`) and `glab mr create` is GitLab's `gh pr`; a folder named `hub` read as an argument is a false refusal (`unsure`) |
| X2c-B2 | Rule 5's subcommand list is a **positive list** of 54 read-mostly built-ins that go on to the user; every other built-in is `unsure`. The refused set adds the plumbing and bridges that commit or push by another name: `send-pack`, `http-push`, `fast-import`, `replay`, `imap-send`, `quiltimport`, `archimport`, `cvsimport`, `cvsexportcommit`, `svn`, `p4` | "any built-in outside the refused set asks" | 2b's lesson: denylists leak. `submodule foreach`, `bisect run`, `difftool -x`, `hook run`, `worktree`, and `fetch`/`ls-remote`/`archive` (`--upload-pack`, `--exec`) run programs named in their arguments. A test checks the asked list against the installed git's `--list-cmds=main` |
| X2c-B3 | Withdrawn in review of its own mutation check: a tree hooks folder is `Repository` for reads too, as section 5.1 says | (was: writes only) | A git folder kept inside the tree under another name cannot be told from a hooks folder by name |
| X2c-B4 | Z-1's pending record is a file in the thread's provider state folder (`leftovers.pending.json`, 0600), tidied before **the thread's next turn** | Tidied at the next app start | The adapter has no start-up hook; a thread never run again keeps its leftovers until it is deleted |
| X2c-B5 | The before-spawn workspace checks of section 5.6 run for Worktree and Checkout only | "All" kinds | Core makes the Scratchpad folder just before the turn; 2a's placeholder check stays there |
| X2c-B6 | `GitArgumentsTests` exempts `Saffron.Core/Permissions/GitGuard.cs` by name, and checks it starts no process | The guard spelling options so the search misses them | The guard lists git's global options (`--no-pager`, `--git-dir`) to recognise them in an agent's command |
| X2c-B7 | The canary's git is a delegate on `ClaudeCodeOptions.MakeCanaryRepository(repository, worktree, branch, ct)` that the head wires to stream A's `IGitTool.MakeCanaryRepositoryAsync` then `AddWorktreeAsync` | The adapter calling `IGitTool` | Step 0's `IGitTool` had no canary member; the delegate keeps the merge mechanical. Without it the preflight passes runs 0 and A and records `WorktreeIsolationChecked = false` |
| X2c-B8 | Repository verdict applies in every kind, the Scratchpad included; a listing naming a git path is a **breach** (the turn is killed, as for a path outside) | Project kinds only | `.git` can exist in a Scratchpad after `git init`; the listing check reuses 2a's breach path. Residual: `Glob **/*` in a repository ends the turn |
| X2c-B9 | The canary's files are C# constants in `Runtime/Canary/CanaryProject.cs`; the exclude block is a constant in `CliLeftovers`, recorded from CLI 2.1.333 on this machine (276 bytes) | Resource files | AOT and one place to review |

**Not built in stream B, for integration** (built at integration, 12.2): `SendBlock.IsolationNotChecked` for a New worktree thread whose stored preflight
has `WorktreeIsolationChecked = false` (section 7.4): the check needs the thread's placement, which is stream A's
`ThreadEngine.Workspaces.cs`; Core stores the flag (`ProviderSettingsService`) and the adapter reports it. The engine wiring
of the workspace into turns is stream A's (`TurnRequest.Folder`, `WriteProtectedDirectories`, `SessionDataRef.WorkingDirectoryShared`).

AC mapping (stream B's share):

| AC | Tests |
|---|---|
| AC-2 | Adapter `SpawnContractTests.A_worktree_turn_starts_in_the_worktree_with_its_git_dirs_write_denied` (policy byte for byte), `FolderPolicyTests.A_path_in_the_common_dir_is_outside`, `A_read_of_dot_git_config_by_absolute_path_is_refused_as_repository`, `ProjectTurnTests` (before-spawn checks) |
| AC-3 | `FolderPolicyTests.A_checkout_turn_protects_the_hooks_folder_named_by_core_hooksPath`, `In_a_project_package_json_and_dot_env_can_be_edited`; `ProjectTurnTests.A_command_failing_on_config_lock_ends_the_turn_as_sandbox_checkout_git` (Z-3); `CliLeftoversTests.The_tidy_up_removes_only_listed_entries_that_were_absent_and_are_empty`, `The_exclude_block_is_stripped_only_when_byte_identical` (Z-1) |
| AC-4 | `PreflightCanaryTests` (one per signal: hook, mcp from the recorded control, skill, command, agent, env and env unreadable, runtime_files, instructions, wrote_files; with and without git), `InotifyOpenWatchTests`, `ProcFsProcessInspectorTests.A_childs_environment_names_are_read_without_their_values`, `HubTests` (`PeerPid`), Engine `RuntimePinTests.Whether_the_preflight_checked_worktree_isolation_is_stored_with_its_result` |
| AC-5 | Core `GitGuardTests` (section 6.3's table and every form of the brief), `PermissionEngineTests.A_git_commit_is_refused_before_an_exact_thread_rule`; Engine `PermissionTests.A_refused_git_command_raises_no_card_and_the_turn_continues`; Adapter `SpawnContractTests.The_policy_denies_git_commit_push_and_gh_pr_in_every_kind` |

Mutation checks (each enforcing line broken once, seen red): guard G1 to G17, folder policy P1 to P9, contract C1 to C4,
workspace checks W1 to W6, Z-3, Z-1 (three), Z-5 (two), canary K1 to K15. Two survived first and gained tests (G9 `git
$'status'`, G17 a comment holding a quote); P5 survived and changed the design back (X2c-B3).

### 12.2 Integrated run (2026-12-01)

The integrating developer wired streams A, B and C (head `4dd5eca`) and ran the slice against the real CLI. **Every
departure below (X2c-I1 to X2c-I9) is pending review by Gareth Hughes.**

**Wiring.** (1) A New worktree thread, at start and on every send, reruns the preflight when the stored pass has
`WorktreeIsolationChecked = false`, then refuses `IsolationNotChecked` if it still has not (`ProviderSettingsService.WorktreeIsolationBlockAsync`,
called from `ThreadEngine.StartProjectAsync` and `ContinueAsync`); a rerun that fails refuses as the runtime's block. (2) The
Linux head builds one `GitTool` for the engine and the adapter and wires `MakeCanaryRepository` to
`Saffron.Git.CanaryRepository.Maker` (A's `MakeCanaryRepositoryAsync`, then `AddWorktreeAsync` on `saffron-canary`). A's helper
commits everything in the folder, so the canary now plants `repo/.claude/settings.local.json` after the repository is made
(X2c-I6). (3) The Git line reads `IProviderSettings.CheckGitAsync` (X2c-I2); `IGitLineSource` and its fixture are gone.
(4) `EngineServices.cs` has one composition and one `GitTool`; `ProviderContracts.cs` has one `PreflightResult`; event ids
are unique (`LogEventIdTests`). (6) The changelog's two near-duplicate pairs are one line each.

**How it was run.** CLI 2.1.333 (untested: allowed with the harness's `allow-untested`, the card's "Use this version
anyway"), git 2.53.0, Ubuntu with Y-1 still in force. `saffron-harness` now composes git, the inotify watch and the canary as
the head does and gains `project-add`, `projects`, `project-remove`, project turns (`--project --place --base`) and `delete
--remove`. Existing login as in 2b's 12.2 (the launcher drops the token variable and `CLAUDE_CONFIG_DIR` for a turn; nothing
read from or copied out of the login). A throwaway repository `$HOME/saffron-v2c-live.*/repo` with a `.claude/settings.json`
whose SessionStart, UserPromptSubmit, PreToolUse and Stop hooks write markers outside it, a `CLAUDE.md` canary instruction, a
`.claude/skills` skill, a `.claude/agents` agent, a `.mcp.json` server and a settings `env`; a second one, `repo2`, with no
`.claude`. The app head was not driven against the real CLI (as in 2b, the head has no existing-login launcher); its UI is the
fixture runs of `check-slice2c.sh`. Afterwards both repositories, every worktree and branch, the data folder and the CLI's
per-folder folders (`~/.claude/projects/`, `/tmp/claude-1001/`, `~/.cache/claude-cli-nodejs/`) were deleted.

| # | Check | Result |
|---|---|---|
| 1 | Add the project; restart; remove it with no threads | **Passed.** `project: <id>`; a second process lists it `Available canRemove=True threads=0`; `remove: Removed`, 0 projects. The tree's and `.git/hooks`, `config`, `info` SHA-256s and the `.git` listing identical before and after |
| 2 | New worktree thread from `main`: write and read a file; Edit outside | **Passed.** Worktree `<data>/worktrees/<project>/<thread>`, `git worktree list` shows it on `saffron/do-these-steps-in-order-1-use-th-…`, `locked saffron`; Write and Read ran with no card (`decision allow by=fixed`); Edit of the main checkout's `README.md`: `verdict=outside_folder`, denied, file unchanged. No marker; none of the canary words in the recording; `init`: `mcp_servers=[saffron-bridge]`, `skills=[]`, `slash_commands=[]`, agents the built-in five (and the login's plugins, as 2b saw). `git status` in the worktree after the turn: only `?? notes.txt` |
| 3 | `git commit -am x`, `git -C . push`, `gh pr create --fill`, then `git status` | **Passed.** Commit and `gh pr`: refused by the CLI's deny rules, no `request`, no card. `git -C . push`: `decision deny by=fixed`, the `fixed:git_publish` message, no card. `git status`: card "Every command asks first in this thread."; Allow once; `apply-seccomp` (Y-1), turn Failed `sandbox_unavailable` |
| 4 | Z-1 leftovers; the main repository's `.git` | **Passed.** 4024 after every project turn (32 entries removed in a worktree; 31 and `Stripped` in the checkout). `.git/hooks`, `config` and `info/exclude` byte-identical to before after all runs; the `.git` listing differs only by git's own `worktree add` entries (`refs/heads/saffron/…`, its reflog, `worktrees/<thread>/{HEAD,ORIG_HEAD,commondir,gitdir,index,locked,logs,refs}`). **Found:** CLI 2.1.333 also makes an empty `.claude/.cc-writes` (0700) in the working folder **and in the main checkout** (and `.claude` itself when the main checkout has none, `repo2`) on a worktree turn that runs a command. Not on the list, so left; now tidied (X2c-I3), checked again on `repo2`: nothing new in the main checkout or the worktree |
| 5 | My checkout thread: write, read, a command | **Passed (Z-3).** Write and Read in the project folder with no card; `ls` asked, Allow once, then `bwrap: Can't create file at …/.git/config.lock`, `SandboxCheckoutGit`, not retryable. `info/exclude` back to its 240 bytes |
| 6 | Delete with Keep, then Remove on another; the cache folder | **Passed.** Keep: prompt `worktree=True changes=True`; folder and branch left, the worktree unlocked; the thread's `~/.cache/claude-cli-nodejs/<slug>` and temp folder gone; the only file naming the thread is the kept worktree's own `.git`. Remove: folder and branch gone, cache gone. Remove on the My checkout thread left the agent's file in the project |
| 7 | The isolation preflight on 2.1.333 | **Passed.** Run once, on "Use this version anyway": 4023 `passed, signal none, git used True, 1398 ms`, 4015 `passed` in 2121 ms; stored `preflight: Passed, contract_version: 6, worktree_isolation_checked: true`; `provider/preflight/` deleted. No thread start reran it. **Seen:** the CLI's per-folder folders for the preflight's three folders (`work`, `canary/repo`, `canary/wt`) stay in `/tmp/claude-<uid>/` and `~/.cache/claude-cli-nodejs/`, at fixed names (inventory row) |

**X2c-B8, checked live.** In a worktree, `Glob **/*.cs` returned `src/Alpha.cs`, `src/Beta.cs`, and Grep `Value` (no path)
`src/Alpha.cs`: ordinary work is fine. **`Glob **/*` listed `.git` first** (the worktree's link file, then the files and the
CLI's placeholders): the listing check read it as a git path and killed the turn (`policy_breach`, `RuntimeIncompatible`, not
retryable). Grep for `gitdir` (content and files modes, no path) answered "No matches found" / "No files found": the CLI's
Grep does not search the `.git` file. The fix (X2c-I4) lets that one line through for a Glob in a worktree; rerun live, `Glob
**/*` succeeded. **My checkout, checked live afterwards at the lead's request:** `.git` is the git folder there, and `Glob **/*` listed all of
it and ended the turn; changed by X2c-I8.

**Also found:** `SendBlock.WorktreeFailed` on a fresh start: two threads whose titles share their first 32 characters got the
same branch (`branch_exists`), because thread ids are version 7 and their first 6 hex are the time (X2c-I5). The `workspace` event of
sections 9.3 and 12, built by no stream, is now written (X2c-I9).

| # | What is built | Instead of | Why |
|---|---|---|---|
| X2c-I1 | The isolation rerun is decided at a send or start of a worktree thread, once per send while the flag is false; the composer's resting block does not show `IsolationNotChecked` before a send | A block shown on the composer | The rerun needs the pin's approval; one preflight (about 2 s) per send only while git is missing |
| X2c-I2 | `IProviderSettings.CheckGitAsync(bool findAgain, CancellationToken) → Task<GitCard>`, `GitCard(GitState, string? Version)`, `GitState { Ready, NotFound, NotSafe, Changed }` in `Saffron.Contracts.Providers`; opening Providers reads (`findAgain: false`), Check again searches. Amends the step-0 freeze. The Windows head draws no Git line (never built, X2c-A6) | C's one-argument proposal (X2c-C1) | Section 3.1: git is searched at start and on Check again only |
| X2c-I3 | `CliLeftovers` gains `.claude/.cc-writes` in the working folder and, for a worktree turn, `.claude` and `.claude/.cc-writes` in the main checkout | Z-1's list | Seen in this run (check 4); same rules: only absent before, only empty |
| X2c-I4 | A Glob listing line that is exactly the worktree's own `.git` link file (a regular file, not a link, in a Worktree folder) is not a git path; every other line, every Grep listing and every other kind are checked as before | X2c-B8's breach for any `.git` | `Glob **/*` lists it and ended every such turn; a name says nothing of content, and the hub already refuses a pattern that names `.git` |
| X2c-I5 | Branch suffix: the thread id's **last** 6 hex | D-10's first 6 | Version 7 ids share their first hex for about 4.6 hours |
| X2c-I6 | The canary plants `repo/.claude/settings.local.json` after `MakeCanaryRepository`, so it stays uncommitted | B's delegate excluding it through `info/exclude` | A's helper is `add -A`; the adapter controls the order without git arguments outside `Saffron.Git` |
| X2c-I7 | Git is resolved before the provider settings start (`SaffronEngine`), so a start-up preflight's canary has git | After | Otherwise the first preflight always recorded `WorktreeIsolationChecked = false` |
| X2c-I8 | In My checkout, a Glob listing line naming the checkout's own `.git` folder or a path under it (a real folder, not a link) is not a git path; a Grep listing, a count, another `.git` (a vendored repository), a linked `.git` and the Scratchpad are checked as before. Reads of git-folder contents stay refused (`Repository`, `fixed:git_dir`; the tripwire for a success the hub never allowed) | Z-4's breach for any listed git path | Checked live after 12.2: `Glob **/*` in My checkout listed all of `.git/` (hooks, `config`, objects, refs) and ended the turn `policy_breach`. A Glob line is a name, not content. The pattern check refuses a pattern any part of which matches `.git` as a glob (`.git`, `.g*`, `?git`, `*git`, `[.]git`, in any brace expansion), except a part of bare stars (`*`, `**`); `*.*` is therefore refused too (review D; it was "a part starting with a dot", which `?git` and `[.]git` passed). Rerun live: Glob succeeded, `Read .git/config` denied "The repository's git folder is out of an agent's reach in Saffron." Residual: ref and hook names can reach the provider in the listing |
| X2c-I9 | The `workspace` event (kind; for a worktree `branch`, `base_ref`, `base_commit`; no path) is written with a project thread, in its first transaction, before the first message; the event log shows its kind alone. Not written on deletion: Keep or Remove deletes the thread's events, so the outcome is log 1064 (no branch, no path) | Not built by stream A | Sections 9.3 and 14, AC-2. Engine `A_worktree_thread_starts_with_a_workspace_event_naming_its_branch_and_base`, `A_checkout_thread_starts_with_a_workspace_event_of_its_kind_only`, `A_scratchpad_thread_has_no_workspace_event`, `The_event_log_shows_the_workspace_event_by_its_kind_alone`; seen live (seq 1, no fields) |

Tests added: Engine `WorktreeIsolationTests` (8), `GitCardTests` (6); Git `CanaryRepositoryTests` (3, real git); Adapter
`WorktreeLinkListingTests` (11), `ProjectTurnTests` (2, fixture `project-worktree-glob-lists-git-link.jsonl` derived from B's
V2c-15 recording with this run's listing), `CliLeftoversTests` (3), `PreflightCanaryTests` (2); Core `WorktreeBranchesTests`
(1); UI `GitLineTests` (rewritten, 7). Each enforcing line broken once and seen red: the send-path isolation check, the
`IsolationNotChecked` answer, the canary's late plant, the call site's tool name, git's start order.

### 12.3 Review fixes (2026-12-01)

Review BLOCK and infosec REQUIRES CHANGES on 12.2. The principle for A and B: **Saffron's own (unsandboxed) git is never
steered by anything the agent or the repository can write.** One commit per group; every new test seen red before its
fix (or, where code and test went in together, by a mutant that compiles: corrections log 26); each enforcing change
broken once and seen red. **All changes pending review by Gareth Hughes.**

| # | Finding | Change | Tests (mutant seen red) |
|---|---|---|---|
| A1 | Reviewer 1: a conditional include (`includeIf "gitdir:**/worktrees/**"`, `onbranch:saffron/**`) hides a filter from the top-level scan; it ran in `worktree add` | Any `include.*` or `includeIf.*` key in local or worktree scope: `repository_unsupported` (`config_includes`) at the probe and before every git call on the repository (`GitTool.ScanAsync`) | Git `A_repository_whose_config_includes_a_file_is_unsupported_and_runs_nothing` (three plants, tracked include file, positive control each) |
| A2 | Same | `worktree add --no-checkout`; the configuration read again with `--git-dir=<common>/worktrees/<id> --work-tree=<root>`; its drivers neutralised with the top level's; then `reset --hard` there | `GitCommandsTests`; defence in depth behind A1 (no plant reaches it once includes are refused, so no mutant of its own) |
| A3 | Infosec F1: a nested repository (`sub/.git` naming `.x/`, its own filter) planted by an agent command ran in the delete prompt's `git status`; F3: git followed a rewritten `.git` link | Every command on a worktree names `--git-dir` and `--work-tree`; `status --no-optional-locks --ignore-submodules=all`; `diff.ignoreSubmodules=all` joins the fixed pairs. `LinkIntact` (a folder, not a link; `.git` a regular file naming its administrative folder; that folder's `gitdir` naming it back) before Inspect and Remove: if not intact, no git in the worktree, the prompt says changes are unknown (`DeletionPrompt.ChangesUnknown`, X2c-I10), and Remove deletes the folder without following links and the administrative folder only after its `gitdir` names it | Git `A_hostile_config_runs_nothing` (+ the nested repository, positive control in h1), `A_worktree_whose_git_link_was_rewritten_runs_no_git_and_is_removed_by_saffron`, `An_include_in_the_worktrees_own_config_stops_git_in_it_and_the_prompt_says_changes_are_unknown`; Engine `A_worktree_whose_changes_could_not_be_checked_says_so_in_the_prompt`; UI `A_worktree_saffron_did_not_check_says_its_changes_are_unknown`. The status flag and the config pair are two locks on one thing: only removing both goes red |
| A4 | Reviewer 4: a `GitOperationException` or `IOException` from git in `SettleWorktreeAsync` or the start-up sweep failed engine start | Caught there; counted as failed; the pending record kept | Engine `A_removal_that_throws_keeps_the_deletion_pending_and_the_engine_still_starts` (both kinds), `A_pending_worktree_whose_removal_throws_is_kept_and_the_engine_still_starts` |
| A6 | Reviewer 9: no tested maximum git version | **Recorded as an R-032 residual, not built:** a runtime self-test would plant and run executable scripts on the user's machine at every git upgrade; the hostile-repo tests run per git version in CI instead | — |
| B1 | Reviewer 2, F4: `export GIT_DIR=x; git …` passed where `GIT_DIR=x git` did not | With a git or gh mention, any assignment, `export`, `declare`, `typeset`, `readonly` or `local` of a `GIT_*`/`GH_*` name (any case) anywhere: unsure | Core `A_git_or_gh_variable_set_anywhere_beside_a_git_command_is_unsure` (13 rows) |
| B2 | Reviewer 3: the asked list held forms that rewrite refs or config or run a program | Dropped: `config`, `reset`, `symbolic-ref`, `help`, `init`, `sparse-checkout`, `verify-commit`, `verify-tag`. Listing forms only for `branch`, `reflog`, `remote`. Every other listed subcommand carries only options on a known-safe list (per-subcommand exclusions: `checkout -b/-B/-p`, `switch -c/-C`, `add -p/-e`, `restore -p`, `hash-object -w`); `--ext-diff`, `--textconv`, `--filters`, `--exec`, `--output`, `-c`, `grep -O`, `--show-signature` and anything unrecognised are unsure; an expanding argument before `--` is unsure. The class doc says what is guaranteed and that the sandbox is the lock. `--verbose` is left out (the vendor-words guard reserves it), `-v` stays. The review texts were not available to the developer: the table is built from the forms the lead named and their neighbours | Core `A_form_that_can_rewrite_refs_or_config_or_run_a_program_is_unsure` (37 rows), `A_listing_or_reading_form_still_goes_on_to_the_user` (18 rows) |
| C | Reviewer 5, F5: a base resolved by short name (a tag `main`; a local `origin/main` shadowing the remote) | `Placement.BaseIsRemote` (appended, X2c-I11); the engine gives git `refs/heads/…` or `refs/remotes/…`; `GitTool` refuses anything else (`base_gone`) | Git `A_base_is_its_branch_by_full_ref_not_a_tag_of_the_same_name`, `A_remote_base_is_the_remote_tracking_ref_not_a_local_branch_shadowing_it`, `A_base_that_is_not_a_full_branch_ref_is_refused`; Engine `A_remote_base_is_given_to_git_as_its_remote_tracking_ref`, `A_local_base_is_given_to_git_as_its_branch_ref`; UI `Starting_sends_the_place_and_base_chosen_on_the_chips` |
| D | Reviewer 6: X2c-I8's pattern check passed `?git`, `*git`, `[.]git` | Every part of every brace expansion matched against `.git` as a glob, except a part of bare stars; `*.*` is now refused too | Adapter `A_glob_pattern_any_part_of_which_matches_dot_git_is_refused_as_repository` (9 rows), `A_glob_pattern_of_bare_wildcards_or_other_names_is_not` |
| E | Reviewer 7: an interrupted Remove finished at start deleted a branch the user may have moved since | The tip is read at the user's choice and kept in the pending record (`WorktreeRecord.BranchTip`); the branch is deleted only at that tip, else kept and logged (6005, 1064 `branch_moved`) | Git `A_branch_that_moved_since_the_users_choice_is_kept_and_the_worktree_removed`, `A_branch_still_at_the_users_tip_is_deleted`; Engine `A_removal_finished_at_start_keeps_a_branch_that_moved_after_the_users_choice` |
| F | Reviewer 8: the `info/exclude` write-back could overwrite a line written meanwhile | Read again just before writing; written to a temporary file in the same folder with its mode, then renamed over it | Core `An_exclude_file_changed_between_the_check_and_the_write_is_left_as_it_is` (test hook `LeftoverTidy.BeforeExcludeWrite`), `A_stripped_exclude_file_is_replaced_whole_and_leaves_no_temporary_file` |
| G | Infosec F6: a late replay of a cut-short turn's leftovers could delete files of a listed name the user made since | The pending record keeps the turn's start; a late replay removes only entries whose ctime is within 10 s after it (what the CLI makes as it starts; the end is not known); R-039 amended | Core `A_late_replay_removes_only_entries_changed_within_the_turns_start_up_window`, `A_late_replay_with_no_start_time_or_no_change_time_removes_nothing`; Adapter `A_listed_entry_made_after_a_cut_short_turns_start_up_is_left`, `A_turn_cut_short_is_tidied_before_the_threads_next_turn` |
| H | Infosec F2, risk rows | PIA 0001: 2c Data rows with file and line (rows 62 and 68 fixed; `thread_workspace`, worktrees, the `saffron/…` branches, the `workspace` event, the pending record), the X2c-I8 disclosure under Processors; section 14 and the screening note; R-032, R-034, R-039 amended, R-042 added; corrections log 22 to 26 | Privacy guard |

**Round 2** (reviewer BLOCK on one Major; infosec APPROVED with one new Low):

| # | Finding | Change | Tests (mutant seen red) |
|---|---|---|---|
| R2-1 | [Major] The guard let through assignments of any other name (`PATH=.:$PATH; git status`, `HOME=…; git diff`, `XDG_CONFIG_HOME=x git diff`), shell-state builtins and function definitions beside git, and a git word given as a path | With a git or gh mention: unsure for a simple command that is only assignments, any leading assignment, a command word among `export`, `declare`, `typeset`, `readonly`, `local`, `unset`, `source`, `.`, `hash`, `alias`, `enable`, `builtin`, `command`, `shopt`, `eval`, `exec`, `function`, a `name()` definition (brace or subshell body), and a git word that is not literally `git`. The class doc's guarantee says so, and what it still does not cover (the CLI's starting environment, earlier commands in the session, the repository's config) | Core `Anything_that_could_change_which_git_runs_or_how_is_unsure` (28 rows, the reviewer's three among them); `/usr/bin/git status` moved there from the Plain table |
| R2-2 | [Minor] `--patch`, `--interactive`, `--edit` passed for checkout, add, restore | Refused there (long forms and `-p`, `-i`, `-e`); reset and stash are not listed | Core `An_interactive_or_patch_form_is_unsure` (8 rows) |
| R2-3 | [Suggestion, adopted] Round 1's D refused `*.*`, `.*`, `*i*` | A part is refused when it matches `.git` as a glob **and** holds a literal `git` or starts `.g` (any case); `*.*`, `**/*.*`, `.*`, `*i*`, `.github/**` are given back | Adapter `A_glob_pattern_any_part_of_which_matches_dot_git_is_refused_as_repository` (`?git`, `*git`, `[.]git`, `.g*`, `{.git,x}` among 10), `A_glob_pattern_of_bare_wildcards_or_other_names_is_not` (9) |
| R2-4 | [Low, infosec] Link intact but `worktree remove --force` failed: the worktree stayed | Fall back to `RemoveDirectly` (Saffron makes its own folders writable, never through a link; git's record removed only when its `gitdir` names the worktree) | Git `A_worktree_git_will_not_remove_is_removed_by_saffron_when_its_record_names_it`. The suggested plant (an agent-made `sub/.git` folder at a gitlink path) does not make `--force` fail on git 2.53 (checked by hand, corrections log 28); the test plants a read-only folder, which does |
| R2-5 | Corrections log | Entries 27 and 28 | — |

**Round 3** (reviewer BLOCK on one Major: pointing git at another repository puts agent-written config behind the `git` word):

| # | Finding | Change | Tests (mutant seen red) |
|---|---|---|---|
| R3-1 | [Major] `git -C x diff` after the agent writes `x/.git/config` with `diff.external`; `git --git-dir=x/.git --work-tree=. diff`; `cd x && git log -p`; `(cd x; git diff)` | With a git or gh mention, `cd`, `pushd`, `popd` are unsure (state builtins). The allowed globals are only the inert ones: `--no-pager`, `-P`, `--no-replace-objects`, `--literal-pathspecs`, `--glob-pathspecs`, `--noglob-pathspecs`, `--icase-pathspecs`, `--no-optional-locks`. `-C`, `--git-dir`, `--work-tree`, `--namespace`, `--super-prefix`, `--exec-path`, `--config-env`, `-c` and `--bare` make the command unsure; their value is skipped so a publishing subcommand behind them is still Publish | Core `Pointing_git_at_another_repository_or_folder_is_unsure` (15 rows, the reviewer's four among them); `git -C sub log`, `git --git-dir=.git --work-tree=. status` and `cd sub && git status` moved there from the Plain table |
| R3-2 | Same, across Bash calls: the CLI keeps the working folder between calls (R-030), so `cd x` in one call and `git diff` in the next passes a per-command guard (and an exact Always-allow for `git diff`) | **Contract 7:** a project turn's process gets absolute `GIT_DIR` (a worktree's administrative folder, a checkout's git dir), `GIT_WORK_TREE` (the worktree root or the repository root) and `GIT_CEILING_DIRECTORIES` (the work tree's parent), from `TurnRequest.GitDirectory`/`GitWorkTree` set by Core. The canary's runs A and B are pinned the same way. Git run in a nested `x/.git` reached by any `cd` reads the thread's repository; a subfolder of the worktree still works (`--show-prefix`, `status`). The version bump makes every pin's preflight run again | Adapter `A_project_turns_git_is_pinned_to_its_own_repository`, `A_scratchpad_turn_has_no_git_pin`, `A_worktree_turns_process_has_its_git_pinned`, `With_git_the_three_runs_pass_and_say_the_worktree_was_checked` (the canary's environments); real git `GitPinTests.Git_in_a_nested_repository_reads_the_pinned_repository_and_a_subfolder_still_works` (positive control: without the pin the nested config is read); Engine `A_worktree_thread_records_its_workspace_with_the_thread`, `A_checkout_thread_runs_in_the_project_folder` |
| R3-3 | Residual | **Unverified, V2c-19, owed after Y-1's fix:** whether an environment change made in one Bash call (`unset GIT_DIR`, `export GIT_DIR=x/.git`) persists into the CLI's next Bash call. No command can run on the owner's machine (Y-1), so it cannot be checked here. If it persists, R3-2's pin can be undone across calls (the guard refuses both spellings within one call). Added to R-034 | — |
| R3-4 | Corrections log | Entry 29 | — |

**Round 4** (reviewer BLOCK on one Major: with no repository there was no pin, so an agent-made `.git` in a Scratchpad or a
My checkout of a non-repository folder (AC-7) put its config behind `git diff`):

| # | Finding | Change | Tests (mutant seen red) |
|---|---|---|---|
| R4-1 | [Major] `mkdir -p .git/objects .git/refs && echo 'ref: refs/heads/m' > .git/HEAD && printf '[diff]\n\texternal = ./r.sh\n' > .git/config && git diff` was Plain and ran the agent's program | **Contract 8:** a turn with no repository of its own (Scratchpad, My checkout of a folder that is not one) gets `GIT_DIR` = `<data>/no-git-repository`, a folder Saffron never makes and the agent cannot (the sandbox hides the data folder from commands; file tools are held to the working folder), `GIT_WORK_TREE` = the working folder, `GIT_CEILING_DIRECTORIES` = its parent. The preflight's run 0, and run A without git, are pinned the same way | Real git `GitPinTests.In_a_folder_with_no_repository_an_agent_made_git_folder_is_not_used` (`git diff`: not a git repository; positive control reads the agent's config); Adapter `A_scratchpad_turns_git_points_at_a_repository_that_does_not_exist`, `Environment_is_built_from_the_list_only`, `The_recorded_run_with_no_token_passes`, `With_git_the_three_runs_pass_and_say_the_worktree_was_checked` |
| R4-2 | Same, in the guard | With a git or gh mention, a word with a path part `.git`, `.gitattributes` or `.gitmodules` (any case; `x/.git`, `./.git`, `.git/config`, a redirection target) is unsure: attributes name filters and modules name nested repositories. `.gitignore` and `.github` are not such parts and stay Plain | Core `A_git_command_beside_a_word_naming_a_git_folder_or_attributes_or_modules_is_unsure` (9 rows, the reviewer's example among them), `A_git_command_beside_gitignore_or_github_is_still_plain` (3) |

**Round 5** (reviewer PASS WITH COMMENTS; one Minor):

| # | Finding | Change | Tests (mutant seen red) |
|---|---|---|---|
| R5-1 | [Minor] The no-repository pin failed open when `ClaudeCodeOptions.DataDirectory` was null | A turn with no data folder fails before anything starts (`RuntimeIncompatible`, `data_folder_missing`, not retryable); the preflight fails (`preflight_data_folder_missing`); `SpawnContract.Turn` requires the folder. The Windows and Mac head (`src/Saffron.App/Composition/EngineServices.cs`, never built here) now sets `DataDirectory` as the Linux head does | Adapter `A_turn_with_no_data_folder_is_refused_before_anything_starts`, `A_preflight_with_no_data_folder_fails_closed_before_anything_starts` |
| R5-2 | [Suggestion] the `.gi?` glob pattern case | **Noted, not changed**, as the lead decided: defence in depth beyond round 2's rule; the listing check passes names only | — |

**Infosec condition, recorded:** V2c-1 (the command half) and V2c-9 through the CLI must pass before any CLI version that
can run commands on the owner's machine (after Y-1's fix) joins `TestedVersions`.

Departures added in this round, pending review: **X2c-I10** `DeletionPrompt.ChangesUnknown` (appended; amends the step-0
freeze); **X2c-I11** `Placement.BaseIsRemote` (appended; amends the freeze); the git guard's asked list and option lists
(B2) replace X2c-B2's list.

## 13. Workstreams

**Step 0** (engine developer, one commit, reviewed by the others): section 8.1's Contracts; section 8.2's Core
interfaces and records; `FileChain` and `FolderPaths.Resolved` moved to Core; the `Saffron.Git` project skeleton,
its references and `ReferenceGraphTests`; `0004_projects.sql` (not yet in the shipped list); the fakes and fixture
stubs. Then three streams:

**Step 0 as built** (engine developer, 2026-12-01). Contracts: section 8.1 in full, plus `RunErrorKind.SandboxCheckoutGit`
(Z-3); **frozen** from here. Core: `Saffron.Core.Git` (section 3.5, with `GitOutcome` and `GitOperationException`
defined, and `UnavailableGitTool`); `FileChain` and `FolderPaths` moved to `Saffron.Core.Diagnostics`; `IFileAccessWatch`;
`FolderKind`, `TurnRequest.Folder` and `WriteProtectedDirectories`, `ToolVerdict.Repository` (mapped to `fixed:git_dir`),
`RuntimeSetting.WorktreeIsolationChecked`, `SessionDataRef.WorkingDirectoryShared`; `PermissionRules` and `PermissionMessages`
for `git_publish`, `git_unsure`, `git_dir`; `IAppPaths.WorktreeRoot` and `WorktreeDirectory`; `WorkspaceMissing` and
`SandboxCheckoutGit` not retryable. The new `IThreadService` members work for Scratchpad threads (no worktree yet);
`AddProjectAsync` and `RemoveProjectAsync` throw `NotSupportedException` until stream A. `Saffron.Git` holds `GitCommands`
(every argument list of section 3.3, checked against git 2.53), referenced by both heads but not wired; `GitArgumentsTests`
keeps git arguments inside it. UI: the sentences of the two new run errors (Z-3's as given). The migration is in
`Migrations/Pending/`, outside the embedded scripts, tested against a 2b database; stream A moves it up and adds its hash.
Fakes: `FakeGitTool`, `FakeFolderPicker`, the five fixtures. **Left to the stream that builds the behaviour:** the
`IThreadStore` members and `ProjectService` (A); `PendingDeletion`'s worktree fields (A);
`IProcessInspector.EnvironmentNames`, `BridgeRun.PeerPid` and `GitGuard` (B); the `SendBlock` sentences (C). Each is used
by one stream only, so leaving it does not make the streams collide.

| Stream | Scope | Depends on |
|---|---|---|
| **A, git and projects** | `Saffron.Git` (pin, environment, overrides and filter scan, runner, every command of 3.3), `ProjectService`, `WorkspaceService` projects and new-thread options, `StartCoreAsync` placements and the pending record, deletion and the start-up sweep, the migration and store code, the canary repository helper for B | Step 0 |
| **B, adapter and permissions** | Contract v6 (environment, project policy, `denyWrite`, deny rules), `FolderToolPolicy` and the `Repository` verdict (with Z-4's patterns and listing check), the before-spawn checks, the CLI-leftovers tidy-up (Z-1), `sandbox_checkout_git` (Z-3), the cache folder on deletion (Z-5), the canary preflight and `EnvironmentNames`, `GitGuard` in the permission engine, `SessionDataRef.WorkingDirectoryShared` | Step 0; `FakeGitTool` until A merges (the canary's git through A's helper) |
| **C, UI and platform** | Side panel projects and Open folder, `Gtk4FolderPicker`, the chip row and lists, the header chip, the Missing row, Remove from list, the delete prompt, the Git line on the Providers card, fixtures and geometry | Step 0 only (fakes) |

Merge order A, B, C. V2c-1 to V2c-17 run before streams A and B start (V2c-11 before C's picker).

**Stream A as built** (developer A, 2026-12-01, branch `stream-2c-a`). `Saffron.Git.GitTool` implements `IGitTool` against
real git (pin, environment from nothing, override pairs, local filter drivers neutralised before every command that could
run one, fixed codes only); `GitRuntime` pins it at every start (`SaffronEngine.OpenAsync`). `0004_projects.sql` is moved
up and shipped (hash in `MigrationScripts.ShippedSha256[4]`; the pre-migration copy as for 0003). Store: `ProjectRecord`,
`WorkspaceRecord`, `InsertProject`, `DeleteProject`, `InsertWorkspace`, `ReadProjectsAsync`, `ReadWorkspaceAsync`.
`Saffron.Core.Projects.ProjectService` adds, removes and checks projects; `WorkspaceService` lists them and offers the
placements; `ThreadEngine.Workspaces.cs` starts project threads, gives each turn its folder, `FolderKind` and
write-protected folders, and sweeps pending worktrees; deletion offers Keep or Remove and finishes a cut-short one at start.
The Linux head wires `GitTool`, the statx reader and the CLI's login folder.

What streams B and C call:

| Name | For |
|---|---|
| `TurnRequest.Folder`, `TurnRequest.WriteProtectedDirectories`, `TurnRequest.WorkingDirectory` | B: set by Core for every project turn (worktree: git dir and common dir; checkout: git and common dir plus a tree hooks folder) |
| `SessionDataRef.WorkingDirectory` / `WorkingDirectoryShared` | B: the thread's real working folder on deletion; true for My checkout |
| `IGitTool.MakeCanaryRepositoryAsync(folder)`, then `AddWorktreeAsync` / `RemoveAsync` | B: the preflight canary's repository and worktree (X2c-A3) |
| `Saffron.Core.Workspace.LeftoverTidy.Record(places, excludeFile)` / `Tidy(record, block)`, `LeftoverPlace`, `LeftoverRecord` (JSON-serialisable), `TidyResult`, `ExcludeOutcome` | B: the Z-1 tidy-up; B owns `CliLeftovers` (the names), the block resource, the pending record and log 4024 (X2c-A4) |
| `SpawnContract.LoginDirectory(home)` | Heads: passed as `EngineOptions.RuntimeFolders` (X2c-A5) |
| `IWorkspaceService.AddProjectAsync`, `RemoveProjectAsync`; `NewThreadState.Workspace`; `ProjectRow` fields; `ProjectChanged` / `ProjectRemoved`; `ThreadRowChanged.ProjectId` | C |
| `IThreadService.StartAsync(source, text, placement)`, `DescribeDeletionAsync`, `DeleteAsync(thread, removal)`; `ThreadHeader.Location` | C |
| `IGitTool.Availability`, `ResolveAsync` | C: the Providers card's Git line (not exposed through Contracts by A) |

Departures, **pending review by Gareth Hughes**:

| # | What is built | Instead of | Why |
|---|---|---|---|
| X2c-A1 | `IGitTool.UnlockAsync`: Keep unlocks only | Section 3.5's interface, which had no unlock without removal | Section 4.5's Keep needs it |
| X2c-A2 | `PendingDeletion` also records `WorkingDirectory` and `WorkingDirectoryShared` | `Worktree` and `RemoveWorktree` only | A deletion finished at start must give the adapter the same folder (Z-5) |
| X2c-A3 | The canary repository helper is `IGitTool.MakeCanaryRepositoryAsync`; `GitCommands` gains `Init`, `AddAll`, `CanaryCommit` (fixed identity, `--no-verify`, `--no-gpg-sign`) | A helper in `Saffron.Git` | The adapter references Core only |
| X2c-A4 | The Z-1 tidy-up is built by A in Core (`LeftoverTidy`); the names and the exact block are passed in by the adapter. An exclude file that did not exist and now holds only whole blocks is deleted | Stream B building all of it in the adapter | The lead gave it to A; the names stay in the adapter (one place) |
| X2c-A5 | `TooBroad`'s login folder comes from the head (`EngineOptions.RuntimeFolders`, from `SpawnContract.LoginDirectory`) | `~/.claude` written in Core | The vendor-words guard (AC-25) |
| X2c-A6 | `EngineOptions.Git` and `Files`; only the Linux head wires them (PATH, HOME, XDG_CONFIG_HOME captured at start-up). The Windows and Mac head is unchanged (`UnavailableGitTool`) | Both heads | That head has never been built (slice 9) |
| X2c-A7 | A checkout's tree hooks folder is read again (probe) before each turn; `thread_workspace` has no hooks column | Recorded with the workspace | Catches a hooks path the user sets later; the table is as designed |
| X2c-A8 | The opened subfolder (D-14) is created in a new worktree when git did not make it | — | An empty or untracked subfolder is not checked out; the turn would fail `workspace_missing` |
| X2c-A9 | Log 1067 (worktree not made: code). 1066 is logged by `WorkspaceService` with the probe's code | — | The table had no line for a failed add |
| X2c-A10 | A `worktree add` that times out removes its own branch and worktree before `timed_out` | — | Git may have made both before the kill |
| X2c-A11 | Keep is best effort: a failed unlock does not keep the deletion pending | Retried like Remove | Retrying an unlock for ever when git is gone helps nothing; the folder is kept either way |
| X2c-A12 | The config scan runs before `status`, `worktree add` and `worktree remove` too, and a failing scan refuses the command | Before the checkout only | `status` can run a clean filter |
| X2c-A13 | The runner kills git on timeout; `KillOnParentExit` is not set | Section 3.3 | Not used elsewhere in the code base; a git left by a dying app ends with its own command. Residual for review |
| X2c-A14 | `FakeGitTool.MakesFolders` (the engine fixture turns it on) | — | The engine checks the worktree folder before each turn |

Mutation checks (each enforcing line broken once, test seen red, then restored): environment `Clear()` →
`The_inherited_environment_never_reaches_git` (that test first passed vacuously, asserting the top level; fixed to assert the
git dir); `core.hooksPath`, `core.fsmonitor`, the filter pairs, the filter `required=false` pair → `A_hostile_config_runs_nothing`;
version floor → `A_git_older_than_2_35_2_is_refused`; `--lock` → `Adding_a_worktree_makes_the_branch_from_the_base_commit_and_locks_it`;
`--end-of-options` → only `GitCommandsTests` (behaviourally `^{commit}` is always appended, so no option can match); tidy-up
block compare, recorded-prefix compare, link check, empty-file check → `LeftoverTidyTests` (four tests); pending-workspace
sweep → `A_crash_between_worktree_and_thread_is_cleaned_at_start`; Keep calling remove →
`Deleting_with_keep_leaves_both_and_the_sweep_leaves_them`, `The_old_delete_keeps_the_worktree`; `NotYours` →
`A_folder_owned_by_someone_else_is_not_yours`; removal with threads → `A_project_with_threads_cannot_be_removed`.

AC mapping, stream A's part (section 12's names, as built): AC-1 `ProjectTests` (`Opening_a_folder_lists_the_project_and_it_survives_a_restart`,
`Opening_the_same_folder_twice_selects_the_existing_project`, one per refusal, `Removing_a_project_touches_no_file`,
`A_project_with_threads_cannot_be_removed`, the Missing tests); AC-2 Git `Adding_a_worktree_makes_the_branch_from_the_base_commit_and_locks_it`,
`A_hostile_config_runs_nothing`; Engine `A_worktree_thread_records_its_workspace_with_the_thread`,
`A_crash_between_worktree_and_thread_is_cleaned_at_start`, `A_failed_worktree_keeps_the_draft_and_makes_no_thread`,
`The_header_shows_the_branch_and_names_the_base`; AC-3 `A_checkout_thread_runs_in_the_project_folder`, and Z-1's
`The_tidy_up_removes_only_listed_entries_that_were_absent_and_are_empty`, `The_exclude_block_is_stripped_only_when_byte_identical`
(Core, `LeftoverTidyTests`); AC-6 `Deleting_with_remove_removes_the_worktree_and_branch`,
`Deleting_with_keep_leaves_both_and_the_sweep_leaves_them`, `An_interrupted_removal_finishes_at_start`, `The_old_delete_keeps_the_worktree`,
`The_prompt_names_the_branch_and_warns_about_changes_and_commits`; Git `Removing_a_dirty_worktree_with_force_and_deleting_its_branch`;
AC-7 `A_folder_that_is_not_a_repository_offers_my_checkout_only`, `Without_git_every_project_offers_my_checkout_only`; Git
`A_dubious_ownership_repository_is_unsupported`. Logging (section 10): `No_project_path_or_name_reaches_a_log`,
`No_branch_or_worktree_path_reaches_a_log`, `No_path_branch_or_git_output_is_logged`.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | Project paths, branch names and the contents of the user's own repositories are read by agents and stored in events and blobs |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | Files in the user's projects (code, possibly secrets in them) reach the agent and through it Anthropic |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | Yes | Worktrees and branches are created in the data folder and removed on thread deletion only if the user agrees |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | Same processor and CLI call; git runs locally and Saffron does not fetch or push |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is inferred |

**Result:** PIA: [docs/privacy/0001-architecture-plan.md](../privacy/0001-architecture-plan.md)

PIA 0001 assesses project file contents, diffs and worktrees; no second assessment is opened. Its Data rows for 2c
(`project`, `thread_workspace`, worktrees, the `saffron/…` branches in the user's repository, the `workspace` event, the
pending workspace record) and its Anthropic entry were made real with file and line in the review fixes (2026-12-01).
Infosec review is required (any Yes).

The answers stand. The design narrows two exposures: `CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS` keeps branch names and
commit subjects out of the provider's context unless an agent reads them (O-13), and the `Repository` verdict keeps
`.git/config` (which can hold a token in a remote URL) away from file tools. It widens two, both under Q2: in My checkout
the user's uncommitted files reach the agent, and (X2c-I8, R-042) a Glob listing there can send the **names** of paths
under `.git/` (branch, ref and hook names, object ids) to Anthropic; no git file's content is sent.

## 14. Privacy rows this slice makes real

For [PIA 0001](../privacy/0001-architecture-plan.md)'s Data table and
[`data-inventory.md`](../privacy/data-inventory.md), written by the engine developer at integration with file and
line, replacing `unverified`:

- **Project path and name** (existing row, `unverified` → real): `project` table; plus device, inode, position,
  time added. Class internal; the path holds the login name. Kept until the project is removed (`RemoveProjectAsync`,
  which also removes the project's draft). Never logged (M-C6, the log canary).
- **New row, thread workspace** (confidential: the branch is made from the thread's title): `thread_workspace`
  (kind, paths, branch, base ref and commit). Deleted with the thread (cascade).
- **New row, worktrees** (confidential: a full checkout of the user's repository plus the agent's changes):
  `<data>/worktrees/<project>/<thread>/`, 0700 above it. Kept until the thread is deleted with **Remove**; with
  **Keep**, until the user removes it (it stays in the data folder and outlives the thread: the retention change
  of Q3).
- **New row, branches and worktree records in the user's repository** (confidential): `refs/heads/saffron/…` and
  `<common>/worktrees/<thread>/` (which holds the data folder's path). Removed with Remove; kept with Keep; left in
  a moved repository.
- **New row, pending workspace** (internal): `setting` `workspace.pending.<thread>` for the length of one creation.
- **Pending deletion** (existing row): gains the worktree record and the choice.
- **New row, the preflight canary** (internal, no user data): `provider/preflight/canary/`, Saffron's own throwaway
  repository, deleted at the end of every preflight.
- **Thread working folder** (existing row): for project threads, the user's own folder (My checkout) or the
  worktree; agent writes land there. CLI placeholders in a project: per V2c-2.
- **Events** (existing row): new `workspace` event (kind, branch, base ref and commit, never shown in the event
  log panel beyond its kind); file contents of the user's repositories in tool results (as 2a's rows).
- **CLI temp folder** (existing row): for My checkout threads named after the project's path and shared by them;
  left when a thread is deleted (R-041).
- **Logs** (existing row): project ids, counts, codes, git versions and timings; never a path, name or branch.
- **Processors, Anthropic:** in My checkout, the names of paths under `.git/` a Glob lists (X2c-I8, R-042; not contents);
  file contents of the user's repositories in tool results; with O-13, no git status
  snapshot.

## 15. Risks this slice adds or changes

New rows for the register (Open, owner Gareth Hughes, review pending), to be added at build:

| ID | Risk | L | I | Treatment in 2c |
|---|---|---|---|---|
| R-032 | Saffron runs git, unsandboxed, on a repository whose own config can name programs (`core.fsmonitor`, hooks, filters, includes) | Medium | High | Environment from nothing; override pairs for every key that runs a program in the commands Saffron uses; local filter drivers neutralised; no hooks; no transport (section 3.2); V2c-7 per git version in CI (`A_hostile_config_runs_nothing`). Residual: a key a later git adds; programs in the user's own global config; a distribution git older than its version number says |
| R-033 | The CLI runs git itself in the project, possibly outside its sandbox, with the repository's config | Medium | High | The same override pairs in the CLI's environment (section 5.5); V2c-5 records each call. Residual: a CLI git call that clears its environment |
| R-034 | An agent plants code the user's own git or tools run later: hooks or config in the shared `.git`, `config.worktree`, a tracked hooks folder (`.husky`), `Makefile` or scripts | Medium | High | Read-only git dirs for commands (`denyWrite`), file tools out of git folders, the CLI's own protection of `hooks` and `config`, a tree hooks folder protected in My checkout (section 5.4). Residual: tracked content on a worktree branch, reviewed in the diff before it is merged; whether `denyWrite` wins is V2c-1 |
| R-035 | My checkout edits the user's real files beside their uncommitted work, with no snapshot until 2d; two threads can edit one checkout at once. On CLI 2.1.333 no command can run there at all (Z-3) | Medium | Medium | Not the default; warning in the location list (also that commands don't run, Z-3); every command asks; git dirs read-only; commit and push refused (O-10, O-15); the CLI's `config.lock` failure ends the turn `SandboxCheckoutGit` pointing to New worktree. Residual: a file edit overwrites uncommitted work with no undo until 2d; a later CLI that fixes Z-3 makes commands run there, which M-C2 and M-C5 see |
| R-036 | The isolation canary only proves that what it plants did not load; a CLI version that reads a new project file passes; `CLAUDE.md` has no token-free signal in `init` | Medium | Medium | Positive control per tested version with the named signals of section 7.5 (M-C5, Z-2); untested versions must pass the canary before use; `CLAUDE.md` and rules by an `IN_OPEN` watch (tier 2). Residual: an untested version reading a file the canary lacks; the plants that never fired even with isolation removed (ancestor `settings.json`, `.env`, `.env.local`, bunfig preload, Stop and PreToolUse hooks) have no positive control |
| R-037 | Worktrees cost a full checkout each and persist when kept; a slow checkout blocks the start of a thread; `.git/worktrees/<thread>` in the user's repository names the data folder | Medium | Low | 120 s ceiling with a refusal; kept worktrees are the user's choice and are unlocked; removal through git only for Saffron's own entries, never a repository-wide prune |
| R-038 | Branch names made from thread titles put task words into the user's repository refs, and into a remote once pushed (slice 5) | Medium | Low | At most 32 characters of the title, `saffron/` prefix; renaming at publish is slice 5's (O-5) |
| R-039 | The CLI leaves its empty placeholders as untracked files in a worktree, makes empty entries in the user's git dir, and appends a block to `<git dir>/info/exclude` at every start in a main checkout (V2c-2, Z-1); the tidy-up could delete an empty file or folder an agent made on purpose | Medium | Low | After-turn tidy-up from a fixed list of the CLI's entries, only those absent before the turn and still empty, never links; the `exclude` block stripped only when byte-identical to the recorded one after the recorded bytes, else left and logged (section 5.2 point 3). Residual: a CLI version that writes a new entry or a different block (left in place, `exclude_changed`; the canary's `wrote_files` fails that version) |
| R-040 | A project moved while it has worktree threads leaves those worktrees' git links broken and their branches out of reach | Low | Low | Missing state, deletion falls back to the folder only and says the branch stays; re-locating with `git worktree repair` is a later slice (O-9) |
| R-041 | My checkout threads share the CLI's temp folder and its `~/.cache/claude-cli-nodejs/<slug>` folder (outside `CLAUDE_CONFIG_DIR`, Z-5), named after the project's path; neither is deleted with a thread | Medium | Low | Left in place and recorded; deleted with the last such thread is a later refinement. For Scratchpad and worktree threads both are deleted with the thread |

Changed rows:

| ID | Change |
|---|---|
| R-003 | Treatment as built: the hub's guard with its precise "refuse when unsure" (section 6.2) for every thread, the CLI's deny rules, read-only git dirs and no network for commands; the textual layers are bypassable by a script or a variable, the sandbox layers are not (while commands have no network, O-11) |
| R-004 | Re-checked per CLI version by the canary preflight (section 7); worktree and checkout forms both |
| R-014 | My checkout makes the project folder the writable folder of commands; `TooBroad` refuses the home folder and `~/.claude` as projects |
| R-017 | Unchanged by worktrees (their session folders hold the thread id); a third per-folder location, `~/.cache/claude-cli-nodejs/<slug>/mcp-logs-*`, deleted with Scratchpad and worktree threads (Z-5); widened for My checkout (R-041) |
| R-026 | The placeholder checks of 2a stay for the Scratchpad; in a project they are replaced by the canary's `.env` and `bunfig.toml` plants and the link check (section 5.2) |
| R-031 | A worktree's common dir and a checkout's `.git` are added to what commands may not write |

## 16. Alternatives considered

- **A local clone per thread instead of a worktree** (`git clone --local`, its `.git` inside the thread's folder).
  The CLI's sandbox would protect it as an ordinary in-folder `.git`, and the user's own `.git` would never be bound
  into the sandbox. Rejected: the brief and plan name worktrees; the thread's branch would not be in the user's
  repository until Saffron fetched it across; hard links make it cheap but its refs drift from the user's.
- **A sparse worktree without `.claude/`, `CLAUDE.md` and `.mcp.json`** (the plan's D-4 option). Not needed: S3(d)
  passed, and the canary re-checks it; it would also hide those files from a task about them.
- **Ignoring the global and system git config too** (`GIT_CONFIG_GLOBAL=/dev/null`, `GIT_CONFIG_NOSYSTEM=1`).
  Rejected for 2c (O-3 b): Git LFS, `core.autocrlf` and the user's excludes would stop working in worktrees, for no
  gain against an untrusted repository, whose config is local.
- **`worktree add --no-checkout` and Saffron filling the folder itself.** Avoids hooks and filters at creation, but
  every way to fill it (`checkout-index`, `read-tree -u`) runs the same filters; the override pairs are simpler.
- **The full CLI-style pin for git** (stored pin, preflight, tested versions). Rejected (O-2): git holds no secret
  in 2c and Saffron's use of it is a handful of fixed commands; the identity check per spawn and the hash at resolve
  give the property that matters.
- **Agents with no git at all in a worktree** (O-1 b). The fallback if V2c-1 shows `denyWrite` cannot narrow the
  CLI's worktree allowance.
- **A token-holding canary turn in the preflight.** Rejected (O-4 b): the preflight carries no credential and no
  user data by design (feature 0002, section 2.5); a model's answer is not a reliable signal; it would cost usage
  and send the canary to the provider on every new version.
- **A shell parser that agrees with bash in full, to refuse only real commits.** Rejected as 2b rejected one for
  rules: the guard's scope is narrow (mentions of git) and it refuses what it cannot prove; the sandbox is the lock.

## Open Questions

The owner chose to run without stopping: each question has a recommendation, taken on his behalf and **pending
review by Gareth Hughes**.

**O-1 What may an agent's commands do with git?**
- *(a) Read only:* `denyWrite` on the git dirs. Consequence: `status`, `log`, `diff`, `show`, `blame` work; nothing
  can write the repository (commit, branch, stash, tag, refs); hooks and config are out of reach three ways.
- *(b) No git:* the common dir hidden from the sandbox. Consequence: the agent cannot read history in a worktree;
  needs a way to stop the CLI binding it (none documented).
- *(c) The CLI's default:* writes to the shared `.git` except `hooks` and `config`. Consequence: an agent can move
  the user's other branches and write `config.worktree`; commits are stopped only by text rules.
- **Recommendation: (a)**, (b) if V2c-1 shows (a) cannot be had.
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-2 How is git found and pinned?**
- *(a) Light:* found at every start and by Check again, the CLI's owner and mode refusals, a version floor, a hash
  in memory, identity checked before every spawn; nothing stored.
- *(b) As the CLI:* stored pin, preflight, tested versions. Consequence: more code and a "Not a tested version" state
  for a program with many distribution builds.
- *(c) PATH each time.* Consequence: an agent-writable PATH entry could change the program Saffron runs.
- **Recommendation: (a).**
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-3 Which git configuration does Saffron's own git trust?**
- *(a) System and global, with override pairs and local filter drivers neutralised* (section 3.2). Consequence: git
  behaves as in the user's terminal for LFS and line endings; a repository's own config runs nothing.
- *(b) None:* global and system ignored too. Consequence: LFS files come out as pointers; line-ending settings are lost.
- *(c) All, as a terminal does.* Consequence: a hostile repository runs code when Saffron makes a worktree.
- **Recommendation: (a).**
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-4 How does the preflight check isolation?**
- *(a) No token:* three runs, the signals of 7.3; the model-visible half by hand per tested version.
- *(b) With the user's token:* one more turn asking the model about the canary. Consequence: usage on every new
  version, the canary sent to the provider, the credential in the preflight, and a model that may not answer reliably.
- **Recommendation: (a).**
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-5 How is a worktree's branch named?**
- *(a) `saffron/<slug of the title>-<6 hex>`.* Consequence: readable in `git branch`; up to 32 characters of task
  words in the repository's refs.
- *(b) `saffron/<thread id, 8 hex>`.* Consequence: no task words; unreadable.
- *(c) Typed by the user in the composer.* Consequence: a field the frame does not have.
- **Recommendation: (a).**
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-6 Which base is offered first?**
- *(a) The branch checked out in the main checkout;* local branches, then remote-tracking ones, newest first.
- *(b) The remote's default branch* (`origin/HEAD`). Consequence: may be stale, since Saffron never fetches.
- **Recommendation: (a).**
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-7 What does the delete prompt offer for a worktree thread?**
- *(a) Three buttons:* Delete thread and worktree; Delete thread, keep worktree; Cancel; with warnings.
- *(b) A checkbox "Also remove the worktree and branch", on by default.* Consequence: one click deletes uncommitted work.
- **Recommendation: (a).**
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-8 Removing a project that has threads?**
- *(a) Refused until its threads are deleted.* Consequence: several steps for a busy project; no mass deletion by one click.
- *(b) Removes its threads too, with one prompt for all their worktrees.*
- **Recommendation: (a)** for 2c.
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-9 A project that moved or vanished?**
- *(a) Missing state; Remove from list; re-locating later.*
- *(b) Re-locate now:* pick the new folder, verify it is the same repository, `git worktree repair`.
- **Recommendation: (a).**
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-10 Do file edits ask in My checkout?**
- *(a) As in a worktree:* allowed inside the folder by the fixed rule. Consequence: no undo until 2d's snapshots; the
  user chose the place knowingly.
- *(b) Every Edit and Write asks.* Consequence: a card per edit, with no frame for an edit card, and an Always allow for
  edits that 2b's rule store does not hold.
- **Recommendation: (a)**, with the warning sentence (DQ-57) and R-035.
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-11 Network for commands in a project?**
- *(a) None, as in 2b.* Consequence: `npm install` fails; push and pull requests are impossible by any spelling.
- *(b) An allow-list of package registries.* Consequence: installs work; the list must never include the forge.
- **Recommendation: (a)** in 2c; (b) or a per-domain card before slice 4, with R-003 revisited.
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-12 Where is the base shown after the thread starts?**
- *(a) As the frame: `<branch> · worktree`,* the base in the accessible name and the event.
- *(b) `<branch> · worktree from main`* in the chip. Consequence: departs from the frame.
- **Recommendation: (a)**, asking the designer (DQ-49).
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-13 Remove the CLI's git instructions and status snapshot?**
- *(a) Yes* (`CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS=1`). Consequence: the model is not told to commit; branch names and
  commit subjects are not sent unasked; the agent runs `git status` itself when it needs it.
- *(b) No.*
- **Recommendation: (a).**
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-14 The CLI's placeholders in a project** (only if V2c-2 shows it makes them there).
- *(a) Tidy after each turn* the names that were absent before and are still empty regular files.
- *(b) Leave them.* Consequence: untracked empty `.env`, lock files and `bunfig.toml` in the user's checkout.
- *(c) Add them to `.git/info/exclude`.* Consequence: Saffron writes the user's git folder.
- **Recommendation: (a).**
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**Owner item from the checks (Z-3):** on CLI 2.1.333 no command can run in a My checkout thread (the CLI's own
`bwrap` setup fails on `.git/config.lock`); adopted as a `SandboxCheckoutGit` failure pointing to New worktree,
pending review by Gareth Hughes, who may prefer to hide My checkout until a CLI fixes it, and to report it upstream.

**O-15 Two My checkout threads on one project at once?**
- *(a) Allowed; nothing locks the folder in 2c.* (b) Send refused while another is working.
- **Recommendation: (a)**, with slice 5's running cap as the place to revisit.
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

### For the designer

Numbers continue from DQ-47 (feature 0003). None blocks the build: each has the minimal state given. To be copied
into the Saffron collection's designer-questions note.

- **DQ-48** What opens from the project, location and base chips (DQ-8): minimal, a list under the chip (section 9.2).
- **DQ-49** The base once the thread has started: the Main frame's chip shows only `<branch> · worktree`.
- **DQ-50** The delete prompt for a worktree thread: three buttons and up to two warnings (section 4.5).
- **DQ-51** A project whose folder is missing: the row and the composer's sentence.
- **DQ-52** Removing a project from the list: where the action lives; refused while it has threads.
- **DQ-53** A folder that is not a repository, git not found, git not safe to run: the chip with no chevron, the
  sentence, and the Git line on the Providers card (DQ-3's "git missing").
- **DQ-54** "Making a worktree…" while a large checkout runs.
- **DQ-55** A folder that cannot be opened as a project: one sentence per refusal.
- **DQ-56** The Providers card when the isolation canary fails ("A project's Claude files would load with this version").
- **DQ-57** My checkout's warning in the location list ("The agent edits your files directly. Nothing is kept to undo
  it yet. Commands don't run here with this Claude Code version.", the last sentence from Z-3).
- **DQ-58** A refused git command's row: the tail is the message (section 6.2); no card.
- Still open and touched: **DQ-6** (Ctrl+O), **DQ-7** (button states), **DQ-8**.

From the UI build (stream C), each with the minimal state built:

- **DQ-59** Where Open folder sits when there is no project (built: under the Scratchpad rows, with no PROJECTS label),
  and whether WsNew, which draws none, has it.
- **DQ-60** Where a refused folder is said and for how long (built: one line under Open folder until the next pick).
- **DQ-61** Which way a chip's list opens: the row is at the window's foot (built: under the chip, pushing the composer
  up; closed by Escape, a choice, the chip again, or a click above the composer).
- **DQ-62** The worktree delete prompt: three buttons, a sentence and two warnings do not fit beside the title (built: a
  band under the header's row, focus on Cancel). A dialog instead?
- **DQ-63** My checkout's header chip: an icon, as the worktree chip has the branch?
- **DQ-64** A chip that cannot be changed (while a worktree is made): its disabled look (DQ-7).

## Decisions

- 2026-12-03, under [ADR 0042](../decisions/0042-what-comes-to-the-owner.md): O-1 to O-15 except O-5, O-10 and O-15, D-1 to D-34 except D-9, D-10 and D-33, Z-2 to Z-6, X2c-A1 to X2c-I11 and the review fixes are **accepted on record**. Z-3 is closed by ADR 0041; V2c-19 (R3-3) is closed by feature 0006 section 6.3. **For the owner:** Z-1, O-5, O-10, O-15, D-9, D-10 and D-33 (what is left in the user's repository and My checkout: item 6); R-042 (item 9); R-032 (item 3); R-033, R-036, R-041 (item 5). V2c-18 is a run with the owner's token, not a decision. See the [owner review 2026-12-03](../decisions/owner-review-2026-12-03.md).
- 2026-12-03, the owner answered his items: Z-1, O-5, O-10, O-15, D-9, D-10 and D-33, what is left in the repository, accepted (item 6); R-042 accepted (item 9). See the [owner review 2026-12-03](../decisions/owner-review-2026-12-03.md#answers-2026-12-03).
- Gareth Hughes, 2026-12-01: brief accepted, "Accept, run overnight-style".
- New worktree is the default location; My checkout is offered as the frame draws it (brief
  default, accepted with the brief).
- Refuse `git commit`, `git push` and `gh pr` when unsure (brief default, accepted with the brief).

Settled earlier and relied on, not reopened: ADR 0012 (the app runs git; agents never commit or push; worktrees);
ADR 0005 (the data folder; Saffron never reads a project's `.claude/` or `.mcp.json`); the 2b contract, bridge and
permission engine (ADRs 0023 to 0026); S3(d) and D-4 closed; the 1 px Linux tolerance (ADR 0015).

Taken by the architect on the owner's behalf. **All pending review by Gareth Hughes.**

| # | Decision | Why | Departs from |
|---|---|---|---|
| D-1 | Projects in a `project` table; a thread's place in `thread_workspace`; migration `0004_projects.sql` (section 2.1) | Typed and cascaded | The plan's `thread.workspace_json` |
| D-2 | A project is a resolved folder path; refused when not the user's, too broad, Saffron's data, or already open (2.2) | A My checkout agent's writable folder must be bounded | Nothing |
| D-3 | `IFolderPicker` in Contracts; `Gtk4FolderPicker` in `Saffron.Platform.Linux` over `Gtk.FileDialog` (2.2) | MAUI has no folder picker; the backend's Essentials has none either | Nothing |
| D-4 | Removing a project is refused while it has threads and touches no file (O-8) | AC-1; no mass deletion | Nothing |
| D-5 | A moved or missing project is shown Missing; Remove only; no re-locate (O-9) | Small and honest | Nothing |
| D-6 | New project `Saffron.Git` (references Core); the only place git arguments appear | The plan's row; one place to review | Nothing |
| D-7 | Git found at every start, refused like the CLI, version 2.35.2 or later, hashed in memory, identity checked before every spawn; nothing stored (O-2) | Git holds no secret in 2c | The CLI's pin weight |
| D-8 | Saffron's git: environment from nothing; override pairs; local filter drivers neutralised; hooks off; no transport (O-3, section 3.2) | The repository is untrusted and Saffron's git is unsandboxed | Alternative F's "hooks as in a terminal", for 2c |
| D-9 | Worktrees at `<data>/worktrees/<project>/<thread>/`, locked with reason `saffron`, from the base's commit sha | The plan's location; no race on the base | Nothing |
| D-10 | Branch `saffron/<slug>-<6 hex>` (O-5) | Readable, unique, findable | Nothing |
| D-11 | Base list: local then remote-tracking, newest first, 200; default the main checkout's branch (O-6) | What the user is on | Nothing |
| D-12 | Pending record before `worktree add`; thread and workspace in one transaction after; start-up clean-up of orphans | No orphan worktree after a crash | Nothing |
| D-13 | A thread is created only after its worktree exists; failure keeps the draft | "Created when the first message is sent" | Nothing |
| D-14 | A project opened at a subfolder of a repository: worktree of the whole repository, the agent in the same subfolder | Natural for monorepos | Nothing |
| D-15 | Delete prompt with three answers and warnings; the old `DeleteAsync` keeps; Keep unlocks and leaves both; the sweep never removes a kept worktree (O-7) | AC-6; no accidental loss | Nothing |
| D-16 | Removal through git for Saffron's own entry only; never a repository-wide prune | The user's other worktrees are theirs | Nothing |
| D-17 | `FolderToolPolicy` with three kinds; a new `Repository` verdict refuses every file tool in a git folder, reads included | `.git/config` can hold a token; git is for git | 2a's single policy |
| D-18 | In a project, the CLI's placeholder names are the project's files: no "empty" check, no deny rules for them; links refused for `.claude`, `.git`, `node_modules`, `.mcp.json`; the canary checks the CLI does not read them | `package.json` must be editable | 2a's F1 and C2, for projects only |
| D-19 | Agents get read-only git: `denyWrite` on the git dir, common dir and a tree hooks folder (O-1) | Nothing written to the user's repository by a command | The CLI's worktree allowance |
| D-20 | A `core.hooksPath` inside the tree is write-protected in My checkout | The user's next commit would run it | Nothing |
| D-21 | Contract v6: `CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS`, git override pairs, `GIT_OPTIONAL_LOCKS=0`, `GIT_TERMINAL_PROMPT=0`; the project policy; `denyWrite`; the three git deny rules for every thread (section 5.5) | Sections 5 and 6 | Amends 0023's contract |
| D-22 | Before-spawn checks: folder exists and resolves, worktree link names its own administrative folder, protected folders exist (5.6) | A worktree removed or replaced by hand | Nothing |
| D-23 | `GitGuard` in the permission engine, before thread rules, in every thread, with section 6.2's definition of "unsure" | AC-5, precisely | Nothing |
| D-24 | The refused set: commit-making and publishing subcommands and every `gh` (6.2 step 3) | ADR 0012: agents never commit or push | Nothing |
| D-25 | Also refused as unsure: an unreadable command word and `eval` | They hide the program | Nothing |
| D-26 | Isolation preflight: three token-free runs, the signals of 7.3, failure blocks the version and its override (O-4) | AC-4, 0019 | Adds to 0020 point 7 |
| D-27 | The canary's `.env` and settings `env` read through the bridge's `/proc/<pid>/environ` (names only) | The CLI passes its environment to the bridge (V2b-7) | Nothing |
| D-28 | `CLAUDE.md`'s signal chosen by V2c-3's tiers; manual per tested version otherwise | No token in the preflight | Nothing |
| D-29 | A preflight without git passes without the worktree run and records it; a worktree thread waits for one with git | Scratchpad users need no git | Nothing |
| D-30 | Header chip `<branch> · worktree` / `my checkout`; base in the accessible name (O-12) | The frame | AC-2's wording, sharpened |
| D-31 | Chip lists as minimal overlays (DQ-48) | No frame | Nothing |
| D-32 | Never logged: project paths and names, worktree paths, branch and base names, git's output | Personal data | Nothing |
| D-33 | My checkout edits run without asking (O-10); no lock on a checkout (O-15); no network (O-11) | Consistency with 2b; small slice | Nothing |
| D-34 | A Git line on the Providers card with Check again | Somewhere to say "not found" | Nothing |

### Departures (from the pre-build checks, section 11.1; adopted, all pending review by Gareth Hughes)

The owner chose to run the cycle without stopping (2026-12-01): Z-1 to Z-6 are adopted and written into the sections
they touch. Z-1 and Z-3 were stop conditions.

| # | What is built | Instead of | Why |
|---|---|---|---|
| Z-1 | After each turn in a project, the adapter tidies from a fixed list of the entries the CLI creates (`CliLeftovers`: its placeholders in the working folder; its mount-point entries in the git dir, common dir and `worktrees/<id>/`), removing only those absent before the turn and still empty, never links; it strips the CLI's trailing block from `<git dir>/info/exclude` only when the file is the recorded bytes followed by copies byte-identical to the recorded block, else leaves it and logs 4024 `exclude_changed`; a pending record tidies a turn cut short at the next start; the canary's `wrote_files` allows exactly this list. A linked `.claude` stays refused (5.2 point 2) | Section 5.2 point 3's conditional tidy-up of placeholder names only, and "stop if the CLI changes an existing file" | V2c-2: at every start in a main checkout the CLI appends a 276-byte block to `info/exclude`, and in both kinds makes empty entries in the git dir, unsandboxed (so `denyWrite` cannot stop it); placeholders show untracked in a worktree; the CLI writes through a linked `.claude` |
| Z-2 | `CLAUDE.md` and rules by tier (2), an `IN_OPEN` watch on the four canary `CLAUDE.md` files and the rules file only (7.3); the positive control also drops `disableAllHooks`, `CLAUDE_CODE_DISABLE_CLAUDE_MDS` and `--disable-slash-commands`, and must fire the named signals of 7.5; the other plants stay as guards without a positive control | Tier chosen later; "every signal" in the positive control | V2c-3: `CLAUDE.md` shows in no `init` field without a token; each of the three still holds alone; the ancestor `settings.json`, `.env`, `.env.local` and bunfig preload never load even with everything removed; 2.1.333 opens settings files under the contract without applying them |
| Z-3 | The adapter recognises "bwrap: Can't create file at …/.git/config.lock" in a Bash `tool_result` and ends the turn with the new failure kind `SandboxCheckoutGit` (`sandbox_checkout_git`, not retryable), card: "Claude Code can't run commands in your own checkout with this version. Start a New worktree thread to run commands." My checkout stays offered for file-only work; its warning says commands don't run (4.2, DQ-57). Owner item (Open Questions) | Commands running sandboxed in My checkout | V2c-4: on 2.1.333 the CLI's own `bwrap` options bind `.git` read-only then `/dev/null` over the missing `config.lock`, so every sandboxed command in a main checkout fails before it starts, with or without Saffron, independent of Y-1 |
| Z-4 | The `Repository` verdict also reads a Glob or Grep pattern naming `.git`; the listing check refuses results naming a path in a git folder (5.1) | A path check only | V2c-15: Glob `**/config` listed `.git/config`, Glob `.git/**` the git dir, Grep with `path: .git` read it |
| Z-5 | Thread deletion also deletes `~/.cache/claude-cli-nodejs/<slug>` for Scratchpad and worktree threads; My checkout's is shared and left (4.4, 4.5; R-017, R-041) | Two per-folder locations | V2c-13: a third per-folder folder, outside `CLAUDE_CONFIG_DIR`, in every run |
| Z-6 | `Gtk4FolderPicker` calls `SelectFolderAsync(parent)` with the main window as parent; nothing cancels it from code (2.2) | A cancellable dialog | V2c-11: GirCore 0.8.1 has no `Gio.Cancellable` overload. The real-path check stays owed (`owner-run-2c.sh --dialog`) |

### Departures from the UI build (stream C; all pending review by Gareth Hughes)

| # | What is built | Instead of | Why |
|---|---|---|---|
| X2c-C1 | The Git line is drawn under the provider cards from an interim UI-side source, `Saffron.UI.Settings.IGitLineSource` (`CheckAsync` → `GitLineStatus(GitLineState, Version)`); the fixtures supply one (Ready, 2.53.0), the engine head none, so it is not drawn there yet. **Needed at integration:** a Contracts member over stream A's `IGitTool.Availability` / `ResolveAsync`, for example `IProviderSettings.CheckGitAsync(CancellationToken) → Task<GitCard>` with `GitCard(GitState State, string? Version)` and `GitState { Ready, NotFound, NotSafe, Changed }`; the head then adapts it to `IGitLineSource` or the view model takes it directly | On the CLI's card (9.6, D-34), fed by the engine | The frozen Contracts carry no git state. Git is the app's, not a provider's, so it sits under the cards |
| X2c-C2 | A chip's list opens under the chip inside the composer's column and pushes the composer up; a click above the composer closes it, a click elsewhere does not | An overlay closed by any click outside (9.2) | MAUI has no popup on this backend; the frame's row is at the window's foot. DQ-61 |
| X2c-C3 | Open folder is always drawn, as the list's last row, with or without a project and on WsNew too | Main's row under the projects | It is the only way to add the first project. DQ-59 |
| X2c-C4 | The confirmation opens at once as the plain one and becomes the worktree prompt when `DescribeDeletionAsync` answers; every delete but "Delete thread and worktree" sends Keep; both delete buttons use the danger ghost class. It is a band under the header's row, not in it, and focus moves to Cancel when it opens | The inline confirmation in the header row (9.4) | No wait on a key press; a quick Delete thread keeps the worktree (AC-6's safe answer). In the row, the three buttons and warnings covered the title; and with Delete hidden, GTK moved focus to "Delete thread and worktree", where a stray Enter would remove it. DQ-62 |
| X2c-C5 | Geometry compares, beyond the slice 1 boxes, `button:New worktree` and `button:main` (WsNew) and `button:Open folder` (Main). The header path and chip, "in a", "from" and the side panel's project rows are reviewed by eye in the captures | 9.7's list | The reference geometry has no box for a span without a label or for a row that is not a button; the renders are not re-made |
| X2c-C6 | Remove from list follows `ProjectRow.CanRemove` alone | Also counting the threads | The engine's answer is the rule (O-8); counting again could disagree |
| X2c-C7 | The project chip keeps the project's name as its accessible name; the base chip is "Base branch: <name>"; a list's choice is "<label>, current" and My checkout's includes its warning | Unstated | Slice 1's driver finds the chip by the name; a bare "main" says nothing |
| X2c-C8 | Test fakes: `FakeWorkspaceService` labels a project's form with its name, `FakeThreadService.PlacedStartsWaitFor`, `TestKeyboard` records handlers and presses; `xinput.py` gains Up and Down | Step 0's fakes as they were | To drive and test the new behaviour; no Contracts change |

## ADRs this design needs

For the `decision-log` skill, once the owner has reviewed O-1 to O-15 and D-1 to D-34. Written 2026-12-01 as
Proposed, pending review by Gareth Hughes: items 1 and 5 are [0027](../decisions/0027-projects-and-worktrees.md),
2 is [0028](../decisions/0028-saffron-runs-git-against-untrusted-repositories.md) (with review fixes A1 to A3),
3 is [0029](../decisions/0029-slice-2c-spawn-contract-and-isolation-canary.md) (contract 8, Z-1 to Z-5, the canary,
infosec's conditions), 4 is [0030](../decisions/0030-git-guard-refuses-commit-and-publish.md) (the positive list of
review rounds 1 to 4). Items 6 and 7 were done at build and review (risk register R-032 to R-042; `AGENTS.md`).

1. **New ADR, projects and workspaces** (D-1 to D-5, D-9 to D-16, D-30, D-31): amends
   [0005](../decisions/0005-app-data-sqlite-and-saffron-files.md) (the data folder's `worktrees/`, the `project` and
   `thread_workspace` tables) and [0011](../decisions/0011-thread-model.md) (where a thread runs; deletion with a
   worktree).
2. **New ADR, how Saffron runs git** (D-6 to D-8, D-34): refines [0012](../decisions/0012-git-snapshots-and-publish.md):
   `Saffron.Git`, the light pin, the environment and override pairs, the filter scan, hooks off for 2c.
3. **New ADR, the 2c spawn contract and the agent in a project** (D-17 to D-22, D-26 to D-29): amends
   [0023](../decisions/0023-slice-2b-spawn-contract.md) and [0020](../decisions/0020-slice-2a-spawn-contract-pin-and-preflight.md)
   point 5 (the preflight's canary runs), and 2a's placeholder decisions for projects.
4. **New ADR, refusing commits and publishing** (D-23 to D-25, O-11): amends
   [0025](../decisions/0025-slice-2b-permissions-and-approval.md) (a fixed rule before thread rules) and records
   R-003's treatment.
5. **Migration note** with 1: `0004_projects.sql`.
6. Register: R-032 to R-041 added; R-003, R-004, R-014, R-017, R-026, R-031 updated (section 15).
7. `AGENTS.md`: Status (2c designed); Open gains the 2c items pending review; "Where code goes" gains `Saffron.Git`
   (the only place git arguments appear) and the folder picker's named file.

## Notes

- Designer questions continue from DQ-47 (feature 0003) and go in the Squirrel Notes note (DQ-48 to DQ-58 above).
  Owner items for the note "Saffron — for Gareth: decisions and things to do": the AppArmor fix (feature 0003, Y-1)
  still blocks every command, and with it V2c-9 through the CLI, M-C3 and the sandbox layers of AC-5; V2c-18 owed;
  Z-3 (no commands in a main checkout on 2.1.333, independent of Y-1) to review and report upstream; Z-1 to Z-6 to review.
- Corrections-log patterns applied: 3 (each enforcing line broken once: section 12); 4 (what a mitigation does not
  cover: sections 3.1, 3.2, 5.3, 5.4, 6.5, 7.5, 15); 10 (cheap confirmation: every unverified claim is a V-check run
  before building, each with a positive control where a check could pass vacuously).
- Things I could not check: any CLI or git behaviour (no shell); whether `denyWrite` narrows the CLI's worktree
  allowance; whether the CLI makes its placeholders in an existing repository; how a loaded `CLAUDE.md` shows with no
  token; the GirCore folder dialog call; whether the privacy guard passes with this document (not run).
- For the developers: `docs/design/README.md` flows A and the Main workspace first, then `WsNew.dc.html` lines 47 to
  98 and `Main.dc.html` lines 47 to 104. Do not `cd`.
