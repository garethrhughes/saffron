# AGENTS.md — Saffron

This file is the project's instructions for every coding agent. Claude Code loads it
through `CLAUDE.md`, which is only the import `@AGENTS.md`; edit this file, never
`CLAUDE.md`.

## Active Skillset: typescript

Agents follow `.claude/RULES.md` plus the `typescript` overlay, `.claude/rules/typescript.md`.
Its TypeScript conventions apply. Its NestJS, Next.js and TypeORM sections do not:
Saffron has no server. Its tool choices (pino, Vitest, ESLint, Prettier) are defaults
until the architect's plan picks them. This file wins where they differ.

## Status

Nothing is built yet. The repository holds the design handoff in `docs/design/` and
these instructions. The first job is an architecture plan, not code.

## What Saffron is

A desktop app for running coding agents and multi-step workflows against project
folders. One window: projects and threads in a side panel, one thread in the middle,
a diff panel beside it, a terminal drawer below. A thread runs either one agent or a
named workflow such as Architect, Developer, Reviewer with a review loop.

## Read before deciding

1. `docs/design/README.md`: the handoff. Decisions, open proposals, and every screen
   with its build notes.
2. The frame for the screen in hand, `docs/design/<Name>.dc.html`. It is plain HTML
   with inline styles: read sizes, spacing and colours from it, do not round them.
3. `docs/design/WsStates.dc.html`: thread states, what a thread stores, the event log.
4. `docs/design/tokens.css`: the colour roles for the three themes.

The `.dc.html` files are design source. Do not import them, run them, or copy their
`{{theme}}` holes and bottom script into the app.

## Settled decisions

Do not revisit these without the owner saying so.

- Electron desktop app.
- Works with a Claude token first. Every model call goes through a provider
  interface so another provider (Amazon Bedrock) is a new adapter and no core change.
- Agents, skills, workflows and connections live inside the app. Saffron does not
  read or write `.claude/`, `.mcp.json` or anything else in a project to find them.
  Import and export are the only bridges.
- Workflows have names and are shown top to bottom.
- Gmail and MCP servers are connections an agent can be given. No inbox watching.
  Google Calendar, GitHub and stdio MCP servers are in scope too.
- The side panel has a Scratchpad for threads with no project folder.
- An email is never sent without the user approving the exact text.
- Layout follows the T3 Code model (projects, threads, diff, terminal). Visual
  language follows Squirrel Notes: 56px rail, library-style side panel, Geist for
  text, Geist Mono only for literal things (paths, commands, model names, counts),
  semantic colour roles per theme and never a raw hex in a component.

## Proposed, not settled

These come from the design pass. Confirm with the owner, or raise a decision, before
building on them.

- The app runs git itself; finishing a workflow never commits.
- A cap on threads running at once, with a Queued state.
- A thread takes a copy of its workflow when it starts.
- The thread states and event kinds on the reference frame.
- Terminal: node-pty in the main process, xterm.js in the window.
- The workflow definition format shown on the Workflows frame.

## Open decisions for the architect

- Renderer framework and state management.
- Where app data lives on disk and in what store (threads, events, agents, skills,
  workflows, connections).
- How an agent run is driven: which SDK or CLI sits behind the Anthropic provider,
  and what the provider interface has to expose for it.
- Secrets: the Claude token and connection credentials belong in the system
  keychain, never in a file or a log. Pick the mechanism.
- Process boundaries: what runs in the main process, what the window may call.
- Packaging and updates for Linux, macOS and Windows.

## Rules that hold from the start

- TypeScript throughout. No `any` without a comment saying why.
- The window never touches the filesystem, git, child processes or the network
  directly. It asks the main process over a typed IPC surface.
- A provider adapter is the only place a vendor SDK or model id may appear.
- Never log a token, a credential, an email body or a terminal's contents.
- In Claude Code, do not `cd`. Use absolute paths: `git -C <repo>`,
  `npm --prefix <dir> run ...`.
- Build in slices that each end in something that runs. First slice: the app shell
  (rail, side panel, empty thread) and one single-agent thread streaming against a
  Claude token, with the event log underneath.

## Process

- Plan first. The architect writes a plan against the handoff; the owner approves it
  before any code.
- Decisions that change something above go in `docs/decisions/` as short records.
- Keep this file small. Detail belongs in `docs/`, with a link from here.
- Proposals go in `docs/proposals/NNNN-title.md`, feature briefs in `docs/features/`,
  UI design plans in `docs/design/` beside the handoff.
- Process documents: `docs/corrections-log.md`, `docs/risk-register.md`,
  `docs/privacy/` (rules in `.claude/RULES.md`).

| Setting | Value |
|---|---|
| CI on pull requests | GitHub Actions; standard tests must pass (not set up yet) |
| Commands run before a PR | The test suite, incl. `node --test scripts/__tests__/`; full list set with the package manifest |
| Issue tracking | GitHub issues (no Jira) |
| Privacy adoption point | Feature docs and proposals from 0001 |
| Privacy and risk decisions | Gareth Hughes |
| Privacy guard | `scripts/__tests__/privacy-screening.test.mjs` |
| Changelog | `CHANGELOG.md`, 300 characters per entry |

## Posture

Runs entirely on the user's machine: no cloud, IaC or hosted backend. No telemetry for
now. Local logs in the OS default location with default retention. No compliance
framework. Releases on GitHub for Linux, macOS and Windows, signed eventually as the
Squirrel Notes desktop builds are. Detail: `docs/engineering-posture.md`.

## Not set up yet

- The shared agent skillset (architect, developer, reviewer, infosec, design) is in
  `.claude/` and `.opencode/skills/`, not yet committed.
- No package manifest, no CI, no app tests (only the privacy guard).
