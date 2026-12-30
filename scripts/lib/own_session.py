#!/usr/bin/env python3
"""Runs a command, and ends only when nothing the command started is left. Used through own-session.sh, not directly.

    own_session.py <owner pid> <caller pid or 0> <file or "-"> <command...>

A private bus starts programs that outlive it (portals, KDE's helpers). This process is their subreaper: whatever loses
its parent becomes this process's child, also a program that left the session. It stops only its own children, which
nobody else can wait for, so a process id can't have passed to another program: the desktop's own programs of the same
name can't be reached. It ends once the kernel says that it has no children.

It stops everything when the command ends, when it is told to (SIGTERM, SIGINT, SIGHUP), and when the owner, the script
that asked for the run, is gone, however it went (SIGKILL too). With a caller, the process that started that script, it
does so when the caller is gone as well, unless the script was detached from it (watched_caller), and says so. It has a
session of its own, so what stops the owner's process group doesn't stop it. SIGKILL of this process itself is not
covered: what it kept then goes on.

What Saffron leaks would be stopped here before a check could look for it. So with a file, everything of the run that was
left when the command had ended is listed there, whatever its session, with what those programs started while they were
being stopped. The file is written once nothing is left, and not at all for a run that was stopped.

Its exit status is the command's, 128 and the signal's number for one a signal ended, and never 0 for a run that was
stopped.
"""
import collections
import ctypes
import os
import select
import signal
import sys
import time

PR_SET_CHILD_SUBREAPER = 36
GRACE_SECONDS = 5  # for a program that takes no notice of SIGTERM; then SIGKILL
STOPS = (signal.SIGTERM, signal.SIGINT, signal.SIGHUP)
STOPPED = 128 + signal.SIGTERM  # the status of a run that was stopped, whatever its command says

LEFT_FIRST = "left when the command ended"  # own-session.sh reads a list only between these two lines
LEFT_LAST = "end"

Stat = collections.namedtuple("Stat", "state parent group session")


def stat_of(pid):
    """What the kernel says of a process, or None once it is gone."""
    try:
        with open(f"/proc/{pid}/stat", "rb") as stat:
            # The name in brackets may hold anything, brackets too: the rest follows the last one.
            state, parent, group, session = stat.read().rpartition(b")")[2].split()[:4]
    except OSError:
        return None
    return Stat(state.decode(), int(parent), int(group), int(session))


def by_parent():
    found = collections.defaultdict(list)
    for name in os.listdir("/proc"):
        stat = stat_of(name) if name.isdigit() else None
        if stat is not None:
            found[stat.parent].append(int(name))
    return found


def children():
    """The processes whose parent this is, those that have ended and are not yet waited for included."""
    return by_parent()[os.getpid()]


def descendants():
    parents, found, look = by_parent(), [], [os.getpid()]
    while look:
        of = parents[look.pop()]
        found += of
        look += of
    return found


def still_running():
    """A line for each process of the run that still runs: its id, session, folder and command, with tabs between them."""
    def field(raw):
        return "".join(letter if letter.isprintable() else " " for letter in raw.decode("utf-8", "replace")).strip()

    seen = set()
    # Again until nothing new is found: a process can pass to another parent while the others are read.
    while new := set(descendants()) - seen:
        seen |= new
    lines = {}
    for pid in seen:
        stat = stat_of(pid)
        if stat is None or stat.state in "ZX":
            continue
        try:
            with open(f"/proc/{pid}/cmdline", "rb") as command:
                command = field(command.read().replace(b"\0", b" "))
        except OSError:
            continue  # gone since
        try:
            folder = field(os.readlink(os.fsencode(f"/proc/{pid}/cwd")))
        except OSError:
            folder = "?"  # a program that hides it (a keyring's)
        lines[pid] = f"{pid}\t{stat.session}\t{folder}\t{command}"
    return lines


def write_list(path, lines):
    """Only for the one who asked, as a command line can hold a path or a value. It gets its name when it is whole."""
    part = f"{path}.part"
    try:
        with open(os.open(part, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600), "w", encoding="utf-8") as file:
            file.write("\n".join([LEFT_FIRST, *(lines[pid] for pid in sorted(lines)), LEFT_LAST]) + "\n")
        os.rename(part, path)
    except OSError as error:
        print(f"own-session: no list of what was left: {error.strerror}", file=sys.stderr, flush=True)


def ignores_hangup(pid):
    try:
        with open(f"/proc/{pid}/status", encoding="ascii", errors="replace") as status:
            return any(int(line.split()[1], 16) & 1 for line in status if line.startswith("SigIgn:"))
    except OSError:
        return False


def watched_caller(owner, caller):
    """The caller, or 0 when the owner was detached from it and may outlive it.

    Detached is: a process group of its own (setsid, a job of an interactive shell, systemd-run), or nohup, which is seen
    as SIGHUP ignored here and not by the caller. Only "&" in a script is not: name one of those to outlive the caller.
    """
    stat = stat_of(owner)
    if caller == 0 or stat is None or stat.group == owner:
        return 0
    if ignores_hangup(owner) and not ignores_hangup(caller):
        return 0
    return caller


def watch(owner, caller):
    """The descriptors that poll says are ready once the owner, and once the caller, has ended. None for one that has ended
    already; without a caller, only the owner's."""
    def opened(pid):
        try:
            return os.pidfd_open(pid)
        except ProcessLookupError:
            return None

    if not caller:
        return [opened(owner)]
    descriptors = [opened(owner), opened(caller)]
    stat = stat_of(owner)
    # The owner's parent is another one by now if the caller has ended, whoever has its id.
    if stat is not None and stat.parent != caller:
        descriptors[1] = None
    return descriptors


def say_caller_gone():
    print("own-session: stopped: the process that started this run is gone; use nohup or setsid to detach", file=sys.stderr, flush=True)


def reap(statuses):
    """Takes the status of every child that has ended. False once there is no child at all."""
    while True:
        try:
            pid, status = os.waitpid(-1, os.WNOHANG)
        except ChildProcessError:
            return False
        if pid == 0:
            return True
        statuses[pid] = os.waitstatus_to_exitcode(status)


def start(command):
    """Called with the signals of STOPS blocked, so that none is lost between the two processes."""
    pid = os.fork()
    if pid:
        return pid
    try:
        os.setsid()
        for number in (*STOPS, signal.SIGQUIT, signal.SIGPIPE):
            signal.signal(number, signal.SIG_DFL)  # a shell starts a background program with some of them ignored
        signal.pthread_sigmask(signal.SIG_UNBLOCK, STOPS)
        os.execvp(command[0], command)
    except OSError as error:
        print(f"own-session: {command[0]}: {error.strerror}", file=sys.stderr, flush=True)
    os._exit(127)


def main():
    owner, caller, list_path, command = int(sys.argv[1]), int(sys.argv[2]), sys.argv[3], sys.argv[4:]
    if ctypes.CDLL(None, use_errno=True).prctl(PR_SET_CHILD_SUBREAPER, 1, 0, 0, 0) != 0:
        sys.exit("own-session: this system can't keep a run's processes together")

    asked = []
    wake_read, wake_write = os.pipe2(os.O_NONBLOCK | os.O_CLOEXEC)
    signal.set_wakeup_fd(wake_write, warn_on_full_buffer=False)
    signal.signal(signal.SIGCHLD, lambda *_: None)
    for number in STOPS:
        signal.signal(number, lambda *_: asked.append(True))
    if os.getpgrp() != os.getpid():
        os.setsid()

    poll = select.poll()
    poll.register(wake_read, select.POLLIN)
    watched = watch(owner, watched_caller(owner, caller))
    if None in watched:  # gone before anything was started
        if watched[0] is not None:
            say_caller_gone()
        return STOPPED
    for descriptor in watched:
        poll.register(descriptor, select.POLLIN)

    signal.pthread_sigmask(signal.SIG_BLOCK, STOPS)
    if asked:
        return STOPPED  # before anything was started
    main_pid = start(command)
    signal.pthread_sigmask(signal.SIG_UNBLOCK, STOPS)
    statuses = {}
    left = None  # what still ran when the command ended; none for a run that was stopped before that
    stopped = False
    told = set()
    deadline = None
    while reap(statuses):
        ended = main_pid in statuses
        if deadline is None and (asked or ended):
            stopped = not ended
            deadline = time.monotonic() + GRACE_SECONDS
        wait = None
        if deadline is not None:
            if not stopped and list_path != "-":
                if left is None:
                    first = left = still_running()
                else:
                    # Started since, by what was told to end. Its last command line counts: it may have been about to run another.
                    left = {**left, **still_running(), **first}
            seconds = deadline - time.monotonic()
            kill = seconds <= 0
            found = children()
            refused = 0
            for pid in found:
                if kill or pid not in told:
                    told.add(pid)
                    try:
                        os.kill(pid, signal.SIGKILL if kill else signal.SIGTERM)
                    except PermissionError:
                        refused += 1  # it runs as another user (a setuid program)
            if kill and refused == len(found):
                print(f"own-session: left running, as another user: {found}", file=sys.stderr, flush=True)
                break
            # A child that ends leaves its own children to this process, and its end wakes the wait below.
            wait = None if kill else max(1, int(seconds * 1000))
        for descriptor, _ in poll.poll(wait):
            if descriptor in watched:
                poll.unregister(descriptor)
                if deadline is None and descriptor != watched[0]:
                    say_caller_gone()
                asked.append(True)
            else:
                os.read(wake_read, 4096)
    if stopped:
        return STOPPED
    if list_path != "-":
        write_list(list_path, left or {})  # a list also when nothing was left: no list is not the same as none
    code = statuses.get(main_pid, 1)
    return code if code >= 0 else 128 - code


if __name__ == "__main__":
    sys.exit(main())
