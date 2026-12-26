# Delta 2026-12-27: connections, DQ-289 to DQ-342, DQ-345 to DQ-353 and DQ-372 to DQ-390

The first of several rounds over the questions open on 2026-12-27, one area at a time. This one is connections: features
0039, 0040, 0042 and 0043. **As built** means the build's words and look stand; **Change** says what is different. Where an
answer's text and a frame disagree, **the frame wins**, except for the texts under "Words that need a second look".

New frames, on the canvas page **Answers 2026-12-27: connections** and in this folder:

| Frame | What it is |
|---|---|
| `ConnectionsServers.dc.html` | The page at 1440 by 900, with MCP servers only. A screen, so its geometry is a spec |
| `ConnectionsAdd.dc.html` | Adding one: a pasted line, settings, keys, addresses, folders (answer sheet) |
| `ConnectionsTrust.dc.html` | A project's file, Import a config, Left over, the agents' popover (answer sheet) |
| `ConnectionsUse.dc.html` | The approval card, the row, the thread's warn rows, sign-in, Restart and Remove (answer sheet) |

`Connections` stays the target for slice 10: its Services group and the Gmail page. For an MCP server's page and the list,
`ConnectionsServers` replaces it.

## What the build has to change

1. **The list** has two lines for each connection, name and state, with the transport at the right (DQ-316).
2. **Left over**: one row at the foot of the list, with a count, in place of "Kept values nothing uses" and "Sign-ins
   nothing uses". It opens at the right (DQ-326, DQ-383, DQ-388).
3. **The hint under Command** says that a whole line can be pasted (DQ-319). The box for a pasted line and its settings
   has the look and the shorter words of `ConnectionsAdd` (DQ-345, DQ-347, DQ-348).
4. **Long warnings are a heading and points**: what an accepted program or site can do, what can read a value or a key,
   what another address does (DQ-315, DQ-331, DQ-373, DQ-374, DQ-376).
5. **The approval card's title** names the agent and the connection; the input and the server's texts are boxes with
   Copy, at most 320 high (DQ-303, DQ-308, DQ-313).
6. **No filled button beside a warning**, on the approval card and in the sign-in dialog (DQ-296, DQ-380).
7. **The thread's warn rows** name the connection and the reason, with a link to the place that fixes it (DQ-289 to
   DQ-291).
8. **The agents' popover** uses the agent chip's headings: Built in, Every project, Project · name (DQ-325).
9. **Numbered steps** for a client id of your own, and after a setting has left the file (DQ-353, DQ-381).

## Words that need a second look

These say what the owner or infosec settled. The frames keep the facts and change the form, so have infosec confirm them
before they are built; until then the built words stand.

- `ConnectionWords.ProgramReach` and `SiteReach` as a heading and points (DQ-331, DQ-376).
- `ValueReach` and `KeyReach` as one line for each fact (DQ-315, DQ-374).
- The shorter DQ-345, DQ-347 and DQ-348.
- Copy on the server's texts and the input (DQ-313): it copies the text as drawn, codes and marks included.

`ConnectionWords.FolderRisk` is the owner's own sentence and is unchanged.

## An agent uses a connection (feature 0039)

- **DQ-289, DQ-290, DQ-291, DQ-294.** Change: "notes was left out: {reason}." with **Open it**; "2 of notes' tools aren't
  offered." with **Why**; "The connections file has a problem, so a connection may be missing." with **Open it**. The row is
  the warn divider row the transcript has already, with the time.
- **DQ-293, DQ-297, DQ-300, DQ-301, DQ-302, DQ-311.** As built. The agent reads these.
- **DQ-295.** As built, as one line under the input: why it asks.
- **DQ-296.** A warn line in the same place. No button is filled then.
- **DQ-298, DQ-299, DQ-307, DQ-309.** As built, drawn. The outcomes are "allowed · done", "failed", "cut off" and "not
  delivered" (the server answered, but the agent didn't get it).
- **DQ-303.** Change: the title is "{agent} wants to use {connection}", with ", from the project {name}" for a project's.
  Then Tool and its name, then the input.
- **DQ-304, DQ-305.** As built. What each wider button means is a line over the buttons that begins with its name.
- **DQ-306, DQ-310.** As built, shorter where the card shows whose it is: "The input is 2,001 characters on 3 lines. Read
  all of it before you allow it."
- **DQ-308.** As built, each in a box with a heading: "The server describes it as", "What the tool takes, as the server
  gives it". The marks for gaps in `text-secondary`.
- **DQ-312.** As built.
- **DQ-313.** Yes: **Copy**, in the heading of each box, at any length. Ctrl+Home and Ctrl+End go to a text's start and end.

## The page (feature 0040)

- **DQ-314, DQ-328.** Right as built: no Services group until slice 10, and the shorter subtitle until then.
- **DQ-315.** One line for each fact, whole, never folded.
- **DQ-316.** As built, drawn: the state under the name, 12 px; `warn` with the diamond when it waits for you, `danger`
  with the cross for Can't be used, `text-secondary` otherwise.
- **DQ-317.** As built.
- **DQ-318.** As built, over the page's content, with the danger cross; "Nothing in this file can be changed here until
  it is right."
- **DQ-319.** Change: Transport first; under Command "Paste the whole line if that is what you have: Saffron splits it.";
  the line about what the press does stands over the buttons.
- **DQ-320.** As built, drawn. Titles "Restart notes now?" and "Remove notes?"; Cancel has the focus.
- **DQ-321.** As built, as "Saving this makes it another program:" and one line for each thing it does, as DQ-373's.
  Shown once the command was edited, over Cancel and Save.
- **DQ-322.** As built.
- **DQ-323.** As built, in a box with a warn border. The button is **Allow this folder**.
- **DQ-324.** As built, with the two sentences about whose words they are and what Allow means in one paragraph under the
  heading. A description is cut after two lines, with "Show all 1,204 characters".
- **DQ-325.** Change: Built in (the assistant and Saffron's own), Every project, Project · name.
- **DQ-326.** Change: in Left over. The keychain's sentences are as built.
- **DQ-327.** As built.
- **DQ-329, DQ-330.** As built.
- **DQ-331, DQ-332, DQ-333.** Drawn. Each connection is a card with its command and numbered arguments, or its address and
  site; then what holds for it. The buttons stay at the end, after everything there is to read.
- **DQ-334.** As built, drawn, in a box with a warn border.
- **DQ-335.** As built.
- **DQ-336.** As built, drawn.
- **DQ-337.** As built.
- **DQ-338.** As built; in the popover once, under the project's agents.
- **DQ-339.** Shorter: "Some of its connections' values are still in your keychain, given to nothing. You can delete them in
  Settings › Connections, under Left over."
- **DQ-340, DQ-342.** As built. I haven't read each of these sentences, as they come from the engine. In a thread the reason
  is cut to one clause (DQ-289); the whole of it is on the connection's page.
- **DQ-341.** As built, in the line on why it asks.

## The Add form (issue #86)

- **DQ-345.** Change: "This is a whole command line. Split it?" over its parts; Split it (raised), Put it back (ghost), and
  beside them, while a setting waits, "Choose what to do with {name} first."
- **DQ-346.** As built, with "Enter the program here and put its arguments under Arguments."
- **DQ-347.** Change: before a program "A setting for the server. Keep it in the keychain, or take it out if the server
  doesn't need it."; among arguments "Looks like a setting. Left as an argument, it is saved in your connections file as
  plain text. If it is a key, keep it in the keychain." The rarer ones as built.
- **DQ-348.** Change: "A name that can change how programs load or whom they talk to, so Saffron gives a server no value of
  it. Left as an argument, it is saved as plain text. If it is a key, take it out."
- **DQ-349.** As built, in `danger` over the buttons.
- **DQ-350, DQ-351.** One sentence: "The program wasn't found. Saffron looked for {command} in the folders of the PATH it was
  started with, which on a desktop can be other ones than in a terminal." Then, in a box, "There is one here: {path}", what
  using it does, and Use this program.
- **DQ-352.** As built, one row for each setting.
- **DQ-353.** Change: "{name} is in the keychain now. Replace the old one.", who could see it, then three numbered steps and
  **Replace {name}**.
- DQ-354 to DQ-359 aren't in the note or in features 0039 to 0043.

## Web servers and Import (feature 0042)

- **DQ-372.** As built.
- **DQ-373.** As built; what another address does is one line for each thing.
- **DQ-374.** As built, one line for each fact.
- **DQ-375.** As built, drawn.
- **DQ-376.** Drawn with DQ-331.
- **DQ-377.** Drawn. A server is a block under a rule. What is hidden is a dashed box with Show in it. The count and the
  room are one line beside the buttons. After it: the notice, with a link to the first connection that needs a value. The
  footer's sentence on other tools' settings goes.

## Browser sign-in (feature 0043)

- **DQ-378, DQ-379.** As built, drawn.
- **DQ-380, DQ-384.** As built, drawn. Open in browser is filled only when there is no warning.
- **DQ-381.** Change: three numbered steps.
- **DQ-382.** As built.
- **DQ-383.** Change: in Left over.
- **DQ-385.** As built, where the line about last time stands.
- **DQ-386.** As built.
- **DQ-387.** As built, with the warn mark, over the buttons.
- **DQ-388.** Change: "Something of it is still kept."
- **DQ-389.** As built, with the spinner, and no buttons while it waits.
- **DQ-390.** As built; in the list the label is "For all of".
