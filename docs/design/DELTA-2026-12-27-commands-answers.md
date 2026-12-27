# Delta 2026-12-27: commands, the sandbox and the network

The fourth round over the questions open on 2026-12-27: DQ-226 to DQ-234, DQ-237 to DQ-239, DQ-241, DQ-242, DQ-270, DQ-272 to
DQ-276, DQ-282 and DQ-286 (features 0022 to 0025, 0028 and 0034, ADR 0079 and 0081). **As built** means the build's words and look
stand; **Change** says what is different. Where an answer's text and a frame disagree, **the frame wins**, except for the texts
under "Words that need a second look".

Frames, on the canvas page **Answers 2026-12-27: commands** and in this folder. All are new; no existing frame changed, so nothing
has to be queued.

| Frame | What it is |
|---|---|
| `CommandRows.dc.html` | Command rows: output, network, refusals (answer sheet) |
| `CommandCards.dc.html` | The cards: network, gate, accepting commands, where a command is from (answer sheet) |
| `SettingsProjectCommands.dc.html` | Settings › Projects with a project opened. A screen, so its geometry is a spec |
| `SettingsSandbox.dc.html` | Settings › Sandbox, a new page. A screen, so its geometry is a spec |

## What the build has to change

1. **Every row Saffron didn't run says why in two lines**, with no press: what is in the way, what to do (DQ-228, DQ-272 to DQ-275,
   DQ-282, DQ-286).
2. **The opened output has a ground of its own**, and what was cut is a foot of its box (DQ-226).
3. **"network" is a pill** (DQ-231), and "Refused:" is in `warn` (DQ-233).
4. **The network card**: the reach is a list, no button is filled, the safer choice comes first (DQ-232).
5. **"allowed for this thread · done"** for a project command too (DQ-230).
6. **The gate says why it asks** (DQ-229).
7. **Accept is raised, not filled**, and what Not now does stands by the buttons (DQ-237).
8. **Where a command comes from**: the name first; "Yours, from Settings" (DQ-238).
9. **Settings › Sandbox**, a new page, takes the registries and the folders out of Providers, with a real switch (DQ-234).
10. **Settings › Projects opens a project** in place, with its review rule and its commands (DQ-242; DQ-200 of the commit round).
11. **"not in .git"** in words on a search row (DQ-276).
12. **"unknown"**, in `warn`, for a command whose end couldn't be read (DQ-270).

## Words that need a second look

These keep the build's facts in another form. Have infosec confirm them before they are built; until then the built words stand.

- The network card's list (DQ-232).
- The two lines on a refused row (item 1). The whole text, which the agent also reads, isn't changed and opens under the row.
- The accept card's two sentences, now apart (DQ-237).
- The line under the registries' switch says only what Off means, as the switch shows the rest (DQ-234).

## Rows

- **DQ-226. Change.** Ground `surface`, a 1 px line in `border-color`, corners of 8, 8 by 12 inside, starting where the command starts.
  320 at most, as built, then it scrolls. "The rest of the output wasn't kept." is a foot of the box, in Geist, over a line, so
  no output can look like it. The same words as in the drawer; "Output cut at 4 MiB." goes.
- **DQ-227. As built.**
- **DQ-228. Change.** The word stays "refused", in `warn` as in `States`; the frame first had it in `danger`, by mistake. A reason with
  nothing to do about it has one line, such as "Saffron couldn't tell what this command does with git, so it didn't run it." Its lines: "It names a path outside this thread's folder." and "An agent's commands
  stay inside it."
- **DQ-231. Change.** A pill: Geist 11, `surface-raised`, `text-secondary`, before the status. In Geist Mono after the command it reads
  as a part of it. Not in `warn`: the user allowed it. The target is cut to make room, as built.
- **DQ-233. As built**, lines under the tail, at most 10 names. **Change:** "Refused:" in `warn`, its names in `text-secondary`. Not
  `danger`: the wall worked.
- **DQ-239. As built**, the row's name. Its outcome is "Found 3" in `ok`, or "Nothing found". With an optional check: "No build or test
  command was found. The workflow goes on without a check." With a required one: "This workflow needs a check, and none was found.
  Add one in Settings › Projects, then start a new thread." Until that page is built, end at "none was found."
- **DQ-241. As built**, both rounds in the mark.
- **DQ-270. As built**, the sentences and the seven reasons. **Change:** the row's word is "unknown", with the warn colour. It isn't
  a failure, and it isn't a pass.
- **DQ-272 to DQ-275, DQ-286. Change.** The two lines are in the frame, at most 74 characters each, in Geist: the first in
  `text-primary`, the second in `text-secondary`. The built sentences stay as the whole text, for the agent and for the opened row.
  With a program known (DQ-273), DQ-282's lines are used. A path is still shown to the user only.
- **DQ-274. As built**, as the first line; the second is "Ask the agent to try again."
- **DQ-276. Change.** "alpha in * · not in .git". The filter as it was sent stays in the tooltip and the accessible name.
- **DQ-282. As built**, all the pairs.

## Cards

- **DQ-229. As built**: the sign-off card's look, the title, Carry on filled, Stop, and the row in Stages. **Change:** under the title,
  "Saffron ran it before the first step, so what fails here was already failing." Then the source, the command, and "Its last
  lines" over their own box.
- **DQ-230. As built**, raised, between Allow once and Deny. **Change:** the row's words, as in item 5.
- **DQ-232. Change.** The order: the command; "This command asks for the network." in weight 600; the agent's words behind a 2 px
  rule, one line, 300 at most, as built; "With the network it can reach:" and a point for each; "The folders the sandbox hides
  stay hidden." The point about abstract sockets shows only where it holds. Buttons: Run without network and Allow with
  network, both raised, then Deny, ghost.
- **DQ-237. As built**: the title, Not now, the list with every command whole, the note on a name that isn't used, and that all of it
  has to have been in view. **Change:** the source stands once over the list. Accept is raised, Not now ghost.
- **DQ-238. Change.** "test · Detected by Saffron", "test · Named by an agent", "test · From this project's .saffron/commands.yml" and
  "test · Yours, from Settings". No full stop. `text-secondary`, over the command on a card, under it on a row.

## Settings

- **DQ-234. Change.** A real switch, 36 by 20, as everywhere. The two cards about what commands can reach and read leave Providers for a
  page of their own, **Sandbox**, last in the list so that no other page's list moves. Off, the hosts stay listed at half
  strength. The defaults sentence stays under the switch's row while the list is unchanged; a refused entry's reason stands under
  its field in `danger`. The hosts and folders in the frame are examples.
- **DQ-242. Answered with a frame.** Each project's row gets a chevron and opens in place, one at a time.
  - **Review rule** (DQ-200): the reviewers and Change.
  - **Commands**: build, test, lint, install, check, then any other name the project's file has. Each shows the line that would be used and
    its source.
  - **Use my own** and **Set** open a one-line field; **Change** and **Clear** belong to one of your own. Clear brings the next source
    back, by the order of ADR 0074.
  - A file or a set that waits for an answer says so in its source line, in `warn`: "From this project's .saffron/commands.yml, not
    accepted yet". It is accepted only on the card at a thread's start.
  - **Detect again** changes only what Saffron detected. A thread that has started keeps its copy.
  - For the rows, this frame replaces `SettingsProjects`; that one stays the target until the feature is built.
