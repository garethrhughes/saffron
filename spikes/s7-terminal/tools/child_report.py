"""Run as the terminal's child: says what it inherited. argv[1] = file to write JSON to."""
import fcntl, json, os, signal, struct, sys, termios
fds = {}
for f in os.listdir("/proc/self/fd"):
    try: fds[f] = os.readlink("/proc/self/fd/" + f)
    except OSError: pass
status = dict(l.split(":", 1) for l in open("/proc/self/status").read().splitlines())
try:
    t = os.open("/dev/tty", os.O_RDWR); ctty = os.ttyname(0); fg = os.tcgetpgrp(t) == os.getpgrp()
except OSError as e: ctty, fg = str(e), False
rows, cols = struct.unpack("HHHH", fcntl.ioctl(0, termios.TIOCGWINSZ, b"\0" * 8))[:2]
json.dump({"fds": fds, "env": dict(os.environ), "sid_is_pid": os.getsid(0) == os.getpid(), "controlling": ctty,
           "foreground": fg, "SigBlk": status["SigBlk"].strip(), "SigIgn": status["SigIgn"].strip(), "cwd": os.getcwd(),
           "size": [cols, rows], "argv0": open("/proc/self/cmdline").read().split("\0")[0]}, open(sys.argv[1], "w"))
if len(sys.argv) > 2:
    resized = []
    signal.signal(signal.SIGWINCH, lambda *_: (print("WINCH", *os.get_terminal_size(0), flush=True), sys.exit(7)))
    print("WAIT", flush=True)
    signal.pause()
