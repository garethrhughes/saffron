#!/usr/bin/env bash
# The terminal drawer on the real engine (feature 0044): the terminal-engine fixture is the production composition (engine, SQLite store, the
# saffron-bridge program and its hub, the command sandbox, Saffron's git) with a scripted provider where the CLI adapter is and an in-memory secret
# store. No CLI, no login, no model and no network. In the isolated session run-headless.sh starts, with a home, a data folder and a throwaway
# project of the run's own.
#
#   scripts/fidelity/check-terminal-engine.sh <empty out-dir> [Debug]
#
# Two launches of drive_terminal_engine.py on one data folder, first and again (it says what each does), at 1440x900. Then on disk: no log holds a
# command, a printed line, a word of a message or the project's name; nothing of the deleted thread is left in the data folder; no CLI was started;
# no command and no bridge is left running; nothing was written into the project but its worktrees' own records.
# The commands print and end when the driver tells them to, by a file in the thread's folder. Everything but the evidence is under one throwaway root,
# /var/tmp/saffron-te-<id>, deleted at the end (KEEP=1 keeps it): outside every repository, and short enough for the hub's socket.
# Needs: kwin_x11, at-spi2-core, python3 with gi (Atspi) and Pillow, ffmpeg, bubblewrap, libseccomp2, git.
set -u

fail() { echo "check-terminal-engine: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-terminal-engine.sh <empty out-dir> [Debug]"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
mkdir -p "$1" || fail "cannot create $1"
OUT="$(readlink -f "$1")"
CONFIGURATION="${2:-Debug}"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
export SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/$CONFIGURATION/net11.0/Saffron"
[ -x "$SAFFRON_APP" ] || fail "$SAFFRON_APP is not built"
CHANNEL="${CHANNEL:-saffron-dev}"
. "$REPO/scripts/lib/own-session.sh" # left_count: run-headless.sh stops what a run left, and lists it first
STATUS=0

random() { od -An -N4 -tx1 /dev/urandom | tr -d ' \n'; }
ok() { echo "ok   $1"; }
bad() { echo "FAIL $1"; STATUS=1; }

ROOT="/var/tmp/saffron-te-$(random)"
mkdir "$ROOT" || fail "cannot create $ROOT"
trap '[ "${KEEP:-}" = 1 ] && echo "check-terminal-engine: the root is kept: $ROOT" || rm -rf "$ROOT"' EXIT
# In every command, printed line, message and the project's name; the second only in what the deleted thread has.
export CANARY="zq$(random)" GONE="xj$(random)"
export PROJECT="$ROOT/orchard-$CANARY" SAFFRON_SCRIPTED_TURNS="$ROOT/turns"
export SAFFRON_LIVE_PICK="$PROJECT" SAFFRON_DATA_HOME="$ROOT/data"
export APPDATA="$SAFFRON_DATA_HOME/saffron-fixtures/$CHANNEL"
mkdir -p "$PROJECT" "$SAFFRON_SCRIPTED_TURNS" "$ROOT/bin" "$SAFFRON_DATA_HOME"

cat > "$PROJECT/steps.sh" << 'STEPS'
#!/bin/sh
# steps.sh <name>: prints told/<name>-1, then told/<name>-2 and so on, each when it is there, and ends with the code in told/<name>-end.
step=1
while :; do
  if [ -e "told/$1-$step" ]; then
    cat "told/$1-$step"
    step=$((step + 1))
  elif [ -e "told/$1-end" ]; then
    exit "$(cat "told/$1-end")"
  else
    sleep 0.1
  fi
done
STEPS
echo 'told/' > "$PROJECT/.gitignore"
git -C "$PROJECT" init -q -b main && git -C "$PROJECT" add . \
  && git -C "$PROJECT" -c maintenance.auto=false -c gc.auto=0 -c user.name=fixture -c user.email=fixture@invalid commit -qm init || fail "cannot make the project"
project_state() { git -C "$PROJECT" status --porcelain=v1 --ignored; git -C "$PROJECT" log --all --format=%H; git -C "$PROJECT" stash list; }
BEFORE="$(project_state)"

# First on PATH: were anything to look for the CLI and start it, it would find this and say so.
printf '#!/bin/sh\necho "$@" >> "%s"\nexit 1\n' "$ROOT/cli-started" > "$ROOT/bin/claude"
chmod +x "$ROOT/bin/claude"

for PHASE in first again; do
  if PATH="$ROOT/bin:$PATH" PRIVATE_HOME=1 GTK_A11Y=atspi WM=kwin_x11 SCREEN_W=1440 SCREEN_H=900 \
      AFTER_READY="python3 '$HERE/drive_terminal_engine.py' '$OUT' $PHASE" \
      "$HERE/run-headless.sh" "$ROOT/$PHASE" --fidelity-fixture terminal-engine --theme dark > "$OUT/$PHASE.log" 2>&1; then
    echo "$PHASE: $(tail -n 1 "$OUT/$PHASE.log")"
  else
    echo "$PHASE: FAILED (see $OUT/$PHASE.log)"
    STATUS=1
  fi
  grep '^FAIL ' "$OUT/$PHASE.log"
  cp "$ROOT/$PHASE/app.log" "$OUT/$PHASE.app.log"
done
cp -r "$SAFFRON_SCRIPTED_TURNS/prompts" "$APPDATA/logs" "$OUT/" 2> /dev/null

LOGS="$APPDATA/logs"
if [ -z "$(ls -A "$LOGS" 2> /dev/null)" ]; then
  bad "there is no log to look in"
elif grep -r -a -q -e "$CANARY" -e "$GONE" -e steps.sh "$LOGS" "$OUT"/*.app.log; then
  bad "a log holds a command, its output, a message or the project's name"
else
  ok "no log holds a command, its output, a message or the project's name"
fi
# The search can find what is there: the first threads are still in the store.
if grep -r -a -q "$CANARY" "$APPDATA/saffron.db"*; then ok "the kept threads are in the store"; else bad "the kept threads aren't in the store, so the search shows nothing"; fi
LEFT="$({ grep -r -a -l "$GONE" "$SAFFRON_DATA_HOME"; find "$SAFFRON_DATA_HOME" -name "*$GONE*"; } 2> /dev/null)"
if [ -z "$LEFT" ]; then ok "nothing of the deleted thread is in the data folder"; else bad "the deleted thread is still in: ${LEFT//$ROOT\//}"; fi
if [ -e "$ROOT/cli-started" ]; then bad "something started the CLI"; else ok "nothing started the CLI"; fi
for PHASE in first again; do
  LEFT="$(left_count "$ROOT/$PHASE/left" command -E "steps.sh ($CANARY|$GONE)")"
  if [ "$LEFT" = 0 ]; then ok "$PHASE: no command is left running"; else bad "$PHASE: commands left running: $LEFT"; fi
  LEFT="$(left_count "$ROOT/$PHASE/left" command "^$(dirname "$SAFFRON_APP")/saffron-bridge")"
  if [ "$LEFT" = 0 ]; then ok "$PHASE: no bridge is left running"; else bad "$PHASE: bridges left running: $LEFT"; fi
done
if [ "$BEFORE" = "$(project_state)" ]; then ok "the project's own folder is as it was"; else bad "the project's own folder changed"; fi
exit "$STATUS"
