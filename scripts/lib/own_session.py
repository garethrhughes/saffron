#!/usr/bin/env python3
"""Runs a command, and ends only when nothing the command started is left. Used through own-session.sh, not directly.

    own_session.py <owner pid> <command...>

A private bus starts programs that outlive it (portals, KDE's helpers). This process is their subreaper: whatever loses
its parent becomes this process's child, also a program that left the session. It stops only its own children, which
nobody else can wait for, so a process id can't have passed to another program: the desktop's own programs of the same
name can't be reached. It ends once the kernel says that it has no children.

It stops everything when the command ends, when it is told to (SIGTERM, SIGINT, SIGHUP), and when the owner, the script
that asked for the run, is gone, however it went (SIGKILL too). It has a session of its own, so what stops the owner's
process group doesn't stop it. Its exit status is the command's, 128 and the signal's number for one a signal ended.
"""
import ctypes
import os
import select
import signal
import sys
import time

PR_SET_CHILD_SUBREAPER = 36
GRACE_SECONDS = 5  # for a program that takes no notice of SIGTERM; then SIGKILL
STOPS = (signal.SIGTERM, signal.SIGINT, signal.SIGHUP)


def children():
    """The processes whose parent this is, those that have ended and are not yet waited for included."""
    me = os.getpid()
    found = []
    for name in os.listdir("/proc"):
        if not name.isdigit():
            continue
        try:
            with open(f"/proc/{name}/stat", "rb") as stat:
                # The name in brackets may hold anything, brackets too: the state and the parent follow the last one.
                parent = int(stat.read().rpartition(b")")[2].split()[1])
        except OSError:
            continue
        if parent == me:
            found.append(int(name))
    return found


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
    pid = os.fork()
    if pid:
        return pid
    try:
        os.setsid()
        for number in (*STOPS, signal.SIGQUIT, signal.SIGPIPE):
            signal.signal(number, signal.SIG_DFL)  # a shell starts a background program with some of them ignored
        os.execvp(command[0], command)
    except OSError as error:
        print(f"own-session: {command[0]}: {error.strerror}", file=sys.stderr, flush=True)
    os._exit(127)


def main():
    owner_pid, command = int(sys.argv[1]), sys.argv[2:]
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
    try:
        owner = os.pidfd_open(owner_pid)
    except ProcessLookupError:
        return 1  # gone before anything was started
    poll.register(owner, select.POLLIN)

    main_pid = start(command)
    statuses = {}
    told = set()
    deadline = None
    while reap(statuses):
        if deadline is None and (asked or main_pid in statuses):
            deadline = time.monotonic() + GRACE_SECONDS
        wait = None
        if deadline is not None:
            left = deadline - time.monotonic()
            kill = left <= 0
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
            wait = None if kill else max(1, int(left * 1000))
        for descriptor, _ in poll.poll(wait):
            if descriptor == owner:
                poll.unregister(owner)
                asked.append(True)
            else:
                os.read(wake_read, 4096)
    code = statuses.get(main_pid, 1)
    return code if code >= 0 else 128 - code


if __name__ == "__main__":
    sys.exit(main())
