# Reference renders

One PNG per frame per theme, plus one geometry file per frame. Rendered on 2026-11-30 from the `.dc.html` files in the folder above.

## Files

- `<Frame>.<theme>.png`: 17 frames in 3 themes, 51 images. Themes are `dark`, `light` and `flexoki-dark`.
- `<Frame>.geometry.json`: the boxes of the main elements in that frame, so expected geometry does not have to be written out by hand.

## Size

Every frame is 1440 by 900 CSS pixels. The PNGs are exported at 2x, so each is 2880 by 1800. Halve any measurement taken from a PNG.

## How they were made

These did not come from the design tool's own export. Each frame was opened in headless Chromium at a 1440 by 900 viewport with a device scale factor of 2, after three mechanical changes:

- the design tool's wrapper elements were removed and its `<helmet>` styles moved into `<head>`;
- the `{{theme}}` hole was filled with the theme name;
- Geist and Geist Mono were loaded from local copies of the variable fonts (the `@fontsource-variable` packages) in place of the Google Fonts link.

`Connections` is the only frame with state. It is shown in its default state, with Gmail selected.

Characters outside the Geist fonts (the command-key and return symbols in key caps) fall back to a system font, so those glyphs may look slightly different elsewhere.

## Geometry files

Each lists elements as `{ tag, label, x, y, w, h }` in CSS pixels at 1x, origin at the top left of the frame, rounded to half a pixel. `label` is the element's `aria-label`, else its `id`, else the start of its text. Included: landmarks (`nav`, `aside`, `main`, `header`, `section`), headings, buttons, inputs, selects, links, `pre` blocks, and anything with an `aria-label` or a `role`.

Geometry is the same in all three themes, so there is one file per frame, measured from the dark render.

Treat the boxes as targets with a tolerance, not exact values. Text is measured with Chromium's shaping of Geist; another UI toolkit will lay the same text out a pixel or so differently, and those differences accumulate along a row.
