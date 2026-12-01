#!/usr/bin/env bash
# V2d-14, the case V2d-2 does not reach: a snapshot meets content the user's repository already holds
# (a file put back to its committed bytes), loose and packed. Does git touch the borrowed object or pack?
. "$(dirname "$(readlink -f "$0")")/common.sh"
for kind in loose packed readonly; do
  setup "v14$kind"; C0="$(snap 0)"
  [ "$kind" = packed ] && { ugit -C "$R" gc -q; ugit -C "$R" --no-optional-locks status >/dev/null; rm "$IDX"; seed_copy; C0="$(snap 5)"; }
  sleep 1.1; touch "$W/mark"; sleep 1.1
  B="$(state)"
  printf 'one\ntwo\n' > "$R/src/a.txt"                 # back to the committed bytes: the blob is in the user's objects
  B="$(state)"
  [ "$kind" = readonly ] && chmod -R a-w "$R/.git/objects"
  C1="$(snap 1 "$C0")"; rc=$?
  say "V2d-14 $kind: snap exit $rc; bytes $([ "$B" = "$(state)" ] && echo same || echo DIFFER)"
  echo "newer than the mark under the user's .git:"; find "$R/.git" -newer "$W/mark" -printf '%y %P\n' | sed -E 's/[0-9a-f]{38,}/<id>/'
  echo "is the blob also written to the store? $(find "$S/objects" -type f | grep -c "$(sgit --git-dir="$S" rev-parse "$C1:src/a.txt" | cut -c3-)")"
  [ "$kind" = readonly ] && chmod -R u+w "$R/.git/objects"
done
