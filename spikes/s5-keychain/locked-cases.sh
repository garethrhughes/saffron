#!/usr/bin/env bash
# Spike S5, run INSIDE an isolated bus (see failure-modes.sh). $1 = store binary, $2 = scratch dir, $3 = prompter: none|dismiss
B="$1"; S="$2"; MODE="$3"
case "$DBUS_SESSION_BUS_ADDRESS" in *"/run/user/"*) echo "refusing: this is the real session bus"; exit 99;; esac
if [ "$MODE" = dismiss ]; then python3 "$(dirname "$0")/fake-prompter.py" "$S/prompter.log" & PP=$!; sleep 1; fi
printf 'spike-keyring-password' | gnome-keyring-daemon --unlock --foreground --components=secrets --control-directory="$S/ctl-$MODE" >"$S/gkd-$MODE.log" 2>&1 &
GK=$!; for i in 1 2 3 4 5 6 7 8 9 10; do busctl --user status org.freedesktop.secrets >/dev/null 2>&1 && break; sleep 0.5; done
echo "provider on this bus: $(busctl --user status org.freedesktop.secrets 2>/dev/null | grep -E '^Comm=')"
for b in libsecret secret-tool; do
  echo "-- $b: unlocked: set"; printf 'dummy-locked-case' | timeout 30 "$B" $b set dummy locked-$b; 
done
secret-tool lock --collection=login; echo "locked the collection (exit $?)"
busctl --user get-property org.freedesktop.secrets /org/freedesktop/secrets/collection/login org.freedesktop.Secret.Collection Locked
for b in libsecret secret-tool; do
  echo "-- $b: LOCKED: get";  timeout 30 "$B" $b get dummy locked-$b 2>&1 | cut -c1-300; echo "exit=${PIPESTATUS[0]}"
  echo "-- $b: LOCKED: set";  printf 'dummy-2' | timeout 30 "$B" $b set dummy locked-new-$b 2>&1 | cut -c1-300; echo "exit=${PIPESTATUS[0]}"
  echo "-- $b: LOCKED: del";  timeout 30 "$B" $b del dummy locked-$b 2>&1 | cut -c1-300; echo "exit=${PIPESTATUS[0]}"
done
busctl --user get-property org.freedesktop.secrets /org/freedesktop/secrets/collection/login org.freedesktop.Secret.Collection Locked
kill $GK ${PP:-} 2>/dev/null; wait 2>/dev/null
[ -f "$S/prompter.log" ] && { echo "prompter saw:"; sort "$S/prompter.log" | uniq -c; rm -f "$S/prompter.log"; }
