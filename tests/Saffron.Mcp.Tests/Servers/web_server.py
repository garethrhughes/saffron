"""A small MCP server on the web for Saffron's drives (feature 0042), on this computer only: http on 127.0.0.1, never another address.

argv: a folder of the drive's. Its port is written to the file `port` there, and what comes in to the file `web`: a line for each connection, with its
first bytes, so that a key that was sent in any form would be there; and a line for each message, with its method.
"""
import http.server
import json
import os
import sys

FOLDER = sys.argv[1]
SEEN = open(os.path.join(FOLDER, "web"), "a", buffering=1)
TOOLS = [{"name": "search", "description": "Finds pages.", "inputSchema": {"type": "object"}, "annotations": {"readOnlyHint": True}},
         {"name": "send.mail", "description": "Sends one.", "inputSchema": {"type": "object"}}]


class Handler(http.server.BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def parse_request(self):
        SEEN.write(json.dumps({"line": self.raw_requestline.decode("latin-1")}) + "\n")
        return super().parse_request()

    def do_POST(self):
        body = self.rfile.read(int(self.headers["Content-Length"]))
        message = json.loads(body)
        method, number = message.get("method"), message.get("id")
        SEEN.write(json.dumps({"method": method, "headers": dict(self.headers), "body": body.decode()}) + "\n")
        if number is None:
            self.answer(202, None)
        elif method == "initialize":
            self.answer(200, {"jsonrpc": "2.0", "id": number, "result": {"protocolVersion": "2025-06-18", "capabilities": {"tools": {}}, "serverInfo": {"name": "web", "version": "1"}}})
        elif method == "tools/list":
            self.answer(200, {"jsonrpc": "2.0", "id": number, "result": {"tools": TOOLS}})
        else:
            self.answer(200, {"jsonrpc": "2.0", "id": number, "error": {"code": -32601, "message": "Method not found"}})

    def do_DELETE(self):
        self.answer(405, None)

    do_GET = do_DELETE

    def answer(self, status, value):
        data = b"" if value is None else json.dumps(value).encode()
        self.send_response(status)
        if data:
            self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def log_message(self, *_):
        pass


SERVER = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler)
with open(os.path.join(FOLDER, "new-port"), "w") as port:
    port.write(str(SERVER.server_port))
os.replace(os.path.join(FOLDER, "new-port"), os.path.join(FOLDER, "port"))
SERVER.serve_forever()
