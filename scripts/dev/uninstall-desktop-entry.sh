#!/usr/bin/env bash
# Removes what scripts/dev/install-desktop-entry.sh wrote, and nothing else.
#
#   scripts/dev/uninstall-desktop-entry.sh
#
# Under ${XDG_DATA_HOME:-$HOME/.local/share} it removes:
#   applications/dev.saffron.app.desktop             only if it carries this script's marker
#   icons/hicolor/**/apps/dev.saffron.app.{png,svg}  only where the file is byte-identical to the icon in
#                                                    assets/icons/hicolor (so another install's is kept)
# Folders are never removed. Each file is reported as removed, kept (and why) or absent. Idempotent.
set -u

fail() { echo "uninstall-desktop-entry: $*" >&2; exit 1; }

APPLICATION_ID="dev.saffron.app"
MARKER="X-Saffron-Dev-Build=true"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
[ $# -eq 0 ] || fail "usage: uninstall-desktop-entry.sh"

if [ -n "${XDG_DATA_HOME:-}" ]; then
  DATA="$XDG_DATA_HOME"
elif [ -n "${HOME:-}" ]; then
  DATA="$HOME/.local/share"
else
  fail "neither XDG_DATA_HOME nor HOME is set"
fi
case "$DATA" in /?*) ;; *) fail "the data folder '$DATA' is not an absolute path" ;; esac
DATA="${DATA%/}"
ICONS="$REPO/assets/icons/hicolor"
[ -d "$ICONS" ] || fail "$ICONS is missing"

# Every removal goes through here: one regular file, whose name is the application id, inside the data folder.
remove() {
  local file="$1"
  case "$file" in "$DATA"/applications/"$APPLICATION_ID".desktop|"$DATA"/icons/hicolor/*/apps/"$APPLICATION_ID".png|"$DATA"/icons/hicolor/*/apps/"$APPLICATION_ID".svg) ;; *) fail "refusing to remove '$file'" ;; esac
  [ -f "$file" ] && [ ! -L "$file" ] || fail "refusing to remove '$file': not a regular file"
  rm -f -- "$file" || fail "cannot remove $file"
  echo "removed $file"
}

ENTRY="$DATA/applications/$APPLICATION_ID.desktop"
if [ ! -e "$ENTRY" ]; then
  echo "absent  $ENTRY"
elif grep -q -x "$MARKER" "$ENTRY"; then
  remove "$ENTRY"
else
  echo "kept    $ENTRY (not written by install-desktop-entry.sh)"
fi

while IFS= read -r icon; do
  relative="${icon#"$ICONS"/}"
  installed="$DATA/icons/hicolor/$relative"
  if [ ! -e "$installed" ]; then
    echo "absent  $installed"
  elif cmp -s "$icon" "$installed"; then
    remove "$installed"
  else
    echo "kept    $installed (differs from this checkout's icon)"
  fi
done < <(find "$ICONS" -type f -name "$APPLICATION_ID.*" | sort)
