#!/usr/bin/env bash
# V2d-4: snapshots are byte-exact and no filter runs, whatever the tree's .gitattributes and the user's global
# config say. Positive control: the same with an empty info/attributes (and, separately, with only the filter
# pairs as the lock).
. "$(dirname "$(readlink -f "$0")")/common.sh"
plant() {
  SHOME="$W/home"
  printf '#!/bin/sh\ntouch "%s/marker-clean"\ncat\n' "$W" > "$W/clean.sh"; chmod +x "$W/clean.sh"
  printf '#!/bin/sh\ntouch "%s/marker-smudge"\ncat\n' "$W" > "$W/smudge.sh"; chmod +x "$W/smudge.sh"
  printf '#!/bin/sh\ntouch "%s/marker-process"\nexit 1\n' "$W" > "$W/process.sh"; chmod +x "$W/process.sh"
  cat > "$W/home/.gitconfig" <<CFG
[core]
	autocrlf = true
[filter "evil"]
	clean = $W/clean.sh
	smudge = $W/smudge.sh
	required = true
[filter "proc"]
	process = $W/process.sh
CFG
  printf '* text eol=crlf\n*.bin filter=evil\n*.prc filter=proc\n*.id ident\n*.u16 working-tree-encoding=UTF-16\n' > "$R/.gitattributes"
  printf 'a\r\nb\nc\r\n' > "$R/c.txt"; printf 'bin\n' > "$R/d.bin"; printf '$Id: x $\n' > "$R/e.id"; printf '\xff\xfe\xfd odd bytes \x00\xd8\n' > "$R/f.u16"
  printf 'p\n' > "$R/g.prc"; printf 'lf only\n' > "$R/h.txt"; }
compare() { local c=$1 f bad=0
  for f in .gitattributes c.txt d.bin e.id f.u16 g.prc h.txt src/a.txt; do
    if [ "$(sha256sum < "$R/$f")" = "$(sgit --git-dir="$S" cat-file blob "$c:$f" 2>/dev/null | sha256sum)" ]; then echo "  equal   $f"; else echo "  DIFFERS $f"; bad=1; fi; done; return $bad; }
run() { local c rc; c="$(snap 0 2>"$W/err")"; rc=$?; echo "snap exit $rc"; sed 's/^/  stderr: /' "$W/err" | cut -c1-200 | head -6; [ $rc = 0 ] && compare "$c"; marker "$W/marker-clean"; marker "$W/marker-process"; marker "$W/marker-smudge"; }

say "V2d-4 as designed: info/attributes and the pairs"; setup v04; plant; run
say "V2d-4 with the filter pairs too (both locks)"; setup v04b; plant
PAIRS+=(filter.evil.clean= filter.evil.smudge= filter.evil.process= filter.evil.required=false filter.proc.clean= filter.proc.smudge= filter.proc.process= filter.proc.required=false); run
say "V2d-4 positive control: empty info/attributes, no filter pairs (marker and differing bytes expected)"; setup v04c; plant; : > "$S/info/attributes"; PAIRS=("${PAIRS[@]:0:15}"); run
say "V2d-4 control 2: empty info/attributes, filter pairs only (second lock alone: no marker; bytes differ for text/ident)"; setup v04d; plant; : > "$S/info/attributes"
PAIRS+=(filter.evil.clean= filter.evil.smudge= filter.evil.process= filter.evil.required=false filter.proc.clean= filter.proc.smudge= filter.proc.process= filter.proc.required=false); run
say "V2d-4 control 3: info/attributes present but core.autocrlf pair dropped (first lock alone)"; setup v04e; plant; PAIRS=(core.hooksPath=/dev/null); run
say "V2d-4: a .gitattributes with a macro and binary/-diff lines, and a deeper .gitattributes"; setup v04f; plant
printf '[attr]mine text eol=crlf filter=evil\n*.txt mine\n' >> "$R/.gitattributes"; printf '*.bin filter=evil text\n' > "$R/src/.gitattributes"; printf 'x\r\ny\n' > "$R/src/z.bin"; run
echo "  src/z.bin: $([ "$(sha256sum < "$R/src/z.bin")" = "$(sgit --git-dir="$S" cat-file blob refs/saffron/threads/t1/0:src/z.bin | sha256sum)" ] && echo equal || echo DIFFERS)"
say "check-attr from the store for d.bin and c.txt (what git itself resolves)"
wgit check-attr text eol filter ident working-tree-encoding -- d.bin c.txt e.id f.u16 src/z.bin
