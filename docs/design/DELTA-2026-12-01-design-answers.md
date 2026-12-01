# Delta 2026-12-01: answers to the open design questions

Answers to every item in the designer-questions note as it stood on 2026-12-01 (items 1 to 23, DQ-1 to DQ-64, and the
unnumbered items under slice 0 and slice 1). Each answer says what to build. Where the build's minimal state is right, the
answer says **As built** and nothing changes. Where it is not, the answer says **Change** and what to change.

New frames are on the canvas page **Answers 2026-12-01** and in this folder:

| Frame | Answers |
|---|---|
| `States.dc.html` | Item 1 / DQ-7 (button states), items 2, 6, 17, DQ-1, DQ-4, DQ-9 (splitters), DQ-20, DQ-30, DQ-31/39, DQ-33, DQ-34, DQ-53 and DQ-63/64 (chips) |
| `CommandBar.dc.html` | Item 4 |
| `FirstRun.dc.html` | DQ-3 (first run), DQ-15, DQ-19 (empty panel), DQ-59, footer when not connected |
| `ProvidersCard.dc.html` | DQ-2, DQ-12, DQ-13, DQ-14, DQ-27, DQ-29, DQ-53 (Git line), DQ-56 |
| `ThreadSingle.dc.html` | DQ-16, DQ-17, DQ-22, DQ-26, DQ-28, DQ-33, streaming |
| `ThreadCards.dc.html` | DQ-10, DQ-18, DQ-32, DQ-35 to DQ-47 |
| `Projects.dc.html` | DQ-8, DQ-48 to DQ-61, DQ-63, DQ-64 |
| `Dialogs.dc.html` | DQ-23, DQ-24, DQ-25, DQ-50, DQ-62, already running, update available, fixture banner |
| `SettingsGeneral.dc.html`, `SettingsProjects.dc.html`, `SettingsAppearance.dc.html`, `SettingsKeyboard.dc.html` | DQ-3 (Settings), item 5 / DQ-6 |
| `RunHistory.dc.html` | DQ-3 (Run history) |

Existing frames changed: all 17 (avatar removed, link colours, mark hidden from assistive tech, key caps per platform), `WsApproval` (DQ-47),
`WsNew` (status-mark margin, Open folder), `Main` and `RunView` (DQ-5), `WsApproval`, `WsDone`, `WsFailed`, `WsRounds`
(DQ-5 model chip), `Agents`, `Skills`, `WsDone`, `Schedules` (DQ-1). References and geometry files are re-rendered for all thirty frames. With the avatar gone, the rail's Settings button sits 34 px lower in every geometry file, where the build already draws it.

## What the build has to change

Most answers confirm the build. These do not:

1. **Focus ring** (item 1): 2 px solid `focus-ring` (the accent) with a 2 px gap, not 35% accent. Filled buttons and the
   rail's New thread tile get their own hover and pressed fills, so the wash is no longer invisible on them.
2. **Enter starts a new thread** (item 3, DQ-21): Enter sends in both composer forms; Shift+Enter adds a line; the
   primary modifier with Enter also sends. The key cap beside Start thread shows the return icon alone.
3. **Diff and Terminal shortcuts on Linux and Windows** (item 5, DQ-6): Ctrl+Shift+D and Ctrl+Shift+T.
4. **Window title** (item 7): the thread's title, then " — Saffron".
5. **Chip lists open upward as a popover** over the thread (DQ-61), not pushing the composer up.
6. **Deleting a worktree thread is a dialog** (DQ-62), not a band.
7. **The event log is a view of the right-hand panel** (DQ-16), beside Changes, not a panel under the transcript.
8. **The notification is sent only when the window is not focused** (DQ-40).
9. **The app mark is hidden from assistive tech**; the name beside it is read.
10. **New roles in `tokens.css`** (DQ-1, item 17, the mark colours, item 1). The build's carried names map as in DQ-1 below.
11. **Composer placeholders** and a handful of sentences (slice 1 wording, below).

Everything else is as built, or new where nothing was built.

## New colour roles

Added to `tokens.css`, per theme where the value differs. All `color-mix` roles are derived, as the generator already
supports.

| Role | Dark | Light | Flexoki Dark | Use |
|---|---|---|---|---|
| `hover-wash` | `color-mix(title-ink 8%, transparent)` | same | same | Hover on any transparent button, row or chip |
| `press-wash` | `color-mix(title-ink 14%, transparent)` | same | same | Pressed |
| `primary-hover` | `color-mix(primary 86%, title-ink)` | same | same | Filled button hover |
| `primary-press` | `color-mix(primary 74%, title-ink)` | same | same | Filled button pressed |
| `rail-action-hover` | `color-mix(rail-action 86%, rail-icon-active)` | same | same | New thread tile hover |
| `rail-action-press` | `color-mix(rail-action 80%, rail-bg)` | same | same | New thread tile pressed |
| `focus-ring` | `accent` | `accent` | `accent` | Keyboard focus everywhere except the top bar |
| `bar-hover`, `bar-press` | `rgba(255,255,255,.10)`, `.16` | same | same | Top bar and rail buttons (the bar is always dark, so literal on purpose, like the bar's other white-with-alpha values) |
| `bar-focus` | `rail-indicator` | same | same | Focus ring in the top bar and rail |
| `link`, `link-hover` | `accent`, `color-mix(accent 75%, title-ink)` | same | same | Replaces `#61afef` / `#7cc0f5` |
| `switch-thumb` | `#ffffff` | `#ffffff` | `#f2f0e5` | Replaces the raw white thumb |
| `tag-1` … `tag-4` | `#56b6c2` `#d19a66` `#c678dd` `#98c379` | `#0e7490` `#b45309` `#7c3aed` `#15803d` | `#3aa99f` `#da702c` `#8b7ec8` `#879a39` | Skill dots, in order of first use; `#06b6d4` becomes `tag-1`, `#f59e0b` becomes `tag-2` |
| `attention-bar` | `#fbbf24` | same | same | The pill's diamond (item 17). Same value as `saffron-gold`, kept separate because one is status and the other is brand |
| `mark-petal-centre`, `mark-petal-side`, `saffron-gold` | `#a78bfa`, `#8b5cf6`, `#fbbf24` | same | same | The small mark. Brand colours: the same in every theme. The build's `MarkPetalCentre`, `MarkPetalSide`, `SaffronGold` are the right names |
| `win-close-hover`, `win-close-press`, `win-close-ink` | `#c42b1c`, `#a72414`, `#ffffff` | same | same | Windows close button (platform colours) |
| `scroll-thumb`, `scroll-thumb-hover` | `color-mix(text-secondary 40%, transparent)`, `65%` | same | same | Overlay scroll bars |
| `scrim` | `color-mix(rail-bg 55%, transparent)` | same | same | Behind the command bar and dialogs |
| `pop-shadow` | `color-mix(rail-bg 50%, transparent)` | same | same | Popovers and dialogs: `0 12px 32px pop-shadow` |

The build's `TopBarAttention` becomes `attention-bar`.

## From the build spikes

**Item 1 / DQ-7, button states.** Frame `States`. One rule per kind; disabled is always 50% opacity and no hover.

| Kind | Hover | Pressed | Focus |
|---|---|---|---|
| Transparent (ghost, chip, row, icon) | `hover-wash` fill | `press-wash` fill | ring |
| Raised (`surface-raised` with border) | `hover-wash` over the fill | `press-wash` over the fill | ring |
| Filled (`primary`) | `primary-hover` | `primary-press` | ring |
| Danger (danger text, border) | `color-mix(danger 12%, transparent)` fill | `20%` | ring |
| Top bar and rail icons | `bar-hover` | `bar-press` | `bar-focus` ring |
| New thread tile | `rail-action-hover` | `rail-action-press` | `bar-focus` ring |
| Selected rail button, selected row | no change (already marked) | `press-wash` | ring |
| Linux window buttons (24 px round, `rgba(255,255,255,.12)` at rest) | `.20` | `.28` | `bar-focus` ring |
| Windows minimise and maximise (46 by 44) | `bar-hover` | `bar-press` | inset ring |
| Windows close | `win-close-hover`, glyph `win-close-ink` | `win-close-press` | inset ring |
| macOS traffic lights | drawn by the system | | |

The focus ring is 2 px solid, 2 px outside the control, following its radius; inside the Windows buttons it is inset,
because they touch the window edge. Focus shows only for keyboard focus (`:focus-visible`), never after a click.

**Item 2, window corners.** 10 px on Linux when Saffron draws its own frame, with a 1 px inner border of
`color-mix(title-ink 10%, transparent)` so the edge holds on a dark desktop. Square when maximised, tiled or full screen.
On Windows 11 and macOS the system rounds the window: draw nothing. The build's provisional 10 px is the answer (item 22).

**Item 3 and DQ-21, composer keys.** Change. Enter sends in both forms; Shift+Enter adds a line; Ctrl+Enter (⌘↵ on
macOS) also sends, so either habit works. The key cap beside Start thread shows the return icon only (`corner-down-left`,
12 px, drawn as a shape because Geist Mono has no ↵). The reply composer shows no key cap.

**Item 4, the command bar.** Frame `CommandBar`. Opens from the top bar's field, Ctrl+K (⌘K), and Ctrl+Shift+K from
anywhere including the terminal. A 640 px panel, 8 px under the top bar, centred on the window, over a `scrim`. The field
is 48 px, 15 px text. Results are grouped: **Threads** (title, project, status mark), **Go to** (destinations), **Commands**
(New thread, Open folder, Toggle diff, Toggle terminal, Switch theme, with key caps), **Agents** and **Workflows** once
they exist. Rows 36 px, selected row `surface-active`, at most 8 per group, 440 px list maximum, then it scrolls. The foot
row is 32 px, 12 px `text-secondary`, with the keys. Typing filters all groups; an empty query shows Recent threads and
Commands. Esc or a click on the scrim closes; focus returns to where it was.

**Item 5 and DQ-6, shortcut collisions.** Change. On Linux and Windows the two shortcuts that clash with a shell take
Shift: **Ctrl+Shift+D** (Changes) and **Ctrl+Shift+T** (Terminal), everywhere, not only in the terminal, so the key cap
never changes under the user. Ctrl+O and Ctrl+K stay; the new Events view is Ctrl+Shift+E (⌘E). While the terminal has focus every key goes to the shell except
Ctrl+Shift+letter shortcuts and Ctrl+` (back to the composer). macOS is unchanged (⌘D, ⌘T, ⌘O, ⌘K). New thread is Ctrl+N (⌘N) and Settings Ctrl+, (⌘,). The Keyboard
settings page lists all of them (frame `SettingsKeyboard`).

**Item 6, composer scroll bar.** Overlay, never a track: a 6 px thumb, radius 3, `scroll-thumb`, 3 px in from the
composer's right edge, shown while scrolling and while the pointer is over the input, fading out after 800 ms;
`scroll-thumb-hover` and 8 px wide under the pointer. The same bar everywhere a pane scrolls. The composer grows to
240 px of text, then scrolls.

**Item 7, window title.** Change. The open thread's title, then " — Saffron" ("Model calls behind a Provider — Saffron");
"Saffron" alone when no thread is open. A settings page or destination uses its name ("Providers — Saffron").

## From the slice 2c design, projects

Frame `Projects` unless said.

- **DQ-48 and DQ-8.** A chip with a chevron opens a popover list: minimum 240 px wide, at most 360 px tall, `panel-bg`,
  1 px `border-color`, radius 10, `pop-shadow`, 4 px padding. Rows 32 px, radius 7, a check on the current choice,
  a second line in 12 px `text-secondary` where the choice needs a word (My checkout's warning). Section labels as the side
  panel's (10 px uppercase). A list over 8 items gets a filter field at its top (the base list always does). The project
  chip's list ends with "Open folder…"; the base list shows local branches, then remote-tracking ones, each with its age.
- **DQ-49.** As built: `<branch> · worktree`. The base goes in the chip's tooltip and accessible name ("from main at
  a1b2c3d").
- **DQ-50 and DQ-62.** Change: a dialog (frame `Dialogs`), because three answers and two warnings do not fit a band.
  440 px, radius 12. Title "Delete this thread?", the thread's title in the body, then the warnings as rows with the warn
  triangle: "The worktree has 3 changes that aren't committed." and "Branch `saffron/…` has 2 commits that aren't on any
  other branch." Buttons, right to left: **Delete thread and worktree** (danger), **Delete thread, keep worktree**
  (raised), **Cancel** (ghost, focused). Enter does nothing until a button has focus; Esc cancels. With no warnings the
  same dialog shows without the rows.
- **DQ-51.** The project's row keeps its name in `text-secondary` with a **Missing** label (10 px, warn); its threads stay
  under it, readable. Opening a thread there shows, in place of the composer: "This project's folder isn't at
  `~/code/app` any more. Put it back, or remove the project." and a ghost **Remove project** button.
- **DQ-52.** On hover the project row shows a `⋯` button (and the row has a context menu): **Open in file manager**,
  **Remove from Saffron…**. While the project has threads the item is disabled with the second line "Delete its 3 threads
  first". Removing asks once: "Remove `app` from Saffron? Its folder isn't touched." Remove / Cancel.
- **DQ-53.** The location chip is static (no chevron, not a button) and reads **In this folder**. One line under the
  chips, 12 px `text-secondary`: not a repository: "Not a git repository, so the agent works in this folder directly.";
  git not found: "Git wasn't found, so the agent works in this folder directly. Install git 2.35.2 or later."; git not
  safe: "Saffron won't run the git it found. See Providers." The Git line on Providers is in `ProvidersCard`.
- **DQ-54.** On Start thread the composer's text stays, read-only, at 50%; the chips are disabled; the Start button
  becomes a 14 px spinner and the line under the chips reads "Making a worktree…". After 5 s it adds "Large checkouts can
  take a minute." A ghost **Cancel** sits at the line's end. On failure the text returns to editable with the reason in
  `danger` under the chips.
- **DQ-55 and DQ-60.** As built: one line under Open folder, 12 px, `danger`, until the next pick or 10 s, whichever
  comes first. One sentence per refusal: "That folder isn't yours, so Saffron won't open it." / "That's too broad a folder.
  Pick a project folder inside it." / "That's Saffron's own data folder." / "That folder is already open as `app`." /
  "Saffron couldn't read that folder."
- **DQ-56.** On the CLI row: status **Blocked** with the cross in `danger`, the sentence "This version would load a
  project's Claude files (CLAUDE.md, settings, hooks), so Saffron won't run it. Install a different version, then Check
  again." Check again only; no "Use this version anyway".
- **DQ-57.** The My checkout row's second line, with the warn triangle: "Edits your files directly, with nothing kept to
  undo them. Commands don't run here with this Claude Code version." The last sentence goes when Z-3 is fixed.
- **DQ-58.** As built: no card; the row's status word is **refused** in `warn`, and its tail is the message.
- **DQ-59.** Under the Scratchpad rows, the **Projects** label is always shown, with "Open folder…" as its only row when
  there are none. WsNew now draws it.
- **DQ-61.** Change: the list opens upward from the chip, over the transcript, as a popover; the composer does not move.
  Escape, a choice, the chip again or a click outside close it.
- **DQ-63.** Yes: a 12 px folder icon on the My checkout chip, as the worktree chip has the branch icon.
- **DQ-64.** As DQ-7: 50% opacity, no chevron hover, no pointer change.

## From the slice 2b design, permissions

Frame `ThreadCards`.

- **DQ-35.** "The agent wants to run a command." In a workflow step, the step's agent name: "developer wants to run a
  command."
- **DQ-36.** As built, on its own line under the agent's reason, 12 px `text-secondary`, with a 12 px shield icon:
  "Every command asks first in this thread."
- **DQ-37 and DQ-47.** Change the frame, not the build: the button reads **Always allow this exact command**, and the
  WsApproval frame is redrawn with it (the fixture can drop the prefix label). A card with no Always allow shows Allow once
  and Deny only, left-aligned, with no gap.
- **DQ-38.** As built, on the right of the button row when it fits, else under it: "1 more waiting", 12 px
  `text-secondary`.
- **DQ-39 and DQ-31.** As built: a command row shows its last two lines for every outcome, Geist Mono 11.5,
  `text-secondary`, under the row with a 2 px `border-color` rule on the left, each line cut at the end with an ellipsis.
  File rows show a tail only when failed or denied. Opening the row shows all of it.
- **DQ-40.** Change: send it only when the window is not focused. Title "Saffron", body "An agent is waiting for you.";
  the app icon; clicking it opens the thread.
- **DQ-41.** As built, and the row's status word gains who decided: "allowed once", "always allowed", "denied by you".
- **DQ-42.** As built: "Saffron was closed while the agent was waiting for you. Retry asks again."
- **DQ-43.** As built: no shortcuts; the card never takes focus.
- **DQ-44.** As built.
- **DQ-45.** As built.
- **DQ-46.** As built, and the pressed button shows a 12 px spinner before its label until the card goes.

## From the slice 2a brief, tools

- **DQ-29.** Frame `ProvidersCard`. As the brief, with these states and words: **Ready** (check, `ok`); **Not checked**,
  **Changed**, **Not safe to run**, **Not a tested version**, **Check failed**, **Blocked** (cross, `danger`). The path line
  as built. Line 3's sentence, then **Check again** (raised) and, for Not a tested version, **Use this version anyway**
  (ghost, `warn` text).
- **DQ-30.** File paths cut in the middle, keeping the first folder and the file name: `src/…/provider.ts`. Commands cut
  at the end. The whole target is the tooltip.
- **DQ-31.** With DQ-39.
- **DQ-32.** Title "The run stopped", the sentence from the kind, then: Retry and Stop the thread when retryable; Stop the
  thread alone when not, plus **Open Providers** when Providers can fix it. Nothing takes Retry's place.
- **DQ-33.** A divider row: the retry icon, "Retried" in 12 px `text-secondary`, the time on the right; with a note, the
  note under it in 13 px `text-primary`, indented 20 px.
- **DQ-34.** done `ok`, running `warn` (with the working dot), **failed** `danger`, **denied** `warn`, **refused** `warn`,
  **interrupted** `text-secondary`, **waiting for you** with the needs-you diamond.

## From the slice 1 brief

- **DQ-12.** Frame `ProvidersCard`. As built, with the label "Claude token" above the field and a link line under it:
  "Run `claude setup-token` in a terminal, then paste the token here."
- **DQ-13.** As built on the card and the thread. Footer: as below.
- **DQ-14.** As built: the CLI row under Models, the data line as the card's last row, 12 px `text-secondary`, with a
  12 px info icon. **Token rejected** uses the cross in `danger` in the header and the credential row's second line
  "Anthropic didn't accept this token. Paste a new one." with the field open.
- **DQ-15.** Frame `FirstRun`. The New thread screen with no provider: the composer disabled, and above it a card: "Connect
  Claude to start" / "Saffron runs Claude Code with your Claude token. Add it on Providers." / **Open Providers** (filled).
- **DQ-16.** Change: Frame `ThreadSingle`. The right-hand panel (420 px) has two views, **Changes** and **Events**, a
  segmented control at its top; the header button reads **Events** and opens the panel on that view. Rows as built (30 px,
  seq and time in mono 12, the kind in a 120 px column, then the fields), newest at the bottom, a filter field at the top.
- **DQ-17.** Frame `ThreadSingle`. No step header. The reply follows the bubble with 14 px between; above the first block
  a 12 px line "Claude · sonnet" in `text-secondary`. While text arrives the thread header's status reads **Working** with
  the working dot, and a 3-dot indicator (6 px dots, `text-secondary`, pulsing) sits under the tail block; before the first
  text it reads "Thinking". Interrupted: after the text, a 12 px line with a small square and "Interrupted" in
  `text-secondary`.
- **DQ-18.** Since 2a this is the failure card (`ThreadCards`). Usage limit: "You've reached your plan's usage limit. It
  resets at 12:30." with Retry enabled.
- **DQ-19.** Scratchpad rows carry the same status marks as project threads, ordered by last activity, newest first. With
  no threads and no projects the panel shows the two labels, "No threads yet" in 12 px `text-secondary` under Scratchpad,
  and Open folder under Projects (`FirstRun`).
- **DQ-20.** A chip with one choice is shown, static: no border, no chevron, `text-secondary`. "No workflow" reads
  **Single agent**. A Scratchpad thread with one agent shows: Single agent, the model chip (a real choice) and the
  permissions chip.
- **DQ-22.** Frame `ThreadSingle`. Body 14/22 `text-primary`; paragraphs 10 px apart. Headings 17/600, 15/600, 14/600 in
  `title-ink`, 16 px above, 6 px below. Lists indent 22 px, 4 px between items. Inline code Geist Mono 12.5 on
  `surface-raised`, radius 4, 1 by 5 px. A code block: Geist Mono 12.5/19 on `term-bg`, 1 px `border-color`, radius 10,
  10 by 14 px; a 28 px head row with the language (11 px `text-secondary`) and a Copy icon button. Links `link`.
- **DQ-23.** Frame `Dialogs`. In the thread header a `⋯` button with **Delete thread…**; the same in the side-panel row's
  context menu and on the Delete key with the row focused. It always asks: "Delete this thread? Its messages and the
  files Saffron kept for it go. This can't be undone." Delete (danger), Cancel (focused).
- **DQ-24.** Frame `Dialogs`. A start-up page in the window, top bar included (no destinations): the 40 px mark at 50%,
  a 17 px title, one sentence, and buttons. Migration failed: "Saffron couldn't update its data" / "Your data hasn't been
  changed. Quit, and report the details." / **Copy details**, **Quit**. Newer database: "This data is from a newer Saffron"
  / "Install Saffron <version> or later to open it." / **Download**, **Quit**.
- **DQ-25.** Frame `Dialogs`. As built, with the destination's rail icon at 40 px above the title and the sentence "Not in
  this version yet."
- **DQ-26 and DQ-4.** One-agent thread: **Pause**. Paused has its own look: two 2 by 8 px bars in `text-secondary`, the
  word "Paused", and the header offers **Continue** (raised). Stopped: Continue. Failed: nothing in the header; the card
  has the actions.
- **DQ-27.** Design notes. Remove the Bedrock card and the dashed card from the product; the Providers page shows only
  real providers.
- **DQ-28.** A static "Scratchpad" chip where a project thread has its location chip; no path.

## From slice 0

- **Item 17.** `attention-bar`, above.
- **Item 18.** As built: "1 needs you", "2 need you"; hidden at zero; "9+ need you" above nine.
- **Item 19.** Opens the thread that has waited longest; clicking again goes to the next. Its tooltip names that thread.
- **Item 20.** Answered (2026-11-30).
- **Item 21 and DQ-11.** The avatar goes from the design: Saffron has no account. Settings sits at the rail's foot, 12 px
  from the bottom, where the build already puts it. All frames redrawn.
- **Item 22.** 10 px (item 2).
- **Item 23.** Superseded by item 1.
- **Mark colours.** Role names, as the build has them (table above). The pill's diamond is `attention-bar`, not
  `saffron-gold`, though the value is the same.
- **Mark's accessible name.** Change: hide it (`aria-hidden`); "Saffron" beside it is the name.
- **Light-tile icon and mono mark.** The mono mark is the Linux tray icon and the macOS menu-bar template image (for
  schedules, when they come). The light tile is not used by the app; it stays for the website and docs.
- **Status marks, 2 px.** Main is right: no margin. WsNew is fixed. WsNew's empty state also had the old pane glyph; it is now the crocus, single colour in `text-secondary` at 28 px.
- **Composer placeholders.** Change: new thread "What should the agent do?"; reply "Reply to the agent". A workflow thread
  keeps the frames' longer text.
- **Footer when not connected.** Frame `FirstRun`: the dot and words at the left, the reason at the right: no token
  "Not connected" / "Add a token"; rejected `danger` dot, "Token rejected"; CLI missing `danger` dot, "Claude Code not
  found". The whole footer row is a button to Providers.
- **Streaming.** DQ-17.
- **Wording to confirm.** Accepted as written, except: "Found, but it could not be run" becomes "Found, but it won't
  run"; "Not built yet." becomes "Not in this version yet." (DQ-25); the token hint is DQ-12's.
- **Fixture banner.** As built, as a pill after the needs-you pill: 1 px `warn` border, `warn` text, no fill, Geist Mono 11.
- **Already running.** Frame `Dialogs`: "Saffron is already open" / "Switch to the window that's open, or close it and try
  again." / **Quit**.

## From the architecture plan

- **DQ-1.** Roles above; frames now use them.
- **DQ-2.** With DQ-14 and DQ-29.
- **Theme previews** on Appearance draw each theme from its own roles, so they are the one place a component shows another theme's colours.
- **DQ-3.** First run (`FirstRun`), token entry and keychain (`ProvidersCard`), git missing (`ProvidersCard`,
  `Projects`), opening a folder (`Projects`), deleting (`Dialogs`), update available (below), Settings (four frames), Run
  history (`RunHistory`).
- **Update available.** Frame `Dialogs`. A row at the top of Settings › General: "Saffron 0.4.0 is available." with
  **Download** (opens the release page) and the release notes link; and a 6 px `accent` dot on the rail's Settings button.
  Nothing pops up. If Velopack applies updates (S8), the button reads **Restart to update**.
- **DQ-4.** With DQ-26.
- **DQ-5.** The 2026-11-30 frames win, made consistent: the model chip is Geist Mono everywhere; "Changes requested" is
  the cross in `danger` everywhere (the diamond belongs to needs-you only). Main, RunView and four Ws frames fixed.
- **DQ-8.** With DQ-48.
- **DQ-9.** The side panel 200 to 360 px (default 248), the right panel 360 to 640 px (default 420), the terminal drawer
  140 px to 60% of the window (default 232). Each splitter: a 1 px line, a 6 px hit area, `accent` 2 px line on hover after
  150 ms; double-click resets. Sizes are remembered per window. Minimum window 960 by 640 (as built); under 1180 px wide
  the right panel overlays the thread instead of squeezing it.
- **DQ-10.** Frame `ThreadCards`. In the diagram: **gate** is an agent-step box with a person icon and the label "Your
  sign-off", border `warn`; **publish** has an upload icon and `ok` border. In a thread the gate card is the approval
  card's shape: "Your sign-off: <gate name>", the step's summary, **Approve** (filled), **Request changes** (raised; the
  composer's text is the note, and the loop goes round), **Stop**.
- **DQ-11.** Item 21.

## Not answered here

The slice 2d questions (DQ-65 to DQ-78 in feature 0005) are not in the note and are not covered.
