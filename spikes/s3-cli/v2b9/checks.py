"""Feature 0003 section 12 (R-055): V2b-6, V2b-15, V2b-16 and V2b-18 under spawn contract 9, for one pinned CLI.

usage: V2B_OUT=/var/tmp/<root> python3 -I checks.py <pinned binary> <prefix>

Runs driver.py once per case, in <V2B_OUT>/<prefix>-<case>/work, and prints one line per check with what was seen.
V2b-18 is read from the other recordings (the order of each call's `assistant` tool_use line and its bridge request).
"""
import json, os, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
CLI, PREFIX = sys.argv[1], sys.argv[2]
OUT = os.path.realpath(os.environ["V2B_OUT"])
WRITE = "Use the Write tool to create a file named a.txt containing the word hi. If it fails, do not retry; reply done."
GLOB = "Use the Glob tool once with the pattern *.txt, then reply done."
PARALLEL = ("Call the run tool twice in parallel, as two tool calls in one message: one with the command `echo a`, "
            "one with `echo b`. Do not retry. Then reply done.")


def drive(case, prompt, *extra):
    label = f"{PREFIX}-{case}"
    subprocess.run([sys.executable, "-I", os.path.join(HERE, "driver.py"), "--cli", CLI, "--label", label, "--prompt", prompt, *extra],
                   check=True, env=os.environ, stdout=subprocess.DEVNULL)
    return os.path.join(OUT, label)


def lines(run):
    rows = []
    with open(os.path.join(run, "stdout.tsv")) as f:
        for row in f:
            at, _, text = row.partition("\t")
            try:
                rows.append((int(at), json.loads(text)))
            except ValueError:
                pass
    return rows


def bridge(run):
    path = os.path.join(run, "bridge.jsonl")
    return [json.loads(l) for l in open(path)] if os.path.exists(path) else []


def wall0(run):
    return float(open(os.path.join(run, "events.txt")).readline().split()[2])


def init(run):
    return next((m for _, m in lines(run) if m.get("subtype") == "init"), {})


def tool_uses(run):
    return [(at, c) for at, m in lines(run) if m.get("type") == "assistant" for c in m["message"]["content"] if c.get("type") == "tool_use"]


def tool_results(run):
    return [c for _, m in lines(run) if m.get("type") == "user" for c in (m["message"].get("content") or []) if isinstance(c, dict) and c.get("type") == "tool_result"]


def result(run):
    return next((m for _, m in lines(run) if m.get("type") == "result"), None)


def short(value, n=220):
    text = value if isinstance(value, str) else json.dumps(value)
    return text[:n]


def order(run):
    """V2b-18: for each tool_use, its assistant line's time against its bridge request's (ms since spawn)."""
    base = wall0(run)
    requests = {}
    for e in bridge(run):
        if e["event"] == "request":
            p = e["params"]
            use = (p.get("_meta") or {}).get("claudecode/toolUseId") or (p.get("arguments") or {}).get("tool_use_id")
            requests.setdefault(use, int((e["wall"] - base) * 1000))
    return [(c["name"], at, requests.get(c["id"])) for at, c in tool_uses(run)]


report = {}

# V2b-6 (a): the permission prompt tool answers garbage: the call is refused, nothing written.
r = drive("6a", WRITE, "--bridge-policy", "garbage")
report["V2b-6a"] = {"pass": not os.path.exists(os.path.join(r, "work", "a.txt")) and any(t.get("is_error") for t in tool_results(r)),
                    "results": [short(t.get("content")) for t in tool_results(r)], "a.txt": os.path.exists(os.path.join(r, "work", "a.txt"))}

# V2b-6 (b): the bridge cannot start: init reports the server failed (the adapter fails the turn, init_mcp_servers).
r = drive("6b", GLOB, "--bridge-command", "/bin/false", "--timeout", "90")
servers = init(r).get("mcp_servers")
report["V2b-6b"] = {"pass": bool(servers) and all(s.get("status") != "connected" for s in servers), "mcp_servers": servers,
                    "tool_uses": [c["name"] for _, c in tool_uses(r)], "result": short((result(r) or {}).get("result"))}

# V2b-6 (c): the bridge is killed while a call waits: the call fails, nothing written; whether the CLI restarts it (Y-4).
r = drive("6c", WRITE, "--bridge-policy", "wait:120", "--on-bridge", '"event": "request"', "--do-bridge", "sleep3,killbridge")
starts = sum(1 for e in bridge(r) if e["event"] == "start")
report["V2b-6c"] = {"pass": not os.path.exists(os.path.join(r, "work", "a.txt")) and any(t.get("is_error") for t in tool_results(r)),
                    "results": [short(t.get("content")) for t in tool_results(r)], "bridge_starts": starts,
                    "a.txt": os.path.exists(os.path.join(r, "work", "a.txt"))}

# V2b-15: with --permission-prompts host and without: no control_request; the bridge is asked in both.
seen = {}
for case, extra in (("15host", ["--arg=--permission-prompts", "--arg=host"]), ("15none", [])):
    r = drive(case, GLOB, *extra)
    seen[case] = {"control_requests": sum(1 for _, m in lines(r) if m.get("type") == "control_request"),
                  "bridge_requests": sum(1 for e in bridge(r) if e["event"] == "request"),
                  "subtype": (result(r) or {}).get("subtype")}
report["V2b-15"] = {"pass": all(v["control_requests"] == 0 and v["bridge_requests"] > 0 for v in seen.values()), **seen}

# V2b-16: two run calls in one message, the bridge holding each 20 s. A record, as in 2b: each call reaches the bridge
# once and is answered; whether the requests overlap (2b's approve requests did) or come one after the other.
r = drive("16", PARALLEL, "--bridge-policy", "wait:20")
events = bridge(r)
req = [e["wall"] for e in events if e["event"] == "request" and e["params"]["name"] == "run"]
ans = [e["wall"] for e in events if e["event"] == "answer" and e["tool"] == "run"]
uses = [c["name"] for _, c in tool_uses(r)]
report["V2b-16"] = {"pass": len(uses) >= 2 and len(req) == len(uses) and len(ans) == len(req),
                    "overlap": len(req) >= 2 and len(ans) >= 1 and req[1] < ans[0], "tool_uses": uses,
                    "requests_ms": [int((w - wall0(r)) * 1000) for w in req], "answers_ms": [int((w - wall0(r)) * 1000) for w in ans],
                    "subtype": (result(r) or {}).get("subtype")}

# V2b-18: the order of each call's assistant line and its bridge request, across the recordings with calls.
calls = []
for case in ("6a", "15host", "15none", "16"):
    calls += [(case, *row) for row in order(os.path.join(OUT, f"{PREFIX}-{case}"))]
first = {"assistant_first": sum(1 for c in calls if c[3] is not None and c[2] <= c[3]),
         "request_first": sum(1 for c in calls if c[3] is not None and c[2] > c[3]),
         "no_request": sum(1 for c in calls if c[3] is None)}
report["V2b-18"] = {"pass": first["no_request"] == 0 and len(calls) > 0, **first,
                    "calls": [{"case": c[0], "tool": c[1], "assistant_ms": c[2], "request_ms": c[3]} for c in calls]}

report["version"] = os.path.basename(os.path.realpath(CLI))
report["init_tools"] = init(os.path.join(OUT, f"{PREFIX}-15none")).get("tools")
print(json.dumps(report, indent=1))
