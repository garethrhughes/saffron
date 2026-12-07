# Changelog

User-visible changes to Saffron, newest first. Rules: `.claude/RULES.md#changelog`.

## Unreleased

### Added

- **Skills are folders.** A skill lists its files, subfolders too; each text file opens and saves in place, and Add a file makes one. New agent or skill asks which. Import from a folder takes a folder with a SKILL.md as one skill. An import that finds nothing names the folder.
- **Git has its own card on Providers.** Git sits under the providers in Tools Saffron runs, and an older git warns with Use this git anyway. A thread whose project folder went offers Delete this thread…, and the footer marks a keychain problem red. Branch ages read 12 min, 3 h, 5 w, then the date.
- **Returned fields read better.** The block gets a header with a field count and a { } JSON view, values coloured by meaning, and None or Not returned. A second miss offers Open the agent. A turn whose changes weren't recorded ends with a line and Why.
- **Clearer Changes panel.** Renames show as R with both paths, later hunks as a "Line N" divider, hidden characters as their code point. Long lines scroll sideways instead of being cut. Tabs are 4 wide, and every state and note has plain wording.
- **Line numbers and clearer saving.** An agent's file shows line numbers and marks changed lines; the line under it says Saved or Unsaved changes, with Discard and Save (Ctrl+S). A refused save names and tints its line. Import from a folder… shows each finding as a row you can open.
- **A thread's header makes room.** As the window narrows, the title is cut first, then the place and Changes become icons and Events moves into the ⋯ menu. A dot on Changes says some changes weren't recorded. Under 1180 px wide the right panel lies over the thread.
- **Agents and skills in the rail.** See a project's agents and skills, open one as its Markdown file, edit and save it (Saffron checks it first and never overwrites a change made elsewhere), make a new agent, or try one in a new thread.
- **Import agents from a folder.** At the foot of the agent list, pick a folder of Claude-format agents: Saffron shows what it will copy, then writes them to .saffron/ with tools, declared fields and the shared rules as one skill. Lines telling agents to commit or push can get a note.
- **Agents return what they declare.** An agent's `returns:` fields are asked for on every reply and shown under its message. A reply that doesn't match is asked for once more; a second miss stops the thread with Retry.
- **Agents as files.** Put an agent in `.saffron/agents/<name>.md`, in a project or your home folder, with its instructions, model, tools and skills. Choose it on a new thread's agent chip. The thread keeps its own copy, so later edits don't change it. No `tools:` line means no tools.
- **Dev and installed builds side by side; git and Ubuntu 24.04 help.** A dev build is "Saffron Dev" with its own data. Git older than 2.35.2 asks before Saffron uses it. On Ubuntu 24.04 the .deb lets agent commands run, and other builds say once how to fix it.
- **Commands see less, and not the runtime's placeholders.** Agent commands no longer see /mnt, /media or /srv, nor a remote URL in a worktree's main repository config, and their git status leaves out the empty placeholder files the agent runtime makes. CLI 2.1.334 and 2.1.335 are tested.
- **Commands run on default Ubuntu.** Saffron now runs each agent command in its own sandbox (bubblewrap and seccomp): only the thread's folder is writable, home and Saffron's data are hidden, no network, and Stop ends every process. Still asks first. macOS and Windows: commands paused.
- **The top bar says which threads need you.** The pill counts the threads waiting on you (9+ above nine); click it to open the one that has waited longest, and again for the next. The window's title names the open thread.
- **Clearer start-up and empty states.** If Saffron can't start, a page says why, with Copy details and Quit. The side panel says No threads yet, and the system notification shows only when Saffron's window isn't in front.
- **Events beside Changes.** A thread's event log is now a view of the right-hand panel, next to Changes: Ctrl+Shift+E opens it, a switch at the panel's top moves between the two, and a field filters the events by kind.
- **Deleting a thread asks in a dialog.** From the thread's ⋯ menu, a side-panel thread's right-click menu, or Delete on a focused thread row. A worktree thread's dialog counts its uncommitted changes and its branch's commits, and offers to keep or remove the worktree; Cancel has focus.
- **See what a thread changed.** The Changes button (Ctrl+Shift+D) opens a Changes panel beside the thread: the files changed in the last turn or since the thread began, marked A, M or D, and each file's added and removed lines. Binary and very large files are named, not shown.
- **A record of your files at every turn.** In a git repository Saffron records a thread's files before its first turn and after every turn, in its own data folder. Your branch, index and files are not touched, nothing is added to your repository, and the record goes when you delete the thread.
- **Plain about what isn't recorded.** Ignored files, nested repositories and files over 50 MiB are left out, and the panel counts them. If git is missing or a record fails, the turn carries on and the panel says the changes could not be recorded.
- **Open a folder as a project.** Open folder (Ctrl+O) adds it to the side panel with its threads; it stays after a restart, and one that moved shows as missing. Remove from list takes a project with no threads off the list without touching its files.
- **Choose where a thread runs.** Pick New worktree, its own `saffron/` branch from a base you choose, or My checkout, your folder as it is (the only choice outside a git repository). The header shows the branch; deleting asks whether the worktree and branch go too.
- **A clear stop when commands can't run.** If commands can't run on this computer (no bubblewrap, user namespaces off, or another platform), each command is refused with the reason and file tools keep working.
- **The agent asks before it runs a command.** A card in the thread shows the command and why: Allow once, Always allow in this thread, or Deny, with any text in the composer sent as the note. The side panel marks the thread, and a command's row shows its last two lines of output.
- **Shell commands in the Scratchpad.** An agent can run shell commands, each only after your answer; reads and edits in the thread's folder need none. Quitting while it waits leaves the thread Failed with Retry.
- **Stronger checks on the Claude Code program.** Saffron records its content hash when it pins the program, checks it at every start and against the running program before each turn, and ends every process the turn started when the turn ends.
- **Saffron now ships its own permission bridge.** A small helper, `saffron-bridge`, is built beside the app; Claude Code asks it before a tool runs, and it asks Saffron over a private socket only you can open. If Saffron goes away, the helper refuses everything and stops Claude Code.
- **Agents never commit, push or open a pull request.** Saffron refuses `git commit`, `git push` and `gh`, in any spelling it can't fully read, with no Allow offered; plain `git status`, `log` and `diff` still ask. Agents' file tools can't touch a repository's git folder.
- **A project's own Claude files stay out.** Each new Claude Code version is checked against a planted project first: if its `CLAUDE.md`, hooks, skills, agents or MCP servers would load, the version is blocked. Claude Code's empty leftovers are tidied after each turn.
- **System notifications on Linux.** When a thread is waiting for you, the desktop shows "A thread is waiting for you." with nothing else in it, and takes it away once you answer.
- **Stricter search patterns.** A file search whose pattern holds a backslash, or is longer than 4,096 characters, now stops the run, because Saffron cannot tell where such a pattern reaches.
- **Clearer stops around file tools.** A search for several file types (`*.{ts,tsx}`) no longer stops the run. A thread whose folder holds a file Saffron won't run next to says so, and settings an administrator put on Claude Code now show on the Providers card.
- **Tighter checks around file tools.** Saffron now refuses to start a turn when the Claude Code program, a folder above it, or a config file it keeps in the thread's folder has changed, and stops a run that wrote or read outside its folder. Screen readers name each tool row.
- **Agents can read and write files in a Scratchpad thread.** Each tool call shows as a row; a call outside the thread's folder is denied and shown; a run that breaks offers Retry; and Saffron checks the Claude Code program before it runs it.
- **Start a thread and watch the reply arrive.** Type a message in a new Scratchpad thread, pause it, send a follow-up, and find it again in the side panel. Settings has a Providers page where you paste your token. Linux only for now.

### Fixed

- **Two freezes and a crash.** Opening a second agent in Agents and skills, or discarding changes, no longer freezes the window, and starting a thread in a new worktree can no longer close the app if the thread opens at once.
- **No crash with a screen reader running.** On Linux, answering a request while a screen reader (or another accessibility tool) was reading the window could close Saffron. A label or hint that clears is now emptied, not reset.
