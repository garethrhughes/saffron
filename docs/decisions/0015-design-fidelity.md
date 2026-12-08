# 0015 — Design fidelity: generated tokens, committed references, visual regression

**Date:** 2026-11-30
**Status:** Accepted
**Decided by:** Gareth Hughes, 2026-11-30: "Approved" (proposal 0001). On references (D-8):
"Yes" to "the design tool can export a PNG per frame and theme". The committed references
were instead rendered from the frames in headless Chromium (see Consequences). That, and fixing
the geometry tolerance after S9 instead of asserting 0.5 px: confirmed by Gareth Hughes, 2026-11-30 ("Confirming the above").
**Amends / Supersedes:** gives the settled line "semantic colour roles per theme and never a raw
hex in a component" its mechanism. · **Amended by:** [0057](0057-applying-the-2026-12-08-design-answers.md)
(the designer's DQ-111: 3 px on x and w for controls marked `textSized`; y and h stay 1 px).
**Privacy:** screening all No · **Risks:** R-007
**Proposal:** [0001 §5](../proposals/0001-architecture-plan.md#5-design-fidelity), D-8

## Context

The look has to match the frames exactly on three renderers. The frames carry exact sizes in
inline styles and three themes of colour roles in `tokens.css`; they also contain a few raw
colours with no role. Text rasterisers differ, so pixel-identical text is not achievable.

## Options Considered

- **A — Generate theme resources from `tokens.css`; keep metrics and text styles in two named
  tables; check geometry, colour and pixels against committed references.**
- **B — Hand-copy colours and sizes into components and review by eye.** Drifts silently.

## Decision

> `docs/design/tokens.css` is the only source of colour. A build-time generator emits one
> resource dictionary per theme, plus derived roles for each `color-mix` in the frames. Geist
> and Geist Mono ship as static files, one alias per weight. Every dimension lives in `Metrics`
> or `TextStyles`, unrounded. Tests fail on a hex literal or a direct `Color` construction in
> `Saffron.UI`. Each UI slice is checked against `docs/design/reference/`: element boxes within
> tolerance, sampled colours equal to their token, and a perceptual pixel diff with glyph
> interiors masked. Visual regression is required evidence for UI work.

## Rationale

Generation makes "never a raw hex" a build property, and a committed reference makes fidelity
something a reviewer can check instead of assert.

## Consequences

- **Positive:** a theme change is one file; drift is caught in CI on Linux.
- **Negative / trade-offs:** raw colours in the frames (switch thumb, skill dots, links) need
  roles from the designer before they can be built (DQ-1).
- **Risks:** rests on **S1** and **S9**, not run. **The references on disk were rendered from
  the frames in headless Chromium, not exported from the design tool**
  ([`reference/README.md`](../design/reference/README.md)); the proposal records D-8 as
  "exports" and says a render tool was not approved. Their geometry is rounded to half a pixel
  and comes from Chromium's text shaping, so the 0.5 px Linux tolerance in the proposal may not
  hold for boxes that depend on text width (R-007). The tolerance is fixed after S9.

## Related Decisions

- [0003](0003-native-maui-xaml-renderer.md), [0014](0014-tool-choices-and-rule-overrides.md)

## Amendment, 2026-11-30: geometry tolerance on Linux

Measured in `spikes/s1-s2-gtk4/RESULT.md`. The GTK4 backend truncates sizes to whole pixels, so a fractional height such as the
57.85 px thread header is drawn one pixel short. Gareth Hughes, 2026-11-30: "Accept 1px". On
Linux, element heights may differ from the reference by up to 1 px; every other edge keeps
0.5 px, still to be confirmed by spike S9. The truncation is to be reported to `dotnet/maui-labs`.

## Amendment, 2026-11-30: 1 px on any edge on Linux

Spike S6 found GTK rounds each text run's width up to a whole pixel, which accumulates along a
row. Gareth Hughes, 2026-11-30: "Yes 1px is fine". On Linux the geometry tolerance is 1 px on
any edge, for position and size, replacing the height-only rule above. Whole-pixel rounding by
the backend is not to be raised with the owner again; a difference over 1 px is a defect.
