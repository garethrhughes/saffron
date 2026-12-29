# Saffron design handoff

Saffron is a desktop app for running coding agents and multi-step workflows against project folders. These files are the design, exported from the design canvas. First export 2026-11-25; updated 2026-11-30, 2026-12-01, twice on 2026-12-07, 2026-12-08, 2026-12-14 and 2026-12-27. Read this file first, then open the frame you are building.

## Answered on 2026-12-29

DQ-486 to DQ-552, and DQ-440, DQ-441 and DQ-484 again, are answered in `DELTA-2026-12-29-first-run-and-approvals.md`. New screen: `ChangesWindow`, the changes in the whole window. New answer sheets: `AnsweredForYou` (a model that answers approvals), `Findings` and `RunAnswers`. No existing frame changed.

## Answered on 2026-12-28

DQ-412 to DQ-485, which building the answers brought up, are answered in `DELTA-2026-12-28-build-questions.md`. New answer sheet: `BuildAnswers`. Corrected: `ManyThreads`, `StagesDetails`, `TerminalDrawer`, `TerminalMessages`, `TextSelection`, `ToolRows`, `WsTerminal` and `RunView`.

## Selecting and copying text, 2026-12-27

From the owner: all text in a thread can be selected in one go, across rows. The rule, the keys, the menu, what is copied and notes for the build are in `DELTA-2026-12-27-text-selection.md`; the frame is `TextSelection`.

## Tool calls are one box, 2026-12-27

From the owner's screenshot: consecutive tool calls share one box, with no line and no gap inside it. The rule, how a row draws its part and what to check are in `DELTA-2026-12-27-tool-rows.md`; the frame is `ToolRows`. Corrected with it: `CommandRows` and `LoopsAndStages` (refused, denied and "doesn't load" are `warn`), `TerminalMessages` and `WsTerminal` ("open in terminal" stands before the outcome).

## Answered on 2026-12-27: loops, many threads and Markdown replies

The last three rounds of that day. New answer sheets: `LoopsAndStages`, `ManyThreads` and `ReplyMarkdown`.

- DQ-207 to DQ-209, DQ-235, DQ-236, DQ-281, DQ-283, DQ-284 and DQ-287: `DELTA-2026-12-27-loops-answers.md`.
- DQ-260 to DQ-269: `DELTA-2026-12-27-threads-answers.md`. `WsAll` (the footer's link) and `SettingsGeneral` (the Notifications group) are corrected.
- DQ-343, DQ-344 and DQ-360 to DQ-371: `DELTA-2026-12-27-markdown-answers.md`.

No question open on 2026-12-27 is left.

## Answered on 2026-12-27: commands, the sandbox and the network

DQ-226 to DQ-234, DQ-237 to DQ-239, DQ-241, DQ-242, DQ-270, DQ-272 to DQ-276, DQ-282 and DQ-286 are answered in `DELTA-2026-12-27-commands-answers.md`. New frames: `SettingsProjectCommands` and `SettingsSandbox` (screens) and the answer sheets `CommandRows` and `CommandCards`. No existing frame changed. Settings gains a page, Sandbox, last in its list; the older Settings frames don't draw it.

## Answered on 2026-12-27: the terminal

DQ-391 to DQ-411 and the unnumbered items of features 0044 and 0045 are answered in `DELTA-2026-12-27-terminal-answers.md`. New answer sheets: `TerminalDrawer` and `TerminalMessages`. `WsTerminal` is corrected: the shell's tab is "Shell 1" with a ×, its heading names the folder, Split is drawn on, selected lines are in one ink, and the drawer's bar is 37 high. `tokens.css` gains `term-danger`.

## Answered on 2026-12-27: commit and pull requests

DQ-200 to DQ-206, DQ-210 to DQ-225, DQ-240, DQ-243 to DQ-259, DQ-271, DQ-277 to DQ-280, DQ-285 and DQ-288 are answered in `DELTA-2026-12-27-commit-answers.md`. New answer sheets: `CommitPanel` and `CommitMessages`. `WsDone` is corrected: the workflow strip is 46 high, the switches are 36 by 20, and Open a pull request is off.

## Answered on 2026-12-27: connections

DQ-289 to DQ-342, DQ-345 to DQ-353 and DQ-372 to DQ-390 are answered in `DELTA-2026-12-27-connections-answers.md`. New frames: `ConnectionsServers` (a screen) and the answer sheets `ConnectionsAdd`, `ConnectionsTrust` and `ConnectionsUse`. The other questions open on that date followed in later rounds the same day.

## Answered on 2026-12-14

DQ-153 to DQ-195 (the 2026-12-08 build, slice 4b's blocks and slice 4c's Stages and strip) are answered in `DELTA-2026-12-14-design-answers.md`. New answer frames: `WorkflowCards` and `StagesDetails`. No screen frame changed.

## Answered on 2026-12-08

DQ-108 to DQ-152 (the Skills screen and manager, the slice 3 review's sentences, and workflows) are answered in `DELTA-2026-12-08-design-answers.md`. New frames: `SkillsDetails` and `WorkflowRows`; `WorkflowRows` draws its rows at real size so its geometry file is a spec. Small corrections in `ThreadHeader`, `Details` and `Skills`.

## Answered on 2026-12-07, third round

DQ-89 to DQ-107, raised while building the second round, are answered in `DELTA-2026-12-07-design-answers-3.md`. New frame: `Details`. Small corrections in `Dialogs`, `ThreadHeader`, `ThreadSingle`, `Main`, `ChangesPanel`, `ThreadReturned`, `States`, `Agents` and `AgentsMarkdown` (Events always in ⋯; one branch glyph; ⋯ 30×31; "· worktree" in `text-secondary`; View segments all weight 500).

## Answered on 2026-12-07

The second round (DQ-65 to DQ-88 and the items added on 2026-12-02) is answered in `DELTA-2026-12-07-design-answers.md`, which starts with the eleven changes for the build. New frames: `ThreadHeader`, `ChangesPanel`, `ThreadReturned`, `AgentsMarkdown`, `AgentsSheet`. The workspace frames' headers changed (no path or key caps, Diff is now Changes, a ⋯ button), and the right panel's title is the Changes/Events switch.

## Answered on 2026-12-01

Every open question in the designer-questions list (items 1 to 23, DQ-1 to DQ-64) has an answer in `DELTA-2026-12-01-design-answers.md`. Its first section lists what the build has to change; the rest confirms what was built or is new. Thirteen new frames carry the answers that needed a picture: `States`, `CommandBar`, `FirstRun`, `ProvidersCard`, `ThreadSingle`, `ThreadCards`, `Projects`, `Dialogs`, `SettingsGeneral`, `SettingsProjects`, `SettingsAppearance`, `SettingsKeyboard` and `RunHistory`. `tokens.css` gains the new roles. The slice 2d questions (DQ-65 to DQ-78) are not covered yet.

## Changed on 2026-11-30

The owner changed or added these. Where a frame or note elsewhere still says otherwise, this list wins.

- **Stack: .NET, not Electron.** The UI framework is not chosen; .NET MAUI is a candidate. Microsoft's MAUI does not target desktop Linux, and the Linux route (the Avalonia backend for MAUI) was a preview as of 2026. The owner develops on Linux and macOS, so settle this before anything else.
- **Files live in `.saffron/`.** Agents, skills, workflows, schedules, connections (without secrets) and reports are files on disk that can be checked in. This replaces "kept inside the app". Saffron still does not read other tools' files such as `.claude/`.
- **Agents have an interface.** Each agent declares the JSON it returns. The UI and workflow conditions read that JSON, never prose.
- **Workflows gain blocks:** conditional loops, if statements and a report step. Every stage of a run can be opened to see what happened.
- **Schedules.** A workflow can run on a cron schedule, on this computer only, with no cloud. An inbox or Slack scan is a scheduled workflow. This replaces "no inbox watching": there is still no always-on watcher.

Superseded by the above: the "Terminal" build notes that name node-pty and xterm.js (they assumed Electron), and any frame text saying something is "kept in Saffron".

`AGENTS.md` and the root `README.md` were written before these changes. They still say Electron, TypeScript and "live inside the app". Bring them into line before planning.

## What is in this folder

- `*.dc.html`: one file per screen. Plain HTML with inline styles, so sizes, spacing and colours can be read straight from the markup. The `{{theme}}` hole and the small script at the bottom of each file belong to the design tool and are not app code. The HTML is a reference for layout and values, not markup to port.
- `canvas.json`: the canvas index. It lists every frame, its title and page, and holds the build notes as `notes`.
- `tokens.css`: the colour roles for the three themes drawn (Dark, Default Light, Flexoki Dark).
- `icon/`: the app icon and mark (saffron crocus) as SVG and PNG. Values are in section 8 of the top bar delta.
- `DELTA-*.md`: what changed since the previous export, written for whoever is building it. Read the newest first.
- `reference/`: a 2x PNG of every frame in each theme, and a geometry file per frame with element boxes. See `reference/README.md`.

The frames do not render on their own: they load a `support.js` runtime that is not included here. Treat them as source to read, not pages to open.

Sixty-two frames are exported: the nineteen screens and the forty-three answer frames. They match the reference renders. `canvas.json` also lists six `TopBar*` option frames and the `Icon` options frame; they are not exported here.

## Decisions already made

- .NET desktop app (see above). It works with a Claude token first. Model access sits behind a provider interface so others (Amazon Bedrock) can be added later without touching core.
- Layout follows T3 Code's model: projects and threads in a side panel, one thread in the middle, a diff panel beside it, a terminal drawer below.
- Look and structure borrow from Squirrel Notes: a 56px rail, a library-style side panel, Geist for text and Geist Mono only for literal things (paths, commands, models, counts), semantic colour roles per theme.
- Agents, skills, workflows, schedules and connections are Saffron's own files under `.saffron/`. Import and export bring things in from elsewhere.
- Agents return declared JSON.
- Workflows have names, are drawn top to bottom, and are built from agent steps, loops, ifs and a report.
- A run is visible stage by stage.
- Schedules are local cron. No cloud.
- Gmail and MCP servers are connections an agent can be given.
- The side panel has a Scratchpad for threads with no project folder.
- One 44px top bar across every screen, borrowed from the Squirrel Notes title bar: window controls for Linux (GTK style), macOS and Windows, the app mark and name, and the command field. Frames are 1440 by 900. See `DELTA-2026-11-30-top-bar.md`.
- Nothing is sent by email without the user approving the exact text.

## Proposed, not yet confirmed

These come from the designer, not from the product owner. Check before building on them.

- Layout of `.saffron/`: `agents/`, `skills/`, `workflows/`, `schedules/`, `reports/`, `connections.yml` in the project, and a `~/.saffron/` for the Scratchpad and anything offered in every project.
- Whether thread history and event logs also live under `.saffron/`, and whether they are git-ignored.
- The workflow file format and condition syntax shown on the Workflows frame.
- The report is one Markdown file per run under `.saffron/reports/`.
- An agent whose output fails validation is retried once, then the step fails.
- Missed scheduled runs: run once on next launch, or skip. Unattended runs stop at anything that sends, posts, commits or deletes.
- Where Schedules sits in the navigation (drawn under Workflows).
- The app runs git itself, and finishing a workflow never commits.
- A cap on threads running at once, with a Queued state.
- A thread takes a copy of its workflow when it starts.
- The thread states and event log on the reference frame (`WsStates.dc.html`).
- Example content (the provider-interface task, file paths, the email, model per agent, the `ci-local` skill, the agents' output fields, schedule names) is illustrative.

## Screens and build notes

### Screens

**1 Workspace: projects, threads and the diff** (`Main.dc.html`)
- Top bar (Option A, borrowed from the Squirrel Notes title bar). One 44px bar in the rail colour across the whole window, on every screen and in every theme. Left to right: window controls on macOS, the side-panel toggle, the app mark and name, the command field (centred, 440px at most, opens the command bar), the "needs you" pill, then window controls on Linux and Windows. The app mark is no longer at the top of the rail, and the rail is 56px on every platform.
- The bar is the window's drag region, except its buttons and the command field; double-click maximises. macOS draws its own traffic lights, so leave their space clear. The Linux buttons follow GTK and assume the app draws its own window frame; on KDE Plasma either opt into client-side decorations or hide them and keep the system frame. Full values are in DELTA-2026-11-30-top-bar.md.

**2 Workflows: loops, conditions and a report** (`Workflows.dc.html`)
- Four kinds of block: agent step, loop, if, report. A loop or an if holds other blocks. Both take a condition over the JSON a step returned: a field, a comparison and a value, with several joined by all or any. A loop also has a round cap and what to do when it runs out.
- The report block gathers every step's returned JSON and summary into one Markdown report under .saffron/reports/, opened from the run view. A workflow is a file in .saffron/workflows/, so it can be checked in. The diagram and the file are two views of the same thing; editing either updates the other.

**3 Agents and skills** (`Agents.dc.html`)
- Agent interface. Each agent declares the fields it returns. The runner asks for that JSON at the end of every run and validates it; one retry if it doesn't parse, then the step fails. The UI never scrapes prose: status marks, the file list, findings and workflow conditions all read these fields. Agents, skills and connections are files under .saffron/ (connections without their secrets).

**4 Settings: providers** (`Providers.dc.html`)

**5 Workspace: replying to an email** (`Email.dc.html`)

**6 Settings: connections and MCP servers** (`Connections.dc.html`)

**7 Skills: manage and import** (`Skills.dc.html`)

**8 Schedules: workflows on a local cron** (`Schedules.dc.html`)
- Local only. The scheduler lives in the app; no cloud service is involved. A schedule fires only while Saffron is running, so offer start at login and a tray icon. Each firing starts an ordinary thread, tagged with its schedule.
- Missed runs. On launch, compare each schedule's last run with its cron expression and apply its policy: run once, or skip. Never replay a backlog. Times are in the computer's own time zone.
- Unattended runs keep every stop. Anything that would send, post, commit or delete parks the thread at needs_you. A schedule is a file in .saffron/schedules/ holding the cron expression, the workflow, where it runs and these limits.

**9 Workflow run: every stage can be opened** (`RunView.dc.html`)
- The Stages view is drawn from the thread's event log: one row per step execution. A loop shows a row per round, and an if shows the branch taken, including steps it skipped.
- Opening a stage shows what it was given, what it returned (fields drawn from its JSON, with the raw JSON beside), its tool calls, and the condition that decided what ran next.
- Run again from here starts a new run at that stage with the same inputs. The earlier run stays in the history. The report is one of the stages and opens from the header too.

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
- The app runs git itself, with your own git identity and credentials, never the agent. The message is drafted by one small model call over the diff. Opening a pull request uses your git credentials for GitHub, or a token you paste in; where it can't be done, the reason stands in the switch's place.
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
