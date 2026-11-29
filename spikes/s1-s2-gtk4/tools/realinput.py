"""Real-session helpers for the window-decoration tests on KDE Plasma (Wayland). No synthetic input.

- KWin: small scripts loaded over D-Bus; their print() output is read back from the user journal.
- Spectacle: capture of the active window only.
"""
import json
import os
import subprocess
import tempfile
import time

_counter = 0

WINDOW_JS = """
var list = workspace.windowList();
var found = null;
for (var i = 0; i < list.length; i++) { if (list[i].pid == %(pid)d && list[i].normalWindow) { found = list[i]; } }
var out = { cursor: [workspace.cursorPos.x, workspace.cursorPos.y], found: found !== null };
if (found) {
    %(action)s
    var w = found;
    function rect(r) { return [Math.round(r.x), Math.round(r.y), Math.round(r.width), Math.round(r.height)]; }
    out.caption = w.caption;
    out.frame = rect(w.frameGeometry);
    out.client = rect(w.clientGeometry);
    out.buffer = rect(w.bufferGeometry);
    out.noBorder = w.noBorder;
    out.minimized = w.minimized;
    out.maximizeMode = w.maximizeMode;
    out.tiled = w.tile ? rect(w.tile.absoluteGeometry) : null;
    out.active = workspace.activeWindow === w;
    out.screen = rect(workspace.clientArea(KWin.MaximizeArea, w));
}
print("SPIKEKWIN %(tag)s " + JSON.stringify(out));
"""


def kwin(pid, action=""):
    """Runs a KWin script against the app's window; returns the reported state as a dict."""
    global _counter
    _counter += 1
    tag = f"t{os.getpid()}n{_counter}"
    with tempfile.NamedTemporaryFile("w", suffix=".js", delete=False) as f:
        f.write(WINDOW_JS % {"pid": pid, "action": action, "tag": tag})
        path = f.name
    name = "saffronspike" + tag
    sid = subprocess.run(["qdbus6", "org.kde.KWin", "/Scripting", "org.kde.kwin.Scripting.loadScript", path, name], capture_output=True, text=True).stdout.strip()
    subprocess.run(["qdbus6", "org.kde.KWin", f"/Scripting/Script{sid}", "org.kde.kwin.Script.run"], capture_output=True)
    result = None
    for _ in range(30):
        time.sleep(0.1)
        log = subprocess.run(["journalctl", "--user", "--since", "-20s", "-o", "cat", "--no-pager"], capture_output=True, text=True).stdout
        for line in log.splitlines():
            if f"SPIKEKWIN {tag} " in line:
                result = json.loads(line.split(f"SPIKEKWIN {tag} ", 1)[1])
        if result is not None:
            break
    subprocess.run(["qdbus6", "org.kde.KWin", "/Scripting", "org.kde.kwin.Scripting.unloadScript", name], capture_output=True)
    os.unlink(path)
    return result


def capture_active_window(path):
    """Spectacle, active window only (with its shadow), no notification."""
    subprocess.run(["spectacle", "-b", "-n", "-a", "-o", path], capture_output=True, timeout=20)
    return os.path.exists(path)
