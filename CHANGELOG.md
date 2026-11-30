# Changelog

User-visible changes to Saffron, newest first. Rules: `.claude/RULES.md#changelog`.

## Unreleased

### Added

- **Agents can read and write files in a Scratchpad thread.** Each tool call shows as a row; a call outside the thread's folder is denied and shown; a run that breaks offers Retry; and Saffron checks the Claude Code program before it runs it.
- **Start a thread and watch the reply arrive.** Type a message in a new Scratchpad thread, pause it, send a follow-up, and find it again in the side panel. Settings has a Providers page where you paste your token. Linux only for now.
