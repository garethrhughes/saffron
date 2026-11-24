# Saffron design handoff

Saffron is a desktop app (Electron) for running coding agents and multi-step workflows against project folders. These files are the design, exported from the design canvas on 2026-11-25. Read this file first, then open the frame you are building.

## What is in this folder

- `*.dc.html`: one file per screen. Plain HTML with inline styles, so sizes, spacing and colours can be read straight from the markup. The `{{theme}}` hole and the small script at the bottom of each file belong to the design tool and are not app code.
- `canvas.json`: the canvas index. It lists every frame, its title and page, and holds the build notes as `notes`.
- `tokens.css`: the colour roles for the three themes drawn (Dark, Default Light, Flexoki Dark).

The frames do not render on their own: they load a `support.js` runtime that is not included here. Treat them as source to read, not pages to open.

## Decisions already made

- Electron app. It works with a Claude token first. Model access sits behind a provider interface so others (Amazon Bedrock) can be added later without touching core.
- Layout follows T3 Code's model: projects and threads in a side panel, one thread in the middle, a diff panel beside it, a terminal drawer below.
- Look and structure borrow from Squirrel Notes: a 56px rail, a library-style side panel, Geist for text and Geist Mono only for literal things (paths, commands, models, counts), semantic colour roles per theme.
- Agents, skills, workflows and connections are all kept inside the app. Nothing is read from or written to `.claude/` or the project. Import and export are the only bridges.
- Workflows have names (for example "Feature build") and are drawn top to bottom.
- Gmail and MCP servers are connections an agent can be given. There is no inbox watching and no Inboxes group.
- The side panel has a Scratchpad for threads with no project folder.
- Nothing is sent by email without the user approving the exact text.

## Proposed, not yet confirmed

These come from the designer, not from the product owner. Check before building on them.

- The app runs git itself, and finishing a workflow never commits.
- A cap on threads running at once, with a Queued state.
- A thread takes a copy of its workflow when it starts.
- The thread states and event log on the reference frame (`WsStates.dc.html`).
- Terminal plumbing: node-pty in the main process, xterm.js in the window.
- Example content (the provider-interface task, file paths, the email, model per agent, the `ci-local` skill, the workflow definition format) is illustrative.

## Screens and build notes

### Screens

**1 Workspace: projects, threads and the diff** (`Main.dc.html`)

**2 Workflows: Architect, Developer, Reviewer loop** (`Workflows.dc.html`)

**3 Agents and skills** (`Agents.dc.html`)

**4 Settings: providers** (`Providers.dc.html`)

**5 Workspace: replying to an email** (`Email.dc.html`)

**6 Settings: connections and MCP servers** (`Connections.dc.html`)

**7 Skills: manage and import** (`Skills.dc.html`)

### Workspace flows

**A New thread** (`WsNew.dc.html`)
- The thread record is created when the first message is sent, not when this empty thread opens. Keep the half-written task as a draft per project, so switching away doesn't lose it.
- "New worktree" runs git worktree add under the app's data folder, on a new branch from the base shown. "My checkout" works in the folder as it is. Deleting a thread offers to remove its worktree.
- Sending copies the chosen workflow into the thread. The chips on and under the composer hold what the thread starts with: workflow or single agent, permissions, provider, where it runs, worktree and base branch. Picking Scratchpad in place of a project hides the worktree and branch pickers: the thread gets its own empty folder in the app's data and no git. If the running-thread limit is reached, the thread starts as queued and the line under the composer says so.

**B An agent asks before running a command** (`WsApproval.dc.html`)
- A request carries the tool, its exact input, the agent's reason, and which permission rule caught it. The step is paused, not ended.
- Three answers. Allow once. Always allow stores a rule on this thread only (here, commands starting npm install). Deny goes back to the agent as a refusal, with your note if you type one in the composer.
- Raising a request sets the thread to needs_you, shows the diamond in the side panel and on All threads, and sends a system notification. There is no timeout: it waits.

**C A run stops, with the terminal open** (`WsFailed.dc.html`)
- Two kinds of failure. A command that exits non-zero is an ordinary tool result the agent reads and acts on. This card is the other kind: the run itself broke. Only that sets the thread to failed.
- Retry replays from the last saved event, so tool calls that finished are not run twice. Switch provider retries the same step elsewhere; hide it when only one provider is connected.
- One shell per thread, started in its worktree and kept alive while the drawer is closed. Each command an agent runs gets its own read-only tab. "Send output to thread" adds that tab's text as a message.

**D Review rounds run out** (`WsRounds.dc.html`)
- Shown when a loop reaches max_rounds and the workflow says to ask. The thread is needs_you with the reason rounds_exhausted.
- One more round raises the limit by one for this thread. Accept as it is leaves the loop as if approved and records that you overrode the reviewer. Take over opens the shell and keeps the thread paused. Stop ends it.
- Earlier rounds collapse into one row so the open finding stays in view. Expanding the row shows them in full.

**E Finished: commit and pull request** (`WsDone.dc.html`)
- Finishing a workflow never commits. The right panel switches from Diff to Commit, and its file list is every change the thread made.
- The app runs git itself, with your own git identity and credentials, never the agent. The message is drafted by one small model call over the diff. Opening a pull request needs the GitHub connection; without it the switch is off and says why.
- "Run another workflow" keeps the thread and its worktree, and starts a fresh copy of the chosen workflow at step 1 with the history as context.

**F All threads** (`WsAll.dc.html`)
- This is what opens at launch and whenever no thread is selected. The groups always come in this order, and an empty group is hidden.
- The limit on running threads is a setting. Threads over it wait in Queued, oldest first. Start now runs one over the limit, once.
- Each row's button is the single most useful next move for its state: Review, Retry, Open or Start now. Clicking anywhere else on the row opens the thread.

**G Reference: thread states and data** (`WsStates.dc.html`)
- The plain working state is screen 1 and the email thread is screen 5, both on the Screens page. The email's "You approve" stop is needs_you with the reason held_send.
- Every status mark in the app comes from this table. needs_you always uses the diamond, whatever the reason, so one glance at the side panel shows what is waiting on you.

**H Terminal: your shell and agent commands** (`WsTerminal.dc.html`)
- Two kinds of tab. A shell tab is yours: a real pseudo-terminal (node-pty in Electron's main process, xterm.js in the window, bytes over IPC) running your login shell in the thread's worktree. A command tab belongs to an agent: every Bash tool call is its own child process, its output streamed into a read-only tab and saved in the thread's event log. Agents never type into your shell.
- Lifetime. Terminals belong to the thread, not the drawer. Closing the drawer or switching threads leaves them running; deleting the thread or quitting the app ends them. Keep a capped scrollback per tab. A command tab can be reopened later from its row in the thread. A long-running agent command, like a dev server, is a background task with a Stop button and counts in "1 running".
- Into the thread. Select text and Send selection, or send a whole tab. It attaches to your next message; nothing is sent on its own. Agent commands still pass through the thread's permission mode first, so a command tab can sit at "waiting for you". "Run again in my shell" copies the command into your shell tab without running it. A scratchpad thread opens its shell in the thread's own folder.
