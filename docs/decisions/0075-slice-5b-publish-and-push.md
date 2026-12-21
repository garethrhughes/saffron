# 0075. Slice 5b: the `publish` step, and pushing the thread's branch

**Status:** Accepted. The owner (Gareth Hughes) said "go for it" for 5b on 2026-12-21, and answered its three questions the same
day:
- "Same answer", for hooks on push (point 6);
- "Add it", for Build with review's publish step (point 8);
- "Off, remembered", for the push switch (point 4).

Points 3 and 6 build on the owner's earlier answers in [ADR 0063](0063-slice-5-in-four-parts.md) (points 3 and 9). The rest
is accepted on record ([0042](0042-what-comes-to-the-owner.md)). The residual risk, R-086, goes to the owner after infosec
reviews the build.
**Amends:**
- [0063](0063-slice-5-in-four-parts.md) point 1: 5b's row, where the Feature cycle gains its publish step. Saffron no longer
  ships the Feature cycle ([0071](0071-saffron-ships-only-developer-reviewer-and-workflow-author.md)), so Build with review
  gains it.
- [0063](0063-slice-5-in-four-parts.md) point 9: the hooks question now covers pushes.
- [0010](0010-workflow-format-v1.md): `publish` runs, and its `pull_request:` part waits for 5c.

**Builds on:** [0012](0012-git-snapshots-and-publish.md) (Saffron runs git and agents never push),
[0065](0065-slice-5a-stream-as-decisions.md) and feature 0020 (the Commit panel).

## Context

5a lets a finished thread commit from the Commit panel, and its three switches are drawn off. Pushing is still done by hand
in a terminal. A workflow with a `publish` step is refused when it loads ("can't run yet"). Saffron's git calls are walled
off from the network and from credentials by design: every call carries `protocol.allow=never` and an empty
`credential.helper`, and only `PATH`, `HOME` and `XDG_CONFIG_HOME` reach git. A push has to open exactly that door, and
only for the push.

## Decision

1. **`publish` runs.**
   - A workflow reaching a `publish` step stops at `needs_you` with the reason `held_publish`. The thread's Commit panel opens
     with the step's offer.
   - The user commits (as in 5a, under the review rule), or commits and pushes, or pushes commits already made. Once that is
     done the step completes and the workflow carries on. *Finish without publishing* completes the step with nothing sent.
     *Stop* stops the thread.
   - The step returns `committed`, `commit`, `pushed`, `remote` and `branch`, so later steps and conditions can read them.
   - When the thread has nothing to commit and nothing to push, the step is skipped with the reason `nothing_to_publish`.
   - A `publish` with `pull_request:` loads and runs, with "Open a pull request" still off until 5c. `body_from` is now
     checked as a reference when the workflow loads.
2. **What is pushed: the thread's branch, to one remote, never forced.**
   - The remote is chosen in this order:
     1. the branch's upstream (`branch.<name>.remote`), pushed to its `merge` ref;
     2. otherwise, the only remote;
     3. otherwise, `origin`, to a branch of the same name.
   - With several remotes, no upstream and no `origin`, push is unavailable, and a sentence says to set an upstream.
   - *Amended while building (2026-12-21, decided on record, pending the owner):* an upstream whose `merge` branch has
     another name than the local branch (for example `feature` tracking `origin/main`) makes push unavailable
     (`upstream_name_differs`), as git's own `push.default=simple` refuses it. Saffron never pushes to a branch of another
     name. An upstream that is the repository itself (`.`) or a URL is passed over. The reviewer of stream A found the
     rule as first written would push a My checkout branch onto `main`.
   - The first push sets the branch's upstream, only when the branch has no `branch.<name>.remote` at all; an upstream the
     user set is never overwritten.
   - The refspec is explicit (`refs/heads/<branch>:refs/heads/<dest>`). Saffron never passes `--force` in any form, a `+`
     refspec, `--mirror`, `--all` or tags.
   - A rejected push (non-fast-forward, a protected branch, a hook) fails with a sentence and is never retried.
   - A My checkout thread pushes its own branch the same way. The panel names the remote and branch before anything is sent.
3. **The push alone gets the network and the user's credentials** (ADR 0063 point 3, "use the git system credentials").
   - For this one call, Saffron drops its fixed `protocol.allow=never` and `credential.helper=` pairs, so the user's own
     protocol, credential helper, `url.*.insteadOf`, `pushurl` and `core.sshCommand` settings apply.
   - It passes through what those need to reach the user's session: `SSH_AUTH_SOCK`, `DISPLAY`, `WAYLAND_DISPLAY`,
     `DBUS_SESSION_BUS_ADDRESS` and `XDG_RUNTIME_DIR`.
   - It keeps `GIT_TERMINAL_PROMPT=0`, runs with stdin closed and no controlling terminal, and so a helper or ssh that needs a
     terminal fails rather than hangs. A graphical prompt from the user's own helper or askpass is allowed: it is the user's
     system asking.
   - Every other git call keeps today's walls.
   - Saffron stores, asks for and logs no credential.
   - The reason shown for a failure has any `user:password@` removed from URLs, is at most 300 characters, and is never
     logged.
   - The push has a 10-minute limit and can be cancelled from the panel.
4. **The push switch is off at first, then remembered per project (owner, "Off, remembered").**
   - Off the first time in each project. After that it starts as the user last left it in that project, kept in Saffron's
     own settings, never in the repository.
   - With it on, the button reads "Commit and push". With nothing to commit but commits not yet pushed, the panel offers
     "Push".
5. **Agents still never push.** GitGuard's refusal of `push` and other publishing subcommands is unchanged. Only the user's
   press in the panel pushes.
6. **One hooks answer covers commits and pushes (owner, "Same answer").**
   - The per-project answer of ADR 0063 point 9 now also decides `pre-push` (and `reference-transaction` during a push).
     The question reads "Run my git hooks on Saffron's commits and pushes?".
   - When the answer is no, Saffron pushes with `--no-verify` and its `core.hooksPath=/dev/null`.
   - The panel says when a pre-push hook will run outside the sandbox.
   - An answer given before 5b still applies. It was asked as commits only, which the panel's hooks line makes visible.
7. **A push is an event.** The event `branch_pushed` records the remote's name (never its URL), the branch, the destination,
   the commit and whether hooks ran. The thread shows a row for it, and the event log a line.
8. **Build with review ends in a `publish` step (owner, "Add it").** A finished Build with review thread stops at
   `needs_you` with the Commit panel open, instead of finishing. The saffron-workflows skill documents `publish` as running.
9. **Logs** record outcome codes, the remote's name and durations only: never a URL, a credential, git's own output or a hook's
   output.

## Consequences

- A thread can go from task to a pushed branch without a terminal. 5c adds the pull request on top.
- The pushed branch carries the commit's author name and email, and the code, to the user's remote. PIA 0004 covers this.
- `GitArgumentsTests` gains `push`, so push arguments appear only in `src/Saffron.Git`. `LogEventIdTests` gains the
  Saffron.Git and Saffron.Sandbox assemblies, whose ids are not checked today.
- R-086 is new: the push runs as the user, outside the sandbox, with their credentials and their git configuration, and may
  run their pre-push hook.

## Alternatives considered

- **Push inside Saffron's sandbox:** the sandbox's only network is the registry proxy (ADR 0068). Giving it the user's SSH agent
  and credential helper would hand them to every command. The push stays a Saffron git call.
- **Force-with-lease on rejection:** rewriting a remote branch is the user's call, made outside Saffron.
- **Holding a token for push:** the owner chose the system credentials (ADR 0063 point 3).
