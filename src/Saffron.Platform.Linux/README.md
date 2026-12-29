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
| 7. Span markup: alias as family, points for pixels, bold only, no strikethrough | `Corrections/SpanMarkupUsesAliasAndPoints.cs` | `BuildPangoMarkup` is right |
| 11. A 200 ms transition on every widget | `Corrections/Gtk4Stylesheet.cs` (`* { transition: none }`) | the backend stops adding it |
| A press is handled later than it was made when the window was held up, and MAUI doesn't say when that was (feature 0041) | `Input/PressClock.cs` (the event's own time, by the display's clock; `IPressTiming.PressAge`) | MAUI's pointer and key events carry their time |
| A view is bound before it is drawn, and MAUI doesn't say when the user can see it (feature 0041) | `Input/PaintedFrames.cs` (the window's frame clock, after the paint; `IPressTiming.AfterPaint`) | MAUI tells when a view was painted |
| 18, 19. No key events; `Completed` never fires | `Input/Gtk4KeyboardService.cs` | stays: it is the Linux `IKeyboardService` |
| A selectable label is a stop, lines up its wrapped lines at the left whatever its alignment, and is slow to measure (feature 0041) | `Corrections/LabelHasNoTextSelection.cs` (each line follows the alignment; in the class `no-stop`, a cell of a reply's table, it takes the focus only from a press and is measured with Pango's own layout; a column's lines are measured in one go) | MAUI has a selectable label |
| A part of a label can't be pressed, and GTK's own links come from markup and open by themselves (feature 0041) | `Corrections/LabelPartsCannotBePressed.cs` (finds the character under the pointer and tells the UI's `IPressableParts`; says where a part starts and ends, `TextPartBoxesRequest`) | MAUI's span gestures work on the backend |
| A label's selection ends with the label, is put on the primary selection by GTK itself, and is drawn in the colours of each letter (feature 0048) | `Corrections/SelectionEndsWithItsLabel.cs` (a subclass of GtkLabel that selects nothing itself: it draws the letters it is told of, says which letter is at a point and where one is drawn; `LabelHasNoTextSelection.cs` makes it for every selectable label of the UI) | MAUI has a selection that runs over labels |
| GTK's Tab goes on from what has the keyboard, and a press on a thread's text gives it to nothing (feature 0047, DQ-468) | `Input/TabBeginsAtTheFirstStop.cs` (GTK is told that the pressed text had the keyboard, and then finds the next stop itself) | GTK can be told where Tab goes on from |
| What takes the focus and is higher than the view is scrolled to its far end (feature 0041) | `Corrections/FocusScrollsPastWhatIsTall.cs` (the thread only: shown from the side it was reached from; not scrolled at all as a dialog or a menu gives the keyboard back) | GTK's viewport does so |
| A layout's child stays where it was first added, so views used again are read out of order by a screen reader (feature 0041) | `Corrections/ReusedViewsAreReadOutOfOrder.cs` (the view's `SiblingOrder` command moves its widget before another's) | MAUI can move a layout's child |
| MAUI says neither whether the field with the keyboard hides what is typed nor whether something in it is selected (feature 0047, DQ-492) | `Input/WhatAFieldWouldCopy.cs` (GTK's own text widgets, asked as Ctrl+C is pressed; what is typed is never read) | MAUI says both |
| MAUI's pointer and pan gestures say neither whether Shift is held nor where a held pointer is in the window, for a view that moves under it (feature 0044: the terminal's lines and its splitter) | `Input/PointerDragsAreNotTold.cs` (GTK's drag gesture, which claims nothing; a press on a scroll bar is the bar's; the head attaches it to each view with a `PointerDrag`) | MAUI's drag says both |
| A press goes to the widget under it, and no gesture of MAUI's is told first and can take it (feature 0048: a selection over a thread's rows, its buttons and its links) | `Input/APressOnTextIsTheWidgets.cs` (GTK's drag gesture in the capture phase, which claims the press once it is a selection; the head attaches it to each view with a `TextDrag`) | MAUI has such a gesture |
| A press of the second button goes to the widget under it, so a label opens GTK's own small menu and MAUI's gesture can't take the press (feature 0048: the menu of a thread's text) | `Input/ASecondPressIsTheWidgets.cs` (GTK's click gesture in the capture phase, which claims the press when the view wants it; the head attaches it to each view with a `SecondPress`) | MAUI has a gesture that is told first |
| A layout, border or scroll view takes no keyboard focus and every button inside it is its own Tab stop (found by feature 0005, section 10.4) | `Input/ContainersAreNotKeyboardStops.cs` (the widget is focusable, nothing inside it is, a focus ring inside its edge, focus reported to the head; the head attaches it to each view the UI names with `KeyboardStop.Keys` and offers the stop in focus the arrow, paging, Home, End, Space, Enter and Escape keys through `Gtk4KeyboardService`; a border the UI marks with `KeyboardStop.IsRead` takes the focus before its buttons, which stay stops, and is offered keys only while it has the focus itself; a scroller in the class `no-stop`, round a reply's wide table, is passed by until it is pressed or holds links (`IHoldsStops`), and its bar is always there, in room of its own, and leaves the wheel to the scroller) | MAUI has a focusable container and a key API the backend maps |
| GTK (not the backend) moves the keyboard with an arrow or Ctrl+Tab to whatever it finds, also behind a dialog drawn in the window (feature 0048, infosec M-1) | `Input/KeyboardIsKeptOut.cs` (`can-focus` off for what is behind, and what has the keyboard there loses it) | MAUI can keep the keyboard out of a part of the window |
| MAUI doesn't say whether the keyboard's ring is drawn, and GTK draws none where the app moved the keyboard itself after a press, and takes it away 3 s after the last key (feature 0048) | `Input/KeyboardRing.cs` | MAUI has a "focus visible" |
| GTK 4.22 (not the backend) keeps a button that is taken away as the one with the keyboard in the containers above it, and Tab passes by what is beside it for good (found by feature 0047's drive) | `Corrections/FocusStaysWithWhatIsGone.cs` (as the focus goes elsewhere, clears it in the containers that were above it; it also tells the UI of each move, `KeyboardFocus.Moved`) | GTK clears it as a widget is unparented |
| A colour given to a scroll view is painted over what it scrolls: the backend gives a widget's colour to all of its nodes, and a `GtkScrolledWindow` has unnamed `undershoot` nodes, 40 px at the top and the bottom, over the content wherever there is more (found by feature 0047's review: lines to be read before Allow were never drawn). Its scroll extent also leaves out the content's bottom padding | None here: the colour goes on what the scroller stands in, and room at the end is a part of the content. `ScrollViewColourTests` holds the source; `check-geometry.sh` fails a frame that wrote `coloured-scrollers`; `scripts/fidelity/reading.py` looks for each line in the pixels | The backend colours a scroll view's own node only |
| A faint line, 1 px high, can stay where a focus ring was until that place is painted again (seen in feature 0047's captures, headless; the cause was not looked for) | None | It is found, or GTK repaints the ring's whole area |
| A button never sets MAUI's `IsFocused`, so a view about to take a button away can't tell that the keyboard is on it (found by feature 0040's drive) | `KeyboardFocus.IsInPlatform` in the UI, set by the head's `Gtk4Shell`: it asks the window which widget has the focus | the backend maps a button's focus |
| `Focused` and `Unfocused` are raised for no view, so a field can't tell that the keyboard left it (found by issue #86's drive) | `Corrections/TextFieldSaysNoFocusLost.cs` (a focus controller on each `Entry` and `Editor`; the head hands it to the UI's `KeyboardFocus.Left`, which only the Connections fields ask for so far) | the backend raises `Unfocused` |
| 18. `Editor` raises no key events (Enter cannot be told from Shift+Enter) | `Corrections/EditorRaisesNoKeyEvents.cs` (a key controller on the text view; the head decides) | MAUI has a key API the backend maps |
| 18. `Editor` ignores its arranged height (`valign` start) | `Corrections/EditorIgnoresArrangedHeight.cs` | the handler stops aligning the widget |
| 19, 24. `Entry.Completed` never fires | `Corrections/EntryCompletedNeverFires.cs` (`activate`) | the handler connects `activate` |
| 24. An `Entry`'s empty icon slot adds 6 px of height | `Corrections/EntryIconSlotAddsHeight.cs` (a rule `Gtk4Stylesheet` writes per field class) | a field is its design height without it |
| 25. Tab types a tab in an `Editor` and traps focus | `Corrections/EditorTrapsTab.cs` | the backend sets `accepts-tab`, or an editor needs tabs |
| 25, 27. A `ScrollView` does not size to an `Editor`; a paste is measured late; the view stays scrolled after growing | `Corrections/EditorDoesNotGrowWithItsText.cs` (the head applies the height; the editor has `AutoSize="TextChanges"` and is the scroll view's own content, issue #83; a page that holds an editor among other things is left where it is, feature 0047; `check-slice2b.sh`, `box` and `box-new`, and `check-commit-panel.sh`, `full`) | a `ScrollView` around an `Editor` grows with it |
| DQ-88. An `Editor` has no line-number gutter | `Corrections/EditorHasNoLineGutter.cs` (a drawing area in the text view's left gutter draws the visible lines' numbers in the view's own font and the changed lines' bar; a paragraph-background tag tints a refused line; the head turns the UI's `EditorGutter` properties into a `Gtk4EditorGutter`) | MAUI has a gutter, or a text view the head can draw beside |
| A `Border` with a gradient paints nothing, and a `BoxView` with one its own grey `#d9d9d9` (issue #21) | `Corrections/ABorderPaintsNoGradient.cs` (the CSS of a linear gradient, for a `Border`; draw a fade with one, never with a `BoxView`) | the backend paints a border's gradient |
| A `ScrollView` whose bar is `Never` doesn't scroll at all: the backend gives GTK `NEVER`, where the content decides the size (the owner's run, 2026-12-29: of 35 files 8 could be reached) | `Corrections/AHiddenBarStopsTheScrolling.cs` (`EXTERNAL`, which scrolls with no bar, for a way the view scrolls; the other way keeps `NEVER`) | the backend maps `Never` to `EXTERNAL` |
| A wheel over a view that is drawn over a list doesn't reach the list: GTK gives it to the widget under the pointer and to those it is in (feature 0050, the header that stays at the top of the diff) | `Corrections/WhatLiesOverAListStopsTheWheel.cs` (the view names the list with `WheelOver.List`; its adjustments are moved as a scrolled window's) | MAUI has a wheel gesture |
| An `Editor` whose text view has no scrolled window around it (the Markdown view's fixed box) ignores the wheel and the touchpad; the keyboard and the caret still scroll it (the owner's test, 2026-12-07) | `Corrections/EditorWithoutScrollerIgnoresTheWheel.cs` (a scroll controller moves the text view's own adjustment as `gtkscrolledwindow.c` does, to whole pixels; skipped inside a scrolled window) | the backend wraps an editor's text view in a scrolled window |
| 31. GTK 4.22 (not the backend) repaints too little under a widget offset whose x is whole and whose y is not: `gsk_transform_node_diff` takes its whole-pixel shortcut when only x is whole (`floorf (dy) != dy`; GTK's main has `==`) and truncates y, so a selection in the Markdown view left stale bands (the owner's test, 2026-12-07) | `TextFieldRepaintsTooLittle`: an `Entry` or `Editor`, and every container it is in, is drawn on whole pixels (less than a pixel above MAUI's place; the rounding doesn't add up). The shell's terminal (`Terminal/`) sits on whole pixels too (feature 0045). Under a fractional height the letters and dots typed were cut off and the focus ring was left behind (feature 0040; `check-connections.sh` compares the field with a full redraw). The Agents view also keeps its containers whole itself (`Metrics.Agents.HeaderHeight`, `FieldLabelHeight`), and the wheel scrolls to whole pixels. The question about a project's file (feature 0040) stands in `WholePixelColumn`s and has a ground of its own: without the first, lines of old text stayed at the window's edge, without the second the top row of some letters went missing after a scroll. Anything else under a fractional y, a selected label or a button's ring, can still leave a 1 px line after a redraw | GTK ships the fix (after 4.22.4) |
| An `Editor` whose text is set from code over other text never ends, at full CPU: GTK says "changed" with the text gone and again with the new one, and the backend sets the editor to each (issue #84) | `Corrections/EditorReportsAPassingEmptyText.cs` (the first of the two is kept from every listener; text put before what is there leaves the caret in it) | the backend's `MapText` doesn't listen to the buffer while it sets it |
| An `Editor` draws its text in one colour; the Markdown view colours the front matter (AgentsMarkdown: fences in text-secondary, keys in accent) | `Corrections/EditorHasNoSyntaxColour.cs` (two foreground tags reapplied once a frame after a change, to the runs `FrontMatterColouring` finds in the front matter's lines only, at most 200; the head turns the UI's `EditorFrontMatter` properties into a `Gtk4FrontMatterColours`) | MAUI's editor can colour runs of its text |
| A programmatic scroll is set before GTK has allocated the content at its new height, so the adjustment clamps it to the old end and nothing asks again: the transcript stopped one change short, with a waiting card under the fold (feature 0027) | `Corrections/ScrollIsClampedBeforeTheExtentArrives.cs` (scope: only a `VirtualList` that follows its end and sets `FinishesClampedScrolls`, the transcript and the terminal's lines (feature 0044); and, since feature 0050, a scroll view that goes only sideways, the workflow strip and the terminal's tabs; every other one returns early. After `RequestScrollTo`, a scroll that landed short is finished at the adjustment's next change of extent, once, unless the user moved up first; the decision is `ShortScroll`) | the backend applies a scroll after the content's allocation |
| 26. `Entry` and `Editor` have no accessible name | `Corrections/EntryAndEditorHaveNoAccessibleName.cs` | the backend names a control from its description |
| A masked `Entry` tells input methods that it holds plain text (found by feature 0040's review) | `Corrections/PasswordFieldSaysNoPurpose.cs` (the input purpose `password`, set again after the keyboard's) | the backend sets the purpose for `IsPassword` |
| A stock `Button` with a text is named by the text alone, so a description that says which connection a Remove is for is lost (found by feature 0040) | `Corrections/ButtonIsNamedByItsTextAlone.cs` (the label inside the button is given the description as its accessible name) | the backend names a button from its description |
| A stock `Button` tells of its click alone, not of when the press began: a pointer let go late, or GTK's 250 ms after a key (feature 0041) | `Corrections/ButtonPressBeginsUnseen.cs` (watches the press and the activate signal, for a button that asks) | MAUI tells how a press began, before the focus moves |
| 28 (found by feature 0002, AC-24). Every layout, content view and border is a widget of the generic role, which GTK 4 (ARIA) will not name | `Corrections/GenericContainersHaveNoAccessibleName.cs` (a content view or border in the accessible tree becomes a `group` when its handler connects, labelled from its description, the label reset when the description is cleared; `IsInAccessibleTree` is read when the handler connects) | the backend gives a container a role that can be named |
| S6. Stock `Button`, `Entry`, `Editor` have no stylesheet class for their variant | `Corrections/StockControlsHaveNoCssClass.cs`; the looks are in `Corrections/Gtk4Stylesheet.cs` | stays while stock controls are restyled by stylesheet |
| 20. No hook before the window is shown | `Windowing/Gtk4WindowFrame.cs` (a `WindowHandler` mapper addition) | a pre-show event exists |
| A logout of KDE Plasma on Wayland closes the window as the user's × does, and nothing in the close says which (feature 0045, AC-5) | `Windowing/PlasmaSession.cs` (asks `org.kde.ksmserver` `isShuttingDown`, at most 0.4 s, starting nothing; no answer: the user's) | GTK or Wayland tells why a window is closed |
| 21. A press outside a widget's box reaches its controller | `Windowing/Gtk4WindowDragRegion.cs` (bounds check) | fixed upstream |
| `IsInAccessibleTree` isn't read, so a label under a part that is named in its place is still read out by its text (found by feature 0044) | `Corrections/LabelsCannotLeaveTheAccessibleTree.cs` (such a label gets the `presentation` role when its handler connects) | the backend maps the property |
| S6. Stock `Button` cannot hold content; no accessible name for icon-only buttons | `Corrections/ContentButtonHandler.cs` | stays: MAUI's `Button` has no content |
| MAUI has no selectable label, and GTK's own writes the primary selection by itself (feature 0048, AC-25) | `Corrections/LabelHasNoTextSelection.cs` (every label of the UI whose text can be selected is part of its place's selection, and never selects by itself) | MAUI gains one |
| MAUI has no primary selection (feature 0048) | `Windowing/Gtk4PrimarySelection.cs` (writes and clears the window's own, and tells when another part of the window takes it) | MAUI gains one |
| GTK 4.22 hangs for ever as another program reads a large text from the app's clipboard or primary selection, over X11 (from some 256 KB) and Wayland: the string goes through a character filter that is closed on the main thread | `Windowing/ClipboardWriting.cs` (the text is there as bytes, which go by no filter as UTF-8; for X's older kinds, STRING, TEXT and COMPOUND_TEXT, GTK still converts them, and that ends; for all that Saffron copies itself: the clipboard, the primary selection and the terminal). Known limit: GTK's own fields still hang so, with more than that selected or copied in the message box, the agent and skill editor, or the commit and pull request editors | GTK closes that filter without waiting (`ClipboardWritingTests`: another program reads 400,000 characters) |
| MAUI has no folder picker, and the backend's Essentials package (not referenced) has none either (feature 0004, section 2.2) | `Files/Gtk4FolderPicker.cs` (`Gtk.FileDialog.SelectFolderAsync` with the main window as parent; GirCore 0.8.1 has no cancellable overload, Z-6; the head calls `Attach(window, dispatcher)`) | MAUI or the backend has a folder picker the head can use |
| MAUI's `SemanticScreenReader` is not wired on this head (its Linux implementation is in a package the head does not reference), so `Announce` would throw (found by feature 0003, section 6.3) | `Corrections/ScreenReaderAnnouncementsAreNotWired.cs` (`gtk_accessible_announce` on the window; the head sets `Saffron.UI.Infrastructure.ScreenReader.Announce`) | the backend wires it without another package |

Four corrections live in `Saffron.UI` because XAML or a view model uses them, each behind a switch the head sets:

| Gap | Where |
|---|---|
| 5. `LineHeight` multiplies the font's own line height; 3. whole-pixel label heights; 8. the 700 alias resolves to Regular | `Design/TextStyles.cs`, `TextRendering.Gtk4Pango` |
| 9. `Path` is not scaled and arcs are drawn as chords | `Controls/SvgPathData.cs`, `Controls/Icon.cs` |
| An `Editor` whose text is replaced by other non-empty text loops on the UI thread and never draws again (found by the slice 3 live check, 2026-12-07) | `Controls/EditorTextReplacement.cs` (the text goes through empty; the head sets `GoesThroughEmpty`). Not needed since `EditorReportsAPassingEmptyText` corrects the cause; Agents and skills still uses it |

Not corrected: 3 (arranged sizes truncated to whole pixels, and text runs rounded up to them: both inside the 1 px tolerance,
ADR 0015), 6 (a tracked wrapping label wraps at its own width: single-line styles are `NoWrap`),
10 (`BoxView` fractional height), 12 (the idle frame tick), 13 to 17 (`CollectionView` and scroll extent:
slice 1 uses a Saffron virtual panel, ADR 0003).

Not corrected from gap 24: `Entry.CursorPosition` and `SelectionLength` are not reported back (nothing
reads them). The `Editor` placeholder is composed in `Saffron.UI` (an overlay label), not here.

## What the head supplies

`UseSaffronGtk4Corrections(fontsByAlias)` registers the corrections that ask the UI nothing. The overload
that also takes a `Gtk4ControlAdapters` registers the rest:

| Member | Used by | What it is |
|---|---|---|
| `CssClassOf`, `CssClassProperty` | `StockControlsHaveNoCssClass` | The variant class of a stock `Button`, `Entry` or `Editor` (null: not restyled), and the name of the UI property that carries it |
| `EditorKey` | `EditorRaisesNoKeyEvents` | Offered the editor and each chord pressed in it, before the editor sees the key; true swallows it |
| `EditorNaturalHeight` | `EditorDoesNotGrowWithItsText` | Handed the editor and the height all its text needs; applies it and returns true when everything then fits |
| `EditorGutter` (optional) | `EditorHasNoLineGutter` | The line gutter an editor shows: the changed lines, the refused line, the colours and the gutter's columns; null for an editor with none. Read again at every draw |

The stylesheet's looks for those classes come in `Gtk4StylesheetSpec`: `TextButtons`, `Fields` and `TextAreas`.
The base classes are `Gtk4Stylesheet.ButtonClass`, `EntryClass` and `TextViewClass`. `ScrollBar` and `Selection` hold
for everything in Saffron's window, with no class: no desktop theme's scroll bar or selected text shows there. The decisions of these corrections are
unit-tested (`tests/Saffron.Platform.Linux.Tests`); what they do to a live widget is checked in the headless
session, as S6 was.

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

## Platform services for the bridge (slice 2b)

Not corrections: the Linux implementations of Core's interfaces for the bridge and the process tree (feature 0003,
sections 2.4, 2.5, 6.5 and 7). Registered by the head in `Composition/BridgeServices.cs`.

| Interface | File | What it reads or calls |
|---|---|---|
| `IPeerCredentialReader` | `Bridge/SoPeerCredReader.cs` | `SO_PEERCRED` on the hub's accepted socket |
| `IProcessInspector` | `Processes/ProcFsProcessInspector.cs` | `/proc/<pid>/stat`, `status`, `exe`, `maps`, the boot id; `kill(2)`, never to 0, 1, a negative id or itself |
| `IUserNotifier` | `Notifications/GioNotifications.cs`, `Notifications/LibGio.cs` | `GNotification` through the default `GApplication`, on GLib's main context; a click activates `app.open-thread` (`Notifications/OpenThreadAction.cs`), which any program on the session bus can also do: it presents the window and passes on only the shape of a thread's id. GLib gives notifications to the process's first `GApplication`, so the look for another Saffron (`Gtk4SingleInstance`) lets go of its own first (feature 0049; `scripts/fidelity/check-notifications.sh`) |

## The user's own shells (feature 0045)

Not a correction: Core's `IShellHost`, in `Shells/`, registered by the head in `Composition/EngineServices.cs`. It is here, and not
in `Saffron.Terminal`, because it is all Linux: a session and a terminal of its own for each shell (`posix_spawn`, `/dev/ptmx`),
the account's record, `/proc/<pid>` and pidfds. `Saffron.Terminal` has the terminal engine and the queues, and no system call.

| File | What it reads or calls |
|---|---|
| `Shells/ShellEnvironment.cs` | `/proc/self/environ`, once, at the start: the variables Saffron was started with, less its own and an agent's |
| `Shells/LinuxShellHost.cs`, `Shells/ShellNative.cs` | The account's shell; `posix_spawn` in a new session, with no descriptor but the terminal's; `/proc/*/cwd`, for a folder still in use |
| `Shells/ShellSession.cs`, `Shells/LinuxShellProcess.cs` | The session's processes, known by number and start time, and signalled through pidfds |

## The user's shell (slice 7b)

Not a correction: the GTK side of `Saffron.UI.Terminal.ShellTerminal` (feature 0045, stream B). The head joins the two in `Composition/ShellTerminalClient.cs`, and gives
`Gtk4KeyboardService.IsWindowsInTerminal` the chords that stay the window's while a shell has the keys. GirCore 0.8.1 can't override a virtual function or implement an interface, so some of it is plain calls.

| File in `Terminal/` | What it is |
|---|---|
| `TerminalHandler.cs` | The MAUI handler: the frame clock, keys and input methods, the mouse, the clipboards, drops, the cursor's blinking. All of it is let go of with the view |
| `TerminalArea.cs` | The widget: a GType of our own over `GtkDrawingArea`, with its `snapshot` the role "terminal" and `GtkAccessibleText` (GTK 4.14, the oldest the .deb takes; with an older one a screen reader gets only its name) |
| `TerminalPainter.cs`, `PlainGlyphs.cs`, `RowCache.cs` | A row as GTK render nodes, made once and kept while the row is on the screen at one height; GTK paints only the rows that are others, each whole. Printable ASCII is laid out once a font, not once a run. A row that throws is blank and nothing more; rows are made for 8 ms of a frame at most (one at least), and the rest in the next ones; of a letter with many marks the first eight UTF-16 units are drawn |
| `RowDrawing.cs`, `BoxDrawing.cs`, `TerminalLook.cs` | What a row is made of, with no GTK in it: grounds, text, underlines, and the lines and blocks (U+2500 to U+259F) that a font leaves gaps between |
| `TerminalTyping.cs`, `ClipboardText.cs` | What is half typed and whose the keys are, which ends with its shell; another program's clipboard, read no further than a paste goes and given up when asked |
| `TerminalKeyMap.cs`, `SpokenText.cs` | GDK's keys as a shell's; the screen's text and what changed of it, in code points, for a screen reader |

A row's top is a whole pixel (rows are 20 and 21 high in turn): GTK 4.22 repaints too little of a node that moves by parts of one (gap 31).
So a screen that scrolls by one line has most of its rows made again, as each comes to a row of the other height; by five lines, none that stay. `scripts/fidelity/check-shell.sh` drives it and
`bench-shell.sh` times its frames.

## No core files (slice 2d)

`Processes/CoreFileLimit.cs` sets the core-file limit of the process to one byte, soft and hard
(`setrlimit(RLIMIT_CORE, 1)`; feature 0005, Z2d-2; feature 0040, AC-13). `Program.Main` calls it first, so Saffron and every program it
starts (git, the agent runtime) inherit it: git can die with SIGBUS under a snapshot, and a dump of it would hold
file paths and content outside the data folder. At one byte, and not at zero, the kernel doesn't start a crash handler it
pipes to either, which would write the dead program's environment in the system's journal. Where the hard limit is already
0 it can't be raised to one, so that handler is still started; the head logs 2303. Behind no interface: it is one call at the head's start.
