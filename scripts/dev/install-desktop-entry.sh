#!/usr/bin/env bash
# Gives a development build of the Linux head a desktop entry and icons, so a desktop that finds a window's
# icon through its desktop entry (KDE Plasma and GNOME on Wayland do) shows Saffron's icon for a build run
# from bin/. A packaged install carries its own entry and does not need this.
#
#   scripts/dev/install-desktop-entry.sh [Release|Debug]
#
# Release is the default: it is the build with no fixtures in it, so the entry can only ever start the real
# app. Debug is there for working on the head itself.
#
# Writes, under ${XDG_DATA_HOME:-$HOME/.local/share} and nowhere else:
#   applications/dev.saffron.app.desktop                  pointing at the built head in this checkout
#   icons/hicolor/<N>x<N>/apps/dev.saffron.app.png        the sizes in assets/icons/hicolor
#   icons/hicolor/scalable/apps/dev.saffron.app.svg
# It is idempotent: a file that is already right is left alone, and each file is reported as written or
# unchanged. It refuses to replace a desktop entry it did not write. Remove everything again with
# scripts/dev/uninstall-desktop-entry.sh.
set -u

fail() { echo "install-desktop-entry: $*" >&2; exit 1; }

APPLICATION_ID="dev.saffron.app"
MARKER="X-Saffron-Dev-Build=true"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
CONFIGURATION="${1:-Release}"
case "$CONFIGURATION" in Debug|Release) ;; *) fail "usage: install-desktop-entry.sh [Debug|Release]" ;; esac

if [ -n "${XDG_DATA_HOME:-}" ]; then
  DATA="$XDG_DATA_HOME"
elif [ -n "${HOME:-}" ]; then
  DATA="$HOME/.local/share"
else
  fail "neither XDG_DATA_HOME nor HOME is set"
fi
case "$DATA" in /?*) ;; *) fail "the data folder '$DATA' is not an absolute path" ;; esac
DATA="${DATA%/}"

HEAD="$REPO/src/Saffron.App.Linux/bin/$CONFIGURATION/net11.0/Saffron.dll"
[ -f "$HEAD" ] || fail "$HEAD is not built (dotnet build Saffron.slnx)"
ICONS="$REPO/assets/icons/hicolor"
[ -d "$ICONS" ] || fail "$ICONS is missing"

# The build's own launcher needs DOTNET_ROOT when .NET is not installed system-wide, and a desktop launcher
# has no such variable, so the entry starts the app through the dotnet host by its full path.
DOTNET="${DOTNET_ROOT:-${HOME:-}/.dotnet}/dotnet"
if [ ! -x "$DOTNET" ]; then DOTNET="$(command -v dotnet)" || fail "dotnet was not found"; fi
DOTNET="$(readlink -f "$DOTNET")"

# The Desktop Entry Specification wants quoting and escaping in Exec. Paths that would need escaping inside
# the quotes are refused instead of escaped.
for path in "$DOTNET" "$HEAD"; do
  case "$path" in *[\"\`\$\\%]*|*$'\n'*) fail "'$path' has a character that cannot be written safely in a desktop entry" ;; esac
done

ENTRY="$DATA/applications/$APPLICATION_ID.desktop"
if [ -e "$ENTRY" ] && ! grep -q -x "$MARKER" "$ENTRY"; then
  fail "$ENTRY exists and was not written by this script; it is left alone"
fi

CONTENT="[Desktop Entry]
Type=Application
Name=Saffron
GenericName=Coding agents and workflows
Comment=Development build ($CONFIGURATION) from $REPO
Exec=\"$DOTNET\" \"$HEAD\"
Icon=$APPLICATION_ID
Terminal=false
Categories=Development;
StartupWMClass=$APPLICATION_ID
StartupNotify=true
$MARKER"

if [ -f "$ENTRY" ] && printf '%s\n' "$CONTENT" | cmp -s - "$ENTRY"; then
  echo "unchanged $ENTRY"
else
  mkdir -p "$DATA/applications" || fail "cannot create $DATA/applications"
  printf '%s\n' "$CONTENT" > "$ENTRY" || fail "cannot write $ENTRY"
  echo "wrote     $ENTRY"
fi

while IFS= read -r icon; do
  destination="$DATA/icons/hicolor/${icon#"$ICONS"/}"
  if [ -f "$destination" ] && cmp -s "$icon" "$destination"; then
    echo "unchanged $destination"
  else
    mkdir -p "$(dirname "$destination")" || fail "cannot create $(dirname "$destination")"
    cp "$icon" "$destination" || fail "cannot write $destination"
    echo "wrote     $destination"
  fi
done < <(find "$ICONS" -type f -name "$APPLICATION_ID.*" | sort)

echo "The entry starts: \"$DOTNET\" \"$HEAD\""
