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
printf '{"type":"system","subtype":"init","cwd":"%s","session_id":"%s","tools":[],"permissionMode":"default","mcp_servers":[],"slash_commands":[],"skills":[],"plugins":[],"analytics_disabled":true,"claude_code_version":"0.0.0"}\n' "$(pwd -P)" "$session"
env | cut -d= -f1 | sort > "$here/environment-names"
case "$mode" in
  deaf)
    sleep 300 &
    echo "$!" > "$here/child-pid"
    echo "$$" > "$here/own-pid"
    trap '' TERM HUP INT
    while :; do sleep 1; done
    ;;
  grandchild)
    sh -c 'sleep 300 & echo "$!" > "$1/grandchild-pid"; wait' sh "$here" &
    echo "$!" > "$here/child-pid"
    echo "$$" > "$here/own-pid"
    trap '' TERM HUP INT
    while :; do sleep 1; done
    ;;
  stray)
    ( sleep 300 & echo "$!" > "$here/stray-pid" )
    echo "$$" > "$here/own-pid"
    trap '' TERM HUP INT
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
