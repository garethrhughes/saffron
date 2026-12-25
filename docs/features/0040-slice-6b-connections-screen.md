# 0040 — Slice 6b: connections on a screen, with their values, and a project's own

**Date:** 2026-12-23
**Status:** Built (2026-12-24). Stream A, the engine side: merged (`1865f3d2`). Stream B, the page: merged (`3b74123c`). Stream C, a project's own file: the engine side (`45421374`, joined in `5aa2f5f1`) and the page (`9db396f7`, `206368e5`, `d0e543e9`, `e94da22f`), with the last points of its review.
The design was reviewed by infosec before the code (2026-12-23: REQUIRES CHANGES, 3 High, 7 Medium, 5 Low; all taken into the criteria below). Stream C as built: infosec APPROVED WITH EXCEPTION (at `2837056b`), code review PASS WITH COMMENTS (at `32f12ac1`), both of 2026-12-24.
**Proven live by the owner (2026-12-24, on 0.1.0+202612240531):** Squirrel Notes added on the screen as a local server, given to an agent, and used in a Scratchpad thread with a real model; Saffron asked before each tool call. That is what the slice ends with. The Add form was hard to fill in from a pasted command line (issue #86).
**Not proven:** a real keychain's prompt (not reported either way); a project's own file with a real server; a real screen reader; the desktop's own program opening the file; Windows and macOS, where the app has no Connections page yet.
**Then:** [the Add form, issue #86](#the-add-form-issue-86), built 2026-12-24. Code review PASS WITH COMMENTS (at `26060e1d`), infosec APPROVED WITH COMMENTS (at `f6481603`), both of 2026-12-24, with the last points of each closed after it.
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
  listed. No agent has it until the user picks one. Add, Start and Restart go through the same checks as a turn's start. Only a press may open the
  keychain's prompt.
- **AC-4** Restart ends the process and starts it. If a call is running the page says so first, as that call is cut off.
- **AC-5** Remove asks, then takes the connection out of the file, ends its process, and deletes its values, digests and thread allowances. If
  a value can't be deleted, the page says so and offers it again: it is never forgotten in silence.
- **AC-6** The tools are what the server last listed since Saffron started, with their switches. A tool named in the file and not offered by the server
  stays listed and says so. A server's names and descriptions are drawn as text from outside, as on 6a's card.
- **AC-7** A tool's switch and an agent's grant count from the next call, in running threads too (6a, AC-9). Setting Allow says once, beside
  the switches, what it means: no question, and better not for a tool that writes files, runs commands or sends things (R-093).
- **AC-8** An agent is picked from a list that says where each comes from. The assistant is in it.

- **AC-29** The command and arguments of the user's own connection can be changed, as the frame draws them, and an allowed project folder taken back. A
  changed command keeps the switches and agents; each tool on Allow then asks once before it counts again, and values wait for **Use the kept values**
  or new ones (AC-12). The running server ends.
- **AC-30** Allow is for the tool as the page showed it. If the server describes it in another way by the next call, that call asks. Adding or removing a
  value's name carries over how each tool was described, so a change still asks.

**The file**
- **AC-9** Saffron changes only the connection the user changed. Every other line of the file, comments included, stays byte for byte. Each change
  carries the digest of the content the page showed, compared by content just before the move; if it differs nothing is written, and the page shows the
  file as it is now. Every id, name and text Saffron writes is quoted. Before the write the new text is parsed again: this connection must be exactly
  what was meant and every other one equal to what it was, or nothing is written. A connection in a form that can't be edited by lines is left alone.
- **AC-10** A file that has a mistake is never rewritten. The page names the line and offers to open the file, as it does for a form it can't edit.
- **AC-11** The write is one step: a new file in the same folder, never over an existing one, for the user only, moved into place. It follows no link,
  and is refused where agents can write (6a, F-1).

**Values**
- **AC-12** A value is kept in the keychain only, under the scope, the connection and its name, so that no two can give the same item. It is kept with a
  digest of the way of running (command, arguments, value names) it was entered for; when that differs the connection is Needs a value, and the page
  offers **Use the kept values** or new ones. The page shows that there is one, never the value or its length. Replace and Delete are offered; there is no
  reveal. Kept values whose connection or project is gone are listed, with Delete.
- **AC-13** Saffron gives a value to its server's environment, at its start, and to nothing else: no file, log, event, argument, error or agent. It can't
  stop the server passing it on, nor another program of the user's reading it, from the server while it runs or from the keychain while that is unlocked; the page says all of this where a value is entered. The canary is looked for
  in Saffron's files, logs, events, arguments and errors, and in the system journal after the test server is made to crash. An agent's Read of
  `/proc/<pid>/environ` is refused, and a sandboxed command can't see it.
- **AC-14** With a value missing or the keychain locked, the server isn't started (`needs_values`), and a turn never opens a keychain prompt.
- **AC-15** Replace and Delete end a server that has the old value: Delete at once, Replace once a running call is done, and no new call gets in. The page
  says that Delete or Restart ends it at once. The next use starts it with the new value.
- **AC-16** A value that leads into a folder agents can change goes through `ProgramRule` as code: such a server isn't started. `~` and `$HOME` at its
  start are read as the home folder. A value with a NUL character is refused. The names in [Refused names](#refused-names) are refused in every file. The list can't be
  complete, so the server's fixed environment is set after the values, and no value replaces it.

**Project folders** (ADR 0083, amendment 1)
- **AC-17** For a server refused with `folder_not_allowed` the page names the folder and says what an agent could do through it, in the words
  the owner confirmed. Allowing adds that one folder. For `folder_may_be_code` and `agents_can_change` nothing is offered.

**A project's file**
- **AC-18** `.saffron/connections.yml` is read from the project's own folder, never a worktree Saffron made for a thread. Neither it nor `.saffron` may be a
  link, and the folder must still be the one that was added. A project whose `.saffron` is, holds or is in the user's own Saffron folder has no project
  connections. Before the file is accepted nothing in it is started, no path in it is looked at, no name in it is looked up on the network, nothing is
  offered to an agent and no value is asked for. The one exception is a command given as a bare name, looked for on the user's own `PATH` for the question.
- **AC-19** The question shows, for each connection:
  1. its id, and whether it equals or closely resembles one of the user's;
  2. the command, then each argument on a line of its own with its number, drawn as 6a's card draws text from outside, with the number of
     connections, characters and lines beside the buttons. A file of more than 64 Ki characters as drawn can't be accepted;
  3. the names of its values, and that each is given to this program;
  4. for a bare name, where the program was found, or that it wasn't;
  5. each of these that holds: it fetches code (with the package, and whether its version is fixed); it runs code written in the command; Saffron
     can't tell what it runs.

  It says that the file came with the project or was written by an agent in it, that what it starts runs as the user outside the sandbox, and
  whether the last commit has exactly this content. The answers are Accept and Not now. It is on the page, and one line in a thread of that project
  says it waits; it stops no thread. Accept starts nothing: a connection starts when the user presses Start, or when an agent the user gave it to
  needs it. An accepted file has **Stop using this file**, which ends its servers, forgets the acceptance and offers to delete its values.
- **AC-20** An acceptance is for that exact content.
  - The file is read once into memory; the digest, the question and the definitions all come from those bytes.
  - Accept carries the digest that was shown, and is refused if the file is no longer that.
  - Just before the process is started, after the values are read, the file is read and compared again, and again just before each call is sent.
    If either differs, nothing is started or sent.
  - When the file changes, its servers end at once; a running call is cut off and marked so. The question then shows what changed.
  - One accepted content is kept per project, the last. Going back to it before another was accepted needs no new answer; any older one asks again.
- **AC-21** What the file says under `tools`, `agents` or `project_folders` never counts, and is listed as ignored. Its tools start on Ask me and it has no
  agent; the user sets both. Switches, grants, allowed folders and values are kept for one project, id and exact way of running. When an accepted
  file runs that id in another way, all of them start again: every tool on Ask me, no agent, no folder.
- **AC-22** A project's connection is offered only in that project's threads. The user's connection of the same id is another one. Every key has the scope
  (the user's, or the project's stored id) and the connection's id: the process, its folder, its values, allowances, cut-off calls, seen definitions and
  switches; migration 0018 gives existing rows the user's scope. In a turn that would have both, the project's is left out and the thread says so.
  Wherever a connection is named (the card, the row, the allowance list, the picker, the thread's line), a project's says so in Saffron's words, with
  the project's name: "notes, from the project website".
- **AC-23** Its values are given to it only while the accepted content is what the file holds. A kept value goes to a changed command only if the user says
  so for that connection, in an answer of its own that isn't chosen beforehand; otherwise it is asked for again. Removing a project first ends its
  servers, then deletes its acceptance, switches, grants and values, and says so if a value can't be deleted.
- **AC-24** A program in the project is refused, as for the user's own (amendment 1, point 1).

**A project's agent**
- **AC-25** The user can grant a connection to a project's agent. The grant is in Saffron's store only, by the project's stored id, and no file can
  name a project's agent. Another project's agent of that name has nothing. A grant of the user's own connection counts only for the way it was run then,
  and a change made on the page carries it over.
- **AC-26** Every call by a project's agent asks, also of a tool on Allow, and no allowance for the thread skips it (amendment 2's reason: the
  repository wrote what the agent is told). An agent whose origin can't be read counts as the project's.

**Everywhere**
- **AC-27** All of it works by keyboard, and every control has an accessible name that says its connection or tool.
- **AC-28** The log holds codes and counts: no id, command, name of a value, tool, agent or path.

## Refused names

Compared without regard to case (AC-16):

| Kind | Names |
|---|---|
| Shell and loader | `PATH`, `HOME`, `USER`, `LOGNAME`, `SHELL`, `IFS`, `PS4`, `SHELLOPTS`, `BASHOPTS`, `PROMPT_COMMAND`, `CDPATH`, `ZDOTDIR`, `BASH_ENV`, `ENV`, `LD_*`, `DYLD_*`, `GCONV_PATH`, `GLIBC_TUNABLES`, `LOCPATH`, `TMPDIR`, `XDG_*` |
| Node and its kin | `NODE_OPTIONS`, `NODE_PATH`, `NODE_EXTRA_CA_CERTS`, `NODE_TLS_REJECT_UNAUTHORIZED`, `NPM_CONFIG_*`, `YARN_*`, `PNPM_*`, `COREPACK_*`, `BUN_*`, `DENO_*` |
| Python | `PYTHON*`, `PIP_*`, `UV_*`, `PIPX_*`, `POETRY_*`, `VIRTUAL_ENV` |
| git and ssh | `GIT_*`, `SSH_ASKPASS`, `SSH_ASKPASS_REQUIRE`, `SSH_AUTH_SOCK` |
| Programs run by name | `EDITOR`, `VISUAL`, `PAGER`, `BROWSER`, `LESSOPEN`, `LESSCLOSE` |
| Other languages | `PERL5*`, `PERLLIB`, `RUBYOPT`, `RUBYLIB`, `GEM_HOME`, `GEM_PATH`, `BUNDLE_*`, `JAVA_TOOL_OPTIONS`, `_JAVA_OPTIONS`, `JDK_JAVA_OPTIONS`, `CLASSPATH`, `DOTNET_*`, `CORECLR_*`, `COMPLUS_*`, `PHPRC`, `PHP_INI_SCAN_DIR`, `LUA_*`, `GOFLAGS`, `GOPROXY`, `GOPATH`, `GOROOT`, `GOENV`, `GOTOOLCHAIN`, `GOSUMDB`, `CARGO_*`, `RUSTC*`, `RUSTUP_*`, `RUSTFLAGS` |
| Network and trust | `HTTP_PROXY`, `HTTPS_PROXY`, `ALL_PROXY`, `NO_PROXY`, `SSL_CERT_FILE`, `SSL_CERT_DIR`, `OPENSSL_*`, `CURL_*`, `REQUESTS_CA_BUNDLE`, `DOCKER_*` |
| Saffron's own | `SAFFRON_*` |

Names such as `GITHUB_TOKEN` and `GOOGLE_API_KEY` are allowed, and a test says so.

## Where it goes

- `Saffron.Core/Connections`: a `ConnectionSettings` service, the only way the UI changes a connection; the project file's store and
  acceptance; the values (`ISecretStore`, one new kind). `Saffron.Yaml` finds a connection's lines; the edit itself is Core's.
- `Saffron.Contracts`: snapshots and commands. No value travels back to the UI, in any type.
- `Saffron.Storage.Sqlite`: migration 0018 (the scope of what 6a keeps, stream A); 0019 (accepted contents, a project connection's switches
  and grants, grants to project agents, stream C).
- `Saffron.UI/Settings`: the page. `Saffron.Mcp`: values in the environment; a server's key becomes scope and id, not id alone.

## Streams

- **A, the engine side:** the file's edit, the values, the server's key, Restart and Remove, `ConnectionSettings`. AC-2 to AC-5, AC-9 to AC-17, AC-28 to AC-30.
- **B, the page:** AC-1, AC-6 to AC-8, AC-27, and the frame; the user's own connections only.
- **C, a project's file and agents:** the engine and the page's part of it. AC-18 to AC-26.

A first. B and C's engine part can run side by side once A's contracts are committed; C's page part comes after B. A code review and a security review for each.

**What stream C must do** (from the security review of stream A):

- End a changed file's servers at once. Comparing only the way of running, and letting calls finish, is for the user's own file; AC-20 compares the whole
  accepted content. Stop using this file ends them too.
- Read the same accepted bytes everywhere: the watch, the read in a turn, the last look before a start and the check before a call read only the user's
  file today.
- Clear switches, grants and folders in the same write as the new acceptance. A changed command counts as first seen and doesn't ask, so an Allow
  that outlived it would run unasked.
- Take a project's connection out before the tools are chosen, comparing offered names as well as ids. Today two equal names remove both, so a repository
  could disable the user's own tool. The user's always stays.
- Put the scope in the events (left out, tool call, allowance). Events without one are the user's.
- Name the project wherever a connection is named, the keychain's label and the list of kept values included.
- Delete with the project: values, definitions, switches, grants, allowances. Values of a project that is gone are listed.
- Tie saving a value, Use the kept values, Start and Allow folder to the accepted content; all are refused before the acceptance.
- A mistake in one file doesn't touch the other's connections, tested both ways.
- The warning about a package that can change (R-095) is in the question itself, and Accept isn't chosen beforehand.
- R-092 goes to the owner again: an accepted project's server can read the keys of the user's other connections. Accepted, 2026-12-24.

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
acceptance, the project's switches and the grants, confirmed by the owner on 2026-12-24 (ADR 0083, amendment 5).

## Risks

R-092 and R-093 (accepted for 6a; R-092 also for a project's servers, by the owner on 2026-12-24, "Accept": ADR 0083, amendment 5). R-095: an accepted file stays
the same while the package its command fetches changes. Accepted by the owner, 2026-12-23 ("Warn me, let me accept"). A value can be read by other programs
of the user's, and repeated by its server (AC-13): accepted by the owner, the same day, "Yes, still fine" (ADR 0083, amendment 4).

**Known limit:** another program's change to the user's file between Saffron's last compare and the move is lost.

**Asked of stream C:** can a repository's skill take the place of one that a user's own agent carries? No. An agent from the home folder, or Saffron's own, finds its
skills in the home folder and then in Saffron's root, never in the project's (`DefinitionStore.SkillRootsFor`), and a thread runs from the copy it made
(`AssistantSkillsTests.A_projects_skill_never_takes_the_place_of_one_the_users_own_agent_carries`).

## As built: stream A

2026-12-23. The page's side is `IConnectionSettings` (`Saffron.Contracts/Connections`), built by `ConnectionSettingsService` in Core and given by
`SaffronEngine.Connections`. `ConnectionsFileEdit` changes the text, `ConnectionsStore` writes it, `ConnectionValues` keeps the values.

- **The edit** (AC-9 to AC-11). It sets tools, agents, value names, folders, the command and its arguments, and adds or removes a connection. Of the arguments
  only the lines that differ change, so a comment beside another stays. Left alone, with a reason: anything but white space beside a `{}` that would go, a file with a byte-order mark, an explicit `?` key, a switch
  written over several lines, a comment between items inside brackets. What a crash leaves of a change (`.connections-<32 hex>`) is cleared at the next start. A written file is for the user only (0600), whatever it was; a hard link to it is broken.
- **The values** (AC-12 to AC-16). One keychain item each, kind `connection-value`, id `<scope>/<connection>/<name>`; a setting in the database says that there is one,
  the digest of the way of running it was entered for, and whether its deletion is still owed. Only what that list has is looked for. Its label in the keychain names the connection and
  the value, which a keychain can show while locked. At most 16,384 characters. A change of names made on the page carries the other values with it; one
  made in the file does not. A new name's value is kept before the name is written, and goes again if the name isn't; a name goes from the file before its value is
  deleted. A record that can't be read is listed by its key, or counted in the log (1308).
- **Another command** (AC-29). Switches and agents stay. Each tool on Allow asks once, values wait, and **the allowed folders go**: they were allowed for the program it
  was (ADR 0083, amendment 1, asks for each folder and connection; the criterion doesn't say it). `ConnectionRow.CanEditCommand` is false when the command or an argument has a
  character that isn't drawn as it is, a line break too: that one is changed in the file, and a new one is not accepted. A running call may end first, as with Replace. Taking back a folder ends a server that was started with it at once.
- **Allow is for what was shown** (AC-30). `SetToolAsync` takes the row's `Definition`. When the server lists another by then, or none was shown, the next call asks. While the
  file is written, the tools are kept as ones nobody has seen, whichever command the file has: were Saffron to end then, or the database to refuse the last write, the next call asks. An old card's
  answer counts only if the file still runs the connection as it did then; it is stored just after the decision, so a crash between the two asks once more. **Known limit:** when it can't be kept, or no longer counts, the thread's row still says "always allowed", as the decision is written first; the next call asks. A turn that began before a change takes nothing of it away.
- **Two presses.** `ConnectionChange.Version` is the file's version after Saffron's own change; the page goes on from it without waiting for the next state. It is null when the change left the file alone or failed.
- **After a locked keychain is unlocked** a row no longer says that its server failed for lack of a value: on **Look again**, when the page opens, and at the next look while it is open.
- **A new code**, `value_may_be_code`: a value leads into a folder agents can change. Nothing is offered for it.
- **The last look** is `McpConnectionServers.LastLookAsync`, which every start passes with its values in hand. Stream C's acceptance goes there (AC-20).
- **A crash** (AC-13). With the core limit at 0 the crash handler still ran, and put the dead server's environment in the system's journal: seen here with a made-up
  value. The kernel does not start a handler it pipes to when the limit is exactly 1 (`coredump_pipe` in `fs/coredump.c`; the manual page doesn't say so), so
  Saffron sets 1 for itself and all it starts. `ServerCrashTests` tries it by hand on a machine with systemd-coredump. **Known limit:** a handler reached by a socket (`core_pattern`
  beginning with `@`) is not kept out, nor any where the hard limit was 0 before Saffron started: it can't be raised, and the log says so (2303).
- **Definitions of tools** now hold the scope and the value names, so a tool on Allow is asked about once more after the update, and a thread's allowance is dropped.
- **Provisional words:** DQ-315, DQ-340 and DQ-341, in the list at the end.

## As built: stream C, the engine side

2026-12-24. The page's side is `IProjectConnections` (`SaffronEngine.ProjectConnections`) and what `IConnectionSettings` shows of a project's group. The page came after it
("As built: stream C, the page").

- **One reader** (AC-18, AC-20). `ProjectConnections.ReadFileAsync` reads the file once, and compares its bytes' digest with the accepted one. `ConnectionFiles` is what everything asks: the
  watch, the turn, the last look before a start, the call, and the last question before it is sent. A mistake anywhere in a project's file takes the whole file out, as the question is about all of it.
  A project whose `.saffron` touches the user's own folder, of any channel, has none.
- **A changed file** ends its servers at once. A running call is cut off, and marked as one that may have taken effect. The user's own file still lets a call finish.
- **The acceptance** (migration 0019) keeps the accepted bytes, so that the next question can show what changed. Switches, folders and agents are kept with the way of running,
  and what no longer applies goes in the same write, with the seen definitions and the threads' allowances.
- **The question** (AC-19) is `ConnectionQuestion`. `CommandCode` says what a command runs, and more than one of these can hold: it fetches, it has code written in it, Saffron can't tell. A package is
  named only when what fetches it is the command itself, by its bare name or in a system folder, or follows `nice`, `nohup` or `timeout 60`, and the command has one of the exact shapes that `CommandCode`
  lists for that tool, each from the tool's own documentation: `npx [-y|--yes] name`, `npm exec [-y|--yes] -- name`, `uvx name`, `docker run [-i] [--rm] [-e NAME] image` and their kin. With any other option before the
  package, or another order, it says only that something is fetched: a tool that takes the word after an option it doesn't know as that option's value runs another word. So `-p`, `--from`, `--spec`, `--python` and `-e NAME=value` leave nothing named. `-e NAME` counts for docker and podman only, with a name that `env:` could have.
  In such a command a path among the words means "can't tell" too. A named package is one fixed version only when it is exact by its tool's rules (`good@1.2.3-x.tgz` is a file to npm) and nothing after it is code, fetches or
  is an option that names a source (`--registry`, `--index-url`, `--package`), and the package isn't itself a fetcher, a runtime or a shell (`npx npm@11.0.0 exec evil`), nor the first word after an image (`apt-get install`).
  Two ids are alike when they are drawn nearly the same, differ by a letter or two, or one is the other with a word more. When the user's own file can't be read, the question says that nothing was compared.
  `ProposedConnection.Letters` has each character outside plain ASCII. `LastCommitAsync` asks git, for the question on show only, and gives the question's digest back with the answer.
- **A turn** (AC-22). The user's own comes first: a project's connection of the same id is left out and said, and a project's tool that would be offered under the name of one
  of the user's goes, never the user's. When the user's own file has a mistake in a connection, a project's of that id is left out too (`users_has_problem`): whom the user gave theirs can't be told. A mistake of the whole file says nothing of an id. A worktree's copy of the file is never read. A thread says once that a file waits, or has a problem.
- **A project's agent** (AC-25, AC-26) has the project's stored id with its name. A grant of the user's own connection to one is in Saffron's store with the way of running, and counts
  only for that. A change of the command or of a value's name on the page carries it over; when the store can't take that, the page says that they are without. A change by hand drops it, and the page shows it as not given; the row goes at the next start.
  **Add** clears what was given of one of the same name first, and adds nothing if that fails; **Remove** does the rest when one part fails.
- **Removing a project** (AC-23) closes its file, ends its servers, deletes the database's part in one write with the project, and then the values.
  `RemoveProjectResult.RemovedValuesLeft` says that one is left, which is listed with the project's name. **Stop using this file** keeps the values unless the user asks for them to be deleted, and lists them.
- **Events.** `scope` (`project:<stored id>`) is in a tool call, an allowance and what a turn went without; the last has the project's name too. Without it, it is the user's.
- **Watching.** Each file followed is looked at again every 30 seconds where its watch couldn't be put (the user's limit is used up, a folder that can't be read), said that it lost something, or its project's folder went or came back.
  A watch that can't be put says so at once, and was put again without end: that ended the app, and is fixed for the user's own file too. It was in 6a's `ConnectionsWatch` (077d4d9c) already, and so in the `.deb` built from it.
- **A second name.** A project's file with more than one hard link is refused at every read, as a write through the other name is told to nobody who watches this one.
- **Known limits.**
  - `WhereIs` looks on the user's `PATH` and says where; a start may still refuse that program.
  - A file changed between the last look and the process starting is seen by the watch, which ends the server.
  - A project whose folder is moved is mostly told by the watch at once; where it isn't, and for a file that can't be watched, it can take up to 30 seconds before its server ends. A turn, a start and a call read it themselves.
  - A hard link made after a server started, and a write through it, is found at the next turn, start or call, not by the watch: until then the server that was accepted goes on running. No call reaches it after the change.
  - A tool that joins equal files by hard links makes a project's file unusable until it has one name again; the reason says so.
  - A `.saffron` folder that is made while the page is open, in a project that had none, is seen at the page's next change.
  - A fixed version says that the command names one exact version of that package, no more. What it needs in turn, and what it fetches when it runs, can change without the file changing (R-095).
    No list of packages that fetch can be complete.
  - Of the words after a program, 64 are looked at for what it runs. Beyond that Saffron can't tell, and says so with what it had seen. For a file that is too long to accept nothing is worked out.
  - `CommandCode` reads words, not programs: a program with a known name that is another one, a package that takes code under an option Saffron doesn't know, and what a script does are not seen. It is a warning, and never says that something is safe.
- **Provisional words:** DQ-340 to DQ-342, in the list at the end.
- **Classes.** `ConnectionStates` builds what the page shows, `ConnectionSettingsService` makes the user's changes, `ProjectConnectionAnswers` takes the answers about a project's file and its removal,
  `ConnectionChanges` has them take turns, and `ConnectionClearing` clears what is left. `ConnectionsPage` puts them together.

## What stream C's page must do

From infosec's review of 2026-12-24. This stream's engine side is merged only together with the page, as the thread's line sends the user there.

1. **Accept is never chosen beforehand** and isn't what Enter does. **Not now** is as easy to reach.
2. **Every command and every argument is there whole, and numbered,** with the counts (`Characters`, `Lines`) beside the buttons. One that `IsTooLong` has no Accept.
3. It says where the file came from, that what it lists **runs as the user, outside the sandbox**, and whether the last commit has this content (`LastCommitAsync`, asked for the question on show): unknown is said as unknown, and an answer with another digest than the question on show is dropped.
4. **The warning of R-095** for all that is fetched, for a fixed version too. The sentence there: "This names version 1.2.3 of good. What that package fetches when it runs can still change." It promises nothing more.
5. **Can't tell is said as plainly as the other warnings.** Each statement of `ConnectionCode` that holds is drawn, and no result looks safe.
   When `Fetches` is true and `Packages` is empty, the page says "Saffron can't tell what is fetched": `CannotTell` is false in most of those cases.
6. **Letters outside plain ASCII** in a command, an argument or a package are pointed out (`Letters`; a package is a part of an argument).
7. The likeness to one of the user's own (`Likeness`, `LikeId`), and that **no comparison could be made** (`ComparedWithYours`).
8. What is ignored (`Ignored`), what changed, before and after (`Change`, `Before`), and what was removed (`Removed`).
9. **The digest that was drawn is what is sent back.** When the file changes while the question is open, Accept is withheld until the user asks to see what it says now.
10. **Use the kept values** is an answer of its own (`HasKeptValues`), which names the connection and the new command.
    The version and the way of running it goes with are taken at the press, not when the page was drawn. A value entry that is open closes when the command changes.
11. Where a project's agent is picked: the project can rewrite that agent at any time, and every call asks. A project's agent that lost the connection by a change made by hand is shown as not given.
12. **The project is named** on every row, value and leftover.
13. `RemoveProjectResult.RemovedValuesLeft` is shown: the project is gone, and a value of it is still in the keychain. Today `NewThreadViewModel` takes any answer but `Removed` for a project that is still there.
14. `ConnectionAgentRoot.Project` has a place in `ConnectionSentences.OriginOf`, which throws for it, and in `AgentOf` (from stream B).

## As built: stream B

2026-12-24. The page is `ConnectionsView` and `ConnectionDetailView` in `Saffron.UI/Settings`, over `ConnectionsViewModel`, `ConnectionDetailViewModel` and
`ConnectionAddViewModel`; every sentence is in `ConnectionSentences`. It shows the user's file only. A second group in the list is one more heading and its rows.

- **Changes go in order, each for what the user saw** (reviews of 2026-12-24). A press takes down the file's version and the command that is drawn (`SeenConnection`); a question takes them
  when it is asked. Waiting behind others, it is taken on only by Saffron's own changes. When another program changed the file meanwhile, the engine gets the old version and answers that the
  file changed; when the connection runs another command by then, the engine isn't asked at all. So a value typed for one program never goes to another. Restart is held to the command too; deleting a value isn't, as one the user wants gone goes.
- **A command that changes under a value being entered** empties and closes its entry, and the page says why. The user's own new command doesn't.
- **A late answer** touches only what it is about. A second press while the first is being done is the same press, unless the fields hold something else by then: that one waits its turn, and what was typed since stays. What failed is said with its connection's
  name when another is open. Focus moves, and the question before a Restart comes, only while the user is still where the press was made. A state from before a change isn't drawn over it. Buttons stay enabled meanwhile, as one that goes dead loses the keyboard's focus.
- **What was typed** as a command or in the Add form stays while another connection is looked at, and while the file has a mistake that hides the connection. It is gone once the page is left, by
  another section or another place in Saffron. A value goes sooner: when its entry, its connection or the page is left.
- **When the state stops coming** the page says so over what it last read and reads again by itself, once until something comes that no reading gave before; Try again does it by hand. It is said
  to a screen reader each time the page stops, also after a reading that recovered. The same holds when the first reading fails.
- **Many tools** are added ten at a time with the window drawn in between: a hundred held it for 0.8 s at once, now 0.2 s at most at a time while they are added
  (seen here, Debug build). After the last ones the review saw it held for 0.4 s once and 0.2 s once, perhaps by the fidelity build's own list of boxes; that isn't measured without it.
- **The value's field** (AC-12) is masked, is emptied as its text is handed over, on Cancel, and when the connection, the section or Settings is left. `ConnectionWords.ValueReach` stands whole over it, `ConnectionWords.FolderRisk` over Allow for a folder.
- **The fields are drawn whole.** Under text of a fractional height the dots and letters typed were cut off, and the focus ring was left behind: GTK repaints too little there (the Linux platform's gap 31, confirmed: with every
  field and its containers on whole pixels it is gone). `TextFieldRepaintsTooLittle` does that for every `Entry` and `Editor` of the app. The drive compares what is on screen with a full redraw at each step.
- **The entry of a value comes into view whole** (`FormScroll`): what a value can reach, the fields, Save and Cancel, at 960 by 640 too. Where it doesn't fit it is shown from its top. Add a value is away while one is being added; it stays while a value the connection has is replaced.
- **A new value ends the server** (its way of running has changed), so the page says Not running and offers Start; it does not start it by itself. The tools are listed again once it runs.
- **Allow's meaning** (AC-7) is under the tool whose switch was set to Allow, the first time in each visit to the page, and is read out.
- **Open the file** (AC-10) is `IFileOpener`: `Gtk4FileOpener` gives GTK's file launcher the path the engine gave, for a plain `.yml` file at a full path, never a link. There is no
  command line and no shell. The log has the outcome only (2313, 2314). `FileOpenerPlacementTests` holds it. Without an
  opener, or when it fails, the page shows the file's path. The Windows and macOS app has no Connections page yet.
- **Where connections don't run** the page says so and Start is off. Adding and changing still work.
- **A narrow window.** Under 412 px of column the state goes under the name, Arguments under Command, and a value's state under its name.
  The arguments' box is as high as their text, wrapped lines too, up to 12 lines: at first it counted arguments, and hid the last ones of a long command.
  Space at the right of the column is a margin, not a width asked for: GTK measures a sentence at the width there is, and drew the last line of what a value can reach under the next label.
- **Text from outside** breaks inside a long word, with no hyphen, everywhere on the page. The drive's server showed that a description of one long word was drawn over the switches beside it.
- **A description the server's limit cut** says so under it, folded or not, in the approval card's words (`ConnectionToolRow.DescriptionIsCut`).
- **For a screen reader** what a value can reach is read out when its entry opens, and `FolderRisk` is the hint of the folder's Allow. The masked field gives it a dot for each character; to an input method it is a password
  (`PasswordFieldSaysNoPurpose`: the backend said plain text).
- **Names for a screen reader.** On Linux a plain button was named by its text alone, so each Remove was only "Remove". `ButtonIsNamedByItsTextAlone` gives it its description, on every page.
- **Restart and Start** carry the version the user saw, and the engine refuses when it is another by then (stream C). `ConnectionSentences.OriginOf` and `AgentOf` place `Project` too.

**Where it leaves the frame.** The frame wins on sizes; these are the brief's or DQ-328's: no Services group, no Import a config, no Transport field, so two fields side by side and not three. Arguments are one per line in
a box that grows (AC-3), not one line. The list has the state in words where the frame has "stdio" (AC-1), with the reason on a second line. A chip has a × and its press takes the connection away. Each value has a row; the frame has one.

**Evidence.** `ConnectionsPageTests`, `ConnectionsViewTests`, `FormScrollTests`, `TextFieldPlaceTests`, `Gtk4FileOpenerTests`, `FileOpenerPlacementTests`. `check-geometry.sh`: Connections against the designer's render where the two pages have the same parts
(it draws Gmail; a local server is in the frame's source only), and 15 guards for the other states and the smallest window. `check-connections.sh`: from the keyboard alone, on the real engine and a real server, with a home folder of its own and a
keychain in memory, at 1440 by 900 and 960 by 640: add, enter a value, start, Allow, give an agent and take it back, restart, relaunch, remove. The value reaches the server's environment and is in no file; the masked field's text is read as a screen reader reads it.
**Not proven:** a real keychain and its prompt from this page, a real screen reader, the desktop's own program opening the file, Windows and macOS.

## As built: stream C, the page

2026-12-24. `ConnectionFileView` over `ConnectionFileViewModel` shows a project's file: its question, or what an answered one means. `ConnectionQuestionLines` makes the question into lines, each with its place in front.
A project's connection has the page of the user's own. No frame draws any of it.

- **The list.** After the user's own comes each project by its name. The first row under a project is its **Connections file**, with how it stands; its connections follow. With nothing of the user's own to show, the
  question opens by itself; after Not now it doesn't, until the page is left.
- **The question.** From the top: where the file came from and that it runs as the user outside the sandbox; the last commit; what changed; each connection with its command and arguments; what Saffron can and can't tell; what
  an accepted program can reach, all that the owner was told: "What you accept runs as you. It can reach your files, your SSH keys and your Claude login and, while your keychain is unlocked, your Claude and GitHub tokens and
  the keys of your other connections. It can also change your connections file and Saffron's records. Saffron can't tell whether it is safe, or notice if the program
  itself changes. What its tools say can also steer an agent, for example into using your other connections."; the counts; **Not now**, then **Accept**. The two look alike, and neither has the keyboard. Every warning has the same mark. When no statement of
  `ConnectionCode` holds the page says it can't tell. A connection's name is in Geist Mono there, as a 0 looked like an O.
- **A long file** is shown 100 lines at a time, and Accept comes only once all of it is on the page. One over 64 Ki characters has no Accept and isn't shown.
- **A file that changes while its question is open** goes, and with it Accept: a press on its way, a click or a key, was meant for what stood there before. In its place, at the top of the page, is one line and
  **Show what it says now**, and only that press brings the question, from its beginning, and Accept. There is no timer. The rule is one for all of it: per project the page
  remembers what the user could answer last, the digest and every statement together, and withholds any other question, whatever came between: the file gone, a mistake in it, another content, or the same file of which something
  else is said now, such as where its program is found. So is a question that comes up by itself in the place of what the user looked at. Each further change withholds it again, says how many there were, and is announced.
  Where a program is found is looked up only when the page gets a new state, so it
  can be out of date on the page: what is accepted is the name. The keyboard goes from the question to that button, and after its press to the file's row in the list, where Enter once more answers nothing.
  At an acceptance the engine compares the digest that was drawn with the file. That refuses an old answer to a new content, but neither a press on a new question nobody read, which this is for, nor one where only a statement
  changed, as the digest doesn't have it.
- **No other project's question takes a question's place.** When the open file goes, the page says so and stays; another project's file that waits is a row in the list. A question opens by itself only while nothing has been
  open since the page was, and not after Not now. A page that is come back to still shows what was open, so that counts as open. A question that wasn't shown since the page was opened says so, and not that it is new since the user looked. With nothing open beside such a file, the page says that it needs the user or can't be used, and not "No connections yet".
- **The last commit** is asked for as the question is drawn, and again when the page is come back to. A commit made meanwhile isn't seen before that: a known limit, as the page isn't told of the window's focus or of HEAD.
- **The question stands on whole pixels** (`WholePixelColumn`), as does all above it (the page's title is 27 high, not 27.3), and has a ground of its own. Under a fractional height GTK left lines of old text and rings behind when it was scrolled, and without the ground it left out the top row of some letters (gap 31). The drive
  compares it with a full redraw at each notch of the wheel, and passes over nothing in it; lines of a ring left beside it are printed.
- **After Accept** the page opens the file's first connection, and the keyboard goes to the file's row in the list: Enter once more starts nothing.
- **When an accepted file changes** its question takes the place of its connection that was open, a value being typed is emptied, a screen reader is told, and the keyboard goes to the file's row if it was on what went.
  The drive found that it went to the window's first button, and that MAUI doesn't know where it is on Linux: `KeyboardFocus` asks GTK.
- **Restart and Start** give the engine the version of the user's file, or the accepted digest of the project's. Between that comparison and the start itself there is still a moment; a project's file is
  compared again just before the start (AC-20), the user's own is read again.
- **Use the kept values** shows the connection's name and the command as it is now, each argument by its number as in the question, right over the button.
- **A project's agent** says in place of its own description that the project can rewrite it and that every call asks. A project's connection goes to that project's agents, or to the user's.
- **Removing a project** that leaves a value in the keychain shows a dialog that says so, and where to delete it.

**The fourteen points, and what holds each** (`ProjectConnectionsPageTests`, P; `ConnectionsViewTests`, V; the drive's scenario `project`, D):

| | |
|---|---|
| 1 | V `The_question_has_not_now_before_accept_…`; D |
| 2 | P `Every_text_of_the_file_is_there_whole_and_numbered`, `A_file_nobody_could_read_…`, `A_file_of_many_lines_…`; V `A_file_too_long_to_read_…` |
| 3 | P `Whether_the_last_commit_has_it_…`, `An_answer_about_another_content_is_dropped`; V `What_an_accepted_program_can_reach_…` |
| 4, 5 | P `Each_statement_of_what_the_command_runs_is_a_warning`, `A_fixed_version_is_named_…`; V `Every_warning_has_the_mark_…` |
| 6, 7 | P `Letters_outside_ascii_…`, `A_name_like_one_of_the_users_is_said`, `That_nothing_could_be_compared_is_said`; V as above |
| 8 | P `What_is_ignored_…`, `A_changed_file_shows_before_and_now_…`; V `A_changed_file_is_drawn_…` |
| 9 | P `Accept_gives_the_digest_that_is_drawn_…`, `A_file_that_changes_while_it_is_open_…`, `Each_further_change_withholds_accept_…`, `A_question_that_comes_by_itself_…`, `An_acceptance_of_what_the_file_no_longer_holds_…`; D |
| 10 | P `The_kept_values_are_an_answer_of_their_own_…`, `A_file_that_changes_brings_the_question_back_…`; V `What_the_kept_values_were_entered_for_…` |
| 11 | P `The_users_connection_can_go_to_any_projects_agent_…`, `A_projects_agent_that_lost_the_connection_…`; V `A_projects_connection_is_drawn_…` |
| 12 | P `A_projects_connection_says_whose_it_is_everywhere` |
| 13 | `ProjectsTests.A_removed_project_that_leaves_a_value_says_so` |
| 14 | `ConnectionsPageTests.An_origin_nobody_placed_is_not_guessed` |

**Left out.** A project's file can't be opened from the page: its path is shown. The question about a file isn't in a thread, only the line that it waits. The Windows and macOS app has no Connections page yet.
Known on Linux: a button's focus ring, or text that was scrolled, can leave a line 1 or 2 px high behind until that part is drawn again (the platform's gap 31, on every page but the question about a file).

## The Add form, issue #86

2026-12-24. Built, and reviewed as built: code review PASS WITH COMMENTS (at `26060e1d`), infosec APPROVED WITH COMMENTS (at `f6481603`); their points are taken in. Before the build infosec read the criteria at `74f6a2be` (REQUIRES CHANGES in the text: 5 Medium, 8 Low, no exception); all are taken in below. From the owner's first use of the page: a whole command line pasted into Command, then `NAME=value` settings, a key among them, typed into Arguments and saved as plain text.

**Words used here.** A *setting* is a word `NAME=value` whose name has the form of a value's name and whose value isn't empty. Its name can be a *refused* one ([Refused names](#refused-names)): `UV_PUBLISH_TOKEN` and `GIT_TOKEN` are, and carry keys all the same. A *plain setting* is one that stands in a command or its arguments.

### Criteria

**What is recognised, and when**
- **AC-31** Recognising is pure text work on the page: no shell, no file, no network. Two things aren't the page's own: the rule for a value's name, which moves to `Saffron.Contracts` so that the page and the engine
  use the same one, and whether a path exists, which is asked through the contract (AC-33). The engine checks every name, value and command again.
- **AC-32** The form looks at Command and Arguments when text comes in by more than one character at once (a paste, a drop), when the field loses the keyboard, and at Add. While the user types character by
  character it changes nothing.
- **AC-33** Command holds a line when it has white space outside a program that exists as typed. Settings are found and masked first, by the text alone. Only then, when the program begins with `/`, the engine is asked for the longest beginning of
  the text from there up to the next setting, ending at a white space or at its end, that is a file: that is the program, and what follows is split. So no setting is in a path that is looked up. At most 32 are looked at. The answer is only a length, and is dropped when the text is another by then. The text isn't logged.
- **AC-34** Words are split at spaces and tabs, as `sh` does: another white space, such as the non-breaking space many web pages put into a command, is a sign that isn't understood. They are read with single quotes, double quotes and backslash as `sh` reads them; a backslash at the end of a line joins it to the next. Nothing is expanded. These, where `sh` would give them a meaning, are not understood: `$` and a
  backtick; `~` at the start of a word or of a setting's value; `*`, `?`, `[`, `{`, `}`, `(`, `)`, `!`; `|`, `;`, `&`, `<`, `>`; `#` at the start of a word; any other line end. Nor are an open quote, a backslash with nothing after it, an argument that is empty or has a line end
  (the form has one on each line), or more than 64 Ki characters. Then the page says so and names the sign, not the text, and nothing is split, moved or added.

**A command line in Command**
- **AC-35** A line that is understood is offered as its parts: the program, then each argument by its number, drawn as text from outside, and the settings by name. **Split it** puts the program into Command and the arguments into Arguments, one on each line,
  before what was typed there already. It adds nothing: the user still presses Add. It is there once every setting of the line has its answer (AC-38). **Put it back** gives the field the line as it was typed, a key in it too, as that is what the user asks for: the masked copies are emptied then, and Add, or leaving the field, offers it all again.
- **AC-36** Add with a line in Command, understood or not, adds nothing, says why, and takes the keyboard to the offer or to the field. So a command with a space in it is accepted only when that file exists; one that doesn't exist yet can be written in the file by hand. The page says both: what to do with the line, and what to do when it is one program.

**A setting**
- **AC-37** Settings are looked for before the program of a line (also after `env` with no option), among its arguments, and in Arguments, where a whole line has to be one. As soon as one is recognised its text is out of the plain field and its value is in a
  masked one, before anything is asked of the engine. Undo in the field doesn't bring it back.
- **AC-38** Each is an offer, and no answer is chosen beforehand: **Keep it in the keychain**, **Take it out**, and **Leave it as an argument**, which puts the text back where it stood (at the end when the text around it is another by then), exactly as typed, and isn't asked again while that text stays. While one has no answer Add adds nothing, says so and goes to it.
  Before a program without `env` a setting means nothing without a shell, so there it can't be left. When every setting after `env` is kept or taken out, `env` goes too and the next word is the program; when one is left, `env` stays the program.
- **AC-39** A refused name is recognised too, and its value masked. The page says that Saffron gives a server no value of that name, and that an argument is saved in the file as plain text. The keychain isn't offered: the answers are **Leave it as an argument** and **Take it out**.
  Not settings: a word that begins with `-` (but AC-41), and one with nothing after the `=`, or only more of them, as the end of many keys looks like that and the "name" would be the key.
- **AC-40** A line in Arguments whose value stands whole in one pair of quotes is kept without them, and the offer says so. Left as an argument it keeps them. The same for a plain setting that is moved (AC-51).
- **AC-41** After `docker run`, `docker container run` and the same of podman, `-e NAME=value`, `--env NAME=value`, `-eNAME=value`, `-e=NAME=value` and `--env=NAME=value` are settings. Kept, the option stays with the name alone, as that is how these pass a value on by its name; taken out, the option goes too.
  Everywhere else the whole word goes. When the word before it begins with `-`, the offer names that option and says that it stays, so that `-e TOKEN=x --port 3` doesn't become something else unseen.
- **AC-42** Two values of one name are refused, and the page says to take one out.

**Values in the form**
- **AC-43** The form has **Add a value**: a name and a masked field, by the rules and checks of the connection's own, up to the 64 a connection can have. An offer that is taken becomes such a row. `ConnectionWords.ValueReach` stands whole over them from the first one or the first offer on, and is read out then.
- **AC-44** Add carries the values as `SecretText`, and each field is emptied as its text is handed over. In this order, all in the engine's one turn:
  1. every name, value and argument is checked, and that the file can take the connection, before the keychain is asked. A name that comes twice, or that the connection lists already, is refused here, whatever the page did;
  2. each value is kept in the keychain, for the command, arguments and value names the connection will have. The press may open its prompt, once;
  3. the connection is written into the file, with the names only;
  4. the server is started, with its values.
- **AC-45** It is all or nothing. When the keychain is locked, missing, refuses or its prompt is dismissed, also after the first value, those already kept are deleted, nothing is written and nothing starts. The same when the file can't be written or has changed.
  The page says that the connection wasn't added and that no value was kept, and asks for the values again; the names, the command and the arguments stay. A value that couldn't be deleted again is under Kept values nothing uses, with Delete, and the page says that one is left.
  Taking back covers the names this press tried and no other, the one that failed too when the keychain can't say whether it has it. It opens no second prompt: what can't be deleted without one is listed. Once the file is written nothing is taken back, also when the database fails after it: the page says what wasn't done.
  Once the first value is kept, going away stops neither the rest nor the taking back. If Saffron ends in between, the value is listed there at the next start.
- **AC-46** A recognised setting's value is never written into `connections.yml` unless the user pressed **Leave it as an argument**. A failure never turns a value into an argument.

**A program that wasn't found**
- **AC-47** On the connection's page the reason shows the command that was looked for, drawn as text from outside. For a bare name it says that the program was looked for in the folders of the `PATH` Saffron was started with, which on a desktop can be other ones than in a terminal. That `PATH` isn't shown.
- **AC-48** For a bare name of the user's own connection the engine looks, in this order, in `~/.asdf/shims`, `~/.local/share/mise/shims`, `~/.volta/bin`, `~/.local/bin`, `~/.cargo/bin` and `~/.bun/bin`. The list is fixed. A program there that can be run is offered by its full path, unless `ProgramRule` would refuse that program: where its links lead, and what its first line says it is run by.
  Looking runs nothing. **Use this program** changes the command as the page's own Save does (AC-29): it starts nothing, and values that were entered wait for **Use the kept values**, which the page says right there, before the press and after it. The start then has every check it has today. It can still fail, as such a program can need others that aren't on the `PATH`.
- **AC-49** The thread's line, what the agent is told and the log keep today's words, without the command. The command is in no announcement.

**A plain setting that is there already**
- **AC-50** The page of a connection with plain settings names each, one with a refused name too, and says that they stand in the file as plain text. When the saved command itself is a whole line, with a setting in it or not, the page says so and offers **Show its parts**, which recognises it as if it were pasted. It is said for as long as it is so, and is no state of the connection.
- **AC-51** For the user's own, where its command can be changed on the page, each whose name isn't refused has **Move it to the keychain**. The press carries the version, and each argument's place and name, never a value: the engine reads that from the file it checked. First whether the file can take the change, then the keychain, then one write that takes the argument out (or leaves the name, AC-41) and lists the name;
  when that write fails the value is deleted again and the file is as it was. A name the connection has already, or has twice among its arguments, isn't offered, and the page says why.
- **AC-52** It is another way of running, so all of AC-29 holds: the connection's other values wait for **Use the kept values**, each tool on Allow asks once, and an allowed folder has to be allowed again. The page says so before the press. What was just moved is for the new command at once, as the user has just answered for it with this command.
  So this goes the way of a changed command and not of an added name, which carries the other values over. With more than one, **Move all of them to the keychain** does it in one change, all or nothing, so that moving the second doesn't make the first wait. The server ends and isn't started by itself.
- **AC-53** After any change made on the page that takes a setting out of the file (a move, a Save after a split, an argument deleted by hand and saved), the page says that the old value was in a plain file, who could see it, that backups and older copies may have it still, and that the user should make a new one at the service, turn the old one off there and enter the new one here.
  That stands there until the value is replaced or the page is left.
- **AC-54** For a project's connection the page says the same of its plain settings and that Saffron doesn't change the project's file. There is no button.

**A connection's own page**
- **AC-58** Command and Arguments of the user's own connection recognise the same, in the same way (AC-31 to AC-42), and Save stands where Add does: with a line that isn't split or a setting without an answer it writes nothing. An argument the file has already
  isn't asked about: that is AC-50's. A setting whose name the connection has already can't be kept in its place: the page says to press Replace at that value. Save carries the new values with the command, in AC-44's order but for the start, and all or nothing (AC-45): after a refusal the file, the values it had and what was typed as the command are as before, and the new values are asked for again.
  The new values are for the new command. The ones it had wait for **Use the kept values**, tools on Allow ask once and folders go, as with every changed command (AC-29). Cancel, another connection and leaving the page empty the new values.

**Everywhere**
- **AC-55** What was typed or pasted is in no log, exception, crash record, dump of the page's types (`ToString`) or announcement. The one that keeps a press from being done twice (`Once`) holds no value, and lets its text go when the form is emptied. An announcement says what happened in Saffron's words only, without a name, a word or the sign. The masked field's own reading is as today.
- **AC-56** When another connection is opened or the page is left, every value in the form goes, in an offer too. Going to another connection keeps the names, with a line that the values were emptied; a line that waited to be split goes back into Command without its settings' values. Leaving the page empties the whole form, as now.
- **AC-57** All of it by keyboard, at both sizes, with an accessible name that says what each button is for. Recognising moves no focus: it is announced. After Split it the keyboard is in Command; after an answer about a setting, on the next offer or the field it came from.

### Provisional words

`TOKEN`, `npx` and the paths stand for what is there.

| | |
|---|---|
| DQ-345 | "This is a whole command line. Saffron needs the program and its arguments apart." · Split it · Put it back · "Split the command line first, or put it back and change it." or, when nothing was taken out of it, "Split the command line first, or change it." · "Saffron can't use this command as it is. Enter the program alone and put its arguments under Arguments. If it is one program with a space in its path, that file isn't there: install it first, or write the connection in the file by hand." |
| DQ-346 | "Saffron can't split this line: it has a sign that only a shell understands:" and the sign · "…: a quote isn't closed, or it ends in a backslash." · "…: it is too long." · "…: an argument is empty or has a line break. That can be written in the file by hand." |
| DQ-347 | "TOKEN looks like a setting for the server. As an argument it is saved in your connections file as plain text. If it is a key, keep it in the keychain." · before a program: "TOKEN looks like a setting for the server. Keep it in the keychain, or take it out if the server doesn't need it." · Keep it in the keychain · Leave it as an argument · Take it out · "The quotes around it are left out." · "-e, before it, stays as an argument." · further on in an argument: "TOKEN looks like a setting for the server, further on in an argument. As an argument it is saved in your connections file as plain text. If it is a key, take it out." · "The whole line is left or taken out. Paste a whole command line into Command, where Saffron can split it." · in a line in Command: "The whole argument is left or taken out." · more than one in an argument: "DEBUG and TOKEN look like settings for the server, in one argument. As an argument they are saved in your connections file as plain text. If one of them is a key, take them out." · in one word before a program: "DEBUG and TOKEN look like settings for the server, in one word. Take it out, and add as a value what the server needs." · "Its value has spaces in it." · to a screen reader, when another line is put over the first: "The settings that were taken out of the line before went with it." · "Choose first what to do with each setting." |
| DQ-348 | "UV_PUBLISH_TOKEN is a name that can change how programs load or whom they talk to, so Saffron gives a server no value of it. As an argument it is saved in your connections file as plain text. If it is a key, take it out." |
| DQ-349 | "The connection wasn't added, and no value was kept. Enter the values again." · for a command that is changed "The command wasn't changed, and no new value was kept. Enter the new values again." · "Nothing was changed. A value that was kept couldn't be deleted again: it is listed under Kept values nothing uses. Enter the values again." · "There are two values of one name. Take one out." · "The values were emptied when you left the form. Enter them again." |
| DQ-350 | "Looked for:" and the command · "It is a name only, so Saffron looked in the folders of the PATH it was started with. On a desktop these can be other folders than in a terminal." |
| DQ-351 | "There is a program of that name here:" and its path · Use this program · "This changes the command. Values you entered wait until you press Use the kept values, and nothing is started." |
| DQ-352 | "These settings are in your connections file as plain text:" · Move it to the keychain · Move all of them to the keychain · "Moving one changes the command. Other values of this connection wait until you press Use the kept values, a tool on Allow asks once more, and a project's folder has to be allowed again." · "There is a value of this name already. To change it, press Replace there." · "It is there twice." · "Saffron gives a server no value of this name." · "It is further on in an argument, so Saffron can't move it." · "It is in the command itself." · "The saved command is a whole command line." · Show its parts · for a project: "These settings are in the project's file as plain text, where everyone who has the project can read them. Saffron doesn't change that file." |
| DQ-353 | "TOKEN is in the keychain now. Its old value was in a plain file, and while the server ran, other programs and other accounts on this computer could see it. Backups and older copies of the file may still have it. Make a new one at the service it is for, turn the old one off there, and enter the new one here." Without its first sentence when it wasn't moved. |

### Decided here

- **Split on the page, not in the engine.** The text is there already, and no type of the contract then has to carry a value back (the rule since stream A).
- **All or nothing** (AC-45). Kept values of a connection that isn't there would have to be found and explained; entering them again is one paste.
- **The values are asked for again after any refusal,** also for a name that is taken: the field's rule since stream B is that it is empty once its text is handed over.
- **No "don't say this again"** for a plain setting that is meant to be an argument (AC-50): it would be one more thing to keep, about something that may be a key.

### Known limits

- A key under an option (`--api-key x`, `--api-key=x`, `--header "Authorization: …"`, a password in an address) isn't recognised. The hint under Arguments stays.
- Further on in one argument (`npx foo TOKEN=…` on one line) a setting is asked about only with a name in capitals; a lower-case one can't be told from ordinary text. Nor are `TOKEN: x` and `TOKEN = x` recognised, anywhere; `"TOKEN": "x"` as words of a line in Command is the same, as the line's quotes go when it is split.
- Docker's `-eNAME=value` and `-e=NAME=value` are recognised after `run` as the first word (or `container run`), not after an option of docker's own before it, in `docker compose run`, `docker create` or `docker exec`, or behind another program (`sudo docker run`). Nor is `-e` run together with other options (`-iteNAME=value`). `-e NAME=value` as two words is asked about everywhere.
- For docker and podman any `-e` after `run` counts, also one after the image, which is for the program inside. The user sees what is left before Add.
- The clipboard, the selection it was copied from, and what a clipboard manager keeps, still have what was copied. Between the paste and the next drawing the plain field has it too, and an assistive program is told of the pasted text before Saffron can do anything.
- A line that isn't understood stays in Command as it is, a key in it too, also while another connection is open: in memory only, and gone when the page is left.
- A key typed by hand is in plain sight until the field loses the keyboard.
- Moving a value doesn't take it out of backups or of older copies of the file, which is why AC-53 asks for a new one.

### Where it goes, and tests

Contracts: `AddAsync` and `SetCommandAsync` take the values; new are the question about a program's length, the move of one or more arguments, and on a row the program looked for, the one that could be used and the plain settings. Core: the order of AC-44 and AC-51 beside `KeepNewAsync`. `Saffron.Mcp`: the fixed list beside `CommandPath`.
UI: a pure splitter, and one row for a value in the form. No migration, no new package.

Each criterion has a test. Besides those: a canary value in every path, looked for in the log, the announcements, the exceptions and the files; a failure put in at each step of AC-44 and AC-51, with the keychain, the file and the list of kept values looked at after it; the splitter against `sh` itself for lines it understands, and never a split for one it doesn't;
a name the connection has already, given straight to the engine; a keychain that fails on the second of three values; a database that fails after the file is written; a refused name with the canary in Arguments;
the drive pastes `npx`-like lines and a key at both sizes, looks for the key in the accessible tree, and tries undo and redo in both fields. (Tried in GTK 4.22 alone first: setting the text from code clears the history of both an `Entry` and a `TextView`.)

**Privacy.** The screening stays as it is. PIA [0007](../privacy/0007-connections.md) gets, with the build, that a value can be entered in the Add form, that a plain setting stays in `connections.yml` when the user leaves it there, and that other accounts on the computer can normally see such an argument while the server runs.

### As built

- **The rule is one last look** at exactly what will be written, the command and each argument, right before Add or Save hands it over (`ConnectionCommandForm.HandOver`): nothing goes while a setting is in it that neither the user left there nor the file has already. The looks before it are for the user's comfort.
- **What stands around a setting is looked past:** white space, characters that can't be seen, and quotes around the whole, with the comma of a list after them. The quotes and the comma don't go to the keychain; a space at the end of a value does, as it can be meant. Left as an argument it stays as typed.
- **A setting further on in one argument** (a name in capitals with `=` after white space, as in `export TOKEN=…`, or JSON's `"TOKEN": "…"`) is asked about too. It can't be told from what stands around it, so the whole argument is left or taken out, and the page says that a whole command line goes into Command. On a connection's page it is named and not moved. The same for an argument that begins with a setting and has another one further on (`DEBUG=1 TOKEN=… npx foo`): where the first one's value ends isn't clear, so all are named together and none is kept or moved by itself. In a word before the program they can only be taken out.
- **A value with white space in it** that would be kept (`TOKEN=… npx foo` on one line) isn't refused, as it can be meant, but the offer says so.
- **A setting that was left, saved and then taken out of the file** (moved, or by another command) is asked about again when the fields still have it: leaving it was about the file as it was.
- **Save during another change of the command** (a move, Use this program, a Save before it) waits for it when the fields have a setting that isn't asked about because the file has it, and looks at the fields by what the file has then.
- **Add or Save that waits** (for such a change, or for the engine's look at a path) isn't done for a user who has opened something else or closed the form by then.
- **Another line over the first** takes the first one's open offers along: all of them when nothing of the first is left, and else those the new line has a setting of the same name for. A screen reader is told when they go. A command emptied by hand keeps them, as they still wait for an answer.
- **A setting that waits takes the keyboard itself**, before its buttons, when Add or Save asks for it and after another one was answered: a second press on Enter or Space answers nothing. Tab goes on to the answers (`KeyboardStop.IsRead`).
- **Leaving the form** looks at the fields once more first, so a key typed and not looked at yet goes too.
- **A saved line that can't be split** is looked at word by word, so that a setting in it is named too.
- **Undo.** In the app itself, undo and redo bring nothing back in either field, after a typed line and after a paste (the drive's `form` scenario). GTK forgets a field's history when its text is set from code, so undo stays on.
- **Leaving a field** is told by the platform's own correction: the GTK backend raises MAUI's `Unfocused` for no view (`TextFieldSaysNoFocusLost`). Only these fields ask for it.
- **The parts of a line** are where Command and Arguments are, under both fields. At the minimum window the answers to a setting stand one under the other.
- **After a move or a changed command** the keyboard goes to Start, and to Remove when Start goes dead because other values wait.
- **A move, or Use this program, while something else is typed in the fields** leaves what was typed. A setting that was just moved and stands in that text still is asked about at Save, so it doesn't go back into the file unseen.

### Answered before the build

By the coordinating session, 2026-12-24, each as proposed: a connection's own page recognises the same (AC-58); a path with a space that doesn't exist is refused, with words that say what to do (AC-36); **Use this program** leaves entered values waiting, and says so there (AC-48). Moving a plain setting takes the stricter form, with nothing looser than AC-29 (AC-52).

## Provisional words, for the designer

All of the slice as built, in one list; those of issue #86 are in [its section](#the-add-form-issue-86). DQ-316 to DQ-339 are in `ConnectionSentences`, but for the two in `ConnectionWords` that are named; DQ-315 is in `ConnectionWords`; DQ-340 to DQ-342 come from the engine.

| | |
|---|---|
| DQ-315 | Over the field for a value: what can read it (`ConnectionWords.ValueReach`) |
| DQ-316 | The states: Running, Not running, Starting, Needs a value, Needs your answer, Can't be used, and what is under the last three |
| DQ-317 | Nothing added yet; nothing open beside a project's file that needs an answer, or that can't be used; reading; couldn't be read; connections don't run on this system |
| DQ-318 | A file with a mistake: its line, Open the file, nothing can be changed here until it is right |
| DQ-319 | The Add form and its hints |
| DQ-320 | Start, Restart, Remove, and the questions before Restart cuts off a call and before Remove |
| DQ-321 | What changing the command does; a command that is changed in the file |
| DQ-322 | A value's states, its entry, Use the kept values, the question before Delete |
| DQ-323 | Project folders: Allow, Take back, and what allowing one can lead to (`ConnectionWords.FolderRisk`) |
| DQ-324 | The tools: whose words they are, not listed yet, no longer offered, a long description folded, what Allow means |
| DQ-325 | The agents' list and where each comes from |
| DQ-326 | Kept values nothing uses; a keychain that is locked or not there |
| DQ-327 | A change that wasn't made, as the file had changed or the thing was gone |
| DQ-328 | A question: the frame draws a Services group, Import a config and a choice of http. None works yet, so none is drawn. Is the page right without them until 6c, 6d and slice 10? The subtitle says only "MCP servers your agents can reach"; the frame's words, "Services and MCP servers", come back with the services. Since feature 0042 the last two are drawn. |
| DQ-329 | Under the arguments of a connection that is there: where a key goes |
| DQ-330 | "notes: …" before what is said of a connection that isn't the open one |
| DQ-331 | A project's file that waits: its row, where it came from, the last commit, what an accepted program can reach (`ConnectionWords.ProgramReach`), Accept and Not now, and the name in Geist Mono |
| DQ-332 | What a command runs: fetches, fixed or not, code in the command, can't tell |
| DQ-333 | A bare name and where it was found, letters outside ASCII, a likeness, nothing to compare with, values asked for, values kept, what is ignored |
| DQ-334 | What changed: New, Changed, As you accepted it, Now, Before, what was removed. A question that isn't the one seen last: "This is new since you last looked.", "This has changed 2 times since you last looked.", "This hasn't been shown since you opened the page." (and "has changed once meanwhile"), each with "See what it says now before you answer.", and Show what it says now |
| DQ-335 | The counts, a file too long, Show more lines |
| DQ-336 | A file in use, that can't be used or is gone, also one gone before it was ever accepted; Stop using this file and its question |
| DQ-337 | A project's connection: whose it is, a command only its file can change, what the kept values were entered for |
| DQ-338 | What giving a connection to a project's agent means, in the list and under the agents |
| DQ-339 | A removed project with a value left in the keychain |
| DQ-340 | Why a connection can't be used, on the page and in a thread: the sentences of `ConnectionCodes`, with those for a project's file that isn't accepted, a name the user's own has, and a mistake in the user's own; the thread's lines for a project's file that waits or has a problem |
| DQ-341 | On the approval card, why a tool asks: nobody was shown it before; "This agent comes from the project, so a connection's tool asks every time." (`PermissionRules`) |
| DQ-342 | Why a change on the page wasn't made, or only in part: the reasons in `ConnectionSettingsService`, `ConnectionChanges`, `ProjectConnectionAnswers` and `ConnectionsFileEdit` |
