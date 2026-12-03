"""Feature 0003 section 12 (R-055): spikes/s3-cli/v2b/driver.py ported to spawn contract 9 (ADR 0041).

usage: V2B_OUT=/var/tmp/<root> python3 -I driver.py --cli <pinned binary> --label L [--prompt TEXT]
           [--bridge-policy allow|deny|garbage|wait:N] [--bridge-command PATH] [--arg ARG]...
           [--on-bridge REGEX --do-bridge ACTION]... [--timeout S]

The arguments, policy and environment are SpawnContract's for a turn with tools in a folder with no repository of its
own (the Scratchpad's policy rules; git pinned to a folder that never exists): `--tools Read,Grep,Glob,Edit,Write`, the
bridge as the one MCP server (here bridge.py, which runs nothing), `approve` as the permission prompt tool, the policy
that asks the five file tools, allows `mcp__saffron-bridge__run` and denies the 2b list, Bash and `approve`. The binary is
the one named by --cli (pinned: never looked up on PATH). The login is the CLI's own (CLAUDE_CONFIG_DIR=~/.claude, as
ADR 0043's live fixture), so no token is read or written. The CLI only runs in <V2B_OUT>/<label>/work, which must be
under /var/tmp.

Writes <run>/stdout.tsv (milliseconds since spawn, a tab, the line), stderr.txt, events.txt (first line: the wall clock
at spawn) and bridge.jsonl (the bridge's log, with wall-clock times). ACTION: killbridge (SIGKILL every bridge.py child of
the CLI), sleepN.
"""
import argparse, json, os, re, signal, subprocess, threading, time, uuid

HERE = os.path.dirname(os.path.abspath(__file__))
BRIDGE = os.path.join(HERE, "bridge.py")
PYTHON = "/usr/bin/python3"
TOOLS = ["Read", "Grep", "Glob", "Edit", "Write"]
DENIED = ["WebFetch", "WebSearch", "NotebookEdit", "Agent", "Task", "Skill"]
PLACEHOLDER_FILES = [".env", ".env.development", ".env.development.local", ".env.local", ".env.production", ".env.production.local", ".env.test",
                     ".env.test.local", ".gitmodules", ".npmrc", ".yarnrc", ".yarnrc.yml", "bunfig.toml", "package.json", "package-lock.json",
                     "pnpm-lock.yaml", "yarn.lock"]
ABSENT_FILES = [".tool-versions", ".mise.toml", "mise.toml", ".mise.local.toml", "mise.local.toml", ".node-version", ".nvmrc", ".python-version",
                ".ruby-version"]
KEPT_FOLDERS = [".claude", "node_modules"]
FIXED_ENV = {
    "CLAUDE_CODE_SUBPROCESS_ENV_SCRUB": "1", "CLAUDE_CODE_DISABLE_AUTO_MEMORY": "1", "CLAUDE_CODE_DISABLE_CLAUDE_MDS": "1",
    "CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC": "1", "DISABLE_TELEMETRY": "1", "DISABLE_ERROR_REPORTING": "1",
    "CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS": "1",
    "GIT_CONFIG_COUNT": "7",
    "GIT_CONFIG_KEY_0": "core.hooksPath", "GIT_CONFIG_VALUE_0": "/dev/null",
    "GIT_CONFIG_KEY_1": "core.fsmonitor", "GIT_CONFIG_VALUE_1": "false",
    "GIT_CONFIG_KEY_2": "submodule.recurse", "GIT_CONFIG_VALUE_2": "false",
    "GIT_CONFIG_KEY_3": "gc.auto", "GIT_CONFIG_VALUE_3": "0",
    "GIT_CONFIG_KEY_4": "maintenance.auto", "GIT_CONFIG_VALUE_4": "false",
    "GIT_CONFIG_KEY_5": "protocol.allow", "GIT_CONFIG_VALUE_5": "never",
    "GIT_CONFIG_KEY_6": "credential.helper", "GIT_CONFIG_VALUE_6": "",
    "GIT_OPTIONAL_LOCKS": "0", "GIT_TERMINAL_PROMPT": "0",
}
PASS_THROUGH = ["PATH", "HOME", "USER", "LOGNAME", "LANG", "LC_ALL", "LC_CTYPE", "TZ", "TMPDIR"]


def policy():
    deny = DENIED + ["Bash", "mcp__saffron-bridge__approve"]
    deny += ["Edit(./" + f + ")" for f in PLACEHOLDER_FILES + ABSENT_FILES] + ["Edit(./" + d + "/**)" for d in KEPT_FOLDERS]
    return json.dumps({"permissions": {"ask": TOOLS, "allow": ["mcp__saffron-bridge__run"], "deny": deny,
                                       "blockReadsOutsideWorkingDirectories": True, "blockWritesOutsideWorkingDirectories": True},
                       "disableAllHooks": True}, separators=(",", ":"))


def mcp_config(command):
    args = ["-I", BRIDGE] if command is None else []
    return json.dumps({"mcpServers": {"saffron-bridge": {"type": "stdio", "command": command or PYTHON, "args": args, "timeout": 2147483647}}},
                      separators=(",", ":"))


a = argparse.ArgumentParser()
a.add_argument("--cli", required=True); a.add_argument("--label", required=True)
a.add_argument("--prompt", default="Saffron preflight"); a.add_argument("--model", default="haiku")
a.add_argument("--bridge-policy", default="allow"); a.add_argument("--bridge-command")
a.add_argument("--arg", action="append", default=[])
a.add_argument("--on-bridge", action="append", default=[]); a.add_argument("--do-bridge", action="append", default=[])
a.add_argument("--timeout", type=float, default=240)
o = a.parse_args()

OUT = os.path.realpath(os.environ["V2B_OUT"])
assert OUT.startswith("/var/tmp/"), "runs only under /var/tmp"
D = os.path.join(OUT, o.label); W = os.path.join(D, "work"); DATA = os.path.join(D, "data")
os.makedirs(W, exist_ok=True); os.makedirs(DATA, exist_ok=True)
CLI = os.path.realpath(o.cli)
BLOG = os.path.join(D, "bridge.jsonl")

env = {k: os.environ[k] for k in PASS_THROUGH if k in os.environ}
env.update(FIXED_ENV)
env["CLAUDE_CONFIG_DIR"] = os.path.join(os.environ["HOME"], ".claude")
env["GIT_DIR"] = os.path.join(DATA, "no-git-repository"); env["GIT_WORK_TREE"] = W; env["GIT_CEILING_DIRECTORIES"] = D
# The spike bridge's own settings; the real bridge gets SAFFRON_BRIDGE_ENDPOINT and _CAPABILITY instead.
env["S3_BRIDGE_LOG"] = BLOG; env["S3_BRIDGE_POLICY"] = o.bridge_policy

sid = str(uuid.uuid4())
args = [CLI, "-p", "--verbose", "--input-format", "stream-json", "--output-format", "stream-json", "--include-partial-messages",
        "--setting-sources", "", "--strict-mcp-config",
        "--mcp-config", mcp_config(o.bridge_command), "--disable-slash-commands", "--tools", ",".join(TOOLS),
        "--permission-prompt-tool", "mcp__saffron-bridge__approve", "--settings", policy(),
        "--model", o.model, "--session-id", sid] + o.arg

wall0 = time.time(); t0 = time.monotonic()
ms = lambda: int((time.monotonic() - t0) * 1000)
p = subprocess.Popen(args, cwd=W, env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                     stderr=open(os.path.join(D, "stderr.txt"), "w"), text=True, start_new_session=True)
ev = open(os.path.join(D, "events.txt"), "w"); out = open(os.path.join(D, "stdout.tsv"), "w")
lock = threading.Lock()


def note(s):
    with lock:
        ev.write(f"{ms()}\t{s}\n"); ev.flush()


note(f"wall0 {wall0:.3f} pid {p.pid} cli {CLI} session {sid}")
p.stdin.write(json.dumps({"type": "user", "message": {"role": "user", "content": [{"type": "text", "text": o.prompt}]}}) + "\n"); p.stdin.flush()


def children(root):
    rows = [r.split(None, 2) for r in subprocess.run(["ps", "-e", "-o", "pid=,ppid=,args="], capture_output=True, text=True).stdout.splitlines()]
    kids = {root}; changed = True
    while changed:
        changed = False
        for r in rows:
            if len(r) == 3 and int(r[1]) in kids and int(r[0]) not in kids:
                kids.add(int(r[0])); changed = True
    return [r for r in rows if len(r) == 3 and int(r[0]) in kids]


def act(acts):
    for x in acts.split(","):
        if x.startswith("sleep"):
            time.sleep(float(x[5:])); note(x)
        elif x == "killbridge":
            for r in children(p.pid):
                if int(r[0]) != p.pid and BRIDGE in r[2]:
                    note(f"SIGKILL bridge {r[0]}"); os.kill(int(r[0]), signal.SIGKILL)


ACTS = []
rules = list(zip(o.on_bridge, o.do_bridge)); fired = set()


def tail_bridge():
    pos = 0
    while p.poll() is None:
        if os.path.exists(BLOG):
            with open(BLOG) as f:
                f.seek(pos); data = f.read(); pos = f.tell()
            for line in data.splitlines():
                for i, (rx, acts) in enumerate(rules):
                    if i not in fired and re.search(rx, line):
                        fired.add(i); t = threading.Thread(target=act, args=(acts,), daemon=True); ACTS.append(t); t.start()
        time.sleep(0.05)


if rules:
    threading.Thread(target=tail_bridge, daemon=True).start()


def watchdog():
    time.sleep(o.timeout)
    if p.poll() is None:
        note("timeout kill"); os.killpg(p.pid, signal.SIGKILL)


threading.Thread(target=watchdog, daemon=True).start()
for line in p.stdout:
    out.write(f"{ms()}\t{line}"); out.flush()
    if '"type":"result"' in line and not p.stdin.closed:
        p.stdin.close()
p.wait(); note(f"exit {p.returncode}")
for t in ACTS:
    t.join(timeout=60)
try:
    os.killpg(p.pid, signal.SIGKILL)  # anything the CLI left in its session
except ProcessLookupError:
    pass
print(f"{o.label}: exit {p.returncode} ms {ms()} wall0 {wall0:.3f}")
