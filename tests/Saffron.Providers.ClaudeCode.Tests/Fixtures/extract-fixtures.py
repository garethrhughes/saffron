#!/usr/bin/env python3
"""Makes the adapter's stream fixtures from spike S3's recorded runs (feature brief 0001, section 7.4).

    python3 -I tests/Saffron.Providers.ClaudeCode.Tests/Fixtures/extract-fixtures.py

Reads spikes/s3-cli/results/*.jsonl (lines the CLI wrote are marked "<") and writes the files beside this
script. Everything that names the machine, the account or a session is scrubbed before a line is kept:
home and runtime paths, every UUID, request and message ids, and plan-utilisation figures. The session id
and the working directory become the holes {{session}} and {{cwd}}, which a test fills in.

The outputs are committed. Run this again only to add a fixture; a test fails if a committed fixture still
holds a home path or a UUID.
"""
import json
import pathlib
import re
import sys

HERE = pathlib.Path(__file__).resolve().parent
RESULTS = HERE.parents[2] / "spikes" / "s3-cli" / "results"
UUID = re.compile(r"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}")
HOME = re.compile(r"/home/[^\"\s]*")
RUNTIME = re.compile(r"/(run/user|tmp)/[^\"\s]*")
IDS = re.compile(r"\b(req|msg|toolu)_01[0-9A-Za-z]{12,}")
DROPPED_KEYS = {"utilization", "surpassedThreshold", "total_cost_usd", "costUSD"}


def cli_lines(run):
    """The JSON objects the CLI wrote in a recorded run, in order."""
    for raw in (RESULTS / f"{run}.jsonl").read_text(encoding="utf-8").splitlines():
        match = re.match(r"\s*\d+ < (\{.*)$", raw)
        if match:
            yield json.loads(match.group(1))


def scrub(value, key=None):
    if isinstance(value, dict):
        return {name: scrub(inner, name) for name, inner in value.items() if name not in DROPPED_KEYS}
    if isinstance(value, list):
        return [scrub(inner, key) for inner in value]
    if isinstance(value, str):
        if key == "session_id":
            return "{{session}}"
        if key in ("cwd", "original_cwd"):
            return "{{cwd}}"
        value = HOME.sub("/fixture/path", value)
        value = RUNTIME.sub("/fixture/run", value)
        value = UUID.sub("00000000-0000-4000-8000-000000000000", value)
        return IDS.sub(lambda found: found.group(1) + "_fixture", value)
    return value


def first_turn(run):
    """Lines up to and including the first result."""
    lines = []
    for line in cli_lines(run):
        lines.append(line)
        if line.get("type") == "result":
            break
    return lines


def write(name, lines):
    text = "".join(json.dumps(scrub(line), ensure_ascii=False, separators=(",", ":")) + "\n" for line in lines)
    (HERE / name).write_text(text, encoding="utf-8")
    print(f"{name}: {len(lines)} lines")


def is_init(line):
    return line.get("type") == "system" and line.get("subtype") == "init"


def after_init(lines):
    return [line for line in lines if not is_init(line)]


def main():
    token_run = first_turn("token-a-session")
    recorded_init = next(line for line in token_run if is_init(line))

    # init.jsonl is the init the CLI wrote under the spawn contract as built, with every variable of section
    # 4.1 set: recorded by the engine workstream with
    #   saffron-harness turn --data <folder> --no-token --message hello --record <file>
    # and made into the fixture by passing that file as this script's argument. Without the argument the
    # committed init.jsonl is left as it is.
    if len(sys.argv) > 1 and sys.argv[1] != "-":
        recorded = [json.loads(line) for line in pathlib.Path(sys.argv[1]).read_text(encoding="utf-8").splitlines() if line.startswith("{")]
        write("init.jsonl", [next(line for line in recorded if is_init(line))])

    # resume-session-missing.jsonl is everything the CLI wrote when it was asked, with no token and under the
    # same contract, to resume a session id it has no transcript for: one result line and no init. Recorded by
    # hand by the engine workstream; pass its file as the second argument ("-" as the first keeps init.jsonl).
    if len(sys.argv) > 2:
        missing = [json.loads(line) for line in pathlib.Path(sys.argv[2]).read_text(encoding="utf-8").splitlines() if line.startswith("{")]
        for line in missing:
            line["errors"] = [UUID.sub("{{session}}", error) for error in line.get("errors", [])]
        write("resume-session-missing.jsonl", missing)

    # The owner's token run in spike S3 had neither the memory variable nor the telemetry variables set: its
    # init lists a memory path and the telemetry plugin, and says analytics are on. It is kept as recorded,
    # as the init a turn must refuse.
    write("init-as-recorded-by-s3.jsonl", [recorded_init])
    write("completed.jsonl", after_init(token_run))
    write("not-logged-in.jsonl", after_init(first_turn("d10-config-dir-no-credential")))
    write("token-rejected-401.jsonl", after_init(first_turn("e3-dummy-token-hook-no-scrub")))
    write("unknown-model-404.jsonl", after_init(first_turn("x-bad-model")))

    # The usage limit arrived at the end of a long run: the rejected rate-limit line and everything after it.
    limit = list(cli_lines("b-wait-60min-heartbeat"))
    rejected = max(index for index, line in enumerate(limit) if line.get("type") == "rate_limit_event" and line["rate_limit_info"].get("status") == "rejected")
    write("usage-limit-429.jsonl", limit[rejected:])

    # An interrupt: the acknowledgement, the CLI's own "interrupted" line, and the result that ends the turn.
    interrupted = list(cli_lines("f1-interrupt"))
    acknowledged = next(index for index, line in enumerate(interrupted) if line.get("type") == "control_response")
    tail = []
    for line in interrupted[acknowledged:]:
        tail.append(line)
        if line.get("type") == "result":
            break
    write("interrupted.jsonl", tail)


if __name__ == "__main__":
    main()
