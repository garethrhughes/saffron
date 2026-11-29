#!/usr/bin/env python3
"""Captures the screen at the S2 harness's markers, then waits for s2.json. usage: drive_s2.py <out-dir>"""
import os
import sys
import time

import xinput

out = sys.argv[1]
markers = sys.argv[2:] or ["s2-stream-noassist", "s2-stream-stick", "s2-stream-remeasure"]
for marker in markers:
    for _ in range(1200):
        if os.path.exists(f"{out}/{marker}") or os.path.exists(f"{out}/s2.json"):
            break
        time.sleep(0.05)
    time.sleep(0.2)
    xinput.capture(f"{out}/{marker}.png")
for _ in range(1200):
    if os.path.exists(f"{out}/s2.json"):
        break
    time.sleep(0.1)
