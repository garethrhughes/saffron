"""What of a text that scrolls was drawn, in the pixels: a line can be inside its pane and painted over all the same.

A colour of its own on a scroll view did that: GTK gives it to the 40 px at the pane's top and bottom that say that there is more, and they lie over the
text (feature 0047). So a drive that reads a text to its end looks at the screen at each step, and at the end every line has to have been there whole.
"""
import statistics

import xinput

# A line that is drawn whole has about as much ink each time: its height is a fraction, so a row of its neighbour's letters can be taken with it or not.
SAME = 0.85
# Lines of the same words with another number in them differ by a figure or two.
ALIKE = 0.8


class Reading:
    """Follows the lines of one text. `alike` for lines of about the same letters: then none may have much less ink than the others."""

    def __init__(self, alike=True):
        self.alike = alike
        self.inks = {}
        self.known = set()
        self.looks = 0

    def look(self, pane, lines):
        """`pane` is what the text shows in, left, top, right and bottom on the screen, without the scroll bar; `lines` each line's top and bottom there, by its key."""
        left, top, right, bottom = pane
        self.known |= set(lines)
        self.looks += 1
        _, _, rows = xinput.pixels()
        # The room beside the text: what most of its first column is.
        column = [rows[y][left * 3:left * 3 + 3] for y in range(top, bottom)]
        ground = max(set(column), key=column.count)
        for key, (first, last) in lines.items():
            # Places are whole pixels here and fractions in the app.
            if first < top - 1 or last > bottom + 1 or last <= first:
                continue
            ink = sum(self.ink(rows[y][left * 3:right * 3], ground) for y in range(max(first, top), min(last, bottom)))
            self.inks.setdefault(key, []).append(ink)

    @staticmethod
    def ink(row, ground):
        """How much of a row of pixels is letters: none of one that is all of another colour, as the edge of what is beside the pane."""
        apart = [abs(value - ground[index % 3]) for index, value in enumerate(row)]
        return 0 if sum(value > 0 for value in apart) > 0.9 * len(apart) else sum(apart)

    @property
    def seen(self):
        """The lines that were drawn whole at least once."""
        usual = statistics.median(max(inks) for inks in self.inks.values()) if self.inks else 0
        return {key for key, inks in self.inks.items() if max(inks) > (ALIKE * usual if self.alike else 0)}

    @property
    def unseen(self):
        """The lines that never were."""
        return sorted(self.known - self.seen)

    @property
    def painted_over(self):
        """The lines that were inside the pane once with less ink than another time, or with too little each time: something lay over them."""
        return sorted(key for key, inks in self.inks.items() if key not in self.seen or min(inks) < SAME * max(inks))
