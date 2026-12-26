"""'Run again in my shell': an agent's command text put on the user's prompt. Nothing may run until the user presses Return."""
import os, sys, unicodedata
from term import *
import xinput
home = OUT + "/home"


def clean(text):
    """What Saffron must do: line ends to \\n, then drop every control (Cc: C0, DEL, C1) but \\n, every invisible format character
    (Cf: bidi overrides, zero-width) and line separators (Zl, Zp), and trailing newlines. Tab becomes a space: it completes."""
    text = text.replace("\r\n", "\n").replace("\r", "\n").replace("\t", " ")
    return "".join(c for c in text if c == "\n" or unicodedata.category(c) not in ("Cc", "Cf", "Zl", "Zp", "Cs")).rstrip("\n")


T = "touch ran"
CASES = {"plain": T, "trailing newline": T + "\n", "two lines": "echo a\n" + T + "\n", "carriage return": T + "\r", "end of bracket": "echo a\x1b[201~\n" + T + "\n", "end of bracket, 8-bit": "echo a\u009b201~\n" + T + "\r",
         "Ctrl+O (bash: run and fetch next)": T + "\x0f", "Ctrl+J": T + "\x0a", "Ctrl+C then a line": "x\x03" + T + "\r", "Ctrl+X Ctrl+E": T + "\x18\x05", "Ctrl+V Ctrl+M": "\x16\x0d" + T + "\r", "Alt+Return": T + "\x1b\r",
         "bidi override": "echo \u202egnp.exe\u202c", "backspaces hide the start": T + "; echo hi" + "\x08" * 9, "nested start": "\x1b[200~" + T + "\n"}


def ready():
    # Interrupt whatever is left on the line, clear, and wait for an empty prompt.
    send("\x03"); time.sleep(.1); send("clear\r")
    until(lambda s: [l.strip() for l in s["screen"] if l.strip()] == ["READY>"], "prompt", 4)
    if os.path.exists(home + "/ran"): os.remove(home + "/ran")


def ran(): time.sleep(.25); return os.path.exists(home + "/ran")


xinput.click(20, 20)
# Ctrl+X Ctrl+E opens $EDITOR on the line and runs what it leaves: here an editor that changes nothing.
for shell, start in (("bash", "export EDITOR=true VISUAL=true; PS1='READY> '\r"), ("fish", "fish --no-config -C 'function fish_prompt; echo -n \"READY> \"; end'\r")):
    if shell != sys.argv[1]: continue
    send(start); time.sleep(1.2 if shell == "fish" else .3)
    print(f"--- {shell}: prompt state {ask('prompt')}")
    raw, bracket_only, safe = [], [], []
    for name, text in CASES.items():
        ready(); send(text.encode()); raw += [name] if ran() else []
        ready(); send(b"\x1b[200~" + text.encode() + b"\x1b[201~"); bracket_only += [name] if ran() else []
        ready(); paste(clean(text)); safe += [name] if ran() else []
        if name == "two lines": xinput.capture(f"{OUT}/two-lines-{shell}.png"); check(f"{shell}: two lines wait on the prompt", any(T in l for l in state()["screen"]))
    print(f"{shell}: runs by itself when typed raw: {raw}\n{shell}: ...when only wrapped in brackets: {bracket_only}")
    check(f"{shell}: cleaned and pasted, none of {len(CASES)} run", not safe, safe)
    ready(); paste(clean(CASES["trailing newline"])); time.sleep(.2); xinput.key("Return"); check(f"{shell}: Return then runs it", ran())
    ready(); send("sleep 5\r"); time.sleep(.3); busy = ask("prompt"); send("\x03"); time.sleep(.3); idle = ask("prompt")
    check(f"{shell}: a running program can be told from the prompt", not busy["shellInForeground"] and idle["shellInForeground"], [busy, idle])
if sys.argv[1] == "bash":
    send("set -o history; history -s 'touch ran'\r"); ready(); paste(clean("echo !touch")); xinput.key("Return"); time.sleep(.3)
    print("bash history expansion, 'echo !touch' then Return prints:", [l for l in state()["screen"] if l.strip()][:3])
    ready(); send("bind 'set enable-bracketed-paste off'\r"); time.sleep(.2); ready(); print("bash with bracketed paste off:", ask("prompt")); paste(clean("echo a\n" + T + "\necho b"))
    print("  a cleaned command of three lines then runs by itself:", ran())
done()
