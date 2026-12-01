#!/usr/bin/env bash
# V2d-17 (review round 1, infosec F-1): names git's verify_path refuses under core.protectNTFS (on by default on
# every platform): does the listing print them, and what does command 8 do when handed them?
# Control: core.protectNTFS=false. Throwaway spike code.
. "$(dirname "$(readlink -f "$0")")/common.sh"; ulimit -c 0
plant() { mkdir -p "$R/GIT~1" "$R/.git." "$R/.git " "$R/sub/.git..." "$R/.GIT. ." "$R/ok"
  printf 'a\n' > "$R/GIT~1/a"; printf 'a\n' > "$R/.git./a"; printf 'a\n' > "$R/.git /a"; printf 'a\n' > "$R/sub/.git.../a"
  printf 'a\n' > "$R/.GIT. ./a"; printf 'a\n' > "$R/x\\.git"; printf 'a\n' > "$R/sub\\git~1"; printf 'a\n' > "$R/.git:stream"
  printf 'a\n' > "$R/git~2"; printf 'a\n' > "$R/.gitx"; printf 'a\n' > "$R/ok/fine.txt"; printf 'a\n' > "$R/.gitmodules "
  printf 'a\n' > "$R/x\\.git\\y"; printf 'a\n' > "$R/x\\y"; printf 'a\n' > "$R/.gitmodules"; printf 'a\n' > "$R/GITMOD~1"; }
run() {  # run <label>
  say "$1: listing (command 6)"; wgit ls-files -z --others --exclude-standard | show0; echo "listing exit ${PIPESTATUS[0]}"
  say "$1: command 8 with every listed path on stdin"
  wgit ls-files -z --others --exclude-standard | wgit update-index -z --add --remove --replace --stdin; echo "add exit $?"
  say "$1: ls-tree -r of the tree"; local t; t="$(xgit --git-dir="$S" write-tree)"; sgit --git-dir="$S" ls-tree -r --name-only -z "$t" | show0
  say "$1: one path at a time"
  wgit ls-files -z --others --exclude-standard | while IFS= read -r -d '' p; do
    printf '%s\0' "$p" | wgit update-index -z --add --remove --replace --stdin 2>"$W/err"
    printf '%-18s exit %d  %s\n' "'$p'" $? "$(head -c 200 "$W/err" | tr '\n' ' ')"; done
  local t2; t2="$(xgit --git-dir="$S" write-tree)"; say "$1: tree after one at a time"; sgit --git-dir="$S" ls-tree -r --name-only -z "$t2" | show0; }
setup n1; plant; run "default (core.protectNTFS unset)"
setup n2; plant; PAIRS+=(core.protectNTFS=false); run "control (core.protectNTFS=false)"
