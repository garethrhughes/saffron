# 0076. Slice 5c: pull requests, checks, and removing the worktree once merged

**Status:** Accepted. The owner (Gareth Hughes) answered 5c's four questions on 2026-12-22:
- "Shown, editable", for the pull request's title and body (point 6);
- "Ready, draft switch", for draft or ready for review (point 7);
- "Every 10 min while open", for learning when the pull request is merged (point 12);
- "Delete if unchanged", for the thread's local branch once merged (point 13).

Points 2 and 3 build on the owner's earlier answers in [ADR 0063](0063-slice-5-in-four-parts.md) (points 4 and 5), and point 11 on
its point 8, which is accepted on record. The rest is accepted on record ([0042](0042-what-comes-to-the-owner.md)).
**Built** 2026-12-22 ([feature 0036](../features/0036-slice-5c-pull-requests-and-checks.md); merge 646db94d, infosec fixes 4cd135e4 and
dd158a85). Infosec: BLOCK, fixed, then APPROVED WITH EXCEPTION. The owner, 2026-12-22: R-088 accepted ("Accept"), PIA 0005 confirmed,
and point 12's quiet background checks kept ("Keep": no desktop session, the saved token first, otherwise "couldn't check").
**Amends:**
- [0063](0063-slice-5-in-four-parts.md) point 5: the pasted token's permissions gain Commit statuses read and Metadata read (GitHub
  requires Metadata on every fine-grained token). A helper's token is held for one action, not read for each call.
- [0075](0075-slice-5b-publish-and-push.md) point 1: a `publish` step's `pull_request:` now opens a pull request, and the step's
  output gains `opened` and `pull_request`.
- [0010](0010-workflow-format-v1.md): `publish` runs in full. Only `call` is still refused.

**Builds on:** [0012](0012-git-snapshots-and-publish.md) (nothing is opened without the user approving it),
[0007](0007-secrets-keychain-store.md) (the keychain, no fallback), [0075](0075-slice-5b-publish-and-push.md) (the push, its
destination and its effective host), [0056](0056-tests-wait-on-definite-signals.md) (tests wait on signals, never on time).

## Context

5b pushes the thread's branch. The pull request is still opened by hand in a browser, and nobody in Saffron knows when its checks
finish or when it merges. The Commit panel draws "Open a pull request" and "Remove the worktree once merged" off, saying they
come later (DQ-216). A `publish` step with `pull_request:` loads and runs, but opens nothing.

Opening a pull request is the first time Saffron itself talks to a web service on the user's behalf, with a token. Until now
every network call was git's (the push, the skill clone) or the provider's. Saffron has no HTTP client of its own.

## Decision

1. **GitHub.com only, behind a host interface.**
   - The host is read from the effective push URL (5b's `remote get-url --push`, after `pushurl`, `insteadOf` and `pushInsteadOf`).
     Pull requests are offered only when there is exactly one push URL and its host is exactly `github.com`.
   - Any other host (GitHub Enterprise, `ssh.github.com`, GitLab, Bitbucket and so on) shows "Pull requests for this host come in a
     later update", and the switch stays off. So do several push URLs and a folder on this computer, each with its own sentence.
   - Core gains a host interface, `IPullRequestHost`. GitHub is its first adapter. Another host is a new adapter and no engine
     change (ADR 0063 point 4).
2. **Which repository, and into which branch.**
   - The owner and repository come from the effective push URL, in https, `ssh://` or scp form (`git@github.com:owner/repo.git`).
     A trailing `.git` and `/` are dropped. Each part must match a strict name pattern, or pull requests are unavailable.
   - `Saffron.Git` hands Core the one push URL's host and path, in memory only. The GitHub adapter reads the owner and repository
     from that path. The URL is still never stored or logged; the owner and repository are kept in the thread's record (point 14).
   - The pull request is opened in that repository, from the pushed branch into the repository's default branch, as GitHub's API
     reports it. Forks to an upstream come later.
   - Before opening, Saffron asks GitHub for an open pull request with that head (`head=owner:branch`). If one is there, the panel
     shows "A pull request is already open: #N". Saffron takes that pull request as the thread's own, for checks and the merge
     watch, and opens no second one.
   - *As built (stream A1, accepted on record):*
     - `PushDestination.Address` carries the URL's scheme and port as well as its host and path, so the adapter can refuse a
       non-default port. Any user name and password are dropped.
     - The address is null for several push URLs, a local folder, a remote helper's URL (`ext::` among them), a query or a
       fragment, a host that is not a plain name, and an authority with more than one `@`.
     - Following git's `is_url`, `://` starts a scheme only after a scheme name. So `tools/r://x` is a local path, and the push's
       in-tree folder check covers it. This fixes a 5b bug; git 2.53 itself also refuses that URL.
3. **The token: git's credentials first, then one you paste in** (ADR 0063 point 5).
   - Saffron asks git first: `git credential fill` with `protocol=https`, `host=github.com` and the repository's path, run through
     `Saffron.Git`, the only place git arguments appear. Git passes the path to a helper only when the user's `useHttpPath` asks for
     it.
   - This is the one call besides the push that keeps the user's `credential.helper`. It differs from the push's `Network` flag:
     the helper is needed, the network is not.
     - It drops only Saffron's empty `credential.helper` pair. Every `protocol.*.allow=never` pair and `GIT_NO_LAZY_FETCH` stay,
       so git itself transfers nothing. The helper is the user's own program and may reach the network itself (for example to
       refresh a sign-in).
     - It passes `DISPLAY`, `WAYLAND_DISPLAY`, `DBUS_SESSION_BUS_ADDRESS` and `XDG_RUNTIME_DIR`, so a helper can reach the user's
       keyring or show its own window. It never passes `SSH_AUTH_SOCK`.
     - It sets `GIT_ASKPASS` empty. Without this, when no helper has a credential git runs the user's `core.askPass` (or
       `SSH_ASKPASS`) before it gives up, and that program's answer would be taken as the token (review of stream A1, Major 1).
       The push is unchanged.
     - A quiet fill (point 12) passes none of those four variables and sets `GCM_INTERACTIVE=never` (review of stream A1,
       Major 2, decided on record). A Secret Service helper asks the keyring over D-Bus to unlock, and the system prompter draws
       a window. libwayland finds `$XDG_RUNTIME_DIR/wayland-0` by itself. So a helper that needs the user's session has no token
       for a quiet fill.
     - It runs under 5b's `/usr/bin/setsid --wait`, with `GIT_TERMINAL_PROMPT=0` and no controlling terminal. Its standard input
       carries the request and is then closed.
     - It has a 2-minute limit when the user pressed something, and can be cancelled. Cancelling or the limit kills git's process
       group.
     - It is run in the repository, so it asks the same helper the push uses. The 5b scan runs first, and a helper, include or
       configuration file inside the work tree refuses it (as ADR 0075's amendment point 8).
     - Saffron reads only `password` from git's reply, and only when the reply's host is `github.com`.
     - *As built (stream A1, accepted on record):*
       - The reply's host is checked against the host Saffron asked for (Core asks for `github.com`), with its protocol `https`
         if given.
       - A request whose host or path git could misread (a line break, `..`, an empty part) is refused before git runs, with a
         code of its own, `invalid_request`.
       - The reply is read from its bytes. The runner keeps the fill's output in one fixed array.
         - It zeroes that array when the run takes the output (when git exits, or is killed on the limit) or lets it go (on
           cancel), and keeps nothing read after that.
         - It zeroes its read buffer when the read ends.
         - The one copy it hands back is zeroed once parsed.
         - The password then lives in a .NET string, which cannot be zeroed, until it is collected.
   - Saffron never runs `git credential approve` or `reject`. It never stores or erases the user's credentials.
   - A helper's token is held in memory for one action and then dropped: opening one pull request, one checks wait, or one round of
     merge checks.
   - If git has none, or GitHub answers 401, Saffron uses a token the user pasted, when one is saved. With none, or one GitHub
     refuses too, the user is asked to paste a token.
     - The dialog asks for a fine-grained personal access token for the chosen repositories, with Pull requests read and write,
       Checks read, Commit statuses read and Metadata read.
     - The token is kept only in the keychain through `ISecretStore` (`kind=host-token`, `id=github.com`), with no fallback
       (ADR 0007). It is checked against the repository at hand before it is saved.
     - It is never shown back. The same place offers Replace and Remove.
   - A 403 that is not a rate limit, or a 404 when Saffron reads the repository, also moves on from a helper's token to a saved one.
     GitHub answers 404 for a private repository the token cannot see.
   - A token is never logged, written to a file, put on a command line, written to an event or the store, or given to an agent or
     a command.
4. **Saffron.Hosts.GitHub, one HTTP client.**
   - A new project, `src/Saffron.Hosts.GitHub`, references `Saffron.Core` only. It is the only place GitHub's API addresses,
     headers and JSON shapes appear. A placement test holds this, as `GitArgumentsTests` and `SandboxPlacementTests` do.
   - One typed client through `IHttpClientFactory` (the dotnet overlay). It is Saffron's first HTTP client.
   - The base address is fixed at `https://api.github.com`. Every path is built from checked parts: owner, repository, a pull
     request number and a commit id. The token is sent only with a request to that address, in that request's own header, never
     in the client's defaults.
   - Automatic redirects are off. A 301 (GitHub's answer for a renamed repository) says the repository moved and asks the user to
     update their remote.
   - A 5-second timeout for every call (AGENTS.md's override). Each response is read to at most 1 MiB.
   - JSON is source-generated (AOT). Every request carries `Accept: application/vnd.github+json`, a pinned
     `X-GitHub-Api-Version`, and a `User-Agent` of `Saffron`, with no user details.
   - The HTTP client's own request logging is removed, because it would log URLs with the owner and repository in them.
   - Certificate checks are never turned off. The user's system proxy settings apply, as for any program.
   - Retries: one retry for a GET after a 5xx or a connection reset, and nothing more. The POST that opens a pull request is never
     retried. If that POST times out, Saffron asks once for an open pull request with that head before saying it failed.
   - This departs from the overlay's Polly policies. The one retry is written by hand, with no circuit breaker: Saffron makes a
     few calls a minute at most.
5. **Order: the branch is pushed first.**
   - Opening needs the branch pushed to its destination. The PR switch can be on only while the push switch is on. Turning it on
     turns push on.
   - With the PR switch on, the primary button reads "Commit, push and open PR" (WsDone's text). With nothing to commit but
     commits to push, it reads "Push and open PR". With everything pushed and no pull request yet, it reads "Open a pull request".
   - Commit without review never pushes ([0075](0075-slice-5b-publish-and-push.md) decision (a)), so it never opens a pull request
     either.
   - Each part stands once done. A commit and a push stay made when the opening fails, and the panel then offers "Open a pull
     request".
   - The PR switch is off the first time in a project, then remembered per project in Saffron's settings
     (`commit.pull_request.<projectId>`), as the push switch is.
6. **The title and body are shown, and can be edited (owner, "Shown, editable").**
   - The title is drafted from the commit message's first line, and the body from the rest. Where a `publish` step names
     `body_from`, that step output's text is added under the commit body.
   - With nothing to commit, the message is the thread's last commit, or else the branch tip's, read locally.
   - Both are shown in the Commit panel and can be edited before anything is sent. Nothing is sent that the user has not seen.
   - Control and format characters (other than line breaks and tabs) are removed from the draft before it is shown. If edited
     text holds any, Saffron refuses to open and says so. A bidirectional mark could otherwise hide text in plain sight.
   - The title must not be empty. It may be at most 256 characters, and the body at most 64 KiB.
7. **Ready for review, with a draft switch (owner, "Ready, draft switch").** The pull request opens ready for review. An "Open as
   a draft" switch sits beside the PR switch. It is off the first time in a project and then remembered per project
   (`commit.draft.<projectId>`).
8. **The `publish` block opens the pull request.**
   - At a step with `pull_request:`, the PR switch starts on, and the push switch with it. The user can still turn either off.
   - The step's output gains `opened` (boolean) and `pull_request` (`number`, `url`; null when none). A pull request that was
     already open is returned, with `opened: false`.
   - The step completes once the pull request is open, without waiting for checks. A failed opening leaves the stop in place, with
     its sentence.
   - The `body_from` text goes under the commit body, as the user sees it in the panel.
9. **The link Saffron opens is its own.** Saffron builds the pull request's address itself, as
   `https://github.com/<owner>/<repo>/pull/<number>`, and does not use the address in GitHub's reply. It opens it in a browser only
   when the user clicks it, through the platform's launcher, and only for an `https://github.com/` address.
10. **What goes to the host, and what comes back.** Saffron sends the owner, repository, branch, title, body, draft flag and head
    commit. It reads back the pull request's number, state and whether it merged, its head commit, and each check's name, status
    and conclusion. Check names are shown in the panel only, never stored or logged.
11. **Waiting for checks: every 30 seconds, for at most 60 minutes** (ADR 0063 point 8).
    - Once the pull request is open, Saffron reads both the check runs and the combined commit status for the head commit. It
      reads at most 300 check runs, in pages of 100, plus the combined status.
    - The thread shows one line: running (n of m), passed, failed (naming at most 5 failed checks), "No checks reported", or
      "Stopped waiting after 60 minutes". The last has a "Wait again" button, which starts a new 60 minutes.
    - The wait never changes the thread's state.
    - On a rate limit, the next read waits until the reset time GitHub names, within the 60 minutes.
    - The wait's end time is stored, so after a restart Saffron resumes a wait that has time left.
    - Events: `pull_request_opened` (number, draft, head commit, and whether it was already open) and `checks_finished` (the
      conclusion and the counts). No title, body, address or check name is in either.
    - Desktop notifications are 5d's.
12. **The merge watch: every 10 minutes while Saffron runs (owner, "Every 10 min while open").**
    - Only a thread whose "Remove the worktree once merged" switch is on is watched. The switch is offered only to a New
      worktree thread; a My checkout thread has no worktree to remove.
    - The switch is off for every thread, and is not remembered: removing is the one step here that deletes something.
    - Saffron asks GitHub every 10 minutes while it runs, for up to 14 days after the pull request opened. It also asks when the
      user opens the thread, and once for each watched thread soon after Saffron starts.
    - The watch runs in the engine, not the UI.
    - A watch check the user did not start is quiet. It passes none of `DISPLAY`, `WAYLAND_DISPLAY`, `DBUS_SESSION_BUS_ADDRESS` or
      `XDG_RUNTIME_DIR` to git, and sets `GCM_INTERACTIVE=never` (point 3). A helper can then neither draw a window nor ask the
      keyring to unlock. It reads a saved token without letting the keychain prompt.
    - If a quiet check gets no helper token, it falls back to the saved token without a word. With none to hand, it tries again
      next time, and the thread's line says Saffron couldn't check.
    - A pull request closed without merging stops the watch and keeps everything (`closed_unmerged`). So does reaching 14 days
      (`watch_expired`).
13. **On merge, the worktree and branch go only if unchanged (owner, "Delete if unchanged").**
    - Saffron removes the worktree folder and the local branch only if both are true:
      - the branch tip is the commit Saffron last pushed for the thread;
      - the work tree is clean, with no uncommitted changes and no untracked files that are not ignored.
    - Ignored files (build output, `node_modules`) go with the folder, as when a thread is deleted with Remove.
    - Otherwise it keeps both and says why: `branch_moved` or `work_tree_changed`.
    - It never deletes the remote branch. The thread and its history stay.
    - It waits while the thread is working or a push is under way, and holds the commit folder while it removes.
    - Removal reuses the deletion code's `IGitTool.RemoveAsync`, with the extra "unchanged and clean" check just before it.
    - Events: `worktree_removed_after_merge` (whether the branch was deleted), or `worktree_kept` with one reason: `branch_moved`,
      `work_tree_changed`, `closed_unmerged`, `watch_expired` or `removal_failed`.
    - Afterwards the thread has no working folder. It can be read, and its Changes still show from Saffron's own snapshots, but it
      cannot be sent a message. Deleting it later finds nothing left to remove.
14. **The store.**
    - Migration `0015` adds `thread_pull_request`, one row per thread, which goes with the thread. It holds the host, the
      repository (`owner/name`), the number, the address, the head commit, the commit last pushed, when it opened, the draft flag,
      the switch, the end of the checks wait, the end of the merge watch, and the state.
    - No token is stored, and no title or body.
    - The two switches are settings: `commit.pull_request.<projectId>` and `commit.draft.<projectId>`.
15. **Logs** record codes, the host, the pull request's number, counts and milliseconds only. They never record an address
    beyond its host, a repository name, a title, body, token, check name or response body. Event ids: Core 1271 to 1291,
    `Saffron.Git` 6019 to 6024, and `Saffron.Hosts.GitHub` 8000 to 8019 (a new range). `LogEventIdTests` gains the new assembly.
16. **The panel warns about GitHub Actions files.** When the changes include a file under `.github/workflows/` or
    `.github/actions/`, the panel says so, beside its hooks warning. Such a file runs on GitHub, with the repository's secrets, once
    it is pushed or opened as a pull request, and an agent may have written it.
17. **Agents still never open pull requests.** `GitGuard` still refuses `gh` and git's publishing commands. Saffron never runs
    `gh`. The token never enters a thread's sandbox, a step's message or a provider's turn.
18. *As built (stream B, after its review; accepted on record):*
    - "Remove the worktree once merged" set before the opening is held in memory for the thread and written with the opening's
      row. A restart before the opening loses it; the panel then shows it off.
    - "Couldn't check" (a checks read or a merge check that failed) is held in memory only; a restart shows the last line the store
      has.
    - The merge check made when the user opens a thread is quiet, as every check of the watch is.
    - `thread_pull_request` gained `already_open` (the opening found one with the same head), and `pull_request_opened`'s payload
      gained `host` and `already_open`. Its `state` is one of `open`, `closed`, `removed` and `kept`: a merge seen while a turn
      runs changes nothing, and the next check tries again.
    - At a step whose `pull_request:` asks for one, the PR switch and the push switch are on for that stop, unsaved. A user who
      turns the PR switch off and pushes leaves the step held: "Finish without publishing" ends it.
    - A quiet checks wait (one resumed at start) with no token reads again at the next interval, until its 60 minutes are up.
      After its second miss in a row it reads at the merge watch's 10 minutes instead of every 30 seconds (re-review of stream B);
      a read that succeeds starts the count again. A wait the user started ends, and asks for a token; saving one begins it again.
      The wait stops being the thread's before that line is shown, so a token saved on seeing it begins a new one (tested through
      the test-only `EngineSignals.ChecksAskedForToken`).
    - The Actions warning (point 16) also reads the names the commits waiting to be pushed change, from the remote's copy of the
      destination branch, else the worktree's base, to the tip (`IGitTool.ReadNamesChangedAsync`, `git diff-tree`). Names that
      cannot be read warn.
    - A push that goes to several URLs on one host offers no PR switch (`PushDestination.SeveralPushUrls`).
    - A merge check or a checks wait that throws is logged by its type (1290, 1291); the round, the watch and the engine's stop go
      on. Core's ids are 1271 to 1291; `Saffron.Git`'s new one is 6022 (and 6023 after infosec's review, below). The per-thread catch (1290) and the wait's catch (1291) are
      tested. The watch's round-level catch and the stop's tolerance of a faulted task are untested on purpose: every task they
      guard already catches its own failures, so neither can be reached without a seam whose only job is to throw. They are a
      second guard, kept so a fault in a later change still cannot end the watch or the engine's stop.
    - A removal after a merge looks for a deletion under the thread's lock, then releases the lock before `git worktree remove`. A
      deletion that begins in that gap is not looked for again. Accepted on record: nothing can be lost, because the removal has
      already found the branch at the pushed commit and the tree clean, and the deletion then finds the worktree gone.
    - *After infosec's review (BLOCK on H-1, M-1 and M-2, 2026-12-22; fixed and decided on record; for re-review):*
      - **The removal after a merge never forces (M-1).** It is its own removal, `IGitTool.RemoveCleanAsync`: `git worktree remove`
        without `--force`, so git refuses a worktree with changes, untracked files or a submodule itself, and ignored files still go.
        A configuration Saffron refuses, a rewritten link, an unreachable repository, or an admin folder with `modules/` is refused
        before git runs. Nothing falls back to deleting the folder directly. Every refusal puts the lock back and is recorded as
        `removal_failed`, with everything kept. Thread deletion's own forced removal is unchanged. `Saffron.Git`'s ids are 6019 to
        6023.
      - **The pull request's head must be the commit last pushed (L-3).** A merged pull request whose head differs is kept as
        `branch_moved`.
      - **An agent's body text cannot hide below the fold (M-2).** The `body_from` part loses trailing white space and runs of blank
        lines, and adds at most 8 KiB, cut with "(cut at 8 KiB)". The hint says "+ N lines from <step.field>" (provisional,
        DQ-250).
      - **The PR switch's caption names the repository (H-1).** "In owner/repo on github.com: you check the title and body first"
        (provisional, DQ-249), so the user sees where the text goes before pressing.
      - **Quiet checks use the saved token first (L-1).** With one saved, a quiet check never asks the credential helper, which may
        prompt (a gpg-agent-backed helper can raise pinentry).
      - **A secondary rate limit named only in the body (L-2)** is `rate_limited`, with at least 60 seconds to wait.
      - **The PR text is drafted again when the commit box loses the keyboard, or the editor takes it,** not on every keystroke
        (review of stream C). No timer.
      - `PushUrls` refuses a non-ASCII host before lower-casing it. Conditional requests (ETag) for the checks reads are not built.

## Consequences

- A thread can go from task to an open pull request, and later tidy its own worktree, without a browser or a terminal. Together
  with 5d, this meets slice 5's exit.
- Saffron now sends text to GitHub's API: the title, the body, and names. PIA 0005 covers this. A pull request cannot be deleted
  by its author on GitHub, only closed and edited. That is why the text is shown before it is sent.
- `Saffron.Hosts.GitHub` brings in `Microsoft.Extensions.Http`, with new lockfile entries.
- The UI gains a way to open a link. The platform's launcher is added behind a Core interface, and the UI never starts a process.
- A user whose helper is Git Credential Manager, and who pushes over SSH, may be asked to sign in through it each time. Saffron
  never calls `approve`, so the helper does not keep a token Saffron asked for. Pasting a token avoids this.
- A helper's token can be wider than the pasted one. `gh`'s token, for example, usually has the classic `repo` scope. Saffron
  uses only the calls listed in point 10.
- R-088 is new: Saffron holds a GitHub token, from the user's helper or the keychain, and calls GitHub's API with it.

## Alternatives considered

- **`gh pr create`:** it would be a second program holding a token, with its own configuration, and it would put the title and
  body on a command line. It also widens what an agent's `gh` refusal has to cover.
- **Trusting `html_url` from the reply:** the address Saffron opens is built from parts it has checked, so a reply cannot send
  the browser elsewhere.
- **One token for push and API, kept by Saffron:** the owner chose the system credentials for push (ADR 0063 point 3).
- **A GitHub OAuth app:** this needs an app registered for Saffron. It may come with releases (slice 9), as ADR 0063 says.
- **Webhooks for the merge:** Saffron has no listening port (ADR 0008) and no server.
- **Polly for retries:** one hand-written GET retry is enough for a few calls a minute, and adds no dependency to an AOT build.

## Amendment (accepted on record, 2026-12-23): white space inside a line of `body_from` text (issue #51)

In the `body_from` part only, a run of white space inside a line, its indentation included, is at most 40 columns: a longer one becomes 40
ordinary spaces. A tab counts as 8 columns, an ordinary space as 1 and any other blank, such as U+3000 or a no-break space, as 4. Hidden and
zero-width characters are removed first, so they cannot split a run; three symbols that draw as blank (U+1D159, U+13441, U+13442) count as
white space. A shorter run is kept exactly, so indentation, code blocks and tables read as written. The commit message's part and the
user's own edit are untouched, and the editor's text is what is sent.

## Amendment 2 (accepted on record, 2026-12-23): tabs, the hint's size, and a model's commit message

1. **A line's first tabs stay tabs,** up to ten (80 columns, all the white space such a line may start with). More become ten.
2. **The editor's hint gives lines and characters:** "+ 42 lines (1,900 characters) from developer.pr_draft".
3. **A commit message a model drafted is tidied and cut at 8 KiB** as `body_from` text is. What the user types is never changed.
4. **The host and repository shown come back with the press** ([0075](0075-slice-5b-publish-and-push.md), amendment 4, point 8).
