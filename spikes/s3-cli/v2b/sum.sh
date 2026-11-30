#!/usr/bin/env bash
# Feature 0003 section 11: one-screen summary of a driver run: init, tool calls and results, the result line,
# bridge requests and answers, standard error. usage: sum.sh <run folder>
d=$1
cut -f2- "$d/stdout.tsv" | jq -c 'select(.subtype=="init") | {tools, mcp_servers, permissionMode, sandbox_enabled}'
cut -f2- "$d/stdout.tsv" | jq -c 'select(.type=="assistant") | .message.content[]? | select(.type=="tool_use") | {tool_use:.name, input:(.input|tostring|.[0:160])}'
cut -f2- "$d/stdout.tsv" | jq -c 'select(.type=="user") | .message.content[]? | select(.type=="tool_result") | {is_error, text:(.content|tostring|.[0:200])}'
cut -f2- "$d/stdout.tsv" | jq -c 'select(.type=="user" and .tool_result_meta) | .tool_result_meta'
cut -f2- "$d/stdout.tsv" | jq -c 'select(.type=="result") | {subtype, is_error, denials:(.permission_denials|length), result:(.result|tostring|.[0:300])}'
[ -f "$d/bridge.jsonl" ] && jq -c '{event, tool:.params.arguments.tool_name, input:(.params.arguments.input|tostring|.[0:120]), text:(.text//""|.[0:80]), at}' "$d/bridge.jsonl"
echo "stderr: $(head -c 600 "$d/stderr.txt")"
