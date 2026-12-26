import json, sys
from term import *
import xinput
data = sys.argv[1]
ask("bench PS1='READY> '; clear;0")
for name, cmd, stop in (("plain", f"cat {data}/plain.txt; clear", 0), ("colour", f"cat {data}/colour.txt; clear", 0),
                        ("ctrl-c", "cat" + f" {data}/colour.txt" * 20, 1200)):
    r = ask(f"bench {cmd};{stop}")
    print(VIEW, name, json.dumps(r), flush=True)
s = state(); print("cell", s["cell"], "size", s["cols"], s["rows"], "lines", s["lines"], "rss", s["rss"])
xinput.capture(OUT + "/bench.png")
