# 0036 — Slice 5c: pull requests, checks, and removing the worktree once merged

**Date:** 2026-12-22
**Status:** Implemented (2026-12-22). Streams A1, A2, B and C, each reviewed until it passed; infosec BLOCK, fixed (4cd135e4, dd158a85), then
APPROVED WITH EXCEPTION. R-088 accepted, PIA 0005 confirmed and the quiet background checks kept by the owner, 2026-12-22.
**Source:** [ADR 0063](../decisions/0063-slice-5-in-four-parts.md), 5c's row, and points 4, 5 and 8. The owner on 2026-12-22:
"Shown, editable", "Ready, draft switch", "Every 10 min while open" and "Delete if unchanged".
**Decision:** [ADR 0076](../decisions/0076-slice-5c-pull-requests-and-checks.md). R-088 and PIA 0005 are for the owner after
infosec.
**Builds on:**
- feature 0035 (5b: the push, `PushDestination` and its effective host, `ThreadEngine.Publish.cs`, `GitRunner`'s `setsid`);
- feature 0020 (5a: the Commit panel; `ThreadEngine.Commits.cs`, `CommitView.xaml`);
- feature 0004 (worktrees, and their removal in `ThreadEngine.Workspaces.cs` and `GitTool.RemoveAsync`);
- ADR 0007 (`ISecretStore`, the keychain).

## Summary

"Open a pull request" works for a branch pushed to GitHub.com. The title and body are drafted from the commit message, and the
`publish` step's `body_from`, and the user edits them before anything is sent. The token comes from the user's git credential
helper, or one they paste in. The thread then shows the pull request's checks. "Remove the worktree once merged" watches the pull
request and, once it merges, removes the worktree and local branch if neither changed.

## Scope

**In**
- `IPullRequestHost` in Core, and its first adapter, the new project `src/Saffron.Hosts.GitHub`.
- `git credential fill` in `Saffron.Git`; a pasted token in the keychain; the order between them.
- The repository and host read from the effective push URL.
- The Commit panel: the PR switch, the title and body editor, the draft switch, the "already open" line, the token dialog, the
  checks line, the merge-watch line, the link, and the GitHub Actions warning.
- The `publish` step's `pull_request:`, and its output.
- The checks wait, the merge watch and the removal after merge, in the engine.
- Migration `0015_pull_requests.sql`; the events; the logs.
- A link opener in the platform, behind a Core interface.

**Out**
- Any host but `github.com`: GitHub Enterprise, `ssh.github.com`, GitLab, Bitbucket (later adapters).
- Forks: a pull request into an upstream repository.
- Desktop notifications for checks or the merge (5d).
- Deleting the remote branch, merging, approving or commenting.
- A Settings or Connections screen for the token (slice 6). The token is replaced or removed from the Commit panel.
- macOS and Windows: the keychain refuses to store there until slice 9, so only a helper's token works.

## Acceptance criteria

- **AC-1. The host and the repository** (ADR 0076 points 1 and 2).
  - `ReadPushDestinationAsync` gains the one effective push URL's host and path (`PushDestination.Address`, in memory only). It is
    null when there are several push URLs, a local folder, or an `ext::` URL. The URL is never stored or logged; this holds as in
    5b.
  - Core asks each registered `IPullRequestHost` whether the address is its own (`Recognise(PushAddress)`). `PushAddress` is the
    scheme, the host (lower case, plain ASCII), the port and the path, with any user name and password dropped by `Saffron.Git`. The
    GitHub adapter accepts only a host of exactly `github.com`, compared ordinally; on that host, a scheme other than `https` or
    `ssh`, or any port, is `no_repository`.
  - The adapter reads the owner and repository from the path of `https://github.com/o/r(.git)`, `ssh://git@github.com/o/r(.git)` and
    `git@github.com:o/r(.git)`, with a trailing `/` and then `.git` dropped.
  - Owner: `^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})$`. Repository: `^[A-Za-z0-9._-]{1,100}$`, not `.` or `..`. Anything else, or extra
    path parts, is `no_repository`.
  - The PR switch's unavailable reasons (each needs a sentence, DQ-249):
    - `other_host`: "Pull requests for this host come in a later update";
    - `several_push_urls`;
    - `local_folder`;
    - `no_repository`;
    - `no_push_destination` (5b's reason, shown as for the push switch).
  - Each raw URL shape and each look-alike has a test of `PushUrls.Address` in `Saffron.Git.Tests`: `github.com.evil.example`,
    `githhub.com`, `xn--gthub-…`, `GITHUB.COM`, `github.com@evil.example`, a user name (dropped) and a port (kept); a fullwidth or
    percent-encoded host gives no address at all. The adapter's rules on `PushAddress` values (host, scheme, port including `443`,
    and each path refusal, a leading `/` among them) have tests in `Saffron.Hosts.GitHub.Tests`.
  - *As built (stream A1):*
    - `PushAddress(Scheme, Host, Port, Path)` is in Core. The scheme is lower case, and the scp form reads as `ssh`. The port is
      null when the URL names none. The path is as written, without the `/` that ends a URL's authority. The user name and
      password are dropped, and `ToString` leaves the path out.
    - The address is also null for a query, a fragment, a host that is not a plain name, an authority with more than one `@`,
      and a bad port.
    - `://` starts a scheme only after a scheme name, as git's `is_url` asks, so `tools/r://x` is a local path (a 5b fix).
- **AC-2. `git credential fill`** (ADR 0076 point 3). This is a new `IGitTool.FillCredentialAsync(place, request, quiet, ct)`. Its
  arguments are built only in `GitCommands`: `credential fill`. Standard input is `protocol=https`, `host=github.com`,
  `path=<owner>/<repo>.git`, then a blank line, and is then closed.
  - A `GitCall` flag `Credential` drops only the `credential.helper=` pair. Every `protocol.*.allow=never` pair and
    `GIT_NO_LAZY_FETCH=1` stay.
  - It passes `DISPLAY`, `WAYLAND_DISPLAY`, `DBUS_SESSION_BUS_ADDRESS` and `XDG_RUNTIME_DIR`, never `SSH_AUTH_SOCK`. With `quiet`,
    it passes none of the four, and sets `GCM_INTERACTIVE=never` (review of stream A1, Major 2: a keyring unlock over D-Bus draws a
    window, and libwayland finds `$XDG_RUNTIME_DIR/wayland-0` by itself).
  - Every fill sets `GIT_ASKPASS` empty, so the user's `core.askPass` or `SSH_ASKPASS` never answers in a helper's place (review of
    stream A1, Major 1). The push is unchanged.
  - It runs under `/usr/bin/setsid --wait`, with `GIT_TERMINAL_PROMPT=0`. The limit is 2 minutes (`GitOptions.CredentialTimeout`),
    or 20 seconds when quiet (`QuietCredentialTimeout`). Cancel and the limit kill the process group.
  - Before the fill, 5b's configuration scan runs (`ConfigReachesTree`). A helper, include or configuration file in the work tree
    refuses with `repository_unsupported`.
  - The reply is parsed straight into a `SecretText`. Only `password` is taken, and only when the reply's `host` is `github.com`
    (and its `protocol` `https`, if given). `username`, `password_expiry_utc` and `oauth_refresh_token` are dropped. The output's
    byte count is not logged for this verb.
  - Outcomes: `found` (the token), `none` (no helper, or "terminal prompts disabled"), `helper_failed`, `timed_out`, `cancelled`,
    `repository_unsupported`, `git_unavailable`.
  - Tests against a real temp repository, with a helper script that answers, one that prints nothing, one that sleeps, one that
    prints another host, and one inside the work tree. Also: every other call still carries `credential.helper=`, and the fill
    carries every protocol pair.
  - The strings `credential approve` and `credential reject` (and `approve`/`reject` as git verbs) appear nowhere in `src`. An
    architecture test holds this.
  - *As built (stream A1):*
    - A request whose host or path git could misread is refused before git runs, with an eighth outcome, `invalid_request`.
    - The reply's host is checked against the host asked for, not a fixed `github.com`. Core asks for `github.com`.
    - The reply is parsed from its bytes, and the runner zeroes its own buffers and the copy it hands back.
    - Log ids: 6019 is the fill's runner line, with no byte count. 6020 is its outcome, whether it was quiet, and milliseconds.
      6021 is a tip message that could not be read.
- **AC-3. Which token** (ADR 0076 point 3). Core's `HostTokens` gets a token for one action, in this order:
  1. the helper's;
  2. on `none`, `helper_failed`, a 401, a 403 that is not a rate limit, or a 404 when reading the repository: the saved token
     (`SecretKey("host-token", "github.com")`, `SecretPrompt.Allowed` for a press, `Never` when quiet);
  3. with none, or one GitHub also refuses: the panel asks for a paste (`TokenNeeded`, with `token_refused` if a saved one was
     refused).
  - The helper's token is dropped when the action ends: after opening, at the end of one checks wait, or after one round of merge
    checks. A test proves the engine keeps no reference to it after that.
  - The paste: one field, never echoed (`IsPassword`). Saffron checks its shape: 1 to 255 printable ASCII characters, no spaces.
    Then it checks the token with `GET /repos/{owner}/{repo}`. A 401 or 404 is not saved, and the dialog says why. Then it saves
    the token with label "Saffron: GitHub token".
  - Replace opens the same dialog. Remove deletes the keychain item, and deleting an item that isn't there is a success.
  - When the keychain cannot store (`UnavailableSecretStore`, or a locked keyring the user cancelled), the dialog says so and
    nothing is kept anywhere else.
- **AC-4. The GitHub client** (ADR 0076 point 4), in `Saffron.Hosts.GitHub`.
  - `services.AddHttpClient<GitHubClient>()` with `BaseAddress = https://api.github.com/`, `AllowAutoRedirect = false`, a 5 s
    `Timeout`, and the default HTTP logging removed (`RemoveAllLoggers()`). No `new HttpClient()` anywhere.
  - Headers: `Accept: application/vnd.github+json`, `X-GitHub-Api-Version` pinned in one constant (2022-11-28, unless the developer
    confirms a newer version covers every endpoint used), and `User-Agent: Saffron`. `Authorization: Bearer <token>` is set on
    each request message, never on `DefaultRequestHeaders`.
  - Every request's address is built from checked parts only: the owner and repository (AC-1), a number (a positive int), a commit
    id (40 or 64 hex characters), and a branch that passed 5b's `IsPushName`, URL-encoded in the `head` query. A test asserts that
    every request the client makes goes to `api.github.com` over https.
  - Each response body is read to at most 1 MiB; more is `response_too_large`. JSON goes through a source-generated
    `JsonSerializerContext`. Unknown fields are ignored, and missing required ones are `unexpected_response`.
  - Retries: one retry for a GET on a 5xx or a connection reset. None for the POST.
  - Status codes map to the codes in AC-8. A 3xx is `repository_moved` (301) or `unexpected_response`. A 403 or 429 with
    `x-ratelimit-remaining: 0` or `retry-after` is `rate_limited`, with the reset time.
  - Tests use a fake `HttpMessageHandler` that records each request and answers from fixtures. No unit test reaches GitHub.
- **AC-5. The title and body** (owner, "Shown, editable"; ADR 0076 point 6).
  - The draft: the title is the commit message's first line. The body is the rest, trimmed, then, when the publish step names
    `body_from`, a blank line and that value's text: a string as it is, anything else as compact JSON.
  - The message is the one in the panel's box when committing. Otherwise it is the thread's last `commit_made` message, or else
    the branch tip's (`log -1 --format=%B`, a new read in `GitCommands`).
    - *As built (stream A1):* `IGitTool.ReadTipMessageAsync(place)` reads `refs/heads/<branch>` when the place names its branch, and
      `HEAD` otherwise. It adds `--no-show-signature` (which would run the user's signing program), `--no-notes`, `--no-mailmap`
      and `--encoding=UTF-8`. It removes the trailing line ends, and gives null when the message cannot be read.
  - Control and format characters other than `\n` and `\t` are removed before the draft is shown. Edited text that holds any is
    refused (`hidden_characters`).
  - Limits: the title is 1 to 256 characters, and the body at most 64 KiB (`title_empty`, `title_too_long`, `body_too_long`).
  - What is sent is exactly the editor's text. A test types into the editor and checks the POST's body field by field.
  - The draft is not stored. Closing the panel drops edits, as for the commit message.
- **AC-6. The draft switch** (owner, "Ready, draft switch"). "Open as a draft" sits beside the PR switch. It is off the first time
  in a project, then remembered in `commit.draft.<projectId>`. It sends `draft: true|false`.
- **AC-7. The PR switch and the order** (ADR 0076 point 5).
  - The switch is off the first time in a project, then remembered in `commit.pull_request.<projectId>`. It is shown only when
    AC-1 finds a repository; otherwise its reason is shown in its place.
  - Turning it on turns push on. Turning push off turns it off.
  - The primary button:
    - "Commit, push and open PR" (WsDone) with something to commit;
    - "Push and open PR" with commits to push;
    - "Open a pull request" when everything is pushed and the thread has no pull request.
  - Commit without review never pushes, so it never opens a pull request. This is enforced in Core as decision (a) is.
  - Each part stands. A failed opening after a commit and push leaves both made, and the panel offers "Open a pull request".
- **AC-8. Opening** (ADR 0076 points 2 and 4). `IPullRequestHost.OpenAsync`, after the push (or with the branch already pushed):
  1. Re-read the destination. The branch must be at the pushed commit, with nothing to push, or the result is `not_pushed`.
  2. `GET /repos/{o}/{r}` for `default_branch`.
  3. `GET /repos/{o}/{r}/pulls?head={o}:{branch}&state=open`. One found is `already_open`: it is recorded as the thread's, and
     not opened again.
  4. `POST /repos/{o}/{r}/pulls` with `title`, `body`, `head`, `base`, `draft`. On a timeout, step 3 runs once more before
     `timed_out` is reported.
  - Refusal codes (each needs a sentence, DQ-252):
    - `not_pushed`, `no_token`, `token_refused` (401), `no_access` (403 or 404);
    - `repository_moved` (301), `base_is_head` (the branch is the default branch);
    - `no_commits_between` and `drafts_unavailable` (each a 422 GitHub names), `invalid` (another 422);
    - `rate_limited`, `unreachable`, `timed_out`, `response_too_large`, `unexpected_response`;
    - `thread_working`, `cancelled`, `failed`.
  - A thread holds at most one pull request. Once it has one, the panel shows it, and a later push updates it on GitHub with no
    second opening.
  - The event `pull_request_opened` holds `{number, draft, head_commit, already_open}`. It is written in one flushed write, with
    the `thread_pull_request` row. It gives a transcript row and an event-log line (DQ-255).
- **AC-9. The `publish` step** (ADR 0076 point 8).
  - At a step with `pull_request:`, the PR switch and the push switch start on, whatever the project's remembered values. They
    are not saved as the project's values unless the user changes them.
  - `PublishOutput.Types` gains `opened` (boolean), `pull_request.number` (number) and `pull_request.url` (text). The output is
    `{committed, commit, pushed, remote, branch, opened, pull_request}`.
  - The step completes when the pull request is open (or found already open), never waiting for checks. A failed opening leaves
    the stop, with its sentence.
  - `body_from` is read from the earlier step's `step_finished` at the stop.
  - The saffron-workflows skill's `format.md` documents `pull_request:` as running. Its example and `SaffronSkillTests` follow.
- **AC-10. Waiting for checks** (ADR 0063 point 8; ADR 0076 point 11).
  - The wait starts when a pull request is opened or found, and again on "Wait again". It reads
    `GET /repos/{o}/{r}/commits/{sha}/check-runs?per_page=100` (at most 3 pages) and `GET /repos/{o}/{r}/commits/{sha}/status`,
    every 30 seconds, for at most 60 minutes.
  - The line (DQ-256):
    - running (n of m);
    - passed;
    - failed, naming at most 5 failed checks, each drawn through `Visible` and cut to 80 characters;
    - no checks reported, once none appear after the first 5 minutes;
    - stopped waiting after 60 minutes, with "Wait again";
    - couldn't check, with its reason.
  - A check counts as failed when its conclusion is `failure`, `timed_out`, `cancelled`, `action_required` or `startup_failure`,
    or a status is `failure` or `error`. It counts as passed when it is `success`, `neutral` or `skipped`. Anything else is
    running: a conclusion such as `stale`, a run not yet `completed`, and a status of `pending` or any state GitHub adds later.
  - The wait never changes the thread's state. It reads the token once per wait (AC-3). On `rate_limited`, the next read waits
    until the reset, within the 60 minutes.
  - `checks_wait_until` is stored. At start, a wait that has time left resumes.
  - The event `checks_finished` holds `{conclusion: passed|failed|none|stopped_waiting, total, passed, failed, running, waited_ms}`.
    Check names are never in an event, the store or a log; a test holds this.
  - The intervals come from an injected `TimeProvider`. Tests advance a fake clock and wait on the engine's own signals, never on
    time (ADR 0056).
- **AC-11. The merge watch** (owner, "Every 10 min while open"; ADR 0076 point 12).
  - The "Remove the worktree once merged" switch is offered for a New worktree thread only. It is off for every thread and not
    remembered. It can be turned on before opening or at any time the pull request is open.
  - Watched threads are checked with `GET /repos/{o}/{r}/pulls/{n}` every 10 minutes while Saffron runs, until `watch_until`
    (opened + 14 days). Each is also checked once, one at a time, soon after start, and whenever the user opens the thread.
  - Timer checks are quiet (AC-2, AC-3). One round of checks gets one token, shared by every watched thread whose repository it
    serves.
  - `merged: true` leads to AC-12. `state: closed` without a merge, or reaching `watch_until`, ends the watch with
    `worktree_kept` (`closed_unmerged`, `watch_expired`), keeping everything.
  - Turning the switch off stops the watch. Deleting the thread deletes its row and stops it.
  - The line (DQ-257): "Watching for the merge", "Merged: the worktree was removed", one sentence per kept reason, and "Saffron
    couldn't check the pull request".
- **AC-12. Removing after the merge** (owner, "Delete if unchanged"; ADR 0076 point 13).
  - Saffron takes the commit-folder hold and the push gate, and does nothing while a turn runs; it tries again at the next check.
  - It reads the branch tip (`BranchTipAsync`). It must equal `thread_pull_request.pushed_commit`, the commit Saffron last pushed
    for the thread. Otherwise the result is `branch_moved`.
  - It reads the status of the work tree, with untracked files counted and ignored ones not. Anything listed is
    `work_tree_changed`.
  - `HEAD` must be on that branch or hold nothing the branch lacks. Otherwise the result is `head_elsewhere` (feature 0057, AC-3).
  - Then it calls `IGitTool.RemoveAsync(worktree, deleteBranch: true, ...)` with `BranchTip` set to that commit, so the deletion
    code's own moved-branch check applies too. A failure is `removal_failed`, and the watch ends.
  - It never runs a push, a `push --delete` or any call on the remote. A test asserts the remote's branch is still there.
  - The event `worktree_removed_after_merge` holds `{branch_deleted}`. Otherwise `worktree_kept` holds `{reason}`.
  - The workspace is marked removed. The composer refuses a send with `worktree_removed` (a sentence, DQ-257). The Changes panel
    still shows the thread's snapshots. A later thread delete with Remove or Keep finds nothing to remove and succeeds.
  - Tests use a real repository and worktree, with a bare remote, for each guard. The merge is told by the fake host.
- **AC-13. The store.** Migration `0015_pull_requests.sql` adds `thread_pull_request`:
  - `thread_id`, the primary key and a foreign key to `thread`, `ON DELETE CASCADE`;
  - `host`, `repository`, `number`, `url`, `head_commit`, `pushed_commit`, `opened_at`, `draft`;
  - `remove_when_merged`, `checks_until`, `watch_until`;
  - `state` (`open`, `merged`, `closed`, `removed`, `kept`).

  It holds no token, title or body. The pre-migration copy is the rollback. Tests cover the migration, the cascade and every
  column read back.
- **AC-14. Opening the link** (ADR 0076 point 9). The engine builds `https://github.com/{owner}/{repo}/pull/{n}` itself, and does
  not use `html_url`. A new Core interface, `ILinkOpener`, is implemented in `Saffron.Platform.Linux` with GTK4's URI launcher. It
  is called only from the user's click, through the engine, which checks the `https://github.com/` prefix again first. The UI
  never starts a process.
- **AC-15. Logging.** Log codes, the host, the pull request's number, counts and milliseconds only. Never an address beyond its
  host, a repository or branch name, a title, a body, a token, a check name or a response body. Event ids: Core 1271 to 1291,
  `Saffron.Git` 6019 to 6024, `Saffron.Hosts.GitHub` 8000 to 8019. A test runs a full open, wait and merge against the fake
  handler, and searches the log for each of those values.
- **AC-16. Placement.**
  - `Saffron.Hosts.GitHub` references `Saffron.Core` only, and Core does not reference it (`ReferenceGraphTests`).
  - A new `HostPlacementTests` finds `api.github.com`, `application/vnd.github`, `X-GitHub-Api-Version` and the JSON field names
    `default_branch`, `check_runs` and `merged` only in `src/Saffron.Hosts.GitHub`.
  - `GitArgumentsTests` gains `credential`.
  - `LogEventIdTests` requires `Saffron.Hosts.GitHub`, and its reader test finds 8000.
- **AC-17. The GitHub Actions warning** (ADR 0076 point 16). When the commit or the commits to push touch `.github/workflows/` or
  `.github/actions/`, the panel shows one warning line beside the hooks line (DQ-258). It stays in view, as every warning does
  (decision (b)). The commits to push are compared from the remote's copy of the branch, and from what Saffron itself last
  pushed there or else the thread's start, as a command can move that copy (feature 0057). What only the second finds is there already by the repository's record, as after a
  pull: it is said as a fact, not as the warning. With no record of the branch, commits from before the thread are looked at too.
- **AC-18. Agents never.** `GitGuard` is unchanged. A test proves an agent's `gh pr create`, `git credential fill` and
  `curl api.github.com` are refused under every allowance. The token never reaches a step's message, the preamble, a command's
  environment or the provider; a test with a canary token searches all four.
- **AC-19. Geometry.** New regression-guard frames, as 5b's were (not designer frames), each at 1440×900 and the minimum
  (960×640), on their own fixtures:
  - WsDonePullRequest: the editor, the draft switch and the Actions warning;
  - WsDonePullRequestOpen: the link, the checks line and the merge line;
  - WsDonePullRequestToken: the token dialog.

  The `above` and `below` relations check that every warning line, the checks line and the merge line stay wholly in view, while
  the file list, message and body give way. The PR switch rows match WsDone within 1 px where the frame draws them.

## Tests

Write each test first, see it fail, then build.

- **Saffron.Git:** the fill's environment per call (with the walls kept), the request on stdin, reply parsing, the host check, the
  limit and cancel, the tree-reach refusal, no `approve` or `reject`. The `Address` on `PushDestination` for each URL shape,
  `insteadOf` included. All of these run against real temp repositories and helper scripts.
- **Saffron.Hosts.GitHub:** URL and name parsing, look-alikes, each endpoint's request (method, path, query, headers, body), each
  status mapping, the redirect refusal, the size cap, the retry rule (one GET retry, no POST retry), and JSON with missing and extra
  fields. Use a recording fake handler.
- **Engine, against a fake `IPullRequestHost`, a real SQLite file and a `FakeTimeProvider`:**
  - the token order and its dropping;
  - opening, `already_open` and the timeout look-again;
  - each refusal leaving the stop;
  - the publish output;
  - the checks wait: advance 30 s at a time, cut off at 60 min, Wait again, resuming after a restart, rate-limit waiting;
  - the merge watch: 10 min, 14 days, on open, at start, quiet;
  - removal and each kept reason;
  - events, the migration, and the cascade on delete.

  Wait on the engine's own signals, never on time.
- **UI:** the switches and their remembered state, the buttons' text, the editor sending exactly its text, the hidden-character
  refusal, the token dialog (never echoing, Replace, Remove), the lines, the link click calling the engine. Also the geometry of
  AC-19.
- **Architecture:** placement, git arguments, log event ids, the reference graph.
- **Live, by hand** (`scripts/fidelity/check-live.sh`, a new S5c launch): the owner opens a pull request on a throwaway GitHub
  repository with a helper token, then with a pasted one, watches its checks, merges it, and sees the worktree go.

## Streams

Each stream goes through `create-feature`: the developer works test first, then the reviewer, then infosec (for A and B).

| Stream | Scope | Depends on |
|---|---|---|
| **A1, Git** | `FillCredentialAsync`, the `Credential` and `quiet` environment, `PushDestination.Address`, the commit-message read, `GitArgumentsTests` | — |
| **A2, the GitHub adapter** | `Saffron.Hosts.GitHub`: the typed client, the repository parse, each endpoint, status mapping, `HostPlacementTests`, the log range 8000 to 8019 | the `IPullRequestHost` contract (written first, in B's first commit or A2's) |
| **B, Engine** | `IPullRequestHost` and `ILinkOpener` in Core, `HostTokens`, opening, the publish output, the checks wait, the merge watch, removal, migration 0015, events, settings, logs 1271 to 1291; the Contracts types the panel reads | A1; A2 for its fake's shape |
| **C, UI and platform** | The panel's switches, editor, dialog, lines, buttons and Actions warning; `ILinkOpener` in `Saffron.Platform.Linux`; the composition in the heads; the guard frames | B's contracts |

A1 and A2 run side by side. C can start on B's contracts with a fake engine, as 5b's stream C did.

*As built (stream B, after its review; accepted on record, ADR 0076 point 18):* "remove once merged" before the opening, and
"couldn't check", are held in memory only (a restart loses them); the merge check on opening a thread is quiet;
`thread_pull_request.already_open` and the payload's `host` were added, and the state `merged` was dropped; at a step asking for a
pull request the push switch is on too, unsaved, and a step whose PR switch the user turned off stays held after the push until
"Finish without publishing"; a quiet checks wait with no token tries again each interval, and every 10 minutes after its second miss in a row; AC-17 also reads the commits waiting to
be pushed; several push URLs on one host give `several_push_urls`; a deletion that begins between a removal's last look and `git worktree remove`
is accepted (nothing is lost); the merge watch's round-level catch and the stop's tolerance are untested on purpose.

*As built (stream C, after its review; accepted on record):*
- `src/Saffron.App` (Windows and macOS) is not wired: its lockfiles restore only on Windows and macOS, so its head has no pull
  request service and draws the PR switch off with "comes in a later update" (issue #50). The Linux head composes the GitHub host
  and `Gtk4LinkOpener`, which opens only `https://github.com/<owner>/<repo>/pull/<n>` with no query or fragment.
- The WsDone fixture carries pull request facts (GitHub, the PR switch off, removal offered), so WsDone's second and third switches
  are working switches; its footer still reads "Commit and push". `WsDonePullRequest` turns the PR switch on.
- The title and body editor (the owner's "Shown, editable") is not in WsDone's frame. It sits between "Open a pull request" and
  "Remove the worktree once merged". Its draft comes from the message in the commit box, follows it when the box loses the keyboard
  or the editor takes it (changed after infosec's review, below), and stops once the user edits the title or body. With the box empty, no draft is asked for, and the hint says it waits for a message.
- "Open as a draft" sits under the editor, not beside the PR switch (DQ-251 asks where the designer wants it).
- For the owner: at the minimum window, 960 by 640, the fullest panel (`WsDonePullRequestFullMinimum`: nine files, five warnings,
  the link, five failed checks and an ended merge watch) leaves the scrolling body 49 px high. Every warning and line stays
  wholly in view, as decision (b) keeps them.

*As built (after infosec's review, 2026-12-22; BLOCK on H-1, M-1 and M-2, fixed; decided on record, ADR 0076 point 18):*
- **M-1.** The removal after a merge is `IGitTool.RemoveCleanAsync`: `git worktree remove` without `--force`, so git itself refuses a
  worktree with changes, untracked files or a submodule, and ignored files go. A configuration Saffron refuses, a rewritten link, an
  unreachable repository or a worktree whose admin folder has `modules/` is refused before git runs. Nothing is ever deleted
  directly; every refusal puts the lock back and is `worktree_kept` `removal_failed`. Thread deletion's forced removal is unchanged.
  New: `GitCommands.RemoveIfClean` and `GitCommands.Lock`, log 6023, the test seam `EngineSignals.BeforeMergeRemovalGit`.
- **L-3.** A merged pull request whose head is not the commit Saffron last pushed is kept as `branch_moved`.
- **M-2.** A `body_from` value loses trailing white space on each line and runs of blank lines (one is kept), and adds at most 8 KiB
  (UTF-8, never splitting a character), cut with the line "(cut at 8 KiB)". `PullRequestText.BodyFromLines` gives the hint its
  "+ 42 lines from developer.pr_draft" (provisional, DQ-250).
- **H-1.** `PullRequestFacts.Repository` (`owner/name`) names the repository in the PR switch's caption: "In owner/repo on github.com:
  you check the title and body first" (provisional, DQ-249). The privacy inventory's 5c rows are marked built, with evidence.
- **L-1.** A quiet action (a merge round, a resumed checks wait, the check on opening a thread) takes the saved token first, and with
  one never asks the credential helper, even if GitHub refuses it.
- **L-2.** A 403 or 429 whose message names a secondary rate limit is `rate_limited`, waiting at least 60 seconds.
- **L-4.** The AC-18 canary test runs an agent turn in the thread while a checks wait holds the helper's token, and searches the log
  folder. The fake provider records no environment: `TurnRequest` carries none, so Core has no way to hand the CLI a token.
- **Nits.** `PushUrls` refuses a host that is not ASCII before lower-casing it (a Kelvin sign became `k`). `PullRequestText`'s
  description is tested to give lengths only. Conditional requests (ETag) for the checks reads are not built: the reads page
  through check runs and statuses, so a cache would need per-page tags held per thread; left for a later change.
- **Review of stream C (UI).** A keystroke in the commit message box no longer asks for a new draft (it turned the primary button
  off and on as the user typed). The title and body are drafted again when the box loses the keyboard or the editor takes it. No
  timer. A title or body the user typed is still never replaced. What is sent is always the editor's text as shown.

## Designer questions

These go in the designer's note as DQ-249 to DQ-259 (2026-12-22). Until they are answered, every sentence is provisional.
- DQ-249: the PR switch's caption, which replaces WsDone's "Title and body come from the plan and the reviewer's summary". Its
  unavailable reasons, among them the other-host sentence, "Pull requests for this host come in a later update".
- DQ-250: the title and body editor: labels, the hint ("Drafted from the commit message", "and from developer.pr_draft"), the
  limits, and the hidden-character refusal.
- DQ-251: the "Open as a draft" switch and its caption, and where it sits: as built it is under the title and body editor, not beside
  the PR switch. Should it sit with the other switches instead?
- DQ-252: the buttons ("Commit, push and open PR", "Push and open PR", "Open a pull request"), "Opening the pull request…",
  Cancel, and one refusal sentence per code in AC-8.
- DQ-253: the token dialog: its title, the body naming the four permissions and suggesting an expiry, the field, Save, Cancel and
  each error. Also the line for a saved token, with Replace and Remove.
- DQ-254: "A pull request is already open: #N".
- DQ-255: the link ("#12 on GitHub") and the transcript row ("Opened pull request #12").
- DQ-256: the checks line in each state, the failed checks' names, "Wait again", and "couldn't check".
- DQ-257: "Remove the worktree once merged": its caption (WsDone's "The thread and its history stay") and its My checkout reason.
  Also the merge-watch line in each state, each kept reason, and the composer's sentence after removal.
- DQ-258: the GitHub Actions warning line.
- DQ-259: the Stages Publish labels with a pull request ("committed, pushed and opened #12", "opened #12").

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | The title, body, branch and repository owner (often the user's GitHub login) go to GitHub; the user's token identifies their account; the watch's requests show GitHub when Saffron runs; a pasted token is kept in the keychain |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | Whoever can read the repository on GitHub sees the pull request's text; an @mention in the body notifies the person named |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | Yes | The worktree can now be removed when the pull request merges, before the thread is deleted; a pull request on GitHub can be closed and edited but not deleted by its author |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | Yes | Saffron's own HTTPS calls to GitHub's API (api.github.com), on the user's press and, for a watched pull request, every 10 minutes for up to 14 days |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived; check results are about the code |

**Result:** PIA: [docs/privacy/0005-pull-requests-on-github.md](../privacy/0005-pull-requests-on-github.md)

## Risk

**R-088** (new; for the owner once infosec has reviewed this feature). Saffron holds a GitHub token, from the user's credential
helper or pasted into the keychain, and calls GitHub's API with it. The push URL that chooses the repository is the user's
configuration. An agent cannot write the main repository's `.git/config` (R-054), and the fill refuses configuration that reaches
into the work tree. The token goes only to the fixed `api.github.com` address, with redirects off. The full entry is in
[the risk register](../risk-register.md).
