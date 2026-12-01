#!/usr/bin/env bash
# V2d-11 (sparse checkout through the copied seed) and V2d-12 (a file changing under git; a stale lock).
. "$(dirname "$(readlink -f "$0")")/common.sh"
say "V2d-11 a clone with sparse-checkout set src"
new_w v11; mkdir -p "$W/origin/src" "$W/origin/docs/deep"; printf 'a\n' > "$W/origin/src/a.txt"; printf 'd\n' > "$W/origin/docs/d.txt"; printf 'e\n' > "$W/origin/docs/deep/e.txt"; printf 'top\n' > "$W/origin/top.txt"
ugit -C "$W/origin" init -q -b main; ugit -C "$W/origin" add -A; ugit -C "$W/origin" commit -qm c1
ugit clone -q --no-local "$W/origin" "$W/repo" 2>/dev/null || ugit clone -q "$W/origin" "$W/repo"; R="$W/repo"; ugit -C "$R" sparse-checkout set src
echo "on disk: $(ls "$R" | tr '\n' ' ') | sparse index: $(ugit -C "$R" config index.sparse || echo no) | skip-worktree entries: $(ugit -C "$R" ls-files -t | grep -c '^S')"
make_store; seed_copy; printf 'edit\n' >> "$R/src/a.txt"
echo "diff-files (expect src/a.txt only; nothing under docs/ as deleted):"; wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all | show0
C0="$(snap 0)"; echo "snap exit $?; tree: $(sgit --git-dir="$S" ls-tree -r --name-only "$C0" | tr '\n' ' ')"
echo "-- control: seed from HEAD's tree instead (no skip-worktree bits): files outside the cone show as deleted"
rm "$IDX"; xgit --git-dir="$S" read-tree "$(ugit -C "$R" rev-parse HEAD)"; wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all | show0 | grep -v '^:' | tr '\n' ' '; echo
echo "-- a file the user materialises outside the cone later (docs/d.txt written by hand), with the copied seed:"
rm "$IDX"; seed_copy; mkdir -p "$R/docs"; printf 'by hand\n' > "$R/docs/d.txt"; printf 'new\n' > "$R/docs/new.txt"
wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all | show0 | grep -v '^:' | tr '\n' ' '; echo "| others: $(wgit ls-files --others --exclude-standard | tr '\n' ' ')"

# A file that shrinks while git has it mapped kills git with SIGBUS. The first run of this check left core dumps
# with systemd-coredump; every run below has the core limit at 0 (see the last block for what that changes).
ulimit -c 0
churn() {  # churn <label> <first n> <count>: snap repeatedly, clearing a stale index.lock first as step 2 does
  local i c rc lock; for i in $(seq "$2" $(( $2 + $3 - 1 ))); do
    lock=no; [ -e "$IDX.lock" ] && { lock=stale; rm -f "$IDX.lock"; }
    snap_paths > "$W/paths" 2>"$W/err1"; wgit update-index -z --add --remove --replace --stdin < "$W/paths" 2>"$W/err"; rc=$?
    printf '%s run %s: update-index exit %s; index.lock before: %s; stderr: %s\n' "$1" "$i" "$rc" "$lock" "$(head -c 150 "$W/err" | tr '\n' ' ' | sed "s|$W/||g")"; done; }
say "V2d-12 a 20 MiB file truncated and rewritten while update-index runs, ten times"
setup v12; C="$(snap 0)"; head -c 20971520 /dev/urandom > "$R/churn.bin"
( while [ ! -e "$W/stop" ]; do head -c 20971520 /dev/urandom > "$R/churn.bin"; done ) & CH=$!
churn rewrite 1 10; touch "$W/stop"; wait $CH 2>/dev/null; rm -f "$W/stop"; rm -f "$IDX.lock"
say "V2d-12 a file that only grows (appended to) while update-index runs"
( while [ ! -e "$W/stop" ]; do head -c 65536 /dev/urandom >> "$R/churn.bin"; done ) & CH=$!
churn append 11 5; touch "$W/stop"; wait $CH 2>/dev/null; rm -f "$W/stop"; rm -f "$IDX.lock"; head -c 20971520 /dev/urandom > "$R/churn.bin"
say "V2d-12 a file replaced by rename (how editors and most tools save) while update-index runs"
( while [ ! -e "$W/stop" ]; do head -c 20971520 /dev/urandom > "$R/.churn.tmp"; mv "$R/.churn.tmp" "$R/churn.bin"; done ) & CH=$!
churn rename 16 5; touch "$W/stop"; wait $CH 2>/dev/null; rm -f "$W/stop"; rm -f "$IDX.lock" "$R/.churn.tmp"
say "V2d-12 the truncating writer again, with core.bigFileThreshold=32k on the capture calls (git streams the file instead of mapping it)"
( while [ ! -e "$W/stop" ]; do head -c 20971520 /dev/urandom > "$R/churn.bin"; done ) & CH=$!
PAIRS+=(core.bigFileThreshold=32k); churn stream 21 10; touch "$W/stop"; wait $CH 2>/dev/null; rm -f "$W/stop"; rm -f "$IDX.lock"
echo "what the streamed blobs became in the store: $(find "$S/objects/pack" -name '*.pack' | wc -l) pack files, $(find "$S/objects" -type f -path '*/[0-9a-f][0-9a-f]/*' | wc -l) loose objects"
c="$(snap 30 "$C")"; echo "quiet tree, same pair: snap exit $?; blob equals file: $([ "$(sgit --git-dir="$S" cat-file blob "$c:churn.bin" | sha256sum)" = "$(sha256sum < "$R/churn.bin")" ] && echo yes || echo NO)"
PAIRS=("${PAIRS[@]:0:15}"); rm -f "$R/churn.bin"; C="$c"
say "V2d-12 does a core limit of 0 keep the dump from being stored? (coredumpctl, last entries)"
coredumpctl list --no-pager 2>/dev/null | tail -2 | awk '{print $2, $3, $7, $8, $9, $10}'

say "V2d-12 a stale index lock"
touch "$IDX.lock"; printf 'z\n' >> "$R/b.txt"; snap 20 "$C" 2>"$W/err"; echo "exit $?"; sed "s|$W/||g" "$W/err" | head -12
rm "$IDX.lock"; c="$(snap 20 "$C")"; echo "after removing the lock: exit $? ${c:0:12}"
say "V2d-12 other stale locks in the store: a ref lock and an object tmp file"
touch "$S/refs/saffron/threads/t1/21.lock"; printf 'y\n' >> "$R/b.txt"; snap 21 "$c" 2>&1 | sed "s|$W/||g" | head -6; echo "exit ${PIPESTATUS[0]}"; rm -f "$S/refs/saffron/threads/t1/21.lock"
echo "locks under the snapshot folder after a kill -9 of update-index mid-write:"
head -c 104857600 /dev/urandom > "$R/huge.bin"; ( printf 'huge.bin\0' | wgit update-index -z --add --stdin ) & sleep 0.15; pkill -9 -f "update-index -z --add --stdin" ; wait 2>/dev/null
find "$W/data" -name '*.lock' -o -name 'tmp_obj_*' | sed "s|$W/||"; rm -f "$R/huge.bin"
