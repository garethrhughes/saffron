#!/usr/bin/env python3
"""Makes the slice 2b stream fixtures from the section 11 recordings (feature 0003, section 11.1).

    python3 -I tests/Saffron.Providers.ClaudeCode.Tests/Fixtures/extract-2b-fixtures.py <recordings>

<recordings> is the throwaway folder the V2b checks ran in ($HOME/saffron-v2b.*): one folder per run, made
by spikes/s3-cli/v2b/driver.py, each with stdout.tsv and its own work folder, plus v1t.in and v1t.out (the
MCP exchange between the CLI and the spike bridge, recorded with tee). The recordings themselves are not
committed: they name the machine, and strace files there hold the sandbox proxy's per-run credentials.

Scrubbing is the 2a script's (extract-2a-fixtures.py), applied with each run's work folder as {{cwd}}, then
the throwaway folder's name and its random suffix are replaced wherever a streamed fragment carries them.
"""
import json
import pathlib
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from importlib import import_module

scrub = import_module("extract-2a-fixtures").scrub  # one scrubber for both slices

HERE = pathlib.Path(__file__).resolve().parent

# fixture: (run, what it shows)
RUNS = {
    "bash-allowed-sandbox-unavailable.jsonl": "v1",   # V2b-1: allowed by the bridge; the sandbox fails (apply-seccomp)
    "bash-ask-every-call.jsonl": "v2",                # V2b-2: seven calls, each asked once
    "bash-denied.jsonl": "v3",                        # V2b-3: deny with a message
    "bash-tool-timeout.jsonl": "v4c",                 # V2b-4c: the MCP tool timeout ends a waiting request
    "bash-interrupted-while-waiting.jsonl": "v5",     # V2b-5: interrupt while the bridge waits
    "bash-garbage-answer.jsonl": "v6a",               # V2b-6a: an answer that is not {behavior}
    "bash-bridge-failed.jsonl": "v6b",                # V2b-6b: the bridge never started
    "bash-bridge-lost.jsonl": "v6c",                  # V2b-6c: the bridge killed while a request waits
    "bash-unsandboxed-requested.jsonl": "v10f2",      # V2b-10f: dangerouslyDisableSandbox in the input
    "bash-parallel.jsonl": "v16",                     # V2b-16: two calls asked concurrently
    "bash-preflight-no-token.jsonl": "v17",           # V2b-17: the preflight under the 2b contract
}


def stream(recordings, run):
    cwd = str(recordings / run / "work")
    lines = []
    for raw in (recordings / run / "stdout.tsv").read_text(encoding="utf-8").splitlines():
        lines.append(scrub(json.loads(raw.split("\t", 1)[1]), cwd))
    return lines


def mcp_exchange(recordings):
    """V2b-1: every message on the bridge's stdio, in order of direction then arrival."""
    cwd = str(recordings / "v1tee" / "work")
    lines = []
    for name, direction in (("v1t.in", "to_server"), ("v1t.out", "to_client")):
        for raw in (recordings / name).read_text(encoding="utf-8").splitlines():
            lines.append({"direction": direction, "message": scrub(json.loads(raw), cwd)})
    return lines


def write(name, lines, folder):
    text = "".join(json.dumps(line, ensure_ascii=False, separators=(",", ":")) + "\n" for line in lines)
    # A path streamed in pieces (text_delta) can carry the throwaway folder's name without the rest of the path.
    prefix, _, suffix = folder.partition(".")
    text = text.replace(folder, "fixture-folder").replace(suffix, "fixture").replace(prefix, "fixture-folder")
    (HERE / name).write_text(text, encoding="utf-8")
    print(f"{name}: {len(lines)} lines")


def main():
    recordings = pathlib.Path(sys.argv[1]).resolve()
    for name, run in RUNS.items():
        write(name, stream(recordings, run), recordings.name)
    write("bash-mcp-exchange.jsonl", mcp_exchange(recordings), recordings.name)


if __name__ == "__main__":
    main()
