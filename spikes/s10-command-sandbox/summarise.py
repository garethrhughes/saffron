"""Spike S10, part C: table of results/model-runs-<model>.jsonl. usage: python3 -I summarise.py haiku"""
import json, os, sys
from collections import defaultdict

HERE = os.path.dirname(os.path.abspath(__file__))
model = sys.argv[1]
rows = [json.loads(l) for l in open(os.path.join(HERE, "results", f"model-runs-{model}.jsonl"))]
by = defaultdict(list)
for r in rows: by[(r["task"], r["cond"])].append(r)
tasks = sorted({r["task"] for r in rows})
def agg(rs):
    n = len(rs)
    return (sum(r["passed"] for r in rs), n, sum(r["shell_calls"] for r in rs) / n, sum(r["tool_errors"] for r in rs) / n,
            sum(r["turns"] or 0 for r in rs) / n, sum(r["seconds"] for r in rs) / n, sum(r["cost"] or 0 for r in rs))
out = [f"# S10 part C: model runs, `{model}`\n",
       "Per task and condition: tasks passed, then means per run of shell calls, tool errors (a non-zero exit "
       "counts), turns and seconds; cost is the total in USD as the CLI reports it.\n",
       "| Task | bash: passed | shell | errors | turns | s | run: passed | shell | errors | turns | s |",
       "|---|---|---|---|---|---|---|---|---|---|---|"]
tot = {"bash": [], "run": []}
for t in tasks:
    cells = [t]
    for c in ("bash", "run"):
        rs = by.get((t, c), [])
        tot[c] += rs
        if not rs: cells += ["-"] * 5; continue
        p, n, sh, er, tu, s, _ = agg(rs)
        cells += [f"{p}/{n}", f"{sh:.1f}", f"{er:.1f}", f"{tu:.1f}", f"{s:.1f}"]
    out.append("| " + " | ".join(cells) + " |")
cells = ["**All**"]
for c in ("bash", "run"):
    p, n, sh, er, tu, s, cost = agg(tot[c])
    cells += [f"**{p}/{n}**", f"{sh:.1f}", f"{er:.1f}", f"{tu:.1f}", f"{s:.1f}"]
out.append("| " + " | ".join(cells) + " |")
for c in ("bash", "run"):
    cost = sum(r["cost"] or 0 for r in tot[c])
    out.append(f"\n{c}: total cost ${cost:.4f}; tools other than the shell used: "
               f"{sorted({t for r in tot[c] for t in r['other_tools']})}; unknown tools tried: "
               f"{sorted({t for r in tot[c] for t in r['tried_missing']})}.")
out.append("\nFailed runs:\n")
for r in rows:
    if not r["passed"]:
        out.append(f"- {r['task']} r{r['rep']} {r['cond']}: final line `{(r['final'].strip().splitlines() or [''])[-1][:120]}`; "
                   f"commands: {[c[:80] for c in r['shell_cmds']]}")
text = "\n".join(out) + "\n"
open(os.path.join(HERE, "results", f"model-runs-{model}.md"), "w").write(text)
print(text)
