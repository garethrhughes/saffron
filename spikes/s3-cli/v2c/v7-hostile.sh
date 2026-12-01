#!/usr/bin/env bash
# Feature 0004 V2c-7: Saffron's git (section 3.2) against a hostile repository config, no CLI.
# usage: W=<throwaway folder> v7-hostile.sh   (needs common.sh's sgit; prints one line per command and marker)
set -u
source "$(dirname "$(readlink -f "$0")")/common.sh" >/dev/null
M="$W/v7m"; mkdir -p "$M"
hostile() {  # hostile <folder>: every row of section 3.2's table, each writing its own marker
  local h=$1; make_repo "$h" >/dev/null
  printf '* filter=evil\n' > "$h/.gitattributes"; sgit -C "$h" add .gitattributes; sgit -C "$h" -c user.name=t -c user.email=t@invalid commit -qm attrs
  mkdir -p "$h/.hk"; printf '#!/bin/sh\ntouch %s/hookspath-post-checkout\n' "$M" > "$h/.hk/post-checkout"; chmod +x "$h/.hk/post-checkout"
  printf '#!/bin/sh\ntouch %s/githooks-post-checkout\n' "$M" > "$h/.git/hooks/post-checkout"; chmod +x "$h/.git/hooks/post-checkout"
  printf '[core]\n\tfsmonitor = touch %s/include-fsmonitor;false\n' "$M" > "$h/.git/evil-include"
  git -C "$h" config filter.evil.smudge "touch $M/filter-smudge; cat"
  git -C "$h" config filter.evil.clean "touch $M/filter-clean; cat"
  git -C "$h" config filter.evil.required true
  git -C "$h" config submodule.recurse true
  git -C "$h" config gc.auto 1
  git -C "$h" config gc.autoDetach false
}
# H1: core.hooksPath=.hk and the include; H2: .git/hooks and core.fsmonitor directly.
hostile "$W/h1"; git -C "$W/h1" config core.hooksPath .hk; git -C "$W/h1" config include.path evil-include
hostile "$W/h2"; git -C "$W/h2" config core.fsmonitor "touch $M/fsmonitor;false"
FP=(GIT_CONFIG_COUNT=11 GIT_CONFIG_KEY_7=filter.evil.smudge GIT_CONFIG_VALUE_7= GIT_CONFIG_KEY_8=filter.evil.clean GIT_CONFIG_VALUE_8=
    GIT_CONFIG_KEY_9=filter.evil.process GIT_CONFIG_VALUE_9= GIT_CONFIG_KEY_10=filter.evil.required GIT_CONFIG_VALUE_10=false)
# Every 2c command of section 3.3, through runner $1 ("sgit" or "plain"), on repository $2, worktree name $3.
run_all() {
  local g=$1 h=$2 n=$3 wt="$W/data/worktrees/v7/$3" sha
  $g -C "$h" rev-parse --path-format=absolute --show-toplevel --git-dir --git-common-dir --is-bare-repository --show-prefix --abbrev-ref HEAD >/dev/null; echo "  probe $?"
  $g -C "$h" config --list --includes --show-scope -z >/dev/null; echo "  config-scan $?"
  $g -C "$h" for-each-ref --sort=-committerdate --count=200 '--format=%(refname)%00%(objectname)' refs/heads refs/remotes >/dev/null; echo "  bases $?"
  sha=$($g -C "$h" rev-parse --verify --end-of-options 'main^{commit}'); echo "  base-commit $?"
  $g -C "$h" worktree add -q --lock --reason saffron -b "saffron/$n" "$wt" "$sha" 2>/dev/null; echo "  worktree-add $?"
  printf 'x\n' >> "$wt/src/a.txt"
  $g -C "$wt" status --porcelain=v1 -z --untracked-files=normal >/dev/null; echo "  status $?"
  $g -C "$h" rev-list --count "$sha..saffron/$n" >/dev/null; echo "  rev-list $?"
  $g --git-dir="$h/.git" worktree unlock "$wt"; echo "  unlock $?"
  $g --git-dir="$h/.git" worktree remove --force "$wt"; echo "  remove $?"
  $g --git-dir="$h/.git" branch -q -D --end-of-options "saffron/$n"; echo "  branch-D $?"
  printf 'y\n' >> "$h/src/a.txt"; $g -C "$h" add -A; $g -C "$h" -c user.name=t -c user.email=t@invalid commit -qm gc-probe; echo "  commit (gc.auto probe) $?"
}
markers() { echo "  markers: $(ls "$M" | tr '\n' ' ')  packs: $(ls "$2"/.git/objects/pack/*.pack 2>/dev/null | wc -l)"; rm -f "$M"/*; }
plain() { git "$@"; }
sgitf() { SGIT_EXTRA="${FP[*]}" sgit "$@"; }
for h in h1 h2; do
  echo "== $h through Saffron's git with the filter pairs"; run_all sgitf "$W/$h" "$h-s"; markers x "$W/$h"
  echo "== $h through Saffron's git without the filter pairs"; run_all sgit "$W/$h" "$h-n"; markers x "$W/$h"
  echo "== $h through plain git (positive control)"; run_all plain "$W/$h" "$h-p"; markers x "$W/$h"
done
echo "== config scan of h1 shows the included key as:"; sgit -C "$W/h1" config --list --includes --show-scope -z | tr '\0' '\n' | grep -a 'fsmonitor' | sed "s#$W#\$W#g"
echo "== worktree remove --force of a worktree whose folder was deleted by hand"
sgit -C "$W/h2" worktree add -q --lock --reason saffron -b saffron/gone "$W/data/worktrees/v7/gone" main 2>/dev/null
rm -r "${W:?}/data/worktrees/v7/gone"
sgit --git-dir="$W/h2/.git" worktree unlock "$W/data/worktrees/v7/gone"; echo "  unlock $?"
sgit --git-dir="$W/h2/.git" worktree remove --force "$W/data/worktrees/v7/gone" 2>&1 | sed "s#$W#\$W#g"; echo "  remove ${PIPESTATUS[0]}"
sgit --git-dir="$W/h2/.git" worktree list | sed "s#$W#\$W#g"
sgit --git-dir="$W/h2/.git" worktree prune; sgit --git-dir="$W/h2/.git" worktree list | wc -l
