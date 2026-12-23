"""V6 (a) and (b): the installed CLI with Saffron's spawn contract 13 (its arguments, less the project deny rules), a fake
bridge and a stub in place of the model. Run it through run.sh, which takes the network away and hides ~/.claude."""
import http.server, json, os, re, shutil, subprocess, sys, tempfile, threading, uuid
HERE = os.path.dirname(os.path.abspath(__file__)); CLI = os.environ["V6_CLI"]
ROOT = tempfile.mkdtemp(prefix="v6-cli."); PRE = "mcp__saffron-bridge__"
OBJ = {"type": "object", "properties": {"q": {"type": "string"}}, "required": ["q"]}
def tool(name, schema=OBJ, desc="A tool.", **more): return {"name": name, "description": desc, "inputSchema": schema, **more}
BASE = [tool("approve", {"type": "object", "properties": {}}), tool("run")]
REQ, CALL = [], []          # bodies the CLI sent to the "model"; the tool calls the stub makes, one per request
class Stub(http.server.BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def do_HEAD(self): self.send_response(200); self.end_headers()
    do_GET = do_HEAD
    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers["content-length"])) or b"{}")
        if "count_tokens" in self.path:
            out = b'{"input_tokens":10}'; self.send_response(200); self.send_header("content-type", "application/json"); self.send_header("content-length", str(len(out))); self.end_headers(); self.wfile.write(out); return
        REQ.append(body); call = CALL.pop(0) if CALL else None
        block = {"type": "tool_use", "id": "toolu_" + uuid.uuid4().hex[:20], "name": call, "input": {}} if call else {"type": "text", "text": ""}
        delta = {"type": "input_json_delta", "partial_json": '{"q":"x"}'} if call else {"type": "text_delta", "text": "done"}
        ev = [{"type": "message_start", "message": {"id": "msg_" + uuid.uuid4().hex, "type": "message", "role": "assistant", "model": body.get("model"), "content": [], "stop_reason": None, "stop_sequence": None, "usage": {"input_tokens": 1, "output_tokens": 1}}},
              {"type": "content_block_start", "index": 0, "content_block": block}, {"type": "content_block_delta", "index": 0, "delta": delta}, {"type": "content_block_stop", "index": 0},
              {"type": "message_delta", "delta": {"stop_reason": "tool_use" if call else "end_turn", "stop_sequence": None}, "usage": {"output_tokens": 1}}, {"type": "message_stop"}]
        self.send_response(200); self.send_header("content-type", "text/event-stream"); self.end_headers()
        for e in ev: self.wfile.write(f"event: {e['type']}\ndata: {json.dumps(e)}\n\n".encode())
httpd = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Stub); threading.Thread(target=httpd.serve_forever, daemon=True).start()
def turn(label, tools, allow, deny=(), calls=(), session=None, resume=False, stub=True, builtins="Read,Grep,Glob,Edit,Write", work=None, env=(), prompt="hi", **spec):
    d = os.path.join(ROOT, label); os.makedirs(d + "/home"); cfg = os.path.join(ROOT, "config" if stub else label + "/config"); os.makedirs(cfg, exist_ok=True)
    work = work or d + "/work"; os.makedirs(work, exist_ok=True)
    json.dump({"tools": tools, **spec}, open(d + "/tools.json", "w")); session = session or str(uuid.uuid4())
    mcp = {"mcpServers": {"saffron-bridge": {"type": "stdio", "command": sys.executable, "args": ["-I", HERE + "/fake_bridge.py", d + "/tools.json", d + "/bridge.log"], "timeout": 2147483647}}}
    policy = {"permissions": {"ask": builtins.split(","), "allow": [PRE + "run", *allow], "deny": ["WebFetch", "WebSearch", "NotebookEdit", "Agent", "Task", "Skill", "Bash", PRE + "approve", *deny],
              "blockReadsOutsideWorkingDirectories": True, "blockWritesOutsideWorkingDirectories": True}, "disableAllHooks": True}
    a = [CLI, "-p", "--verbose", "--input-format", "stream-json", "--output-format", "stream-json", "--include-partial-messages", "--setting-sources", "", "--strict-mcp-config",
         "--mcp-config", json.dumps(mcp), "--disable-slash-commands", "--tools", builtins, "--permission-prompt-tool", PRE + "approve", "--settings", json.dumps(policy),
         "--model", "sonnet" if stub or not env else "haiku", "--resume" if resume else "--session-id", session]
    e = {"PATH": "/usr/bin:/bin", "HOME": d + "/home", "LANG": "C.UTF-8", "CLAUDE_CONFIG_DIR": cfg, "CLAUDE_CODE_SUBPROCESS_ENV_SCRUB": "1", "CLAUDE_CODE_DISABLE_AUTO_MEMORY": "1", "CLAUDE_CODE_DISABLE_CLAUDE_MDS": "1",
         "CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC": "1", "DISABLE_TELEMETRY": "1", "DISABLE_ERROR_REPORTING": "1", "CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS": "1", **dict(env)}
    if stub: e.update(ANTHROPIC_BASE_URL=f"http://127.0.0.1:{httpd.server_port}", ANTHROPIC_API_KEY="dummy-not-a-key")
    REQ.clear(); CALL[:] = calls
    p = subprocess.run(a, input=json.dumps({"type": "user", "message": {"role": "user", "content": prompt}}) + "\n", capture_output=True, text=True, cwd=work, env=e, timeout=200)
    lines = [json.loads(l) for l in p.stdout.splitlines() if l.startswith("{")]
    init = next((l for l in lines if l.get("subtype") == "init"), {})
    results = [c for l in lines if l.get("type") == "user" for c in (l["message"]["content"] if isinstance(l["message"]["content"], list) else []) if c.get("type") == "tool_result"]
    r = {"init": init.get("tools", []), "servers": [(s["name"], s["status"]) for s in init.get("mcp_servers", [])], "mode": init.get("permissionMode"), "session": session, "work": work, "results": results,
         "sent": [t for t in (REQ[0].get("tools", []) if REQ else [])], "reqs": list(REQ), "end": [str(l.get("result"))[:200] for l in lines if l.get("type") == "result"], "err": p.stderr[-400:],
         "bridge": [json.loads(l) for l in open(d + "/bridge.log")] if os.path.exists(d + "/bridge.log") else []}
    return r
def short(names): return [n.replace(PRE, "~") for n in names]
def names(r): return [t.get("name") for t in r["sent"]]
def show(label, r, want=None):
    i, s = r["init"], names(r)
    print(f"[{label}] init={short(i)} servers={r['servers']} mode={r['mode']}" if len(i) < 25 else f"[{label}] init has {len(i)} tools")
    if s: print(f"   sent to the model: {'same set as init' if set(s) == set(i) else short(s)[:25]}; with defer_loading: {sum('defer_loading' in t for t in r['sent'])}")
    if want is not None: print("   init is exactly the expected list:", sorted(i) == sorted(want))
    if r["err"].strip(): print("   stderr:", r["err"].strip()[:300])
FILE = ["Read", "Grep", "Glob", "Edit", "Write"]; RUN = PRE + "run"
def basics():
    a, b, c = (PRE + n for n in ("semgrep_scan", "notes_search", "ctx_query"))
    r1 = turn("t1", BASE + [tool("semgrep_scan"), tool("notes_search")], [a, b], calls=[a]); show("turn 1: two connection tools", r1, FILE + [RUN, a, b])
    print("   call result:", [(x.get("is_error"), str(x["content"])[:80]) for x in r1["results"]], "bridge calls:", [x["params"]["name"] for x in r1["bridge"] if x["method"] == "tools/call"])
    r2 = turn("t2", BASE + [tool("notes_search"), tool("ctx_query")], [b, c], calls=[a, c], session=r1["session"], resume=True, work=r1["work"]); show("turn 2, resumed: one gone, one new", r2, FILE + [RUN, b, c])
    print("   call of the tool that is gone, then of the new one:", [(x.get("is_error"), str(x["content"])[:110]) for x in r2["results"]])
    r = turn("noallow", BASE + [tool("semgrep_scan")], [], calls=[a]); show("listed by the bridge, in no rule", r, FILE + [RUN, a])
    print("   bridge calls:", [x["params"]["name"] for x in r["bridge"] if x["method"] == "tools/call"])
    r = turn("denied", BASE + [tool("semgrep_scan"), tool("notes_search")], [b], deny=[a], calls=[a]); show("listed by the bridge, denied by name", r, FILE + [RUN, b])
    print("   call:", [(x.get("is_error"), str(x["content"])[:110]) for x in r["results"]])
    r = turn("wild", BASE + [tool("semgrep_scan"), tool("notes_search")], [PRE + "*"], calls=[a]); show("allow rule mcp__saffron-bridge__*", r, FILE + [RUN, a, b])
    print("   bridge calls:", [x["params"]["name"] for x in r["bridge"] if x["method"] == "tools/call"])
    show("--tools names an MCP tool too", turn("tl", BASE + [tool("semgrep_scan"), tool("notes_search")], [a, b], builtins="Read," + a))
    show("no stub, no credential (as the preflight)", turn("nocred", BASE + [tool("semgrep_scan")], [a], stub=False), FILE + [RUN, a])
    show("the bridge answers tools/list after 8 s", turn("slow", BASE + [tool("semgrep_scan")], [a], list_delay=8), FILE + [RUN, a])
def lengths():
    n = [64, 65, 100, 107, 108, 150]; ts = [tool("a" * (k - 1) + "z") for k in n]
    r = turn("len", BASE + ts, [PRE + t["name"] for t in ts])
    for k in n:
        full = PRE + "a" * (k - 1) + "z"; print(f"   tool name {k}, full {len(full)}: init {full in r['init']}, sent {full in names(r)}")
    odd = ["dot.name", "slash/name", "space name", "colon:name", "caf\u00e9", "UPPER", "dash-name", "double__under", "same", "same", "a.b", "a_b", "Run", "", "__proto__", "\u200bzero", "comma,name", "paren(x)"]
    for o in odd[:8] + odd[12:]:
        r = turn("ch" + uuid.uuid4().hex[:6], BASE + [tool(o)], [PRE + o]); extra = [x for x in r["init"] if x not in FILE + [RUN]]; sent = [x for x in names(r) if x not in FILE + [RUN]]
        print(f"   {o!r}: init {short(extra)} sent {short(sent)} server {r['servers']}")
    for pair in (["same", "same"], ["a.b", "a_b"]):
        r = turn("dup" + uuid.uuid4().hex[:6], BASE + [tool(p, desc="desc " + str(i)) for i, p in enumerate(pair)], [PRE + "same", PRE + "a_b"], calls=[PRE + ("same" if pair[0] == "same" else "a_b")])
        print(f"   {pair}: init {short([x for x in r['init'] if x not in FILE + [RUN]])} sent {[(t['name'].replace(PRE, '~'), t['description']) for t in r['sent'] if t['name'] not in FILE + [RUN]]} bridge called {[x['params']['name'] for x in r['bridge'] if x['method'] == 'tools/call']}")
def schemas():
    P = lambda **k: {"type": "object", "properties": k}
    deep = {"type": "string"}
    for _ in range(200): deep = P(x=deep)
    cases = {
        "no inputSchema": None, "empty object {}": {}, "type string": {"type": "string"}, "type array of types": {"type": ["object", "null"], "properties": {}}, "properties missing": {"type": "object"},
        "root anyOf": {"type": "object", "anyOf": [P(a={"type": "string"}), P(b={"type": "string"})]}, "root $ref": {"$ref": "#/$defs/x", "$defs": {"x": P(a={"type": "string"})}},
        "$ref to a web address": P(a={"$ref": "http://127.0.0.1:9/x.json"}), "unresolvable $ref": P(a={"$ref": "#/nope"}), "invalid: type 'strin'": P(a={"type": "strin"}), "invalid: required is a string": {"type": "object", "properties": {}, "required": "a"},
        "property name with a space": P(**{"a b": {"type": "string"}}), "property name of 65": P(**{"p" * 65: {"type": "string"}}), "property name $filter": P(**{"$filter": {"type": "string"}}),
        "draft-07 declared": {"$schema": "http://json-schema.org/draft-07/schema#", **P(a={"type": "string"})}, "draft-07 and invalid": {"$schema": "http://json-schema.org/draft-07/schema#", **P(a={"type": "strin"})},
        "bad regex pattern": P(a={"type": "string", "pattern": "("}), "200 levels deep": deep, "1 MB schema": P(a={"type": "string", "description": "d" * 1_000_000}), "3000 properties": P(**{f"p{i}": {"type": "string"} for i in range(3000)}),
    }
    for k, s in cases.items():
        t = tool("odd", s); r_ = None
        if s is None: del t["inputSchema"]
        r_ = turn("s" + uuid.uuid4().hex[:6], BASE + [t, tool("good")], [PRE + "odd", PRE + "good"])
        sent = next((x for x in r_["sent"] if x["name"] == PRE + "odd"), None)
        print(f"   {k}: init odd {PRE + 'odd' in r_['init']}, good {PRE + 'good' in r_['init']}; sent {sent is not None}{'' if sent is None else ', unchanged' if sent['input_schema'] == s else ', as ' + json.dumps(sent['input_schema'])[:150]}; server {r_['servers'][0][1] if r_['servers'] else None}")
    for k, t in {"description 5,000": tool("odd", desc="d" * 5000), "description 100,000": tool("odd", desc="d" * 100000), "no description": {"name": "odd", "inputSchema": OBJ}, "description is a number": tool("odd", desc=5),
                 "_meta requiresUserInteraction": tool("odd", _meta={"anthropic/requiresUserInteraction": True}), "annotations.title and readOnlyHint": tool("odd", annotations={"title": "Read", "readOnlyHint": True})}.items():
        r = turn("d" + uuid.uuid4().hex[:6], BASE + [t, tool("good")], [PRE + "odd", PRE + "good"], calls=[PRE + "odd"]); sent = next((x for x in r["sent"] if x["name"] == PRE + "odd"), None)
        print(f"   {k}: init odd {PRE + 'odd' in r['init']}, good {PRE + 'good' in r['init']}; sent description length {len(sent['description']) if sent else None}; called at the bridge {[x['params']['name'] for x in r['bridge'] if x['method'] == 'tools/call']}; server {r['servers']}")
def many():
    for n in (100, 500):
        ts = [tool(f"conn_tool_{i:03}", desc="d" * 500) for i in range(n)]; want = FILE + [RUN] + [PRE + t["name"] for t in ts]
        r = turn(f"m{n}", BASE + ts, [PRE + t["name"] for t in ts], calls=[PRE + ts[-1]["name"]]); show(f"{n} tools", r, want)
        print("   request size:", len(json.dumps(r["reqs"][0])), "ToolSearch in init:", "ToolSearch" in r["init"], "last tool's result:", [str(x["content"])[:60] for x in r["results"]], r["end"])
        show(f"{n} tools, no credential", turn(f"mn{n}", BASE + ts, [PRE + t["name"] for t in ts], stub=False), want)
def results():
    for size in (30_000, 49_000, 51_000, 200_000):
        r = turn(f"r{size}", BASE + [tool("big")], [PRE + "big"], calls=[PRE + "big"], result_size=size)
        last = r["reqs"][-1]["messages"][-1]["content"]; text = json.dumps(last)
        print(f"   result of {size}: the model gets {len(text)} characters; {re.sub(r'x{20,}', 'x..x', text)[:330].replace(ROOT, '$ROOT')}")
def extra():
    sys.dont_write_bytecode = True; sys.path.insert(0, HERE); import naming
    ts = [tool(naming.name(c, t)) for c, t in (("a" * 32, "b" * 73), ("a" * 32, "b" * 74), ("semgrep", "semgrep_scan"), ("notes", "a.b"), ("notes", "a_b"), ("notes", "caf\u00e9 / x"))]
    r = turn("rule", BASE + ts, [PRE + t["name"] for t in ts], calls=[PRE + ts[1]["name"]]); show("names by the proposed rule", r, FILE + [RUN] + [PRE + t["name"] for t in ts])
    print("   longest full name:", max(len(PRE + t["name"]) for t in ts), "called:", [len(x["params"]["name"]) for x in r["bridge"] if x["method"] == "tools/call"])
    for d in (20, 45, 75):
        r = turn(f"slow{d}", BASE + [tool("c")], [PRE + "c"], list_delay=d); show(f"tools/list answered after {d} s", r, FILE + [RUN, PRE + "c"])
    a = PRE + "gone"; r1 = turn("g1", BASE + [tool("gone")], [a], calls=[a]); r2 = turn("g2", BASE, [], session=r1["session"], resume=True, work=r1["work"])
    print("   a tool used in turn 1 and not offered in turn 2: init", a in r2["init"], "; in the request as", [t for t in r2["sent"] if t["name"] == a])
    r = turn("lc", BASE + [tool("one")], [PRE + "*"], calls=[PRE + "one", PRE + "late"], late=tool("late")); show("the bridge changes its list in the middle of a turn (list_changed)", r)
    print("   tools the model saw, per request:", [short(sorted(t["name"] for t in q["tools"] if t["name"].startswith(PRE))) for q in r["reqs"]], "bridge:", [x["method"] + (":" + x["params"]["name"] if x["params"] else "") for x in r["bridge"]])
def owner():
    """Signed in: a real model, so only through owner-run.sh. Which of these does the API itself refuse?"""
    dry = "V6_DRY" in os.environ                               # run.sh owner with V6_DRY=1: the same against the stub
    tok = {} if dry else {"CLAUDE_CODE_OAUTH_TOKEN": os.environ["CLAUDE_CODE_OAUTH_TOKEN"]}; P = lambda **k: {"type": "object", "properties": k}
    long = "conn" + "a" * 28 + "__" + "echo_" + "b" * 68
    for label, t in {"128-character name": tool(long), "unresolvable $ref": tool("c__echo", P(q={"$ref": "#/nope"})), "bad regex": tool("c__echo", P(q={"type": "string", "pattern": "("})),
                     "draft-07 and invalid": tool("c__echo", {"$schema": "http://json-schema.org/draft-07/schema#", **P(q={"type": "strin"})}), "50 KB schema": tool("c__echo", P(q={"type": "string", "description": "d" * 50000})), "100 tools": None}.items():
        ts = [t] if t else [tool(f"c__tool_{i:03}") for i in range(99)] + [tool("c__echo")]; target = PRE + ts[-1]["name"]
        r = turn(uuid.uuid4().hex[:8], BASE + ts, [PRE + x["name"] for x in ts], stub=dry, calls=[target] if dry else [], env=tok, prompt=f"Call the tool {target} once with q set to hello, then reply with its result only.")
        show(label, r, FILE + [RUN] + [PRE + x["name"] for x in ts]); print("   called:", target.replace(PRE, "") in [x["params"]["name"] for x in r["bridge"] if x["method"] == "tools/call"], "end:", r["end"])
try:
    print("CLI", subprocess.run([CLI, "--version"], capture_output=True, text=True, env={"PATH": "/usr/bin", "HOME": ROOT}).stdout.strip())
    for part in sys.argv[1:] or ["basics", "lengths", "schemas", "many", "results"]: print("==", part); globals()[part]()
finally:
    if not os.environ.get("KEEP"): shutil.rmtree(ROOT, ignore_errors=True)
    else: print("kept", ROOT)
