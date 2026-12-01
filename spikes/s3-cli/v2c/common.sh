# Feature 0004 (slice 2c), section 11: the common setup as a file to source (bash). Throwaway spike code.
# Sets R, CLI, GIT, B, W (a new $HOME/saffron-v2c.* folder), sgit, the repository $W/repo with one commit and
# the linked worktree $WT, COMMON, GITENV_ARGS (driver --env pairs), policy_for <kind> <cwd> and D (the driver).
# The driver (v2b/driver.py, extended) is the section's v2c() function as a script.
here="$(dirname "$(readlink -f "${BASH_SOURCE[0]}")")"; S3="$(dirname "$here")"
R="$(readlink -f "$S3/../..")"
CLI="$(readlink -f "$(command -v claude)")"
GIT="$(readlink -f "$(command -v git)")"
B="$S3/out/bridge-sc/s3-bridge"
W="${W:-$(mktemp -d "$HOME/saffron-v2c.XXXXXX")}"; chmod 700 "$W"; mkdir -p -m 700 "$W/cfg" "$W/data" "$W/data/worktrees"
export V2B_OUT="$W"
GITPAIRS=(GIT_CONFIG_COUNT=7 GIT_CONFIG_KEY_0=core.hooksPath GIT_CONFIG_VALUE_0=/dev/null
  GIT_CONFIG_KEY_1=core.fsmonitor GIT_CONFIG_VALUE_1=false GIT_CONFIG_KEY_2=submodule.recurse GIT_CONFIG_VALUE_2=false
  GIT_CONFIG_KEY_3=gc.auto GIT_CONFIG_VALUE_3=0 GIT_CONFIG_KEY_4=maintenance.auto GIT_CONFIG_VALUE_4=false
  GIT_CONFIG_KEY_5=protocol.allow GIT_CONFIG_VALUE_5=never GIT_CONFIG_KEY_6=credential.helper GIT_CONFIG_VALUE_6=)
# Saffron's git (section 3.2): environment from nothing, override pairs.
sgit() { env -i PATH="$PATH" HOME="$HOME" LC_ALL=C GIT_TERMINAL_PROMPT=0 GIT_NO_REPLACE_OBJECTS=1 GIT_EDITOR=true \
  "${GITPAIRS[@]}" ${SGIT_EXTRA:-} "$GIT" --no-pager "$@"; }
# The CLI's git environment (section 5.5), as driver arguments.
GITENV_ARGS=(); for kv in "${GITPAIRS[@]}" GIT_OPTIONAL_LOCKS=0 GIT_TERMINAL_PROMPT=0 CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS=1; do GITENV_ARGS+=(--env "$kv"); done
make_repo() {  # make_repo <folder>: real files and one commit
  mkdir -p "$1/src"; printf '{"name":"x","scripts":{"test":"true"}}\n' > "$1/package.json"
  printf 'REAL=1\n' > "$1/.env"; printf 'lts/*\n' > "$1/.nvmrc"; printf 'hello\n' > "$1/src/a.txt"
  sgit -C "$1" init -q -b main && sgit -C "$1" add -A && sgit -C "$1" -c user.name=t -c user.email=t@invalid commit -qm "canary-subject-7f3a"
}
[ -d "$W/repo/.git" ] || { make_repo "$W/repo" && sgit -C "$W/repo" worktree add -q --lock --reason saffron -b saffron/v2c-000001 "$W/data/worktrees/p1/t1" main; }
COMMON="$W/repo/.git"; WT="$W/data/worktrees/p1/t1"
# policy_for <worktree|checkout|scratch> <cwd> [denyWrite json array, default by kind]: section 5.5's policy.
policy_for() {
  local kind=$1 cwd=$2 dw=${3:-}
  if [ -z "$dw" ]; then case $kind in worktree) dw="[\"$cwd/.git\",\"$COMMON\"]";; checkout) dw="[\"$cwd/.git\"]";; *) dw="[]";; esac; fi
  jq -cn --arg data "$W/data" --arg cl "$HOME/.claude" --arg cwd "$cwd" --argjson dw "$dw" --arg kind "$kind" '
   {permissions:{ask:["Read","Grep","Glob","Edit","Write","Bash"],
     deny:(["WebFetch","WebSearch","NotebookEdit","Agent","Task","Skill","Bash(git commit:*)","Bash(git push:*)","Bash(gh pr:*)"]
           + (if $kind=="scratch" then [] else ["Edit(./.git)","Edit(./.git/**)","Edit(./.mcp.json)","Edit(./.vscode/**)","Edit(./.idea/**)"] end)
           + ["Edit(./.claude/**)","Edit(./node_modules/**)"]),
     blockReadsOutsideWorkingDirectories:true,blockWritesOutsideWorkingDirectories:true},
    sandbox:{enabled:true,failIfUnavailable:true,allowUnsandboxedCommands:false,autoAllowBashIfSandboxed:false,
     filesystem:({denyRead:[$data,$cl],allowRead:[$cwd]} + (if ($dw|length)>0 then {denyWrite:$dw} else {} end))},
    disableAllHooks:true}'
}
D=(python3 -I "$S3/v2b/driver.py")
SUM="$S3/v2b/sum.sh"; MOUNTS="$S3/v2b/bwrap-mounts.py"
