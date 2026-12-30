#!/usr/bin/env bash
# The Linux keychain store against a real Secret Service (feature brief 0001, section 7.4; AC-16, AC-17).
#
#   scripts/secrets/check-libsecret.sh [Debug|Release]
#
# Everything runs on a PRIVATE D-Bus session with a private HOME and no display, as spike S5 did. The user's
# own session bus and keyring are never used: the bus address, DISPLAY and WAYLAND_DISPLAY are removed, HOME
# and the XDG folders point at a scratch folder, and the harness refuses to run its secrets command anywhere
# else. Every value stored is a dummy. Needs: dbus-run-session, gnome-keyring-daemon, secret-tool, busctl, gdbus,
# python3 with dbus and gi. Build the harness first:
#   dotnet build tests/Saffron.Engine.Harness/Saffron.Engine.Harness.csproj
set -u
here="$(dirname "$(readlink -f "$0")")"
root="$(readlink -f "$here/../..")"
H="$root/tests/Saffron.Engine.Harness/bin/${1:-Debug}/net11.0/saffron-harness"
[ -x "$H" ] || { echo "build the harness first: dotnet build $root/tests/Saffron.Engine.Harness/Saffron.Engine.Harness.csproj"; exit 2; }
for tool in dotnet dbus-run-session gnome-keyring-daemon secret-tool busctl gdbus python3; do
  command -v "$tool" >/dev/null || { echo "missing: $tool"; exit 2; }
done
# The harness finds its runtime through DOTNET_ROOT: under a private HOME a per-user install is not found otherwise.
export DOTNET_ROOT="${DOTNET_ROOT:-$(dirname "$(readlink -f "$(command -v dotnet)")")}"

S="$(mktemp -d "${TMPDIR:-/tmp}/sfs.XXXXXX")"   # short: gnome-keyring's control socket path must fit in 108 bytes
R="$S/results"; : > "$R"
trap 'rm -rf "$S"' EXIT
# Nothing a bus started is left when its command ends, or when this script is stopped.
. "$root/scripts/lib/own-session.sh"
iso() { # name, command...
  local h="$S/home-$1"; mkdir -p "$h" "$S/rt-$1"; chmod 700 "$S/rt-$1"; shift
  in_own_session env -u DBUS_SESSION_BUS_ADDRESS -u DISPLAY -u WAYLAND_DISPLAY -u XAUTHORITY \
    HOME="$h" XDG_DATA_HOME="$h/.local/share" XDG_CONFIG_HOME="$h/.config" XDG_CACHE_HOME="$h/.cache" \
    XDG_RUNTIME_DIR="${h/home-/rt-}" SAFFRON_HARNESS_PRIVATE_BUS=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 "$@"
}
expect() {
  if printf '%s' "$3" | grep -q -E -- "$2"; then echo "ok   $1: $3" >> "$R"; else echo "FAIL $1: expected /$2/, got: $3" >> "$R"; fi
}
under_100ms() { # label, harness output
  local ms; ms="$(printf '%s' "$2" | sed -n 's/.* in \([0-9]*\) ms$/\1/p')"
  if [ -n "$ms" ] && [ "$ms" -lt 100 ]; then echo "ok   $1: ${ms} ms" >> "$R"; else echo "FAIL $1: not under 100 ms: $2" >> "$R"; fi
}
files_written() { find "$S/home-$1" "$S/rt-$1" -type f | wc -l; }

# 1. No session bus at all: the library is never called.
for op in get exists set delete; do
  out="$(printf 'dummy' | iso nobus timeout 60 "$H" secrets $op dummy-kind check --prompt 2>&1 | tail -1)"
  expect "no bus: $op" "^$op: Unavailable\(NoSessionBus\) in [0-9]+ ms$" "$out"
  under_100ms "no bus: $op is quick" "$out"
done
expect "no bus: no file written" '^0$' "$(files_written nobus)"

# 2. A bus with no Secret Service provider on it.
for op in get exists set delete; do
  out="$(printf 'dummy' | iso noprov timeout 60 dbus-run-session --config-file="$here/private-bus.conf" -- "$H" secrets $op dummy-kind check --prompt 2>&1 | tail -1)"
  expect "no provider: $op" "^$op: Unavailable\(NoProvider\) in [0-9]+ ms$" "$out"
  under_100ms "no provider: $op is quick" "$out"
done
expect "no provider: no file written" '^0$' "$(files_written noprov)"

# 3. A real gnome-keyring on a private bus: unlocked, locked, prompt dismissed, unlocked again.
iso keyring timeout 300 dbus-run-session --config-file="$here/private-bus.conf" -- "$here/check-libsecret-on-bus.sh" "$H" "$S" "$R"
expect "keyring: only the keyring's own files were written" '^(keyrings/[a-z.]+ ?)+$' \
  "$(find "$S/home-keyring" -type f | sed "s|$S/home-keyring/.local/share/||" | sort | tr '\n' ' ' | sed 's/ $//')"

# 4. The guard: outside a private bus the harness does nothing.
expect "guard: refuses without the marker" 'refusing' "$(env -u SAFFRON_HARNESS_PRIVATE_BUS "$H" secrets get dummy-kind check 2>&1 | tail -1)"

cat "$R"
failed="$(grep -c '^FAIL' "$R")"
echo "$(grep -c '^ok' "$R") passed, $failed failed"
[ "$failed" -eq 0 ]
