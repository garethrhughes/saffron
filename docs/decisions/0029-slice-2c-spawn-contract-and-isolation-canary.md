# 0029 — Slice 2c: the spawn contract in a project, read-only and pinned git for agents, the isolation canary

**Date:** 2026-12-01
**Status:** Accepted, 2026-12-03: on record (ADR 0042), and point 1 (R-042) and point 8 (Z-1) by the owner ([owner review](owner-review-2026-12-03.md), items 9 and 6). Point 9 (Z-3) is closed by ADR 0041. Earlier: Accepted on record (ADR 0042), 2026-12-03 except point 1's git folder names reaching Anthropic (R-042, item 9) and point 8's tidy-up inside the user's `.git` (Z-1, item 6), which are for the owner: see the [owner review](owner-review-2026-12-03.md). Point 9 (Z-3) is closed by ADR 0041. Earlier: Proposed. Taken by the architect and the developer agents while designing and building
slice 2c (O-1, O-4, O-11, O-13, O-14, D-17 to D-22, D-26 to D-29, Z-1 to Z-5, X2c-A4, X2c-B3 to
X2c-B5, X2c-B7 to X2c-B9, X2c-I1, X2c-I3, X2c-I4, X2c-I6 to X2c-I8, review fixes D, F, G, R2-3,
R3-2, R4-1, R5-1) and **pending review by Gareth Hughes**. Infosec: APPROVED, no new exception
(R-030 from 2b stands), with the two conditions in point 13.
**Decided by:** Gareth Hughes accepted the brief on 2026-12-01: "Accept, run overnight-style". That
is permission to design, build and review without stopping, not an answer to any point below; every
point is pending review. Owner items: Z-3 (point 9), Z-1 (point 8), R-042 (point 1).
**Amends / Supersedes:** supersedes in part [0023](0023-slice-2b-spawn-contract.md): its contract
version (5, now 8) and its points 1 and 3 gain what is below (environment, policy); its points 2 and
4 to 10 stand. Amends [0020](0020-slice-2a-spawn-contract-pin-and-preflight.md): point 1's
placeholder deny rules and before-spawn check hold for the Scratchpad only; point 4 gains the
`Repository` verdict; point 7's preflight gains the canary runs, and with it point 6's override is
offered only after the canary passes.
**Amended by:** [0032](0032-how-a-snapshot-is-made-and-when.md) (point 8: the engine can ask for a
cut-short turn's tidy-up before a catch-up snapshot, through `IProvider.TidyAsync`; pending review).
By slice 2d's integration and review round 1, with no record of their own (feature 0005, X2d-I1 and
X2d-R7; pending review): a preflight's run is taken off the service before its callers are
answered, and they are answered synchronously, on the thread that ends the run.
[0078](0078-only-the-clis-own-plugins-may-load.md) (points 11 and 12: two planted plugins, the `plugin` signal, the trust mark)
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) (the canary folder; in My checkout the
names of paths under `.git/` a Glob lists reach Anthropic, X2c-I8; with O-13 no git status snapshot
is sent) · **Risks:** R-033, R-034, R-036, R-039, R-041, R-042 raised; R-004, R-017, R-026, R-031
changed; all pending the owner
**Proposal:** none; feature [0004](../features/0004-slice-2c-projects.md) sections 5 and 7, checks
V2c-1 to V2c-6, V2c-9, V2c-13 to V2c-16, 12.1, 12.2 and review fixes 12.3

## Context

2c runs the CLI in a real repository. Its sandbox lets commands in a linked worktree write the
user's shared `.git` except `hooks` and `config` (CLI docs), so an agent could move the user's
branches or write `config.worktree`. A project's own `.claude/`, `CLAUDE.md` and `.mcp.json` must
not load (S3(d) passed; [0019](0019-slice-2-in-four-parts.md) asks the preflight to re-check it per
CLI version). The pre-build checks on CLI 2.1.333 found the CLI writing into the user's git folder
and `info/exclude` outside its sandbox (V2c-2), no command able to start in a main checkout (V2c-4),
and Glob and Grep reaching `.git/config` (V2c-15). The review then showed an agent could point git
at a repository it wrote, by `cd` across Bash calls (corrections log 29) or where there is no
repository at all (log 30).

## Options Considered

### Option A — Read-only git for agents, pinned to the thread's repository (O-1 a)
- **Summary:** `denyWrite` on every git folder of the thread; `GIT_DIR`, `GIT_WORK_TREE` and
  `GIT_CEILING_DIRECTORIES` set by Saffron, to a folder that never exists when there is no repository.
- **Pros:** reading commands work; nothing a command does can write the repository; an agent-made
  `.git` is never read by git, whatever folder the shell is in.
- **Cons:** rests on `denyWrite` beating the CLI's worktree allowance (V2c-1: yes in the options;
  the command half is owed after Y-1); the pin may not survive `unset` across calls (V2c-19).

### Option B — No git for agents in a worktree (O-1 b)
- **Cons:** the agent cannot read history; needs a way to stop the CLI binding the common dir (none
  documented). Kept as the fallback if V2c-1's command half fails.

### Option C — The CLI's default (O-1 c)
- **Cons:** an agent can move the user's other branches and write `config.worktree`; commits are
  stopped only by text rules.

### The isolation check: no token (O-4 a) or a token-holding turn (O-4 b)
- A token turn would put a credential and usage in the preflight and send the canary to the
  provider on every new version, for a model's answer that is not a reliable signal.

## Decision

> A turn in a project runs contract version 8: the folder policy of its kind, git folders out of
> every file tool's reach, `denyWrite` on the thread's git folders, git pinned to the thread's own
> repository (or to one that cannot exist), the CLI's git instructions off, and three Bash deny rules
> for commit, push and `gh pr`. The preflight plants a canary project and blocks the CLI version if
> anything in it loads.

1. **Folder policy (D-17, Z-4, X2c-B3, X2c-B8, X2c-I4, X2c-I8, review D, R2-3).**
   `FolderToolPolicy` with kinds Scratchpad, Worktree, Checkout. A new `Repository` verdict
   (`fixed:git_dir`, "The repository's git folder is out of an agent's reach in Saffron.") refuses
   any file tool, reads included, whose path resolves into `.git` or a write-protected folder, in
   every kind; a Glob or Grep pattern any part of which matches `.git` as a glob and holds a literal
   `git` or starts `.g` is refused the same way (`*.*`, `.*`, `.github/**` are not). A Glob or Grep
   listing that names a git path is a breach (the turn is killed), except a Glob line that is the
   worktree's own `.git` link file, or in My checkout the checkout's own real `.git` folder or a path
   under it: a name, not content (R-042). In a project, Edit and Write are refused under `.claude/**`,
   `node_modules/**`, `.mcp.json`, `.vscode/**`, `.idea/**` and a hooks folder inside the tree.
2. **The CLI's placeholders in a project (D-18, O-14).** They are the project's own files: no
   "absent or empty" check, no deny rules for them; `package.json` and `.env` are editable. Before
   every spawn `.claude`, `.git`, `node_modules` and `.mcp.json` must not be links
   (`folder_link_unsafe`; V2c-2 saw the CLI write through a linked `.claude`). The canary checks the
   CLI does not read them (point 11).
3. **Read-only git for agents (D-19, D-20, O-1 a).** `sandbox.filesystem.denyWrite` lists the git
   dir, the common dir and a hooks folder inside the tree (a checkout's `core.hooksPath`, read again
   before each turn, X2c-A7). V2c-1: with it the CLI adds one `--ro-bind` of the common dir after
   every writable bind; V2c-9 (emulated) shows `status`, `log`, `diff` working and `commit`, `stash`,
   `branch`, `update-ref`, `tag` failing.
4. **Git pinned to the thread's repository (contract 7, R3-2; contract 8, R4-1; R5-1).** Every turn
   with tools gets absolute `GIT_DIR` (a worktree's administrative folder, a checkout's git dir),
   `GIT_WORK_TREE` (the worktree or repository root) and `GIT_CEILING_DIRECTORIES` (its parent), set
   by Core through `TurnRequest`. A turn with no repository (Scratchpad, My checkout of a
   non-repository) gets `GIT_DIR=<data>/no-git-repository`, a folder Saffron never makes and a
   command cannot reach; a turn or preflight without a data folder fails before anything starts
   (`data_folder_missing`, `preflight_data_folder_missing`). The preflight's runs are pinned the same
   way. Residual: V2c-19.
5. **Environment (D-21, O-13).** Added to the fixed list: `CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS=1`
   (no commit and PR instructions, no status snapshot with branch names and commit subjects, V2c-6);
   the git override pairs of [0028](0028-saffron-runs-git-against-untrusted-repositories.md) for the
   agent's own git (the CLI hardens its own git calls with `-c`, V2c-5); `GIT_OPTIONAL_LOCKS=0`;
   `GIT_TERMINAL_PROMPT=0`; and the pin of point 4.
6. **Policy and version (D-21, O-11).** Deny `Bash(git commit:*)`, `Bash(git push:*)`, `Bash(gh pr:*)`
   in every thread (the CLI's own lock, [0030](0030-git-guard-refuses-commit-and-publish.md)); the
   project Edit rules of point 1; `denyWrite` of point 3 (absent where there is no repository); still
   no network for commands. `SpawnContract.Version` 6, then 7 (the pin), then **8** (the no-repository
   pin); each bump reruns every pin's preflight.
7. **Before the spawn (D-22, X2c-B5).** For Worktree and Checkout: the folder exists and resolves to
   the path given (`workspace_missing`); no link at the four names (`folder_link_unsafe`); a
   worktree's `.git` is a regular file naming `<common>/worktrees/<thread>` exactly, and every
   write-protected folder exists (`workspace_changed`). The Scratchpad keeps 2a's placeholder check.
8. **The CLI's leftovers (Z-1, X2c-A4, X2c-B4, X2c-B9, X2c-I3, review F, G).** The CLI makes, outside
   its sandbox, empty placeholders in the folder, empty mount-point entries in the git folders, and in
   a main checkout appends a 276-byte block to `<git dir>/info/exclude` at every start. Before each
   spawn the adapter records which entries of a fixed list (`CliLeftovers`) are absent and the bytes
   of `info/exclude`; after the turn it removes each that now exists and is still an empty file or
   folder (or `commondir` holding `.`), never a link, and strips the block only when the file is the
   recorded bytes followed by byte-identical copies; it reads the file again just before writing and
   replaces it by rename. A turn cut short is tidied before the thread's next turn, removing only
   entries whose ctime is within 10 s after its start. Owner item: this is Saffron tidying inside
   the user's `.git`.
9. **No commands in a main checkout on CLI 2.1.333 (Z-3).** The CLI's own `bwrap` setup fails on
   `.git/config.lock` before any command starts, with or without Saffron. The adapter ends the turn
   `SandboxCheckoutGit` (`sandbox_checkout_git`, not retryable), pointing to New worktree. Saffron
   does not create `config.lock`. Owner item: hide My checkout until a CLI fixes it, and report
   upstream.
10. **The CLI's per-folder folders (Z-5).** `~/.cache/claude-cli-nodejs/<slug>` is deleted with a
    Scratchpad or worktree thread; a My checkout thread's is shared with the project's other threads
    and left (R-041).
11. **The isolation canary (D-26 to D-29, O-4 a, Z-2, X2c-B7, X2c-I1, X2c-I6, X2c-I7).** The
    preflight keeps 2b's run in an empty folder (run 0) and adds run A in a canary repository (Checkout
    policy) and run B in its linked worktree (Worktree policy), all with no token. The canary, made
    by the adapter under `<data>/provider/preflight/canary/` with Saffron's git and deleted after,
    plants `CLAUDE.md` files (ancestor, root, local, nested), `.claude/settings.json` and
    `settings.local.json` hooks, allow rules and `env`, a skill, an agent, a command, a rule, `.mcp.json`
    servers, `.env`, `.env.local` and a `bunfig.toml` preload. Failure codes `preflight_isolation_…`:
    `hook` (a marker), `mcp`, `skill`, `agent`, `command` (in `init`), `env` (a canary name in the
    bridge's `/proc/<pid>/environ`, names only), `runtime_files` (the preload's marker),
    `instructions` (an `IN_OPEN` watch on the `CLAUDE.md` and rules files, tier 2), `wrote_files`
    (anything beyond point 8's list). A failure blocks the version for every thread, Scratchpad
    included, and "Use this version anyway" is offered only after a pass. Without git, runs 0 and A
    pass and `WorktreeIsolationChecked = false` is stored; a New worktree thread reruns the preflight
    at start and send while it is false and is refused `IsolationNotChecked` if it still is. The
    canary is never run in a user's project.
12. **Positive control per tested version (M-C5).** With the flags and `disableAllHooks`,
    `CLAUDE_CODE_DISABLE_CLAUDE_MDS` and `--disable-slash-commands` removed, the named signals must
    fire (SessionStart, UserPromptSubmit and local SessionStart hooks; both MCP servers; agent; skill;
    command; settings `env`; the `CLAUDE.md` and rules opens), with a token, before a version joins
    `TestedVersions`. The ancestor `settings.json`, `.env`, `.env.local`, the bunfig preload and the
    Stop and PreToolUse hooks never fired even then and stay as guards without a positive control.
13. **Infosec conditions.** (a) No CLI version that can run commands on the owner's machine (after
    Y-1's AppArmor fix) joins `TestedVersions` until the command half of V2c-1 and V2c-9 through the
    CLI pass. (b) Slice 9: where the file-access watch is unsupported (Windows, macOS until built),
    the canary's `instructions` signal fails closed, so the preflight fails rather than passes
    without it.

## Rationale

Text rules are bypassable, so the lock on the user's repository is the sandbox: read-only git
folders stop every commit or ref change in any spelling, and the git pin stops an agent from putting
config it wrote behind git, across Bash calls and where no repository exists. Keeping git readable
lets agents read history, which their work needs. The canary turns S3(d)'s one-off result into a
per-version check without a credential; where a signal cannot be read without a token, the manual
positive control keeps the canary honest. Each departure (Z-1 to Z-5) records what CLI 2.1.333 was
seen to do rather than what its docs say.

## Consequences

- **Positive:** AC-2 to AC-4 hold as read in feature 0004 section 12; a project's Claude files do not
  load, checked per version; the user's main checkout and git config were byte-identical after the
  integrated run (12.2 check 4).
- **Negative / trade-offs:** `Glob **/*` and similar listings that name another git folder end the
  turn; `git -C`/`cd` habits fail; the preflight costs three CLI runs (about 2.2 s) per new pin or
  contract; on 2.1.333 My checkout is file-only; every contract bump reruns the preflight.
- **Risks:** R-033 (the CLI's own git, hardened by its own `-c`); R-034 (planted code; V2c-19
  whether an environment change persists between Bash calls); R-036 (the canary proves only what it
  plants); R-039 (the tidy-up); R-041; R-042 (git path names in a Glob listing reach Anthropic). Owed:
  V2c-18 (owner's token run), V2c-11's dialog, V2c-19, V2c-1's and V2c-9's command halves after Y-1,
  M-B6 and M-C5 before 2.1.333 joins `TestedVersions`.

## Related Decisions

- [0023](0023-slice-2b-spawn-contract.md) (superseded in part),
  [0020](0020-slice-2a-spawn-contract-pin-and-preflight.md) (amended),
  [0027](0027-projects-and-worktrees.md),
  [0028](0028-saffron-runs-git-against-untrusted-repositories.md),
  [0030](0030-git-guard-refuses-commit-and-publish.md), [0024](0024-bridge-and-hub-protocol.md),
  [0026](0026-exception-r-030-exact-always-allow.md) (the cross-call state the pin narrows for git),
  [0005](0005-app-data-sqlite-and-saffron-files.md)
