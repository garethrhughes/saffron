"""Feature 0003 V2b-2 and V2b-18: per tool call, on one axis (ms since spawn): the stream_event that opens the
tool_use block, the assistant line holding the whole tool_use, the bridge's request and answer, and the
tool_result. usage: python3 -I timeline.py <run folder>"""
import json, sys, datetime, os
d = sys.argv[1]
wall0 = float(open(os.path.join(d, "events.txt")).readline().split()[2])
rows = {}
order = []
for raw in open(os.path.join(d, "stdout.tsv")):
    ms, line = raw.split("\t", 1); ms = int(ms); j = json.loads(line)
    if j.get("type") == "stream_event":
        e = j["event"]
        if e.get("type") == "content_block_start" and e["content_block"].get("type") == "tool_use":
            i = e["content_block"]["id"]; rows.setdefault(i, {})["block_start"] = ms; order.append(i)
    if j.get("type") == "assistant":
        for c in j["message"]["content"]:
            if c.get("type") == "tool_use": rows.setdefault(c["id"], {})["assistant"] = ms; rows[c["id"]]["tool"] = c["name"]
    if j.get("type") == "user":
        for c in j["message"].get("content", []):
            if isinstance(c, dict) and c.get("type") == "tool_result": rows.setdefault(c["tool_use_id"], {})["result"] = ms
bl = os.path.join(d, "bridge.jsonl")
if os.path.exists(bl):
    for line in open(bl):
        j = json.loads(line); at = datetime.datetime.fromisoformat(j["at"]).timestamp(); ms = int((at - wall0) * 1000)
        if j["event"] == "request":
            i = j["params"]["arguments"].get("tool_use_id"); r = rows.setdefault(i, {}); r.setdefault("bridge", []).append(ms)
print("tool\tblock_start\tassistant\tbridge\tresult\tassistant-before-bridge")
for i in dict.fromkeys(order + list(rows)):
    r = rows[i]; b = r.get("bridge", [None])
    print(f'{r.get("tool")}\t{r.get("block_start")}\t{r.get("assistant")}\t{",".join(map(str,b))}\t{r.get("result")}\t'
          f'{(r.get("assistant") is not None and b[0] is not None and r["assistant"] <= b[0])}')
