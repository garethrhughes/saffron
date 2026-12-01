#!/usr/bin/env bash
# V2d-13: cost. Usage: v13-cost.sh <repository copy under $V2D_ROOT> [label]. The repository must be a throwaway
# copy (a clone made for this); files are edited in it. Times are wall-clock milliseconds, one run each unless said.
. "$(dirname "$(readlink -f "$0")")/common.sh"
R="$(readlink -f "$1")"; case "$R" in "$V2D_ROOT"/*) ;; *) echo "refusing: $R is not under $V2D_ROOT"; exit 2;; esac
new_w "v13-${2:-x}"; SHOME="$W/home"
t() { local s e rc; s=$(date +%s%N); "$@"; rc=$?; e=$(date +%s%N); LAST=$(( (e-s)/1000000 )); return $rc; }
tsnap() { local s e; s=$(date +%s%N); CLAST="$(snap "$@")" || echo "SNAP FAILED"; e=$(date +%s%N); LAST=$(( (e-s)/1000000 )); }
parts() {  # the steps of one snapshot, timed apart (nothing changed in between)
  t wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all >/dev/null; local a=$LAST
  t wgit ls-files -z --others --exclude-standard >/dev/null; local b=$LAST
  t xgit --git-dir="$S" write-tree >/dev/null; echo "   parts: diff-files $a ms, ls-files --others $b ms, write-tree $LAST ms"; }
echo "repository: $(ugit -C "$R" ls-files | wc -l) tracked files, work tree $(du -sh --exclude=.git "$R" | cut -f1), .git $(du -sh "$R/.git" | cut -f1); $("$GIT" --version); $(nproc) cores; $(findmnt -no FSTYPE -T "$R")"
t ugit -C "$R" --no-optional-locks status --porcelain >/dev/null; echo "for scale, the user's own 'git status' (warm cache): $LAST ms"

say "A. seed copied from the checkout's index"
make_store "$W/data/a"; t seed_copy; echo "copy of the index ($(du -h "$IDX" | cut -f1)): $LAST ms"
tsnap 0; C0="$CLAST"; echo "first snapshot (baseline): $LAST ms"; parts
tsnap 1 "$C0"; C1="$CLAST"; echo "unchanged tree: $LAST ms"; for i in 2 3 4; do tsnap "$i" "$C1"; printf '   again: %s ms' "$LAST"; done; echo
mapfile -t TEN < <(ugit -C "$R" ls-files | awk 'NR % 97 == 0' | head -10)
for f in "${TEN[@]}"; do printf '\n// saffron v2d edit\n' >> "$R/$f"; done
tsnap 5 "$C1"; C5="$CLAST"; echo "10 files changed: $LAST ms"
t sgit --literal-pathspecs --git-dir="$S" diff-tree -r -z --raw --no-abbrev --no-renames --no-ext-diff --no-textconv "$C1" "$C5" >/dev/null; echo "   command 14 (list, 10 files): $LAST ms"
t sgit --literal-pathspecs --git-dir="$S" diff-tree -r -p -U3 --no-renames --no-ext-diff --no-textconv --no-color --full-index --diff-algorithm=myers "$C1" "$C5" -- "${TEN[0]}" >/dev/null; echo "   command 16 (one patch): $LAST ms"
t sgit --literal-pathspecs --git-dir="$S" diff-tree -r -z --raw --no-abbrev --no-renames --no-ext-diff --no-textconv "$C0" "$C5" >/dev/null; echo "   command 14 (whole thread): $LAST ms"
echo "store after 6 snapshots: $(du -sh "$S" | cut -f1), $(find "$S/objects" -type f | wc -l) files; private index $(du -h "$IDX" | cut -f1)"
sync; echo 3 2>/dev/null > /proc/sys/vm/drop_caches || echo "   (cannot drop the page cache without root: every time here is with a warm cache)"

say "B. seed from HEAD's tree (read-tree), the fallback"
make_store "$W/data/b"; H="$(ugit -C "$R" rev-parse HEAD)"; t xgit --git-dir="$S" read-tree "$H"; echo "read-tree: $LAST ms"
tsnap 0; B0="$CLAST"; echo "first snapshot (hashes every tracked file): $LAST ms"
tsnap 1 "$B0"; echo "unchanged tree after it: $LAST ms"
echo "store: $(du -sh "$S" | cut -f1)"

say "A2. seed copied, then one 'update-index -q --refresh' on the private index (Z2d: racy entries)"
make_store "$W/data/a2"; seed_copy; t wgit update-index -q --refresh; echo "refresh: $LAST ms (exit $?)"
tsnap 0; A0="$CLAST"; echo "first snapshot: $LAST ms"; parts
tsnap 1 "$A0"; echo "unchanged tree: $LAST ms"; tsnap 2 "$A0"; echo "   again: $LAST ms"

say "A3. the same in a new linked worktree (git worktree add: every file checked out in the index's own second)"
WT="$W/wt"; t ugit -C "$R" worktree add -q --detach "$WT" HEAD; echo "worktree add: $LAST ms"; MAINR="$R"; R="$WT"
make_store "$W/data/a3"; seed_copy; tsnap 0; A0="$CLAST"; echo "first snapshot, seed copied as designed: $LAST ms"; parts
tsnap 1 "$A0"; echo "unchanged tree: $LAST ms"
make_store "$W/data/a4"; seed_copy; t wgit update-index -q --refresh; echo "with the refresh: refresh $LAST ms"; tsnap 0; A0="$CLAST"; echo "first snapshot: $LAST ms"; parts
tsnap 1 "$A0"; echo "unchanged tree: $LAST ms"
R="$MAINR"; ugit -C "$R" worktree remove --force "$WT"

say "C. 5,000 new 4 KB files, without and with core.fsyncMethod=batch"
for v in c c2 c3; do make_store "$W/data/$v"; seed_copy; wgit update-index -q --refresh; tsnap 0; eval "BASE_$v=$CLAST"; done
mkdir -p "$R/v2d-new"; for i in $(seq 1 5000); do head -c 4096 /dev/urandom > "$R/v2d-new/f$i.bin"; done
S="$W/data/c/store.git"; IDX="$W/data/c/index"; tsnap 1 "$BASE_c"; echo "5,000 new files, pairs as designed: $LAST ms; store $(du -sh "$S" | cut -f1), $(find "$S/objects" -type f | wc -l) files"
S="$W/data/c2/store.git"; IDX="$W/data/c2/index"; PAIRS+=(core.fsyncMethod=batch); tsnap 1 "$BASE_c2"; echo "5,000 new files, + core.fsyncMethod=batch: $LAST ms; $(find "$S/objects" -type f | wc -l) files"
PAIRS=("${PAIRS[@]:0:15}"); S="$W/data/c3/store.git"; IDX="$W/data/c3/index"; PAIRS+=(core.fsync=none); tsnap 1 "$BASE_c3"; echo "5,000 new files, + core.fsync=none: $LAST ms"
PAIRS=("${PAIRS[@]:0:15}"); echo "core.fsync set anywhere git reads: $(sgit --git-dir="$S" config --get core.fsync || echo 'no (git default: loose objects are not fsynced)')"
rm -rf "$R/v2d-new"; for f in "${TEN[@]}"; do ugit -C "$R" checkout -q -- "$f"; done
echo "repository put back: $(ugit -C "$R" --no-optional-locks status --porcelain | wc -l) changes left"
