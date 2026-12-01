# Feature 0005 (slice 2d), section 13: the common setup as a file to source (bash). Throwaway spike code.
# Every check makes its own folder under $V2D_ROOT (default ~/.cache/saffron-v2d, under /home as the design asks)
# and never touches the Saffron repository's work tree. GIT can be set to try another git build (the floor).
# Differences from the section's pasted setup, none of which changes a command under test:
#   - HOME is an empty folder ($W/home) unless SHOME is set, so the developer's own global config plays no part;
#   - snap is NUL-safe (names with a newline, V2d-10) and takes the kind as a third argument;
#   - the thread's ref folder is t1; PAIRS can be edited by a check (controls drop one pair).
set -u
V2D_ROOT="${V2D_ROOT:-$HOME/.cache/saffron-v2d}"; mkdir -p "$V2D_ROOT"
GIT="${GIT:-$(readlink -f "$(command -v git)")}"
REALHOME="$HOME"
PAIRS=(core.hooksPath=/dev/null core.fsmonitor=false submodule.recurse=false diff.ignoreSubmodules=all gc.auto=0
  maintenance.auto=false protocol.allow=never credential.helper= core.splitIndex=false core.untrackedCache=false
  core.autocrlf=false core.safecrlf=false core.attributesFile=/dev/null core.logAllRefUpdates=false commit.gpgSign=false)
EXTRA=(); MORE=()
ATTR_LINE='* -text -eol -crlf -filter -ident -working-tree-encoding'
# Saffron's git: environment from nothing and the pairs. SHOME: another HOME. EXTRA: more variables.
sgit() { local e=(PATH="$PATH" HOME="${SHOME:-$W/home}" LC_ALL=C GIT_TERMINAL_PROMPT=0 GIT_NO_REPLACE_OBJECTS=1 GIT_EDITOR=true
    "GIT_CONFIG_COUNT=${#PAIRS[@]}") i=0 p
  for p in "${PAIRS[@]}"; do e+=("GIT_CONFIG_KEY_$i=${p%%=*}" "GIT_CONFIG_VALUE_$i=${p#*=}"); i=$((i+1)); done
  env -i "${e[@]}" ${EXTRA[@]+"${EXTRA[@]}"} "$GIT" --no-pager "$@"; }
# The user's own git in a fixture repository: the same clean environment, no private index.
ugit() { env -i PATH="$PATH" HOME="${SHOME:-$W/home}" LC_ALL=C GIT_TERMINAL_PROMPT=0 "$GIT" --no-pager \
  -c user.name=t -c user.email=t@invalid -c protocol.file.allow=always "$@"; }
xgit() { local EXTRA=("GIT_INDEX_FILE=$IDX" ${MORE[@]+"${MORE[@]}"}); sgit "$@"; }   # a call with the private index
wgit() { xgit -C "$R" --git-dir="$S" --work-tree="$R" "$@"; }                          # ... that reads the work tree
state() { find "$R" -type f -print0 | sort -z | xargs -0 sha256sum | sha256sum | cut -c1-16; }  # every byte, .git included
new_w() {  # new_w <name>: a fresh throwaway folder; sets W, clears SHOME
  unset SHOME
  W="$(mktemp -d "$V2D_ROOT/$1.XXXXXX")"; chmod 700 "$W"; mkdir -m 700 "$W/data" "$W/home" "$W/tpl"; }
make_repo() {  # make_repo: sets R; one commit, then an uncommitted edit, an untracked file and an ignored one
  R="$W/repo"; mkdir -p "$R/src"; printf 'one\ntwo\n' > "$R/src/a.txt"; printf 'keep\n' > "$R/b.txt"; printf '*.log\n' > "$R/.gitignore"
  ugit -C "$R" init -q -b main; ugit -C "$R" add -A; ugit -C "$R" commit -qm c1
  printf 'one\ntwo\nmine\n' > "$R/src/a.txt"; printf 'new\n' > "$R/untracked.txt"; printf 'x\n' > "$R/build.log"; }
make_store() {  # make_store [dir]: section 3.4 step 2; sets S and IDX. Needs R.
  local d="${1:-$W/data}"; mkdir -p -m 700 "$d"; S="$d/store.git"; IDX="$d/index"
  local fmt; fmt="$(ugit -C "$R" rev-parse --show-object-format 2>/dev/null || echo sha1)"
  sgit init -q --bare --template="$W/tpl" --object-format="$fmt" --initial-branch=saffron "$S" || return 1
  rm -rf "$S/hooks"
  printf '%s\n' "$(ugit -C "$R" rev-parse --path-format=absolute --git-common-dir)/objects" > "$S/objects/info/alternates"
  mkdir -p "$S/info"; printf '%s\n' "$ATTR_LINE" > "$S/info/attributes"; }
seed_copy() { cp -p "$(ugit -C "$R" rev-parse --path-format=absolute --git-dir)/index" "$IDX"; }
# snap <n> [parent] [kind]: steps 4 to 10 of section 3.4, without the vetting; prints the commit. NUL-safe.
snap_paths() {
  { wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all || return 1
    wgit ls-files -z --others --exclude-standard || return 1; } |
    while IFS= read -r -d '' p; do case "$p" in :[0-7]*) ;; */) ;; *) printf '%s\0' "$p";; esac; done; }
snap() {
  snap_paths | wgit update-index -z --add --remove --replace --stdin || return 1
  local t c; t="$(xgit --git-dir="$S" write-tree)" || return 1
  c="$(MORE=('GIT_AUTHOR_DATE=@1700000000 +0000' 'GIT_COMMITTER_DATE=@1700000000 +0000'); xgit -c user.name=Saffron \
      -c user.email=saffron@localhost --git-dir="$S" commit-tree --no-gpg-sign ${2:+-p "$2"} -m "saffron snapshot $1 ${3:-after_turn}" "$t")" || return 1
  sgit --git-dir="$S" update-ref --no-deref "refs/saffron/threads/t1/$1" "$c" "" && printf '%s\n' "$c"; }
setup() { new_w "$1"; make_repo; make_store; seed_copy; }   # the section's whole pasted setup
say() { printf '\n== %s\n' "$*"; }
show0() { tr '\0' '\n'; }
ms() { local s e; s=$(date +%s%N); "$@" >/dev/null; local rc=$?; e=$(date +%s%N); printf '%d ms (exit %d)\n' $(( (e-s)/1000000 )) "$rc" >&2; return $rc; }
marker() { [ -e "$1" ] && echo "MARKER PRESENT: $(basename "$1")" || echo "no marker: $(basename "$1")"; }
