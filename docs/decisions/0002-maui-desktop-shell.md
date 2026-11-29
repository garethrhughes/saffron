# 0002 — .NET MAUI is the desktop shell

**Date:** 2026-11-30
**Status:** Accepted
**Decided by:** Gareth Hughes, 2026-11-30: "I want to use MAUI instead of electron",
choosing the Linux GTK4 backend after being told it is not officially supported.
**Amends / Supersedes:** Supersedes the settled "Electron desktop app" line in
`AGENTS.md`. Settles the desktop-shell question left open by
[0001](0001-switch-skillset-to-dotnet.md).
**Amended by:** [0003](0003-native-maui-xaml-renderer.md) (native XAML, no Blazor Hybrid),
[0004](0004-target-dotnet-11.md) (.NET 11, not ".NET 10+"), [0013](0013-terminal.md) (the
terminal view)
**Privacy:** screening all No · **Risks:** R-001

## Context

[0001](0001-switch-skillset-to-dotnet.md) made C# the app language and left open how
the desktop shell fits. Saffron ships for Linux, macOS and Windows, and is developed on
Linux. .NET MAUI's supported desktop targets are Windows and macOS (Mac Catalyst). Linux
runs on the GTK4 backend in `dotnet/maui-labs`
([docs](https://learn.microsoft.com/en-us/dotnet/maui/developer-tools/platform-backends/linux-gtk4?view=net-maui-10.0)),
which Microsoft labels "experimental and will change between releases. It is not
officially supported by Microsoft." It needs .NET 10+, GTK 4, and WebKitGTK 6 for Blazor,
and ships as prerelease `Microsoft.Maui.Platforms.Linux.Gtk4` packages.

## Decision

> Saffron is a .NET MAUI desktop app on .NET 10+. Windows and macOS use MAUI's supported
> targets; Linux uses the experimental GTK4 backend.

## Consequences

- **Positive:** one .NET process model and one language. No Node runtime ships with the
  app. Blazor Hybrid is available if the renderer wants HTML/CSS close to the design
  frames.
- **Negative / trade-offs:** Electron's main/renderer IPC boundary goes away, so the
  rule that UI code never touches the filesystem, git, processes or network is now held
  by typed application-service interfaces, not a process boundary. node-pty is out; the
  terminal needs a .NET pseudo-terminal and a view (xterm.js in a BlazorWebView, or a
  native control). macOS builds need a Mac with Xcode; the owner has one.
- **Risks:** R-001, the Linux backend is experimental and unsupported. The renderer
  choice must be checked on it before the first slice is built.

## Related Decisions

- [0001](0001-switch-skillset-to-dotnet.md): the skillset switch this follows.
