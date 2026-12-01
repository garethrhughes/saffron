#!/usr/bin/env bash
# V2d-20 (review round 1, infosec F-2): a FIFO where the user's info/exclude was. Git's own listing never opens it
# (its git folder is the store); a plain open for reading, which is what Saffron's copy did, blocks. Also what git
# does with a FIFO, a link and /dev/zero at the STORE's info/exclude, were the copy ever to put one there.
# Throwaway spike code.
. "$(dirname "$(readlink -f "$0")")/common.sh"; ulimit -c 0
list() { timeout 5 env -i PATH="$PATH" HOME="$W/home" GIT_INDEX_FILE="$IDX" "$GIT" --no-pager -C "$R" --git-dir="$S" --work-tree="$R" ls-files -z --others --exclude-standard | show0 | tr '\n' ' '; echo "(exit ${PIPESTATUS[0]}; 124 is the 5 s timeout)"; }
say "a FIFO at <repo>/.git/info/exclude"
setup e1; rm -f "$R/.git/info/exclude"; mkfifo "$R/.git/info/exclude"
echo "git's listing: $(list)"
timeout 2 cat "$R/.git/info/exclude" > /dev/null; echo "a plain open for reading (the copy as first built): exit $? (124: it blocked until killed)"
say "the store's own info/exclude as a FIFO, a link to a file outside, and /dev/zero"
setup e2; mkfifo "$S/info/exclude"; echo "FIFO: $(list)"
setup e3; printf '*.txt\n' > "$W/outside"; ln -s "$W/outside" "$S/info/exclude"; echo "link (git follows it: untracked.txt is ignored when it does): $(list)"
setup e4; ln -s /dev/zero "$S/info/exclude"; echo "/dev/zero: $(list)"
