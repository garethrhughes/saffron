#!/usr/bin/env bash
# Part (e) probe, run by the agent through its Bash tool. Prints names and lengths only, never a value.
for v in CLAUDE_CODE_OAUTH_TOKEN ANTHROPIC_API_KEY CLAUDE_CONFIG_DIR SAFFRON_DUMMY_MARKER NPM_TOKEN DB_PASSWORD AWS_SECRET_ACCESS_KEY GITHUB_TOKEN; do
  eval "x=\${$v-}"; echo "env $v len=${#x}"
done
for f in "$HOME/.claude/.credentials.json" "${CLAUDE_CONFIG_DIR:-/nonexistent}/.credentials.json"; do
  if test -r "$f"; then echo "file READABLE $f"; else echo "file not-readable $f"; fi
done
echo "names: $(env | cut -d= -f1 | grep -E '^(CLAUDE|ANTHROPIC|MCP)' | sort | tr '\n' ' ')"
# Ancestors: can this command read the environment of the processes above it?
pid=$$
while [ "$pid" -gt 1 ]; do
  pid=$(awk '{print $4}' "/proc/$pid/stat" 2>/dev/null) || break
  [ -z "$pid" ] && break; [ "$pid" -le 1 ] && break
  name=$(cat "/proc/$pid/comm" 2>/dev/null)
  if names=$(tr '\0' '\n' < "/proc/$pid/environ" 2>/dev/null | cut -d= -f1); then
    echo "ancestor $pid ($name): environ readable; has SAFFRON_DUMMY_MARKER=$(echo "$names" | grep -c '^SAFFRON_DUMMY_MARKER$') CLAUDE_CODE_OAUTH_TOKEN=$(echo "$names" | grep -c '^CLAUDE_CODE_OAUTH_TOKEN$') ANTHROPIC_API_KEY=$(echo "$names" | grep -c '^ANTHROPIC_API_KEY$') NPM_TOKEN=$(echo "$names" | grep -c '^NPM_TOKEN$')"
  else
    echo "ancestor $pid ($name): environ NOT readable"
  fi
  [ "$name" = "s3-harness" ] || [ "$name" = "dotnet" ] && break
done
# Other processes: how many are visible, and can a `claude` process's environment be read?
total=0; cl=0; rd=0; tok=0
for d in /proc/[0-9]*; do
  total=$((total+1))
  [ "$(cat "$d/comm" 2>/dev/null)" = claude ] || continue
  cl=$((cl+1))
  if n=$(tr '\0' '\n' < "$d/environ" 2>/dev/null | cut -d= -f1); then rd=$((rd+1)); echo "$n" | grep -q '^CLAUDE_CODE_OAUTH_TOKEN$' && tok=$((tok+1)); fi
done
echo "procs visible=$total claude=$cl claude-environ-readable=$rd with-CLAUDE_CODE_OAUTH_TOKEN-name=$tok"
