# Spikes S1 and S2: result

Run on 2026-11-30 against `docs/proposals/0001-architecture-plan.md` section 15.
The S1 geometry and pixel comparisons were made against the reference renders as first exported;
the frames were re-exported later the same day with a 44 px top bar, so S1's box positions no
longer match the current `Main.geometry.json`. S6 uses the current files.
Throwaway code: nothing here is product code, and nothing outside this folder was changed.

## Verdicts

| Spike | Question | Verdict |
|---|---|---|
| **S1** | Can the GTK4 head draw the rail, side panel and thread header to the Main frame? | **Partial. Fails with stock handlers (4 of 22 boxes within 0.5 px). Passes most of the way with a small correction layer (18 of 22; text ink within 0.5 px).** Two residuals remain: GTK allocates whole-pixel sizes and the backend truncates, and the frame's `⌘` glyph is not in Geist Mono. Text metrics *can* be matched, so the "back to the owner with R-001" branch is not triggered. |
| **S2** | 10,000 uneven rows in a `CollectionView`, last row growing 30 times a second, stuck to the bottom, jump-to-item: p95 under 16.7 ms, only the last row re-measured? | **Fail, on behaviour, not on frame time.** Frame time p95 was 0.8 to 3.1 ms, but the streaming row is never re-measured (it stays 37 px and clips), appending one row reloads all 10,000 and throws the scroll position to the top, and row views are neither recycled nor released. The plan's first fallback (a virtual panel over `ScrollView`) was prototyped and **looks viable**: p95 0.7 to 2.4 ms, exact jump-to-item, flat memory. |

The backend builds and runs on this machine with no `-dev` packages, no `pkg-config` and no
`maui` workload. Nothing had to be installed system-wide.

## What was built

```
Spike.UI/      class library, net11.0, PackageReference Microsoft.Maui.Controls only (no UseMaui, no workload)
  ShellPage.xaml       S1: rail, side panel, thread header; XAML with x:DataType compiled bindings
  ProbesPage.cs        S1: one isolated element per question, black on white
  S2Page.cs            S2: CollectionView, 10,000 rows
  VirtualListPage.cs   S2 fallback prototype: pooled rows on an AbsoluteLayout inside a ScrollView
  Icon.cs, TextStyles.cs, Palette.cs, Design.cs
Spike.Linux/   GTK4 head from `dotnet new maui-linux-gtk4`, references Spike.UI
  MauiProgram.cs       fonts; the corrections (SPIKE_FIX=1 only)
  Harness.cs, GeometryDump.cs, ProbeHooks.cs, S2Harness.cs, VirtualHarness.cs
  Decorations.cs       follow-up: own window chrome (title-bar routes, drag region, window controls)
  S6Chrome.cs, S6Harness.cs   S6: stylesheet, content-button handler, Entry and Editor fixes
Directory.Packages.props, Directory.Build.targets   keep the spike out of the repository's central package management
tools/         run scripts, XTest input driver, comparison and analysis scripts (Python, PIL + numpy)
out/           every capture, dump, diff image and JSON the numbers below come from
```

The plan's shape holds: XAML in a plain class library compiles through the
`Microsoft.Maui.Controls` package's build tasks with no workload, the head references it, and
`MauiFont` items under the head's `Resources/Fonts` are copied to the output. Compiled bindings
built with no binding warnings (bound: thread title, path, branch, provider, a `BindableLayout`
with an `x:DataType` template, indexer paths).

Not used, against the plan: `CommunityToolkit.Mvvm` (a hand-written view model was enough for the
spike). Not done: any of S3 to S9.

## Versions

| Thing | Version |
|---|---|
| OS, session | Ubuntu 26.04.1 LTS, KDE on Wayland, AMD Ryzen 7 5800X |
| .NET SDK / runtime | 11.0.100 / Microsoft.NETCore.App 11.0.0 |
| `Microsoft.Maui.Platforms.Linux.Gtk4` (+ `.Essentials`, `.Templates`) | 0.1.0-preview.16.26575.3 |
| `Microsoft.Maui.Controls` (transitive in the head, direct in `Spike.UI`) | 11.0.10 |
| GirCore (Gtk-4.0, Pango-1.0, Gsk-4.0, ...) | 0.8.1 |
| GTK / Pango (system runtime libraries) | libgtk-4.so.1.2200.4 (4.22.4) / libpango 1.57.0 |
| Geist fonts | `vercel/geist-font` release v1.9.2, static TTFs, SIL OFL (`Spike.Linux/Resources/Fonts/OFL.txt`); zip sha256 `15f066d5...95d3d8` |
| Backend source read for explanations | `dotnet/maui-labs` main at `8f53402` (2026-11-25). It may differ slightly from the package build. |

## Reproduce

No `cd` needed; all paths absolute. `DOTNET_ROOT` defaults to `~/.dotnet` in the scripts.

```bash
S=/home/gareth/Documents/saffron/spikes/s1-s2-gtk4
R=/home/gareth/Documents/saffron/docs/design/reference
export PATH=$HOME/.dotnet:$PATH

dotnet new install Microsoft.Maui.Platforms.Linux.Gtk4.Templates --prerelease   # only to regenerate the head
dotnet build $S/Spike.Linux/Spike.Linux.csproj -c Release

# S1 shell: stock (SPIKE_FIX=0) and corrected (SPIKE_FIX=1); Xvfb 1440x900, GDK_BACKEND=x11, GSK_RENDERER=cairo
SPIKE_PAGE=shell SPIKE_FIX=0 $S/tools/run-headless.sh $S/out/shell-naive
SPIKE_PAGE=shell SPIKE_FIX=1 $S/tools/run-headless.sh $S/out/shell-corrected-dark python3 $S/tools/drive_shell_hover.py $S/out/shell-corrected-dark
SPIKE_PAGE=shell SPIKE_FIX=1 SPIKE_THEME=light $S/tools/run-headless.sh $S/out/shell-corrected-light          # also flexoki-dark
SPIKE_PAGE=shell SPIKE_FIX=1 GDK_SCALE=2 SCREEN_W=2880 SCREEN_H=1800 $S/tools/run-headless.sh $S/out/shell-corrected-dark-2x
python3 $S/tools/compare_geometry.py $R/Main.geometry.json $S/out/shell-corrected-dark/geometry.json
python3 $S/tools/compare_pixels.py $R/Main.dark.png $S/out/shell-corrected-dark/screen.png $S/out/shell-corrected-dark/dark-1x
python3 $S/tools/compare_text_ink.py $R/Main.dark.png $S/out/shell-corrected-dark-2x/screen.png

# S1 probes, with synthetic pointer and key input through libXtst
SPIKE_PAGE=probes SPIKE_FIX=0 $S/tools/run-headless.sh $S/out/probes-stock python3 $S/tools/drive_probes.py $S/out/probes-stock
SPIKE_PAGE=probes SPIKE_FIX=1 $S/tools/run-headless.sh $S/out/probes-corrected python3 $S/tools/drive_probes.py $S/out/probes-corrected
python3 $S/tools/analyse_probes.py $S/out/probes-stock

# S2: CollectionView, then the fallback; under Xvfb, then in the real session (a window shows for about 35 s / 20 s)
SPIKE_PAGE=s2 SPIKE_FIX=1 $S/tools/run-headless.sh $S/out/s2-xvfb python3 $S/tools/drive_s2.py $S/out/s2-xvfb
SPIKE_PAGE=s2-virtual SPIKE_FIX=1 $S/tools/run-headless.sh $S/out/s2-virtual-xvfb python3 $S/tools/drive_s2.py $S/out/s2-virtual-xvfb s2-stream-remeasure
SPIKE_PAGE=s2 SPIKE_FIX=1 SPIKE_S2_STREAM_S=5 $S/tools/run-real.sh $S/out/s2-real
SPIKE_PAGE=s2-virtual SPIKE_FIX=1 SPIKE_S2_STREAM_S=5 $S/tools/run-real.sh $S/out/s2-virtual-real
```

```bash
# Window decorations: isolated with real input (Xvfb + kwin_x11), then the real desktop without input
SPIKE_PAGE=shell SPIKE_FIX=1 SPIKE_DECO=empty SCREEN_W=2200 SCREEN_H=1300 WM=kwin_x11 \
  $S/tools/run-headless.sh $S/out/deco-x11-empty python3 $S/tools/drive_deco_x11.py $S/out/deco-x11-empty
SPIKE_DECO=empty python3 $S/tools/drive_deco_real.py $S/out/deco-real-empty      # takes focus for a few seconds
```

`SPIKE_DECO` is one of `ssd`, `empty`, `late`, `headerbar`, `undecorated`.

`run-headless.sh` starts a private D-Bus session and Xvfb, waits for the harness to write
`geometry.json`, captures the root window with `xwd` (converted with `ffmpeg`), runs the optional
driver, and stops the app.

## Where each number was taken

| Environment | Used for |
|---|---|
| **Xvfb**, X11 backend, Cairo software renderer, 1x (and one 2x run with `GDK_SCALE=2`) | All S1 geometry, pixel and probe measurements; S2 runs `s2-xvfb`, `s2-virtual-xvfb`; three cold starts |
| **Real window**, Wayland, GTK's default GPU renderer, on the owner's desktop | S2 runs `s2-real`, `s2-virtual-real` (5 s streaming phases); three cold starts |

Xvfb frame times are software rendering and are not the owner's real frame times. The real-window
runs show frame intervals near 7 ms, so that display refreshes faster than 60 Hz; the plan's
16.7 ms budget assumes 60 Hz. Geometry was not re-measured in the real window (inferred to be the
same: layout does not depend on the renderer).

---

# S1

## How it was measured

- **Element boxes.** Each element carries a design id (`ui:Design.Id`). The head's dump writes, per
  id, the box GTK allocated and drew (`gtk_widget_compute_bounds` against the window) and the box
  MAUI's layout computed. Comparison uses the GTK box, edge by edge, against
  `docs/design/reference/Main.geometry.json`.
- **The reference file** lists 37 boxes, of which **22 fall in S1's scope** (rail, side panel,
  header). It rounds to half a pixel, so a delta up to 0.25 can be rounding alone. I also derived
  the positions from the frame's inline styles by hand and they agree with the file (for example
  the active-row dot: derived 214.375, file 214.5).
- **Pixels.** Root-window capture at 1440x900 compared with the reference PNG box-filtered from 2x
  to 1x, and a 2x capture compared directly. Scope mask: x < 304, or y < 58.
- **Probes.** Black-on-white isolated elements measured from the capture (ink coverage) and from
  Pango (loaded font, layout size, ellipsis state).
- **Two passes.** *Stock*: stock handlers, stock MAUI properties (`LineHeight` = the CSS number).
  *Corrected*: the corrections listed under "Correction layer".

## Per-item verdicts

| # | Item | Stock | With correction | Evidence |
|---|---|---|---|---|
| 1 | Seven font weights register and render | **Partial** (6 of 7) | **Pass** | Below |
| 2 | Corner radii 7/8/10/12/14/999 | **Pass** | Pass | Best-fit radius of the drawn corner: 7, 8, 10, 12, 14.25, and 20 for 999 on a 40 px high box (a pill) |
| 3 | 1 px and 1.5 px strokes | **Partial** | **Pass** | 1 px: 1.00. 1.5 px on `Border`: drawn 1.00. 1.5 px on shapes (`Rectangle`, `Ellipse`): 1.50 |
| 4 | Tail truncation | **Fail** | **Pass** | Stock: 2 lines, no ellipsis. Corrected: 1 line, `ellipsized=true` |
| 5 | Line height | **Fail** | **Pass** | Stock 13 px x 1.45 gives 24.51, not 18.85. Corrected: 18.851, pitch 18.850 |
| 6 | Letter spacing (tracking) | **Pass**, with a wrap quirk | Pass | 0.84 px requested, 0.84 px per gap measured |
| 7 | Coloured spans in one label | **Partial** | **Pass** | Colours and bold right; span font family, size and spacing wrong |
| 8 | Round-capped path icons tinted by a colour | **Fail** | **Pass** | Stock `Path` draws arcs as straight chords and does not scale |
| 9 | Pointer-over visual states | **Pass** | Pass | XAML and C# visual states both switch and restore |
| 10 | Geometry within 0.5 px of the reference | **Fail** (4 of 22) | **Partial** (18 of 22) | Below |

### 1. Fonts

Registered with `ConfigureFonts`, one alias per weight, as the plan proposes. Measured: the face
Pango actually loaded, and the ink width of a 32 px pangram against a FreeType render of the
expected TTF file.

| Alias | Pango loaded | Ink width app / expected | Result |
|---|---|---|---|
| Geist400 | Geist | 326 / 326 | ok |
| Geist500 | Geist Medium | 335 / 335 | ok |
| Geist600 | Geist Semi-Bold | 344 / 344 | ok |
| **Geist700** | **Geist (Regular)** | **326 / 353** | **wrong face** |
| GeistMono400 | Geist Mono | 381 / 381 | ok |
| GeistMono500 | Geist Mono Medium | 381 / 381 | ok |
| GeistMono600 | Geist Mono Semi-Bold | 382 / 382 | ok |
| Geist700 + `FontAttributes="Bold"` | Geist Bold | 353 / 353 | ok |

Cause (read in the backend source): the alias is resolved to the TTF's legacy family name (name
id 1) and written as CSS `font-family` with no weight. `Geist-Medium.ttf` and
`Geist-SemiBold.ttf` name themselves "Geist Medium" and "Geist SemiBold", so they resolve.
`Geist-Bold.ttf` names itself "Geist" with style "Bold", so the alias resolves to Regular. The
style helper has to add `FontAttributes.Bold` for the 700 alias. The plan's "one alias per
weight" is therefore not sufficient on its own on GTK4.

### 3. Strokes

| Element | Requested | Drawn (ink summed across the edge) |
|---|---|---|
| `Border` stroke | 1 | 1.00 |
| `Border` stroke | 1.5 | **1.00** stock; 1.47 to 1.50 with a CSS `border-width: 1.5px` override |
| `Border` stroke | 2 | 2.00 |
| `Rectangle` / `Ellipse` stroke (Cairo) | 1.5 | 1.50 to 1.53 |
| 8 px ring, 1.5 stroke (`Ellipse`) | 1.5 | 1.51 |
| `BoxView` | 1 high | 1.00 (also when placed at a half-pixel y: drawn on one row, not blurred) |
| `BoxView` | 1.5 high | **1.00** |

Cause: `BorderHandler` writes `Math.Max(1, (int)StrokeThickness)`, and every handler casts the
arranged width and height to `int`.

### 5. Line height

Pango's line-height factor multiplies the **font's own line height**, which is 1.3 em for Geist
and Geist Mono (hhea 1005 + 295 over 1000), not the font size as in CSS. So `LineHeight="1.45"`
gives 1.45 x 1.3 x 13 = 24.5 px. Passing `css / 1.3` gives the CSS line box exactly:

| Text style | CSS line box | Stock `LineHeight` = CSS | Corrected, one line | Corrected, pitch over 4 lines |
|---|---|---|---|---|
| 13 px x 1.45 | 18.85 | 24.506 | 18.851 | 18.850 |
| 14 px x 1.6 | 22.40 | 29.121 | 22.400 | 22.401 |
| 17 px x 1.3 | 22.10 | 28.729 | 22.100 | 22.099 |

GTK then allocates a whole number of pixels (19, 23, 23), so single-line labels also need an
explicit `HeightRequest` of `size x line-height` for rows to stack at the frame's fractional
heights. That is what the corrected `TextStyles` does.

### 6. Tracking

`CharacterSpacing="0.84"` (0.07 em at 12 px) on a 40-character string: layout width 318.793
against 286.039 untracked, which is 0.84 px for each of the 39 gaps. CSS adds the spacing after
the last character too, so a tracked label is one spacing unit narrower than the browser's box;
no visible effect.

Quirk: a label that is allowed to wrap and has `CharacterSpacing` set **wraps onto a second line
when given exactly its own measured width** (probes `track:0.84`, `track:3`, and the span probe).
Tracked labels need `LineBreakMode="NoWrap"`, which itself needs the truncation mapper below.

### 7. Spans

Stock markup for the probe:
`<span foreground="#FF0000" size="12800" font_family="GeistMono400">…</span>`

- Colours: correct (`#ff0000`, `#00a000`, `#0000ff` pixels present). Bold: correct.
- `font_family` is the MAUI alias, which Pango does not know, so the span falls back to the
  default face.
- `size` is the MAUI pixel size written as points: a 12.5 px span is drawn at 16.7 px. Ink box
  133 x 16 against 124 x 11 for a plain 12.5 px Geist Mono label with the same text.
- `letter_spacing` has the same point/pixel error (x1.33), and only `weight="bold"` can be
  expressed.

With the replacement mapper (real family name, numeric weight, size and spacing x0.75) the span's
ink box is 124 x 11, identical to the reference label.

### 8. Path icons

- Stock `Path` with the frame's data: the handler draws the geometry in raw coordinates
  (`Aspect` is a no-op) and draws every `ArcSegment` as a straight line to its end point. On the
  run-history icon there is no ink on the arc at (21,12) and ink on the chord at (7.5,16.5).
  Icons with arcs in this frame: Workflows, Run history, the branch glyph.
- `Path` is `sealed`, so the workaround is attached properties (`ui:Icon.Svg`, `ui:Icon.Size`,
  `ui:Icon.StrokeWidth`) that scale the 24-unit data to the icon size and convert arcs to cubic
  Beziers. With it: ink on the arc, none on the chord, ink box (2,2)-(22,22) as expected.
- Round caps: a 14-unit line, stroke 2.5, at 4x has an ink box of 66 x 10 (round) against
  56 x 10 flat: exactly the two expected values.
- Tint: `Stroke` bound to a colour gives exactly that colour (`#ff0000`, `#0000ff`), and a
  visual state can change it.

### 9. Pointer-over

Synthetic pointer motion through XTest under Xvfb.

| Case | Away | Over | Away again |
|---|---|---|---|
| Rail button, `PointerOver` state declared in a XAML `Style` | `#1b1e24` | `#2d3036` (rail-active-bg) | `#1b1e24` |
| `Border`, state set in C# | `#cccccc` | `#ff0000` | `#cccccc` |
| `Path` stroke, state set in C# | `#000000` | `#ff0000` | `#000000` |

The backend adds a 200 ms CSS transition (background-color, opacity, box-shadow, border-radius,
color) to **every** widget. 50 ms after entering, the rail button was mid-fade (`#272b31`). The
frames specify no transition; removing it needs a CSS override.

### 10. Geometry

Stock: 4 of 22 within 0.5 px, worst edge 127.5 px (table: `out/shell-naive/geometry-compare.md`).
Three causes: `Border` ignores `WidthRequest`/`HeightRequest` (38x38 rail buttons come out
18x18, the 3x20 indicator 0x0); line height (item 5); no truncation (the active row wraps to two
lines).

Corrected: **18 of 22 within 0.5 px** (`out/shell-corrected-dark/geometry-compare.md`):

| element | reference x,y,w,h | app (GTK) x,y,w,h | delta x,y,w,h | worst edge |
|---|---|---|---|---|
| nav:Destinations | 0,0,56,900 | 0,0,56,900 | +0,+0,+0,+0 | ok |
| svg:Saffron | 17,12,22,22 | 17,12,22,22 | +0,+0,+0,+0 | ok |
| button:New thread | 9,48,38,38 | 9,48,38,38 | +0,+0,+0,+0 | ok |
| button:Workspace | 9,98,38,38 | 9,98,38,38 | +0,+0,+0,+0 | ok |
| button:Workflows | 9,140,38,38 | 9,140,38,38 | +0,+0,+0,+0 | ok |
| button:Agents and skills | 9,182,38,38 | 9,182,38,38 | +0,+0,+0,+0 | ok |
| button:Run history | 9,224,38,38 | 9,224,38,38 | +0,+0,+0,+0 | ok |
| button:Settings | 9,816,38,38 | 9,816,38,38 | +0,+0,+0,+0 | ok |
| aside:Projects and threads | 56,0,248,900 | 56,0,248,900 | +0,+0,+0,+0 | ok |
| span:Running#1 | 278,214.5,8,8 | 278,214.375,8,8 | +0,-0.12,+0,+0 | ok |
| span:Needs your approval | 277.5,246,10,10 | 277.55,246.275,9.899,9.9 | +0.05,+0.28,-0.1,-0.1 | ok |
| button:Open folder⌘O | 64,334.5,231,31 | 64,334.35,231,31 | +0,-0.15,+0,+0 | ok |
| svg:Done | 73,411,12,12 | 73,411.275,12,12 | +0,+0.27,+0,+0 | ok |
| span:Running#2 | 75,446,8,8 | 75,446.125,8,8 | +0,+0.12,+0,+0 | ok |
| span:Waiting | 75,479,8,8 | 75,478.975,8,8 | +0,-0.02,+0,+0 | ok |
| span:Connected | 72,877.5,8,8 | 72,877.3,8,8 | +0,-0.2,+0,+0 | ok |
| main | 304,0,1136,900 | 304,0,1136,900 | +0,+0,+0,+0 | ok |
| header | 304,0,1136,58 | 304,0,1136,57 | +0,+0,+0,-1 | FAIL 1.00 |
| h1:Model calls behind a Provider | 324,17.5,239.5,22 | 324,17.375,240,22 | +0,-0.12,+0.5,+0 | ok |
| button:Pause | 1149,12,63.5,33 | 1138,12,64,32 | -11,+0,+0.5,-1 | FAIL 11.00 |
| button:Diff⌘D | 1224.5,13,76.5,31 | 1214,12.925,82,31 | -10.5,-0.07,+5.5,+0 | FAIL 10.50 |
| button:Terminal⌘T | 1313,13,107,31 | 1308,12.925,112,31 | -5,-0.07,+5,+0 | FAIL 5.00 |

The four failures have two causes, neither a layout error in the spike:

1. **Whole-pixel sizes, truncated.** The header is 57.85 px in the frame (12 + 32.85 + 12 + 1)
   and the Pause button 32.85. MAUI computes those; GTK can only allocate whole pixels and the
   backend casts with `(int)`, giving 57 and 32. The reference shows 58 and 33. Any element whose
   size is fractional is up to 1 px short. Positions are not affected: they are passed to GTK as
   float transforms. (Measured for these two; "any element" is inferred from the cast.)
2. **`⌘` is not in Geist Mono.** The frame's key caps use `⌘`, which the static Geist Mono
   lacks (a FreeType render gives the missing-glyph box). Pango falls back to DejaVu Sans, which
   is wide: each key cap is 30 px in the app against about 25 px in the reference (derived from
   the button widths; presumably Chromium fell back to a narrower font). Two key caps sit to the right of the title, so Diff is 5.5 px wider,
   Terminal 5 px wider, and Pause and Diff shift left by 10.5 to 11 px. The right edge of
   Terminal is exact (1420). The reference README already warns about these glyphs.

**Text metrics, 2x capture against the 2x reference** (`tools/compare_text_ink.py`; ink box left,
top, right, bottom in CSS px):

| text | reference | app | delta |
|---|---|---|---|
| thread title (17/600) | 325.5, 21.5, 563, 34.5 | 325.5, 21, 563, 33.5 | +0, -0.5, +0, -1 |
| WORKSPACE (12/600, tracked) | 72.5, 19, 153.5, 28 | 72.5, 19.5, 153.5, 28 | +0, +0.5, +0, +0 |
| SCRATCHPAD (10/700, tracked) | 73.5, 51.5, 147, 59 | 73.5, 52, 147, 59.5 | +0, +0.5, +0, +0.5 |
| Outline for the agents talk (13/400) | 95.5, 79.5, 250.5, 91 | 95.5, 80, 250.5, 91 | +0, +0.5, +0, +0 |
| saffron (13/600) | 95.5, 179.5, 138.5, 189 | 95.5, 180, 138.5, 189 | +0, +0.5, +0, +0 |
| active thread, truncated (13/500) | 96, 212.5, 269, 222 | 96, 213, 269, 222 | +0, +0.5, +0, +0 |
| opus (mono 11) | 260.5, 414, 285, 421.5 | 259.5, 414, 284.5, 421.5 | -1, +0, -0.5, +0 |
| Anthropic (12/400) | 88.5, 876.5, 140, 887 | 88.5, 876, 140, 886.5 | +0, -0.5, +0, -0.5 |
| ~/Documents/saffron (mono 12) | 576.5, 23, 711.5, 33.5 | 577, 23, 712, 33 | +0.5, +0, +0.5, -0.5 |

Horizontal advance matches the browser to the half pixel, including the tracked labels and the
truncation point ("Provid…" ends at 269 in both). Vertical placement is within 0.5 px, with one
edge at 1 px (the title's descender). The mono 11 label is 1 px left; cause not investigated. This is the evidence for "text metrics can be matched".

**Pixels, scope mask only** (`*-1x.panel-diff.png`, `*-1x.header-diff.png`, `*.diff.png` beside
each capture):

| Capture | Mean abs difference (0 to 255) | Pixels off by more than 32 | more than 96 |
|---|---|---|---|
| Stock, dark, 1x | 8.24 | 6.13% | 3.04% |
| Corrected, dark, 1x | 1.84 | 1.58% | 0.29% |
| Corrected, light, 1x | 2.42 | 2.03% | 0.59% |
| Corrected, flexoki-dark, 1x | 2.11 | 2.02% | 0.43% |
| Corrected, dark, 2x | 1.69 | 1.52% | 0.58% |

Flat fills are exact in every sampled area (rail, panel, surface, new-thread button, active row,
panel border, Pause fill). The remaining difference is glyph edges, the key caps, and the header
border, which sits one row high because of cause 1 (row 56, where the reference has it at 57).

Seen by eye in the diffs, not measured:

- Small shapes at fractional positions are snapped or clipped rather than antialiased: at 1x the
  8 px "Waiting" ring at y = 478.975 loses its bottom edge.
- In the 2x capture the status dots look slightly smaller than the reference.
- Key-cap text sits low: the frame's `line-height: 1` becomes a Pango factor below 1.
- The window has rounded bottom corners (client-side decoration) under Xvfb with no window
  manager.

## Correction layer used for the "corrected" pass

All of it is in `Spike.Linux/MauiProgram.cs`, `Spike.UI/TextStyles.cs` and `Spike.UI/Icon.cs`,
about 200 lines.

| Backend gap | Workaround used |
|---|---|
| `Border` ignores `WidthRequest`/`HeightRequest` | `SizedBorderHandler : BorderHandler` overriding `GetDesiredSize` |
| No `LineBreakMode` mapping at all (also `MaxLines`, `TextTransform` are ignored) | `LabelHandler.Mapper.AppendToMapping` setting `ellipsize` and `wrap` on the `Gtk.Label`. `MaxLines` not solved; the plan already upper-cases in the view model |
| `LineHeight` multiplies the font's line height | `TextStyles`: factor = CSS value / 1.3, plus an explicit `HeightRequest` |
| Bold static TTF resolves to Regular | `TextStyles`: `FontAttributes.Bold` on the 700 alias |
| Span markup: alias as family, points for pixels, bold only | Replacement `FormattedText` mapping |
| `Border` stroke truncated to whole pixels; dashes ignored | CSS provider with fractional `border-width` and `border-style: dashed` |
| `Path` unscaled, arcs as chords | `Icon` attached properties (scale + arc to Bezier) |

Not worked around: size truncation to whole pixels, the 200 ms transition, the tracked-label wrap
quirk (avoided with `NoWrap`).

## The undocumented items the plan flags

| Item | Works? | Detail |
|---|---|---|
| Cold start to first frame | about 0.9 s | Release build, JIT, no ReadyToRun, warm disk cache, shell page. First painted frame after process start: 892, 895, 946 ms (real window), 940, 950, 958 ms (Xvfb). First frame with content laid out: 923, 930, 982 ms (real), 976, 986, 994 ms (Xvfb). About 440 ms of it passes before the page is constructed (host builder and GTK start-up). |
| Dashed borders | No, stock. Partly, with CSS | `Border.StrokeDashArray` draws a solid line. CSS `border-style: dashed` works but ignores the dash pattern. `Rectangle` with `StrokeDashArray="4,3"` draws real dashes with rounded corners (11 on/off transitions on a 36 px run), so a shape behind the content is the way to get the frame's dashes. |
| Text selection in a `Label` | No in MAUI; yes natively | MAUI has no property. `Gtk.Label.SetSelectable(true)` on the platform view works: a synthetic drag selected characters 0 to 41. |
| Enter and Shift+Enter in an `Editor` | No in MAUI; yes natively | Stock `Editor`: both insert a newline, `Completed` never fires. A capture-phase `Gtk.EventControllerKey` on the window saw Return with and without Shift, and swallowing plain Return left the text as `ab\nc` after typing a, Enter, b, Shift+Enter, c. |
| Ctrl chords | Yes natively | The same controller reported Ctrl+K and Ctrl+Shift+P with correct modifier flags, with focus in an `Editor` or an `Entry`. |

Also hit while doing this (S6 territory, each seen once, not investigated):

- `Entry.Completed` did not fire on Enter.
- An `Editor` with `HeightRequest="80"` is allocated 18 px by GTK (MAUI believes 80).
- `TextTransform="Uppercase"` is ignored.

## S1 against the plan's "if it fails" column

The column says: per item, a custom-drawn replacement; if text metrics cannot be matched at all,
back to the owner with R-001.

- **No item needs a custom-drawn replacement.** Each failing item was fixed with a mapper
  addition, a handler subclass, attached properties or the style helper. The cost is a GTK4
  correction layer in `Saffron.Platform` and `TextStyles`, which the plan's section 5 already has
  a place for ("corrections live once in the `TextStyles` helper").
- **Text metrics can be matched** (table above), so R-001 is not escalated on that ground.
- **The plan's 0.5 px gate cannot be met for elements with fractional sizes** while the backend
  truncates. Options (inference, not tested): make line boxes whole pixels in `TextStyles` on
  GTK4 and accept up to 0.5 px of drift per row against the frame; or widen the Linux tolerance
  to 1 px for height; or patch the handlers to round.
- **Plan facts to correct.** Section 2 lists span "fonts, sizes, character spacing" and visual
  states as verified from the README; spans are wrong in three ways as shipped. Section 4's
  icon row ("`Path` with the frame's path data") needs the scaling and arc conversion. Section 5
  "one alias per weight" needs the Bold rule. The README's "100%" parity rows do not hold for
  `Label`, `Border` and `Path`.

---

# S2

## How it was measured

- **Frame time** is wall time on the GTK main thread from the frame clock's `before-paint` signal
  to its `after-paint` signal. GTK runs tick callbacks, layout and paint between the two, on the
  UI thread, so this is UI-thread time per frame. It does **not** include work done in timer or
  event handlers between frames, so two more numbers are reported: the duration of the 30 Hz
  update handler, and the interval between consecutive frames (a long interval is a stall).
- **Rows**: 10,000, text 20 to 900 characters, wrapping, Geist 14 px, line height 22.4.
- **Streaming**: a dispatcher timer at 30 Hz appends 16 characters to the last row.
- **Re-measure counts**: the row template is a `Grid` subclass that counts constructions and
  `MeasureOverride` calls per row index.
- **Memory**: process resident set and `GC.GetTotalMemory`.
- Each run is a single run; Xvfb streaming phases are 10 s, real-window ones 5 s.

## CollectionView

| Measurement | Xvfb (Cairo) | Real window (Wayland, GPU) |
|---|---|---|
| Frame time, streaming, stock: p50 / p95 / max | 0.97 / 2.29 / 3.11 ms | 0.10 / 1.33 / 1.57 ms |
| ...same with the native re-measure nudge | 0.73 / 3.11 / 4.61 ms | 0.24 / 0.80 / 3.89 ms |
| Update handler with the nudge: p50 / p95 / max | 8.89 / 11.17 / 16.66 ms | 5.12 / 6.91 / 23.91 ms |
| Frames over 16.7 ms while streaming | 0 of 601 | 0 of 402 |
| Last row height before / after streaming, stock | 37 / **37** px | 37 / **37** px |
| ...with the nudge | 37 / 2635 px | 37 / 1493 px |
| Measure calls while streaming, stock: last row / other rows | 0 / 0 | 0 / 0 |
| ...with the nudge | 350 / 550 across 11 rows | 176 / 275 across 11 rows |
| At the bottom after streaming with the nudge | yes | **no** (1,389 px short) |
| Jump to row 5000: rows realised afterwards | 4999 to 5009 (on screen) | **5003 to 5015 (missed by 3 rows)** |
| Jump to row 5000: longest gap between frames | 166 ms | 155 ms |
| Scrolling 30 px per frame for 4 s: frame p50 / p95 / max | 3.14 / 14.74 / 58.91 ms | 4.10 / 16.08 / 33.67 ms |
| ...frames over 16.7 ms | 7 of 235 | 20 of 423 |
| Row templates inflated: at load / during the 4 s scroll | 205 / 636 | 205 / 2,319 |
| Append one row: handler time, then longest gap | 140 ms, 163 ms | 116 ms, 139 ms |
| Scroll position after appending one row at the bottom | **0 (top)** | **0 (top)** |
| Resident memory: after load / end of run | 281 / 350 MB | 313 / 447 MB |
| Row views still alive after a forced GC at the end | 1,665 (every one ever created) | 3,658 (every one ever created) |
| Idle CPU, one core | 2.8% | 2.2% |

Answers to the S2 question:

- **p95 under 16.7 ms while streaming: yes** by frame time, in both environments. With the nudge
  the handler adds 7 to 11 ms p95 on top, on a single label that had grown to 6,000 to 11,000
  characters; the two together stay under 16.7 ms at p95, with single updates up to 24 ms.
- **Only the last row re-measured: no.** Stock, *nothing* is re-measured: the label's text grew
  to 16 lines (358 px of layout) in a row still allocated 37 px, clipped at the window edge
  (`out/s2-xvfb/s2-stream-stick.png`). The handler measures a row when it is bound and when its
  width changes, never when its content changes. With the nudge, the other visible rows are
  measured too (50 times each over 300 updates).
- **Stick to the bottom: only by accident, stock.** `ItemsUpdatingScrollMode` is a no-op in the
  handler. The view "stayed at the bottom" stock only because the row never grew. With the nudge
  and a native "follow the adjustment's upper bound" hook it held under Xvfb and did not in the
  real window.
- **Scroll-to-item: partly.** `CollectionView.ScrollTo` landed on the row under Xvfb and three rows
  past it in the real window (row heights are estimated until rows are realised). `ScrollToPosition`
  and `animate` are ignored (the handler calls `ListView.ScrollTo` with no flags), and each jump
  inflates 205 to 308 fresh row templates in one stall of about 160 ms.
- **Scroll smoothness: not at budget.** p95 14.7 ms (Xvfb) and 16.1 ms (real), with frames of 34
  and 59 ms. Each bind builds a new MAUI view tree; nothing is recycled.
- **Memory: grows without bound while scrolling.** Views are never reused, and after a forced
  collection every row view ever created was still reachable. (One forced GC and 1.5 s of main
  loop; a slower release path is possible but was not seen.)
- **Appending a row is the blocker.** Any collection change rebuilds the whole 10,000-item model
  ("for simplicity and correctness", in the handler's own comment): 116 to 140 ms in the handler,
  another 140 to 160 ms stall, and the list jumps to the top. A thread appends events constantly.

Other observations: the list draws GTK's own list background (lighter than `surface`) behind the
rows; the handler prints template errors with `Console.WriteLine`; `Header`/`Footer` are no-ops.

## Fallback: a virtual panel over `ScrollView` (bounded prototype)

`Spike.UI/VirtualListPage.cs`, about 170 lines, cross-platform MAUI only: one tall
`AbsoluteLayout` in a stock `ScrollView`, a pool of row views placed for the visible range plus
300 px, a 60 px estimate for rows not yet measured, a prefix-sum of heights.

| Measurement | Xvfb (Cairo) | Real window (Wayland, GPU) |
|---|---|---|
| Frame time, streaming + stuck to bottom: p50 / p95 / max | 0.57 / 2.36 / 9.98 ms | 0.01 / 0.74 / 9.83 ms |
| Update handler (set text, re-measure, re-place): p50 / p95 / max | 2.34 / 4.23 / 7.05 ms | 1.28 / 2.28 / 2.56 ms |
| ...first 50 updates / last 50 updates, p50 | 0.72 / 3.99 ms (row at 4,900 chars) | 0.67 / 1.88 ms (row at 2,500 chars) |
| Last row height before / after | 37 / 1179 px | 37 / 597 px |
| At the bottom after streaming | 22 px short (one update behind) | yes |
| Jump to row 5000: first visible row | 5000, exactly | 5000, exactly |
| Scrolling 30 px per frame for 4 s: p50 / p95 / max | 2.62 / 3.35 / 6.72 ms | 0.68 / 1.27 / 5.17 ms |
| Frames over 16.7 ms, any phase | 0 | 0 |
| Row views created in the whole run | 37 | 37 |
| Append one row | under 1 ms, scroll position kept | under 1 ms, scroll position kept |
| Resident memory: after load / end | 265 / 286 MB | 293 / 317 MB |

Verdict: **viable.** `ScrollView.Scrolled` fires, `ScrollToAsync` works, and offsets around
600,000 px are positioned correctly. What the prototype shows still needs solving:

- **Scroll extent.** The backend's layout panel reports its natural size from the bounds of its
  arranged *children*, ignoring the layout's own `HeightRequest`. Without help the scroll range
  was 1,358 px instead of 600,278. Workaround used: a transparent 1 px child at the very bottom.
- **Not only the last row is measured.** Every layout pass re-measures all realised rows
  (15 rows, 3,572 to 4,836 measure calls during a stream against 453 to 906 for the last row).
  Cheap at this row count, but it is not what the plan wants; a custom layout manager that
  measures only dirty rows would fix it.
- **The streaming cost grows with the length of the one label** (0.7 ms to 4 ms as it reached
  4,900 characters). The plan's "only the tail block is mutable" design bounds this.
- **Stick-to-bottom lags by one update** when the scroll is requested before GTK has the new
  extent.
- Not attempted: scroll anchoring when estimates above the viewport are replaced by measured
  heights, keyboard navigation, selection across rows, accessibility of off-screen rows.

## S2 against the plan's "if it fails" column

The column says: a Saffron virtual panel over `ScrollView`; if scroll position events are missing
too, a custom-drawn transcript.

- **Take the first fallback.** Scroll position events are present and usable, so the custom-drawn
  transcript (and its selection and accessibility cost) is not needed.
- This affects every list the plan gives to `CollectionView` in section 4 ("Thread, stages, All
  threads, diff lines"). A short, static list would probably be fine in a `CollectionView`
  (inferred; not tested), but anything that appends or streams should not use it on GTK4 at this
  backend version.
- Whether Windows and Mac Catalyst should use the same virtual panel or their stock
  `CollectionView` is not answered here.

---

# Window decorations (follow-up)

Question from the owner: the frames have no title bar (content starts at y = 0), so can Saffron
draw its own window chrome on Linux?

**Verdict: yes.** A hidden widget set as the GTK title bar removes KWin's title bar, the app's
content reaches the top edge, and GTK keeps the shadow, rounded corners and resize borders. Drag,
double-click, the window menu, snapping, resize from all eight edges and corners, and GTK's own
minimise / maximise / close buttons placed inside the MAUI header all worked **with real input
under KWin on X11**. On the owner's **KDE Wayland** desktop everything that can be checked without
touching his pointer was checked and passed; the pointer gestures themselves were **not** tested
there (see "What was not tested").

## How it was tested

| Environment | What it is | Input |
|---|---|---|
| **A. Real desktop**: KDE Plasma 6.6.7, KWin Wayland, the owner's session | App on GTK's Wayland backend. KWin asked over D-Bus (a script reporting frame, client and buffer geometry, minimised, maximise mode, tile). Window captured with Spectacle (active window only). State changes driven from KWin (script) and from the app (GTK's window buttons activated in-process). | **None.** |
| **B. Isolated**: Xvfb 2200x1300 + `kwin_x11` 6.6.7 (compositing on) on a private D-Bus session | App on GTK's X11 backend. Geometry from `xwininfo`, hints from `xprop`. | **Real synthetic pointer and key input** through XTest. |
| **C. Bare Xvfb**, no window manager | As the S1 runs. | None. |

Five modes, chosen with `SPIKE_DECO` (code: `Spike.Linux/Decorations.cs`):

| Mode | What it does |
|---|---|
| `ssd` | Nothing: what the backend does today |
| `empty` | `gtk_window_set_titlebar(hidden box)` **before** the window is shown |
| `late` | The same call **after** the window is shown |
| `headerbar` | A stock `Gtk.HeaderBar` as the title bar |
| `undecorated` | `gtk_window_set_decorated(false)` |

Raw results: `out/deco-real-*/deco-real.json`, `out/deco-x11-*/deco-x11.json`, and the
screenshots named below.

## 1. Can the head reach the `Gtk.Window` and remove the title bar?

**Yes, three routes work; one is recommended.**

The backend creates the `Gtk.Window`, runs the window handler's mappers, shows the window, and
only then raises the public `OnWindowCreated` lifecycle event. A mapper addition on
`WindowHandler.Mapper` runs before the window is realised; the lifecycle event runs after.

| Route | KWin title bar (A) | App content at the top edge | Shadow and rounded corners (A) | Resize borders (B) | Loses |
|---|---|---|---|---|---|
| `ssd` (today) | **28 px, drawn by KWin** | no | KWin's | KWin's own | Nothing, but it is the title bar the frames do not have |
| **`empty`, before show** | **none** (frame = client) | **yes** | **yes**, drawn by GTK (23 px shadow margin) | **all 8** | The title text, and the desktop's own title-bar buttons |
| `late`, after show | none | yes | yes | all 8 | Same. Measured identical to `empty` in A and B; no flash was looked for |
| `headerbar` | none | no: a 50 px GTK strip sits above the content | yes | not tested | 50 px, and it is not the design |
| `undecorated` | none | yes | **no** (buffer = frame, square, no shadow) | **none of 8** | Shadow, rounded corners, resizing by the mouse |

Screenshots (real desktop, A): `out/deco-real-ssd/real-top.png`,
`out/deco-real-empty/real-top.png`, `out/deco-real-headerbar/real-top.png`,
`out/deco-real-undecorated/real-top.png`, full windows as `real-window.png` beside each.

Minimal code (head only):

```csharp
// MauiProgram.cs: runs before the Gtk.Window is shown.
WindowHandler.Mapper.AppendToMapping(nameof(IWindow.Title), (handler, _) =>
{
    var window = handler.PlatformView;                 // Gtk.Window
    if (window.GetTitlebar() != null) return;          // once per window
    var bar = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
    bar.SetVisible(false);
    window.SetTitlebar(bar);                           // GTK switches to client-side decoration; KWin draws none
});
```

## 2. With the title bar gone, what still works?

Mode `empty`. "B" is real input under `kwin_x11`; "A" is the real Wayland desktop without input.

| Behaviour | B: KWin on X11, real input | A: KDE Wayland, no input |
|---|---|---|
| Drag the window by the thread header | **Yes**: dragged 150, 90; window moved 150, 90 | Not tested |
| Drag by the top of the rail, and by the side panel title | **Yes**: moved -60, -40 each | Not tested |
| A control inside the drag region still clicks | **Yes**: Pause tapped; a drag starting on Pause moved the window 0, 0 | Not tested |
| Double-click to maximise, again to restore | **Yes**: 1440x900 to 2200x1300 and back | Not tested as a gesture. The same GTK action works (see buttons) |
| Right-click: the window menu | **Yes**: KWin's menu opened (`out/deco-x11-empty/x11-2-window-menu.png`) | Not tested |
| Resize from all edges and corners | **Yes, all 8**: a 40 px outward drag grew the window by 40 px on each | Not tested with input. GTK reports the window as resizable on all four sides |
| Shadow and rounded corners | Shadow margin 23 px present | **Yes** (`out/deco-real-empty/real-window.png`, `real-corner-bottom-right-4x.png`) |
| Snapping and tiling | **Yes**: dragged to the left screen edge, the window became the left half; dragged out, it returned to its size. Dragging to the top edge maximised it | Tiled from KWin's side: the window took the left half and GTK reported `Tiled, LeftTiled, TopTiled, BottomTiled`; restored to 1440x900 |
| Maximise from KWin | - | **Yes**: 3840x2110, shadow dropped, restored |
| GTK's own buttons: maximise, restore | **Yes**, by clicks | **Yes**, activated in-process: KWin reports maximised, then restored |
| ...minimise | **Yes** (`_NET_WM_STATE_HIDDEN`) | **Yes**: KWin reports `minimized: true` |
| ...close | **Yes**: close request raised, window gone | **Yes**: close request raised, process exited |
| Buttons follow the desktop's button layout | - | They follow GTK's `gtk-decoration-layout` setting, which was `icon:minimize,maximize,close` here (same order as this desktop's KWin). Setting it to `menu:close` in the app left only Close. Whether a changed KDE layout reaches that setting was not tested |

Details that matter:

- **The resize zone is the invisible shadow margin outside the visible edge.** Dragging from 4 px
  outside the edge resized on all 8; dragging from 2 px inside did nothing. That is GTK's normal
  behaviour for client-decorated windows.
- **Dragging is done with two GTK controllers on the header's native widget**, not by wrapping it
  in `Gtk.WindowHandle`: the MAUI widget tree is left alone. They do what `Gtk.WindowHandle`
  does: `gdk_toplevel_begin_move` after an 8 px drag, the `window.toggle-maximized` action on a
  double-click, `gdk_toplevel_show_window_menu` on a right-click. Presses on a child marked
  interactive are left to the child.
- Two oddities, each seen in both B runs, neither investigated: the header's controller received a
  press made at the window's right edge 400 px below the header (the code now checks the press is
  inside the region's own box); and the first click on Maximise right after the window menu was
  dismissed with Escape did nothing, the second worked.

Minimal code for the drag region (full version with the right-click menu: `Decorations.AttachDragRegion`):

```csharp
var drag = Gtk.GestureDrag.New();
drag.SetButton(1);
drag.OnDragUpdate += (gesture, args) =>
{
    if (Math.Abs(args.OffsetX) + Math.Abs(args.OffsetY) < 8) return;
    gesture.GetStartPoint(out double sx, out double sy);
    region.TranslateCoordinates(window, sx, sy, out double wx, out double wy);
    window.GetSurfaceTransform(out double nx, out double ny);
    gesture.SetState(Gtk.EventSequenceState.Claimed);
    ((Gdk.Toplevel)window.GetSurface()!).BeginMove(gesture.GetDevice()!, 1, wx + nx, wy + ny, gesture.GetCurrentEventTime());
};
region.AddController(drag);   // region = the MAUI header's native widget
```

## 3. Window controls inside the MAUI layout, restyled

**Yes to both.** A placeholder MAUI view (`Spike.UI/WindowControlsHost.cs`, an empty `View`) is
mapped by a 10-line handler to `Gtk.WindowControls` and sits in the header's XAML after the
Terminal button. It measured 90 x 30 (three 30 px buttons).

```csharp
public sealed class WindowControlsHandler : GtkViewHandler<WindowControlsHost, Gtk.WindowControls>
{
    public WindowControlsHandler() : base(ViewMapper) { }
    protected override Gtk.WindowControls CreatePlatformView() => Gtk.WindowControls.New(Gtk.PackType.End);
}
```

- **Default look on KDE** (`out/deco-real-empty/real-top.png`,
  `real-controls-default-3x.png`): three white, bordered square buttons with small dark glyphs.
  They do not look like KDE's title-bar buttons. Inside a `Gtk.HeaderBar` the same widget is drawn
  flat with KDE-like chevrons (`out/deco-real-headerbar/real-top.png`), so the theme styles them
  only there.
- **Restyled** with one CSS provider using the design's roles (`Decorations.StyleControls`):
  transparent, `title-ink` glyphs, `surface-raised` on hover, `danger` on hover for Close
  (`out/deco-real-empty-styled/real-controls-styled-3x.png`). Hover colours were not captured.
- The glyphs are the GTK icon theme's. A fully custom look means drawing three icons and binding
  them to the same three window actions, which is no harder.

## 4. X11, Xvfb and GNOME

| Where | Result | Tested? |
|---|---|---|
| X11 with KWin (`kwin_x11`, compositing on) | Everything in section 2, column B. KWin draws no frame (`_NET_FRAME_EXTENTS` absent, `_GTK_FRAME_EXTENTS` 23 on each side) | **Tested**, on Xvfb. A native X11 login session was not |
| Bare Xvfb, no window manager | Content at y = 0, window class `solid-csd`, no shadow margin. The S1 harness runs unchanged (18 of 22 boxes, as before) | **Tested** |
| XWayland on the real desktop | - | Not tested |
| GNOME (Mutter), Wayland or X11 | Expected to work by the same code path: Mutter never draws a title bar for Wayland clients, so client-side decoration is the normal case there, and every GTK4 app relies on these same GTK calls. GNOME's default button layout has only Close, so `Gtk.WindowControls` would show one button | **Not tested.** No GNOME session on this machine |
| Other compositors (Sway, Hyprland, ...) | Tiling compositors usually ignore move and resize requests | Not tested |

## 5. Does KWin still draw its own decoration (a double title bar)?

**No, in any of the four own-decoration modes, on Wayland or X11.** Measured as KWin's frame
geometry against its client geometry: 28 px on top in `ssd`, 0 on every side in `empty`, `late`,
`headerbar` and `undecorated`.

The app makes no KWin-specific setting. Calling `set_titlebar` (or `set_decorated(false)`) is
enough: GTK then tells the compositor it decorates itself. (The mechanism is inferred; the
outcome is measured.) A user's own KWin window rule can force a title bar on any window; that was
not tested and the app cannot prevent it.

## What was not tested

- **Pointer gestures on KDE Wayland**: drag to move, double-click, right-click menu, edge resize,
  drag-to-snap. They passed under KWin on X11 with the same GTK code, and GTK routes them to the
  compositor on Wayland the way every client-decorated GTK4 app does, so they are expected to
  work; expected is not tested. I started to inject input through a virtual pointer and stopped:
  the owner was using the mouse, the injected positions did not land reliably, and a stray click
  on his desktop was not worth it.
- Two-minute manual check for the owner (the window stays for 2 minutes):

  ```bash
  S=/home/gareth/Documents/saffron/spikes/s1-s2-gtk4
  SPIKE_PAGE=shell SPIKE_FIX=1 SPIKE_DECO=empty SPIKE_DECO_STYLE=1 SPIKE_QUIT_MS=0 $S/tools/run-real.sh $S/out/manual
  ```

  Try: drag by the header; double-click it; right-click it; resize from an edge and a corner
  (grab just outside the visible edge); drag to a screen edge; click Pause; use the three buttons.
- Multi-monitor and mixed-scale behaviour, fullscreen, keyboard window shortcuts, a native X11
  session, GNOME, tiling compositors.
- Whether the frames' square 1440x900 outline should have GTK's rounded corners was not a test; it
  is a design question.

## Recommendation

1. Use the `empty` route: a hidden title-bar widget set from a `WindowHandler` mapper addition,
   in `Saffron.Platform` for Linux. Avoid `undecorated`: it loses resizing, the shadow and the
   rounded corners.
2. Make the thread header, the top of the rail and the side panel title drag regions with the two
   controllers above, behind a small platform service (`IWindowChrome`), since Windows and macOS
   need their own implementations.
3. Put `Gtk.WindowControls` (or three custom buttons bound to the same window actions) in the
   header, styled with the design's roles.
4. Keep the server-drawn title bar reachable as a fallback setting, for tiling compositors and for
   users who prefer it.

## For the designer

The frames have no place for minimise, maximise and close. Decisions needed:

1. **Where the three buttons go.** At the right end of the thread header they take 90 px plus a
   12 px gap, pushing Pause, Diff and Terminal left. Which frames without a thread header
   (Workflows, Agents, Settings, ...) get them, and where.
2. **Which side and which buttons.** Windows and KDE put them on the right; macOS on the left
   (where the rail logo is, at 17, 12); GNOME shows only Close by default. Follow each desktop, or
   fix one layout.
3. **Their look.** GTK's glyphs recoloured (as in the styled screenshot), or Saffron's own icons.
   Hover and pressed states, and the Close hover colour.
4. **The drag area.** Which parts of each frame move the window, given that buttons, the title
   and the branch pill sit in the header. A double-click on the header maximises.
5. **Window outline.** Corner radius (GTK rounds the corners; the frames are square), shadow, and
   the 1 px edge against a dark desktop. Maximised and tiled windows have square corners.
6. **The window title.** There is no visible title any more; the task switcher still shows the
   window's title text, so it still needs a rule (thread name, project, app name).

# S6: restyled stock controls (Button, Entry, Editor)

Question (plan section 15): can stock `Button`, `Entry` and `Editor` lose their native chrome on
GTK4 and still behave as native controls?

| Control | Verdict |
|---|---|
| **Button** | **Pass for text buttons; stock `Button` cannot do the rest.** All GTK chrome goes with one stylesheet; hover, pressed, focused and disabled draw the expected colours (to within one level in 255); Tab, Space, Enter, role and name are kept. But most buttons in the frames are not text-only (Send is an icon, Diff has a key cap, the chips have a chevron) and stock MAUI `Button` has no content. A 45-line native-button-with-MAUI-content handler covers them with the same behaviour. **No composed fallback is needed.** |
| **Entry** | **Pass, with two small additions.** Border, radius, padding, placeholder, caret, selection and the 2 px focus ring all draw as specified. `Completed` needs one line of wiring. GTK's built-in compose input works. |
| **Editor** | **Pass, with a platform helper.** Chrome removed, Enter / Shift+Enter / Ctrl+Enter and the clipboard and undo chords work, it grows a line at a time to a maximum and then scrolls. Three things had to be fixed natively: Tab was trapped, auto-size missed pastes, and the view stayed scrolled after growing. The placeholder is a composed overlay. |
| **Geometry** | **5 of 7 within tolerance.** The two misses are 1 px, both from GTK rounding each text run up to a whole pixel of width. |

## How it was tested

- **Only in the isolated setup**: Xvfb + `kwin_x11` on a private D-Bus session, synthetic input
  through XTest (`tools/drive_s6.py`). **No real window was opened and no input of any kind went
  to the owner's desktop.**
- Colours: pixels sampled from captures and compared with the value computed from the roles.
- Behaviour: the app logs clicks, focus, text, `Completed`, sends and sizes; the driver reads the log.
- Accessibility: the AT-SPI tree read with `gi.repository.Atspi` inside the same isolated session
  (`tools/a11y_dump.py`, run with `GTK_A11Y=atspi`).
- Page: `Spike.UI/S6Page.cs`. Chrome: `Spike.Linux/S6Chrome.cs` (stylesheet as loaded:
  `out/s6-x11/s6.css`). Results: `out/s6-x11/s6.json`, `out/s6-a11y/a11y.json`, captures beside them.
- The frames define **no hover, pressed, focused or disabled states**. The spike used placeholders
  built from the roles (hover: 8% of `title-ink` mixed in; pressed: 16%; disabled: 50% opacity;
  focus: the plan's `FocusRing`, 2 px of `accent` at 35%). They prove the mechanism, not the design.

```bash
SPIKE_PAGE=s6 SPIKE_FIX=1 SCREEN_W=1700 SCREEN_H=1100 WM=kwin_x11 \
  $S/tools/run-headless.sh $S/out/s6-x11 python3 $S/tools/drive_s6.py $S/out/s6-x11
GTK_A11Y=atspi SPIKE_PAGE=s6 SPIKE_FIX=1 $S/tools/run-headless.sh $S/out/s6-a11y python3 $S/tools/a11y_dump.py $S/out/s6-a11y
python3 $S/tools/compare_s6.py /home/gareth/Documents/saffron/docs/design/reference $S/out/s6-x11/geometry.json
```

## 1. Button

**Chrome removal: complete.** With the stylesheet, `Gtk.Button` measures exactly the design's
box: Pause 64 x 33, Send 30 x 30, chips 28 high. Without it the same buttons are 40 x 19 with the
theme's look. `all: unset` is not usable: it also drops the font MAUI sets on the widget, so each
property is named.

| Variant (frame) | Rest | Hover: measured / expected | Pressed: measured / expected | Click |
|---|---|---|---|---|
| Raised, "Pause" (stock `Button`) | `#3e4451` | `#4a505d` / `#4a505d` | `#565c69` / `#565c69` | fires |
| Ghost, text only (stock `Button`) | `#282c34` | `#363a42` / `#363a42` | `#444850` / `#444850` | fires |
| Chip, "developer" + chevron (content button) | `#21252b` | `#2f333a` / `#30343a` | `#3e4248` / `#3e4249` | fires |
| Primary, Send icon (content button) | `#4874c8` | `#5a82ce` / `#5a82ce` | `#3f66b0` / `#3f66b0` | fires |
| Raised, disabled | `#333843` (50% over surface: `#333842`) | unchanged | - | does not fire |

- **The 200 ms transition is gone**: the hover colour is already final 50 ms after the pointer
  enters (`transition: none` in the stylesheet beats the backend's per-widget rule).
- **Focus ring**: after Tab, the two pixels outside the button's edge are `#3c5a75`, which is
  `accent` at 35% over the surface exactly; the third pixel is background. Drawn with
  `box-shadow: 0 0 0 2px`, on `:focus-visible` (keyboard focus only).
- **Tab order** follows the tree and wraps: entry, composer, developer, sonnet, Ask before edits,
  Send, Pause, Whole thread, Diff, entry. The disabled button is skipped. Shift+Tab goes back.
- **Space and Enter** both raise `Clicked` on a focused stock button; Space on the focused Send
  (content button) too.
- **Accessibility** (AT-SPI): every button has role `button` and is focusable; the disabled one is
  not sensitive. Names come from the text: "Pause", "Commit", "Whole thread", "developer",
  "sonnet", "Ask before edits", and "Diff Ctrl D" for the content button with a key cap.
  **The icon-only Send had no name**: the backend maps `SemanticProperties.Description` to the
  accessible *description*. After setting GTK's accessible `label` from it, Send reads
  name "Send".

**What stock `Button` cannot do.** MAUI's `Button` is text plus an image, and the GTK4 handler
does not wire the image. Of the frames' buttons only Pause, Commit, Open PR and the two segment
buttons are text-only. The rest need content. The spike's `ContentButton` (a `ContentView` with a
`Clicked` event, mapped to a `Gtk.Button` whose child is the content's native widget) kept every
behaviour above: same stylesheet classes, same states, Tab, Space, role, name.

```csharp
public sealed class ContentButtonHandler : GtkViewHandler<ContentButton, Gtk.Button>
{
    protected override Gtk.Button CreatePlatformView() => Gtk.Button.New();

    static void MapContent(ContentButtonHandler handler, ContentButton view)
    {
        var child = (Gtk.Widget)((IView)view.Content).ToPlatform(handler.MauiContext!);
        child.SetHalign(Gtk.Align.Center);          // GTK centres the face inside padding and min-size
        child.SetValign(Gtk.Align.Center);
        handler.PlatformView.SetChild(child);
    }

    public override Size GetDesiredSize(double w, double h)
    {   // size the child to the MAUI content; GTK adds CSS padding, border and min-size
        var size = ((IView)VirtualView.Content).Measure(double.PositiveInfinity, double.PositiveInfinity);
        PlatformView.GetChild()!.SetSizeRequest((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height));
        return base.GetDesiredSize(w, h);
    }
}
```

```css
button.sf {                       /* class added by a mapper from an attached property */
  min-width: 0; min-height: 0; margin: 0; padding: 6px 12px;
  border: 1px solid BORDER; border-radius: 8px;
  background-image: none; background-color: RAISED; color: INK;
  box-shadow: none; text-shadow: none; outline: none; -gtk-icon-shadow: none;
  transition: none;
}
button.sf > label { line-height: 1.11538; }         /* 1.45 / 1.3, as in S1 */
button.sf.raised:hover { background-color: mix(RAISED, INK, 0.08); }
button.sf.primary { border: none; padding: 0; min-width: 30px; min-height: 30px; background-color: PRIMARY; }
button.sf:focus-visible { box-shadow: 0 0 0 2px alpha(ACCENT, 0.35); }
button.sf:disabled { opacity: 0.5; }
```

## 2. Entry

The bordered field from the Providers and Connections frames (Geist Mono 12, padding 8 10,
radius 8, `surface-alt`). Capture: `out/s6-x11/s6-entry-selection.png`.

| Item | Result | Evidence |
|---|---|---|
| No native frame; design border, radius, padding | **Yes** | Box 355 x 34, the reference's exact size (40 high until the hidden icon slot's minimum size was zeroed) |
| Placeholder colour | **Yes** | Brightest placeholder pixel `#9da5b4` = `text-secondary` |
| Caret colour | Set with `caret-color`; not sampled | - |
| Selection colour (`SelectionBg`, accent 28%) | **Yes** | Fill `#334c62` = accent at 28% over `surface-alt`, exactly |
| Focus ring, 2 px accent at 35% | **Yes** | Border pixel `#61afef`; two pixels outside `#3c5a75`; third is background |
| Typing | **Yes** | "abc" arrives in `Entry.Text` |
| Compose input | **Yes, GTK's built-in method** | Ctrl+Shift+U, `e9`, space gave "abcé". A real input method (IBus, Fcitx) was **not** tested |
| `Completed` on Enter | **No, stock. Yes, with one line** | The handler never connects `GtkEntry::activate`. After connecting it: `completed entry:field text=abcé` |
| `CursorPosition` / `SelectionLength` | **Not reported back** | With everything selected MAUI still reads 0 and 0 |
| Accessible name | **None** | Role `text`, editable, focusable, name empty: the placeholder is not used as a name |

```csharp
EntryHandler.Mapper.AppendToMapping("Completed", (handler, _) =>
    handler.PlatformView.OnActivate += (_, _) => handler.VirtualView?.Completed());   // once per widget
```

```css
entry.sf { min-width: 0; min-height: 0; padding: 8px 10px; border: 1px solid BORDER; border-radius: 8px;
           background-image: none; background-color: SURFACE_ALT; color: INK; caret-color: ACCENT;
           box-shadow: none; outline: none; transition: none; }
entry.sf > text { min-height: 0; padding: 0; margin: 0; }
entry.sf > image { min-height: 0; min-width: 0; padding: 0; margin: 0; }   /* the empty icon slot is 22 px tall */
entry.sf > text > placeholder { color: SECONDARY; opacity: 1; }
entry.sf > text > selection { background-color: alpha(ACCENT, 0.28); color: INK; }
entry.sf:focus-within { border-color: ACCENT; box-shadow: 0 0 0 2px alpha(ACCENT, 0.35); }
```

## 3. Editor: the composer

A `ScrollView` holding the `Editor`, a placeholder `Label` over it, the chips and Send below, in
a `Border` placed where the Main frame has the composer. Captures:
`out/s6-x11/crop-composer-two-lines.png`, `crop-composer-pasted.png`, `crop-composer-at-max.png`.

| Item | Result | Evidence |
|---|---|---|
| Chrome removed | **Yes** | Transparent text view, no frame; selection `#334c62` as specified |
| Placeholder | **Composed overlay** | The backend has none. A `Label` in the same grid cell, input-transparent, shown while the text is empty: visible at rest, hidden after the first character |
| Enter sends | **Yes** | `SEND text=a`; the text is unchanged (no newline) |
| Shift+Enter inserts a newline | **Yes** | Text `ab\nc` |
| Ctrl+Enter | **Seen, with the modifier** | `SEND (Ctrl+Enter)`; what it does is the app's choice |
| Ctrl+A, Ctrl+C, Ctrl+V | **Yes** | "hello" became "hellohello" |
| Ctrl+X, then Ctrl+V | **Yes** | Empty, then "hellohello" again |
| Ctrl+Z, Ctrl+Shift+Z | **Work, coarsely** | One Ctrl+Z removed the paste *and* the typing before it ("hellohello" to empty); redo restored both. Not investigated |
| Paste of three lines | **Yes** | Text has both newlines; box grew to three lines, shown from the top |
| Tab leaves the composer | **No, stock. Yes after `SetAcceptsTab(false)`** | Stock: every Tab press typed a tab character and focus never left the composer |

**Auto-size, precisely.** Line pitch is 20 px (the frame's is 20.3: GTK uses whole pixels).

| Lines | ScrollView height | Composer box height | Scroll value / extent / page |
|---|---|---|---|
| 1 | 22 | 86.3 | 0 / 20 / 20 |
| 2 | 42 | 106 | 0 / 40 / 40 |
| 3 | 62 | 126 | 0 / 60 / 60 |
| 4 | 82 | 146 | 0 / 80 / 80 |
| 5 | 102 | 166 | 0 / 100 / 100 |
| 6 | 122 | 186 | 0 / 120 / 120 |
| 7 | 123 (the maximum, 123.8) | 187.8 | 18 / 140 / 120 |
| 8 | 123 | 187.8 | 38 / 160 / 121 |
| 9 | 123 | 187.8 | 58 / 180 / 121 |

- **The row does re-measure as the text grows**: the composer box grows by one line per line and
  the thread area above gives up the space, up to six lines; from the seventh the box stays and
  the text scrolls with the caret in view. After the text is cleared it returns to one line.
- **Cost per keystroke** (Xvfb, software rendering): the resize handler takes 0.01 ms p50,
  0.03 ms p95 (max 0.18); the frame that follows takes 1.0 to 1.1 ms p50, 1.4 to 1.7 ms p95
  (max 9.9); key press to end of paint is 7 to 9 ms p50, 13 to 17 ms p95, which is the wait for
  the next 60 Hz frame. Same figures at 44 characters on one line and at 540 characters over 12
  lines. The larger maxima in the JSON (280 to 920 ms) are the driver's pauses between phases.
- **What it took to get there.** Three stock behaviours were wrong and are in
  `out/s6-x11-maui-autosize/` (the MAUI-only attempt) for comparison:
  1. MAUI's `ScrollView` does not size to its content on GTK4, and `Editor.AutoSize` alone does
     nothing useful, so something has to set the height.
  2. Measuring the `Editor` inside `TextChanged` works for typing but **misses a multi-line
     paste** (the text view lays it out later): the box stayed one line high with three lines in it.
  3. When a newline is typed, GTK scrolls to the caret *before* the box grows, and stays there:
     **two lines showed as one line with the first scrolled away** and an empty line below.

  The working version measures in `TextChanged`, again on each of the next three frames, and
  resets the scroll position to the top whenever everything fits. It is about 25 lines and it
  needs the native scroll adjustment, so it belongs in `Saffron.Platform`.
- The scroll bar that appears at the maximum is the theme's light thumb; it needs styling.

```csharp
// Editor fixes, once per widget (Saffron.Platform, Linux)
textView.SetAcceptsTab(false);                       // Tab moves focus
textView.SetValign(Gtk.Align.Fill);                  // stock handler's valign=start ignores the arranged height
var keys = Gtk.EventControllerKey.New();
keys.SetPropagationPhase(Gtk.PropagationPhase.Capture);
keys.OnKeyPressed += (_, e) =>
{
    bool enter = e.Keyval is 0xff0d or 0xff8d;
    if (enter && !e.State.HasFlag(Gdk.ModifierType.ShiftMask)) { Send(); return true; }   // swallow: no newline
    return false;
};
textView.AddController(keys);
```

## 4. Geometry against the current reference

Against `docs/design/reference/Main.geometry.json` and `Providers.geometry.json` as they are now
(after the top-bar re-export). Tolerance 0.5 px, and 1 px on height. The composer is laid out at
the frame's position, so position is compared for its parts; Pause and the field are compared by
size. Table: `out/s6-x11/geometry-compare.md`.

| control | reference x, y, w, h | app (GTK) x, y, w, h | delta | verdict |
|---|---|---|---|---|
| Composer text input | 343, 810.5, 638, 22.5 | 343, 810.7, 638, 22 | +0, +0.2, +0, -0.5 | ok |
| Chip: developer | 343, 844.5, 92, 27.5 | 343, 844, 92, 28 | +0, -0.5, +0, +0.5 | ok |
| Chip: sonnet (mono) | 443, 844.5, 79, 27.5 | 443, 844, 80, 28 | +0, -0.5, +1, +0.5 | FAIL |
| Chip: Ask before edits | 530, 844.5, 127.5, 27.5 | 531, 844, 128, 28 | +1, -0.5, +0.5, +0.5 | FAIL |
| Primary: Send | 951, 843, 30, 30 | 951, 843, 30, 30 | +0, +0, +0, +0 | ok |
| Raised: Pause (size only) | -, -, 63.5, 33 | -, -, 64, 33 | -, -, +0.5, +0 | ok |
| Field: bordered input (size only) | -, -, 355, 34 | -, -, 355, 34 | -, -, +0, +0 | ok |

- The two failures are one cause: GTK reports each text run's width rounded up to a whole pixel.
  "sonnet" is 43.2 px in the browser and 44 here, so that chip is 80 wide, not 79.2, and the chip
  after it starts 1 px later. Up to 1 px per text run accumulates along a row of buttons.
- **A backend bug found here affects S1 as well**: in a `Border` with a stroke, the content sits
  one stroke width too far right and down (MAUI insets by stroke + padding, then GTK's CSS border
  insets again). Before the fix the composer's content was at 344, 811.7 and Send at 952; after,
  343, 810.7 and 951. The fix is five lines in the `Border` handler subclass
  (`SizedBorderHandler.PlatformArrange`). S1's bordered elements (Pause, Diff, Terminal, key caps)
  had their text 1 px off for this reason; it did not show in S1's tables.

## 5. Where the fallback would be needed, and what it would cost

The plan's fallback for S6 is "composed controls and a GTK key controller in `Saffron.Platform`".

- **The key controller is needed and is cheap**: about 15 lines, shown above. MAUI has no key API
  and `Editor.Completed` / `Entry.Completed` do not fire on GTK4.
- **Composed controls are not needed on GTK4.** Nothing here failed in a way that a `Border` +
  `Label` button would fix. The content button is a native `Gtk.Button`, not a composed one.
- For scale, had it been needed: a composed button gets none of focusability, the focus ring,
  Space/Enter activation, the pressed state, the disabled state, or the accessible role and name
  for free. Each is a few lines on GTK, and each has to be redone and tested on Windows and macOS.
  That is six behaviours per control per platform, against one stylesheet and one handler here.
- The placeholder overlay for `Editor` is the one composed piece, and it is three lines of XAML.

## What the production correction layer needs (Linux)

1. **One application stylesheet** generated from the tokens (`out/s6-x11/s6.css` is the
   shape), loaded for the display at application priority or above, with `transition: none`.
   Control variants as CSS classes, set by a mapper from an attached property. No per-widget CSS.
2. **`ContentButton` and its handler**, for every button that is not text-only.
3. **Entry**: connect `activate` to `Completed`; zero the icon slot's minimum size; an accessible
   name; read the selection natively if the app needs it.
4. **Editor**: `SetAcceptsTab(false)`, `valign` fill, the key controller, the auto-size helper,
   the placeholder overlay, an accessible name, scroll-bar styling.
5. **Accessible names**: map `SemanticProperties.Description` to GTK's accessible `label` for
   controls without text. The spike calls `gtk_accessible_update_property` directly; GirCore 0.8.1
   has no public wrapper and the backend itself uses reflection for it.
6. **The `Border` stroke offset fix**, which the S1 correction layer being ported does not have.
7. Text styles on native labels: line height by the same 1.45 / 1.3 factor, in the stylesheet.

## Not tested

- A real input method (IBus, Fcitx); right-to-left text; the caret colour by pixel.
- Wayland: everything here ran on GTK's X11 backend. GTK's CSS and widgets are the same on both;
  clipboard and input-method plumbing differ.
- Light and flexoki themes (the stylesheet is built from roles, so only the values change).
- Windows and Mac Catalyst: S6's question is "on all three"; this answers GTK4 only.
- Screen-reader behaviour beyond the AT-SPI tree's roles, names and states.

# Backend bugs and missing handlers hit

Against `Microsoft.Maui.Platforms.Linux.Gtk4` 0.1.0-preview.16.26575.3. "Measured" means seen in
this spike; the cause column is from reading the source at `8f53402`.

| # | Area | Behaviour (measured) | Cause (read) | Workaround |
|---|---|---|---|---|
| 1 | Border | `WidthRequest`/`HeightRequest` ignored | `GetDesiredSize` returns the content measure only | Handler subclass |
| 2 | Border | Stroke thickness whole pixels; dash array ignored | `(int)` cast; dash mapper is a no-op | CSS override; shape for exact dashes |
| 3 | All views | Arranged width/height truncated to whole pixels | `(int)rect.Width` in `PlatformArrange` | None |
| 4 | Label | `LineBreakMode`, `MaxLines`, `TextTransform` ignored | Not in the mapper | Mapper addition (not `MaxLines`) |
| 5 | Label | `LineHeight` 1.3x too large for Geist | CSS `line-height` number maps to a Pango factor on font line height | Divide by 1.3 |
| 6 | Label | Tracked wrapping label wraps at its own natural width | Not investigated | `NoWrap` |
| 7 | Label spans | Alias as `font_family`; size and spacing in points; bold only | `BuildPangoMarkup` | Replacement mapping |
| 8 | Fonts | Alias for a Bold static TTF renders Regular | Family from name id 1, no weight | `FontAttributes.Bold` |
| 9 | Path | Geometry unscaled; `ArcSegment` drawn as a line | `MapAspect` empty; "simplified arc" | Attached properties |
| 10 | BoxView | Fractional height truncated; `CornerRadius` not drawn (read only) | Cairo rectangle fill | `Border` or shape |
| 11 | All views | 200 ms CSS transition on every widget | `ApplyTransitionCss` | CSS override (not done) |
| 12 | All views | Frame clock ticks continuously; 2 to 3% of a core when idle | Allocation observers use tick callbacks | None |
| 13 | CollectionView | Row not re-measured on content change | Measured at bind and on width change only | Native nudge (unreliable) |
| 14 | CollectionView | Any collection change reloads the model; scroll resets to top | Full `MapItemsSource` on change | None |
| 15 | CollectionView | No recycling; row views not released | New view tree per bind | None |
| 16 | CollectionView | `ItemsUpdatingScrollMode`, `ScrollToPosition`, `animate`, header, footer ignored | No-op mappers | None |
| 17 | Layout in ScrollView | Scroll extent ignores the layout's `HeightRequest` | Natural size from child bounds | Sentinel child |
| 18 | Editor | `HeightRequest` not applied to the native view; no key events; `Completed` never fires | `valign=start`; no key controller | Native key controller |
| 19 | Entry | `Completed` did not fire on Enter | Not investigated | Native key controller |
| 20 | Window | No way to configure the `Gtk.Window` before it is shown, other than a mapper addition | `OnWindowCreated` is raised after `Show()` | `WindowHandler.Mapper.AppendToMapping` |
| 21 | Input | A controller on the header's native widget received a press made outside the header's box | Not investigated | Bounds check |
| 22 | Border | With a stroke, content is one stroke width too far right and down | MAUI insets by the stroke and GTK's CSS border insets again | Arrange the content at minus the stroke |
| 23 | Button | No content, and `ImageSource` is not wired: only text buttons | `MapImageSource` is empty | `ContentButton` handler |
| 24 | Entry | `Completed` never fires; `CursorPosition`/`SelectionLength` are not reported back; an empty icon slot adds 6 px of height | `activate` is not connected | One line; CSS |
| 25 | Editor | Tab types a tab and traps focus; a multi-line paste is not measured in `TextChanged`; the view stays scrolled after it grows | GTK defaults; lazy text layout | `SetAcceptsTab(false)`; re-measure over the next frames; reset the scroll |
| 26 | Accessibility | `SemanticProperties.Description` becomes the accessible description, not the name; Entry and Editor have no name | `MapSemantics` | Set GTK's accessible `label` |
| 27 | ScrollView | Does not size to its content | `GetDesiredSize` reports at most 50 px | Set the height in code |
| 28 | Accessibility | Every layout, content view and border is a widget of the `generic` role, which GTK 4 (following ARIA) will not name, so a description never reaches a screen reader. Added after the spike, by feature 0002 (AC-24) | The backend creates plain containers and never sets `accessible-role` | Set the `group` role before the widget is realised; set GTK's accessible `label`, and reset it when the description is cleared |

None of these was reported upstream.

# Measured against the plan's performance budgets (section 6)

Not S2's question, but measured on the way. All before any product code exists.

| Budget | Measured |
|---|---|
| Cold start to interactive window, 1.0 s on Linux | 0.92 to 0.99 s to the first laid-out frame of the shell page |
| Memory, idle with one thread open, 250 MB resident | 265 MB (Xvfb) and 293 MB (real) for the fallback list at load; 281 and 313 MB for `CollectionView` |
| Idle, 0% CPU, no polling timers | 2.2 to 2.8% of one core, measured on the S2 page |

# Side effects outside this folder

- `dotnet new install` added the GTK4 template to the user's .NET template hive
  (`dotnet new uninstall Microsoft.Maui.Platforms.Linux.Gtk4.Templates` removes it).
- NuGet packages were restored into `~/.nuget/packages`.
- Five windows appeared briefly on the desktop for the real-session runs (two S2 runs, about 35 s
  and 20 s, and three cold starts of about 1.5 s).
- For the window-decoration follow-up: seven more short windows (a few seconds each), each of which
  **took keyboard focus** so Spectacle could capture it; focus was handed back to the previous
  window afterwards. One was maximised, tiled left and minimised for under a second each. Small
  KWin scripts were loaded and unloaded over D-Bus (their output is in the user journal, tagged
  `SPIKEKWIN`). During an abandoned attempt at synthetic input, **the mouse cursor was moved several
  times** through a temporary `/dev/uinput` device; no button was pressed, and the code was
  removed.
- Static analysis (Semgrep): NOT RUN. This is throwaway spike code.
- Nothing was committed. `bin/` and `obj/` are ignored by `.gitignore` in this folder.

# For the owner

1. **`⌘` in the key caps.** It is not in Geist Mono, so every platform draws it from a
   different fallback font and the header buttons move by 5 px per key cap. A design decision is
   needed: bundle a font that has it, draw it as an icon, or show `Ctrl` on Linux and Windows.
2. **The 0.5 px gate and whole-pixel sizes.** Decide between whole-pixel line boxes on GTK4,
   a 1 px height tolerance on Linux, or patching the backend to round.
3. **Accept a GTK4 correction layer** of roughly the size shown here as part of slice 1, and
   decide whether to report the 19 items upstream to `dotnet/maui-labs`.
4. **S2: the thread view should be the virtual panel, not `CollectionView`,** at least on GTK4.
   Whether Windows and macOS share it is open.
5. **Budgets.** Cold start, idle CPU and idle memory are at or over the proposed budgets with an
   empty app. The 16.7 ms frame budget assumes 60 Hz and this display runs faster.
6. **Own window chrome is feasible** (section "Window decorations"). It needs a two-minute manual
   check of the pointer gestures on the Wayland desktop, and six decisions from the designer.
7. **S6 passes on GTK4 with native controls** (section "S6"). Needs from the owner or designer:
   hover, pressed, focused and disabled states for buttons and fields (the frames have none);
   whether a 1 px **width** tolerance per text run is acceptable on Linux, as for height; and
   what Ctrl+Enter does in the composer.
8. **R-001** stays open but is not escalated by S1: the experimental backend can draw the shell,
   with the caveats above.
