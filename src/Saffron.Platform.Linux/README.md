# Saffron.Platform.Linux

Linux-only code for the GTK4 head: the correction layer for gaps in the experimental GTK4 backend
(`Microsoft.Maui.Platforms.Linux.Gtk4` 0.1.0-preview.16), the app's own window frame, and key input.
Measured in spikes S1 and S6 (`spikes/s1-s2-gtk4/RESULT.md`); the gap numbers are that file's.

Each correction is one small file named after the gap, registered by one line in `Gtk4Backend.cs`.
When upstream closes a gap, delete the file and its line. Nothing here references `Saffron.UI`: the head
(`Saffron.App.Linux`) joins the two.

| Gap in the backend | Where it is corrected | Delete when |
|---|---|---|
| 1. `Border` ignores `WidthRequest` / `HeightRequest` | `Corrections/BorderIgnoresSizeRequest.cs` (`GetDesiredSize`) | `BorderHandler` measures the explicit size |
| S6. Content of a stroked `Border` sits one stroke too far right and down | same file (`PlatformArrange`) | the handler stops insetting twice |
| 2. `Border` stroke is whole pixels; dashes ignored | `Corrections/BorderStrokeIsWholePixels.cs` | fractional strokes are kept |
| 4. `Label.LineBreakMode` is not mapped (no truncation) | `Corrections/LabelIgnoresLineBreakMode.cs` | the mapper exists upstream |
| 7. Span markup: alias as family, points for pixels, bold only | `Corrections/SpanMarkupUsesAliasAndPoints.cs` | `BuildPangoMarkup` is right |
| 11. A 200 ms transition on every widget | `Corrections/Gtk4Stylesheet.cs` (`* { transition: none }`) | the backend stops adding it |
| 18, 19. No key events; `Completed` never fires | `Input/Gtk4KeyboardService.cs` | stays: it is the Linux `IKeyboardService` |
| 20. No hook before the window is shown | `Windowing/Gtk4WindowFrame.cs` (a `WindowHandler` mapper addition) | a pre-show event exists |
| 21. A press outside a widget's box reaches its controller | `Windowing/Gtk4WindowDragRegion.cs` (bounds check) | fixed upstream |
| S6. Stock `Button` cannot hold content; no accessible name for icon-only buttons | `Corrections/ContentButtonHandler.cs` | stays: MAUI's `Button` has no content |
| MAUI has no selectable label | `Corrections/LabelHasNoTextSelection.cs` | MAUI gains one |

Three corrections live in `Saffron.UI` because XAML uses them, each behind a switch the head sets:

| Gap | Where |
|---|---|
| 5. `LineHeight` multiplies the font's own line height; 3. whole-pixel label heights; 8. the 700 alias resolves to Regular | `Design/TextStyles.cs`, `TextRendering.Gtk4Pango` |
| 9. `Path` is not scaled and arcs are drawn as chords | `Controls/SvgPathData.cs`, `Controls/Icon.cs` |

Not corrected: 3 (arranged sizes truncated to whole pixels, and text runs rounded up to them: both inside the 1 px tolerance,
ADR 0015), 6 (a tracked wrapping label wraps at its own width: single-line styles are `NoWrap`),
10 (`BoxView` fractional height), 12 (the idle frame tick), 13 to 17 (`CollectionView` and scroll extent:
slice 1 uses a Saffron virtual panel, ADR 0003).

Owed by slice 1 (spike S6, not built here because nothing uses them yet): `Entry` `activate` to
`Completed` and its icon slot's minimum size; `Editor` `SetAcceptsTab(false)`, `valign` fill, the composed
placeholder and the auto-size that re-measures over the next frames; text-only stock `Button` classes.

## Window frame

`Gtk4WindowFrame` sets a hidden title-bar widget (GTK then decorates the window itself, so the desktop
draws no title bar), marks the window `sf-window` and clips its content. The stylesheet makes the window's
own background transparent and gives it `Metrics.Window.CornerRadius`; maximised, tiled, fullscreen and
uncomposited windows are square. `scripts/fidelity/window-frame/check.sh` checks the corners in a nested
KWin.

## App icon and desktop entry

The icon files are generated from the designer's SVG by `scripts/assets/generate-linux-icons.py` into
`assets/icons/hicolor/` (PNG sizes 16 to 512 and the SVG, all named after the application id,
`dev.saffron.app`) and are copied beside the built head as `hicolor/`. Nothing in this project sets the icon:
the backend does, and this is what it was measured to do (GTK 4.22, backend 0.1.0-preview.16):

| Surface | Gets the icon by |
|---|---|
| A Wayland window, where the compositor has `xdg_toplevel_icon_v1` (KWin 6.6 does) | The backend finds the SVG under `hicolor/scalable/apps` beside the app, adds that folder to GTK's icon search path and sets the window's icon name to the file name. GTK then sends the icon's pixels to the compositor for that window. No desktop entry is involved |
| A Wayland window on a compositor without that protocol (GNOME Shell) | Only through a desktop entry named `dev.saffron.app.desktop`, matched to the window's app id |
| Launchers, menus, pinned task-manager entries, on any desktop | The desktop entry's `Icon=dev.saffron.app`, looked up in the installed icon themes |
| An X11 window | The same icon name, which GTK turns into the `_NET_WM_ICON` property |

The window's Wayland app id and X11 `WM_CLASS` are `dev.saffron.app` because the backend creates its
`Gtk.Application` with the project's `ApplicationId`. `Program.Main` also sets GLib's program name to it, so
the id does not depend on whether the head is started through its own launcher or through `dotnet`.

The backend can also write `~/.local/share/applications/<application id>.desktop` itself on every launch,
pointing at whichever build ran last. `Program` turns that off (`CreateDesktopEntry`): the app never writes
into the user's desktop configuration. A package carries its own entry (slice 9); a build run from `bin/`
gets one from `scripts/dev/install-desktop-entry.sh`, and loses it with `scripts/dev/uninstall-desktop-entry.sh`.
