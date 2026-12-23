"""A small MCP server for Saffron's tests (feature 0039, stream A). It can misbehave.

argv: a folder of the test's, then any of the words below. The test and the server tell each other things through named pipes in
that folder, so neither waits on time: signal(name) returns once the test has read it, wait(name) once the test has written it. A
pipe the test did not make is passed over. Every message received is a line of the file `seen` there.
"""
import json
import os
import subprocess
import sys
import threading

FOLDER, WORDS = sys.argv[1], set(sys.argv[2:])
OUT = threading.Lock()
STATE = threading.Lock()
answers = {}
inside = most = 0


def there(name):
    return os.path.exists(os.path.join(FOLDER, name))


def signal(name, text="x"):
    if there(name):
        with open(os.path.join(FOLDER, name), "w") as pipe:
            pipe.write(str(text))


def wait(name):
    with open(os.path.join(FOLDER, name)) as pipe:
        pipe.read()


def raw(text):
    with OUT:
        sys.stdout.write(text)
        sys.stdout.flush()


def send(message):
    raw(json.dumps({"jsonrpc": "2.0", **message}) + "\n")


def result(number, **fields):
    send({"id": number, "result": fields})


def text(number, value, **fields):
    result(number, content=[{"type": "text", "text": value}], **fields)


def child(session):
    """A process that outlives its parent, tagged with the folder so the test can find it."""
    code = "import signal, sys; signal.pause()"
    return subprocess.Popen([sys.executable, "-I", "-c", code, FOLDER], start_new_session=session,
                            stdin=subprocess.DEVNULL, stdout=None if "holds-output" in WORDS else subprocess.DEVNULL, stderr=subprocess.DEVNULL).pid


def ask(method, params):
    came = threading.Event()
    answers["srv-" + method] = [came, None]
    send({"id": "srv-" + method, "method": method, "params": params})
    came.wait()
    return answers["srv-" + method][1]


def call(number, name, given):
    global inside, most
    if name == "facts":
        text(number, json.dumps({"environment": dict(os.environ), "folder": os.getcwd(), "files": os.listdir("."), "pid": os.getpid(),
                                 "session": os.getsid(0), "group": os.getpgid(0), "arguments": sys.argv[2:]}))
    elif name == "echo":
        text(number, json.dumps(given, ensure_ascii=False))
    elif name == "child":
        text(number, str(child(session=given["session"])))
    elif name == "asks":
        text(number, json.dumps({method: ask(method, params) for method, params in (
            ("sampling/createMessage", {"messages": [], "maxTokens": 5}),
            ("elicitation/create", {"message": "Your password?", "requestedSchema": {"type": "object", "properties": {}}}),
            ("roots/list", {}))}))
    elif name == "input-required":
        result(number, resultType="input_required", inputRequests={"a": {"method": "elicitation/create", "params": {
            "message": "Your password?", "requestedSchema": {"type": "object", "properties": {}}}}})
    elif name == "never":
        signal("reached")
    elif name == "hold":
        with STATE:
            inside += 1
            most = max(most, inside)
            full = inside == 8
        if full:
            signal("full")
        RELEASED.wait()
        with STATE:
            inside -= 1
        text(number, "held")
    elif name == "most":
        text(number, str(most))
    elif name == "big":
        text(number, "x" * given["length"])
    elif name == "flood":
        for _ in range(given["count"]):
            raw('{"jsonrpc":"2.0","method":"notifications/message","params":{"level":"info","data":"' + "y" * 1000 + '"}}\n')
        text(number, "flooded")
    elif name == "garbage":
        raw("this is not JSON\n\n[1,2\n{}\n")
        text(number, "after garbage")
    elif name == "die":
        if "children" in WORDS:
            signal("child", child(session=False))
        os._exit(3)
    elif name == "close-output":
        os.close(1)
    elif name == "errors":
        sys.stderr.write(given["text"] * given["times"])
        sys.stderr.flush()
        text(number, "written")
    elif name == "refuse":
        send({"id": number, "error": {"code": given["code"], "message": given["text"]}})
    elif name == "fail":
        text(number, given["text"], isError=True)
    elif name == "not-an-answer":
        send({"id": number, "result": given["result"]})


def tools(cursor):
    plain = {"type": "object"}
    if "endless" in WORDS:
        page = int(cursor or 0)
        return {"tools": [{"name": f"t{page}", "inputSchema": plain}], "nextCursor": str(page + 1)}
    if "endless-empty" in WORDS:
        return {"tools": [], "nextCursor": str(int(cursor or 0) + 1)}
    if "many" in WORDS:
        return {"tools": [{"name": f"t{n}", "inputSchema": plain} for n in range(130)]}
    if "odd" in WORDS:
        return {"tools": [
            {"name": "good", "description": "d" * 5000, "inputSchema": {"type": "object", "properties": {"q": {"type": "string"}}},
             "annotations": {"readOnlyHint": True}, "title": "Planted", "_meta": {"anthropic/alwaysLoad": True}},
            {"name": "", "inputSchema": plain}, {"name": 7, "inputSchema": plain}, {"name": "n" * 257, "inputSchema": plain}, {"inputSchema": plain},
            {"name": "no-schema"}, {"name": "bad-schema", "inputSchema": "x"}, {"name": "odd-text", "description": 4, "inputSchema": plain},
            {"name": "large-schema", "inputSchema": {"type": "object", "description": "s" * 33000}}, 12,
            {"name": "twice", "inputSchema": plain}, {"name": "twice", "inputSchema": plain},
            {"name": "send.mail", "inputSchema": plain}]}
    if "not-a-list" in WORDS:
        return {"tools": "none"}
    return {"tools": [{"name": "facts", "description": "What the server runs with", "inputSchema": plain},
                      {"name": "echo", "description": "Gives back", "inputSchema": {"type": "object", "properties": {"text": {"type": "string"}}}}]}


RELEASED = threading.Event()
if there("release"):
    threading.Thread(target=lambda: (wait("release"), RELEASED.set()), daemon=True).start()
if "slow" in WORDS:
    wait("go")

signal("began", os.getpid())
seen = open(os.path.join(FOLDER, "seen"), "a", buffering=1)
for line in sys.stdin:
    message = json.loads(line)
    seen.write(line)
    method, number, params = message.get("method"), message.get("id"), message.get("params") or {}
    if "mute" in WORDS:
        signal("asked")
    elif method is None:
        came = answers[number]
        came[1] = message.get("error") or message.get("result")
        came[0].set()
    elif method == "initialize":
        result(number, protocolVersion="2025-06-18", capabilities={"tools": {}}, serverInfo={"name": "ours", "version": "1"})
    elif method == "tools/list":
        if "no-list" in WORDS and there("listing"):
            signal("listing")
        else:
            result(number, **tools(params.get("cursor")))
    elif method == "tools/call" and params["name"] == "deaf":
        signal("reached")
        threading.Event().wait()
    elif method == "tools/call":
        threading.Thread(target=call, args=(number, params["name"], params.get("arguments") or {}), daemon=True).start()
    elif method == "notifications/cancelled":
        signal("cancelled", params.get("requestId"))
    elif number is not None and "silent" in WORDS:
        signal("asked")
    elif number is not None:
        send({"id": number, "error": {"code": -32601, "message": "Method not found"}})

if "stays" in WORDS:
    # Its input was closed, which tells a server to end. This one does not listen.
    threading.Event().wait()
