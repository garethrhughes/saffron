#!/usr/bin/env bash
# V2d-7 (no hook fires on plumbing), V2d-8 (the commit) and V2d-9 (the ref, deletion, no reflog).
. "$(dirname "$(readlink -f "$0")")/common.sh"
hooks() { mkdir -p "$1"; local h; for h in post-index-change reference-transaction pre-commit post-commit commit-msg pre-auto-gc; do
    printf '#!/bin/sh\ntouch "%s/marker-%s"\n' "$W" "$h" > "$1/$h"; chmod +x "$1/$h"; done; }
say "V2d-7 hooks in the store's hooks/ folder, pairs as designed"; setup v07; hooks "$S/hooks"; C="$(snap 0)"; echo "snap exit $?"
marker "$W/marker-post-index-change"; marker "$W/marker-reference-transaction"; ls "$W" | grep -c marker
say "V2d-7 positive control: core.hooksPath dropped from the pairs (both markers expected)"; setup v07c; hooks "$S/hooks"; PAIRS=("${PAIRS[@]:1}"); C="$(snap 0)"; echo "snap exit $?"
marker "$W/marker-post-index-change"; marker "$W/marker-reference-transaction"; ls "$W" | grep marker | tr '\n' ' '; echo
. "$(dirname "$(readlink -f "$0")")/common.sh"
say "V2d-7: init without --template, with the user's init.templateDir holding a hook (why step 2 gives an empty template and deletes hooks/)"
new_w v07t; make_repo; SHOME="$W/home"; mkdir -p "$W/usertpl/hooks"; hooks "$W/usertpl/hooks"; printf '[init]\n\ttemplateDir = %s\n' "$W/usertpl" > "$W/home/.gitconfig"
sgit init -q --bare --object-format=sha1 --initial-branch=saffron "$W/data/plain.git"; echo "hooks copied without --template: $(ls "$W/data/plain.git/hooks" 2>/dev/null | wc -l)"
sgit init -q --bare --template="$W/tpl" --object-format=sha1 --initial-branch=saffron "$W/data/tpl.git"; echo "with --template=<empty>: hooks folder $([ -d "$W/data/tpl.git/hooks" ] && echo exists || echo absent); entries: $(ls "$W/data/tpl.git" | tr '\n' ' ')"

say "V2d-8 the commit under a hostile global config"
new_w v08; make_repo; SHOME="$W/home"
printf '#!/bin/sh\ntouch "%s/marker-gpg"\nexit 1\n' "$W" > "$W/gpg.sh"; chmod +x "$W/gpg.sh"
printf '[user]\n\tname = The User\n\temail = user@example.invalid\n\tsigningkey = ABCDEF\n[commit]\n\tgpgSign = true\n[gpg]\n\tprogram = %s\n[tag]\n\tgpgSign = true\n[i18n]\n\tcommitEncoding = ISO-8859-1\n' "$W/gpg.sh" > "$W/home/.gitconfig"
make_store "$W/data/s1"; seed_copy; CA="$(snap 0)"; SA="$S"
make_store "$W/data/s2"; seed_copy; CB="$(snap 0)"
echo "store 1: $CA"; echo "store 2: $CB"; [ "$CA" = "$CB" ] && echo "same commit id in both" || echo "COMMIT IDS DIFFER"
sgit --git-dir="$S" cat-file -p "$CB"; marker "$W/marker-gpg"
echo "-- commit.gpgSign pair and --no-gpg-sign both dropped (commit-tree is plumbing: does it sign at all?)"
( PAIRS=("${PAIRS[@]:0:14}"); t="$(xgit --git-dir="$S" write-tree)"; xgit -c user.name=Saffron -c user.email=saffron@localhost --git-dir="$S" commit-tree -m x "$t" >/dev/null 2>&1; echo "exit $?" ); marker "$W/marker-gpg"
echo "-- positive control for the plant: commit-tree -S (the signing program must start)"
( t="$(xgit --git-dir="$S" write-tree)"; xgit -c user.name=Saffron -c user.email=saffron@localhost --git-dir="$S" commit-tree -S -m x "$t" 2>&1 | head -2 | cut -c1-100 ); marker "$W/marker-gpg"
echo "-- with the pair i18n.commitEncoding=UTF-8 added: is the encoding header gone and the id independent of the user's config?"
PAIRS+=(i18n.commitEncoding=UTF-8); make_store "$W/data/s3"; seed_copy; CC="$(snap 0)"; sgit --git-dir="$S" cat-file -p "$CC" | sed -n 2,5p
SHOME="$W/home2"; mkdir "$W/home2"; make_store "$W/data/s4"; seed_copy; CD="$(snap 0)"; [ "$CC" = "$CD" ] && echo "same id under an empty HOME: $CD" || echo "DIFFERS under an empty HOME"

say "V2d-9 the ref is made only when absent"; setup v09; C0="$(snap 0)"; printf 'more\n' >> "$R/b.txt"
snap 0 2>"$W/err"; echo "second snap 0 exit $?"; cat "$W/err"
echo "-- the same ref, same value, old value empty:"; sgit --git-dir="$S" update-ref --no-deref refs/saffron/threads/t1/0 "$C0" ""; echo "exit $?"
echo "-- delete by standard input with the right old value:"; printf 'delete refs/saffron/threads/t1/0\0%s\0' "$C0" | sgit --git-dir="$S" update-ref --stdin -z; echo "exit $?"; sgit --git-dir="$S" for-each-ref | wc -l
C0="$(snap 0)"; C1="$(snap 1 "$C0")"
echo "-- delete with a wrong old value:"; printf 'delete refs/saffron/threads/t1/0\0%s\0' "$C1" | sgit --git-dir="$S" update-ref --stdin -z; echo "exit $?"
echo "-- two deletes in one call:"; printf 'delete refs/saffron/threads/t1/0\0%s\0delete refs/saffron/threads/t1/1\0%s\0' "$C0" "$C1" | sgit --git-dir="$S" update-ref --stdin -z; echo "exit $?"; sgit --git-dir="$S" for-each-ref | wc -l
echo "logs folder: $(ls -d "$S/logs" 2>&1 | sed "s|$W/||")"; echo "store entries: $(ls "$S" | tr '\n' ' ')"; echo "HEAD: $(cat "$S/HEAD")"; echo "ref storage: $(ls "$S/refs" | tr '\n' ' ') $(grep -c . "$S/config") config lines"
