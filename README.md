# Saffron

A desktop app for running coding agents and multi-step workflows against your project folders.

**Status: the skeleton runs; nothing a user can do yet.** The architecture plan was approved on 2026-11-30. Slice 0 is in: the solution, the design tokens, fonts and metrics, and a Linux window that draws the top bar and the rail. Threads, agents and everything else start with slice 1.

## The idea

- **Projects and threads.** Open a folder as a project. Each task is a thread, in its own git worktree if you want one. A Scratchpad holds threads that need no folder.
- **Agents and workflows.** A thread runs one agent, or a named workflow such as Architect, Developer, Reviewer that loops until the reviewer approves.
- **You stay in control.** Agents ask before risky commands, workflows stop when review rounds run out, and nothing is committed, pushed or emailed without you.
- **Yours to check in.** Agents, skills, workflows, schedules and connections (Gmail, MCP servers, without their secrets) are plain files under `.saffron/` in your project. Thread history stays on your machine, outside the project. Import and export bring definitions in from other tools.
- **Providers.** Works with a Claude token first. Other providers, such as Amazon Bedrock, plug in behind one interface later.

## How it is built

.NET 11 and .NET MAUI, drawn natively: Windows, macOS (Mac Catalyst) and Linux (the experimental GTK4 backend). Detail is in the plan and the decision records.

## Build and run

Needs the .NET SDK that `global.json` pins (11.0.101). On Linux also GTK 4.14 or later, and no `maui` workload; on Windows and macOS the `maui` workload.

```bash
dotnet restore Saffron.slnx --locked-mode
dotnet build Saffron.slnx --no-restore
dotnet test --solution Saffron.slnx --no-build
dotnet src/Saffron.App.Linux/bin/Debug/net11.0/Saffron.dll   # Linux; add --theme light or --theme flexoki-dark
```

The Windows and Mac Catalyst head (`src/Saffron.App`) builds and opens on a Mac with Apple silicon (build `Saffron.Desktop.slnf` there); it can't run a turn or a command yet (proposal 0005). The checks CI runs, and how to run them locally, are in `docs/ci.md`.

## Where things are

| Path | What it is |
|---|---|
| `docs/proposals/0001-architecture-plan.md` | The approved architecture plan, with the spikes and the build order |
| `docs/decisions/` | Decision records; `README.md` is the index |
| `docs/design/README.md` | The design handoff: every screen with its build notes |
| `docs/design/*.dc.html` | One file per screen, as design source to read |
| `docs/design/tokens.css` | Colour roles for the Dark, Default Light and Flexoki Dark themes |
| `docs/design/reference/` | A render of every frame in each theme, with element boxes |
| `src/` | The app: `Saffron.Contracts`, `Saffron.Core`, `Saffron.Storage.Sqlite`, `Saffron.Providers.ClaudeCode`, `Saffron.Platform`, `Saffron.Platform.Linux`, `Saffron.UI`, and the two heads `Saffron.App.Linux` and `Saffron.App` |
| `tools/`, `tests/`, `scripts/fidelity/` | The token generator and geometry comparer, the test projects, and the headless fidelity checks |
| `assets/fonts/` | Geist and Geist Mono (SIL OFL 1.1) |
| `docs/ci.md` | What CI runs, how to run it locally, and what is still unverified |
| `docs/engineering-posture.md` | Stack, distribution, observability and security answers |
| `docs/features/` | Feature briefs |
| `docs/privacy/`, `docs/risk-register.md`, `docs/corrections-log.md` | Process documents |
| `AGENTS.md` | Instructions for coding agents |
| `CLAUDE.md` | Imports `AGENTS.md` for Claude Code |

## Credits

The layout takes its model from T3 Code. The visual language borrows from Squirrel Notes.
