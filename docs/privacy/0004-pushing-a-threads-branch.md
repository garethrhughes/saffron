# 0004 — Privacy impact assessment: Pushing a thread's branch

**Feature:** [0035](../features/0035-slice-5b-publish-and-push.md) · **Proposal:** none
**Date:** 2026-12-21
**Author:** Claude (main session), planning slice 5b
**Screening answers that triggered it:** 1, 2, 4

## What changes

Saffron can now run `git push` for a thread's branch when the user presses Push or Commit and push. The commits it sends carry
the user's git author name, email and commit times, and the code, to the remote the user has configured. Until now the user did
this by hand.

## Data

| Field / record | Class | Source | Purpose | Who can read it | Where stored (service, region) | Retention and how it is deleted | Protection |
|---|---|---|---|---|---|---|---|
| Commits pushed (author name and email, times, message, code) | pii (author identity), confidential (code) | the user's git configuration and the thread's commit (feature 0020); sent by `IGitTool.PushAsync` (feature 0035 AC-6) | to publish the user's work to their own remote | whoever can read that remote | the user's remote (for example GitHub), wherever the user's host keeps it | the remote's; the user deletes the branch there | sent only on the user's press; git's own transport (SSH or HTTPS); never forced |
| `branch_pushed` event: remote name, branch, destination, commit id, hooks ran | internal | set by the engine after a push succeeds (AC-11) | the thread's record of what was sent | the user | `saffron.db`, table `event`, on the user's machine | deleted with the thread (thread deletion) | no URL and no credential is stored |
| Push log line: outcome code, remote name, duration | internal | the engine's log event (AC-14) | diagnosing a failed push | the user | the log folder, on the user's machine | 14 daily files | no URL, credential, stderr or hook output |

## Necessity and proportionality

- **Why this data:** a push is the data. The user's remote already receives the same commits when the user pushes by hand.
- **What less would do:** nothing less pushes. Saffron keeps the minimum about the push: the remote's name, never its URL.
- **Alternatives considered and rejected:** keeping a token in Saffron for HTTPS (the owner chose the system credentials,
  ADR 0063 point 3).

## Transparency

- In the UI: the switch's caption names the remote and branch before anything is sent ("To origin, as …"); the button reads
  "Commit and push"; a row in the thread says what was pushed.
- Help or documentation: the saffron-workflows skill documents `publish`.
- Terms or privacy policy: none (no hosted service).
- Changelog: the 5b entry says Saffron can push a thread's branch with the user's git credentials.

## User rights

- **See it:** the thread's row and event log show each push.
- **Export it:** the remote is the user's.
- **Correct it:** the user can amend and push by hand outside Saffron (Saffron never forces).
- **Delete it:** the remote branch is deleted on the user's host. Saffron's event goes with thread deletion.

## Harms to individuals

| Harm | Likelihood | Severity | Mitigation |
|---|---|---|---|
| A push to a remote the user did not expect (an `insteadOf` rewrite, a second remote) | Low | Medium | the destination is chosen by a fixed rule and named in the panel before the press; with several remotes and no upstream, push is unavailable |
| The author email exposed on a public remote | Low | Low | the same as a hand push; the identity is the user's own git configuration |
| A credential in a remote URL shown or logged | Low | Medium | URL userinfo is removed from shown reasons; URLs are never stored or logged |

Re-identification, profiling, inference and insider access do not apply: Saffron derives nothing and runs no service.

## Confidentiality checks

- No credential is read, stored or logged by Saffron. Git uses the user's own helper and SSH agent.
- Agents cannot push (`GitGuard`). Only the user's press does.

## Processors and transfers

The user's git host, which the user chose and already pushes to. Saffron adds no processor.

## Applicable regimes and lawful basis

legal review needed

## Residual risk and decision

- **Residual risk:** the push runs as the user with their credentials (R-086).
- **Decision:** proceed
- **Conditions:** infosec reviews feature 0035
- **Decided by:** Gareth Hughes, 2026-12-21, "go for it" for slice 5b, whose push the owner set as "use the git system
  credentials" (ADR 0063); this assessment was written on their behalf, pending their review.

## Review

**Review by:** 5c (pull requests), or 2027-12-21, whichever is sooner.
