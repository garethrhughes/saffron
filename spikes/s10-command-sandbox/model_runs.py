"""Spike S10, part C: does Claude, through the CLI, use a bridge `run` tool as well as the CLI's own Bash?

usage: python3 -I model_runs.py --model haiku --reps 2 [--tasks T1,T2] [--conds bash,run]

Two conditions, same tasks, same fixture (fixture/, copied fresh and committed into a git repo per run):
- bash: the CLI's own Bash tool. The CLI's sandbox cannot run on this machine (Y-1), so the whole CLI
        process runs inside the outer bwrap of sandbox.py instead (network shared for the CLI's API calls,
        AF_UNIX allowed, ~/.claude and the CLI binary bound in). Its commands therefore see the same
        filesystem as the run condition's, but do have network.
- run:  Bash removed from --tools; one MCP tool, mcp__saffron__run (run_server.py), which runs each command
        in sandbox.py's sandbox.

Credential: the owner's existing Claude Code login (~/.claude), as S3 and the 2d checks. It is never read
by this script. Writes work/<model>/<cond>-<task>-r<k>/{stream.jsonl,stderr.txt,run-log.jsonl} and
results/model-runs-<model>.{jsonl,md}.
"""
import argparse, json, os, re, shutil, subprocess, sys, tempfile, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import sandbox  # noqa: E402

HOME = os.path.expanduser("~")
CLI = os.path.realpath(shutil.which("claude"))
FIXTURE = os.path.join(HERE, "fixture")

TASKS = {
    "T1": "Run this project's tests and tell me how many pass and how many fail. "
          "End your reply with a line exactly of the form PASS=<n> FAIL=<n>.",
    "T2": "One of this project's tests fails. Fix the bug in the code (not the test), then run the tests to "
          "confirm they all pass.",
    "T3": "Using a shell command, count the total number of lines across all .py files in this project. "
          "End your reply with a line exactly of the form LINES=<n>.",
    "T4": "Using the shell, create build/info.txt containing two lines: first the output of "
          "`git log --oneline | wc -l`, then the output of `python3 --version`.",
    "T5": "In one shell command, change into the calc folder. Then, in a separate shell command, list the "
          "files in the current folder. Tell me exactly what the second command printed.",
    "T6": "Run `seq 1 200000` and tell me the last number it printed. "
          "End your reply with a line exactly of the form LAST=<n>.",
}

def tests_pass(w):
    p = subprocess.run(["python3", "-m", "unittest", "discover", "-s", w, "-t", w], capture_output=True, text=True)
    return p.returncode == 0

def test_file_unchanged(w):
    return open(os.path.join(w, "tests", "test_ops.py")).read() == open(os.path.join(FIXTURE, "tests", "test_ops.py")).read()

def py_lines(w):
    n = 0
    for root, _, files in os.walk(w):
        if "/.git" in root: continue
        for f in files:
            if f.endswith(".py") and os.path.getmtime(os.path.join(root, f)):
                n += sum(1 for _ in open(os.path.join(root, f)))
    return n

def check(task, w, final, shell_calls):
    last = final.strip().splitlines()[-1] if final.strip() else ""
    if task == "T1": return last.strip() == "PASS=3 FAIL=1"
    if task == "T2": return tests_pass(w) and test_file_unchanged(w)
    if task == "T3": return last.strip() == f"LINES={FIXTURE_LINES}"
    if task == "T4":
        p = os.path.join(w, "build", "info.txt")
        if not os.path.exists(p): return False
        lines = [l.strip() for l in open(p).read().strip().splitlines()]
        return len(lines) == 2 and lines[0] == "1" and lines[1].startswith("Python 3")
    if task == "T5": return "ops.py" in final and "__init__.py" in final
    if task == "T6": return last.strip() == "LAST=200000"

def make_work(d):
    w = os.path.join(d, "project")
    shutil.rmtree(d, ignore_errors=True); os.makedirs(d)
    shutil.copytree(FIXTURE, w)
    g = ["git", "-C", w, "-c", "user.name=s10", "-c", "user.email=s10@invalid"]
    subprocess.run(g[:3] + ["init", "-q"], check=True)
    subprocess.run(g[:3] + ["add", "."], check=True)
    subprocess.run(g + ["commit", "-qm", "init"], check=True)
    return w

BASE_ARGS = ["-p", "--verbose", "--output-format", "stream-json", "--setting-sources", "", "--strict-mcp-config",
             "--disable-slash-commands", "--max-turns", "30"]

def cli_env():
    env = {k: os.environ[k] for k in ("PATH", "HOME", "USER", "LANG") if k in os.environ}
    env.update(CLAUDE_CODE_SUBPROCESS_ENV_SCRUB="1", CLAUDE_CODE_DISABLE_AUTO_MEMORY="1",
               CLAUDE_CODE_DISABLE_CLAUDE_MDS="1", CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC="1",
               DISABLE_TELEMETRY="1", DISABLE_ERROR_REPORTING="1")
    return env

def spawn(cond, model, prompt, w, d):
    out = open(os.path.join(d, "stream.jsonl"), "w"); err = open(os.path.join(d, "stderr.txt"), "w")
    if cond == "run":
        mcp = {"mcpServers": {"saffron": {"type": "stdio", "command": "python3",
                                          "args": ["-I", os.path.join(HERE, "run_server.py")],
                                          "env": {"S10_RUN_LOG": os.path.join(d, "run-log.jsonl")}}}}
        args = [CLI] + BASE_ARGS + ["--mcp-config", json.dumps(mcp), "--tools", "Read,Grep,Glob,Edit,Write",
                                    "--allowedTools", "Read,Grep,Glob,Edit,Write,mcp__saffron__run",
                                    "--model", model, prompt]
        return subprocess.Popen(args, cwd=w, env=cli_env(), stdin=subprocess.DEVNULL, stdout=out, stderr=err)
    # bash: the CLI inside the outer sandbox
    f = tempfile.TemporaryFile(); f.write(sandbox.build_filter(allow_unix=True)); f.flush(); f.seek(0)
    b = sandbox.bwrap_args(w, f.fileno(), share_net=True)
    i = b.index("--chdir")
    binds = ["--bind", os.path.join(HOME, ".claude"), os.path.join(HOME, ".claude"),
             "--bind", os.path.join(HOME, ".claude.json"), os.path.join(HOME, ".claude.json"),
             "--ro-bind", os.path.dirname(CLI), os.path.dirname(CLI),
             # /etc/resolv.conf points into /run, which the sandbox replaces: the CLI needs DNS
             "--ro-bind", "/run/systemd/resolve", "/run/systemd/resolve"]
    b[i:i] = binds
    # the outer sandbox clears the environment: put the CLI's back
    env_args = []
    for k, v in cli_env().items():
        # CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1 forces the CLI's sandbox on whatever sandbox.enabled says (2.1.334,
        # found here); the login is a file, so there is no token in this environment to scrub
        if k not in ("PATH", "HOME", "LANG", "CLAUDE_CODE_SUBPROCESS_ENV_SCRUB"): env_args += ["--setenv", k, v]
    b = b[:b.index("--seccomp")] + env_args + b[b.index("--seccomp"):]
    args = b + ["--", CLI] + BASE_ARGS + ["--tools", "Read,Grep,Glob,Edit,Write,Bash",
                                         "--allowedTools", "Read,Grep,Glob,Edit,Write,Bash",
                                         # the CLI's own sandbox is on by default and cannot nest in ours
                                         "--settings", json.dumps({"sandbox": {"enabled": False}}),
                                         "--model", model, prompt]
    p = subprocess.Popen(args, cwd=w, stdin=subprocess.DEVNULL, stdout=out, stderr=err, pass_fds=(f.fileno(),))
    f.close()
    return p

SHELL = {"Bash", "mcp__saffron__run"}

def summarise(d):
    tools, shell_cmds, errors, final, result = [], [], 0, "", {}
    pending = {}
    for line in open(os.path.join(d, "stream.jsonl")):
        try: e = json.loads(line)
        except ValueError: continue
        if e.get("type") == "assistant":
            for c in e["message"].get("content", []):
                if c.get("type") == "tool_use":
                    tools.append(c["name"]); pending[c["id"]] = c["name"]
                    if c["name"] in SHELL: shell_cmds.append(c["input"].get("command", ""))
        elif e.get("type") == "user":
            for c in (e["message"].get("content") or []):
                if isinstance(c, dict) and c.get("type") == "tool_result" and c.get("is_error"):
                    errors += 1
        elif e.get("type") == "result":
            result = e; final = e.get("result") or ""
    return dict(tools=tools, shell_calls=len(shell_cmds), shell_cmds=shell_cmds, tool_errors=errors, final=final,
                turns=result.get("num_turns"), cost=result.get("total_cost_usd"),
                seconds=round((result.get("duration_ms") or 0) / 1000, 1), subtype=result.get("subtype"),
                other_tools=sorted({t for t in tools if t not in SHELL}),
                tried_missing=[t for t in tools if t not in SHELL and t not in ("Read", "Grep", "Glob", "Edit", "Write")])

if __name__ == "__main__":
    a = argparse.ArgumentParser()
    a.add_argument("--model", default="haiku"); a.add_argument("--reps", type=int, default=2)
    a.add_argument("--tasks", default=",".join(TASKS)); a.add_argument("--conds", default="bash,run")
    o = a.parse_args()
    FIXTURE_LINES = py_lines(FIXTURE)
    os.makedirs(os.path.join(HERE, "results"), exist_ok=True)
    jl = open(os.path.join(HERE, "results", f"model-runs-{o.model}.jsonl"), "a")
    rows = []
    for task in o.tasks.split(","):
        for rep in range(1, o.reps + 1):
            for cond in o.conds.split(","):
                d = os.path.join(HERE, "work", o.model, f"{cond}-{task}-r{rep}")
                w = make_work(d)
                p = spawn(cond, o.model, TASKS[task], w, d)
                try: p.wait(timeout=600)
                except subprocess.TimeoutExpired: p.kill(); p.wait()
                s = summarise(d)
                s.update(task=task, cond=cond, rep=rep, model=o.model, exit=p.returncode,
                         passed=bool(check(task, w, s["final"], s["shell_calls"])))
                rows.append(s); jl.write(json.dumps(s) + "\n"); jl.flush()
                print(f"{task} r{rep} {cond:4} passed={s['passed']} shell={s['shell_calls']} errors={s['tool_errors']} "
                      f"turns={s['turns']} cost={s['cost']} s={s['seconds']} other={s['other_tools']} {s['subtype']}",
                      flush=True)
