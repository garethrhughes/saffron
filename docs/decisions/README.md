# Decision Log

| # | Title | Status | Date |
|---|---|---|---|
| [0001](0001-switch-skillset-to-dotnet.md) | Switch the active skillset to dotnet | Accepted | 2026-11-30 |
| [0002](0002-maui-desktop-shell.md) | .NET MAUI is the desktop shell | Accepted | 2026-11-30 |
| [0003](0003-native-maui-xaml-renderer.md) | Native MAUI XAML renderer, MVVM state, no web view | Accepted | 2026-11-30 |
| [0004](0004-target-dotnet-11.md) | Target .NET 11 and MAUI 11 on all heads | Accepted | 2026-11-30 |
| [0005](0005-app-data-sqlite-and-saffron-files.md) | App data: SQLite for history, `.saffron/` files for definitions | Accepted | 2026-11-30 |
| [0006](0006-provider-interface-claude-code-cli-first.md) | Agent-turn provider interface; Claude Code CLI adapter first | Accepted | 2026-11-30 |
| [0007](0007-secrets-keychain-store.md) | Secrets through a per-OS keychain store with no fallback | Accepted | 2026-11-30 |
| [0008](0008-process-boundaries.md) | Process boundaries: engine in-process, UI behind Contracts, one bridge and MCP hub | Accepted | 2026-11-30 |
| [0009](0009-packaging-and-updates.md) | Packaging and updates: unsigned GitHub releases with an in-app update check | Accepted | 2026-11-30 |
| [0010](0010-workflow-format-v1.md) | Workflow format v1: gate, run, publish and call blocks, step ids and inputs | Accepted | 2026-11-30 |
| [0011](0011-thread-model.md) | Thread model: states, reasons, event kinds, running cap, the thread's copy | Accepted | 2026-11-30 |
| [0012](0012-git-snapshots-and-publish.md) | Git: shadow snapshots; publishing needs the user's approval | Accepted | 2026-11-30 |
| [0013](0013-terminal.md) | Terminal: .NET pseudo-terminal, native view, ANSI log view for command tabs | Accepted | 2026-11-30 |
| [0014](0014-tool-choices-and-rule-overrides.md) | Tool choices and overrides of the shared rules | Accepted | 2026-11-30 |
| [0015](0015-design-fidelity.md) | Design fidelity: generated tokens, committed references, visual regression | Accepted | 2026-11-30 |
| [0016](0016-schedules-replace-no-inbox-watching.md) | Schedules replace "no inbox watching"; the handoff's newer decisions are settled | Accepted | 2026-11-30 |
| [0017](0017-performance-budgets.md) | Performance budgets are targets, fixed after spike S2 | Accepted | 2026-11-30 |
| [0018](0018-slice-0-departures-from-the-plan.md) | Slice 0: where the skeleton departs from the plan | Accepted on record (ADR 0042) | 2026-11-30 |
| [0019](0019-slice-2-in-four-parts.md) | Slice 2 is built in four parts (2e added 2026-12-03; slice 2 complete) | Accepted, amended 2026-12-03 | 2026-11-30 |
| [0020](0020-slice-2a-spawn-contract-pin-and-preflight.md) | Slice 2a: the CLI spawn contract, the pinned binary and the preflight | Accepted on record (ADR 0042) | 2026-12-01 |
| [0021](0021-slice-2a-tool-calls-failure-and-retry.md) | Slice 2a: tool calls recorded on arrival, the Failed card and Retry | Accepted: on record (ADR 0042); points 2–4 by the owner, 2026-12-03 ([review](owner-review-2026-12-03.md)) | 2026-12-01 |
| [0022](0022-blobs-per-thread.md) | Blobs are kept per thread, at `blobs/<threadId>/<sha256>` | Accepted on record (ADR 0042) | 2026-12-01 |
| [0023](0023-slice-2b-spawn-contract.md) | Slice 2b: the spawn contract with the bridge, `ask` rules and the sandbox | Accepted on record (ADR 0042) | 2026-12-01 |
| [0024](0024-bridge-and-hub-protocol.md) | The bridge and hub protocol: AOT `saffron-bridge`, a per-user socket, a single-use capability | Accepted on record (ADR 0042) | 2026-12-01 |
| [0025](0025-slice-2b-permissions-and-approval.md) | Slice 2b: the permission engine, exact Always allow, durable before it runs, the approval card | Accepted: on record (ADR 0042); points 2, 5, 10 by the owner, 2026-12-03 ([review](owner-review-2026-12-03.md)) | 2026-12-01 |
| [0026](0026-exception-r-030-exact-always-allow.md) | Security exception: an exact Always-allow rule can act differently later (R-030) | Accepted by the owner, 2026-12-03 ([review](owner-review-2026-12-03.md)) | 2026-12-01 |
| [0027](0027-projects-and-worktrees.md) | Projects and workspaces: a new worktree, the user's checkout, or the Scratchpad | Accepted: on record (ADR 0042); points 3, 5, 7 in part by the owner, 2026-12-03 ([review](owner-review-2026-12-03.md)) | 2026-12-01 |
| [0028](0028-saffron-runs-git-against-untrusted-repositories.md) | Saffron runs git itself against repositories it does not trust | Accepted on record (ADR 0042) | 2026-12-01 |
| [0029](0029-slice-2c-spawn-contract-and-isolation-canary.md) | Slice 2c: the spawn contract in a project, read-only and pinned git for agents, the isolation canary | Accepted: on record (ADR 0042); points 1 (R-042), 8 (Z-1) by the owner, 2026-12-03 ([review](owner-review-2026-12-03.md)) | 2026-12-01 |
| [0030](0030-git-guard-refuses-commit-and-publish.md) | The git guard: commits, pushes and pull requests refused, and anything Saffron cannot read | Accepted on record (ADR 0042) | 2026-12-01 |
| [0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md) | Snapshots live in Saffron's own store per thread, not in the user's repository | Accepted by the owner, 2026-12-03 ([review](owner-review-2026-12-03.md)) | 2026-12-01 |
| [0032](0032-how-a-snapshot-is-made-and-when.md) | How a shadow snapshot is made, and when | Accepted: on record (ADR 0042); point 1 in part by the owner, 2026-12-03 ([review](owner-review-2026-12-03.md)) | 2026-12-01 |
| [0033](0033-the-diff-and-its-bounds.md) | The diff: two snapshots compared in the store, bounded, made safe to draw, sent in batches | Accepted on record (ADR 0042) | 2026-12-01 |
| [0034](0034-the-snapshot-record-and-retention.md) | The snapshot record: the `git_snapshot` table, the `snapshot` event, kept until the thread is deleted | Accepted: on record (ADR 0042); points 3, 5 by the owner, 2026-12-03 ([review](owner-review-2026-12-03.md)) | 2026-12-01 |
| [0035](0035-the-changes-panel-as-built.md) | The Changes panel as built against the frame: no Commit bar, undrawn states, one open flag, three keyboard stops | Accepted on record (ADR 0042) | 2026-12-01 |
| [0036](0036-exception-slice-2d-residual-security-risks.md) | Security exception: three residual risks of snapshots and the diff (R-051, R-052, R-046) | Accepted by the owner, 2026-12-03: (c) accepted, (a) changed (git warning); (b) closed, on record ([review](owner-review-2026-12-03.md)) | 2026-12-01 |
| [0037](0037-applying-the-2026-12-01-design-answers.md) | Applying the 2026-12-01 design answers: what changes outside the UI | Accepted on record (ADR 0042) | 2026-12-02 |
| [0038](0038-saffron-runs-commands-in-its-own-sandbox.md) | Saffron runs every agent command in its own sandbox (amended 2026-12-10: sandbox hardening, R-066) | Accepted (design: proposal 0002, slice 2e); amendment accepted on record (ADR 0042) | 2026-12-03 |
| [0039](0039-drop-the-flatpak-target.md) | The Flatpak target is dropped | Accepted | 2026-12-03 |
| [0040](0040-the-run-tool-the-sandbox-policy-and-the-self-test.md) | The run tool, the sandbox policy and the self-test (slice 2e; amended 2026-12-10: when the rest of a work tree is shown, the deny list and masks over every shown folder, mount order) | Accepted: on record (ADR 0042); point 3 residual (R-054) by the owner, (b) as a follow-up, 2026-12-03 ([review](owner-review-2026-12-03.md)); 2026-12-10 amendment on record | 2026-12-03 |
| [0041](0041-spawn-contract-9.md) | Spawn contract 9: no Bash, the bridge's run allowed | Accepted on record (ADR 0042) | 2026-12-03 |
| [0042](0042-what-comes-to-the-owner.md) | What comes to the owner, and what Claude decides on record | Accepted | 2026-12-03 |
| [0043](0043-live-checks-and-the-nightly-run.md) | Live checks and the nightly run (the live fixture, an AT-SPI crash correction) | Accepted on record (ADR 0042) | 2026-12-03 |
| [0044](0044-build-channel.md) | Build channel: dev and installed builds side by side | Accepted on record (ADR 0042) | 2026-12-03 |
| [0045](0045-git-older-than-2-35-2-asks.md) | Git older than 2.35.2 asks: "Use this git anyway" (R-051) | Accepted on record (ADR 0042); behaviour the owner's, 2026-12-03 | 2026-12-03 |
| [0046](0046-apparmor-profile-for-bwrap-and-the-notice.md) | Ubuntu 24.04: an AppArmor profile for bwrap in the .deb, and a one-time notice (R-056) | Accepted on record (ADR 0042); option (b) the owner's, 2026-12-03 | 2026-12-03 |
| [0047](0047-park-the-nightly-run.md) | Park the nightly run; it returns on the self-hosted runner | Accepted (owner) | 2026-12-06 |
| [0048](0048-slice-3-in-four-parts.md) | Slice 3 is built in four parts: files, declared output, import, the Agents screen | Accepted (owner) | 2026-12-06 |
| [0049](0049-applying-the-2026-12-07-design-answers.md) | Applying the 2026-12-07 design answers: renames detected, the not-recorded row, the returned JSON, git's two refusals | Accepted on record (ADR 0042) | 2026-12-07 |
| [0050](0050-the-skills-manager-comes-forward.md) | The skills manager comes forward from slice 8 as slice 3e: skill files, new skill, import from a folder, file or Git address, export | Accepted (owner) | 2026-12-07 |
| [0051](0051-slice-4-in-three-parts.md) | Slice 4 is built in three parts: workflow files and agent steps, the other blocks, the strip, Stages view and Feature cycle | Accepted (owner) | 2026-12-07 |
| [0052](0052-review-before-commit-and-shipped-defaults.md) | Changes pass a named reviewer before Saffron commits them; Saffron ships a developer, a reviewer and a workflow | Accepted (owner) | 2026-12-07 |
| [0053](0053-fixing-slice-3s-code-review-the-majors.md) | Fixing slice 3's code review: the Majors | Accepted on record (ADR 0042) | 2026-12-07 |
| [0054](0054-fixing-slice-3s-code-review-the-minors-and-nits.md) | Fixing slice 3's code review: the Minors and nits | Accepted on record (ADR 0042) | 2026-12-07 |
| [0055](0055-slice-4as-decisions.md) | Slice 4a's decisions: agent steps, what a step is sent, the handoff, failing closed | Accepted on record (ADR 0042); R-063 by the owner | 2026-12-07 |
| [0056](0056-tests-wait-on-definite-signals.md) | Tests wait on definite signals: no delays, data-free engine hooks, shared wait helpers, tagged held processes | Accepted on record (ADR 0042) | 2026-12-08 |
| [0057](0057-applying-the-2026-12-08-design-answers.md) | Applying the 2026-12-08 design answers: unopenable skill files, workflow rows, sentences, the geometry check | Accepted on record (ADR 0042) | 2026-12-08 |
| [0058](0058-slice-4bs-decisions.md) | Slice 4b's decisions: conditions, loops, gates, run, report and Saffron's own root (amended 2026-12-08: report name; amended 2026-12-10: streams C and D as built, a run step asks every round with no Always allow, no Auto mode yet, R-067) | Accepted on record (ADR 0042) | 2026-12-08 |
| [0059](0059-the-sandbox-mounts-named-toolchain-folders-read-only.md) | The sandbox mounts named toolchain folders from the home folder, read-only (amends 0038, 0040; R-065; built and amended 2026-12-08: masks, writable folders refused, deny list grown; amended 2026-12-10: Cargo and Gradle settings masked, PATH entries into writable folders left out, masks mounted last) | Accepted (owner, security exception); amendments accepted on record | 2026-12-08 |
| [0060](0060-a-stray-file-in-the-canary-is-not-blocked.md) | A stray file in the preflight canary is named and can be allowed, not Blocked (amends 0020, DQ-56; R-068) | Accepted by the owner, 2026-12-10 (built 2026-12-10) | 2026-12-10 |
| [0061](0061-slice-4cs-decisions.md) | Slice 4c's decisions: the Stages view as a projection, Given rebuilt, the strip, Stages reached from a pill and ⋯, a returned path opens read-only in Saffron, Feature cycle shipped (amended 2026-12-14 as built: the diff's size on `step_finished`, the switch on the strip, one look for every opened file, infosec's re-runs; R-069, R-070) | Accepted on record (ADR 0042); R-069 and R-070 accepted by the owner | 2026-12-14 |
| [0062](0062-saffron-ships-a-workflow-skill-and-agent.md) | Saffron ships a workflow skill and a workflow-author agent; its own root carries skills, found after project and home (amends 0058 point 9) | Accepted (owner asked; rest on record) | 2026-12-14 |
| [0063](0063-slice-5-in-four-parts.md) | Slice 5 in four parts: 5a commit, 5b publish and push, 5c pull requests and checks, 5d many threads; push with the system git credentials; the host token from git's credentials, else a pasted one; notifications show title and state only | Accepted (owner answered the data and security points; rest on record) | 2026-12-14 |
| [0064](0064-a-workflows-check-command-is-optional.md) | A `run` step can be `optional: true`; the shipped workflows run without a check command and say no tests ran; an unusable workflow says why in the menu | Accepted (owner, point 1; rest on record) | 2026-12-14 |
| [0065](0065-slice-5a-stream-as-decisions.md) | Slice 5a's decisions: the review rule in user settings, coverage of the exact tree from trusted roots, the commit's gates and git steps, hooks asked once per project, reports in Saffron's store, `commit_made` and `review_waived` (R-071 to R-073); stream B: the draft (small model, no tools, only while the panel shows), saving a report, the panel, the steps-ran summary since the last commit; AC-8 parked (#27) | Accepted (owner, points 8, 9 via 0063 and 15; rest on record) | 2026-12-14 |
| [0066](0066-command-output-you-can-see-and-commands-stay-in-the-folder.md) | A running command shows its output live and any command row opens to its whole output (not stored as events, cleaned before drawing); the status word always fits; text output drawn as lines; a command that `cd`s or climbs with `..` out of the working folder is refused, and the remembered folder never leaves it | Accepted (owner, points 1, 2, 5; rest on record) | 2026-12-14 |
| [0067](0067-the-sandbox-allows-unix-sockets-and-agents-are-told-about-it.md) | Commands may use Unix sockets (P-4 confirmed as (b)), with every host socket they could see covered; dotnet tool variables and `SAFFRON_SANDBOX`; a sandbox paragraph and the project's commands in Saffron's hidden preamble; a workflow runs its check on the starting tree and asks if it fails; a project command allowed once runs for the thread; failed steps never show a tick | Accepted (owner, points 1, 4, 6, security exception; rest on record) | 2026-12-14 |

The owner's review of slice 2's pending records: [owner-review-2026-12-03.md](owner-review-2026-12-03.md).
