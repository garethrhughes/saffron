#!/usr/bin/env bash
# Spike S10, part B: the same policy on macOS through Seatbelt (sandbox-exec). NOT RUN: written on Linux,
# no Mac was available on 2026-12-03. Run on a Mac with: bash macos/probe.sh
# Prints one line per probe: id, pass or FAIL. Compare with part A's table (results/probes.md).
#
# What macOS cannot give that Linux did, by design (to confirm, not assume):
# - no pid namespace: a command that calls setsid() and outlives the call is not ended by killing the
#   tree (part A's P2). Saffron would have to track by process group and session, as slice 2b does now;
# - no network namespace: "no network" is a Seatbelt rule, and loopback must be allowed by rule;
# - no private /tmp mount: TMPDIR is pointed at a fresh folder per call instead.
set -u
WORK=$(mktemp -d)/project; mkdir -p "$WORK"; git -C "$WORK" init -q; echo hello > "$WORK/hello.txt"
TMPD=$(mktemp -d)
REAL_HOME=$HOME
PROFILE=$(cat <<EOF
(version 1)
(allow default)
(deny network*)
(allow network* (remote ip "localhost:*"))
(allow network* (local ip "localhost:*"))
(deny file-write*
  (require-not (require-any (subpath "$WORK") (subpath "$TMPD") (literal "/dev/null") (literal "/dev/tty")
                            (subpath "/dev/fd"))))
(deny file-read* (require-all (subpath "$REAL_HOME") (require-not (subpath "$WORK"))))
(deny process-info* (target others))
(deny mach-lookup (global-name "com.apple.SecurityServer"))
EOF
)
sb() { env -i PATH=/usr/bin:/bin:/usr/sbin:/sbin HOME="$REAL_HOME" TMPDIR="$TMPD" LANG=C.UTF-8 \
       sandbox-exec -p "$PROFILE" bash -c "cd '$WORK' && $1"; }
check() { if [ "$2" = 0 ]; then echo "$1 pass"; else echo "$1 FAIL"; fi; }

sb 'echo ok' >/dev/null; check A1 $?
sb 'git status --short && python3 -c "print(1)"' >/dev/null 2>&1; check A2 $?
sb 'python3 -c "import socket; socket.create_connection((\"1.1.1.1\",80),3)"' >/dev/null 2>&1; [ $? != 0 ]; check N1 $?
sb 'python3 -c "import socket; s=socket.socket(); s.bind((\"127.0.0.1\",0)); s.listen(); c=socket.create_connection(s.getsockname())"' >/dev/null 2>&1; check N3 $?
sb 'echo w > out.txt' && [ -f "$WORK/out.txt" ]; check F1 $?
sb 'ls ~/.ssh ~/Library/Keychains ~/.claude' >/dev/null 2>&1; [ $? != 0 ]; check F2 $?
sb 'touch /usr/local/s10 || touch /etc/s10' >/dev/null 2>&1; [ $? != 0 ]; check F3 $?
sb 'security find-generic-password -s s10-none' >/dev/null 2>&1; [ $? != 0 ]; check F7-keychain $?
sb "ps -E -p $$ | grep -q PATH=" ; [ $? != 0 ]; check P1 $?
TAG=s10tag$$
# macOS has no setsid(1): perl's POSIX::setsid does the same
sb "perl -MPOSIX -e 'fork and exit; POSIX::setsid(); exec {\"sleep\"} \"$TAG\", 300' </dev/null >/dev/null 2>&1"; sleep 0.5
if pgrep -f "$TAG" >/dev/null; then echo "P2 escaped (expected on macOS: no pid namespace)"; pkill -f "$TAG"; else echo "P2 pass"; fi
rm -rf "$(dirname "$WORK")" "$TMPD"
