"""Spike S10, part B: can the Claude CLI take its token from a pipe, so that its environment holds none?

usage: python3 -I cli_token.py         prints three lines, kept in ../results/cli-token-macos.txt

On a Mac a sandboxed command can read the CLI's environment (probe P5). The token here is made up, the CLI's folder is
new and empty, and the CLI is pointed at a stand-in on this machine: nothing is sent to Anthropic.
CLAUDE_CODE_OAUTH_TOKEN_FILE_DESCRIPTOR is in the CLI's program but not in its documentation (2026-12-30).
"""
import ctypes, http.server, os, shutil, signal, subprocess, tempfile, threading, time

FAKE = "sk-ant-oat01-PLANTED-SECRET-not-real"
LIB = ctypes.CDLL(None)
seen = set()


class StandIn(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        self.rfile.read(int(self.headers.get("content-length") or 0))
        sent = (self.headers.get("authorization") or "") + (self.headers.get("x-api-key") or "")
        seen.add("the made-up token" if FAKE in sent else "another credential" if sent else "no credential")
        time.sleep(1)  # so that the CLI is still there to be looked at
        self.send_response(400); self.end_headers()
        self.wfile.write(b'{"type":"error","error":{"type":"invalid_request_error","message":"stand-in"}}')
    do_GET = do_POST
    def log_message(self, *_): pass


def family(pid):
    """The process and everything it has started."""
    rows = [tuple(map(int, l.split())) for l in subprocess.run(["/bin/ps", "-axo", "pid=,ppid="], capture_output=True, text=True).stdout.splitlines()]
    found = [pid]
    for one in found: found += [p for p, parent in rows if parent == one]
    return found


def token_readable(pid):
    """None if the process could not be looked at, which is no answer."""
    text, size = ctypes.create_string_buffer(1 << 20), ctypes.c_size_t(1 << 20)
    if LIB.sysctl((ctypes.c_int * 3)(1, 49, pid), 3, text, ctypes.byref(size), None, 0) != 0: return None
    return FAKE.encode() in text.raw


def token_in_files(folder):
    return any(FAKE.encode() in open(os.path.join(at, f), "rb").read() for at, _, files in os.walk(folder) for f in files)


def turn(label, how, port):
    seen.clear()
    folder, fds = tempfile.mkdtemp(prefix="s10-cli-"), ()
    env = {"PATH": os.environ["PATH"], "HOME": folder, "CLAUDE_CONFIG_DIR": folder + "/config", "CLAUDE_CODE_MAX_RETRIES": "0",
           "ANTHROPIC_BASE_URL": f"http://127.0.0.1:{port}", "CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC": "1"}
    if how == "environment": env["CLAUDE_CODE_OAUTH_TOKEN"] = FAKE
    if how == "pipe":
        read, write = os.pipe(); os.write(write, FAKE.encode()); os.close(write)
        env["CLAUDE_CODE_OAUTH_TOKEN_FILE_DESCRIPTOR"], fds = str(read), (read,)
    cli = subprocess.Popen(["claude", "-p", "hi"], env=env, cwd=folder, pass_fds=fds, stdin=subprocess.DEVNULL,
                           stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        for fd in fds: os.close(fd)
        end = time.monotonic() + 15
        while not seen and cli.poll() is None and time.monotonic() < end: time.sleep(0.02)
        looks = [token_readable(p) for p in family(cli.pid)] if cli.poll() is None else [None]
        kept = token_in_files(folder)
    finally: cli.kill(); cli.wait(); shutil.rmtree(folder)
    answer = "yes" if True in looks else "no answer, it had ended" if looks[0] is None else f"no ({len(looks)} looked at)"
    print(f"{label}: the stand-in got {', '.join(seen) or 'no request'}; readable by another program: {answer}; written to its folder: {'yes' if kept else 'no'}")


def stopped(number, _): raise SystemExit(f"stopped by signal {number}")


for each in (signal.SIGTERM, signal.SIGHUP): signal.signal(each, stopped)
server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), StandIn)
threading.Thread(target=server.serve_forever, daemon=True).start()
print(subprocess.run(["claude", "--version"], capture_output=True, text=True).stdout.strip())
turn("token in the environment", "environment", server.server_port)
turn("token through a pipe", "pipe", server.server_port)
turn("no token", None, server.server_port)
