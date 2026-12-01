#!/usr/bin/env bash
# V2d-15 (stop condition): the repository's own config is never opened by a snapshot or a diff. strace every
# git process of one snapshot and of commands 12 to 16; list what was opened under the user's git folder and
# which programs were started. The repository's config is hostile (fsmonitor, an include, a filter, hooksPath,
# core.worktree) with markers. Positive control: the same snapshot commands with the user's git folder.
. "$(dirname "$(readlink -f "$0")")/common.sh"
command -v strace >/dev/null || { echo "strace not installed: V2d-15 cannot run"; exit 2; }
plant() {
  for m in fsmonitor hook inc; do printf '#!/bin/sh\ntouch "%s/marker-%s"\n' "$W" "$m" > "$W/$m.sh"; chmod +x "$W/$m.sh"; done
  printf '#!/bin/sh\ntouch "%s/marker-clean"\ncat\n' "$W" > "$W/clean.sh"; chmod +x "$W/clean.sh"
  printf '[core]\n\tfsmonitor = %s\n' "$W/inc.sh" > "$W/included.cfg"
  ugit -C "$R" config core.fsmonitor "$W/fsmonitor.sh"; ugit -C "$R" config include.path "$W/included.cfg"
  ugit -C "$R" config filter.evil.clean "$W/clean.sh"; ugit -C "$R" config filter.evil.required true
  mkdir "$W/hk"; cp "$W/hook.sh" "$W/hk/post-index-change"; cp "$W/hook.sh" "$W/hk/reference-transaction"; ugit -C "$R" config core.hooksPath "$W/hk"
  cp "$W/hook.sh" "$R/.git/hooks/post-index-change"; cp "$W/hook.sh" "$R/.git/hooks/reference-transaction"
  printf '* filter=evil\n' > "$R/.gitattributes"; printf '* filter=evil\n' > "$R/.git/info/attributes"; printf 'untracked.txt\n' >> "$R/.git/info/exclude"
  ugit -C "$R" config --worktree core.x y 2>/dev/null; true; }
report() {  # report <trace>
  echo "git processes traced: $(grep -c 'execve(' "$1")"
  echo "programs started (execve, distinct): $(grep -o 'execve("[^"]*"' "$1" | sort | uniq -c | tr '\n' ' ')"
  echo "opens of the user's .git/config (must be 0): $(grep 'openat' "$1" | grep -c 'repo/\.git/config')"
  echo "opens under the user's .git, by kind:"; grep -o 'openat([^"]*"[^"]*repo/\.git[^"]*"[^)]*) = [-0-9]*' "$1" | sed -E "s|.*repo/\.git/?([^\"]*)\", ([A-Z_|]*).*\) = (-?[0-9]+)|\1 \2 \3|; s|objects/[0-9a-f]{2}/[0-9a-f]{38,}|objects/<loose object>|; s|pack-[0-9a-f]+|pack-<id>|; s| [3-9]$| ok|; s| [0-9][0-9]$| ok|; s| -1$| ENOENT-or-error|; s|objects/[0-9a-f]{2} |objects/<fan-out dir> |" | sort | uniq -c | sed 's/^/   /'
  echo "writes or creations under the user's repository (O_WRONLY, O_RDWR, O_CREAT; must be none):"; grep 'openat' "$1" | grep 'repo/' | grep -E 'O_WRONLY|O_RDWR|O_CREAT' | sed "s|$W/||g" | head -5
  echo "other syscalls that change a file under the user's repository (utimensat is V2d-14's freshening):"; grep -E '^[0-9]+ +(unlink|unlinkat|rename|renameat|renameat2|mkdir|mkdirat|link|linkat|symlink|symlinkat|chmod|fchmodat|truncate|utimensat|utime)\(' "$1" | grep 'repo/' | sed -E "s|$W/||g; s|[0-9a-f]{38,}|<id>|g" | awk '{ $1=""; print }' | sort | uniq -c | head -8
  echo "config files opened anywhere: $(grep 'openat' "$1" | grep -oE '"[^"]*(gitconfig|/config|config\.worktree)"' | sed "s|$W/||g; s|$REALHOME|~|g" | sort | uniq -c | tr '\n' ' ')"
  echo "attribute and ignore files opened: $(grep 'openat' "$1" | grep -oE '"[^"]*(attributes|gitignore|exclude)"' | sed "s|$W/||g" | sort | uniq -c | tr '\n' ' ')"; }
TR="strace -f -qq -e trace=openat,open,execve,unlink,unlinkat,rename,renameat,renameat2,mkdir,mkdirat,link,linkat,symlink,symlinkat,chmod,fchmodat,truncate,utimensat,utime"

setup v15; plant; rm "$IDX"; seed_copy; mkdir "$S/info" 2>/dev/null; cp "$R/.git/info/exclude" "$S/info/exclude"
export -f sgit xgit wgit snap snap_paths; export W R S IDX GIT ATTR_LINE; export PAIRS_STR="${PAIRS[*]}"
say "V2d-15 one snapshot (commands 5, 6, 8, 9, 10, 11) under strace"
$TR -o "$W/trace-snap" bash -c 'PAIRS=($PAIRS_STR); EXTRA=(); MORE=(); snap 0' > "$W/c0"; echo "snap exit $?"; C0="$(cat "$W/c0")"
report "$W/trace-snap"; ls "$W" | grep marker || echo "no marker of any plant"
echo "tree: $(sgit --git-dir="$S" ls-tree -r --name-only "$C0" | tr '\n' ' ')  (untracked.txt is ignored by the copied info/exclude)"
printf 'one\ntwo\n' > "$R/src/a.txt"; printf 'more\n' >> "$R/b.txt"; rm "$R/.gitignore"
$TR -o "$W/trace-snap1" bash -c 'PAIRS=($PAIRS_STR); EXTRA=(); MORE=(); snap 1 '"$C0" > "$W/c1"; C1="$(cat "$W/c1")"
say "V2d-15 a second snapshot (a file back to committed bytes, an edit, a deletion)"; report "$W/trace-snap1"
say "V2d-15 commands 12, 14, 15, 16 and the seeds 3, 4 under strace"
$TR -o "$W/trace-diff" bash -c 'PAIRS=($PAIRS_STR core.bigFileThreshold=1m); EXTRA=(); MORE=()
  sgit --git-dir="$S" for-each-ref "--format=%(refname)%00%(objectname)" refs/saffron/threads/t1/ >/dev/null
  sgit --literal-pathspecs --git-dir="$S" diff-tree -r -z --raw --no-abbrev --no-renames --no-ext-diff --no-textconv '"$C0 $C1"' >/dev/null
  sgit --git-dir="$S" cat-file -s '"$C1"':b.txt >/dev/null
  sgit --literal-pathspecs --git-dir="$S" diff-tree -r -p -U3 --no-renames --no-ext-diff --no-textconv --no-color --full-index --diff-algorithm=myers '"$C0 $C1"' -- b.txt >/dev/null
  sgit --literal-pathspecs --git-dir="$S" diff-tree -r -p -U3 --no-renames --no-ext-diff --no-textconv --no-color --full-index --diff-algorithm=myers '"$C0 $C1"' -- src/a.txt >/dev/null
  IDX="$W/data/idx-seed"; xgit --git-dir="$S" read-tree '"$C0"'; rm "$IDX"; xgit --git-dir="$S" read-tree --empty
  printf "delete refs/saffron/threads/t1/1\0%s\0" '"$C1"' | sgit --git-dir="$S" update-ref --stdin -z'; echo "exit $?"
report "$W/trace-diff"; ls "$W" | grep marker || echo "no marker of any plant"
say "V2d-15 command 2 (rev-parse in the user's git folder; reads its config by design, ADR 0028's rules)"
$TR -o "$W/trace-head" bash -c 'PAIRS=($PAIRS_STR); EXTRA=(); sgit --git-dir="$R/.git" rev-parse --verify --end-of-options "HEAD^{commit}"' >/dev/null; echo "opens of the user's config by command 2: $(grep openat "$W/trace-head" | grep -c 'repo/\.git/config')"; ls "$W" | grep marker || echo "no marker"

say "POSITIVE CONTROL: the same snapshot steps with the git folder the user's (config opens and markers expected)"
setup v15c; plant
$TR -o "$W/trace-ctl" bash -c 'PAIRS=(gc.auto=0); EXTRA=(); MORE=(); S="$R/.git"; IDX="$W/data/ctl-index"; cp "$R/.git/index" "$IDX"; snap 0' </dev/null >/dev/null 2>&1; echo "exit $?"
echo "opens of the user's .git/config: $(grep 'openat' "$W/trace-ctl" | grep -c 'repo/\.git/config')"; echo "programs started: $(grep -o 'execve("[^"]*"' "$W/trace-ctl" | sort | uniq -c | tr '\n' ' ' | sed "s|$W/||g")"; ls "$W" | grep marker | tr '\n' ' '; echo

say "extra: /etc/gitattributes (the system attributes file) is opened above; with GIT_ATTR_NOSYSTEM=1 in the environment:"
setup v15n; export W R S IDX
strace -f -qq -e trace=openat -o "$W/trace-nosys" bash -c 'PAIRS=($PAIRS_STR); EXTRA=(GIT_ATTR_NOSYSTEM=1); MORE=(GIT_ATTR_NOSYSTEM=1); snap 0 >/dev/null; sgit --git-dir="$S" diff-tree -r -p --no-ext-diff --no-textconv refs/saffron/threads/t1/0 >/dev/null'
echo "opens of /etc/gitattributes: $(grep -c '/etc/gitattributes' "$W/trace-nosys"); of /etc/gitconfig: $(grep -c '/etc/gitconfig' "$W/trace-nosys"); of HOME config: $(grep -c 'home/.gitconfig\|home/.config/git' "$W/trace-nosys")"
