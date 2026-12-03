"""Feature 0003 section 12 (R-055): a stand-in for saffron-bridge under spawn contract 9. Throwaway code.

A stdio MCP server (newline-delimited JSON-RPC) with the two tools the real bridge offers: `approve`, the permission
prompt tool, and `run`, the command tool. Nothing is ever executed: `run` answers with a fixed text. Behaviour comes from
the environment so the driver can vary it per run (as spikes/s3-cli/bridge did for contract 5):
  S3_BRIDGE_LOG     append one JSON line per event (start, request, answer, cancel, stdin-closed)
  S3_BRIDGE_POLICY  allow | deny | garbage | wait:<seconds>   (applies to both tools)
Run with python3 -I.
"""
import json, os, sys, threading, time
from datetime import datetime, timezone

LOG = os.environ.get("S3_BRIDGE_LOG")
POLICY = os.environ.get("S3_BRIDGE_POLICY", "allow")
lock = threading.Lock()


def log(entry):
    if not LOG:
        return
    entry["at"] = datetime.now(timezone.utc).isoformat()
    entry["wall"] = time.time()
    with lock:
        with open(LOG, "a") as f:
            f.write(json.dumps(entry) + "\n")


def send(msg):
    with lock:
        sys.stdout.write(json.dumps(msg) + "\n")
        sys.stdout.flush()


APPROVE_SCHEMA = {"type": "object", "properties": {"tool_name": {"type": "string"}, "input": {"type": "object"}, "tool_use_id": {"type": "string"}},
                  "required": ["tool_name", "input"]}
RUN_SCHEMA = {"type": "object", "properties": {"command": {"type": "string", "description": "The bash command to run."}, "timeout": {"type": "number"}},
              "required": ["command"]}
TOOLS = [
    {"name": "approve", "description": "Saffron permission gate (spike)", "inputSchema": APPROVE_SCHEMA},
    {"name": "run", "description": "Runs one bash command in Saffron's sandbox and returns its output.", "inputSchema": RUN_SCHEMA},
]

cancelled = set()


def answer(rid, params):
    name = params.get("name")
    args = params.get("arguments") or {}
    log({"event": "request", "id": rid, "params": params})
    policy = POLICY
    if policy.startswith("wait:"):
        end = time.monotonic() + float(policy[5:])
        while time.monotonic() < end:
            if rid in cancelled:
                log({"event": "cancelled-while-waiting", "id": rid})
                return
            time.sleep(0.05)
        policy = "allow"
    if name == "approve":
        if policy == "allow":
            text = json.dumps({"behavior": "allow", "updatedInput": args.get("input") or {}})
        elif policy == "deny":
            text = json.dumps({"behavior": "deny", "message": "Denied by the spike bridge."})
        else:
            text = "yes"
        result = {"content": [{"type": "text", "text": text}]}
    elif name == "run":
        if policy == "deny":
            result = {"content": [{"type": "text", "text": "Denied by the spike bridge."}], "isError": True}
        elif policy == "garbage":
            result = {"content": "yes"}
        else:
            result = {"content": [{"type": "text", "text": "spike-bridge: command recorded, not run"}]}
    else:
        send({"jsonrpc": "2.0", "id": rid, "error": {"code": -32602, "message": "unknown tool"}})
        return
    log({"event": "answer", "id": rid, "tool": name, "result": result})
    send({"jsonrpc": "2.0", "id": rid, "result": result})


log({"event": "start", "policy": POLICY, "pid": os.getpid()})
for line in sys.stdin:
    try:
        msg = json.loads(line)
    except ValueError:
        continue
    method = msg.get("method")
    rid = msg.get("id")
    if method == "initialize":
        send({"jsonrpc": "2.0", "id": rid, "result": {"protocolVersion": (msg.get("params") or {}).get("protocolVersion", "2025-06-18"),
                                                      "capabilities": {"tools": {}}, "serverInfo": {"name": "saffron-bridge", "version": "0.0.0-spike"}}})
    elif method == "tools/list":
        send({"jsonrpc": "2.0", "id": rid, "result": {"tools": TOOLS}})
    elif method == "tools/call":
        threading.Thread(target=answer, args=(rid, msg.get("params") or {}), daemon=True).start()
    elif method == "notifications/cancelled":
        cancelled.add((msg.get("params") or {}).get("requestId"))
        log({"event": "cancel", "params": msg.get("params")})
    elif method == "ping":
        send({"jsonrpc": "2.0", "id": rid, "result": {}})
    elif rid is not None:
        send({"jsonrpc": "2.0", "id": rid, "error": {"code": -32601, "message": "method not found"}})
log({"event": "stdin-closed"})
