# Sourced by every script that starts a private bus or a display of its own (Xvfb, a nested KWin).
#
#   in_own_session <command...>
#
# Runs the command in a session of its own and returns its status, once nothing the command started is left: also not a
# program the private bus started, which outlives the bus. The same holds when the script that called is stopped, by
# SIGKILL too (own_session.py, which does the stopping and says how it can reach nothing else). Input and output are the
# caller's. Stopped by SIGTERM, SIGINT or SIGHUP, it waits until everything is gone and then ends the script by that signal.
# Needs python3.
OWN_SESSION="$(dirname "$(readlink -f "${BASH_SOURCE[0]}")")/own_session.py"

in_own_session() {
  local keeper="" stopped="" status
  trap 'stopped=TERM; [ -z "$keeper" ] || kill -TERM "$keeper" 2> /dev/null' TERM
  trap 'stopped=INT; [ -z "$keeper" ] || kill -TERM "$keeper" 2> /dev/null' INT
  trap 'stopped=HUP; [ -z "$keeper" ] || kill -TERM "$keeper" 2> /dev/null' HUP
  # In the background, because bash runs a trap only between two foreground commands. A background command has no input
  # unless it is given one.
  python3 "$OWN_SESSION" "$$" "$@" <&0 &
  keeper=$!
  [ -z "$stopped" ] || kill -TERM "$keeper" 2> /dev/null
  while :; do
    wait "$keeper"
    status=$?
    # A wait that a signal cut short is waited again.
    kill -0 "$keeper" 2> /dev/null || break
  done
  trap - TERM INT HUP
  [ -z "$stopped" ] || kill -s "$stopped" "$BASHPID"
  return "$status"
}
