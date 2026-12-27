#!/usr/bin/env python3
"""Helpers for check.sh. Each runs inside the private session check.sh starts; none touches the desktop.

  frame_tools.py backdrop <seconds>            a full-screen magenta window, so transparency above it shows
  frame_tools.py shot <out.png>                capture the nested KWin's whole workspace (org.kde.KWin.ScreenShot2)
  frame_tools.py rounded <png> <x> <y> <w> <h> the four corners of that box must be transparent
  frame_tools.py square <png> <x> <y> <w> <h>  the four corners of that box must be solid app colour
"""
import os
import socket
import sys

BACKDROP = "#ff00ff"
CORNER = 10  # pixels inspected along each side of a corner; at least the window's corner radius


def backdrop(seconds):
    import gi
    gi.require_version("Gtk", "4.0")
    gi.require_version("Gdk", "4.0")
    from gi.repository import Gdk, GLib, Gtk

    def activate(app):
        window = Gtk.ApplicationWindow(application=app, title="saffron-backdrop")
        css = Gtk.CssProvider()
        css.load_from_string("window.backdrop { background: %s; }" % BACKDROP)
        Gtk.StyleContext.add_provider_for_display(Gdk.Display.get_default(), css, 900)
        window.add_css_class("backdrop")
        window.set_decorated(False)
        window.fullscreen()
        window.present()
        GLib.timeout_add(seconds * 1000, app.quit)

    app = Gtk.Application(application_id="dev.saffron.fidelity.backdrop")
    app.connect("activate", activate)
    app.run([])


def shot(path):
    from gi.repository import Gio, GLib
    from PIL import Image

    bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)
    # Not a pipe: a user who has many open gets pipes of a page or two (fs.pipe-user-pages-soft), and KWin gives up on a picture whose reader is slow.
    reader, writer = socket.socketpair()
    fds = Gio.UnixFDList.new()
    index = fds.append(writer.fileno())
    writer.close()
    options = GLib.Variant("a{sv}", {"native-resolution": GLib.Variant("b", True)})
    reply, _ = bus.call_with_unix_fd_list_sync(
        "org.kde.KWin", "/org/kde/KWin/ScreenShot2", "org.kde.KWin.ScreenShot2", "CaptureWorkspace",
        GLib.Variant.new_tuple(options, GLib.Variant.new_handle(index)), None, Gio.DBusCallFlags.NONE, 10000, fds, None)
    # The list holds a copy of the write end: while it is there, a picture KWin gave up on is waited for without an end.
    del fds
    meta = reply.unpack()[0]
    size = meta["stride"] * meta["height"]
    data = b""
    while len(data) < size:
        chunk = reader.recv(min(size - len(data), 1 << 20))
        if not chunk:
            break
        data += chunk
    reader.close()
    if len(data) != size:
        sys.exit("screenshot: got %d of %d bytes" % (len(data), size))
    image = Image.frombuffer("RGBA", (meta["width"], meta["height"]), data, "raw", "BGRA", meta["stride"], 1)
    image.convert("RGB").save(path)


def corners(path, x0, y0, width, height):
    import numpy as np
    from PIL import Image

    pixels = np.array(Image.open(path).convert("RGB")).astype(int)
    x1, y1 = x0 + width - 1, y0 + height - 1
    for name, cx, cy, sx, sy in (("top-left", x0, y0, 1, 1), ("top-right", x1, y0, -1, 1),
                                 ("bottom-left", x0, y1, 1, -1), ("bottom-right", x1, y1, -1, -1)):
        # The app's colour just inside the corner: 12 px along the edge, 4 px in, clear of any control.
        app = pixels[cy + sy * 4, cx + sx * 12]
        ys = slice(min(cy, cy + sy * (CORNER - 1)), max(cy, cy + sy * (CORNER - 1)) + 1)
        xs = slice(min(cx, cx + sx * (CORNER - 1)), max(cx, cx + sx * (CORNER - 1)) + 1)
        yield name, app, pixels[cy, cx], pixels[ys, xs]


def rounded(path, x0, y0, width, height):
    """The backdrop is magenta: green 0. A corner pixel may only be the app's own colour, the backdrop (with or
    without the window's shadow) or an antialiased blend of the two, so its green can never exceed the app
    colour's green. A greener pixel has something else under it: a theme background showing through."""
    good = True
    for name, app, corner, box in corners(path, x0, y0, width, height):
        foreign = int((box[:, :, 1] > app[1] + 2).sum())
        backdrop_pixels = int(((box[:, :, 1] <= 2) & (box[:, :, 0] > 100)).sum())
        exact = int((box == app).all(axis=2).sum())
        ok = backdrop_pixels > 0 and foreign == 0
        good = good and ok
        print("  %-12s app colour %s, corner pixel %s; of %d pixels: %d app, %d backdrop, %d blends, %d foreign  %s" % (
            name, tuple(int(v) for v in app), tuple(int(v) for v in corner), CORNER * CORNER, exact, backdrop_pixels,
            CORNER * CORNER - exact - backdrop_pixels - foreign, foreign, "ok" if ok else "FAIL"))
    return good


def square(path, x0, y0, width, height):
    """Maximised or tiled: every pixel of each corner is exactly the app's colour there. No rounding, no seam."""
    good = True
    for name, app, corner, box in corners(path, x0, y0, width, height):
        colours = sorted({tuple(int(v) for v in pixel) for pixel in box.reshape(-1, 3)})
        ok = colours == [tuple(int(v) for v in app)]
        good = good and ok
        print("  %-12s corner pixel %s; colours in the corner: %s  %s" % (
            name, tuple(int(v) for v in corner), colours[:6], "ok" if ok else "FAIL"))
    return good


if __name__ == "__main__":
    command = sys.argv[1] if len(sys.argv) > 1 else ""
    if command == "backdrop":
        backdrop(int(sys.argv[2]))
    elif command == "shot":
        shot(sys.argv[2])
    elif command in ("rounded", "square"):
        check = rounded if command == "rounded" else square
        sys.exit(0 if check(sys.argv[2], *(int(value) for value in sys.argv[3:7])) else 1)
    else:
        sys.exit(__doc__)
