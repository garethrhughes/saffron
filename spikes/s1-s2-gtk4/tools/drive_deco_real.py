#!/usr/bin/env python3
"""Window-decoration facts in the real KDE Wayland session, WITHOUT synthetic input.
usage: SPIKE_DECO=<mode> [SPIKE_DECO_STYLE=1] drive_deco_real.py <out-dir>
Starts the app, asks KWin (script over D-Bus) what it did with the window, captures it with Spectacle, drives state
changes from the compositor side (KWin script) and from the app side (GTK's window buttons activated in-process),
then closes the app and gives focus back to the window that had it."""
import json
import os
import subprocess
import sys
import time

import realinput

out = os.path.abspath(sys.argv[1])
os.makedirs(out, exist_ok=True)
for f in ("ready", "cmd"):
    if os.path.exists(f"{out}/{f}"):
        os.remove(f"{out}/{f}")
mode = os.environ.get("SPIKE_DECO", "ssd")
here = os.path.dirname(os.path.abspath(__file__))
env = dict(os.environ, SPIKE_OUT=out, SPIKE_PAGE="shell", SPIKE_FIX="1", SPIKE_QUIT_MS="0", DOTNET_ROOT=os.environ.get("DOTNET_ROOT", os.path.expanduser("~/.dotnet")))
app = subprocess.Popen(["timeout", "60", os.path.join(here, "..", "Spike.Linux", "bin", "Release", "net11.0", "Spike.Linux")], env=env,
                       stdout=open(f"{out}/app.log", "w"), stderr=subprocess.STDOUT)
result = {"mode": mode, "session": os.environ.get("XDG_SESSION_TYPE"), "desktop": os.environ.get("XDG_CURRENT_DESKTOP")}


def log():
    return open(f"{out}/events.log").read().splitlines()


def status():
    lines = [line for line in log() if " status " in line]
    return lines[-1].split(" status ", 1)[1] if lines else ""


def command(text, wait=0.8):
    open(f"{out}/cmd", "w").write(text)
    time.sleep(wait)


try:
    for _ in range(100):
        if os.path.exists(f"{out}/ready"):
            break
        time.sleep(0.1)
    pid = int(subprocess.run(["pgrep", "-P", str(app.pid)], capture_output=True, text=True).stdout.split()[0])
    time.sleep(0.4)
    first = realinput.kwin(pid, "out.prev = workspace.activeWindow ? String(workspace.activeWindow.internalId) : null; workspace.activeWindow = found;")
    prev = first.pop("prev", None)
    first.pop("cursor", None)
    result["kwin"] = first
    f, c = first["frame"], first["client"]
    result["serverSideDecoration"] = {"top": c[1] - f[1], "left": c[0] - f[0], "bottom": (f[1] + f[3]) - (c[1] + c[3]), "right": (f[0] + f[2]) - (c[0] + c[2])}
    result["facts"] = [line.split(" deco facts: ", 1)[1] for line in log() if " deco facts: " in line]
    result["status"] = status()
    time.sleep(0.5)
    result["captured"] = realinput.capture_active_window(f"{out}/real-window.png")

    if mode in ("empty", "late"):
        s = realinput.kwin(pid, "found.setMaximize(true, true);")
        time.sleep(0.8)
        result["kwinMaximise"] = {"status": status(), "frame": realinput.kwin(pid)["frame"]}
        realinput.kwin(pid, "found.setMaximize(false, false);")
        time.sleep(0.8)
        realinput.kwin(pid, "workspace.activeWindow = found; workspace.slotWindowQuickTileLeft();")
        time.sleep(0.9)
        tiled = realinput.kwin(pid)
        result["kwinQuickTileLeft"] = {"status": status(), "frame": tiled["frame"], "tile": tiled["tiled"]}
        realinput.capture_active_window(f"{out}/real-tiled.png")
        realinput.kwin(pid, "found.tile = null; found.setMaximize(false, false);")
        time.sleep(0.8)
        result["afterUntile"] = {"status": status(), "frame": realinput.kwin(pid)["frame"]}

        command("controls?")
        result["controls"] = [line.split(" command: ", 1)[1] for line in log() if " command: controls" in line][-1:]
        command("control maximize", 1.0)
        result["buttonMaximise"] = {"status": status(), "kwinMaximizeMode": realinput.kwin(pid)["maximizeMode"]}
        command("control maximize", 1.0)
        result["buttonRestore"] = {"status": status(), "kwinMaximizeMode": realinput.kwin(pid)["maximizeMode"]}
        command("control minimize", 1.0)
        result["buttonMinimise"] = {"kwinMinimized": realinput.kwin(pid)["minimized"]}
        realinput.kwin(pid, "found.minimized = false; workspace.activeWindow = found;")
        time.sleep(0.8)
        command("layout menu:close")
        command("controls?")
        result["controlsAfterLayout 'menu:close'"] = [line.split(" command: ", 1)[1] for line in log() if " command: controls" in line][-1:]
        realinput.capture_active_window(f"{out}/real-layout-close-only.png")
        command("control close", 1.2)
        result["buttonClose"] = {"closeRequestLogged": any("close-request" in line for line in log()), "processExited": app.poll() is not None}
finally:
    if prev := locals().get("prev"):
        realinput.kwin(1, "")  # no-op, keeps tags moving
        js = "var l = workspace.windowList(); for (var i = 0; i < l.length; i++) { if (String(l[i].internalId) == '%s') { workspace.activeWindow = l[i]; } }" % prev
        with open(f"{out}/restore.js", "w") as fjs:
            fjs.write(js)
        sid = subprocess.run(["qdbus6", "org.kde.KWin", "/Scripting", "org.kde.kwin.Scripting.loadScript", f"{out}/restore.js", "saffronspikerestore"], capture_output=True, text=True).stdout.strip()
        subprocess.run(["qdbus6", "org.kde.KWin", f"/Scripting/Script{sid}", "org.kde.kwin.Script.run"], capture_output=True)
        time.sleep(0.3)
        subprocess.run(["qdbus6", "org.kde.KWin", "/Scripting", "org.kde.kwin.Scripting.unloadScript", "saffronspikerestore"], capture_output=True)
        os.remove(f"{out}/restore.js")
    if app.poll() is None:
        app.terminate()
        app.wait(timeout=10)
    json.dump(result, open(f"{out}/deco-real.json", "w"), indent=1)
print(json.dumps(result, indent=1))
