# 0080. A host socket that closes as a command starts does not stop it

**Status:** Accepted on record ([0042](0042-what-comes-to-the-owner.md)), 2026-12-23. The wording in points 4, 6 and 7 is provisional. Points 7 to 9 added the same day.
**Amends:** [0067](0067-the-sandbox-allows-unix-sockets-and-agents-are-told-about-it.md), point 2 as built, and one consequence of
[0079](0079-a-command-whose-exit-status-is-lost-never-passes.md).
**Issue:** #63; points 5 and 6, #66; points 7 to 9, #31.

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
   pinned above one). Every socket the new listing finds is covered or refuses the command, as at a first start: starting again loosens nothing. At most 10 starts, and
   none after a stop or the timeout. A socket named at two starts together is there and cannot be covered: `sandbox_start_failed`, as
   before. A credential file or key store that Saffron lays an empty one over (0059, point 4) is started again for in the same way when it has
   gone, or is another kind of thing, by then. The timeout runs from the end of the first start, so the first look at the host (its listings, and a walk limited in entries
   and depth, not in time, as before) is not the command's time; a stop ends that look between dumps and folders. Later looks count.
   Such a place in the working folder is bound onto itself first, so that nothing is made in the project when it goes. That holds for the
   first 100 places (2026-12-31), fewer near bwrap's own limit of 9,000 arguments: with hundreds, a start took seconds. Past that, one that
   goes at that moment can leave an empty file or folder in the project; nothing more is shown to the command.
2. **Never when the command may have run.** The outer shell's first act is a line on the control stream (`SAFFRON-START`), before
   anything of the command's, which cannot take it back. With it, or any output, nothing is started again, so a command that writes
   bwrap's words runs once on one approval. Such a command no longer reads as refused either (0079's consequence).
3. **A socket is known by its own inode, not its file's alone.** It has closed when two further dumps leave it out, and is still open
   only if two made after it was looked for list it. A listener and every connection it accepted have one name and one file between them
   (seen on kernel 7.0), so each is listed and asked about by itself, for its holder too: a closed connection says nothing of its
   listener. A socket the first two dumps did not list, with the same name and file as one asked about, counts as that one still open.
   Where a name and file is found in a shown folder is looked for once, however many connections share it; a name in a hidden folder is
   looked at for each, and its holders asked. The two further dumps are made at most 10 times for one listing; a socket still in the
   last of them then counts as open (infosec L-1).
   A program that ends removes its socket's name and then closes it. When a socket cannot be placed, the host is listed again from
   nothing, at most 3 times in all, before the command is refused. That loosens nothing: every socket in the new listing is covered or
   refuses, and one missing from it is missing from two dumps, the same proof that it closed.
4. **What may pass is not kept for the session, and not called "can't run on this machine".** Two reasons: `host_sockets_closing` (10 starts each met a
   closing socket) and `self_test_timed_out` (the self-test ran out of its 20 s with no probe failed). Both ask to try again, and the
   next command runs the self-test again. With registry access a timeout takes the registries from that run, not the command.
   Each of the three self-tests (ordinary, network, registries) is waited out twice; commands are then refused at once with
   `self_test_never_ends` (`network_self_test_never_ends` for a network run, which says other commands work), so one that hangs does not
   hold up every command. After 5 minutes the next command runs that self-test again, so a computer that was busy for a moment is not
   stranded; each further timeout starts another 5 minutes. With registry access only the registries go meanwhile. A self-test in which a
   probe failed is kept for the session as before, and no command runs without a passed self-test.

5. **A self-test's own socket stands in no other command's way** (issue #66). To prove that a command may use a Unix socket, each
   self-test makes one, by a relative name in its working folder, as a long folder's path does not fit a socket's address. A network
   self-test shares the host's network, so that socket was in the host's list and refused every command started while it was open
   (R-077). A network self-test now makes it in the sandbox's own `/tmp`. The cover passes it over by the device of its file, a file
   system made for that sandbox and on no mount of the host, as it always has for any command's socket there: no name is trusted. What
   the network self-test proves less is a socket in the *working folder*; the ordinary self-test, or the one with registry access, proves
   that, shows the folder by the same mounts under the same seccomp rules, is not in the host's list, and passes before a network
   run's is asked for. The name
   is now random. It held the process id, which each sandbox numbers from 1, so a socket left by a self-test that was stopped, or one
   of a second self-test at the same moment, failed the check with "Address already in use", kept until Saffron restarted, and a
   left one failed it again after that.
6. **`host_socket_unsafe` says what is true of it.** A command with the network that binds a relative name still refuses the others while
   the socket is open, by design. The refusal no longer says that commands can't run on this machine: it says that Saffron could not be
   sure of keeping this command from other programs' sockets, that others may still run and that it can be tried again. It does not
   say that a socket *is* in the way, as the reason also stands for a list that could not be read. The program is named only
   in the user's row (point 7).
7. **The user's row names the socket and says what to do** (issue #31; as changed by infosec's review the same day). When one socket
   refuses the command, the row is told the name the socket was made with, and the program holding it with its process id, whichever mount
   namespace it is in (which one still decides whether the socket refuses; the name decides nothing).
   - *What is seen.* The row draws a command's last two lines, each cut at its end, so those two are who is in the way and what to do, and fit
     the minimum window. Opened, the row shows every line, the socket's name among them. A refused command's row opens only when it has more
     than two lines to show; the opened row shows them in place of the kept output, which is what the agent was told.
   - *What to do*, as is true of the case: close the process; for a .NET build server (by its command line, of which nothing is kept), once it is
     idle; for part of a .NET test run, let it end or close it; with no holder seen, that; delete a socket file in the project whose name Saffron cannot use.
     More sockets than can be covered are counted, with one of them. No line says to run `dotnet build-server shutdown`: `dotnet` takes its
     SDK from a `global.json` in or above the folder, whose `sdk.paths` can name a folder in the project, so an agent could have its own code
     run as the user.
   - *What must not be closed.* A holder in the user's own login session (the session bus, the compositor, Xwayland) is said to be that, and
     the row says to log out and in. It is known by its control group (`user@<uid>.service`, its `init.scope` or `session.slice`), which
     systemd sets and no command can change, and only in Saffron's own mount namespace; never by its name. A desktop not started by systemd
     keeps its session in the login's own scope with the user's programs, so it is not known, and the row is the plain one. A holder in another
     mount namespace can be waited for. One that has Saffron among its parents is said to be another command that Saffron runs. When
     several hold the socket, the one that must not be closed is the one named.
   - *When.* Who holds it is looked up once, after the last listing has failed, as every process is read for it; a stop ends the look.
   - *Names are somebody else's words.* A program chooses its own name and its socket's, and a name can hold a sentence, so where it stands protects nothing by
     itself. Each is quoted, with every quote mark and hidden character in it, a line break too, drawn as U+FFFD, and is said to be what the program or its
     maker gave; the user is pointed to the process id, which is the kernel's. A holder in another mount namespace is said to be in a
     sandbox or container, and what its command line says it is counts for nothing. A program's name is cut to 15 characters, the most the
     kernel keeps. The `.git` at fault (ADR 0081, point 6) is quoted too.
   - *A file to delete* is given by its path in the project, or whole when it lies outside, and is never cut in the middle, which could read
     as another file's: past 1,024 characters it is cut at the end and said to be.

   The agent is told the reason alone. When the host is at fault and not a socket (a list, a folder or the
   processes could not be read, or the kernel does not say which mount a file is on), the row says what the agent is told.
8. **A socket file nothing listens on is still covered, and counted** (issue #31 asked whether it need be). Outside the working folder and
   its work tree a left-over file already costs nothing: the kernel's list has no socket for it, so it is neither covered nor counted, and the
   2,400 in `/tmp` could not refuse a command. In the folders that are walked each is one cover of 1,024. Leaving those out would loosen
   the guard in cases that were built and run (kernel 7.0):
   - *a container's socket in the project*: a listener in another network namespace is in no list Saffron can read, so its file looks left
     over, and it accepts a connection;
   - *a server that starts again*: its left-over file has no listener at the look; the program removes it and binds the same name before
     bwrap mounts. The cover is laid by name, so it holds; without it the command connected;
   - *not listening is not out of reach*: a datagram socket never listens and is connected to; a stream or seqpacket socket that is
     bound may listen a moment later;
   - from the kernel's source, not run: `bind` makes the file before the socket is in the list under its name.
   So nothing was built. The row says how many there are and that the ones no program uses can be deleted.
9. **Each refusal is counted in the user's own log**: one line with the reason's code and how many sockets were listed, listening and placed
   to cover. Never a path or a program. No telemetry.

The mounts, the seccomp rules, the registry list and the time limits are unchanged, and there is still no host port.

## Alternatives

- **Leave out a socket that has gone, without looking again.** It may have been renamed to another shown name.
- **Look again only just before bwrap starts.** Narrower, never closed: bwrap mounts later still.
- **A longer limit.** No limit was involved.

## Consequences

- A new socket that got a closed one's file number under another name no longer refuses a command by that accident. One made after the
  first two dumps is R-076 (a); one in either of them is placed, or refuses, by itself. One that both missed is not known of (R-076 (e)); before,
  such a socket refused a command only when it happened to have a closed one's file number.
- A busy service at its own name, or renamed within its folder, is covered however its connections come and go, and nothing more is asked.
  One moved out of its folder refuses every command while its listener or a connection is open (R-077), as before. Once the listener
  is closed no new connection comes, and the refusals end with the last one.
- The first form of this fix (commit c306472e) listed only one of the sockets sharing a name and file. A connection that closed as it was
  looked for hid its moved listener, and a command ran with the listener in reach. Infosec found it (M-1) before it was merged.
- A cover is not proof against its program for the whole run: a host program that removes a covered socket's file and binds the name again
  while a command runs takes the cover away with it, and that command can reach the new socket (seen on kernel 7.0). It is R-076 (a), as
  before.
- A program that opens and closes sockets without end can still refuse a command, after 10 starts, and says so.
- Not changed: when a covered socket in the *working* folder closes in that moment, bwrap can make the place itself, and an empty file
  is left there. It is not removed (issue #66). bwrap marks it in no way: mode 0444, but any program can make such a file. Its device and
  inode, read after the start, say which file is there, not who made it: the program whose socket closed may have put an empty file of
  its own there in the same moment. And a file is removed by its name, never by its inode, so one written there between the look and the
  removal would be lost.
- A self-test stopped while its own socket is open leaves the socket's file in the self-tests' folder, and nothing clears it. Each is
  covered in later self-tests, so more than 1,024 covers in all would refuse every self-test, and so every command
  (`host_socket_unsafe`, R-077), until the files are removed. Each takes a stop in the moment between the bind and the removal.
- Runs of `Saffron.Sandbox.Tests` on one computer wait for each other on a file lock, as some of its tests leave a socket that refuses
  every command while it is open. Two runs at once are still proven by its two-process test, and by load runs with the lock off.
- Not proven: the self-test's timeout has not been seen on a real machine; it is tested with a script that never ends.
