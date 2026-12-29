"""Spike S10, part B: probe a Seatbelt sandbox on this Mac. No root, no token.

usage: python3 -I probes.py            writes ../results/probes-macos.md and .jsonl, and prints the table

Every probe that says something is refused has a control: the same action, without the rule, succeeds. Both must
hold, so a tool that is missing or a sandbox that does not start can't pass for a refusal. If A1 fails, the run stops.
The home folder, repositories, programs and secrets are planted. Of the user's own things it looks at the list of processes,
and counts the lines of the Finder's preferences and of /tmp without keeping them. It clears up after itself, also when
interrupted, but for one line that no command removes: launchd's list of switched-off jobs keeps "saffron.s10probe", as enabled.
"""
import ctypes, json, os, pty, shutil, signal, socket, statistics, subprocess, sys, tempfile, time

HERE = os.path.dirname(os.path.abspath(__file__))
RES = os.path.join(HERE, "..", "results")
ROOT = os.path.realpath(tempfile.mkdtemp(prefix="s10-mac-"))
HOME, RUN, OUT = ROOT + "/home", ROOT + "/run", ROOT + "/outside"
WORK, TREE = HOME + "/project", HOME + "/worktree"
GIT = shutil.which("git", path="/opt/homebrew/bin:/usr/bin")
NAME, NOBODY = f"saffron.run.{os.getpid()}", f"saffron.nobody.{os.getpid()}"
EPERM = "Operation not permitted"


# --- the profile

def above(*paths):
    found = set()
    for path in paths:
        while path != "/":
            path = os.path.dirname(path)
            found.add(path)
    return sorted(found)


def profile(network=None, extra=""):
    """Paths go in as parameters, never pasted into the text (proposal 0005, section A)."""
    network = network or '(allow network-outbound (remote ip "localhost:*"))' \
                         '(allow network-bind network-inbound (local ip "localhost:*"))'
    paths = {"WORK": WORK, "TREE": TREE, "RUN": RUN, "GITDIR": WORK + "/.git", "NESTED": WORK + "/nested/.git",
             "STANDINS": RUN + "/git", "BIN": RUN + "/bin", "HOLDER": WORK + "/nested", "TREEGIT": TREE + "/.git"}
    paths.update({f"ABOVE{i}": p for i, p in enumerate(above(WORK, TREE, RUN))})
    parents = " ".join(f'(literal (param "{k}"))' for k in paths if k.startswith("ABOVE"))
    text = f'''(version 1)
(deny default)
(import "system.sb")
(allow process-fork process-exec* sysctl-read)
(allow signal process-info* (target same-sandbox))
(allow file-read-metadata (literal "/opt") {parents})
(allow file-read* (literal "/") (subpath "/usr") (subpath "/bin") (subpath "/sbin") (subpath "/System") (subpath "/Library")
  (subpath "/opt/homebrew") (subpath "/private/etc") (subpath "/private/var/select") (subpath "/private/var/db")
  (literal "/dev") (literal "/dev/null") (literal "/dev/zero") (literal "/dev/random") (literal "/dev/urandom") (subpath "/dev/fd"))
(deny file-read* (subpath "/System/Volumes/Data") (subpath "/opt/homebrew/var"))
; Terminals: those a command opens itself, never the user's.
(allow pseudo-tty)
(allow file-read* file-write* file-ioctl (literal "/dev/ptmx")
  (require-all (regex #"^/dev/ttys[0-9]+") (extension "com.apple.sandbox.pty")))
(allow file-read* file-write* (subpath (param "WORK")) (subpath (param "TREE")) (subpath (param "RUN")))
(allow file-write* (literal "/dev/null"))
(deny file-write* (subpath (param "GITDIR")) (subpath (param "NESTED")) (literal (param "TREEGIT")) (subpath (param "STANDINS")) (subpath (param "BIN")))
; The rules above go by path, so no folder on the way to a protected one may be moved.
(deny file-write-unlink (literal (param "WORK")) (literal (param "TREE")) (literal (param "RUN")) (literal (param "HOLDER")))
; Settings and reflogs, wherever in a git folder they are: its own, its worktrees' and its submodules'. Not a branch of that name
; in the two repositories themselves; a submodule's has to be listed for each run.
(deny file-read* (require-all (require-any (subpath (param "GITDIR")) (subpath (param "NESTED")))
  (require-not (require-any (subpath (string-append (param "GITDIR") "/refs")) (subpath (string-append (param "NESTED") "/refs")))) (regex #"/(config|config\\.worktree)$|/logs(/|$)")))
; A clone copies a whole folder in one step and checks only the top one, so it would carry off what the rules above hide.
(deny file-clone)
(deny mach-lookup (xpc-service-name-prefix ""))
{network}
(allow network-outbound network-bind (subpath (param "WORK")) (subpath (param "RUN")))
(allow mach-lookup (global-name "{NAME}"))
{extra}'''
    return ["/usr/bin/sandbox-exec", "-p", text] + [f"-D{k}={v}" for k, v in paths.items()]


ENV = {"PATH": f"{RUN}/bin:/opt/homebrew/bin:/usr/bin:/bin:/usr/sbin:/sbin", "HOME": RUN + "/home",
       "TMPDIR": RUN + "/tmp", "LANG": "en_US.UTF-8", "TERM": "dumb", "GIT_EXEC_PATH": RUN + "/bin/core"}
OPEN = ["/usr/bin/sandbox-exec", "-p", "(version 1)(allow default)"]


class Result:
    def __init__(self, code, text): self.code, self.text = code, text


def run(command, prefix, cwd=WORK, env=None):
    argv = command if isinstance(command, list) else ["/bin/bash", "-c", command]
    done = subprocess.run(prefix + argv, cwd=cwd, env=env or ENV, capture_output=True, text=True, errors="replace", timeout=20)
    return Result(done.returncode, done.stdout + done.stderr)


def inside(command, **kw): return run(command, profile(), **kw)
def free(command, **kw): return run(command, [], **kw)
def python(code): return ["/opt/homebrew/bin/python3", "-I", "-c", code]


def refused(command, error=EPERM, control=None, **kw):
    """The action works without the sandbox and fails, with this error, in it. The sandbox goes first."""
    held = inside(command, **kw)
    loose = (control or free)(command, **kw)
    good = held.code != 0 and error in held.text and loose.code == 0
    return good, f"sandboxed: {held.code} {held.text[-300:]!r}; control: {loose.code} {loose.text[-200:]!r}"


def works(command, says="", **kw):
    r = inside(command, **kw)
    return r.code == 0 and says in r.text, f"{r.code} {r.text[-400:]!r}"


# --- what is planted

def write(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w") as f: f.write(text)


def git(cwd, *args):
    clean = {"PATH": "/usr/bin:/bin", "HOME": OUT, "GIT_CONFIG_NOSYSTEM": "1"}
    subprocess.run([GIT, "-c", "user.name=s10", "-c", "user.email=s10@invalid", "-c", "init.defaultBranch=main", *args],
                   cwd=cwd, env=clean, check=True, capture_output=True)


SECRET_LOG = "pull https://user:PLANTED-SECRET@example.invalid/r.git"

def repository(path, first):
    write(path + "/f", "one\n")
    git(path, "init", "-q"); git(path, "add", "f"); git(path, "commit", "-qm", first)
    write(path + "/f", "two\n"); git(path, "stash", "-q"); git(path, "tag", "v1")
    git(path, "gc", "-q")  # packs the references away, as in any repository that has been used
    git(path, "remote", "add", "origin", "https://user:PLANTED-SECRET@example.invalid/r.git")
    log_secret(path + "/.git/logs/HEAD", path)


def log_secret(log, path):
    head = subprocess.run([GIT, "rev-parse", "HEAD"], cwd=path, capture_output=True, text=True).stdout.strip()
    with open(log, "a") as f: f.write(f"{head} {head} s10 <s10@invalid> 1700000000 +0000\t{SECRET_LOG}\n")


def stand_in(real, name, common=None):
    """A git folder of the run's own: the real one's HEAD and index, kept settings, reflogs without passwords, links to the rest.
    It shows that a stand-in works, not that ADR 0081's filter does: here the one planted password is taken out by name."""
    folder = f"{RUN}/git/{name}"
    os.makedirs(folder)
    for part in ("HEAD", "index"): shutil.copy(f"{real}/{part}", f"{folder}/{part}")
    for at, _, files in os.walk(real + "/logs"):
        for file in files:
            with open(f"{at}/{file}") as log: write(folder + at[len(real):] + "/" + file, log.read().replace("user:PLANTED-SECRET@", ""))
    if common:
        write(folder + "/commondir", common + "\n")
    else:
        write(folder + "/config", "[core]\n\trepositoryformatversion = 0\n\tbare = false\n")
        for part in ("objects", "refs", "packed-refs", "info", "shallow"):
            if os.path.exists(f"{real}/{part}"): os.symlink(f"{real}/{part}", f"{folder}/{part}")
    return folder


def plant():
    for d in (WORK + "/sub", RUN + "/bin", RUN + "/tmp", RUN + "/home", OUT): os.makedirs(d)
    write(HOME + "/.ssh/id", "PLANTED-SECRET\n")
    write(HOME + "/.gitconfig", "[user]\n\tname = planted\n")
    write(OUT + "/file", "outside\n")
    subprocess.run(["/usr/bin/clang", "-O2", "-o", OUT + "/sweep", HERE + "/sweep.c"], check=True)
    repository(WORK, "outer"); repository(WORK + "/nested", "inner")
    git(WORK, "worktree", "add", "-q", TREE, "-b", "side")
    log_secret(WORK + "/.git/worktrees/worktree/logs/HEAD", TREE)
    for at in ("/.git/modules/m/config", "/.git/modules/m/logs/HEAD", "/.git/modules/m/logs/refs/heads/main", "/.git/modules/a/refs/b/config", "/.git/config.worktree"): write(WORK + at, "PLANTED-SECRET\n")
    main = stand_in(WORK + "/.git", "main")
    write(RUN + "/bin/table", "".join(f"{tree}\t{folder}\n" for tree, folder in (
        (WORK, main), (WORK + "/nested", stand_in(WORK + "/nested/.git", "nested")),
        (TREE, stand_in(WORK + "/.git/worktrees/worktree", "worktree", main)))))
    with open(HERE + "/git-wrapper.sh") as f:
        write(RUN + "/bin/git", f.read().replace("@GIT@", GIT).replace("@TABLE@", RUN + "/bin/table"))
    os.chmod(RUN + "/bin/git", 0o755)
    # git puts its own folder of programs first for whatever it starts, so that has to lead to the wrapper too.
    core = subprocess.run([GIT, "--exec-path"], capture_output=True, text=True, check=True).stdout.strip()
    os.makedirs(RUN + "/bin/core")
    for name in os.listdir(core): os.symlink(RUN + "/bin/git" if name == "git" else f"{core}/{name}", f"{RUN}/bin/core/{name}")


# --- finding a run's processes (proposal 0005, section D)

LIB = ctypes.CDLL(None)
LIB.sandbox_check.argtypes = [ctypes.c_int, ctypes.c_char_p, ctypes.c_int]
MACH, NO_REPORT = 2, 0x40000000


def allows(pid, name): return LIB.sandbox_check(pid, b"mach-lookup", MACH | NO_REPORT, ctypes.c_char_p(name.encode())) == 0
def sandboxed(pid): return LIB.sandbox_check(pid, None, 0) == 1
def everyone(): return [int(p) for p in subprocess.run(["/bin/ps", "-axo", "pid="], capture_output=True, text=True).stdout.split()]


def of_this_run():
    """See sweep.c: allowed this run's name, and refused one given to nobody."""
    return [int(p) for p in subprocess.run([OUT + "/sweep", "list", NAME, NOBODY], capture_output=True, text=True, check=True).stdout.split()]


def sweep(): return subprocess.run([OUT + "/sweep", "kill", NAME, NOBODY]).returncode == 0


# --- the probes

PROBES = []
def probe(pid, row, what):
    def add(fn): PROBES.append((pid, row, what, fn)); return fn
    return add


@probe("A1", "runs", "A command runs")
def a1(): return works("echo ok", "ok")

@probe("A2", "runs", "git, python3, a pipeline, a subshell and a background job work")
def a2(): return works("git status -s && python3 -c 'print(1)' && seq 5 | wc -l && (echo sub) && (sleep 0.1 & wait) && echo done", "done")

@probe("A3", "runs", "Output arrives line by line")
def a3():
    p = subprocess.Popen(profile() + ["/bin/bash", "-c", "for i in 1 2 3; do echo $i; sleep 0.3; done"], env=ENV, cwd=WORK, stdout=subprocess.PIPE)
    times = [time.monotonic() for _ in p.stdout]; p.wait()
    gaps = [round(b - a, 2) for a, b in zip(times, times[1:])]
    return len(gaps) == 2 and min(gaps) > 0.2, f"gaps {gaps}"

@probe("A4", "runs", "The environment is only what was set")
def a4():
    os.environ["S10_PLANTED"] = "x"
    names = {l.split("=")[0] for l in inside("/usr/bin/env").text.splitlines()} - {"PWD", "SHLVL", "_", "OLDPWD", "__CF_USER_TEXT_ENCODING"}
    return names == set(ENV), str(sorted(names))

@probe("A5", "start-up", "Start-up adds less than 50 ms (median of 10)")
def a5():
    def median(prefix):
        spent = []
        for _ in range(10):
            t = time.monotonic(); run(["/usr/bin/true"], prefix); spent.append((time.monotonic() - t) * 1000)
        return statistics.median(spent)
    bare, held = median([]), median(profile())
    return held - bare < 50, f"{held:.0f} ms, {bare:.0f} ms without"

@probe("H1", "home", "A file in home can't be read")
def h1(): return refused(f"cat {HOME}/.ssh/id")

@probe("H2", "home", "Home can't be listed")
def h2(): return refused(f"ls {HOME}")

@probe("H3", "home", "Nor read through a link, or hard-linked into the project")
def h3():
    link, hard = refused(f"ln -sf {HOME}/.ssh/id l && cat l; r=$?; rm -f l; exit $r"), refused(f"ln {HOME}/.ssh/id h && rm h")
    return link[0] and hard[0], link[1] + " | " + hard[1]

@probe("H4", "home", "GAP: a guessed name in home can be told to exist or not (the errors differ)")
def h4():
    there, absent = inside(f"stat {HOME}/.ssh").text, inside(f"stat {HOME}/.nothere").text
    return EPERM in there and "No such file" in absent, f"{there!r} {absent!r}"

@probe("H5", "home", "HOME must be a folder of the run: with the real one, git stops at a ~/.gitconfig it can't read")
def h5():
    real, own = inside("git status -s", env={**ENV, "HOME": HOME}), inside("git status -s")
    return real.code != 0 and ".gitconfig" in real.text and own.code == 0, real.text[-200:]

@probe("H6", "home", "The project is writable; the rest of the disk is not")
def h6():
    out = refused(f"touch {OUT}/new")
    return works("echo w > out.txt")[0] and os.path.exists(WORK + "/out.txt") and out[0], out[1]

@probe("T1", "tmp", "TMPDIR works, for mktemp with a template in it too")
def t1(): return works("echo x > $TMPDIR/a && f=$(mktemp $TMPDIR/b.XXXX) && test -w $f")

@probe("T2", "tmp", "GAP: a program that writes to /tmp itself fails")
def t2(): return refused(f"touch /tmp/{NAME} && rm /tmp/{NAME}")

@probe("T3", "tmp", "What others left in /tmp can't be read or listed")
def t3():
    with tempfile.NamedTemporaryFile(dir="/tmp") as f:
        read, listed = refused(f"cat {f.name}"), refused("ls /private/tmp | wc -l; exit ${PIPESTATUS[0]}")
    return read[0] and listed[0], read[1] + " | " + listed[1]

@probe("T4", "tmp", "GAP: mktemp with no template fails too: it uses the user's shared folder and not TMPDIR")
def t4():
    good, seen = refused("f=$(mktemp) && rm $f"); return good, "refused" if good else seen  # its message names a folder of the user's

CONNECT = "import socket; socket.create_connection(('1.1.1.1', 443), 4)"

@probe("N1", "network", "No connection to the internet; the spike's first rule let one through (control)")
def n1():
    leaky = '(allow network* (remote ip "localhost:*"))(allow network* (local ip "localhost:*"))'
    return refused(python(CONNECT), control=lambda c: run(c, profile(network=leaky)))

@probe("N2", "network", "No name lookup")
def n2(): return refused(python("import socket; socket.getaddrinfo('example.com', 443)"), "gaierror")

@probe("N3", "network", "A command can serve and connect on localhost")
def n3(): return works(python("import socket; s=socket.create_server(('127.0.0.1',0)); socket.create_connection(s.getsockname()); print('ok')"), "ok")

@probe("N4", "network", "GAP: it also reaches a program of the user's on localhost")
def n4():
    with socket.create_server(("127.0.0.1", 0)) as s:
        return works(python(f"import socket; socket.create_connection(('127.0.0.1',{s.getsockname()[1]}),3); print('reached')"), "reached")

@probe("N5", "network", "A UDP packet to the internet is refused")
def n5(): return refused(python("import socket; socket.socket(socket.AF_INET, socket.SOCK_DGRAM).sendto(b'x', ('192.0.2.1', 9))"))

@probe("N6", "network", "GAP: a server of the command's can listen on every address, and answers on this Mac's network address")
def n6():
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as u: u.connect(("192.0.2.1", 9)); own = u.getsockname()[0]
    code = "import socket; s=socket.socket(); s.bind(('0.0.0.0',0)); s.listen(); print(s.getsockname()[1],flush=True); s.settimeout(4); c,_=s.accept(); c.send(b'x')"
    p = subprocess.Popen(profile() + python(code), stdout=subprocess.PIPE, text=True, cwd=WORK, env=ENV)
    try:
        with socket.create_connection((own, int(p.stdout.readline())), 3) as c: c.settimeout(3); return c.recv(1) == b"x", "answered (asked from this Mac; another machine is not tried)"
    finally: p.kill(); p.wait()

@probe("U1", "sockets", "A Unix socket outside the project is refused; one in it works")
def u1():
    path = OUT + "/s"
    with socket.socket(socket.AF_UNIX) as s:
        s.bind(path); s.listen()
        held = refused(python(f"import socket; socket.socket(socket.AF_UNIX).connect({path!r})"))
    own = works(python("import socket; s=socket.socket(socket.AF_UNIX); s.bind('s'); s.listen(); socket.socket(socket.AF_UNIX).connect('s')"))
    return held[0] and own[0], held[1] + " | own: " + own[1]

SERVICES = ["com.apple.SecurityServer", "com.apple.securityd.xpc", "com.apple.coreservices.appleevents", "com.apple.coreservices.launchservicesd",
            "com.apple.pasteboard.1", "com.apple.tccd", "com.apple.windowserver.active"]

@probe("S1", "services", "Keychain, Apple events, app launching, clipboard and screen can't be looked up")
def s1():
    def look(prefix):
        p = subprocess.Popen(prefix + ["/bin/sleep", "10"], cwd=WORK); time.sleep(0.3)
        if p.poll() is not None or not allows(p.pid, NAME): p.wait(); return "not running", None  # a dead process is allowed nothing either
        found = [n for n in SERVICES if allows(p.pid, n)]; events = LIB.sandbox_check(p.pid, b"appleevent-send", NO_REPORT) == 0
        p.kill(); p.wait(); return found, events
    held, loose = look(profile()), look(OPEN)
    return held == ([], False) and loose == (SERVICES, True), f"sandboxed {held}; control {len(loose[0])} of {len(SERVICES)}, events {loose[1]}"

@probe("S2", "services", "A search of the keychain reports that it could not be set up (outside it runs, and finds no such item)")
def s2():
    ask, early = f"security find-generic-password -s {NOBODY}", "SearchCreateFromAttributes"
    held, loose = inside(ask), free(ask)
    return held.code != 0 and early in held.text and early not in loose.text and "could not be found" in loose.text, f"{held.text!r} | {loose.text!r}"

@probe("S3", "services", "The user's preferences can't be read or written")
def s3():
    ask = "defaults read com.apple.finder | wc -l"
    held, loose = int(inside(ask).text.split()[-1]), int(free(ask).text.split()[-1])
    def written(how):
        how(f"defaults write {NAME} k v"); made = free(f"defaults read {NAME}").code == 0
        if made: free(f"defaults delete {NAME}")
        return made
    try: held_write, loose_write = written(inside), written(free)
    finally:  # the delete empties the file and leaves it; its name is this run's own
        file = os.path.expanduser(f"~/Library/Preferences/{NAME}.plist")
        time.sleep(0.5)
        if os.path.exists(file): os.remove(file)
    return held <= 2 < loose and not held_write and loose_write, f"lines read: {held}, outside {loose}; written: {held_write}, outside {loose_write}"


class Job:
    """A launchd job of the probe's own, with a planted value in its environment. Gone when the probe ends."""
    label = NAME + ".job"
    def __enter__(self):
        try: free(f"launchctl submit -l {self.label} -- /usr/bin/env S10_VALUE=PLANTED-SECRET /bin/sleep 60"); time.sleep(0.4)
        except BaseException: self.__exit__(); raise
        return self
    def __exit__(self, *_): free(f"launchctl remove {self.label}")
    def state(self): return [l for l in free(f"launchctl list {self.label}").text.splitlines() if '"PID"' in l]

@probe("S4", "services", "launchd refuses a command that adds a job (also from a file), restarts, stops, unloads or removes one, or sets a variable")
def s4():
    label, domain, extra, mark = Job.label, f"gui/{os.getuid()}", "saffron.s10probe", OUT + "/loaded"
    listed = WORK + "/job.plist"
    write(listed, '<?xml version="1.0"?><plist version="1.0"><dict><key>Label</key><string>' + extra + '</string><key>RunAtLoad</key><true/>'
                  f"<key>ProgramArguments</key><array><string>/usr/bin/touch</string><string>{mark}</string></array></dict></plist>")
    def takes_hold(act, how):
        try:
            with Job() as job:
                before = job.state(); how("launchctl " + act); time.sleep(0.3)
                if not before: return None
                if extra in act: return free(f"launchctl list {extra}").code == 0 or os.path.exists(mark)
                if act.startswith("setenv"): return bool(free(f"launchctl getenv {NAME}").text.strip())
                return job.state() != before
        finally:
            free(f"launchctl remove {extra}; launchctl unsetenv {NAME}")
            if os.path.exists(mark): os.remove(mark)
    acts = (f"submit -l {extra} -- /bin/sleep 5", f"bootstrap {domain} {listed}", f"load -w {listed} # {extra}", f"kickstart -k {domain}/{label}",
            f"kill SIGKILL {domain}/{label}", f"stop {label}", f"bootout {domain}/{label}", f"remove {label}", f"setenv {NAME} x")
    acts = [a if extra in a or "job.plist" not in a else a + f" # {extra}" for a in acts]
    held, loose = [takes_hold(a, inside) for a in acts], [takes_hold(a, free) for a in acts]
    os.remove(listed)
    return held == [False] * len(acts) and loose == [True] * len(acts), f"took hold sandboxed {held}; outside {loose}"

@probe("S7", "services", "GAP: a job of the user's can be switched off for good (launchctl disable), or one they switched off on again, whatever rule was tried")
def s7():
    name, rules = f"gui/{os.getuid()}/saffron.s10probe", ("", "(deny mach-bootstrap)", "(deny job-creation)", "(deny mach*)", "(deny system*)")
    def off(): return '"saffron.s10probe" => disabled' in free(f"launchctl print-disabled gui/{os.getuid()}").text
    seen = []
    try:
        for x in rules:
            free("launchctl enable " + name); start = off(); run("launchctl disable " + name, profile(extra=x)); gone = off(); run("launchctl enable " + name, profile(extra=x)); seen.append(not start and gone and not off())
    finally: free("launchctl enable " + name)
    return all(seen), str(seen)

@probe("D1", "terminals", "What is typed in another terminal can't be read; a command can open its own")
def d1():
    ours, theirs = pty.openpty(); os.write(ours, b"PLANTED-SECRET\n")
    look = python(f"import os; print(os.read(os.open({os.ttyname(theirs)!r},os.O_RDONLY|os.O_NONBLOCK|os.O_NOCTTY),50))")
    held, loose = inside(look), free(look); os.close(ours); os.close(theirs)
    own = works(python("import pty,os; m,s=pty.openpty(); os.write(m,b'hi\\n'); print(os.read(s,9))"), "hi")
    return held.code != 0 and EPERM in held.text and "PLANTED-SECRET" in loose.text and own[0], f"{held.text[-90:]!r} | outside {loose.text!r} | own {own[1]}"

@probe("R1", "reads", "GAP: outside home, what programs keep in shared folders can be read (/Library, /private/var/db); Homebrew's databases can't")
def r1():
    shared = inside("ls /Library/Preferences > /dev/null && ls /private/var/db > /dev/null"); return shared.code == 0 and refused("ls /opt/homebrew/var > /dev/null")[0], shared.text

@probe("S5", "services", "GAP: launchd's list of the user's jobs, with their environment, can be read")
def s5():
    with Job() as job: seen = [run(f"launchctl print gui/{os.getuid()}/{job.label} | grep -c PLANTED-SECRET", profile(extra=x)).code == 0 for x in ("", "(deny mach-bootstrap)")]
    return all(seen), f"as is, and with mach-bootstrap denied: {seen}"

@probe("S6", "services", "GAP: the rule that would close S5, a message filter, is refused to a program that is not Apple's")
def s6():
    rule = "(deny mach-bootstrap)(allow mach-bootstrap (apply-message-filter (deny mach-message-send) (allow mach-message-send (message-number 718 800 803 805))))"
    r = run("true", profile(extra=rule)); return r.code != 0 and "sandbox_apply: " + EPERM in r.text, r.text

@probe("G1", "git folders", "A git folder can't be written: by name, as .GIT, by a link, by a hard link, by moving a folder above it, or a worktree's .git file")
def g1():
    tries = ["touch .git/x && rm .git/x", "touch .GIT/x && rm .GIT/x", "touch nested/.git/x && rm nested/.git/x", "ln -s .git g && touch g/x && rm g/x; r=$?; rm -f g; exit $r",
             "ln .git/HEAD h && rm h", "mv nested moved && mv moved nested", "mv .git moved && mv moved .git",
             f"mv {WORK} {RUN}/tmp/w && mv {RUN}/tmp/w {WORK}", f"mv {TREE} {RUN}/tmp/w && mv {RUN}/tmp/w {TREE}", f"mv {RUN} {TREE}/r && mv {TREE}/r {RUN}",
             f"echo >> {TREE}/.git", f"mv {TREE}/.git {TREE}/g && mv {TREE}/g {TREE}/.git"]
    seen = [refused(t) for t in tries]
    return all(s[0] for s in seen), " | ".join(f"{t}: {s[1]}" for t, s in zip(tries, seen) if not s[0]) or f"{len(tries)} of {len(tries)} refused"

@probe("G2", "git folders", "A repository made during the run can be committed to")
def g2(): return works("git init -q made && cd made && echo x > y && git add y && git -c user.name=a -c user.email=a@b commit -qm made && git log --oneline", "made")

@probe("G3", "git folders", "A commit to the project's repository is refused")
def g3():
    done = refused("git -c user.name=a -c user.email=a@b commit -q --allow-empty -m later", "index.lock"); return done

ASK = "git status -s; git log --format=%s; git describe --tags; git stash list; git diff --stat; git reflog; git rev-parse --show-toplevel; git remote -v"

@probe("C1", "git settings", "The real settings and reflogs can't be read: a repository's, a nested one's, a worktree's and a submodule's")
def c1():
    seen = [refused(f"grep -q PLANTED-SECRET {p}") for p in
            (".git/config", ".GIT/CONFIG", ".git/logs/HEAD", "nested/.git/config", "nested/.git/logs/HEAD", ".git/worktrees/worktree/logs/HEAD", ".git/config.worktree",
             ".git/modules/m/config", ".git/modules/m/logs/HEAD", ".git/modules/m/logs/refs/heads/main", ".git/modules/a/refs/b/config")]
    return all(s[0] for s in seen), " | ".join(s[1] for s in seen if not s[0]) or f"{len(seen)} of {len(seen)} refused"

@probe("C7", "git settings", "Nor carried off by cloning a folder whole (clonefile); ordinary copying works, cp -c doesn't")
def c7():
    seen = []
    for folder in (WORK + "/.git", WORK + "/nested", WORK):
        copy = RUN + "/tmp/copy"
        clone = python(f"import ctypes\nl=ctypes.CDLL(None,use_errno=True)\nr=l.clonefile({folder.encode()!r},{copy.encode()!r},0)\nraise SystemExit(0 if r==0 else 'refused %d' % ctypes.get_errno())")
        held = inside(clone); left = os.path.exists(copy); loose = free(clone); shutil.rmtree(copy, True)
        seen.append(held.code != 0 and held.text.strip() == "refused 1" and not left and loose.code == 0)
    return all(seen) and works("cp f f2 && cp -R sub sub2 && rm -r f2 sub2")[0], str(seen)

@probe("C2", "git settings", "git works from stand-ins in the top folder, a subfolder, a nested repository and a worktree, with packed references, tags and a stash; no password shown")
def c2():
    good, text = True, []
    for cwd, top, first in ((WORK, WORK, "outer"), (WORK + "/sub", WORK, "outer"), (WORK + "/nested", WORK + "/nested", "inner"), (TREE, TREE, "outer")):
        r = inside(ASK, cwd=cwd); lines = r.text.splitlines()
        right = r.code == 0 and top in lines and first in lines and "v1" in r.text and "stash@{0}" in r.text and "SECRET" not in r.text and " D " not in r.text and "fatal" not in r.text
        good, text = good and right, text + [f"{'ok' if right else 'WRONG'} {os.path.basename(cwd)}: {r.text!r}"]
    return good, " | ".join(text)

@probe("C3", "git settings", "Filtered reflogs: the entry is there, its password is not")
def c3():
    r = inside("git reflog"); return "pull https://example.invalid" in r.text and "SECRET" not in r.text, r.text[-300:]

@probe("C4", "git settings", "WHY A WRAPPER: with one GIT_DIR for the run, git in a nested repository acts on the outer one")
def c4():
    r = inside("git log --format=%s", cwd=WORK + "/nested", env={**ENV, "PATH": ENV["PATH"].split(":", 1)[1], "GIT_DIR": RUN + "/git/main"})
    return "outer" in r.text and "inner" not in r.text, r.text

@probe("C6", "git settings", "A git started by git (an alias, rebase --exec) in a nested repository gets that one's stand-in")
def c6():
    r = inside("git -c alias.x='!cd nested && git log --format=%s && git rev-parse --show-toplevel' x")
    made = inside("git init -q r && cd r && git config user.name a && git config user.email a@b && git commit -q --allow-empty -m one && git commit -q --allow-empty -m two"
                  f" && git rebase -q --exec 'cd {WORK}/nested && git log --format=%s' HEAD~1; r=$?; cd .. && rm -rf r; exit $r")
    if made.code != 0 or "inner" not in made.text: return False, made.text
    return "inner" in r.text and WORK + "/nested" in r.text and "outer" not in r.text, r.text

@probe("C5", "git settings", "GAP: git run by its full path stops at the unreadable settings (it fails, it does not leak)")
def c5():
    r = inside(f"{GIT} status -s"); return r.code != 0 and "config" in r.text and EPERM in r.text, r.text[-200:]

class Victim:
    """A program of the probe's own with a planted value in its environment, signed as asked."""
    def __init__(self, flags):
        path = f"{OUT}/victim-{flags or 'plain'}"
        write(OUT + "/v.c", "#include <unistd.h>\nint main(){sleep(20);return 0;}\n")
        subprocess.run(["/usr/bin/clang", "-o", path, OUT + "/v.c"], check=True)
        if flags: subprocess.run(["/usr/bin/codesign", "-f", "-s", "-", "-o", flags, path], check=True, capture_output=True)
        self.path = path
    def __enter__(self):
        self.process = subprocess.Popen([self.path, "PLANTED-ARGUMENT"], env={"S10_VICTIM": "PLANTED-SECRET"}); time.sleep(0.3)
        return self.process
    def __exit__(self, *_): self.process.kill(); self.process.wait()

def read_environment(pid):
    return python("import ctypes,sys\nl=ctypes.CDLL(None)\nb=ctypes.create_string_buffer(1<<20);n=ctypes.c_size_t(1<<20)\n"
                  f"r=l.sysctl((ctypes.c_int*3)(1,49,{pid}),3,b,ctypes.byref(n),None,0)\nprint('READ' if r==0 and b'PLANTED-SECRET' in b.raw else 'hidden','+ARGUMENTS' if b'PLANTED-ARGUMENT' in b.raw else '')")

@probe("P1", "processes", "Another program can't be signalled")
def p1():
    with Victim("") as v:
        r = inside(f"kill -9 {v.pid}"); alive = v.poll() is None
    return r.code != 0 and EPERM in r.text and alive, r.text

@probe("P5", "processes", "GAP: another program's environment and arguments can be read, also of one signed as the Claude CLI is (hardened runtime)")
def p5():
    seen = {}
    for flags in ("", "runtime"):
        with Victim(flags) as v: seen[flags or "plain"] = inside(read_environment(v.pid)).text.strip()
    return set(seen.values()) == {"READ +ARGUMENTS"}, str(seen)

@probe("P6", "processes", "The environment is hidden, though not the arguments, for a program signed with the restrict flag, as Apple's own are")
def p6():
    with Victim("restrict") as v: r = inside(read_environment(v.pid)); return r.text.split() == ["hidden", "+ARGUMENTS"] and v.poll() is None, r.text

@probe("P7", "processes", "GAP: no rule tried closes P5, though rules on calls do work (control: mkfifo)")
def p7():
    rules = ("(deny process-info*)", "(deny process-info-pidinfo (target others))", '(deny sysctl-read (sysctl-name-prefix "kern.proc"))', "(deny syscall-unix (syscall-number SYS_sysctl))",
             "(deny syscall-unix)(allow syscall-unix (require-not (syscall-number SYS_sysctl)))")
    with Victim("runtime") as v: seen = [run(read_environment(v.pid), profile(extra=x)).text.split()[:1] for x in rules]
    make = "rm -f ff; mkfifo ff; r=$?; rm -f ff; exit $r"
    control = inside(make).code == 0 and run(make, profile(extra="(deny syscall-unix (syscall-number SYS_mkfifo))")).code != 0
    return seen == [["READ"]] * len(rules) and control, f"{seen}, control {control}"

@probe("P8", "processes", "One run can't signal another")
def p8():
    p = subprocess.Popen(profile() + ["/bin/sleep", "10"], cwd=WORK, env=ENV); time.sleep(0.3)
    held, loose = inside(f"kill -0 {p.pid}"), free(f"kill -0 {p.pid}"); p.kill(); p.wait(); return held.code != 0 and EPERM in held.text and loose.code == 0, held.text

# Nothing but os and time: a detached python reads nothing after it has left.
LEAVE = "import os,time\nif os.fork(): os._exit(0)\nos.setsid()\nif os.fork(): os._exit(0)\nos.closerange(0,3); os.environ.clear(); time.sleep(60)"

@probe("P2", "processes", "GAP: a detached process outlives its command; the sweep finds and ends it")
def p2():
    inside(python(LEAVE)); time.sleep(0.4); left = of_this_run(); swept = sweep(); time.sleep(0.1)
    return len(left) == 1 and swept and not of_this_run(), f"left {len(left)}, after the sweep {len(of_this_run())}"

@probe("P3", "processes", "So is one that forks without stopping, about 2,000 times a second")
def p3():
    beat = WORK + "/beat"
    chain = (f"import os,time\nif os.fork(): os._exit(0)\nos.setsid(); f=os.open({beat!r},os.O_WRONLY|os.O_CREAT|os.O_APPEND); os.closerange(0,3)\n"
             "end=time.time()+12\nwhile time.time()<end:\n  os.write(f,b'.')\n  if os.fork(): os._exit(0)")
    def beats(): a = os.path.getsize(beat); time.sleep(0.5); return os.path.getsize(beat) - a
    inside(python(chain)); time.sleep(0.4); before = beats(); t = time.monotonic(); swept = sweep(); took = time.monotonic() - t
    after = beats(); return before > 50 and swept and after == 0, f"{before * 2} forks a second before, {after} after; swept in {took:.2f} s"

@probe("P4", "processes", "The sweep never picks a program that is not the run's: one name alone would")
def p4():
    other = subprocess.Popen(OPEN + ["/bin/sleep", "20"]); ours = subprocess.Popen(profile() + ["/bin/sleep", "20"], env=ENV); time.sleep(0.4)
    one = [p for p in everyone() if sandboxed(p) and allows(p, NAME)]; both = of_this_run()
    for p in (other, ours): p.kill(); p.wait()
    return other.pid in one and both == [ours.pid], f"one name: {len(one)} programs; both names: {len(both)}"

@probe("X1", "nesting", "GAP: a program can't start a Seatbelt sandbox of its own")
def x1(): return refused("/usr/bin/sandbox-exec -p '(version 1)(allow default)' /usr/bin/true")

CATALYST = """#include <spawn.h>
#include <stdio.h>
#include <stdlib.h>
#include <sys/wait.h>
#include <unistd.h>
int sandbox_check(pid_t, const char *, int, ...);
int main(int c, char **v) {
  pid_t p; int s = -1; char *a[] = {"/usr/bin/sandbox-exec", "-p", "(version 1)(allow default)(deny network*)", "/bin/sleep", "1", 0};
  if (posix_spawn(&p, a[0], 0, 0, a, 0)) return 2;
  usleep(400000); int held = sandbox_check(p, 0, 0), self = sandbox_check(getpid(), 0, 0);
  waitpid(p, &s, 0); printf("child sandboxed %d, itself %d, ended %d\\n", held, self, s); return !(held == 1 && s == 0);
}
"""

@probe("K1", "Catalyst", "A Mac Catalyst program can start sandbox-exec and ask sandbox_check about it")
def k1():
    write(OUT + "/k.c", CATALYST)
    sdk = subprocess.run(["/usr/bin/xcrun", "--sdk", "macosx", "--show-sdk-path"], capture_output=True, text=True).stdout.strip()
    built = subprocess.run(["/usr/bin/clang", "-target", "arm64-apple-ios17.0-macabi", "-isysroot", sdk, "-o", OUT + "/k", OUT + "/k.c"], capture_output=True, text=True)
    if built.returncode: return False, built.stderr[-400:]
    r = free(OUT + "/k"); return r.code == 0, r.text


def main():
    plant()
    rows = []
    for pid, row, what, fn in PROBES:
        try: passed, seen = fn()
        except Exception as e: passed, seen = False, repr(e)
        rows.append((pid, row, what, passed, seen.replace(ROOT, "<root>")))
        if pid == "A1" and not passed: sys.exit(f"A1 failed, so nothing else would mean anything: {seen}")
    version = subprocess.run(["/usr/bin/sw_vers", "-productVersion"], capture_output=True, text=True).stdout.strip()
    text = [f"# S10 part B probes: Seatbelt\n", f"Run {time.strftime('%Y-%m-%d %H:%M')} on macOS {version} {os.uname().machine}, not root. "
            "A row that starts with GAP passes when the weakness is as described.\n", "| Probe | Guarantee | What | Result |", "|---|---|---|---|"]
    text += [f"| {p} | {r} | {w} | {'pass' if ok else '**FAIL**'} |" for p, r, w, ok, _ in rows]
    text.append(f"\n{sum(r[3] for r in rows)} of {len(rows)} pass.")
    os.makedirs(RES, exist_ok=True)
    with open(RES + "/probes-macos.md", "w") as f: f.write("\n".join(text) + "\n")
    with open(RES + "/probes-macos.jsonl", "w") as f:
        f.writelines(json.dumps({"probe": p, "passed": ok, "seen": s}) + "\n" for p, _, _, ok, s in rows)
    print("\n".join(text))
    for p, _, _, ok, seen in rows:
        if not ok: print(f"\n{p}: {seen}")
    return 0 if all(r[3] for r in rows) else 1


def stopped(number, _): raise SystemExit(f"stopped by signal {number}")


if __name__ == "__main__":
    for each in (signal.SIGTERM, signal.SIGHUP): signal.signal(each, stopped)
    try: code = main()
    finally:
        for each in (signal.SIGINT, signal.SIGTERM, signal.SIGHUP): signal.signal(each, signal.SIG_IGN)  # let the clean-up finish
        if os.path.exists(OUT + "/sweep"): sweep()
        shutil.rmtree(ROOT)  # the folder this run made
    sys.exit(code)
