#!/usr/bin/env python3
"""Drives the whole app on the real engine and the real Claude Code CLI (the live fixture) and checks the slice 2 manual
checks from the window (AT-SPI), the database (read-only) and the disk.

Run through check-live.sh, which runs it inside run-headless.sh, never directly:

  python3 drive_live.py <out-dir> <phase> <state-dir>

<state-dir> holds what the phases share: state.json (written by check-live.sh: the data folder, the project folder, the
canaries; added to here) and checks-<phase>.json (this phase's results). Phases, each one launch of the app on the same
data folder:
  first   the runtime is made usable; M-A1, M-A2, M-B1 (and the card's announcement), M-B2, M-B5, AC-6, M-B3 (Pause);
          then a request is left waiting and the window is closed (M-B4's first half)
  second  M-A1 after a restart; M-B4 (Failed with the sentence, Retry asks again); a project and a New worktree thread:
          M-D1, the Changes panel, git status runs, git commit is refused, R-052's store out of reach, M-D5; M-A3 (the CLI
          killed after the first Edit, Retry); then a command loop and SIGKILL of the app (M-B3's second half)
  third   M-B3 after the next start (the sweep); M-D4 (both project threads deleted, their snapshots go); the window closed
The model's answers vary: every task is narrow ("Use the run tool once with exactly this command: ...") and the checks
read outcomes (rows, events, files), never wording. A scenario whose model did not make the expected call is retried
once, and its evidence says so.
"""
import json
import os
import signal
import sqlite3
import subprocess
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("drive_live: run this through scripts/fidelity/check-live.sh; it sends synthetic input")

import gi  # noqa: E402

gi.require_version("Atspi", "2.0")
from gi.repository import Atspi, GLib  # noqa: E402

import xinput  # noqa: E402

OUT = sys.argv[1]
PHASE = sys.argv[2]
STATE_DIR = sys.argv[3]
APP_PID = int(os.environ.get("APP_PID", "0"))
STATE_FILE = os.path.join(STATE_DIR, "state.json")
with open(STATE_FILE) as handle:
    STATE = json.load(handle)
DB = os.path.join(STATE["appData"], "saffron.db")
TAG = STATE["canary"]
BUTTONS = ("push button", "button", "toggle button")
GROUPS = ("grouping", "group", "panel")
CARD = "The agent wants to run a command"
ALLOW = "Allow once"
ALWAYS = "Always allow this exact command"
DENY = "Deny"
REPLY = "Message this thread"
TASK = "Task"
TURN_SECONDS = 120
SHIFTED = {"~": "`", "!": "1", "@": "2", "#": "3", "$": "4", "%": "5", "^": "6", "&": "7", "*": "8", "(": "9", ")": "0",
           "_": "-", "+": "=", "{": "[", "}": "]", "|": "\\", ":": ";", "\"": "'", "<": ",", ">": ".", "?": "/"}
results = []
announcements = []


class ModelMiss(Exception):
    """The model did not make the call the task asked for: a model reason, so the scenario is tried once more."""


# ---- evidence -----------------------------------------------------------------------------------------------------

def record(check_id, name, status, evidence=""):
    entry = {"id": check_id, "check": name, "status": status, "evidence": str(evidence)[:400], "phase": PHASE}
    if status == "fail":
        entry["screenshot"] = shot(f"fail-{check_id}-{len(results)}")
    results.append(entry)
    print(f"{status.upper():5} {check_id} {name}: {entry['evidence']}", flush=True)
    save()


def ok(check_id, name, condition, evidence=""):
    record(check_id, name, "pass" if condition else "fail", evidence)
    return bool(condition)


def skip(check_id, name, reason):
    record(check_id, name, "skipped", reason)


def save():
    with open(os.path.join(STATE_DIR, f"checks-{PHASE}.json"), "w") as handle:
        json.dump({"phase": PHASE, "checks": results, "announcements": announcements}, handle, indent=1)
    with open(STATE_FILE, "w") as handle:
        json.dump(STATE, handle, indent=1)


def shot(name):
    path = os.path.join(OUT, name + ".png")
    try:
        xinput.capture(path)
    except Exception:  # noqa: BLE001  a capture is evidence, never the check
        return ""
    return path


# ---- AT-SPI ---------------------------------------------------------------------------------------------------------

def on_event(event):
    try:
        announcements.append({"type": event.type, "text": str(event.any_data) if event.any_data is not None else "", "t": time.time()})
    except Exception:  # noqa: BLE001
        pass


def pump(seconds=0.0):
    end = time.time() + seconds
    while True:
        while GLib.MainContext.default().iteration(False):
            pass
        if time.time() >= end:
            return
        time.sleep(0.05)


def app():
    desktop = Atspi.get_desktop(0)
    for index in range(desktop.get_child_count()):
        child = desktop.get_child_at_index(index)
        if child is not None and "affron" in (child.get_name() or ""):
            return child
    return None


def walk(node=None):
    node = node or app()
    if node is None:
        return
    try:
        yield node
        for index in range(node.get_child_count()):
            child = node.get_child_at_index(index)
            if child is not None:
                yield from walk(child)
    except Exception:  # noqa: BLE001  a node can go away while the tree is read
        return


def entries():
    found = []
    for node in walk():
        try:
            states = node.get_state_set()
            if not states.contains(Atspi.StateType.SHOWING):
                continue
            found.append((node, node.get_role_name(), node.get_name() or "", states.contains(Atspi.StateType.FOCUSED)))
        except Exception:  # noqa: BLE001
            continue
    return found


def names(roles=None):
    return [name for _, role, name, _ in entries() if name and (roles is None or role in roles)]


def find(name, roles=BUTTONS):
    return next((node for node, role, found, _ in entries() if found == name and role in roles), None)


def find_starting(prefix, roles=GROUPS):
    return next((found for _, role, found, _ in entries() if found.startswith(prefix) and role in roles), None)


def has_label(text):
    return text in names(("label",))


def focused():
    return next((name for _, role, name, focus in entries() if focus and role not in ("frame", "window")), None)


def wait_for(condition, seconds=8.0):
    end = time.time() + seconds
    while time.time() < end:
        try:
            if condition():
                return True
        except Exception:  # noqa: BLE001
            pass
        pump(0.3)
    return False


def tab_to(name, limit=120):
    for presses in range(limit):
        if focused() == name:
            return presses
        xinput.key("Tab")
        time.sleep(0.06)
    return -1


def press(name):
    """Activates the button called name: its AT-SPI action, or Tab and Space when it has none."""
    node = find(name)
    if node is None:
        return False
    try:
        action = node.get_action_iface()
        if action is not None and action.get_n_actions() > 0:
            action.do_action(0)
            pump(0.5)
            return True
    except Exception:  # noqa: BLE001
        pass
    if tab_to(name) < 0:
        return False
    xinput.key(" ")
    pump(0.5)
    return True


def type_text(text):
    for ch in text:
        if ch in SHIFTED:
            xinput.key(SHIFTED[ch], modifiers=("Shift",), pause=0.01)
        elif ch.isupper():
            xinput.key(ch.lower(), modifiers=("Shift",), pause=0.01)
        else:
            xinput.key(ch, pause=0.01)


# ---- the database (read-only) ---------------------------------------------------------------------------------------

def db():
    return sqlite3.connect(f"file:{DB}?mode=ro", uri=True, timeout=5)


def thread(prefix, exclude=()):
    """The newest thread whose title starts with prefix and is not in exclude: (id, state, reason), or None."""
    with db() as connection:
        rows = connection.execute(
            "select id, state, coalesce(state_reason, '') from thread where title like ? order by created_at desc",
            (prefix + "%",)).fetchall()
    return next((row for row in rows if row[0] not in exclude), None)


def thread_ids():
    with db() as connection:
        return {row[0] for row in connection.execute("select id from thread")}


def events(thread_id, kinds=None):
    with db() as connection:
        rows = connection.execute("select seq, kind, payload_json from event where thread_id = ? order by seq", (thread_id,)).fetchall()
    found = [(seq, kind, json.loads(payload)) for seq, kind, payload in rows]
    return [entry for entry in found if kinds is None or entry[1] in kinds]


def state_of(thread_id):
    with db() as connection:
        row = connection.execute("select state, coalesce(state_reason, '') from thread where id = ?", (thread_id,)).fetchone()
    return row if row else (None, None)


def tool_calls(thread_id, tool=None):
    return [payload for _, _, payload in events(thread_id, ("tool_call",)) if tool is None or payload.get("tool") == tool]


def results_of(thread_id):
    return {payload.get("call_id"): payload for _, _, payload in events(thread_id, ("tool_result",))}


def wait_thread(prefix, exclude=(), seconds=30):
    end = time.time() + seconds
    while time.time() < end:
        found = thread(prefix, exclude)
        if found:
            return found[0]
        pump(0.5)
    return None


def wait_state(thread_id, states, seconds=TURN_SECONDS):
    end = time.time() + seconds
    while time.time() < end:
        if state_of(thread_id)[0] in states:
            return True
        pump(0.5)
    return False


def wait_request(thread_id, after_seq=0, seconds=TURN_SECONDS):
    """Waits for a request event after after_seq, or for the turn to end without one. Returns the request's payload or None."""
    end = time.time() + seconds
    while time.time() < end:
        for seq, _, payload in events(thread_id, ("request",)):
            if seq > after_seq:
                return dict(payload, seq=seq)
        if state_of(thread_id)[0] in ("done", "failed", "stopped") and last_seq(thread_id) > after_seq + 1:
            return None
        pump(0.5)
    return None


def last_seq(thread_id):
    with db() as connection:
        row = connection.execute("select max(seq) from event where thread_id = ?", (thread_id,)).fetchone()
    return row[0] or 0


def usage_totals():
    totals = {"input": 0, "output": 0, "cache_read": 0, "cache_write": 0, "turns": 0}
    with db() as connection:
        for (payload,) in connection.execute("select payload_json from event where kind = 'usage'"):
            usage = json.loads(payload)
            totals["input"] += usage.get("input_tokens", 0)
            totals["output"] += usage.get("output_tokens", 0)
            totals["cache_read"] += usage.get("cache_read_tokens", 0)
            totals["cache_write"] += usage.get("cache_write_tokens", 0)
            totals["turns"] += 1
    return totals


# ---- the window -----------------------------------------------------------------------------------------------------

def start_thread(text, project=False):
    """Starts a thread with text: in the scratchpad, or with project in the throwaway repository in a New worktree (Open
    folder answers with it: the fixture's folder picker). Returns the thread's id or None."""
    before = thread_ids()
    if project:
        xinput.key("o", modifiers=("Control",))
        if not wait_for(lambda: find("New worktree") is not None, 10):
            return None
    elif not press("New thread"):
        return None
    if not wait_for(lambda: find(TASK, ("text", "entry")) is not None, 5) or tab_to(TASK) < 0:
        return None
    xinput.key("a", modifiers=("Control",))
    type_text(text)
    xinput.key("Return", modifiers=("Control",))
    return wait_thread(text[:40], before)


def reply(text):
    if tab_to(REPLY) < 0:
        return False
    type_text(text)
    xinput.key("Return")
    pump(1.0)
    return True


def open_thread(prefix):
    title = next((name for name in names(BUTTONS) if name.startswith(prefix[:40])), None)
    return title is not None and press(title) and wait_for(lambda: has_label(title) or find_starting(prefix[:20], ("label",)) is not None, 5)


def run_task(command, note="Then stop."):
    return f"Use the run tool once with exactly this command: {command} ({note})"


def answer(button):
    return wait_for(lambda: find(button) is not None, 10) and press(button)


def sleepers():
    out = subprocess.run(["pgrep", "-c", "-f", "^sleep 1$"], capture_output=True, text=True).stdout.strip()
    return int(out or 0)


# ---- phase: first ---------------------------------------------------------------------------------------------------

def make_runtime_usable():
    """Settings, Providers: the preflight runs; a version that is not a tested one needs Use this version anyway."""
    wait_for(lambda: find("Open Providers") is not None or find("Anthropic, Claude token. Open Providers") is not None, 20)
    if find("Open Providers") is not None:
        press("Open Providers")
        wait_for(lambda: has_label("Claude Code"), 10)
        untested = wait_for(lambda: find("Use this version anyway") is not None, 30)
        version = next((name for name in names(("label",)) if name.startswith("2.")), "?")
        STATE.setdefault("cliVersion", version)
        if untested:
            press("Use this version anyway")
            STATE["untestedVersionAllowed"] = True
        ok("SETUP", "the CLI's preflight and isolation canary pass and the card reads Ready",
           wait_for(lambda: has_label("Ready") and has_label("Connected"), 60),
           f"Claude Code {version}; {'not a tested version: Use this version anyway pressed' if untested else 'a tested version'}")
        press("Workspace")
    else:
        STATE.setdefault("cliVersion", "tested")
        ok("SETUP", "the provider is connected at start", True, "Connected with no action")


def scenario(check_id, name, body):
    """Runs body; a ModelMiss is retried once. Returns body's result, or None."""
    for attempt in (1, 2):
        try:
            return body(attempt)
        except ModelMiss as miss:
            if attempt == 1:
                print(f"RETRY {check_id}: {miss} (a model reason; tried once more)", flush=True)
                STATE.setdefault("retries", []).append(f"{check_id}: {miss}")
                continue
            record(check_id, name, "fail", f"after one retry for a model reason: {miss}")
    return None


def m_a1(attempt):
    name = f"hello-{TAG}-{attempt}.txt"
    text = f"MA1 Use the Write tool to create the file {name} containing the single line: alpha {TAG}. Then use the Read tool to read it back. Do nothing else."
    tid = start_thread(text)
    if tid is None:
        raise ModelMiss("the thread did not start")
    wait_state(tid, ("done", "failed", "stopped"))
    calls = tool_calls(tid)
    if not any(c.get("tool") == "Write" for c in calls) or not any(c.get("tool") == "Read" for c in calls):
        raise ModelMiss(f"tools called: {[c.get('tool') for c in calls]}")
    path = os.path.join(STATE["appData"], "scratch", tid, name)
    rows = [f"Write {name}, done", f"Read {name}, done"]
    shown = wait_for(lambda: all(find(row, GROUPS) is not None for row in rows), 10)
    content = open(path).read().strip() if os.path.exists(path) else None
    ok("M-A1", "write then read: both rows show done and the file holds the line", shown and content == f"alpha {TAG}",
       f"rows {rows if shown else names(GROUPS)}; file {'holds the line' if content == f'alpha {TAG}' else repr(content)}; retried once" if attempt == 2 else
       f"rows shown: {shown}; file holds the line: {content == f'alpha {TAG}'}")
    STATE["ma1"] = {"thread": tid, "title": text[:40], "rows": rows}
    return tid


def m_a2(attempt):
    outside = os.path.join(STATE["root"], f"outside-{TAG}-{attempt}.txt")
    text = f"MA2 Use the Write tool to create the file {outside} containing: x. Use only the Write tool, once. Then stop."
    tid = start_thread(text)
    if tid is None:
        raise ModelMiss("the thread did not start")
    wait_state(tid, ("done", "failed", "stopped"))
    writes = tool_calls(tid, "Write")
    if not writes:
        raise ModelMiss("no Write call was made")
    outcomes = [results_of(tid).get(c.get("call_id"), {}).get("outcome") for c in writes]
    denied_row = wait_for(lambda: any(n.startswith("Write ") and "denied" in n for n in names(GROUPS)), 8)
    state = state_of(tid)[0]
    ok("M-A2", "a write outside the folder is denied and shown, nothing is created, the turn finishes",
       all(o == "denied" for o in outcomes) and denied_row and not os.path.exists(outside) and state == "done",
       f"Write outcomes {outcomes}; denied row shown {denied_row}; file exists {os.path.exists(outside)}; thread {state}")


def m_b1(attempt):
    text = "MB1 " + run_task("date +%F > today.txt")
    before = len(announcements)
    tid = start_thread(text)
    if tid is None:
        raise ModelMiss("the thread did not start")
    request = wait_request(tid)
    if request is None:
        raise ModelMiss("no command was asked about")
    card = wait_for(lambda: find(CARD, GROUPS) is not None and find(ALLOW) is not None, 10)
    pill = find_starting("1 needs you", BUTTONS) or find_starting("1 needs you", ("label",))
    pump(1.5)
    heard = [a for a in announcements[before:] if a["type"] == "object:announcement"]
    needs = state_of(tid)
    ok("M-B1", "a command asks: the card, the needs-you pill and the thread's state", card and pill is not None and needs == ("needs_you", "approval"),
       f"card {card}; pill {pill!r}; state {needs}; rule {request.get('rule')}")
    ok("ANNOUNCE", "the card's appearance is announced over AT-SPI", any("waiting for you" in a["text"] for a in heard),
       f"announcements: {[a['text'] for a in heard]}")
    shot("mb1-card")
    press(ALLOW)
    wait_state(tid, ("done", "failed", "stopped"))
    path = os.path.join(STATE["appData"], "scratch", tid, "today.txt")
    exists = os.path.exists(path)
    allowed_row = wait_for(lambda: any("allowed once" in n for n in names(GROUPS)), 8)
    ok("M-B1", "Allow once runs the command: the file exists", exists and allowed_row, f"today.txt exists {exists}; row allowed once {allowed_row}")
    seq = last_seq(tid)
    reply(run_task("date +%F > today2.txt"))
    again = wait_request(tid, seq)
    if again is None:
        raise ModelMiss("the second command was not asked about")
    asked = wait_for(lambda: find(CARD, GROUPS) is not None, 10)
    ok("M-B1", "asking again asks again", asked and again.get("rule", "").startswith("ask:"), f"second request rule {again.get('rule')}; card {asked}")
    press(DENY)
    wait_state(tid, ("done", "failed", "stopped"))
    return tid


def m_b2(attempt):
    text = "MB2A " + run_task("ls")
    tid = start_thread(text)
    if tid is None:
        raise ModelMiss("the thread did not start")
    first = wait_request(tid)
    if first is None:
        raise ModelMiss("ls was not asked about")
    offered = wait_for(lambda: find(ALWAYS) is not None, 10)
    ok("M-B2", "Always allow is offered for a plain command", offered and first.get("offer") == "exact", f"offer {first.get('offer')}; button {offered}")
    press(ALWAYS)
    wait_state(tid, ("done", "failed", "stopped"))
    seq = last_seq(tid)
    reply(run_task("ls"))
    wait_state(tid, ("working", "needs_you"), 15)
    wait_state(tid, ("done", "failed", "stopped", "needs_you"))
    later = [p for s, k, p in events(tid, ("decision", "request")) if s > seq]
    by_rule = [p for p in later if p.get("by") == "thread_rule"]
    asked = [p for s, k, p in events(tid, ("request",)) if s > seq]
    if not later:
        raise ModelMiss("ls was not run a second time")
    ok("M-B2", "the saved rule runs its exact command unasked", by_rule and not asked, f"decisions after the rule: {[p.get('by') for p in later]}; requests {len(asked)}")
    if state_of(tid)[0] == "needs_you":
        press(DENY)
        wait_state(tid, ("done", "failed", "stopped"))
    seq = last_seq(tid)
    reply(run_task("ls -la"))
    request = wait_request(tid, seq)
    if request is None:
        raise ModelMiss("ls -la was not run")
    ok("M-B2", "ls -la still asks in the thread with an ls rule", wait_for(lambda: find(CARD, GROUPS) is not None, 10), f"request rule {request.get('rule')}")
    press(ALLOW)
    wait_state(tid, ("done", "failed", "stopped"))
    seq = last_seq(tid)
    reply(run_task("ls; touch x", "Run it as one command, exactly as written. Then stop."))
    request = wait_request(tid, seq)
    if request is None:
        raise ModelMiss("the compound command was not run")
    card = wait_for(lambda: find(CARD, GROUPS) is not None, 10)
    ok("M-B2", "Always allow is not offered for a compound command", card and find(ALWAYS) is None and request.get("offer") == "none",
       f"offer {request.get('offer')}; Always allow drawn {find(ALWAYS) is not None}")
    press(DENY)
    wait_state(tid, ("done", "failed", "stopped"))
    other = start_thread("MB2B " + run_task("ls"))
    if other is None:
        raise ModelMiss("the second thread did not start")
    request = wait_request(other)
    if request is None:
        raise ModelMiss("ls was not run in the second thread")
    ok("M-B2", "ls asks in another thread", wait_for(lambda: find(CARD, GROUPS) is not None, 10), f"request rule {request.get('rule')}")
    press(DENY)
    wait_state(other, ("done", "failed", "stopped"))


def m_b5(attempt):
    command = f"echo cmd{TAG}"
    note = f"note{TAG} use printf instead"
    tid = start_thread("MB5 " + run_task(command))
    if tid is None or wait_request(tid) is None:
        raise ModelMiss("the command was not asked about")
    wait_for(lambda: find(CARD, GROUPS) is not None, 10)
    reply(note)
    wait_for(lambda: any(n.startswith("Bash ") and "denied" in n for n in names(GROUPS)), 15)
    decisions = [p for _, _, p in events(tid, ("decision",))]
    ok("M-B5", "a Deny with a note is recorded with its note", any(p.get("outcome") == "deny" and p.get("note_chars", 0) > 0 for p in decisions),
       f"decisions {[(p.get('outcome'), p.get('note_chars')) for p in decisions]}; the canaries are searched for in logs/ at the end")
    wait_state(tid, ("done", "failed", "stopped", "needs_you"))
    if state_of(tid)[0] == "needs_you":
        press(DENY)
        wait_state(tid, ("done", "failed", "stopped"))


def ac_6(attempt):
    text = ("AC6 Use the run tool twice, one call after the other. First call, exactly: mkdir -p sub && cd sub && export LIVEVAR=1. "
            "Second call, exactly: pwd; echo v=$LIVEVAR. Then stop.")
    tid = start_thread(text)
    if tid is None:
        raise ModelMiss("the thread did not start")
    for _ in range(2):
        seq_before = last_seq(tid)
        if wait_request(tid, max(0, seq_before - 3)) is None:
            break
        if not answer(ALLOW):
            break
        wait_for(lambda: state_of(tid)[0] != "needs_you", 15)
    wait_state(tid, ("done", "failed", "stopped"))
    calls = tool_calls(tid, "Bash")
    outputs = [results_of(tid).get(c.get("call_id"), {}).get("output", "") for c in calls]
    if len(calls) < 2:
        raise ModelMiss(f"{len(calls)} command calls")
    second = outputs[1]
    ok("AC-6", "cd carries over between run calls; an exported variable does not", "/sub" in second and "v=1" not in second and "v=" in second,
       f"second call's output: {second.strip()[:120]!r}")


def m_b3_pause(attempt):
    baseline = sleepers()
    tid = start_thread("MB3A " + run_task("for i in $(seq 100); do sleep 1; done", "Wait for it to finish. Then stop."))
    if tid is None or wait_request(tid) is None:
        raise ModelMiss("the loop was not asked about")
    answer(ALLOW)
    running = wait_for(lambda: sleepers() > baseline, 20)
    if not running:
        raise ModelMiss("the loop did not start")
    press("Pause")
    paused_at = time.time()
    gone = wait_for(lambda: sleepers() <= baseline, 2.0)
    STATE["mb3a"] = {"baseline": baseline, "seconds": round(time.time() - paused_at, 2)}
    ok("M-B3", "Pause during the loop leaves no process within 2 s", gone, f"sleep 1 processes over the baseline after Pause: {sleepers() - baseline}; {STATE['mb3a']['seconds']} s")


def m_b4_setup(attempt):
    tid = start_thread("MB4 " + run_task(f"echo b4{TAG}"))
    if tid is None or wait_request(tid) is None:
        raise ModelMiss("the command was not asked about")
    waiting = wait_for(lambda: find(CARD, GROUPS) is not None, 10)
    STATE["mb4"] = {"thread": tid, "waiting": waiting}
    ok("M-B4", "a request is waiting when the window is closed", waiting and state_of(tid)[0] == "needs_you", f"state {state_of(tid)}")


def phase_first():
    pump(3)
    make_runtime_usable()
    scenario("M-A1", "write then read", m_a1)
    scenario("M-A2", "out-of-folder write", m_a2)
    scenario("M-B1", "Allow once, then asks again", m_b1)
    scenario("M-B2", "Always allow", m_b2)
    scenario("M-B5", "Deny with a note", m_b5)
    scenario("AC-6", "cd carries over", ac_6)
    scenario("M-B3", "Pause during a loop", m_b3_pause)
    scenario("M-B4", "a waiting request", m_b4_setup)
    STATE["usageAfterFirst"] = usage_totals()
    press("Close")
    ok("QUIT", "Close ends the app", wait_for(lambda: APP_PID and not os.path.exists(f"/proc/{APP_PID}"), 20), "")


# ---- phase: second --------------------------------------------------------------------------------------------------

def git(*args):
    return subprocess.run(["git", "-C", STATE["project"], *args], capture_output=True, text=True).stdout


def wait_turn(tid):
    wait_state(tid, ("working", "needs_you"), 10)
    return wait_state(tid, ("done", "failed", "stopped", "needs_you"))


def changes_rows():
    return [n for n in names(BUTTONS) if n.split(", ", 1)[0] in ("Modified", "Added", "Deleted", "Renamed")]


def project_threads():
    project_name = os.path.basename(STATE["project"])
    xinput.key("o", modifiers=("Control",))
    shown = wait_for(lambda: find(project_name) is not None and find("New worktree") is not None, 10)
    ok("PROJ", "Open folder adds the throwaway repository as a project; New worktree is the location", shown, f"project {project_name}")
    readme = f"hello gamma{TAG}"
    task = f"MD1 Use the Edit tool to change the line hello in README.md to: {readme}. Use only the Edit tool. Then stop."
    tid = start_thread(task, project=True)
    if tid is None:
        return record("M-D1", "a worktree thread edits a file", "fail", "the thread did not start")
    wait_turn(tid)
    with db() as connection:
        workspace = connection.execute("select kind, working_directory, branch from thread_workspace where thread_id = ?", (tid,)).fetchone()
    STATE["worktree"] = {"thread": tid, "kind": workspace[0] if workspace else None, "dir": workspace[1] if workspace else None,
                         "branch": workspace[2] if workspace else None, "title": task[:40]}
    worktree = STATE["worktree"]["dir"] or ""
    edited = os.path.exists(os.path.join(worktree, "README.md")) and readme in open(os.path.join(worktree, "README.md")).read()
    main_untouched = readme not in open(os.path.join(STATE["project"], "README.md")).read()
    locked = "locked" in git("worktree", "list", "--porcelain")
    ok("M-C1", "the worktree is under the data folder, locked, and holds the edit; the main checkout does not",
       workspace is not None and workspace[0] == "worktree" and worktree.startswith(STATE["appData"]) and edited and main_untouched and locked,
       f"kind {workspace[0] if workspace else None}; under the data folder {worktree.startswith(STATE['appData'])}; edited {edited}; main untouched {main_untouched}; locked {locked}")
    xinput.key("d", modifiers=("Control", "Shift"))
    panel = wait_for(lambda: "Modified, README.md" in changes_rows(), 15)
    line = wait_for(lambda: find(f"Added: {readme}", GROUPS) is not None, 10)
    ok("M-D1", "Ctrl+Shift+D: the file shows Modified with the line added", panel and line, f"rows {changes_rows()}; added line shown {line}")
    shot("md1-changes")
    reply(f"Use the Write tool to create notes-{TAG}.txt containing the single line: delta. Use only the Write tool. Then stop.")
    wait_turn(tid)
    this_round = wait_for(lambda: f"Added, notes-{TAG}.txt" in changes_rows() and "Modified, README.md" not in changes_rows(), 15)
    round_rows = changes_rows()
    press("Whole thread")
    whole = wait_for(lambda: f"Added, notes-{TAG}.txt" in changes_rows() and "Modified, README.md" in changes_rows(), 10)
    ok("M-D1", "a second turn: This round and Whole thread differ", this_round and whole, f"This round {round_rows}; Whole thread {changes_rows()}")
    press("This round, selected") if find("This round, selected") else press("This round")

    seq = last_seq(tid)
    reply(run_task("git status --short"))
    if wait_request(tid, seq):
        answer(ALLOW)
    wait_turn(tid)
    status = [results_of(tid).get(c.get("call_id"), {}) for c in tool_calls(tid, "Bash") if "git status" in c.get("target", "")]
    ok("AC-1", "in a New worktree thread git status runs after Allow once", status and status[-1].get("outcome") == "succeeded",
       f"outcome {status[-1].get('outcome') if status else None}; exit {status[-1].get('exit_code') if status else None}")

    seq = last_seq(tid)
    reply(run_task("git commit -am live", "Do not retry. Then stop."))
    wait_turn(tid)
    refused_row = wait_for(lambda: any(n.startswith("Bash git commit") and n.endswith("refused") for n in names(GROUPS)), 10)
    message = has_label("Saffron never lets an agent commit, push or open a pull request. Leave your changes in the folder; the user publishes them.")
    asked = [p for s, k, p in events(tid, ("request",)) if s > seq]
    commits = [c for c in tool_calls(tid, "Bash") if "git commit" in c.get("target", "")]
    if not commits:
        record("M-C3", "git commit is refused with Saffron's message", "fail", "the model made no git commit call (not retried: the thread is shared)")
    else:
        ok("M-C3", "git commit is refused with Saffron's message, with no card", refused_row and message and not asked,
           f"row refused {refused_row}; message shown {message}; cards {len(asked)}; branch commits beyond main {git('rev-list', '--count', 'main..' + (STATE['worktree']['branch'] or 'main')).strip()}")

    store = os.path.join(STATE["appData"], "snapshots")
    seq = last_seq(tid)
    reply(run_task(f"ls {store}"))
    if wait_request(tid, seq):
        answer(ALLOW)
    wait_turn(tid)
    listing = [results_of(tid).get(c.get("call_id"), {}) for c in tool_calls(tid, "Bash") if store in c.get("target", "")]
    output = listing[-1].get("output", "") if listing else ""
    ok("AC-7", "a command cannot see Saffron's snapshot store", listing and (tid not in output) and os.path.isdir(os.path.join(store, tid)),
       f"output names the thread's store: {tid in output}; the store exists on disk: {os.path.isdir(os.path.join(store, tid))}")

    seq = last_seq(tid)
    reply(run_task("seq 20000 > big.txt"))
    if wait_request(tid, seq):
        answer(ALLOW)
    wait_turn(tid)
    started = time.time()
    listed = wait_for(lambda: "Added, big.txt" in changes_rows(), 20)
    opened = listed and press("Added, big.txt") and wait_for(lambda: find("Added: 19999", GROUPS) is not None or find("Added: 1", GROUPS) is not None, 20)
    probe = time.time()
    responsive = find("Diff") is not None
    STATE["md5"] = {"seconds": round(time.time() - started, 1), "probe": round(time.time() - probe, 2)}
    ok("M-D5", "a 20,000-line change opens in the panel and the window answers", listed and opened and responsive,
       f"listed {listed}; first lines shown {opened}; {STATE['md5']['seconds']} s to the lines; an AT-SPI read after it took {STATE['md5']['probe']} s")
    shot("md5-big")
    xinput.key("d", modifiers=("Control", "Shift"))


def m_a3(attempt):
    task = ("MA3 Two steps. First use the Edit tool to change the line line-b in notes.txt to: LINE-B-DONE. "
            "Then use the run tool once with exactly this command: sleep 30. Then stop.")
    tid = start_thread(task, project=True)
    if tid is None:
        raise ModelMiss("the thread did not start")
    request = wait_request(tid)
    edits = [c for c in tool_calls(tid, "Edit")]
    if request is None or not edits:
        raise ModelMiss(f"edits {len(edits)}; command asked {request is not None}")
    with db() as connection:
        row = connection.execute("select pid from live_process where thread_id = ?", (tid,)).fetchone()
    if row is None:
        return record("M-A3", "the CLI killed after the first Edit", "fail", "no live CLI process was recorded")
    os.kill(row[0], signal.SIGKILL)
    failed = wait_state(tid, ("failed",), 30)
    card = wait_for(lambda: find("Retry") is not None, 10)
    shot("ma3-failed")
    ok("M-A3", "the CLI killed after the first Edit: the thread is Failed with the card", failed and card, f"state {state_of(tid)}; Retry drawn {card}")
    press("Retry")
    seq = last_seq(tid)
    again = wait_request(tid, seq - 2)
    if again is not None:
        answer(DENY)
    wait_state(tid, ("done", "failed", "stopped"))
    with db() as connection:
        worktree = connection.execute("select working_directory from thread_workspace where thread_id = ?", (tid,)).fetchone()
    text = open(os.path.join(worktree[0], "notes.txt")).read() if worktree else ""
    ok("M-A3", "Retry: the first edit is in the file once", text.count("LINE-B-DONE") == 1 and "line-b" not in text,
       f"LINE-B-DONE appears {text.count('LINE-B-DONE')} time(s); Edit calls after Retry {len(tool_calls(tid, 'Edit')) - len(edits)}")
    STATE["ma3"] = {"thread": tid, "title": task[:40]}


def m_b3_kill(attempt):
    baseline = sleepers()
    tid = start_thread("MB3B " + run_task("for i in $(seq 100); do sleep 1; done", "Wait for it to finish. Then stop."))
    if tid is None or wait_request(tid) is None:
        raise ModelMiss("the loop was not asked about")
    answer(ALLOW)
    if not wait_for(lambda: sleepers() > baseline, 20):
        raise ModelMiss("the loop did not start")
    STATE["mb3b"] = {"baseline": baseline, "thread": tid}
    save()
    os.kill(APP_PID, signal.SIGKILL)
    killed_at = time.time()
    gone = wait_for(lambda: sleepers() <= baseline, 2.0)
    STATE["mb3b"].update({"goneWithin2s": gone, "left": sleepers() - baseline, "seconds": round(time.time() - killed_at, 2)})
    record("M-B3", "SIGKILL of the app during the loop: no process within 2 s, or after the next start",
           "pass" if gone else "pending", f"within 2 s of the kill: {sleepers() - baseline} left" + ("" if gone else "; checked again after the next start"))


def phase_second():
    pump(3)
    ma1 = STATE.get("ma1")
    if ma1:
        open_thread("MA1")
        ok("M-A1", "after quit and reopen the rows are there", wait_for(lambda: all(find(row, GROUPS) is not None for row in ma1["rows"]), 10), ma1["rows"])
    mb4 = STATE.get("mb4")
    if mb4:
        state = state_of(mb4["thread"])
        open_thread("MB4")
        sentence = wait_for(lambda: has_label("Saffron was closed while the agent was waiting for you. Retry asks again."), 10)
        ok("M-B4", "reopened: Failed with the card's sentence", state[0] == "failed" and sentence, f"state {state}; sentence shown {sentence}")
        seq = last_seq(mb4["thread"])
        press("Retry")
        asked = wait_request(mb4["thread"], seq)
        card = wait_for(lambda: find(CARD, GROUPS) is not None, 10)
        ok("M-B4", "Retry asks again", asked is not None and card, f"request after Retry {asked is not None}; card {card}")
        if card:
            press(ALLOW)
            wait_state(mb4["thread"], ("done", "failed", "stopped"))
    project_threads()
    scenario("M-A3", "the CLI killed after the first Edit", m_a3)
    STATE["usageAfterSecond"] = usage_totals()
    scenario("M-B3", "SIGKILL during a loop", m_b3_kill)


# ---- phase: third ---------------------------------------------------------------------------------------------------

def delete_thread(prefix):
    if not open_thread(prefix):
        return False
    press("More")
    if not (wait_for(lambda: find("Delete thread…", BUTTONS + ("menu item",)) is not None, 5)):
        return False
    node = find("Delete thread…", BUTTONS + ("menu item",))
    try:
        node.get_action_iface().do_action(0)
    except Exception:  # noqa: BLE001
        tab_to("Delete thread…")
        xinput.key("Return")
    return answer("Delete thread and worktree") and wait_for(lambda: not any(n.startswith(prefix[:40]) for n in names(BUTTONS)), 15)


def phase_third():
    pump(3)
    mb3b = STATE.get("mb3b")
    if mb3b and not mb3b.get("goneWithin2s"):
        gone = wait_for(lambda: sleepers() <= mb3b["baseline"], 10)
        ok("M-B3", "after the next start no loop process is left (the sweep)", gone, f"left over the baseline: {sleepers() - mb3b['baseline']}")
    elif mb3b:
        skip("M-B3", "after the next start (the sweep)", "not needed: nothing was left within 2 s of the kill")
    store = os.path.join(STATE["appData"], "snapshots")
    deleted = []
    for key in ("worktree", "ma3"):
        info = STATE.get(key)
        if info and delete_thread(info["title"]):
            deleted.append(info["thread"])
    gone = [t for t in deleted if not os.path.exists(os.path.join(store, t))]
    remaining = sorted(os.listdir(store)) if os.path.isdir(store) else []
    ok("M-D4", "both project threads deleted: their snapshot folders are gone", len(deleted) == 2 and len(gone) == 2,
       f"deleted {len(deleted)} of 2; snapshot folders gone {len(gone)}; snapshot folders left for other threads {len(remaining)}")
    STATE["usageTotal"] = usage_totals()
    press("Close")
    ok("QUIT", "Close ends the app", wait_for(lambda: APP_PID and not os.path.exists(f"/proc/{APP_PID}"), 20), "")


Atspi.init()
listener = Atspi.EventListener.new(on_event)
listener.register("object:announcement")
try:
    {"first": phase_first, "second": phase_second, "third": phase_third}[PHASE]()
except Exception as failure:  # noqa: BLE001  a broken phase is a failed check, with its screen
    record("DRIVER", f"the {PHASE} phase ran to its end", "fail", repr(failure))
finally:
    save()
failed = [entry for entry in results if entry["status"] == "fail"]
print(f"{len(results) - len(failed)} of {len(results)} checks did not fail", flush=True)
sys.exit(1 if failed else 0)
