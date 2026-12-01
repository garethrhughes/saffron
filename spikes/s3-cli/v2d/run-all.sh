#!/usr/bin/env bash
# Feature 0005 (slice 2d), section 13: runs V2d-1 to V2d-15 and writes each script's output to
# $V2D_ROOT/out/ (default ~/.cache/saffron-v2d/out). Results as recorded: section 13.1 of the feature document.
#   run-all.sh            every check; V2d-13 on a clone of this repository and on a synthetic 100,000-file one
#   GIT=/path/to/git run-all.sh    the same with another git build (the floor, 2.35.2, is still owed)
#   KEEP=1                keep the throwaway folders (they are deleted otherwise, except out/)
# Nothing here touches the Saffron work tree: every repository is made under $V2D_ROOT.
# V2d-12 makes git die with SIGBUS on purpose; the core limit is set to 0 first so no dump is stored.
# V2d-16 is not here: it needs the Changes panel and its fixture (stream C).
here="$(dirname "$(readlink -f "$0")")"; . "$here/common.sh"
OUT="$V2D_ROOT/out"; mkdir -p "$OUT"; ulimit -c 0
# Review round 1 (section 13.1, V2d-17 to V2d-24): v17, v18, v20, v21 and v24 run here. v19 ends a git with SIGBUS on
# purpose and leaves a line in the system's journal, so it is run by hand; V2d-22 and V2d-23 are not scripts.
for s in v01-v02-v14 v14-freshen v01-extras v03-seeds v04-attributes v05-nested v06-special v07-v08-v09 v10-diff v11-v12 v15-strace v13-racy-refresh \
    v17-ntfs-names v18-stat-config v20-exclude-fifo v21-diff-config v24-refresh-tree-seed v26-ignore-fifo; do
  echo "-- $s"; bash "$here/$s.sh" > "$OUT/$s.txt" 2>&1 < /dev/null; echo "   exit $? -> $OUT/$s.txt"; done
mkdir -p "$V2D_ROOT/v13"
[ -d "$V2D_ROOT/v13/saffron" ] || "$GIT" clone -q "$(readlink -f "$here/../../..")" "$V2D_ROOT/v13/saffron"
[ -d "$V2D_ROOT/v13/large" ] || bash "$here/v13-make-large.sh" "$V2D_ROOT/v13/large" > "$OUT/v13-make-large.txt" 2>&1
echo "-- v25-refresh-cost large"; bash "$here/v25-refresh-cost.sh" "$V2D_ROOT/v13/large" > "$OUT/v25-refresh-cost.txt" 2>&1 < /dev/null; echo "   exit $?"
for r in saffron large; do echo "-- v13-cost $r"; bash "$here/v13-cost.sh" "$V2D_ROOT/v13/$r" "$r" > "$OUT/v13-cost-$r.txt" 2>&1 < /dev/null; echo "   exit $?"; done
[ -n "${KEEP:-}" ] || find "$V2D_ROOT" -mindepth 1 -maxdepth 1 ! -name out -exec chmod -R u+rwX {} + -exec rm -rf {} +
