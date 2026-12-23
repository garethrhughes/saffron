# 0040 — Slice 6b: connections on a screen, with their values, and a project's own

**Date:** 2026-12-23
**Status:** Planned.
**Decision:** [ADR 0083](../decisions/0083-connections.md), amendment 3 · **Proposal:** [0004](../proposals/0004-connections.md)
**Privacy:** PIA [0007](../privacy/0007-connections.md) · **Frame:** `docs/design/Connections.dc.html`
**Builds on:** features 0039 (6a), 0034 (a repository's commands accepted once), 0010 (Saffron writes its own files), 0037 (Settings)

## Summary

Settings gets its Connections page. The user adds a local server there, enters the values it needs, sets each tool to Off, Ask me or
Allow, and picks the agents. A project's own `.saffron/connections.yml` is read, shown, and used once the user has accepted it.

**It ends when** Squirrel Notes is added on the screen and an agent searches it.

## Scope

**In:** the page; writing `~/.saffron/connections.yml`; values in the keychain; the question about project folders; a project's file, its
acceptance, its grants and switches; granting a project's agent.
**Out:** web servers and Import a config (6c); sign-in (6d); Gmail, Google Calendar and GitHub as services (slice 10). The page draws none
of these until they work: no button that does nothing (a question for the designer, from DQ-314).

## Acceptance criteria

**The page**
- **AC-1** The left list has the user's connections, then each project's under the project's name. Each has its state in words as well as
  colour: Running, Not running, Starting, Needs a value, Needs your answer, or why it can't be used (`ConnectionCodes`' sentence).
- **AC-2** Opening the page starts no server, reads no value from the keychain and asks the keychain only whether a value is there.
- **AC-3** Add takes an id, the command and its arguments, one per line. The user's press starts the server once, so that its tools can be
  listed. No agent has it until the user picks one.
- **AC-4** Restart ends the process and starts it. If a call is running the page says so first, as that call is cut off.
- **AC-5** Remove asks, then takes the connection out of the file, ends its process, and deletes its values, digests and thread allowances. If
  a value can't be deleted, the page says so and offers it again: it is never forgotten in silence.
- **AC-6** The tools are what the server last listed since Saffron started, with their switches. A tool named in the file and not offered by the server
  stays listed and says so. A server's names and descriptions are drawn as text from outside, as on 6a's card.
- **AC-7** A tool's switch and an agent's grant count from the next call, in running threads too (6a, AC-9). Setting Allow says once, beside
  the switches, what it means: no question, and better not for a tool that writes files, runs commands or sends things (R-093).
- **AC-8** An agent is picked from a list that says where each comes from. The assistant is in it.

**The file**
- **AC-9** Saffron changes only the connection the user changed. Every other line of the file, comments included, stays byte for byte. If the
  file changed since it was read, nothing is written, and the page shows it as it is now.
- **AC-10** A file that has a mistake is never rewritten. The page names the line and offers to open the file.
- **AC-11** The write is one step (a new file moved into place), follows no link, and is refused where agents can write (6a, F-1).

**Values**
- **AC-12** A value is kept in the keychain only, under the connection and its name. The page shows that there is one, never the value or its
  length. Replace and Delete are offered; there is no reveal.
- **AC-13** A value reaches the server's environment at its start and nothing else: no file, log, event, argument, error or agent. A canary
  value is looked for in each, as for the Claude token.
- **AC-14** With a value missing or the keychain locked, the server isn't started (`needs_values`), and a turn never opens a keychain prompt.
- **AC-15** Replacing a value restarts the server at its next use.
- **AC-16** A value that leads into a folder agents can change goes through `ProgramRule` as code: such a server isn't started. A name that
  changes how any program loads (`PATH`, `HOME`, `LD_*`, `DYLD_*`, `BASH_ENV`, `ENV` and the like) is refused in every file.

**Project folders** (ADR 0083, amendment 1)
- **AC-17** For a server refused with `folder_not_allowed` the page names the folder and says what an agent could do through it, in the words
  the owner confirmed. Allowing adds that one folder. For `folder_may_be_code` and `agents_can_change` nothing is offered.

**A project's file**
- **AC-18** `.saffron/connections.yml` is read from the project's own folder, never a worktree. Before it is accepted nothing in it is
  started, looked up on the network or offered to an agent, and no value is asked for.
- **AC-19** The question shows, for each connection, its exact command, arguments and value names, hidden characters visible, and says that it runs as the
  user, outside the sandbox. The answers are Accept and Not now. It is on the page, and one line in a thread of that project says it waits; it stops no thread.
- **AC-20** An acceptance is for that exact content (a digest). Any change, by anyone, puts all of that file's connections back to waiting:
  their servers end, and calls are refused at once. The question then shows what changed. Changing it back to accepted content needs no new answer.
- **AC-21** What the file says under `tools`, `agents` or `project_folders` never counts, and the page says so. Its tools start on Ask me and it has no agent; the
  user sets both, and they are kept in Saffron's store.
- **AC-22** A project's connection is offered only in that project's threads. The user's connection of the same id is another one: its
  values, switches and allowances are never shared. In a turn that would have both, the project's is left out and the thread says so.
- **AC-23** Its values are given to it only while the accepted content is what the file holds. When a changed file is accepted, the question
  has said which kept values the new command will get.
- **AC-24** A program in the project is refused, as for the user's own (amendment 1, point 1).

**A project's agent**
- **AC-25** The user can grant a connection to a project's agent; the grant names the project. Another project's agent of that name has nothing.
- **AC-26** Every call by a project's agent asks, also of a tool on Allow, and no allowance for the thread skips it (amendment 2's reason: the
  repository wrote what the agent is told).

**Everywhere**
- **AC-27** All of it works by keyboard, and every control has an accessible name that says its connection or tool.
- **AC-28** The log holds codes and counts: no id, command, name of a value, tool, agent or path.

## Where it goes

- `Saffron.Core/Connections`: a `ConnectionSettings` service, the only way the UI changes a connection; the project file's store and
  acceptance; the values (`ISecretStore`, one new kind). `Saffron.Yaml` finds a connection's lines; the edit itself is Core's.
- `Saffron.Contracts`: snapshots and commands. No value travels back to the UI, in any type.
- `Saffron.Storage.Sqlite`: migration 0018 (accepted contents, a project connection's switches and grants, grants to project agents).
- `Saffron.UI/Settings`: the page. `Saffron.Mcp`: values in the environment; a server's key becomes scope and id, not id alone.

## Streams

- **A, the engine side:** the file's edit, the values, the server's key, Restart and Remove, `ConnectionSettings`. AC-2 to AC-5, AC-9 to AC-17, AC-28.
- **B, the page:** AC-1, AC-6 to AC-8, AC-27, and the frame; the user's own connections only.
- **C, a project's file and agents:** the engine and the page's part of it. AC-18 to AC-26.

A first. B and C's engine part can run side by side once A's contracts are committed; C's page part comes after B. A code review and a security review for each.

**Live, by hand:** Squirrel Notes is added on the page and an agent searches it (needs the owner's login).

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | Keys and values the user enters are stored |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | A server gets its values; a project's agent can be given a connection |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | Yes | Values and acceptances stay until Remove, or until the project is removed |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | Yes | A project can bring a server, used once the user accepts it |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It stores what the user enters and answers |

**Result:** PIA [0007](../privacy/0007-connections.md) covers the values. Stream A brings its rows up to what is built; stream C adds the
acceptance, the project's switches and the grants, for the owner to confirm.

## Risks

R-092 and R-093 (accepted for 6a). New for infosec to weigh: a repository's file that is accepted without being read, and a value given to a
command the repository chose. AC-19, AC-20 and AC-23 are the guards.
