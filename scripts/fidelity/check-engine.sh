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
#   twice    a second launch on the same data, then an activation from outside: one window, one engine,
#            and the second launch exits 0 (its own data folder)
#   real     the REAL composition (CLI adapter, libsecret) in a private HOME on a throwaway, empty
#            gnome-keyring: first run shows, a malformed token is refused. No thread is started and no
#            token is used.
#   release  the Release build, if it is built: it has no fixture (the switch exits non-zero), its
#            assembly holds neither the scripted provider nor the in-memory secret store, and its real
#            composition shows the first run on a throwaway keyring. (PARTS selects; default is all.)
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
PARTS="${PARTS:-a b c d runtime twice real release}"
CANARY="canary7391"
CHILD_MARK="sleep 86399"
. "$REPO/scripts/lib/own-session.sh" # left_count: run-headless.sh stops what a run left, and lists it first
DATA="$OUT/data"
# The build channel names the data folder and the application id (ADR 0044): a Debug build is saffron-dev, a
# Release build saffron. CHANNEL is the one SAFFRON_APP was built on.
case "$CONFIGURATION" in Release) CHANNEL="${CHANNEL:-saffron}" ;; *) CHANNEL="${CHANNEL:-saffron-dev}" ;; esac
APPLICATION_ID="dev.saffron.app${CHANNEL#saffron}"
APPLICATION_ID="${APPLICATION_ID/-/.}"
# A fixture keeps its data in a folder of its own, never the one the real app uses.
APPDATA="$DATA/saffron-fixtures/$CHANNEL"
STATUS=0
REAL_SAFFRON="${XDG_DATA_HOME:-$HOME/.local/share}/$CHANNEL"
REAL_KEYRINGS="${XDG_DATA_HOME:-$HOME/.local/share}/keyrings"
touch "$OUT/started"

has() { case " $PARTS " in *" $1 "*) return 0 ;; *) return 1 ;; esac; }
ok() { echo "ok   $1"; }
bad() { echo "FAIL $1"; STATUS=1; }
expect() { if [ "$2" = "$3" ]; then ok "$1"; else bad "$1: expected $2, got $3"; fi; }
# The provider's children that a launch left, before run-headless.sh stopped them.
children() { left_count "$OUT/$1/left" command "^$CHILD_MARK\$"; }

launch() { # name, scenario, fixture or "", extra environment...
  local name="$1" scenario="$2" fixture="$3"; shift 3
  local arguments=(--theme dark)
  [ -n "$fixture" ] && arguments+=(--fidelity-fixture "$fixture")
  if env GTK_A11Y=atspi WM=kwin_x11 SCREEN_W=1700 SCREEN_H=1100 "$@" \
      AFTER_READY="${BEFORE_DRIVER:-}python3 '$HERE/drive_slice1.py' \"\$OUT\" $scenario" \
      "$HERE/run-headless.sh" "$OUT/$name" "${arguments[@]}" > "$OUT/$name.log" 2>&1; then
    echo "$name: $(tail -n 1 "$OUT/$name.log")"
  else
    echo "$name: FAILED ($(grep -c '^FAIL' "$OUT/$name.log") checks; see $OUT/$name.log)"
    grep '^FAIL' "$OUT/$name.log"
    STATUS=1
  fi
}

logged() { grep -h -o "\"@mt\":\"$2\"" -r "$1/logs" 2> /dev/null | wc -l; }

if has a; then
  launch a engine-a engine SAFFRON_DATA_HOME="$DATA"
  [ -f "$APPDATA/saffron.db" ] && ok "a: the database is in the run's own data folder" || bad "a: no database in $APPDATA"
  expect "a: closing the window stopped the engine" 1 "$(logged "$APPDATA" 'The engine stopped')"
  expect "a: no provider child is left after the quit" 0 "$(children a)"
  expect "a: a fixture wrote nothing to the folder the real app uses" 0 "$(find "$DATA/$CHANNEL" -type f 2> /dev/null | wc -l)"
  expect "a: the canary is in no log file" 0 "$(grep -r -l "$CANARY" "$APPDATA/logs" 2> /dev/null | wc -l)"
  expect "a: the dummy token is in no file" 0 "$(grep -r -a -l 'sk-test-token-0123' "$DATA" 2> /dev/null | wc -l)"
  ls "$APPDATA/scratch" > "$OUT/scratch-after-a.txt" 2> /dev/null
fi

if has b; then
  launch b engine-b engine SAFFRON_DATA_HOME="$DATA"
  expect "b: SIGTERM stopped the engine" 2 "$(logged "$APPDATA" 'The engine stopped')"
  expect "b: no provider child is left after SIGTERM" 0 "$(children b)"
fi

if has c; then
  launch c engine-c engine SAFFRON_DATA_HOME="$DATA"
  # SIGKILL cannot be caught: the scripted provider's child is an orphan here, as the CLI would be. It is
  # this run's own (run-headless stops everything a launch left, so the next start finds none to stop); the count is
  # reported, not judged.
  echo "note c: provider children left by SIGKILL: $(children c)"
fi

if has d; then
  THREADS_BEFORE="$(ls "$APPDATA/scratch" 2> /dev/null | wc -l)"
  launch d engine-d engine SAFFRON_DATA_HOME="$DATA"
  expect "d: the deleted thread's working folder is gone" "$((THREADS_BEFORE - 1))" "$(ls "$APPDATA/scratch" 2> /dev/null | wc -l)"
  expect "d: its provider folder is gone too" "$((THREADS_BEFORE - 1))" "$(find "$APPDATA/provider" -name transcript.jsonl 2> /dev/null | wc -l)"
  expect "d: the canary is in no file under the data folder" 0 "$(grep -r -a -l "$CANARY" "$DATA" 2> /dev/null | wc -l)"
  expect "d: the quit stopped the engine" 3 "$(logged "$APPDATA" 'The engine stopped')"
fi

if has runtime; then
  launch runtime engine-runtime engine-runtime-missing
fi

if has twice; then
  command -v gapplication > /dev/null || fail "gapplication is not installed"
  # Inside the session, before the driver looks: the same head launched a second time on the same data,
  # then an activation sent to the running one from outside, as a desktop could send it.
  BEFORE_DRIVER="'$SAFFRON_APP' --fidelity-fixture engine --theme dark > \"\$OUT/second.log\" 2>&1; echo \$? > \"\$OUT/second.exit\"; sleep 2; gapplication launch $APPLICATION_ID.fixture; sleep 3; "
  launch twice twice engine
  BEFORE_DRIVER=""
  TWICE="$OUT/twice/data/saffron-fixtures/$CHANNEL"
  expect "twice: one app start in the log" 1 "$(logged "$TWICE" 'Saffron {Version} started on {Platform} with theme {Theme}')"
  expect "twice: one window created" 1 "$(logged "$TWICE" 'Main window created after {ElapsedMilliseconds} ms')"
  expect "twice: one engine start" 1 "$(logged "$TWICE" 'Engine start: {Outcome}')"
  expect "twice: one engine stop" 1 "$(logged "$TWICE" 'The engine stopped')"
fi

if has real; then
  for tool in gnome-keyring-daemon busctl; do command -v "$tool" > /dev/null || fail "$tool is not installed"; done
  launch real real-first "" PRIVATE_HOME=1 KEYRING=1
  expect "real: the engine started" 1 "$(logged "$OUT/real/data/$CHANNEL" 'Engine start: {Outcome}')"
  expect "real: closing the window stopped the engine" 1 "$(logged "$OUT/real/data/$CHANNEL" 'The engine stopped')"
  expect "real: no thread was created" 0 "$(ls "$OUT/real/data/$CHANNEL/scratch" 2> /dev/null | wc -l)"
fi

if has release; then
  RELEASE="$REPO/src/Saffron.App.Linux/bin/Release/net11.0"
  if [ ! -x "$RELEASE/Saffron" ]; then
    bad "release: $RELEASE/Saffron is not built (dotnet build Saffron.slnx -c Release)"
  else
    # With no display at all: if the switch were ever accepted, there is still nowhere for a window to open.
    refused() { env -u DISPLAY -u WAYLAND_DISPLAY DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}" "$RELEASE/Saffron" --fidelity-fixture "$1" > "$OUT/release-fixture-$1.log" 2>&1; echo $?; }
    expect "release: --fidelity-fixture engine is refused" 2 "$(refused engine)"
    expect "release: --fidelity-fixture Main is refused" 2 "$(refused Main)"
    expect "release: and it says why" 1 "$(grep -c 'There is no fixture called engine in this build' "$OUT/release-fixture-engine.log")"
    expect "release: the assembly has no scripted provider" 0 "$(grep -c -a 'ScriptedProvider' "$RELEASE/Saffron.dll")"
    expect "release: the assembly has no scripted turns" 0 "$(grep -c -a 'BridgeScriptProvider' "$RELEASE/Saffron.dll")"
    expect "release: the assembly has no in-memory secret store" 0 "$(grep -c -a 'InMemorySecretStore' "$RELEASE/Saffron.dll")"
    expect "release: the assembly has no fake services" 0 "$(grep -c -a 'FakeThreadService' "$RELEASE/Saffron.dll")"
    launch release real-first "" PRIVATE_HOME=1 KEYRING=1 NO_HOOKS=1 SAFFRON_APP="$RELEASE/Saffron"
    expect "release: the engine started" 1 "$(logged "$OUT/release/data/saffron" 'Engine start: {Outcome}')"
    expect "release: closing the window stopped the engine" 1 "$(logged "$OUT/release/data/saffron" 'The engine stopped')"
    expect "release: a dev build's data folder was not touched" 0 "$(ls -A "$OUT/release/data/saffron-dev" 2> /dev/null | wc -l)"
  fi
fi

expect "nothing was written to the real Saffron data folder" 0 "$(find "$REAL_SAFFRON" -newer "$OUT/started" 2> /dev/null | wc -l)"
expect "nothing was written to an installed Saffron's data folder" 0 "$(find "${XDG_DATA_HOME:-$HOME/.local/share}/saffron" -newer "$OUT/started" 2> /dev/null | wc -l)"
expect "nothing was written to the real keyrings folder" 0 "$(find "$REAL_KEYRINGS" -newer "$OUT/started" 2> /dev/null | wc -l)"
for launched in d runtime twice real release; do
  if has "$launched"; then expect "$launched: no provider child is left at the end" 0 "$(children "$launched")"; fi
done
exit "$STATUS"
