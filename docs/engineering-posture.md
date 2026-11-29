# Engineering posture

The answers the project-bootstrap interview asks for, as far as they can be read from
`AGENTS.md`, the design handoff and the owner's answers (2026-11-25). Every row is marked:

- **From AGENTS.md** or **From the handoff**: restated from those files, which win if
  this file disagrees.
- **Owner**: answered by the owner.
- **To confirm**: inferred, waiting for the owner.
- **Open (architect)**: one of the open decisions in `AGENTS.md`; the architect's plan
  proposes it and the owner approves it.

When the owner answers a row, record the answer in `AGENTS.md` (one line) or in
`docs/decisions/`, and update the row here.

## Application stack

| Concern | Answer | Status |
|---|---|---|
| Shell | .NET MAUI on .NET 10+; Linux on the experimental GTK4 backend (ADR 0002, R-001) | From AGENTS.md (settled) |
| Language | C#, nullable on, warnings as errors (ADR 0001) | From AGENTS.md (rule) |
| Renderer framework, state management | MAUI XAML or Blazor Hybrid; must work on GTK4 | Open (architect) |
| Local store for threads, events, agents, skills, workflows, connections | — | Open (architect) |
| Agent runtime behind the Anthropic provider | — | Open (architect) |
| Secrets | System keychain; mechanism not chosen | From AGENTS.md; mechanism open (architect) |
| Process boundaries | UI code reaches the filesystem, git, processes and network only through typed application services | Rule from AGENTS.md; detail open (architect) |
| Terminal | A .NET pseudo-terminal; view depends on the renderer | From the handoff (proposed), revised for MAUI |
| Test runner, analyzers, formatter | The dotnet overlay's defaults (xUnit, FluentAssertions, NSubstitute; `dotnet format`) would fit, but none is chosen | To confirm, in the architect's plan |
| Logging library | — (Serilog is the overlay default) | To confirm, in the architect's plan |
| Backend, database server, HTTP API | None: there is no server. The profile's NestJS, PostgreSQL, TypeORM, JWT and Swagger defaults do not apply | Owner |

## Infrastructure and distribution

| Concern | Answer | Status |
|---|---|---|
| Cloud, IaC, IaC state | None: a local desktop app with no hosted backend, so no `infra/` | Owner |
| Platforms | Linux, macOS and Windows | Owner |
| Packaging, signing, notarisation, auto-update | Signed eventually, the same way as the Squirrel Notes desktop builds; tooling open | Owner (signing); tooling open (architect) |
| Release channel | GitHub only | Owner |
| CI | GitHub Actions on pull requests; standard tests must pass. Not set up yet | Owner |
| Issue tracking | GitHub issues; no Jira | Owner |
| Task runner | `dotnet` CLI against the solution file (no Makefile) would be the smallest fit | Open (architect's plan) |
| Local dev | No Docker; .NET 10 SDK, MAUI workload, GTK 4 and WebKitGTK 6 on Linux; Node only for the privacy guard | To confirm |

## Observability

| Concern | Answer | Status |
|---|---|---|
| Logs | Local log files in the OS default location with default retention, never holding a token, credential, email body or terminal contents (an AGENTS.md rule). Format open | Owner (location, retention) |
| Telemetry, crash reporting, analytics | None for now. Adding any later sends data off the machine and needs a privacy screening and owner approval | Owner |
| Metrics, tracing, alerting | None: no hosted service to watch | Owner |
| Diagnostics for the user | The thread event log is the user-facing record of a run | From the handoff |

## Security and compliance

| Concern | Answer | Status |
|---|---|---|
| Compliance framework | None | Owner |
| Data classification | `public` / `internal` / `confidential` / `pii`, the skillset default | Owner |
| Encryption at rest | Secrets in the system keychain. Everything else in the app data folder, protected by the OS user account and disk encryption | To confirm |
| Encryption in transit | TLS for every provider and connection call | To confirm |
| Auth | No Saffron account. The user signs in to each provider and connection | From the handoff |
| Network exposure | No listening ports. An MCP server over `http` is an outbound client connection | To confirm |
| Vulnerability scanning | `dotnet list package --vulnerable`, Dependabot or similar once a solution exists; if Blazor Hybrid is used, a CSP and no untrusted content in the web view | To confirm, in the architect's plan |
| Audit trail | The thread event log records approvals, denials, overrides ("Accept as it is") and sends | From the handoff (proposed) |
| Agent command safety | Every agent tool call passes the thread's permission mode; requests wait with no timeout | From the handoff |
| Changelog | `CHANGELOG.md`, 300 characters per entry | Owner |
| Privacy guard (`node --test`) | `scripts/__tests__/privacy-screening.test.mjs`, adoption point 0001 | Owner |

## External integrations

From the handoff. Which of these the first slices need is for the architect's plan.

| Integration | Purpose | Auth | Status |
|---|---|---|---|
| Anthropic | Model calls (opus, sonnet, haiku) | Claude token in the keychain | Settled (first provider) |
| Amazon Bedrock | Second provider | AWS profile and region | Later; drawn, not built |
| GitHub | Opening a pull request after a workflow finishes | GitHub sign-in | Owner: in scope |
| Gmail | An agent can read, draft, send (only after approval), archive, delete, each gated Off / Ask me / Allow | Google sign-in | Settled as a connection; owner: in scope |
| Google Calendar | Listed on the Connections frame | Google sign-in | Owner: in scope |
| MCP servers | stdio or http; environment values kept in the keychain | Per server | Settled as a connection; owner: stdio in scope |
| git | Worktrees, commit, run by the app with the user's identity and credentials | The user's own git setup | From the handoff (proposed) |

Rate limits and quotas for each provider are not recorded yet.

## Domain

From the handoff; data classes approved by the owner.

| Entity | Suggested class | Note |
|---|---|---|
| Project (a folder) | internal | Paths can name people or clients |
| Thread, draft | confidential | Holds the task text and the run's history |
| Event (event log) | confidential | Tool inputs and outputs, command output, approvals |
| Terminal tab, scrollback | confidential | Never logged (AGENTS.md rule) |
| Agent, skill, workflow | internal | Workflow copied into the thread at start (proposed) |
| Connection | confidential | Credentials in the keychain, never in the store |
| Provider settings | internal | Token in the keychain |
| Email (read, drafted, sent) | pii | Never logged; never sent without exact-text approval |
| Permission rule ("Always allow" on a thread) | internal | |

## Edge cases from the handoff

- A command that exits non-zero is a tool result, not a failed thread. Only a broken
  run (provider error, lost connection, crashed process) sets `failed`.
- Retry replays from the last saved event, so finished tool calls are not run twice.
- A thread record is created on the first message; the draft is kept per project.
- Approval requests have no timeout; the thread waits in `needs_you`.
- Terminals belong to the thread and outlive the drawer; deleting the thread or
  quitting the app ends them. Scrollback is capped.
- A Scratchpad thread gets its own empty folder in the app's data and no git.
- Switch provider is hidden when only one provider is connected.
