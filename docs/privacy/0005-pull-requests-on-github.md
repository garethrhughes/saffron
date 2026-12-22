# 0005 — Privacy impact assessment: Pull requests on GitHub

**Feature:** [0036](../features/0036-slice-5c-pull-requests-and-checks.md) · **Proposal:** none
**Date:** 2026-12-22
**Author:** Claude (main session), planning slice 5c
**Screening answers that triggered it:** 1, 2, 3, 4

## What changes

Saffron can now open a pull request on GitHub.com for a thread's pushed branch, using a token from the user's git credential
helper or one they paste in. Saffron then reads the pull request's checks, and, when the user asks it to, watches for the merge.
Once the pull request merges, Saffron removes the thread's worktree and local branch, if neither changed. Saffron talks to
GitHub's API itself, over HTTPS. Until now the only network calls it made were git's and the provider's.

## Data

| Field / record | Class | Source | Purpose | Who can read it | Where stored (service, region) | Retention and how it is deleted | Protection |
|---|---|---|---|---|---|---|---|
| Sent to GitHub to open: owner and repository name, branch name, base branch, title, body, draft flag | confidential (code-related text, which can say anything); the owner is often the user's own GitHub login (pii) | the effective push URL (AC-1); the thread's branch; the title and body drafted from the commit message and a step's `body_from`, then edited by the user (AC-5) | to open the pull request the user asked for | whoever can read the repository on GitHub; anyone @mentioned in the body is notified | GitHub (the user's repository) | GitHub's; a pull request can be closed and its title and body edited, but its author cannot delete it | sent only on the user's press, over HTTPS to the fixed `api.github.com`; the user sees and can edit every word first; hidden characters refused |
| Sent to GitHub to read: owner and repository, the head commit id, the pull request number, the branch (in the open-PR lookup) | internal | the thread's pull request record (AC-13) | the checks wait and the merge watch | GitHub | GitHub's request logs | GitHub's | only for a pull request the user opened; checks every 30 s for at most 60 minutes, a quiet wait (one the user did not start, such as after a restart) backing off to every 10 minutes after reads with no token; the merge every 10 minutes for at most 14 days, and only with the switch on, plus one quiet merge check when the user opens a watched thread; a quiet check uses the saved token, if there is one, without asking the user's credential helper (infosec L-1) |
| The token, in each request's header | confidential | the user's credential helper (`git credential fill`), or the keychain | to authenticate the user to GitHub | GitHub | not stored by Saffron; GitHub knows the token | a helper's token is dropped after one action; a pasted one stays until Replace or Remove | never logged, stored in a file or the database, put on a command line or given to an agent; sent only to `api.github.com`, redirects off |
| The pasted token | confidential | the user's paste in the token dialog (AC-3) | when the helper has none | the user (never shown back) | the OS keychain, `kind=host-token`, `id=github.com` | until the user removes or replaces it; no expiry kept by Saffron (the token's own expiry applies) | `ISecretStore`, no fallback (ADR 0007); checked against the repository before it is saved |
| Read back from GitHub: the pull request's number, state, whether it merged, head commit, default branch; each check's name, status and conclusion | internal (check names can name the project's jobs) | GitHub's API | the panel's lines; the merge watch | the user | memory; the number, state and head commit in `thread_pull_request` | names are shown only and never stored; the row goes with the thread | names drawn with hidden characters replaced, and cut to 80 characters |
| `thread_pull_request` row: host, repository, number, address, head commit, last pushed commit, when opened, draft, the switch, the end of the checks wait, the end of the watch, state | internal; the repository's owner may be the user's login (pii) | the engine, when a pull request is opened or found (AC-8, AC-13) | to show, check and watch the pull request | the user | `saffron.db`, on the user's machine | deleted with the thread (cascade) | no token, title or body |
| Events `pull_request_opened`, `checks_finished`, `worktree_removed_after_merge`, `worktree_kept` | internal | the engine | the thread's record | the user | `saffron.db`, table `event` | deleted with the thread | number, counts, conclusion and codes only; no address, name, title or body |
| Log lines | internal | the engine, `Saffron.Git`, `Saffron.Hosts.GitHub` | diagnosing a failure | the user | the log folder | 14 daily files | codes, host, number, counts and milliseconds only (AC-15) |
| The worktree, removed after the merge | confidential | the thread's worktree (feature 0004) | tidying a merged thread, when the user turned the switch on | the user | was in the data folder | removed only when the branch is unchanged and the tree clean; the snapshots stay with the thread | the remote branch is never touched |
| A publish step's output: `opened`, `pull_request.number`, `pull_request.url` | internal | `step_finished` of the publish step (AC-9) | for the workflow's later steps | the user; **a later step's agent and its provider** when its `with:` names them | `saffron.db`; the provider's, when sent | deleted with the thread; the provider's per its terms | fenced as data |

## Necessity and proportionality

- **Why this data:** a pull request is its title, body and branch. Checks and the merge are read only to show them and to tidy up
  when asked.
- **What less would do:** Saffron sends nothing GitHub does not need to open or read the pull request. It stores no title, body,
  check name or token. The merge watch runs only for threads the user switched on, and stops after 14 days.
- **Alternatives considered and rejected:** `gh pr create` (a second token holder, and text on a command line); a GitHub OAuth app
  (needs a registered app, maybe slice 9); webhooks (no listening port, ADR 0008).

## Transparency

- In the UI:
  - the PR switch's caption names the repository, `owner/repo` on github.com ("In octo-org/hello.world on github.com: you check the
    title and body first", provisional DQ-249), so the user sees where the text goes before pressing (built 2026-12-22, infosec H-1;
    `src/Saffron.UI/Commits/CommitSentences.cs`, `PullRequestCaption`; test `UI/PullRequestPanelTests.cs`
    `On_github_the_pr_switch_is_offered_off_the_first_time_with_its_caption`);
  - the title and body are shown and can be edited before opening (DQ-250); an agent's `body_from` text has no trailing white space
    and no run of more than one blank line, is cut at 8 KiB with a line that says so, and the hint says how many lines it added
    ("+ 42 lines from developer.pr_draft"; infosec M-2);
  - the draft switch sits under the editor, as built (DQ-251);
  - the token dialog says which permissions are needed and that the token stays in the keychain (DQ-253);
  - a saved token is shown as saved, with Replace and Remove;
  - the checks and merge lines say when Saffron is asking GitHub;
  - a transcript row records each opening.
- Help or documentation: the saffron-workflows skill documents `pull_request:`.
- Terms or privacy policy: none (no hosted service).
- Changelog: the 5c entry says Saffron can open a pull request on GitHub with the user's token, and watch it.

## User rights

- **See it:** the thread shows the pull request, its checks and the watch. The event log shows each event.
- **Export it:** the pull request is on the user's GitHub.
- **Correct it:** the user edits the title and body on GitHub.
- **Delete it:** on GitHub, a pull request can be closed, not deleted, by its author. That is why nothing is sent before the user
  has seen it. Saffron's record goes with thread deletion. The pasted token goes with Remove.

## Harms to individuals

| Harm | Likelihood | Severity | Mitigation |
|---|---|---|---|
| Text the user did not mean to publish (an agent's `body_from`, a private detail in the commit message) on a public pull request that cannot be deleted | Medium | Medium | the title and body are shown and editable before opening; nothing is sent unseen; hidden and bidirectional characters are refused; the PR switch is off until the user turns it on in a project |
| An agent's body @mentions people, who are notified, or links an image that tells a third party when the page is read | Low | Low | the user sees the body before it is sent; GitHub proxies images through its own camo service (`unverified`) |
| The token leaks (log, file, agent, look-alike host) | Low | High | R-088: the token goes only to `api.github.com`, with redirects off; never logged, stored in a file or given to an agent; tests with a canary token |
| The watch's requests tell GitHub when the user's Saffron is running | Low | Low | only for watched threads, every 10 minutes, for at most 14 days; the switch is off by default |
| The worktree is removed with work in it | Low | Medium | removed only when the branch tip is the last pushed commit and the tree is clean; the remote branch is never touched; snapshots stay |

Re-identification, profiling and inference do not apply: Saffron derives nothing. There is no insider access, because Saffron
runs no service.

## Confidentiality checks

- The token is in memory for one action (a helper's) or in the keychain (a pasted one), and nowhere else.
- Agents cannot open pull requests or reach the token. `GitGuard` refuses `gh` and git's publishing commands, the sandbox has no
  network but the registry proxy, and the token is never in a step's message or a command's environment.
- The address Saffron opens in a browser is built by Saffron, never taken from GitHub's reply.

## Processors and transfers

GitHub (GitHub, Inc., a Microsoft company) receives the pull request's text and the requests above, under the user's own account
and token. The user chose GitHub as their remote's host and already pushes to it (PIA 0004). Its region and retention are
GitHub's (`unverified`, terms not cited). The provider (Anthropic) receives the pull request's number and address when a later
workflow step's `with:` passes the publish step's output to its agent.

## Applicable regimes and lawful basis

legal review needed

## Residual risk and decision

- **Residual risk:** a GitHub token in Saffron's hands (R-088); text on a pull request cannot be deleted by its author.
- **Decision:** proceed with conditions
- **Conditions:** infosec reviews feature 0036; the title and body are shown and editable before every opening (owner,
  "Shown, editable").
- **Decided by:** Gareth Hughes, 2026-12-22, through his four answers for 5c, on top of ADR 0063's GitHub token ("This is fine for
  now, and needs to be a backup option anyway"). This assessment was written on his behalf and confirmed by him on 2026-12-22 ("Confirm both").

## Review

**Review by:** the next host adapter, or 2027-12-22, whichever is sooner.
