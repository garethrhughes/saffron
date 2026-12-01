#!/usr/bin/env bash
# Found by V2d-13 (Z2d): a seed copied with its modification time kept is "racy" for every file checked out in
# the index's own second (a fresh clone, a new worktree), so diff-files re-reads all of them at every capture.
# The candidate fix, command 5a: update-index -q --unmerged --ignore-missing --ignore-submodules --refresh on the
# private index before diff-files. This checks its edges: a conflicted seed, a missing file, a submodule with a
# hostile config, attributes, the user's files untouched.
. "$(dirname "$(readlink -f "$0")")/common.sh"
refresh() { wgit update-index -q --unmerged --ignore-missing --ignore-submodules --refresh; }
say "plain: racy seed (file rewritten in the index's own second, same size), refresh, then snap"
setup r1; ugit -C "$R" add -A; printf 'ONE\ntwo\nmine\n' > "$R/src/a.txt"; touch -d "@$(stat -c %Y "$R/.git/index")" "$R/src/a.txt"   # same size, same second as the index: racy
rm "$IDX"; seed_copy; B="$(state)"; refresh; echo "refresh exit $?"; echo "diff-files lists: $(wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all | show0 | grep -v '^:' | tr '\n' ' ')"
C="$(snap 0)"; echo "snapshot holds the racy edit: $(sgit --git-dir="$S" cat-file blob "$C:src/a.txt" | head -1); the user's files and index unchanged: $([ "$B" = "$(state)" ] && echo yes || echo NO)"
say "conflicted seed and a missing file"
setup r2; ugit -C "$R" checkout -q -- src/a.txt; ugit -C "$R" checkout -q -b side; printf 'one\nSIDE\n' > "$R/src/a.txt"; ugit -C "$R" commit -qam side
ugit -C "$R" checkout -q main; printf 'one\nMAIN\n' > "$R/src/a.txt"; ugit -C "$R" commit -qam main; ugit -C "$R" merge side >/dev/null 2>&1; rm "$R/b.txt"
rm "$IDX"; seed_copy; refresh; echo "refresh exit $? (without --unmerged: $(wgit update-index -q --ignore-missing --ignore-submodules --refresh >/dev/null 2>&1; echo $?), without -q: $(wgit update-index --unmerged --ignore-missing --ignore-submodules --refresh >/dev/null 2>&1; echo $?))"
C="$(snap 0)"; echo "snap exit $?; tree: $(sgit --git-dir="$S" ls-tree -r --name-only "$C" | tr '\n' ' ')"
say "a submodule whose config names an fsmonitor program; the core.fsmonitor pair dropped so that entering it would show"
setup r3; printf '#!/bin/sh\ntouch "%s/marker-fsmonitor"\n' "$W" > "$W/fsm.sh"; chmod +x "$W/fsm.sh"
ugit -C "$R" init -q mod; printf 'm\n' > "$R/mod/m.txt"; ugit -C "$R/mod" add -A; ugit -C "$R/mod" commit -qm mod
ugit -C "$R" update-index --add --cacheinfo "160000,$(ugit -C "$R/mod" rev-parse HEAD),mod"; ugit -C "$R" commit -qm gitlink; ugit -C "$R/mod" config core.fsmonitor "$W/fsm.sh"; printf 'dirty\n' >> "$R/mod/m.txt"
rm "$IDX"; seed_copy; PAIRS=(core.hooksPath=/dev/null)
strace -f -qq -e trace=execve,openat -o "$W/trace" env -i PATH="$PATH" HOME="$W/home" GIT_INDEX_FILE="$IDX" GIT_CONFIG_COUNT=1 GIT_CONFIG_KEY_0=core.hooksPath GIT_CONFIG_VALUE_0=/dev/null "$GIT" --no-pager -C "$R" --git-dir="$S" --work-tree="$R" update-index -q --unmerged --ignore-missing --ignore-submodules --refresh
echo "with --ignore-submodules: exit $?; processes $(grep -c execve "$W/trace"); opens under mod/: $(grep -c 'mod/' "$W/trace")"; marker "$W/marker-fsmonitor"
strace -f -qq -e trace=execve,openat -o "$W/trace2" env -i PATH="$PATH" HOME="$W/home" GIT_INDEX_FILE="$IDX" GIT_CONFIG_COUNT=1 GIT_CONFIG_KEY_0=core.hooksPath GIT_CONFIG_VALUE_0=/dev/null "$GIT" --no-pager -C "$R" --git-dir="$S" --work-tree="$R" update-index -q --unmerged --ignore-missing --refresh
echo "control, without it: exit $?; processes $(grep -c execve "$W/trace2"); opens under mod/: $(grep -c 'mod/' "$W/trace2")"; marker "$W/marker-fsmonitor"
