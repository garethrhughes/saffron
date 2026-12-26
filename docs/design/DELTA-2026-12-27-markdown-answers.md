# Delta 2026-12-27: replies as Markdown, links and selected text

The seventh and last round over the questions open on 2026-12-27: DQ-343, DQ-344 and DQ-360 to DQ-371 (feature 0041). **As built** means the
build's words and look stand; **Change** says what is different. Where an answer's text and a frame disagree, **the frame wins**.

New frame, on the canvas page **Answers 2026-12-27: Markdown replies** and in this folder: `ReplyMarkdown.dc.html`, an answer sheet. Its reply is
drawn at about the width it has at 960 by 640. No existing frame changed, so nothing has to be queued.

## What the build has to change

1. **One ink for selected text**, `title-ink`, in every editor (DQ-343).
2. **A quote's bar, a rule, and the line under a table's header** are `text-secondary` at 40% (DQ-361, DQ-364, DQ-366).
3. **"Image:"** before an image's link (DQ-344).
4. **A link shows its site** under the pointer or the focus (DQ-344, DQ-369).
5. **"Copied"** after Ctrl+C on a table (DQ-367).
6. **Open in browser isn't filled**, if it is today (DQ-370).

Infosec looks at items 3 and 4 before they are built: the first puts a word of Saffron's in a reply, the second shows a part of an address.

## Answers

- **DQ-343. Change.** One ink. It has at least 6 to 1 on the selection in the three themes. Another selection colour would have to be found for each
  coloured word in each theme. The terminal does the same (DQ-396's round).
- **DQ-344. Answered** by the frame and the answers below. A wide table scrolls in itself, at every window size. A link's site shows before the
  press, its whole address in the dialog. An image is "Image:" in `text-secondary`, then its text as a link; it is never fetched.
- **DQ-360. As built.**
- **DQ-361. Change.** 3 px and 12 px as built. The colour is `text-secondary` at 40%: in flexoki `border-color` can hardly be seen on `surface`.
- **DQ-362, DQ-363. As built.** The boxes stay signs in the text, so that they can't pass for a control.
- **DQ-364. As built**, 120 by 1 at the left. **Change:** the colour, as in DQ-361.
- **DQ-365. As built.**
- **DQ-366. As built.** **Change:** the line under the header has DQ-361's colour, so that it stands out from the rows' lines.
- **DQ-367. As built**, one stop with a name, the arrows and Ctrl+C. **Change:** "Copied", 11 px on `surface-raised`, at the table's top right for 1.5
  seconds, and said by a screen reader. It lies over the table and moves nothing.
- **DQ-368. As built.** The address in brackets is in `text-secondary`.
- **DQ-369. As built.** **Change:** after the usual delay a tooltip has the host, in ASCII and Geist Mono, with the port when it isn't the usual one. Never
  the rest of the address, so that it can't be taken for all of it. It is the host the dialog will show, from the same place.
- **DQ-370. As built**: 600 wide, the order, the words, 10 lines of address and its count. Cancel is ghost with the focus; Copy address and Open in browser
  are raised.
- **DQ-371. As built.** The sentence stands over the buttons with the cross, in `danger`. **Change:** Copy address has the focus then, as it is what the
  sentence says to do.
