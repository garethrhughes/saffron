#!/usr/bin/env bash
# Prints the isolation evidence from one or more results/<label>.summary.json
here="$(dirname "$(readlink -f "$0")")"
for l in "$@"; do echo "=== $l"; jq -c '{exit:.exitCode, mcp:.init.mcp_servers, skills:.init.skills, agents:.init.agents, slash:.init.slash_commands, plugins:[.init.plugins[]?.name], memory:.init.memory_paths, ntools:(.init.tools|length), canaries, markerFiles, bridgeAsked:[.bridgeLog[]|select(.event=="request")|.params.arguments|"\(.tool_name): \(.input.command // .input.file_path)"], toolResults:[.tools[]|select(.kind=="tool_result")|.content], results:[.results[]|{subtype,is_error,result}], spawnError}' "$here/results/$l.summary.json"; done
