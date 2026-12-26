"""The control channel to the spike's window (see App in Program.cs)."""
import base64, json, os, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
OUT = os.environ["SPIKE_OUT"]
VIEW = os.environ["SPIKE_VIEW"]


def ask(line, timeout=70):
    reply = OUT + "/reply"
    if os.path.exists(reply): os.remove(reply)
    with open(OUT + "/ctl", "w") as f: f.write(line + "\n")
    end = time.time() + timeout
    while not os.path.exists(reply):
        if time.time() > end: raise SystemExit("no reply to " + line[:60])
        time.sleep(0.005)
    return json.load(open(reply))


def b64(s): return base64.b64encode(s.encode() if isinstance(s, str) else s).decode()
def feed(s): ask("feed " + b64(s)); time.sleep(0.15)      # VTE handles what it is fed on a later turn of the loop
def paste(s): ask("paste " + b64(s)); time.sleep(0.15)
def send(s): ask("send " + b64(s))                        # straight to the pseudo-terminal, as if typed
def state(): return ask("state")
def sent(): return bytes.fromhex(ask("input"))


def until(test, what="", timeout=8):
    end = time.time() + timeout
    while time.time() < end:
        s = state()
        if test(s): return s
        time.sleep(0.05)
    print("TIMEOUT", what); return state()


results = []
def check(name, ok, detail=""):
    results.append((name, bool(ok), detail)); print(("ok   " if ok else "FAIL ") + name + (f"  [{detail}]" if detail != "" else ""), flush=True)
def done():
    print(f"{VIEW}: {sum(r[1] for r in results)} of {len(results)} passed")
