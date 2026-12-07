# Delta 2026-12-07 (third round): answers to DQ-89 to DQ-107

Answers to the nineteen questions raised while building the 2026-12-07 answers (see
[DELTA-2026-12-07-build-plan.md](DELTA-2026-12-07-build-plan.md)). As before, **As built** means the build's interim
choice stands, and **Change** says what is different. Where an answer's text and a frame disagree, **the frame wins**.

New frame, on the canvas page **Answers 2026-12-07 (third round)** and in this folder:

| Frame | Answers |
|---|---|
| `Details.dc.html` | DQ-89, DQ-90, DQ-91, DQ-92, DQ-100, DQ-101, DQ-105 (with DQ-102), DQ-106, DQ-107 |

Changed frames: `Dialogs` and `ThreadHeader` (Events is always in ⋯, with a list icon), `ThreadSingle` (⋯ is 30×31),
`ThreadHeader`, `ChangesPanel`, `ThreadReturned` and `States` (Main's branch glyph), `Main`, `ThreadReturned` and
`States` ("· worktree" in `text-secondary`), `Agents` and `AgentsMarkdown` (every View segment is weight 500, so the
group sits at the same x in both). Their references and geometry files are re-rendered.

## What the build has to change

1. **Events is always in the ⋯ menu** (DQ-89), at every width, with a list icon. Terminal joins it only when it leaves
   the row.
2. **Tooltips carry the keys as a second part** (DQ-92): "Changes" then "Ctrl Shift D" in Geist Mono `text-secondary`,
   no parentheses.
3. **The overlaid right panel** (DQ-91) gets a left-edge shadow; no scrim; clicking the thread doesn't close it.
4. **"Too many files changed to list"** names the bound, not a count (DQ-95).
5. **The import preview's no-findings sentence** (DQ-106) and the order of its rows (DQ-107).
6. **The Tools Saffron runs card** draws every state as a row of the card (DQ-105), not the older-git block inside it.
7. **Frame agreements** (DQ-93): ⋯ is 30×31, Main's branch glyph, "· worktree" in `text-secondary`, View segments all
   weight 500.

## Thread header and right panel

- **DQ-89.** Change: not intended. Events is in ⋯ at every width, above a divider and Delete thread…; when Terminal
  leaves the row it goes first in the menu. Choosing Events opens the panel on Events, or switches it there. Its menu
  icon is a list (the page icon is the Scratchpad's, DQ-90). Frames `Details`, `Dialogs`, `ThreadHeader`.
- **DQ-90.** As built: the side panel's page icon, as the full Scratchpad chip already draws it. Tooltip "Scratchpad".
- **DQ-91.** Change. A shadow on the left edge only, `-12px 0 32px pop-shadow`, beside its 1 px border. No scrim: the
  thread stays live (it scrolls, its buttons work, the composer keeps its width and focus). Clicking the thread does
  **not** close the panel; it closes from Changes in the header, its close button, Ctrl+Shift+D, or Esc with focus
  inside it. No slide. Widening past 1180 docks it again at its width. Frame `Details`.
- **DQ-92.** Change: the name, then 10 px later the keys in Geist Mono 11 `text-secondary`, spelt as the menus spell
  them ("Changes  Ctrl Shift D", "Changes  ⌘D"). The tooltip is 12 px `title-ink` on `panel-bg`, 1 px border, radius 6,
  padding 4 × 8, 6 px under its control; after 600 ms of hover, at once on keyboard focus. The control also carries
  `aria-keyshortcuts`. A tooltip with no key has no second part. Frame `Details`.
- **DQ-93.** ⋯ is **30×31** everywhere (ThreadSingle is corrected). The branch glyph is **Main's** everywhere
  (ThreadHeader, ChangesPanel, ThreadReturned and States are corrected). "· worktree" is **`text-secondary`** (Main,
  ThreadReturned and States are corrected). The View group: the two frames differed because the pressed segment was
  weight 500 and the other 400; every segment is now weight 500 whether pressed or not, and the group sits at x 1158 in
  both frames. The geometry check can compare x again.

## Changes panel

- **DQ-94.** As built: "Only its name changed." A rename that also changed its content shows its diff as usual; a
  rename that also changed its mode uses DQ-68's mode sentence.
- **DQ-95.** Change: drop the count, say the bound: "More than 10,000 files changed, too many to list." with the
  engine's real bound in place of 10,000, formatted with thousands separators.
- **DQ-96.** As built: the fixed 20.4 px diff row, text centred. The divider is a row of the diff, so it keeps the diff's
  rhythm.
- **DQ-97.** As built: the panel's sentence only. The thread's start doesn't wait for the baseline, and the composer
  line is dropped from DQ-77.

## Transcript

- **DQ-98.** As built: `needs_you`, `needs_input` and `needs_info` ask for the user (warn, the diamond). Anything else
  Saffron doesn't know is `text-primary` with no mark.
- **DQ-99.** As built: no tail. The guard couldn't read the command, so it can't say it was a commit or a push. The
  refusal's own sentence stands alone.
- **DQ-100.** Change. Padding 10 × 14 (12 at the foot); Geist Mono 12.5, line height 1.6, `text-primary`, no syntax
  colours; Saffron's own pretty-printing, 2-space indent; long strings wrap, breaking anywhere if they must. The toggle
  on: accent border and `title-ink` text (the Changes button's open look) with `aria-pressed`; hover `hover-wash`;
  focus the ring. Per block, not remembered. Frame `Details`.
- **DQ-101.** Every link: `link`, underlined at rest; hover `link-hover` and a 2 px underline; pressed as hover; focus
  the 2 px ring, 2 px out, radius 3. Frame `Details`.

## Providers and side panel

- **DQ-102.** As built: **Not safe to run** with the danger cross, for a script and for no version, with their
  sentences from 2026-12-02. No version number is shown when git gave none.
- **DQ-103.** As built: weeks up to 8 ("7 w"); from 8 weeks, the date ("12 Oct"); another year adds it ("12 Oct 2025").
- **DQ-104.** As built: up to 360. The frame's 340 is its content's width, inside the 240 to 360 range.
- **DQ-105.** Change: every state is a row of the one card, laid out as Ready (name and version, path, status at the
  right, then the sentence and its buttons). New states drawn: **Checking** (spinner, after 300 ms, nothing to press);
  **Not found**: "Saffron can't find git, so projects work in the folder directly and changes aren't recorded. Install
  git, then Check again."; a script; no version; and older git chosen by you (Ready, "Older than 2.35.2, chosen by
  you.", a ghost **Stop using it** that returns to the warning). Frame `Details`; Not safe to run and Older than 2.35.2
  stay as `ProvidersCard` draws them.

## Agents and skills

- **DQ-106.** Change: name the folder the person picked and describe what Saffron looks for by its shape: "Saffron
  looked in `~/code/billing` for agent and skill files: Markdown files that start with a name and a description. It
  found none." Then **Pick another folder…** and **Close** (focused). Frame `Details`.
- **DQ-107.** As built: both rows show, like the others (icon, count, sentence, opening to the names), and neither stops
  the import. "descriptions cut to 500 characters" takes the info icon; "files Saffron can't read: not text, or not
  UTF-8" takes the cross. Order: what is imported; what changes on the way in (cut descriptions, tools and models left
  out, links not brought in); what is left alone (kept, not imported, can't read); flagged lines last, the only warn
  row. Frame `Details`.

## Added after review: the Agents and skills side panel, and a simpler import

From the owner's comment on the Agents screen. Frames `Agents`, `AgentsMarkdown`, `Skills`, `AgentsSheet`, `Details`.

- **Each section owns its New button.** **New agent** ends the Agents list and **New skill** ends the Skills list; "New
  agent or skill" goes. **Import from a folder…** sits below both, after a divider (a folder can hold both).
- **Headings read as headings.** Section headings are 12.5 px weight 600 `title-ink`, sentence case, with the count in
  Geist Mono `text-secondary` ("Agents 7"); the panel's own title stays the small uppercase label. A 1 px
  `border-color` divider, inset 9 px with 10 px above and below, separates Agents, Skills and the import action.
- **The import dialog is simpler** (replaces DQ-87's row per finding). Three rows, each opening to its list: what will
  be imported; what was left out or changed on the way in (agents that drive others, summary-only roles, tools and
  models, cut descriptions, outside links, files kept, files Saffron can't read); and the flagged lines, the only warn
  row. Rewrite is a checkbox, on by default: "Add an "In Saffron" note to those files" with "So agents leave committing
  to you. Their own words are left alone." Buttons: Cancel (focused) and **Import**. With no flagged lines there is no
  checkbox. DQ-107's two kinds are lines in the second row's list.
- **Nothing to import** in `AgentsSheet` now uses DQ-106's sentence.
