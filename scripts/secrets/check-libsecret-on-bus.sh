#!/usr/bin/env bash
# Run INSIDE a private bus by check-libsecret.sh. $1 = harness, $2 = scratch folder, $3 = results file.
# Starts a real gnome-keyring-daemon with a throwaway password on that bus and walks the store through
# unlocked, locked, locked with the prompt dismissed, and unlocked again.
set -u
H="$1"; S="$2"; R="$3"
here="$(dirname "$(readlink -f "$0")")"
case "${DBUS_SESSION_BUS_ADDRESS:-}" in
  ""|*"/run/user/"*) echo "refusing: this is not a private bus"; exit 99 ;;
esac

expect() { # label, expected pattern, actual
  if printf '%s' "$3" | grep -q -E -- "$2"; then echo "ok   $1: $3" >> "$R"; else echo "FAIL $1: expected /$2/, got: $3" >> "$R"; fi
}
harness() { timeout 60 "$H" secrets "$@" 2>&1 | tail -1; }
unlock_keyring() { printf 'throwaway-keyring-password' | gnome-keyring-daemon --unlock --foreground --components=secrets --control-directory="$S/ctl" >> "$S/keyring.log" 2>&1 & }

python3 -I "$here/dismissing-prompter.py" "$S/prompter.log" & PROMPTER=$!
unlock_keyring; KEYRING=$!
cleanup() { kill "$KEYRING" "$PROMPTER" 2>/dev/null; wait 2>/dev/null; }
trap cleanup EXIT
# Waits for the keyring to own its name on the bus: gdbus is told when the owner appears (NameOwnerChanged), so nothing
# is asked again on a timer (feature 0014). The timeout is a hang guard only.
gdbus wait --session --timeout 30 org.freedesktop.secrets
expect "provider is gnome-keyring" 'gnome-keyring' "$(busctl --user status org.freedesktop.secrets 2>/dev/null | grep -E '^Comm=')"

# Unlocked: the round trip.
expect "unlocked: get before set"      '^get: NotFound in [0-9]+ ms$'           "$(harness get dummy-kind check)"
expect "unlocked: set"                 '^set: Done in [0-9]+ ms$'               "$(printf 'dummy-value-é-17chr' | harness set dummy-kind check)"
expect "unlocked: get"                 '^get: Found length=19 in [0-9]+ ms$'    "$(harness get dummy-kind check)"
expect "unlocked: replace"             '^set: Done in [0-9]+ ms$'               "$(printf 'second-dummy' | harness set dummy-kind check)"
expect "unlocked: exists"              '^exists: Present in [0-9]+ ms$'         "$(harness exists dummy-kind check)"
expect "unlocked: another id is absent" '^exists: Absent in [0-9]+ ms$'         "$(harness exists dummy-kind other)"
expect "unlocked: get the replacement" '^get: Found length=12 in [0-9]+ ms$'    "$(harness get dummy-kind check)"
expect "unlocked: another id is apart" '^get: NotFound in [0-9]+ ms$'           "$(harness get dummy-kind other)"
expect "unlocked: delete"              '^delete: Done in [0-9]+ ms$'            "$(harness delete dummy-kind check)"
expect "unlocked: get after delete"    '^get: NotFound in [0-9]+ ms$'           "$(harness get dummy-kind check)"
expect "unlocked: delete what is gone" '^delete: Done in [0-9]+ ms$'            "$(harness delete dummy-kind check)"

# Locked. The trap of spike S5: the library answers "no such item"; the store must answer Locked.
printf 'dummy-locked-case' | harness set dummy-kind locked > /dev/null
secret-tool lock --collection=login
expect "the collection is locked"      'true'                                   "$(busctl --user get-property org.freedesktop.secrets /org/freedesktop/secrets/collection/login org.freedesktop.Secret.Collection Locked)"
prompts() { grep -c PerformPrompt "$S/prompter.log" 2>/dev/null || true; }
prompts_before="$(prompts)"
expect "locked: get, no prompt"        '^get: Unavailable\(Locked\) in [0-9]+ ms$'    "$(harness get dummy-kind locked)"
expect "locked: get did not prompt"    "^${prompts_before}$"                          "$(prompts)"
expect "locked: exists, no prompt"     '^exists: Unavailable\(Locked\) in [0-9]+ ms$' "$(harness exists dummy-kind locked)"
expect "locked: exists did not prompt" "^${prompts_before}$"                          "$(prompts)"
expect "locked: missing item"          '^get: NotFound in [0-9]+ ms$'                 "$(harness get dummy-kind never-stored)"
expect "locked: that did not prompt"   "^${prompts_before}$"                          "$(prompts)"
expect "locked: set, no prompt"        '^set: Unavailable\(Locked\) in [0-9]+ ms$'    "$(printf 'x' | harness set dummy-kind new-while-locked)"
expect "locked: set did not prompt"    "^${prompts_before}$"                          "$(prompts)"
expect "locked: delete, no prompt"     '^delete: Unavailable\(Locked\) in [0-9]+ ms$' "$(harness delete dummy-kind locked)"
expect "locked: delete did not prompt" "^${prompts_before}$"                          "$(prompts)"
expect "locked: get, prompt dismissed"    '^get: Unavailable\(Locked\) in [0-9]+ ms$'    "$(harness get dummy-kind locked --prompt)"
expect "locked: set, prompt dismissed"    '^set: Unavailable\(Locked\) in [0-9]+ ms$'    "$(printf 'x' | harness set dummy-kind new-while-locked --prompt)"
expect "locked: delete, prompt dismissed" '^delete: Unavailable\(Locked\) in [0-9]+ ms$' "$(harness delete dummy-kind locked --prompt)"
expect "locked: the prompter was asked"   '^[1-9]'                                       "$(( $(prompts) - prompts_before ))"
expect "still locked"                  'true'                                   "$(busctl --user get-property org.freedesktop.secrets /org/freedesktop/secrets/collection/login org.freedesktop.Secret.Collection Locked)"

# One process that reads, waits while the keyring is unlocked from outside, and reads again: the store must
# tell what the keyring is now, not what it saw the first time. Then the same the other way round.
# Named pipes, not a sleep: the harness says on the first when its first read is done, and reads the second until the
# keyring has been changed (feature 0014). Each end waits for the other, so neither side guesses at a moment.
mkfifo "$S/read-1" "$S/go-1"
timeout 60 "$H" secrets get-twice dummy-kind locked "$S/read-1" "$S/go-1" > "$S/twice-1" 2>&1 &
TWICE=$!
timeout 60 cat "$S/read-1" > /dev/null
python3 -I "$here/unlock-private-keyring.py" throwaway-keyring-password
expect "unlocked again"                'false'                                  "$(busctl --user get-property org.freedesktop.secrets /org/freedesktop/secrets/collection/login org.freedesktop.Secret.Collection Locked)"
timeout 60 sh -c 'echo go > "$1"' sh "$S/go-1"; wait "$TWICE"
expect "one process: locked, then unlocked" '^get-twice: Unavailable\(Locked\) then Found length=17 in [0-9]+ ms$' "$(tail -1 "$S/twice-1")"

mkfifo "$S/read-2" "$S/go-2"
timeout 60 "$H" secrets get-twice dummy-kind locked "$S/read-2" "$S/go-2" > "$S/twice-2" 2>&1 &
TWICE=$!
timeout 60 cat "$S/read-2" > /dev/null
secret-tool lock --collection=login
timeout 60 sh -c 'echo go > "$1"' sh "$S/go-2"; wait "$TWICE"
expect "one process: unlocked, then locked" '^get-twice: Found length=17 then Unavailable\(Locked\) in [0-9]+ ms$' "$(tail -1 "$S/twice-2")"

# Unlocked again: the item is still there, and can be removed.
python3 -I "$here/unlock-private-keyring.py" throwaway-keyring-password
expect "unlocked again: get"           '^get: Found length=17 in [0-9]+ ms$'    "$(harness get dummy-kind locked)"
expect "unlocked again: delete"        '^delete: Done in [0-9]+ ms$'            "$(harness delete dummy-kind locked)"
expect "unlocked again: gone"          '^get: NotFound in [0-9]+ ms$'           "$(harness get dummy-kind locked)"
