"""Spike S10, part C: a stdio MCP server with one tool, `run`, standing in for a Saffron-owned command
tool on saffron-bridge. Each call runs in the sandbox of sandbox.py, in the folder the server was started
in. The working directory persists between calls (as the CLI's Bash keeps it); nothing else does.

Logs each call to $S10_RUN_LOG (JSON lines: command, exit code, seconds, output length) if set.
"""
import json, os, sys, time, uuid

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import sandbox  # noqa: E402

WORK = os.path.realpath(os.getcwd())
CWD = [WORK]
LOG = os.environ.get("S10_RUN_LOG")
MAX_CHARS = 30000

DESCRIPTION = """Runs a shell command (bash) on the user's machine and returns its output.

The command runs in a sandbox:
- The working folder is the project folder, and it is the only place you can write, apart from /tmp.
- /tmp is private to each call and is empty at the start of every call.
- There is no network: downloads, package installs and API calls fail.
- The rest of the home folder is not visible.
- The working directory carries over from one call to the next (a `cd` stays in effect). Environment
  variables, shell functions and background processes do not.
- Every process the command started is ended when the call returns.

Use it to run tests, builds, git, scripts and other programs. To read, search or edit files, prefer
the Read, Grep, Glob, Edit and Write tools.

Quote paths that contain spaces. Chain dependent commands with `&&`. Output over 30000 characters is
cut in the middle. The default timeout is 120000 ms (2 minutes); the most is 600000 ms."""

SCHEMA = {"type": "object", "properties": {
    "command": {"type": "string", "description": "The command to run"},
    "description": {"type": "string", "description": "What the command does, in 5 to 10 words"},
    "timeout": {"type": "number", "description": "Timeout in milliseconds (up to 600000)"}},
    "required": ["command"]}

def cut(s):
    if len(s) <= MAX_CHARS: return s
    half = MAX_CHARS // 2
    dropped = s[half:-half].count("\n")
    return s[:half] + f"\n... [{dropped} lines cut] ...\n" + s[-half:]

def run(command, timeout_ms):
    nonce = uuid.uuid4().hex
    script = f'cd {json.dumps(CWD[0])} 2>/dev/null || cd {json.dumps(WORK)}\n{command}\n__rc=$?\nprintf "\\n{nonce}%s\\n" "$(pwd)"\nexit $__rc\n'
    t0 = time.monotonic()
    p = sandbox.popen(WORK, ["bash", "-c", script], stdout=sandbox.subprocess.PIPE, stderr=sandbox.subprocess.STDOUT,
                      stdin=sandbox.subprocess.DEVNULL)
    timed_out = False
    try:
        out, _ = p.communicate(timeout=min(timeout_ms or 120000, 600000) / 1000)
    except sandbox.subprocess.TimeoutExpired:
        p.kill(); out, _ = p.communicate(); timed_out = True
    text = out.decode(errors="replace")
    marker = "\n" + nonce
    if marker in text:
        text, tail = text.rsplit(marker, 1)
        CWD[0] = tail.strip() or CWD[0]
    rc = p.returncode
    text = cut(text.rstrip("\n"))
    if timed_out: text += f"\nCommand timed out after {timeout_ms or 120000} ms"
    elif rc != 0: text = f"Exit code {rc}\n" + text
    if LOG:
        with open(LOG, "a") as f:
            f.write(json.dumps({"command": command, "rc": rc, "seconds": round(time.monotonic() - t0, 2),
                                "chars": len(text), "cwd_after": CWD[0]}) + "\n")
    return text or "(no output)", rc != 0 or timed_out

def reply(id_, result=None, error=None):
    m = {"jsonrpc": "2.0", "id": id_}
    if error: m["error"] = error
    else: m["result"] = result
    sys.stdout.write(json.dumps(m) + "\n"); sys.stdout.flush()

for line in sys.stdin:
    if not line.strip(): continue
    msg = json.loads(line)
    method, id_ = msg.get("method"), msg.get("id")
    if id_ is None: continue  # notifications
    if method == "initialize":
        reply(id_, {"protocolVersion": msg["params"].get("protocolVersion", "2025-06-18"),
                    "capabilities": {"tools": {}}, "serverInfo": {"name": "saffron", "version": "s10"}})
    elif method == "tools/list":
        reply(id_, {"tools": [{"name": "run", "description": DESCRIPTION, "inputSchema": SCHEMA}]})
    elif method == "tools/call":
        a = msg["params"].get("arguments", {})
        text, is_err = run(a.get("command", ""), a.get("timeout"))
        reply(id_, {"content": [{"type": "text", "text": text}], "isError": is_err})
    elif method == "ping":
        reply(id_, {})
    else:
        reply(id_, error={"code": -32601, "message": "method not found"})
