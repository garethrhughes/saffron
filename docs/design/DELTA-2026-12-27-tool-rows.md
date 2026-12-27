# Delta 2026-12-27: consecutive tool calls are one box

From the owner's screenshot of 2026-12-27: calls that follow each other are drawn with lines and empty gaps between them. The frames always
drew one box (`Main`, `States`), but nothing said so in words. This is a fault in what is built, not a new look, so it needn't wait for
the rounds of feature 0047.

Frame, on the canvas page **Tool calls: one box** and in this folder: `ToolRows.dc.html`, an answer sheet. Its first box is the screenshot's
thread as it should be.

## The rule

1. **One run of calls is one box**: 1 px `border-color`, corners of 10, fill `term-bg`, padding 10 by 14, 3 between rows. Nothing else is
   between rows: no line, no gap.
2. **What ends a run** is something drawn: the agent's words, a card, a divider, a step's header. The next call begins a new box, 16 away.
3. **What draws nothing doesn't end it.** A reply with no words, or only white space, between two calls takes no room and no place in the
   grouping. While a reply hasn't its first word yet, the box stays whole.
4. The box is the same while it grows, when a row opens or gets a tail, and after the thread is scrolled away and back.

## How a row draws its part

The list draws a row at a time, and each row has its own bordered shape with a strip that covers the edge where it meets the next. Draw it
the other way round, so that there is nothing to cover:

| Place | Lines | Height, no tail |
|---|---|---|
| Only | all four, corners of 10 | 42, then 16 of the thread |
| First | top and sides, the top corners | 34 |
| Middle | sides only | 23 |
| Last | bottom and sides, the bottom corners | 31, then 16 of the thread |

- Fill and sides run the row's whole height, with the 3 under it.
- **Whole pixels.** A tail line is 17 high, not 17.25. With 17.25 a row after a tail starts between two pixels, and its edges are blurred
  past the strip. That fits the screenshot: the lines show in the box with tails, and not in the first five rows of the one without.
  On a scaled screen, round each row's top and bottom to a device pixel, both from the same sum, so that neighbours share it.
- **What a row is given is what it draws.** In the lower box the rows are drawn 23 high, but about 17, 33 and 22 px of nothing stand between
  them. The three differ, so it isn't one constant. I haven't found the cause. Two places to look: a row that draws nothing yet keeps its
  height; and `Regroup`, which measures a row again after a new place only when it lies outside the rows just added.

## Inside a row

- The status is at the right edge and on its command's baseline, also when it has "allowed once" before it. A long command ends in "…", 12
  before what follows it.
- Colours, as `States`: `ok` done; `danger` failed; `warn` refused, denied, running, waiting; `text-secondary` interrupted.
- "open in terminal" stands before the status (DQ-394, revised in the terminal's delta).
- **Inline code in a reply** is `title-ink`. **Change:** `Main` has it in `accent`, which is now the colour of links.

## To check

At 960 by 640 and 1440 by 900, in three themes, at 100, 125 and 150%:

- eight file calls in a row;
- a command with one tail line, and one with two, each followed by a file call;
- calls that arrive one by one, so that Only becomes First, and Last becomes Middle;
- an empty reply between two calls, streamed and loaded again;
- a row opened and closed in the middle of a run.

In each, a column of pixels down the middle of a box has one colour from its top line to its bottom line, but for text.
