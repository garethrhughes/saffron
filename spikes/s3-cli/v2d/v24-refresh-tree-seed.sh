#!/usr/bin/env bash
# V2d-24 (review round 1, R1): a private index seeded from HEAD's tree has no stat data, so diff-files lists every
# tracked file. Does `update-index -q --unmerged --ignore-missing --ignore-submodules --refresh` cure it, and what
# does it open when a tracked path became a FIFO, or sits behind a link that replaced its folder? Throwaway spike code.
. "$(dirname "$(readlink -f "$0")")/common.sh"; ulimit -c 0
refresh() { wgit update-index -q --unmerged --ignore-missing --ignore-submodules --refresh; }
count() { wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all | show0 | grep -vc '^:'; }
say "clean checkout, seed from HEAD's tree"
new_w t1; make_repo; ugit -C "$R" checkout -q -- src/a.txt; rm "$R/untracked.txt"; make_store
xgit --git-dir="$S" read-tree "$(ugit -C "$R" rev-parse HEAD)"
echo "listed before the refresh: $(count) of $(ugit -C "$R" ls-files | wc -l) tracked"
refresh; echo "refresh exit $?"; echo "listed after: $(count)"
say "hostile shapes: b.txt became a FIFO, src became a link to a folder outside holding a.txt with HEAD's bytes"
new_w t2; make_repo; ugit -C "$R" checkout -q -- src/a.txt; make_store
xgit --git-dir="$S" read-tree "$(ugit -C "$R" rev-parse HEAD)"
mkdir "$W/outside"; cp "$R/src/a.txt" "$W/outside/a.txt"; rm -rf "$R/src"; ln -s "$W/outside" "$R/src"; rm "$R/b.txt"; mkfifo "$R/b.txt"
timeout 5 strace -f -qq -e trace=openat,open -o "$W/trace" env -i PATH="$PATH" HOME="$W/home" GIT_INDEX_FILE="$IDX" GIT_CONFIG_COUNT=1 GIT_CONFIG_KEY_0=core.hooksPath GIT_CONFIG_VALUE_0=/dev/null \
  "$GIT" --no-pager -C "$R" --git-dir="$S" --work-tree="$R" update-index -q --unmerged --ignore-missing --ignore-submodules --refresh
echo "refresh exit $? (124 would be the timeout); opens of the FIFO: $(grep -c 'b.txt' "$W/trace"); opens under the outside folder or through the link: $(grep -c -e 'outside' -e 'src/a.txt' "$W/trace")"
echo "listed after: $(wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all | show0 | grep -v '^:' | tr '\n' ' ')"
