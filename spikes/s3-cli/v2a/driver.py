"""Feature 0002 section 9: drives the slice 2a spawn contract, as built, once.

usage: driver.py --label L --auth none|login|token [--work DIR] [--prompt TEXT] [--sid UUID | --resume SID] [--config DIR]
                 [--on REGEX --do ACTION[,ACTION..]]... [--sample] [--timeout S] [--policy FILE]

--policy FILE: the --settings JSON to pass instead of the first 2a policy (before infosec F1's deny rules).

Writes <out>/<label>/stdout.tsv (milliseconds since spawn, a tab, the line), stderr.txt and events.txt, where
<out> is $V2A_OUT or this script's folder. ACTION is kill (SIGKILL the CLI), interrupt (the control request),
sleepN (wait N seconds) or forest (ps of the process group). --sample notes every descendant the CLI starts.

--auth none:  a fresh CLAUDE_CONFIG_DIR and no credential (the preflight).
--auth token: a fresh CLAUDE_CONFIG_DIR and CLAUDE_CODE_OAUTH_TOKEN from this process's environment: the
              target setup. The token is put in the child's environment only and never written or printed.
--auth login: the CLI's existing login in its default config folder (what the developer could run).
"""
import argparse, json, os, subprocess, sys, time, threading, uuid, signal
a = argparse.ArgumentParser()
a.add_argument("--label"); a.add_argument("--auth", default="none"); a.add_argument("--prompt", default="Saffron preflight")
a.add_argument("--resume"); a.add_argument("--on", action="append", default=[]); a.add_argument("--do", action="append", default=[])
a.add_argument("--sample", action="store_true"); a.add_argument("--timeout", type=float, default=180); a.add_argument("--work"); a.add_argument("--sid"); a.add_argument("--config")
a.add_argument("--policy")
o = a.parse_args()
S = os.environ.get("V2A_OUT") or os.path.dirname(os.path.abspath(__file__)); D = os.path.join(S, o.label); os.makedirs(D, exist_ok=True)
W = o.work or os.path.join(D, "work"); C = o.config or os.path.join(D, "config"); os.makedirs(W, exist_ok=True); os.makedirs(C, exist_ok=True)
B = os.path.realpath(subprocess.check_output(["bash", "-c", "command -v claude"], text=True).strip())
POL = '{"permissions":{"allow":["Edit(*)","Write(*)"],"deny":["Bash","WebFetch","WebSearch","NotebookEdit","Agent","Task","Skill"],"blockReadsOutsideWorkingDirectories":true,"blockWritesOutsideWorkingDirectories":true},"disableAllHooks":true}'
if o.policy: POL = open(o.policy).read().strip()
env = {k: os.environ[k] for k in ("PATH", "HOME", "USER", "LANG", "TMPDIR") if k in os.environ}
env.update(CLAUDE_CODE_SUBPROCESS_ENV_SCRUB="1", CLAUDE_CODE_DISABLE_AUTO_MEMORY="1", CLAUDE_CODE_DISABLE_CLAUDE_MDS="1",
           CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC="1", DISABLE_TELEMETRY="1", DISABLE_ERROR_REPORTING="1")
if o.auth in ("none", "token"): env["CLAUDE_CONFIG_DIR"] = C
if o.auth == "token": env["CLAUDE_CODE_OAUTH_TOKEN"] = os.environ["CLAUDE_CODE_OAUTH_TOKEN"]
sid = o.sid or str(uuid.uuid4())
args = [B, "-p", "--verbose", "--input-format", "stream-json", "--output-format", "stream-json", "--include-partial-messages",
        "--setting-sources", "", "--strict-mcp-config", "--disable-slash-commands", "--tools", "Read,Grep,Glob,Edit,Write",
        "--permission-prompts", "none", "--settings", POL, "--model", "haiku"] + (["--resume", o.resume] if o.resume else ["--session-id", sid])
t0 = time.monotonic(); ms = lambda: int((time.monotonic() - t0) * 1000)
p = subprocess.Popen(args, cwd=W, env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=open(os.path.join(D, "stderr.txt"), "w"), text=True)
ev = open(os.path.join(D, "events.txt"), "w"); out = open(os.path.join(D, "stdout.tsv"), "w")
def note(s): ev.write(f"{ms()}\t{s}\n"); ev.flush()
note(f"session {sid} pid {p.pid}")
p.stdin.write(json.dumps({"type": "user", "message": {"role": "user", "content": [{"type": "text", "text": o.prompt}]}}) + "\n"); p.stdin.flush()
rules = list(zip(o.on, o.do)); fired = set()
def watchdog():
    time.sleep(o.timeout)
    if p.poll() is None: note("timeout kill"); p.kill()
threading.Thread(target=watchdog, daemon=True).start()
def sampler():
    seen=set()
    while p.poll() is None:
        rows=[r.split(None,2) for r in subprocess.run(["ps","-e","-o","pid=,ppid=,comm="],capture_output=True,text=True).stdout.splitlines()]
        kids={p.pid}; changed=True
        while changed:
            changed=False
            for r in rows:
                if len(r)==3 and int(r[1]) in kids and int(r[0]) not in kids: kids.add(int(r[0])); changed=True
        for r in rows:
            if len(r)==3 and int(r[0]) in kids and int(r[0])!=p.pid:
                k=(r[0],r[2])
                if k not in seen: seen.add(k); note(f"descendant pid {r[0]} ppid {r[1]} {r[2]}")
        time.sleep(0.02)
if o.sample: threading.Thread(target=sampler, daemon=True).start()
for line in p.stdout:
    out.write(f"{ms()}\t{line}"); out.flush()
    import re
    for i, (rx, acts) in enumerate(rules):
        if i in fired or not re.search(rx, line): continue
        fired.add(i)
        for act in acts.split(","):
            if act.startswith("sleep"): time.sleep(float(act[5:])); note(act)
            elif act == "kill": note("SIGKILL"); os.kill(p.pid, signal.SIGKILL)
            elif act == "interrupt":
                note("interrupt"); p.stdin.write(json.dumps({"type": "control_request", "request_id": "r1", "request": {"subtype": "interrupt"}}) + "\n"); p.stdin.flush()
            elif act == "forest":
                time.sleep(0.05); note("forest:\n" + subprocess.run(["ps", "--forest", "-o", "pid,ppid,comm", "-g", str(os.getpgid(p.pid))], capture_output=True, text=True).stdout)
    if '"type":"result"' in line and not p.stdin.closed: p.stdin.close()
p.wait(); note(f"exit {p.returncode}")
print(f"{o.label}: exit {p.returncode} ms {ms()} session {sid}")
