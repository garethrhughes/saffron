# 0035 — Slice 5b: the `publish` step, and pushing the thread's branch

**Date:** 2026-12-21
**Status:** Planned
**Source:** [ADR 0063](../decisions/0063-slice-5-in-four-parts.md), 5b's row. The owner on 2026-12-21: "go for it", then
"Same answer", "Add it" and "Off, remembered".
**Decision:** [ADR 0075](../decisions/0075-slice-5b-publish-and-push.md). R-086 is for the owner after infosec.
**Builds on:**
- feature 0020 (5a, the Commit panel; `ThreadEngine.Commits.cs`, `GitTool.Commit.cs`);
- ADR 0063 points 3 and 9 (system credentials, hooks);
- ADR 0012 (agents never push; `GitGuard`);
- feature 0004 (worktree and My checkout).

## Summary

A workflow's `publish` step stops and opens the Commit panel. "Push the branch" works: Saffron runs `git push` itself, with the
user's own git credentials and settings, never forced. Build with review ends in a `publish` step. The push switch is off at
first and remembered per project.

## Scope

**In**
- The `publish` block runs: the walker stop, `held_publish`, the step's output, Stages, the skip reason
  `nothing_to_publish`, and `body_from` checked at load.
- Push in Core, Saffron.Git and the panel: the remote chosen, the environment for push alone, hooks, the 10-minute limit,
  cancel, refusals, the event.
- The push switch: remembered per project. A "Push" offer when there is nothing to commit but commits to push.
- Build with review's `publish` step, and the skill's docs and an example.
- `GitArgumentsTests` gains `push`. `LogEventIdTests` gains the Saffron.Git and Saffron.Sandbox assemblies.

**Out**
- Pull requests, the host connection, checks, and removing the worktree once merged (5c). Their switches stay off,
  saying they come later.
- Fetch, pull, rebase or force of any kind.
- Saffron's own credential store for git.
- macOS and Windows: git calls work there, but the app is built for Linux; the environment list is the Linux one.

## Acceptance criteria

- **AC-1. A publish step holds the thread.** A workflow reaching `publish` sets `needs_you` with `held_publish`. The thread
  header carries the reason. The Commit panel opens (as for Done, ThreadViewModel ~1307) with the step's offer. The side panel
  shows the state as for any needs-you thread, with a reason sentence (DQ-243).
  - `WorkflowSupport.FirstNotRun` no longer refuses `publish` (`call` is still refused).
  - Stages draws a Publish row: add `StageKind.Publish`.
- **AC-2. The step's answers.** In the panel at a publish stop:
  - Commit, or Commit and push, completes the step after the commit (and the push, if chosen) succeeds. A refused commit or
    push leaves the stop in place, with its sentence.
  - With nothing to commit, Push completes the step after the push.
  - *Finish without publishing* completes the step with `pushed: false` and with what was committed at this stop (so
    `committed: false` unless a commit was made there and its push refused). It is refused while a push is in flight.
  - *Stop* stops the thread, as the gate's Stop does.
  - The step returns `{committed, commit, pushed, remote, branch}`. Later conditions and `with:` read them.
  - A restart in the middle of a stop restores it: the stop holds no in-memory state that is not in the store.
- **AC-3. Nothing to publish.** When the work tree matches HEAD and the branch is not ahead of its push destination (or has
  no remote), the step is skipped with `nothing_to_publish`. This is shown as other skips are.
- **AC-4. `pull_request:`** loads and runs. The PR switch stays off ("comes later"). `body_from` must be an `<id>.<field>`
  reference to an earlier step's declared output, or the workflow does not load, with a problem line.
- **AC-5. Choosing the destination** (ADR 0075 point 2). This is a read in Saffron.Git:
  - the current branch's `branch.<b>.remote` and `branch.<b>.merge`;
  - otherwise the remotes list: the only remote, or `origin`;
  - otherwise unavailable, with a reason (no remote, or several and none chosen).
  - An upstream branch of another name than the local branch is unavailable (`upstream_name_differs`; amended while
    building, ADR 0075 point 2, pending the owner). An upstream of `.` or a URL is passed over.
  - Unavailable codes (each needs a sentence, DQ-244): `no_remote`, `several_remotes`, `upstream_name_differs`, `detached`,
    `not_on_branch`, `no_commits`, `invalid_name`, `git_unavailable`, `repository_unsupported`, `timed_out`, `failed`.
  - The panel's switch caption names it: "To origin, as saffron/…" (WsDone's subtitle shape, DQ-244).
  - A detached HEAD, or a branch that is not `refs/heads/…`, cannot be pushed.
  - Each case has a test against a real repository with bare remotes in a temp folder.
- **AC-6. The push call** (ADR 0075 point 3). It is a new `IGitTool.PushAsync(place, destination, runHooks, ct)`. Its
  arguments are built only in `GitCommands`: `push --porcelain [--no-verify] [--set-upstream] <remote> refs/heads/<b>:refs/heads/<dest>`.
  - A `GitCall` flag `Network` drops `protocol.allow=never` and `credential.helper=` for this call only. It passes through
    `SSH_AUTH_SOCK`, `DISPLAY`, `WAYLAND_DISPLAY`, `DBUS_SESSION_BUS_ADDRESS` and `XDG_RUNTIME_DIR` when set. It keeps
    `GIT_TERMINAL_PROMPT=0`, stdin closed, and starts git in a new session with no controlling terminal.
  - A test proves every other call still carries both pairs and none of those variables.
  - The limit is 10 minutes (`GitOptions.PushTimeout`). Cancelling from the panel kills git.
  - `--porcelain` output is parsed for the ref's status (`=`, ` `, `!` and the reason).
  - Refusal codes: `rejected_non_fast_forward`, `rejected_remote` (hook or protection), `auth_failed`, `unreachable`,
    `timed_out`, `cancelled`, `no_destination`, `failed`; and, added while building (each needs a sentence, DQ-246),
    `branch_moved` (the branch moved since the panel read it), `hooks_changed` (the in-tree hooks fingerprint),
    `git_unavailable` (git, or `/usr/bin/setsid`, cannot start) and `repository_unsupported`. The call takes
    `PushOptions(RunHooks, HooksBaseline)` rather than a bare `runHooks`, for the fingerprint check.
  - The reason shown has URL userinfo removed, is at most 300 characters, and is never logged.
  - Tests use a local bare remote (a `file://` URL or a path) with a pre-receive hook that refuses, a non-fast-forward
    remote, and an unreachable remote. The test environment sets `protocol.file.allow`, because git's default for `file` is
    `user`.
- **AC-7. Never forced.** No code path can produce `--force`, `--force-with-lease`, `+` in a refspec, `--mirror`, `--all`,
  `--tags` or `--delete`. Add a test over `GitCommands` and the architecture test's pattern.
- **AC-8. Hooks** (ADR 0075 point 6).
  - `HooksOf` also looks for `pre-push`.
  - The panel's hooks line says when a pre-push hook will run.
  - The question's text becomes "Run my git hooks on Saffron's commits and pushes?" (provisional, DQ-247).
  - With Skip: `--no-verify`, and `core.hooksPath=/dev/null` kept.
  - With Run: the user's hooks, with the same in-tree hooks fingerprint check as the commit.
- **AC-9. The switch is remembered.** The push switch is off in a project the first time. After that it starts as last set in
  that project, kept in `commit.push.<projectId>` in Saffron's settings. It is shown only when a destination exists;
  otherwise the reason is shown in its place. The primary button reads "Commit and push" when on (WsDone).
- **AC-10. Push without a commit.** When nothing is staged to commit but the branch is ahead of its destination (or the
  destination branch does not exist yet), the panel offers Push, outside a publish stop too.
- **AC-11. The event.** `branch_pushed` holds `{remote, branch, destination, commit, hooks_ran, set_upstream}`. It is never a
  URL. It gives a transcript row ("Pushed to origin as …", DQ-245) and an event-log line, and is written in one flushed write
  after git reports success.
- **AC-12. Agents never push.** `GitGuard` is unchanged. A test proves an agent's `git push` is still refused under every
  allowance, ADR 0072's included.
- **AC-13. Build with review** ends with `- id: publish / publish: {}` after its report, or before it, whichever suits the
  report reading the step. Shipped-defaults tests and the .deb defaults guard follow. The skill's `format.md` documents
  `publish` as running (the PR part in 5c), with an example, and `SaffronSkillTests` stay green.
- **AC-14. Logging.** Outcome code, remote name, whether hooks ran, and milliseconds. Never a URL, a credential, stderr or
  hook output. Event ids are free in 1253–1269 (Core) and from 6016 (Git).

## Tests

- **Saffron.Git:** destination choice, push success, each refusal, never forced, the environment per call, porcelain parsing,
  userinfo redaction. All against real temp repositories and bare remotes.
- **Engine, against the fake provider and a real SQLite file:** a publish stop and each answer, restart in the middle of a
  stop, `nothing_to_publish`, `body_from` validation, Build with review ending at a stop, the event.
- **UI:** the switch and its remembered state, the caption, the button text, the Push offer, the stop's answers. Geometry
  within 1 px against WsDone, where the frame applies.
- **Architecture:** git arguments, log event ids across Git and Sandbox.

## Designer questions

These go in the designer's note as DQ-243 to DQ-248 (2026-12-21). Until answered, every sentence is provisional.
- DQ-243: the `held_publish` reason sentence (side panel, header) and the Stages Publish row.
- DQ-244: the push switch's caption, and its unavailable reasons (no remote, several remotes, detached).
- DQ-245: the "Pushed to … as …" transcript row.
- DQ-246: the pushing progress, Cancel, and the refusal sentences.
- DQ-247: the hooks question's new wording, and the pre-push line.
- DQ-248: the publish stop's "Finish without publishing" and "Stop" buttons in the panel.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | A push sends the commit's author name and email, and its time, to the remote; Saffron logs only the remote's name and an outcome |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | Whoever can read the user's remote sees the pushed branch, as when the user pushes by hand |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Saffron keeps a `branch_pushed` event with the thread, deleted with it; the remote's retention is the user's |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | Yes | A network call, made only when the user presses Push, to the remote the user configured |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** PIA: [docs/privacy/0004-pushing-a-threads-branch.md](../privacy/0004-pushing-a-threads-branch.md)

## Risk

**R-086** (new; for the owner after infosec). The push runs as the user, outside Saffron's sandbox, with the user's SSH agent and
credential helper. The user's own git configuration applies to it (`insteadOf`, `pushurl`, `core.sshCommand`, helpers). It runs
the pre-push hook when the project's hooks answer is Run (R-071 extended). An agent cannot write the main repository's
`.git/config` (the sandbox hides it, R-054). The in-tree hooks fingerprint check is the commit's, and what is pushed is what the
user committed in the panel.
