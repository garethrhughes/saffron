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
| [0018](0018-slice-0-departures-from-the-plan.md) | Slice 0: where the skeleton departs from the plan | Proposed, pending review | 2026-11-30 |
| [0019](0019-slice-2-in-four-parts.md) | Slice 2 is built in four parts | Accepted | 2026-11-30 |
| [0020](0020-slice-2a-spawn-contract-pin-and-preflight.md) | Slice 2a: the CLI spawn contract, the pinned binary and the preflight | Partly accepted (O-1, O-2); rest proposed, pending review | 2026-12-01 |
| [0021](0021-slice-2a-tool-calls-failure-and-retry.md) | Slice 2a: tool calls recorded on arrival, the Failed card and Retry | Proposed, pending review | 2026-12-01 |
| [0022](0022-blobs-per-thread.md) | Blobs are kept per thread, at `blobs/<threadId>/<sha256>` | Proposed, pending review | 2026-12-01 |
| [0023](0023-slice-2b-spawn-contract.md) | Slice 2b: the spawn contract with the bridge, `ask` rules and the sandbox | Proposed, pending review | 2026-12-01 |
| [0024](0024-bridge-and-hub-protocol.md) | The bridge and hub protocol: AOT `saffron-bridge`, a per-user socket, a single-use capability | Proposed, pending review | 2026-12-01 |
| [0025](0025-slice-2b-permissions-and-approval.md) | Slice 2b: the permission engine, exact Always allow, durable before it runs, the approval card | Proposed, pending review | 2026-12-01 |
| [0026](0026-exception-r-030-exact-always-allow.md) | Security exception: an exact Always-allow rule can act differently later (R-030) | Proposed, pending review | 2026-12-01 |
| [0027](0027-projects-and-worktrees.md) | Projects and workspaces: a new worktree, the user's checkout, or the Scratchpad | Proposed, pending review | 2026-12-01 |
| [0028](0028-saffron-runs-git-against-untrusted-repositories.md) | Saffron runs git itself against repositories it does not trust | Proposed, pending review | 2026-12-01 |
| [0029](0029-slice-2c-spawn-contract-and-isolation-canary.md) | Slice 2c: the spawn contract in a project, read-only and pinned git for agents, the isolation canary | Proposed, pending review | 2026-12-01 |
| [0030](0030-git-guard-refuses-commit-and-publish.md) | The git guard: commits, pushes and pull requests refused, and anything Saffron cannot read | Proposed, pending review | 2026-12-01 |
| [0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md) | Snapshots live in Saffron's own store per thread, not in the user's repository | Proposed, pending review | 2026-12-01 |
| [0032](0032-how-a-snapshot-is-made-and-when.md) | How a shadow snapshot is made, and when | Proposed, pending review | 2026-12-01 |
| [0033](0033-the-diff-and-its-bounds.md) | The diff: two snapshots compared in the store, bounded, made safe to draw, sent in batches | Proposed, pending review | 2026-12-01 |
| [0034](0034-the-snapshot-record-and-retention.md) | The snapshot record: the `git_snapshot` table, the `snapshot` event, kept until the thread is deleted | Proposed, pending review | 2026-12-01 |
| [0035](0035-the-changes-panel-as-built.md) | The Changes panel as built against the frame: no Commit bar, undrawn states, one open flag, three keyboard stops | Proposed, pending review | 2026-12-01 |
| [0036](0036-exception-slice-2d-residual-security-risks.md) | Security exception: three residual risks of snapshots and the diff (R-051, R-052, R-046) | Proposed, pending review | 2026-12-01 |
| [0037](0037-applying-the-2026-12-01-design-answers.md) | Applying the 2026-12-01 design answers: what changes outside the UI | Proposed, pending review | 2026-12-02 |
| [0038](0038-saffron-runs-commands-in-its-own-sandbox.md) | Saffron runs every agent command in its own sandbox | Accepted (design: proposal 0002, slice 2e) | 2026-12-03 |
| [0039](0039-drop-the-flatpak-target.md) | The Flatpak target is dropped | Accepted | 2026-12-03 |
| [0042](0042-what-comes-to-the-owner.md) | What comes to the owner, and what Claude decides on record | Accepted | 2026-12-03 |
| [0040](0040-the-run-tool-the-sandbox-policy-and-the-self-test.md) | The run tool, the sandbox policy and the self-test (slice 2e) | Proposed, pending review | 2026-12-03 |
| [0041](0041-spawn-contract-9.md) | Spawn contract 9: no Bash, the bridge's run allowed | Proposed, pending review | 2026-12-03 |
