#!/usr/bin/env bash
# V2d-5: nested repositories and a submodule are named, not opened.
. "$(dirname "$(readlink -f "$0")")/common.sh"
setup v05
printf '#!/bin/sh\ntouch "%s/marker-fsmonitor"\n' "$W" > "$W/fsm.sh"; chmod +x "$W/fsm.sh"
printf '#!/bin/sh\ntouch "%s/marker-nested-hook"\n' "$W" > "$W/hook.sh"; chmod +x "$W/hook.sh"
ugit -C "$R" init -q n1; printf 'in n1\n' > "$R/n1/file.txt"
ugit -C "$R" init -q n2; printf 'in n2\n' > "$R/n2/file.txt"; ugit -C "$R/n2" add -A; ugit -C "$R/n2" commit -qm n2
ugit -C "$R/n2" config core.fsmonitor "$W/fsm.sh"; ugit -C "$R/n2" config core.hooksPath "$W/hooks-n2"; printf 'dirty\n' >> "$R/n2/file.txt"
mkdir "$R/n3"; printf 'gitdir: ../n2/.git\n' > "$R/n3/.git"; printf 'in n3\n' > "$R/n3/file.txt"
mkdir "$R/n4"; printf 'gitdir: /nonexistent/x\n' > "$R/n4/.git"; printf 'in n4\n' > "$R/n4/file.txt"
mkdir "$R/n5"; mkdir "$R/n5/.git"; printf 'in n5 (an empty .git folder)\n' > "$R/n5/file.txt"
mkdir -p "$R/deep/n6"; ugit -C "$R/deep" init -q n6; printf 'in n6\n' > "$R/deep/n6/file.txt"; printf 'beside\n' > "$R/deep/beside.txt"
ugit -C "$R" init -q mod; printf 'm\n' > "$R/mod/m.txt"; ugit -C "$R/mod" add -A; ugit -C "$R/mod" commit -qm mod
ugit -C "$R" update-index --add --cacheinfo "160000,$(ugit -C "$R/mod" rev-parse HEAD),mod"; ugit -C "$R" commit -qm gitlink
printf 'dirty in mod\n' >> "$R/mod/m.txt"; printf 'new\n' > "$R/mod/untracked-in-mod.txt"; ugit -C "$R/mod" config core.fsmonitor "$W/fsm.sh"
rm "$IDX"; seed_copy
say "ls-files --others --exclude-standard"; wgit ls-files -z --others --exclude-standard | show0; echo "exit ${PIPESTATUS[0]}"
say "diff-files"; wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all | show0; echo "exit ${PIPESTATUS[0]}"
C="$(snap 0)"; say "snap exit $? ; tree"; sgit --git-dir="$S" ls-tree -r "$C" | cut -c1-12,53-
marker "$W/marker-fsmonitor"
say "control 1: diff-files without --ignore-submodules=all, pairs kept (diff.ignoreSubmodules=all, core.fsmonitor=false)"
wgit diff-files -z --raw --no-abbrev --no-renames | show0 | grep -v '^:'; marker "$W/marker-fsmonitor"
say "control 2: also without the diff.ignoreSubmodules and core.fsmonitor pairs: git runs status inside mod, with mod's config"
( PAIRS=(core.hooksPath=/dev/null); wgit diff-files -z --raw --no-abbrev --no-renames 2>&1 | show0 | grep -v '^:' ); marker "$W/marker-fsmonitor"; rm -f "$W/marker-fsmonitor"
say "what if a nested folder is handed to update-index (step 6 must never do it)"
for p in n1 n1/ n2 n2/ n3/ n5/ n2/file.txt n1/file.txt n3/file.txt deep/n6/file.txt mod/m.txt; do printf '%s\0' "$p" | wgit update-index -z --add --remove --replace --stdin 2>&1 | head -2 | cut -c1-150; echo "  [$p] exit ${PIPESTATUS[1]}"; done
xgit --git-dir="$S" ls-files -s | cut -c1-7,50-
marker "$W/marker-fsmonitor"
say "n2 handed to update-index as a folder: what does git record?"; printf 'n2\0' | wgit update-index -z --add --stdin; xgit --git-dir="$S" ls-files -s n2 | cut -c1-7,50-
say "a folder with tracked files becomes a repository afterwards (git init in src)"
ugit -C "$R" init -q src; printf 'later\n' >> "$R/src/a.txt"; printf 'n\n' > "$R/src/newer.txt"
wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all | show0 | grep -v '^:'; echo "-- others:"; wgit ls-files -z --others --exclude-standard | show0 | grep src
marker "$W/marker-fsmonitor"
