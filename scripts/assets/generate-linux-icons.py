#!/usr/bin/env python3
"""Generates the Linux icon-theme files for the app icon from the designer's SVG.

  scripts/assets/generate-linux-icons.py [--check]

Reads  docs/design/icon/saffron-icon-dark.svg  (the delta says to generate bundles from it)
Writes assets/icons/hicolor/<N>x<N>/apps/dev.saffron.app.png   for the hicolor sizes below
       assets/icons/hicolor/scalable/apps/dev.saffron.app.svg  (a byte copy of the designer's file)
       assets/icons/hicolor/index.theme                        (fallback where the system has no hicolor theme)
       assets/icons/SOURCE.txt                                 (source hash, tool versions)
       src/Saffron.App/Resources/AppIcon/appicon.svg           (a byte copy, for the Windows and Mac Catalyst head,
                                                                whose build tools need that file name)

The outputs are committed and never edited by hand: change the SVG, run this, commit. With --check nothing
is written and the exit code says whether the committed copy of the SVG still matches the designer's file
and every size is present (PNG bytes are not compared: they depend on the librsvg and cairo versions).
Needs python3 with gi and GdkPixbuf's SVG loader (Debian/Ubuntu: python3-gi, gir1.2-gdkpixbuf-2.0,
librsvg2-common). The loader is librsvg; no separate rasteriser is used.
"""
import hashlib
import pathlib
import subprocess
import sys

import gi

gi.require_version("GdkPixbuf", "2.0")
from gi.repository import GdkPixbuf  # noqa: E402

APPLICATION_ID = "dev.saffron.app"
SIZES = (16, 22, 24, 32, 48, 64, 128, 256, 512)
REPO = pathlib.Path(__file__).resolve().parents[2]
SOURCE = REPO / "docs" / "design" / "icon" / "saffron-icon-dark.svg"
THEME = REPO / "assets" / "icons" / "hicolor"
NOTE = REPO / "assets" / "icons" / "SOURCE.txt"
SCALABLE = THEME / "scalable" / "apps" / (APPLICATION_ID + ".svg")
INDEX = THEME / "index.theme"
MAUI_APP_ICON = REPO / "src" / "Saffron.App" / "Resources" / "AppIcon" / "appicon.svg"


def png_path(size):
    return THEME / ("%dx%d" % (size, size)) / "apps" / (APPLICATION_ID + ".png")


def render(size, path):
    pixbuf = GdkPixbuf.Pixbuf.new_from_file_at_scale(str(SOURCE), size, size, True)
    if (pixbuf.get_width(), pixbuf.get_height()) != (size, size):
        sys.exit("%s rendered at %dx%d, not %d" % (SOURCE.name, pixbuf.get_width(), pixbuf.get_height(), size))
    path.parent.mkdir(parents=True, exist_ok=True)
    pixbuf.savev(str(path), "png", [], [])


def index_theme():
    """A minimal hicolor index listing exactly the folders this script writes."""
    lines = ["[Icon Theme]", "Name=Hicolor", "Comment=Saffron's app icon; the system hicolor theme takes precedence",
             "Directories=" + ",".join(["%dx%d/apps" % (s, s) for s in SIZES] + ["scalable/apps"]), ""]
    for size in SIZES:
        lines += ["[%dx%d/apps]" % (size, size), "Size=%d" % size, "Context=Applications", "Type=Fixed", ""]
    lines += ["[scalable/apps]", "Size=512", "MinSize=16", "MaxSize=1024", "Context=Applications", "Type=Scalable", ""]
    return "\n".join(lines)


def loader_version():
    """The version of the package that owns GdkPixbuf's SVG loader (librsvg), where dpkg can say."""
    try:
        out = subprocess.run(["dpkg-query", "-W", "-f", "${Version}\\n", "librsvg2-common"],
                             capture_output=True, text=True, check=True).stdout.split()
        return out[0] if out else "unknown"
    except (OSError, subprocess.CalledProcessError):
        return "unknown"


def main(argv):
    check = argv[1:] == ["--check"]
    if argv[1:] and not check:
        sys.exit(__doc__)
    data = SOURCE.read_bytes()
    digest = hashlib.sha256(data).hexdigest()
    if check:
        missing = [str(p.relative_to(REPO)) for p in [png_path(s) for s in SIZES] + [SCALABLE, INDEX, NOTE] if not p.is_file()]
        stale = any(copy.is_file() and copy.read_bytes() != data for copy in (SCALABLE, MAUI_APP_ICON))
        missing += [str(MAUI_APP_ICON.relative_to(REPO))] if not MAUI_APP_ICON.is_file() else []
        noted = NOTE.is_file() and digest in NOTE.read_text()
        for name in missing:
            print("missing: " + name)
        if stale:
            print("stale: a copy of the icon is not the designer's file")
        if not noted:
            print("stale: SOURCE.txt does not name the designer file's hash; run the script")
        return 1 if missing or stale or not noted else 0

    if not any("svg" in f.get_name() for f in GdkPixbuf.Pixbuf.get_formats()):
        sys.exit("GdkPixbuf has no SVG loader here (install librsvg2-common)")
    for size in SIZES:
        render(size, png_path(size))
        print("wrote " + str(png_path(size).relative_to(REPO)))
    for copy in (SCALABLE, MAUI_APP_ICON):
        copy.parent.mkdir(parents=True, exist_ok=True)
        copy.write_bytes(data)
        print("wrote " + str(copy.relative_to(REPO)))
    INDEX.write_text(index_theme())
    print("wrote " + str(INDEX.relative_to(REPO)))
    NOTE.write_text(
        "Generated by scripts/assets/generate-linux-icons.py. Do not edit these files by hand.\n"
        "source: docs/design/icon/saffron-icon-dark.svg\n"
        "sha256: %s\n"
        "tool: GdkPixbuf %s with its SVG loader (librsvg2-common %s)\n"
        "sizes: %s\n" % (digest, GdkPixbuf.PIXBUF_VERSION, loader_version(), " ".join(str(s) for s in SIZES)))
    print("wrote " + str(NOTE.relative_to(REPO)))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
