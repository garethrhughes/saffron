#!/usr/bin/env bash
# V2d-26 (review round 2, infosec G-1): a FIFO named .gitignore, or .gitattributes, in the work tree. Which of
# command 6 (the listing of untracked files), command 5 (changed tracked files), command 5a (the refresh) and
# command 8 (add and update) wait on it? Each under `timeout 5`: 124 means it blocked until killed.
# Run as Saffron runs them (the store as git folder, the private index, store calls' environment), in two states of
# the index: "racy" (files written in the index's own second, as in a fresh checkout: git compares their content) and
# "settled" (the index a second newer than every file: git trusts their stat data). Controls: a FIFO of another
# name, and the user's own git in the repository itself. Throwaway spike code.
. "$(dirname "$(readlink -f "$0")")/common.sh"; ulimit -c 0
try() { timeout 5 env -i PATH="$PATH" HOME="$W/home" GIT_INDEX_FILE="$IDX" GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1 "$GIT" --no-pager -C "$R" --git-dir="$S" --work-tree="$R" "$@" > /dev/null 2>&1 < "${IN:-/dev/null}"; echo "exit $?"; }
four() {
  echo "  command 6, ls-files --others --exclude-standard: $(try ls-files -z --others --exclude-standard)"
  echo "  command 5, diff-files: $(try diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all)"
  echo "  command 5a, update-index --refresh: $(try update-index -q --unmerged --ignore-missing --ignore-submodules --refresh)"
  printf 'untracked.txt\0' > "$W/paths"
  echo "  command 8, update-index --add --stdin (one new file): $(IN="$W/paths" try update-index -z --add --remove --replace --stdin)"; }
for state in racy settled; do
  for name in .gitignore .gitattributes not-a-git-file; do
    say "$state index; a FIFO named $name in the top folder"
    setup g
    if [ "$state" = settled ]; then sleep 1.1; touch "$R/.git/index"; rm "$IDX"; seed_copy; snap 0 > /dev/null; sleep 1.1; printf 'later\n' > "$R/untracked.txt"; fi
    rm -f "$R/$name"; mkfifo "$R/$name"; four; rm -f "$R/$name"
  done
done
say "a FIFO named .gitignore one folder down (racy index)"
setup g2; mkfifo "$R/src/.gitignore"; echo "  command 6: $(try ls-files -z --others --exclude-standard)"; rm -f "$R/src/.gitignore"
say "control: the user's own git in the repository, a FIFO named .gitattributes"
setup g3; mkfifo "$R/.gitattributes"
for c in "ls-files -z --others --exclude-standard" "update-index -q --refresh" "add untracked.txt" "diff-files --raw"; do
  timeout 5 env -i PATH="$PATH" HOME="$W/home" "$GIT" --no-pager -C "$R" $c > /dev/null 2>&1; echo "  git $c: exit $?"; done
rm -f "$R/.gitattributes"
