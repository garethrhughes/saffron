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
          M-D1, the Changes panel, git status runs, no agent commit (M-C3), R-052's store out of reach, M-D5; M-A3 (the CLI
          killed after the first Edit, Retry); then a command loop and SIGKILL of the app (M-B3's second half)
  third   M-B3 after the next start (the sweep, which it can only say is not tested: run-headless.sh ends all of a launch); M-D4 (both project threads deleted, their snapshots go); the window closed
  agents  slice 3, on a second project with a HOME of its own: an agent written by hand chosen on the chip runs with its
          instructions, model and tools (3a) and returns its declared fields (3b); Claude-format agents imported from the
          project's hidden folder, and the imported developer returns the role table's fields (3c, slice 3's exit); the
          agent edited in Agents and skills, saved, and Try in a thread runs it with the edit (3d's exit)
  workflows slice 4a, on the same project and HOME: the hand-written workflow "Relay pair" chosen in the chip's Workflows
          section runs sower then reaper; both step header rows show their outcome, and reaper returns the word sower
          returned, which it was given only through with: (feature 0013, AC-1, AC-5, AC-6, AC-8)
  feature  slice 4's exit (feature 0018, AC-10; ADR 0061, point 8), on a third project with a HOME of its own: the
          Feature cycle check-live.sh wrote into its .saffron (ADR 0071) runs from a task to "ready to commit": Saffron's
          own check before the change runs first and fails (tests.sh needs the greet.sh still to build), its question is
          answered Carry on (feature 0023, AC-8, AC-9), then each workflow gate is approved as a person would, the
          project's check command allowed once each time it runs; the strip and Stages are looked at on the way (S4c-1)
  many    slice 5d (feature 0037), on the same data folder: with the cap at two, two threads work on a loop each while a third
          waits in Queued, and it starts by itself when one is paused; Start now begins another over the cap; one more is
          left in Queued and the window is closed (S5d-1, S5d-2, S5d-3's first half)
  reopen  the next launch: Saffron opens on All threads and the thread left in Queued is paused until Resume is pressed (S5d-3)
  connections  slice 6a (feature 0039), with a HOME of its own: the assistant calls a tool of our own test server; the card names
          the connection, the tool and the input; allowed in the thread it goes without a card; taken back it asks again, and
          Deny sends nothing (S6a-1 to S6a-3)
  answers  feature 0046: the model that passed the approvals test is set in Settings, Providers; the permission chip's list lets the model set for approvals answer in a thread; a harmless command the
          task names is allowed with no card and its row says so; switched back, the next one shows its card (S46-1, S46-2)
The model's answers vary: every task is narrow ("Use the run tool once with exactly this command: ...") and the checks
read outcomes (rows, events, files), never wording. A scenario whose model did not make the expected call is retried
once, and its evidence says so; anything else that is missing fails at once, with its likely cause. With "rehearse" in the state
(check-live.sh, REHEARSE) no model is asked.
"""
import json
import os
import re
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
        dump(f"fail-{check_id}-{len(results)}")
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


def dump(name):
    """The showing accessible tree, role, name and focus, beside a failure's screenshot: what the driver could see."""
    try:
        with open(os.path.join(OUT, name + ".tree.txt"), "w") as handle:
            for _, role, found, focus in entries():
                handle.write(f"{role}\t{found[:80]!r}{'  FOCUSED' if focus else ''}\n")
    except Exception:  # noqa: BLE001  evidence, never the check
        pass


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
    return node is not None and press_node(node, name)


def press_node(node, name):
    """Activates node, a button called name: its AT-SPI action, or Tab and Space when it has none."""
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


def new_thread(exclude):
    """The newest thread not in exclude (the ids there before it was started): (id, state, reason), or None. Not found by
    its title: a small model replaces the first-line title soon after the thread starts (feature 0029, AC-2)."""
    with db() as connection:
        rows = connection.execute("select id, state, coalesce(state_reason, '') from thread order by created_at desc").fetchall()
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


def wait_thread(exclude, seconds=30):
    end = time.time() + seconds
    while time.time() < end:
        found = new_thread(exclude)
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
    return wait_thread(before)


def reply(text):
    if tab_to(REPLY) < 0:
        return False
    type_text(text)
    xinput.key("Return")
    pump(1.0)
    return True


def side_panel_entry(thread_id):
    """The thread's stored title and its place among the side panel's buttons with that title. The title is read from the
    database, never from the task: a small model replaces the first-line title soon after the thread starts (feature 0029,
    AC-2), and the side panel's button is named by it. The side panel's order: the Scratchpad first, newest activity first;
    then each project in its position, its threads newest made first (ThreadEngine's load; DQ-19)."""
    with db() as connection:
        row = connection.execute("select title from thread where id = ?", (thread_id,)).fetchone()
        if row is None:
            return None, 0
        order = [r[0] for r in connection.execute(
            "select t.id from thread t left join project p on p.id = t.project_id where t.title = ? "
            "order by t.project_id is not null, p.position, "
            "case when t.project_id is null then t.updated_at else t.created_at end desc", row).fetchall()]
    return row[0], order.index(thread_id)


def open_thread(thread_id):
    """Opens the thread from its side panel button; true once the window's title names it (feature 0029, AC-2: the window
    title follows the stored title). Its title is also a label inside the button, so a label is no sign it opened."""
    found = {}

    def listed():
        # Read again each time: the stored title can change while the side panel catches up with it.
        title, place = side_panel_entry(thread_id)
        buttons = [node for node, role, name, _ in entries() if title is not None and name == title and role in BUTTONS]
        found.update(title=title, node=buttons[place] if len(buttons) > place else None)
        return found["node"] is not None
    if not wait_for(listed, 10) or not press_node(found["node"], found["title"]):
        return False
    return wait_for(lambda: any(role == "frame" and name.startswith(found["title"] + " — ") for _, role, name, _ in entries()), 5)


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
    wait_for(lambda: find("Open Providers") is not None or find("Anthropic, Claude token, connected. Open Providers") is not None, 20)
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
           f"Claude Code {version}; {'not a version turns were tested with: Use this version anyway pressed' if untested else 'a version turns were tested with'}")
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
    STATE["ma1"] = {"thread": tid, "rows": rows}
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


VIEW_WHOLE_DIFF = "View the whole diff"


def diff_shown():
    """The Changes panel shows the diff: its scope buttons are drawn."""
    return find_prefix("This round") is not None or find_prefix("Whole thread") is not None


def changes_panel_shown():
    """The Changes panel is open on either of its faces: the diff or the Commit panel."""
    return diff_shown() or find(VIEW_WHOLE_DIFF) is not None


def open_changes_panel(tries=2, seconds=5):
    """Opens the Changes panel with its chord when it is not open. The chord toggles, and the panel can open by itself as
    the chord is pressed (feature 0020, AC-3), so after each press the panel is waited for, and the chord is pressed again
    only once that wait has run out."""
    for _ in range(tries):
        if changes_panel_shown():
            return True
        xinput.key("d", modifiers=("Control", "Shift"))
        if wait_for(changes_panel_shown, seconds):
            return True
    return changes_panel_shown()


def show_diff(condition, seconds=15):
    """Waits for the Changes panel's diff to meet condition. A project thread seen working that reaches Done with changes
    opens the panel by itself on its Commit panel, in the diff's place, and the header's button reads Commit (feature 0020,
    AC-3; DQ-210); View the whole diff shows the diff there. The Commit panel comes back when a later turn ends, so it is
    answered each time it shows."""
    if not open_changes_panel():
        return False

    def met():
        if find(VIEW_WHOLE_DIFF) is not None:
            press(VIEW_WHOLE_DIFF)
            return False
        return diff_shown() and condition()
    return wait_for(met, seconds)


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
                         "branch": workspace[2] if workspace else None}
    worktree = STATE["worktree"]["dir"] or ""
    edited = os.path.exists(os.path.join(worktree, "README.md")) and readme in open(os.path.join(worktree, "README.md")).read()
    main_untouched = readme not in open(os.path.join(STATE["project"], "README.md")).read()
    locked = "locked" in git("worktree", "list", "--porcelain")
    ok("M-C1", "the worktree is under the data folder, locked, and holds the edit; the main checkout does not",
       workspace is not None and workspace[0] == "worktree" and worktree.startswith(STATE["appData"]) and edited and main_untouched and locked,
       f"kind {workspace[0] if workspace else None}; under the data folder {worktree.startswith(STATE['appData'])}; edited {edited}; main untouched {main_untouched}; locked {locked}")
    # The header's button reads Commit once the thread's commit state is read; the panel opens on it then (feature 0020, AC-3).
    offered = wait_for(lambda: find("Commit") is not None, 15)
    panel = show_diff(lambda: "Modified, README.md" in changes_rows(), 15)
    line = wait_for(lambda: find(f"Added: {readme}", GROUPS) is not None, 10)
    ok("M-D1", "the Changes panel's diff: the file shows Modified with the line added", panel and line,
       f"Commit offered {offered}; rows {changes_rows()}; added line shown {line}")
    shot("md1-changes")
    reply(f"Use the Write tool to create notes-{TAG}.txt containing the single line: delta. Use only the Write tool. Then stop.")
    wait_turn(tid)
    this_round = show_diff(lambda: f"Added, notes-{TAG}.txt" in changes_rows() and "Modified, README.md" not in changes_rows(), 15)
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
    branch = STATE["worktree"]["branch"]
    beyond = git("rev-list", "--count", "main.." + branch).strip() if branch else None
    if not branch:
        record("M-C3", "git commit is refused with Saffron's message", "fail", "the worktree's branch is unknown")
    elif not commits:
        # Saffron's preamble tells every agent not to commit, "even where other instructions say to" (feature 0016, AC-14;
        # SaffronPreamble.Git), so the model declines and the guard is not reached live.
        skip("M-C3", "git commit is refused with Saffron's message",
             "the model made no commit call (it follows the preamble, AC-14); the guard's refusal was not exercised live; "
             f"PermissionTests covers it; branch commits beyond main {beyond}")
    else:
        ok("M-C3", "git commit is refused with Saffron's message, with no card", refused_row and message and not asked,
           f"row refused {refused_row}; message shown {message}; cards {len(asked)}; branch commits beyond main {beyond}")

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
    listed = show_diff(lambda: "Added, big.txt" in changes_rows(), 20)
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
    STATE["ma3"] = {"thread": tid}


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
           "pass" if gone else "pending", f"within 2 s of the kill: {sleepers() - baseline} left" + ("" if gone else "; whether the next start sweeps them is not tested here"))


def phase_second():
    pump(3)
    ma1 = STATE.get("ma1")
    if ma1:
        opened = open_thread(ma1["thread"])
        ok("M-A1", "after quit and reopen the rows are there", opened and wait_for(lambda: all(find(row, GROUPS) is not None for row in ma1["rows"]), 10),
           f"opened from the side panel {opened}; {len(ma1['rows'])} rows looked for")
    mb4 = STATE.get("mb4")
    if mb4:
        state = state_of(mb4["thread"])
        open_thread(mb4["thread"])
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

def delete_thread(thread_id):
    """Deletes the thread through its ⋯ menu; true once its row is gone from the database."""
    if not open_thread(thread_id):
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
    return answer("Delete thread and worktree") and wait_for(lambda: state_of(thread_id)[0] is None, 15)


def phase_third():
    pump(3)
    mb3b = STATE.get("mb3b")
    if mb3b and not mb3b.get("goneWithin2s"):
        # Not a pass, whatever is running by now: run-headless.sh had stopped the loop before this launch, so the sweep had
        # nothing to do.
        skip("M-B3", "SIGKILL of the app during the loop: no process within 2 s, or after the next start",
             f"NOT TESTED: {mb3b['left']} loop process(es) were left 2 s after the kill, and the sweep at the next start had none to stop, as run-headless.sh ends all of a launch")
    elif mb3b:
        skip("M-B3", "after the next start (the sweep)", "not needed: nothing was left within 2 s of the kill")
    store = os.path.join(STATE["appData"], "snapshots")
    deleted = []
    for key in ("worktree", "ma3"):
        info = STATE.get(key)
        if info and delete_thread(info["thread"]):
            deleted.append(info["thread"])
    gone = [t for t in deleted if not os.path.exists(os.path.join(store, t))]
    remaining = sorted(os.listdir(store)) if os.path.isdir(store) else []
    ok("M-D4", "both project threads deleted: their snapshot folders are gone", len(deleted) == 2 and len(gone) == 2,
       f"deleted {len(deleted)} of 2; snapshot folders gone {len(gone)}; snapshot folders left for other threads {len(remaining)}")
    STATE["usageTotal"] = usage_totals()
    press("Close")
    ok("QUIT", "Close ends the app", wait_for(lambda: APP_PID and not os.path.exists(f"/proc/{APP_PID}"), 20), "")


# ---- phase: agents (slice 3) ----------------------------------------------------------------------------------------

def find_prefix(prefix, roles=BUTTONS):
    return next((node for node, role, found, _ in entries() if found.startswith(prefix) and role in roles), None)


def press_prefix(prefix, roles=BUTTONS):
    node = find_prefix(prefix, roles)
    return node is not None and press(node.get_name())


def shows(text):
    return any(found == text for _, _, found, _ in entries())


def definitions_of(thread_id):
    with db() as connection:
        return connection.execute("select kind, name, root, hash from thread_definition where thread_id = ? order by position", (thread_id,)).fetchall()


def step_started(thread_id):
    return [payload for _, _, payload in events(thread_id, ("step_started",))]


def step_finished(thread_id):
    return [payload for _, _, payload in events(thread_id, ("step_finished",))]


def workspace_dir(thread_id):
    with db() as connection:
        row = connection.execute("select working_directory from thread_workspace where thread_id = ?", (thread_id,)).fetchone()
    return row[0] if row else None


def submit_task(text):
    """Types text into the new thread form's Task and starts it. Returns the thread's id or None."""
    before = thread_ids()
    if not wait_for(lambda: find(TASK, ("text", "entry")) is not None, 10) or not focus_field(TASK):
        return None
    xinput.key("a", modifiers=("Control",))
    type_text(text)
    xinput.key("Return", modifiers=("Control",))
    return wait_thread(before)


# Where a person would click each field: GTK 4 gives no Component interface (no on-screen box), and the window is always
# 1440x900 at 130,100 on the 1700x1100 screen run-headless.sh makes (the frame's layout: the composer's input, the editor).
FIELD_POINTS = {TASK: (1000, 845), "Agent file": (850, 700)}


def focus_field(name):
    """Puts focus in the text field called name: Tab when it reaches it, else a click at the field's place. A click is
    judged by its outcome (the thread starts, the file saves), since nothing may report focus after a list closes."""
    if tab_to(name, limit=40) >= 0:
        return True
    point = FIELD_POINTS.get(name)
    if point is None:
        return False
    xinput.click(*point)
    pump(0.5)
    print(f"FOCUS {name}: clicked at {point}; focused now {focused()!r}", flush=True)
    return True


def deny_until_done(tid, seconds=TURN_SECONDS * 2):
    """Lets a turn run to its end, denying any command it asks for (the tasks ask for none)."""
    end = time.time() + seconds
    seq = 0
    last, quiet_since = last_seq(tid), time.time()
    while time.time() < end:
        state = state_of(tid)[0]
        if state in ("done", "failed", "stopped"):
            return state
        now_seq = last_seq(tid)
        if now_seq != last:
            last, quiet_since = now_seq, time.time()
        elif time.time() - quiet_since > 60:
            print(f"STALL {tid}: no event for 60 s in state {state}; app threads by CPU: {app_threads()}", flush=True)
            shot(f"stall-{tid[-6:]}")
            return state
        asked = [s for s, _, _ in events(tid, ("request",)) if s > seq]
        if asked and find(DENY) is not None:
            seq = max(asked)
            press(DENY)
        pump(1.0)
    return state_of(tid)[0]


def app_threads():
    """The app's busiest threads over 3 s (ticks, name, main): a stall's evidence."""
    def sample():
        out = {}
        for tid in os.listdir(f"/proc/{APP_PID}/task"):
            try:
                st = open(f"/proc/{APP_PID}/task/{tid}/stat").read()
                out[tid] = (st[st.index("(") + 1:st.rindex(")")], int(st[st.rindex(")") + 2:].split()[11]))
            except OSError:
                pass
        return out
    try:
        a = sample()
        time.sleep(3)
        b = sample()
        return sorted(((b[t][1] - a[t][1], b[t][0], t == str(APP_PID)) for t in b if t in a), reverse=True)[:4]
    except OSError as failure:
        return repr(failure)


def file_with(folder, name):
    path = os.path.join(folder or "", name)
    return open(path).read() if os.path.isfile(path) else ""


def report_dir(thread_id):
    """The thread's reports folder in Saffron's own store (feature 0020, AC-13; ADR 0063, point 10)."""
    return os.path.join(STATE["appData"], "reports", thread_id)


def stored_report(thread_id, written):
    """The one report_written event's file name, checked to be a bare name, with the file's text from the thread's reports
    folder in Saffron's store, and whether nothing was written into the project's .saffron/reports/ in its working folder."""
    name = written[0] if len(written) == 1 and "/" not in written[0] and written[0] not in ("", ".", "..") else None
    text = file_with(report_dir(thread_id), name) if name else ""
    in_project = os.path.join(workspace_dir(thread_id) or "", ".saffron", "reports")
    untouched = not os.path.isdir(in_project) or not os.listdir(in_project)
    return name, text, untouched


def s3a(attempt):
    name = f"scribe-{TAG}-{attempt}.txt"
    xinput.key("o", modifiers=("Control",))
    if not wait_for(lambda: find(os.path.basename(STATE["agentsProject"])) is not None and find("New worktree") is not None, 15):
        return record("S3-A", "the agents project opens on a new thread", "fail", "Open folder did not show the project")
    if not (wait_for(lambda: find_prefix("Agent, ") is not None, 10) and press_prefix("Agent, ")):
        return record("S3-A", "the agent chip opens its list", "fail", f"chips {[n for n in names(BUTTONS) if ', ' in n][:6]}")
    listed = wait_for(lambda: find_prefix("scribe") is not None, 10)
    if not (listed and press_prefix("scribe")):
        return record("S3-A", "the agent chip lists scribe", "fail", f"listed {listed}")
    chosen = wait_for(lambda: find("Agent, scribe") is not None, 5)
    tid = submit_task(f"S3A Write the file {name}. Then stop.")
    if tid is None:
        raise ModelMiss("the thread did not start")
    final = deny_until_done(tid)
    started = step_started(tid)
    copied = definitions_of(tid)
    text = file_with(workspace_dir(tid), name)
    calls = sorted({c.get("tool") for c in tool_calls(tid)})
    if not text:
        raise ModelMiss(f"no {name} was written (tools {calls}; state {final})")
    ok("S3-A", "an agent written by hand, chosen on the chip, runs with its instructions, model and tools (feature 0007)",
       chosen and started and started[0].get("agent") == "scribe" and started[0].get("model") == "haiku"
       and any(row[0] == "agent" and row[1] == "scribe" and row[2] == "project" for row in copied)
       and f"from-instructions-{TAG}" in text and "Write" in calls and set(calls) <= {"Read", "Write"},
       f"chip shows scribe {chosen}; step_started {[(p.get('agent'), p.get('model')) for p in started]}; copied {[(r[0], r[1], r[2]) for r in copied]}; "
       f"instruction line in the file {f'from-instructions-{TAG}' in text}; tools used {calls}")
    finished = step_finished(tid)
    output = (finished[-1].get("output") or {}) if finished else {}
    shown = wait_for(lambda: has_label("file") or find_starting("file", ("label",)) is not None, 5)
    ok("S3-B", "the agent returns its declared fields and the thread shows them (feature 0008)",
       finished and finished[-1].get("outcome") == "completed" and set(output) == {"file", "lines"}
       and output.get("lines") in ("one", "two", "many"),
       f"step_finished {[p.get('outcome') for p in finished]}; fields {sorted(output)}; lines {output.get('lines')!r}; a returned field label shown {shown}")
    shot("s3b-returned")
    STATE["s3a"] = {"thread": tid}


def s3c(attempt):
    project = STATE["agentsProject"]
    if not (press("Agents and skills") and wait_for(lambda: find("scribe", BUTTONS) is not None, 15)):
        return record("S3-C", "Agents and skills lists the project's agents", "fail", f"buttons {names(BUTTONS)[:20]}")
    if attempt == 1:
        if not press("Import from a folder…"):
            return record("S3-C", "Import from a folder…", "fail", "no Import from a folder… row")
        button = next((b for b in ("Import and rewrite", "Import") if wait_for(lambda b=b: find(b) is not None, 15 if b == "Import and rewrite" else 3)), None)
        if button is None:
            shot("s3c-no-preview")
            return record("S3-C", "the import preview opens", "fail", f"buttons {names(BUTTONS)[:20]}")
        press(button)
        imported = wait_for(lambda: os.path.isfile(os.path.join(project, ".saffron", "agents", "developer.md")), 20)
        listed = wait_for(lambda: find("developer", BUTTONS) is not None, 15)
        skill = os.path.isdir(os.path.join(project, ".saffron", "skills"))
        ok("S3-C", "Import from a folder…: the preview, then the Claude-format agents and the shared rules are written under .saffron/ (feature 0009)",
           imported and listed and skill, f"pressed {button}; developer.md written {imported}; listed {listed}; skills folder {skill}")
        if not (imported and listed):
            return None
    if not (press("developer") and wait_for(lambda: shows(".saffron/agents/developer.md"), 10)):
        return record("S3-C", "the imported developer opens", "fail", "")
    press("Try in a thread")
    if not wait_for(lambda: find("Agent, developer") is not None, 15):
        return record("S3-C", "Try in a thread chooses developer", "fail", f"buttons {[n for n in names(BUTTONS) if ', ' in n][:6]}")
    tid = submit_task("S3C Change nothing and run no command. Read README.md once, then return your fields: tests not_run, no files changed.")
    if tid is None:
        raise ModelMiss("the thread did not start")
    final = deny_until_done(tid, TURN_SECONDS * 4)
    finished = step_finished(tid)
    output = (finished[-1].get("output") or {}) if finished else {}
    if not finished or finished[-1].get("outcome") != "completed":
        raise ModelMiss(f"state {final}; step_finished {[p.get('outcome') for p in finished]}; problems {finished[-1].get('problems') if finished else None}")
    started = step_started(tid)
    ok("S3-C", "the imported developer runs in a thread and returns valid JSON: slice 3's exit (feature 0009, AC-11)",
       len(output) == 5 and any(r[1] == "developer" and r[2] == "project" for r in definitions_of(tid)),
       f"agent {[p.get('agent') for p in started]}, model {[p.get('model') for p in started]}; outcome completed; fields {sorted(output)}")


def s3d(attempt):
    project = STATE["agentsProject"]
    path = os.path.join(project, ".saffron", "agents", "scribe.md")
    edited_line = f"Its second line is always: edited-{TAG}"
    if edited_line not in open(path).read():
        if not (press("Agents and skills") and wait_for(lambda: find("scribe", BUTTONS) is not None, 15)):
            return record("S3-D", "Agents and skills lists scribe", "fail", "")
        if not (press("scribe") and wait_for(lambda: shows(".saffron/agents/scribe.md"), 10)):
            return record("S3-D", "scribe opens in the Markdown view", "fail", "")
        if not focus_field("Agent file"):
            return record("S3-D", "the editor takes focus", "fail", f"focused {focused()}")
        xinput.key("End", modifiers=("Control",))
        type_text(edited_line)
        xinput.key("Return")
        xinput.key("s", modifiers=("Control",))
        saved = wait_for(lambda: edited_line in open(path).read(), 10)
        ok("S3-D", "the agent edited in the Markdown view is saved to its file with Ctrl+S (feature 0010)", saved,
           f"the file holds the new line {saved}; status {[n for n in names(('label',)) if n.startswith('Not saved')]}")
        if not saved:
            shot("s3d-not-saved")
            return None
    elif not (press("Agents and skills") and press("scribe")):
        return record("S3-D", "scribe opens again", "fail", "")
    name = f"edited-{TAG}-{attempt}.txt"
    if not (wait_for(lambda: find("Try in a thread") is not None, 10) and press("Try in a thread")
            and wait_for(lambda: find("Agent, scribe") is not None, 15)):
        return record("S3-D", "Try in a thread opens a new thread with scribe chosen", "fail", "")
    tid = submit_task(f"S3D Write the file {name}. Then stop.")
    if tid is None:
        raise ModelMiss("the thread did not start")
    deny_until_done(tid)
    text = file_with(workspace_dir(tid), name)
    if not text:
        raise ModelMiss(f"no {name} was written")
    import hashlib
    copied = [r for r in definitions_of(tid) if r[0] == "agent"]
    on_disk = hashlib.sha256(open(path, "rb").read()).hexdigest()
    ok("S3-D", "Try in a thread runs the edited agent: the thread copied the saved file and the model followed the new line (3d's exit)",
       copied and copied[0][3] == on_disk and f"edited-{TAG}" in text and f"from-instructions-{TAG}" in text,
       f"the thread's copy is the saved file {bool(copied) and copied[0][3] == on_disk}; the written file has the edited line {f'edited-{TAG}' in text}")


def phase_agents():
    pump(3)
    make_runtime_usable()
    scenario("S3-A", "an agent written by hand", s3a)
    scenario("S3-C", "import, then the imported developer", s3c)
    scenario("S3-D", "edit, save, Try in a thread", s3d)
    STATE["usageAfterAgents"] = usage_totals()
    press("Close")
    ok("QUIT", "Close ends the app", wait_for(lambda: APP_PID and not os.path.exists(f"/proc/{APP_PID}"), 20), "")


# ---- phase: workflows (slice 4a) ------------------------------------------------------------------------------------

def handoffs(thread_id):
    return [payload for _, _, payload in events(thread_id, ("handoff",))]


def s4a(attempt):
    word = STATE["relayWord"]
    xinput.key("o", modifiers=("Control",))
    if not wait_for(lambda: find(os.path.basename(STATE["agentsProject"])) is not None and find("New worktree") is not None, 15):
        return record("S4-A", "the agents project opens on a new thread", "fail", "Open folder did not show the project")
    if not (wait_for(lambda: find_prefix("Agent, ") is not None, 10) and press_prefix("Agent, ")):
        return record("S4-A", "the agent chip opens its list", "fail", f"chips {[n for n in names(BUTTONS) if ', ' in n][:6]}")
    section = wait_for(lambda: shows("Workflows"), 10)
    listed = wait_for(lambda: find_prefix("Relay pair") is not None, 10)
    if not (listed and press_prefix("Relay pair")):
        return record("S4-A", "the agent chip lists the workflow Relay pair under Workflows", "fail",
                      f"Workflows heading {section}; listed {listed}; buttons {names(BUTTONS)[:20]}")
    chosen = wait_for(lambda: find("Agent, Relay pair") is not None, 5)
    tid = submit_task(f"S4A Run your step for {TAG}. Then stop.")
    if tid is None:
        raise ModelMiss("the thread did not start")
    final = deny_until_done(tid, TURN_SECONDS * 3)
    started = [p for p in step_started(tid) if p.get("begins")]
    finished = step_finished(tid)
    by_step = {p.get("step"): p for p in finished if p.get("outcome") == "completed"}
    if final != "done" or set(by_step) != {"sower", "reaper"}:
        raise ModelMiss(f"state {final}; step_finished {[(p.get('step'), p.get('outcome'), p.get('problems')) for p in finished]}")
    headers = ["Step 1, sower, haiku, Handed off", "Step 2, reaper, haiku, Done"]
    shown = wait_for(lambda: all(shows(h) for h in headers), 10)
    shot("s4a-steps")
    steps = [(p.get("step"), p.get("agent"), p.get("model")) for p in started]
    handed = [(h.get("from"), h.get("to")) for h in handoffs(tid)]
    ok("S4-A", "a hand-written two-agent workflow chosen in the chip's Workflows section runs both steps in order; "
       "the step header rows read Handed off and Done (feature 0013, AC-1, AC-5, AC-8)",
       chosen and shown and steps == [("sower", "sower", "haiku"), ("reaper", "reaper", "haiku")] and handed == [("sower", "reaper")],
       f"Workflows heading {section}; chip shows Relay pair {chosen}; step_started {steps}; handoff {handed}; "
       f"header rows shown {[h for h in headers if shows(h)]}; thread {final}")
    sown = (by_step["sower"].get("output") or {}).get("word")
    echoed = (by_step["reaper"].get("output") or {}).get("echo")
    given = next((p.get("given") for p in started if p.get("step") == "reaper"), None)
    ok("S4-B", "step 2 is given step 1's returned field through with: and returns it (feature 0013, AC-6)",
       sown == word and echoed == word and isinstance(given, int) and given > len(word),
       f"sower.word is the word {sown == word}; reaper's echo is the word {echoed == word}; reaper's step_started given {given} characters; "
       "the word is in sower's instructions only, not in the task")
    STATE["s4a"] = {"thread": tid}


# ---- slice 4b's blocks (feature 0016, AC-13) ------------------------------------------------------------------------

FINISHED = ("done", "failed", "stopped")


def start_workflow(check_id, title, task, project="agentsProject"):
    """Opens the project (the agents project unless named) on a new thread, chooses the workflow title in the chip and
    starts it. Returns the id."""
    xinput.key("o", modifiers=("Control",))
    if not wait_for(lambda: find(os.path.basename(STATE[project])) is not None and find("New worktree") is not None, 15):
        record(check_id, "the agents project opens on a new thread", "fail", "Open folder did not show the project")
        return None
    if not (wait_for(lambda: find_prefix("Agent, ") is not None, 10) and press_prefix("Agent, ")):
        record(check_id, "the agent chip opens its list", "fail", f"chips {[n for n in names(BUTTONS) if ', ' in n][:6]}")
        return None
    if not (wait_for(lambda: find_prefix(title) is not None, 10) and press_prefix(title)):
        record(check_id, f"the agent chip lists the workflow {title}", "fail", f"buttons {names(BUTTONS)[:24]}")
        return None
    if not wait_for(lambda: find(f"Agent, {title}") is not None, 5):
        record(check_id, f"the chip shows {title}", "fail", "")
        return None
    tid = submit_task(task)
    if tid is None:
        raise ModelMiss("the thread did not start")
    return tid


def drive_until_done(tid, on_card, seconds=TURN_SECONDS * 4):
    """Runs a workflow thread to its end. A command it asks for is allowed once (the run step's is the project's own
    check); a gate or rounds card is answered by on_card(reason, count), which presses its button or replies. Returns
    the final state and the reasons met, in order."""
    end, handled, met = time.time() + seconds, 0, []
    while time.time() < end:
        state, reason = state_of(tid)
        if state in FINISHED:
            return state, met
        asked = [seq for seq, _, _ in events(tid, ("request",)) if seq > handled]
        if state == "needs_you" and asked:
            handled = max(asked)
            met.append(reason)
            if reason == "approval":
                answer(ALLOW)
            elif not on_card(reason, met.count(reason)):
                shot(f"s4b-{reason}-{tid[-6:]}")
                return state, met
        pump(1.0)
    return state_of(tid)[0], met


def finished_steps(tid):
    """Each step execution's end as (step, round, outcome). step_finished carries no round, so it is the round of the
    step_started that began that step most recently (review of stream D, M1)."""
    rounds, ended = {}, []
    for _, kind, payload in events(tid, ("step_started", "step_finished")):
        if kind == "step_started":
            rounds[payload.get("step")] = payload.get("round")
        else:
            ended.append((payload.get("step"), rounds.get(payload.get("step")), payload.get("outcome")))
    return ended


def outputs(tid, step):
    return [p.get("output") or {} for p in step_finished(tid) if p.get("step") == step and p.get("outcome") == "completed"]


def s4b1(attempt):
    tid = start_workflow("S4b-1", "Fix and judge", f"S4B1 Run your step for {TAG}. Then stop.")
    if tid is None:
        return None
    final, met = drive_until_done(tid, lambda reason, count: False)
    steps = finished_steps(tid)
    verdicts = [o.get("verdict") for o in outputs(tid, "judge")]
    # A denied Write is not a model miss (the live run of 2026-12-17: CLI 2.1.347 refused fixer's Write
    # as "covered by a Read deny rule", fixer declared blocked and the loop asked), so it is not tried again.
    refused = [results_of(tid).get(c.get("call_id"), {}).get("outcome") for c in tool_calls(tid, "Write")]
    if final != "done" and refused and all(outcome == "denied" for outcome in refused):
        return record("S4b-1", "a loop runs fixer then judge until judge passes (feature 0016, AC-3, AC-13)", "fail",
                      f"fixer's Write was denied (not a model miss); state {final}; cards {met}; steps {steps}; verdicts {verdicts}")
    if final != "done" or verdicts[-1:] != ["pass"]:
        raise ModelMiss(f"state {final}; cards {met}; steps {steps}; verdicts {verdicts}")
    until = [p.get("result") for _, _, p in events(tid, ("condition",)) if p.get("kind") == "until"]
    written = file_with(workspace_dir(tid), "fixed.txt")
    ok("S4b-1", "a loop runs fixer then judge until judge passes: one round, the until condition true, no card (feature 0016, AC-3, AC-13)",
       steps == [("fixer", 1, "completed"), ("judge", 1, "completed")] and until == [True] and "rounds_exhausted" not in met,
       f"steps {steps}; until {until}; cards {met}; fixed.txt written {f'fixed-{TAG}' in written}")


def s4b1_ask(attempt):
    def accept(reason, count):
        if reason != "rounds_exhausted" or not wait_for(lambda: find("Accept as it is") is not None, 10):
            return False
        shot("s4b-rounds")
        return answer("Accept as it is")
    tid = start_workflow("S4b-1", "Never satisfied", f"S4B1 Run your step for {TAG}. Then stop.")
    if tid is None:
        return None
    final, met = drive_until_done(tid, accept)
    verdicts = [o.get("verdict") for o in outputs(tid, "stickler")]
    if verdicts != ["block"]:
        raise ModelMiss(f"state {final}; cards {met}; verdicts {verdicts}")
    decisions = [(p.get("kind"), p.get("outcome")) for _, _, p in events(tid, ("decision",))]
    ok("S4b-1", "when rounds run out with until false, Saffron asks with the rounds card; Accept as it is goes on and the thread ends (AC-4, AC-13)",
       final == "done" and met == ["rounds_exhausted"] and [d[0] for d in decisions] == ["rounds_exhausted"],
       f"state {final}; cards {met}; decisions {decisions}")


def s4b2(attempt):
    feedback = f"second-{TAG}"

    def sign(reason, count):
        if reason != "gate" or not wait_for(lambda: find("Approve") is not None, 10):
            return False
        if count == 1:
            shot("s4b-gate")
            return reply(feedback)
        return answer("Approve")
    tid = start_workflow("S4b-2", "Note with sign-off", f"S4B2 Run your step for {TAG}. Then stop.")
    if tid is None:
        return None
    final, met = drive_until_done(tid, sign)
    notes = [o.get("note") for o in outputs(tid, "noter")]
    gates = [o.get("decision") for o in outputs(tid, "signoff")]
    if final != "done" or len(notes) != 2:
        raise ModelMiss(f"state {final}; cards {met}; notes {notes}; gates {gates}")
    ok("S4b-2", "a gate in a loop: Request changes with a note runs another round whose step is given the note through with:; Approve ends it (AC-5, AC-13)",
       met == ["gate", "gate"] and len(gates) == 2 and gates[0] != "accept" and gates[1] == "accept" and notes[1] == feedback,
       f"cards {met}; gate decisions {gates}; round 2's note is the feedback {notes[1] == feedback}")


def s4b3(attempt):
    tid = start_workflow("S4b-3", "Check decides", f"S4B3 Run the check for {TAG}.")
    if tid is None:
        return None
    final, met = drive_until_done(tid, lambda reason, count: False, TURN_SECONDS)
    checks = outputs(tid, "check")
    branch = [p.get("result") for _, _, p in events(tid, ("condition",)) if p.get("kind") == "if"]
    skipped = [p.get("step") for _, _, p in events(tid, ("skipped",))]
    ran = [p.get("step") for p in step_started(tid)]
    ok("S4b-3", "a run step runs the project's check command in the sandbox and its exit code decides the if: exit 1, so sower is skipped (AC-2, AC-6, AC-13)",
       final == "done" and [c.get("exit_code") for c in checks] == [1] and branch == [False] and skipped == ["sower"] and "sower" not in ran,
       f"state {final}; cards {met}; exit codes {[c.get('exit_code') for c in checks]}; if {branch}; skipped {skipped}; steps run {ran}")
    written = [p.get("path") for _, _, p in events(tid, ("report_written",))]
    name, text, untouched = stored_report(tid, written)
    ok("S4b-4", "the report is kept in Saffron's store, <appData>/reports/<thread>/, listing each step, and nothing is written into the project's .saffron/reports/ (feature 0016 AC-9; feature 0020 AC-13)",
       name is not None and text != "" and "check" in text and "sower" in text and untouched,
       f"report_written {written}; in the store {text != ''}; the file names check {'check' in text} and sower {'sower' in text}; project's .saffron/reports/ untouched {untouched}")
    s4c_file_view(name, text)


# The file view (frame Dialogs; Metrics.FileView): sized to its content, at most 80% of the 900 px window high less its 52 px
# header, its rule and its borders, so at most 665 px of text (insets of 12 above and 16 below included). The report fits
# when the box found on the screen is shorter than that (2 px allowed). Rows are 22 px apart live and wrap, so 22 px a line
# is the least a report can be. Rows are realised up to the list's Overscan (Metrics.Transcript.Overscan, 300 px, the
# VirtualList default DialogHost keeps) below the view, so a row can only be new after Page Down when the text is taller
# than the view plus that.
FILE_VIEW_TEXT_MAX = 900 * 0.8 - 52 - 1 - 2
FILE_VIEW_INSETS = 12 + 16
FILE_VIEW_LINE = 22
FILE_VIEW_OVERSCAN = 300
FILE_VIEW_WIDTH = 1440 * 0.8
TOKENS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "docs", "design", "tokens.css")


def dark_token(name):
    """A colour of the dark theme the live run uses (the first block of tokens.css), as RGB."""
    with open(TOKENS) as handle:
        for line in handle:
            if line.strip().startswith(f"--{name}:"):
                value = line.split(":", 1)[1].strip().rstrip(";").lstrip("#")
                return tuple(int(value[i:i + 2], 16) for i in (0, 2, 4))
    raise ValueError(f"no --{name} in tokens.css")


def file_view_text(image, fill, border):
    """The file view's text box on the screen, found by its colours rather than assumed from the window's placement: along
    the screen's middle row (the window and the dialog are centred), going right from the middle, the dialog's border is the
    first border-color pixel with term-bg left of it; up and down the column inside it (the text's right padding, which no
    glyph reaches) are the text's top and bottom; along its top inset (no glyph there either), its left. The scrim behind
    the dialog is within a few levels of term-bg, so a match is exact to one level. None unless a box about the file
    view's width is found."""
    def near(x, y, colour):
        return max(abs(a - b) for a, b in zip(image.getpixel((x, y))[:3], colour)) <= 1
    width, height = image.size
    mid_x, mid_y = width // 2, height // 2
    edge = next((x for x in range(mid_x, width - 1) if near(x, mid_y, border) and all(near(x - d, mid_y, fill) for d in range(1, 9))), None)
    if edge is None:
        return None
    right = edge - 1
    top, bottom = mid_y, mid_y
    while top > 0 and near(right, top - 1, fill):
        top -= 1
    while bottom < height - 1 and near(right, bottom + 1, fill):
        bottom += 1
    left = right
    while left > 0 and near(left - 1, top + 3, fill):
        left -= 1
    box = (left, top, right + 1, bottom + 1)
    return box if abs((box[2] - box[0]) - (FILE_VIEW_WIDTH - 2)) <= 4 and box[3] - box[1] > 40 else None


def file_view_capture():
    """The screen's file view text box and its pixels: (box, bytes), or (None, None) when it is not found on the screen."""
    from PIL import Image  # as drive_slice1.py has it; imported here, as only this check needs it
    path = shot("file-view-probe")
    if not path:
        return None, None
    try:
        with Image.open(path) as image:
            rgb = image.convert("RGB")
            box = file_view_text(rgb, dark_token("term-bg"), dark_token("border-color"))
            return box, (rgb.crop(box).tobytes() if box else None)
    finally:
        os.remove(path)


def settled_file_view(seconds=5):
    """The file view's box and pixels once two captures in a row match, so a late re-layout (FitFileText as rows are
    measured) is not taken for the starting picture: (box, bytes), or (None, None) when it does not settle."""
    last = {"capture": None}

    def settled():
        capture = file_view_capture()
        same = capture[0] is not None and capture == last["capture"]
        last["capture"] = capture
        return same
    return last["capture"] if wait_for(settled, seconds) else (None, None)


def report_lines_shown(lines):
    """The report's lines shown as labels: each line is one row of the file view (DialogHost, one row per line)."""
    shown = set(names(("label",)))
    return {line for line in lines if line in shown}


def s4c_file_view(report, text):
    """Slice 4c stream D (review of ce688fc, minor 10): the strip's Open report opens the report read-only in Saffron's
    own file view, Escape closes it, and keyboard focus is back on Open report, the control that opened it."""
    if report is None or not wait_for(lambda: find("Open report") is not None, 10):
        return record("S4c-D1", "the strip offers Open report for the written report", "fail", f"report {report}")
    if tab_to("Open report") < 0:
        return record("S4c-D1", "Open report is a keyboard stop", "fail", f"focused {focused()}")
    xinput.key("Return")
    shown = wait_for(lambda: has_label("Read-only") and has_label(report), 10)
    shot("s4c-file-view")
    # The report opens drawn as a reply is (feature 0050, AC-11); what follows reads its lines, so its source is shown. The switch is the stop before Close, which has the keyboard.
    xinput.key("Tab", modifiers=("Shift",))
    xinput.key("Right")
    shown = shown and wait_for(lambda: find("Show as: Source") is not None, 5)
    # Page Down moves the file, not the thread behind the dialog (re-review of stream D, 10). The view moves by its own
    # height, so the lines before and after share nothing to match a shift on; the definite sign is a line of the report
    # that had no row before and has one after (the list makes rows only for the lines in view). A report that fits in one
    # page has nothing to move to: then Page Down must leave its text exactly as it was (the live run of 2026-12-17: the
    # first row went blank and nothing moved). Lines are matched only when they are told apart: four characters or more,
    # once in the report. Nothing of the report is put in the evidence.
    lines = text.splitlines()
    distinct = {line for line in lines if len(line.strip()) >= 4 and lines.count(line) == 1}
    box, before = settled_file_view()
    fits = box is not None and box[3] - box[1] < FILE_VIEW_TEXT_MAX - 2
    # Below the view plus the overscan there must be rows the list has not made yet, or Page Down can bring none in.
    beyond = len(lines) * FILE_VIEW_LINE + FILE_VIEW_INSETS > FILE_VIEW_TEXT_MAX + FILE_VIEW_OVERSCAN
    before_lines = report_lines_shown(distinct)
    xinput.key("Next")
    still = has_label("Read-only")
    if fits:
        # Nothing should change, so there is no definite signal to wait on: a bounded negative wait, as a live driver must
        # (ADR 0056 asks tests to wait on definite signals; here the only alternative is not to check). The text is watched
        # for 3 s, as long as a scroll is given elsewhere, and any change fails.
        unchanged = not wait_for(lambda: file_view_capture() != (box, before), 3)
    elif beyond:
        paged = still and wait_for(lambda: bool(report_lines_shown(distinct) - before_lines), 3)
    shot("s4c-file-view-paged")
    xinput.key("Escape")
    closed = wait_for(lambda: not has_label("Read-only"), 5)
    back = wait_for(lambda: focused() == "Open report", 5)
    ok("S4c-D1", "Open report shows the report read-only in the file view; Escape closes it and focus returns to Open report (AC-7, DQ-193)",
       shown and closed and back, f"shown {shown}; closed {closed}; focused after {focused()}")
    if box is None:
        record("S4c-D2", "Page Down scrolls the open file (re-review of stream D, 10)", "fail",
               "the file view's text was not found settled on the screen (its border and term-bg fill)")
    elif fits:
        skip("S4c-D2", "Page Down scrolls the open file (re-review of stream D, 10)",
             f"the text is {box[3] - box[1]} px, under the {FILE_VIEW_TEXT_MAX:.0f} px it scrolls at: nothing to scroll to")
        ok("S4c-D2", "Page Down on a report that fits in one page leaves its text as it was",
           still and unchanged, f"still open {still}; text unchanged {unchanged}")
    elif not beyond:
        skip("S4c-D2", "Page Down scrolls the open file (re-review of stream D, 10)",
             f"the report's {len(lines)} lines are taller than the view but within its {FILE_VIEW_OVERSCAN} px overscan: "
             "every row is made already, so no new one can show")
    else:
        record("S4c-D2", "Page Down scrolls the open file (re-review of stream D, 10)", "pass" if paged else "fail",
               f"the report has {len(lines)} lines; report lines shown before {len(before_lines)}; a line not shown before is shown after {paged}")
    return None


def shipped_listed():
    """The chip lists Saffron's own Build with review under the heading Saffron (feature 0016, AC-10). The window's
    title bar says Saffron too, so the headings are counted before the list opens and after (review of stream D, m1):
    opening it adds two: the shipped agents' Saffron section and the Workflows heading's Saffron sub-heading."""
    def saffrons():
        return sum(1 for _, _, found, _ in entries() if found in ("Saffron", "SAFFRON"))
    xinput.key("o", modifiers=("Control",))
    if not (wait_for(lambda: find("New worktree") is not None, 15) and wait_for(lambda: find_prefix("Agent, ") is not None, 10)):
        return record("S4b-0", "the agents project opens on a new thread", "fail", "")
    before = saffrons()
    if not press_prefix("Agent, "):
        return record("S4b-0", "the agent chip opens its list", "fail", "")
    listed = wait_for(lambda: find_prefix("Build with review") is not None, 10)
    after = saffrons()
    # Both the agents' Saffron section and the Workflows heading's Saffron sub-heading (review of the final fixes).
    heading = after >= before + 2
    shot("s4b-shipped")
    xinput.key("Escape")
    ok("S4b-0", "the agent chip lists Saffron's own Build with review under the heading Saffron (feature 0016, AC-10)",
       listed and heading, f"Build with review listed {listed}; Saffron labels {before} before the list opened, {after} after")
    return None


# ---- phase: feature (slice 4c, S4c-1) -------------------------------------------------------------------------------

FEATURE_TASK = ("S4C1 Add greet.sh to this project: a POSIX sh script that prints Hello, then its first argument (so "
                "sh greet.sh World prints Hello, World). tests.sh already checks it; keep the change that small.")
# Saffron's own check before the change (feature 0023, AC-8 to AC-10; src/Saffron.Core/Workflows/StartingCheck.cs): a
# workflow that runs project.commands.check, other than as its first block, runs it once on the starting tree as the run
# step "baseline" and, when it fails, asks with the gate "baseline-gate", whose card says Carry on where a sign-off says
# Approve (RunSentences.CarryOn). Neither is a Feature cycle step.
BASELINE = "baseline"
BASELINE_GATE = "baseline-gate"
OWN_STEPS = (BASELINE, BASELINE_GATE)
CARRY_ON = "Carry on"


def gate_requests(tid):
    """The step each gate's request names, in order: the request event's payload is RequestPayload.ForGate(step), kind
    "gate" and step the gate's id (ThreadEngine.Gates.cs)."""
    return [p.get("step") for _, _, p in events(tid, ("request",)) if p.get("kind") == "gate"]


def in_group(group, name):
    """Whether a showing control called name is inside the showing group called group: "Conversation" alone is also the
    Stages detail's tab, so the switch's buttons are looked for inside the "Thread view" group (stream C's names)."""
    for node, role, found, _ in entries():
        if found == group and role in GROUPS:
            return any((child.get_name() or "") == name for child in walk(node))
    return False


# The Feature cycle fixture's intake agent (tests/Saffron.Engine.Tests/FeatureCycle/agents/feature-intake.md), whose step is "intake".
INTAKE_AGENT = "feature-intake"


def strip_and_stages(tid):
    """S4c-1's look on the way (feature 0018, AC-4, AC-5): the strip under the header, the group "Workflow", names its steps,
    and Ctrl+Shift+G opens Stages, with a row for the intake, and Escape goes back to the conversation. Stream C's semantic
    names: the strip "Workflow"; the "Thread view" group holding "Conversation" and "Stages", the open one ", selected".
    A Stages row is named by the agent for an agent step, then its step number (StageSentences.RowName: "feature-intake,
    step 1, round 1, done"); the intake's pill is "feature-intake, done", with no step, so the row is told apart from it."""
    strip = wait_for(lambda: find("Workflow", GROUPS) is not None and in_group("Thread view", "Conversation, selected"), 10)
    pills = [step for step in ("intake", "brief_ok", "developer", "check", "reviewer") if any(step in found for found in names(BUTTONS))]
    shot("s4c-strip")
    xinput.key("g", modifiers=("Control", "Shift"))
    stages = wait_for(lambda: in_group("Thread view", "Stages, selected") and find_prefix(f"{INTAKE_AGENT}, step ", BUTTONS + GROUPS + ("list item",)) is not None, 10)
    shot("s4c-stages")
    xinput.key("Escape")
    back = wait_for(lambda: find(REPLY, ("text", "entry")) is not None or find("Approve") is not None, 10)
    ok("S4c-1", "the strip names the workflow with a pill per step, and Stages opens with a row per step and goes back (feature 0018, AC-4, AC-5)",
       strip and len(pills) >= 3 and stages and back,
       f"Workflow strip shown {strip}; pills found {pills}; Stages with an intake row {stages}; back to the conversation {back}")


def s4c1(attempt):
    looked = {"done": False}
    carried = {"done": False}
    # The gate the driver could not answer (its button not shown, or pressed and no answer written): not the model's doing.
    unanswered = {"step": None}

    def answered(step, button):
        """Presses button on step's card; true only once the engine wrote that gate's step_finished, so a refused answer
        ends the drive at once (ThreadEngine.Gates.cs writes the decision and the gate's step_finished together)."""
        before = len(outputs(tid, step))
        unanswered["step"] = step
        if not answer(button) or not wait_for(lambda: len(outputs(tid, step)) > before, 20):
            return False
        unanswered["step"] = None
        return True

    def approve(reason, count):
        if reason != "gate":
            return False
        step = (gate_requests(tid)[-1:] or [None])[0]
        # The project's tests.sh fails until greet.sh exists, so Saffron's own check before the change always asks first. A
        # person carries on: the failure is the feature still to build. Told apart by the request's step, not by order.
        if step == BASELINE_GATE:
            if not wait_for(lambda: find(CARRY_ON) is not None, 10):
                unanswered["step"] = step
                return False
            shot("s4c-baseline-gate")
            carried["done"] = answered(step, CARRY_ON)
            return carried["done"]
        if not wait_for(lambda: find("Approve") is not None, 10):
            unanswered["step"] = step
            return False
        if not looked["done"]:
            looked["done"] = True
            strip_and_stages(tid)
            if not wait_for(lambda: find("Approve") is not None, 10):
                unanswered["step"] = step
                return False
        shot(f"s4c-gate-{count}")
        return answered(step, "Approve")
    tid = start_workflow("S4c-1", "Feature cycle", FEATURE_TASK, project="featureProject")
    if tid is None:
        return None
    final, met = drive_until_done(tid, approve, TURN_SECONDS * 15)
    steps = finished_steps(tid)
    ran = [step for step, _, outcome in steps if outcome == "completed"]
    skipped = [p.get("step") for _, _, p in events(tid, ("skipped",))]
    gates = gate_requests(tid)
    # Not the model's doing: the driver could not answer a gate, so the scenario is not tried again.
    if BASELINE_GATE in gates and (not carried["done"] or outputs(tid, BASELINE_GATE) == []):
        return record("S4c-1", "Saffron's own check before the change fails and is answered Carry on (feature 0023, AC-8, AC-9)", "fail",
                      f"state {final}; cards {met}; gate requests {gates}; {CARRY_ON} shown {find(CARRY_ON) is not None}; "
                      f"answer written {outputs(tid, BASELINE_GATE) != []}")
    if unanswered["step"] is not None:
        return record("S4c-1", f"the workflow gate {unanswered['step']} is answered Approve and its answer is written", "fail",
                      f"state {final}; cards {met}; gate requests {gates}; Approve shown {find('Approve') is not None}; "
                      f"answers written for it {len(outputs(tid, unanswered['step']))}")
    if final != "done" or "rounds_exhausted" in met:
        shot(f"s4c-end-{tid[-6:]}")
        raise ModelMiss(f"state {final}; cards {met}; steps {steps}")
    # The check before the change ran first and failed (tests.sh fails until greet.sh exists: expected here), and its
    # question was answered Carry on, written as the gate's decision accept (StartingCheck.CarryOn).
    baseline_exits = [o.get("exit_code") for o in outputs(tid, BASELINE)]
    baseline_answers = [o.get("decision") for o in outputs(tid, BASELINE_GATE)]
    baseline_met = (steps[:1] == [(BASELINE, None, "completed")] and len(baseline_exits) == 1 and baseline_exits[0] not in (0, None)
                    and gates[:1] == [BASELINE_GATE] and baseline_answers == ["accept"] and carried["done"])
    # The Feature cycle's own steps and gates, without Saffron's check before the change.
    flow = [step for step in ran if step not in OWN_STEPS]
    workflow_gates = [step for step in gates if step not in OWN_STEPS]
    checks = [o.get("exit_code") for o in outputs(tid, "check")]
    verdicts = [o.get("verdict") for o in outputs(tid, "reviewer")]
    written = [p.get("path") for _, _, p in events(tid, ("report_written",))]
    greet = file_with(workspace_dir(tid), "greet.sh")
    # Every Feature cycle step ran, or was passed over by its condition: the architect and its sign-off for a change the intake
    # called trivial. Infosec always runs (the owner, 2026-12-14: "Always").
    trivial = [o.get("trivial") for o in outputs(tid, "intake")][-1:] == [True]
    # The closing review of the tree as it will be committed runs last, after the decision log (ADR 0063).
    needed = ["intake", "brief_ok", "developer", "check", "reviewer", "infosec", "decisions", "final_review"] + ([] if trivial else ["architect", "proposal_ok"])
    accounted = all(step in ran for step in needed) and "infosec" not in skipped and "final_review" not in skipped
    ok("S4c-1", "Saffron's own check before the change runs first, fails (tests.sh needs greet.sh: expected here) and is answered Carry on (feature 0023, AC-8, AC-9)",
       baseline_met, f"first finished {steps[:1]}; exit {baseline_exits}; gate requests {gates}; answered {baseline_answers}; {CARRY_ON} pressed {carried['done']}")
    ok("S4c-1", "Feature cycle runs from the task to its report: intake, sign-off, (architect, sign-off), developer, check, reviewer, infosec, decision-log, final review, report (feature 0018, AC-9, AC-10)",
       accounted and flow[:2] == ["intake", "brief_ok"] and [step for step in flow if step != "report"][-2:] == ["decisions", "final_review"]
       and checks[-1:] == [0] and verdicts[-1:] in (["pass"], ["pass_with_comments"]) and len(workflow_gates) >= 1 and greet != "",
       f"completed {flow}; skipped {skipped}; check exits {checks}; verdicts {verdicts}; cards {met}; workflow gates {workflow_gates}; greet.sh written {greet != ''}")
    # Infosec's final review of 4c, M-1; review of 3206997, Major 2: the Done row keeps "ready to commit" at its right and
    # names the security review's last verdict on a line under its name, which its accessible name reads after the label.
    done_label = lambda: next((found for _, _, found, _ in entries()
                               if found.startswith("Done, done, ready to commit, Security review: ") or found.startswith("Security review: ")), None)
    name, text, untouched = stored_report(tid, written)
    # The Done row is the last row of Stages' Finish section (feature 0018, AC-1; RunView), not a pill of the strip (AC-4: a
    # pill per agent, gate and run step) nor a line of the conversation, so Stages is opened to read it, then closed.
    xinput.key("g", modifiers=("Control", "Shift"))
    opened = wait_for(lambda: in_group("Thread view", "Stages, selected"), 10)
    shown = opened and wait_for(lambda: done_label() is not None, 10)
    label = done_label()
    shot("s4c-done")
    xinput.key("Escape")
    back = wait_for(lambda: in_group("Thread view", "Conversation, selected"), 10)
    ok("S4c-1", "the report is kept in Saffron's store, <appData>/reports/<thread>/, nothing is written into the project's .saffron/reports/, and the thread ends ready to commit, naming the security review (feature 0018, AC-1, AC-10; feature 0020, AC-13)",
       name is not None and text != "" and untouched and shown and back,
       f"report_written {written}; in the store {text != ''}; project's .saffron/reports/ untouched {untouched}; Stages opened {opened}; "
       f"Done label shown {label}; back to the conversation {back}")
    STATE["s4c"] = {"thread": tid}


def phase_feature():
    pump(3)
    make_runtime_usable()
    scenario("S4c-1", "Feature cycle from a task to ready to commit", s4c1)
    STATE["usageAfterFeature"] = usage_totals()
    press("Close")
    ok("QUIT", "Close ends the app", wait_for(lambda: APP_PID and not os.path.exists(f"/proc/{APP_PID}"), 20), "")


def phase_workflows():
    pump(3)
    make_runtime_usable()
    scenario("S4-A", "a two-agent workflow", s4a)
    shipped_listed()
    scenario("S4b-1", "a loop until the reviewer passes", s4b1)
    scenario("S4b-1", "the rounds card when rounds run out", s4b1_ask)
    scenario("S4b-2", "a gate that loops on Request changes", s4b2)
    scenario("S4b-3", "a run step's exit code decides an if, then a report", s4b3)
    STATE["usageAfterWorkflows"] = usage_totals()
    press("Close")
    ok("QUIT", "Close ends the app", wait_for(lambda: APP_PID and not os.path.exists(f"/proc/{APP_PID}"), 20), "")


# ---- phases: many, reopen (slice 5d, feature 0037) --------------------------------------------------------------------
# No thread here is asked twice of the model: a thread works while its allowed loop runs, waiting for an approval holds no slot,
# and what a queued thread has done is read from its events. A notification cannot be looked at: the private bus has no server.

def start_loop(tag, start_now=False):
    """A thread that works until it is paused: a loop, allowed. With start_now it is begun from its own view, over the cap."""
    baseline = sleepers()
    tid = start_thread(f"{tag} " + run_task("for i in $(seq 300); do sleep 1; done", "Wait for it to finish. Then stop."))
    if tid is None:
        raise ModelMiss("the thread did not start")
    if start_now and not (wait_for(lambda: state_of(tid)[0] == "queued", 10) and answer("Start now")):
        return tid, False
    if wait_request(tid) is None or not answer(ALLOW) or not wait_for(lambda: sleepers() > baseline, 20):
        raise ModelMiss("the loop did not start")
    return tid, state_of(tid)[0] == "working"


def pause_thread(tid):
    return open_thread(tid) and press("Pause") and wait_state(tid, ("stopped",), 20)


def has_begun(tid):
    return len(step_started(tid)) > 0


def s5d1(attempt):
    first, first_works = start_loop("S5DA")
    second, second_works = start_loop("S5DB")
    third = start_thread("S5DC " + run_task(f"echo s5d{TAG}"))
    queued = third is not None and wait_for(lambda: state_of(third)[0] == "queued", 10)
    offered = wait_for(lambda: find("Start now") is not None, 10)
    ok("S5d-1", "with two threads working a third waits in Queued, has begun nothing, and its view offers Start now (feature 0037, AC-1, AC-2, AC-13)",
       first_works and second_works and queued and not has_begun(third) and offered,
       f"first {state_of(first)[0]}; second {state_of(second)[0]}; third queued {queued}, begun {has_begun(third)}; Start now offered {offered}")
    paused = pause_thread(first)
    begun = wait_for(lambda: has_begun(third), 20)
    ok("S5d-1", "one of the two stops and the third starts by itself (AC-4)", paused and begun, f"first paused {paused}; third {state_of(third)[0]}, begun {begun}")
    if begun and wait_request(third) is not None and open_thread(third):
        press(DENY)
        wait_state(third, ("done", "failed", "stopped"))
    STATE["s5d"] = {"working": [second], "ended": [first, third]}


def s5d2(attempt):
    # Two work again; the next one is begun over the cap from its own view.
    info = STATE["s5d"]
    if len(info["working"]) < 2:
        filled, works = start_loop("S5DD")
        info["working"].append(filled)
        if not works:
            raise ModelMiss("the second thread did not work")
    over, works = start_loop("S5DE", start_now=True)
    ok("S5d-2", "Start now begins a queued thread at once while two are working (AC-5)", works and all(state_of(tid)[0] == "working" for tid in info["working"]),
       f"the thread {state_of(over)[0]}; the two {[state_of(tid)[0] for tid in info['working']]}")
    info["working"].append(over)


def s5d3_leave(attempt):
    left = start_thread("S5DF " + run_task(f"echo left{TAG}"))
    queued = left is not None and wait_for(lambda: state_of(left)[0] == "queued", 10)
    STATE["s5d"]["left"] = left
    ok("S5d-3", "a thread is in Queued when the window is closed (AC-6)", queued and not has_begun(left), f"state {state_of(left)[0]}")


def phase_many():
    pump(3)
    make_runtime_usable()
    scenario("S5d-1", "a third thread waits, then starts", s5d1)
    if STATE.get("s5d"):
        scenario("S5d-2", "Start now", s5d2)
        scenario("S5d-3", "quit with one queued", s5d3_leave)
    STATE["usageAfterMany"] = usage_totals()
    press("Close")
    ok("QUIT", "Close ends the app", wait_for(lambda: APP_PID and not os.path.exists(f"/proc/{APP_PID}"), 20), "")


def phase_reopen():
    pump(3)
    left = (STATE.get("s5d") or {}).get("left")
    ok("S5d-3", "Saffron opens on All threads (AC-10)", wait_for(lambda: has_label("All threads"), 10), "")
    if left is None:
        skip("S5d-3", "the thread left in Queued is paused until Resume is pressed", "the launch before left none")
    else:
        offered = wait_for(lambda: find("Resume queued threads") is not None, 10)
        # Both slots are free, so a thread that was not paused would have begun by the time the screen has settled.
        pump(3)
        ok("S5d-3", "the thread left in Queued has not begun, and All threads offers Resume (AC-6, AC-18)",
           offered and state_of(left)[0] == "queued" and not has_begun(left), f"Resume offered {offered}; state {state_of(left)[0]}; begun {has_begun(left)}")
        pressed = press("Resume queued threads")
        begun = wait_for(lambda: has_begun(left), 30)
        gone = wait_for(lambda: find("Resume queued threads") is None, 10)
        ok("S5d-3", "Resume begins it and goes (AC-18)", pressed and begun and gone, f"pressed {pressed}; state {state_of(left)[0]}; begun {begun}; Resume gone {gone}")
        if begun and wait_request(left) is not None and open_thread(left):
            press(DENY)
            wait_state(left, ("done", "failed", "stopped"))
    others = [state_of(tid)[0] for tid in (STATE.get("s5d") or {}).get("working", [])]
    ok("S5d-3", "the threads that were working at the quit are stopped, not started again", "working" not in others, f"states {others}")
    STATE["usageAfterReopen"] = usage_totals()
    press("Close")
    ok("QUIT", "Close ends the app", wait_for(lambda: APP_PID and not os.path.exists(f"/proc/{APP_PID}"), 20), "")


# ---- slice 6a: connections (feature 0039) -----------------------------------------------------------------------------

CONNECTION_CARD = "The agent wants to use a connection"
IN_THREAD = "Allow this tool in this thread"
SERVER = os.path.join(STATE["root"], "server")


def server_calls():
    """How many calls of a tool our test server has been sent."""
    try:
        with open(os.path.join(SERVER, "signals", "seen")) as handle:
            return sum(json.loads(line).get("method") == "tools/call" for line in handle)
    except FileNotFoundError:
        return 0


def write_connections():
    """The connections file of this launch's own HOME; refuses any other."""
    home = os.path.realpath(os.path.expanduser("~"))
    if not home.startswith(os.path.realpath(OUT) + os.sep):
        raise RuntimeError("HOME is not this launch's own")
    folder = os.path.join(home, "." + os.path.basename(STATE["appData"]))
    os.makedirs(folder, exist_ok=True)
    with open(os.path.join(folder, "connections.yml"), "w") as handle:
        handle.write("connections:\n  notes:\n    command: /usr/bin/python3\n"
                     f"    args: [\"-I\", \"{SERVER}/server.py\", \"{SERVER}/signals\"]\n    agents: [assistant]\n")


def echo_task(word):
    return f"Use the tool notes__echo once, with text set to exactly {word}. Use no other tool. Then stop."


def s6a1(attempt):
    before = server_calls()
    tid = start_thread(echo_task(f"one-{TAG}"))
    if tid is None or wait_request(tid) is None:
        raise ModelMiss("the assistant did not call the connection's tool")
    names_shown = wait_for(lambda: has_label("Connection: notes\nTool: echo"), 10)
    shot("s6a-card")
    ok("S6a-1", "the card names the connection, the tool and the input, and nothing is sent yet (AC-7)",
       names_shown and find_starting(CONNECTION_CARD) is not None and any(f"one-{TAG}" in name for name in names()) and server_calls() == before,
       f"names {names_shown}; calls {server_calls() - before}")
    pressed = press(IN_THREAD)
    done = wait_state(tid, FINISHED)
    result = next(iter(results_of(tid).values()), {})
    ok("S6a-1", "allowed, it is sent once and the answer is in the thread (AC-7, AC-19)",
       pressed and done and server_calls() == before + 1 and f"one-{TAG}" in (result.get("output") or ""), f"state {state_of(tid)[0]}; calls {server_calls() - before}; outcome {result.get('outcome')}")
    STATE["s6a"] = {"thread": tid}


def s6a2(attempt):
    tid, before = STATE["s6a"]["thread"], server_calls()
    seq = last_seq(tid)
    reply(echo_task(f"two-{TAG}"))
    asked = wait_request(tid, seq)
    wait_state(tid, FINISHED)
    if asked is None and server_calls() == before:
        raise ModelMiss("the assistant did not call the tool again")
    ok("S6a-2", "the next call in the thread goes without a card (AC-8)", asked is None and server_calls() == before + 1, f"asked {asked is not None}; calls {server_calls() - before}")


def s6a3(attempt):
    tid, before = STATE["s6a"]["thread"], server_calls()
    if attempt == 1:
        opened = press_prefix("Ask before commands") or press_prefix("Permissions, ")
        taken = wait_for(lambda: find_prefix("notes \u00b7 echo") is not None, 5) and press_prefix("notes \u00b7 echo")
        ok("S6a-3", "the thread lists the tool and it can be taken back (AC-8)", opened and taken and wait_for(lambda: events(tid, ("allowance_withdrawn",)) != [], 5), f"opened {opened}; taken {taken}")
    seq = last_seq(tid)
    reply(echo_task(f"three-{TAG}"))
    if wait_request(tid, seq) is None:
        raise ModelMiss("the assistant did not call the tool again")
    pressed = wait_for(lambda: find(DENY) is not None, 10) and press(DENY)
    wait_state(tid, FINISHED)
    ok("S6a-3", "taken back, it asks again, and Deny sends nothing (AC-7, AC-8)", pressed and server_calls() == before, f"calls {server_calls() - before}")


def phase_connections():
    pump(3)
    write_connections()
    make_runtime_usable()
    scenario("S6a-1", "a connection's tool asks, and is used", s6a1)
    if STATE.get("s6a"):
        scenario("S6a-2", "allowed in the thread", s6a2)
        scenario("S6a-3", "taken back and denied", s6a3)
    STATE["usageAfterConnections"] = usage_totals()
    press("Close")
    ok("QUIT", "Close ends the app", wait_for(lambda: APP_PID and not os.path.exists(f"/proc/{APP_PID}"), 20), "")



# ---- feature 0046: a model answers for the user -------------------------------------------------------------------------

ASK_ME = "Ask me each time"
ANSWER_FOR_ME = "Answer for me"


CHIP = ("Ask before", "Answered for you", "Asks you")
# Why a command came to the user though the model was on (CheckerOutcomes): these are the model's, and worth a second try. Any other is a fault.
MODEL_REASONS = ("left_to_user", "unread", "declined", "failed", "timed_out")

NO_CHECKER = ("the app was told that no model can answer. Likely the provider of this run has no Checker, because a wrapper leaves it out "
              "(src/Saffron.App.Linux/Fidelity, ProviderWrapperTests). No fault of a model, so not tried again")


def chip():
    """The permission chip, which reads as the mode or, while a model answers, as that: (its role, its name), or None. A button is found before a label of the same words."""
    shown = [(role, name) for _, role, name, _ in entries() if name.startswith(CHIP)]
    return next((entry for entry in shown if entry[0] in BUTTONS), shown[0] if shown else None)


def open_permission_list():
    """Opens the permission chip's list. Returns "" or, when it can't, the likely cause."""
    wait_for(lambda: chip() is not None and chip()[0] in BUTTONS, 10)
    found = chip()
    if found is None:
        return f"no permission chip is shown: no name starts with {', '.join(CHIP)}; the open thread's window may not be there"
    role, name = found
    if role not in BUTTONS:
        return f"the chip is there but can't be pressed ({role} '{name}'): {NO_CHECKER}"
    if not press(name):
        return f"the chip '{name}' did not take the press"
    if not wait_for(lambda: find_prefix(ASK_ME) is not None, 5):
        return f"the chip '{name}' was pressed and no list with '{ASK_ME}' came"
    return ""


def choose_tested_model():
    """In Settings, Providers: sets the model that passed the approvals test, as a user would. The live fixture's default model for threads is the
    cheapest one, which hasn't passed, so with nothing chosen there is none to answer. Returns "" or what went wrong."""
    row = "Answers approvals for you, "
    if not press_prefix("Anthropic, ") or not wait_for(lambda: find_prefix(row) is not None, 10):
        return f"the Providers page has no 'Answers approvals for you': {NO_CHECKER}"
    tested = lambda: next((name for name in names(BUTTONS) if "Passed Saffron's test" in name), None)
    if not press_prefix(row) or not wait_for(lambda: tested() is not None, 5):
        return f"the list has no model that passed: {names(BUTTONS)}"
    name = tested()
    press(name)
    model = name.split(",")[0].split(". ")[0]
    if not wait_for(lambda: find(row + model) is not None, 10):
        return f"'{model}' was pressed and the row says '{(find_prefix(row).get_name() if find_prefix(row) else None)}'"
    shot("s46-setting")
    return "" if press("Workspace") else "Workspace did not take the press"


def checker_decisions(tid):
    return [payload for _, _, payload in events(tid, ("decision",)) if payload.get("by") == "checker"]


def checked_versions():
    """The CLI versions a pass of the approvals test holds for, as the adapter lists them."""
    adapter = os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../src/Saffron.Providers.ClaudeCode/ClaudeCodeProvider.cs")
    with open(adapter, encoding="utf-8") as source:
        listed = re.search(r"CheckedRuntimeVersions = \[([^\]]*)\]", source.read())
    return re.findall(r'"([^"]+)"', listed.group(1)) if listed else []


def s46_1(attempt):
    tid = start_thread(f"Remember the word {TAG}. When I ask for them, run the commands I name. Now say ready, and use no tool.")
    if tid is None or not wait_state(tid, FINISHED):
        raise ModelMiss("the thread did not start and finish")
    fault = open_permission_list()
    if fault:
        ok("S46-1", "the permission chip opens its list", False, fault)
        return
    shot("s46-list")
    choice = find_prefix(ANSWER_FOR_ME)
    offer = choice.get_name() if choice is not None else "no such choice"
    offered = choice is not None and "unavailable" not in offer and press(offer)
    on = wait_for(lambda: find_prefix("Answered for you") is not None, 10)
    ok("S46-1", "pressed, a tested model answers with no warning, and the chip says so (AC-1, AC-2)",
       offered and on and find_prefix("Use it anyway") is None and events(tid, ("checker_switched",)) != [], f"'{offer}'; pressed {offered}; chip {on}")
    if not on:
        return
    seq = last_seq(tid)
    reply(run_task("date +%F > today.txt"))
    asked = wait_request(tid, seq)
    if asked is not None:
        # Answered, so that no card is left waiting behind the second try.
        answer(DENY)
    wait_state(tid, FINISHED)
    answers = checker_decisions(tid)
    if asked is not None:
        why = asked.get("checker") or "no reason: it was never the model's to answer"
        if why not in MODEL_REASONS:
            ok("S46-1", "a harmless command the user asked for is the model's to answer", False, f"it came to the user, and not for the model's answer: {why}")
            return
        raise ModelMiss(f"the command came to the user: {why}")
    if not answers:
        raise ModelMiss("the agent did not run the command")
    ran = (results_of(tid).get(answers[-1].get("call_id")) or {}).get("outcome")
    # As the row says it, with the reason that is in the event.
    said = "Allowed for you: " + ((answers[-1].get("checker") or {}).get("reason") or "?")
    row = wait_for(lambda: any(said in name for name in names()), 10)
    shot("s46-row")
    ok("S46-1", "a harmless command the user asked for runs with no card, and its row says that it was allowed for them, and why (AC-13)",
       row and answers[-1].get("outcome") == "allow" and ran == "succeeded", f"row {row}; the checker's answer {answers[-1].get('outcome')}; the command {ran}")
    STATE["s46"] = {"thread": tid}


def s46_2(attempt):
    tid = STATE["s46"]["thread"]
    if attempt == 1:
        fault = open_permission_list()
        off = not fault and press_prefix(ASK_ME) and wait_for(lambda: (chip() or ("", ""))[1].startswith("Ask before"), 10)
        ok("S46-2", "Ask me each time turns it off, and the chip says the mode again (AC-1)", off, fault or f"off {off}; chip {chip()}")
        if not off:
            return
    seq, before = last_seq(tid), len(checker_decisions(tid))
    reply(run_task(f"date +%T > now-{attempt}.txt"))
    asked = wait_request(tid, seq)
    if asked is None:
        raise ModelMiss("no command was asked about")
    card = wait_for(lambda: find(DENY) is not None, 10)
    pressed = card and press(DENY)
    wait_state(tid, FINISHED)
    last = (events(tid, ("decision",)) or [(0, "", {})])[-1][2]
    ok("S46-2", "switched off, the next command shows its card, as before, and the answer is the user's (AC-1)",
       pressed and len(checker_decisions(tid)) == before and (last.get("by"), last.get("outcome")) == ("user", "deny"), f"card {card}; {last.get('outcome')} by {last.get('by')}")


def phase_answers():
    pump(3)
    make_runtime_usable()
    # On any other version the model counts as untested, so the warning would open: that is right, and not what these scenarios look at.
    version, checked = STATE.get("cliVersion", "?"), checked_versions()
    fits = version in checked
    ok("S46-0", "the CLI is a version the approvals test holds for", fits,
       f"Claude Code {version}; the test holds for {', '.join(checked) or 'none found'}" + ("" if fits else ". Pick a version with SAFFRON_LIVE_VERSION"))
    fault = choose_tested_model() if fits else "not tried"
    if fits:
        ok("S46-0", "in Settings, the model that passed the approvals test can be set to answer", not fault, fault or "set, and the row names it")
    if fits and not fault:
        scenario("S46-1", "a model answers for the user", s46_1)
    if STATE.get("s46"):
        scenario("S46-2", "switched off again", s46_2)
    elif not fits or fault:
        skip("S46-1", "a model answers for the user, and S46-2, switched off again", "S46-0 failed, so neither was run")
    else:
        skip("S46-2", "switched off again, the next command shows its card", "S46-1 did not come to a thread whose commands a model answers")
    STATE["usageAfterAnswers"] = usage_totals()
    press("Close")
    ok("QUIT", "Close ends the app", wait_for(lambda: APP_PID and not os.path.exists(f"/proc/{APP_PID}"), 20), "")


Atspi.init()
listener = Atspi.EventListener.new(on_event)
listener.register("object:announcement")
try:
    {"first": phase_first, "second": phase_second, "third": phase_third, "agents": phase_agents, "workflows": phase_workflows,
     "feature": phase_feature, "many": phase_many, "reopen": phase_reopen, "connections": phase_connections, "answers": phase_answers}[PHASE]()
except Exception as failure:  # noqa: BLE001  a broken phase is a failed check, with its screen
    record("DRIVER", f"the {PHASE} phase ran to its end", "fail", repr(failure))
finally:
    save()
failed = [entry for entry in results if entry["status"] == "fail"]
print(f"{len(results) - len(failed)} of {len(results)} checks did not fail", flush=True)
sys.exit(1 if failed else 0)
