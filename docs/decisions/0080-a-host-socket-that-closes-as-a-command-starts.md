# 0080. A host socket that closes as a command starts does not stop it

**Status:** Accepted on record ([0042](0042-what-comes-to-the-owner.md)), 2026-12-23. The wording in point 4 is provisional.
**Amends:** [0067](0067-the-sandbox-allows-unix-sockets-and-agents-are-told-about-it.md), point 2 as built, and one consequence of
[0079](0079-a-command-whose-exit-status-is-lost-never-passes.md).
**Issue:** #63.

## Context

Before each command Saffron lists the host's sockets and has bwrap lay an empty file over each one the command could see. Commands with
registry access failed to start when two test processes overlapped. Measured on 2026-12-23, it was neither the proxy, the forwarder,
seccomp nor a time limit, and load alone was not enough (0 of 45 with one process and 32 busy loops). It was two races in the cover:

1. **A listed socket closes before bwrap lays its cover.** bwrap has no place to mount on and ends: `Can't create file at` or
   `Can't mkdir parents for <socket>: Read-only file system`. Read as `sandbox_start_failed`. Every start failure recorded in the
   instrumented runs was this one, and the socket was another test process's: its run's proxy, or its self-test's listener.
2. **A closed socket is taken for a live one.** One whose name is gone is passed over only if further dumps leave it out. They were asked
   by the file's inode, which ext4 gives to the next file made: another program's new socket. Read as `host_socket_unsafe`. All 9 such
   refusals examined were this.

In the app, proxy sockets lie in the runtime folder, which no command sees, so two threads' registry runs do not meet the first race
through each other. Any other program's socket on a shown file system can cause either: a dev server in a repository, a program that ends.
Two self-tests at once share a folder and could. A self-test that met the first was kept, so every command was refused until Saffron restarted.

## Decision

1. **The sandbox is started again, from a new listing**, when bwrap's own first line says it stopped at a covered socket (or a folder
   pinned above one). Every socket the new listing finds is covered, so no command starts with a looser sandbox. At most 10 starts. A
   socket named at two starts together is there and cannot be covered: `sandbox_start_failed`, as before.
2. **Never when the command may have run.** The outer shell's first act is a line on the control stream (`SAFFRON-START`), before
   anything of the command's, which cannot take it back. With it, or any output, nothing is started again, so a command that writes
   bwrap's words runs once on one approval. Such a command no longer reads as refused either (0079's consequence).
3. **A socket is known by its own inode as well as its file's.** It has closed when two further dumps leave it out, and
   is still open only if two made after it was looked for list it.
4. **What may pass is not kept, and not called "can't run on this machine".** Two reasons: `host_sockets_closing` (10 starts each met a
   closing socket) and `self_test_timed_out` (the self-test ran out of its 20 s with no probe failed). Both ask to try again, and the
   next command runs the self-test again. With registry access a timeout takes the registries from that run, not the command; after
   two, for the session, so a forwarder that hangs does not hold up every command.

The mounts, the seccomp rules, the registry list and the time limits are unchanged, and there is still no host port.

## Alternatives

- **Leave out a socket that has gone, without looking again.** It may have been renamed to another shown name.
- **Look again only just before bwrap starts.** Narrower, never closed: bwrap mounts later still.
- **A longer limit.** No limit was involved.

## Consequences

- A new socket that got a closed one's file number is no longer refused by that accident. It was made after the listing: R-076 (a).
- A program that opens and closes sockets without end can still refuse a command, after 10 starts, and says so.
- Not changed: when a covered socket in the *working* folder closes in that moment, bwrap can make the place itself, and an empty file
  is left there.
- Not changed, found while measuring: a socket bound by a relative name refuses every command while it is open (R-077). A run with the
  network shares the host's network, so its sockets are in the host's list, and Saffron's own network self-test binds one such name
  (`.saffron-self-test-<pid>.sock`). Another command that starts in that moment is refused with `host_socket_unsafe`.
- Not proven: the self-test's timeout has not been seen on a real machine; it is tested with a script that never ends.
