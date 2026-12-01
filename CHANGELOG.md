# Changelog

User-visible changes to Saffron, newest first. Rules: `.claude/RULES.md#changelog`.

## Unreleased

### Added

- **Open a project folder.** Open folder (Ctrl+O) in the side panel adds a folder as a project; its row starts a new thread in it, and a project whose folder moved says so. Remove from list takes a project with no threads off the list without touching its files.
- **Choose where a thread runs.** Under the composer, pick New worktree from a base branch, or My checkout; a folder that isn't a git repository uses My checkout. The header shows the branch, and deleting a worktree thread asks whether its worktree and branch go too.
- **Open a folder as a project.** It appears in the side panel with its threads and stays after a restart. Removing it from the list touches none of its files, and a folder that moved shows as missing.
- **Threads in a new git worktree.** A thread in a project can run in its own worktree, on a new `saffron/` branch from the base you choose, or in your folder as it is. Deleting it asks whether to remove the worktree and branch.
- **A clear stop when commands can't run.** If Claude Code's sandbox cannot start commands on this computer (Ubuntu's AppArmor restriction), the thread says so and points at the setup notes, instead of blaming the Claude Code version.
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
