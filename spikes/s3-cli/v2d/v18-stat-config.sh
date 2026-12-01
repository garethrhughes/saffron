#!/usr/bin/env bash
# V2d-18 (review round 1, infosec F-4): keys in the user's GLOBAL config that make diff-files miss a change:
# core.checkStat=minimal, core.trustctime=false, core.ignoreStat=true, core.fileMode=false, core.symlinks=false.
# For each: snapshot, change, list. Then the same listing with GIT_CONFIG_GLOBAL=/dev/null and
# GIT_CONFIG_NOSYSTEM=1 (the fix), and with explicit pairs (the fallback). Throwaway spike code.
. "$(dirname "$(readlink -f "$0")")/common.sh"; ulimit -c 0
listed() { wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all | show0 | grep -v '^:' | tr '\n' ' '; }
same_length_edit() { local f="$R/src/a.txt"; cp -p "$f" "$W/old"; sleep 1.1; printf 'ONE\ntwo\nmine\n' > "$f"; touch -r "$W/old" "$f"; }
chmod_x() { chmod +x "$R/b.txt"; }
edit_plain() { sleep 1.1; printf 'one\nchanged and longer\n' > "$R/src/a.txt"; }
to_link() { rm "$R/b.txt"; ln -s src/a.txt "$R/b.txt"; }
case_() {  # case_ <label> <key=value> <mutation function>: each of the three modes takes its own snapshots
  local mode
  for mode in "as built" "global and system config off" "explicit pairs"; do
    setup s; printf '[core]\n\t%s\n' "${2/=/ = }" > "$W/home/.gitconfig"
    # Not racy: the seed's time is a second later than every file's (else git compares content whatever the keys say).
    sleep 1.1; touch "$R/.git/index"; rm "$IDX"; seed_copy
    case "$mode" in
      "global and system config off") MORE=(GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1);;
      "explicit pairs") PAIRS+=(core.trustctime=true core.checkStat=default core.ignoreStat=false core.fileMode=true core.symlinks=true core.ignoreCase=false);;
    esac
    snap 0 >/dev/null; "$3"
    printf '%-12s [%s] %-30s listed = %s\n' "$1" "$2" "$mode:" "'$(listed)'"
    MORE=(); PAIRS=("${PAIRS[@]:0:15}")
  done; }
say "same-length edit with its old mtime put back (ctime still moves)"
case_ "control" "bare=false" same_length_edit
case_ "checkStat" "checkStat=minimal" same_length_edit
case_ "trustctime" "trustctime=false" same_length_edit
say "ignoreStat: after the first snapshot's update-index, entries are assume-unchanged"
case_ "ignoreStat" "ignoreStat=true" edit_plain
say "fileMode with chmod +x"
case_ "fileMode" "fileMode=false" chmod_x
say "symlinks=false: a file replaced by a link"
case_ "symlinks" "symlinks=false" to_link
say "global core.excludesFile is lost with GIT_CONFIG_GLOBAL=/dev/null unless passed as a pair"
setup s; printf '*.mine\n' > "$W/home/ignore"; printf '[core]\n\texcludesFile = %s\n' "$W/home/ignore" > "$W/home/.gitconfig"; printf 'x\n' > "$R/x.mine"
echo "as built: $(wgit ls-files -z --others --exclude-standard | show0 | tr '\n' ' ')"
echo "global off: $(MORE=(GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1); wgit ls-files -z --others --exclude-standard | show0 | tr '\n' ' ')"
echo "global off, pair core.excludesFile: $(MORE=(GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1); PAIRS+=("core.excludesFile=$W/home/ignore"); wgit ls-files -z --others --exclude-standard | show0 | tr '\n' ' ')"
say "the default global ignore file (\$HOME/.config/git/ignore) with the global config off"
setup s; mkdir -p "$W/home/.config/git"; printf '*.mine\n' > "$W/home/.config/git/ignore"; printf 'x\n' > "$R/x.mine"
echo "as built: $(wgit ls-files -z --others --exclude-standard | show0 | tr '\n' ' ')"
echo "global off: $(MORE=(GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1); wgit ls-files -z --others --exclude-standard | show0 | tr '\n' ' ')"
say "what the scan (config --list --show-scope --show-origin -z) gives for core.excludesfile"
setup s; printf '[core]\n\texcludesFile = ~/ignore\n' > "$W/home/.gitconfig"
sgit --git-dir="$S" config --list --show-scope --show-origin -z | tr '\0' '|' | grep -o 'global|[^|]*|core.excludesfile[^|]*' ; echo
echo "path type: $(sgit --git-dir="$S" config --type=path --get core.excludesFile)"
