# Saffron

A desktop app for running coding agents and multi-step workflows against your project folders.

**Status: design only.** Nothing is built yet. This repository holds the design handoff and the instructions agents work from.

## The idea

- **Projects and threads.** Open a folder as a project. Each task is a thread, in its own git worktree if you want one. A Scratchpad holds threads that need no folder.
- **Agents and workflows.** A thread runs one agent, or a named workflow such as Architect, Developer, Reviewer that loops until the reviewer approves.
- **You stay in control.** Agents ask before risky commands, workflows stop when review rounds run out, and nothing is committed or emailed without you.
- **Self-contained.** Agents, skills, workflows and connections (Gmail, MCP servers) are managed in the app, with import and export.
- **Providers.** Works with a Claude token first. Other providers, such as Amazon Bedrock, plug in behind one interface later.

## Where things are

| Path | What it is |
|---|---|
| `docs/design/README.md` | The design handoff: decisions, open proposals, and every screen with its build notes |
| `docs/design/*.dc.html` | One file per screen, as design source to read |
| `docs/design/tokens.css` | Colour roles for the Dark, Default Light and Flexoki Dark themes |
| `docs/engineering-posture.md` | Stack, distribution, observability and security answers, most still to confirm |
| `docs/proposals/`, `docs/decisions/`, `docs/features/` | Proposals, decision records, feature briefs |
| `docs/privacy/`, `docs/risk-register.md`, `docs/corrections-log.md` | Process documents |
| `AGENTS.md` | Instructions for coding agents |
| `CLAUDE.md` | Imports `AGENTS.md` for Claude Code |

## Starting the build

Ask the architect agent for a plan against `docs/design/README.md` and `AGENTS.md`. The suggested first slice is the app shell and a single-agent thread streaming against a Claude token.

## Credits

The layout takes its model from T3 Code. The visual language borrows from Squirrel Notes.
# saffron
