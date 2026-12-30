# Sourced by every script that starts a private bus or a display of its own (Xvfb, a nested KWin).
#
#   in_own_session [--with-caller] [--left <file>] <command...>
#   left_count <file> cwd|command <grep's arguments...>
#
# Runs the command in a session of its own and returns its status, once nothing the command started is left: also not a
# program the private bus started, which outlives the bus. The same holds when the script that called is stopped, by
# SIGKILL too (own_session.py, which does the stopping and says how it can reach nothing else). Input and output are the
# caller's. SIGKILL of the Python process that does this is not covered: what it kept then goes on. Stopped by SIGTERM,
# SIGINT or SIGHUP, it waits until everything is gone and then ends the script by that signal.
#
# With --with-caller the run also stops when the process that started the script is gone, such as a check that starts
# run-headless.sh. A script that is to outlive its caller is started with nohup or setsid, or as a job of an interactive
# shell; "&" alone in a script doesn't detach it, and the run then says on its error output that it was stopped, and fails.
#
# With --left, the file lists what still ran when the command had ended: everything of the run, also what left its session,
# the bus's own helpers included, and what those programs started when they were told to end. A run that was stopped writes no list. left_count says
# how many of the listed processes have a working folder, or a command line, that grep finds; "unknown", which no check may
# take for none, when there is no whole list or grep refuses. A command line can hold a path or a value: print the count,
# never the lines.
# Needs python3.
OWN_SESSION="$(dirname "$(readlink -f "${BASH_SOURCE[0]}")")/own_session.py"

in_own_session() {
  local keeper="" stopped="" status caller=0 left=-
  while :; do
    case "$1" in
      --with-caller) caller="$PPID"; shift ;;
      --left) left="$2"; shift 2; rm -f -- "$left" ;;
      *) break ;;
    esac
  done
  trap 'stopped=TERM; [ -z "$keeper" ] || kill -TERM "$keeper" 2> /dev/null' TERM
  trap 'stopped=INT; [ -z "$keeper" ] || kill -TERM "$keeper" 2> /dev/null' INT
  trap 'stopped=HUP; [ -z "$keeper" ] || kill -TERM "$keeper" 2> /dev/null' HUP
  # In the background, because bash runs a trap only between two foreground commands. A background command has no input
  # unless it is given one.
  python3 "$OWN_SESSION" "$$" "$caller" "$left" "$@" <&0 &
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

left_count() {
  local list field lines count
  case "$2" in cwd) field=3 ;; command) field=4- ;; *) echo unknown; return 0 ;; esac
  list="$1"
  shift 2
  if [ "$(head -n 1 -- "$list" 2> /dev/null)" != "left when the command ended" ] || [ "$(tail -n 1 -- "$list" 2> /dev/null)" != end ]; then
    echo unknown
    return 0
  fi
  lines="$(sed '1d;$d' -- "$list" | cut -f "$field")"
  count="$(printf '%s' "$lines" | grep -a -c "$@" 2> /dev/null)"
  # grep's 1 is "none"; anything above is a failure.
  if [ $? -le 1 ]; then echo "$count"; else echo unknown; fi
  return 0
}
