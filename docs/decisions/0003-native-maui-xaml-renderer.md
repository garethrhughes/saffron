# 0003 — Native MAUI XAML renderer, MVVM state, no web view

**Date:** 2026-11-30
**Status:** Accepted
**Decided by:** Gareth Hughes, 2026-11-30: "Approved" (proposal 0001). His steer the same day:
native MAUI, not Blazor, and desktop wherever possible.
**Amends / Supersedes:** settles the "Renderer" open decision in `AGENTS.md`. Narrows
[0002](0002-maui-desktop-shell.md), which left Blazor Hybrid available.
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) · **Risks:** R-001
**Proposal:** [0001 §4](../proposals/0001-architecture-plan.md#4-renderer-and-state-management)

## Context

ADR 0002 chose .NET MAUI and left the renderer open between XAML and Blazor Hybrid. The owner
does not want Blazor, the design has to be matched exactly, and whatever is chosen has to run on
the experimental GTK4 backend, whose control coverage is only partly documented.

## Options Considered

- **A — Native MAUI XAML.** Compiled bindings, AOT-ready, no web runtime. Stock controls do not
  match the frames, so about fifteen controls are custom.
- **B — Blazor Hybrid.** Fastest route to the frames' HTML. Ruled out by the owner; adds
  WebKitGTK 6 and puts streaming through web-view interop.
- **C — C# markup only.** Same runtime as A; XAML reads better for nested fixed-metric boxes.

## Decision

> The UI is native MAUI XAML with compiled bindings (`x:DataType` everywhere) and
> `CommunityToolkit.Mvvm`. One window, one page, no Shell, no navigation stack, and no web view
> of any kind. View models hold nothing the application services do not; they apply batched
> deltas projected from the event log.

## Rationale

It is what the owner asked for, it is the only option documented as Native AOT compatible, and
nothing in the seventeen frames needs HTML. Interactive stock controls are kept and restyled
where their chrome can be removed, because they keep focus, keyboard and accessibility; a control
is composed only when a stock one cannot match.

## Consequences

- **Positive:** one language and one rendering path; trim- and AOT-clean from the first commit.
- **Negative / trade-offs:** about fifteen custom controls and four platform services (keys,
  folder picker, notifications, tray), each with three implementations or mapper tweaks.
- **Risks:** rests on spikes that have not run. **S1** (GTK4 can draw the shell to 0.5 px), **S2**
  (a 10,000-row streaming list at 60 fps) and **S6** (restyled `Button`, `Entry`, `Editor` and key
  events). A failed item is replaced by a custom-drawn control. If S1 shows text metrics cannot be
  matched on GTK4 at all, this goes back to the owner under R-001. The one planned exception to
  "no web view" is in [0013](0013-terminal.md).

## Related Decisions

- [0002](0002-maui-desktop-shell.md), [0004](0004-target-dotnet-11.md),
  [0015](0015-design-fidelity.md), [0017](0017-performance-budgets.md)

## Amendment, 2026-11-30: spikes S1 and S2

Measured in `spikes/s1-s2-gtk4/RESULT.md`. Decided by Gareth Hughes, 2026-11-30.

- **S1 partial pass.** Stock GTK4 handlers put 4 of 22 reference boxes within 0.5 px; a
  correction layer of about 200 lines reaches 18 of 22 with text ink within 0.5 px. The layer
  (truncation, line height, span fonts and sizes, path scaling and arcs, the 700 weight, native
  key controller and text selection) is part of slice 1, in `Saffron.Platform` and `TextStyles`.
  "Accept".
- **S2 failed on behaviour.** `CollectionView` on GTK4 never re-measures a growing row, reloads
  every item on a change and resets the scroll, and does not recycle. Long lists (thread,
  stages, All threads, diff lines) use a Saffron virtualising panel over `ScrollView`, on all
  three platforms so there is one code path. "Sure". The panel still owes scroll anchoring,
  keyboard navigation, selection and accessibility.
- **Key caps and shortcuts.** Linux and Windows show and use `Ctrl`; macOS keeps `⌘`, which is
  not in Geist Mono. "Accept". This settles the shortcut-scheme question (design gap DQ-6).
