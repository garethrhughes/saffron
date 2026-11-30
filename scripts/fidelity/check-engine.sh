#!/usr/bin/env bash
# The whole app on the real engine, end to end, with no model, no token and no real keyring.
# The Linux head (a build with the fidelity hooks) is started with --fidelity-fixture engine: the real
# SaffronEngine, the real SQLite store in a throwaway data folder and the real services, with a scripted
# provider where the CLI adapter is and an in-memory secret store where the keychain is. The window is
# driven by synthetic input and read back over AT-SPI, all inside the isolated session run-headless.sh
# starts (Xvfb, a private bus, no Wayland display); nothing is shown on, or sent to, the real desktop.
#
#   scripts/fidelity/check-engine.sh <empty out-dir> [Debug|Release]
#
# Launches, all but the last two on ONE data folder (<out-dir>/data):
#   a  first run: no token, save one, start, stream, pause, follow-up, events, the failure rows, quit
#   b  relaunch: rows, text and event log restored; then SIGTERM in the middle of a reply
#   c  relaunch: that thread is paused, not failed; then SIGKILL in the middle of a reply
#   d  relaunch: that thread failed and can be retried; then delete a thread
#   runtime  the provider's program reported missing (its own data folder)
#   real     the REAL composition (CLI adapter, libsecret) in a private HOME on a throwaway, empty
#            gnome-keyring: first run shows, a malformed token is refused. No thread is started and no
#            token is used. (PARTS selects; default is all.)
# Then, on disk: the deleted thread's folders and text are gone, the quit stopped the engine, no provider
# child process survives a quit or a SIGTERM, and nothing was written outside the out-dir.
# Needs: kwin_x11, at-spi2-core, python3 with gi (Atspi) and Pillow, xwininfo, xprop, ffmpeg;
#        gnome-keyring-daemon and busctl for the "real" part.
set -u

fail() { echo "check-engine: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-engine.sh <empty out-dir> [Debug|Release]"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
mkdir -p "$1" || fail "cannot create $1"
OUT="$(readlink -f "$1")"
CONFIGURATION="${2:-Debug}"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
export SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/$CONFIGURATION/net11.0/Saffron"
PARTS="${PARTS:-a b c d runtime real}"
CANARY="canary7391"
CHILD_MARK="sleep 86399"
DATA="$OUT/data"
STATUS=0
REAL_SAFFRON="${XDG_DATA_HOME:-$HOME/.local/share}/saffron"
REAL_KEYRINGS="${XDG_DATA_HOME:-$HOME/.local/share}/keyrings"
touch "$OUT/started"

has() { case " $PARTS " in *" $1 "*) return 0 ;; *) return 1 ;; esac; }
ok() { echo "ok   $1"; }
bad() { echo "FAIL $1"; STATUS=1; }
expect() { if [ "$2" = "$3" ]; then ok "$1"; else bad "$1: expected $2, got $3"; fi; }
children() { pgrep -f -c "^$CHILD_MARK\$" || true; }

launch() { # name, scenario, fixture or "", extra environment...
  local name="$1" scenario="$2" fixture="$3"; shift 3
  local arguments=(--theme dark)
  [ -n "$fixture" ] && arguments+=(--fidelity-fixture "$fixture")
  if env GTK_A11Y=atspi WM=kwin_x11 SCREEN_W=1700 SCREEN_H=1100 "$@" \
      AFTER_READY="python3 '$HERE/drive_slice1.py' \"\$OUT\" $scenario" \
      "$HERE/run-headless.sh" "$OUT/$name" "${arguments[@]}" > "$OUT/$name.log" 2>&1; then
    echo "$name: $(tail -n 1 "$OUT/$name.log")"
  else
    echo "$name: FAILED ($(grep -c '^FAIL' "$OUT/$name.log") checks; see $OUT/$name.log)"
    grep '^FAIL' "$OUT/$name.log"
    STATUS=1
  fi
}

logged() { grep -h -o "\"@mt\":\"$2\"" -r "$1/saffron/logs" 2> /dev/null | wc -l; }

BEFORE_CHILDREN="$(children)"

if has a; then
  launch a engine-a engine SAFFRON_DATA_HOME="$DATA"
  [ -f "$DATA/saffron/saffron.db" ] && ok "a: the database is in the run's own data folder" || bad "a: no database in $DATA/saffron"
  expect "a: closing the window stopped the engine" 1 "$(logged "$DATA" 'The engine stopped')"
  expect "a: no provider child is left after the quit" "$BEFORE_CHILDREN" "$(children)"
  expect "a: the canary is in no log file" 0 "$(grep -r -l "$CANARY" "$DATA/saffron/logs" 2> /dev/null | wc -l)"
  expect "a: the dummy token is in no file" 0 "$(grep -r -a -l 'sk-test-token-0123' "$DATA" 2> /dev/null | wc -l)"
  ls "$DATA/saffron/scratch" > "$OUT/scratch-after-a.txt" 2> /dev/null
fi

if has b; then
  launch b engine-b engine SAFFRON_DATA_HOME="$DATA"
  expect "b: SIGTERM stopped the engine" 2 "$(logged "$DATA" 'The engine stopped')"
  expect "b: no provider child is left after SIGTERM" "$BEFORE_CHILDREN" "$(children)"
fi

if has c; then
  launch c engine-c engine SAFFRON_DATA_HOME="$DATA"
  # SIGKILL cannot be caught: the scripted provider's child is an orphan here, as the CLI would be. It is
  # this run's own (run-headless ends everything left in its session); the count is reported, not judged.
  echo "note c: provider children left by SIGKILL after the session was cleaned up: $(( $(children) - BEFORE_CHILDREN ))"
fi

if has d; then
  THREADS_BEFORE="$(ls "$DATA/saffron/scratch" 2> /dev/null | wc -l)"
  launch d engine-d engine SAFFRON_DATA_HOME="$DATA"
  expect "d: the deleted thread's working folder is gone" "$((THREADS_BEFORE - 1))" "$(ls "$DATA/saffron/scratch" 2> /dev/null | wc -l)"
  expect "d: its provider folder is gone too" "$((THREADS_BEFORE - 1))" "$(find "$DATA/saffron/provider" -name transcript.jsonl 2> /dev/null | wc -l)"
  expect "d: the canary is in no file under the data folder" 0 "$(grep -r -a -l "$CANARY" "$DATA" 2> /dev/null | wc -l)"
  expect "d: the quit stopped the engine" 3 "$(logged "$DATA" 'The engine stopped')"
fi

if has runtime; then
  launch runtime engine-runtime engine-runtime-missing
fi

if has real; then
  for tool in gnome-keyring-daemon busctl; do command -v "$tool" > /dev/null || fail "$tool is not installed"; done
  launch real real-first "" PRIVATE_HOME=1 KEYRING=1
  expect "real: the engine started" 1 "$(logged "$OUT/real/data" 'Engine start: {Outcome}')"
  expect "real: closing the window stopped the engine" 1 "$(logged "$OUT/real/data" 'The engine stopped')"
  expect "real: no thread was created" 0 "$(ls "$OUT/real/data/saffron/scratch" 2> /dev/null | wc -l)"
fi

expect "nothing was written to the real Saffron data folder" 0 "$(find "$REAL_SAFFRON" -newer "$OUT/started" 2> /dev/null | wc -l)"
expect "nothing was written to the real keyrings folder" 0 "$(find "$REAL_KEYRINGS" -newer "$OUT/started" 2> /dev/null | wc -l)"
expect "no provider child is left at the end" "$BEFORE_CHILDREN" "$(children)"
exit "$STATUS"
