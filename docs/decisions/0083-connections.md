# 0083 — Connections: servers run as the user, ask first, and may sign in through the browser

**Date:** 2026-12-23
**Status:** Accepted. Points 1 to 4 by the owner (Gareth Hughes), 2026-12-23; points 5 to 9 on record
([0042](0042-what-comes-to-the-owner.md)). 6a, 6b and 6c are built (2026-12-25); 6d is not.
**Amends:** [0008](0008-process-boundaries.md) ("Saffron opens no listening port"), by point 4 only.
**Privacy:** PIA [0007](../privacy/0007-connections.md) · **Risks:** R-092, R-093, R-094
**Proposal:** [0004](../proposals/0004-connections.md)

## Context

Slice 6 lets an agent use MCP servers. [0008](0008-process-boundaries.md) settles one hub that gates every tool, and
[0005](0005-app-data-sqlite-and-saffron-files.md) the file. Where a server runs, what a repository may bring, what starts
allowed and how to sign in were open.

## Decision

1. **A local server runs as the user, outside the command sandbox** (owner: "As you, no sandbox"). A security exception:
   most servers need the data and logins the sandbox hides.
2. **A project's `.saffron/connections.yml` is accepted once per content** (owner: "Ask you once"). Nothing in it starts,
   and no address in it is contacted, before that. The user sees the exact commands and addresses. Any change asks again.
3. **Every new tool starts on Ask me** (owner: "Ask me, always"), whatever the server says of it. A tool the server later
   changes (its description or its input) goes back to Ask me.
4. **Browser sign-in is part of this slice** (owner: "Include it now", against the recommendation to wait for slice 10).
   While the user signs in, and only then, Saffron listens on 127.0.0.1, on a port the system picks, until the first valid
   answer, Cancel or five minutes. Only the user's press starts one.
5. **A grant is on the connection, never in an agent's file,** and names the agent and where it comes from. A repository's
   agent cannot give itself a connection or borrow one by its name.
6. **Secrets are in the keychain only.** A server's environment is a short fixed list plus its own values. A token is
   tied to the address it was given for.
7. **One process per connection,** started by Saffron when first needed, shared by threads, ended with the app.
8. **The official library, `ModelContextProtocol.Core`, is the client;** spike V6 passed
   (`spikes/v6-connections/RESULT.md`). It caps nothing, so every limit is Saffron's. The bridge stays hand-written
   ([0024](0024-bridge-and-hub-protocol.md)).
9. **Four parts:** 6a the engine and local servers, 6b the screen and project files, 6c web servers and import, 6d sign-in.

## Consequences

- **Positive:** the switches hold for every provider; a cloned repository can start nothing.
- **Negative / trade-offs:** a server the user adds can do anything they can; many questions until tools are set to Allow;
  6d makes the slice larger.
- **Risks:** R-092 to R-094, for the owner to accept after infosec reviews each part. R-092 and R-093 are accepted (owner, 2026-12-23).

## Amendment 1 (owner, 2026-12-23): refuse programs, ask about folders

Agents can change files in a project, a worktree or a Scratchpad without asking. Saffron refused any server that ran from one,
and any that was given a folder in one to work on, such as a git server pointed at a repository. Asked how strict to be, the owner chose:
"Refuse programs, ask about folders".

1. **Refused, with no way round:** a program or script in such a folder or reached through a link there; an argument that names a file
   there, or a path there that does not exist, which an agent could make.
2. **An argument that names an existing folder there needs the user's word,** one folder and one connection at a time. In 6a that is an
   absolute path in the connection's `project_folders:`; 6b's screen asks. Links are resolved first, and it is that folder only, not one
   that holds it or is in it. A link that is itself in such a folder can never be allowed, as an agent can point it anywhere.
3. **Saffron doesn't start a program it knows takes its code from the folder. The server may still run what it finds there.** A git server
   runs `git status` in a repository an agent made there, whose own settings can name a program (`core.fsmonitor`); a link there can lead a
   server to other files. The user is told so before they allow it. Of the interpreters and launchers Saffron knows, it reads only a few
   plain forms, such as `npx -y <package> <folder>` and `node <script> <folder>`. Written in any other way, every folder in the command is
   refused as a program is, and no entry allows it. One exception: a launcher's name that is the value of `--language` or `--lang` is taken
   for a language.
4. **It is checked at each start.** Taking a folder back ends a server that was started with it. New calls are refused at once; a call already
   running is let finish, for at most ten minutes, and the server ends with it.

**Confirmed (owner, 2026-12-23).** The question that led to this amendment did not say what point 3 does. Told that an agent working in the
project could, through files it puts there, get the server to reach other files or run a program as the user outside the sandbox, and
asked whether project folders should still be allowed, the owner answered: "Yes, when I approve". R-092 is accepted the same day ("Accept").

## Amendment 2 (owner, 2026-12-23): a project's workflow always asks

Decided by the owner (Gareth Hughes, 2026-12-23): "Always ask me". Found by infosec over stream B of 6a (M-1).

A workflow in a repository can name one of the user's own or Saffron's agents. The agent has the connections it was given, but the
repository writes its task. So in such a workflow every call of a connection's tool asks and shows exactly what would be sent, also for a tool
on Allow, and no allowance for the thread skips the question. Off stays off. A workflow whose origin can't be read counts as the project's.
It adds to points 3 and 5.

## As built in 6a (2026-12-23), confirmed by the owner the same day

- **Accepting a tool that changed** (point 3; "Keep the button"). The tool asks, and the card says what changed and shows the server's
  description as it is now, and what the tool takes unless that is known to be the same (security's second reading). The user can press Allow from now on, which accepts the
  tool as it is described now, for every thread. That is kept in Saffron's database, not in the file. Without that button the only way back to
  Allow would be to take the tool off Allow in the file and put it back.
- **A call that was cut off** ("Ask me") is never made again by Saffron, and the tool's next call in that thread asks, also on Allow, and says the earlier one may have
  taken effect. A call whose answer asks for more, or isn't finished, is such a call: it is sent once, whatever the library would do
  ([feature 0039](../features/0039-slice-6a-connections-engine.md)).
- **R-093** ("Accept"): a server's text can steer an agent. Advice given with it: keep tools that write files, run commands or send things on
  Ask me.

## Amendment 3 (on record, 2026-12-23): how 6b applies the points above

Decided under [0042](0042-what-comes-to-the-owner.md) while planning [feature 0040](../features/0040-slice-6b-connections-screen.md). Each is the stricter
reading of what the owner already chose.

1. **A repository's file can only propose a command.** Its switches, agents and folders never count; the user's are kept in Saffron's store,
   not in the repository (points 2, 3 and 5).
2. **An acceptance covers the whole file's exact content,** read from the project's folder and not from a worktree. A changed file stops its
   servers and withholds its values until the user answers again (point 2). Only the last accepted content is kept, and the user can take it back.
   When an accepted file runs a connection in another way, its switches, agents, folders and values start again.
3. **A project's agent can be granted a connection, by project and name, and every call it makes asks** (point 5; amendment 2's reason holds
   for an agent the repository wrote as it does for a workflow).
4. **A project's connection and the user's of the same id are two connections.** Nothing is shared, and the user's wins in a turn. A project's
   is named with its project wherever it is shown.
5. **The page starts a server only when the user presses something.** Opening it starts nothing and reads no secret (points 6 and 7).
6. **Saffron edits only the lines of the connection the user changed** in `~/.saffron/connections.yml`, and never a file with a mistake in it.

## Amendment 4 (owner, 2026-12-23): packages that change, and who can read a key

Asked after the security review of 6b's design.

1. **A project's command that fetches a package with no fixed version can be accepted, with a warning** (owner: "Warn me, let me accept"). A security
   exception to point 2: the content is accepted once, but what it fetches can change without Saffron asking again. The question says so and
   names the package. Refusing such a command was the other choice. Risk R-095.
2. **Keys are offered, though other programs of the user's can normally read them** (owner: "Yes, still fine"). First asked only of the time while the
   server runs ("Yes, that's fine"), and asked again when infosec found that this said too little: any program of the user's, another
   connection's server included, can also normally read a key from the keychain while that is unlocked, and a server can repeat its key in an answer, which is
   kept in the thread and sent to the model's provider. The page says all of it where a key is entered. It adds to point 6: the keychain is still the only
   place Saffron itself keeps one.
3. **What Saffron notes of a key** (owner: "Yes, that's fine"): the keychain shows the connection's name and the key's name, also while locked; the database
   holds which keys exist and a digest of the way of running each was entered for; the page writes the user's connections file, for the user only.
4. **A crashed server's environment can still reach the system log where the crash limit can't be set or the crash handler is a socket** (owner: "Yes, that's
   fine"). Elsewhere it is kept out.

## Amendment 5 (owner, 2026-12-24): a project's servers, and what is kept of them

Asked after the security review of 6b's stream C, before any page could accept a project's file.

1. **R-092 is accepted for a project's servers too** (owner: "Accept"), as a security exception. The owner was told that such a program runs as the user,
   outside the sandbox; that it can reach their files, SSH keys, Claude login and, while the keychain is unlocked, the Claude and GitHub tokens and the
   keys of their other connections; that it can change their connections file and Saffron's records; that the project's author chose the command and an agent
   working there can propose another; that its tools' text can steer an agent into using the other connections, where a tool on Allow runs without
   asking; and that Saffron can't tell whether a program is safe or notice that the program itself changed.
2. **The accepted file is kept word for word in the database** (owner: "Yes, that's fine"), so that the next question can show what changed. A password
   that its author wrote into a command is copied with it, and the owner was told so. It goes with the next acceptance, Stop using this file, or the project.
3. **What the user decides about a project's connections is kept in Saffron's database, and the project's name with it, also in threads and in the keychain's labels,** which other
   programs of the user's can read while the keychain is locked (owner: "Yes, that's fine"). None of it is written into the project.

## Amendment 6 (on record, 2026-12-25): how 6c applies the points above

Decided under [0042](0042-what-comes-to-the-owner.md) while planning [feature 0042](../features/0042-slice-6c-web-servers-and-import.md), after infosec's review of the design. Each is the stricter reading, but for point 2, which the owner decided.

1. **No key is sent over http,** to this computer either: another program could be listening on the port. Allowing it would be a security exception for the owner.
2. **Decided by the owner with R-097** (Gareth Hughes, 2026-12-25, "Yea to all"; looser than it was first written here; infosec's text): **a project's file can't lead into the user's private network, by a name or an address, nor to this computer by a name that hides it.**
   It may name this computer openly (`localhost`, 127.0.0.0/8, `::1`); the question then says that whatever listens on that port gets the calls. With a proxy this holds only for an address typed as an IP.
   A public IPv6 address of a device in the user's network can't be told apart. The user can add a server inside their network to their own file.
3. **A key belongs to the scheme, host and port it was entered for** (point 6), and the engine holds that, not the page.
4. **Only the exact address is contacted.** Redirects and the older SSE transport are refused, and so is an address with a password, or with a query name that
   looks like a key's. A key in the path isn't recognised.
