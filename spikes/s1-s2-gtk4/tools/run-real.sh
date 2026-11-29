#!/bin/bash
# Runs the head once in the real desktop session (a window appears until the harness finishes).
#   tools/run-real.sh <out-dir>     with SPIKE_PAGE etc. in the environment; the app exits by itself (SPIKE_QUIT_MS).
OUT="$(readlink -f "$1")"; mkdir -p "$OUT"; rm -f "$OUT/ready"
export SPIKE_OUT="$OUT" DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}" SPIKE_QUIT_MS="${SPIKE_QUIT_MS:-200}"
exec timeout 120 "$(dirname "$(readlink -f "$0")")/../Spike.Linux/bin/Release/net11.0/Spike.Linux" > "$OUT/app.log" 2>&1
