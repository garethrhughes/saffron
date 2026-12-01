#!/usr/bin/env bash
# V2d-3: a copied seed git may not be able to read from the store: split index, sparse index, a half-finished
# merge, an intent-to-add entry. For each: copy the index, snap 0, and compare the snapshot's tree with the files
# on disk (a silent loss is a tree missing tracked files with exit 0).
. "$(dirname "$(readlink -f "$0")")/common.sh"
check() {  # compare the snapshot's file list with tracked + untracked-not-ignored on disk
  local c=$1
  diff <(sgit --git-dir="$S" ls-tree -r --name-only "$c" | sort) \
       <({ ugit -C "$R" ls-files --cached --others --exclude-standard; } | sort -u | while read -r f; do [ -e "$R/$f" ] && echo "$f"; done) \
    && echo "tree = files on disk" || echo "TREE DIFFERS from disk (< snapshot, > disk)"
  local bad=0 f; while read -r f; do [ "$(sgit --git-dir="$S" cat-file blob "$c:$f" | sha256sum)" = "$(sha256sum < "$R/$f")" ] || { bad=1; echo "bytes differ: $f"; }; done < <(sgit --git-dir="$S" ls-tree -r --name-only "$c")
  [ $bad = 0 ] && echo "every blob = its file"; }
try() { local c rc; c="$(snap 0 2>"$W/err")"; rc=$?; echo "snap exit $rc ${c:0:12}"; head -c 300 "$W/err"; [ $rc = 0 ] && check "$c"; }

say "split index"; setup v03split; ugit -C "$R" update-index --split-index; printf 'x\n' >> "$R/b.txt"; ugit -C "$R" add b.txt
ls "$R/.git" | grep -i index; rm "$IDX"; seed_copy; try
echo "-- fallback after it: read-tree HEAD then snap"; rm -f "$IDX"; xgit --git-dir="$S" read-tree "$(ugit -C "$R" rev-parse HEAD)"; sgit --git-dir="$S" update-ref -d refs/saffron/threads/t1/0 2>/dev/null; try

say "sparse checkout, cone, sparse index (folder 'other' left out)"; new_w v03sparse; R="$W/repo"; mkdir -p "$R/src" "$R/other/deep"
printf 'a\n' > "$R/src/a.txt"; printf 'o\n' > "$R/other/o.txt"; printf 'd\n' > "$R/other/deep/d.txt"; printf 't\n' > "$R/top.txt"
ugit -C "$R" init -q -b main; ugit -C "$R" add -A; ugit -C "$R" commit -qm c1
ugit -C "$R" sparse-checkout init --cone --sparse-index; ugit -C "$R" sparse-checkout set src
ls "$R"; printf 'edit\n' >> "$R/src/a.txt"; printf 'u\n' > "$R/src/u.txt"
make_store; seed_copy
echo "diff-files:"; wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all 2>&1 | show0 | head
c="$(snap 0 2>"$W/err")"; echo "snap exit $? ${c:0:12}"; head -c 400 "$W/err"
[ -n "$c" ] && { echo "tree (other/ should be kept as HEAD has it):"; sgit --git-dir="$S" ls-tree -r "$c" | cut -c1-12,53-; }
echo "private index entries: $(xgit --git-dir="$S" ls-files 2>&1 | head -8 | tr '\n' ' ')"

say "sparse checkout, cone, full index"; new_w v03sparse2; R="$W/repo"; mkdir -p "$R/src" "$R/other/deep"
printf 'a\n' > "$R/src/a.txt"; printf 'o\n' > "$R/other/o.txt"; printf 'd\n' > "$R/other/deep/d.txt"; printf 't\n' > "$R/top.txt"
ugit -C "$R" init -q -b main; ugit -C "$R" add -A; ugit -C "$R" commit -qm c1
ugit -C "$R" sparse-checkout init --cone --no-sparse-index; ugit -C "$R" sparse-checkout set src
printf 'edit\n' >> "$R/src/a.txt"; make_store; seed_copy
echo "diff-files:"; wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all 2>&1 | show0 | head
c="$(snap 0 2>"$W/err")"; echo "snap exit $? ${c:0:12}"; head -c 400 "$W/err"; [ -n "$c" ] && sgit --git-dir="$S" ls-tree -r --name-only "$c" | tr '\n' ' '

say "half-finished merge with a conflict"; setup v03merge; ugit -C "$R" checkout -q -- src/a.txt
ugit -C "$R" checkout -q -b side; printf 'one\nSIDE\n' > "$R/src/a.txt"; ugit -C "$R" commit -qam side
ugit -C "$R" checkout -q main; printf 'one\nMAIN\n' > "$R/src/a.txt"; ugit -C "$R" commit -qam main
ugit -C "$R" merge side >/dev/null 2>&1; echo "merge exit $?"; ugit -C "$R" ls-files -u | cut -c1-7,49-
rm "$IDX"; seed_copy
echo "diff-files:"; wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all | show0
try; echo "unmerged entries left in the private index: $(xgit --git-dir="$S" ls-files -u | wc -l)"
echo "-- write-tree straight on the copied seed (step 8's failure):"; cp -p "$R/.git/index" "$W/data/idx2"; ( IDX="$W/data/idx2"; xgit --git-dir="$S" write-tree; echo "exit $?" ) 2>&1 | head -5

say "intent-to-add (git add -N)"; setup v03ita; printf 'n\n' > "$R/ita.txt"; ugit -C "$R" add -N ita.txt; rm "$IDX"; seed_copy
echo "diff-files:"; wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all | show0
try
echo "-- ita file left untouched on disk and unchanged vs index (write-tree with an ita entry):"
setup v03ita2; printf 'n\n' > "$R/ita.txt"; ugit -C "$R" add -N ita.txt; rm "$IDX"; seed_copy
t="$(xgit --git-dir="$S" write-tree 2>&1)"; echo "write-tree exit $? $t"; sgit --git-dir="$S" ls-tree -r --name-only "$t" 2>&1 | tr '\n' ' '

say "user's index v4 and with untracked cache + fsmonitor extension"; setup v03v4; ugit -C "$R" update-index --index-version 4; ugit -C "$R" update-index --untracked-cache 2>&1 | tail -1; ugit -C "$R" --no-optional-locks status >/dev/null; rm "$IDX"; seed_copy; try
echo "private index version after the snapshot: $(od -An -tx1 -j4 -N4 "$IDX")"

say "no index at all, unborn HEAD (seed empty)"; new_w v03empty; R="$W/repo"; mkdir -p "$R"; ugit -C "$R" init -q -b main; printf 'f\n' > "$R/f.txt"
make_store; xgit --git-dir="$S" read-tree --empty; echo "read-tree --empty exit $?"; try
echo "rev-parse HEAD on unborn: $(sgit --git-dir="$R/.git" rev-parse --verify --end-of-options 'HEAD^{commit}' 2>&1 | head -c 80); exit ${PIPESTATUS[0]}"
