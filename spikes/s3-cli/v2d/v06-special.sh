#!/usr/bin/env bash
# V2d-6: special files and links.
. "$(dirname "$(readlink -f "$0")")/common.sh"
setup v06; C0="$(snap 0)"
mkfifo "$R/p"; ln -s /etc/passwd "$R/l1"; ln -s src "$R/l2"; ln -s nowhere "$R/l3"
python3 -c "import socket,sys; s=socket.socket(socket.AF_UNIX); s.bind(sys.argv[1])" "$R/sock"
say "ls-files --others with a FIFO and a socket in the tree (timeout 5)"
timeout 5 env true; EXTRA=(); ( timeout 5 bash -c ". '$(dirname "$(readlink -f "$0")")/common.sh'; W='$W'; R='$R'; S='$S'; IDX='$IDX'; wgit ls-files -z --others --exclude-standard" | show0; echo "exit ${PIPESTATUS[0]} (124 = timed out)" )
say "the FIFO, the socket and the links handed to update-index (timeout 5)"
for p in p sock l1 l2 l3; do printf '%s\0' "$p" | timeout 5 bash -c ". '$(dirname "$(readlink -f "$0")")/common.sh'; W='$W'; R='$R'; S='$S'; IDX='$IDX'; wgit update-index -z --add --remove --replace --stdin" 2>&1 | head -2 | cut -c1-160; echo "  [$p] exit ${PIPESTATUS[1]}"; done
xgit --git-dir="$S" ls-files -s | cut -c1-7,50-
echo "l1 blob: $(xgit --git-dir="$S" cat-file blob :l1); l2 blob: $(xgit --git-dir="$S" cat-file blob :l2)"
say "snap with them all in place (the unvetted snap passes the FIFO to git)"; rm -f "$R/p" "$R/sock"; C1="$(snap 1 "$C0")"; echo "exit $?"; sgit --git-dir="$S" ls-tree -r "$C1" | cut -c1-12,53-

say "tracked b.txt replaced by a folder holding x"
rm "$R/b.txt"; mkdir "$R/b.txt"; printf 'x\n' > "$R/b.txt/x"
wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all | show0; echo "-- others:"; wgit ls-files -z --others --exclude-standard | show0
echo "-- b.txt (now a folder) to command 8:"; printf 'b.txt\0' | wgit update-index -z --add --remove --replace --stdin; echo "exit $?"
echo "-- b.txt/x to command 8 (--replace should drop the file entry b.txt):"; printf 'b.txt/x\0' | wgit update-index -z --add --remove --replace --stdin; echo "exit $?"; xgit --git-dir="$S" ls-files | grep b.txt
echo "-- again from a fresh index, command 7 on b.txt first:"; rm "$IDX"; xgit --git-dir="$S" read-tree "$C1"; printf 'b.txt\0' | wgit update-index -z --force-remove --stdin; echo "exit $?"; xgit --git-dir="$S" ls-files | grep -c '^b.txt$'

say "src moved aside and replaced by a link to a folder outside (planted file a.txt there)"
mkdir "$W/outside"; printf 'SECRET OUTSIDE\n' > "$W/outside/a.txt"; printf 'other\n' > "$W/outside/other.txt"
mv "$R/src" "$R/src.aside"; ln -s "$W/outside" "$R/src"
echo "-- diff-files:"; wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all | show0; echo "-- others:"; wgit ls-files -z --others --exclude-standard | show0
echo "-- src/a.txt to update-index --add --remove:"; printf 'src/a.txt\0' | timeout 5 env true; printf 'src/a.txt\0' | wgit update-index -z --add --remove --stdin; echo "exit $?"
echo "src/a.txt in the index: $(xgit --git-dir="$S" ls-files -s src/a.txt | cut -c1-7)  content: $(xgit --git-dir="$S" cat-file blob :src/a.txt 2>&1 | head -1)"
echo "-- src/other.txt (never tracked) to update-index --add:"; printf 'src/other.txt\0' | wgit update-index -z --add --remove --replace --stdin; echo "exit $?"; xgit --git-dir="$S" ls-files -s | cut -c1-7,50- | grep src
echo "-- the same with src a link to /etc (passwd):"; rm "$R/src"; ln -s /etc "$R/src"; printf 'src/passwd\0' | wgit update-index -z --add --stdin; echo "exit $?"; xgit --git-dir="$S" ls-files | grep -c passwd

say "removal of a tracked path whose parent is now a link: command 8 (--remove) against command 7 (--force-remove)"
setup v06b; C0="$(snap 0)"; mkdir "$W/outside"; printf 'OUT\n' > "$W/outside/a.txt"; mv "$R/src" "$R/src.aside"; ln -s "$W/outside" "$R/src"
printf 'extra\n' > "$R/extra.txt"
echo "-- command 8 with extra.txt then src/a.txt (does one refused path fail the whole batch?):"
printf 'extra.txt\0src/a.txt\0' | wgit update-index -z --add --remove --replace --stdin; echo "exit $?"; echo "index now: $(xgit --git-dir="$S" ls-files | tr '\n' ' ')"
echo "-- command 7 with src/a.txt:"; printf 'src/a.txt\0' | wgit update-index -z --force-remove --stdin; echo "exit $?"; echo "index now: $(xgit --git-dir="$S" ls-files | tr '\n' ' ')"
echo "-- then command 8 with extra.txt and the link src itself:"; printf 'extra.txt\0src\0' | wgit update-index -z --add --remove --replace --stdin; echo "exit $?"; xgit --git-dir="$S" ls-files -s | cut -c1-7,50- | tr '\n' ' '; echo
say "removal of a tracked path whose parent is now a regular file, by command 8"
setup v06c; C0="$(snap 0)"; rm -rf "$R/src"; printf 'file\n' > "$R/src"
wgit diff-files -z --raw --no-abbrev --no-renames --ignore-submodules=all | show0 | grep -v '^:' | tr '\n' ' '; echo "| others: $(wgit ls-files --others --exclude-standard | tr '\n' ' ')"
printf 'src/a.txt\0src\0' | wgit update-index -z --add --remove --replace --stdin; echo "exit $?"; echo "index now: $(xgit --git-dir="$S" ls-files | tr '\n' ' ')"
say "a path that vanished, and one never there, by command 8"
printf 'gone.txt\0b.txt\0' | wgit update-index -z --add --remove --replace --stdin; echo "exit $?"
say "an unreadable file (mode 000), by command 8"
printf 's\n' > "$R/secret.txt"; chmod 000 "$R/secret.txt"; printf 'b.txt\0secret.txt\0' | wgit update-index -z --add --remove --replace --stdin; echo "exit $?"; chmod 600 "$R/secret.txt"
echo "-- ls-files --others with an unreadable folder:"; mkdir "$R/locked"; printf 'x\n' > "$R/locked/x"; chmod 000 "$R/locked"; wgit ls-files -z --others --exclude-standard | show0 | tr '\n' ' '; echo "exit ${PIPESTATUS[0]}"; chmod 700 "$R/locked"
