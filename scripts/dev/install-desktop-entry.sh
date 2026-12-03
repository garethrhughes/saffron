#!/usr/bin/env bash
# Gives a development build of the Linux head a desktop entry and icons, so a desktop that finds a window's
# icon through its desktop entry (KDE Plasma and GNOME on Wayland do) shows Saffron's icon for a build run
# from bin/. A packaged install carries its own entry and does not need this.
#
#   scripts/dev/install-desktop-entry.sh [Release|Debug]
#
# The entry is the dev channel's (ADR 0044): "Saffron Dev", application id dev.saffron.app.dev, so it sits beside an
# installed Saffron (dev.saffron.app) and never replaces its entry. The build must be a dev-channel one: Debug is,
# and a Release build is when it was built with -p:SaffronChannel=saffron-dev. Release is the default: it is the
# build with no fixtures in it, so the entry can only ever start the real app.
#
# Writes, under ${XDG_DATA_HOME:-$HOME/.local/share} and nowhere else:
#   applications/dev.saffron.app.dev.desktop              pointing at the built head in this checkout
#   icons/hicolor/<N>x<N>/apps/dev.saffron.app.dev.png    the sizes in assets/icons/hicolor
#   icons/hicolor/scalable/apps/dev.saffron.app.dev.svg
# It is idempotent: a file that is already right is left alone, and each file is reported as written or
# unchanged. It refuses to replace a desktop entry it did not write. Remove everything again with
# scripts/dev/uninstall-desktop-entry.sh.
set -u

fail() { echo "install-desktop-entry: $*" >&2; exit 1; }

# The icons in assets/ are named after the release's application id; the dev entry installs them under its own.
ICON_ID="dev.saffron.app"
APPLICATION_ID="dev.saffron.app.dev"
LEGACY_ENTRY_ID="dev.saffron.app"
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
# The application id is compiled into the head (its MauiApplicationId metadata): only a dev-channel build carries this one.
grep -q -a -F "$APPLICATION_ID" "$HEAD" \
  || fail "$HEAD is not a dev-channel build: it would share an installed Saffron's data. Build it with -p:SaffronChannel=saffron-dev"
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
Name=Saffron Dev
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
  relative="${icon#"$ICONS"/}"
  destination="$DATA/icons/hicolor/$(dirname "$relative")/$APPLICATION_ID.${icon##*.}"
  if [ -f "$destination" ] && cmp -s "$icon" "$destination"; then
    echo "unchanged $destination"
  else
    mkdir -p "$(dirname "$destination")" || fail "cannot create $(dirname "$destination")"
    cp "$icon" "$destination" || fail "cannot write $destination"
    echo "wrote     $destination"
  fi
done < <(find "$ICONS" -type f -name "$ICON_ID.*" | sort)

echo "The entry starts: \"$DOTNET\" \"$HEAD\""
LEGACY="$DATA/applications/$LEGACY_ENTRY_ID.desktop"
if [ -f "$LEGACY" ] && grep -q -x "$MARKER" "$LEGACY"; then
  echo "note: $LEGACY is an older dev entry under the release's id; it would hide an installed Saffron's entry."
  echo "      scripts/dev/uninstall-desktop-entry.sh removes it."
fi
