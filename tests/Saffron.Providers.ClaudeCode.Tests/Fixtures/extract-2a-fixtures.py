#!/usr/bin/env python3
"""Makes the slice 2a stream fixtures from the section 9 recordings (feature 0002).

    python3 -I tests/Saffron.Providers.ClaudeCode.Tests/Fixtures/extract-2a-fixtures.py <recordings>

<recordings> holds one folder per check run (v3, v4, v5, v9, v9r, v10, v11), each with stdout.tsv (the
milliseconds since spawn, a tab, then a line the CLI wrote) and, for runs with a work folder of their own,
the work folder the run had as its working directory. The recordings themselves are not committed: they
name the machine and, in v5, hold a CLI transcript with account ids.

Scrubbing is the slice 1 script's, plus: the run's working directory becomes the hole {{cwd}} inside every
string (so a path the agent named keeps its place relative to the folder), its parent becomes {{cwd}}/..,
and the text of the one Read that returned the CLI's own transcript (V-12) is replaced.
"""
import getpass
import json
import pathlib
import re
import sys

HERE = pathlib.Path(__file__).resolve().parent
UUID = re.compile(r"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}")
HOME = re.compile(r"/home/[^\"\s]*")
RUNTIME = re.compile(r"/(run/user|tmp)/[^\"\s]*")
IDS = re.compile(r"\b(req|msg|toolu)_01[0-9A-Za-z]{12,}")
DROPPED_KEYS = {"utilization", "surpassedThreshold", "total_cost_usd", "costUSD", "messaging_socket_path"}
TRANSCRIPT_TEXT = "[the CLI's transcript, removed from the fixture]"

# Which run makes which fixture, and the working directory it ran in, relative to <recordings>.
RUNS = {
    "tools.jsonl": ("v3", "v3/work"),
    "tools-denied.jsonl": ("v4", "v4/work"),
    "tools-protected-and-transcript.jsonl": ("v5", "v5/work"),
    "killed-after-edit.jsonl": ("v9", "v9/work"),
    "resumed-after-kill.jsonl": ("v9r", "v9/work"),
    "preflight-no-token.jsonl": ("v10", "v10/work"),
    "tool-interrupted.jsonl": ("v11", "v8/work"),
}


def scrub(value, cwd, key=None):
    if isinstance(value, dict):
        return {name: scrub(inner, cwd, name) for name, inner in value.items() if name not in DROPPED_KEYS}
    if isinstance(value, list):
        return [scrub(inner, cwd, key) for inner in value]
    if isinstance(value, str):
        if key == "session_id":
            return "{{session}}"
        if key in ("cwd", "original_cwd"):
            return "{{cwd}}"
        value = value.replace(cwd, "{{cwd}}").replace(str(pathlib.Path(cwd).parent), "{{cwd}}/..")
        value = HOME.sub("/fixture/path", value)
        # A path streamed in pieces (input_json_delta) can carry the user name without "/home/" before it.
        value = value.replace(getpass.getuser(), "fixture-user")
        value = RUNTIME.sub("/fixture/run", value)
        value = UUID.sub("00000000-0000-4000-8000-000000000000", value)
        return IDS.sub(lambda found: found.group(1) + "_fixture", value)
    return value


def transcript_read_removed(line):
    """V-12: the Read of the CLI's own transcript returned its text; only the fact that it succeeded is kept."""
    if line.get("type") != "user":
        return line
    content = line.get("message", {}).get("content", [])
    for block in content:
        text = block.get("content") if isinstance(block, dict) else None
        if isinstance(text, str) and "session-owner" in text:
            block["content"] = TRANSCRIPT_TEXT
            line["tool_use_result"] = TRANSCRIPT_TEXT
    return line


def main():
    recordings = pathlib.Path(sys.argv[1]).resolve()
    for name, (run, work) in RUNS.items():
        cwd = str(recordings / work)
        lines = []
        for raw in (recordings / run / "stdout.tsv").read_text(encoding="utf-8").splitlines():
            lines.append(transcript_read_removed(json.loads(raw.split("\t", 1)[1])))
        text = "".join(json.dumps(scrub(line, cwd), ensure_ascii=False, separators=(",", ":")) + "\n" for line in lines)
        (HERE / name).write_text(text, encoding="utf-8")
        print(f"{name}: {len(lines)} lines")


if __name__ == "__main__":
    main()
