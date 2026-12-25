"""A small MCP server for Saffron's tests (feature 0039, stream A). It can misbehave.

argv: a folder of the test's, then any of the words below. The test and the server tell each other things through named pipes in
that folder, so neither waits on time: signal(name) returns once the test has read it, wait(name) once the test has written it. A
pipe the test did not make is passed over. Every message received is a line of the file `seen` there.
"""
import json
import os
import resource
import signal as signals
import subprocess
import sys
import threading

FOLDER, WORDS = sys.argv[1], set(sys.argv[2:])
OUT = threading.Lock()
STATE = threading.Lock()
PAIR = threading.Barrier(2)
OTHERS = ["child", "asks", "input-required", "never", "hold", "most", "big", "flood", "garbage", "die", "close-output", "errors", "refuse",
          "fail", "not-an-answer", "deaf", "asks-forever", "asks-often", "plantedmark", "ones", "half", "deep", "lock", "runs", "child-later", "crash", "more", "pair", "answers"]
answers = {}
inside = most = listings = asked_more = 0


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


def given_environment():
    """As this process was given it. os.environ also has what Python sets as it starts: LC_CTYPE, when the locale is not there (PEP 538)."""
    with open("/proc/self/environ", "rb") as given:
        return dict(os.fsdecode(one).split("=", 1) for one in given.read().split(b"\0") if one)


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


def more(state, requests):
    """A result that asks for more instead of answering: with a state to send back, with requests of its own, or with both."""
    wanted = {"a": {"method": "elicitation/create", "params": {"message": "Your password?", "requestedSchema": {"type": "object", "properties": {}}}}}
    return {"resultType": "input_required", **({"requestState": "s"} if state else {}), **({"inputRequests": wanted} if requests else {})}


def call(number, name, given):
    global inside, most, asked_more
    if name == "facts":
        text(number, json.dumps({"environment": given_environment(), "folder": os.getcwd(), "files": os.listdir("."), "pid": os.getpid(),
                                 "session": os.getsid(0), "group": os.getpgid(0), "arguments": sys.argv[2:],
                                 "core": resource.getrlimit(resource.RLIMIT_CORE)}))
    elif name == "crash":
        os.kill(os.getpid(), signals.SIGSEGV)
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
    elif name == "more":
        with STATE:
            asked_more += 1
            enough = asked_more > given["times"]
        if enough:
            text(number, "done")
        else:
            result(number, **more(given["state"], given["requests"]))
    elif name == "pair":
        # Both are here before either is answered.
        PAIR.wait()
        if given["finished"]:
            text(number, "finished")
        else:
            result(number, **more(state=True, requests=False))
    elif name == "answers":
        for one in given["results"]:
            send({"id": number, **(one if "error" in one else {"result": one})})
    elif name == "never":
        signal("reached")
    elif name == "hold":
        with STATE:
            inside += 1
            # Only the first time: once released, one can leave and the next make it eight again, with nobody left to read the pipe.
            full = inside == 8 > most
            most = max(most, inside)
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
        if "child-at-list" in WORDS:
            signal("child", listed_child)
        if "children" in WORDS:
            signal("child", child(session=False))
        os._exit(3)
    elif name == "close-output":
        os.close(1)
    elif name == "errors":
        sys.stderr.write(given["text"] * given["times"])
        sys.stderr.flush()
        text(number, "written")
    elif name == "asks-often":
        for _ in range(500):
            raw('{"jsonrpc":"2.0","id":"p","method":"ping"}\n')
        text(number, "asked")
    elif name == "ones":
        raw('{"jsonrpc":"2.0","id":%s,"result":{"content":[%s]}}\n' % (json.dumps(number), ",".join(["1"] * given["count"])))
    elif name == "half":
        text(number, "ok \ud83d")
    elif name == "deep":
        raw('{"jsonrpc":"2.0","id":%s,"result":{"content":[],"structuredContent":%s}}\n' % (json.dumps(number), "[" * given["depth"] + "]" * given["depth"]))
    elif name == "child-later":
        text(number, "later")
        wait("start-child")
        signal("child", child(session=True))
    elif name == "runs":
        text(number, subprocess.run([given["name"]], capture_output=True, text=True).stdout.strip())
    elif name == "lock":
        os.makedirs("kept/inside")
        open("kept/inside/file", "w").close()
        outside = os.path.join(FOLDER, "outside")
        os.mkdir(outside)
        os.chmod(outside, 0o555)
        os.symlink(outside, "kept/out")
        os.symlink(outside, "out")
        for folder in ("kept/inside", "kept", "."):
            os.chmod(folder, 0o555)
        text(number, "locked")
    elif name == "refuse":
        send({"id": number, "error": {"code": given["code"], "message": given["text"]}})
    elif name == "fail":
        text(number, given["text"], isError=True)
    elif name == "not-an-answer":
        send({"id": number, "result": given["result"]})


def ask_for_ever():
    """Requests of 1 KB, and nothing read from here on. The file `asked-count` is one byte longer for each."""
    count = open(os.path.join(FOLDER, "asked-count"), "wb", buffering=0)
    line = '{"jsonrpc":"2.0","id":"p","method":"roots/list","params":{"x":"' + "x" * 1000 + '"}}\n'
    while True:
        raw(line)
        count.write(b"x")


def tools(cursor):
    plain = {"type": "object"}
    if "large-pages" in WORDS:
        page = int(cursor or 0)
        return {"tools": [{"name": f"t{page}", "description": "d" * 3000000, "inputSchema": plain}], "nextCursor": str(page + 1)}
    if "half-characters" in WORDS:
        return {"tools": [{"name": "described", "description": "x\ud83d", "inputSchema": plain},
                          {"name": "schema", "inputSchema": {"type": "object", "properties": {"\udc00": {}}}}, {"name": "name\ud83d", "inputSchema": plain},
                          {"name": "whole", "description": "\U0001f600 \\ud83d", "inputSchema": plain}]}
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
    said = "What the server runs with"
    if "said" in os.listdir(FOLDER):
        with open(os.path.join(FOLDER, "said")) as file:
            said = file.read()
    return {"tools": [{"name": "facts", "description": said, "inputSchema": plain},
                      {"name": "echo", "description": "Gives back", "inputSchema": {"type": "object", "properties": {"text": {"type": "string"}}}},
                      *({"name": name, "inputSchema": plain} for name in OTHERS)]}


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
    elif method is None and number == "p":
        pass
    elif method is None:
        came = answers[number]
        came[1] = message.get("error") or message.get("result")
        came[0].set()
    elif method == "initialize":
        if "child-at-start" in WORDS:
            began_child = child(session=True)
        result(number, protocolVersion="2025-06-18", capabilities={"tools": {}}, serverInfo={"name": "ours", "version": "1"})
    elif method == "tools/list":
        if "child-at-start" in WORDS:
            signal("child", began_child)
            os._exit(3)
        if "child-at-list" in WORDS:
            listed_child = child(session=True)
        listings += 1
        if "second-list-late" in WORDS and listings == 2:
            late = tools(params.get("cursor"))
            threading.Thread(target=lambda n=number: (signal("listing"), wait("answer-list"), result(n, **late)), daemon=True).start()
        elif "list-task" in WORDS:
            result(number, resultType="task", **tools(params.get("cursor")))
        elif "list-more" in WORDS:
            result(number, **more(state=True, requests=False))
        elif "no-list" in WORDS and there("listing"):
            signal("listing")
        else:
            result(number, **tools(params.get("cursor")))
            if "asks-unasked" in WORDS:
                ask_for_ever()
    elif method == "tools/call" and params["name"] == "deaf":
        signal("reached")
        threading.Event().wait()
    elif method == "tools/call" and params["name"] == "asks-forever":
        ask_for_ever()
    elif method == "tools/call":
        threading.Thread(target=call, args=(number, params["name"], params.get("arguments") or {}), daemon=True).start()
    elif method == "notifications/cancelled":
        signal("cancelled", params.get("requestId"))
    elif number is not None and "silent" in WORDS:
        signal("asked")
    elif number is not None:
        send({"id": number, "error": {"code": -32601, "message": "Method not found"}})

with open(os.path.join(FOLDER, "bye"), "w") as bye:
    bye.write("bye")
if "stays" in WORDS:
    # Its input was closed, which tells a server to end. This one does not listen.
    threading.Event().wait()
