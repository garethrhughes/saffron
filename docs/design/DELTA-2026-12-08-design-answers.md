# Delta 2026-12-08: answers to DQ-108 to DQ-152

Answers to the questions raised on 2026-12-07 while building the third round, the Skills screen and manager (features
0011, 0012), the slice 3 code review's fixes (ADR 0054) and workflows (feature 0013). As before, **As built** means the
build's placeholder stands, and **Change** says what is different. Where an answer's text and a frame disagree, **the frame
wins**. Sentences are written as they should appear, contractions included.

New frames, on the canvas page **Answers 2026-12-08** and in this folder:

| Frame | Answers |
|---|---|
| `SkillsDetails.dc.html` | DQ-109, DQ-110, DQ-116 to DQ-121, DQ-128, DQ-138 to DQ-140 |
| `WorkflowRows.dc.html` | "Frames needed" (the chip's Workflows section, the step header in every state, the handoff log row), DQ-124, DQ-145, DQ-146, DQ-148, DQ-150 to DQ-152 |

`WorkflowRows` draws each row at its real size (the step headers at the transcript's 760), so its geometry file can be a
spec for those rows; the notes around them are not.

Changed frames: `ThreadHeader` (the ⋯ menu is 240), `Details` (the overlaid panel is `surface`; short arrays one value
per line), `Skills` (the switch is 36 × 20; the files column is 220 and shows a subfolder path). Their references and
geometry files are re-rendered.

## What the build has to change

1. **Reload with unsaved changes asks first, and offers Save mine over it** (DQ-128).
2. **Export says nothing when it works**: the button reads "Exported" for 3 s and the path is announced (DQ-117).
3. **Add a file** is a labelled box with no buttons; Enter adds, Esc cancels (DQ-109). The files column is 220 wide.
4. **The Add popover names agents left out for having no Read** (DQ-118).
5. **A skill file Saffron can't open** gives its one reason, not every reason (DQ-138).
6. **Workflow rows in the chip's list** carry an icon, the agents on a second line and "N steps"; unavailable ones stay,
   dimmed, with their reason (DQ-124). The model chip reads "per step" and isn't a button.
7. **Sentences**: DQ-129, DQ-130, DQ-133's title, DQ-146, DQ-148, DQ-149, DQ-151 below.
8. **Frame agreements**: ⋯ menu 240, overlaid panel `surface`, the switch 36 × 20.

## Skills (feature 0011)

- **DQ-108.** Settled by the 2026-12-07 review: New agent ends the Agents section and New skill the Skills section, each
  making its file without asking. There is no choice to offer, and no dialog.
- **DQ-109.** Change: "Add a file" becomes a labelled box ("New file") in its place, focused, for a path relative to the
  skill, in Geist Mono 12; under it "Enter adds it, Esc cancels." in 11 px `text-secondary`. Enter makes the empty file
  and opens it; Esc, or focus leaving an empty box, cancels. No Add and Cancel buttons (the column has no room for two).
- **DQ-110.** As built: full paths (`references/api.md`) in Geist Mono, SKILL.md first, then by path; no tree. The
  column widens to **220**; a longer path is cut in the middle so its file name shows, with the whole path in a tooltip.

## Agents screen

- **DQ-111.** Accept: keep GTK's whole-pixel text. Don't switch the app to fractional metrics for this. The geometry check
  compares y and h for header controls whose width comes from text, and allows 3 px on their x and w.

## Thread header and right panel

- **DQ-112.** **240**. ThreadHeader is corrected.
- **DQ-113.** **`surface`**, as docked: it is the same panel. Details is corrected.
- **DQ-114.** Focus goes back to the **Changes** button in the header, the control that opened it. If Changes is in ⋯ at
  that width, to ⋯. When the panel was opened by its shortcut from somewhere else, focus goes back to where it was.

## Transcript

- **DQ-115.** As built: one value per line, Saffron's own pretty-printing. Details is corrected.

## Skills manager (feature 0012)

- **DQ-116.** As built, drawn (`SkillsDetails`): the item opens in place with an accent border; labelled boxes **Address**
  (focused, placeholder `https://github.com/owner/repo`) and **Folder in the repository** (optional, placeholder
  `skills/caveman`); "Public https addresses only. Saffron fetches it with no password or token."; Cancel and
  **Import** (filled; unavailable while the address is empty). Enter imports. While fetching, the boxes are read-only and
  Import shows the spinner and "Fetching…"; Cancel stops it. Only one import item is open at a time.
- **DQ-117.** Change: no dialog on success. The Export button reads "Exported" with a 12 px `ok` check for 3 s, and a
  screen reader is told "Exported to {path}." A refusal opens a dialog titled "The skill wasn't exported" with its
  reason and Close.
- **DQ-118.** As built, plus one line: a popover under the chip (240 to 360), heading "Add to an agent", rows of agents
  with their model. When agents were left out for having no Read, a last line under a divider names them: "release can't
  carry skills: it has no Read in its tools." / "release and triage can't carry skills: they have no Read in their
  tools." With nothing to add: "Every agent here carries it." (and the no-Read line if there is one).
- **DQ-119.** As built: "Not imported: made here." in 12.5 px `text-secondary`, Geist (it's a sentence), no Import again.
- **DQ-120.** As built: the file names in Geist Mono `title-ink`.
- **DQ-121.** The States frame's off look (`surface-raised` track, thumb left). The switch is **36 × 20** everywhere;
  Skills is corrected from 34. When off, the sentence adds "Its scripts run without asking."
- **DQ-122.** As built: 360, wrapping between words, and anywhere inside a path or a long word.
- **DQ-125, DQ-126.** As built.
- **DQ-127.** As built.

## From the code review's Minors and nits

- **DQ-128.** Change (`SkillsDetails`). With unsaved changes the line reads "The file changed on disk, and you have unsaved
  changes here." with **Save mine over it** (ghost; saves the editor's text over the file through the usual save path)
  and **Reload…** (raised), which asks: title "Reload and lose your changes?", body "`{file}` changed on disk. Reloading
  shows that version, and the changes you made here are gone.", Cancel (focused) and **Reload** (danger). Without
  unsaved changes it stays as built: Reload at once.
- **DQ-129.** Change: "Add Read to tools: the agent needs it to read its skills."
- **DQ-130.** Change: "This provider doesn't offer the model {name}."
- **DQ-131.** As built (the agent reads these, not you).
- **DQ-132.** As built.
- **DQ-133.** As built, titled "The import stopped part way".
- **DQ-134.** As built.
- **DQ-135, DQ-136, DQ-143.** As built.
- **DQ-137.** As built.
- **DQ-138.** Change: one reason, the one that applies: "Saffron can't open this file: it isn't text." / "…it's a
  link." / "…it isn't a regular file." / "…it's in a folder Saffron can't read." / "…its name has a character Saffron
  doesn't open." The row is `text-secondary` with an 11 px warn triangle.
- **DQ-139.** Change, shorter: "An imported skill can carry code. Saffron couldn't read all of this one's files, so it
  can't say whether it has any."
- **DQ-140.** As built; the box keeps its text, its border turns `danger`, the sentence is under it in 11 px `danger`.
- **DQ-141.** As built, with the plural forms written out: "1 agent left without the shared rules, as it has no Read to
  read them with: architect" / "3 agents left without the shared rules, as they have no Read to read them with: …".
- **DQ-142.** As built.
- **DQ-144.** As built.

## Workflows (feature 0013)

- **Frames needed.** Yes: `WorkflowRows` draws the chip's Workflows section, each step header state, and the handoff
  row at real size.
- **DQ-124.** Change (`WorkflowRows`). Under a divider after the agents, heading "Workflows". Each row: the 13 px
  workflow icon in `text-secondary`, the workflow's name, its steps' agents joined by → as a second line (12 px
  `text-secondary`), and "N steps" in Geist Mono 11 at the right. The chosen one has the accent check and
  `surface-active`. A workflow that can't run is listed, dimmed to 55%, unavailable, with its reason as the second line
  and its tooltip. Chosen, the chip shows the icon and name; the model chip reads "per step" in `text-secondary`, with
  no chevron and the tooltip "Each step uses its agent's model".
- **DQ-145.** As built.
- **DQ-146.** Change: no slice names in the UI. "A step uses thread.diff, which this version of Saffron can't give
  yet."
- **DQ-147.** As built.
- **DQ-148.** Change: name the skill where it is known, after "The workflow couldn't be started:": "two of its
  agents carry different skills named {name}." (as built when it isn't; corrected 2026-12-14, DQ-155).
- **DQ-149.** Change: "The workflow couldn't be loaded."
- **DQ-150.** As built, drawn: Done is Handed off's look with "Done"; Failed is the 12 px cross and "Failed" in
  `danger`. No outcome: nothing after the rule.
- **DQ-151.** Change, contracted, for both: "The workflow couldn't be started: {reason}" and "The agent couldn't be
  started: {reason}", the reason starting lower case.
- **DQ-152.** As built.
- **The handoff row** in the event log: as built, `from → to` and nothing else, drawn at ThreadSingle's sizes.
