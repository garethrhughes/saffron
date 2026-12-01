#!/usr/bin/env bash
# V2d-1 (a bare store with --work-tree; every argument list of section 3.3), V2d-2 (nothing of the user's is
# written) and V2d-14 (does git touch the user's object files). Also run in a linked worktree.
. "$(dirname "$(readlink -f "$0")")/common.sh"
"$GIT" --version; uname -r
run() { local name=$1; shift; "$@"; local rc=$?; printf '   [%s] exit %d\n' "$name" "$rc"; }

setup v01
say "V2d-1 ls-files --others (expect untracked.txt only)"; wgit ls-files -z --others --exclude-standard | show0
say "V2d-1 diff-files (expect a raw line and src/a.txt)"; wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all | show0
B0="$(state)"
C0="$(snap 0)"; say "V2d-1 snap 0: $C0"; sgit --git-dir="$S" ls-tree -r --name-only "$C0"
[ "$B0" = "$(state)" ] && echo "state same across snap 0" || echo "STATE DIFFERS across snap 0"

say "V2d-1 each list of section 3.3 as written"
G="$R/.git"; X=src
run "1 init" sgit init -q --bare --template="$W/tpl" --object-format=sha1 --initial-branch=saffron "$W/data/store2.git"
run "2 head" sgit --git-dir="$G" rev-parse --verify --end-of-options 'HEAD^{commit}'
HEADC="$(sgit --git-dir="$G" rev-parse --verify --end-of-options 'HEAD^{commit}')"
I2="$W/data/index2"
run "3 read-tree <head>" env true; ( IDX="$I2"; xgit --git-dir="$S" read-tree "$HEADC"; echo "   [3] exit $?"; xgit --git-dir="$S" ls-files | head -5 )
( IDX="$W/data/index3"; xgit --git-dir="$S" read-tree --empty; echo "   [4 read-tree --empty] exit $?"; ls -la "$W/data/index3" 2>&1 | cut -c1-60 )
printf 'edit\n' >> "$R/src/a.txt"; printf 'n2\n' > "$R/src/new2.txt"
run "5 diff-files -- X" wgit --literal-pathspecs diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all -- "$X" >/dev/null
echo "   5 as written (--literal-pathspecs before -C):"; xgit --literal-pathspecs -C "$R" --git-dir="$S" --work-tree="$R" diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all -- "$X" | show0; echo "   exit ${PIPESTATUS[0]}"
echo "   6 as written:"; xgit --literal-pathspecs -C "$R" --git-dir="$S" --work-tree="$R" ls-files -z --others --exclude-standard -- "$X" | show0; echo "   exit ${PIPESTATUS[0]}"
echo "   5 with empty scope (no --):"; xgit --literal-pathspecs -C "$R" --git-dir="$S" --work-tree="$R" diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all | show0
mkdir "$R/dir"; printf 'f\n' > "$R/dir/f"; snap 90 "$C0" >/dev/null; rm -rf "$R/dir"; printf 'now a file\n' > "$R/dir"
echo "   7 force-remove (dir/f, where dir became a file):"; printf 'dir/f\0' | wgit update-index -z --force-remove --stdin; echo "   exit $?"
echo "   8 add/remove/replace (dir, src/a.txt, src/new2.txt):"; printf 'dir\0src/a.txt\0src/new2.txt\0' | wgit update-index -z --add --remove --replace --stdin; echo "   exit $?"
echo "   8 alone on a file that replaced a folder (no command 7 first):"
mkdir "$R/dir2"; printf 'f\n' > "$R/dir2/f"; printf 'dir2/f\0' | wgit update-index -z --add --stdin; rm -rf "$R/dir2"; printf 'file\n' > "$R/dir2"
printf 'dir2\0' | wgit update-index -z --add --remove --replace --stdin; echo "   exit $?"; xgit --git-dir="$S" ls-files | grep dir2
T="$(xgit --git-dir="$S" write-tree)"; echo "   [9 write-tree] exit $? $T"
CM="$(MORE=('GIT_AUTHOR_DATE=@1700000000 +0000' 'GIT_COMMITTER_DATE=@1700000000 +0000'); xgit -c user.name=Saffron -c user.email=saffron@localhost --git-dir="$S" commit-tree --no-gpg-sign -p "$C0" -m "saffron snapshot 1 after_turn" "$T")"; echo "   [10 commit-tree] exit $? $CM"
run "11 update-ref" sgit --git-dir="$S" update-ref --no-deref refs/saffron/threads/t1/1 "$CM" ""
echo "   12 for-each-ref:"; sgit --git-dir="$S" for-each-ref '--format=%(refname)%00%(objectname)' refs/saffron/threads/t1/ | tr '\0' ' '; echo "   exit ${PIPESTATUS[0]}"
echo "   14 diff-tree raw:"; sgit --literal-pathspecs --git-dir="$S" diff-tree -r -z --raw --no-abbrev --no-renames --no-ext-diff --no-textconv "$C0" "$CM" -- "$X" | show0; echo "   exit ${PIPESTATUS[0]}"
echo "   14 no scope:"; sgit --literal-pathspecs --git-dir="$S" diff-tree -r -z --raw --no-abbrev --no-renames --no-ext-diff --no-textconv "$C0" "$CM" | show0
BLOB="$(sgit --git-dir="$S" rev-parse "$CM:src/a.txt")"
run "15 cat-file -s" sgit --git-dir="$S" cat-file -s "$BLOB"
echo "   16 patch:"; sgit --literal-pathspecs --git-dir="$S" diff-tree -r -p -U3 --no-renames --no-ext-diff --no-textconv --no-color --full-index --diff-algorithm=myers "$C0" "$CM" -- src/a.txt; echo "   exit $?"
echo "   13 delete by stdin:"; printf 'delete refs/saffron/threads/t1/90\0%s\0' "$(sgit --git-dir="$S" rev-parse refs/saffron/threads/t1/90)" | sgit --git-dir="$S" update-ref --stdin -z; echo "   exit $?"
sgit --git-dir="$S" for-each-ref
say ".git of the work tree listed anywhere? (expect nothing)"
wgit ls-files -z --others | show0 | grep -c '^\.git\(/\|$\)' ; xgit --git-dir="$S" ls-files | grep -c '^\.git/'
say "store config"; cat "$S/config"; ls "$S"

# ---- V2d-2 and V2d-14, a main checkout
setup v02
C0="$(snap 0)"
B="$(state)"; sleep 1.1; touch "$W/mark"; sleep 1.1; printf 'two\n' >> "$R/b.txt"; B2="$(state)"
B2="$(state)"; STAT0="$(stat -c '%y %i %s' "$R/.git/index")"
C1="$(snap 1 "$C0")"; [ "$B2" = "$(state)" ] && echo "same across snap 1" || echo "DIFFERS across snap 1"
rm "$R/src/a.txt"; B3="$(state)"; C2="$(snap 2 "$C1")"
say "V2d-2 main checkout"; [ "$B3" = "$(state)" ] && echo same || echo DIFFERS
echo "user's index stat before/after: $STAT0 | $(stat -c '%y %i %s' "$R/.git/index")"
echo "for-each-ref in the user's repository:"; ugit -C "$R" for-each-ref
echo "status (GIT_OPTIONAL_LOCKS=0, so the check itself writes nothing):"; ugit -C "$R" -c core.fsmonitor=false --no-optional-locks status --porcelain
echo "snapshot 2 tree:"; sgit --git-dir="$S" ls-tree -r --name-only "$C2"
say "V2d-14 files under the user's .git newer than the mark (expect nothing)"; find "$R/.git" -newer "$W/mark" | sed "s|$W/||"
echo "work-tree files newer than the mark (expect b.txt and folders the test itself changed):"; find "$R" -path "$R/.git" -prune -o -newer "$W/mark" -print | sed "s|$W/||"
echo "atime check: objects read have same mtime; count of object files: $(find "$R/.git/objects" -type f | wc -l)"
echo "objects in the store: $(find "$S/objects" -type f | grep -v info | wc -l)"

say "V2d-2 positive control: no GIT_INDEX_FILE and the git folder is the user's (must differ)"
PB="$(state)"; printf 'untracked.txt\0' | sgit -C "$R" update-index -z --add --stdin; [ "$PB" = "$(state)" ] && echo "same (CONTROL FAILED)" || echo "differs, as a control should"

# ---- V2d-2 in a linked worktree; the store borrows the common dir's objects
new_w v02wt; make_repo; ugit -C "$R" checkout -q -- src/a.txt
MAIN="$R"; ugit -C "$MAIN" worktree add -q -b saffron/t1 "$W/data/wt" main; R="$W/data/wt"
printf 'agent\n' >> "$R/src/a.txt"; printf 'n\n' > "$R/new.txt"
make_store "$W/data/snap"; seed_copy; cat "$S/objects/info/alternates" | sed "s|$W/||"
st2() { { find "$MAIN" -type f -print0; find "$R" -type f -print0; } | sort -z | xargs -0 sha256sum | sha256sum | cut -c1-16; }
touch "$W/mark"; sleep 1.1
B="$(st2)"; C0="$(snap 0)"; printf 'more\n' >> "$R/b.txt"; B1="$(st2)"; C1="$(snap 1 "$C0")"
say "V2d-2 linked worktree"; [ "$B1" = "$(st2)" ] && echo same || echo DIFFERS
sgit --git-dir="$S" ls-tree -r --name-only "$C1"; echo "newer than mark under the common dir:"; find "$MAIN/.git" -newer "$W/mark" | sed "s|$W/||"
ugit -C "$MAIN" for-each-ref
echo "the worktree's .git file in the index or listed as untracked? $(xgit --git-dir="$S" ls-files | grep -c '^\.git$') $(wgit ls-files --others | grep -c '^\.git$')"
