# AGENTS.md — Saffron

This file is the project's instructions for every coding agent. Claude Code loads it
through `CLAUDE.md`, which is only the import `@AGENTS.md`; edit this file, never
`CLAUDE.md`.

## Active Skillset: dotnet

Agents follow `.claude/RULES.md` plus the `dotnet` overlay, `.claude/rules/dotnet.md`
([ADR 0001](docs/decisions/0001-switch-skillset-to-dotnet.md)). Its C# conventions,
typed options, lockfile, logging and testing principles apply. Saffron has no server and
no browser UI, so the overlay's ASP.NET Core, EF Core migration, request-middleware,
`IHttpClientFactory` and cloud secrets rules do not apply as written. The overrides are
listed under [Overrides of the shared rules](#overrides-of-the-shared-rules). This file
wins where they differ. The files under `.claude/` and `.opencode/` are an upstream copy:
do not edit them.

## Status

The architecture plan is approved
([proposal 0001](docs/proposals/0001-architecture-plan.md), 2026-11-30). Slices 0 and 1
are built and merged ([feature 0001](docs/features/0001-slice-1-shell-and-streaming-thread.md)).
Slice 2 ([0019](docs/decisions/0019-slice-2-in-four-parts.md)): 2a tools, 2b permissions, 2c projects, 2d snapshots
and the diff (features 0002 to 0005), and the design answers of 2026-12-01, are merged into `main`; their decisions are
still pending the owner's review (below). 2e, Saffron's own command sandbox
([feature 0006](docs/features/0006-slice-2e-command-sandbox.md)), is merged into `main`
(2026-12-03); its decisions are pending the owner's review too. The Windows and Mac Catalyst head
exists but has never been built ([docs/ci.md](docs/ci.md)).

## What Saffron is

A desktop app for running coding agents and multi-step workflows against project
folders. One window: projects and threads in a side panel, one thread in the middle,
a diff panel beside it, a terminal drawer below. A thread runs either one agent or a
named workflow such as Architect, Developer, Reviewer with a review loop.

## Read before deciding

1. `docs/proposals/0001-architecture-plan.md`: the approved plan, and
   `docs/decisions/README.md`: the decisions it produced.
2. `docs/design/README.md`: the handoff. Every screen with its build notes.
3. The frame for the screen in hand, `docs/design/<Name>.dc.html`. It is plain HTML
   with inline styles: read sizes, spacing and colours from it, do not round them.
4. `docs/design/WsStates.dc.html`: thread states, what a thread stores, the event log.
5. `docs/design/tokens.css`: the colour roles for the three themes.
6. `docs/design/reference/`: a render of every frame in each theme, with element boxes.

The `.dc.html` files are design source. Do not import them, run them, or copy their
`{{theme}}` holes and bottom script into the app. The renders in `docs/design/reference/` were
made from them by the owner; use those, do not re-render.

## Settled decisions

Do not revisit these without the owner saying so. Detail is in the linked record.

- .NET MAUI desktop app on .NET 11: Windows and macOS (Mac Catalyst) on the supported
  targets, Linux on the experimental GTK4 backend from `dotnet/maui-labs`, as its own
  head project ([0002](docs/decisions/0002-maui-desktop-shell.md),
  [0004](docs/decisions/0004-target-dotnet-11.md), risk R-001).
- Skillset is `dotnet`: C# for app code
  ([0001](docs/decisions/0001-switch-skillset-to-dotnet.md)).
- Native MAUI XAML with compiled bindings and `CommunityToolkit.Mvvm`. One window, no
  Shell, no Blazor, no web view
  ([0003](docs/decisions/0003-native-maui-xaml-renderer.md)).
- Works with a Claude token first: the subscription token, then an API key. Every model
  call goes through an agent-turn provider interface, so another provider (Amazon
  Bedrock) is a new adapter and no core change. The first adapter drives the installed
  Claude Code CLI ([0006](docs/decisions/0006-provider-interface-claude-code-cli-first.md)).
- Slice 2a, amending 0006: Bash is not offered until 2b; an untested CLI version is blocked,
  with "Use this version anyway" per pinned binary once the preflight passes
  ([0020](docs/decisions/0020-slice-2a-spawn-contract-pin-and-preflight.md), points 2 and 6).
- Agents, skills, workflows, schedules and connections (without secrets) are Saffron's
  own files under `.saffron/` in a project and `~/.saffron/` for every project. Threads
  and events are a SQLite database in the OS app-data folder. Saffron does not read or
  write `.claude/`, `.mcp.json` or any other tool's files to find definitions; import and
  export are the only bridges ([0005](docs/decisions/0005-app-data-sqlite-and-saffron-files.md)).
- Secrets live only in the OS keychain, through `ISecretStore`, with no fallback
  ([0007](docs/decisions/0007-secrets-keychain-store.md)).
- The engine runs in the app process in UI-free assemblies. The agent runtime sees one
  MCP server, `saffron-bridge`, backed by an in-app hub that gates every tool. No
  listening port ([0008](docs/decisions/0008-process-boundaries.md)).
- Workflows have names, are shown top to bottom, and are YAML files built from agent,
  loop, if, gate, run, publish, call and report blocks. An agent declares the JSON it
  returns; the UI and conditions read only that
  ([0010](docs/decisions/0010-workflow-format-v1.md)).
- Thread states, `needs_you` reasons and event kinds; a cap on working threads with a
  Queued state; a thread copies its workflow, agents and skills when it starts
  ([0011](docs/decisions/0011-thread-model.md)).
- The app runs git itself and takes shadow snapshots. Agents never commit or push.
  Nothing is committed, pushed or opened as a pull request without the user approving
  it ([0012](docs/decisions/0012-git-snapshots-and-publish.md)).
- Terminal: a pseudo-terminal driven from .NET with a native view; command tabs are an
  ANSI log view ([0013](docs/decisions/0013-terminal.md)).
- Gmail and MCP servers are connections an agent can be given. Google Calendar, GitHub
  and stdio MCP servers are in scope too. A workflow can run on a local cron schedule;
  there is no always-on watcher
  ([0016](docs/decisions/0016-schedules-replace-no-inbox-watching.md)).
- The side panel has a Scratchpad for threads with no project folder.
- An email is never sent without the user approving the exact text.
- Layout follows the T3 Code model (projects, threads, diff, terminal). Visual
  language follows Squirrel Notes: 56px rail, library-style side panel, Geist for
  text, Geist Mono only for literal things (paths, commands, model names, counts),
  semantic colour roles per theme and never a raw hex in a component. Colours are
  generated from `tokens.css`; UI work is checked against `docs/design/reference/`
  ([0015](docs/decisions/0015-design-fidelity.md)).
- Performance budgets are targets, fixed after spike S2
  ([0017](docs/decisions/0017-performance-budgets.md)).
- Releases are unsigned builds on GitHub with an in-app update check
  ([0009](docs/decisions/0009-packaging-and-updates.md)).
- Slice 2 is built in four parts: tools, permissions, projects, snapshots and diff
  ([0019](docs/decisions/0019-slice-2-in-four-parts.md)).
- Saffron runs every agent command in its own sandbox, through one `run` tool for every provider;
  the CLI's Bash and sandbox are not relied on. Linux uses bwrap and libseccomp; macOS and Windows
  commands are paused; built as slice 2e ([0038](docs/decisions/0038-saffron-runs-commands-in-its-own-sandbox.md),
  proposal 0002, spike S10).
- No Flatpak target: Linux releases are AppImage and `.deb` ([0039](docs/decisions/0039-drop-the-flatpak-target.md)).

## Open

- Offering the subscription-token path in a public build: deferred by the owner (R-006).
- Slice 2a, pending the owner's review: the interim spawn contract, binary pin and preflight
  (rest of [0020](docs/decisions/0020-slice-2a-spawn-contract-pin-and-preflight.md), amends
  0006); tool calls recorded on arrival, the Failed card and Retry
  ([0021](docs/decisions/0021-slice-2a-tool-calls-failure-and-retry.md), amends 0011);
  blobs per thread ([0022](docs/decisions/0022-blobs-per-thread.md), amends 0005).
- Slice 2b, pending the owner's review: the spawn contract ([0023](docs/decisions/0023-slice-2b-spawn-contract.md),
  supersedes 0020 points 1 to 3), the bridge and hub ([0024](docs/decisions/0024-bridge-and-hub-protocol.md),
  refines 0008), permissions and exact Always allow ([0025](docs/decisions/0025-slice-2b-permissions-and-approval.md),
  amends 0011, supersedes 0021 point 1), and the R-030 exception ([0026](docs/decisions/0026-exception-r-030-exact-always-allow.md)).
- Slice 2c, pending the owner's review: projects and worktrees ([0027](docs/decisions/0027-projects-and-worktrees.md),
  amends 0005, 0011), Saffron's git ([0028](docs/decisions/0028-saffron-runs-git-against-untrusted-repositories.md),
  refines 0012), contract 8 and the canary ([0029](docs/decisions/0029-slice-2c-spawn-contract-and-isolation-canary.md),
  supersedes 0023 in part, amends 0020), the git guard ([0030](docs/decisions/0030-git-guard-refuses-commit-and-publish.md),
  amends 0025); owner items Z-1, Z-3, R-042, V2c-18, V2c-19.
- Slice 2d, pending the owner's review: O-1, snapshots in Saffron's own store per thread, not in the
  user's repository ([0031](docs/decisions/0031-snapshots-live-in-saffrons-own-store-per-thread.md),
  amends 0012, 0005); how a snapshot is made and when ([0032](docs/decisions/0032-how-a-snapshot-is-made-and-when.md),
  amends 0028, 0012, 0011, 0029); the diff and its bounds ([0033](docs/decisions/0033-the-diff-and-its-bounds.md));
  the record and retention ([0034](docs/decisions/0034-the-snapshot-record-and-retention.md),
  amends 0005, 0011); the panel as built ([0035](docs/decisions/0035-the-changes-panel-as-built.md),
  DQ-65 to DQ-85 pending); the exception for R-051, R-052 and R-046, confirmed by infosec's re-audit, not accepted by the owner
  ([0036](docs/decisions/0036-exception-slice-2d-residual-security-risks.md)).
- Slice 2e, pending the owner's review: the run tool, the sandbox policy and the self-test
  ([0040](docs/decisions/0040-the-run-tool-the-sandbox-policy-and-the-self-test.md), amends 0025, 0030, supersedes 0023
  point 7), spawn contract 9 ([0041](docs/decisions/0041-spawn-contract-9.md), amends 0023, 0029); P-4, P-5, P-6, P-8.
- The design answers of 2026-12-01, pending the owner's review: what they change outside the UI
  ([0037](docs/decisions/0037-applying-the-2026-12-01-design-answers.md), amends 0011, 0021, 0025, 0027, 0030).
- Slice 2e, the command sandbox ([proposal 0002](docs/proposals/0002-saffron-owned-command-sandbox.md)):
  P-4, P-5, P-6 and P-8 taken as recommended, pending confirmation; checks C-1 to C-7; risk R-054.
- From the design pass, not confirmed: the missed-run policy for schedules, where
  Schedules sits in the navigation, and the design gaps DQ-1 to DQ-11 in the plan's
  section 14.

## Rules that hold from the start

- C# with nullable reference types on and warnings as errors. No `dynamic` without a
  comment saying why. Every project is AOT-compatible: compiled bindings,
  source-generated JSON, regex and logging.
- There is no web view. The one allowed exception is the shell tab if spike S7 fails
  ([0013](docs/decisions/0013-terminal.md)); JavaScript there follows the typescript
  overlay.
- UI code (pages, views, view models, components) never touches the filesystem, git,
  child processes or the network directly. `Saffron.UI` references `Saffron.Contracts`
  only; the build fails otherwise.
- Nothing but applying batched view-state deltas runs on the UI thread.
- A provider adapter is the only place a vendor SDK, CLI flag or model id may appear.
- Never log a token, a credential, an email body or a terminal's contents; nor task
  text, tool input or output, or file contents.
- In Claude Code, do not `cd`. Use absolute paths: `git -C <repo>`,
  `dotnet build <path>`, `dotnet test <path>`.
- Build in slices that each end in something that runs. First slice: the app shell
  (rail, side panel, empty thread) and one single-agent thread streaming against a
  Claude token, with the event log underneath.

## Overrides of the shared rules

Full table and reasons: [0014](docs/decisions/0014-tool-choices-and-rule-overrides.md).

- Tools: Serilog, xUnit, NSubstitute, Shouldly (not FluentAssertions).
- Tests run the engine against a real SQLite file and a fake provider; there is no
  `WebApplicationFactory` or Testcontainers.
- Logs are configured in code. The correlation fields are `threadId`, `runId` and
  `stepExecutionId`. 14 daily files.
- Migrations are numbered SQL scripts; a copy of the database taken first is the rollback.
- The 5 s HTTP timeout holds for ordinary calls. A model stream has a connect timeout
  and an idle timeout.
- Visual regression against the frames is required evidence for UI work, not a
  "snapshot test". The design check uses the 1440x900 design size and the minimum
  window size, not 375/768/1440 px or a 320 px reflow. Accessibility is checked
  through MAUI semantic properties and keyboard operation.
- Where the shared agent files speak of controllers, API clients, `npm`, `.env` files
  or web markup, apply the intent to a local desktop app.

## Process

- The plan is approved. A change to it goes in `docs/decisions/` as a short record,
  with one line here.
- Only three kinds of decision go to the owner: security exceptions, changes to a settled
  decision, and user-visible behaviour or data leaving the machine. Everything else is decided
  and recorded "accepted on record" ([0042](docs/decisions/0042-what-comes-to-the-owner.md)).
- Keep this file small. Detail belongs in `docs/`, with a link from here.
- Proposals go in `docs/proposals/NNNN-title.md`, feature briefs in `docs/features/`,
  UI design plans in `docs/design/` beside the handoff.
- Process documents: `docs/corrections-log.md`, `docs/risk-register.md`,
  `docs/privacy/` (rules in `.claude/RULES.md`).

| Setting | Value |
|---|---|
| CI on pull requests | GitHub Actions, `.github/workflows/ci.yml`: written, not yet run ([docs/ci.md](docs/ci.md)). Until its first green run, a local report of the commands below is required |
| Commands run before a PR | With `R` the repository path: `dotnet restore $R/Saffron.slnx --locked-mode`, `dotnet build $R/Saffron.slnx --no-restore` (warnings are errors), `dotnet test --solution $R/Saffron.slnx --no-build`, `dotnet format $R/Saffron.slnx --verify-no-changes --no-restore`, `node --test $R/scripts/__tests__/privacy-screening.test.mjs`, and for UI work `$R/scripts/fidelity/check-geometry.sh <empty dir>` |
| Issue tracking | GitHub issues (no Jira) |
| Privacy adoption point | Feature docs and proposals from 0001 |
| Privacy and risk decisions | Gareth Hughes |
| Privacy guard | `scripts/__tests__/privacy-screening.test.mjs` (name the file; a directory argument fails on current Node) |
| Data classes | `public` / `internal` / `confidential` / `pii` |
| Changelog | `CHANGELOG.md`, 300 characters per entry |

## Posture

Runs entirely on the user's machine: no cloud, IaC or hosted backend. No telemetry.
Local logs in the app-data folder, 14 daily files. No compliance framework. Releases on
GitHub for Linux, macOS and Windows, unsigned; signing is not planned
([0009](docs/decisions/0009-packaging-and-updates.md)). Detail:
`docs/engineering-posture.md`.

## Not set up yet

- CI has never run; the Windows and Mac Catalyst head (`src/Saffron.App`) has never been
  built, and its two lockfiles come from the first CI run ([docs/ci.md](docs/ci.md)).
- The fidelity suite compares element boxes only; colour sampling and the pixel diff
  ([0015](docs/decisions/0015-design-fidelity.md)) are not built.
- .NET SDK 11 on every dev machine and CI image; the `maui` workload on macOS and
  Windows only.
- Native AOT needs clang (or gcc) and zlib headers.
- Commands need `bubblewrap` and `libseccomp2` on Linux ([docs/ci.md](docs/ci.md)); no root or AppArmor change.

## Where code goes

- `src/Saffron.UI` references `Saffron.Contracts` only. Three guards hold it: a build
  error in its project file, `BannedSymbols.txt`, and `tests/Saffron.Architecture.Tests`.
- `src/Saffron.Git` (references `Saffron.Core` only) is the only place git arguments appear
  (feature 0004, D-6); `GitArgumentsTests` holds it.
- A thread's snapshots live only in `<data>/snapshots/<thread>/` (Saffron's own store; nothing of
  a snapshot is written into a user's repository). Snapshot and diff logic is `src/Saffron.Git` (git)
  and `src/Saffron.Core/Changes` (engine)
  ([0031](docs/decisions/0031-snapshots-live-in-saffrons-own-store-per-thread.md), pending review).
- Colour comes only from `src/Saffron.UI/Design/Generated` (built from `tokens.css` by
  `tools/Saffron.Tokens.Generator`), sizes only from `Metrics`, fonts only from
  `TextStyles`. A raw colour in C# or XAML fails the build.
- GTK4 backend workarounds live in `src/Saffron.Platform.Linux`, one named file per gap
  ([its README](src/Saffron.Platform.Linux/README.md)); the heads are the composition
  roots and the only projects that see both UI and platform code.
- The app icon comes only from `docs/design/icon/saffron-icon-dark.svg`, through
  `scripts/assets/generate-linux-icons.py`; its outputs are never edited by hand. The app
  never writes a desktop entry itself; `scripts/dev/install-desktop-entry.sh` gives a dev
  build one.
- A button with content is a `ContentButton`. Its hover, pressed, focus and disabled
  looks follow the designer's states table (`ButtonStates`, delta 2026-12-01 item 1); a
  variant whose content draws its own fill swaps it from `ContentButton.PointerState`.
- `src/Saffron.Sandbox` (references `Saffron.Core` only) is the only place bwrap arguments and seccomp rules appear;
  `SandboxPlacementTests` holds it. Core's `Commands` runs a command through `ICommandSandbox`.
- A dialog is a `DialogRequest` shown through `DialogPresenter`, drawn in the window; a
  chip list is a `Popover` (both in `src/Saffron.UI/Controls`).
