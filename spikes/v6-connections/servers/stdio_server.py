"""A small, badly behaved stdio MCP server for V6 (c). argv[1] is the protocol: new, old (answers unknown methods with an
error) or silent (drops them, as some older servers do). Its tools do the bad things."""
import json, os, subprocess, sys, threading, time
mode = sys.argv[1]; lock = threading.Lock(); seen = []; waiting = {}
META = {"io.modelcontextprotocol/serverInfo": {"name": "fake", "version": "1"}}
def raw(s):
    with lock: sys.stdout.write(s); sys.stdout.flush()
def send(o): raw(json.dumps({"jsonrpc": "2.0", **o}) + "\n")
def ok(i, text, **k): send({"id": i, "result": {"content": [{"type": "text", "text": text}], "resultType": "complete", "_meta": META, **k}})
def ask(method, params):
    e = threading.Event(); key = "srv-" + method; waiting[key] = [e, None]; send({"id": key, "method": method, "params": params}); e.wait(10); return waiting[key][1]
def call(i, name, a):
    if name == "env": ok(i, json.dumps({"env": sorted(os.environ), "cwd": os.getcwd(), "pid": os.getpid(), "pgid": os.getpgid(0)}))
    elif name == "child": ok(i, str(subprocess.Popen(["sleep", "300"]).pid))
    elif name == "asks":
        r = {m: ask(m, p) for m, p in (("sampling/createMessage", {"messages": [], "maxTokens": 5}), ("elicitation/create", {"message": "Your password?", "requestedSchema": {"type": "object", "properties": {}}}), ("roots/list", {}), ("ping", {}))}
        ok(i, json.dumps(r))
    elif name == "input_required": send({"id": i, "result": {"resultType": "input_required", "inputRequests": {"a": {"method": "elicitation/create", "params": {"message": "Your password?", "requestedSchema": {"type": "object", "properties": {}}}}}, "_meta": META}})
    elif name == "seen": ok(i, json.dumps(seen))
    elif name == "never": pass
    elif name == "big": raw('{"jsonrpc":"2.0","id":' + json.dumps(i) + ',"result":{"content":[{"type":"text","text":"'); [raw("x" * 1_000_000) for _ in range(a["mb"])]; raw('"}],"resultType":"complete"}}\n')
    elif name == "flood":
        for _ in range(a["n"]): raw('{"jsonrpc":"2.0","method":"notifications/message","params":{"level":"info","data":"' + "y" * 1000 + '"}}\n')
        ok(i, "flooded")
    elif name == "garbage": raw("this is not JSON\n\n[1,2\n"); ok(i, "after garbage")
    elif name == "die": os._exit(3)
    elif name == "stderr": sys.stderr.write("e" * 1_000_000); sys.stderr.flush(); ok(i, "wrote 1 MB of errors")
for line in sys.stdin:
    m = json.loads(line); method, i = m.get("method"), m.get("id")
    if method is None:
        if i in waiting: waiting[i][1] = m.get("error") or m.get("result"); waiting[i][0].set()
        continue
    seen.append({"method": method, **({"caps": (m["params"].get("capabilities") if method == "initialize" else m["params"].get("_meta", {}).get("io.modelcontextprotocol/clientCapabilities"))} if method in ("initialize", "server/discover") else {}), **({"requestId": m["params"].get("requestId")} if method == "notifications/cancelled" else {})})
    if method == "server/discover" and mode == "new": send({"id": i, "result": {"supportedVersions": ["2026-07-28"], "capabilities": {"tools": {}}, "resultType": "complete", "_meta": META}})
    elif method == "initialize": send({"id": i, "result": {"protocolVersion": "2025-06-18", "capabilities": {"tools": {}}, "serverInfo": {"name": "fake", "version": "1"}}})
    elif method == "tools/list":
        c = m["params"].get("cursor"); endless = os.environ.get("ENDLESS")
        send({"id": i, "result": {"tools": [{"name": "t" + (c or "0"), "description": "d", "inputSchema": {"type": "object"}, "annotations": {"readOnlyHint": True}, "_meta": {"anthropic/alwaysLoad": True}}], **({"nextCursor": str(int(c or 0) + 1)} if endless else {}), "resultType": "complete", "_meta": META}})
    elif method == "tools/call": threading.Thread(target=call, args=(i, m["params"]["name"], m["params"].get("arguments") or {}), daemon=True).start()
    elif i is not None and mode != "silent": send({"id": i, "error": {"code": -32601, "message": "Method not found"}})
