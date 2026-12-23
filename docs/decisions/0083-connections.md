# 0083 — Connections: servers run as the user, ask first, and may sign in through the browser

**Date:** 2026-12-23
**Status:** Accepted. Points 1 to 4 by the owner (Gareth Hughes), 2026-12-23; points 5 to 9 on record
([0042](0042-what-comes-to-the-owner.md)). Not built.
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

## Amendment: a project's workflow always asks (2026-12-23)

Decided by the owner (Gareth Hughes, 2026-12-23): "Always ask me". Found by infosec over stream B of 6a (M-1).

A workflow in a repository can name one of the user's own or Saffron's agents. The agent has the connections it was given, but the
repository writes its task. So in such a workflow every call of a connection's tool asks and shows exactly what would be sent, also for a tool
on Allow, and no allowance for the thread skips the question. Off stays off. A workflow whose origin can't be read counts as the project's.
It adds to points 3 and 5.

## Consequences

- **Positive:** the switches hold for every provider; a cloned repository can start nothing.
- **Negative / trade-offs:** a server the user adds can do anything they can; many questions until tools are set to Allow;
  6d makes the slice larger.
- **Risks:** R-092 to R-094, for the owner to accept after infosec reviews each part.
