"""V6 (d): an MCP server that needs a token or a key, and its sign-in service, on 127.0.0.1. Prints its port. Every request is
recorded (GET /log empties the record); GET /set?name=value changes how it behaves. Test values only."""
import base64, hashlib, http.server, json, secrets, sys, threading, time, urllib.parse as U
S, LOG, CODES, CLIENTS, ACCESS, REFRESH = {}, [], {}, {}, {}, {}
META = {"io.modelcontextprotocol/serverInfo": {"name": "fake-http", "version": "1"}}
class H(http.server.BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    def log_message(self, *a): pass
    def out(self, code, body=b"", ctype="application/json", **h):
        body = body if isinstance(body, bytes) else json.dumps(body).encode()
        self.send_response(code); self.send_header("content-type", ctype); self.send_header("content-length", str(len(body)))
        for k, v in h.items(): self.send_header(k.replace("_", "-"), v)
        self.end_headers(); self.wfile.write(body)
    @property
    def base(self): return f"http://127.0.0.1:{self.server.server_port}"
    def note(self, body=""): LOG.append({"m": self.command, "path": self.path, "auth": self.headers.get("authorization"), "key": self.headers.get("x-api-key"), "body": body})
    def do_DELETE(self): self.note(); self.out(200)
    def do_GET(self):
        u = U.urlparse(self.path); q = dict(U.parse_qsl(u.query))
        if u.path == "/log": out = list(LOG); LOG.clear(); return self.out(200, out)
        if u.path == "/set": S.update(q); return self.out(200)
        if u.path == "/reset": S.clear(); LOG.clear(); return self.out(200)
        if u.path == "/expire": ACCESS.clear(); return self.out(200)
        if u.path == "/norefresh": REFRESH.clear(); return self.out(200)
        self.note()
        if u.path.startswith("/.well-known/oauth-protected-resource"): return self.out(200, {"resource": S.get("resource", self.base + "/mcp"), "authorization_servers": [S.get("as", self.base)]})
        if u.path == "/.well-known/oauth-authorization-server":
            m = {"issuer": self.base, "authorization_endpoint": S.get("authorize", self.base + "/authorize"), "token_endpoint": S.get("token", self.base + "/token"), "registration_endpoint": self.base + "/register", "response_types_supported": ["code"],
                 "token_endpoint_auth_methods_supported": ["none"], "authorization_response_iss_parameter_supported": True}
            if "nopkce" not in S: m["code_challenge_methods_supported"] = ["S256"]
            return self.out(200, m)
        if u.path == "/authorize":     # the page, with the user's yes already given
            if q["redirect_uri"] not in CLIENTS.get(q["client_id"], []): return self.out(400, {"error": "redirect_uri is not registered"})
            code = secrets.token_hex(8); CODES[code] = q
            return self.out(302, location=q["redirect_uri"] + "?" + U.urlencode({"code": code, "state": q["state"], "iss": self.base}))
        self.out(405)
    def do_POST(self):
        body = self.rfile.read(int(self.headers.get("content-length") or 0)) if self.headers.get("transfer-encoding") != "chunked" else self.chunks(); path = U.urlparse(self.path).path
        self.note(body.decode())
        if path == "/register":
            c = "client-" + secrets.token_hex(4); r = json.loads(body); CLIENTS[c] = r["redirect_uris"]
            return self.out(201, {"client_id": c, "redirect_uris": r["redirect_uris"], "token_endpoint_auth_method": "none"})
        if path == "/token":
            f = dict(U.parse_qsl(body.decode()))
            if f["grant_type"] == "refresh_token":
                if "refresh500" in S: return self.out(500)
                if REFRESH.pop(f["refresh_token"], None) != f["client_id"]: return self.out(400, {"error": "invalid_grant"})
            else:
                c = CODES.pop(f["code"], None); ch = base64.urlsafe_b64encode(hashlib.sha256(f["code_verifier"].encode()).digest()).rstrip(b"=").decode()
                if not c or c["code_challenge"] != ch or c["redirect_uri"] != f["redirect_uri"] or c["client_id"] != f["client_id"]: return self.out(400, {"error": "invalid_grant"})
            a, r = "access-" + secrets.token_hex(6), "refresh-" + secrets.token_hex(6); ACCESS[a] = 1; REFRESH[r] = f["client_id"]
            return self.out(200, {"access_token": a, "refresh_token": r, "token_type": "Bearer", "expires_in": int(S.get("expires", 3600))})
        if "redirect" in S: return self.out(307, location=S["redirect"])
        if path == "/mcp" and (self.headers.get("authorization") or "")[7:] not in ACCESS: return self.out(401, WWW_Authenticate=f'Bearer resource_metadata="{self.base}/.well-known/oauth-protected-resource/mcp"')
        m = json.loads(body); i = m.get("id"); R = lambda r: {"jsonrpc": "2.0", "id": i, "result": {"resultType": "complete", "_meta": META, **r}}
        if i is None: return self.out(202)
        if m["method"] == "server/discover": return self.out(200, R({"supportedVersions": ["2026-07-28"], "capabilities": {"tools": {}}}))
        if m["method"] == "tools/list": return self.out(200, R({"tools": [{"name": "echo", "inputSchema": {"type": "object"}}]}))
        name = m.get("params", {}).get("name")
        if name in ("bigjson", "bigsse", "wait"):
            sse = name != "bigjson"; self.send_response(200); self.send_header("content-type", "text/event-stream" if sse else "application/json"); self.send_header("connection", "close"); self.end_headers(); self.close_connection = True
            try:
                if name == "wait":
                    for _ in range(100): self.wfile.write(b": still here\n\n"); self.wfile.flush(); time.sleep(0.05)
                    LOG.append({"wait": "ran to its end"}); return
                self.wfile.write((b"data: " if sse else b"") + b'{"jsonrpc":"2.0","id":1,"result":{"x":"')
                for n in range(300): self.wfile.write(b"x" * 1_000_000)
                LOG.append({"big": "all sent"})
            except OSError: LOG.append({name: "the client closed the connection"})
            return
        self.out(200, R({"content": [{"type": "text", "text": "hello from http"}]}))
    def chunks(self):
        b = b""
        while n := int(self.rfile.readline(), 16): b += self.rfile.read(n); self.rfile.readline()
        self.rfile.readline(); return b
s = http.server.ThreadingHTTPServer(("127.0.0.1", 0), H); s.daemon_threads = True; print(s.server_port, flush=True); threading.Thread(target=s.serve_forever, daemon=True).start(); sys.stdin.read()
