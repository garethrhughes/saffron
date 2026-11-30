# Delta — 2026-11-30 · Top bar

Changes since the first export of this folder. Frames: all seventeen `.dc.html` files. Chosen direction: **Option A, "Squirrel bar"** (the `Top bar options` page on the canvas; B and C are rejected alternatives and are not exported).

**Replaces two earlier designs from the same day**, neither of which should be built:

- a separate 38px title bar above each screen (frames were 1440 by 938);
- window controls placed inside each screen's own header, with a 72px rail on macOS.

If code or notes mention `.dr-top` padding of 124px or 154px, a 72px rail, or a 938px frame, they are from those and are void.

---

## 1. What it is

One bar across the full width of the window, on every screen, borrowed from the Squirrel Notes installed-app title bar (`WcoTitleBar.tsx`). It holds the window controls, the side-panel toggle, the app mark and name, the command field and a status pill. Frames stay 1440 by 900; the bar takes the top 44px and everything else moves down by 44px.

| Property | Value |
|---|---|
| Height | 44px |
| Ground | the rail colour (`--rail-bg`), in every theme |
| Padding | 0 left and right 12px |
| Gap between items | 12px |
| Items | vertically centred |

The bar and the rail share a colour, so they read as one L-shaped surface. The rail is 56px wide on every platform.

## 2. Items, left to right

| # | Item | Spec |
|---|---|---|
| 1 | Window controls, **macOS only** | See §3. |
| 2 | Side-panel toggle | 28 by 28 button, radius 6px, no fill. Icon 15px, stroke 2, at 75% opacity of the bar ink. Shows and hides the side panel. |
| 3 | App mark and name | Crocus mark, 19px, in its own colours (section 8), the same in every theme because the bar is always the dark rail colour. 8px gap. Name "Saffron", 13px, weight 600, letter-spacing −0.005em. |
| 4 | Command field | A **button**, not an input: it opens the command bar. Height 28px, at most 440px wide, radius 8px, 1px border `rgba(255,255,255,0.16)`, fill `rgba(255,255,255,0.06)`, padding 0 10px, 8px gap. Search icon 14px at 75% opacity. Label "Search threads, agents and commands", 12px at 80% opacity, truncates with an ellipsis and never wraps. Shortcut at the right in Geist Mono 11px at 70% opacity: `⌘K` on macOS, `Ctrl K` on Linux and Windows. |
| 5 | Status pill | Fully rounded, fill `rgba(255,255,255,0.1)`, padding 4px 10px, 12px text. A 7px amber diamond (`#fbbf24`) and the text "1 needs you". See §5. |
| 6 | Window controls, **Linux and Windows** | See §3. |

Bar ink is `--rail-icon-active` throughout.

The command field has automatic left and right margins, so it sits centred in the space between item 3 and item 5. It is **not** centred on the window, and its position differs by platform (§4). It shrinks before anything else does when the window narrows.

The white-with-alpha values are literal on purpose: the bar is always on `--rail-bg`, which is dark in all three themes. If a light rail is ever added, these need tokens.

## 3. Window controls

| Platform | Where | Spec |
|---|---|---|
| macOS | Far left | Three 12px circles, 8px apart: close `#ff5f57`, minimise `#febc2e`, zoom `#28c840`. Drawn by the system; the frame only shows where they sit. Keep 60px by 12px clear, starting 12px from the left edge and 16px from the top. |
| Linux (GTK style) | Far right | Three round 24px buttons, 8px apart: minimise, maximise, close. Fill `rgba(255,255,255,0.12)`. Glyphs 10px, stroke 1. 12px from the right edge. |
| Windows | Far right, flush in the corner | Three flat buttons, 46 by 44 each, no fill at rest: minimise, maximise, close. Glyphs 10px, stroke 1. They touch the top, right and bottom edges of the bar. |

Not drawn, and still to decide: hover and pressed states for the Linux and Windows buttons (Windows convention is a red close button on hover), and whether the window has rounded corners.

## 4. Measured positions

From the reference renders of the main workspace screen, in CSS pixels, as x, y, width, height.

| Item | macOS | Linux | Windows |
|---|---|---|---|
| Window controls | 12, 16, 60, 12 | 1340, 10, 88, 24 | 1302, 0, 138, 44 |
| Side-panel toggle | 84, 8, 28, 28 | 12, 8, 28, 28 | 12, 8, 28, 28 |
| Mark and name | 124, 12.5, 73, 19 | 52, 12.5, 73, 19 | 52, 12.5, 73, 19 |
| Command field | 544.5, 8, 440, 28 | 455.5, 8, 440, 28 | 438.5, 8, 440, 28 |
| Status pill | 1331.5, 9.5, 96.5, 25.5 | 1225.5, 9.5, 96.5, 25.5 | 1191.5, 9.5, 96.5, 25.5 |

Text widths come from Chromium's shaping of Geist. Treat them as targets with a pixel or two of tolerance.

## 5. Behaviour

- **Drag region.** The whole bar moves the window, except the buttons, the command field and the pill. Double-click on the drag region maximises or restores.
- **Command field.** Opens the command bar on click and on `⌘K` / `Ctrl K`. The command bar itself is not designed yet.
- **Status pill.** Shows how many threads are waiting on the user. Hidden when the count is zero. Clicking it should go to the All threads screen. The count and the click target are the designer's proposal, not confirmed by the owner.
- **Linux.** The buttons assume the app draws its own window frame. On KDE Plasma the window manager normally draws a title bar; either opt into client-side decorations there, or hide these three buttons and keep the system frame.

## 6. What moved or went away

| Element | Was | Now |
|---|---|---|
| App mark | Top of the rail, 22px | In the bar, 19px, with the name beside it |
| Rail's first item (the "new thread" tile) | 44px from the top of the window | 56px from the top of the window (12px below the bar) |
| Rail width | 56px | 56px, unchanged, on every platform |
| Each screen's own header | Top of the window | Directly under the bar, otherwise unchanged |
| Content height under the bar | 900px | 856px |

No screen's header lost or gained a control. Pause, Diff, Terminal and the other header buttons are where they were, 44px lower.

## 7. Reference

- `reference/<Frame>.<theme>.png`: all seventeen frames with the Linux controls, 2880 by 1800.
- `reference/chrome/Main.<theme>.<platform>.png`: the main workspace screen with macOS and Windows controls.
- `reference/chrome/titlebar.<theme>.<platform>.png`: the top 64px for all three platforms.
- `reference/<Frame>.geometry.json`: element boxes, measured with the Linux controls.

## 8. App mark (added later on 2026-11-30)

The pane glyph is replaced by the saffron crocus: three purple petals with three gold threads. Files are in `icon/`.

| File | Use |
|---|---|
| `icon/saffron-icon-dark.svg`, `-512.png`, `-1024.png` | App icon. Rounded tile `#0f172a`, corner radius 22% of the side, mark inset 18%. |
| `icon/saffron-icon-light.svg`, `-512.png` | App icon on white, 1px `#cbd5e1` edge. Use where the platform wants a light tile. |
| `icon/saffron-mark-small.svg` | The mark in the top bar and anywhere under about 32px. One step lighter so it holds on the dark bar. |
| `icon/saffron-mark-mono.svg` | Single colour (`currentColor`), no threads. Tray icon and macOS template image. |

Geometry, on a 64 by 64 grid. One petal path, `M32 8 C43 22 43 40 32 56 C21 40 21 22 32 8 Z`, drawn three times: rotated −30 and +30 degrees about (32, 56) for the side petals, then unrotated on top for the centre. Threads are three lines from (32, 46) to (32, 27), (26, 30) and (38, 30), stroke 3.5, round caps.

| Part | App icon, dark | App icon, light | Small mark |
|---|---|---|---|
| Centre petal | `#8b5cf6` | `#7c3aed` | `#a78bfa` |
| Side petals | `#6d28d9` | `#5b21b6` | `#8b5cf6` |
| Threads | `#fbbf24` | `#c2410c` | `#fbbf24` |

In the bar the mark keeps the old box: 19 by 19, 8px before the name, so the measured positions in section 4 still hold. Give it the accessible name "Saffron mark", or hide it from assistive tech if the name beside it is read.

Not done: platform icon bundles (`.ico`, `.icns`, the Linux hicolor sizes). Generate them from `saffron-icon-dark.svg`. Below 24px the threads merge into one gold stroke; that is expected.

## Unchanged

Everything below the bar apart from its 44px shift: the rail's items, the side panel, every screen's header and body, the themes and their tokens.
