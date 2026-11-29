# Saffron

A desktop app for running coding agents and multi-step workflows against your project folders.

**Status: planned, not built.** The architecture plan was approved on 2026-11-30. No application code exists yet; spikes come first, then the first slice.

## The idea

- **Projects and threads.** Open a folder as a project. Each task is a thread, in its own git worktree if you want one. A Scratchpad holds threads that need no folder.
- **Agents and workflows.** A thread runs one agent, or a named workflow such as Architect, Developer, Reviewer that loops until the reviewer approves.
- **You stay in control.** Agents ask before risky commands, workflows stop when review rounds run out, and nothing is committed, pushed or emailed without you.
- **Yours to check in.** Agents, skills, workflows, schedules and connections (Gmail, MCP servers, without their secrets) are plain files under `.saffron/` in your project. Thread history stays on your machine, outside the project. Import and export bring definitions in from other tools.
- **Providers.** Works with a Claude token first. Other providers, such as Amazon Bedrock, plug in behind one interface later.

## How it is built

.NET 11 and .NET MAUI, drawn natively: Windows, macOS (Mac Catalyst) and Linux (the experimental GTK4 backend). Detail is in the plan and the decision records.

## Where things are

| Path | What it is |
|---|---|
| `docs/proposals/0001-architecture-plan.md` | The approved architecture plan, with the spikes and the build order |
| `docs/decisions/` | Decision records; `README.md` is the index |
| `docs/design/README.md` | The design handoff: every screen with its build notes |
| `docs/design/*.dc.html` | One file per screen, as design source to read |
| `docs/design/tokens.css` | Colour roles for the Dark, Default Light and Flexoki Dark themes |
| `docs/design/reference/` | A render of every frame in each theme, with element boxes |
| `docs/engineering-posture.md` | Stack, distribution, observability and security answers |
| `docs/features/` | Feature briefs |
| `docs/privacy/`, `docs/risk-register.md`, `docs/corrections-log.md` | Process documents |
| `AGENTS.md` | Instructions for coding agents |
| `CLAUDE.md` | Imports `AGENTS.md` for Claude Code |

## Credits

The layout takes its model from T3 Code. The visual language borrows from Squirrel Notes.
