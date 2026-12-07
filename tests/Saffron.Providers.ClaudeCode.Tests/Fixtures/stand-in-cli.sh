#!/bin/sh
# Stands in for the CLI in the adapter's process tests. It is copied to a temp folder under the CLI's name
# and started there by its pinned path; it never runs the real CLI and makes no network call.
#
# The mode is the name of a file beside the script: "mode". It reads one line from standard input (the user's
# message) and then writes an init line for the session and folder it was started with.
#   deaf      starts a child that would outlive it, then ignores everything, including its input closing
#   crash     exits with code 3 without a result
#   polite    writes a result and exits when its standard input closes
#   grandchild  as deaf, but the child is a shell whose own child (the grandchild) holds standard error (D-12)
#   stray     as deaf, but the child escapes the tree: its parent exits, so it is re-parented and still holds
#             standard error open after the tree is killed (D-12)
here="$(dirname "$0")"
mode="$(cat "$here/mode")"
session=""
while [ $# -gt 0 ]; do
  case "$1" in
    --session-id|--resume) session="$2"; shift ;;
  esac
  shift
done
IFS= read -r first_line
env | cut -d= -f1 | sort > "$here/environment-names"
# The children are started and their pid files written before the init line: the init (the turn's SessionStarted) is the
# test's signal that they exist (issue #19), so the test never looks for the files again and again. The trap comes
# first on purpose: the children inherit the ignored TERM, so only the tree kill's SIGKILL ends them.
case "$mode" in
  deaf)
    trap '' TERM HUP INT
    sleep 300 &
    echo "$!" > "$here/child-pid"
    echo "$$" > "$here/own-pid"
    ;;
  grandchild)
    trap '' TERM HUP INT
    # The child says when the grandchild's pid is written, through a FIFO whose read blocks until it does.
    mkfifo "$here/grandchild-ready"
    sh -c 'sleep 300 & echo "$!" > "$1/grandchild-pid"; echo > "$1/grandchild-ready"; wait' sh "$here" &
    echo "$!" > "$here/child-pid"
    echo "$$" > "$here/own-pid"
    read -r _ < "$here/grandchild-ready"
    ;;
  stray)
    trap '' TERM HUP INT
    ( sleep 300 & echo "$!" > "$here/stray-pid" )
    echo "$$" > "$here/own-pid"
    ;;
esac
printf '{"type":"system","subtype":"init","cwd":"%s","session_id":"%s","tools":[],"permissionMode":"default","mcp_servers":[],"slash_commands":[],"skills":[],"plugins":[],"analytics_disabled":true,"claude_code_version":"0.0.0"}\n' "$(pwd -P)" "$session"
case "$mode" in
  deaf|grandchild|stray)
    # Deaf to everything, its input closing included: only the kill ends it.
    while :; do sleep 1; done
    ;;
  crash)
    exit 3
    ;;
  polite)
    printf '{"type":"result","subtype":"success","is_error":false,"api_error_status":null,"duration_ms":1,"duration_api_ms":1,"usage":{"input_tokens":1,"output_tokens":1}}\n'
    cat > /dev/null
    exit 0
    ;;
esac
