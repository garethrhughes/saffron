"""Feature 0003 section 11: drives the slice 2b spawn contract (design, section 3) once, with the spike bridge.

usage: driver.py --label L --auth none|login|token [--work DIR] [--prompt TEXT] [--prompt2 TEXT]
                 [--policy JSON|@FILE] [--mcp JSON] [--env K=V]... [--arg ARG]... [--setsid] [--strace]
                 [--on REGEX --do ACTION[,ACTION..]]... [--on-bridge REGEX --do-bridge ACTION[,..]]...
                 [--timeout S] [--hold S]

Writes <out>/<label>/stdout.tsv (milliseconds since spawn, a tab, the line), stderr.txt, events.txt and
bridge.jsonl (the spike bridge's log, through S3_BRIDGE_LOG in the CLI's environment), where <out> is
$V2B_OUT. events.txt's first line holds the wall clock at spawn, so bridge times can be put on the same
axis as stdout's milliseconds.

ACTION: interrupt (the control request), kill (SIGKILL the CLI), killsession (SIGKILL to -sid),
killbridge (SIGKILL every s3-bridge child of the CLI), forest (ps of the CLI's session), bwrap (each
bwrap's command line), hash (sha256 of /proc/<cli>/exe, timed), survivors (what is left in the CLI's
session), killself (SIGKILL this driver: the app's stand-in), sleepN. --strace writes <run>/strace.txt, which
holds the sandbox proxy's per-run credentials: never commit it.

--auth none:  a fresh CLAUDE_CONFIG_DIR and no credential (the preflight).
--auth token: a fresh CLAUDE_CONFIG_DIR and CLAUDE_CODE_OAUTH_TOKEN from this process's environment. The
              token is put in the child's environment only and never written or printed.
--auth login: the CLI's existing login in its default config folder.
"""
import argparse, hashlib, json, os, re, signal, subprocess, threading, time, uuid

HERE = os.path.dirname(os.path.abspath(__file__))
BRIDGE = os.path.realpath(os.path.join(HERE, "..", "out", "bridge-sc", "s3-bridge"))
POLICY = ('{"permissions":{"ask":["Read","Grep","Glob","Edit","Write","Bash"],"deny":["WebFetch","WebSearch","NotebookEdit",'
          '"Agent","Task","Skill"],"blockReadsOutsideWorkingDirectories":true,"blockWritesOutsideWorkingDirectories":true},'
          '"sandbox":{"enabled":true,"failIfUnavailable":true,"allowUnsandboxedCommands":false,"autoAllowBashIfSandboxed":false},'
          '"disableAllHooks":true}')

a = argparse.ArgumentParser()
a.add_argument("--label", required=True); a.add_argument("--auth", default="login")
a.add_argument("--prompt", default="Saffron preflight"); a.add_argument("--prompt2")
a.add_argument("--work"); a.add_argument("--config"); a.add_argument("--policy"); a.add_argument("--mcp")
a.add_argument("--env", action="append", default=[]); a.add_argument("--arg", action="append", default=[])
a.add_argument("--setsid", action="store_true"); a.add_argument("--strace", help="trace execve of the whole tree into <run>/strace.txt (observation only: the pid is then strace's)", action="store_true")
a.add_argument("--on", action="append", default=[]); a.add_argument("--do", action="append", default=[])
a.add_argument("--on-bridge", action="append", default=[]); a.add_argument("--do-bridge", action="append", default=[])
a.add_argument("--timeout", type=float, default=300); a.add_argument("--hold", type=float, default=0)
a.add_argument("--unset", action="append", default=[], help="feature 0004 V2c-3: drop a variable the driver sets (positive control)")
a.add_argument("--allow-slash", action="store_true", help="feature 0004 V2c-3: drop --disable-slash-commands too (positive control for skills and commands)")
a.add_argument("--noiso", action="store_true", help="feature 0004 V2c-3: drop --setting-sources and --strict-mcp-config (positive control)")
a.add_argument("--strace-trace", default="execve,setsid,setpgid,clone3,prctl", help="feature 0004: strace -e trace= value (add openat for file opens)")
o = a.parse_args()

OUT = os.environ["V2B_OUT"]; D = os.path.join(OUT, o.label); os.makedirs(D, exist_ok=True)
W = o.work or os.path.join(D, "work"); C = o.config or os.path.join(D, "config")
os.makedirs(W, exist_ok=True); os.makedirs(C, mode=0o700, exist_ok=True)
CLI = os.path.realpath(subprocess.check_output(["bash", "-c", "command -v claude"], text=True).strip())
BLOG = os.path.join(D, "bridge.jsonl")
MCP = o.mcp or json.dumps({"mcpServers": {"saffron-bridge": {"type": "stdio", "command": BRIDGE, "args": []}}})
POL = POLICY
if o.policy: POL = open(o.policy[1:]).read().strip() if o.policy.startswith("@") else o.policy

env = {k: os.environ[k] for k in ("PATH", "HOME", "USER", "LANG", "TMPDIR") if k in os.environ}
env.update(CLAUDE_CODE_SUBPROCESS_ENV_SCRUB="1", CLAUDE_CODE_DISABLE_AUTO_MEMORY="1", CLAUDE_CODE_DISABLE_CLAUDE_MDS="1",
           CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC="1", DISABLE_TELEMETRY="1", DISABLE_ERROR_REPORTING="1",
           S3_BRIDGE_LOG=BLOG)
if o.auth in ("none", "token"): env["CLAUDE_CONFIG_DIR"] = C
if o.auth == "token": env["CLAUDE_CODE_OAUTH_TOKEN"] = os.environ["CLAUDE_CODE_OAUTH_TOKEN"]
for kv in o.env:
    k, v = kv.split("=", 1); env[k] = v
for k in o.unset: env.pop(k, None)
sid = str(uuid.uuid4())
args = [CLI, "-p", "--verbose", "--input-format", "stream-json", "--output-format", "stream-json", "--include-partial-messages",
        ] + ([] if o.noiso else ["--setting-sources", "", "--strict-mcp-config"]) + ["--mcp-config", MCP] + ([] if o.allow_slash else ["--disable-slash-commands"]) + [
        "--tools", "Read,Grep,Glob,Edit,Write,Bash", "--permission-prompt-tool", "mcp__saffron-bridge__approve",
        "--settings", POL, "--model", "haiku", "--session-id", sid] + o.arg
if o.strace: args = ["strace", "-f", "-qq", "-v", "-e", "trace=" + o.strace_trace, "-s", "4000", "-o", os.path.join(D, "strace.txt")] + args

wall0 = time.time(); t0 = time.monotonic(); ms = lambda: int((time.monotonic() - t0) * 1000)
p = subprocess.Popen(args, cwd=W, env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                     stderr=open(os.path.join(D, "stderr.txt"), "w"), text=True, start_new_session=o.setsid)
ev = open(os.path.join(D, "events.txt"), "w"); out = open(os.path.join(D, "stdout.tsv"), "w")
lock = threading.Lock()
def note(s):
    with lock: ev.write(f"{ms()}\t{s}\n"); ev.flush()
SID = [os.getsid(p.pid)]
note(f"wall0 {wall0:.3f} pid {p.pid} setsid {o.setsid} sid {SID[0]}")
def send(text):
    p.stdin.write(json.dumps({"type": "user", "message": {"role": "user", "content": [{"type": "text", "text": text}]}}) + "\n"); p.stdin.flush()
send(o.prompt)

def children(root):
    rows = [r.split(None, 2) for r in subprocess.run(["ps", "-e", "-o", "pid=,ppid=,args="], capture_output=True, text=True).stdout.splitlines()]
    kids = {root}; changed = True
    while changed:
        changed = False
        for r in rows:
            if len(r) == 3 and int(r[1]) in kids and int(r[0]) not in kids: kids.add(int(r[0])); changed = True
    return [r for r in rows if len(r) == 3 and int(r[0]) in kids]

def act(acts):
    for x in acts.split(","):
        if x.startswith("sleep"): time.sleep(float(x[5:])); note(x)
        elif x == "killself": note("SIGKILL driver (the app stand-in)"); os.kill(os.getpid(), signal.SIGKILL)
        elif x == "kill": note("SIGKILL cli"); os.kill(p.pid, signal.SIGKILL)
        elif x == "killsession": note("SIGKILL -sid"); os.killpg(os.getsid(p.pid), signal.SIGKILL)
        elif x == "killbridge":
            for r in children(p.pid):
                if int(r[0]) != p.pid and os.path.basename(r[2].split()[0]) == "s3-bridge": note(f"SIGKILL bridge {r[0]}"); os.kill(int(r[0]), signal.SIGKILL)
        elif x == "interrupt":
            note("interrupt"); p.stdin.write(json.dumps({"type": "control_request", "request_id": "r1", "request": {"subtype": "interrupt"}}) + "\n"); p.stdin.flush()
        elif x == "forest":
            note(f"cli pid {p.pid} sid {os.getsid(p.pid)} pgid {os.getpgid(p.pid)}\n" + subprocess.run(
                ["ps", "--forest", "-o", "pid,ppid,pgid,sid,uid,args", "-s", str(os.getsid(p.pid))], capture_output=True, text=True).stdout
                + "descendants of the CLI anywhere:\n" + subprocess.run(["ps", "-o", "pid,ppid,pgid,sid,uid,args", "-p",
                ",".join(r[0] for r in children(p.pid)) or "1"], capture_output=True, text=True).stdout)
        elif x == "survivors":
            sid0 = SID[0]
            note(f"session {sid0} after the kill:\n" + subprocess.run(["ps", "-o", "pid,ppid,pgid,sid,args", "-s", str(sid0)], capture_output=True, text=True).stdout
                 + "s3-bridge or socat anywhere:\n" + subprocess.run(["bash", "-c", "ps -e -o pid,ppid,sid,args | grep -E 's3-bridge|socat UNIX-LISTEN:/tmp/claude-http' | grep -v grep"], capture_output=True, text=True).stdout)
        elif x == "bridgeenv":
            # Feature 0004 V2c-3 (c): variable NAMES only (never values) in each s3-bridge child's environment.
            for r in children(p.pid):
                if int(r[0]) != p.pid and os.path.basename(r[2].split()[0]) == "s3-bridge":
                    try:
                        with open(f"/proc/{r[0]}/environ", "rb") as f: names = sorted({e.split(b"=", 1)[0].decode() for e in f.read().split(b"\0") if e})
                    except OSError as e: names = [f"<{e.__class__.__name__}>"]
                    note(f"bridgeenv {r[0]} names {len(names)} canary {[n for n in names if n.startswith('SAFFRON_CANARY')]} all {names}")
        elif x == "bwrap":
            for r in children(p.pid):
                if os.path.basename(r[2].split()[0]) == "bwrap":
                    with open(f"/proc/{r[0]}/cmdline", "rb") as f: note(f"bwrap {r[0]}: " + f.read().replace(b"\0", b" ").decode())
        elif x == "hash":
            s = time.monotonic(); h = hashlib.sha256()
            with open(f"/proc/{p.pid}/exe", "rb") as f:
                for chunk in iter(lambda: f.read(1 << 20), b""): h.update(chunk)
            took = (time.monotonic() - s) * 1000; size = os.stat(f"/proc/{p.pid}/exe").st_size
            with open(CLI, "rb") as f: same = hashlib.sha256(f.read()).hexdigest() == h.hexdigest()
            note(f"hash /proc/exe {took:.0f} ms size {size} equal-to-file {same}")

ACTS = []
def watch(rules, src):
    fired = set()
    def check(line):
        for i, (rx, acts) in enumerate(rules):
            if i in fired or not re.search(rx, line): continue
            fired.add(i); t = threading.Thread(target=act, args=(acts,), daemon=True); ACTS.append(t); t.start()
    return check
on_out = watch(list(zip(o.on, o.do)), "out")
on_bridge = watch(list(zip(o.on_bridge, o.do_bridge)), "bridge")
def tail_bridge():
    pos = 0
    while p.poll() is None:
        if os.path.exists(BLOG):
            with open(BLOG) as f:
                f.seek(pos); data = f.read(); pos = f.tell()
            for line in data.splitlines(): on_bridge(line)
        time.sleep(0.05)
if o.on_bridge: threading.Thread(target=tail_bridge, daemon=True).start()
def watchdog():
    time.sleep(o.timeout)
    if p.poll() is None: note("timeout kill"); p.kill()
threading.Thread(target=watchdog, daemon=True).start()

results = 0
for line in p.stdout:
    out.write(f"{ms()}\t{line}"); out.flush()
    on_out(line)
    if '"type":"result"' in line:
        results += 1
        if results == 1 and o.prompt2: send(o.prompt2); continue
        if o.hold: time.sleep(o.hold)
        if not p.stdin.closed: p.stdin.close()
p.wait(); note(f"exit {p.returncode}")
for t in ACTS: t.join(timeout=60)
print(f"{o.label}: exit {p.returncode} ms {ms()}")
