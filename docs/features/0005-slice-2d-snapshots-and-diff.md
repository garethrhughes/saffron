# 0005 — Slice 2d: shadow snapshots and a first diff panel

**Date:** 2026-12-01
**Status:** In Progress. Started on Gareth Hughes's "Continue with 2d" (2026-12-01), in the way slice 2c
ran ("Accept, run overnight-style"): design, build, review and infosec proceed without stopping, and
decisions taken on the owner's behalf are marked pending review. This brief was written from
[decision 0019](../decisions/0019-slice-2-in-four-parts.md)'s 2d row and was not shown to the owner
before the work started: **the brief itself is pending review by Gareth Hughes.**
**Design added** by the architect agent, 2026-12-01: sections 1 to 18, O-1 to O-16, D-1 to D-30, checks V2d-1 to
V2d-16, DQ-65 to DQ-78 (the list has since grown to DQ-85), R-043 to R-050 (since grown to R-053). Written without a shell: every claim about git is cited to git-scm.com or
marked **unverified** with a check in section 13. **One departure from a settled decision:** the snapshots are kept
in a store of Saffron's own in the data folder, not in the user's repository (O-1, D-1; amends
[ADR 0012](../decisions/0012-git-snapshots-and-publish.md)). Everything in the design is **pending review by
Gareth Hughes.**
**Pre-build checks run** by the engine developer, 2026-12-01 ([section 13.1](#131-results-engine-developer-2026-12-01-git-2530-linux)):
V2d-1 to V2d-15 ran on git 2.53.0; no stop condition was hit and O-1's store works as designed. Eight departures,
Z2d-1 to Z2d-8, are adopted and written into the sections they touch, **pending review by Gareth Hughes**. V2d-16
was run by stream C and again at integration (13.1). Still owed: the floor git 2.35.2, cold-cache timings.
**Streams A, B and C integrated and run together** by the engine developer, 2026-12-01
([section 14.1](#141-integrated-run-2026-12-01)): against real git in twenty integrated tests, live against CLI 2.1.333
through the harness, and in the Linux head on real snapshots. Two of stream B's twelve assumptions about the real git
tool did not hold and are fixed. Departures X2d-I1 to X2d-I10, **pending review by Gareth Hughes**.
**Review fixes, round 1** by the developer, 2026-12-01 and 02 ([section 14.2](#142-review-fixes-2026-12-01)): the code
review's R1 to R17 and the infosec audit's F-1 to F-10, each with its test and its mutation result; checks V2d-17 to
V2d-24 (section 13.1). Departures X2d-R1 to X2d-R13, **pending review by Gareth Hughes**.
**Review round 2** by the developer, 2026-12-02 ([section 14.3](#143-review-round-2-2026-12-02)): the reviewer's N2 to
N10 and infosec's G-1 to G-6; checks V2d-25 and V2d-26.
**Step 0 built** by the engine developer, 2026-12-01 ([section 15](#15-workstreams), "Step 0 as built"): the Contracts
additions (frozen), the Core interfaces with placeholders, the store members, the pending migration and the fakes.
Five departures, X2d-0-1 to X2d-0-5, **pending review by Gareth Hughes**; section 9 is corrected to match the code.
**Source:** Manual (slice 2 part d, [decision 0019](../decisions/0019-slice-2-in-four-parts.md))
**Related proposal:** [docs/proposals/0001-architecture-plan.md](../proposals/0001-architecture-plan.md)
(accepted), sections 8 and 11 ("Git inside a workflow"). No new proposal, following features 0001 to 0004.
**Builds on:** [feature 0004](0004-slice-2c-projects.md) (slice 2c) on branch `slice-2c-projects`,
itself on `slice-2b-permissions` and `slice-2a-tools`; none is merged. This branch,
`slice-2d-snapshots-diff`, starts from 2c.

## Summary

After every agent turn in a project that is a git repository, Saffron records the state of the
thread's files as a shadow snapshot, without touching the branch, `HEAD`, the user's index or any
file. A diff panel beside the thread lists the files the thread changed and shows their changes, for
the last turn ("This round") or since the thread began ("Whole thread").

## Background / Motivation

Since 2c an agent edits real code, in a worktree or in the user's own checkout, and the user cannot
see what it changed without leaving the app; in My checkout there is also no record of what the
files were before (feature 0004, R-035). [ADR 0012](../decisions/0012-git-snapshots-and-publish.md)
settles the mechanism: the app runs git itself and writes, after every step execution, a commit
object built with a private index under `refs/saffron/threads/<thread>/<n>`. Diffs, and later "Run
again from here" and the diff a reviewer is given, come from those snapshots. 2d is the last part of
slice 2 ([0019](../decisions/0019-slice-2-in-four-parts.md)): its end is slice 2's end.

## Scope

**In scope**

- A shadow snapshot of the thread's working tree before its first turn (the baseline) and after
  every turn, for threads whose workspace is a git repository (New worktree and My checkout), written
  by `Saffron.Git` under [ADR 0028](../decisions/0028-saffron-runs-git-against-untrusted-repositories.md)'s
  rules: the pinned git, the environment from nothing, the repository's configuration overridden, no
  hook, filter, diff driver or other program from the repository run.
- A `snapshot` event in the thread's event log (plan section 11), and the `git_snapshot` record the
  plan's schema draws (section 8), in a numbered migration.
- A first diff panel, `Main.dc.html`'s right panel: the Changes header, the This round / Whole thread
  switch, the file list with its A, M and D marks, and the unified diff of a file. Opened and closed
  with the header's Diff button and Ctrl+D.
- Bounds: a binary file, a very large file and a very large diff each have a stated, tested behaviour
  ([0017](../decisions/0017-performance-budgets.md)'s 20,000-line budget is the target).
- Snapshot refs removed when the thread is deleted, whichever answer the user gives about the
  worktree and branch.
- The PIA and data-inventory rows this makes real.

**Out of scope**

- The Commit panel, the Commit and Open PR buttons, the "Commits wait for the reviewer" line
  (slice 5). The frame draws them in the same panel; 2d leaves them out and records that as a
  divergence.
- Restoring a snapshot, undo, "Run again from here" (slice 4 and later).
- `thread.diff` handed to a reviewer agent; rounds of a workflow (slices 3 and 4). Until workflows
  exist a round is one turn.
- Syntax colouring in the diff, side-by-side view, editing or staging from the diff, comments.
- The terminal drawer (slice 7). Watching the folder for changes made outside Saffron.

## Acceptance Criteria

- **AC-1** Given a thread in a git repository, when a turn ends (finished, failed or stopped), then
  Saffron writes a snapshot commit of the working tree under `refs/saffron/threads/<thread>/<n>`,
  and the branch, `HEAD`, the user's index and every file in the working tree are byte-for-byte what
  they were. A baseline is written before the first turn.
- **AC-2** A `snapshot` event with the sequence number and the commit is appended to the thread's log
  for every snapshot, and the thread's snapshots are still there after a restart.
- **AC-3** Given a thread with snapshots, when the user opens the diff panel, then it lists each
  changed file with A, M or D and shows the file's changes as added and removed lines; "This round"
  compares the last two snapshots, "Whole thread" the baseline and the last.
- **AC-4** A file the agent created and never added to git shows as added; an ignored file does not
  show; what the user had changed before the thread started (My checkout) is not shown as the
  thread's change.
- **AC-5** Given a repository whose configuration or attributes name a hook, a clean or smudge
  filter, a diff or textconv driver or an external diff, when Saffron snapshots or diffs, then none
  of them runs.
- **AC-6** A binary file, a file over the size bound and a diff over the line bound are each shown
  as the design says (named, not rendered, or cut with a count), and opening a 20,000-line diff
  does not block the UI thread.
- **AC-7** When a snapshot cannot be written (git missing, timed out, the repository broken), the
  turn's own outcome is unchanged, the thread says that changes could not be recorded, and nothing
  about paths or file contents is logged.
- **AC-8** When the user deletes a thread, its snapshot refs are deleted, whether or not the worktree
  and branch are kept.
- **AC-9** Given a Scratchpad thread or a project that is not a repository, then no snapshot is
  written and the panel says why there is nothing to show.
- **End state** (slice 2's own) One agent edits code in a worktree, asks before a command, and the
  diff shows.

## 1. Shape of the slice

The architect had no shell (as in [feature 0004](0004-slice-2c-projects.md)). What git does is quoted from
git-scm.com, read 2026-12-01, and named by page ("git docs, git-update-ref"). What the pages do not settle is
marked **unverified** and has a numbered check in [section 13](#13-checks-to-run-before-building). The code as
built is the truth where it differs from feature 0004; file and line references are to this branch.

What a turn of a project thread does in 2d that it did not in 2c. New in bold.

```mermaid
sequenceDiagram
    participant UI as Changes panel (UI)
    participant CH as ChangesService (Core)
    participant TE as ThreadEngine + SnapshotRecorder (Core)
    participant G as Saffron.Git (git, pinned)
    participant ST as Snapshot store (data folder)
    participant DB as Store (SQLite)
    participant AD as Provider adapter

    TE->>G: **CaptureTreeAsync (before the turn)**
    G->>ST: **private index: diff-files, ls-files, update-index, write-tree**
    G-->>TE: **tree id, skips**
    TE->>G: **WriteSnapshotAsync(n, tree, parent) when it is the baseline or the tree moved**
    G->>ST: **commit-tree, update-ref refs/saffron/threads/<thread>/<n>**
    TE->>DB: **git_snapshot row + snapshot event** [flush]
    TE->>AD: StreamAsync (as 2c)
    AD-->>TE: turn ends; the adapter has tidied the runtime's leftovers (Z-1)
    TE->>DB: step_finished, state_changed [flush] (the turn's outcome is final here)
    TE->>G: **CaptureTreeAsync + WriteSnapshotAsync (after the turn)**
    TE->>DB: **git_snapshot row + snapshot event** [flush]
    TE-->>CH: **a snapshot was written**
    UI->>CH: **ObserveAsync(thread, ThisRound)**
    CH->>G: **ListChangesAsync(from, to)**
    G->>ST: **diff-tree -r -z --raw**
    CH-->>UI: **ChangesReset: files with A, M, D**
    UI->>CH: **ObserveFileAsync(file id)**
    CH->>G: **ReadPatchAsync**
    CH-->>UI: **lines, in batches**
```

```mermaid
flowchart LR
    subgraph App["Saffron process"]
        UI["Saffron.UI: Changes panel"] --> C["Saffron.Contracts (+ Changes)"]
        Core["Saffron.Core: SnapshotRecorder, ChangesService"]
        Git["Saffron.Git: snapshot and diff commands"] --> Core
    end
    subgraph Data["Data folder (0700)"]
        SN["snapshots/<thread>/store.git (bare): refs/saffron/threads/<thread>/<n>, new objects"]
        IX["snapshots/<thread>/index (the private index)"]
        DB["saffron.db: git_snapshot, snapshot events"]
    end
    subgraph Repo["The user's repository"]
        WT["work tree (read)"]
        OBJ[".git/objects (read, through alternates)"]
        UIX[".git/index (copied once, to seed)"]
    end
    Git -- "writes" --> SN
    Git -- "writes" --> IX
    Git -. "reads" .-> WT
    SN -. "objects/info/alternates" .-> OBJ
    UIX -. "copy" .-> IX
```

No project is added and no NuGet package. `Saffron.Contracts` gains a `Changes` folder; `Saffron.Core` a `Changes`
folder; `Saffron.Git` new argument lists and two partial files of `GitTool`. `ReferenceGraphTests` is unchanged.

The largest choice is where snapshots live ([section 2](#2-where-snapshots-live-o-1)). Everything after it is
written for the recommended answer.

## 2. Where snapshots live (O-1)

[ADR 0012](../decisions/0012-git-snapshots-and-publish.md) says "a commit object built with a private index under
`refs/saffron/threads/<thread>/<n>`". The plan's inventory row and this brief's Notes read that as "in the user's
repository". Read against git's documentation, that place has costs the ADR did not weigh:

| In the user's repository, under `refs/saffron/` | Evidence |
|---|---|
| `git push --mirror` sends the refs, and with them the baseline of a My checkout thread, which holds the user's uncommitted and untracked files | "all refs under `refs/` (which includes but is not limited to `refs/heads/`, `refs/remotes/`, and `refs/tags/`) be mirrored to the remote repository" (git docs, git-push) |
| `git log --all`, `gitk --all` and any tool built on `rev-list --all` show one commit per turn per thread | "Pretend as if all the refs in `refs/`, along with `HEAD`, are listed on the command line" (git docs, git-rev-list) |
| `git for-each-ref` lists them; `git clone --mirror` copies them. A plain clone does not | "it maps all refs (including remote-tracking branches, notes etc.)" for `--mirror`; a plain clone "creates remote-tracking branches for each branch" (git docs, git-clone) |
| `git gc` keeps and packs every snapshot into the user's packs while the refs exist; after a thread is deleted its objects stay until pruned, two weeks by default, and only when a `gc` runs | "anything else in the refs/\* namespace" is kept; "Prune loose objects older than date (default is 2 weeks ago…)" (git docs, git-gc). The loose objects also count towards the user's own `gc.auto` threshold of 6700 |
| An agent in **another** thread can read them: its git is read-only, not blind (feature 0004, section 5.3), and in a worktree the common dir is bound into its sandbox. `git cat-file` on a My checkout thread's baseline would show a worktree agent the user's uncommitted files, which the sandbox otherwise hides from it (feature 0004, section 4.4) | Feature 0004, sections 4.4 and 5.3 |
| A repository that moved (R-040) keeps the refs for ever: deletion cannot reach it | Feature 0004, section 4.5 |
| Every snapshot command reads the repository's own config, and tree attributes that convert content cannot be switched off without writing the user's `info/attributes`. (As first written this row also counted "a repository with an `include`, refused by ADR 0028 point 4, gets no snapshots" against this option. **That is not a difference:** as built the store gives none there either. The engine records no git folders for a repository the probe refuses, so its threads take no snapshot at all, section 3.1 and AC-9. What the store changes is only the later case, X2d-A3: an include that appears in the repository's config after the thread started does not stop its snapshots, because no snapshot command reads that config) | ADR 0028; "Git consults `$GIT_DIR/info/attributes` file (which has the highest precedence)" (git docs, gitattributes) |

**Recommended, and taken pending review (D-1): a snapshot store of Saffron's own, one per thread, in the data
folder.** `<data>/snapshots/<thread>/store.git` is a bare repository that Saffron makes. Its
`objects/info/alternates` names the user's `<common>/objects`, so everything already in the user's repository is
borrowed and only new content is stored ("This file records paths to alternate object stores that this object store
borrows objects from", git docs, gitrepository-layout; "New objects will not be written to these directories", git
docs, git, said of the environment variable for the same mechanism). The ref name of ADR 0012 is kept, inside that
store. Snapshot commands run with `--git-dir=<store>` and
`--work-tree=<the thread's work tree>`.

What changes with it:

- **The user's repository gains no object, ref, reflog, index or config change.** `git push --mirror`, `git log
  --all`, `git for-each-ref`, `git gc`, `git clone` and every GUI client see nothing of Saffron's snapshots,
  because there is nothing there. **It does touch one thing: times.** When a
  snapshot meets content the user's repository already holds (a file put back to its committed bytes, a tree that
  equals a committed one), git sets the modification time of the borrowed loose object file, or of the whole pack
  file that holds it, to now (`utimensat`; V2d-14, Z2d-6, pending review by Gareth Hughes). No byte, name or size changes. A backup tool
  that goes by times will look at that pack again.
- **The repository's config is never read by a snapshot or a diff.** The store's config is the one `git init`
  wrote. Only two things come from the tree: `.gitignore` and `.gitattributes`, and the store's own
  `info/attributes` outranks the second ([section 3.2](#32-environment-configuration-and-attributes)).
  Verified by V2d-15: under `strace`, no snapshot or diff command opens the repository's `config`; under its
  git folder they open only `objects/` (and the repository's own `objects/info/alternates`, which git follows: a
  `clone --shared` repository works).
- **Deleting a thread deletes the folder**: refs, objects and the private index go at once, in every deletion path,
  whether or not the repository can still be reached ([section 11](#11-deletion-retention-and-agents)).
- **Agents cannot read snapshots**, their own or another thread's, **by the spawn contract's deny rules, by
  configuration; never run live (R-052, [ADR 0036](../decisions/0036-exception-slice-2d-residual-security-risks.md))**:
  the data folder is `denyRead` for commands and outside the folder for file tools (feature 0004, section 5.5), and
  commands cannot yet run on the owner's machine (Y-1), so the command half has not been seen to hold.
- **Cost:** the store depends on the user's objects staying. If the user rewrites history and `git gc` later prunes
  an object a snapshot borrowed, that snapshot can no longer be read. Git's documentation warns of exactly this for
  `clone --shared` ("these objects may be removed … then the cloned repository will become corrupt", git docs,
  git-clone). Content that existed only in the working tree is always written to the store, so what is at risk is
  content the user committed and then discarded. R-044.

**Consequences for later slices** (the reason this is a decision for the owner):

| Later use | With the store |
|---|---|
| "Run again from here" (slice 4) | Files are restored from the store into the work tree. Snapshots are byte-exact (O-3), so the restore is too. What a snapshot never held (ignored files, nested repositories, files over the bound) is not restored, and the restore must say so |
| The reviewer's `thread.diff` (slices 3 and 4) | `ChangesService` produces it and Saffron hands it over as text. An agent cannot run `git diff` against a snapshot itself; it could not have been given a ref it may read without also reading other threads' |
| The Commit panel (slice 5) | Its file list is "Whole thread" from the store. The commit itself is made by the user's git in the user's repository from the work tree, as the design says. Committing exactly a snapshot's tree would need its objects copied across first (a local fetch from the store); not needed by `WsDone.dc.html` |
| The user inspecting snapshots by hand | `git --git-dir=<data>/snapshots/<thread>/store.git log refs/saffron/threads/<thread>/<n>` works with any git |

The other options, and why not, are in O-1. If the owner prefers ADR 0012's reading, sections 3 to 8 stand except
the git folder named on each command; section 11 and the agent question change, and R-043 grows.

## 3. How a snapshot is made

### 3.1 What it covers

- **Which threads:** a thread whose `thread_workspace` row has a git dir and a common dir: New worktree, and My
  checkout in a repository Saffron could probe (`src/Saffron.Core/Threads/ThreadEngine.Workspaces.cs:113-117`). A
  Scratchpad thread, a folder that is not a repository and a repository ADR 0028 calls unsupported have no git
  dirs recorded and get no snapshot (AC-9).
- **Work tree:** the worktree's root (`WorktreeRoot`, `ThreadEngine.Workspaces.cs:32`), or a checkout's
  `repository_root`.
- **Scope (O-6):** the thread's working folder, given as a literal pathspec relative to the work tree, empty when
  the project is the repository's top. The agent can write nowhere else (feature 0004, sections 5.1 and 5.5), so
  nothing outside it can be the thread's change, and a monorepo's other folders are not read.
- **Files:** tracked files, and untracked files that are not ignored. Ignored files are never read (AC-4).
  "Tracked" means present in the private index, which starts as a copy of the checkout's own index (O-2).
- **Content:** the bytes on disk, with no conversion of any kind (O-3).

### 3.2 Environment, configuration and attributes

ADR 0028's rules hold and are extended, not replaced: the pinned git, an environment built from nothing
(`src/Saffron.Git/GitEnvironment.cs:53`), the fixed pairs, `--no-pager`, an argument list, standard error read only
for a fixed code.

**Additions to the environment** (new parameters of `GitEnvironment.Build`; nothing is inherited):

| Variable | On which calls | Why |
|---|---|---|
| `GIT_INDEX_FILE=<data>/snapshots/<thread>/index` | Every call that reads or writes an index: `read-tree`, `diff-files`, `ls-files`, `update-index`, `write-tree` | "This environment variable specifies an alternate index file. If not specified, the default of `$GIT_DIR/index` is used" (git docs, git). The runner refuses to start one of these five without it. Were it ever missing, the index hit would be the store's own, never the user's: no snapshot command names the user's git folder with a writing subcommand |
| `GIT_AUTHOR_DATE`, `GIT_COMMITTER_DATE` | `commit-tree` | [Section 3.5](#35-the-commit-and-the-ref) |
| `GIT_CONFIG_GLOBAL=/dev/null`, `GIT_CONFIG_NOSYSTEM=1` | Every call on a store (review round 1, infosec F-4, X2d-R3, pending review by Gareth Hughes) | V2d-18: in the user's global config `core.checkStat=minimal` and `core.trustctime=false` made a same-length edit with its old time put back unlisted, and `core.ignoreStat=true` made every later edit of a file unlisted. A store call now reads neither the user's configuration nor the system's ("`GIT_CONFIG_GLOBAL`: Take the configuration from the given files instead from global or system-level configuration", "`GIT_CONFIG_NOSYSTEM`: Whether to skip reading settings from the system-wide `$(prefix)/etc/gitconfig` file", git docs, git; both since 2.32, below the floor). What is read is the store's own config and the pairs. The scans (`config --list`) are not store calls: they read every scope, as facts, and run nothing |
| `GIT_ATTR_NOSYSTEM=1` | Every snapshot and diff call | Z2d-5, pending review by Gareth Hughes: V2d-15 saw every command open `/etc/gitattributes`, the system attributes file, which `core.attributesFile` does not cover. With the variable it is not opened |

**Additional pairs** for snapshot and diff calls (`GitEnvironment.StorePairs`, appended to `FixedPairs`):

| Pair | Why |
|---|---|
| `core.splitIndex=false`, `core.untrackedCache=false` | A seed copied from the user's index may carry either extension; the private index is written plain. A split index would look for `sharedindex.<SHA-1>` in "$GIT_DIR" (git docs, gitrepository-layout), which here is the store |
| `core.autocrlf=false`, `core.safecrlf=false` | Second lock behind `-text` below, and since F-4 a third: the user's global config is no longer read on a store call |
| `core.excludesFile=<the user's own value>` when they set one | The one global key kept on purpose (F-4). The scan of the store reads it from the user's global or the system scope (`ConfigFacts.UserExcludesFile`; the later one wins, as git reads them; never from the store's own scope) and it is handed over as written: git expands a leading `~/` itself (V2d-18). Unset, git looks in its default place, `$XDG_CONFIG_HOME/git/ignore` or `$HOME/.config/git/ignore`, which it finds from the environment and not from a config file, so that still applies with the global config off (V2d-18) |
| `core.attributesFile=/dev/null` | The user's global attributes file plays no part ("in addition to `.gitattributes` (per-directory) and `.git/info/attributes`", git docs, git-config), so a diff looks the same on every machine |
| `core.logAllRefUpdates=false` | No reflog in the store (already the default "in a bare repository", git docs, git-config) |
| `commit.gpgSign=false` | With `--no-gpg-sign`: no signing program. V2d-8: on git 2.53.0 `commit-tree` signs only when given `-S`, whatever `commit.gpgSign` says, so both are locks against a later git |
| `i18n.commitEncoding=UTF-8` | Z2d-4, pending review by Gareth Hughes: V2d-8 found the user's global `i18n.commitEncoding` written into the snapshot commit as an `encoding` header, so the commit id depended on the user's config. With the pair there is no header and the id is the same under any `HOME` |
| `core.bigFileThreshold=1m` on **diff calls only** | Files above it "will be treated as if they were labeled binary" and git "will not compute diffs for files above this limit" (git docs, git-config): a second lock on the diff's size bound |
| `filter.<d>.clean=`, `.smudge=`, `.process=`, `.required=false` for every filter driver the scan finds **in any scope** | Second lock behind `-filter` below. `ConfigFacts` gains `AllFilterDrivers`; more than 64 is `too_many_filters` |

`core.hooksPath=/dev/null` (already fixed) matters more here than in 2c. Two hooks fire on plumbing: `post-index-change`
"is invoked when the index is written" and `reference-transaction` "is invoked by any Git command that performs
reference updates" (git docs, githooks). The store's `hooks/` folder is also removed after `init`, and `init` is
given an empty template folder, because the user's own `init.templateDir` would otherwise copy their hooks in
("the `init.templateDir` configuration variable", git docs, git-init). V2d-7 passed: with hooks planted in the
store neither fires, and both fire once `core.hooksPath` is dropped; without `--template` the user's six template
hooks were copied in. With the empty template `init` makes **no `hooks/` and no `info/`** (only `HEAD`, `config`,
`objects/`, `refs/`): step 2 makes `info/` itself, and removing `hooks/` finds nothing (Z2d-7).

**Attributes.** A tree's `.gitattributes` is agent-written. On `git add` it can turn on a clean filter, line-ending
conversion, `ident` and `working-tree-encoding` (git docs, gitattributes). The last can fail outright, so one line
in a `.gitattributes` could make every snapshot fail. The store's `info/attributes`, written by Saffron when the
store is made, is one line:

```
* -text -eol -crlf -filter -ident -working-tree-encoding
```

"Git consults `$GIT_DIR/info/attributes` file (which has the highest precedence)", and "Unsetting the `text`
attribute on a path tells Git not to attempt any end-of-line conversion upon checkin or checkout" (git docs,
gitattributes). So a snapshot stores each file's bytes as they are, and no attribute in the tree can start a
program or change a byte. `diff` is left unspecified on purpose: the diff then decides text or binary from content
([section 8](#8-the-diff)). Verified on git 2.53.0 by V2d-4, with its positive control (empty
`info/attributes`: the filter runs and the snapshot fails on the encoding); the floor version is still owed.

**The config scan** of ADR 0028 point 4 runs on the store before every capture and every diff
(`GitCommands.ConfigScanAt(<store>)`). (Review R10: the scan stays on a diff, because it is what refuses a store
whose config was changed; the sweep of what a dead git left does not, section 3.4 step 2.) The store is Saffron's own, so the scan is stricter than for a user's
repository: any include, any `core.worktree`, or any filter driver in local scope is `store_changed`, and no git
runs on that store until the thread is deleted.

What it does not cover (corrections-log pattern 4): programs named by a key a later git adds; a bug in git's own
parsing of a hostile file's content when it hashes or diffs it. Kept on purpose: the user's global `core.excludesFile`
(their choice of what is noise), read by the scan and handed over as a pair since F-4. **Departure from ADR 0028
(D-4's note, X2d-R3):** that record has every git Saffron runs read the user's global configuration under the fixed
pairs. Store calls no longer do. The calls on the user's own repository (probe, worktree, status, the scan, command
2) are unchanged.

### 3.3 Every git command 2d adds

All in `src/Saffron.Git/GitCommands.cs`, the one place git arguments appear. `S` is the store, `W` the work tree,
`G` the thread's own git folder (a worktree's administrative folder, a checkout's git dir), `X` the scope. A
command that reads the work tree is started with `-C W`, so the paths git prints and reads are relative to the
work tree's top; with `--git-dir` given, git does no discovery ("turns off the repository discovery", git docs,
git). `--literal-pathspecs` on every call that takes a path ("no globbing, no pathspec magic", git docs, git).

| # | Purpose | Arguments after `--no-pager` | Index | Timeout | Notes |
|---|---|---|---|---|---|
| 1 | Make the store | `init -q --bare --template=<empty folder> --object-format=<sha1 or sha256> --initial-branch=saffron S` | | 5 s | The format is the user's repository's (`extensions.objectformat` from the config scan of `G`; "there is no interoperability between SHA-256 repositories and SHA-1 repositories", git docs, git-init) |
| 2 | The checkout's `HEAD` | as built: `GitCommands.BaseCommit(G, "HEAD")` (`--git-dir=G rev-parse --verify --end-of-options HEAD^{commit}`) | | 5 s | Read only, optional locks off. For the `head_commit` column and the fallback seed. A failure is not an error (unborn `HEAD`) |
| 3 | Seed from a tree | `--git-dir=S read-tree <head>` | yes | 60 s | Only when the index copy cannot be used (O-2). "Reads the tree information given by <tree-ish> into the index, but does not actually update any of the files" (git docs, git-read-tree) |
| 4 | Seed empty | `--git-dir=S read-tree --empty` | yes | 5 s | No `HEAD` and no usable index |
| 5 | Changed tracked files | `--literal-pathspecs -C W --git-dir=S --work-tree=W diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all [-- X]` | yes | 60 s | Read only. Output capped at 32 MiB. Raw lines as git docs, git-diff-tree, "RAW OUTPUT FORMAT"; `-z`: "the filename is output verbatim and the line is terminated by a NUL byte" |
| 5a | Refresh (review R1, X2d-R1; only when the lists hold more than a snapshot takes) | `-C W --git-dir=S --work-tree=W update-index -q --unmerged --ignore-missing --ignore-submodules --refresh` | yes | 120 s | "`--refresh`: Looks at the current index and checks to see if merges or updates are needed by checking stat() information"; "`-q`: Quiet. If --refresh finds that the index needs an update, the default behavior is to error out. This option makes git update-index continue anyway"; "`--unmerged`: … makes it continue"; "`--ignore-missing`: Ignores missing files during a --refresh" (git docs, git-update-index). V2d-13 and V2d-24: it opens neither a path behind a link nor a special file, and nothing under a submodule |
| 6 | Untracked, not ignored | `--literal-pathspecs -C W --git-dir=S --work-tree=W ls-files -z --others --exclude-standard [-- X]` | yes | 60 s | Read only. 32 MiB. "Add the standard Git exclusions: .git/info/exclude, .gitignore in each directory, and the user's global exclusion file" (git docs, git-ls-files) |
| 6a | Every entry (feature 0051; after command 9) | `--literal-pathspecs -C W --git-dir=S --work-tree=W ls-files -z -v --stage [-- X]` | yes | 60 s | Reads the private index alone. 32 MiB. For the mode, and the letter that says an entry is skip-worktree or assume-unchanged. A failure is not an error |
| 7 | Remove (Z2d-1: **every** removal, pending review by Gareth Hughes) | `-C W --git-dir=S --work-tree=W update-index -z --force-remove --stdin` | yes | 30 s | Paths on standard input, NUL-separated. "Remove the file from the index even when the working directory still has such a file" (git docs, git-update-index). It never looks at the work tree, so it also removes a path whose parent became a link, which command 8 refuses (V2d-6) |
| 8 | Add and update (Z2d-1: only paths step 6 found present; `--remove` stays for a file that vanishes in between) | `-C W --git-dir=S --work-tree=W update-index -z --add --remove --replace --stdin` | yes | 120 s | "`--add`: If a specified file isn't in the index already then it's added"; "`--remove`: If a specified file is in the index but is missing then it's removed"; "`--replace`: … existing entries that conflict with the entry being added are automatically removed" (git docs, git-update-index) |
| 9 | The tree | `--git-dir=S write-tree` | yes | 30 s | "Creates a tree object using the current index. The name of the new tree object is printed to standard output. The index must be in a fully merged state" (git docs, git-write-tree) |
| 10 | The commit | `-c user.name=Saffron -c user.email=saffron@localhost --git-dir=S commit-tree --no-gpg-sign [-p <parent>] -m "saffron snapshot <n> <kind>" <tree>` | | 5 s | Section 3.5. The identity is the canary's (`GitCommands.CanaryName`, `CanaryEmail`) |
| 11 | The ref | `--git-dir=S update-ref --no-deref refs/saffron/threads/<thread>/<n> <commit> ""` | | 5 s | The empty old value: "You can specify 40 "0" or an empty string as <old-oid> to make sure that the ref you are creating does not exist" (git docs, git-update-ref) |
| 12 | The store's refs | `--git-dir=S for-each-ref --format=%(refname)%00%(objectname) refs/saffron/threads/<thread>/` | | 5 s | To prune a ref with no row (section 6.3) |
| 13 | Delete refs | `--git-dir=S update-ref --stdin -z` with `delete SP <ref> NUL <old-oid> NUL` per ref | | 5 s | The format is git docs, git-update-ref; each deletion names the value it expects |
| 14 | Files changed | `--literal-pathspecs --git-dir=S diff-tree -r -z --raw --no-abbrev --no-renames --no-ext-diff --no-textconv <from> <to> [-- X]` | | 10 s | Section 8. 32 MiB. **Amended by [ADR 0049](../decisions/0049-applying-the-2026-12-07-design-answers.md):** `-M -l100` in place of `--no-renames`; `--no-renames` only for a pair whose rename search ran out of time |
| 15 | A blob's size | `--git-dir=S cat-file -s <object id>` | | 5 s | Before a patch is asked for |
| 16 | One file's patch | `--literal-pathspecs --git-dir=S diff-tree -r -p -U3 --no-renames --no-ext-diff --no-textconv --no-color --full-index --diff-algorithm=myers <from> <to> -- <path>` | | 10 s | Section 8. 8 MiB. **Amended by ADR 0049:** a rename's patch is the two blobs' (`git diff <old> <new>`, no path) |

The runner (`src/Saffron.Git/GitRunner.cs:28`) gains three things: bytes for standard input (written, then closed),
an output cap per call (today one option for all, `GitOptions.MostOutputBytes`), and the extra variables above. It
still starts git in `AppContext.BaseDirectory`; `-C` moves git, not the runner.

Commands 5 and 6 replace `git status`, which 2c uses. `status` compares the index with `HEAD`, and the store has no
`HEAD` commit, so every tracked file would print as added on every snapshot. `diff-files` and `ls-files` never
look at `HEAD`.

**Verified by V2d-1 on git 2.53.0:** every list above was run as written and git accepted each one (exit 0), in
a main checkout and in a linked worktree. A bare store accepts `--work-tree` for commands 5 to 8; git lists
neither the work tree's `.git` folder nor a worktree's `.git` file; with `-C W` the paths printed and the paths on
standard input are relative to the work tree's top. One refused path makes command 8 exit 128 and **nothing** of
that call is applied (V2d-6), which is why Saffron's own vetting must be complete (Z2d-1). **Still unverified:**
that `--diff-algorithm=myers` is accepted by `diff-tree` on the floor version (no 2.35.2 build was to hand).

### 3.4 The steps

`IGitTool.CaptureTreeAsync` does steps 1 to 8 and returns the tree; the engine decides whether to write a commit
(section 6); `IGitTool.WriteSnapshotAsync` does steps 9 and 10. One thread's steps never overlap: the engine holds a
gate per thread ([section 6.3](#63-ordering-failure-and-recovery)).

1. **Before any git:** git is found; the work tree's root exists and is a folder, not a link; the common dir
   exists. Otherwise a fixed code and no git.
2. **The store.** If `<data>/snapshots/<thread>/store.git/saffron-store` is missing: remove what is there, make
   the folder 0700 (`PrivateFiles`), run command 1, make `info/` (the empty template gives none, Z2d-7), write `info/attributes` (section 3.2) and
   `objects/info/alternates` (the absolute path of `<common>/objects` and a newline; a path holding a newline is
   `store_failed`), delete `hooks/`, and write the marker last. On every run: check the alternates file still says
   that, and that the store holds no `commondir` or `gitdir` file (F-9: either would send git elsewhere for its objects,
   refs or config; `store_changed`). **Before a capture only** (review R10; a diff writes nothing and a snapshot's
   commit follows a capture): copy the user's `<common>/info/exclude` to the store's `info/exclude` (the store is where
   git looks: "Patterns read from `$GIT_COMMON_DIR/info/exclude`", git docs, gitignore), **only when it is a regular
   file, not a link, of at most 1 MiB**, opened without following a link and without waiting on what it is, and the open
   file itself checked (infosec F-2, V2d-20: a FIFO there blocked the copy for ever with the thread's gate held, a link
   copied its target into the store, `/dev/zero` failed every capture). Anything else is "the user has none" and the
   store's copy is removed (X2d-R4: a link or a file over the bound is then not honoured). Then delete any `*.lock`, and any
   `objects/**/tmp_obj_*` or `objects/pack/tmp_pack_*`, left under the folder by a git that was killed or died
   (Saffron is the only writer and holds the gate; V2d-12 saw both left behind, Z2d-2), and scan the store's
   config.
3. **The seed**, only when the private index does not exist (O-2):
   a. `<G>/index` is a regular file of at most 256 MiB: copy it to `index.tmp`, set the copy's modification time to
      the original's (git's check for files changed in the same instant as the index compares against that time),
      rename it to `index`. The user's git replaces its index by rename, so a copy never sees half of one.
   b. Otherwise command 2 then command 3; with no `HEAD`, command 4.
4. **Changed tracked files:** command 5. Each entry is a raw line and a path. A line whose old or new mode is
   `160000` (a submodule) is dropped: `--ignore-submodules=all` already leaves it out, and is the lock that
   matters: without the flag git lists the gitlink and looks inside the submodule, whatever the
   `diff.ignoreSubmodules` pair says (V2d-5). A path can come twice (a conflicted seed gives a `U` line and an `M`
   line for one path; an intent-to-add entry gives status `A`: V2d-3), so the paths are taken as a set and the
   status letter is not read.
5. **Untracked files:** command 6. A path that ends in `/` is a nested repository or an untracked folder git did
   not descend into: counted as nested, never opened (O-7). V2d-5: this is how `ls-files --others` prints a nested repository, with or without commits, at any
   depth, and a folder whose `.git` is a file naming another repository. Two shapes are **not** printed that way
   (Z2d-7): a folder whose `.git` is empty or points nowhere is no repository to git, and its files are listed
   one by one and recorded; and when `git init` is run in a folder that already has tracked files, its new files
   are listed one by one too. Neither opens the nested git folder: git never lists anything under a `.git`.
6. **Saffron vets every path itself** (`lstat`, links not followed) and builds two lists. Git is never given a
   path Saffron has not looked at, **except command 5a, and command 5 for racy entries, which compare content and
   store nothing** (review round 2, G-2): there git opens tracked files on its own. And git opens two kinds of file by
   name whatever it is handed: every `.gitignore` (command 6) and every `.gitattributes` (whenever it hashes or
   compares content), V2d-26.

   | On disk | From step 4 (tracked) | From step 5 (untracked) |
   |---|---|---|
   | Regular file, at most 50 MiB | add | add |
   | Regular file, over 50 MiB | skipped, counted **too large**; the index keeps what it had | skipped, counted too large |
   | Symbolic link | add (git records the link's text, never what it points at) | add |
   | Missing | remove: command 7 (Z2d-1) | ignore |
   | Folder | force-remove (command 7): a file became a folder | counted nested |
   | FIFO, socket, device | force-remove | skipped, counted **other** (in practice never met: `ls-files --others` does not list a FIFO or a socket at all, V2d-6) |
   | A name that is not valid UTF-8, or cannot be read (`EACCES`) | skipped, counted other | skipped, counted other |

   Every folder on the way from the work tree's root to the path must itself be a real folder, not a link;
   otherwise the path counts as missing. A file Saffron cannot open for reading must be caught here: handed to
   command 8 it fails the whole call (V2d-6: exit 128, `open(…): Permission denied`). As built (X2d-A1): readable is
   judged from the file's mode and owner, never by opening it, and a path with an empty, `.`, `..` or `.git` part is
   counted other (X2d-A8). **A `.git` part is git's own predicate (infosec F-1, V2d-17):** in any case, `.git` or
   `git~1` followed by nothing but spaces and dots, or by a colon, and the same after a backslash (`.git.`, `.git `,
   `.GIT. .`, `GIT~1`, `.git:stream`, `x\.git`, `sub\git~1`). Git's `verify_path` refuses these under
   `core.protectNTFS`, which is on by default on every platform; handed one, command 8 prints "Ignoring path" and
   **exits 0**, so the file would be in no snapshot and in no count. More than 20,000 paths to add, or more than
   512 MiB in them, fails the snapshot (`too_many_files`, `too_much_data`): an unignored dependency folder is the
   likely cause. **The bounds count new or changed content (review R1, X2d-R1).** An index with no stat data (seeded
   from `HEAD`'s tree, which gives none, or left so by a capture that failed part way) makes command 5 list every
   tracked file, changed or not: a clean checkout with more tracked files than the bound then failed every capture,
   for the life of the thread. So when the lists hold more than a snapshot takes, command 5a runs once and the lists
   are made again: unchanged files get their stat data and are no longer listed; a tree that really holds too much
   still fails. The refresh runs only then: under the bounds nothing changed (a `HEAD`-seeded index is still filled
   by command 8, which is what writes a borrowed object the repository lost into the store, R-044).
7. **The index:** command 7 with every removal if there is one, then command 8 with the paths to add (Z2d-1).
   Whatever command 8 says it ignored ("Ignoring path", one line each on standard error) is counted as other and
   never taken as recorded (F-1: a link named `.gitmodules`, or as another file system spells it, is refused by a rule
   Saffron's own look does not carry).
   If git fails **in any of steps 4 to 8** on a seed that was copied (step 3a), the index is deleted, seeded by
   3b and the steps run once more (Z2d-3, pending review by Gareth Hughes: a split index fails at command 5, not here, with exit 128
   and "index file open failed"; an unreadable index with "bad signature"). As built (X2d-A2): once per capture,
   whatever the index came from.
8. **The tree:** command 9. A failure (an unmerged entry that step 7 did not settle; or an entry whose borrowed
   object the user's repository no longer has, "invalid object … error building trees", exit 128) reseeds by 3b
   once. V2d-3 and the extras: the reseed then writes the file's content into the store itself.
9. **The commit:** command 10.
10. **The ref:** command 11. `ref_exists` means a ref with no row, left by a crash between this step and the row:
    the engine prunes (commands 12 and 13, keeping every `n` that has a row) and retries once.

A snapshot that fails part way leaves a private index that is partly updated. That is harmless: the next capture
finishes it.

### 3.5 The commit and the ref

- **Identity:** `Saffron <saffron@localhost>`, author and committer. Never the user's: a snapshot is not their
  commit and is never pushed.
- **Dates:** both set from the engine's clock, in UTC, as `@<unix seconds> +0000` ("It is safer to prepend the
  <unix-timestamp> with `@`", git docs, git-commit-tree, "DATE FORMATS"). The same tree, parent, number and time
  give the same commit id, which the tests use.
- **Message:** `saffron snapshot <n> <kind>`. No title, no path, no user text.
- **Signing and hooks:** `--no-gpg-sign` and `commit.gpgSign=false`; `commit-tree` is plumbing and the hooks page
  names no hook for it; `core.hooksPath=/dev/null` covers the two that plumbing does fire. V2d-7, V2d-8.
- **Parent (O-15):** the thread's previous snapshot; the first has none. The checkout's `HEAD` at that moment is
  recorded in the row (`head_commit`), not as a parent: a parent would tie the store's history to an object the
  user may later prune.
- **Ref:** `refs/saffron/threads/<thread>/<n>`, `n` from 0, one per snapshot, in the store. Written only if absent.
  No reflog.

### 3.6 Cost, and keeping the index warm

Measured by V2d-13 (git 2.53.0, ext4, 16 cores, warm page cache; one run each; the estimates this replaces were
"tens to hundreds of milliseconds" and "seconds per gigabyte"). **Small**: a clone of this repository, 1,402 files,
52 MB. **Large**: a synthetic repository, 100,001 files, 970 MB, one 440 MB pack (the network was down, so no
public repository; the owner's own largest was not used).

| Case | What git does | Small | Large |
|---|---|---|---|
| First snapshot, seed copied | `lstat` of every tracked file; reads only files whose stat differs from the copied index, **and every "racy" file** (below); lists untracked files | 128 ms | 131 ms; 533 ms in a worktree made a moment before |
| First snapshot, seed from `HEAD`'s tree | Reads and hashes every tracked file in scope once (a tree gives the index no stat data) | 157 ms | 7.1 s (about 7 s per gigabyte) |
| A later snapshot, nothing changed | `lstat` of every tracked file | 26 ms | 131 to 135 ms (`diff-files` 32, `ls-files --others` 59, `write-tree` 36) |
| A later snapshot, 10 files changed | The same, and reads the ten | 39 ms | 158 to 182 ms |
| 5,000 new 4 KB files | Writes 5,000 loose objects | 870 ms | 1.0 s. `core.fsyncMethod=batch` and `core.fsync=none` change nothing (git does not sync loose objects by default): no pair is added |
| The list (command 14), one patch (16) | | 7 ms, 6 ms | 7 ms, 6 ms |
| A capture whose lists pass a bound on an index with no stat data (V2d-25, review round 2) | Command 5 lists every tracked file; command 5a compares the content of every tracked file, the whole index whatever the project's folder; then commands 5 and 6 again | not measured | Command 5 225 to 233 ms (100,001 listed), **command 5a 2.1 to 2.5 s**, command 5 again 32 ms (0 listed); the capture 2.5 to 2.9 s. With the lists scoped to one top folder of twenty: command 5a 2.4 s all the same. Killed after 1 s, a refresh leaves its lock and saves nothing |
| Disk | New blobs, the trees along changed paths, one commit. Loose objects, `gc.auto=0` | 868 KB after six snapshots (10 files edited) | 340 KB; the private index is 8.5 MB |

For scale, the user's own `git status` took 49 to 110 ms on the small one and 77 to 81 ms on the large. The hoped-for
"unchanged and 10-file snapshots under 500 ms" holds, so the before-turn snapshot (O-4) stays.

**Racy files (Z2d-8, pending review by Gareth Hughes).** The seed keeps the user's index's modification time (step 3a), as it must.
Every file last written in that same second (all of a fresh clone or a small new worktree; the last second's
worth of a large one: 24,599 of 100,001 here) is then "racy" to git, and `diff-files` reads its content at every
capture instead of trusting its stat: 107 ms each time on the small repository, about 400 ms more on the large
one. It cures itself at the first capture that writes the private index a second or more later (seen: the first
`write-tree` on a copied seed; a turn that changed a file), and until then costs time, never correctness. Nothing is
built for it in 2d (the same command is now command 5a, run only when the lists pass a bound: review R1). A measured cure, should it matter later: `update-index -q --unmerged --ignore-missing
--ignore-submodules --refresh` on the private index before command 5 (`spikes/s3-cli/v2d/v13-racy-refresh.sh`:
it leaves the user's files alone, passes a conflicted seed, and with `--ignore-submodules` opens nothing under a
submodule; without that flag it does).

The index is kept warm by being kept: it lives beside the store for the thread's life, and command 8 refreshes the
stat data of everything it touches. A file whose stat changed but whose content did not is listed by `diff-files`
once, rehashed by command 8, and not listed again. Nothing is repacked in 2d (R-048).

### 3.7 What is untouched, and the proof

No command in section 3.3 names the user's git folder except command 2, which only reads, and the config scan
before it. The copy in step 3a and the exclude copy in step 2 are reads by Saffron. So the branch, `HEAD`, the
user's index, `ORIG_HEAD`, every reflog, every ref, the config and every file in the work tree are not written.

The test (Git, real git, `A_snapshot_leaves_the_repository_and_the_work_tree_byte_for_byte`): before and after
three snapshots (a baseline, an edit, a deletion) in a main checkout and in a linked worktree, it compares

- the SHA-256 of every file under the work tree and under the git dir and common dir, by relative path (the index,
  `HEAD`, `ORIG_HEAD`, `packed-refs`, `logs/`, `config`, `info/exclude` and every object among them),
- the set of paths there (nothing added, nothing removed),
- the modification time and inode of the user's `index`, and of every work-tree file.

The modification times of files under `objects/` (loose objects and packs) are left out of the last comparison
for good: V2d-14 found git sets them when a snapshot meets content the repository already holds (Z2d-6). Their
bytes, names and number are still compared.
The positive control is the same test with the index variable dropped and the git folder pointed at the user's:
it must go red.

## 4. Hostile and awkward trees

| Case | What happens | What is recorded |
|---|---|---|
| `.gitattributes` names a clean or smudge filter, `text`, `eol`, `ident` or `working-tree-encoding` | Nothing: the store's `info/attributes` unsets them for every path, and every filter driver in any config scope is emptied as a second lock (section 3.2) | Bytes as on disk |
| `core.autocrlf`, `core.eol` in the user's global config | No effect: `-text`, and the pairs | Bytes as on disk |
| A filter, hook, fsmonitor or include in the **repository's** config | Never read: the git folder is the store (V2d-15). As built (X2d-A3): with an include or `core.worktree` there, command 2 is not run either | `head_commit` is then null |
| Git LFS (a global filter driver, `*.bin filter=lfs` in the tree) | `git-lfs` does not run. The real file is stored if it is under 50 MiB, else skipped | Counted too large |
| A symbolic link, to a file, a folder or nowhere | Stored as a link: its text is the blob, mode `120000`. Never followed, by Saffron (`lstat`) or by git | The diff shows the link's text and says it is a link |
| A link swapped in for a folder on the path to a tracked file | V2d-6: `diff-files` reports the tracked files behind it as deleted and `ls-files --others` lists the link itself; `update-index` refuses a path behind it, to add **or to remove** ("is beyond a symbolic link", exit 128, the whole call undone) and never stored the file outside. So git is a second lock, and Saffron's own `lstat` of each path's parents (step 6) both keeps the path from git and keeps the call from failing | The path counts as missing: removed by command 7 (Z2d-1) |
| A submodule (a gitlink in the seed) | Its entry is never changed and its folder never opened: `--ignore-submodules=all`, the mode check in step 4, and a folder is never passed to git in step 6 | Changes inside a submodule are not recorded; from feature 0051 the snapshot keeps that the folder held a submodule that isn't empty, so a check never takes the same tree for the same files. Counted nested when its folder shows as untracked content |
| A nested repository the agent made (`git init`, or a tool that does it, such as `cargo new`), with or without a commit, or a `.git` file naming another folder | Not opened. Its files are not in the snapshot (O-7) | Counted nested; the panel says "1 nested repository is not recorded" |
| The work tree's own `.git` folder or file, or one the agent replaced | Never read: snapshot commands name their git folder, and git leaves a `.git` entry out of a work tree (V2d-1: neither a checkout's `.git` folder nor a worktree's `.git` file is listed or recorded). Command 2 names `G` explicitly and reads no `.git` file | |
| A FIFO, socket or device | Saffron's `lstat` keeps it from being handed to git. V2d-6: `ls-files --others` does not block on a FIFO or a socket of an ordinary name and does not list either; handed one, `update-index` refuses ("unsupported file type", exit 128). **Corrected in review round 2 (G-1, V2d-26): "git never opens it" was untrue for the two names git reads by itself.** A FIFO named `.gitignore`, in any folder, makes command 6 wait on it until its 60 s timeout. A FIFO named `.gitattributes` makes command 8 wait (120 s) whenever a file is to be added, and commands 5 and 5a when an entry is racy. Nothing is read from either and nothing is built against it in 2d | Not counted when untracked (git never names it); counted other when a tracked path became one. A FIFO named `.gitignore` or `.gitattributes`: every capture `timed_out`, and each turn waits its before-turn budget (R-047) |
| A huge file | Over 50 MiB: not read by git at all | Counted too large; the panel says so |
| More new files than the bound (an unignored `node_modules`) | The snapshot fails before `update-index` | `snapshot` event, `too_many_files` |
| A file changing while git reads it (the user, or another thread in the same checkout) | V2d-12, Z2d-2 (pending review by Gareth Hughes): a file **truncated** while git has it mapped kills git with SIGBUS (7 to 9 runs of 10 with a 20 MiB file rewritten in place; the shell reports 135; no message). It leaves `index.lock` and `objects/**/tmp_obj_*` behind, and the system may keep a core dump (section 16). A file that only grows, or is replaced by a rename (how most tools save), never failed. So: git's children run with a core-file limit of 0; a death by signal in commands 5 to 9 is `tree_changing`; the engine's recorder waits `ChangesOptions.TreeChangingRetryDelay` (500 ms as built; X2d-I3 moved the one retry out of the git tool, and `GitOptions` has no such delay any more) and asks for one more capture, which begins, as every capture does, with step 2's sweep; then the snapshot fails | `tree_changing` |
| A file swapped between Saffron's `lstat` and git's read | **Corrected (infosec F-6):** git does its own `lstat` and then opens the path, two calls. It does not follow a link it *saw*; a regular file swapped for a link to a file outside the tree between the two has that file's bytes read, stored and drawn. Saffron's look narrows the window and does not close it; the size bound is best effort for the same reason | Residual in R-046, with infosec's condition: no diff or snapshot content goes to an agent or a provider until git no longer opens work-tree paths itself |
| A name git reads as its own folder on another file system (`.git.`, `.git `, `GIT~1`, `.git:stream`, `x\.git`) | Not handed to git: Saffron's vetting carries git's own predicate (step 6, F-1). Whatever else git says it ignored is counted from what it says (step 7) | Counted other; the panel says "1 other file could not be recorded" |
| The user's `info/exclude` is a FIFO, a link, a device or over 1 MiB | Not opened for its content and never copied (step 2, F-2); cannot block a capture | The user has none: what it ignored is recorded (R-047) |
| The repository replaced by another at the same path | Not noticed: the store borrows from the new object folder. Rounds that borrowed from the old one can no longer be read; a different object format fails every capture until the thread is deleted | R-040, R-044 |
| `index.lock` in the user's git folder, a half-finished merge or rebase there | No effect: that index is only copied, and the copy is of the last complete index. `MERGE_HEAD` and the rest are in the user's git folder, which the store does not read | |
| Unmerged entries in the copied seed | `diff-files` lists them; step 6 adds the file as it is on disk, which settles the entry in the private index only | Files with conflict markers are recorded as they are |
| A stale lock in Saffron's own folder | Deleted at step 2 | |
| Names that differ only by case, or by Unicode form | No effect on Linux. On a case-insensitive file system the store's `core.ignoreCase` was probed in the data folder, not the project's ("`git-init` will probe and set core.ignoreCase true if appropriate", git docs, git-config) | Slice 9 sets it from a probe of the work tree before Windows or macOS take snapshots |
| A name with a newline, quotes, a leading `-` or bytes that are not UTF-8 | `-z` everywhere, paths on standard input or after `--`, literal pathspecs. A name that is not UTF-8 cannot be handed back to git through .NET | Counted other; never in a log |
| Sparse checkout | The copied seed carries the skip-worktree bits, so files outside the cone are neither read nor seen as deleted. V2d-11 and V2d-3: `diff-files` honours the bit with no `core.sparseCheckout` in the store's config; the files outside the cone are not listed as deleted and stay in the snapshot's tree as `HEAD` has them. Seeded from `HEAD`'s tree instead (the control, and step 7's fallback) they are listed as deleted and leave the first snapshot's tree. A file the user writes by hand outside the cone is not seen while its entry carries the bit; from feature 0051 the snapshot keeps that such a file is there | R-047 |
| The user's index marks a file "assume unchanged" | Changes to it are not seen | Residual in R-047 |
| A split or sparse index as the seed | V2d-3. **Split:** the copy cannot be read from the store (`sharedindex.<id>` is looked for beside the private index): command 5 exits 128 and the fallback seeds from `HEAD` (Z2d-3). **Sparse index:** read, expanded to a full one and used (git prints an advice hint on standard error). **Version 4, untracked cache:** read as they are. No case lost a file silently | Seed `head_tree` in the log (split) |
| The repository moved or was deleted (R-040) | The alternates path is dead: step 1 fails | `repository_unreachable` |
| An object the store borrowed was pruned from the user's repository | Captures still work (new trees are written whole); a diff that needs the object fails | The panel's "can no longer be read" (section 10.2); R-044 |

## 5. The baseline, a round, and what cannot be attributed

**The baseline** is snapshot 0, taken before the thread's first turn, by the same steps as every other. In a
worktree it is the base commit's files as checked out. In My checkout it holds the user's uncommitted and untracked
(not ignored) files in the working folder as they stood: that is what makes them "not the thread's change" (AC-4),
and it is a copy of them kept until the thread is deleted (R-043).

A baseline taken the same way as every later snapshot also cancels anything the method itself does: if a file is
skipped, or recorded oddly, it is so on both sides of every comparison.

**What a snapshot says** is "these were the files at this moment". A comparison of two says "this changed between
those moments". It does not say who changed it. Three cases follow, and the design is honest about each:

| Case | What the panel shows | What is done about it |
|---|---|---|
| The user, or another thread in the same checkout (R-035), edits **between** this thread's turns | "Whole thread" includes it. "This round" does not | O-4: a snapshot is also taken **before** every turn, and written only when the tree moved since the last one. "This round" compares the turn's own two ends. When any such marker exists, "Whole thread" carries the note "Includes changes made outside this thread" |
| The same, **during** a turn | Both scopes include it as if the thread had made it | Nothing can separate it. In My checkout the panel's foot says "Everything that changed in this folder since the thread began" (DQ-73). New worktree is the default and has neither problem unless the user edits the worktree by hand |
| The agent changes an ignored file, a nested repository, or a file over the bound | Not shown | The skip counts are said; ignored files are silent by AC-4. R-047 |

**The two comparisons** (one function, `SnapshotPairs.For(scope, rows)` in Core, so slice 4 can redefine a round as
a workflow round in one place):

- **This round:** the newest `after_turn` snapshot against the snapshot numbered one below it. That is the
  before-turn marker when there is one, else the previous turn's end, else the baseline. AC-3's "the last two
  snapshots", read exactly (section 14).
- **Whole thread:** the first snapshot against the newest of any kind.

**A late baseline.** A thread made before 2d, or one whose baseline failed, has no snapshot 0 from before its first
turn. Its first written snapshot is kind `late_baseline`, and the panel says "Changes before <time> were not
recorded" (O-14).

**A gap.** When an attempt failed between two written snapshots, the later one is marked `gap`, and "This round"
says "Includes earlier turns whose changes could not be recorded on their own".

**As built (stream B; departures X2d-B5 to X2d-B8 in [section 15](#15-workstreams)).** `SnapshotPairs.For` answers
null when the thread has no such pair, and the service then says `NoRoundYet` in either scope, a thread that is idle
with only a late baseline included. A thread's first written snapshot is a late baseline whenever it is not taken
before the first turn of a thread made by this run of the app: a baseline that failed, a baseline cancelled by Pause, a
thread killed before its baseline, a thread made before 2d. `gap` is never set on a thread's first row. "Includes
changes made outside this thread" is said on Whole thread for a before-turn marker that is **not** marked `gap`: a
marker after a failed attempt may hold the thread's own unrecorded turn. The gap note is said on This round only, from
the round's end row; the skip counts are those of the newer snapshot of the pair.

**In a workflow (issue #114, 2026-12-30).** One turn runs several steps, and between two of them only a before-turn
marker is taken, which holds what the step before it changed. So each row says whether a step of the thread's own ran
since the row before (`own_work`, `0023_snapshot_own_work.sql`), and of a workflow the sentence is said only for a marker
where none did: an edit by hand while the thread waited for the user, or after it stopped or failed. No snapshot more is
taken, and rounds, `SnapshotPairs` and `gap` are as they were. An edit by hand while a step runs, or in the moment
between two steps, can't be told from the step's own and is not said, nor is any of a workflow from before the script. A
thread with one agent is as it was. Held by `OutsideChangesTests`.

## 6. When snapshots are taken

### 6.1 The moments

| Moment | Kind | Who waits | Budget | Written |
|---|---|---|---|---|
| A new thread's first turn, in `RunTurnAsync` before the folder is handed to the provider (`src/Saffron.Core/Threads/ThreadEngine.cs:761`) | `baseline` | The turn (O-9) | 120 s | Always |
| Any later turn, same place | `before_turn`, or `late_baseline` when the thread has no snapshot | The turn | 30 s | Only when the tree differs from the newest snapshot's (`before_turn`); always (`late_baseline`) |
| A turn ends: finished, failed or stopped. After `FinishAsync`'s flushed write (`ThreadEngine.cs:1296-1302`) | `after_turn` | Nobody. The thread's next turn waits for it | 120 s | Always, changed or not (O-5) |
| App start: a thread whose newest `step_finished` has no `snapshot` event after it (the app died or quit before the attempt finished) | `after_turn` | Nobody; one thread at a time, after the window is up | 120 s | Always |

A turn stopped by quitting (`PauseAllAsync`, `ThreadEngine.cs:259`) ends as any stopped turn, but its after-turn
snapshot is not started once the app is leaving (`lifecycle.IsReady` false), and one already running is given 2 s
and then killed. The next start catches both up, which is why the fourth row exists. What the user changed while the
app was closed lands in that round: it cannot be told apart.

**How long a turn can wait, from the code** (corrected in review round 1; O-9 and R-049 said "30 s"). A first turn
waits for its baseline: up to 120 s. A later turn waits first for the snapshot of the turn before it, if that is
still running (`SnapshotTail`; that snapshot's own budget is 120 s, its one retry of a changing tree inside it), and
then for its own before-turn snapshot, up to 30 s: **up to 150 s**. After a start, a thread whose snapshot is owed
waits for the catch-up, which takes one thread at a time with 120 s each and the provider's tidy-up before it, so the
last of several owed threads waits for all of those before it. None of these is a wait with no end: every attempt has
a budget, and stopping the turn ends the wait.

An unchanged tree after a turn still writes a snapshot (O-5): "This round" must then say "No changes in this
round", not show the round before. An unchanged tree before a turn writes nothing and appends no event.

**As built (stream B; X2d-B3, X2d-B4).** The catch-up starts when the engine is ready, as a background task, one
thread at a time; it does not wait for the window. A thread whose catch-up is owed is found at load: its newest
`step_finished` has no `snapshot` event after it, written or failed. The snapshot's step is that event's, or the newest
`step_started`'s when a recovered end carries none. A turn's end that could not be written to the store takes no
snapshot; the next start recovers the turn and catches up.

### 6.2 Against the runtime's leftovers (Z-1)

The CLI makes placeholder files in the working folder at every start, and the adapter removes them after the turn
(feature 0004, section 5.2 point 3; `src/Saffron.Providers.ClaudeCode/ClaudeCodeProvider.cs:239-243`, `:571`).
The order keeps them out of every snapshot:

1. before-turn capture (no CLI yet);
2. the adapter records what is absent, starts the CLI, the CLI makes its placeholders;
3. the turn; the CLI exits; the adapter tidies; only then does the provider's stream complete;
4. `FinishAsync`; the after-turn capture.

One case leaks: a turn cut short by a crash is tidied "before the thread's next turn" (X2c-B4), which is after the
start-up catch-up snapshot. The placeholders (empty files such as `.env` and `package.json` where the project had
none) then show as added in the recovered round and as removed by the next before-turn marker. Net over the thread:
nothing. To close it, `IProvider` gains `TidyAsync(SessionDataRef)`, which the engine calls before a catch-up
capture and the adapter answers by running its pending record; D-12. The adapter's part is three lines around
`CliLeftovers.TidyLate`, and is stream B's.

The CLI's block in a main checkout's `info/exclude` is stripped by the same tidy-up, so the copy in step 2 of
section 3.4 does not carry it; if it ever did, it would only ignore the placeholder names.

### 6.3 Ordering, failure and recovery

- **One gate per thread** (`ThreadEntry.SnapshotGate`, a semaphore). Captures, writes, diffs' `cat-file` and
  `diff-tree` on that store, and deletion all take it. A Send during an after-turn snapshot is accepted at once
  (the thread shows Working); its `RunTurnAsync` waits at the gate.
- **Against the event log.** The turn's own events are flushed before the after-turn capture starts, so a crash
  during a snapshot never loses a turn's end. A written snapshot is recorded as one flushed command:
  `InsertSnapshot` and the `snapshot` event together. Git's ref is written first; a crash between leaves a ref
  with no row, pruned at the next write (section 3.4, step 10).
- **A snapshot never changes a turn** (AC-7). `SnapshotRecorder` catches `GitOperationException`, `IOException`,
  `UnauthorizedAccessException`, `StoreWriteException` and its own timeout. A failure appends a `snapshot` event
  with `outcome: failed` and a code, sets the thread's `ChangesNotRecorded` flag, logs 1069, and returns. The
  turn's `TurnEnd`, the thread's state and the failure card are computed before and never read it. A before-turn
  failure lets the turn start.
- **Cancelling.** Pause or Stop during a before-turn wait kills git and ends the turn as stopped; no `snapshot`
  event is written for a cancelled attempt. Deleting the thread cancels and waits.
- **Codes:** `git_missing`, `git_changed`, `timed_out`, `store_failed`, `store_changed`, `repository_unreachable`,
  `workspace_missing`, `too_many_files`, `too_much_data`, `too_many_filters`, `tree_changing`, `git_failed`,
  `store_write_failed`.
  `tree_changing` is git ended by a signal during commands 5 to 9 (V2d-12: SIGBUS when a file shrinks under it)
  or its "failed to read" message; `ref_exists` (section 3.4, step 10) is exit 128 with "reference already
  exists" (V2d-9); a held lock is exit 128 with "Unable to create '…lock': File exists"; a dead alternates path is
  git's "unable to normalize alternate object path", but step 1 reports `repository_unreachable` before git runs.
  What .NET reports as the exit code of a child ended by a signal is for stream A to pin in a test.
- **A store that vanished** (the folder deleted by hand): the next capture makes a new one; its snapshot has no
  parent and is marked `gap`; older rows name commits that no longer exist and their diffs say so.

**As built (stream B; X2d-B1, X2d-B2, X2d-B9).** `SnapshotRecorder` (Core, `Changes/`) does git's part only: the
capture with its one retry, the decision to write, the commit and ref with the prune and retry, the budget. It answers
taken, not needed or failed, and throws only the caller's own cancellation. It catches **every** exception, not only the
five named above: anything unexpected is `git_failed`. `ThreadEngine.Snapshots.cs` holds the moments, the gate, the
row, the event and the flag. Order between a turn's end and the next turn is kept by a task the thread carries
(`ThreadEntry.SnapshotTail`), set under the thread's lock where the turn is taken off the thread and completed when its
snapshot is over; the next turn waits for it, then for the gate. Deletion cancels (`ThreadEntry.SnapshotStop`) and
takes the gate, which it holds until the thread's folders have gone. A row whose write fails is a failed event with
`store_write_failed`; its ref is pruned by the next write. A snapshot's time is kept to the millisecond in memory, as
the row keeps it.

## 7. What is recorded

### 7.1 The table: migration `0005_git_snapshots.sql`

```mermaid
erDiagram
    THREAD ||--o{ GIT_SNAPSHOT : records
    GIT_SNAPSHOT {
        text thread_id PK
        int n PK "0 is the first"
        text kind "baseline, late_baseline, before_turn, after_turn"
        text commit_id "40 or 64 hex"
        text tree_id
        text head_commit "the checkout's HEAD then, or null"
        text step_execution_id "the turn it brackets"
        int event_seq "its snapshot event"
        int gap "1: an attempt failed since the one before"
        int skipped_large
        int skipped_nested
        int skipped_other
        int created_at
    }
```

```sql
-- Slice 2d (feature 0005, section 7.1). An applied script is never edited.
CREATE TABLE git_snapshot (
    thread_id         TEXT    NOT NULL REFERENCES thread(id) ON DELETE CASCADE,
    n                 INTEGER NOT NULL CHECK (n >= 0),
    kind              TEXT    NOT NULL CHECK (kind IN ('baseline','late_baseline','before_turn','after_turn')),
    commit_id         TEXT    NOT NULL,
    tree_id           TEXT    NOT NULL,
    head_commit       TEXT,
    step_execution_id TEXT,
    event_seq         INTEGER NOT NULL,
    gap               INTEGER NOT NULL DEFAULT 0 CHECK (gap IN (0, 1)),
    skipped_large     INTEGER NOT NULL DEFAULT 0,
    skipped_nested    INTEGER NOT NULL DEFAULT 0,
    skipped_other     INTEGER NOT NULL DEFAULT 0,
    created_at        INTEGER NOT NULL,
    PRIMARY KEY (thread_id, n)
) STRICT, WITHOUT ROWID;
```

- The plan draws `GIT_SNAPSHOT(thread_id, seq, commit_sha, step_execution_id)` (proposal 0001, section 7). Here
  `seq` is `n` (ADR 0012's `<n>`; `seq` already means an event's number) and `commit_sha` is `commit_id` (a SHA-256
  repository has no SHA). The other columns are what sections 5 and 6 need. D-13.
- As built for `0004`: the script is numbered, `STRICT`, embedded by the project file's
  `Migrations\*.sql` rule, and `MigrationScripts.ShippedSha256` gains entry 5 when the script is final
  (`src/Saffron.Storage.Sqlite/Migrations/MigrationScripts.cs:25-31`). The copy of the database taken first is the
  rollback. No existing row changes; a 2c database has no snapshots, and its threads get a late baseline.
- Store: `SnapshotRecord`, the op `InsertSnapshot`, and `IThreadStore.ReadSnapshotsAsync(threadId)` (in `n` order).
  Rows go with the thread by cascade. The engine reads a thread's rows once and keeps them on `ThreadEntry`.

### 7.2 The `snapshot` event

`EventKinds.Snapshot = "snapshot"` (ADR 0011 lists the kind). Payload, snake case as the others
(`src/Saffron.Core/Threads/EventPayloads.cs`):

```csharp
/// <param name="Kind"><c>baseline</c>, <c>late_baseline</c>, <c>before_turn</c> or <c>after_turn</c>.</param>
/// <param name="Outcome"><c>written</c> or <c>failed</c>.</param>
/// <param name="N">The snapshot's number; null when it failed.</param>
/// <param name="Commit">The snapshot commit in the thread's store; null when it failed.</param>
/// <param name="Changed">The tree differs from the snapshot before it.</param>
/// <param name="Code">Why it failed: a fixed code. Null when written.</param>
public sealed record SnapshotPayload(
    string Kind, string Outcome, int? N = null, string? Commit = null, bool? Changed = null, string? Code = null,
    bool? Gap = null, int? SkippedLarge = null, int? SkippedNested = null, int? SkippedOther = null);
```

Its `step_execution_id` is the turn's. It is not an item (`EventKinds.Items` is unchanged): the thread view draws
no row for it. The event log panel shows `kind`, `outcome`, `n`, `commit` (the first 12 characters) and `code`
(`src/Saffron.Core/Threads/EventProjection.cs:120`). No path, no file name and no count of files is in the event.

**As built (stream B).** A field that says nothing is left out of the stored event: `changed` for a thread's first
snapshot and after a lost store, `gap` unless true, each skip count unless it is not zero. The event log's row shows
`kind`, `outcome`, `n`, `commit` (12 characters) and `code`, each only when present.

### 7.3 On disk

`<data>/snapshots/<thread>/`, 0700, made through `PrivateFiles`: `store.git/` (the bare repository), `index` (the
private index, which holds the path of every tracked file: confidential), and for the length of one `init` an empty
`template/`. `IAppPaths` gains `SnapshotRoot` and `SnapshotDirectory(threadId)`, both through `FolderNameFrom` as the
worktree paths are.

## 8. The diff

### 8.1 Two questions, asked of the store

**Which files changed** between two snapshots: command 14. Each entry is `:<old mode> <new mode> <old id> <new id>
<status>` NUL `<path>` NUL (git docs, git-diff-tree, "RAW OUTPUT FORMAT"). The parser
(`Saffron.Git/RawDiffParser`) takes bytes, never text it has to unquote.

| Raw status | Drawn | Notes |
|---|---|---|
| `A` | A | |
| `D` | D | |
| `M` | M | Content, mode, or both |
| `T` | M | "change in the type of the file (regular file, symbolic link or submodule)" |
| Anything else (`U`, `X`) | M | Cannot arise between two trees; drawn, not trusted |

**Amended by [ADR 0049](../decisions/0049-applying-the-2026-12-07-design-answers.md) (DQ-65): renames are detected, a rename is one R entry with both paths; what follows is as first built.** Rename detection is off (`--no-renames`, O-10): a rename is a D and an A. The frame draws only A, M and D, and
detection costs time that grows with the square of the files involved ("this exhaustive check is O(N^2)", git
docs, git-diff-tree).

**What changed in one file**: command 15 for each side that exists, then command 16 unless a bound says no.
`--no-ext-diff` ("Disallow external diff drivers") and `--no-textconv` are both given, although `diff-tree` is
plumbing and "textconv filters are enabled by default only for git-diff and git-log, but not for
git-format-patch or diff plumbing commands" (git docs, git-diff-tree). The store is bare and these commands name no
work tree, so no `.gitattributes` from the tree is read: text or binary is git's own look at the content ("first
gets its contents inspected, and if it looks like text and is smaller than core.bigFileThreshold, it is treated as
text", git docs, gitattributes). Three locks on AC-5 for a diff: no tree attributes, the two flags, and a config
that is not the repository's. V2d-10 plants a driver in each place.

### 8.2 Reading a patch

`Saffron.Git/PatchParser`, on bytes:

1. Lines before the first `@@` are the header. A header line starting `Binary files ` makes the file **binary**.
   Old and new modes come from the raw entry, not from the header's text (the header holds the path, quoted by
   git's own rules; it is never parsed).
2. `@@ -a,b +c,d @@ …` opens a hunk and sets the two line counters.
3. A line starting with a space, `+` or `-` is context, added or removed. `\ No newline at end of file` becomes a
   note line.
4. Bytes become text as UTF-8; a byte sequence that is not UTF-8 becomes U+FFFD.

As built (X2d-A9): a hunk's lines are also counted against its header, an empty line inside a hunk is an empty
context line, and git is not asked for a patch of a mode-only change or a `160000` entry.

Shapes V2d-10 saw on git 2.53.0, for the parser's table (Z2d-7): a hunk header may omit a count of 1
(`@@ -1 +1,2 @@`), may be `@@ -1,2 +0,0 @@`, and may carry text after the second `@@`; a **type change** (raw
status `T`, a file that became a link) is **two** `diff --git` sections for the one path, a deletion then an
addition, so a line starting `diff --git ` after the first hunk starts a new header and is not content; a mode
change with an edit has `old mode`, `new mode` and `index` lines before the hunk; a mode-only change and an empty
added file have no hunk; a link's two texts each end with the no-newline note; a file over `core.bigFileThreshold`
prints `Binary files … differ`, as a file with a NUL does. A name with a quote, a newline, a tab or a byte over
0x7F is C-quoted in the header only; the raw list (`-z`) gives the bytes.

Core then makes the text safe to draw (`Saffron.Core/Changes/DiffText`), because a diff is where the user reviews
what an agent wrote (R-034, R-050): a tab becomes spaces to the next multiple of 8 (CSS `white-space: pre`'s
default); a carriage return at a line's end is dropped and noted once per file ("Line endings changed" when only
they differ); **every character that draws as nothing or moves other text is drawn as U+FFFD, decided by Unicode
category and not by a list of ranges** (review R2, infosec F-3; corrections-log row 19, which the permission card had
already met): control, format, line and paragraph separator, private-use and unassigned code points, a lone
surrogate, a combining mark with nothing before it, and the code points that draw as nothing though their category is
a letter, a mark or a symbol (the combining grapheme joiner, the Hangul fillers, the Khmer inherent vowels, the
Mongolian free variation selectors, every variation selector, the tag block, the braille blank, the object
replacement character). One rule, `Saffron.Core/Text/HiddenCharacters`, is used by the permission card
(`CommandRules.ForDisplay`, which draws an escape and keeps a line end and a tab) and by the diff, for a line and for
a path. As first built the diff had its own list (C0 and C1, U+202A to U+202E, U+2066 to U+2069, U+200B to U+200F,
U+FEFF) and let U+2028, U+2029, U+061C, U+00AD, U+2060 to U+2064, U+206A to U+206F, U+180E, U+034F, the fillers, the
interlinear marks, variation selectors and tag characters through unchanged. A line over 2,000 characters is cut with
`…`. A file's path is made safe the same way, with two differences: a tab in a name is a hidden character, not
spaces (a path has no columns), and **a path over the bound is cut in its middle**, keeping its start and its end
around one `…`, so the file's name stays (infosec F-7; the file-list row's label is cut in its middle too, built
pending the designer, DQ-78). Not covered: letters that look alike, and spaces that are not the plain space (R-050).

### 8.3 Bounds

| Bound | Value | When it is reached |
|---|---|---|
| Files listed | 2,000 | The list ends with a row "and N more files", N exact |
| The list's raw output | 32 MiB | The panel says the change is too large to list |
| A file's size, either side | 1 MiB | Not rendered: "Too large to show", with the size. Git is not asked for the patch |
| Lines of one file | 20,000 | The first 20,000 are shown, then "N more lines not shown", N exact |
| A patch's output | 8 MiB | Cannot be reached with the size bound and three lines of context; if it is, the count reads "more than N" |
| Characters of one line | 2,000 | Cut with `…` |
| Context | 3 lines | |
| Time | 10 s per list, 10 s per patch, 5 s per size | "These changes can no longer be read." (one sentence with section 10.2, the one the UI shows: `ChangesSentences.Unreadable`) |
| Snapshot, per file | 50 MiB | Section 3.4 |
| Snapshot, new paths | 20,000 and 512 MiB | Section 3.4 |

All in `GitOptions` and `ChangesOptions` (typed options, validated at start), none in a view. O-8 asks the owner
about the numbers.

Other shapes: a **mode-only** change lists as M and shows one note line, "Mode changed from 100644 to 100755"; a
**symbolic link** shows its text as a one-line diff under the note "Symbolic link"; a **submodule** entry (mode
`160000`) lists and shows "A nested repository: not shown"; an **empty** added file shows "Empty file"; a
**deleted** file shows its lines removed, under the same bounds.

### 8.4 From git to the list, off the UI thread

`ChangesService` (Core) runs everything on the thread pool. The UI thread only applies batches (the plan's rule,
proposal 0001, section 4).

1. `ObserveAsync(thread, scope)` answers with one `ChangesReset`: the state of section 10.2, or the files. It
   sends another whenever a snapshot is written for the thread, and a `RecordingChanged` when one starts or fails.
2. `ObserveFileAsync(thread, scope, fileId)` sends `FileDiffOpened` (the header), then `DiffLinesAppended`: the
   first batch holds at most 500 lines and is sent as soon as they are parsed, the rest at most 2,000 lines a batch
   and at most 30 batches a second, then `FileDiffCompleted` with the counts, after which the stream ends (X2d-0-1).
   20,000 lines are 11 batches.
3. The view model appends each batch to a `VirtualRows<DiffLineRow>` in one dispatcher post
   (`src/Saffron.UI/Controls/VirtualRows.cs:54`). The list is a `VirtualList` with `FixedRowHeight`, as the event
   log's is (`src/Saffron.UI/Threads/ThreadView.xaml:116-119`): no row is ever measured, and only the rows in view
   have views.
4. Selecting another file, switching scope or closing the panel cancels the subscription, which kills a git still
   running.

**Held in memory:** by the engine, a thread's snapshot rows and, per open subscription, the file list (at most
2,000 entries) and nothing of a patch once its batches are sent. By the UI, the lines of the one open file: 20,000
records and their text, a few megabytes against the budget's "under 50 MB held"
([ADR 0017](../decisions/0017-performance-budgets.md)). Nothing is cached across files; a file is read again when
it is opened again.

The budget's "first screen in 300 ms" is a target. V2d-16 measures it on the fixture before the UI stream builds
on it.

**As built (stream B; X2d-B7, X2d-B10 to X2d-B13).** Both streams are produced on the thread pool and handed to the
reader through a queue of two batches; the reader's thread only takes them. Every `IGitTool` call is made behind the
thread's gate. Two snapshots of one tree are `NoChanges` without asking git. `FileDiffOpened` is sent once git has
answered for the file, because the header's kind comes from the patch; a mode-only change (same blob, both modes
present) and a `160000` entry are decided from the list's entry and git is not asked. A file whose patch has no line is
`Empty`. A file's id is honoured only when both its commits are snapshots of that thread; anything else opens as
`Unreadable` and git is not given it. The list last made for each scope is kept on the thread (at most 2,000 entries
each); an id from an older list is listed again. A carriage return at a line's end is dropped without a note line:
`FileDiffCompleted.LineEndingsOnly` says when the removed and added lines differ in nothing else. The pace between
batches is measured on the engine's `TimeProvider`.

## 9. Contracts and Core interfaces

### 9.1 `Saffron.Contracts` additions (one step-0 commit, then frozen)

As built by step 0 in `src/Saffron.Contracts/Changes/` (`ChangesState.cs`, `FileDiff.cs`, `IChangesService.cs`) and
**frozen**. The code's comments are the contract; the three rules the first draft of this section left open are
X2d-0-1 and X2d-0-2 ([section 15](#15-workstreams)).

```csharp
namespace Saffron.Contracts.Changes;

public enum ChangesScope { ThisRound, WholeThread }

/// <summary>Why there is no list. None: there is one.</summary>
public enum ChangesEmpty
{
    None, Scratchpad, NotARepository, GitUnavailable, NothingRecorded, NoRoundYet, NoChanges, Unreadable, TooLargeToList,
}

public enum ChangeKind { Added, Modified, Deleted }

/// <param name="Id">Opaque. The UI hands it back to open the file and never reads it.</param>
/// <param name="Path">For display only: '/'-separated, made safe to draw by Core.</param>
public sealed record ChangedFile(string Id, ChangeKind Kind, string Path);

/// <param name="RecordedFrom">Set when the thread's first snapshot is a late baseline: changes before it were not recorded.</param>
public sealed record ChangesNotes(
    DateTimeOffset? RecordedFrom, bool OutsideChanges, bool Gap, int SkippedLarge, int SkippedNested, int SkippedOther);

public enum RecordingState { Idle, Recording, Failed }

/// <param name="MoreFiles">Files beyond the list's bound.</param>
/// <param name="SharedFolder">A My checkout thread: the folder is the user's, and other hands may change it.</param>
public sealed record ChangesSnapshot(
    ChangesScope Scope, ChangesEmpty Empty, IReadOnlyList<ChangedFile> Files, int MoreFiles, ChangesNotes Notes,
    RecordingState Recording, bool ThreadIsWorking, bool SharedFolder);

public abstract record ChangesDelta;
public sealed record ChangesReset(ChangesSnapshot Snapshot) : ChangesDelta;
public sealed record RecordingChanged(RecordingState Recording, bool ThreadIsWorking) : ChangesDelta;
public sealed record ChangesBatch(IReadOnlyList<ChangesDelta> Deltas);

/// <summary>Text: its lines follow. Every other kind: no line follows, and the panel says what the file is from the header alone (X2d-0-2).</summary>
public enum FileDiffKind { Text, Binary, TooLarge, ModeOnly, NestedRepository, Empty, Unreadable }
/// <summary>
/// Hunk: a hunk's header as git printed it, sent for every hunk, the first included; the panel draws "@@ path" in place
/// of a file's first. Note: a sentence the service writes about the line before it (a missing final newline) (X2d-0-2).
/// </summary>
public enum DiffLineKind { Hunk, Context, Added, Removed, Note }

/// <param name="Text">Without its marker; safe to draw.</param>
public sealed record DiffLine(DiffLineKind Kind, string Text, int? OldNumber = null, int? NewNumber = null);

public sealed record FileDiffHeader(
    string FileId, string Path, ChangeKind Change, FileDiffKind Kind, long? OldBytes, long? NewBytes, bool IsLink,
    string? OldMode, string? NewMode);

public abstract record FileDiffDelta;
public sealed record FileDiffOpened(FileDiffHeader Header) : FileDiffDelta;
public sealed record DiffLinesAppended(IReadOnlyList<DiffLine> Lines) : FileDiffDelta;
/// <param name="OmittedAtLeast">True when the count is a lower bound (the output bound was reached).</param>
public sealed record FileDiffCompleted(int ShownLines, int OmittedLines, bool OmittedAtLeast, bool LineEndingsOnly) : FileDiffDelta;
public sealed record FileDiffBatch(IReadOnlyList<FileDiffDelta> Deltas);

/// <summary>
/// What a thread changed, from its snapshots (feature 0005). Both streams end when cancelled or the thread is removed; a
/// file's stream also ends once it has sent the whole file (X2d-0-1).
/// </summary>
public interface IChangesService
{
    IAsyncEnumerable<ChangesBatch> ObserveAsync(ThreadId thread, ChangesScope scope, CancellationToken cancellationToken);

    /// <summary>A FileDiffOpened, the lines in batches (none for a file that is not rendered), then a FileDiffCompleted, and the stream ends.</summary>
    IAsyncEnumerable<FileDiffBatch> ObserveFileAsync(ThreadId thread, ChangesScope scope, string fileId, CancellationToken cancellationToken);
}
```

In `Saffron.Contracts.Threads`, appended with defaults (a view model ignores a delta it does not know):

```csharp
// ThreadSnapshot (ThreadItems.cs:67) gains: bool ChangesNotRecorded = false
public sealed record ChangesRecordingChanged(bool NotRecorded) : ThreadDelta;
```

`ChangedFile.Id` is `<from commit>:<to commit>:<ordinal in the list>`, made and read by Core only. It stays good for
as long as the two commits exist, so an open file does not break when a new snapshot arrives; the view model then
selects the same path in the new list.

### 9.2 Core (not Contracts)

```csharp
namespace Saffron.Core.Git;

/// <summary>Where a thread's snapshots are taken from and kept (feature 0005, section 3.1). Every path is absolute but Scope.</summary>
/// <param name="StoreDirectory">Saffron's own bare repository for the thread, in the data folder.</param>
/// <param name="SourceGitDirectory">The thread's own git folder: read only, for the seed and HEAD.</param>
/// <param name="CommonDirectory">Whose objects the store borrows and whose info/exclude it copies.</param>
/// <param name="Scope">The thread's working folder under the work tree, '/'-separated; empty for all of it.</param>
public sealed record SnapshotPlace(
    string ThreadId, string StoreDirectory, string IndexFile, string WorkTree, string SourceGitDirectory, string CommonDirectory, string Scope);

public sealed record SnapshotSkips(int TooLarge, int Nested, int Other);   // and SnapshotSkips.None

/// <param name="Seed"><c>kept</c>, <c>checkout_index</c>, <c>head_tree</c> or <c>empty</c>: for the log.</param>
public sealed record TreeCapture(string Tree, string? Head, SnapshotSkips Skips, string Seed, bool StoreMade);

public enum RawChange { Added, Deleted, Modified, TypeChanged, Other }

/// <param name="Path">The path's bytes as git printed them.</param>
public sealed record ChangedEntry(RawChange Change, string OldMode, string NewMode, string OldId, string NewId, ReadOnlyMemory<byte> Path);

public sealed record ChangeList(IReadOnlyList<ChangedEntry> Entries, int Total, bool TooLargeToList);

public sealed record DiffLimits(long MostBlobBytes, int MostLines, int MostOutputBytes);

/// <param name="Lines">Marker removed, decoded as UTF-8; not yet made safe to draw.</param>
public sealed record FilePatch(bool Binary, long? OldBytes, long? NewBytes, bool TooLarge, IReadOnlyList<PatchLine> Lines, int TotalLines, bool TotalIsAtLeast);

/// <param name="Marker">One of PatchMarkers.</param>
/// <param name="Text">Without its marker. A hunk header: the whole line as git printed it. A note: git's words without the backslash and the space.</param>
public sealed record PatchLine(char Marker, string Text, int? OldNumber, int? NewNumber);

// Added by step 0 so that streams A and B write the same strings (X2d-0-3):
public static class PatchMarkers { Context = ' ', Added = '+', Removed = '-', Hunk = '@', Note = '\\' }
public static class SnapshotKinds { Baseline, LateBaseline, BeforeTurn, AfterTurn }          // "baseline", "late_baseline", …
public static class SnapshotSeeds { Kept, CheckoutIndex, HeadTree, Empty }                   // "kept", "checkout_index", …
public static class SnapshotCodes { GitMissing, GitChanged, TimedOut, StoreFailed, StoreChanged, RepositoryUnreachable,
    WorkspaceMissing, TooManyFiles, TooMuchData, TooManyFilters, TreeChanging, GitFailed, StoreWriteFailed, RefExists }  // section 6.3's codes

// IGitTool gains:
//   Task<TreeCapture> CaptureTreeAsync(SnapshotPlace place, CancellationToken cancellationToken);
//   Task<string> WriteSnapshotAsync(SnapshotPlace place, int number, string kind, string tree, string? parent, DateTimeOffset at, CancellationToken cancellationToken);
//   Task<int> PruneSnapshotRefsAsync(SnapshotPlace place, IReadOnlySet<int> keep, CancellationToken cancellationToken);
//   Task<ChangeList> ListChangesAsync(SnapshotPlace place, string fromCommit, string toCommit, int mostFiles, CancellationToken cancellationToken);
//   Task<FilePatch> ReadPatchAsync(SnapshotPlace place, string fromCommit, string toCommit, ChangedEntry entry, DiffLimits limits, CancellationToken cancellationToken);
```

Each throws `GitOperationException` with one of section 6.3's codes (`SnapshotCodes`); git's standard error is never
carried. `WriteSnapshotAsync` alone also throws `ref_exists` (`SnapshotCodes.RefExists`; section 3.4, step 10), which
is never written to an event. `UnavailableGitTool` throws `git_missing`. `FilePatch.TotalLines` counts every line after
the patch's header, hunk headers and notes included; `Lines` holds the first `DiffLimits.MostLines` of them. As built
by step 0 in `src/Saffron.Core/Git/Snapshots.cs` and `GitTool.cs`; `Saffron.Git.GitTool` throws
`NotSupportedException` from `GitTool.Snapshots.cs` and `GitTool.Diff.cs` until stream A.

- `Saffron.Core.Changes` (new): `SnapshotRecorder` (the moments of section 6, the gate, the row and event),
  `SnapshotPairs`, `ChangesService` (implements `IChangesService`), `DiffText`, `ChangesOptions`.
- `Saffron.Core.Storage`: `SnapshotRecord(string ThreadId, int N, string Kind, string CommitId, string TreeId,
  string? HeadCommit, string? StepExecutionId, long EventSeq, bool Gap, SnapshotSkips Skips, DateTimeOffset CreatedAt)`;
  `InsertSnapshot : WriteOp`; `IThreadStore.ReadSnapshotsAsync`. Step 0 built them with their SQLite code.
- `Saffron.Core.Threads`: `EventKinds.Snapshot`, `SnapshotPayload` (and its `EventJson` entry), `SnapshotOutcomes`
  (`written`, `failed`): step 0. `ThreadEntry.Snapshots`, `SnapshotGate`, `ChangesNotRecorded`: stream B.
- `Saffron.Core.Providers`: `IProvider.TidyAsync(SessionDataRef, CancellationToken)` (section 6.2).
- `IAppPaths`: `SnapshotRoot`, `SnapshotDirectory(threadId)`.
- `SaffronEngine` exposes `IChangesService` as `SaffronEngine.Changes`; the heads register it. Step 0 did both, with
  `Saffron.Core.Changes.UnrecordedChangesService` behind the property until stream B puts `ChangesService` there
  (X2d-0-4).

### 9.3 Fakes

- `tests/Saffron.Engine.Testing/FakeGitTool` (`FakeGitTool.Snapshots.cs`): the five members in memory. A capture
  hashes the files under the place's work tree and scope (a real folder in the test's temporary directory) into a tree
  id; `FailNextCapture(code)`, `CaptureDelay`, `CaptureWaitsFor` and the call log (`capture`, `snapshot`, `prune`,
  `changes`, `patch`) let the engine's ordering and failure tests run with no git. As built: the store is the place's
  store folder, made on disk and left empty, so a deleted folder is a store that vanished (`StoreMade` again, old
  commits `git_failed`); `SnapshotRefs(place)` reads the refs; `HeadCommit` sets what a capture reports. It is not git:
  nothing is ignored, a `.git` entry is never read, a link is never followed, and a patch is one hunk (the lines both
  sides start and end with are context, everything between is removed then added).
- (Removed in review round 1, R14: nothing has been pending since stream A shipped the script, and the fixtures use
  `MigrationScripts.Embedded`.) `tests/Saffron.Engine.Testing/PendingMigrations`: the scripts in the store's `Migrations/Pending/`, built in by a
  glob. `tests/Saffron.Engine.Tests/TestScripts.All` and `StoreFixture.ScriptsWithPending` add them to the scripts the
  app is built with, so `EngineFixture`'s database has `git_snapshot` (X2d-0-5).
- `tests/Saffron.Contracts.Fakes/FakeChangesService` (`Set`, `SetRecording`, `SetFile`, `Remove`, `OpenWaitsFor`,
  `Observed`, `Opened`; a file's lines are sent as section 8.4 says, unpaced), `FakeWorld.Changes`, and fixtures in
  `Fixtures.Changes.cs`: `thread-with-changes` (the Main frame: three files, the fifteen lines of
  `Main.dc.html:203-217`, This round; Whole thread lists a fourth), `changes-scratchpad`, `changes-nothing-yet`,
  `changes-no-changes`, `changes-not-recorded`, `changes-binary` (every kind that is not rendered, a link and a deleted
  file), `changes-cut`, `changes-notes` (every note line at once) and `changes-20000-lines`. `FakeThreadService`
  applies `ChangesRecordingChanged` to its snapshot.
- `tests/Saffron.Git.Tests` keeps using real git in temporary folders (`GitSandbox`).

## 10. The panel

### 10.1 Element by element (`Main.dc.html:189-218`)

| Element | Frame | Built in 2d |
|---|---|---|
| The panel | `:189`: 420 wide, 1 px left border `border-color`, background `surface`, a column | `Saffron.UI/Changes/ChangesView`, a second column of `ThreadView`'s grid under the header row, beside the transcript, the event log and the composer (the frame's `aside` runs to the window's foot: `Main.geometry.json`, `aside:Changes`, x 1020, w 420) |
| Header row | `:190`: padding 12 16, gap 10, centred | As drawn |
| Title | `:191`: "Changes", 13 px, weight 600, `title-ink`, takes the free width | As built: `Text.BodySemibold`, which is 13 px at weight 600; `Text.PanelTitle` is the side panel's 12 px tracked title (X2d-C1) |
| Scope group | `:192`: gap 2, radius 8, background `surface-raised`, padding 2 | Two `ContentButton`s in a group named "Diff scope" |
| Scope button, pressed | `:193`: no border, radius 6, background `surface`, `title-ink`, padding 3 9, 12 px, weight 500 | As drawn. The reference boxes: "This round" 76.5 by 23.5, "Whole thread" 91.5 by 23.5 |
| Scope button, not pressed | `:194`: transparent, `title-ink`, 12 px, regular weight | As drawn; hover, focus and disabled are `PlaceholderButtonStates` (DQ-7) |
| File list | `:197`: padding 0 8 10, gap 2, Geist Mono 12 | A `VirtualList` of fixed-height rows. The frame gives the list no height limit: built as at most 8 rows, then it scrolls (DQ-66) |
| File row | `:198-200`: gap 8, radius 7, padding 5 8; the selected row `surface-active` and `title-ink` | A `ContentButton` per row |
| Mark | `:198-200`: 12 wide, weight 600; `A` in `ok`; `M` inherits | `D` is not drawn in any frame: built in `danger` (DQ-65) |
| Path | `:198`: takes the free width, one line, ellipsis at the end | As drawn; the full path is the row's accessible name |
| Diff area | `:202`: fills the rest, 1 px top border `border-color`, background `term-bg`, padding 10 0, Geist Mono 12, line height 1.7, `text-primary` | A `VirtualList`, `FixedRowHeight` 20.4 (12 by 1.7), a new text style `Text.DiffLine` |
| First line | `:203`: `@@ <path>` in `text-secondary`, padding 0 16 | As drawn, once per file. A later hunk's line is git's own `@@ -a,b +c,d @@` in `text-secondary` (DQ-69) |
| Context line | `:204`: two spaces, then the text | As drawn |
| Removed line | `:205`: `- ` then the text; background `danger` at 16% | As built: the role `diff-del-bg` (`Color.DiffDelBg`), which `DerivedRoles.AlphaOfRole` already generated as `danger` at 16%; the generator is unchanged (X2d-C1) |
| Added line | `:206`: `+ ` then the text; background `ok` at 16% | As built: `diff-add-bg` (`Color.DiffAddBg`), the same way |
| A long line | `:203-217`: `white-space: pre; overflow: hidden`: clipped, no wrap | Clipped as drawn (DQ-70) |
| Commit bar | `:219-223`: "Commits wait for the reviewer", Commit, Open PR | **Left out** (slice 5; the brief's default). The diff area runs to the foot. Recorded as a divergence in the geometry file's left-out list by name |

Sizes go in a new `Metrics.DiffPanel`; nothing is rounded (20.4 stays 20.4). Colours come from the generated
palette only.

### 10.2 States the frame does not draw

Proposed copy, all DQ-67 and DQ-68. Each is one or two lines of `Text.Caption` in `text-secondary`, in the diff
area, padding 10 16, unless said.

| State | `ChangesEmpty` or flag | Copy |
|---|---|---|
| A Scratchpad thread | `Scratchpad` | "The Scratchpad has no repository, so Saffron keeps no record of changes here." |
| A project that is not a repository, or one Saffron cannot use | `NotARepository` | "This folder is not a git repository Saffron can use, so changes are not recorded." |
| Git not found, refused or changed | `GitUnavailable` | "Saffron cannot run git, so changes are not recorded. See Settings, Providers." |
| No snapshot yet, the first is being taken | `NothingRecorded`, `Recording` | "Recording the starting point…" |
| A baseline, and the first turn still running | `NoRoundYet` | "Changes appear when this turn ends." |
| The round changed nothing | `NoChanges` | "No changes in this round." (Whole thread: "No changes yet.") |
| The thread is working, an earlier round is shown | `ThreadIsWorking` | A line above the file list: "Showing the last finished round." |
| A snapshot is being taken | `Recording` | The same line: "Recording changes…" |
| The last snapshot failed | `Recording = Failed` | The same line, in `danger`: "Changes from the last turn could not be recorded." What is listed is the last round that was |
| A snapshot can no longer be read | `Unreadable` | "These changes can no longer be read." |
| The list is slow to arrive (the thread's gate is held, or git is slow) | before the first `ChangesReset`, after 300 ms | "Reading changes…" (review R9; no sentence was proposed for it: PLACEHOLDER, DQ-85). A list that arrives sooner never shows it |
| A snapshot is being taken when the panel is opened | a first `ChangesReset` with no file, `Recording` | The line above the list, "Recording changes…", at once; the list follows when the snapshot has ended (review R9: the list waits for the thread's gate, which the snapshot holds, and the panel was blank meanwhile) |
| The list's stream, or a file's, ends with an exception | none: the stream faults | The same sentence as `Unreadable`, in place of the list or under the file's `@@ <path>` line; the exception's type goes to the log (2105) and the window goes on (review R9) |
| Too many files to list | `TooLargeToList`, `MoreFiles` | "Too many files changed to list." or a last row "and 312 more files" |
| A late baseline, outside changes, a gap, skips | `ChangesNotes` | One line each under the file list: "Changes before 14:02 were not recorded." "Includes changes made outside this thread." "Includes earlier turns whose changes could not be recorded on their own." "2 files too large to record. 1 nested repository is not recorded." |
| My checkout | `SharedFolder` | Under those: "Everything that changed in this folder since the thread began." (DQ-73) |
| No file selected | | The first file is selected when a list arrives |
| A file's lines are loading | before `FileDiffOpened` | The `@@ <path>` line alone |
| Binary | `Binary` | "Binary file. 48 KB, was 44 KB." |
| Too large | `TooLarge` | "Too large to show. 3.2 MB." |
| Mode only, link, nested, empty | section 8.3 | The note line of section 8.3 |
| Deleted | `ChangeKind.Deleted` | Its lines, removed; over the bounds, the same sentences |
| Cut | `FileDiffCompleted.OmittedLines > 0` | A last line in `text-secondary`: "4,512 more lines not shown." |

### 10.3 The Diff button and Ctrl+D (`Main.dc.html:107`)

- A `ContentButton` in the thread header after Pause: label "Diff" and the key cap, gap 8, radius 8, transparent,
  `title-ink`, padding 5 10, 13 px weight 500; 1 px border `accent` when the panel is open (`aria-pressed="true"`),
  `border-color` when closed (`WsNew.dc.html:70`). The reference box is 76.5 by 31. The Terminal button is slice
  7's. The placeholder Events and Delete buttons stay after it (DQ-72).
- The key cap comes from `IKeyboardService.Describe` ("Ctrl D" on Linux and Windows, the command key on macOS).
  The chord is registered while a thread is shown and toggles the panel from anywhere in the window. Once the
  terminal drawer exists, Ctrl+D there must reach the shell as end-of-input (DQ-76).
- Open or closed is one flag for the window, held in memory by `ThreadViewModel`'s owner, closed at start (O-12).
  The button is drawn for every thread; in a Scratchpad thread the panel opens and says why it is empty (AC-9).
- When `ChangesNotRecorded` is set the button's accessible name is "Diff, changes could not be recorded", so AC-7
  holds with the panel closed **for a screen reader only. Exactly what a sighted user sees with the panel closed:
  nothing.** The button looks as it always does, the thread carries no line, and the side panel no mark (confirmed
  from the code in review round 1, infosec F-5: `ThreadViewModel.DiffButtonName` is the flag's only use outside the
  panel). The failure is in the event log, and in the panel once it is opened. A visible mark on the button is DQ-72
  and a line in the thread DQ-75; neither is invented here (R-047).

### 10.4 Keyboard and accessibility

- Tab order: the header's buttons, the scope group, the file list, the diff. The scope group is one stop; Left and
  Right move between its two buttons and Space or Enter presses; each is named and says pressed or not
  (`SemanticProperties.Description`: "This round, selected").
- The file list is one stop. Up and Down move the selection, Home and End jump, and the diff follows after 150 ms
  of rest so that holding a key does not start a git per row. A row is named "Modified, src/core/session.ts".
- The diff list takes Page Up, Page Down, Home and End (`TakesPagingKeys`, as the transcript). A line is named with
  its kind first: "Added: provider: Provider,". Rows not realised are not in the accessible tree (the virtual
  list's recorded gap, `src/Saffron.UI/Controls/VirtualList.cs:23`); text selection across rows is the same gap.
- Escape in the panel moves focus to the composer and leaves the panel open. Ctrl+D closes it and puts focus where
  it was.
- The panel is a region named "Changes"; a state sentence of section 10.2 is announced when it replaces the list
  (`ScreenReader`).

### 10.5 At the minimum window

The minimum window is 960 by 640 (`Metrics.MinimumWindow`). With the rail (56) and the side panel (248) that leaves
656 for the thread and the panel together; a 420 panel would leave the thread 236. Built: the panel is
`clamp(main width - 356, 300, 420)`: 420 from a window of 1,080 up, narrowing to 300 at the minimum, where the
thread column keeps 356. With the side panel hidden the panel is 420 at every size. Provisional numbers in
`Metrics.DiffPanel`; DQ-71 asks for the rule.

### 10.6 Fidelity

Geometry at 1440 by 900, 1 px, three themes, with `thread-with-changes` (a superset of `thread-in-worktree`):
`tests/fidelity/Main.slice2d.json` is 2c's list plus

| Id | Compared | Why not the rest |
|---|---|---|
| `aside:Changes` | x, w | 2d has no workflow strip (slice 3), so the panel starts 46 higher than the frame (measured: y 102 for the frame's 148) and is that much taller |
| `h2:Changes` | x, h | Its width follows the scope group |
| `div:Diff scope`, `button:This round`, `button:Whole thread` | x, w, h | y as above |
| `button:Diff` (reference `button:Diff⌘D`) | w, h | Terminal is absent and two placeholder buttons follow, so x differs |

Left out by name: `button:Commit`, `button:Open PR`, `button:Terminal⌘T`, and what 2c left out. The file rows and
the diff lines have no boxes in the reference: `scripts/fidelity/check-slice2d.sh` with `drive_slice2d.py` captures
the fixtures of section 9.3 in three themes at 2x for review by eye against `docs/design/reference/`, and drives
Ctrl+D, the scope switch, the file list's keys and the 20,000-line file (time to first lines and the longest
dispatcher post are printed, not asserted).

### 10.7 What later slices put here

`WsDone.dc.html:109-136` turns the same panel into "Commit": the same header row (`:110-111`), the same file list
with tighter rows and no selection (`:114-120`, padding 3 8), then a form. `WsRounds.dc.html:117-146` is the Main
panel unchanged. So 2d builds three parts, each usable alone: the panel's frame and header row (a title and a slot
at the right), `ChangedFileList` (row padding and selection are parameters), and the diff list. Slice 5 swaps the
slot and the body and adds the Commit bar at the foot; it undoes nothing. "View the whole diff" (`WsDone:112`) is
the Changes panel with Whole thread.

### 10.8 As built (stream C, the panel; pending review by Gareth Hughes)

- **The panel** (`src/Saffron.UI/Changes/ChangesView.xaml`, `ChangesViewModel.cs`): a second column of `ThreadView`'s
  grid under the header row, to the window's foot. The header row (the title, the scope group of two `ContentButton`s),
  one line above the file list (a round still running, a snapshot being taken, or one that failed, in `danger`), the
  file list, one line per note under it, a 1 px rule, then the diff on `term-bg`. The Commit bar is left out. The
  panel's width is `Metrics.DiffPanel.WidthFor(main width)`: 420, narrowing to 300 where the thread column would lose
  its 356 (section 10.5).
- **The view model** takes `IChangesService`, the UI dispatcher, the clock and the thread's id. It asks for nothing
  until the panel is opened; closing it, switching scope and selecting another file each let go of the stream before,
  which is what stops a git still running. A list's rows and a file's rows are made on the thread that reads the
  stream; each list is one post and each batch of lines one post and one append (`VirtualRows.AddRange`). A new list
  selects the same path again and reads the file again only when its id changed; a scope switch always reads it again.
- **The file list** (`ChangedFileRowTemplate`): a `VirtualList` of 29.4 px slots (a 27.4 px row and the 2 px gap), at
  most eight in view (DQ-66). A row is a `ContentButton`: the mark in Geist Mono 600 (`Text.DiffMark`: A in `ok`, D in
  `danger`, M in the row's ink), the path cut at its end; the selected row's `surface-active` fill is a layer of its
  own. A list cut at the file bound ends with "and 312 more files", which is text and cannot be selected.
- **The diff** (`DiffLineRowTemplate`): a `VirtualList` with `FixedRowHeight` 20.4, 10 px above the first row and under
  the last, read from its top. `Text.DiffLine` is Geist Mono 12 at line height 1.7. A row view is pooled per look
  (plain, added, removed, secondary), so showing a row sets its text and its name only. The first line is `@@ <path>`,
  drawn the moment the file is selected; the first hunk's header gives way to it and later ones are git's own
  (X2d-0-2). A line longer than the panel is cut at the row's edge. A file that is not rendered, a link, a cut diff and
  a change of line endings alone are each a line in the secondary ink under the `@@` line or after the last line; a
  panel with no list says why in `Text.CaptionWrap` in the diff area. The sentences are in `ChangesSentences`.
- **Diff and Ctrl+D** (`ThreadViewModel`, `ThreadView.xaml`): a `ContentButton` after Pause with the key cap from
  `IKeyboardService.Describe`; its border is `accent` while the panel is open. The chord is registered while a thread
  is shown. The flag is `ChangesPanelState`, held by `WorkspaceViewModel` and handed to each thread it shows (O-12).
  The button's name is "Diff, changes could not be recorded" while `ChangesNotRecorded` is set.
- **Keyboard** (`Controls/KeyboardStop.cs`, `ChangesKeys.cs`; on Linux
  `Saffron.Platform.Linux/Input/ContainersAreNotKeyboardStops.cs`). **Wired on the Linux head only (review R16; beside
  X2d-A11's core-file limit, the other thing only that head does; R-046):** on the Windows and Mac head, never built,
  nothing makes a keyboard stop and the panel cannot be used from the keyboard. On Linux the scope group, the file list and the diff are
  one Tab stop each, in that order, each with the placeholder focus ring drawn inside its edge. In the scope group Left
  is This round and Right is Whole thread, and Space or Enter presses the other one (X2d-C3). In the file list Up,
  Down, Home and End move the selection, and the diff follows after 150 ms of rest. In the diff Up and Down move a
  line, Page Up and Page Down a page, Home and End to the ends. Escape in any of the three puts focus in the composer
  and leaves the panel open; Ctrl+D from inside the panel closes it and puts focus in the composer (X2d-C4).
- **Accessibility**: the panel is a group named "Changes", the scope group "Diff scope", its buttons "This round,
  selected" and "Whole thread"; the lists are groups named "Changed files" and "Diff"; a row is a button named
  "Modified, src/core/session.ts"; a line is a group named "Added: provider: Provider,". A state sentence is
  announced when it replaces the list. Rows not realised are not in the tree, and text cannot be selected across
  rows: the virtual list's recorded gaps.
- **`VirtualList`** gained what a list read from its top needs: `FollowsTail` (false: it starts at the top and rows
  added below never move it), `BottomInset`, `BringIntoView`, the line keys, fixed-height rows placed edge to edge on
  whole pixels (a 20.4 px line is drawn 20 or 21 px tall, no edge more than half a pixel from where the frame has it,
  so no line of the background shows between two filled rows), and one measure of each pooled view when it is first
  placed (a view that was never measured arranges its centred content at nothing).

## 11. Deletion, retention and agents

### 11.1 Deletion (AC-8)

A thread's snapshots are one folder and its rows. `RemoveFilesAsync`
(`src/Saffron.Core/Threads/ThreadEngine.Deletion.cs:294`) gains one step beside the blobs:
`PrivateFiles.DeleteDirectory(paths.SnapshotDirectory(threadId))`. No git runs and the repository is not needed.

| Path | What happens to the snapshots |
|---|---|
| Delete, Keep (a worktree thread; any other thread) | The gate is taken (a running snapshot is cancelled), rows go by cascade with `DeleteThread`, the folder is deleted. The kept worktree is untouched |
| The gate is not free within `ChangesOptions.DeletionGateWait` (30 s; infosec F-2) | Something of the thread's snapshots or diff has not ended (a git that will not die, a blocked read). The rows go and `deletion.pending.<thread>` is written as always; **no folder is touched now**, because something may still be in the store; the next start removes them as for a deletion cut short. Logged (1074). As first built the wait had no bound, and a FIFO at the user's `info/exclude` held the gate for ever |
| Delete, Remove | The same, then the worktree and branch as 2c |
| A deletion cut short, finished at start (`deletion.pending.<thread>`) | `RemoveFilesAsync` runs again; the folder's path comes from the thread id, so `PendingDeletion` gains no field |
| The repository moved or was deleted | The same: nothing of the snapshots was ever in it |
| A project removed from the list | Refused while it has threads (feature 0004, O-8), so there is nothing left to delete |
| A folder under `snapshots/` whose thread has no row and no pending deletion | Removed by the start-up sweep, as orphan scratch and blob folders are |
| A failure to delete | Logged with `FilesNotRemoved` ("snapshot folder"); the deletion stays pending and is retried at the next start |

Nothing is left "to git's own pruning": there is no object of Saffron's in the user's repository to prune.

**As built (stream B; X2d-B14).** `DeleteCoreAsync` cancels the thread's snapshot and diff work and takes the gate
before the row delete, and lets go of it after `RemoveFilesAsync`, so no git of Saffron's is in the store while it is
removed. When the row delete itself fails, the thread is whole again and gets a new cancellation source. The folder is
removed after the blobs and before the provider's files; a failure is logged with `What` "snapshot folder" and the
deletion stays pending. Project removal needed nothing: it is refused while the project has threads.

### 11.2 Retention

Snapshots are kept until their thread is deleted (O-13). There is no cap by age or size in 2d and nothing is
repacked. A thread's store holds the content of every file it changed at every turn, and for My checkout the
baseline's copy of the user's uncommitted and untracked files in the working folder (R-043, R-048).

### 11.3 Agents and snapshots

- **Read:** an agent cannot read any snapshot, **by the spawn contract's deny rules, by configuration; never run
  live (R-052, [ADR 0036](../decisions/0036-exception-slice-2d-residual-security-risks.md))**. The store is in the
  data folder: `sandbox.filesystem.denyRead` covers it for commands, and file tools are held to the working folder
  (feature 0004, section 5.5). The agent's own git is pinned to the thread's repository (contract 8,
  `SpawnContract.Version`; [ADR 0029](../decisions/0029-slice-2c-spawn-contract-and-isolation-canary.md)), where no
  snapshot is.
- **Write or forge:** it cannot write there either, and nothing in the user's repository names a snapshot.
- **Does it matter?** It would have, in the user's repository: section 2's fifth row. With the store it does not
  arise.
- **The git guard** ([ADR 0030](../decisions/0030-git-guard-refuses-commit-and-publish.md)) needs no change:
  `refs/saffron` does not exist where an agent's git looks. If the owner chooses ADR 0012's reading at review, the
  guard must treat a word holding `refs/saffron` as unsure, and R-043 must record that the sandbox does not stop
  `git cat-file` on another thread's baseline.

## 12. Logging

Source-generated `[LoggerMessage]`; `LogEventIdTests` keeps ids unique. **Never logged**: a path, a file name, a
branch, a ref name, a commit or tree id, git's standard output or error, a line of a diff, a config value, a
filter driver's name. A thread is named by its id (the correlation field) only. Counts, codes, kinds and
milliseconds are what is left.

| Id | Where | Logged | Fields |
|---|---|---|---|
| 1068 | Core | Snapshot written | kind, n, changed (bool), gap (bool), skipped too large, nested, other (counts), milliseconds |
| 1069 | Core | Snapshot not written (warning) | kind, code |
| 1070 | Core | Snapshots caught up at start | count, failures |
| 1071 | Core | Snapshot refs with no row pruned | count |
| 1072 | Core | Changes listed | scope, files (count), more (count), state code, milliseconds |
| 1073 | Core | File diff read | kind, lines, omitted, old and new sizes, milliseconds |
| 6006 | Saffron.Git | Snapshot store made | object format, milliseconds |
| 6007 | Saffron.Git | Private index seeded | seed code (`checkout_index`, `head_tree`, `empty`) |
| 6008 | Saffron.Git | Snapshot paths | to add, to remove, too large, nested, other (counts) |
| 6009 | Saffron.Git | Paths git passed over, counted as not recorded (warning; review round 1, F-1) | count |
| 6010 | Saffron.Git | The user's `info/exclude` is there and not honoured (a link, a special file, over the bound): what it ignores is recorded (warning, at each such capture; review round 2, G-3) | the thread's id |
| 1074 | Core | A thread is deleted but its folders are left to the next start: the snapshot gate was not free in time (warning; F-2) | the thread's id |
| 2303 | Saffron.Platform.Linux | The core-file limit could not be set (to one byte since feature 0040, AC-13; to zero before) (warning, once, when the Linux head's logging is up; F-8) | none |
| 6001, 6002 | Saffron.Git | As built, with new verbs | `store_init`, `source_head`, `seed_tree`, `seed_empty`, `snapshot_changed`, `snapshot_untracked`, `snapshot_force_remove`, `snapshot_update`, `write_tree`, `commit_tree`, `ref_write`, `refs_list`, `refs_delete`, `diff_list`, `blob_size`, `diff_patch`; since review round 1 `snapshot_refresh` (command 5a) |

The existing `FilesNotRemoved` line gains the word "snapshot folder". The log canary
(`No_tool_content_reaches_a_log`) gains a canary file name, a canary line of a changed file, and a canary in git's
standard error from a failing snapshot.

**Correlation fields (review R12).** A snapshot's lines carry `threadId` and, when the snapshot brackets a turn,
that turn's `stepExecutionId`. A list's and a file's lines carry `threadId` only: neither belongs to one turn, and
a round's two snapshots can be two turns'. There is no `runId` in 2d (no workflow run).

**As built (stream B).** 1068, 1069 and 1070 are in `ThreadEngine.Snapshots.cs`, 1071 in `SnapshotRecorder` (a
warning), 1072 and 1073 in `ChangesService`. 1072's state is the `ChangesEmpty` name. An exception the recorder did not
expect is logged as 1069 with `git_failed` and nothing of the exception. The canary is a test of its own,
`Nothing_of_a_snapshot_or_a_diff_but_counts_codes_and_kinds_reaches_a_log`; `No_tool_content_reaches_a_log` is unchanged.

## 13. Checks to run before building

Run by the engine developer, Linux, in throwaway folders **under `/home`**, with the installed git and, where the
floor matters, a 2.35.2 build if one is to hand. None needs the CLI, a token or the sandbox, so Y-1 does not block
them. **If a result differs from what the design assumes, stop and report before building on it.** Each check
names what changes if it fails.

Common setup, pasted once (no `cd`):

```sh
GIT="$(readlink -f "$(command -v git)")"; "$GIT" --version
W="$(mktemp -d "$HOME/saffron-v2d.XXXXXX")"; chmod 700 "$W"; mkdir -m 700 "$W/data" "$W/home" "$W/tpl"
PAIRS=(core.hooksPath=/dev/null core.fsmonitor=false submodule.recurse=false diff.ignoreSubmodules=all gc.auto=0
  maintenance.auto=false protocol.allow=never credential.helper= core.splitIndex=false core.untrackedCache=false
  core.autocrlf=false core.safecrlf=false core.attributesFile=/dev/null core.logAllRefUpdates=false commit.gpgSign=false)
# Saffron's git: environment from nothing and the pairs. SHOME: another HOME. EXTRA: more variables.
sgit() { local e=(PATH="$PATH" HOME="${SHOME:-$HOME}" LC_ALL=C GIT_TERMINAL_PROMPT=0 GIT_NO_REPLACE_OBJECTS=1 GIT_EDITOR=true
    "GIT_CONFIG_COUNT=${#PAIRS[@]}") i=0 p
  for p in "${PAIRS[@]}"; do e+=("GIT_CONFIG_KEY_$i=${p%%=*}" "GIT_CONFIG_VALUE_$i=${p#*=}"); i=$((i+1)); done
  env -i "${e[@]}" "${EXTRA[@]}" "$GIT" --no-pager "$@"; }
# The user's repository: one commit, then an uncommitted edit, an untracked file and an ignored one.
R="$W/repo"; mkdir -p "$R/src"; printf 'one\ntwo\n' > "$R/src/a.txt"; printf 'keep\n' > "$R/b.txt"; printf '*.log\n' > "$R/.gitignore"
EXTRA=(); sgit -C "$R" init -q -b main; sgit -C "$R" add -A; sgit -C "$R" -c user.name=t -c user.email=t@invalid commit -qm c1
printf 'one\ntwo\nmine\n' > "$R/src/a.txt"; printf 'new\n' > "$R/untracked.txt"; printf 'x\n' > "$R/build.log"
# The store (section 3.4, step 2) and the private index.
S="$W/data/store.git"; IDX="$W/data/index"
sgit init -q --bare --template="$W/tpl" --object-format=sha1 --initial-branch=saffron "$S"; rm -rf "$S/hooks"
printf '%s\n' "$R/.git/objects" > "$S/objects/info/alternates"
printf '* -text -eol -crlf -filter -ident -working-tree-encoding\n' > "$S/info/attributes"
xgit() { local EXTRA=("GIT_INDEX_FILE=$IDX" "${MORE[@]}"); sgit "$@"; }   # a call with the private index
wgit() { xgit -C "$R" --git-dir="$S" --work-tree="$R" "$@"; }             # … that reads the work tree
state() { find "$R" -type f -print0 | sort -z | xargs -0 sha256sum | sha256sum; }   # every byte, the git folder included
snap() {  # snap <n> [parent]: steps 4 to 10 of section 3.4, without the vetting; prints the commit
  { wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all | tr '\0' '\n' | grep -v '^:'
    wgit ls-files -z --others --exclude-standard | tr '\0' '\n' | grep -v '/$'; } | tr '\n' '\0' |
    wgit update-index -z --add --remove --replace --stdin || return 1
  local t c; t="$(xgit --git-dir="$S" write-tree)" || return 1
  c="$(MORE=('GIT_AUTHOR_DATE=@1700000000 +0000' 'GIT_COMMITTER_DATE=@1700000000 +0000'); xgit -c user.name=Saffron \
      -c user.email=saffron@localhost --git-dir="$S" commit-tree --no-gpg-sign ${2:+-p "$2"} -m "saffron snapshot $1 after_turn" "$t")" || return 1
  sgit --git-dir="$S" update-ref --no-deref "refs/saffron/threads/t1/$1" "$c" "" && printf '%s\n' "$c"; }
MORE=(); cp -p "$R/.git/index" "$IDX"
```

| # | Claim (section) | Do | Expect | If it fails |
|---|---|---|---|---|
| V2d-1 | A bare store works with `--work-tree`; the work tree's `.git` is never listed; paths are relative to the top; the argument lists are accepted (3.3) | `wgit ls-files -z --others --exclude-standard \| tr '\0' '\n'`; `wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all \| tr '\0' '\n'`; `C0="$(snap 0)"; echo "$C0"`; `sgit --git-dir="$S" ls-tree -r --name-only "$C0"`; then run each list of section 3.3 once as written | First: `untracked.txt` only (no `build.log`, nothing under `.git`). Second: a raw line and `src/a.txt`. The tree: `.gitignore`, `b.txt`, `src/a.txt`, `untracked.txt`. Every list exits 0 | If git refuses a work tree with a bare store: make the store non-bare (`<dir>/store/.git`), pass `--work-tree` on every call, the diff calls naming an empty folder. If `.git` is listed: Saffron drops any path with a `.git` part in step 6 |
| V2d-2 | Nothing of the user's is written (3.7) | `B="$(state)"; touch "$W/mark"; printf 'two\n' >> "$R/b.txt"; B2="$(state)"; C1="$(snap 1 "$C0")"; rm "$R/src/a.txt"; B3="$(state)"; C2="$(snap 2 "$C1")"; [ "$B3" = "$(state)" ] && echo same; sgit -C "$R" for-each-ref; sgit -C "$R" status --porcelain` | `same`; no ref of Saffron's; `status` as before the snapshots. Each `state` taken just before a snapshot equals the one just after | Stop: the design's first promise is broken |
| V2d-3 | A copied seed that git cannot read falls back (3.4, step 7) | In fresh copies of `R`: `git update-index --split-index`; `git sparse-checkout init --cone --sparse-index` with a folder left out; a half-finished merge with a conflict; `git add -N` of a new file. Each time `cp -p` the index and `snap 0` | Works, or fails with an exit code the fallback can catch; record which, and the standard error's first words for the code mapping | A case that corrupts silently (a tree missing tracked files with exit 0): seed from `HEAD`'s tree always (O-2 b) and accept the cold first snapshot |
| V2d-4 | Snapshots are byte-exact and no filter runs (3.2) | `SHOME="$W/home"`; in `$W/home/.gitconfig`: `core.autocrlf=true`, `filter.evil.clean` = a script that touches `$W/marker-clean`, `filter.evil.required=true`. In `R`: `.gitattributes` with `* text eol=crlf`, `*.bin filter=evil`, `*.id ident`, `*.u16 working-tree-encoding=UTF-16`; files `c.txt` (CRLF and LF mixed), `d.bin`, `e.id` (holding `$Id: x $`), `f.u16` (bytes that are not UTF-16). `snap`, then for each file compare `sha256sum` of the file with `sgit --git-dir="$S" cat-file blob <commit>:<path> \| sha256sum` | Equal for every file; no marker; the snapshot does not fail on `f.u16`. **Positive control:** empty `info/attributes`: the marker appears and bytes differ | The second lock (filter pairs) already holds for filters. For `ident`, `eol` and the encoding there is no config switch: use `--attr-source=<empty tree>` and raise the git floor to the release that has it, or record snapshots as not byte-exact for such files |
| V2d-5 | Nested repositories are named, not opened (3.4, step 5; section 4) | In `R`: `git init n1` (no commit); `git init n2` with a commit and a config holding `core.fsmonitor` = a marker script; `mkdir n3; echo 'gitdir: ../n2/.git' > n3/.git`; a tracked gitlink `mod` (`update-index --add --cacheinfo 160000,<sha>,mod`, commit) with `git init mod` and a commit inside. `wgit ls-files -z --others --exclude-standard \| tr '\0' '\n'`; `wgit diff-files …`; `snap` | `n1/`, `n2/`, `n3/` each as one entry ending `/`; no file inside them; `mod` in neither list; no marker; `snap` exits 0 | If files inside are listed: step 6 drops any path with a parent that holds a `.git` entry. If `ls-files` fails on `n1`: the same walk is done by Saffron for untracked paths and `ls-files` gets `--directory` |
| V2d-6 | Special files and links (section 4) | In `R`: `mkfifo p`; `ln -s /etc/passwd l1`; `ln -s src l2`; replace tracked `b.txt` by a folder holding `x`; move `src` aside and `ln -s /etc src`. `timeout 5` on the `ls-files` and on `printf 'src/a.txt\0' \| wgit update-index -z --add --remove --stdin` | `ls-files` returns within the timeout and does not list `p` as a file it would open; `l1` and `l2` are stored with mode `120000`; `update-index` refuses `src/a.txt` behind the link or treats it as missing; it never stores `/etc`'s `a.txt` | If git follows the link: step 6's check of every parent is the only lock; add a test that fails without it |
| V2d-7 | No hook fires on plumbing (3.2) | In the store: executable `hooks/post-index-change` and `hooks/reference-transaction` that touch markers; `snap`. **Positive control:** the same with `core.hooksPath` dropped from `PAIRS` | No marker; with the control, both markers | Stop |
| V2d-8 | The commit: fixed identity, dates, no signing, repeatable (3.5) | `$W/home/.gitconfig`: `commit.gpgSign=true`, `gpg.program` = a marker script, `user.name`, `user.signingkey`. Two stores from the same tree: `snap 0` in each; `sgit --git-dir="$S" cat-file -p <commit>` | The same commit id in both; `author Saffron <saffron@localhost> 1700000000 +0000`, the same committer; no `gpgsig`; no marker | Stop if anything is signed or carries the user's identity |
| V2d-9 | The ref is created only when absent; deletion by standard input; no reflog (3.3, 3.5) | `snap 0` twice with the same number; `printf 'delete refs/saffron/threads/t1/0\0%s\0' "$C0" \| sgit --git-dir="$S" update-ref --stdin -z`; `ls "$S/logs"` | The second fails; record the standard error's words for `ref_exists`; the delete succeeds; no `logs` folder | Use `create` in `--stdin` form for the write |
| V2d-10 | The diff: shapes, and no driver runs (section 8) | Snapshots around: a text edit, a file with a NUL, `chmod +x`, a link retargeted, a deletion, an empty new file, a file with no final newline, CRLF made LF, names with a space, a quote, a newline and a byte `\xff`, a 2 MiB text file. `.gitattributes` in the tree: `*.txt diff=evil`; `$W/home/.gitconfig`: `diff.external`, `diff.evil.command`, `diff.evil.textconv` = marker scripts. Run commands 14, 15 and 16 (the last with `core.bigFileThreshold=1m` added to `PAIRS`) | Raw entries as section 8.1; `Binary files … differ` for the NUL file and the 2 MiB file; mode-only prints `old mode`/`new mode` and no hunk; no marker. **Positive control:** `git diff --ext-diff --textconv` in `R` with that config fires them | Any marker: stop. A shape that differs: fix the parser's table, not the design |
| V2d-11 | Sparse checkout through the copied seed (section 4) | A clone with `git sparse-checkout set src`; copy its index; `wgit diff-files …` | Files outside the cone are not listed as deleted | Section 4's row already says what follows; record it in R-047 |
| V2d-12 | A file changing under git, and a stale lock (section 4) | A loop rewriting a 20 MiB file while `snap` runs, ten times; then `touch "$IDX.lock"` and `snap` | Record the exit code and the standard error's first words for `tree_changing`; with the lock, a failure naming it, gone after the lock is removed | None: this sets the code mapping and the retry |
| V2d-13 | Cost (3.6) | On this repository and on the largest the developer has: time `snap 0` with the seed copied, and with `rm "$IDX"; xgit --git-dir="$S" read-tree <HEAD>` first; then `snap` with nothing changed and with 10 files changed; `du -sh "$S"`; 5,000 new 4 KB files with and without `core.fsyncMethod=batch` in `PAIRS` | Numbers into section 3.6. Hoped for: unchanged and 10-file snapshots under 500 ms | Over 2 s for an unchanged tree: the before-turn snapshot (O-4) is put back to the owner with the numbers. Slow new files: add the `batch` pair |
| V2d-14 | Whether git touches the user's object files (section 2) | After V2d-2: `find "$R/.git" -newer "$W/mark" -type f` | Nothing, or only `objects/` files with a newer time and the same bytes; record which | Any other file, or changed bytes: stop |
| V2d-15 | The repository's config is never opened by a snapshot or a diff (section 2) | `strace -f -e trace=openat,execve -o "$W/trace"` around one `snap` and around commands 14 to 16; `grep -c "repo/.git/config" "$W/trace"`; `grep execve "$W/trace"` | 0 opens of the user's `config`; the only programs started are git's own | A non-zero count: section 2's second bullet is false; ADR 0028's scan of the user's repository must then run before every snapshot, and a repository with includes gets none |
| V2d-16 | The lists (8.4, 10.1) | With the `changes-20000-lines` fixture on the Linux head: time from selecting the file to its first lines; the longest dispatcher post while batches arrive; frame time while scrolling; a 5,000-character line in a `Label` with no wrap; a 2,000-row file list | First lines within 300 ms; no post over a frame or two; the long line is clipped and the row keeps its height | Smaller batches; if a 408,000-pixel canvas misbehaves, the diff list pages its rows as the transcript does |

In the table a pipe inside a command is written `\|`; type `|`. Results go in a section 13.1, as feature 0004's
did.

### 13.1 Results (engine developer, 2026-12-01, git 2.53.0, Linux)

Setup as section 13 asks: git 2.53.0 (`/usr/bin/git`), kernel 7.0.0-44-generic, ext4, 16 cores, 2026-12-01. Every
check ran in a throwaway folder under `~/.cache/saffron-v2d/` (under `/home`; deleted afterwards), never in this
repository's work tree and only against repositories made there. The section's pasted setup is
`spikes/s3-cli/v2d/common.sh`; one script per check beside it; `run-all.sh` runs them all again. Three things
differ from the pasted setup and change no command under test: `HOME` is an empty folder unless a check plants a
config (so the developer's own global config plays no part); `snap` is NUL-safe (V2d-10's name with a newline);
controls drop one pair or flag at a time. No 2.35.2 build was to hand and the network was down, so **the floor
version is still owed** for every row. V2d-16 was run later by stream C, on the panel it needs (its row below).

**No stop condition was hit.** V2d-2: nothing of the user's is written, byte for byte, in a main checkout and in
a linked worktree. V2d-15: no snapshot or diff command opens the repository's config. V2d-7, V2d-8, V2d-10: no
hook, signing program or diff driver ran, and each positive control fired. V2d-14 found the allowed case (times of
borrowed object files change, bytes do not). **O-1 (a bare store per thread with alternates) works as designed.**
Every argument list of section 3.3 was accepted by git as written; none needed correcting. Eight results differ
from what the design assumed (Z2d-1 to Z2d-8, under Decisions); the two that matter most are Z2d-1 (a removal
behind a link must go through `--force-remove`) and Z2d-2 (git dies with SIGBUS on a file truncated under it).

| # | What was run | Result | What was seen | What it changes |
|---|---|---|---|---|
| V2d-1 | `v01-v02-v14.sh`: the two listings, `snap 0`, then each list of section 3.3 once as written (commands 1 to 16, scoped and unscoped), in a main checkout and a linked worktree. `v01-extras.sh`: a SHA-256 repository, a repository path with a space and a quote, a scope and a file name with pathspec magic in it, a `clone --shared` repository | **Passed** | `ls-files --others`: `untracked.txt` only. `diff-files`: one raw line and `src/a.txt`. Tree: `.gitignore`, `b.txt`, `src/a.txt`, `untracked.txt`. Every list exit 0. Neither `.git` (folder or worktree file) is listed or recorded. The store's `config` is three `core` lines; `HEAD` names the unborn `refs/heads/saffron`. A file that replaced a folder is settled by command 8's `--replace` alone. SHA-256: 64-character ids, store format `sha256`. The store follows the repository's own alternates | 3.3's "unverified" paragraph replaced. Nothing else |
| V2d-2 | The same script: SHA-256 of every file under the repository (git folder included) before and after `snap 1` (an edit) and `snap 2` (a deletion); the user's index's time, inode and size; `for-each-ref`; `status`. Again in a linked worktree, over the main repository and the worktree together. **Control:** one `update-index --add` with no private index and the user's git folder | **Passed (stop condition not hit)** | `same` after each snapshot, in both kinds; the user's index unchanged in time, inode and size; only `refs/heads/*` in the user's repository; `status` as before. The control changed the state | Nothing |
| V2d-3 | `v03-seeds.sh`: copy the index and `snap 0` after `update-index --split-index`; `sparse-checkout init --cone --sparse-index`; cone with a full index; a merge stopped on a conflict; `git add -N`; index version 4 with the untracked cache; an unborn `HEAD` (seed empty). The snapshot's tree compared with the files on disk, blob by blob | **Differs (Z2d-3); no silent loss** | Split: `diff-files` (command 5) and `ls-files` exit 128, "…/sharedindex.<id>: index file open failed: No such file or directory"; after `read-tree HEAD` the snapshot is right. A garbage index: exit 128, "bad signature". Sparse index: read and expanded, files outside the cone kept in the tree, an advice hint on standard error. Conflict: `diff-files` prints a `U` line and an `M` line for the path; the snapshot records the file with its markers and no unmerged entry is left; `write-tree` on the untouched seed fails "unmerged … error building trees" (128). Intent-to-add: status `A`, recorded. Version 4: kept as 4. In every case that exited 0 the tree equals the files on disk | 3.4 steps 4, 7 and 8; section 4's seed row |
| V2d-4 | `v04-attributes.sh`: the section's plants (global `core.autocrlf=true`, a required clean filter, a process filter; tree attributes `text eol=crlf`, `filter`, `ident`, `working-tree-encoding=UTF-16`, a macro, a deeper `.gitattributes`), then each file's SHA-256 against its blob. **Controls:** empty `info/attributes`; that with the filter pairs; `info/attributes` with every pair but `core.hooksPath` dropped | **Passed** | As designed: all eight files equal, no marker, no failure on the bytes that are not UTF-16. Empty `info/attributes`: the clean filter's marker appears and the snapshot fails, "failed to encode 'f.u16' from UTF-16 to UTF-8". With the filter pairs only: no marker, still that failure (the pairs lock filters, not the rest). `info/attributes` alone, pairs dropped: all equal. `check-attr` from the store: all five attributes `unset` for every path | 3.2's "unverified" replaced |
| V2d-5 | `v05-nested.sh`: `n1` (no commit), `n2` (a commit, a config naming an fsmonitor program), `n3` (`.git` file naming `n2`), `n4` (`.git` file naming nothing), `n5` (an empty `.git` folder), `deep/n6`, a tracked gitlink `mod` with its own repository, dirty, with the fsmonitor config. **Controls:** `diff-files` without `--ignore-submodules=all`; that with the `diff.ignoreSubmodules` and `core.fsmonitor` pairs dropped too | **Passed, with two shapes to know (Z2d-7)** | `n1/`, `n2/`, `n3/`, `deep/n6/` each one entry ending `/`, no file inside; `mod` in neither list; `snap` exit 0; no marker; the gitlink stays in the tree untouched. `n4` and `n5` are no repositories to git: their files are listed and recorded as ordinary files. `git init` in a folder that already has tracked files: its files stay listed one by one. Control 1: `mod` is listed (the pair does not apply to `diff-files`; the flag is the lock). Control 2: the fsmonitor marker appears (git ran inside the submodule). Handed a nested file by name, `update-index` adds it without complaint: the vetting is Saffron's alone | 3.4 steps 4 and 5 |
| V2d-6 | `v06-special.sh`: a FIFO, a socket, links to a file, a folder and nowhere; tracked `b.txt` replaced by a folder; `src` replaced by a link to a folder outside holding `a.txt`, and by a link to `/etc`; a path whose parent became a file; a vanished path; an unreadable file and folder. `timeout 5` on the listing and on `update-index` | **Differs (Z2d-1)** | `ls-files --others` returns at once and lists neither the FIFO nor the socket; handed either, `update-index` exits 128 "unsupported file type". The three links are stored with mode `120000`, their text as the blob. `src/a.txt` behind the link: "is beyond a symbolic link", exit 128, nothing from outside stored, **and the same refusal for `--remove`**; one refused path undoes the whole call (a good path beside it was not added). `--force-remove` (command 7) removes it. A parent that became a file, a vanished path: command 8 removes them, exit 0. An unreadable file: exit 128 "open(…): Permission denied"; an unreadable folder: a warning, exit 0 | 3.3 rows 7 and 8; 3.4 steps 6 and 7; section 4's link and FIFO rows |
| V2d-7 | `v07-v08-v09.sh`: executable `post-index-change`, `reference-transaction` and four more in the store's `hooks/`; `snap`. **Control:** `core.hooksPath` dropped. Also `init` with and without `--template` under a user `init.templateDir` holding hooks | **Passed** | No marker. Control: both markers. Without `--template` six hooks were copied into the store; with the empty template the store has no `hooks/` and no `info/` | 3.2 (step 2 makes `info/`, Z2d-7) |
| V2d-8 | The same script: a global config with `user.name`, `user.email`, `user.signingkey`, `commit.gpgSign=true`, `gpg.program` = a marker, `i18n.commitEncoding=ISO-8859-1`; two stores from one tree. **Control:** `commit-tree -S` | **Passed; one difference (Z2d-4)** | The same commit id in both stores; `author Saffron <saffron@localhost> 1700000000 +0000`, the same committer; no `gpgsig`; no marker. With the pair and `--no-gpg-sign` both dropped it is still not signed (plumbing signs only with `-S`); the control `-S` started the program. **The commit carried `encoding ISO-8859-1`** from the user's config; with `i18n.commitEncoding=UTF-8` in the pairs it does not, and the id is the same under an empty `HOME` | 3.2's pairs |
| V2d-9 | The same script: `snap 0` twice; the ref again with its own value and an empty old value; deletion by standard input with the right and a wrong old value; two deletions in one call; `ls "$S/logs"` | **Passed** | The second: exit 128, "fatal: update_ref failed for ref '…': cannot lock ref '…': reference already exists" (also when the value is the same). Delete: exit 0; with a wrong old value exit 128 "… is at <id> but expected <id>"; two in one call exit 0. No `logs` folder | 6.3: the words for `ref_exists` |
| V2d-10 | `v10-diff.sh`: two snapshots around the section's list (and a type change, a mode change with an edit, a new binary file, names with a tab, non-ASCII letters and a leading `-`); tree `.gitattributes` `* diff=evil`; global `diff.external`, `diff.evil.command`, `diff.evil.textconv`. Commands 14, 15, 16, the last with `core.bigFileThreshold=1m`. **Controls:** each flag and place one at a time; the user's own `git diff --ext-diff --textconv` | **Passed** | Raw entries as section 8.1 (`T` for the type change), names as bytes. `Binary files a/… and b/… differ` for the NUL file, the new binary file and the 2.9 MiB text file (171 bytes of output; without the pair a real patch; a 0.6 MiB file gets a patch). Mode-only: `old mode`/`new mode`, no hunk. No marker. The store reads no tree attribute for a diff (`check-attr`: unspecified), also with its `HEAD` pointed at a snapshot. A driver ran in one arrangement only: `--ext-diff --textconv` given **and** the driver named in the store's own `info/attributes` (with either alone, nothing ran). The user's `git diff` fired the command and the textconv | 8.2: shapes for the parser (Z2d-7) |
| V2d-11 | `v11-v12.sh`: a clone with `sparse-checkout set src`; copy its index; `diff-files`; `snap`. **Control:** the seed from `HEAD`'s tree | **Passed** | Only the edited `src/a.txt` listed; the tree keeps `docs/` as `HEAD` has it. Control: the three files outside the cone are listed (as deleted). A file written by hand outside the cone is not listed while its entry is skip-worktree; a new one there is | Section 4's sparse row; R-047 |
| V2d-12 | The same script, core limit 0: `update-index` ten times while a 20 MiB file is rewritten in place; five while it is appended to; five while it is replaced by rename; ten more with `core.bigFileThreshold=32k`; a stale `index.lock`; a stale ref lock; `kill -9` mid-write | **Differs (Z2d-2)** | Rewritten in place: git **killed by SIGBUS** in 7 of 10 runs (9 of 10 in an earlier run), no message, the shell reports 135; `index.lock` left each time, and `objects/??/tmp_obj_*` files. Appended, renamed: exit 0 every time. With the 32k threshold git streams instead of mapping: exit 128 "fatal: failed to read 16384 bytes from '<path>'", no lock left, blobs go to a pack; byte-exact on a quiet tree. Stale `index.lock`: exit 128, "fatal: Unable to create '…/index.lock': File exists."; gone once the lock is removed. A stale ref lock: the same words inside "cannot lock ref". The first run, before the limit was set: systemd-coredump kept a dump per crash and apport wrote a crash file; with the limit at 0 the crash is listed with no dump kept | 3.4 step 2; section 4's row; 6.3; sections 16 and 17 |
| V2d-13 | `v13-cost.sh` on a clone of this repository (1,402 files, 52 MB) and on `v13-make-large.sh`'s synthetic one (100,001 files, 970 MB, packed); warm cache (no root to drop it) | **Passed; one finding (Z2d-8)** | Section 3.6's table. Unchanged tree 26 ms and 131 to 135 ms; 10 files 39 ms and 158 to 182 ms; seed from `HEAD`'s tree 157 ms and 7.1 s; 5,000 new files 0.87 s and 1.0 s, the same with `core.fsyncMethod=batch`. Racy files: a seed taken in the checkout's own second makes `diff-files` re-read them at every capture until the private index is next written | 3.6. O-4 stays. No `batch` pair |
| V2d-14 | `find … -newer mark` after V2d-2; `v14-freshen.sh`: a snapshot of a file put back to its committed bytes, with the repository's objects loose, packed, and made read-only | **Passed with the allowed case (Z2d-6)** | After V2d-2: nothing under the user's git folder is newer. When the content is already there: the borrowed blob and tree files (loose), or the one pack file (packed), have a new modification time and the same bytes (`utimensat` in the trace), read-only or not; the content is not written to the store again | Section 2; 3.7's test; section 16 |
| V2d-15 | `v15-strace.sh`: `strace -f` (opens, execs, and every call that changes a file) around two snapshots and around commands 3, 4, 12 to 16, against a repository whose config has an fsmonitor program, an include, a required filter, `core.hooksPath`, hooks, `info/attributes` naming the filter. **Control:** the same snapshot with the git folder the user's | **Passed (stop condition not hit)** | 0 opens of the user's `config` in all three traces; the only programs started are `git` (and the script's own `bash`, `env`, `rm`); no marker. Under the user's git folder only `objects/` is opened, read-only: loose objects, `pack/`, and `info/alternates`, `commit-graph`, `multi-pack-index` (absent here); no open for writing; the one changing call is V2d-14's `utimensat`. Config opened: the store's only. Attributes opened: the store's `info/attributes`, the tree's `.gitattributes`, and `/etc/gitattributes` (Z2d-5; not opened with `GIT_ATTR_NOSYSTEM=1`). Command 2 opens the user's config, by design. Control: 12 opens of the user's config, and the filter, both hooks and the included fsmonitor program ran | Section 2; 3.2's environment |
| V2d-16 | Stream C, 2026-12-01, once the view models and a first cut of the panel existed and before the lists were finished on it: `scripts/fidelity/run-headless.sh <dir> --fidelity-fixture changes-20000-lines --fidelity-measure 6` (`Fidelity/Gtk4Shell.Changes.cs`; also the `perf` part of `check-slice2d.sh`). The hook closes the panel, opens it and writes `perf.json`: 20,000 rows of 20.4 px in one `VirtualList` with `FixedRowHeight`, the fake sending its eleven batches unpaced (the worst case: the engine paces them at 30 a second); every post to the UI thread timed by a wrapper the fidelity build puts round the dispatcher; frames from the GTK frame clock's before-paint to after-paint; then 6 s of scrolling in 240 px steps, End and Home; the box of the fixture's one 5,000-character line; Whole thread's 2,000 files, 60 Down keys and End. Debug build, Xvfb, GTK's cairo renderer, six runs on the final code, **on a machine the other two streams share and may have been building on (not checked)** | **Passed for the first lines and the long line. The post and frame targets were met in four runs of six** | **First lines:** applied 4.4 to 35.8 ms after the panel was asked to open, painted 36.6 to 139.5 ms (target 300 ms). All 20,000 lines painted 45.3 to 139.5 ms. **Longest post while the batches arrive:** 2.3, 2.3, 3.4 and 4.1 ms in four runs; **21.4 and 75.4 ms in the two runs that were slow throughout** (13 posts each; nothing else in those runs separates the panel from the machine). **Frames while loading:** longest 25.0 to 91.0 ms, one or two frames over 16.7 ms in every run (the frame that first lays the panel out). **Scrolling:** p50 6.1 to 7.5 ms; p95 7.2 to 8.1 ms in three runs, 13.7, 13.8 and 27.5 ms in the others; longest 20.7 to 82.7 ms; 1 frame over 16.7 ms of about 408 in three runs, 8, 11 and 50 in the others. 50 row views after loading, 116 after scrolling (four pools, one per look), never more; scroll extent 408,020 px (20,000 x 20.4 + 20) with no misbehaviour seen. **The 5,000-character line:** its row is 419 by 20 (the panel's width; 20.4 placed on whole pixels), its label 403 wide from the 16 px padding, the list's horizontal extent 419 for a 419 page: clipped at the row's edge, no sideways growth, the row keeps its height (also in the 2x captures). **2,000 files:** the list painted 36.8 to 46.9 ms after the scope was switched (92.5 ms in the slowest run); longest post 9.5 to 16.0 ms; 49 row views; holding Down: longest frame 19.5 to 44.3 ms | Nothing in the design: batches stay at 500 then 2,000, and the diff list does not page its rows. One thing was built because of what it found: a list's rows are made off the UI thread (the 2,000-file reset took a 16.9 ms post in the first run, before that change; 9.5 to 16.0 ms after). Run again at integration on both builds (the table under this one); the two slow runs did not recur. It is printed and not asserted |

Also seen, outside the numbered claims (`v01-extras.sh`): a repository that moved leaves git saying "unable to
normalize alternate object path" and failing at `write-tree`; a borrowed blob deleted from the user's objects
fails the next capture at `write-tree` ("invalid object … error building trees", 128), and step 8's reseed then
writes that content into the store.

**Left on this machine by the first V2d-12 run:** ten core dumps of `/usr/bin/git` in systemd's store (test data
only: random bytes and paths under the throwaway folder; root is needed to delete them, and they expire by
systemd's own rules). The apport crash file it made in `/var/crash` was removed.

**V2d-16 again, at integration** (2026-12-01, the other streams idle; the owner's desktop session, a browser and a
music player, was running; load average 0.5 at the start). The same hook, six runs each on the Debug build and on a
Release build made with `-p:SaffronFidelityHooks=true`, Xvfb, cairo. No run was slow throughout; the two slow runs of
stream C's six did not recur.

| | Debug, six runs | Release, six runs | Target |
|---|---|---|---|
| First lines applied, painted | 4.0 to 5.5 ms, 34.7 to 39.8 ms | 4.6 to 6.4 ms, 15.4 to 18.8 ms | 300 ms |
| All 20,000 lines painted | 42.6 to 49.5 ms | 46.0 to 52.3 ms | |
| Longest post while the 13 posts arrive | 2.0 to 3.3 ms; none over 16 ms | 2.0 to 3.6 ms; none over 16 ms | a frame or two |
| Frames while loading | longest 26.9 to 32.1 ms; 1 over 16.7 ms in every run | longest 23.5 to 28.4 ms; 1 in every run | |
| Scrolling 6 s (407 to 409 frames) | p50 5.5 to 5.9, p95 6.6 to 7.8, longest 15.9 to 22.1 ms; 0 to 2 frames over 16.7 ms, none over 33 | p50 5.8 to 6.2, p95 6.9 to 8.4, longest 21.1 to 25.3 ms; 1 or 2 over 16.7 ms, none over 33 | |
| Row views | 50 after loading, 116 after scrolling; extent 408,020 px | the same | |
| The 5,000-character line | row 419 by 20, label 403, horizontal extent 419 | the same | clipped, height kept |
| 2,000 files | painted 26.4 to 46.5 ms; longest post 8.5 to 18.9 ms (over 16 ms in 2 runs, never over 33); holding Down: longest frame 8.9 to 25.1 ms | painted 35.9 to 47.6 ms; longest post 8.6 to 19.5 ms (over 16 ms in 3 runs); longest frame 9.6 to 24.2 ms | |

Read plainly: the first-lines and long-line targets are met with a wide margin on both builds; "no post over a frame
or two" is met (nothing over 33 ms), but the one post that resets a 2,000-file list is over one 16.7 ms frame in 5 runs
of 12, and one frame in every load, the one that first lays the panel out, is 23 to 32 ms. Printed, not asserted.
Through the real engine and real git (the harness, not the head): a 25,000-line file's first 500 lines were handed
over 24 ms after it was asked for and its 20,000th after 381 ms, in eleven batches paced at 30 a second.

**Review round 1 (developer, 2026-12-01 and 02, git 2.53.0, the same machine).** Run in a throwaway folder under
`~/.cache/saffron-v2d-r1/` (deleted afterwards), `ulimit -c 0` in every shell that might crash git, one script per
check beside the others. V2d-17 to V2d-23 are the infosec audit's S1 to S7; V2d-24 is the review's R1.

| # | What was run | Result | What was seen | What it changes |
|---|---|---|---|---|
| V2d-17 (S1, F-1) | `v17-ntfs-names.sh`: files at `GIT~1/a`, `.git./a`, `.git /a`, `.GIT. ./a`, `sub/.git.../a`, `.git:stream`, `x\.git`, `x\.git\y`, `sub\git~1`, and beside them `git~2`, `.gitx`, `x\y`, `.gitmodules`, `.gitmodules ` and `GITMOD~1`; command 6, then command 8 with every listed path on standard input, all at once and one at a time; `ls-tree -r`. **Control:** the pair `core.protectNTFS=false` | **Differs from what the design assumed** | Command 6 lists all of them, exit 0. Command 8 prints "Ignoring path <path>" on standard error for the first nine and **exits 0**; the tree holds none of them and all of the others. One at a time: the same line, exit 0 each. Control: no line, every file in the tree. A **link** named `.gitmodules`, `.gitmodules ` or `gitmod~1` is ignored the same way (a regular file with those names is recorded) | 3.4 steps 6 and 7; section 4; `PathVetting.GitRefuses`; the count of "Ignoring path" lines |
| V2d-18 (S2, F-4) | `v18-stat-config.sh`: with each key in the sandbox HOME's global config, a snapshot, a change, the listing. `core.checkStat=minimal` and `core.trustctime=false`: a tracked file edited to the same length, a second later, its old time put back with `touch -r`. `core.ignoreStat=true`: a second edit of a file a snapshot had updated. `core.fileMode=false` with `chmod +x`. `core.symlinks=false` with a file replaced by a link. Each three ways: as built at c394fb6; with `GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1`; with explicit pairs. The seed's time is put a second after every file's, so no file is "racy" (when one is, git compares content whatever the keys say and nothing is missed) | **Three keys lose a change; two do not** | `checkStat=minimal`, `trustctime=false`, `ignoreStat=true`: **not listed** as built; listed with the global config off, and with the pairs. `fileMode=false`, `symlinks=false`: listed in all three (the status-change time moved), and the snapshot's tree had the new mode. The no-key control: listed. A global `core.excludesFile` is lost with the global config off and kept when handed over as a pair, written as `~/ignore` too; the default `$HOME/.config/git/ignore` applies with the global config off | 3.2: store calls read neither the global nor the system config, and the user's `core.excludesFile` is a pair (the preferred fix; the fallback pairs were not needed) |
| V2d-19 (S3, F-8) | `cat /proc/sys/kernel/core_pattern`; `v19-core-limit.sh`: under `ulimit -c 0`, a child `/usr/bin/git` ended with SIGBUS; `coredumpctl list` and `/var/crash` counted before and after; `coredumpctl info` of the new entry | **A finding** | `|/usr/lib/systemd/systemd-coredump %P %u %g %s %t %c %h %d %F`. `coredumpctl`: one entry more; `/var/crash`: unchanged. The entry: `Storage: none`, "terminated abnormally without generating a coredump". **It records the command line of the dead git.** The control with the limit raised (`CONTROL=1`) was not run: it would have left a dump on this machine | Section 16, the inventory's core-dump row and R-046: no core file, but the journal keeps the work tree's path, the store's and, for a diff, a file's path |
| V2d-20 (S4, F-2) | `v20-exclude-fifo.sh`: a FIFO at `<repo>/.git/info/exclude`: git's own listing under `timeout 5`, and a plain open for reading under `timeout 2` (what the copy did as first built). Then a FIFO, a link to a file outside and `/dev/zero` at the **store's** `info/exclude` | **As infosec said** | Git's listing returns at once (its git folder is the store; it never opens the repository's file). The plain open blocks until killed. At the store's own file: a FIFO blocks git's listing (killed at 5 s), a link is followed (its patterns apply), `/dev/zero` is read as no patterns | 3.4 step 2: the copy reads only a regular file, without blocking; the store's copy is always a regular file Saffron wrote, or absent. In the engine: before the fix `A_fifo_where_the_exclude_file_was_does_not_block_a_capture` ran to its 10 s bound |
| V2d-21 (S5) | `v21-diff-config.sh`: command 16 on one change, its output hashed, with each of `diff.noprefix`, `diff.context=0`, `diff.mnemonicPrefix`, `diff.renames=copies`, `diff.algorithm=histogram`, `diff.interHunkContext`, `diff.srcPrefix`, `diff.dstPrefix`, `diff.suppressBlankEmpty`, `color.diff=always`, `color.ui=always`, `core.quotePath=false`, `diff.indentHeuristic=false` in the global config, and again with the global config off | **Passed** | The same bytes in every case: `diff-tree` is plumbing and reads none of them, and the flags on the command settle the rest | Nothing. With F-4 the question no longer arises for a store call |
| V2d-22 (S6) | `git diff slice-2c-projects..c394fb6 -- tests/Saffron.Engine.Tests/packages.lock.json`, and the two files compared entry by entry | **Not only project references** | 242 lines added, none removed. 28 new entries: the 2 projects (`saffron.git`, `saffron.platform.linux`) and **26 packages they bring** (24 `Transitive`, 2 `CentralTransitive`: the GirCore bindings, WebKit, JavaScriptCore and Soup among them, and `Microsoft.Maui.*`), each at the version `src/Saffron.Platform.Linux/packages.lock.json` already has. No existing entry moved or went | X2d-I7 stands as recorded: the engine tests' closure now holds the GTK bindings. No package is new to the solution |
| V2d-23 (S7, F-3) | `scripts/fidelity/run-headless.sh` on the `thread-with-changes` fixture, with one context line of the fixture changed for the run (and put back) to `S7 before<U+2028>after <b>x</b> &amp; &lt;i&gt;`: the fake service hands a line to the panel as it is, so this is the label with nothing made safe | **Both as infosec asked** | **The GTK4 backend's `Label` breaks the line at U+2028:** the 20.4 px row held two lines, "S7 before" and "after …", each cut to half its height, so neither could be read. The markup is drawn literally: `<b>x</b> &amp; &lt;i&gt;` as those characters, nothing bold, no entity decoded | Section 8.2: U+2028 and U+2029 are separators in the shared rule, so neither reaches a label from the real service; nothing needed for markup |
| V2d-24 (R1) | `v24-refresh-tree-seed.sh`: a clean checkout, the private index seeded by `read-tree HEAD`, the listing; command 5a; the listing again. Then with a tracked file replaced by a FIFO and a tracked folder replaced by a link to a folder outside that holds the same bytes, command 5a under `strace` and `timeout 5` | **Passed** | 3 of 3 tracked files listed before, 0 after; exit 0. Hostile shapes: exit 0, no open of the FIFO, none under the outside folder or through the link; both paths are still listed (and then removed by command 7) | 3.3 command 5a; 3.4 step 6 |

**Review round 2 (developer, 2026-12-02, the same machine, git 2.53.0).** In `~/.cache/saffron-v2d-r2/`, deleted afterwards.

| # | What was run | Result | What was seen | What it changes |
|---|---|---|---|---|
| V2d-25 (N3) | `v13-make-large.sh` (the synthetic repository of V2d-13: 100,001 files, 970 MB, packed), then `v25-refresh-cost.sh`: three times, each on a fresh index seeded by `read-tree HEAD`: command 5, command 6, command 5a, commands 5 and 6 again, `write-tree`. Then with the lists scoped to `mod00` (5,000 files). Then a refresh killed after 1 s. Warm cache; load average 3 from another build on the machine | **Inside the before-turn budget here** | Command 5a: **2,371, 2,057 and 2,477 ms**; command 5 before it 225 to 233 ms with 100,001 listed, after it 32 ms with 0 listed; the capture in all 2,791, 2,468 and 2,895 ms. (For scale: V2d-13's first snapshot from a `HEAD` seed, through command 8, took 7.1 s on the same tree. Why the refresh is quicker was not looked into.) Scoped: command 5 lists 5,000, command 5a still takes 2,445 ms: **it has no pathspec and covers the whole index.** Killed: `index.lock` left, and all 100,001 are listed again: **no progress is saved** | 3.6; X2d-R1; R-049. Not measured: a cold cache, a tree on which 5a passes 30 s or 120 s |
| V2d-26 (G-1) | `v26-ignore-fifo.sh`: a FIFO named `.gitignore`, `.gitattributes` and, as a control, `not-a-git-file` in the work tree; commands 6, 5, 5a and 8 as Saffron runs them (the store, the private index, a store call's environment), each under `timeout 5`; with a racy index (files written in the index's own second) and a settled one. A FIFO named `.gitignore` one folder down. The user's own git in the repository with a FIFO named `.gitattributes` | **`.gitignore` as the lead verified; `.gitattributes` differs from the lead's note** | `.gitignore`: command 6 blocks (124) in both states and one folder down; commands 5, 5a and 8 do not. `.gitattributes`: command 6 does not block; **command 8 blocks in both states** (it hashes the file it adds, and git reads attributes to do so); **commands 5 and 5a block when the index is racy** and not when it is settled. The control name blocks nothing. The user's own git: `update-index --refresh`, `add` and `diff-files` block on a FIFO named `.gitattributes`, `ls-files --others` does not. (The lead's note for G-1 had "a FIFO named `.gitattributes` blocks none of the four": so it is when nothing has to be hashed or compared; with one new file, or a racy entry, it blocks) | Section 4's FIFO row; 3.4 step 6; R-047 and R-046 |

**Left on this machine by V2d-19:** one more line in systemd's journal for a dead `/usr/bin/git` whose command line
was `--no-pager -c alias.wait=… wait` (nothing of a repository). The throwaway folder is deleted.

**Still owed:** every row on the floor git, 2.35.2, which is CI's job once it runs the Git
tests per version (R-046's treatment); V2d-13 with a cold cache and on the owner's own largest repository.

## 14. Acceptance criteria: the design's reading and the tests

"Git test" is `tests/Saffron.Git.Tests` against real git in temporary folders; "Engine test" is
`tests/Saffron.Engine.Tests` against a real SQLite file, the fake provider and `FakeGitTool`; "Core test" is
`tests/Saffron.Core.Tests`; "Storage test" is `tests/Saffron.Storage.Sqlite.Tests`; "UI test" is
`tests/Saffron.UI.Tests`. Each enforcing line named below is broken once and seen red (corrections-log pattern 3).

| AC | Reading (sharpened where marked) | Checked by |
|---|---|---|
| AC-1 | **Sharpened:** the snapshot commit is under `refs/saffron/threads/<thread>/<n>` **in the thread's own store in the data folder** (O-1), not in the user's repository; "byte-for-byte" also covers the user's git folder: no object, ref, reflog, index or config change there. A baseline before the first turn; a snapshot after every turn end, changed or not | Git `A_snapshot_leaves_the_repository_and_the_work_tree_byte_for_byte` (main checkout and worktree; positive control), `A_snapshot_is_a_commit_of_the_working_folder_under_the_threads_ref`, `The_same_tree_parent_and_time_give_the_same_commit`, `A_ref_that_exists_is_not_overwritten`, `The_private_index_is_seeded_from_the_checkouts_index_and_falls_back_to_head`; `GitCommandsTests.Every_index_command_of_a_snapshot_names_the_private_index`; Engine `A_baseline_is_written_before_the_first_turn`, `A_snapshot_is_written_after_a_finished_a_failed_and_a_stopped_turn` (three rows), `An_unchanged_turn_still_writes_a_snapshot`, `A_turn_that_ended_with_no_snapshot_is_caught_up_at_start`, `The_runtimes_leftovers_are_tidied_before_a_caught_up_snapshot` |
| AC-2 | As written; the event also carries the kind and, on failure, a code and no commit; rows and events are read back by a second engine on the same file | Engine `Every_snapshot_appends_a_snapshot_event_with_its_number_and_commit`, `Snapshots_are_still_there_after_a_restart`, `A_ref_left_without_a_row_is_pruned_and_the_number_reused`; Storage `SnapshotsMigrationTests.A_slice_2c_database_with_a_thread_is_copied_and_then_gains_the_table`, `Snapshots_are_read_in_order_with_every_column_and_go_with_their_thread`, the shipped-hash test (`The_script_is_the_fifth_and_its_hash_is_in_the_shipped_list`) |
| AC-3 | **Sharpened:** "the last two snapshots" is the newest after-turn snapshot and the one numbered just below it, which is a before-turn marker when the folder changed between turns (O-4); "the baseline" is the thread's first snapshot | Core `SnapshotPairsTests` (a table: one turn, three turns, a marker between, a working thread, a late baseline, a gap); Git `The_list_names_added_modified_and_deleted_files`, `A_patch_is_parsed_into_context_added_and_removed_lines`; Engine `This_round_compares_the_turns_two_ends_and_whole_thread_the_first_and_last`; UI `The_panel_lists_files_with_their_marks_and_shows_the_selected_files_lines`, `Switching_scope_asks_for_the_other_comparison` |
| AC-4 | **Sharpened:** within the thread's working folder (O-6). What the user changes while a turn runs, or another thread changes in the same checkout, cannot be told from the thread's (section 5); what changed between turns is kept out of "This round" and noted on "Whole thread" | Git `An_untracked_file_is_added_and_an_ignored_one_is_not`, `A_file_ignored_only_by_the_users_info_exclude_is_not_recorded`; Engine `What_the_user_had_changed_before_the_thread_is_not_its_change`, `An_edit_between_turns_is_not_in_this_round_and_is_noted_on_whole_thread`, `A_project_at_a_subfolder_records_only_that_folder` |
| AC-5 | As written, and wider: also tree attributes that convert content, hooks that fire on plumbing, a nested repository's config, the user's global filter and diff drivers | Git `HostileRepositoryTests.A_hostile_tree_and_config_run_nothing_in_a_snapshot_or_a_diff` (V2d-4, 5, 7, 8 and 10's plants, each marker asserted absent, a positive control per plant), `A_snapshot_stores_each_files_bytes_whatever_its_attributes_say`, `A_nested_repository_is_counted_and_never_opened`, `A_link_is_recorded_as_a_link_and_never_followed` |
| AC-6 | **Sharpened** with section 8.3's numbers: binary and over 1 MiB are named with their size and not rendered; 20,000 lines then a count; 2,000 files then a count. "Does not block" means every git call and all parsing run off the UI thread and no batch applied on it holds more than 2,000 lines | Git `A_binary_file_is_reported_and_not_rendered`, `A_file_over_the_size_bound_is_not_asked_for`, `A_patch_over_the_line_bound_is_cut_with_the_exact_count`, `A_file_over_the_snapshot_bound_is_skipped_and_counted`; Engine `A_20000_line_diff_arrives_in_batches_of_at_most_2000`, `More_than_2000_files_ends_with_a_count`; Core `DiffTextTests` (controls, direction marks, tabs, long lines); UI `No_batch_of_lines_is_split_or_applied_off_the_dispatcher`, `A_binary_a_large_and_a_cut_file_each_say_so`; V2d-16 and the harness timing |
| AC-7 | **Sharpened:** "the thread says" is a line in the Changes panel, the Diff button's accessible name, and a `snapshot` event with `outcome: failed` in the event log (O-11). The turn's state, error and card are those of the same run with snapshots working | Engine `A_failing_snapshot_changes_nothing_about_the_turn` (one row per code of section 6.3, compared field by field with a run that succeeds), `A_before_turn_failure_lets_the_turn_start`, `A_snapshot_that_times_out_is_killed_and_recorded`; UI `A_failed_recording_is_said_in_the_panel_and_on_the_diff_button`; the log canary with a snapshot's file name, a diff line and git's standard error |
| AC-8 | **Sharpened:** the thread's whole store goes (refs, objects, private index), with its rows, in every deletion path; nothing was in the user's repository | Engine `Deleting_a_thread_removes_its_snapshot_store_whether_the_worktree_is_kept_or_removed` (two rows), `A_deletion_cut_short_removes_the_store_at_start`, `A_thread_of_a_moved_repository_still_loses_its_snapshots`, `An_orphan_snapshot_folder_is_swept`, `Deleting_during_a_snapshot_cancels_it`; `Delete_removes_everything_the_thread_owned` gains the folder and a `git_snapshot` row |
| AC-9 | As written; also when git is missing or the repository is one Saffron cannot use, each with its sentence | Engine `A_scratchpad_thread_and_a_folder_that_is_not_a_repository_take_no_snapshot` (`FakeGitTool` asserts no call), `Without_git_the_panel_says_changes_are_not_recorded`; UI `Each_reason_for_an_empty_panel_has_its_sentence` |
| End state | A worktree thread edits a file, asks before a command, and the diff shows the edit | M-D1; the command half as far as Y-1 allows (feature 0003) |

Also kept and extended: `GitArgumentsTests` (the new lists and the new variable names stay in `Saffron.Git`);
`ReferenceGraphTests`; the vendor-words guard (nothing in 2d names the vendor).

**Mutation checks worth doing** (each seen red, then restored):

| # | Break | Expected red |
|---|---|---|
| S1 | Drop `GIT_INDEX_FILE` from one index command | `Every_index_command_…`; with the git folder also pointed at the user's, the byte-for-byte test |
| S2 | Empty the store's `info/attributes` | `A_snapshot_stores_each_files_bytes_…` only; with the filter pairs dropped too, the hostile test (two locks: one alone stays green for filters) |
| S3 | Drop `core.hooksPath` for snapshot calls | The hostile test's two hook plants |
| S4 | Follow links in the vetting (`stat` for `lstat`) | `A_link_is_recorded_as_a_link_and_never_followed` |
| S5 | Pass folders to `update-index` | `A_nested_repository_is_counted_and_never_opened` |
| S6 | Drop `--no-ext-diff`, then `--no-textconv` | Green each alone (plumbing's default and no tree attributes); red only with the store's config replaced by one that names the driver locally: recorded as three locks |
| S7 | Let a snapshot exception escape `SnapshotRecorder` | `A_failing_snapshot_changes_nothing_about_the_turn` |
| S8 | Take the after-turn snapshot before `FinishAsync`'s write | `A_snapshot_is_written_after_…` (the order of events) |
| S9 | Skip the write when the tree is unchanged after a turn | `An_unchanged_turn_still_writes_a_snapshot`, and the pair table |
| S10 | Pair "This round" with the newest two rows of any kind | `SnapshotPairsTests`' working-thread row |
| S11 | Leave the store on deletion | The deletion tests |
| S12 | Write the old value as absent in `update-ref` | `A_ref_that_exists_is_not_overwritten` |
| S13 | Log a path in 6008 or 1073 | The log canary |
| S14 | Remove the 2,000-line cap on a batch | `A_20000_line_diff_arrives_in_batches_…` |
| S15 | Draw a direction mark as it is | `DiffTextTests` |

**Manual checks** (owner's machine and token):

| # | Check |
|---|---|
| M-D1 | End state: a New worktree thread on this repository, "add a line to README.md"; Ctrl+D; the file shows M with the line added; a second turn; This round and Whole thread differ |
| M-D2 | A My checkout thread on a scratch clone with an uncommitted edit and an untracked file of the owner's: neither shows; the agent's edit does; edit a file by hand between turns: it is not in This round, and Whole thread carries the note |
| M-D3 | In the user's repository after M-D1 and M-D2: `git for-each-ref`, `git status`, `git log --all --oneline \| head`, `git count-objects -v` show nothing of Saffron's snapshots |
| M-D4 | Delete both threads: `<data>/snapshots/` is empty |
| M-D5 | A generated 20,000-line change: the panel opens it without the window stalling |
| M-D6 | After M-D1 to M-D5, search `logs/` for a changed file's name and for a line of it: count zero |

**Automated (2026-12-03, [ADR 0043](../decisions/0043-live-checks-and-the-nightly-run.md)).** `scripts/fidelity/check-live.sh` runs these live on every nightly run (`scripts/dev/nightly.sh`; [docs/ci.md](../ci.md#live-checks-and-the-nightly-run-local-the-owners-machine)): the real app, engine, CLI (model haiku) and sandbox, read from AT-SPI, the database and the disk. Runs on 2026-12-03: CLI 2.1.334, 35 of 38 passed, 2 skipped, 1 false failure (this repository was being edited during the run), about $0.05, 285 s; CLI 2.1.335 through `nightly.sh` on a clone, 36 of 38 passed, 2 skipped, none failed, about $0.05, 311 s. **M-D1**, **M-D3** (the throwaway repository: `for-each-ref`, `status`, `log --all`, `count-objects -v` as before), **M-D4**, **M-D5** (time to the first lines and an AT-SPI read after it, reported) and **M-D6** are automated. **M-D2** (My checkout with the owner's own uncommitted work, and an edit by hand between turns) is not.

### 14.1 Integrated run (2026-12-01)

The integrating developer ran streams A, B and C together for the first time (merged head `716f457`). Each had been
tested alone: A against real git with no engine, B against `FakeGitTool`, C against `FakeChangesService`. **Every
departure below (X2d-I1 to X2d-I10) is pending review by Gareth Hughes.** Nothing of the user's was written or sent that
the design says is not, and the slice's end state is reached as far as Y-1 allows (a command asks, is allowed, and the
sandbox then cannot start it; feature 0003).

**What the first full run found.** 3,038 tests, 1 failed:
`WorktreeIsolationTests.A_send_to_a_worktree_thread_is_refused_once_a_new_preflight_could_not_check_isolation`. Not the
merge: a race in slice 2c's `ProviderSettingsService`. A preflight's callers were told its answer before the run was
taken off the service, so a send that asked just after could share the finished run and be judged on it (with the
window widened by 100 ms, five of the class's eight tests went red, one of them a thread start wrongly refused; green
with the order changed, X2d-I1). The Git tests under load then failed once in 25 runs
(`Git_ended_by_a_signal…`, `git_missing`), which is also what stream B saw in `GitPinTests`: a stand-in git written by
the test process and run at once meets "Text file busy" when another test forks at that moment (a probe: 110 of 2,400
the old way, 0 of 2,400 written through a child; 0 failures in 40 runs under load after, X2d-I2). The same runs showed
`Gits_own_failures_are_below_the_first_signal_exit_code` passing only while its folder was inside a checkout.

**Stream B's twelve assumptions about the real `GitTool`.**

| # | Assumption | Result | Evidence |
|---|---|---|---|
| 1 | A changing tree is retried once | **Did not hold; fixed (X2d-I3).** A's capture retried inside itself and B's recorder retried the capture: four attempts and three waits. One capture is now one attempt; the retry is the recorder's | Git `Git_ended_by_a_signal_fails_the_capture_as_a_changing_tree_and_the_next_capture_sweeps_what_it_left` (red first); Engine `A_tree_changing_under_git_is_tried_once_more_by_the_engine_and_only_once` (three deaths on offer, two taken) |
| 2 | `StoreMade` says every earlier snapshot is gone | **Did not hold; fixed (X2d-I4).** It was true only in the capture that made the store. When that capture failed after making it, the next said false, the engine named a parent the new store lacks, and git refused ("not a valid object") every later snapshot of the thread | Git `A_store_that_vanished_is_made_again_and_says_so` (red first); Engine `A_store_that_was_lost_and_then_met_a_failing_capture_is_still_known_to_be_new` |
| 3 | An unmoved folder gives the same tree id | Held | No before-turn marker between two turns, in the integrated tests and live with the real CLI between them |
| 4 | Cancelling is git killed and `OperationCanceledException` | Held | `Pausing_while_git_reads_the_tree_kills_git_and_ends_the_turn_as_stopped` (the waiting process is gone; no event for the attempt) |
| 5 | `ref_exists`, then prune, then write | Held | `A_ref_left_without_its_row_is_pruned_by_real_git_and_its_number_used_again` |
| 6 | A commit that has gone is `git_failed` | Held | `A_snapshot_whose_commit_has_gone_can_no_longer_be_read_and_the_other_rounds_still_can` |
| 7 | Mode-only is the same blob with both modes present; modes are git's six digits | Held | `What_git_says_of_a_mode_a_link_an_empty_file_a_missing_newline_and_line_endings_reaches_the_panel` |
| 8 | `TotalLines == 0` is an empty file | Held | The same test |
| 9 | A missing final newline is a note line after its line | Held | The same test; seen live |
| 10 | `git_missing` and `git_changed` from every member | Held | `A_git_that_changed_after_it_was_pinned_…`, `Without_git_a_project_thread_still_runs_…` |
| 11 | The engine's budget ends a command before git's own timeout, as `timed_out` | Held | `A_capture_that_outlasts_its_budget_is_killed_recorded_as_timed_out_and_the_turn_starts` (300 ms against 60 s) |
| 12 | The commit's time is cut to the second, the row's kept to the millisecond | Held | `A_worktree_turn_that_edits_…` reads the committer line against the row |

**Integrated tests** (`tests/Saffron.Engine.Tests/Integrated/`, 20 tests: the engine, a real SQLite file, the fake
provider, Saffron's real git, real temporary repositories; skipped off Linux). They found the two rows above and
nothing else in the product; three of the developer's own checks were wrong first (corrections log 34).

| AC | Test (`IntegratedChangesTests` unless said) |
|---|---|
| AC-1 to AC-4, restart | `A_worktree_turn_that_edits_adds_deletes_and_touches_an_ignored_file_shows_in_both_scopes`: both lists, every file opened, refs and events, the user's repository compared entry by entry with A's `RepositoryState` (everything that was there is byte for byte and time for time what it was; what is new is git's own `worktree add`), the worktree's files as the agent left them, then a restart |
| AC-1, AC-4, My checkout | `In_my_checkout_the_users_own_uncommitted_and_untracked_work_is_not_the_threads_change`: a staged edit and an untracked file of the user's are in the baseline and in neither list; a hand edit between turns is kept out of This round and noted on Whole thread; the user's git folder, index included, is untouched |
| AC-5 | `A_hostile_configuration_and_tree_run_nothing_through_the_engine`, with a positive control per plant. One program ran, and it is slice 2c's: `worktree add` checks files out with the user's own global filter drivers in place (ADR 0028) |
| AC-6 | `A_binary_file_a_large_file_a_long_diff_and_a_long_list_are_each_bounded_through_the_service` (2,000 of 2,053 files; 500 then 2,000-line batches; 5,001 omitted, exact; one file over 50 MiB and one nested repository counted) |
| AC-7 | `IntegratedGitFaultTests`: git changed after the pin (the log searched for the file's name, a line of it, commit and tree ids, the ref and both folders), the repository gone during a turn, git dying, git outlasting its budget, no git at all |
| AC-8 | `Deleting_a_thread_removes_its_real_store_whether_the_worktree_is_kept_or_removed` (two rows) |
| AC-9 | `A_scratchpad_thread_and_a_folder_that_is_not_a_repository_record_nothing_with_real_git` |
| 6.2 | `What_the_runtime_left_in_the_folder_of_a_turn_cut_short_is_tidied_before_the_real_capture` (the adapter stood in for by the fake provider's tidy-up) |
| O-6 | `A_project_opened_at_a_folder_under_the_repositorys_top_records_only_that_folder` (two rows) |

Thirteen enforcing lines were each broken once and the integrated tests run: the tidy-up before a caught-up capture;
`--exclude-standard`; X2d-I4's rule; the capture's own retry put back; the user's index touched when copied; the
attributes line; the folder left on deletion; a cancelled git reported as a timeout; `git_changed`; git's words for a
ref that exists; the look for the repository before git; mode-only; the engine's budget. All thirteen red.

**Live, through the harness** (CLI 2.1.333, untested, allowed with `allow-untested`: preflight passed in 2.3 s; git
2.53.0; the CLI's existing login, as 2c's run, because no token variable was set; Y-1 in force). Two throwaway
repositories under the home folder; everything deleted afterwards, the CLI's per-folder folders included.

| # | Check | Result |
|---|---|---|
| 1 | M-D1: a New worktree thread; Read, Edit `README.md`, Write `notes/new.txt`, Write `build.log` | **Passed.** Baseline before the agent's first message, snapshot 55 ms after the turn's end. Both scopes: `M README.md`, `A notes/new.txt`; the ignored `build.log` in neither; the file's five lines as git printed them. None of the CLI's placeholders in the worktree, the tree or the list |
| 2 | A second turn | **Passed.** No marker before it; This round `M src/a.txt`, Whole thread three files |
| 3 | A command (`git status`) | **As far as Y-1 allows.** The card, Allow once, then `apply-seccomp`: Failed `SandboxUnavailable`; the snapshot of the failed turn written |
| 4 | M-D3: the user's repository afterwards | **Passed.** New files: only `worktree add`'s own. Refs `main` and the thread's `saffron/` branch; status clean; 7 objects before and after; `fsck` silent |
| 5 | M-D2: My checkout over an uncommitted edit, an untracked file and an ignored one of the user's | **Passed.** Only `A agent.txt` in both scopes, shared folder said. The user's git folder byte for byte; the one time that changed is `info/exclude`, which slice 2c's tidy-up rewrites to the same 240 bytes |
| 6 | A hand edit and a 25,000-line file made by hand between turns | **Passed.** A `before_turn` snapshot; This round `M agent.txt`; Whole thread three files with "outside changes"; 20,000 lines in 11 batches, 5,001 omitted |
| 7 | M-D6: the logs searched for 17 things (file names, lines, commit ids, the ref, the branch, the data folder) | **Passed.** 0 files each |
| 8 | M-D4: delete with Keep, then Remove | **Passed.** `snapshots/` empty, no `git_snapshot` row, no `snapshot` event |
| 9 | The Linux head, real composition (no fixture, private HOME, throwaway keyring), on that data: `check-slice2d.sh` with `PARTS=real` | **Passed, 16 of 16.** The thread opens from the side panel with the panel closed; Ctrl+D; This round's row and git's lines; the scope switch; the open file kept across lists; Home and Down; Ctrl+D closes and reopens on Whole thread. Two captures reviewed by eye |

**Also run on the merged branch:** `check-geometry.sh` exit 0 with stream C's numbers (Main 31 of 34 in each theme, the
three known design defects); `check-slice2d.sh` exit 0, 58 of 58 over six scenarios, 39 captures.

**Seen and not fixed.** In the real head at 1440 wide, a real thread's title, path and branch chip are wider than the
header has room for, and the chip is drawn under Diff, Events and Delete: DQ-80's fault at the design size, not only at
the minimum window (fixtures have short titles). Clipping the group at the buttons' edge was tried and has no effect on
the GTK4 backend; what gives way is the designer's (DQ-80, DQ-81 stay open). A file row's order in the accessibility
tree is the order its pooled view was made in, not the order drawn (the virtual list's recorded gap).

**Not run.** A command that runs (Y-1). A token (the existing login was used). A turn cut short with the real CLI:
the tidy-up before a catch-up capture was seen only with the fake provider. The floor git 2.35.2. A real SIGBUS.
Windows and macOS. A screen reader. The overlay and pixel diff of ADR 0015.

| # | What is built | Instead of | Why |
|---|---|---|---|
| X2d-I1 | `ProviderSettingsService.RunPreflightAsync` takes the run off the service before it completes the run's task | Completing, then clearing (slice 2c) | A caller that asked after the answer shared the finished run; a worktree thread's start could be refused on a stale result |
| X2d-I2 | Tests write a stand-in program through a child (`GitSandbox.WriteExecutable`, `StandInExecutable.Write`: the same few lines twice, the Git tests having no reference to the testing project); the usage-error test uses an option git itself does not know | `File.WriteAllText` and run | "Text file busy" under load. **Not changed:** the adapter's and the bridge's tests write programs the old way; none failed in eleven full runs |
| X2d-I3 | `GitTool.CaptureTreeAsync` is one attempt; `GitOptions.TreeChangingRetryDelay` is gone | The capture's own retry (stream A) beside the recorder's (stream B) | Section 4 has one retry; the recorder's waits on the engine's clock inside its budget, and its second capture begins with step 2's sweep |
| X2d-I4 | A store is new until a snapshot is written into it: `saffron-snapshot`, a marker written after the first ref; `TreeCapture.StoreMade` is its absence. `FakeGitTool` follows, and refuses a parent it does not have | True only in the capture that made the store | Row 2 above. A crash between a store's first ref and the marker gives one more snapshot marked `gap` with no parent; harmless |
| X2d-I5 | `SnapshotRecorder` makes `<data>/snapshots` 0700 before a capture | Left to the umask (0775, under the 0700 data folder) | Seen live; as the worktrees' folder |
| X2d-I6 | `ChangesService` logs inside a `threadId` scope | 1072 and 1073, and git's lines under them, with no thread | Section 12; seen in the live log |
| X2d-I7 | `Saffron.Engine.Tests` references `Saffron.Git` and `Saffron.Platform.Linux` (its lockfile with them), compiles A's `RepositoryState` as a link, and `EngineFixture` takes a real git tool and file reader | No test with the engine and real git | This section. No package added |
| X2d-I8 | `saffron-harness changes`, and a project turn waits for its snapshot before the harness exits | No way to read changes from the harness | Checks 1 to 8 |
| X2d-I9 | `check-slice2d.sh` part `real` and the driver's `real` scenario, not in the default parts (it needs a data folder made with the harness) | Fixtures only | Check 9 |
| X2d-I10 | The two layout faults are left, with DQ-80 widened to the design size | A fix "if small" | Not small on this backend, and what gives way is not in the frame |

### 14.2 Review fixes (2026-12-01)

By the developer, on branch `fix-2d-r1` from `c394fb6`, 2026-12-01 and 02: the findings of the code review (verdict
BLOCK, six Major) and of the infosec audit (REQUIRES CHANGES). Each fix began with a test that fails for the stated
scenario; then the fixing line was broken once and the test seen red (corrections-log pattern 3). "Red before" means
the test was run against the code as it stood and failed for the stated reason. A mutation is one line changed, the
tests run, the line put back. Everything here is **pending review by Gareth Hughes**. R5 (the decision records and
`AGENTS.md`) and R15 (X2d-I7) were not this round's.

**From the code review**

| # | Finding | What was done | Test | Mutation |
|---|---|---|---|---|
| R1 (Major) | The path and byte bounds counted every tracked file whenever the private index had no stat data (seeded from `HEAD`'s tree), and for good | The bounds count new or changed content: when the lists hold more than a snapshot takes, command 5a (`update-index … --refresh`) runs once and the lists are made again (section 3.4 step 6; X2d-R1). **Why this and not "bound untracked additions only":** a tracked file that really changed is content to store too, and 20,000 of them is the same runaway; the refresh is the one V2d-13 and V2d-24 measured, and it reads nothing behind a link and no special file. **Why only then:** under the bounds a `HEAD`-seeded index is still filled by command 8, which is what writes a borrowed object the repository lost into the store (R-044's recovery); refreshing first would leave that object missing. One failure no longer turns recording off: an index left without stat data cures itself at the next capture | Git `AwkwardTreeTests.A_split_index_checkout_with_more_clean_files_than_the_bound_is_captured_every_time` (the reviewer's case: bound 5, eight clean files, `--split-index`, three captures), `A_private_index_git_cannot_read_is_seeded_again_and_later_captures_go_on` (a `git_failed`, then normal captures; the byte bound too), `A_private_index_left_with_no_stat_data_does_not_fail_every_later_capture`, `More_changed_files_than_the_bound_still_fails_once_the_index_is_refreshed`. The first three red before, each `too_many_files` | The bound not checked after the refresh: red, the fourth test and `More_new_files_or_more_data_than_the_bounds_fails_the_capture` |
| R2 (Major), F-3 | The diff decided what to hide by a list of ranges; the card by category | One rule, `Saffron.Core/Text/HiddenCharacters`, by Unicode category, used by the card and by the diff, for a line and for a path (section 8.2). Wider than the review's list (X2d-R2). **The 2b card is not weaker:** the new rule holds everything the old one did (its control list is categories Cc, Cf, Zl and Zp; its named ranges are kept), `CommandRulesTests` is unchanged and green, and the card now also escapes private-use and unassigned code points and the fillers. `IsPlain`, which decides whether "Always allow" is offered, is not changed (see "found", below) | Core `HiddenCharactersTests`: 64 code points, each on a diff line, on a path and on the card (192 rows), every code point of the review's list among them; a combining mark with and without a base; ordinary text in five scripts left alone. S7's capture (V2d-23) shows what U+2028 did to a row | Six, each red: format characters let through (81 rows), separators (6), private use and unassigned (21), the fillers (18), variation selectors on a base (30), the diff keeping its own list for paths (64) |
| R3 (Major) | A test held the store and then asserted: with the tail wait removed it hung for ever | Three things. (1) `A_send_before_the_turns_end_is_committed_still_waits_for_its_snapshot` lets go of everything it holds in a `finally`, bounds every wait, and asserts on recorded order (the captures made while the write was held, and what git had been asked by the time the provider was handed the second turn). **The 300 ms window stays (X2d-R8):** it cannot be an assertion on order alone, because once the write is let go a turn that did not wait and the owed snapshot race for the gate and either may win; the window is what makes the wrong order happen. A slow machine can only make a broken engine pass there, never a sound one fail. (2) `The_next_turn_waits_for_the_snapshot_of_the_turn_before` is renamed `The_next_turn_waits_for_a_snapshot_of_the_turn_before_that_is_running_and_holds_the_gate` and says in its comment that it passes on the gate alone. (3) For every engine test: `EngineFixture` stops its engines with a 15 s bound and fails the test when one does not stop, so nothing held at a failed assertion can hang a run in clean-up; a wait for a thread's state fails at once when the thread came to rest in another state (`ThreadView`); and once one wait in a run has run to its limit, later waits get 3 s instead of 20 (`Patience`), so a break that every test waits on is red in seconds a test, not twenty | The six mutations stream B saw time out, run again: the table below | See below |
| R4 (Major) | Two lines added to `known-design-defects.tsv` widened the 1 px tolerance | The lines are gone. `Metrics.DiffPanel.ScopeGap` is 1 (X2d-R6): the reviewer's whole-pixel layout. `check-geometry.sh`: Main, in all three themes, **33 of 34 boxes within 1 px**, the one outside being `span:Needs you` (slice 2c's, still with the designer). Measured: `div:Diff scope` 1250, 174 (reference 1250.5, 173.5); `button:This round` 1252, 77 (1252.5, 76.5); `button:Whole thread` 1330, 92 (1330.5, 91.5). `MainMinimum` is printed on every line as "REGRESSION GUARD written from the design's own rule … not a designer frame", and its expectations judge every edge of all three boxes (6 of 6 within 1 px) | `scripts/fidelity/check-geometry.sh`, exit 0 | The check itself fails on a listed box that passes, and on any other miss |
| R6 (Major) | R-050 said long lines are cut "never silently" | R-050's treatment and residual are rewritten to say what is so: a diff line is one clipped label, with no wrap, no sideways scroll and no mark at the panel's edge, and what follows about column 50 at 420 px is not drawn. Raised to Medium likelihood. DQ-70 stays with the designer; no mark is invented. **For the owner to accept or not** | None: a document | |
| R7 | Reverting X2d-I1 to the 2c order left the tests green | A deterministic test, and one line of the service changed so that it can be: a preflight's callers are told on the thread that ends the run, at once (the completion source no longer defers its continuations; X2d-R7). The run is already off the service and no lock is held when they are told | Engine `WorktreeIsolationTests.A_caller_that_asks_again_the_moment_it_is_answered_gets_a_preflight_of_its_own`: green 3 runs of 3 | The 2c order (callers told, then the run taken off): red 3 runs of 3 |
| R8 | An exception that is not a cancellation left every later thread's tail uncompleted | Each thread's catch-up is caught on its own (logged as 1069, `git_failed`; the next start looks again), and an outer `finally` completes every tail whatever ended the loop. Found on the way: an uncompleted tail also kept the app from quitting (the quit waits for every tail) | Engine `SnapshotMomentTests.A_catch_up_that_throws_for_one_thread_still_frees_every_thread_after_it` (three threads owed, the middle one's provider folder cannot be named). Before the fix it did not end: the engine's stop waited on the tails | Each thread's catch narrowed so the exception escapes: red (the test, at a 20 s wait). The outer `finally` removed alone: **green**, said here in advance of a reviewer finding it: each thread's own `finally` completes its tail, and the outer one is for whatever ends the loop itself. Two locks |
| R9 | Opening the panel during a snapshot showed nothing; `IsLoaded` and `IsFileLoading` were bound to nothing; a faulted stream left the panel as it was | The service sends a first reset with no file and `Recording` before it waits at the gate (no contract change). The view model says "Reading changes…" when a list has not arrived in 300 ms (PLACEHOLDER, DQ-85: section 10.2 proposed no sentence for it), and "These changes can no longer be read." when the list's stream or a file's ends with an exception. **Not a crash path, confirmed:** `Subscription` already caught whatever a stream throws and reported its type; the view model had no `catch` and needed none to survive, only to say something (X2d-R9). `IsLoaded` and `IsFileLoading` stay unbound: the sentences are `EmptyText` and a note row, which were bound already | Engine `ChangesServiceTests.A_list_asked_for_while_a_snapshot_is_being_taken_says_so_at_once_and_lists_when_it_can`; UI `ChangesPanelTests.A_list_that_is_slow_to_arrive_says_it_is_being_read_and_a_quick_one_never_does`, `A_list_whose_stream_fails_says_the_changes_cannot_be_read_and_the_window_goes_on`, `A_file_whose_stream_fails_says_so_under_its_name_and_is_no_longer_loading` | No first reset: red (the test's 10 s bound). A slow list saying nothing: red. A failed list not said: red. A failed file not said: red |
| R10 | Every list and every file opened swept the whole store | The sweep and the copy of the exclude file run before a capture only. The store's own files are still checked and its config still scanned on a diff: that scan is what refuses a store whose config changed | Git `AwkwardTreeTests.Reading_a_diff_sweeps_nothing_and_the_next_capture_does`; `SnapshotTests.A_store_whose_own_files_were_changed_is_not_used` still asserts a diff refuses | The sweep on every use: red |
| R11 | Unknown: the text of this finding was lost | **Not done.** The lead's round 1 brief to the developer went from R10 to R12, the round 1 report was not kept in a file, and the reviewer could not restate it at `eb02c9f`. The reviewer rated R7 to R16 as minor and passed the slice with comments with R11 open. Corrections log row 36; on the owner's list | None | |
| R12 | The logging scope carried `threadId` only | A snapshot's lines carry the turn's `stepExecutionId` when it brackets one. A list's and a file's do not: neither belongs to one turn (section 12) | None of its own (a log field; the log canary still passes) | Not run |
| R13 | Status; two test names; the screening table; the header overlap | Status "In Progress"; section 14's AC-2 row names the two tests as they are; the screening table's "Why" cells for questions 1 and 3 say what was built and the note under it is replaced; R-053 for DQ-80's overlap | None: a document | |
| R14 | Stale scaffolding | `PendingMigrations.cs`, its glob and `StoreFixture.ScriptsWithPending` are gone; `TestScripts.All` is `MigrationScripts.Embedded`; `SnapshotTableTests`' summary says what its two tests do; `SnapshotsMigrationTests`' first test is renamed (X2d-R11) | The suite | |
| R15 | The engine tests reference `Saffron.Platform.Linux`, which pulls the GTK bindings into their lockfile (X2d-I7) | **Left, as an accepted departure pending the owner** (round 1's brief said to leave it; recorded here in round 2). V2d-22 measured it: 2 projects and 26 packages in the engine tests' closure, the GirCore bindings with WebKit, JavaScriptCore and Soup among them, each at a version the solution already had; no package is new to the solution. The fix is not trivial: the integrated tests use the real `StatxFileIdentityReader`, which lives in that project, so it means moving the reader to a project without GTK or giving the tests their own | None | |
| R16 | Keyboard stops are wired on the Linux head only | Said in section 10.8 and in R-046, beside the core-file limit | None: a document | |
| R17 | On cancellation the three stream tasks were left unawaited while the process was disposed | They are awaited before the cancellation is thrown | Git `GitRunnerTests.A_cancelled_run_returns_only_when_its_three_streams_have_ended` (a process the kill does not reach holds the pipes for a second). Red before. A first attempt, looking for an unobserved task exception after a collection, could not fail and was thrown away | Seen red before the fix |

**The six mutations that timed out for stream B**, each run again on the whole engine project (343 tests) with a
240 s limit. "Before" is this round's first run of them, after the tail test was reworked but before the three
changes of R3 (3).

| Stream B's # | Break | Before | After |
|---|---|---|---|
| B-2 | The next turn does not wait for `SnapshotTail` | Hung for ever at c394fb6 (the reviewer's finding; seen again here) | Red in 9 s: that test alone, on its assertions |
| S7 | The recorder throws on a git failure | Killed at 240 s; the tests it broke each waited 20 s | Red in 73 s (27 tests) |
| S8 | A snapshot of the turn's end taken before its end is written | Red in 77 s | Red in 45 s (106 tests) |
| S9 | An unchanged tree writes nothing at any moment | Killed at 240 s | Red in 76 s (29 tests) |
| B-4 | Deletion does not cancel | Killed at 240 s | Red in 31 s (4 tests). It was still killed at 240 s after R3 (3): two more tests, `Deleting_while_a_file_is_being_read_ends_the_read_and_both_streams` and `Deleting_waits_for_a_git_that_is_slow_to_die_before_anything_is_removed`, awaited a read with no bound and are given one, with the read let go in a `finally`; and the fixture's wait for the gate at a deletion is 3 s, not the app's 30 |
| B-26, 27 | No snapshot before a turn | Killed at 240 s | Red in 157 s (111 tests) |

**From the infosec audit**

| # | Finding | What was done | Test | Mutation |
|---|---|---|---|---|
| F-1 (Medium) | A name git reads as its own folder on another file system is passed over by git with exit 0: in no snapshot and in no count | `PathVetting.GitRefuses` is git's own predicate, from `verify_path` and V2d-17; such a path is counted other. Whatever else command 8 says it ignored is counted from its standard error (logged as 6009, a count), never taken as recorded | Git `AwkwardTreeTests.A_name_git_passes_over_as_a_git_folder_on_another_file_system_is_counted_and_not_recorded` (11 shapes: the count and the tree), `A_name_that_only_looks_like_one_is_recorded` (8), `A_path_git_passes_over_for_a_reason_saffron_does_not_know_is_counted_from_what_git_says` (3: a link named as the submodule file); `PathVettingTests.A_name_git_reads_as_a_git_folder_on_another_file_system_is_never_given_to_git` (19). The capture tests red before | The predicate off: red in `PathVettingTests` (11 rows), **green in the capture tests**, where the count from git's own words still holds (two locks, said in advance). A backslash not a separator: red (4). A colon not ending the name: red (1). The ignored lines not counted: red (3) |
| F-2 (Medium) | The copy of the user's `info/exclude` opened whatever was there; deletion then waited on the gate with no bound | `IFileIdentityReader.ReadSmallRegularFile`: on Linux an open that follows no link and waits on nothing, then the open file itself checked (regular, within the bound); anything else is "the user has none" (X2d-R4). Deletion's wait for the gate has a bound, `ChangesOptions.DeletionGateWait`, 30 s; past it the rows go, the folders are left to `deletion.pending.<thread>` and the next start (X2d-R5) | Platform `StatxFileIdentityReaderTests.A_small_regular_file_is_read_and_nothing_else_is` (a FIFO, a link, a link to `/dev/zero`, a folder, a file over the bound, nothing there); Git `ExcludeFileTests` (a FIFO: before the fix the capture ran to the test's 10 s bound; a link whose target must be nowhere in the data folder; a file over the bound and a device); Engine `SnapshotDeletionTests.Deleting_does_not_wait_for_ever_for_a_git_that_will_not_end_and_the_next_start_removes_what_is_left` | The open without `O_NONBLOCK`: red (the FIFO, at its 5 s bound). Without `O_NOFOLLOW`: red. The open file's type not checked: red. The gate waited for without a bound: red (the test's 2 s bound). The folders removed without the gate: red |
| F-3 | As R2 | | | |
| F-4 (Medium) | Store calls read the user's global and the system's config | The preferred fix: `GIT_CONFIG_GLOBAL=/dev/null` and `GIT_CONFIG_NOSYSTEM=1` on every store call, and the user's `core.excludesFile` handed over as a pair read by the scan (section 3.2; X2d-R3). The fallback pairs were not needed. **What V2d-18 and the tests show plainly:** three keys lost a change (`core.checkStat=minimal`, `core.trustctime=false`, `core.ignoreStat=true`); `core.fileMode=false` and `core.symlinks=false` did not on git 2.53.0, so their two tests are green before and after and guard nothing today | Git `UserConfigurationTests`: one test per key; the user's ignore file written as `~/…` and as a full path; the default ignore file; `No_call_on_a_store_reads_the_users_or_the_systems_configuration` (every store subcommand's environment) | The global config read again: red (4: the three keys and the environment test). The system's read again: red (1). The pair dropped: red (2) |
| F-5 (Low) | An agent can switch recording off | R-047 says so, and says what a sighted user sees with the panel closed: nothing (section 10.3). DQ-72 and DQ-75 are sharpened; no mark is invented | None: a document | |
| F-6 (Low) | "Never follows a link" | Section 4 and R-046 are corrected: `lstat` and `open` are two calls. Infosec's condition is written into R-046 | None: a document | |
| F-7 (Low) | A long path lost its file name | `DiffText.Path` cuts in the middle; the row's label is cut in its middle too (X2d-R10; DQ-78, built pending the designer) | Core `DiffTextTests.A_path_over_the_bound_is_cut_in_its_middle_so_the_files_name_stays`, `A_cut_path_never_holds_half_a_surrogate_pair`, `A_tab_in_a_path_is_marked_and_not_drawn_as_spaces` | The path cut at its end: red (2). The label's mode is not asserted by a test: it is a property of one label |
| F-8 (Low) | The head dropped the limit's answer | `Program` keeps it; `AppLifetime` hands it to `CoreFileLimit.Report`, which logs 2303 once, a fixed sentence, when it was false. The message lives in `Saffron.Platform.Linux` so that it can be tested (X2d-R12). V2d-19's result is in section 16 and the inventory | Platform `CoreFileLimitTests.A_limit_that_could_not_be_set_is_said_once_in_the_log_and_one_that_was_set_is_not`; Architecture `The_linux_head_sets_the_core_file_limit_before_anything_else` now also holds the wiring | The warning not written: red |
| F-9 (Low) | A store with a `commondir` or `gitdir` file | `SnapshotStoreFiles.IsIntact` refuses it: `store_changed` on a capture, a commit, a diff and a prune | Git `SnapshotTests.A_store_whose_own_files_were_changed_is_not_used` (two more cases). Red before | The check removed: red |
| F-10 | No memory limit on git's children | Not built, as asked; a residual of R-046 | None: a document | |
| Inventory | | The copy of `info/exclude` has a row; the private-index row cites what is there and says X2d-A12's modes; R-040 and R-044 say what a repository replaced at the same path does | None: a document | |

**Departures (X2d-R), all pending review by Gareth Hughes**

| # | As built | The review or the design said | Why |
|---|---|---|---|
| X2d-R1 | The refresh (command 5a) runs only when the lists pass a bound. During it git itself compares the content of tracked files whose stat data it lacks, a file over the 50 MiB bound among them, without Saffron having looked at each first | "Refresh the `HEAD`-seeded private index before listing … or bound untracked additions only"; D-5's "git is never given a path Saffron has not looked at" | Refreshing every `HEAD`-seeded index would undo R-044's recovery (the test of it fails). Command 5 already reads "racy" files this way (section 3.6). Nothing is stored by a refresh, and V2d-24 shows it opens nothing behind a link and no special file. **Said in review round 2 (N3):** the refresh takes no pathspec, so it covers the whole index even for a project at a subfolder; and a refresh that is killed saves no progress, so a tree on which it cannot finish inside its 120 s timeout becomes a permanent `timed_out`, with the before-turn wait at every turn. V2d-25 measured 2.1 to 2.5 s on 100,001 files and 970 MB, warm |
| X2d-R2 | The shared rule also hides private-use and unassigned code points, the Khmer inherent vowels, the Mongolian free variation selectors, the braille blank and the object replacement character. In a diff a combining mark with nothing before it is a mark, as on the card. A tab in a path is a mark, not spaces | The review's list | "By category" (corrections-log row 19); a list is what failed twice. "Unassigned" is by this .NET's Unicode tables, so a character newer than them is drawn as a mark until .NET catches up |
| X2d-R3 | Store calls read neither the global nor the system configuration; the user's `core.excludesFile` is handed over as written. The filter-driver pairs of section 3.2 stay, though with the global config off they empty nothing; a user with more than 64 filter drivers in their global config still gets `too_many_filters` | ADR 0028: every git reads the user's global config under the fixed pairs | F-4's preferred fix, and V2d-18. The pairs and the count are left as they were: second locks, and not this round's to remove |
| X2d-R4 | A user's `info/exclude` that is a link or over 1 MiB is read as "the user has none": what it ignored is then recorded. Over the bound used to fail the capture (`store_failed`) | AC-4: ignored files are never read | Infosec's rule for F-2, followed as written. Git itself follows such a link, so a user who keeps their exclude file as a link to a shared one loses its patterns in Saffron's snapshots only. In R-047. **Review round 2 (G-3, N2): no longer silent.** Each capture that meets such a file logs one fixed warning, 6010, with the thread's id and no path. **Decision taken on the owner's behalf, pending review by Gareth Hughes:** honouring fails open with a log line; failing the capture instead (fail-closed) or a note in the panel is the owner's to choose. Infosec's condition E-3 (R-046) requires one of those before any diff or snapshot content reaches an agent or a provider |
| X2d-R5 | Deletion waits 30 s of real time for the gate (not the engine's clock), then leaves the folders to the next start | "A bound after which the pending-deletion record carries the work" | The record already existed. **Wording corrected in review round 2:** "a semaphore's wait takes no clock" was not a reason. The wait takes a cancellation token, and a token source made on the engine's `TimeProvider` would have kept the engine's clock; it was built on real time for simplicity, and nothing but a test's speed depends on which. A test sets 100 ms |
| X2d-R6 | The gap between the two scope buttons is 1 px | The markup's 2 (the reference's boxes say 1.5; DQ-79) | The only whole-pixel layout within 1 px of all three boxes |
| X2d-R7 | A preflight's callers are told on the thread that ends the run, synchronously | X2d-I1 kept the deferred continuations | It is what lets R7's test ask again at the very moment of the answer; safe because the run is off the service and no lock is held by then |
| X2d-R8 | In the engine tests: a 15 s bound on stopping an engine; a state wait that fails at once when the thread came to rest otherwise (only once it was seen at work during the wait); 3 s waits after the first wait of a run has run out; the 300 ms window in the tail test kept | "Replace the 300 ms negative wait … if you can"; "make each fail fast" | Section 14.2, R3. One flaky timeout now shortens every later wait of that run: the run was red already |
| X2d-R9 | "Reading changes…" and the faulted-stream sentence are made by the view model, not sent by the service; the service's first reset during a snapshot is `ChangesEmpty.None` with no file | "Send a first reset before waiting at the gate and bind a loading sentence and an error sentence" | The Contracts are frozen (step 0) and have no value for "being read"; `None` with `Recording` draws the status line the design already has |
| X2d-R10 | The file row's path label is cut in its middle | The frame cuts its end (DQ-78) | Infosec F-7; pending the designer |
| X2d-R11 | `SnapshotsMigrationTests.The_script_is_the_fifth_its_hash_is_in_the_shipped_list_and_nothing_is_pending` is `The_script_is_the_fifth_and_its_hash_is_in_the_shipped_list` | R14 named the files only | Nothing can be pending once the class is gone |
| X2d-R12 | The warning for a limit that could not be set is 2303, in `Saffron.Platform.Linux` | "Log one fixed warning … (a new log id in the scheme)" in the head | The head has no test project; the platform has, and its ids are 22xx and 23xx |
| X2d-R13 | `CHANGELOG.md` is not changed | "Only if something user-visible changed" | Things a user sees did change (two sentences in the panel, a long path keeping its name, more characters drawn as a mark), but slice 2d is not released and its three entries still say what is so; the changelog rule amends unreleased work's entries and adds none |

**Accepted as they are (recorded in review round 2)**

- **N6, a cancelled run waits for its pipes with no bound** (R17's other side). A git Saffron cancels is killed with its
  process tree, and then its three streams are awaited: were a process outside that tree to hold a pipe, the
  cancellation would wait for it. Git as Saffron runs it starts no such process (no hook, pager, filter, editor or
  credential helper); the path that times out has always waited the same way. Accepted.
- **N10, U+FE0F after an emoji is drawn as the replacement mark.** The rule hides every variation selector, on a
  base too, because a selector can change which glyph is drawn; so an emoji written with its presentation selector
  shows as the emoji and a mark. Accepted; a note under DQ-74.
- **F-2 is closed on Linux only.** `IFileIdentityReader.ReadSmallRegularFile`'s default implementation looks and then
  reads, two calls; the Windows and Mac head, never built, has no other. In R-046.
- **The deletion-timeout test** covered Keep only; it is a theory over Keep and Remove since round 2.

**Found that the two reviews did not report**

1. **A thread whose catch-up threw also kept the app from quitting** (R8's cause, a second effect): the quit waits for every snapshot tail, gives 2 s, cancels and then waits again without a bound. Fixed with R8.
2. **`CommandRules.IsPlain` still decides by a list of ranges** (slice 2b): a command holding U+00AD, a tag character or a variation selector is "plain", so "Always allow" is offered for it. The card draws the character as an escape and the stored rule is the exact command, so nothing is hidden and nothing wider is allowed; but it is the pattern of corrections-log rows 18 and 19 a third time. Not changed here (2b's rule, and a change of what is offered).
3. **The system's journal keeps a dead git's command line** even with the core limit 0 (V2d-19; not since the limit is one byte, 2026-12-23, feature 0040, AC-13): the work tree's path, the thread's id in the store's path and, for a diff, a file's path. In the inventory and R-046.
4. **An edit of the same length made in the same second as the snapshot before it, with the file's time put back, is not seen** whatever the configuration: git compares the status-change time in whole seconds (found while making F-4's tests able to fail). In R-047.
5. **The engine tests' lockfile gained 26 packages, not only two project references** (V2d-22): every one at a version the solution already had.
6. **`MainMinimum`'s expectations exempted three edges** of the scope group's boxes by `compare` lists, beside the two lines R4 named. All are judged now.
7. **The store's own `info/exclude`, were it ever a FIFO, blocks git's listing** (V2d-20) until the 60 s timeout. Saffron only ever writes a regular file there or removes it; reaching it needs write access to the data folder (R-052).

### 14.3 Review round 2 (2026-12-02)

By the developer, on branch `fix-2d-r2` from the merge `89f3ece`. Verdicts there: infosec approved with the exception
(E-1 is R-051, E-2 is R-052, E-3 is R-046) once the document corrections below were made; the reviewer blocked,
narrowly, on stale decision records (not this developer's) and the items below. Everything here is **pending review
by Gareth Hughes**.

| # | Finding | What was done |
|---|---|---|
| N1 | Stale decision records | Not this developer's: corrected separately by the lead's decision-log pass |
| N2, G-3 | X2d-R4 was silent: an `info/exclude` that is not honoured left no trace | One fixed warning a capture, 6010, with the thread's id and no path (`GitTool.Snapshots`, where the capture already logs). Still fail-open: decided on the owner's behalf, pending review (X2d-R4). Test: Git `ExcludeFileTests.An_exclude_file_that_is_there_and_not_honoured_is_said_in_the_log_by_the_threads_id_alone` (honoured and absent say nothing; a link and a file over the bound say it; no log line holds the file's path or its target's name). Mutations: the warning not written, red; said also when the user has none, red. R-043 and the inventory's snapshot row carry the exception, with a `core.excludesFile` set through a conditional include, which is not handed over; R-046 carries E-3's extended condition |
| N3 | Command 5a was not measured | V2d-25: 2.1 to 2.5 s on the 100,001-file repository, inside the 30 s before-turn budget. Section 3.6, R-049, and X2d-R1 now says the refresh has no pathspec and that a killed refresh saves nothing |
| N4 | A wait that failed on the shortened limit did not say so | `Patience.RanOut` returns the exception to throw: what was waited for, the limit, and when the limit was the shortened one, that it was shortened from 20 s and which test and wait ran out first. Test: Engine `PatienceTests` (the sentence only: making a wait run out would shorten every other test's limit). Mutation: the shortened limit not said, red |
| N5 | The preflight's invariant was not stated | The comment in `ProviderSettingsService.PreflightOnceAsync` says it: nothing after `TrySet*`, never under `_gate`, continuations run inline on the finishing thread |
| N6 | A cancelled run waits for its pipes with no bound | No code change; accepted and recorded in section 14.2 |
| N7 | The `core.fileMode` and `core.symlinks` tests cannot fail today | Kept as guards for another git, each with a comment saying it cannot fail on git 2.53.0 and why (chosen over removing them: the keys are ones that could lose a change on a git that reads them differently) |
| N8 | | No code change, as asked |
| N9 | `Patience`'s fields had names that shadowed the class | Renamed: `UsualLimit`, `ShortenedLimit`, `_firstToRunOut` |
| N10 | U+FE0F after an emoji is drawn as the replacement mark | No code change; accepted in section 14.2, a note under DQ-74, a sentence in R-050 |
| G-1 | A FIFO named `.gitignore` blocks the listing | V2d-26, run here as Saffron runs the commands. **It found more than was reported:** a FIFO named `.gitattributes` blocks command 8 whenever a file is added, and commands 5 and 5a for racy entries (the lead's note had it block none; that holds only when nothing is hashed or compared). Section 4's FIFO row and section 3.4 step 6 are corrected; R-047 and R-046 say what an agent can do with either name. Nothing is built against it |
| G-2 | "Every path vetted before git sees it" | Section 3.4 step 6 and R-046 carry the exception (command 5a, and command 5 for racy entries, compare content and store nothing); R-046 gains the huge sparse file and that the link-swap race covers 5a with a compare result only |
| G-4 | The journal's entry holds more than the command line | The inventory's core-dump row, R-046 and section 16: environment, working directory, open files and the other fields, by name; the note about a crash of Saffron itself |
| G-5 | A deletion that gave up on the gate | R-043's residual |
| G-6 | Right-to-left letters; other spaces | R-050, not treated; the fixture that would check the first is named there |
| Item 13 | R11 and R15 had no line in 14.2 | Added. R11: its text was never in this developer's brief, so nothing was done, said plainly. R15: an accepted departure pending the owner |
| Item 14 | Three notes | X2d-R5's sentence about the clock is corrected. The default reader's look-then-read on the Windows and Mac head is in R-046 and section 14.2. The deletion-timeout test is a theory over Keep and Remove |
| The lead's additions | | R-051: the backstop "no later than the first build offered to anyone but the owner" and the other claims proven on git 2.53.0 only. R-052: the live test's three routes and what `store_changed` does not catch. X2d-C6 no longer describes the two lines as present |

**Seen in this round and not this slice's:** with another build running on the machine (load average 3 to 8), two
tests failed in some runs of the whole suite (four of thirteen runs between them) and passed alone and in the others; the same two failed in one of six runs of the suite at `89f3ece`, before any change of this round:
`RuntimePinTests.Settings_refused_at_spawn_fail_the_cards_check_until_it_is_checked_again` (slice 2a's; it reads the
provider card as soon as the thread shows Failed, and by the code the card is changed after the turn's end is
written, which looks like the race; not confirmed) and
`BridgedTurnTests.A_pending_request_suspends_idle_and_the_tool_ceiling_and_the_ceiling_runs_from_the_allow` (slice
2b's; it sleeps 100 ms of real time). Neither was touched.

## 15. Workstreams

**Step 0** (engine developer, one commit, read by the other two before they start): section 9.1's Contracts,
**frozen** from here; section 9.2's Core records, the five `IGitTool` members (`UnavailableGitTool` throwing
`git_missing`; `GitTool` throwing `NotSupportedException` until stream A), `IProvider.TidyAsync` with a default that
does nothing, `EventKinds.Snapshot` and `SnapshotPayload`; `SnapshotRecord`, `InsertSnapshot`,
`IThreadStore.ReadSnapshotsAsync` **with their SQLite code**, and `0005_git_snapshots.sql` in `Migrations/Pending/`
as 2c's step 0 did, applied by the test fixtures so streams B and C have a table; `IAppPaths.SnapshotRoot` and
`SnapshotDirectory` in `AppPaths` and `TestAppPaths`; `FakeGitTool`'s five members; `FakeChangesService` and the
fixture names of section 9.3 as stubs. If the fixtures cannot apply a pending script, step 0 embeds it and stream A
adds only its hash.

**Step 0 as built** (engine developer, 2026-12-01). Contracts: section 9.1 in full, in `src/Saffron.Contracts/Changes/`,
plus `ThreadSnapshot.ChangesNotRecorded` and `ChangesRecordingChanged`; **frozen** from here. No UI sentence was needed
for them to compile. Core: `Saffron.Core.Git` gains section 9.2's records and the five `IGitTool` members, with
`PatchMarkers`, `SnapshotKinds`, `SnapshotSeeds` and `SnapshotCodes`; `UnavailableGitTool` throws `git_missing` and
`Saffron.Git.GitTool` throws `NotSupportedException` (`GitTool.Snapshots.cs`, `GitTool.Diff.cs`: the files stream A
writes). `EventKinds.Snapshot`, `SnapshotPayload` and `SnapshotOutcomes`; `IProvider.TidyAsync` with a default that does
nothing; `IAppPaths.SnapshotRoot` and `SnapshotDirectory` in `AppPaths`, `TestAppPaths` and the logging test's own
paths. Store: `SnapshotRecord`, `InsertSnapshot` and `IThreadStore.ReadSnapshotsAsync` **with their SQLite code**. The
migration is `Migrations/Pending/0005_git_snapshots.sql`, section 7.1's script unchanged, outside the embedded
scripts and the shipped list, tested against a 2c database; the test fixtures apply it (X2d-0-5). The engine exposes
`SaffronEngine.Changes` and both heads register it, with a placeholder behind it (X2d-0-4). Fakes: `FakeGitTool`'s five
members, `PendingMigrations`, `FakeChangesService`, `FakeWorld.Changes`, the nine fixtures (section 9.3 as built). No
git argument, no log line, no package and no project was added; `GitCommands` is untouched. **The records and the five
members in `Saffron.Core.Git`, the store members and `SnapshotPayload` are not Contracts, but all three streams build
on them: a stream that needs one changed says so to the lead before changing it.**

**Left to the stream that builds the behaviour:** every git command, `GitOptions`' bounds, the runner, moving the
script up with its hash, and the `setrlimit` of Z2d-2 (A); `ThreadEntry.Snapshots`, `SnapshotGate` and
`ChangesNotRecorded`, `SnapshotRecorder`, `SnapshotPairs`, `ChangesService`, `DiffText`, `ChangesOptions`, the event
log's fields for `snapshot`, the adapter's `TidyAsync`, logs 1068 to 1073 (B); every view, view model and sentence,
`Metrics.DiffPanel`, the colour roles, V2d-16 (C). Each is used by one stream only.

| Stream | What it calls, as named in the code | What it replaces or fills |
|---|---|---|
| **A** | Implements `IGitTool.CaptureTreeAsync`, `WriteSnapshotAsync`, `PruneSnapshotRefsAsync`, `ListChangesAsync`, `ReadPatchAsync` over `SnapshotPlace`, returning `TreeCapture` (`SnapshotSkips`, a `SnapshotSeeds` value), `ChangeList` of `ChangedEntry` (`RawChange`), `FilePatch` of `PatchLine` (`PatchMarkers`) within `DiffLimits`; throws `GitOperationException` with a `SnapshotCodes` value | The two placeholder files in `src/Saffron.Git/`; moves `Migrations/Pending/0005_git_snapshots.sql` up, adds `MigrationScripts.ShippedSha256[5]`, rewrites `SnapshotsMigrationTests.The_script_is_pending_…` (the other tests there stay) |
| **B** | Calls the five `IGitTool` members (through `FakeGitTool`: `FailNextCapture`, `CaptureDelay`, `CaptureWaitsFor`, `HeadCommit`, `SnapshotRefs`, `Calls`); `IAppPaths.SnapshotDirectory`; writes `InsertSnapshot(SnapshotRecord)` with `AppendEvent` of `EventKinds.Snapshot` carrying `SnapshotPayload` (`SnapshotKinds`, `SnapshotOutcomes`, `SnapshotCodes`) in one flushed `WriteCommand`; reads `IThreadStore.ReadSnapshotsAsync`; calls `IProvider.TidyAsync`; sends `ChangesRecordingChanged` and sets `ThreadSnapshot.ChangesNotRecorded`; implements `IChangesService` | `SaffronEngine.Changes` (deletes `UnrecordedChangesService` and its test); overrides `TidyAsync` in the adapter. `EngineFixture`'s database already has `git_snapshot` |
| **C** | Takes `IChangesService` by constructor: `ObserveAsync(thread, scope)` giving `ChangesBatch` of `ChangesReset(ChangesSnapshot)` and `RecordingChanged`; `ObserveFileAsync(thread, scope, ChangedFile.Id)` giving `FileDiffBatch` of `FileDiffOpened(FileDiffHeader)`, `DiffLinesAppended`, `FileDiffCompleted`; reads `ThreadSnapshot.ChangesNotRecorded` and `ChangesRecordingChanged` | Builds on `FakeWorld.Changes` (`FakeChangesService.Set`, `SetRecording`, `SetFile`, `Remove`, `OpenWaitsFor`, `Observed`, `Opened`) and the fixtures `Fixtures.ThreadWithChanges` to `Fixtures.Changes20000Lines`, which it may change; resolves `IChangesService` in `AppLifetime.cs` and `SaffronApp.cs` |

Departures from sections 9 and 15, **all pending review by Gareth Hughes**; section 9 is corrected to match:

| # | What is built | Instead of | Why |
|---|---|---|---|
| X2d-0-1 | A file's stream ends after its `FileDiffCompleted`, which every opened file sends last, rendered or not; a file that can no longer be read opens as `Unreadable` | "Both streams end when cancelled or the thread is removed" | A file's id names two commits, so nothing can follow its last line. Left open, B could hold the stream and C wait for its end, or the reverse |
| X2d-0-2 | Two rules written into the Contracts comments. A `Hunk` line is sent for every hunk, the first included, with git's own text; the panel draws `@@ <path>` in its place for a file's first. For a file that is not `Text` no line follows: the panel writes its sentence (binary, too large, mode only, nested, empty) from the header's sizes, modes and `IsLink`; a `Note` line is only a sentence the service writes about the line before it (a missing final newline) | Section 9.1 silent on both; section 8.3's "shows one note line" | Otherwise the first hunk's line is drawn twice or not at all, and the sentences of section 10.2 are written in two places. Sentences about a file stay in the UI, as every other sentence is |
| X2d-0-3 | `PatchMarkers`, `SnapshotKinds`, `SnapshotSeeds`, `SnapshotCodes` (section 6.3's thirteen codes and `ref_exists`), `SnapshotOutcomes`, `SnapshotSkips.None` in Core; `PatchLine.Text` and `FilePatch.TotalLines` defined in their comments (section 9.2) | Strings and a `char` with no stated values | A writes these and B reads them; a marker or a code spelt two ways would compile and fail only at integration |
| X2d-0-4 | Step 0 exposes `SaffronEngine.Changes` and registers `IChangesService` in both heads' `EngineServices`, in the scripted-engine fixture and in the fakes' fixture branch (`MauiProgram.Fixtures.cs`). Behind the property is `UnrecordedChangesService`: one `ChangesReset` saying `NothingRecorded`, and `NotSupportedException` for a file | The wiring as stream B's | With it left to B, B and C would both edit `MauiProgram.Fixtures.cs` (the engine fixture and the fakes), and C's panel could not be resolved in a head until B merged. B now changes `SaffronEngine.cs` and no head for it |
| X2d-0-5 | The pending script reaches the fixtures as an embedded resource of `Saffron.Engine.Testing` (a glob over `Migrations/Pending/*.sql`; `PendingMigrations.Scripts`), added to the embedded scripts by `TestScripts.All` (engine tests) and `StoreFixture.ScriptsWithPending` (storage tests). **The app itself, the head's `engine` fixture and `Saffron.Engine.Harness` have no `git_snapshot` table until stream A ships the script:** there `ReadSnapshotsAsync` throws and an `InsertSnapshot` is a failed write | "Applied by the test fixtures", with no mechanism given | The app must not apply a script that can still change. When A moves the file the glob is empty and no fixture needs an edit. Until A merges, B runs the engine through `EngineFixture`, not through a head |

**Files two streams could meet in, and who has them.** `src/Saffron.App.Linux/AppLifetime.cs`,
`src/Saffron.App/SaffronApp.cs`, `src/Saffron.App.Linux/Gtk4Shell.cs`, `Fidelity/Gtk4Shell.Fidelity.cs` and
`src/Saffron.Platform.Linux/Input/**` (the panel's keys) are named by no stream above: **C** has them, so "C touches
no head" is not so. `src/Saffron.App.Linux/Fidelity/MauiProgram.Fixtures.cs` is done and needs no stream.
`Composition/EngineServices.cs` (both heads) stays **B**'s. Z2d-2's `setrlimit` at the Linux head's start is **A**'s:
a new file in `src/Saffron.Platform.Linux/` and one call in `src/Saffron.App.Linux/Program.cs`, which no other stream
edits. `src/Saffron.Core/Git/**`, `src/Saffron.Core/Storage/IThreadStore.cs`, `SqliteThreadStore.cs` and
`EventPayloads.cs` are finished by step 0 and edited by no stream without the lead. `tests/Saffron.Engine.Testing/`:
`FakeGitTool*.cs` is **B**'s, `PendingMigrations.cs` nobody's. No stream adds a project reference (the lockfiles
would meet). `docs/risk-register.md`, `docs/privacy/**`, `CHANGELOG.md`, `AGENTS.md` and this document's other
sections are written at integration, not by a stream; each stream writes only under its own heading below.

| Stream | Scope | Owns | Depends on |
|---|---|---|---|
| **A, git and store** | Every command of section 3.3; the runner's standard input, per-call output cap and extra variables; `StorePairs` and the index variable in `GitEnvironment`; `ConfigFacts.AllFilterDrivers` and the object format; the store, the seed, the vetting, capture and write; prune; the raw and patch parsers and the diff bounds; moving the migration up, its shipped hash and the storage tests | `src/Saffron.Git/**` (new: `GitTool.Snapshots.cs`, `GitTool.Diff.cs`, `SnapshotStoreFiles.cs`, `PathVetting.cs`, `RawDiffParser.cs`, `PatchParser.cs`); `src/Saffron.Storage.Sqlite/Migrations/**`; `tests/Saffron.Git.Tests/**`; `tests/Saffron.Storage.Sqlite.Tests/**`; `tests/Saffron.Architecture.Tests/GitArgumentsTests` | Step 0; V2d-1 to V2d-15 |
| **B, engine** | `SnapshotRecorder` and the four moments; the gate; rows and events; catch-up at start and the orphan sweep; deletion; `SnapshotPairs`; `ChangesService`, its batching and bounds; `DiffText`; the event log's fields; the adapter's `TidyAsync`; wiring `IChangesService` through `SaffronEngine` and both heads' composition | `src/Saffron.Core/Changes/**` (new); `src/Saffron.Core/Threads/ThreadEngine.Snapshots.cs` (new) and the call sites in `ThreadEngine.cs` (`RunTurnAsync`, `FinishAsync`, `LoadAsync`) and `ThreadEngine.Deletion.cs`; `EventProjection.cs`; `src/Saffron.Core/Hosting/SaffronEngine.cs`; `src/Saffron.Providers.ClaudeCode/ClaudeCodeProvider.cs` (`TidyAsync` only); `src/Saffron.App.Linux/Composition/**`, `src/Saffron.App/Composition/**`; `tests/Saffron.Engine.Tests/**`, `tests/Saffron.Core.Tests/**`, `tests/Saffron.Engine.Testing/FakeGitTool.cs` | Step 0; `FakeGitTool` until A merges |
| **C, UI** | The panel and its three parts; the view models; the Diff button and Ctrl+D; the sentences; `Metrics.DiffPanel`, `Text.DiffLine`, the two colour roles; fixtures; geometry and the drive script | `src/Saffron.UI/Changes/**` (new); `src/Saffron.UI/Threads/ThreadView.xaml`, `ThreadViewModel.cs`; `src/Saffron.UI/Design/Metrics.cs`, `TextStyles.cs`, `Design/Generated/**`; `tools/Saffron.Tokens.Generator/DerivedRoles.cs`; `tests/Saffron.UI.Tests/**`; `tests/Saffron.Contracts.Fakes/**`; `tests/fidelity/Main.slice2d.json`; `scripts/fidelity/check-slice2d.sh`, `drive_slice2d.py`, `check-geometry.sh` | Step 0 only (fakes); V2d-16 |

No file is owned twice. The seams: A returns `PatchLine`s as decoded text and B makes them safe to draw; B
exposes `IChangesService` from the engine and registers it in both heads, and C takes it by constructor as it takes
`IThreadService`; the fixtures feed C until B merges. (As planned this said "so C touches no head". Not so, as the
next paragraph says and as built: the panel's keys and its fidelity hooks are in the Linux head and
`Saffron.Platform.Linux/Input`, and C has them.) `FakeGitTool` is B's after step 0, and
`tests/Saffron.Contracts.Fakes` is C's.

Merge order A, B, C. V2d-1 to V2d-15 run before A starts; V2d-16 before C builds the lists. Integration then
runs M-D1 to M-D6 and writes the "as built" tables with every departure, as feature 0004's sections 12.2 and 13 did.

**Stream A as built** (developer A, 2026-12-01, branch `stream-2d-a`, git 2.53.0 on Linux).

*What exists.* In `src/Saffron.Git/`: commands 1 to 16 in `GitCommands` (with `IndexCommands`, `Subcommand`, `SnapshotRef`,
`StoreAttributes`); `GitEnvironment.StorePairs`, `DiffPair` and the `StoreCall` record (the private index, the commit
date, `GIT_ATTR_NOSYSTEM=1`); the runner's `GitCall` (standard input, a cap per call) and its refusal to start an index
command without the private index (logged 6002 `index_not_named`); `ConfigFacts.AllFilterDrivers` and `ObjectFormat`;
`GitOptions`' timeouts and bounds (O-8); `SnapshotStoreFiles` (marker, attributes, alternates, exclude copy, sweep,
seed copy); `PathVetting`; `RawDiffParser`; `PatchParser`; `GitTool.Snapshots.cs` and `GitTool.Diff.cs` with the five
members. Logs 6006, 6007 and 6008 as section 12 lists them, and the verbs of 6001 and 6002 (plus `store_check` and
`capture` for a failure that belongs to no one command). Store: `0005_git_snapshots.sql` is shipped, hash in
`MigrationScripts.ShippedSha256[5]`; `Migrations/Pending/` is gone, so `PendingMigrations.Scripts` is empty (and the class and its glob were removed in review round 1, R14) and the
app, the head's `engine` fixture and the harness now have `git_snapshot` (X2d-0-5's gap is closed). Z2d-2:
`src/Saffron.Platform.Linux/Processes/CoreFileLimit.cs` and its call as the first statement of `Program.Main`.

*What B and C call.* B: the five `IGitTool` members, unchanged in signature. No Contracts file, no file under
`src/Saffron.Core/`, `SqliteThreadStore.cs` and no `FakeGitTool` file was changed. C: nothing of A's.

*How the real `GitTool` differs from `FakeGitTool`* (for stream B):

| | Real | Fake |
|---|---|---|
| What a capture records | Tracked files and untracked files that are not ignored (`.gitignore`, the user's `info/exclude` and global excludes), within `Scope`; outside `Scope` the tree keeps what the seed had | Every file under the scope; nothing outside it |
| `Skips` | Real counts: over 50 MiB, nested repositories and untracked folders, unreadable or non-UTF-8 names | Always none |
| `Seed` | `checkout_index` the first time, then `kept`; `head_tree` or `empty` after a fallback, which can happen on **any** capture (X2d-A2) | `checkout_index` then `kept` |
| `Head` | The checkout's `HEAD`; null when unborn, unreadable, **or the repository's config is one Saffron refuses** (X2d-A3) | `HeadCommit` |
| Codes a capture throws | `git_missing`, `git_changed`, `workspace_missing` (root or scope folder not a real folder), `repository_unreachable`, `store_failed` (also a place Saffron will not use, X2d-A5), `store_changed`, `too_many_filters`, `too_many_files`, `too_much_data`, `tree_changing`, `timed_out`, `git_failed` | `git_missing`, `workspace_missing`, what `FailNextCapture` was given |
| `WriteSnapshotAsync` with no store | `store_failed` | `store_failed` |
| ... with a tree the store does not have | `git_failed` | `git_failed` |
| ... with a kind that is not one of `SnapshotKinds`, a negative number, or a tree or parent that is not 40 or 64 hex characters | `git_failed`, and no git is started | Accepted |
| Commit id | The same for the same tree, parent, number, kind and **second** (`at` is cut to whole seconds) | The same rule |
| `PruneSnapshotRefsAsync` with no store | 0 | 0 |
| `ListChangesAsync`, a commit the store does not have, or no store | `git_failed` | `git_failed` |
| ... over the 32 MiB bound | `TooLargeToList`, no entries, `Total` 0 | Never |
| Entry order | Git's: by path bytes | Ordinal by string |
| `ReadPatchAsync`, a path that is not UTF-8, or an id that is not one | `git_failed` | Not checked |
| ... a file git calls binary (a NUL in it, or over 1 MiB by `core.bigFileThreshold` even when `MostBlobBytes` is larger) | `Binary`, no lines | Only a NUL |
| ... hunks | As many as git prints, each with a `Hunk` line carrying git's text (may hold words after the second `@@`); a type change is two hunks (a deletion, then an addition) | One hunk |
| ... `MostOutputBytes` | Applied: `TotalIsAtLeast` is then true and half a line is never returned | Not applied |
| ... mode-only, and an entry with mode `160000` | No lines, `TotalLines` 0, both sizes for mode-only, null sizes for a `160000` side; git is not asked for a patch | Mode-only has no lines too |
| Text | `\r` is kept at a line's end; bytes that are not UTF-8 are U+FFFD | The same |
| Cancellation | Git is killed and `OperationCanceledException` thrown | Thrown |
| Every call | Also runs a config scan of the store, and checks and sweeps its files: a store whose `info/attributes`, alternates or config changed is `store_changed` on all five members | No such state |

The engine must hold the thread's gate around every member, diffs included: each call sweeps `*.lock` under the
thread's snapshot folder, which would break a git of the same thread running beside it.

Departures, **all pending review by Gareth Hughes**:

| # | What is built | Instead of | Why |
|---|---|---|---|
| X2d-A1 | Whether git can read a file is taken from its mode and owner (statx), never by opening it. A file of another owner passes on any group or other read bit; if command 8 then says "Permission denied", the vetting runs once more counting every file of another owner as other | "A file Saffron cannot open for reading must be caught here" | An open of a path an agent can swap for a FIFO would block a thread for good; git's own open is behind a timeout. `IFileIdentityReader` (Core, shared) has no access check and was not changed |
| X2d-A2 | The fallback to `HEAD`'s tree (Z2d-3) is taken once per capture on a `git_failed` in steps 4 to 8 whatever the index came from, a kept one included; the sweep runs before it | "On a seed that was copied (step 3a)" | A copied seed that reads at first can still fail later (a borrowed object pruned: step 8 already said so). One rule, and it is tested both ways. Cost: a capture on a persistently broken store hashes the tree once before failing |
| X2d-A3 | When the repository's own config has an include, `core.worktree` or more than 64 filter drivers, command 2 is not run and `Head` is null; the snapshot is still taken | Command 2 on every capture | ADR 0028 point 4 runs no git on such a repository; the snapshot itself reads none of its config (section 2). The engine records no git dirs for such a repository today, so this is for a config that changes after the thread started |
| X2d-A4 | Every member checks that the store's `info/attributes` and `objects/info/alternates` are what Saffron wrote: otherwise `store_changed`. A user `info/exclude` over 1 MiB, or an object folder whose path holds a newline or starts with `"` or `#`, is `store_failed` | Only "check the alternates file still says that"; an oversized exclude unstated | The attributes line is the first lock of AC-5 and D-4; a changed one must stop git, not be trusted. Git reads a leading `"` in an alternates line as quoting and `#` as a comment |
| X2d-A5 | A place is refused with `store_failed` before any git when a path is not absolute, the thread id is not letters, digits, `-` or `_`, the scope has an empty, `.`, `..` or `.git` part, or the store or index is in, around or equal to the work tree or either git folder. A scope folder that is not a real folder (missing, a file, behind a link) is `workspace_missing` | Not stated | The store folder is deleted and made by Saffron, and the thread id goes into a ref name and the scope into a pathspec |
| X2d-A6 | A death by signal is an exit code of 130 or more. Pinned by test with SIGKILL (137), SIGTERM (143) and SIGINT (130), not SIGBUS | "What .NET reports … is for stream A to pin" | .NET reports 128 plus the signal, as a shell does; 129 is also git's own usage error, so SIGHUP is read as `git_failed`. SIGBUS (135) was not sent: each one leaves a crash record on the machine (13.1), and the rule does not depend on the signal |
| X2d-A7 | A listing of a capture (commands 5 and 6) over 32 MiB is `too_many_files` | Unstated for a capture | It is what the bound means; the paths were never looked at |
| X2d-A8 | A listed path with an empty, `.`, `..` or `.git` part (any case) is counted other and never given to git | V2d-1's contingency ("Saffron drops any path with a `.git` part"), which the check did not need | Git 2.53.0 never lists one; the floor version is not verified, and the check costs nothing |
| X2d-A9 | The patch parser reads a hunk's lines by the counts in its header, so no line of a file can be read as a header; an empty line inside a hunk is an empty context line; a hunk header it cannot read is `git_failed`. For a mode-only change or a `160000` entry git is not asked | Section 8.2's steps, by first character only | A user's `diff.suppressBlankEmpty` drops the space of an empty context line. The mutation check showed the counts are a second lock: with them ignored every test stays green, because git marks every content line |
| X2d-A10 | `GitOptions`' new bounds have defaults and no validation at start | "Typed options, validated at start" (8.3) | `GitOptions` has no validation today and the heads set none of these; **owed** if the owner wants them settable |
| X2d-A11 | The core-file limit is set only where `Program.Main` of the Linux head runs. `dotnet test`, `Saffron.Engine.Harness` and the Windows and Mac head do not set it | "When the Linux head starts" (as designed) | Said so that nobody reads it as covering a test run: the Git tests therefore end their stand-in git with SIGKILL, which leaves no dump |
| X2d-A12 | The store's folder and the thread's snapshot folder are 0700; files git writes inside (the index after its first update, objects) get git's own mode from the umask | "0700, made through `PrivateFiles`" (7.3) | Git replaces the index by rename; the folder is what keeps others out |
| X2d-A13 | In `MigrationTests` the two test-only scripts are numbered 6, and the counts one higher | Numbered 5 | 5 is now shipped |

*Mutation checks* (each enforcing line broken once, the Git tests run, the line restored; `git status` clean after):
S1 index dropped from `write-tree`: 40 red; runner's refusal off and command 8 pointed at the user's git folder with
no index: red, the byte-for-byte test among them; the refusal off alone: `No_index_command_is_started_without_the_private_index`.
S2 attributes line emptied: `A_snapshot_stores_each_files_bytes_…` (and the store's own check); with the filter pairs
dropped too: the hostile test; the pairs dropped alone: **green**, as the design said. S3: the hostile test. S4: the
link test and `PathVettingTests`. S5: the nested test. S6: each flag alone turns only the exact-arguments test red
(the hostile test stays green: plumbing's default and no tree attributes, three locks as recorded). S12:
`A_ref_that_exists_is_not_overwritten`. Beyond section 14, each red in a behaviour test unless said: the
`i18n.commitEncoding` pair; `--ignore-submodules=all` and the mode check (**green each alone, red together**: two
locks); `--literal-pathspecs` on the patch, on the listings and on the list of changes; the patch's size bound; the
`core.bigFileThreshold` pair; the three snapshot bounds and the listing cap; the sweep; the reseed; the retry; the
signal's code; removals through command 8 (the state before Z2d-1); the place checks (three); the store's file check
and its config scan; the exclude copy; the empty template and the deleted `hooks/` (**green each alone, red
together**); the identity; the commit date; the readable check; `HEAD` on a refused repository; `ref_exists`; prune's
keep set; the path-shape check; too large to list; the lower-bound flag and the half line at a cut; the scope on each
of the three listings; the work tree root's type; standard input; the per-call cap; the id checks before a write and
before a diff; the seed copy; the index kept when a store is made again; the store pairs; the mode-only shortcut;
strict decoding of a path; the alternates file. **Green and left so, said plainly:** the hunk counts (X2d-A9);
`--no-gpg-sign` alone, `GIT_ATTR_NOSYSTEM` and the `core.autocrlf` pair turn only the tests that pin the argument
list or the environment red, because nothing on this machine can show their effect (`commit-tree` does not sign
without `-S`; there is no `/etc/gitattributes`; `-text` already holds). Also done: a wrong shipped hash (3 storage
tests red), `setrlimit` not called (the platform test), a statement before it in `Main` (the architecture test).
Three tests were found vacuous by these checks and fixed: the id checks (now assert no git is started), the
mode-only shortcut (the same), and literal pathspecs on the listings (a working folder named `s*`).

*Acceptance criteria, stream A's part* (`tests/Saffron.Git.Tests` unless said):

| AC | Tests |
|---|---|
| AC-1 | `SnapshotTests.A_snapshot_leaves_the_repository_and_the_work_tree_byte_for_byte` (main checkout and linked worktree, with its control), `A_snapshot_is_a_commit_of_the_working_folder_under_the_threads_ref`, `The_commit_has_saffrons_identity_fixed_dates_no_signature_and_its_parent`, `The_same_tree_parent_and_time_give_the_same_commit`, `A_ref_that_exists_is_not_overwritten`, `The_private_index_is_seeded_from_the_checkouts_index_and_falls_back_to_head`, `A_sparse_checkouts_files_outside_the_cone_stay_as_head_has_them`, `A_sha256_repository_gets_a_sha256_store`, `A_store_is_private_has_no_hooks_and_borrows_the_repositorys_objects`, `A_store_that_vanished_is_made_again_and_says_so`; `GitCommandsTests.Every_index_command_of_a_snapshot_names_the_private_index` and the sixteen argument lists; `GitRunnerTests.No_index_command_is_started_without_the_private_index` |
| AC-2 | `SnapshotTests.Refs_without_a_row_are_pruned_and_the_number_can_be_used_again`; Storage `SnapshotsMigrationTests.The_script_is_the_fifth_and_its_hash_is_in_the_shipped_list` (renamed in review round 1 with the pending scripts' removal), `A_slice_2c_database_with_a_thread_is_copied_and_then_gains_the_table`, `Snapshots_are_read_in_order_with_every_column_and_go_with_their_thread`, `MigrationTests.Every_shipped_script_still_has_the_hash_it_shipped_with` |
| AC-3 | `DiffTests.The_list_names_added_modified_and_deleted_files`, `A_patch_is_parsed_into_context_added_and_removed_lines`, `An_added_a_deleted_and_an_empty_file_and_a_missing_final_newline`, `A_mode_change_a_link_and_a_change_of_type`; `ParserTests` |
| AC-4 | `SnapshotTests.An_untracked_file_is_added_and_an_ignored_one_is_not`, `A_file_ignored_only_by_the_users_info_exclude_is_not_recorded`, `A_project_at_a_subfolder_records_only_that_folder` |
| AC-5 | `HostileRepositoryTests.A_hostile_tree_and_config_run_nothing_in_a_snapshot_or_a_diff` (a control per plant), `A_snapshot_stores_each_files_bytes_whatever_its_attributes_say`, `A_nested_repository_is_counted_and_never_opened`, `A_link_is_recorded_as_a_link_and_never_followed`, `The_repositorys_own_config_is_never_needed_and_a_refused_one_is_not_run_against`; `SnapshotTests.A_store_whose_own_files_were_changed_is_not_used`; `PathVettingTests`; `DiffTests.Names_and_content_an_agent_chose_are_data_and_never_arguments_or_headers`; `AwkwardTreeTests.Odd_file_names_are_recorded_as_they_are_and_one_that_is_not_utf8_is_counted`, `A_tracked_path_that_is_no_longer_a_file_leaves_the_snapshot` |
| AC-6 | `DiffTests.A_binary_file_is_reported_and_not_rendered`, `A_file_over_the_size_bound_is_not_asked_for`, `A_patch_over_the_line_bound_is_cut_with_the_exact_count`, `More_changes_than_the_list_can_hold_is_too_large_to_list`; `AwkwardTreeTests.A_file_over_the_snapshot_bound_is_skipped_and_counted`, `More_new_files_or_more_data_than_the_bounds_fails_the_capture` |
| AC-7 | The codes: `SnapshotTests.A_work_tree_or_a_repository_that_is_not_there_fails_before_any_git`, `Without_git_every_member_says_git_is_missing`, `What_is_not_an_id_a_kind_or_a_number_is_never_given_to_git`, `No_path_name_or_id_of_a_snapshot_reaches_a_log`; `AwkwardTreeTests.Git_ended_by_a_signal_fails_the_capture_as_a_changing_tree_and_the_next_capture_sweeps_what_it_left` (renamed at integration: the retry is the engine's, X2d-I3), `A_stale_lock_in_saffrons_own_folder_is_swept_and_one_in_the_users_is_left`, `A_file_that_cannot_be_read_is_counted_and_does_not_fail_the_snapshot`, `An_object_the_store_borrowed_and_the_repository_lost_is_written_into_the_store`; `DiffTests.A_snapshot_whose_objects_have_gone_can_no_longer_be_read`; `GitRunnerTests.A_child_ended_by_a_signal_exits_with_128_plus_the_signal` |
| AC-8, AC-9 | Stream B's. A's part: a store is one folder and no git is needed to delete it; `PruneSnapshotRefsAsync` on a thread with no store answers 0 |
| Z2d-2 | Platform `CoreFileLimitTests.A_child_started_after_the_call_can_leave_no_core_file_and_cannot_raise_the_limit`; Architecture `GitArgumentsTests.The_linux_head_sets_the_core_file_limit_before_anything_else` |

*Not verified by stream A:* the floor git 2.35.2 (no build to hand; every Git test ran on 2.53.0 only); a real SIGBUS
(the retry is tested with a stand-in git ended by SIGKILL); a timeout of each command (the runner's timeout is 2c's
and was not re-tested per command); a FIFO swapped in between Saffron's look and git's (R-046's residual); anything
on Windows or macOS; the Linux head was built, not launched, so the limit was seen in a child of the test process,
not of the running app. Semgrep ran on the thirteen changed production files with the MCP server's default rules:
0 findings, two files partly parsed (primary constructors).

**Stream B as built** (engine developer, 2026-12-01, branch `stream-2d-b`, built against `FakeGitTool`; stream A's
`GitTool` was not in this branch). Sections 5 to 8, 11 and 12 carry an "As built (stream B)" paragraph where the code
differs.

*What exists.* `src/Saffron.Core/Changes/`: `SnapshotPairs` (the two comparisons), `DiffText` (text and paths safe to
draw), `ChangesOptions` (the engine's bounds, on `EngineOptions.Changes`, checked when the engine is made),
`SnapshotPlaces` (a thread's `SnapshotPlace` from its workspace row, or none), `SnapshotRecorder` (one attempt with
git) and `ChangesService` (`IChangesService`, behind `SaffronEngine.Changes`; `UnrecordedChangesService` and its test
are deleted). `src/Saffron.Core/Threads/ThreadEngine.Snapshots.cs`: the four moments, the gate, the row with its event
in one flushed command, the failed event, `ChangesRecordingChanged`, the catch-up and the quit. Call sites in
`ThreadEngine.cs` (`LoadAsync`, `CreateThreadAsync`, `RunTurnAsync`, `FinishAsync`, the thread snapshot's
`ChangesNotRecorded`, `CompleteObservers`), in `ThreadEngine.Deletion.cs` (the gate, the folder, the orphan sweep) and
in `SaffronEngine.cs` (the catch-up task, the wait at stop). `ThreadEntry` gains `Snapshots`, `SnapshotGate`,
`SnapshotTail`, `SnapshotStop`, `Recording`, `ChangesNotRecorded`, `SnapshotGap`, `AwaitsBaseline`, `ChangeTicks` and
`Lists`. `EventProjection` shows a `snapshot` event's fields. `ClaudeCodeProvider.TidyAsync` runs the pending leftover
record. Logs 1068 to 1073. No project, package or lockfile changed; no head changed; `Saffron.Contracts`,
`Saffron.Core/Git/**`, `IThreadStore`, `SqliteThreadStore` and `EventPayloads.cs` are as step 0 left them.

*Departures*, **all pending review by Gareth Hughes**:

| # | What is built | Instead of | Why |
|---|---|---|---|
| X2d-B1 | `SnapshotRecorder` is git's part of one attempt and answers taken, not needed or failed; the moments, the gate, the row, the event and the flag are in `ThreadEngine.Snapshots.cs` | `SnapshotRecorder` holding the moments, the gate, the row and event (section 9.2) | The row and event need the thread's lock, its sequence numbers and its observers, which are the engine's. The recorder is then testable as the one place a snapshot's failure is caught |
| X2d-B2 | The recorder catches every exception; one it did not expect is `git_failed` | Catching five named kinds (section 6.3) | AC-7 is not conditional on which exception a git tool throws: a `Win32Exception` from starting a process would otherwise have failed the turn as `adapter_exception`. Seen red first (`An_exception_nobody_expected_from_a_snapshot_still_leaves_the_turn_alone`) |
| X2d-B3 | The catch-up starts when the engine is ready, in the background, one thread at a time | "After the window is up" (section 6.1) | The engine has no signal for the window; the heads' lifetime files are stream C's. Nothing waits for it but those threads' next turns |
| X2d-B4 | A catch-up is owed when a thread's newest `step_finished` has no `snapshot` event after it, read at load; its step is that event's or the newest `step_started`'s. A turn's end that could not be written takes no snapshot | Section 6.1's fourth row, silent on the step and on an uncommitted end | A recovered end has no step when no message was in flight. A snapshot after an end the store does not hold would be a round the log cannot place |
| X2d-B5 | "First turn" is held in memory (`AwaitsBaseline`, set when this run makes the thread). Any other first snapshot is `late_baseline`: at a turn's end after a failed or cancelled baseline, at start for a thread killed before its baseline or made before 2d | Section 5 naming two of those cases | The same rule, stated for every way a thread can be without a baseline; nothing is read from the store to decide it |
| X2d-B6 | `gap` is not set on a thread's first row. After a store that vanished, the next snapshot is written even before a turn with the folder unmoved, with no parent and `gap` set | Section 6.3's "its snapshot has no parent and is marked `gap`", silent on a before-turn capture | A first row has nothing before it to have a gap with. Without the write, the turn's end would have no snapshot numbered one below it in the new store |
| X2d-B7 | `NoRoundYet` whenever a scope has no pair, an idle thread with only a late baseline included. `GitUnavailable` for any project thread while git is not found, a folder with no git dirs recorded included. Two snapshots of one tree are `NoChanges` without git. A thread that does not exist: both streams end with no batch | Section 10.2's table, which gives `NoRoundYet` to "the first turn still running" only | The sentence "Changes appear when this turn ends." does not fit an idle thread with only a late baseline: **a sentence is owed by the designer** (with DQ-67). With git missing a probe cannot say whether a folder is a repository |
| X2d-B8 | "Outside changes" on Whole thread only, and only for a before-turn marker not marked `gap`. The gap note on This round only, from the round's end row. Skip counts from the newer snapshot of the pair | Section 5's "when any such marker exists" | A marker written after a failed attempt may hold the thread's own turn; calling it someone else's change would be wrong |
| X2d-B9 | Order after a turn is a task on the thread (`SnapshotTail`) that the next turn waits for before the gate; `SnapshotStop` cancels a thread's snapshot and diff work at deletion and at quit; a row that cannot be written is a failed event with `store_write_failed`; a snapshot's time is cut to the millisecond | Section 6.3's gate alone | Between a turn's end and its snapshot taking the gate, a Send could otherwise get there first (`A_send_before_the_turns_end_is_committed_still_waits_for_its_snapshot`). Memory and store must agree on a row's time |
| X2d-B10 | `FileDiffOpened` follows git's answer for the file; mode-only and `160000` entries are decided from the list's entry, with no sizes and no git; a patch with no line is `Empty` | Section 8.4's header first, then lines | `FileDiffHeader.Kind` is known only from the patch. `IGitTool.ReadPatchAsync` answers whole, so the first lines cannot be sent sooner than the header |
| X2d-B11 | A file id is honoured only when both commits are that thread's snapshots; otherwise the file opens as `Unreadable` and git is not asked. The last list per scope is kept on the thread; an older id is listed again | Section 9.1's "made and read by Core only" | The id comes back from the UI: it is checked before it reaches a git argument list |
| X2d-B12 | A carriage return at a line's end is dropped with no note line; `LineEndingsOnly` is true when the removed and added lines differ in nothing else and nothing was cut | "Noted once per file" (section 8.2) | X2d-0-2 keeps sentences in the UI and gives the service no note of its own for this; the flag is what the contract has |
| X2d-B13 | The pace between batches (at most 30 a second) is waited on the engine's `TimeProvider` | Unstated | As every other wait in Core. A fixture with a hand-moved clock must move it for a file of more than 500 lines |
| X2d-B14 | Deletion cancels, takes the thread's gate before the row delete and holds it until the folders have gone; a failed row delete gives the thread a new cancellation source | "The gate is taken (a running snapshot is cancelled)" (section 11.1) | A git that is slow to die must be out of the store before the folder goes (`Deleting_waits_for_a_git_that_is_slow_to_die_before_anything_is_removed`) |
| X2d-B15 | `ChangesOptions` reaches the engine as `EngineOptions.Changes` with the design's numbers as defaults; no head's `EngineServices.cs` is changed | Wiring in both heads' composition | The defaults are the design's; a head has nothing to set until the owner changes a bound |
| X2d-B16 | The log canary is a new engine test; an unexpected exception's type is not logged | "`No_tool_content_reaches_a_log` gains…" (section 12) | That test runs a Scratchpad thread, which takes no snapshot. Ids 1068 to 1073 are all the stream was given |
| X2d-B17 | `TidyAsync` deletes the pending leftover record once it has run it | Section 6.2's "running its pending record" | Otherwise the thread's next turn replays it, after the user may have made a listed file |
| X2d-B18 | `tests/Saffron.Engine.Testing/FakeProvider.cs` (not B's by section 15) gains `Tidied`, `OnTidy` and `TidyAsync`. `FakeGitTool` gains `FailNextCapture(code, times, inner)`, `ThrowFromNextCapture`, `FailNextList`, `ListsTooLarge`, `PlantRef`, `Skips`, `Places`, `CallThreads`, `CapturesCancelled`, `PatchWaitsFor`, `PatchStopDelay`, `PatchesCancelled`, `Dying`, `DyingAtSettle`, `UnlockWaitsFor`. `EngineFixture` gains `Changes` | No change outside B's files | The tidy-up before a caught-up snapshot cannot be seen without the fake provider recording it |
| X2d-B19 | `LoadAsync` reads `git_snapshot` for every thread whose workspace has git folders | Unstated | **An engine on a database without the table does not start once such a thread exists.** True in this branch outside `EngineFixture` until stream A's migration is merged (X2d-0-5) |

*Mutation checks*, each applied alone to the code as committed, the engine or Core tests run, and the file put back
(corrections-log pattern 3). "Timed out" means the tests waiting on what the broken line no longer does ran past the
240 s the run was given and it was killed: red, not a clean assertion.

| # | Break | Result |
|---|---|---|
| S7 | The recorder rethrows a git failure and an unexpected exception | Red, timed out: `A_failing_snapshot_changes_nothing_about_the_turn` (each row waits 20 s for a turn that now fails) |
| S8 | The snapshot of a turn's end taken before `FinishAsync` | Red, timed out (expected `A_snapshot_is_written_after_a_finished_a_failed_and_a_stopped_turn`; the run did not reach a clean assertion) |
| S9 | An unchanged tree writes nothing at any moment | Red, timed out (expected `An_unchanged_turn_still_writes_a_snapshot`) |
| S10 | This round is the newest two rows of any kind | Red: `SnapshotPairsTests.Each_scope_compares_its_two_snapshots`, the working-thread row |
| S11 | The snapshot folder is left on deletion | Red: 6 tests, `Deleting_a_thread_removes_its_snapshot_store_whether_the_worktree_is_kept_or_removed` among them |
| S13 | 1068 logs the commit; 1073 logs the path; 1069 logs the branch (three runs) | Red each time: `Nothing_of_a_snapshot_or_a_diff_but_counts_codes_and_kinds_reaches_a_log` |
| S14 | No 2,000-line cap on a batch | Red: `A_20000_line_diff_arrives_in_batches_of_at_most_2000` |
| S15 | U+202A to U+202E drawn as they are | Red: `DiffTextTests.A_direction_or_zero_width_mark_is_drawn_as_the_replacement_mark` |
| B-1 | No tidy-up before a caught-up snapshot | Red: `The_runtimes_leftovers_are_tidied_before_a_caught_up_snapshot` |
| B-2 | The next turn does not wait for `SnapshotTail` | Red, timed out (expected `A_send_before_the_turns_end_is_committed_still_waits_for_its_snapshot`). With the gate alone `The_next_turn_waits_for_the_snapshot_of_the_turn_before` stays green: two locks |
| B-3 | A before-turn marker written with the folder unmoved | Red: 13 tests, `A_before_turn_snapshot_is_written_only_when_the_folder_moved` among them |
| B-4 | Deletion does not cancel | Red, timed out (expected `Deleting_during_a_snapshot_cancels_it`) |
| B-5 | A file id's commits not checked against the thread's rows | Red: `An_id_that_names_no_file_of_the_thread_opens_as_unreadable_and_git_is_not_given_it` |
| B-6 | The service's work started on the reader's thread | Red: `Nothing_but_taking_finished_batches_runs_on_the_readers_thread` |
| B-7 | No budget on an attempt | Red: `A_snapshot_that_times_out_is_killed_and_recorded` |
| B-8 | No retry of a changing tree | Red: `A_capture_that_met_a_changing_tree_is_tried_once_more` |
| B-9 | No prune before the second write | Red: `A_ref_left_without_a_row_is_pruned_and_the_number_reused` |
| B-10 | Any code git gives goes into the event | Red: `A_code_git_was_never_given_is_recorded_as_git_failed` |
| B-11 | Orphan snapshot folders not swept | Red: `An_orphan_snapshot_folder_is_swept` |
| B-12 | The outside note on the wrong scope; the gap note read from the pair's start; a gap marker counted as an outside change (three runs) | Red: `An_edit_between_turns_is_not_in_this_round_and_is_noted_on_whole_thread`; `A_round_whose_own_before_snapshot_failed_is_noted_as_covering_a_gap`; `A_round_after_a_failed_attempt_is_noted_as_covering_a_gap_and_what_was_left_out_is_counted`. **The third was green at first: the assertion was missing and was added** |
| B-13 | A failed last snapshot not restored at load | Red: `A_failed_last_snapshot_is_still_said_after_a_restart_and_the_next_one_is_marked_as_a_gap` |
| B-14 | A snapshot running at quit is not cancelled after the grace | Red: `A_snapshot_running_at_quit_is_given_a_moment_then_killed_and_caught_up_at_the_next_start` |
| B-15 | A path in the list not made safe | Red: `A_files_text_and_path_are_made_safe_to_draw` |
| B-16 | No pace between batches | Red: `A_20000_line_diff_arrives_in_batches_of_at_most_2000` (its lower bound on time) |
| B-18 | A turn's end still owes a snapshot while the app is leaving (both checks removed) | Red: `A_turn_stopped_by_quitting_is_caught_up_at_the_next_start`. One check alone was not run: two locks |
| B-20 | A snapshot after an end that was not committed | Red: `A_turn_whose_end_could_not_be_written_takes_no_snapshot_of_it` |
| B-21 | Git asked about two snapshots of one tree | Red: `A_round_that_changed_nothing_says_so` |
| B-22, 23, 24 | Binary not told from text; mode-only read wrongly; line endings alone not told | Red: `A_file_that_is_not_text_opens_with_what_it_is_and_no_lines` (twice); `A_change_of_line_endings_alone_is_said_and_no_carriage_return_is_drawn` |
| B-25 | The event written without its row | Red: 23 tests, `Snapshots_are_still_there_after_a_restart` among them |
| B-26, 27 | No baseline kind; no snapshot before a turn | Red: 24 tests; timed out (expected `A_baseline_is_written_before_the_first_turn`) |
| B-28 | The whole commit id in the event log | Red: `The_event_log_shows_a_snapshot_by_its_kind_outcome_number_and_short_commit` |
| B-29 | Deletion does not hold the gate | Red: `Deleting_waits_for_a_git_that_is_slow_to_die_before_anything_is_removed`. **Green at first: no test held it, and this one was added** |
| B-30 | `git_changed` from a list not read as git unavailable | Red: `A_list_that_fails_says_why_by_its_code` |

Not mutated: S1 to S6 and S12 (stream A's lines); the adapter's `TidyAsync` (its test was seen red before the code
existed); `ChangesOptions.Validate`. The runs that timed out were not repeated with a longer limit.

*Acceptance criteria, stream B's part* (engine tests in `tests/Saffron.Engine.Tests`, Core tests in
`tests/Saffron.Core.Tests/Changes`):

| AC | Tests |
|---|---|
| AC-1 | `SnapshotMomentTests`: `A_baseline_is_written_before_the_first_turn`, `A_snapshot_is_written_after_a_finished_a_failed_and_a_stopped_turn` (three rows), `An_unchanged_turn_still_writes_a_snapshot`, `A_before_turn_snapshot_is_written_only_when_the_folder_moved`, `A_turn_that_ended_with_no_snapshot_is_caught_up_at_start`, `A_turn_stopped_by_quitting_is_caught_up_at_the_next_start`, `A_snapshot_running_at_quit_is_given_a_moment_then_killed_and_caught_up_at_the_next_start`, `The_runtimes_leftovers_are_tidied_before_a_caught_up_snapshot`, `A_tidy_up_that_throws_does_not_stop_the_caught_up_snapshot`, `The_next_turn_waits_for_the_snapshot_of_the_turn_before`, `Pausing_during_a_before_turn_snapshot_stops_the_turn_and_writes_no_event_for_it`, `A_thread_whose_baseline_failed_gets_a_late_baseline`, `A_thread_made_before_snapshots_existed_gets_a_late_baseline_at_start`, `A_store_that_vanished_is_made_again_and_its_snapshot_marked_as_a_gap`; `SnapshotWriteFailureTests`: `A_send_before_the_turns_end_is_committed_still_waits_for_its_snapshot`, `A_turn_whose_end_could_not_be_written_takes_no_snapshot_of_it`; adapter `ProjectTurnTests`: `A_turn_cut_short_is_tidied_when_the_engine_asks_before_a_caught_up_snapshot`, `With_no_turn_cut_short_there_is_nothing_to_tidy`. "Byte-for-byte" is stream A's |
| AC-2 | `Every_snapshot_appends_a_snapshot_event_with_its_number_and_commit`, `The_event_log_shows_a_snapshot_by_its_kind_outcome_number_and_short_commit`, `A_snapshot_is_not_a_row_of_the_thread`, `Snapshots_are_still_there_after_a_restart`, `A_ref_left_without_a_row_is_pruned_and_the_number_reused`, `What_a_capture_left_out_is_recorded_as_counts`, `A_row_that_cannot_be_written_is_a_failed_snapshot_and_its_ref_is_pruned_by_the_next` |
| AC-3 | Core `SnapshotPairsTests` (ten rows and `This_round_starts_at_the_marker_when_the_folder_moved_between_turns`); `ChangesServiceTests`: `This_round_compares_the_turns_two_ends_and_whole_thread_the_first_and_last`, `A_files_lines_are_sent_after_its_header_and_before_its_counts`, `A_thread_still_working_shows_the_last_finished_round`, `A_round_that_changed_nothing_says_so`, `A_files_id_stays_good_when_a_newer_snapshot_arrives`, `The_list_is_sent_again_when_a_snapshot_is_written_and_recording_is_said_meanwhile` |
| AC-4 | `What_the_user_had_changed_before_the_thread_is_not_its_change`, `An_edit_between_turns_is_not_in_this_round_and_is_noted_on_whole_thread`, `A_project_at_a_subfolder_records_only_that_folder` (worktree and checkout), `A_round_after_a_failed_attempt_is_noted_as_covering_a_gap_and_what_was_left_out_is_counted`, `A_round_whose_own_before_snapshot_failed_is_noted_as_covering_a_gap`. Ignored and untracked files are stream A's: the fake ignores nothing |
| AC-6 | `A_20000_line_diff_arrives_in_batches_of_at_most_2000`, `More_than_2000_files_ends_with_a_count`, `A_file_that_is_not_text_opens_with_what_it_is_and_no_lines`, `A_files_text_and_path_are_made_safe_to_draw`, `A_change_of_line_endings_alone_is_said_and_no_carriage_return_is_drawn`, `An_id_that_names_no_file_of_the_thread_opens_as_unreadable_and_git_is_not_given_it`, `A_list_git_cannot_read_or_cannot_hold_says_which`, `A_list_that_fails_says_why_by_its_code`, `Closing_a_file_kills_the_git_that_is_reading_it`, `Nothing_but_taking_finished_batches_runs_on_the_readers_thread`; Core `DiffTextTests`, `ChangesOptionsTests` |
| AC-7 | `A_failing_snapshot_changes_nothing_about_the_turn` (thirteen codes), `An_exception_nobody_expected_from_a_snapshot_still_leaves_the_turn_alone`, `A_before_turn_failure_lets_the_turn_start`, `A_snapshot_that_times_out_is_killed_and_recorded`, `A_failure_that_is_not_gits_is_recorded_as_a_failed_store`, `A_code_git_was_never_given_is_recorded_as_git_failed`, `A_capture_that_met_a_changing_tree_is_tried_once_more`, `A_tree_still_changing_at_the_retry_fails_the_snapshot`, `A_failed_last_snapshot_is_still_said_after_a_restart_and_the_next_one_is_marked_as_a_gap`, `Nothing_of_a_snapshot_or_a_diff_but_counts_codes_and_kinds_reaches_a_log` |
| AC-8 | `SnapshotDeletionTests`: `Deleting_a_thread_removes_its_snapshot_store_whether_the_worktree_is_kept_or_removed` (two rows), `A_deletion_cut_short_removes_the_store_at_start`, `A_thread_of_a_moved_repository_still_loses_its_snapshots`, `An_orphan_snapshot_folder_is_swept`, `Deleting_during_a_snapshot_cancels_it`, `Deleting_while_a_file_is_being_read_ends_the_read_and_both_streams`, `Deleting_waits_for_a_git_that_is_slow_to_die_before_anything_is_removed`, `A_snapshot_folder_that_could_not_be_removed_is_said_in_the_log_and_removed_at_the_next_start`; `A_deletion_that_could_not_be_written_leaves_the_thread_with_its_snapshots_and_able_to_take_more`; `DeletionTests.Delete_removes_everything_the_thread_owned` (a row and the folder) |
| AC-9 | `A_scratchpad_thread_and_a_folder_that_is_not_a_repository_take_no_snapshot`, `Without_git_the_panel_says_changes_are_not_recorded` |

*Not covered, said plainly (corrections-log pattern 4).* Nothing here ran against real git: every engine test uses
`FakeGitTool`, which ignores nothing, makes one hunk, never fails by itself and answers at once. The two-second grace at
quit, the budgets and the pace were tested with short values or as lower bounds, not at their real lengths. No test
drives a head. Section 11.3 needed no code: the store is under the data folder, which the spawn contract already denies
to commands (`SpawnContract.cs`, `denyRead`), and `AppPathsTests` holds `SnapshotRoot` under it.

**Stream C as built** (developer C, 2026-12-01, branch `stream-2d-c`; pending review by Gareth Hughes). What exists
is [section 10.8](#108-as-built-stream-c-the-panel-pending-review-by-gareth-hughes); V2d-16 is in
[section 13.1](#131-results-engine-developer-2026-12-01-git-2530-linux). Built and checked against
`FakeWorld.Changes` and the nine fixtures only: **the panel has not been shown a real `ChangesService`**, which is
stream B's and not merged here.

- **Files.** New: `src/Saffron.UI/Changes/` (`ChangesViewModel`, `ChangesRows`, `ChangesSentences`, `ChangesKeys`,
  `ChangesPanelState`, `ChangesView`, `ChangesRowTemplates`), `src/Saffron.UI/Controls/KeyboardStop.cs`,
  `src/Saffron.Platform.Linux/Input/ContainersAreNotKeyboardStops.cs`, `src/Saffron.App.Linux/Fidelity/Gtk4Shell.Changes.cs`
  and `AppLifetime.Fidelity.cs`, `scripts/fidelity/check-slice2d.sh` and `drive_slice2d.py`,
  `tests/fidelity/Main.slice2d.json`, `MainMinimum.slice2d.json` and `MainMinimum.reference.json`. Changed:
  `ThreadViewModel`, `ThreadView`, `WorkspaceViewModel`, `ComposerView` (`FocusInput`), `VirtualList` and its layout,
  `Metrics` (`DiffPanel`), `TextStyles` (`Text.DiffLine`, `Text.DiffMark`), `ContentButton` and `ButtonStates` (three
  variants: `HeaderToggle`, `Segment`, `FileRow`), `Gtk4KeyMap` (the arrows and Space have names), `Gtk4Shell`,
  `AppLifetime`, `SaffronApp`, `check-geometry.sh`, `known-design-defects.tsv`, the fixtures and the UI test harness.
  No project or package reference, no generated colour and no Contracts file changed.
- **Shared files, for the lead.** `ThreadServices` gained a seventh member, `IChangesService Changes`; the two heads
  pass it (`AppLifetime.cs`, `SaffronApp.cs`). `src/Saffron.App/SaffronApp.cs` is changed blind: that head has never
  been built. `AppLifetime` gained `static partial void WrapDispatcher`, implemented only in a fidelity build.
  `tests/Saffron.Platform.Linux.Tests/Gtk4KeyTests.cs` is outside the ownership table and was changed with
  `Input/Gtk4KeyMap.cs`: its "Left is no chord" case is now F1, and the arrows and Space are in the names test.
  `Fixtures.Changes20000Lines` now has one 5,000-character line and lists 2,000 files in Whole thread (V2d-16);
  `ChangesFixturesTests` says so.
- **Tests.** `dotnet test --solution`: 2,782 passed, 0 failed (step 0: 2,665). New in `tests/Saffron.UI.Tests`:
  `ChangesPanelTests`, `ChangesInThreadTests`, `ChangesKeysTests`, `ChangesRowViewTests`, `KeyboardStopTests`, and
  cases in `ChangesFixturesTests`, `VirtualListLayoutTests` and `TextStylesTests`. The tests were written before the
  code; a stub to see them red did not build (warnings are errors), so each enforcing line was broken once instead
  and seen red, then restored (corrections-log pattern 3): Open asking for nothing; the first hunk's header kept; a
  key reading its file at once; the scope asked for; the path not kept across lists; a failed recording not said; the
  Diff button's name; the chord outliving the thread; a thread no longer shown following the flag; a hidden stop
  taking keys; a modified key taken by the scope group; the count row selectable; a list read from its top sticking
  to its tail; a sentence not announced; the panel open at start; closing keeping the streams; the snapshot's flag
  ignored; Whole thread's "no changes" sentence; the eight-row cap; the selected fill. Two of them were green at first
  (the thread no longer shown, the count row) and their tests were made able to fail. Two stayed green and are the
  same behaviour by another line: reading a file again when its id is unchanged (`OpenSelected` refuses it too), and
  a pooled row view still listening to its old row (it draws from its current row; only the reference is kept).
- **Geometry** (`check-geometry.sh`, three themes, 1 px; exit 0). `Main` is now drawn from `thread-with-changes` with
  the panel open: 31 of 34 boxes within 1 px in each theme. The three outside are reported by name as known design
  defects: `span:Needs you` (slice 1's) and two new ones, `div:Diff scope` (x 1249 for 1250.5, w 175 for 173.5) and
  `button:This round` (x 1251 for 1252.5) (X2d-C6). Within: `aside:Changes` x 1020, w 420 (y 102 for the frame's 148:
  no workflow strip); `h2:Changes` x 1037, h 18 for 19 (w 202 for 203.5, not judged); `button:Whole thread` 1330, 92
  by 23 for 1330.5, 91.5 by 23.5; `button:This round` 77 by 23 for 76.5 by 23.5; the scope group's h 27 for 27.5;
  `button:Diff` h 31 (w 104 for 76.5 and x, not judged: X2d-C7). `MainMinimum` (960 by 640, against the rule of
  section 10.5 written as boxes, not a frame): 6 of 6: `main` 304, 44, 656 by 596; `aside:Changes` 660, 102, 300 by
  538. Colours: every sampled point equals its role in every run. The other frames are unchanged: WsNew 30 of 30,
  Providers 22 of 22, WsFailed 3 of 3, WsApproval 4 of 4.
- **Keyboard and the accessibility tree** (`check-slice2d.sh`, AT-SPI and synthetic keys in the isolated session;
  exit 0): toggle 13 of 13, keys 22 of 22, long 10 of 10, not-recorded 5 of 5, scratchpad 3 of 3, empty 5 of 5. The
  `long` scenario failed once for a real reason while it was written (it had focused the Diff button, which shares
  the diff's name), so its checks can fail. **Not run:** a screen reader itself (Orca); the tree it reads is what was
  checked.
- **Captures** (the same script): the nine fixtures, the minimum window and three keyboard states in three themes at
  2x, 39 images. Reviewed by eye by the developer against `reference/Main.*.png` in the dark theme, and one sheet in
  light and Flexoki: the header row, the file rows and the fifteen diff lines match the frame's text, colours and
  order. **Not done:** the overlay and pixel diff of ADR 0015, which are not built.

Departures from sections 9, 10 and 15, **all pending review by Gareth Hughes**:

| # | What is built | Instead of | Why |
|---|---|---|---|
| X2d-C1 | The title in `Text.BodySemibold`; the line fills from the existing roles `diff-del-bg` and `diff-add-bg`; the tokens generator untouched | `Text.PanelTitle`; new roles `danger-16` and `ok-16` | `Text.PanelTitle` is the side panel's 12 px tracked title, not the frame's 13 px at 600. The two roles were already generated as `danger` and `ok` at 16% |
| X2d-C2 | `IChangesService` reaches a thread through `ThreadServices`; the flag is `ChangesPanelState`, owned by `WorkspaceViewModel` and passed to `ThreadViewModel` as an optional third argument | "View models take `IChangesService` by constructor", with no shape given for the flag | `ThreadServices` is what every thread view model is built from, one per window; a thread built with no flag (a test) has its own, closed |
| X2d-C3 | The scope group is one stop and the arrows choose: Left is This round, Right is Whole thread, Space or Enter presses the other | "Left and Right move between its two buttons and Space or Enter presses" | One stop cannot also hold a second focus without a cursor look nobody has drawn. DQ-83 |
| X2d-C4 | Ctrl+D never moves focus when it opens the panel; closing it from inside puts focus in the composer, as Escape does | "Ctrl+D closes it and puts focus where it was" | Where focus was before it entered the panel is not known to the UI; from anywhere else it is still there. The composer is where typing continues |
| X2d-C5 | Inside a stop nothing takes keyboard focus: a file row and a scope button answer a click and the stop's keys, not Tab. The two lists are wrapped in named groups, which are the stops. A click on a row does not move keyboard focus to the list | "A `ContentButton` per row", "the file list is one stop" | On GTK a focusable container's children must give up focus for it to be one stop, and a scroll view cannot be named (gap 28). The click-to-focus is not built |
| X2d-C6 | **Superseded in review round 1 (R4, X2d-R6): the two lines are no longer in `known-design-defects.tsv`, the gap between the buttons is 1 px, both boxes are within 1 px, and `MainMinimum` judges them.** As stream C built it: `div:Diff scope` and `button:This round` were listed in `known-design-defects.tsv` | Within 1 px, or a failing check | The reference's boxes do not add up (DQ-79); with text on whole pixels (backend gap 3) both labels round up and the group is 175 wide: 1.5 from the reference, 1.0 from boxes that add up. **The other reading is that this widens the tolerance by half a pixel for two boxes: the owner should say.** `MainMinimum` shows the same two numbers and does not judge them |
| X2d-C7 | `button:Diff` is judged on its height only; the minimum window is judged against `tests/fidelity/MainMinimum.reference.json` | Section 10.6: w and h; "the minimum window size" with no reference named | The key cap reads "Ctrl D" on Linux (ADR 0003, amended 2026-11-30), 104 wide for the frame's 76.5. No frame draws 960 by 640, so the rule of section 10.5 is the reference |
| X2d-C8 | A file that is not rendered says so as a line of the diff (Geist Mono, secondary ink) under its `@@` line; only a panel with no list uses `Text.Caption` with padding 10 16 | Section 10.2: every sentence in `Text.Caption`, padding 10 16 | The `@@ <path>` line stays where it is while the file loads and after; a cut diff's count was already a line |
| X2d-C9 | Copy the design did not give: "Nothing has been recorded for this thread yet."; "Only line endings changed."; "Binary file. 48 KB." and "Binary file. Was 44 KB." for an added and a deleted one; "More than 4,512 more lines not shown."; "1 other file could not be recorded."; "and 1 more file". The failed line is also said above a sentence; the working and recording lines only beside a list or "No changes"; notes only there too | Section 10.2 silent | Each state can occur. DQ-67, DQ-68, DQ-73, DQ-82 |
| X2d-C10 | `VirtualList`: `FollowsTail`, `BottomInset`, `BringIntoView`, line keys, whole-pixel placement of fixed rows, first measure of a pooled view | "A `VirtualList` with `FixedRowHeight`, as the event log's is" | The event log follows its tail and has whole-pixel rows. A diff starts at its top, and a 20.4 px row left a line of the background between filled rows |

**Divergences from the frame** (`Main.dc.html:189-223`): no Commit bar (slice 5); the panel starts at y 102, not 148
(no workflow strip); the line "Showing the last finished round." above the file list, which the frame does not draw
on the same state (DQ-82); the key cap "Ctrl D"; Events and Delete after Diff and no Terminal; diff rows 20 or 21 px
tall in place of 20.4; the scope group 1.5 px wider; a focus ring on the three stops (DQ-83).

**Owed or not verified.** The panel on the real engine (after stream B merges: M-D1 to M-D5). V2d-16 on a quiet
machine and a Release build. At the minimum window the thread header's content overlaps (DQ-80) and, with the panel
open, the composer's last chip runs under Send (DQ-81): seen in the capture, not fixed. A screen reader. The Windows
and Mac Catalyst head (never built): `ContentButton` there has no keyboard, and nothing makes a keyboard stop. Hover
and pressed looks on the new buttons are the placeholders and were not looked at. Line 18 of this document still
says V2d-16 is owed: it is outside this stream's headings.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | A copy of the thread's files at every turn boundary is stored as git objects in Saffron's own store for the thread, in the data folder (`<data>/snapshots/<thread>/store.git`), with commit ids and times in `saffron.db`. Nothing is added to the user's repository |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The diff is shown to the user only; nothing new is sent to the agent or the provider |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | Yes | Snapshot objects outlive the files they copy, until the thread is deleted: the store's folder and the rows go with the thread, in every deletion path (section 11.1) |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | Git runs locally; Saffron does not fetch or push |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is inferred |

**Result:** PIA: [docs/privacy/0001-architecture-plan.md](../privacy/0001-architecture-plan.md)

PIA 0001 already assesses diffs and shadow snapshots; no second assessment is opened. Infosec review
is required (any Yes).

The "Why" cells of questions 1 and 3 say what was built (corrected in review round 1; as first written they said
"in the user's repository" and "until … git prunes them", the brief's reading of ADR 0012 before O-1). No answer
changed. Question 2 stays No because of where the store is and only as far as R-052 says: by the spawn contract's
deny rules, by configuration, never run live.

## 16. Privacy rows this slice makes real

For [PIA 0001](../privacy/0001-architecture-plan.md)'s Data table and
[`data-inventory.md`](../privacy/data-inventory.md), written by the engine developer at integration with file and
line, replacing `unverified`:

- **Shadow snapshot commits** (existing inventory row, `unverified` → real, and **its place changes**): confidential.
  `<data>/snapshots/<thread>/store.git`, 0700. Holds the content of every tracked or untracked-and-not-ignored file
  in the thread's working folder that differs from what the user's repository already holds, at each turn boundary;
  for My checkout the baseline holds the user's uncommitted and untracked files there, secrets in them included if
  they are not ignored. Seen by the user only. Kept until the thread is deleted; deleted with it in every path
  (section 11.1). Never sent anywhere; not readable by an agent, by the spawn contract's deny rules, by configuration;
  never run live (R-052, [ADR 0036](../decisions/0036-exception-slice-2d-residual-security-risks.md)).
- **New row, the private index** (confidential: the path of every tracked file in the working folder):
  `<data>/snapshots/<thread>/index`. Same life.
- **New row (review round 1), the copy of the user's `info/exclude`** (internal: the user's own ignore patterns for
  that repository, which can name private paths): `<data>/snapshots/<thread>/store.git/info/exclude`, written at every
  capture when the user's file is a regular file of at most 1 MiB, removed otherwise. Same life.
- **New row, `git_snapshot`** (internal: commit and tree ids, the checkout's `HEAD` then, times, counts):
  `saffron.db`. Deleted with the thread (cascade).
- **Events** (existing row): the new `snapshot` event (kind, outcome, number, commit id, code, counts; no path).
- **What the user sees** (existing "diffs" assessment): file paths and file contents of the working folder, drawn in
  the Changes panel, held in memory for the one open file. Not stored again, not sent.
- **Logs** (existing row): counts, kinds, codes and timings for snapshots and diffs; never a path, a name, an id of
  a commit or a line (section 12).
- **Nothing new for a processor:** no diff and no snapshot is sent to the provider in 2d. `thread.diff` for a
  reviewer agent (slices 3 and 4) will be, and is assessed then.
- **The user's repository:** no row. V2d-14: no content, name or size changes there; the modification time of an
  object or pack file a snapshot borrowed can change (Z2d-6).
- **New, found by V2d-12 (Z2d-2, pending review by Gareth Hughes): a core dump of git.** When git dies under a snapshot (a file
  truncated while it is read), the operating system's crash handler can keep git's memory, which holds file
  paths and may hold file content, outside the data folder and under its own retention (systemd-coredump and
  apport on Ubuntu). Treatment: git is started with a core-file limit of 0 (one byte since 2026-12-23, feature 0040, AC-13), with which no dump was kept. The
  crash itself is still listed by the system (program name, time, signal). **V2d-19 (review round 1, F-8):** on this
  machine the kernel hands a crash to `systemd-coredump`; with the limit 0 the entry says `Storage: none` and no core
  file is kept, and `/var/crash` gained nothing. **The entry does keep the dead git's command line**, which names the
  work tree, the thread's store and, for a file's diff, that file's path: metadata in the system's journal, under the
  system's retention, outside anything Saffron deletes. A head that could not set the limit logs 2303. **Review round 2 (G-4):** the
  entry also carries the dead git's environment (`HOME`, `GIT_INDEX_FILE`, the excludes-file path; no secret), its
  working directory and its open files, so a SIGBUS during a snapshot names the file being hashed; the field names are
  in the inventory's row and R-046.

## 17. Risks this slice adds or changes

New rows for the register (Open, owner Gareth Hughes, review pending), to be added at build:

| ID | Risk | L | I | Treatment in 2d |
|---|---|---|---|---|
| R-043 | A thread's snapshots are a second copy of the working folder's changing content, and for My checkout of the user's uncommitted and untracked files, secrets included when they are not ignored, kept for the thread's life | Medium | Medium | In the data folder (0700), not in the user's repository, so no push, clone or other tool carries it (O-1); ignored files are never read; no agent can read it; deleted with the thread in every path; never logged or sent. Residual: a long-lived thread keeps old content for as long; a backup of the data folder holds it |
| R-044 | The store borrows objects from the user's repository. If the user discards history and git later prunes it, a snapshot that borrowed from it cannot be read. Borrowing also changes the modification time of the object and pack files it meets again (V2d-14, Z2d-6): bytes are untouched, but a backup that goes by times reads a large pack again | Low | Medium | New content is always written to the store; a read that fails says "can no longer be read" and nothing else breaks; captures go on. Residual: "Run again from here" (slice 4) inherits it and must copy what a restore point needs, or say it cannot |
| R-045 | The diff shows what changed in the folder between two moments, not who changed it: the user's edits during a turn, or another thread's in the same checkout, look like the thread's | Medium | Low | A before-turn marker keeps between-turn edits out of "This round" and notes them on "Whole thread"; My checkout's panel says what it is showing; New worktree is the default. Residual: edits during a turn |
| R-046 | Saffron's unsandboxed git reads a tree an agent wrote: attributes, nested repositories, links, special files, hostile names and content, very many or very large files | Medium | High | Its own git folder and config (the repository's is never read); `info/attributes` unsetting every converting attribute, with filter pairs behind; hooks off; Saffron vets every path with `lstat` before git sees it and never passes a folder; literal pathspecs and NUL-separated paths; bounds and timeouts; the hostile tests per git version in CI. Residual: a file swapped between Saffron's look and git's; a bug in git's own hashing or diffing of hostile content; a borrowed object whose bytes do not match its name in a repository unpacked from an archive. **From V2d-12 (Z2d-2):** a file truncated while git reads it kills git (SIGBUS); the snapshot fails `tree_changing` after one retry, and a process that keeps rewriting a large file in place can make every snapshot of that thread fail; the core-file limit of 0 keeps the dump from being stored |
| R-047 | Not everything is recorded: ignored files, nested repositories (a tool that runs `git init`, such as `cargo new`), files over 50 MiB, files the user's index marks unchanged, and (for the diff) names that are not UTF-8. A change there is not in the panel | Medium | Medium | Skips are counted and said in the panel; ignored files are AC-4's own rule. Residual: an agent's change to an ignored file (a `.env`) is invisible, and later not restorable |
| R-048 | The store only grows: loose objects, no repack, no cap | Low | Low | Only changed content is stored; deleted with the thread. Later: a repack, a cap (O-13) |
| R-049 | A snapshot delays the turn it precedes (up to 120 s for a baseline, 30 s later) and costs disk and CPU on a very large tree | Low | Low | The index is seeded from the checkout's and kept warm; the scope is the working folder; bounds fail fast with a reason; V2d-13 measures. Residual: a repository where the seed must come from `HEAD` |
| R-050 | A diff is read to judge what an agent did; text that hides or reorders itself (direction marks, zero-width and control characters), or a line cut at the panel's edge, could mislead | Low | Medium | Those characters are drawn as a visible mark; tabs are expanded; long lines and long files are cut with a count, never silently. Residual: look-alike letters; a change beyond the bounds is counted, not shown |

Added in review round 1 (2026-12-02; the register has each row whole):

| ID | Risk | L | I | Treatment in 2d |
|---|---|---|---|---|
| R-051 | Infosec exception. Snapshot and diff safety is proven on git 2.53.0 only; no version gate is built, so an untested git at or above the floor runs unsandboxed against an agent-written tree | Medium | High | The tests against real git; closed when CI's first green run includes the floor version |
| R-052 | Infosec exception. An approved command reading or altering `<data>/snapshots` is prevented by the spawn contract's deny rules by configuration only; never run live (Y-1) | Low | High | Closed by a live test once Y-1 is fixed, before slice 3 starts |
| R-053 | The thread header does not fit its content: a real thread's branch chip is drawn under Diff, Events and Delete at 1440 wide (DQ-80) | Medium | Low | None in 2d; the designer's |

And changed in review round 1: R-046 (the link-swap race and infosec's condition, F-6; no memory limit on git, F-10;
the journal's record of a dead git's command line, F-8; keyboard stops on the Linux head only, R16), R-047 (an agent
can switch recording off with 20,001 files or 512 MiB; nothing shows with the panel closed, F-5), R-049 (the real
worst-case wait), R-050 (rewritten: a line clipped at the panel's edge carries no mark, R6; raised to Medium), R-040
and R-044 (a repository replaced by another at the same path).

Changed rows:

| ID | Change |
|---|---|
| R-003 | "Shadow snapshots keep every step's tree" becomes true in 2d, for the files section 3.1 covers |
| R-032 | The same rule for the new commands; for them the repository's own config is not read at all (V2d-15), and the store's config is checked before every call |
| R-034 | "Reviewed in the diff" now exists. What the diff does not show (R-047) is not reviewed there: a planted file in an ignored folder or a nested repository |
| R-035 | From 2d a baseline records the working folder before the thread's first turn, so what an agent overwrote can be recovered by hand from the thread's store. 2d builds **no undo**: restoring is slice 4. Still not recorded: ignored files. Two threads in one checkout each record the other's edits as their own (R-045) |
| R-037 | Unchanged; the snapshot store adds a small folder per thread beside the worktree |
| R-039 | A crash-cut turn's leftovers are tidied before the catch-up snapshot (`IProvider.TidyAsync`), so they are not recorded as changes |
| R-040 | A moved repository: snapshots fail `repository_unreachable`; deleting the thread still removes all of its snapshots |

## 18. Alternatives considered

- **Snapshots in the user's repository under `refs/saffron/`** (ADR 0012 as first read). Section 2 and O-1.
- **One store per project**, shared by its threads. Fewer duplicate objects between threads, but deleting a thread
  would leave its objects until a prune, and one thread's store failure would be every thread's. Rejected for 2d.
- **`GIT_OBJECT_DIRECTORY` in the data folder with the refs still in the user's repository.** The refs would name
  objects the user's own git cannot find: `git fsck` and `git gc` there would report them. Rejected.
- **`git stash create`.** It makes a commit of the tracked changes without touching anything, but it runs in the
  user's repository with its config, leaves out untracked files unless told, and needs a `HEAD`. Rejected.
- **`git add -A` with the private index.** One command instead of three, but git then chooses the paths: a nested
  repository with no commit fails the whole command, a huge file is hashed whatever its size, and a folder is
  opened without Saffron having looked. Rejected (D-5).
- **`git status --porcelain=v2`** to list changes, as 2c's inspection does. It compares with `HEAD`, which the
  store does not have. Rejected (section 3.3).
- **Copying the files** (no git): a second full copy per turn, no sharing with the repository, and a diff engine
  to write or a package to add. Rejected.
- **LibGit2Sharp or a diff library.** The plan's Alternative F stands; no package is added.
- **Reading the patch for every file at once.** One git call, but a large change would be parsed whole before the
  first line shows, and most files are never opened. Rejected for a list first and a patch per opened file.
- **Rename detection.** O-10.
- **A snapshot only after turns** (no before-turn marker). O-4.
- **Honouring the tree's attributes** (LFS pointers, line-ending normalisation, as the user's commit would store
  them). O-3.
- **Watching the folder** and snapshotting on change. Out of scope by the brief, and against "no polling timers".

## Open Questions

The owner chose to run without stopping: each question has a recommendation, taken on his behalf and **pending
review by Gareth Hughes**.

**O-1 Where do snapshots live?** (The one question that departs from a settled decision.)
- *(a) In the user's repository, under `refs/saffron/threads/<thread>/<n>`*, as ADR 0012 has been read.
  Consequence: section 2's table. `git push --mirror` publishes a My checkout baseline; `git log --all` shows a
  commit per turn; another thread's agent can read a baseline; objects outlive a deleted thread until a prune; a
  moved repository keeps the refs; snapshot commands read the repository's config.
- *(b) In a store of Saffron's own per thread, in the data folder, borrowing the repository's objects.*
  Consequence: nothing in the user's repository; deletion is a folder; agents cannot read it; the repository's
  config is not read; a snapshot can become unreadable if the user prunes history it borrowed (R-044); a later
  slice that wants a snapshot's objects in the user's repository must copy them.
- *(c) One such store per project.* Consequence: as (b), but deletion leaves objects and failures are shared.
- **Recommendation: (b).**
- **Answer: (b), taken as recommended on the owner's behalf, pending review. This amends ADR 0012.**

**O-2 What does the private index start from?**
- *(a) A copy of the checkout's own index; `HEAD`'s tree if the copy cannot be used; empty if there is no `HEAD`.*
  Consequence: the first snapshot is as fast as `git status`; a sparse checkout's skipped files are respected;
  "tracked" is what the user's git tracks at that moment. The user's index is read, never written.
- *(b) `HEAD`'s tree always.* Consequence: simple, but the first snapshot hashes every tracked file, and a sparse
  checkout's missing files look deleted in every snapshot.
- *(c) Empty.* Consequence: a tracked file that also matches an ignore pattern is never recorded.
- **Recommendation: (a)**, with (b) if V2d-3 finds a case that goes wrong silently.
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-3 Does a snapshot store files as they are, or as the user's git would?**
- *(a) As they are, byte for byte:* no filter, no line-ending conversion, no `ident`, no re-encoding.
  Consequence: no program runs and no attribute can break a snapshot; a later restore is exact; a Git LFS file is
  stored whole (or skipped over 50 MiB), not as a pointer.
- *(b) As a commit would store them.* Consequence: the user's own LFS program runs on every snapshot and writes
  into a git folder; a hostile attribute can fail or slow every snapshot.
- **Recommendation: (a).**
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-4 A snapshot before every turn as well?**
- *(a) Yes, written only when the folder changed since the last snapshot.* Consequence: "This round" is the
  turn's own change even when the user edited between turns; one more look at the tree per turn (V2d-13 says how
  long); a turn waits for it, at most 30 s.
- *(b) No.* Consequence: whatever the user did between turns shows as the next round's change.
- **Recommendation: (a).**
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-5 A turn that changed nothing: is a snapshot still written?**
- *(a) Yes.* Consequence: one small commit per turn; "This round" then says "No changes in this round".
- *(b) No.* Consequence: "This round" would show an earlier round's change.
- **Recommendation: (a).**
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-6 A project opened at a subfolder of a repository: what is recorded?**
- *(a) The working folder only.* Consequence: the agent can write nowhere else, so nothing is missed; the rest of
  a monorepo is neither read nor shown.
- *(b) The whole work tree.* Consequence: the user's work elsewhere in the repository is copied and shown.
- **Recommendation: (a).**
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-7 A repository inside the folder (the agent ran `git init`, or `cargo new` did).**
- *(a) Not recorded; counted; the panel says so.* Consequence: its files do not show in the diff. Safe: Saffron's
  git never opens a git folder an agent made.
- *(b) Record its files as ordinary files.* Consequence: needs git to add paths beneath a nested repository,
  which it resists, or Saffron to hash them itself.
- *(c) Record it as git does, one entry naming its commit.* Consequence: git reads the nested repository; a
  nested repository with no commit fails the snapshot.
- **Recommendation: (a)** for 2d, with (b) as a later refinement if it bites.
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-8 The bounds.** Snapshot: a file over 50 MiB is skipped; more than 20,000 new or changed paths, or 512 MiB in
them, fails the snapshot. Diff: 2,000 files listed; a file over 1 MiB is not rendered; 20,000 lines of a file;
2,000 characters of a line; three lines of context.
- **Recommendation: as stated**, all in typed options, to be adjusted after V2d-13 and V2d-16.
- **Answer: as stated, taken on the owner's behalf, pending review.**

**O-9 Does a turn wait for its snapshot?**
- *(a) The first turn waits for the baseline, up to 120 s; later turns wait up to 30 s for their own snapshot (and,
  as built, first for the snapshot of the turn before if it is still running, up to 120 s more: section 6.1's worst
  case is 150 s, and longer behind a catch-up at start); then the turn starts without one.* Consequence: a first turn on a very large repository can start late, with "Recording the starting
  point…" shown (DQ-77); without a baseline the first turn's changes could never be shown.
- *(b) Never wait.* Consequence: the agent may already be writing while the "before" is taken.
- **Recommendation: (a).**
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-10 Rename detection in the list?**
- *(a) Off:* a rename is a D and an A. Consequence: matches the frame's three marks; fast.
- *(b) On.* Consequence: an R mark the frame does not draw; slower on large changes.
- **Recommendation: (a).**
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-11 How does the thread say that changes could not be recorded (AC-7)?**
- *(a) A line in the Changes panel, the Diff button's accessible name, and the event log.* Consequence: with the
  panel closed, a sighted user sees nothing until they open it.
- *(b) Also a line in the thread itself.* Consequence: a new kind of row with no frame (DQ-75).
- **Recommendation: (a)**, with (b) put to the designer.
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-12 Is the panel's open state remembered?**
- *(a) One flag for the window, in memory, closed at start.* (b) Per thread, stored.
- **Recommendation: (a)**; (b) when the settings slice gives view state a home.
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-13 How long are snapshots kept?**
- *(a) Until the thread is deleted; no cap.* Consequence: R-043 and R-048.
- *(b) A cap by age or size.* Consequence: an old round's diff, and later its restore point, disappear.
- **Recommendation: (a)** for 2d.
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-14 A thread with no baseline** (made before 2d, or its baseline failed).
- *(a) Its first written snapshot is a late baseline, and the panel says from when changes are recorded.*
- *(b) No diff for such a thread.*
- **Recommendation: (a).**
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-15 The snapshot commit's parent and identity.**
- *(a) Parent: the thread's previous snapshot, none for the first; the checkout's `HEAD` recorded in the row.
  Identity `Saffron <saffron@localhost>`, dates from the engine's clock in UTC.*
- *(b) The first snapshot's parent is the checkout's `HEAD`; the user's identity.* Consequence: the store's
  history depends on an object the user may prune; a snapshot looks like the user's commit.
- **Recommendation: (a).**
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

**O-16 Snapshots where there is no repository** (the Scratchpad, a plain folder, a repository Saffron cannot
use). With O-1 (b) nothing but the borrowed objects and the seed needs the user's repository, so a store could
stand alone there and those threads could have a diff too.
- *(a) Not in 2d:* AC-9 and the brief say no snapshot, and the panel says why. (b) Build it now.
- **Recommendation: (a)**, noted as a cheap later step.
- **Answer: (a), taken as recommended on the owner's behalf, pending review.**

### For the designer

Numbers continue from DQ-64 (feature 0004). None blocks the build: each has the minimal state given. To be copied
into the Saffron collection's designer-questions note.

- **DQ-65** The D mark: no frame draws a deleted file (built: `danger`, as A is `ok`). And M: it inherits the row's
  colour.
- **DQ-66** A file list longer than the panel: the frame gives it no height limit (built: 8 rows, then it scrolls).
- **DQ-67** The panel with nothing to list: Scratchpad, not a repository, git missing, nothing recorded yet, a first
  turn still running, no changes, cannot be read, too many to list (section 10.2's sentences).
- **DQ-68** A file that is not rendered: binary, too large, a mode change only, a link, a nested repository, an
  empty file; and the last line of a cut diff ("4,512 more lines not shown.").
- **DQ-69** The frame draws one `@@ <path>` line. What a second hunk's line says (built: git's `@@ -a,b +c,d @@`),
  and whether line numbers are ever shown.
- **DQ-70** A line longer than the panel: the frame clips it (built: clipped, cut at 2,000 characters). Horizontal
  scrolling, or wrapping?
- **DQ-71** The panel when the window is narrow: 420 does not fit beside the thread at the minimum size (built: it
  narrows to 300; section 10.5).
- **DQ-72** The Diff button beside the placeholder Events and Delete buttons (DQ-16, DQ-23): order; and a mark on
  it when changes could not be recorded.
- **DQ-73** The lines under the file list: "Showing the last finished round.", "Recording changes…", "Includes
  changes made outside this thread.", the skip counts, and My checkout's "Everything that changed in this folder
  since the thread began."
- **DQ-74** Tab width in the diff (built: 8, the CSS default for the frame's `white-space: pre`), and how a hidden
  or direction-changing character is drawn (built: the replacement mark). Note from review round 2 (N10): a
  variation selector is hidden even after an emoji, so an emoji written with U+FE0F is followed by a mark.
- **DQ-75** Whether the thread itself carries a line when changes could not be recorded (O-11).
- **DQ-76** Ctrl+D once the terminal drawer exists: in a shell it means end of input (DQ-6's family).
- **DQ-77** "Recording the starting point…" under the composer while a first turn waits for its baseline (as
  DQ-54's "Making a worktree…").
- **DQ-78** A long path in the file list: the frame cuts the end (built: as drawn; the file's name is what gets
  cut). The start instead? **Built pending the designer (review round 1, infosec F-7):** a path over 2,000 characters
  is cut in its middle by Core, so its name stays in the text, and the row's label is cut in its middle too
  (`LineBreakMode.MiddleTruncation`, which on Linux is Pango's middle ellipsis through
  `Saffron.Platform.Linux/Corrections/LabelIgnoresLineBreakMode.cs`; the backend itself maps no line-break mode), so
  at 420 px a long path shows its start, `…` and its file name where the frame's own rule would show its start only.
  X2d-R10. Not seen on the Windows and Mac head, which has never been built.
- **DQ-79** (stream C) The scope group's boxes in `Main.geometry.json` do not add up: the group is 173.5 wide, but
  its 2 px padding, This round (76.5), the 2 px gap and Whole thread (91.5) come to 174, and the gap between the two
  buttons is 1.5 where the markup says 2. On Linux, where text is placed on whole pixels, the group is 175 wide and
  starts at 1249: which boxes are right? (Recorded in `tests/fidelity/known-design-defects.tsv`, X2d-C6.)
  **Review round 1 (R4): the two lines are removed from that file**, which is never a way to widen the 1 px tolerance
  the owner settled. A whole-pixel layout within 1 px of every box exists and is built: the gap between the two
  buttons is 1 (the reference's 1.5, the markup's 2), so the group is 174 wide at 1250, This round 77 at 1252, Whole
  thread 92 at 1330, the right edge 1424 (X2d-R6). The question to the designer stands: 1.5 or 2?
- **DQ-80** (stream C; widened at integration, section 14.1: with a real thread's title and branch the same overlap
  happens at 1440 wide, the chip drawn under Diff, Events and Delete) The thread header when the window is narrow: at 960 wide the title, the path, the location chip
  and Pause, Diff, Events and Delete do not fit in 656 px and are drawn over each other (they did not fit before Diff
  either). What gives way, and in what order?
- **DQ-81** (stream C) The composer beside an open panel at the minimum window: in the 356 px the thread column
  keeps, the three chips and Send do not fit and the last chip runs under Send. Part of DQ-71's rule: a wider minimum
  for the thread, or chips that give way.
- **DQ-82** (stream C) "Showing the last finished round." is drawn on the Main frame's own state (a thread that is
  working), where the frame draws no such line. Keep it, or say it some other way? And the sentence for a thread that
  has nothing recorded and is not recording (built: "Nothing has been recorded for this thread yet.").
- **DQ-83** (stream C) Keyboard focus on a group or a list that is one stop (the scope group, the file list, the
  diff): built as the placeholder focus ring inside the element's edge (DQ-7's family). And in the scope group:
  should the arrows choose, as built, or move a cursor that Space then presses?
- **DQ-84** (stream C) "Changes before 14:02 were not recorded.": the time is written in the computer's time zone, 24
  hour, with no date. What does it say when the baseline was taken on an earlier day?
- **DQ-85** (review round 1, R9) A list that is slow to arrive: built as "Reading changes…" in the diff area after
  300 ms, in the style of the other sentences. Is that the sentence, and should anything show sooner?
- **DQ-72 and DQ-75, sharpened in review round 1 (F-5):** with the panel closed a sighted user sees nothing when a
  thread's changes are not being recorded, and an agent can cause that at will (R-047). Both questions are that one.
- Still open and touched: **DQ-7** (hover, pressed, focus and disabled for the scope buttons, the file rows and the
  Diff button), **DQ-16**, **DQ-23**.

## Decisions

- 2026-12-03, under [ADR 0042](../decisions/0042-what-comes-to-the-owner.md): O-2 to O-16 except O-13, D-2 to D-30 except D-14 and D-26, Z2d-1 to Z2d-8 and X2d (review round 1 included) except X2d-R4 are **accepted on record**; DQ-65 to DQ-85 stay with the designer. **For the owner:** O-1, D-1, O-13, D-26 (snapshots in Saffron's own store, kept with no cap: item 7); D-14 (the `snapshot` event, item 8); X2d-R4 and R-046, R-047 (item 3); R-051 (item 2). R-052 is closed. See the [owner review 2026-12-03](../decisions/owner-review-2026-12-03.md).
- 2026-12-03, the owner answered his items: O-1, D-1, O-13 and D-26, snapshots in Saffron's own store, accepted, ADR 0031 Accepted (item 7); D-14 accepted (item 8); X2d-R4 and R-046 accepted on infosec's condition (item 3); R-051 changed to a warning for git older than 2.35.2 (item 2). See the [owner review 2026-12-03](../decisions/owner-review-2026-12-03.md#answers-2026-12-03).
- Gareth Hughes, 2026-12-01: "Continue with 2d". The scope is 0019's 2d row; the acceptance criteria
  above are the lead's reading of it, **pending review**.
- Brief defaults, pending review: a baseline snapshot before the first turn; no snapshot without a
  repository (AC-9); a snapshot failure never fails a turn (AC-7); the Commit controls the frame
  draws are left out.

Settled earlier and relied on, not reopened: ADR 0028 (the pinned git, the environment from nothing, the override
pairs, includes refused, one place for arguments); ADR 0027 (workspaces, worktrees, deletion's order and its
pending record); ADR 0030 (agents' git is read only; the guard); ADR 0011 (the `snapshot` event kind); ADR 0022
(a thread's files are one folder, deleted with it); ADR 0015 and 0017; the 1 px Linux tolerance.

Taken by the architect on the owner's behalf. **All pending review by Gareth Hughes.**

| # | Decision | Why | Departs from |
|---|---|---|---|
| D-1 | Snapshots live in a bare store of Saffron's own per thread, `<data>/snapshots/<thread>/store.git`, borrowing the repository's objects through alternates; the ref name of ADR 0012 is kept inside it (O-1, section 2) | Nothing in the user's repository to push, show, prune or read; deletion is a folder; the repository's config is never read | **ADR 0012 as read** by the plan's inventory row and this brief's Notes ("in the user's repository"); AC-1 and AC-8 sharpened |
| D-2 | A snapshot covers the thread's working folder: tracked files, and untracked files that are not ignored (O-6, section 3.1) | The agent can write nowhere else | Nothing |
| D-3 | The private index is `<data>/snapshots/<thread>/index`, seeded once from a copy of the checkout's own index, else `HEAD`'s tree, else empty, and kept for the thread's life (O-2) | Fast first snapshot; warm afterwards; the user's index only read | Nothing |
| D-4 | Snapshots are byte-exact: the store's `info/attributes` unsets `text`, `eol`, `filter`, `ident` and `working-tree-encoding` for every path; every filter driver in any scope is also emptied (O-3, section 3.2) | No program runs; no attribute can break or alter a snapshot | ADR 0028's "system and global config stay (Git LFS)", for snapshot commands only |
| D-5 | Saffron chooses every path: `diff-files` and `ls-files --others` list, Saffron vets each with `lstat` (type, size, parents), `update-index --stdin` takes only what passed; never `git add -A`, never a folder (section 3.4) | A nested repository, a huge file or a special file must not reach git | Nothing |
| D-6 | The commit: `commit-tree`, identity `Saffron <saffron@localhost>`, UTC dates from the engine's clock, message `saffron snapshot <n> <kind>`, never signed, parent the previous snapshot, `HEAD` recorded in the row; the ref written only if absent, no reflog (O-15, section 3.5) | Not the user's commit; repeatable; no tie to prunable history | Nothing |
| D-7 | Four moments: a baseline before the first turn; a before-turn marker when the folder moved; an after-turn snapshot always; a catch-up at start (O-4, O-5, O-9, section 6.1) | "This round" is the turn's own change; a round with no change says so; nothing is lost to a crash | The brief's "after every turn", widened |
| D-8 | One gate per thread; the after-turn snapshot starts after the turn's end is flushed; a snapshot failure is an event and a flag and never touches the turn (section 6.3) | AC-7 | Nothing |
| D-9 | A thread with no baseline gets a late baseline; a snapshot after a failed attempt is marked as covering a gap; the panel says both (O-14, section 5) | Honest about what was not recorded | Nothing |
| D-10 | "This round" and "Whole thread" are chosen by one function, `SnapshotPairs.For` (section 5) | Slice 4 redefines a round in one place | Nothing |
| D-11 | Nested repositories and submodules are not recorded; counted and said (O-7) | Saffron's git never opens a git folder an agent made (ADR 0028, review F1) | Nothing |
| D-12 | `IProvider.TidyAsync`: the engine asks the adapter to run a cut-short turn's leftover tidy-up before a catch-up snapshot (section 6.2) | The runtime's placeholders must not show as changes | Feature 0004, X2c-B4 ("before the thread's next turn"), moved earlier |
| D-13 | `git_snapshot` in migration `0005_git_snapshots.sql`, keyed by thread and `n`, with kind, commit and tree ids, `head_commit`, the step, the event, `gap` and the skip counts (section 7.1) | Typed, cascaded, what sections 5 and 6 need | The plan's column names `seq` and `commit_sha` |
| D-14 | The `snapshot` event: kind, outcome, number, commit, code, counts; not an item; no path (section 7.2) | AC-2; the event log is the audit trail | Nothing |
| D-15 | The diff is plumbing against the store: `diff-tree --raw -z` for the list, `diff-tree -p` per opened file, `--no-ext-diff --no-textconv --no-renames`, no tree attributes, text or binary by content (O-10, section 8.1). Amended by ADR 0049: renames detected (DQ-65) | AC-5; the frame's three marks | Nothing |
| D-16 | The bounds of section 8.3, in typed options (O-8) | AC-6 | The plan's "a file over 5,000 changed lines starts collapsed" (not built: one file is open at a time) |
| D-17 | Diff text and paths are made safe to draw in Core: controls, direction and zero-width characters shown as a mark, tabs expanded, long lines cut (section 8.2) | The diff is where an agent's work is judged (R-050) | Nothing |
| D-18 | A separate `IChangesService` in Contracts with two streams; a file is named by an opaque id; lines arrive in batches of at most 2,000, at most 30 a second (sections 8.4 and 9.1) | Nothing but applying batches on the UI thread; the UI never sends a path | Nothing |
| D-19 | "Changes could not be recorded" is a line in the panel, the Diff button's accessible name and a failed `snapshot` event (O-11) | AC-7 without a new kind of thread row | AC-7's "the thread says", sharpened |
| D-20 | The panel is three parts (frame and header row, file list, diff list); the Commit bar is left out (section 10.7) | Slice 5 swaps parts and undoes nothing | The frame's Commit bar (the brief's default) |
| D-21 | The sentences of section 10.2 for every state the frame does not draw | No frame; minimal and plain | Nothing |
| D-22 | The Diff button and Ctrl+D toggle one in-memory flag for the window, closed at start; the button is drawn for every thread (O-12, section 10.3) | A Scratchpad thread must be able to say why it is empty (AC-9) | Nothing |
| D-23 | The panel is 420 wide and narrows to 300 at the minimum window (section 10.5) | 420 leaves the thread 236 px at 960 | The frame's fixed 420, below 1,080 wide |
| D-24 | The file list shows at most 8 rows and scrolls; D is drawn in `danger` (section 10.1) | The frame gives no limit and draws no D | Nothing |
| D-25 | Deleting a thread deletes `<data>/snapshots/<thread>/` in `RemoveFilesAsync`; orphans are swept at start; no git and no new pending field (section 11.1) | AC-8 in every path, with or without the repository | Nothing |
| D-26 | Snapshots are kept until the thread is deleted; no cap, no repack (O-13) | Small slice; R-048 | Nothing |
| D-27 | Agents cannot read or write snapshots; the git guard is unchanged (section 11.3) | The store is in the data folder | Nothing |
| D-28 | Never logged: paths, file names, ref names, commit and tree ids, diff lines, git's output (section 12) | Personal data and contents | Nothing |
| D-29 | The runner gains standard input, an output cap per call and extra variables; every index command must carry the private index or is not started (sections 3.2 and 3.3) | NUL-separated paths cannot go on a command line safely; a missing variable must fail closed | ADR 0028 point 8's single 1 MiB cap |
| D-30 | No snapshot without a repository in 2d, although the store would allow one (O-16) | AC-9 and the brief | Nothing |

### Departures of review round 1

X2d-R1 to X2d-R13 are in [section 14.2](#142-review-fixes-2026-12-01), each pending review by Gareth Hughes.

### Departures (from the pre-build checks, section 13.1; adopted, all pending review by Gareth Hughes)

The owner chose to run the cycle without stopping (2026-12-01): Z2d-1 to Z2d-8 are adopted and written into the
sections they touch. None was a stop condition. No argument list of section 3.3 was rejected by git.

| # | What is built | Instead of | Why |
|---|---|---|---|
| Z2d-1 | Every removal from the private index goes through command 7 (`--force-remove`); command 8 is given only paths step 6 found present, and keeps `--remove` for a file that vanishes in between (3.3, 3.4 steps 6 and 7, section 4) | "Missing: remove" by command 8; command 7 only for a file that became a folder | V2d-6: `update-index --remove` refuses a path whose parent became a link ("is beyond a symbolic link", exit 128), and one refused path undoes the whole call, so a link swapped in for a folder would have failed every snapshot. `--force-remove` never looks at the work tree |
| Z2d-2 | Git's children run with a core-file limit of 0 (since 2026-12-23 one byte, `setrlimit(RLIMIT_CORE, 1)`: feature 0040, AC-13): one `setrlimit(RLIMIT_CORE, 0)` when the Linux head starts, inherited by every child (it also keeps Saffron's own memory, which can hold a token, out of a dump); if the owner prefers it per call, the runner wraps git instead. A death by signal in commands 5 to 9, or "failed to read", is `tree_changing`; step 2 also sweeps `tmp_obj_*` and `tmp_pack_*`, and the one retry runs the sweep first (3.4 step 2, section 4, 6.3, sections 16 and 17) | "Git may fail the whole `update-index`", error unknown; only `*.lock` swept | V2d-12: a file truncated while git has it mapped kills git with SIGBUS, with no message, leaving `index.lock` and temporary object files, and the system kept a core dump of git's memory. **Not adopted, measured:** `core.bigFileThreshold=32k` on capture calls makes git stream files instead of mapping them, which turns the crash into a clean exit 128 with no lock left, but every blob over 32 KB then goes into a new pack per call (R-048 grows); offered to the owner |
| Z2d-3 | The fallback from a copied seed to `HEAD`'s tree is taken on a git failure in any of steps 4 to 8; step 4 takes paths as a set and does not read the status letter (3.4) | The fallback at step 7 only | V2d-3: a split index fails at command 5 (exit 128); a conflicted seed lists one path twice (`U` and `M`); intent-to-add lists status `A` |
| Z2d-4 | The pair `i18n.commitEncoding=UTF-8` on snapshot calls (3.2) | The commit depending only on tree, parent, number and time | V2d-8: the user's global `i18n.commitEncoding` was written into the commit as an `encoding` header and changed its id |
| Z2d-5 | `GIT_ATTR_NOSYSTEM=1` in the environment of every snapshot and diff call (3.2) | `core.attributesFile=/dev/null` alone | V2d-15: `/etc/gitattributes` was opened by every command. The store's line outranks it for the converting attributes, but `diff` is left unspecified on purpose, so a system file could still make a diff differ between machines |
| Z2d-6 | The byte-for-byte test leaves the modification times of files under `objects/` out for good; section 2, section 16 and R-044 say that those times can change (3.7) | "Unverified"; times left out "until V2d-14 says" | V2d-14: git sets the time of a borrowed loose object, or of the pack that holds it, when a snapshot meets the same content again. Git has no switch for it; the only way round is not to borrow, which is O-1 (c)'s cost many times over |
| Z2d-7 | Small corrections: step 2 makes the store's `info/` (the empty template gives none, and no `hooks/` either); a folder with an empty or dangling `.git` is not a nested repository and its files are recorded; a `git init` in a folder with tracked files does not turn it into one entry; an untracked FIFO or socket is never listed, so never counted; the patch parser's shapes of section 8.2 (a type change is two sections; hunk headers without counts) | The design's wording in 3.2, 3.4 step 5, section 4 and 8.2 | V2d-1, V2d-5, V2d-6, V2d-7, V2d-10 |
| Z2d-8 | Nothing: the cost of racy files is recorded in 3.6 and left | "Every later snapshot: `lstat` of every tracked file; reads the changed ones" | V2d-13: files written in the same second as the seed's index are re-read at every capture until the private index is next written a second later; 107 ms on this repository, about 400 ms on 100,000 files, never wrong. A refresh command that cures it was tested and is described in 3.6, should the owner want it |

## ADRs this design needs

Written by the `decision-log` skill on the integration branch as six records, each **proposed, pending review by
Gareth Hughes**:

- [0031](../decisions/0031-snapshots-live-in-saffrons-own-store-per-thread.md): where snapshots live.
- [0032](../decisions/0032-how-a-snapshot-is-made-and-when.md): how and when a snapshot is made.
- [0033](../decisions/0033-the-diff-and-its-bounds.md): the diff.
- [0034](../decisions/0034-the-snapshot-record-and-retention.md): the record and retention.
- [0035](../decisions/0035-the-changes-panel-as-built.md): the panel.
- [0036](../decisions/0036-exception-slice-2d-residual-security-risks.md): the security exception.

What the architect asked for, as it was listed before they were written:

1. **New ADR, where snapshots live and how one is made** (D-1 to D-6, D-11, D-29): **amends
   [0012](../decisions/0012-git-snapshots-and-publish.md)** (the snapshot's place: Saffron's own store per thread,
   not the user's repository; what a snapshot covers; byte-exact content) and
   [0005](../decisions/0005-app-data-sqlite-and-saffron-files.md) (the data folder's `snapshots/`); refines
   [0028](../decisions/0028-saffron-runs-git-against-untrusted-repositories.md) (the new commands, the store's
   attributes and pairs, the runner's additions, global filter drivers emptied for snapshots).
2. **New ADR, when snapshots are taken and what is recorded** (D-7 to D-10, D-12 to D-14, D-30): amends
   [0011](../decisions/0011-thread-model.md) (the `snapshot` event's payload, the before-turn marker, a failure
   never changing a turn) and [0029](../decisions/0029-slice-2c-spawn-contract-and-isolation-canary.md) (Z-1's
   tidy-up callable before a catch-up snapshot).
3. **New ADR, the diff and the Changes panel** (D-15 to D-24): the plumbing diff, its bounds, text made safe to
   draw, `IChangesService`, the panel's parts and its undrawn states; refines
   [0017](../decisions/0017-performance-budgets.md) (how the 20,000-line budget is met) and
   [0015](../decisions/0015-design-fidelity.md) (the geometry fixture, the left-out Commit bar).
4. **With 1:** deletion and retention (D-25 to D-27), amending [0022](../decisions/0022-blobs-per-thread.md)'s
   pattern to a third per-thread folder, and [0027](../decisions/0027-projects-and-worktrees.md)'s deletion order.
5. **Migration note** with 2: `0005_git_snapshots.sql`.
6. Register: R-043 to R-050 added; R-003, R-032, R-034, R-035, R-037, R-039, R-040 updated (section 17).
7. `AGENTS.md` (by the lead, not the architect): Status (2d designed); Open gains the 2d items pending review,
   O-1 first; the settled line for ADR 0012 gains "amended by" once the owner has answered O-1; "Where code goes"
   gains the snapshot store and `Saffron.Core/Changes`.
8. `docs/privacy/data-inventory.md` and PIA 0001: the rows of section 16, the inventory's "the project's own git
   store, under `refs/saffron/`" corrected if O-1 (b) stands.

## Notes

- (As the brief first had it, before the design: "Snapshot refs and objects live in the user's repository (for a
  worktree, its common git folder)." **No longer true:** under O-1 and
  [ADR 0031](../decisions/0031-snapshots-live-in-saffrons-own-store-per-thread.md) they live in Saffron's own store
  per thread, in the data folder, and nothing is added to the user's repository. The questions that followed from
  the first reading are answered in section 2.)
  The architect should say what a `git push --mirror`, `git gc` and a clone see of them, and whether
  the baseline of a My checkout thread may hold the user's uncommitted work (it must, to diff
  against, and that is a copy of it kept until the thread is deleted).
- A snapshot must not be attackable through the tree it reads: `.gitattributes` filters, symlinks,
  submodules and nested repositories, a huge or special file, an `index.lock` left by the agent.
- Agents cannot write the git folders (feature 0004, O-1), so an agent cannot forge a snapshot ref;
  the design should say whether it can read one and whether that matters.
- 2c's diff note stands: "2d's diff neutralises local diff drivers as filters are here" (feature
  0004, section 3.2).
- The sandbox still cannot run commands on the owner's machine (feature 0003, Y-1), so the end
  state's "asks before a command" half is shown as far as 2b's was.
- Designer questions continue from DQ-65; owner items go in the Squirrel Notes note "Saffron — for
  Gareth: decisions and things to do". Risks continue from R-043.

From the design (architect, 2026-12-01):

- **How the brief's Notes above were answered.** The first: section 2 (what a mirror push, `gc` and a clone see,
  and why the store is moved out of the repository) and section 5 (the baseline does hold the user's uncommitted
  work; R-043). The second: section 4. The third: section 11.3. The fourth: section 8.1 goes further than
  "neutralise local diff drivers": the repository's config is not read, no tree attribute is read for a diff, and
  both flags are passed.
- **Owner items for the note:** O-1 (the departure from ADR 0012) first; O-3 (a Git LFS file is stored whole or
  skipped); O-7 (a `cargo new` folder does not show in the diff); O-8's numbers; R-035's wording ("no undo until
  2d" becomes "recoverable by hand from 2d, restore in slice 4"); Y-1 still blocks the command half of the end
  state.
- **Designer questions** DQ-65 to DQ-85 above go in the designer-questions note.
- **Corrections-log patterns applied:** 3 (each enforcing line broken once: section 14's S1 to S15, with the cases
  where one lock alone stays green said in advance); 4 (what a mitigation does not cover: sections 3.2, 4, 5 and
  17); 10 (cheap confirmation: every unverified claim is a V2d check with its commands, expected result and what
  changes, and a positive control where a check could pass vacuously).
- **Things I could not check** (no shell): any git behaviour beyond what git-scm.com states. In particular: a bare
  store used with `--work-tree`; that git leaves the work tree's `.git` out; how `ls-files --others` prints a
  nested repository; whether one line of `info/attributes` beats every tree attribute for `ident` and
  `working-tree-encoding`; whether a copied index with split, sparse or unmerged content reads from another git
  folder; whether `diff-files` honours skip-worktree bits without `core.sparseCheckout`; whether git touches
  borrowed object files' times; which errors git gives for a file changing under it; every timing in section 3.6;
  how `VirtualList` behaves with 20,000 fixed rows in a 420 px column; whether the privacy guard and the
  architecture tests pass with this document and design (not run). The environment variables for the commit's
  author and committer **names** were not quoted from the documentation, so the design sets the identity with
  `-c user.name` and `-c user.email` as the canary commit already does, and only the dates by variable (quoted).
- **Read from the code, not from feature 0004,** where they differ: `worktree add --no-checkout` then `reset
  --hard`; the config scan before every command; `status` with `--no-optional-locks`; a checkout thread of an
  unsupported repository has no git dirs recorded (so it gets no snapshot); the transcript and the event log are
  on Saffron's own `VirtualList`, not `CollectionView`, and the diff uses the same.
- **For the developers:** `docs/design/README.md` screen 1 and flows C to E, then `Main.dc.html` lines 101 to 109
  and 189 to 224, `WsDone.dc.html` lines 109 to 136 and `WsRounds.dc.html` lines 117 to 146. Do not `cd`.
