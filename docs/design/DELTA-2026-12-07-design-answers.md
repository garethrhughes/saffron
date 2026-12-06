# Delta 2026-12-07: answers to the second round of design questions

Answers to every item open in the designer-questions note on 2026-12-07: slice 2d's DQ-65 to DQ-85, the items added
on 2026-12-02 while the first answers were built, and DQ-86 to DQ-88 from slice 3. As before, **As built** means
nothing changes, and **Change** says what does. Where an answer's text and a frame disagree, **the frame wins**; this
file says so where it matters.

New frames, on the canvas page **Answers 2026-12-07** and in this folder:

| Frame | Answers |
|---|---|
| `ThreadHeader.dc.html` | DQ-80, DQ-72, Diff or Changes, DQ-7 for the Changes button |
| `ChangesPanel.dc.html` | DQ-65 to DQ-79, DQ-82 to DQ-85, DQ-7 for the scope group and file rows |
| `ThreadReturned.dc.html` | DQ-86, in a thread |
| `AgentsMarkdown.dc.html` | DQ-88, the Markdown view with unsaved changes |
| `AgentsSheet.dc.html` | DQ-86 (every kind of value, the second miss), DQ-87, DQ-88 (saving, leaving) |

Changed frames: `Main`, `CommandBar`, `WsNew`, `WsApproval`, `WsFailed`, `WsRounds`, `WsDone`, `WsTerminal` (header: no
path, no key caps, Diff becomes Changes, a ⋯ button; the right panel's title becomes the Changes/Events switch),
`ThreadSingle` (no Events header button, seq column 36), `States` (the git guard's tail, running and waiting rows),
`ThreadCards` (the Always allow line; raised buttons 33 px), `Projects` (a thread in a missing project), `Dialogs` (the
⋯ menu holds Delete thread… only), `ProvidersCard` (Git in its own card; older git). All references and geometry files
are re-rendered.

## What the build has to change

1. **The thread header** (DQ-80): no folder path and no key caps; Events is not a header button; Diff is called
   **Changes**; a ⋯ button ends the row. Then, as it narrows: the title is cut, then the location chip becomes its icon
   and Terminal moves into ⋯, then Changes becomes the panel icon. The branch is always cut in the middle to 24
   characters.
2. **Not recorded is visible** (DQ-72, DQ-75): a warn dot on the Changes button, and a warn divider row in the
   transcript at the end of the turn.
3. **Long diff lines scroll sideways** (DQ-70), the whole diff together, with a fade at the right edge.
4. **Later hunks are a dashed divider naming their line** (DQ-69), not git's `@@ -a,b +c,d @@`.
5. **Tabs are 4 columns, and hidden characters show their code point** in a warn tag (DQ-74).
6. **R for a rename, in accent** (DQ-65).
7. **Sentences**: the empty panel (DQ-67), files not drawn (DQ-68), the notes (DQ-73, DQ-82, DQ-84), Git's reasons,
   the CLI's four missing ones, the Always-allow line, the git guard's tail.
8. **Git is its own card** on Providers, under the providers.
9. **Import from a folder…** replaces "Import a skill" on the Agents and skills side panel (DQ-87), and the preview's
   rows carry counts and open to list names.
10. **Save is filled while there are changes**, with Discard beside it; the side-panel row and Try in a thread follow
    (DQ-88).
11. **The returned block** gets a header row with a { } JSON toggle (DQ-86).

## Slice 2d: the Changes panel

Frame `ChangesPanel` unless said.

- **DQ-65.** As built: D `danger`, A `ok`, M the row's ink. Add **R** in `accent` for a rename, its path drawn
  `dir/{old → new}`.
- **DQ-66.** As built: at most 8 rows, then the list scrolls (overlay bar, item 6). A cut list ends "and 312 more files".
- **DQ-67.** One sentence in the diff area, 12.5 px `text-secondary`, a 14 px spinner while something is happening:
  - Scratchpad: "The Scratchpad has no repository, so changes aren't recorded here."
  - Not a repository: "This folder isn't a git repository, so changes aren't recorded."
  - Git missing or refused: "Saffron can't run git, so changes aren't recorded." and a small **Open Providers**.
  - Taking the baseline: "Recording the starting point…"
  - First turn still running: "Changes show when this turn ends."
  - No changes: "No changes in this round." / Whole thread: "No changes yet."
  - Can't be read: "These changes can no longer be read."
  - Too many: "Too many files changed to list: 12,408."
- **DQ-68.** One sentence under the file's `@@` line: "Binary file. 48 KB, was 44 KB." / "Too large to show: 3.2 MB." /
  "Only its mode changed: 644 → 755." / "A link, now to `../shared/config.json`." / "A nested repository. Saffron
  doesn't record inside it." / "Empty file." A cut diff ends "4,512 more lines not shown." (as built).
- **DQ-69.** Change: the first hunk keeps the frame's `@@ <path>`. Each later hunk is a dashed divider row with
  "Line 214" (its first new-side line), 11 px `text-secondary`. No line-number gutter: the panel is too narrow.
- **DQ-70.** Change: no wrapping. The whole diff scrolls sideways together (Shift+wheel, trackpad, Left and Right with
  the diff focused), a 24 px fade on the right edge while anything is cut, and the overlay bar at the foot. Fixed row
  heights stay. Lines are still cut at 2,000 characters.
- **DQ-71, DQ-81.** As the 2026-12-01 DQ-9 answer: 360 to 640 px, and under 1180 px wide the panel overlays the thread,
  so the composer keeps the thread's width and its chips fit. The 300 px narrowing goes.
- **DQ-72, DQ-75.** Change: both. An 8 px `warn` dot on the Changes button's corner, open or closed, until a later turn
  is recorded (accessible name "Changes, some changes weren't recorded"); and a divider row in the transcript at the
  end of the turn: warn triangle, "Changes from this turn couldn't be recorded.", a **Why** link that opens the panel,
  the time. Header order (DQ-72): Pause, Changes, Terminal, ⋯; Delete thread… and Events are in ⋯ (`ThreadHeader`).
- **DQ-73.** Under the list, one line each, 12 px `text-secondary`, a 12 px info icon: "Includes changes made outside
  this thread." / "Includes earlier turns whose changes couldn't be recorded on their own." / "2 files too large to
  record. 1 nested repository isn't recorded." / My checkout: "Everything that changed in this folder since the thread
  began." The failed-snapshot line sits above the list in `danger`: "Changes from the last turn couldn't be recorded."
- **DQ-74.** Change: tab width 4. A hidden or direction-changing character shows as its code point (`U+202E`) in a warn
  tag (Geist Mono 10, `warn` text on `warn` at 16%, radius 3). A variation selector straight after an emoji is not
  marked.
- **DQ-76.** Settled: Changes is Ctrl+Shift+D (2026-12-01).
- **DQ-77.** As built, drawn as Making a worktree: "Recording the starting point… Large folders can take a minute."
  after 5 s, a ghost Cancel.
- **DQ-78.** As built: cut in the middle (as DQ-30), so the start and the file name show.
- **DQ-79.** 2 px is the design; the reference's 1.5 is Chromium rounding. Where 2 puts a box past the 1 px tolerance on
  Linux, keep the build's 1.
- **DQ-82.** Keep a line while the thread is working, reworded: "Working. Showing round 1; round 2 shows when it ends."
  Nothing recorded and not recording: "Nothing recorded yet. Changes are recorded at the end of each turn."
- **DQ-83.** The ring is the 2026-12-01 ring, 2 px out; for the file list and the diff, which fill the panel to its
  edges, inset 2 px. Arrows choose at once (as built), as a radio group does.
- **DQ-84.** Same day: "Changes before 14:02 weren't recorded." Earlier day: "Changes before 5 Dec at 14:02 weren't
  recorded." Another year adds it: "before 5 Dec 2025 at 14:02".
- **DQ-85.** As built: "Reading changes…" with the spinner, after 300 ms. Nothing sooner, so a quick list never flashes.
- **DQ-7.** Scope buttons: the not-pressed one takes `hover-wash`; the group is disabled (50%) when there is nothing to
  list. File rows: hover `hover-wash`, pressed `press-wash`, the selected row no hover. The Changes button: the ghost
  button's states, accent border while open.

## Added 2026-12-02

- **Diff or Changes.** **Changes**, everywhere: the button, the shortcut's name, the panel. The frames are relabelled.
- **DQ-22 inline code.** Accepted: `surface-raised` behind the run, Geist Mono 12.5, no padding or radius.
- **Key cap icon size.** The frame's 11 px at stroke 2.2. The 2026-12-01 text was wrong.
- **DQ-23 menu extras.** For later. Removed from the Dialogs frame; the ⋯ menu holds Terminal and Events when they
  don't fit, then Delete thread….
- **DQ-53, three reasons.** Unsupported repository: "Saffron can't make worktrees in this kind of repository, so the
  agent works in this folder directly." No commits: "This repository has no commits yet, so there's nothing to make a
  worktree from. Make a first commit, or work in this folder." Project missing: DQ-51's sentence.
- **DQ-62.** "Commits that aren't on any other branch", as the frame says: commits the delete would lose. The owner
  accepted this on 2026-12-03 (ADR 0037).
- **Sizes where the text and the frame differ.** The frame, each time: info icon 13, worktree delete dialog 520 (440
  for the others), event kind column 108, raised buttons 33 (ThreadCards is redrawn at 33; WsFailed's Stop the thread
  is 33), status marks where the geometry puts them.
- **Providers.**
  - Git's reasons, each its own sentence: another account can change it (as drawn); a script: "This git is a script,
    not a program, so Saffron won't run it."; no version at all: "This git didn't answer with its version, so Saffron
    won't run it."; too old or version unknown (ADR 0045): status **Older than 2.35.2** or **Version not known** in
    `warn`, "Older git can be made to run another account's commands from a repository it owns. Some systems patch
    this (Ubuntu 22.04's 2.34.1 is patched). Use it only if yours is.", Check again and **Use this git anyway** (ghost,
    `warn` text). Chosen: "older than 2.35.2, chosen by you".
  - Git is Saffron's, not a provider's: one **Tools Saffron runs** card under the providers.
  - The CLI's missing sentences: Not safe to run: "Another account can change this file, so Saffron won't run it. Fix
    its permissions, then Check again." Check failed: "Saffron couldn't finish checking this version. Check again." Not
    supported here: "Claude Code can't be used on this operating system yet." (no button). Not checked: "Saffron hasn't
    checked this version yet." with **Check now**.
- **Side panel and footer.** "Keychain unavailable" and "Keychain locked" with the `danger` dot; "Claude Code not
  checked" with the ring. The footer row is always a button to Providers. A thread of a missing project offers
  **Delete this thread…** (danger) with "This project's folder isn't at … any more. Put it back to carry on, or delete
  this thread."; deleting the last thread makes Remove available. The fixture banner before the pill: accepted. An
  empty Scratchpad draws no row for an unsent thread: confirmed.
- **Transcript.** The git guard's tail is Saffron's own sentence, never the agent's: "Saffron makes commits and pushes
  itself. Agents can't." When Always allow isn't offered: "Only a plain command can be always allowed. This one has a
  pipe, a redirect or a substitution." Running and waiting tool rows draw the working dot and the needs-you diamond
  before their word (States).
- **Popover and menus.** Width 240 to 360; past that, second lines wrap. Branch ages: "now" under a minute, "12 min",
  "3 h", "2 d", "5 w", then the date ("12 Oct"). Static model and permissions chips while there's no choice: accepted.
  The ⋯ menu opens below its button, right edges aligned; covering the scope switch while open is fine. The side-panel
  row's context menu should use the popover's look; GTK's native menu is accepted until the popover can be a context
  menu. The view switch in place of the "Changes" title: yes, and the frames now draw it. The seq column is 36.

## Slice 3

- **DQ-86, returned fields.** Frames `ThreadReturned`, `AgentsSheet`. As built, with a header row: "RETURNED" (10 px
  label), the field count, and a small **{ } JSON** toggle at the right that swaps the rows for the raw JSON
  (read-only, Geist Mono 12.5). Rows: name in Geist Mono 12 `text-secondary` in a 150 px column; value in body text
  13.5. `one_of`: the status mark and the value in Geist Mono, coloured by meaning where the value is one Saffron knows
  (approved, done, passed in `ok`; changes_requested, failed in `danger`; anything else `warn` with the diamond only if
  it asks for the user, else `text-primary`). Numbers and booleans Geist Mono. An empty list "None", an absent optional
  field "Not returned", both `text-secondary`. The block is full transcript width, never scrolls, never cuts. The
  sentences are right, contracted: "Asked again: the reply didn't match the declared fields." as a divider row with
  the retry icon and time; the second miss's card: "The agent didn't return the fields it declares. It was asked
  twice." with Retry, **Open the agent**, Stop the thread.
- **DQ-87, import.** Frame `AgentsSheet`. Both places: the agent chip's pinned last item (as built), and **Import from a
  folder…** on the Agents and skills side panel in place of "Import a skill". One dialog, 600 px: the sentence naming
  the folder and the destination in Geist Mono; then one row per finding with an icon and a count (agents to import,
  the skill made from the shared files, not imported, summary-only, tools and models left out, links not brought in,
  files kept), each opening to list its names; the flagged-lines row last and the only one in `warn`; a line on what
  Rewrite does; Cancel (focused), Import as written, **Import and rewrite** (filled). No flagged lines: Cancel, Import.
  Nothing found: "Nothing to import here", what it looked for, Pick another folder…, Close.
- **DQ-88, the Markdown view.** Frames `AgentsMarkdown`, `AgentsSheet`. As built, the editor gains a line-number gutter
  and a 3 px accent bar beside changed lines. Save stays on the line under the editor: "Unsaved changes" with an
  accent dot on the left, **Discard** (bare) and **Save** (filled) on the right; "Saved" and a disabled Save when
  clean. Ctrl+S (⌘S) anywhere on the screen. A refusal: danger cross and "Not saved. Line 7: …", the line tinted in the
  editor. Changed on disk: warn triangle, the sentence, **Reload**; nothing overwrites it. Try in a thread is
  unavailable while there are changes (tooltip "Save or discard your changes first."), and the side-panel row carries
  the accent dot. Leaving asks "Discard changes?" as built. A skill opens its SKILL.md here until the Skills screen.
