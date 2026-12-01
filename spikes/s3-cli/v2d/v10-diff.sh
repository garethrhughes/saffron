#!/usr/bin/env bash
# V2d-10: the diff's shapes, and no driver runs. Commands 14, 15 and 16 of section 3.3.
. "$(dirname "$(readlink -f "$0")")/common.sh"
setup v10; SHOME="$W/home"
for m in ext evilcmd textconv; do printf '#!/bin/sh\ntouch "%s/marker-%s"\necho DRIVER-OUTPUT\n' "$W" "$m" > "$W/$m.sh"; chmod +x "$W/$m.sh"; done
printf '[diff]\n\texternal = %s\n[diff "evil"]\n\tcommand = %s\n\ttextconv = %s\n\tbinary = false\n' "$W/ext.sh" "$W/evilcmd.sh" "$W/textconv.sh" > "$W/home/.gitconfig"
printf '*.txt diff=evil\n* diff=evil\n' > "$R/.gitattributes"
# before
printf 'one\ntwo\nthree\n' > "$R/edit.txt"; printf 'a\0b\n' > "$R/nul.dat"; printf '#!/bin/sh\n' > "$R/run.sh"; ln -s b.txt "$R/link"
printf 'gone\nfile\n' > "$R/del.txt"; printf 'end' > "$R/nonl.txt"; printf 'a\r\nb\r\n' > "$R/crlf.txt"
printf 's\n' > "$R/with space.txt"; printf 'q\n' > "$R/with\"quote.txt"; printf 'n\n' > "$R/with"$'\n'"newline.txt"; printf 'f\n' > "$R/with"$'\xff'"byte.txt"; printf 't\n' > "$R/tab"$'\t'"name.txt"; printf 'u\n' > "$R/ünï.txt"; printf 'd\n' > "$R/-dash.txt"
python3 -c "import sys; open(sys.argv[1],'w').write(''.join('line %d\n' % i for i in range(250000)))" "$R/big.txt"   # about 2.9 MiB
python3 -c "import sys; open(sys.argv[1],'w').write(''.join('line %d\n' % i for i in range(60000)))" "$R/under.txt"  # about 0.6 MiB
printf 'will be a link\n' > "$R/typechange"; printf 'x\n' > "$R/modeandtext.sh"
C0="$(snap 0)"; echo "snap 0 exit $?"
# after
printf 'one\n2\nthree\nfour\n' > "$R/edit.txt"; printf 'a\0c\n' > "$R/nul.dat"; chmod +x "$R/run.sh"; ln -sfn src/a.txt "$R/link"
rm "$R/del.txt"; : > "$R/empty.txt"; printf 'end\nmore' > "$R/nonl.txt"; printf 'a\nb\n' > "$R/crlf.txt"
for f in "with space.txt" "with\"quote.txt" "with"$'\n'"newline.txt" "with"$'\xff'"byte.txt" "tab"$'\t'"name.txt" "ünï.txt" "-dash.txt"; do printf 'changed\n' >> "$R/$f"; done
printf 'tail\n' >> "$R/big.txt"; printf 'tail\n' >> "$R/under.txt"; rm "$R/typechange"; ln -s b.txt "$R/typechange"; printf 'y\n' > "$R/modeandtext.sh"; chmod +x "$R/modeandtext.sh"
printf 'new\nfile\n' > "$R/added.txt"; printf '\xff\xfe\x00\x01binary new' > "$R/newbin.dat"
C1="$(snap 1 "$C0")"; echo "snap 1 exit $?"
DPAIRS=("${PAIRS[@]}" core.bigFileThreshold=1m)
say "command 14 (raw, -z), as cat -v"; sgit --literal-pathspecs --git-dir="$S" diff-tree -r -z --raw --no-abbrev --no-renames --no-ext-diff --no-textconv "$C0" "$C1" | show0 | sed -E 's/[0-9a-f]{40}/<id>/g' | cat -v; echo "exit ${PIPESTATUS[0]}"
patch() { ( PAIRS=("${DPAIRS[@]}"); sgit --literal-pathspecs --git-dir="$S" diff-tree -r -p -U3 --no-renames --no-ext-diff --no-textconv --no-color --full-index --diff-algorithm=myers "$C0" "$C1" -- "$1" ); }
for f in edit.txt nul.dat run.sh link del.txt empty.txt nonl.txt crlf.txt "with space.txt" "with\"quote.txt" "with"$'\n'"newline.txt" "with"$'\xff'"byte.txt" "tab"$'\t'"name.txt" "ünï.txt" "-dash.txt" typechange modeandtext.sh added.txt newbin.dat; do
  say "command 16: $(printf '%s' "$f" | cat -v)"; patch "$f" | sed -E 's/[0-9a-f]{40}/<id>/g' | cat -v | head -24; echo "exit ${PIPESTATUS[0]}"; done
say "command 16: big.txt (2.9 MiB) with core.bigFileThreshold=1m"; patch big.txt | sed -E 's/[0-9a-f]{40}/<id>/g' | head -8; echo "bytes of output: $(patch big.txt | wc -c)"
say "command 16: big.txt WITHOUT the threshold pair (control: a real patch)"; sgit --literal-pathspecs --git-dir="$S" diff-tree -r -p -U3 --no-renames --no-ext-diff --no-textconv --no-color --full-index --diff-algorithm=myers "$C0" "$C1" -- big.txt | sed -E 's/[0-9a-f]{40}/<id>/g' | head -12
say "command 16: under.txt (0.6 MiB) with the threshold"; patch under.txt | sed -n '5,12p'
say "command 15 sizes"; for f in edit.txt big.txt empty.txt; do echo "$f $(sgit --git-dir="$S" cat-file -s "$(sgit --git-dir="$S" rev-parse "$C1:$f")")"; done
say "markers after commands 14 to 16"; marker "$W/marker-ext"; marker "$W/marker-evilcmd"; marker "$W/marker-textconv"
say "is the tree's .gitattributes read by a diff in the bare store? check-attr with --git-dir only"; sgit --git-dir="$S" check-attr diff -- edit.txt 2>&1 | head -2
say "the three locks, one at a time"
dt() { sgit --literal-pathspecs --git-dir="$S" "$@" "$C0" "$C1" -- edit.txt 2>&1 | grep -c DRIVER-OUTPUT; rm -f "$W"/marker-*; }
echo "diff-tree -p, both flags dropped (plumbing default, no tree attributes):        driver output lines: $(dt diff-tree -r -p)"
echo "diff-tree -p --ext-diff --textconv (flags inverted), no tree attributes:        $(dt diff-tree -r -p --ext-diff --textconv)"
printf '*.txt diff=evil\n' >> "$S/info/attributes"
echo "diff-tree -p flags as designed, driver named in the STORE's info/attributes:    $(dt diff-tree -r -p --no-ext-diff --no-textconv)"
echo "diff-tree -p no flags, driver named in the store's info/attributes:             $(dt diff-tree -r -p)"
echo "diff-tree -p --ext-diff --textconv, driver in the store's info/attributes:      $(dt diff-tree -r -p --ext-diff --textconv)"
printf '%s\n' "$ATTR_LINE" > "$S/info/attributes"
say "positive control: the user's own git diff --ext-diff --textconv in the repository (markers expected)"
ugit -C "$R" add -A >/dev/null 2>&1; printf 'again\n' >> "$R/edit.txt"; ugit -C "$R" diff --ext-diff --textconv -- edit.txt 2>&1 | head -3; marker "$W/marker-ext"; marker "$W/marker-evilcmd"; marker "$W/marker-textconv"
rm -f "$W"/marker-*; ugit -C "$R" diff --no-ext-diff --textconv -- edit.txt 2>&1 | head -6 | tail -3; marker "$W/marker-textconv"

say "extra: a bare repository reads attributes from HEAD's tree (attr.tree, git 2.43 and later). The store's HEAD is unborn; what if it were not?"
rm -f "$W"/marker-*; printf '*.txt diff=evil\nedit.txt -diff\n' > "$R/.gitattributes"; C2="$(snap 2 "$C1")"; printf 'one\n' > "$R/edit.txt"; C3="$(snap 3 "$C2")"
echo "HEAD unborn, as designed: $(sgit --literal-pathspecs --git-dir="$S" diff-tree -r -p --no-ext-diff --no-textconv "$C2" "$C3" -- edit.txt | sed -n 3p | cut -c1-40)"
sgit --git-dir="$S" update-ref refs/heads/saffron "$C3"
echo "HEAD -> a snapshot:       $(sgit --literal-pathspecs --git-dir="$S" diff-tree -r -p --no-ext-diff --no-textconv "$C2" "$C3" -- edit.txt | sed -n 3p | cut -c1-40)"
echo "check-attr diff edit.txt: $(sgit --git-dir="$S" check-attr diff -- edit.txt)"
sgit --git-dir="$S" update-ref -d refs/heads/saffron
