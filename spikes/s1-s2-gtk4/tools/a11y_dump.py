#!/usr/bin/env python3
"""Reads the app's accessibility tree over AT-SPI (inside the isolated session). usage: a11y_dump.py <out-dir>"""
import json
import sys
import time

import gi

gi.require_version("Atspi", "2.0")
from gi.repository import Atspi  # noqa: E402

out = sys.argv[1]
time.sleep(1.5)
found = []


def walk(node, depth=0):
    try:
        role = node.get_role_name()
        if role in ("push button", "button", "text", "entry", "text box", "toggle button") or depth < 2:
            states = node.get_state_set()
            found.append({"depth": depth, "role": role, "name": node.get_name(), "description": node.get_description(),
                          "focusable": states.contains(Atspi.StateType.FOCUSABLE), "sensitive": states.contains(Atspi.StateType.SENSITIVE),
                          "editable": states.contains(Atspi.StateType.EDITABLE)})
        for i in range(node.get_child_count()):
            walk(node.get_child_at_index(i), depth + 1)
    except Exception as e:  # noqa: BLE001
        found.append({"error": str(e)})


desktop = Atspi.get_desktop(0)
apps = [desktop.get_child_at_index(i) for i in range(desktop.get_child_count())]
for app in apps:
    if app is not None and "pike" in (app.get_name() or ""):
        walk(app)
json.dump({"applications": [a.get_name() for a in apps if a is not None], "nodes": found}, open(f"{out}/a11y.json", "w"), indent=1)
