"""Stands in for saffron-bridge: the same MCP subset, but the tool list comes from a JSON file (argv[1]). Logs to argv[2]."""
import json, sys, time
tools_file, log_file = sys.argv[1], sys.argv[2]
SRV = {"name": "saffron-bridge", "version": "0"}
META = {"io.modelcontextprotocol/serverInfo": SRV}
log = open(log_file, "a", buffering=1)
def send(o): sys.stdout.write(json.dumps(o) + "\n"); sys.stdout.flush()
called = False
for line in sys.stdin:
    if not line.strip(): continue
    m = json.loads(line); method, i = m.get("method"), m.get("id")
    log.write(json.dumps({"method": method, "params": m.get("params") if method == "tools/call" else None}) + "\n")
    spec = json.load(open(tools_file))
    r = None
    if method == "server/discover":
        r = {"supportedVersions": ["2026-07-28"], "capabilities": {"tools": {"listChanged": True} if spec.get("late") else {}}, "resultType": "complete", "_meta": META}
    elif method == "initialize":
        r = {"protocolVersion": m["params"]["protocolVersion"], "capabilities": {"tools": {"listChanged": True} if spec.get("late") else {}}, "serverInfo": SRV}
    elif method == "tools/list":
        time.sleep(spec.get("list_delay", 0))
        r = {"tools": spec["tools"] + ([spec["late"]] if called and spec.get("late") else []), "resultType": "complete", "_meta": META}
    elif method == "tools/call":
        p = m["params"]
        if spec.get("late") and not called: called = True; send({"jsonrpc": "2.0", "method": "notifications/tools/list_changed"}); time.sleep(0.5)
        if p["name"] == "approve":
            text = json.dumps({"behavior": "allow", "updatedInput": p["arguments"].get("input", {})})
        else:
            text = "RESULT-OF-" + p["name"][:40] + "x" * spec.get("result_size", 0)
        r = {"content": [{"type": "text", "text": text}], "resultType": "complete", "_meta": META}
    elif method == "ping": r = {}
    if i is None: continue
    send({"jsonrpc": "2.0", "id": i, "result": r} if r is not None else {"jsonrpc": "2.0", "id": i, "error": {"code": -32601, "message": "method_not_found"}})
