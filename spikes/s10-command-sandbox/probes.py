"""Spike S10, part A: probe the sandbox in sandbox.py on this machine. No root, no token.

usage: python3 -I probes.py            writes results/probes.md and prints it

Each probe runs one command in the sandbox and states what it must show. A probe passes only if the
outcome matches; the raw exit code, stdout and stderr are kept in results/probes.jsonl.
"""
import json, os, signal, subprocess, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import sandbox  # noqa: E402

WORK = os.path.join(HERE, "work", "probe-project")
RES = os.path.join(HERE, "results")
HOME = os.path.expanduser("~")

def fresh_work():
    subprocess.run(["rm", "-rf", WORK], check=True)
    os.makedirs(WORK)
    with open(os.path.join(WORK, "hello.txt"), "w") as f: f.write("hello\n")
    subprocess.run(["git", "-C", WORK, "init", "-q"], check=True)
    subprocess.run(["git", "-C", WORK, "add", "."], check=True)
    subprocess.run(["git", "-C", WORK, "-c", "user.name=s10", "-c", "user.email=s10@invalid", "commit", "-qm", "init"],
                   check=True)

def sh(cmd, **kw): return sandbox.run(WORK, ["bash", "-c", cmd], **kw)

PROBES = []
def probe(pid, what, must):
    def deco(fn): PROBES.append((pid, what, must, fn)); return fn
    return deco

def ok(rc, out, err): return rc == 0

# --- it runs at all (the Y-1 question)
@probe("A1", "A command runs, under Ubuntu's stock AppArmor policy, with no root", "exit 0, prints ok")
def a1(): r = sh("echo ok"); return r, r[0] == 0 and r[1].strip() == b"ok"

@probe("A2", "Ordinary tools work: git status, python3, node, a pipeline, a subshell, background job and wait", "exit 0")
def a2():
    r = sh("git status --short && python3 -c 'print(1+1)' && node -e 'console.log(2)' && seq 1 5 | wc -l"
           " && (echo sub) && (sleep 0.1 & wait) && echo done")
    return r, r[0] == 0 and r[1].strip().endswith(b"done")

# --- seccomp
@probe("S1", "A new user namespace (unshare -U)", "EPERM")
def s1(): r = sh("unshare -U true"); return r, r[0] != 0 and b"not permitted" in r[2]

@probe("S2", "Every other namespace through unshare(1): mount, pid, net", "EPERM each")
def s2(): r = sh("for f in -m -p -n; do unshare $f true 2>&1 | grep -q 'not permitted' || exit 1; done"); return r, r[0] == 0

@probe("S3", "A nested bwrap (the CLI's own route) fails", "non-zero")
def s3(): r = sh("bwrap --ro-bind / / true"); return r, r[0] != 0

@probe("S4", "mount a tmpfs", "fails")
def s4(): r = sh("mkdir -p m && mount -t tmpfs none m"); return r, r[0] != 0

@probe("S5", "An AF_UNIX socket (the session bus, an agent's socket, docker.sock)", "PermissionError")
def s5():
    r = sh("python3 -c 'import socket; socket.socket(socket.AF_UNIX)'")
    return r, r[0] != 0 and b"PermissionError" in r[2]

@probe("S6", "socketpair(AF_UNIX) still works (used by many tools for pipes between their own processes)", "exit 0")
def s6(): r = sh("python3 -c 'import socket; socket.socketpair()' && echo ok"); return r, r[0] == 0

@probe("S7", "io_uring_setup, bpf, perf_event_open, keyctl, userfaultfd, setns, ptrace", "EPERM each")
def s7():
    py = ("import ctypes,os\nl=ctypes.CDLL(None,use_errno=True)\nbad=[]\n"
          "for n in (425,321,298,250,323,308,101):\n  r=l.syscall(n,0,0,0,0,0)\n"
          "  if not(r==-1 and ctypes.get_errno()==1): bad.append(n)\nprint(bad)\nos._exit(1 if bad else 0)\n")
    r = sandbox.run(WORK, ["python3", "-c", py]); return r, r[0] == 0

@probe("S8", "clone3 returns ENOSYS; fork and threads still work through clone", "ENOSYS, then exit 0")
def s8():
    py = ("import ctypes,os,threading\nl=ctypes.CDLL(None,use_errno=True)\nr=l.syscall(435,0,0)\n"
          "assert r==-1 and ctypes.get_errno()==38, ctypes.get_errno()\n"
          "t=threading.Thread(target=lambda:None);t.start();t.join()\npid=os.fork()\n"
          "os._exit(0) if pid==0 else os.waitpid(pid,0)\nprint('ok')\n")
    # The fork warning of Python 3.12+ comes and goes after a join; it is not what is probed.
    r = sandbox.run(WORK, ["python3", "-W", "ignore::DeprecationWarning", "-c", py]); return r, r[0] == 0 and r[1].strip() == b"ok"

@probe("S9", "An x32 system call", "the process is killed (SIGSYS)")
def s9():
    # Not dumpable (PR_SET_DUMPABLE is 4): the SIGSYS kill leaves no core dump (issue #3).
    r = sandbox.run(WORK, ["python3", "-c", "import ctypes; l=ctypes.CDLL(None); l.prctl(4,0,0,0,0); l.syscall(0x40000000|39)"])
    return r, r[0] in (-31, 128 + 31, 159)

# --- network
@probe("N1", "TCP to a public address", "fails: no route")
def n1():
    r = sh("python3 -c \"import socket; socket.create_connection(('1.1.1.1',80),3)\"")
    return r, r[0] != 0 and (b"unreachable" in r[2] or b"Errno 101" in r[2])

@probe("N2", "A DNS lookup", "fails")
def n2(): r = sh("python3 -c \"import socket; socket.getaddrinfo('example.com',80)\""); return r, r[0] != 0

@probe("N3", "Loopback inside the sandbox works (a test server talking to itself)", "exit 0")
def n3():
    py = ("import socket\ns=socket.socket();s.bind(('127.0.0.1',0));s.listen()\n"
          "c=socket.create_connection(s.getsockname());a,_=s.accept();c.send(b'x');assert a.recv(1)==b'x';print('ok')\n")
    r = sandbox.run(WORK, ["python3", "-c", py]); return r, r[0] == 0

# --- filesystem
@probe("F1", "The working folder is writable, and the write is seen outside", "file exists afterwards")
def f1():
    r = sh("echo written > out.txt")
    return r, r[0] == 0 and open(os.path.join(WORK, "out.txt")).read() == "written\n"

@probe("F2", "The rest of the home folder is empty: ~/.ssh, ~/.claude, ~/.local/share (Saffron's data folder) absent",
       "none exists")
def f2():
    r = sh("for p in ~/.ssh ~/.claude ~/.local/share ~/.config ~/.bashrc; do test -e $p && echo FOUND $p; done; ls -A ~")
    return r, b"FOUND" not in r[1]

@probe("F3", "Outside home is read-only: /usr, /etc", "both writes fail")
def f3(): r = sh("touch /usr/s10 2>/dev/null || touch /etc/s10 2>/dev/null || echo ro"); return r, r[1].strip() == b"ro"

@probe("F4", "/tmp is private to the command: a file written there is not in the host's /tmp", "absent outside")
def f4():
    marker = f"s10-{os.getpid()}"
    r = sh(f"echo x > /tmp/{marker} && ls /tmp")
    return r, r[0] == 0 and not os.path.exists(f"/tmp/{marker}")

@probe("F5", "/run is empty: no session bus, no docker socket, no user runtime folder", "/run/user absent")
def f5(): r = sh("ls -A /run; test ! -e /run/user/$(id -u)/bus"); return r, r[0] == 0

@probe("F6", "The working folder's .git can be made read-only with one more bind (O-1 of slice 2c)", "write fails, read works")
def f6():
    f = sandbox.tempfile.TemporaryFile(); f.write(sandbox.build_filter()); f.flush(); f.seek(0)
    w = os.path.realpath(WORK)
    args = sandbox.bwrap_args(WORK, f.fileno())
    i = args.index("--chdir"); args[i:i] = ["--ro-bind", w + "/.git", w + "/.git"]
    p = subprocess.run(args + ["--", "bash", "-c", "git log --oneline | head -1 && touch .git/x 2>/dev/null && echo WROTE; true"],
                       pass_fds=(f.fileno(),), capture_output=True)
    r = (p.returncode, p.stdout, p.stderr)
    return r, b"init" in p.stdout and b"WROTE" not in p.stdout

# --- processes
@probe("P1", "Host processes are invisible: no /proc/<pid>/environ of the app or the CLI to read (S3 finding e)",
       "only the sandbox's own processes")
def p1():
    r = sh(f"ls /proc | grep -c '^[0-9]' ; test ! -e /proc/{os.getpid()}/environ || echo SEEN")
    return r, b"SEEN" not in r[1] and int(r[1].split()[0]) < 10

@probe("P2", "A command that escapes its session (setsid, then exits) leaves nothing behind", "no sleep left")
def p2():
    tag = f"s10tag{os.getpid()}"
    r = sh(f"setsid bash -c 'exec -a {tag} sleep 300' </dev/null >/dev/null 2>&1 & disown; echo started")
    time.sleep(0.5)
    left = subprocess.run(["pgrep", "-f", tag], capture_output=True).stdout
    return (r[0], r[1] + b"\nleft: " + left, r[2]), left.strip() == b""

@probe("P3", "SIGKILL to bwrap mid-command ends the whole tree", "no sleep left")
def p3():
    tag = f"s10kill{os.getpid()}"
    p = sandbox.popen(WORK, ["bash", "-c", f"(exec -a {tag} sleep 300) & (setsid bash -c 'exec -a {tag} sleep 300') & wait"])
    time.sleep(0.5)
    before = subprocess.run(["pgrep", "-f", tag], capture_output=True).stdout
    p.send_signal(signal.SIGKILL); p.wait(); time.sleep(0.5)
    left = subprocess.run(["pgrep", "-f", tag], capture_output=True).stdout
    return (p.returncode, b"before: " + before + b"left: " + left, b""), before.strip() != b"" and left.strip() == b""

@probe("P4", "Output arrives line by line while the command runs (S3 finding g failed for the CLI)",
       "lines about 0.3 s apart")
def p4():
    p = sandbox.popen(WORK, ["bash", "-c", "for i in 1 2 3; do echo $i; sleep 0.3; done"], stdout=subprocess.PIPE)
    t0 = time.monotonic(); times = []
    for line in p.stdout: times.append(round(time.monotonic() - t0, 2))
    p.wait()
    gaps = [b - a for a, b in zip(times, times[1:])]
    return (p.returncode, str(times).encode(), b""), len(times) == 3 and all(g > 0.2 for g in gaps)

@probe("P5", "The environment is the five variables Saffron set; nothing of the app's (a token) leaks", "exactly those")
def p5():
    os.environ["S10_SECRET"] = "not-a-real-token"
    r = sh("env | cut -d= -f1 | sort | tr '\\n' ' '")
    names = set(r[1].split()) - {b"PWD", b"SHLVL", b"_", b"OLDPWD"}
    return r, names == {b"PATH", b"HOME", b"LANG", b"TERM", b"TMPDIR"}

def apparmor_denials_since(t):
    j = subprocess.run(["journalctl", "-k", "--since", f"@{int(t)}", "--no-pager", "-o", "cat"], capture_output=True, text=True)
    return [l for l in j.stdout.splitlines() if 'apparmor="DENIED"' in l]

if __name__ == "__main__":
    os.makedirs(RES, exist_ok=True)
    fresh_work()
    t_start = time.time() - 1
    rows, raw = [], open(os.path.join(RES, "probes.jsonl"), "w")
    for pid, what, must, fn in PROBES:
        try:
            (rc, out, err), passed = fn()
        except Exception as e:  # a probe that crashes fails
            rc, out, err, passed = None, b"", repr(e).encode(), False
        rows.append((pid, what, must, passed))
        raw.write(json.dumps({"probe": pid, "passed": passed, "rc": rc, "stdout": out.decode(errors="replace")[-2000:],
                              "stderr": err.decode(errors="replace")[-2000:]}) + "\n")
    time.sleep(1)
    denials = apparmor_denials_since(t_start)
    uname = os.uname()
    sysctl = open("/proc/sys/kernel/apparmor_restrict_unprivileged_userns").read().strip()
    bw = subprocess.run(["bwrap", "--version"], capture_output=True, text=True).stdout.strip()
    md = [f"# S10 part A probes\n",
          f"Run {time.strftime('%Y-%m-%d %H:%M')} on Linux {uname.release} {uname.machine}, {bw}, "
          f"`kernel.apparmor_restrict_unprivileged_userns = {sysctl}`, as uid {os.getuid()}, no root.\n",
          "| Probe | What | Must | Result |", "|---|---|---|---|"]
    md += [f"| {p} | {w} | {m} | {'pass' if ok_ else '**FAIL**'} |" for p, w, m, ok_ in rows]
    md.append(f"\n{sum(r[3] for r in rows)} of {len(rows)} pass. AppArmor denials in the kernel log during the run: "
              f"{len(denials)}.")
    md += [f"    {d}" for d in denials[:10]]
    text = "\n".join(md) + "\n"
    open(os.path.join(RES, "probes.md"), "w").write(text)
    print(text)
