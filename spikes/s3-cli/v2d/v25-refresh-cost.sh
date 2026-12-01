#!/usr/bin/env bash
# V2d-25 (review round 2, N3): what command 5a costs. A capture whose listing passes a bound on a private index
# seeded from HEAD's tree: command 5 (lists every tracked file), command 6, command 5a (the refresh: compares the
# content of every tracked file, the whole index, whatever the project's folder), then commands 5 and 6 again and
# the tree. Usage: v25-refresh-cost.sh <the synthetic repository of v13-make-large.sh, under $V2D_ROOT>.
# Warm cache (no root to drop it); wall-clock milliseconds; the refresh three times, each on a fresh seed.
. "$(dirname "$(readlink -f "$0")")/common.sh"; ulimit -c 0
R="$(readlink -f "$1")"; case "$R" in "$V2D_ROOT"/*) ;; *) echo "refusing: $R is not under $V2D_ROOT"; exit 2;; esac
new_w v25; SHOME="$W/home"
t() { local s e rc; s=$(date +%s%N); "$@"; rc=$?; e=$(date +%s%N); LAST=$(( (e-s)/1000000 )); return $rc; }
changed() { wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all ${1:+-- "$1"}; }
others() { wgit ls-files -z --others --exclude-standard ${1:+-- "$1"}; }
refresh() { wgit update-index -q --unmerged --ignore-missing --ignore-submodules --refresh; }
echo "repository: $(ugit -C "$R" ls-files | wc -l) tracked files, work tree $(du -sh --exclude=.git "$R" | cut -f1); $("$GIT" --version); $(nproc) cores; $(findmnt -no FSTYPE -T "$R")"
HEAD_="$(ugit -C "$R" rev-parse HEAD)"
for run in 1 2 3; do
  make_store "$W/data/r$run"; t xgit --git-dir="$S" read-tree "$HEAD_"; seed=$LAST
  t changed > "$W/list"; a=$LAST; n=$(tr '\0' '\n' < "$W/list" | grep -vc '^:')
  t others > /dev/null; b=$LAST
  t refresh; rc=$?; r=$LAST
  t changed > "$W/list2"; c=$LAST; m=$(tr '\0' '\n' < "$W/list2" | grep -vc '^:')
  t others > /dev/null; d=$LAST
  t xgit --git-dir="$S" write-tree > /dev/null; w=$LAST
  echo "run $run: seed from HEAD's tree $seed ms; command 5 $a ms ($n listed); command 6 $b ms; command 5a $r ms (exit $rc); command 5 again $c ms ($m listed); command 6 again $d ms; write-tree $w ms; the capture in all $((a+b+r+c+d+w)) ms"
done
say "a project at one of the twenty top folders (scope mod00): the lists are scoped, the refresh is not"
make_store "$W/data/scoped"; xgit --git-dir="$S" read-tree "$HEAD_"
t changed mod00 > "$W/list"; a=$LAST; n=$(tr '\0' '\n' < "$W/list" | grep -vc '^:')
t refresh; r=$LAST
t changed mod00 > "$W/list2"; echo "command 5 scoped $a ms ($n listed); command 5a $r ms; command 5 scoped again $LAST ms ($(tr '\0' '\n' < "$W/list2" | grep -vc '^:') listed)"
say "a refresh killed part way saves nothing: killed after 1 s, then the listing"
make_store "$W/data/killed"; xgit --git-dir="$S" read-tree "$HEAD_"
timeout -s KILL 1 env -i PATH="$PATH" HOME="$W/home" GIT_INDEX_FILE="$IDX" "$GIT" --no-pager -C "$R" --git-dir="$S" --work-tree="$R" update-index -q --unmerged --ignore-missing --ignore-submodules --refresh; echo "killed: exit $?; index.lock left: $([ -e "$IDX.lock" ] && echo yes || echo no)"
rm -f "$IDX.lock"; echo "listed after the killed refresh: $(changed | tr '\0' '\n' | grep -vc '^:')"
