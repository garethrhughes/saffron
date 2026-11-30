# 0001 — Architecture plan

**Date:** 2026-11-30
**Status:** Accepted (Gareth Hughes, 2026-11-30: "Approved")
**Author:** Architect Agent
**Related ADRs:** builds on [0001](../decisions/0001-switch-skillset-to-dotnet.md) and
[0002](../decisions/0002-maui-desktop-shell.md); produced ADRs 0003 to 0017, indexed in
[docs/decisions/README.md](../decisions/README.md).
**Privacy:** PIA [docs/privacy/0001-architecture-plan.md](../privacy/0001-architecture-plan.md)
**Owner's answers:** D-1 to D-3 and D-5 to D-11 answered on 2026-11-30 and recorded under
[Decisions](#decisions). D-4 is open until spike S3. The plan was approved on 2026-11-30.

**After approval:** this document is kept as approved. Where it says something is not yet
written or fixed (the ADR list, "Risks to raise", the stale instructions in section 13), the
[decision records](../decisions/README.md), the [risk register](../risk-register.md) and
`AGENTS.md` are the current state. Section 5 predates `docs/design/reference/`: the references
are 2x renders with geometry files, described in that folder's README, and the 0.5 px tolerance
is fixed after spike S9 ([ADR 0015](../decisions/0015-design-fidelity.md)).

How to read the evidence marks in this document:

- **[read]** taken from a file in this repository.
- **[verified]** checked on 2026-11-30 against the page named beside it.
- **[inferred]** my reasoning from what was read; no source states it.
- **[unverified]** I could not confirm it. Nothing may rest on it until its spike passes.

I had no shell. Nothing here was built or run. Every capability claim about the GTK4 backend,
the Claude Code CLI or Mac Catalyst is either cited or carried as a spike.

## Problem Statement

Saffron has a design handoff and two decisions (C#, .NET MAUI with the experimental GTK4 backend on
Linux) and no code. `AGENTS.md` leaves six decisions open (renderer and state, store, agent
runtime, secrets, process boundaries, packaging) and six items "proposed, not settled". Until they
are answered no slice can start, and three of them carry risk that could invalidate work built on
top: whether native MAUI on GTK4 can draw the design, how an agent run is driven from .NET, and
whether a Mac Catalyst app may spawn processes. The owner also wants the `create-feature` cycle
to run inside Saffron as soon as possible, so the workflow model has to be checked against it
before the engine is built, not after.

The owner's steer (2026-11-30) is a constraint on every answer: native MAUI, no Blazor; exact
design fidelity; performance as a first-class requirement; and a list of instructions left stale
by the TypeScript to .NET switch.

## Proposed Solution

### 1. Summary of decisions

| Open decision (`AGENTS.md`) | Decision |
|---|---|
| Renderer and state | Native MAUI XAML with compiled bindings, `CommunityToolkit.Mvvm`, one window, no Shell, no web view anywhere. View models project an append-only event log. |
| Store and location | SQLite (`Microsoft.Data.Sqlite`, WAL) in the OS app-data folder for threads, events, drafts, snapshots and settings. Agents, skills, workflows, schedules and connections are files under `.saffron/` (project) and `~/.saffron/` (everywhere); the owner confirmed this (D-2). |
| Agent runtime | An agent-turn provider interface. First adapter drives the Claude Code CLI as a child process over streamed JSON (D-3: yes). The **subscription token** from `claude setup-token` is the first credential, so the CLI runs without `--bare`; the Console API key path (`--bare`) is second (D-1). A later adapter uses the official `Anthropic` C# SDK with a Saffron-owned tool loop. Gated by spike S3; D-4 is open. |
| Secrets | A Saffron `ISecretStore` with one implementation per OS: macOS Keychain, Windows Credential Manager, Linux Secret Service (libsecret). No plaintext fallback, ever. |
| Process boundaries | Engine runs in the app process in UI-free assemblies. Child processes: one per agent run, `git`, shells, MCP servers, and a small `saffron-bridge` helper. UI assemblies reference `Saffron.Contracts` only, enforced by the build. |
| Packaging and updates | Self-contained builds from GitHub Actions to GitHub Releases: AppImage and `.deb` on Linux, unpackaged installer on Windows, `.dmg` on macOS. Update check against GitHub Releases behind `IUpdateService`; Velopack if spike S8 passes. Unsigned at first. |

| Proposed item (`AGENTS.md`) | Position |
|---|---|
| The app runs git itself; finishing a workflow never commits | **Accept, amended.** Git is run by the app, never the agent. Nothing is committed, pushed or opened as a PR without the user approving it. A workflow may contain a `publish` block that always parks at `needs_you` (D-5: yes; an `auto` setting is not approved). |
| A cap on running threads with a Queued state | **Accept.** Default 2. `needs_you` releases its slot; an answered thread resumes at once. |
| A thread takes a copy of its workflow | **Accept, widened.** The copy includes the agents and skills the workflow uses. |
| Thread states and event kinds | **Accept the seven states.** Add `needs_you` reasons and seven event kinds the Stages view needs. |
| Terminal: PTY from .NET | **Accept.** Native view, no web view. Command tabs are a native ANSI log view; the interactive shell tab is built after spike S7. |
| Workflow definition format | **Accept as the base, extended** with `gate`, `run`, `publish`, step `id`, `with`, `context` and `call`. Without them `create-feature` cannot be expressed. |

### 2. What I checked outside the repository

| Fact | Status |
|---|---|
| The GTK4 backend is experimental, unsupported, ships as `Microsoft.Maui.Platforms.Linux.Gtk4` (+ `.Essentials`, `.BlazorWebView`, `.Templates`), source in `dotnet/maui-labs/platforms/Linux.Gtk4` | [verified] learn.microsoft.com linux-gtk4 page; maui-labs README |
| Linux is a **separate head project** (`dotnet new maui-linux-gtk4`), not a `-linux` TFM. The `maui` workload is not supported on Linux | [verified] `platforms/Linux.Gtk4/README.md` |
| The backend's README names **.NET SDK 11.0.100** and GTK **4.12+**; templates target `net11.0`; a `net10.0` compatibility lane is kept | [verified] same README. The Learn page still says ".NET SDK 10.0+" |
| Controls present on GTK4: Label, Button, Entry, Editor, CheckBox, Switch, Image, BoxView, Picker, CollectionView (virtualised on `Gtk.ListView`), ScrollView, Border, Grid/Stack/Flex/Absolute layouts, shapes (Path, Rectangle, Ellipse, Line, Polygon, Polyline), GraphicsView (Cairo), WebView (WebKitGTK), Shell, MenuBar, ContextFlyout, ToolTip | [verified] same README |
| FormattedText on GTK4 uses Pango markup: span colours, fonts, sizes, bold/italic, underline, character spacing. Embedded fonts register through fontconfig/Pango | [verified] same README |
| Gestures on GTK4: Tap, Pan, Swipe, Pinch, Pointer. Visual states Normal, PointerOver, Pressed, Disabled, Focused | [verified] same README |
| GTK4 Essentials "done" list includes Clipboard, FilePicker, FileSystem, Launcher, Preferences, SecureStorage (via `secret-tool`, never plaintext). No FolderPicker, notifications or tray are mentioned | [verified] same README |
| Border dash/cap/join are wired as **CSS no-ops** on GTK4 | [verified] `docs/handler-audit-status.md`, audit dated 2026-02-18, so it may have moved since |
| Entry `ReturnType` is a no-op; Editor placeholder overlay not implemented; spell check no-op; Enter/Shift+Enter handling and Editor auto-size are not covered | [verified] `docs/p1-text-input-parity.md` (undated) |
| Not documented for GTK4 either way: Border corner radius, `LineBreakMode` truncation, `TextTransform`, `MaxLines`, label text selection, `ScrollView.ScrollToAsync`, `CollectionView.ScrollTo` and uneven rows, keyboard accelerators, raw key events, drag and drop, title bar, SkiaSharp views, NativeAOT, HybridWebView | [unverified] each is in spike S1, S2 or S6 |
| AppImage packaging exists for the GTK4 head: `dotnet publish -r linux-x64 --self-contained -p:CreateAppImage=true`; GTK stays a system dependency; `.deb` and Flatpak docs exist | [verified] `docs/appimage-packaging.md`; directory listing |
| maui-labs also carries DevFlow (runtime automation and inspection, with a GTK agent package) and experimental macOS AppKit and WPF backends | [verified] maui-labs README. DevFlow's screenshot capability is [unverified] |
| There is an **official** C# SDK: NuGet `Anthropic` 13.14.0, .NET Standard 2.0+, `IAsyncEnumerable` streaming, `IChatClient` integration, `ApiKey` or `AuthToken`, Apache-2.0, separate `Anthropic.Bedrock` package | [verified] platform.claude.com SDK overview and C# SDK page; github.com/anthropics/anthropic-sdk-csharp |
| The C# SDK is a Messages API client: "You write the tool loop yourself, or let the client SDK's beta tool runner drive it". Whether the C# package has the tool runner is not stated | [verified] Agent SDK overview for the quote; tool runner in C# [unverified] |
| The **Claude Agent SDK** ships for Python and TypeScript only. For other languages the documented route is to run the CLI as a subprocess with `-p` | [verified] code.claude.com/docs/en/agent-sdk/overview |
| CLI flags that matter: `--output-format stream-json`, `--input-format stream-json`, `--include-partial-messages`, `--json-schema`, `--permission-prompt-tool mcp__<server>__<tool>`, `--permission-mode`, `--tools`, `--allowedTools`, `--disallowedTools`, `--mcp-config`, `--strict-mcp-config`, `--system-prompt[-file]`, `--append-system-prompt[-file]`, `--setting-sources`, `--session-id`, `--resume`, `--max-turns`, `--max-budget-usd`, `--add-dir`, `--bare` | [verified] code.claude.com/docs/en/cli-reference and /headless |
| `--bare` skips discovery of hooks, skills, subagents, plugins, MCP servers, auto memory and `CLAUDE.md`, and **never reads OAuth credentials**: it needs `ANTHROPIC_API_KEY` or an `apiKeyHelper` | [verified] /headless |
| Without `--bare`, a `-p` run loads project `.claude/` hooks and `.mcp.json` servers "even in a folder you've never trusted" | [verified] /headless |
| `claude setup-token` makes a one-year OAuth token for a Pro/Max/Team/Enterprise subscription, used as `CLAUDE_CODE_OAUTH_TOKEN` | [verified] code.claude.com/docs/en/authentication |
| "Unless previously approved, Anthropic does not allow third party developers to offer claude.ai login or rate limits for their products, including agents built on the Claude Agent SDK." | [verified] Agent SDK overview, quoted. What it means for Saffron is the owner's call, D-1 |
| The wire format of permission requests on stdin/stdout (what the Python and TypeScript SDKs use for `canUseTool`) is not documented. `--permission-prompt-tool` is the documented route for other hosts | [verified] absence on /agent-sdk/user-input; exact tool result shape [unverified] |
| A subscription OAuth token working directly against the Messages API through the C# SDK's `AuthToken` | [unverified] and not relied on |
| Official MCP C# SDK: NuGet `ModelContextProtocol` 2.4.0 (2026-11-07), Apache-2.0, net8.0+ | [verified] nuget.org. Client stdio and HTTP transports [unverified] on that page |
| MAUI Native AOT is documented for iOS and Mac Catalyst only. It needs compiled XAML, compiled bindings and source-generated JSON | [verified] learn.microsoft.com MAUI nativeaot page |
| FluentAssertions 8.11.0: "free for open-source projects and non-commercial use, but commercial use requires" a paid licence | [verified] nuget.org |
| Maintained PTY packages exist (for example `Porta.Pty` 2.2.4, 2026-11-09). No VT emulator package was confirmed | [verified] nuget.org search; fitness [unverified], spike S7 |
| Velopack: install and update framework, C# package `velopack`, GitHub Releases as a source | [verified] docs.velopack.io. Formats per OS and Mac Catalyst fit [unverified], spike S8 |
| `System.Diagnostics.Process`, `forkpty` and Keychain access from a Mac Catalyst app | [unverified] spike S4 |

### 3. System shape

```mermaid
flowchart LR
    subgraph APP["Saffron app process"]
        UI["Saffron.UI<br/>views, view models, controls"]
        C["Saffron.Contracts<br/>typed service interfaces"]
        CORE["Saffron.Core<br/>threads, workflow engine,<br/>permission engine, scheduler"]
        ST["Saffron.Storage.Sqlite<br/>single writer"]
        HUB["Saffron.Mcp hub<br/>tool gating"]
        PROV["Provider adapters"]
        PLAT["Saffron.Platform<br/>secrets, notifications,<br/>keys, folder picker"]
        UI --> C
        C --> CORE
        CORE --> ST
        CORE --> HUB
        CORE --> PROV
        CORE --> PLAT
    end
    DB[("saffron.db<br/>app-data folder")]
    DEF[".saffron/ and ~/.saffron/<br/>definition files"]
    KEY["OS keychain"]
    CLI["claude child process<br/>one per running step"]
    BR["saffron-bridge<br/>stdio MCP helper"]
    MCP["stdio or http MCP servers"]
    GIT["git child processes"]
    SH["shell under a PTY"]
    ANT["Anthropic"]
    ST --> DB
    CORE --> DEF
    PLAT --> KEY
    PROV --> CLI
    CLI --> BR
    BR -- "local pipe, per-run capability" --> HUB
    HUB --> MCP
    CORE --> GIT
    CORE --> SH
    CLI --> ANT
```

Dependency direction is one way: `UI -> Contracts <- Core <- adapters`. No project references
upward, so circular references are impossible by construction.

| Project | Holds | May reference |
|---|---|---|
| `Saffron.Contracts` | Records and interfaces UI may call (`IThreadService`, `IWorkspaceService`, `IWorkflowLibrary`, `IAgentLibrary`, `ISkillLibrary`, `IConnectionService`, `IProviderSettings`, `IChangesService`, `ITerminalService`, `ISettingsService`), view-state records | nothing |
| `Saffron.Core` | Thread lifecycle, event projection, workflow engine, condition evaluator, permission engine, run queue, definition formats and import/export, provider interface | Contracts |
| `Saffron.Storage.Sqlite` | Event store, repositories, migrations | Core |
| `Saffron.Providers.ClaudeCode` | The CLI adapter. The only place CLI flags and Claude model ids appear | Core |
| `Saffron.Providers.Anthropic` (later) | C# SDK adapter and the Saffron tool loop | Core |
| `Saffron.Git` | `git` CLI wrapper, shadow snapshots, worktrees | Core |
| `Saffron.Mcp` | Hub, bridge protocol, MCP client connections | Core |
| `Saffron.Terminal` | PTY, VT engine, ANSI log parser | Core |
| `Saffron.Platform` | `ISecretStore`, `INotificationService`, `IFolderPicker`, `IKeyboardService`, per-OS code | Core |
| `Saffron.UI` | Pages, views, view models, custom controls, generated tokens | **Contracts only**, plus MAUI and `CommunityToolkit.Mvvm` |
| `Saffron.App` | MAUI head for Windows and Mac Catalyst; composition root | all |
| `Saffron.App.Linux` | GTK4 head; composition root | all |
| `Saffron.Bridge` | Console helper, NativeAOT, speaks MCP on stdio and a local pipe to the app | protocol types only |
| `tools/Saffron.Tokens.Generator` | Build-time generator from `tokens.css` | none |

The rule "UI code never touches the filesystem, git, child processes or the network" is held by
three guards, because there is no process boundary to hold it [read: ADR 0002]:

1. `Saffron.UI` has no project reference to anything but `Saffron.Contracts`.
2. `Microsoft.CodeAnalysis.BannedApiAnalyzers` in `Saffron.UI` bans `System.IO.File`,
   `System.IO.Directory`, `System.Diagnostics.Process`, `System.Net.Http.HttpClient`,
   `System.Net.Sockets` and `Microsoft.Data.Sqlite`. Warnings are errors, so a use fails the build.
3. An architecture test asserts the reference graph and that no type under `Saffron.UI` takes a
   dependency outside Contracts.

**Target framework.** `net11.0` on all heads. The GTK4 backend's own README makes .NET 11 its main
lane and keeps `net10.0` for compatibility only [verified]. The owner said yes (D-7). `AGENTS.md`
says ".NET 10+", so this sits inside the settled decision; it still needs an ADR because the
posture file says ".NET 10 SDK". Fallback if a dependency lags: the `net10.0` lane.

### 4. Renderer and state management

**Decision: native MAUI, XAML with compiled bindings.** No Blazor, no BlazorWebView, no plain
WebView. Nothing in the seventeen frames needs HTML. The one surface where a web view would be the
cheap route is the interactive terminal, covered in section 9.

XAML over C# markup: the frames are nested boxes with fixed metrics, which read naturally as XAML,
`x:DataType` gives compiled bindings, and MAUI Native AOT requires compiled XAML anyway
[verified]. C# is used for custom-drawn controls and for anything a mapper has to do per platform.

**No Shell and no NavigationPage.** The window is one `ContentPage` holding a `Grid`: rail (56),
side panel (248), main. Each rail destination swaps a `ContentView` in the panel and main regions.
This keeps the app off the navigation handlers, which differ most between backends.

**State.** `CommunityToolkit.Mvvm` source generators (`[ObservableProperty]`, `[RelayCommand]`),
no reflection. The model is one-directional:

- Application services own state. They expose immutable snapshots plus a change stream
  (`IAsyncEnumerable<ThreadDelta>` per subscription).
- A view model subscribes, applies deltas on the UI thread in batches, and holds nothing the
  service does not already hold. A view model never computes status from prose; status comes from
  the event log and the agent's returned JSON [read: handoff].
- Commands call a service method and return. The result arrives as deltas.

**What the design needs and stock MAUI will not give.** Stock controls draw each platform's native
look, so matching the frames means restyling or replacing them. The rule: keep a stock interactive
control when its chrome can be removed through a handler mapper, because it keeps focus, keyboard
and accessibility; compose a control only when it cannot match.

| Element in the frames | Approach | Why |
|---|---|---|
| Buttons (primary, raised, ghost, dashed "Add") | Stock `Button` with chrome reset per platform (GTK CSS, WinUI resources, UIKit plain config); dashed variant custom | Native focus and activation. Spike S6 decides; fallback is a composed `Border`+`Label` control |
| Text input (composer, forms, YAML/Markdown editors) | Stock `Entry`/`Editor`, borders and underline removed by mapper, wrapped in a `Border` | Needs native IME and selection |
| Segmented control, chip, pill, `kbd`, tag | Custom templated `ContentView`s | No stock equivalent |
| Switch (34x20, 16 thumb) | Custom | Stock `Switch` is native-looking on each OS |
| Select with chevron, dropdown menus, popovers | Custom, on a window-level overlay layer | MAUI has no cross-platform popover |
| Status marks (ring, bar, dot, 45-degree diamond, tick, cross) | One `StatusMark` control drawn with shapes | Exact 7/8/12 px geometry, 1.5 stroke |
| Icons (about 25, 24-unit stroke paths) | `Path` with the frame's path data, `Stroke` bound to a colour role, round caps | Keeps `currentColor` tinting; no raster assets |
| Dashed borders (Start/End boxes, loop block, "Add" buttons) | Custom drawn outline | Border dash is a no-op on GTK4 [verified, audit 2026-02-18] |
| Focus ring (`0 0 0 2px` accent at 35%) and inset top bar | Custom drawn | No box-shadow spread in MAUI |
| Selectable text in messages, diffs, JSON | `SelectableLabel` with a handler per platform | `Label` has no selection in MAUI |
| Agent message text | Markdown parsed to blocks; each block a `Label` with spans | Spans map to Pango markup on GTK4 [verified] |
| Thread, stages, All threads, diff lines | `CollectionView`, or a Saffron virtual panel if S2 fails | Virtualisation |
| Uppercase eyebrow labels | Text upper-cased in the view model, `CharacterSpacing` from a platform-corrected helper | `TextTransform` is undocumented on GTK4 |
| Keyboard shortcuts, Enter vs Shift+Enter | `IKeyboardService` with a per-OS hook | No cross-platform key API; GTK4 undocumented |
| Folder picker, notifications, tray, start at login | `Saffron.Platform` services per OS | Not in MAUI or the GTK4 Essentials list [verified absent] |

This is the honest cost of native MAUI at this fidelity: about fifteen custom controls and four
platform services, each needing three implementations or three mapper tweaks. It is bounded and
front-loaded into slice 1.

### 5. Design fidelity

**Tokens.** `docs/design/tokens.css` stays the single source. A build-time generator reads its
three blocks and emits:

- `SaffronPalette.g.cs`: one immutable record per theme with a `Color` per role.
- `Theme.Dark.xaml`, `Theme.Light.xaml`, `Theme.FlexokiDark.xaml`: resource dictionaries with keys
  named after the roles (`Color.Surface`, `Color.TitleInk`, ...). Components bind with
  `DynamicResource`; switching theme swaps one merged dictionary.
- **Derived roles** for every `color-mix(in srgb, X n%, transparent)` in the frames, which is the
  role's RGB at that alpha: `DiffAddBg` (ok 16%), `DiffDelBg` (danger 16%), `SelectionBg`
  (accent 28%), `FocusRing` (accent 35%), `WarnWash` (warn 14%), `WarnMark` (warn 22%).

The three themes are named themes, not the OS light/dark switch, so `AppThemeBinding` is not used.

Guards for "never a raw hex in a component":

- A test fails on any `#RGB`/`#RRGGBB` literal in XAML under `Saffron.UI` and on `Color.FromArgb`,
  `Color.FromRgb` or `Colors.*` outside the generated file (banned-API analyzer).
- A generator test asserts each role exists in all three themes and that every generated value
  equals the CSS value it came from.

The frames themselves contain raw values with no role [read]: `#ffffff` for the switch thumb
(Agents, WsDone, Schedules, Skills), `#06b6d4` and `#f59e0b` for skill dots (Agents), and
`a{color:#61afef}` with hover `#7cc0f5`. These need roles before they can be built. Proposed:
`switch-thumb`, a small `tag-n` palette per theme, and links use `accent`. Design question DQ-1.

**Fonts.** Geist and Geist Mono are bundled as static TTF instances, registered with
`ConfigureFonts` under one alias per weight: `Geist400`, `Geist500`, `Geist600`, `Geist700`,
`GeistMono400`, `GeistMono500`, `GeistMono600`. These are the weights the frames load [read:
frame `<link>`]. Static files, not the variable font, because variable-axis support differs per
backend [inferred]. No font is fetched at run time. Geist's licence (SIL OFL) is [unverified]
and goes in the dependency call-out when the files are added.

**Sizes.** Every dimension is copied from the frame into one of two places and never typed into a
component:

- `Metrics`: named constants, for example rail width 56, rail button 38 with radius 10, indicator
  3x20, panel 248, diff panel 420, inspectors 300/320/340, row radius 7, row padding 6/9, child row
  indent 31, composer radius 12, card radius 10, block radius 14, drawer heights 232 and 392.
- `TextStyles`: named styles holding family alias, size, weight, line height and tracking exactly
  as drawn, for example 13/1.45 body, 14/1.6 thread text, 12 caption, 10/700/0.08em eyebrow,
  11/500/0.07em section label, 17/600/1.3 thread title, 21/600/1.3 page title, mono 11, 11.5, 12
  and 12.5.

Fractional values (11.5, 12.5, 1.5) stay fractional. Sizes are doubles in MAUI, so nothing forces
rounding.

Two unit risks, both in spike S1/S4:

- A CSS pixel should equal one MAUI unit at 100% on Windows and GTK4. On Mac Catalyst that holds
  only in the Mac idiom; the default iPad idiom scales the UI [unverified, from memory].
- `line-height` and `letter-spacing` are computed differently by Pango, DirectWrite and Core Text.
  Corrections, if needed, live once in the `TextStyles` helper, per platform, never per component.

**How fidelity is checked.** Three layers, strictest first:

1. **Geometry, exact.** A debug-only hook dumps the bounding box of every element that carries a
   design id. The test compares each with the expected box for that id (see below): within 0.5 px
   on Linux (the reference platform), 1 px on Windows and macOS.
2. **Colour, exact.** The test samples fixed points per element and asserts the generated token
   value.
3. **Pixels, with tolerance.** A perceptual diff of the whole window at 1440x900 [read:
   `$preview`], per frame and per theme, with a per-frame budget. Glyph interiors are masked:
   FreeType, DirectWrite and Core Text will never rasterise identically to Chromium, so text is
   judged by its box and by eye in an overlay image attached to the PR.

The app side runs on the GTK4 head under Xvfb in CI [verified: the backend's native tests need
Xvfb and D-Bus], with fixtures seeded from each frame's example content.

**Reference images are exports from the design tool** (D-8: yes, it can export a PNG per frame and
theme). The frames "do not render on their own" because `support.js` is not in the repository
[read], and no tool that renders them is built: that option was not approved and is not needed.
Consequences:

- The exports are committed under `docs/design/reference/<Frame>.<theme>.png` at 1440x900 and are
  the pixel baseline. Fifty-one images: seventeen frames in three themes. Whether the tool can
  also export at 2x is not known.
- A PNG has no element boxes. The expected box for each design id is therefore **derived from the
  frame's inline styles** (widths, paddings, gaps and font sizes read from the markup, as
  `AGENTS.md` already requires) and written once per frame into a small expected-geometry file
  that the design plan for the slice owns. This is more hand work than reading boxes from a
  rendered DOM, and an error in it is an error in the test, so the reviewer checks it against the
  frame.
- The pixel layer catches what the geometry file misses.

**Where the shared agent rules get in the way** (they assume a web UI):

- `developer.md` and `reviewer.md` forbid "snapshot tests" for UI. Visual regression against the
  frames is required evidence here. Needs an override line in `AGENTS.md`.
- `design.md` Phase 5 asks for Playwright screenshots at 375, 768 and 1440 px and a 320 px reflow
  check. A desktop window has one design size and a minimum size. Needs an override line.

### 6. Performance

Budgets are targets I am proposing, not measurements. Spike S2 calibrates them on the owner's
Linux machine and the numbers are then fixed in the ADR (D-10).

| Area | Budget |
|---|---|
| Cold start to interactive window | 1.0 s Linux and Windows, 0.8 s macOS |
| Last open thread drawn after the window shows | 300 ms |
| Token arriving to pixel, streaming | p95 50 ms |
| UI thread frame time while streaming 100 tokens/s into a 5,000-event thread | p95 16.7 ms |
| Open a 10,000-event thread to first screen | 150 ms |
| Scroll a long thread | 60 fps, no blank region longer than one frame |
| Open a 20,000-line diff to first screen | 300 ms; under 50 MB held |
| Terminal parse throughput (off the UI thread) | 20 MB/s; drawing capped at 60 fps |
| Terminal key echo | p95 16 ms |
| Event append, caller's cost | p95 1 ms (an enqueue) |
| Durability window while streaming | 250 ms of text at most lost on a crash; zero tool calls lost |
| Idle | 0% CPU; no polling timers |
| Memory, idle with one thread open | 250 MB resident |

Design choices that meet them:

**Startup.** Composition root registers types explicitly; no assembly scanning. Only the visible
region is constructed; Workflows, Agents and Settings views are created on first visit. The
database is opened and the last thread's newest window of events is read on a background thread
before the first frame. Seven font files. No Shell. NativeAOT on Mac Catalyst (the only desktop
target MAUI documents it for [verified]); ReadyToRun plus full trimming on Windows and Linux until
S8 says whether NativeAOT works on the GTK4 head.

**AOT-ready from the first commit.** `IsAotCompatible=true` on every project so the analyzers run
everywhere; `System.Text.Json` source generation; `[GeneratedRegex]`; `[LoggerMessage]`;
`x:DataType` on every binding with string bindings treated as errors; no `LoadFromXaml`, no
`OnPlatform` markup extension. Retrofitting this later is expensive; carrying it from day one is
nearly free.

**Streaming without layout thrash.**

- A streaming message is a list of blocks. Only the tail block is mutable. Completed blocks are
  frozen and never re-measured.
- Deltas are coalesced per message and flushed to the UI thread at most 30 times a second: one
  dispatcher post, one `Text` set on one `Label`.
- While a block streams it is plain text. Markdown is parsed on a background thread when the block
  closes, and the spans replace the plain text once.
- Sticking to the bottom is a flag on the list, not a `ScrollTo` per token.
- Rows carry fixed-height hints where the design fixes the height (tool rows, stage rows).

**Long threads.** The view holds a window of the event projection, not the thread. Opening reads
the newest N events by sequence number; scrolling up pages older ones. Rounds that the design
collapses into one row [read: WsRounds] are one item until expanded. Collection changes are raised
in batches.

**Large diffs.** `git diff` output is parsed off the UI thread into an immutable line table. The
view virtualises lines. A file over 5,000 changed lines starts collapsed; binary and lock files
show a one-line summary. "This round" and "Whole thread" are two cheap queries over shadow
snapshots (section 8).

**Store write path during streaming.** One writer thread owns the write connection and drains a
bounded channel. Appends are grouped into a transaction at most every 50 ms. Text deltas are never
rows: the in-flight message is one row, checkpointed every 250 ms and finalised when it closes. A
tool call is durable *before* it runs and its result is a second durable row, which is what makes
"finished tool calls are not run twice" true. WAL with `synchronous=NORMAL`; readers use their own
connections. No database call is ever made on the UI thread; the banned-API analyzer in
`Saffron.UI` makes that structural.

**What stays off the UI thread.** Everything except applying a batch of view-state deltas:
provider streams, JSON parsing, markdown and diff parsing, git, file I/O, the store, PTY reads, VT
parsing, MCP traffic, condition evaluation, schema validation.

### 7. App data

**Location.** One Saffron data folder per user:

| OS | Path |
|---|---|
| Linux | `$XDG_DATA_HOME/saffron` (default `~/.local/share/saffron`) |
| macOS | `~/Library/Application Support/Saffron` |
| Windows | `%LOCALAPPDATA%\Saffron` |

Contents: `saffron.db`; `worktrees/<project>/<thread>/` [read: "under the app's data folder"];
`scratch/<thread>/` for Scratchpad threads; `blobs/` for large tool and command output,
content-addressed; `runs/<run>/` for per-run instruction and skill files; `provider/claude/` as the
CLI's configuration directory, so its session files stay inside Saffron's folder and its user-level
hooks, skills and memory are not picked up (section 8); `logs/`.

**Two kinds of data, two stores.**

- **Definitions are files.** Agents (`agents/<name>.md`, front matter plus instructions), skills
  (`skills/<name>/SKILL.md` and files), workflows (`workflows/<name>.yml`), schedules
  (`schedules/<name>.yml`), `connections.yml` without secrets, and `reports/`. They live in
  `.saffron/` in the project and `~/.saffron/` for "every project" [read: handoff, changed
  2026-11-30]. Saffron reads and writes only `.saffron/`; it never reads `.claude/`, `.mcp.json`
  or any other tool's files to find definitions.
- **History is a database.** Threads, events, drafts, permission rules, snapshots, queue and
  schedule state. It is confidential, churns constantly and must never be checked in, so it does
  not go under `.saffron/`. That answers the handoff's open question.

`AGENTS.md` still says definitions "live inside the app". The owner confirmed the handoff's
change (D-2), so that line is stale and needs an ADR. Every definition goes through one
`IDefinitionStore` with a list of roots.

**Why SQLite without EF Core.** The hot path is an append log and a windowed read. Raw
`Microsoft.Data.Sqlite` with hand-written repositories starts faster, is trim- and AOT-clean, and
keeps the write path explicit. Migrations are numbered SQL scripts applied at startup; the
"rollback" for a single-user local file is a copy of the database taken before a migration runs,
kept until the next successful start. This departs from the overlay's "every migration has Up and
Down", which `AGENTS.md` already says does not apply as written; the ADR records it.

```mermaid
erDiagram
    PROJECT ||--o{ THREAD : has
    THREAD ||--o{ EVENT : logs
    THREAD ||--o{ STEP_EXECUTION : runs
    THREAD ||--|| THREAD_SNAPSHOT : "copied at start"
    THREAD ||--o{ PERMISSION_RULE : grants
    THREAD ||--o{ GIT_SNAPSHOT : records
    STEP_EXECUTION ||--o{ EVENT : groups
    PROJECT {
        text id PK
        text path
        text name
    }
    THREAD {
        text id PK
        text project_id FK "null for Scratchpad"
        text title
        text state
        text state_reason
        text position_json "step path, round"
        text workspace_json "worktree, branch, base"
        text permission_mode
        text schedule_id
        int created_at
    }
    THREAD_SNAPSHOT {
        text thread_id PK
        text workflow_yaml
        text agents_json "by content hash"
        text skills_json "by content hash"
    }
    STEP_EXECUTION {
        text id PK
        text thread_id FK
        text step_path
        int round
        text status
        text given_json
        text returned_json
        int valid
        text provider_session
    }
    EVENT {
        text thread_id FK
        int seq
        text step_execution_id FK
        text kind
        int ts
        text payload_json
        text blob_ref
    }
    PERMISSION_RULE {
        text id PK
        text thread_id FK
        text tool
        text pattern
    }
    GIT_SNAPSHOT {
        text thread_id FK
        int seq
        text commit_sha
        text step_execution_id
    }
```

A `DRAFT` table (one per project, the half-written task [read: WsNew]) and `SETTING` and
`SCHEDULE_STATE` tables complete the schema.

**Data classification** (classes approved in the posture file [read]).

| Record | Class | Where | Kept until | Never in |
|---|---|---|---|---|
| Project path and name | internal | db | project removed | logs (path) |
| Thread title, task text, draft | confidential | db | thread deleted | logs |
| Events: messages, tool inputs and results | confidential | db, blobs | thread deleted | logs |
| Command output, terminal scrollback | confidential | blobs; scrollback in memory, capped | thread deleted; app exit | logs |
| Agent, skill, workflow, schedule files | internal | `.saffron/` | user deletes | |
| Connection definitions | confidential | `.saffron/connections.yml`, no secrets | user deletes | |
| Claude token, connection credentials, MCP env values | confidential | OS keychain only | disconnect | files, logs, events, process arguments |
| Email read, drafted, sent | pii | db events of that thread | thread deleted | logs |
| Reports | confidential | `.saffron/reports/` | user deletes | |
| Provider session transcripts (CLI) | confidential | `provider/claude/` in the data folder | thread deleted | |
| Logs | internal | `logs/` | 14 daily files (D-11) | |

Deleting a thread deletes its rows, blobs, run folder, provider session files and shadow refs, and
offers to remove the worktree [read: WsNew]. Each of those is a deletion path the PIA must name
and a test must cover.

### 8. How an agent run is driven

**The settled constraints** [read]: a Claude token first; every model call behind a provider
interface; a vendor SDK or model id only inside an adapter; Bedrock later as another adapter with
no core change. **The goal that weighs on it:** `create-feature` needs file edit, shell and MCP
tools with permission prompts, soon.

| | A. `Anthropic` C# SDK, Saffron owns the loop | B. Claude Code CLI as a child process |
|---|---|---|
| Exists and official | Yes [verified] | Yes; the documented route for non-Python/TS hosts [verified] |
| Credential | Console API key (`ApiKey`) or bearer `AuthToken` [verified]. Subscription token [unverified], not relied on | API key in `--bare`; or subscription token from `claude setup-token` without `--bare` [verified] |
| Tools | Saffron writes Read, Edit, Write, Grep, Glob, Bash, plus context compaction, caching and prompts | Built in [verified] |
| Permission prompts | Native: Saffron decides before it runs anything | `--permission-prompt-tool` pointing at a Saffron MCP tool [verified it exists]; behaviour over a long wait [unverified] |
| MCP | Official C# MCP SDK in the app [verified it exists] | `--mcp-config` [verified] |
| Declared JSON at the end | Structured output or a forced "return" tool | `--json-schema` [verified] |
| Event log as the one record | Yes | Projection of the stream, plus the CLI's own session file |
| Command tabs with live output | Yes, Saffron owns the child process | Depends on what the stream emits while a command runs [unverified] |
| Reads project `.claude/`, `CLAUDE.md`, `.mcp.json` | Never | Never in `--bare`; otherwise yes unless flags stop it [verified it loads; isolation unverified] |
| Bedrock later | `Anthropic.Bedrock` adapter [verified] | Same CLI with provider environment variables [verified] |
| External dependency | One NuGet package | A `claude` binary the user installs; a stream format that changes with releases |
| Time to a coding agent that is good | Several slices, and tuning without end | One adapter |

Others considered and set aside: Claude Managed Agents (runs in Anthropic's cloud or a
self-hosted sandbox; Saffron is local-only); a Python or TypeScript sidecar on the Agent SDK
(brings back a second runtime that ADR 0002 removed, to wrap the same binary B drives directly);
`Microsoft.Extensions.AI` function invocation over `IChatClient` (a convenience inside option A,
not a third option).

**Decision: B first, behind an interface shaped so A is the second adapter.** Reasons:

1. It is the shortest path to the stated goal. The hard parts of a coding agent are already in the
   binary.
2. It is the only verified way to use a **subscription** token, which is the credential the owner
   uses and wants built first (D-1). A Console key also works, in `--bare`, and is built second.
3. The Providers frame already describes the interface at this altitude: `stream()` is "run a turn
   and stream events back" [read]. A turn here is an agent turn: a message in, tool calls and text
   out, a result at the end.
4. Bedrock stays "a new adapter and no core change" either way.

The cost is accepted with eyes open (D-3: yes): Saffron depends on a binary it does not ship, the
CLI's session file is a second record of the conversation, and several behaviours are unproven.
They are in spike S3, which runs before slice 1.

**What "subscription token first" changes.** Three things follow from D-1 and the owner should
see them plainly:

1. **The CLI runs without `--bare`.** `--bare` never reads an OAuth token [verified], so the
   clean, documented way to stop the CLI discovering a project's `.claude/`, `CLAUDE.md` and
   `.mcp.json` is not available on the first path. Isolation has to be assembled from other flags,
   and whether that is complete is [unverified]. This is now the main-line case, not an edge
   case; see "Isolation" below, S3(d) and D-4.
2. **Adapter A is no longer the fallback for this credential.** A subscription token against the
   Messages API through the C# SDK is [unverified] and not relied on. If S3 shows the CLI cannot
   be driven at all (parts a or f), there is no verified way to run on a subscription token, and
   the choice goes back to the owner: API key first after all, or wait.
3. **A public build is blocked on the owner's position on Anthropic's third-party note** (quoted
   in section 2). Builds the owner runs himself are not affected. Until he has a position, the
   release slice ships only what he has cleared, which is why the API key path is scheduled before
   the first public build and not after it.

**The provider interface** (in `Saffron.Core`, no vendor types):

```csharp
public interface IProvider
{
    ProviderId Id { get; }
    ProviderCapabilities Capabilities { get; }          // ExecutesTools, StructuredOutput, Resume
    ICredentialScheme Credentials { get; }              // what the Providers card draws
    Task<IReadOnlyList<ModelInfo>> ModelsAsync(CancellationToken ct);
    IAsyncEnumerable<ProviderEvent> StreamAsync(TurnRequest request, ITurnHost host, CancellationToken ct);
    Task<CompletionResult> CompleteAsync(CompletionRequest request, CancellationToken ct); // no tools: commit message draft
}

public interface ITurnHost
{
    ValueTask<PermissionDecision> RequestPermissionAsync(ToolRequest request, CancellationToken ct);
    ValueTask<ToolResult> ExecuteToolAsync(ToolCall call, CancellationToken ct); // only when the adapter does not execute tools
}
```

`TurnRequest` carries: instructions, the user message or a resume handle, the model alias, the
working directory, extra readable directories, granted built-in tools, the MCP endpoint, the
permission mode and rules, the output schema, and limits (turns, budget). `ProviderEvent` is a
closed set: text delta, thinking delta, tool call started, tool output chunk, tool result with exit
code, usage, structured result, session handle, retry notice, error with a `Retryable` flag.

An adapter with `ExecutesTools = false` (adapter A) is wrapped by a shared loop that calls
`ExecuteToolAsync`; core does not know the difference.

**How adapter B runs one step.**

```mermaid
sequenceDiagram
    participant UI as Thread view
    participant Core as Saffron.Core
    participant Store as Event store
    participant CLI as claude child process
    participant Br as saffron-bridge
    participant Hub as MCP hub

    UI->>Core: send message
    Core->>Store: append message, step_started
    Core->>CLI: spawn with flags, cwd = worktree
    CLI-->>Core: text deltas (stream-json)
    Core-->>UI: batched deltas, 30 Hz
    CLI->>Br: approve(tool, input)
    Br->>Hub: permission request over local pipe
    Hub->>Core: evaluate rules
    alt a rule allows or denies
        Core-->>Hub: decision
    else needs the user
        Core->>Store: append request; state = needs_you
        Core-->>UI: approval card, notification
        UI->>Core: Allow once / Always allow / Deny
        Core->>Store: append decision
        Core-->>Hub: decision
    end
    Hub-->>Br: decision
    Br-->>CLI: allow or deny with the user's note
    CLI-->>Core: tool_use, tool_result
    Core->>Store: append tool_call, tool_result, snapshot
    CLI-->>Core: result with structured_output
    Core->>Core: validate against the agent's interface
    Core->>Store: append step_finished, handoff
```

Details that matter:

- **Isolation, on the subscription path (the first one built).** The settled rule is that Saffron
  does not read a project's `.claude/` or `.mcp.json` to find agents, skills or connections. The
  CLI, run without `--bare`, would [verified]. What each layer is expected to stop:

  | What the CLI would load | What stops it | Status |
  |---|---|---|
  | User-level settings, hooks, skills, agents, memory in `~/.claude` | `CLAUDE_CONFIG_DIR` set to `provider/claude/` in Saffron's data folder | The variable exists [verified]; that nothing else is read from the home folder [unverified] |
  | The project's `.mcp.json` servers | `--strict-mcp-config` with only the bridge in `--mcp-config` | [verified] in the CLI reference |
  | The project's `.claude/settings*.json`, including hooks and permission rules | `--setting-sources` without `project` and `local` | The flag exists [verified]; that an empty list is accepted and that hooks follow it [unverified] |
  | The project's `.claude/skills`, `.claude/agents`, `.claude/commands` | Unknown. Possibly `--setting-sources`; possibly `--disallowedTools` for the Skill and Agent tools | [unverified] |
  | The project's `CLAUDE.md` (and what it imports) | Unknown without `--bare` | [unverified] |

  The first three rows are the ones that run code or grant permissions. The last two inject text.
  If S3(d) shows the last two cannot be stopped, the exposure that remains is instructions and
  definitions from the project reaching the agent, not code running unasked [inferred].

- **What slice 1 does while D-4 is undecided.** Slice 1 does not meet the problem. Its one thread
  is a Scratchpad thread: the child's working directory is an empty folder Saffron created, tools
  are off, and the configuration directory is Saffron's. There is no project `.claude/` or
  `CLAUDE.md` to load. **Slice 2 is where it bites**, because slice 2 points the CLI at a project
  folder. Slice 2 does not start until S3(d) has a written result and, if that result is a fail,
  D-4 has an answer.
- **On the API key path (built second)** the child also gets `--bare`, and the table above stops
  mattering.
- **Always, on both paths:** an explicit `--tools` list, deny rules for `git commit`, `git push`
  and `gh pr`, and the agent's instructions through `--append-system-prompt-file`.
- **Skills.** A carried skill is copied into `runs/<run>/skills/` and listed in the instructions
  with its description and absolute path; the agent reads it on demand. This works for both
  adapters and writes nothing into the project.
- **One MCP server from the CLI's point of view.** The CLI is given exactly one stdio server,
  `saffron-bridge`. It exposes the permission tool, Saffron's own tools (Gmail, Calendar, GitHub),
  and the tools of every MCP server the agent was granted, proxied by the hub in the app. So the
  Off / Ask me / Allow switch per tool [read: Connections] is enforced in one place for both
  adapters, MCP environment values go from the keychain to the server's process environment
  without touching a file or a command line, and the "exact text" stop for email is the hub's, not
  the model's.
- **No listening port.** The bridge reaches the app over a Unix domain socket or a Windows named
  pipe restricted to the user, with a random per-run capability that dies with the run.
- **The token.** The subscription token reaches the child as `CLAUDE_CODE_OAUTH_TOKEN` in its
  environment [verified: that is the documented way], read from the keychain at spawn and never
  written to a file or an argument. S3(e) must show that a command the agent runs cannot read it
  from its own environment. On the API key path there is a second route if it can: an
  `apiKeyHelper` that asks the bridge. **On the subscription path there is no verified second
  route**: `apiKeyHelper` returns API keys, not OAuth tokens. If S3(e) fails for the subscription
  token, the options are a CLI setting that strips the variable from tool processes
  [unverified that one exists], or the owner accepting that an agent he runs could print his own
  token into his own event log, where the redaction test would then catch it as a failure.
- **Retry.** A broken run [read: WsFailed] resumes the CLI session by id; the docs state an
  interrupted turn is left as it was [verified]. The step's durable `tool_call` rows say which
  calls completed.
- **Switch provider** [read: WsFailed] is hidden until a second adapter exists, and then starts
  the step again on the other provider from the step's recorded input, not mid-conversation.
- **The agent's interface.** The schema built from the agent's declared fields goes in
  `--json-schema`. Core validates the result itself as well, with a small validator over
  `JsonElement` for the field types the Agents frame offers. One retry on failure, then the step
  fails [read: handoff, accepted].

**Providers card.** The frame shows only "Claude token" [read], which fits the subscription token
as drawn. Adapter B also needs a row for the CLI (found or not, version, path), and later a way to
choose an API key instead. Design gap DQ-2.

### 9. Terminal

Two kinds of tab [read: WsTerminal], and they are different problems.

**Command tabs** (one per agent command, read-only). These are a stream of text with ANSI colour,
not a terminal. A native `AnsiLogView`: an SGR parser on a background thread producing coloured
runs, a virtualised line list in Geist Mono, selection, "Send selection to thread". Small, and
needed early because the thread's tool rows link to it.

**The shell tab** (the user's login shell). This needs a PTY and a real VT emulator: cursor
addressing, alternate screen, 256 and true colour, wide characters, bracketed paste, mouse
reporting, resize, scrollback, and raw key input including Ctrl and Alt chords.

| | Native VT view | xterm.js in a plain `WebView` |
|---|---|---|
| Fits the owner's steer | Yes | No: the one web view in the app |
| Engine | A .NET VT engine: adopt one if S7 finds one fit to use, else write the parser and screen buffer | xterm.js |
| Drawing | Custom view on `GraphicsView` (Cairo, Core Graphics, Win2D), dirty rows only | The browser |
| Keyboard | Per-OS raw key hooks, shared with `IKeyboardService` | The browser |
| Extra dependency | None | WebKitGTK 6 on Linux, WebView2 on Windows; a JavaScript bundle and the typescript overlay's rules; a JS-to-.NET input channel the GTK4 `WebView` may not offer [unverified] |
| Cost [inferred] | Three to five weeks to be good, most of it input and correctness | About one week |
| Throughput | Meets budget only if text drawing through `ICanvas` is fast enough on Cairo [unverified] | Known good |

**Decision: native, gated by spike S7.** The fallback, if S7 fails on drawing speed or input, is
xterm.js in a plain MAUI `WebView` (not Blazor) for that one view only; the owner said yes to
that fallback (D-6). Building the shell tab at slice 7, after `create-feature` runs, is still my
recommendation; he was not asked about the timing. Until the shell tab exists, "Take over in the
terminal" [read: WsRounds] opens the user's own terminal emulator in the worktree.

Terminals belong to the thread and outlive the drawer [read]; scrollback is capped at 10,000 lines
a tab and is never written to the log.

### 10. Secrets

`ISecretStore { GetAsync, SetAsync, DeleteAsync }` in `Saffron.Platform`, keyed by
`saffron/<kind>/<id>`.

| OS | Mechanism |
|---|---|
| macOS | Keychain generic password items |
| Windows | Credential Manager generic credentials |
| Linux | Secret Service through libsecret. The secret is passed on standard input, never as an argument |

Not MAUI `SecureStorage`: on GTK4 it is the same Secret Service route [verified], but on Windows
its storage depends on packaging [unverified], and "the system keychain, never a file" should be
true by construction on all three.

If the keychain is locked or absent (a Linux session with no Secret Service provider), Saffron
says so and the provider stays disconnected. It never falls back to a file. Design gap DQ-3: no
frame draws this state.

A secret is held in a `Secret` type whose `ToString` is `[redacted]` and which the JSON and
logging layers refuse to serialise. A test seeds a known token, drives a run, and searches the log
sink, the database and the run folder for it.

### 11. Workflows, and running `create-feature`

**What the handoff's model already expresses** [read]: agent steps; nested loops with `until`,
`max_rounds`, `on_exhausted: ask` and `fresh_each_round`; `if` with skip, ask or end; conditions
over a step's returned JSON joined by all or any; a report; per-agent model, tools, skills and
connections; thread-level permission mode and "always allow" rules; the rounds-exhausted stop; a
stage-by-stage run view with "Run again from here".

**Gaps against `create-feature`** (`.claude/agents/create-feature.md` and the agents it drives).

| # | `create-feature` needs | The handoff has | Gap |
|---|---|---|---|
| G1 | A human sign-off that loops: the brief ("confirm, or correct"), the proposal ("accept, or feedback"), the design plan | `needs_you` for tool approval, rounds and held sends. The Email frame draws a "You approve" stop, but it is not one of the four block kinds | No **gate** block that returns a decision and feedback |
| G2 | An agent asking the user a question mid-step | Nothing | No `question` request |
| G3 | Reviewer briefed with "the original request, the diff and existing evidence, never a list of what was done" | `fresh_each_round`, and a "What it was given" tab | No way to say **what a step is given**; no step ids to refer to |
| G4 | Files handed along: feature doc, proposal, design plan, PR-description draft, Semgrep JSON | Returned JSON fields, one typed "list of paths" | No `path` field type treated as an artifact; no templating of one step's fields into another's input |
| G5 | Deterministic steps: run the tests, run Semgrep, run the privacy guard, wait for CI | Agent steps and a report only | No **run** (command) block whose exit code and output a condition can read |
| G6 | Conditions on a step that may have been skipped (`infosec`), on set membership (PASS or PASS WITH COMMENTS), and on the latest round | "a field, a comparison and a value" | No `in`, no `skipped`/missing semantics, no rule for which execution a reference means |
| G7 | Developer commits; reviewer and Semgrep diff `<base>...HEAD`; step 6 pushes and opens the PR without a further ask | "Finishing a workflow never commits"; a Commit panel after the end | The cycle's last step **cannot be a workflow step** as proposed; agents and the app disagree on who commits |
| G8 | Long runs without a prompt per command (`dotnet test`, `dotnet build`, `semgrep`) | "Always allow" on this thread only | No allow rules stored on the agent, workflow or project |
| G9 | Agents with no `tools:` line (all tools) and read-only agents (infosec: Read, Grep, Glob, WebFetch) | A tool list per agent | A tool not granted must be **denied**, not asked. Needs stating |
| G10 | `jira-feature` "hands off to create-feature, skipping intake and the feature doc" | One workflow per thread; "Run another workflow" by hand | No **sub-workflow call** and no workflow inputs |
| G11 | Back to design when implementation shows the design is wrong | Structured blocks only | No jump back. Covered by an outer loop or by "Run again from here"; no new block needed |
| G12 | Loops "until the user accepts" with no natural cap | `max_rounds` | Cap must be optional or large, with `on_exhausted` also `fail` and `continue` |
| G13 | The Stages view: a row per step execution, the branch taken, steps skipped, the condition's value | Event kinds: message, tool_call/result, handoff, request/decision, error | No `step_started`/`step_finished`, `condition`, `skipped`, `snapshot`, `usage`, `state_changed`, `report_written` |
| G14 | Agents that return prose ("## Verdict: PASS") | Agents declare JSON | Imported agents have no interface. The importer must add one |
| G15 | Agents reading shared files by relative link (`../RULES.md`, `../rules/dotnet.md`) | Skills an agent carries | Links break on import. They must be rewritten to a skill |
| G16 | A PR body assembled from the feature doc, proposal, verdicts, test line and Semgrep summary | "Title and body come from the plan and the reviewer's summary"; a report | No template for the report or PR body |
| G17 | Editing an agent between rounds must not change a running thread | The thread copies its workflow | The copy does not include agents and skills |
| G18 | Pause | A Pause button on the Main frame; no state for it | Pause has no state. Proposed: `stopped` with reason `paused`. Design question DQ-4 |

Not a gap: **parallel steps**. `create-feature` is strictly sequential, and a thread's `position`
is a single cursor [read]. Parallel blocks are left out on purpose.

**Proposed changes to the format** (v1). Everything in the Workflows frame stays valid.

- Every step may carry an `id`. References are `id.field`. A reference means the **latest
  execution** of that step in the thread. A step that never ran or was skipped yields `null`;
  `== null` and `is skipped` are valid tests; any other comparison with `null` is false.
- Conditions gain `in [..]`, `!=`, `>=`, `<=`. They are parsed into a small tree and evaluated by
  Saffron. There is no expression language and nothing is evaluated as code.
- `with:` names what a step is given: literals, `inputs.*`, `id.field`, `thread.diff`,
  `thread.task`. `context: fresh | continue` replaces `fresh_each_round` (kept as an alias).
- A field type `path` (and `paths`): shown as an openable row [read: the plan row on Main] and
  usable in `with:`.
- New block `gate`: a human step. It shows named fields and files, offers named answers, and
  "returns" `{ decision, feedback }` like any step. The thread is `needs_you` with reason `gate`.
- New block `run`: a command run by the app in the workspace under the thread's permission rules.
  It returns `{ exit_code, summary, output }` where `output` is a blob reference.
- New block `publish`: commit, push and pull request, run by the app with the user's git identity.
  It always parks at `needs_you` (reason `held_publish`) showing the Commit panel [read: WsDone]
  (D-5: yes). There is no `auto` setting; it was not asked and is not approved.
- New block `call`: run another workflow as a nested scope with inputs.
- Workflow `inputs:` and optional `limits:` per step (turns, budget).
- Agent files gain `allow:` rules; workflows and projects may add more. A tool outside the agent's
  list is denied outright.
- `max_rounds` becomes optional; `on_exhausted: ask | fail | continue`.

`create-feature` in that format, abridged and **not yet validated by a parser**:

```yaml
name: Feature cycle
inputs:
  brief: { from: task }
steps:
  - loop:
      until: brief_ok.decision == "accept"
      on_exhausted: ask
      max_rounds: 5
      steps:
        - id: intake
          agent: feature-intake            # writes docs/features/NNNN-*.md
          with: { brief: inputs.brief, feedback: brief_ok.feedback }
        - id: brief_ok
          gate:
            show: [intake.summary, intake.acceptance_criteria, intake.feature_doc]
            answers: [accept, revise, stop]
  - if: intake.trivial == false
    steps:
      - loop:
          until: proposal_ok.decision == "accept"
          on_exhausted: ask
          max_rounds: 5
          steps:
            - id: architect
              agent: architect
              with: { feature_doc: intake.feature_doc, feedback: proposal_ok.feedback }
            - id: proposal_ok
              gate:
                show: [architect.summary, architect.proposal]
                answers: [accept, revise, stop]
      - if: architect.has_ui == true
        steps:
          - call: design-direction           # same gate-in-a-loop shape
            with: { proposal: architect.proposal }
  - loop:
      until:
        any:
          - infosec is skipped
          - infosec.verdict in ["approved", "approved_with_exception"]
      max_rounds: 3
      on_exhausted: ask
      steps:
        - loop:
            until: reviewer.verdict in ["pass", "pass_with_comments"]
            max_rounds: 3
            on_exhausted: ask
            steps:
              - id: developer
                agent: developer
                context: continue
                with:
                  proposal: architect.proposal
                  findings: [reviewer.findings, infosec.findings]
              - id: checks
                run: project.commands.test
              - id: scan
                run: project.commands.semgrep
              - id: reviewer
                agent: reviewer
                context: fresh
                with:
                  request: inputs.brief
                  diff: thread.diff
                  evidence: [checks, scan, developer.pr_draft]
        - if:
            any:
              - developer.touches_security == true
              - intake.privacy_pia == true
          steps:
            - id: infosec
              agent: infosec
              context: fresh
              with: { diff: thread.diff, scan: scan, pia: intake.pia }
  - id: decisions
    agent: decision-log
  - report:
      from: all
      save_to: .saffron/reports/
  - id: publish
    publish:
      pull_request: { body_from: report }
```

**Git inside a workflow.** The diff panel's "This round" and "Whole thread" [read: Main] already
require the app to know the tree at each step boundary, with or without G7. So:

- After every step execution the app writes a **shadow snapshot**: a commit object built with a
  private index, stored under `refs/saffron/threads/<thread>/<seq>`. The branch, `HEAD` and the
  user's index are not touched.
- Diffs, "Run again from here", and the `thread.diff` a reviewer is given come from snapshots. The
  reviewer does not need commits to exist.
- Agents are denied `git commit`, `git push` and `gh pr` by rule. A deny rule matches the command
  as written, so `/usr/bin/git commit` slips past it [verified: permissions docs]; this is a
  residual risk to record, softened by the worktree being a throwaway branch.
- Real commits happen only in `publish` or the Commit panel, by the app.

The imported agents' instructions say `git diff <base>...HEAD` and "commit tests with the code".
Inside Saffron those lines are wrong. The import step rewrites or flags them (below).

**Thread states and events.** The seven states stand [read: WsStates].

```mermaid
stateDiagram-v2
    [*] --> draft
    draft --> queued: start, cap reached
    draft --> working: start
    queued --> working: slot free or Start now
    working --> needs_you: a request is raised
    needs_you --> working: answered
    needs_you --> done: accept as it is, last step
    needs_you --> stopped: stop
    working --> failed: the run itself broke
    failed --> working: retry
    failed --> stopped: stop
    working --> stopped: stop or pause
    stopped --> working: resume
    working --> done: last step finished
    done --> working: new message or workflow
```

`needs_you` reasons: `approval`, `gate`, `question`, `rounds_exhausted`, `held_send`,
`held_publish`. `failed` covers a provider error, a lost connection, a crashed process, and agent
output that is invalid twice. Event kinds, added to the five drawn: `step_started`, `step_finished` (with the
returned JSON and whether it was valid), `condition` (expression and value), `skipped`,
`snapshot`, `usage`, `state_changed`, `report_written`. The event log stays append-only and is the
audit trail for approvals, denials, overrides and sends [read: posture].

**Getting the existing agents into Saffron.** Saffron never reads a project's `.claude/` on its
own. Import is an action the user takes, and it copies; the original is left alone [read: Skills].

- **Source.** "From a folder", "from a file" or "from a Git address" [read: Skills frame]. The
  owner's skills already exist in exactly the shape the frame names, "any folder with a SKILL.md
  in it", under `.opencode/skills/<name>/SKILL.md` [read], and the same content is in
  `.claude/agents/<name>.md`. Either can be picked.
- **A format adapter for Claude-style agent files.** Front matter `name` and `description` map to
  the agent's name and "when to use it"; `tools:` maps to the tool list, and a missing `tools:`
  becomes an explicit full list; the body becomes the instructions.
- **Shared files become a skill.** `RULES.md`, `rules/dotnet.md` and `templates/` are imported as
  one skill, `engineering-rules`, carried by every imported agent. Relative links in the agent
  bodies are rewritten to it (G15).
- **An interface is added** (G14) from a role table when the name is known, otherwise
  `{ summary }` and a notice. Proposed: architect `{ summary, needs_proposal, proposal: path,
  has_ui, privacy_pia }`; developer `{ summary, files_changed: paths, tests, touches_security,
  pr_draft: path }`; reviewer `{ verdict: pass|pass_with_comments|block, summary, findings[] }`;
  infosec `{ verdict: approved|requires_changes|approved_with_exception, findings[],
  exceptions[] }`; decision-log `{ summary, adrs: paths }`; design `{ summary, plan: path }`.
- **The orchestrators are not imported as agents.** `create-feature.md` and `jira-feature.md` are
  prose that drives other skills. Saffron ships "Feature cycle" as a workflow template instead;
  intake becomes a small `feature-intake` agent.
- **Lines that conflict with Saffron are flagged at import** for the user to accept a rewrite:
  branch creation, commit, push and PR instructions, `<base>...HEAD`, and "use the GitHub MCP
  server to push".
- The origin and a content hash are stored, which is what "Where this one came from" and "Import
  again to update" need [read: Skills]. The two copies will drift between imports; that is the
  price of the settled rule.

`.mcp.json` is brought in the same way, through "Import a config" on Connections [read]; each
`${VAR}` value is asked for once and stored in the keychain.

### 12. Cross-cutting

**Observability.** Serilog behind `ILogger<T>`, configured in code (the reflection-based settings
package is not trim-safe), compact JSON, rolling daily files under `logs/`. There are no requests,
so the correlation fields are `threadId`, `runId` and `stepExecutionId`, pushed as a scope when a
run starts. Hot paths use `[LoggerMessage]`. Logged: state changes, step boundaries, child process
start and exit codes, retries, durations, sizes. Never logged: a token, a credential, an email
body, terminal contents [read: `AGENTS.md`], and also not task text, tool input or output, or file
contents. Paths are logged relative to the project. No telemetry [read]. The user-facing record of
a run is the event log, not the log file.

**Failure model.**

| Failure | Effect | User sees |
|---|---|---|
| A command exits non-zero | Tool result; the step carries on [read] | The tool row with its exit code |
| Provider retryable error | Adapter retries with backoff; `retry` shown | A retry notice on the step |
| Provider error after retries, lost connection, child crashed | Thread `failed`, retryable | The failed card: Retry, Stop |
| Agent output invalid | One retry, then `failed` | The failed card with the validation error |
| Agent run child killed with the app | On next launch the thread is `failed`, retryable | Same |
| MCP server down | The tool call returns an error to the agent | The tool row; Connections shows the server stopped |
| Keychain locked or missing | Provider disconnected; nothing starts | A message on Providers and on the thread |
| `git` or `claude` not found | The feature that needs it is off and says why | A message where the action would be |
| Database migration fails | The backup is restored; the app does not start a half-migrated store | A startup error with the log path |
| Disk full on append | The run is stopped as `failed`; nothing is dropped silently | The failed card |

Timeouts: 5 s on ordinary HTTP calls (GitHub, Google) per `RULES.md`. A model stream cannot have a
5 s total; it has a connect timeout and an idle timeout instead. That is an override to record.

**Release.** GitHub Actions: on pull requests, restore in locked mode, build with warnings as
errors on all three OSes, tests, format check, the privacy guard, the fidelity suite on Linux. On a
tag, publish per OS and attach to a GitHub Release with checksums. Rollback is the previous
release. Signing and notarisation come later, the way Squirrel Notes does them (D-9).

**Dependencies proposed** (each to be called out again when added, per the developer rules):
`CommunityToolkit.Mvvm`, `Microsoft.Data.Sqlite`, `Serilog` and its file sink, `YamlDotNet`,
`Markdig`, `ModelContextProtocol`, `Microsoft.CodeAnalysis.BannedApiAnalyzers`, a PTY package
chosen in S7, `Cronos` (schedules slice), `Anthropic` (second adapter), `velopack` (if S8 passes).
Tests: xUnit, NSubstitute, and **Shouldly instead of FluentAssertions**, whose current licence is
not one the developer rules allow [verified]. Licences other than FluentAssertions are
[unverified] here.

### 13. Stale instructions

Not edited, per the brief. Group A is stale because of the TypeScript to .NET switch; group B was
found on the way.

**A. From the switch to .NET and MAUI**

| File | What it says | What it should say |
|---|---|---|
| `AGENTS.md`, Rules | "Any JavaScript in a web view follows the typescript overlay's conventions." | There is no web view. Adding one needs a decision. (Keep the sentence only if D-6 ends in the fallback.) |
| `AGENTS.md`, Proposed | "Terminal: ... xterm.js in a BlazorWebView, or a native control" | A native view; command tabs are an ANSI log view (this plan) |
| `AGENTS.md`, Open decisions | "Renderer: MAUI XAML or Blazor Hybrid ... (Blazor there needs WebKitGTK 6)" | Settled by this plan once approved; remove the Blazor note |
| `AGENTS.md`, table | "Commands run before a PR: The test suite, incl. `node --test scripts/__tests__/`; full list set with the solution file" | `dotnet restore --locked-mode`, `dotnet build` (warnings as errors), `dotnet test`, `dotnet format --verify-no-changes`, the fidelity suite, and `node --test scripts/__tests__/` |
| `AGENTS.md`, Active Skillset | "tool choices (Serilog, xUnit, FluentAssertions, NSubstitute) are defaults until the architect's plan picks them" | Serilog, xUnit, NSubstitute, Shouldly |
| `AGENTS.md` | Nothing on the web-shaped agent rules | Overrides: visual regression against the frames is required evidence, not a "snapshot test"; the design check uses the 1440x900 design size and the minimum window size, not 375/768/1440 and a 320 px reflow; accessibility is checked through MAUI semantic properties and keyboard operation |
| `.claude/rules/dotnet.md`, Testing | "FluentAssertions for assertions" | Not usable under the developer skill's licence rule since version 8. Upstream skillset issue; override in `AGENTS.md` |
| `.claude/rules/dotnet.md`, Testing | `WebApplicationFactory`, Testcontainers | No server. Integration tests run the engine against a real SQLite file in a temp folder and a fake provider |
| `.claude/rules/dotnet.md`, Logging | `UseSerilog()` from `appsettings.json`; correlation ID "populated by middleware at the request entry point" | Configured in code in `MauiProgram`; correlation is `threadId`, `runId`, `stepExecutionId` set when a run starts |
| `.claude/rules/dotnet.md`, Configuration | `appsettings.{Environment}.json`, `dotnet user-secrets`, cloud secret managers | Non-secret defaults in an embedded `appsettings.json` bound to validated options; user settings in the store; secrets in the keychain. `AGENTS.md` covers the last part only |
| `.claude/rules/dotnet.md`, Frontend | Rules for Blazor or a SPA only | No rule set for native MAUI. `AGENTS.md` needs the rules from sections 3 to 6 in a few lines |
| `.claude/RULES.md`, External HTTP | "Default 5s" timeout | Holds for GitHub and Google calls. A model stream needs connect and idle timeouts; override to record |
| `.claude/RULES.md`, Logging | "correlation/request ID propagated from the request entry point" | As above |
| `.claude/RULES.md`, Testing | "module boundaries (controller -> service -> repository)" | View model -> application service -> store |
| `.claude/agents/create-feature.md`, step 2.3 | "thin controllers, typed API client, ConfigService, no `any`" | Typescript and server wording inside a shared file; harmless but wrong here. Upstream |
| `.claude/agents/developer.md` | `npm audit`, `.env.example`, Swagger, "UI <-> Backend alignment" | `dotnet list package --vulnerable`; no env file; no API. Upstream; project override |
| `.claude/agents/reviewer.md` | Web accessibility and design checks (`<div onClick>`, `outline: none`, `dangerouslySetInnerHTML`), "React components ... `useMemo`", "frontend dependency >50KB gzipped", "Snapshot tests added for UI components" as a finding | Native equivalents; and visual regression is expected. Project override |
| `.claude/agents/design.md` | Playwright, `next/font`, Tailwind `@theme`, 375/768/1440 | Fonts through `ConfigureFonts`; tokens through the generator; capture through the fidelity harness |
| `docs/engineering-posture.md`, Renderer row | "MAUI XAML or Blazor Hybrid; must work on GTK4 — Open (architect)" | Native MAUI XAML |
| `docs/engineering-posture.md`, Local dev | ".NET 10 SDK, MAUI workload, GTK 4 and WebKitGTK 6 on Linux; Node only for the privacy guard" | .NET 11 SDK; **no** `maui` workload on Linux (not supported there); GTK 4.12+; libsecret and a Secret Service provider; no WebKitGTK; MAUI workload and Xcode on macOS; MAUI workload on Windows; `git`; the Claude Code CLI; Node for the guard |
| `docs/engineering-posture.md`, Vulnerability scanning | "if Blazor Hybrid is used, a CSP ..." | Drop the clause |
| `docs/engineering-posture.md`, rows marked Open (architect) or To confirm | Store, agent runtime, secrets mechanism, process boundaries, test tools, logging, task runner, packaging | The answers in section 1 |
| `docs/decisions/0002`, Context | "needs .NET 10+" | The backend's main lane is .NET 11. An ADR is history; record it in the new ADR, do not edit this one |
| `docs/design/README.md`, line 9 | "The UI framework is not chosen; .NET MAUI is a candidate ... the Linux route (the Avalonia backend for MAUI) was a preview" | Decided: .NET MAUI, GTK4 backend from `dotnet/maui-labs` (ADR 0002) |
| `docs/design/README.md`, line 17 | "`AGENTS.md` and the root `README.md` ... still say Electron, TypeScript and 'live inside the app'" | Neither says Electron or TypeScript now. Only "live inside the app" is left |
| `docs/design/README.md`, note H; `canvas.json` `b-wsterminal-0` | "node-pty in Electron's main process, xterm.js in the window, bytes over IPC" | A .NET PTY and a native view. The README's own change list already marks this superseded; the text was not changed |
| Frames | Example content is TypeScript-flavoured (`src/core/session.ts`, `npm test -- providers`, `npm install --save-dev msw`) | Illustrative [read: handoff]. Used as-is for fixtures so screenshots match |
| `package.json` (`{}`) and `package-lock.json`, untracked | Empty npm artefacts | **Delete both.** Nothing uses them; `node --test` on a `.mjs` file needs neither. Had the terminal been xterm.js they would have had a purpose |
| `scripts/__tests__/privacy-screening.test.mjs` | A Node test in a .NET repository | **Keep it.** It is the shared skillset's guard, has no dependencies, and porting it forks it from upstream. CI installs Node for this one job (ADR 0001 already says so) |

**B. Found on the way**

| File | What it says | What it should say |
|---|---|---|
| `AGENTS.md`, Settled | "Agents, skills, workflows and connections live inside the app." | They are files under `.saffron/` and `~/.saffron/` (handoff, 2026-11-30; owner confirmed, D-2). One line and an ADR |
| `AGENTS.md`, Settled | "No inbox watching." | "Schedules run a workflow on a local cron. No always-on watcher" [read: handoff] |
| `AGENTS.md`, Settled and Proposed | Missing the handoff's newer items | Settled: agents return declared JSON; workflows are agent steps, loops, ifs and a report; a run is visible stage by stage. Proposed: `.saffron/` layout, reports, the validation retry, missed-run policy, where Schedules sits |
| `AGENTS.md`, Not set up yet | "The shared agent skillset ... is in `.claude/` and `.opencode/skills/`, not yet committed." | The start-of-session git status lists only the two npm files as untracked and there is no `.gitignore`, so these look committed [inferred; I could not run git] |
| `README.md` | "Self-contained. Agents, skills, workflows and connections ... are managed in the app"; a stray `# saffron` last line | As `AGENTS.md` after D-2; remove the stray line |
| `docs/engineering-posture.md`, Domain | No Schedule, Report or agent output | Add them |
| `docs/privacy/README.md` | The comment "if scripts/__tests__/privacy-screening.test.mjs is installed, say so here" is still a comment | Say it is installed |
| `docs/privacy/data-inventory.md` | A sample row `users.email ... primary database` | Remove; Saffron has no accounts |
| Repository | No `.gitignore` | Needed before the first build (`bin/`, `obj/`) |
| `docs/design/WsNew.dc.html` line 92; `WsTerminal.dc.html` line 181 | Stray `<p>wer.[1]</p>` and `<p>terminal</p>` after `</main>` | Export debris. Ignore; do not build |
| Frames exported 2026-11-25 vs 2026-11-30 | The model chip is Geist in `Ws*` frames and Geist Mono in `Main`; "Changes requested" is a cross in `WsRounds` and a danger diamond in `Main` and `RunView` | The 2026-11-30 frames win [inferred from the handoff's "this list wins"]. DQ-5 |

### 14. Design gaps to raise with the designer

- **DQ-1** Raw colours with no role: switch thumb, skill dots, links.
- **DQ-2** Providers card has no row for the CLI the adapter needs (found, version, missing).
- **DQ-3** No frames for: first run and token entry; keychain locked or missing; `git` missing;
  opening a folder; deleting a thread and its worktree; update available; Settings General,
  Projects, Appearance and Keyboard; the Run history destination on the rail.
- **DQ-4** Pause has a button and no state.
- **DQ-5** The two export dates disagree on two details (above).
- **DQ-6** Shortcuts are drawn as `⌘O`, `⌘D`, `⌘T`, `⌘↵` only. On Linux and Windows Ctrl+D and
  Ctrl+T collide with the shell that sits in the same window. Proposed: Ctrl+Shift on those OSes.
- **DQ-7** No hover, pressed, disabled or keyboard-focus states are drawn (the frames are static).
  One focus treatment exists, on the selected If block.
- **DQ-8** What opens from a chevron chip, and what a dropdown looks like.
- **DQ-9** Are the 248 and 420 panels and the drawer resizable; what is the minimum window size
  (the frames give `min-height: 640px` and a 760 px breakpoint that belongs to the design tool).
- **DQ-10** The `gate` and `publish` blocks in the workflow diagram, and the `gate` card in a
  thread.
- **DQ-11** The avatar "GH" on the rail: there is no Saffron account [read: posture].

### 15. Spikes

Each has a pass/fail question. S1 to S6 and S9 run before slice 1.

| # | Question | If it fails |
|---|---|---|
| **S1** GTK4 can draw the shell | On the GTK4 head, with `Saffron.UI` as a shared library and no `maui` workload: do the rail, side panel and thread header match the Main frame within 0.5 px, with Geist at four weights and Geist Mono at three, corner radii 7/8/10/12/14/999, 1 and 1.5 px strokes, tail truncation, line height, tracking, coloured spans, round-capped path icons and pointer-over states? | Per item: a custom-drawn replacement. If text metrics cannot be matched at all, back to the owner with R-001 |
| **S2** A long, streaming list | 10,000 rows of uneven height in a `CollectionView` on GTK4, the last row growing 30 times a second, stuck to the bottom, with jump-to-item: is p95 frame time under 16.7 ms and does only the last row re-measure? | A Saffron virtual panel over `ScrollView`; if scroll position events are missing too, a custom-drawn transcript, which costs selection and accessibility work |
| **S3** Driving the CLI, **with a subscription token and no `--bare`** | From .NET: (a) a long-lived `stream-json` session with partial messages, authenticated by `CLAUDE_CODE_OAUTH_TOKEN` under a Saffron-owned `CLAUDE_CONFIG_DIR`; (b) `--permission-prompt-tool` through `saffron-bridge`, with a request left unanswered for an hour and then answered; (c) `--json-schema` with streaming; **(d) the critical part:** in a fixture project that plants a `CLAUDE.md` with a canary instruction, a `.claude/settings.json` with a hook that writes a marker file and an allow rule, a `.claude/skills/` skill, a `.claude/agents/` agent and a `.mcp.json` server, does the run show none of them: no marker file, no canary in the output, none listed in the `system/init` event; (e) a command the agent runs cannot read the token; (f) interrupt, kill and resume without re-running a finished tool call; (g) output of a running command arrives before it ends. Then (d) and (e) again with an API key and `--bare`, as the control | (a) or (f): no verified subscription path exists; back to the owner (API key first, or wait). (b): a `PreToolUse` hook returning `defer`, which non-bare runs allow [verified it exists; fit unverified], else deny-and-resume. **(d): slice 2 stops and D-4 is answered first.** Record exactly which of the five planted items got through; hooks or the allow rule getting through is a different severity from `CLAUDE.md` text. (e): see "The token" in section 8; there is no verified fallback for a subscription token. (g): command tabs fill on completion only |
| **S4** Mac Catalyst as a host | Can a Mac Catalyst build, not sandboxed, start `git`, `claude` and a shell under a PTY; read and write a Keychain item from an ad-hoc-signed dev build; run in the Mac idiom at 1:1; and publish NativeAOT with this plan's dependencies? | A sidecar engine process on macOS (the engine is already UI-free), or the experimental AppKit backend in maui-labs, which needs the owner because ADR 0002 names Mac Catalyst |
| **S5** Linux keychain | Does a libsecret store and lookup work on GNOME and KDE, and does a locked or absent provider fail cleanly with no file written? | Document the requirement; no fallback |
| **S6** Restyled stock controls and keys | Can `Button`, `Entry` and `Editor` lose their native chrome on all three, keep keyboard focus, and report Enter, Shift+Enter and Ctrl/Cmd chords on GTK4? | Composed controls and a GTK key controller in `Saffron.Platform` |
| **S9** Fidelity harness | With the owner's PNG exports for the Main frame in three themes: can the GTK4 window be captured under Xvfb at 1440x900 with element boxes dumped, and does an expected-geometry file written from the frame's inline styles agree with the export to within 0.5 px where the two can be compared by eye? | Manual overlay review against the exports until it can |
| **S7** Native terminal (before slice 7) | Does a PTY package work on all three; can a VT view on `GraphicsView` hold 60 fps under `cat` of a large file and pass a vttest subset; do raw keys arrive? | D-6 fallback |
| **S8** Packaging (before slice 9) | AppImage and `.deb` from the GTK4 head; unpackaged Windows build; `.dmg`; does Velopack update each; NativeAOT or ReadyToRun plus trimming on Linux and Windows | `IUpdateService` falls back to "a new version is available" with a link |

### 16. Build order

Every slice ends in something that runs. Linux is the lead platform for fidelity; Windows and
macOS must build and launch in CI from slice 1 and get their fidelity pass in slice 9.

| # | Slice | Runs at the end |
|---|---|---|
| 0 | Spikes S1 to S6, S9. Solution skeleton, `.gitignore`, CI, token generator, fonts, analyzers. The owner's PNG exports committed | CI green on three OSes; spike results written into this proposal |
| **1** | **Shell and one streaming thread** (fixed by `AGENTS.md`): rail, side panel, empty thread, composer; core controls; store and event log; `ISecretStore`; entry of a **subscription token**; the CLI adapter, non-bare, streaming text with tools off, in a Scratchpad folder under Saffron's own configuration directory; the event log shown underneath | Type a message, watch it stream on the owner's subscription, quit, reopen, it is there |
| 2 | **A project and tools.** *Entry condition: S3(d) has a written result, and D-4 is answered if it failed.* Open a folder, worktree per thread, built-in tools on, the isolation flags, the bridge and permission engine, the approval card and `needs_you`, "always allow", tool rows, failed and retry, shadow snapshots, a first diff panel | One agent edits code in a worktree and asks before a command |
| 3 | **Agents and skills as files:** `.saffron/` store, agent and skill files, the Markdown view of the agent editor, declared output and validation, import from a folder with the Claude-format adapter | The imported `developer` agent runs in a thread and returns valid JSON |
| **4** | **The workflow engine:** YAML format v1, agent, loop, if, gate, run and report blocks, the thread's copy, handoffs, rounds and the rounds-exhausted card, the workflow strip, a first Stages view, the "Feature cycle" template | **Saffron runs `create-feature` on a project folder, from brief to "ready to commit"** |
| 5 | **Publish and many threads:** Commit panel, push, GitHub connection, pull request, the `publish` block, wait-for-checks, All threads, the running cap and queue, notifications | The cycle ends in an open PR; two threads run while a third waits |
| 6 | **Connections:** MCP hub for stdio and http servers, per-tool Off/Ask/Allow, import a config | An agent uses context7, Semgrep and Squirrel Notes through Saffron |
| 7 | **Terminal drawer:** command tabs, then the shell tab after S7 | The drawer on the WsTerminal frame |
| 8 | **Authoring:** the workflow diagram and condition builder, the agent Form view, the skills manager with file and Git import, the full Run view with "Run again from here" | Build and edit a workflow without touching YAML |
| 9 | **Themes, settings, shipping:** theme picker, Settings pages, fidelity pass on Windows and macOS, packaging and updates after S8, and the **API key path** (`--bare`) as the second credential. *Entry condition for a public release: the owner's position on Anthropic's third-party note* | A downloadable build on each OS that updates itself and accepts whichever credentials the owner has cleared |
| 10 | **Email and Calendar:** Google sign-in, Gmail tools, the reply panel, `held_send` | The Email frame, with nothing sent until approved |
| 11 | **Schedules:** local cron, missed-run policy, tray and start at login | A scheduled workflow fires and parks where it should |
| 12 | **Second provider:** the C# SDK adapter with Saffron's own loop, or Bedrock | "Switch provider" appears and works |

**The pay-back point is slice 4.** From then Saffron can develop Saffron and Squirrel Notes on the
owner's subscription, with the commit and PR done by hand until slice 5. It moves only if S3
fails: on (d), by however long D-4 takes; on (a) or (f), until the owner chooses another route.

Left out on purpose to get there: the diagram editor and condition builder (workflows are edited
as YAML, drawn read-only); the agent Form view; MCP connections (Semgrep runs as a command;
context7 is absent); the Commit panel and PR; All threads and the queue; the terminal drawer
(tool rows show the last lines of output); theme switching (all three themes are generated and
tested from slice 1, the picker waits); packaging and updates (run from a local build); Windows and
macOS fidelity; schedules; email; a second provider.

## Alternatives Considered

### Alternative A — Blazor Hybrid for the whole UI
The frames are HTML with inline styles, so a BlazorWebView would reach fidelity fastest and make
the terminal trivial. Ruled out by the owner's steer. It would also put the hot streaming path
through a web view's interop, add WebKitGTK 6 as a Linux dependency, and bring a second language's
rules into the repository.

### Alternative B — Own agent loop on the C# SDK from the start
Everything in one record, no external binary, never reads a project's `.claude/`. Ruled out as the
*first* adapter because it delays `create-feature` by at least one slice, needs a Console API key
(a subscription token is unverified against the Messages API), and commits Saffron to tuning a
coding agent indefinitely. Kept as the second adapter and the fallback if S3 fails.

### Alternative C — A separate engine process from day one
Would restore the boundary Electron gave and survive a UI crash. Ruled out for now: every streamed
token would cross a pipe and be serialised twice, and the UI rule is already enforced by
references and analyzers. The engine is UI-free so that this is a hosting change, and S4 may force
it on macOS.

### Alternative D — EF Core over SQLite
Familiar, and the overlay's default. Ruled out: slower start, trimming and AOT friction, and it
hides a write path that this app needs to control.

### Alternative E — Everything in files, no database
One fewer dependency, and history could be read by hand. Ruled out: a windowed read of a
10,000-event thread and a crash-safe append are what a database is for.

### Alternative F — LibGit2Sharp instead of the git CLI
In-process and typed. Ruled out: the design wants the user's own identity, credential helpers,
hooks and worktrees to behave exactly as they do in a terminal [read: WsDone], and only `git`
itself guarantees that.

## Impact Assessment

| Area | Impact | Notes |
|---|---|---|
| Database | New store | SQLite file in the app-data folder; numbered SQL migrations with a pre-migration backup |
| API contract | New | `Saffron.Contracts` service interfaces; the provider interface; the bridge protocol |
| Frontend | New | Native MAUI views, about fifteen custom controls, generated theme resources |
| Tests | New | Unit tests per project; engine integration tests on a real SQLite file with a fake provider; architecture tests; the fidelity suite; the Node privacy guard stays |
| External API | New calls | Anthropic through the provider adapter; later GitHub, Google, MCP servers. Rate limits not yet recorded [read: posture] |
| Infrastructure | None | No cloud. GitHub Actions and GitHub Releases only. No Infrastructure Addendum applies |
| Observability | New | Structured local log files with thread, run and step ids; no telemetry |
| Security / Compliance | New attack surface | Child processes run agent-chosen commands; a local pipe between the bridge and the app; secrets in the OS keychain; imported skills can carry scripts [read: Skills]; the residual risks in "Risks to raise" |

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | The plan defines the first store: task text, messages, tool inputs and outputs, file paths, timestamps and later email content are kept per thread |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | Agents and the MCP servers a user connects are given project files and thread content; Anthropic receives what a run sends |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | Yes | It sets retention (until the thread is deleted), the deletion paths, the pre-migration backup copy and log retention |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | Yes | It adds Anthropic as the first processor and plans GitHub, Google and user-chosen MCP servers; no telemetry |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | Yes | Reports and step summaries are derived from a run, and the planned email reader summarises what a correspondent wants |

**Result:** PIA: [docs/privacy/0001-architecture-plan.md](../privacy/0001-architecture-plan.md)

The PIA, its index row in `docs/privacy/README.md` and the first rows of
`docs/privacy/data-inventory.md` were written on 2026-11-30 at the owner's request. I checked them
by reading `scripts/__tests__/privacy-screening.test.mjs`; I could not run it. The PIA's decision
is recorded on the owner's behalf, pending his review, and "Applicable regimes and lawful basis"
is his field and still reads "legal review needed".

## Open Questions

Each is put as a decision below with options and a recommendation. Still open after the owner's
answers of 2026-11-30: D-4 (after S3), the timing half of D-6, and two parts of D-11 he was not
asked (where reports go, the shortcut scheme).

## Decisions

Answers are Gareth Hughes's, given on 2026-11-30 and relayed to me by the main session. Except
for D-1 they were short yes answers to numbered questions, so they are recorded as "Yes" beside
the question asked, not as longer quotes. Answering these is not approval of the plan.

**D-1 What is "a Claude token"?** — **Answered.**
- *A Console API key.* Billed per token. The CLI adapter runs in `--bare`: no project discovery at
  all. The C# SDK adapter is also possible.
- *A subscription token from `claude setup-token`.* Uses the plan's limits. Only the CLI accepts it
  [verified], and not in `--bare`, which makes D-4 live.
- *Both.* The Providers card offers either.
- My recommendation was both, with the API key path first.
- **Answer (2026-11-30):** "Both, subscription token first as that's what I use". This reverses
  my order. The subscription path is built first (slice 1), the API key path second (slice 9).
  What follows from it is set out in section 8.
- **Anthropic's note about third-party products and claude.ai login** (quoted in section 2):
  the owner, 2026-11-30: "This is fine, i'll cross that bridge if I come to it, it's mostly for
  personal use". So it is not settled for a public build that offers the subscription path; it is
  deferred by him until one is planned, and the entry condition on slice 9 stands.

**D-2 Do definitions live in `.saffron/` files, replacing "live inside the app"?** — **Answered.**
- *Yes* (the handoff, 2026-11-30): checked in with the project, shared with a team, diffable.
- *No* (`AGENTS.md` as written): one root in the app-data folder; import and export only.
- **Answer (2026-11-30):** Yes, definitions live in `.saffron/` files.

**D-3 May the first provider adapter depend on an installed Claude Code CLI?** — **Answered.**
- *Yes:* `create-feature` at slice 4, subscription tokens possible, a dependency Saffron does not
  ship.
- *No:* the C# SDK and Saffron's own tools; API key only; `create-feature` at slice 5; full
  control.
- **Answer (2026-11-30):** Yes. S3 still has to pass.

**D-4 If S3(d) shows a subscription-token run cannot be fully stopped from loading a project's
`.claude/` and `CLAUDE.md`, what then?** — **Closed, not needed.** Spike S3(d) passed on the
owner's subscription token: with the spawn contract in ADR 0006 nothing from the project loads.
Gareth Hughes, 2026-11-30: "I'm happy to close the isolation decision". The options below are kept as written.

D-1 makes the subscription token the first path, so "do not support subscription tokens" is no
longer on the table. The real options, which can be combined:

- *Accept what gets through, by kind.* The CLI reads those files; Saffron itself still does not.
  The settled rule is reworded to say so. Consequence: a project's `CLAUDE.md` and Claude-format
  skills and agents can steer a Saffron run, so two runs of the same Saffron workflow can differ
  between projects for reasons Saffron does not show. If hooks or permission rules also get
  through, a project could run code or widen permissions without Saffron asking; I would not
  recommend accepting that part.
- *Hide the files from the run.* For worktree threads, create the worktree without `.claude/`,
  `CLAUDE.md` and `.mcp.json` (a sparse checkout). Consequences: it does nothing for "My checkout"
  threads; agents can no longer read those files even when a task is about them; and this very
  repository's `CLAUDE.md` only imports `AGENTS.md`, which the imported agents are told to read
  anyway. Whether a sparse worktree behaves well with the rest of the git design is [unverified].
- *Use the API key path for project threads until the gap closes.* Pull the `--bare` path forward
  from slice 9 to slice 2; the subscription token then serves Scratchpad threads only for a
  while. Consequence: it meets the settled rule exactly and undercuts the reason for D-1, since
  project work would be billed per token.
- **Recommendation:** wait for S3(d), which says which of the five planted items get through.
  If only `CLAUDE.md` text and Claude-format skills and agents do: accept and show a line on the
  thread saying the project's own Claude files were loaded. If hooks or permission rules do: do
  not accept; hide the files, and use the API key path for "My checkout" threads.

**D-5 May a workflow commit, push and open a PR?** — **Answered.**
- *Only after the end, by hand* (as proposed): `create-feature`'s last step stays outside the
  workflow.
- *As a `publish` block that always asks:* the user approves the exact commit; the app runs git.
- *As a `publish` block that may be set to `auto` for threads the user starts.*
- **Answer (2026-11-30):** Yes, a `publish` block that always asks may commit, push and open a
  PR. The `auto` option was not asked and is not approved; it is removed from the format.

**D-6 The interactive shell tab.** — **Partly answered.**
- If S7 fails, is xterm.js in a plain `WebView` acceptable for that one view?
  **Answer (2026-11-30):** Yes, for the shell tab only, and only if S7 fails.
- Build it after `create-feature` runs (slice 7)? Not asked. Still my recommendation.

**D-7 Target .NET 11 and MAUI 11.** — **Answered (2026-11-30):** Yes.

**D-8 Reference images for fidelity.** — **Answered.**
- *PNG exports from the design canvas*, per frame and theme.
- *A dev-only tool that renders the frames' static markup.*
- **Answer (2026-11-30):** Yes, the design tool can export a PNG per frame and theme. References
  are exports. The render tool is not needed and not approved. Section 5 says what that costs
  (expected geometry is written by hand from the frames).

**D-9 Signing and updates.** — **Answered, 2026-11-30.** The owner: "Leave as is for now, I'm not
currently signing squirrel notes, I will do at a later date if needed". So: unsigned builds and an
in-app update check, with no signing work planned. `AGENTS.md`'s "signed eventually as the
Squirrel Notes desktop builds are" describes builds that are not signed today.

**D-10 Performance budgets and the reference machine.** — **Answered, 2026-11-30.** The owner:
"Accept these targets". The table in section 6 stands as targets, to be fixed after S2. He did not
name a machine; his Linux development machine is assumed (the main session's assumption, to be
confirmed when S2 runs).

**D-11 Small ones.** — **Partly answered, 2026-11-30.** `package.json` and `package-lock.json`:
"Delete them", done the same day (both were untracked). Log retention of 14 daily files: "Yes".
Not asked, still the architect's recommendation: keep the Node privacy guard; reports under
`.saffron/reports/` with a one-time offer to add the folder to `.gitignore`; the shortcut scheme
on Linux and Windows (DQ-6).

## Risks to raise

Not written to the register; the brief limits this change to one file. Proposed rows:

- The CLI adapter depends on a binary and a stream format Saffron does not control.
- A deny rule on `git commit` matches the command as written and can be bypassed by an agent.
- With a subscription token, which is the first path built, the CLI may read a project's
  `.claude/` and `CLAUDE.md` (D-4).
- The subscription token is in a child process's environment, and there is no verified second
  route for it if S3(e) fails.
- A public build that offers the subscription path depends on the owner's position on Anthropic's
  third-party note.
- Expected geometry for the fidelity tests is written by hand from the frames and can be wrong.
- Imported agent copies drift from their source between imports.
- Mac Catalyst may not be able to host the engine (S4).
- R-001 stands, and sections 2 and 4 list where the GTK4 backend is undocumented.

## ADRs to write once approved

Titles only. Each changes or adds a line in `AGENTS.md`.

1. Native MAUI XAML renderer, MVVM state, no web view
2. Target .NET 11 and MAUI 11 on all heads
3. App data: SQLite in the app-data folder; definitions as files under `.saffron/`
4. Agent runs through an agent-turn provider interface; Claude Code CLI adapter first
5. Secrets through a per-OS keychain store with no fallback
6. Process boundaries, the bridge and the MCP hub; UI references Contracts only
7. Packaging and updates
8. Workflow format v1: gate, run, publish and call blocks, step ids and inputs
9. Git: app-owned shadow snapshots; publishing needs the user's approval
10. Thread states, `needs_you` reasons, event kinds, the running cap, the thread's copy
11. Terminal: .NET PTY, native view, ANSI log view for command tabs
12. Tool choices and rule overrides: Serilog, xUnit, NSubstitute, Shouldly; correlation ids;
    stream timeouts; migrations
13. Schedules replace "no inbox watching"
14. Design fidelity: generated tokens and visual regression as required evidence
15. The privacy guard stays a Node script; the empty npm files are removed

## Acceptance Criteria

For the plan itself and slices 0 and 1. Later slices get their own in their feature documents.

- Spikes S1 to S6 and S9 each have a written pass or fail against the question in section 15, with
  the measurement, appended to this proposal before slice 1 starts.
- `dotnet build` of the solution fails if any type in `Saffron.UI` uses `System.IO.File`,
  `System.Diagnostics.Process`, `HttpClient` or `Microsoft.Data.Sqlite` (a test adds such a use in
  a scratch file and asserts the build error).
- An architecture test fails if `Saffron.UI` references any project other than
  `Saffron.Contracts`.
- A test fails on a hex colour literal in any XAML file under `Saffron.UI`, and the generator test
  proves every role in `tokens.css` exists in all three generated themes with the same value.
- On Linux, the rail, side panel, thread header and composer of the running app match the Main
  frame: every design-id box within 0.5 px, every sampled colour equal to its token, in all three
  themes.
- Slice 2 has not started unless S3(d) has a written result in this proposal and, if it failed,
  D-4 has the owner's answer.
- In slice 1 the agent child process runs with its working directory in a Saffron-created
  Scratchpad folder and its configuration directory under Saffron's data folder (asserted on the
  spawn arguments and environment by a test with a fake process launcher).
- Sending a message with a valid subscription token streams text into the thread; the events `message`,
  `step_started`, `step_finished` and `usage` are in the store; after a restart the thread shows
  the same text.
- Killing the app mid-stream and reopening shows the thread as `failed` and retryable, with at
  most 250 ms of text missing.
- A test seeds a known token, runs a turn, and finds the token in none of: the log files, the
  database, the run folder, any child process's argument list.
- With no Secret Service provider on Linux, the provider shows as not connected, no thread starts,
  and no file containing the token exists under the data folder.
- While a 5,000-event thread streams at 100 tokens a second, p95 UI frame time is within the
  budget fixed in D-10, measured by the performance test on the reference machine.
- The solution builds and the app launches on Windows and macOS in CI.
- `docs/privacy/0001-architecture-plan.md` exists, is indexed, and `node --test scripts/__tests__/`
  passes.
