# Engineering posture

The answers the project-bootstrap interview asks for. Updated 2026-11-30 after the owner
approved the architecture plan ([proposal 0001](proposals/0001-architecture-plan.md)). Every
row is marked:

- **Settled**: decided, with the ADR in `docs/decisions/`. `AGENTS.md` wins if this file
  disagrees.
- **Owner**: answered by the owner.
- **From the handoff**: restated from `docs/design/README.md`.
- **To confirm**: chosen by the architect or inferred, not yet put to the owner.
- **Open**: waiting on a spike or a decision.

When the owner answers a row, record the answer in `AGENTS.md` (one line) or in
`docs/decisions/`, and update the row here.

## Application stack

| Concern | Answer | Status |
|---|---|---|
| Shell | .NET MAUI on .NET 11; Linux on the experimental GTK4 backend as its own head project (R-001) | Settled (0002, 0004) |
| Language | C#, nullable on, warnings as errors, AOT-compatible | Settled (0001, 0017) |
| Renderer framework, state management | Native MAUI XAML, compiled bindings, `CommunityToolkit.Mvvm`; no Shell, no Blazor, no web view | Settled (0003); spikes S1, S2, S6 |
| Local store | SQLite (`Microsoft.Data.Sqlite`) in the OS app-data folder for threads and events; agents, skills, workflows, schedules and connections as files under `.saffron/` and `~/.saffron/` | Settled (0005) |
| Agent runtime behind the Anthropic provider | The installed Claude Code CLI as a child process, behind an agent-turn provider interface; subscription token first, API key second; C# SDK adapter later | Settled (0006); spike S3; D-4 open |
| Secrets | OS keychain through `ISecretStore`: macOS Keychain, Windows Credential Manager, Linux Secret Service. No fallback | Settled (0007); spikes S4, S5 |
| Process boundaries | Engine in the app process in UI-free assemblies; `Saffron.UI` references `Saffron.Contracts` only, enforced by the build; one `saffron-bridge` MCP helper and an in-app hub | Settled (0008); spike S4 |
| Terminal | A .NET pseudo-terminal with a native view; command tabs are an ANSI log view; xterm.js in a plain WebView only for the shell tab and only if spike S7 fails | Settled (0013) |
| Test runner, analyzers, formatter | xUnit, NSubstitute, Shouldly; `BannedApiAnalyzers`; `dotnet format` | Settled (0014) |
| Logging library | Serilog behind `ILogger<T>`, configured in code | Settled (0014) |
| Backend, database server, HTTP API | None: there is no server | Owner |

## Infrastructure and distribution

| Concern | Answer | Status |
|---|---|---|
| Cloud, IaC, IaC state | None: a local desktop app with no hosted backend, so no `infra/` | Owner |
| Platforms | Linux, macOS and Windows | Owner |
| Packaging, signing, notarisation, auto-update | AppImage and `.deb`, an unpackaged Windows installer, a `.dmg`. Unsigned, not notarised; no signing work planned. In-app update check against GitHub Releases; Velopack if spike S8 passes | Settled (0009). Owner on signing: "Leave as is for now" |
| Release channel | GitHub only | Owner |
| CI | GitHub Actions on pull requests; standard tests must pass. Not set up yet | Owner |
| Issue tracking | GitHub issues; no Jira | Owner |
| Task runner | `dotnet` CLI against the solution file (no Makefile) | To confirm |
| Local dev | No Docker. .NET 11 SDK. Linux: no `maui` workload (not supported there), GTK 4.12+, libsecret and a Secret Service provider; WebKitGTK not needed. macOS: the `maui` workload and Xcode. Windows: the `maui` workload. Everywhere: `git`, the Claude Code CLI, and Node for the privacy guard | Settled (0004, 0006, 0014) |

## Observability

| Concern | Answer | Status |
|---|---|---|
| Logs | Structured JSON files under `logs/` in the app-data folder, 14 daily files. Correlation fields `threadId`, `runId`, `stepExecutionId`. Never a token, credential, email body or terminal contents, nor task text, tool input or output, or file contents | Settled (0014); owner on retention: "Yes" |
| Telemetry, crash reporting, analytics | None. Adding any later sends data off the machine and needs a privacy screening and owner approval | Owner |
| Metrics, tracing, alerting | None: no hosted service to watch | Owner |
| Diagnostics for the user | The thread event log is the user-facing record of a run | Settled (0011) |
| Performance | Budgets in the plan's section 6 are targets, fixed after spike S2 on the owner's Linux dev machine (machine assumed, to confirm) | Settled (0017) |

## Security and compliance

| Concern | Answer | Status |
|---|---|---|
| Compliance framework | None | Owner |
| Data classification | `public` / `internal` / `confidential` / `pii`, the skillset default | Owner |
| Encryption at rest | Secrets in the OS keychain. Everything else in the app-data folder, protected by the OS user account and disk encryption; Saffron does not encrypt it (R-010) | Settled (0005, 0007) |
| Encryption in transit | TLS for every provider and connection call | To confirm |
| Auth | No Saffron account. The user signs in to each provider and connection | From the handoff |
| Network exposure | No listening ports. The bridge uses a user-only local pipe. An MCP server over `http` is an outbound client connection | Settled (0008) |
| Vulnerability scanning | `dotnet list package --vulnerable`, Dependabot or similar once a solution exists | To confirm |
| Audit trail | The thread event log records approvals, denials, overrides ("Accept as it is"), sends and publishes | Settled (0011) |
| Agent command safety | Every agent tool call passes the thread's permission rules through the hub; requests wait with no timeout; a tool an agent was not given is denied; agents may not commit or push (R-003) | Settled (0008, 0010, 0012) |
| Changelog | `CHANGELOG.md`, 300 characters per entry | Owner |
| Privacy guard | `node --test scripts/__tests__/privacy-screening.test.mjs` (name the file), adoption point 0001 | Owner; keeping it in Node is to confirm (0014) |

## External integrations

| Integration | Purpose | Auth | Status |
|---|---|---|---|
| Anthropic | Model calls (opus, sonnet, haiku), through the Claude Code CLI | Subscription token first, API key second, in the keychain | Settled (0006), slice 1 |
| Amazon Bedrock | Second provider | AWS profile and region | Later; drawn, not built |
| GitHub | Pushing a branch and opening a pull request, from the Commit panel or a `publish` block | GitHub sign-in | Owner: in scope; slice 5 |
| Gmail | An agent can read, draft, send (only after approval), archive, delete, each gated Off / Ask me / Allow | Google sign-in | Settled as a connection; slice 10 |
| Google Calendar | Listed on the Connections frame | Google sign-in | Owner: in scope; slice 10 |
| MCP servers | stdio or http, reached through Saffron's hub; environment values kept in the keychain | Per server | Settled as a connection (0008); slice 6 |
| git | Worktrees, shadow snapshots, commit, push; run by the app with the user's identity and credentials, never the agent | The user's own git setup | Settled (0012) |

Rate limits and quotas for each provider are not recorded yet.

## Domain

Data classes approved by the owner. Stores and deletion paths:
`docs/privacy/data-inventory.md`.

| Entity | Class | Note |
|---|---|---|
| Project (a folder) | internal | Paths can name people or clients |
| Thread, draft | confidential | Holds the task text and the run's history |
| Event (event log) | confidential | Tool inputs and outputs, command output, approvals |
| Step execution and its returned JSON | confidential | What status marks and conditions read |
| Terminal tab, scrollback | confidential | Never logged; scrollback in memory only |
| Agent, skill, workflow, schedule | internal | Files under `.saffron/`; copied into the thread at start |
| Report | confidential | A Markdown file per run under `.saffron/reports/` (R-011) |
| Connection | confidential | Definition in `.saffron/connections.yml`; credentials in the keychain only |
| Provider settings | internal | Token in the keychain |
| Email (read, drafted, sent) | pii | Never logged; never sent without exact-text approval |
| Permission rule ("Always allow" on a thread; `allow:` on an agent) | internal | |

## Edge cases from the handoff

- A command that exits non-zero is a tool result, not a failed thread. Only a broken
  run (provider error, lost connection, crashed process, agent output invalid twice) sets
  `failed`.
- Retry resumes from the last saved event, so finished tool calls are not run twice.
- A thread record is created on the first message; the draft is kept per project.
- Approval requests have no timeout; the thread waits in `needs_you`.
- Terminals belong to the thread and outlive the drawer; deleting the thread or
  quitting the app ends them. Scrollback is capped.
- A Scratchpad thread gets its own empty folder in the app's data and no git.
- Switch provider is hidden when only one provider is connected.
