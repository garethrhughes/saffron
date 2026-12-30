#!/bin/bash
# Stands before git on a sandboxed command's PATH. The table names each protected repository's git folder and its
# stand-in. Anything it does not recognise goes to git as it is, which then stops at the unreadable settings.
real=@GIT@; table=@TABLE@
unset CDPATH
if [ -n "$GIT_DIR" ]; then
  # One this script chose, handed on by a git that started this one: choose again, for the folder we are in now.
  if cut -f2 "$table" | grep -qxF -- "$GIT_DIR"; then handed=$GIT_DIR handed_top=$GIT_WORK_TREE; unset GIT_DIR GIT_WORK_TREE; else exec "$real" "$@"; fi
fi
dir=$PWD; args=("$@"); i=0
while [ $i -lt ${#args[@]} ]; do
  case "${args[$i]}" in
    -C) dir=$(cd "$dir" && cd "${args[$((i+1))]}" && pwd -P) || exec "$real" "$@"; i=$((i+2));;
    -c|--namespace|--config-env|--attr-source|--super-prefix) i=$((i+2));;
    --git-dir*|--work-tree*) exec "$real" "$@";;
    -*) i=$((i+1));;
    init|clone) exec "$real" "$@";;
    *) break;;
  esac
done
top=$dir
while [ ! -e "$top/.git" ]; do
  if [ "$top" = / ]; then
    [ -n "$handed" ] && export GIT_DIR=$handed GIT_WORK_TREE=$handed_top  # in no repository: keep what was handed on
    exec "$real" "$@"
  fi
  top=$(dirname "$top")
done
while IFS=$'\t' read -r tree standin; do
  if [ "$tree" = "$top" ]; then export GIT_DIR=$standin GIT_WORK_TREE=$top; break; fi
done < "$table"
exec "$real" "$@"
