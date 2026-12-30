#!/usr/bin/env bash
# The user's own shells on the real engine (feature 0045): the terminal-engine fixture (check-terminal-engine.sh says what it is), and in its drawer a real bash, then a real fish, in a real terminal,
# started as Saffron starts the user's. Only the account is made up: the program is the run's and the home folder is its own, so no settings, history or files of whoever runs this are read or written.
#
#   scripts/fidelity/check-shell-engine.sh <empty out-dir> [Debug]
#
# drive_shell_engine.py says what is done. Then on disk: no log holds what was typed, printed, selected or attached, a program's name or the project's; nothing of the deleted thread is in Saffron's
# data; no shell, program or command is left running; the project's own folder is as it was.
# Everything but the evidence is under one throwaway root, /var/tmp/saffron-se-<id>, deleted at the end (KEEP=1 keeps it). SHELLS narrows what runs, as in SHELLS=/usr/bin/fish.
# Needs: bash, fish, vim, kwin_x11, at-spi2-core, python3 with gi (Atspi), ffmpeg, setxkbmap, bubblewrap, libseccomp2, git.
set -u

fail() { echo "check-shell-engine: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-shell-engine.sh <empty out-dir> [Debug]"
for tool in vim setxkbmap; do command -v "$tool" > /dev/null || fail "$tool is not installed"; done
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
mkdir -p "$1" || fail "cannot create $1"
OUT="$(readlink -f "$1")"
CONFIGURATION="${2:-Debug}"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
export SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/$CONFIGURATION/net11.0/Saffron"
[ -x "$SAFFRON_APP" ] || fail "$SAFFRON_APP is not built"
export GTK_IM_MODULE="${GTK_IM_MODULE:-gtk-im-context-simple}"
CHANNEL="${CHANNEL:-saffron-dev}"
. "$REPO/scripts/lib/own-session.sh" # left_count: run-headless.sh stops what a run left, and lists it first
STATUS=0
ROOTS=()

random() { od -An -N4 -tx1 /dev/urandom | tr -d ' \n'; }
ok() { echo "ok   $NAME: $1"; }
bad() { echo "FAIL $NAME: $1"; STATUS=1; }
finish() { for root in "${ROOTS[@]}"; do if [ "${KEEP:-}" = 1 ]; then echo "check-shell-engine: the root is kept: $root"; else rm -rf "$root"; fi; done; }
trap finish EXIT

for SHELL_PATH in ${SHELLS:-/usr/bin/bash /usr/bin/fish}; do
  [ -x "$SHELL_PATH" ] || fail "$SHELL_PATH is not installed"
  NAME="$(basename "$SHELL_PATH")"
  ROOT="/var/tmp/saffron-se-$(random)"
  mkdir "$ROOT" || fail "cannot create $ROOT"
  ROOTS+=("$ROOT")
  AT="$OUT/$NAME"
  mkdir "$AT"
  export SAFFRON_FIXTURE_SHELL="$SHELL_PATH" CANARY="zq$(random)" GONE="xj$(random)"
  export PROJECT="$ROOT/orchard-$CANARY" SAFFRON_SCRIPTED_TURNS="$ROOT/turns"
  export SAFFRON_LIVE_PICK="$PROJECT" SAFFRON_DATA_HOME="$ROOT/data"
  export APPDATA="$SAFFRON_DATA_HOME/saffron-fixtures/$CHANNEL"
  mkdir -p "$PROJECT" "$SAFFRON_SCRIPTED_TURNS" "$ROOT/bin" "$SAFFRON_DATA_HOME"

  cat > "$PROJECT/fails.sh" << 'FAILS'
#!/bin/sh
mkdir -p told
echo ran >> told/ran
echo "FAIL $1 one"
echo "FAIL $1 two"
exit 3
FAILS
  cat > "$PROJECT/say.sh" << SAY
#!/bin/sh
mkdir -p told
{ pwd; ps -o comm= -p \$PPID; echo "\$(tty)"; echo "\$HOME"; } > told/.part
mv told/.part "told/\$1"
echo "said $CANARY"
SAY
  echo 'told/' > "$PROJECT/.gitignore"
  git -C "$PROJECT" init -q -b main && git -C "$PROJECT" add . \
    && git -C "$PROJECT" -c maintenance.auto=false -c gc.auto=0 -c user.name=fixture -c user.email=fixture@invalid commit -qm init || fail "cannot make the project"
  project_state() { git -C "$PROJECT" status --porcelain=v1 --ignored; git -C "$PROJECT" log --all --format=%H; git -C "$PROJECT" stash list; }
  BEFORE="$(project_state)"

  # First on PATH: were anything to look for the CLI and start it, it would find this and say so.
  printf '#!/bin/sh\necho started >> "%s"\nexit 1\n' "$ROOT/cli-started" > "$ROOT/bin/claude"
  chmod +x "$ROOT/bin/claude"

  PATH="$ROOT/bin:$PATH" PRIVATE_HOME=1 GTK_A11Y=atspi WM=kwin_x11 SCREEN_W="${SCREEN_W:-1440}" SCREEN_H="${SCREEN_H:-900}" AFTER_READY="python3 '$HERE/drive_shell_engine.py' '$AT'" \
      "$HERE/run-headless.sh" "$ROOT/run" --fidelity-fixture terminal-engine --theme dark > "$AT/drive.log" 2>&1
  if grep -q '^all [0-9]* checks passed$' "$AT/drive.log"; then
    echo "$NAME: $(grep '^all ' "$AT/drive.log")"
  else
    echo "$NAME: FAILED (see $AT/drive.log)"
    STATUS=1
  fi
  grep '^FAIL ' "$AT/drive.log"
  cp "$ROOT/run/app.log" "$AT/app.log"
  cp -r "$SAFFRON_SCRIPTED_TURNS/prompts" "$APPDATA/logs" "$AT/" 2> /dev/null

  LOGS="$APPDATA/logs"
  if [ -z "$(ls -A "$LOGS" 2> /dev/null)" ]; then
    bad "there is no log to look in"
  elif grep -r -a -q -e "$CANARY" -e "$GONE" -e fails.sh -e say.sh -e "vim" -e "sleep" -e "mine>" "$LOGS" "$AT/app.log"; then
    bad "a log holds what was typed, printed or attached, a program's name or the project's"
  else
    ok "no log holds what was typed, printed or attached, a program's name or the project's"
  fi
  if grep -r -a -q '"NotReleased"' "$LOGS"; then bad "a shell's view was taken away and never let go of"; else ok "every shell's view was let go of"; fi
  # The search can find what is there: the first thread is still in the store. The shell's own history is its own business, in the run's home and data folder.
  if grep -r -a -q "$CANARY" "$APPDATA/saffron.db"*; then ok "the kept thread is in the store"; else bad "the kept thread isn't in the store, so the search shows nothing"; fi
  LEFT="$({ grep -r -a -l "$GONE" "$APPDATA"; find "$APPDATA" -name "*$GONE*"; } 2> /dev/null)"
  if [ -z "$LEFT" ]; then ok "nothing of the deleted thread is in Saffron's data"; else bad "the deleted thread is still in: ${LEFT//$ROOT\//}"; fi
  if [ -e "$ROOT/cli-started" ]; then bad "something started the CLI"; else ok "nothing started the CLI"; fi
  HELD="$(left_count "$ROOT/run/left" cwd "^$ROOT/")"
  SLEEPS="$(left_count "$ROOT/run/left" command '^sleep 86400[123]$')"
  if [ "$HELD $SLEEPS" = "0 0" ]; then ok "no shell, program or command is left running"; else bad "left running: $HELD in the run's folders, $SLEEPS of the drive's sleeps"; fi
  if [ "$BEFORE" = "$(project_state)" ]; then ok "the project's own folder is as it was"; else bad "the project's own folder changed"; fi
done
exit "$STATUS"
