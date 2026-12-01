#!/usr/bin/env bash
# V2d-19 (review round 1, infosec F-8): with the core limit 0, as CoreFileLimit sets it for the app and so for
# every git it starts, does a git that dies of SIGBUS leave anything with the system (systemd-coredump, apport)?
# Control: the same death with the limit raised. Reads only; removes nothing it did not make. Throwaway spike code.
. "$(dirname "$(readlink -f "$0")")/common.sh"
say "where the kernel sends a core"; cat /proc/sys/kernel/core_pattern
count_dumps() { coredumpctl list --no-pager --no-legend 2>/dev/null | wc -l; }
count_crash() { ls /var/crash 2>/dev/null | wc -l; }
die() {  # die <limit>: a child /usr/bin/git ended by SIGBUS under that core limit
  ( ulimit -c "$1" 2>/dev/null; "$GIT" --no-pager -c alias.wait='!sleep 30' wait & p=$!; sleep 0.3
    # the alias runs a shell; the git that waits for it is the process signalled
    kill -BUS "$p"; wait "$p"; echo "limit $(ulimit -c): the child ended with status $?" ); }
new_w c1
say "limit 0"; d0=$(count_dumps); c0=$(count_crash); die 0; sleep 2
echo "coredumpctl entries: before $d0, after $(count_dumps); /var/crash files: before $c0, after $(count_crash)"
if [ "${CONTROL:-}" = 1 ]; then
  say "control: limit unlimited (this leaves one dump of a git that held nothing but its own arguments)"
  d1=$(count_dumps); c1=$(count_crash); die unlimited; sleep 3
  echo "coredumpctl entries: before $d1, after $(count_dumps); /var/crash files: before $c1, after $(count_crash)"
fi
