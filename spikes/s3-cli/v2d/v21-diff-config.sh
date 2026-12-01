#!/usr/bin/env bash
# V2d-21 (review round 1): does a global diff.noprefix, diff.context, diff.mnemonicPrefix, diff.renames,
# diff.algorithm, diff.interHunkContext, diff.srcPrefix/dstPrefix, diff.suppressBlankEmpty, or color.diff=always
# change what command 16 (diff-tree -p) prints? The patch parser reads that output. Then the same with the global
# configuration off, as store calls now run (V2d-18). Throwaway spike code.
. "$(dirname "$(readlink -f "$0")")/common.sh"; ulimit -c 0
patch() { sgit --literal-pathspecs --git-dir="$S" diff-tree -r -p -U3 --no-renames --no-ext-diff --no-textconv --no-color --full-index --diff-algorithm=myers "$A" "$B" -- src/a.txt | sha256sum | cut -c1-16; }
setup d1; A="$(snap 0)"; printf 'one\n\ntwo\nmine\nmore\n' > "$R/src/a.txt"; B="$(snap 1 "$A")"
base="$(patch)"; echo "no global config: $base"
for pair in "diff.noprefix=true" "diff.context=0" "diff.mnemonicPrefix=true" "diff.renames=copies" "diff.algorithm=histogram" \
    "diff.interHunkContext=10" "diff.srcPrefix=x/" "diff.dstPrefix=y/" "diff.suppressBlankEmpty=true" "color.diff=always" "color.ui=always" "core.quotePath=false" "diff.indentHeuristic=false"; do
  sec="${pair%%.*}"; rest="${pair#*.}"; printf '[%s]\n\t%s = %s\n' "$sec" "${rest%%=*}" "${rest#*=}" > "$W/home/.gitconfig"
  with="$(patch)"; off="$(EXTRA=(GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1); patch)"
  printf '%-34s as built before: %s %s   global off: %s %s\n' "$pair" "$with" "$([ "$with" = "$base" ] && echo same || echo DIFFERS)" "$off" "$([ "$off" = "$base" ] && echo same || echo DIFFERS)"
done
say "the header and one context line as printed under diff.noprefix and diff.suppressBlankEmpty (the same as without)"
for k in noprefix suppressBlankEmpty; do printf '[diff]\n\t%s = true\n' "$k" > "$W/home/.gitconfig"
  sgit --literal-pathspecs --git-dir="$S" diff-tree -r -p -U3 --no-renames --no-ext-diff --no-textconv --no-color --full-index --diff-algorithm=myers "$A" "$B" -- src/a.txt | sed -n '2,5p;9p' | cat -A | cut -c1-80; echo --; done
