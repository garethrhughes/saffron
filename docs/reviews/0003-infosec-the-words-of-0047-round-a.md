# 0003 — Infosec: the words of round A (feature 0047)

**Date:** 2026-12-27 · **Feature:** [0047](../features/0047-the-2026-12-27-design-answers.md) · **Delta:** [connections answers](../design/DELTA-2026-12-27-connections-answers.md)

The texts marked CHANGE are built as written here; those marked CONFIRMED as the frame has them.

**Verdict: REQUIRES CHANGES to the frames' words, before they are built.** Most texts are confirmed. The CHANGE rows below must be built as written here. Six matter most:
- Import has lost the whole text on who can read a value (row 23).
- The plain sign-in dialog has lost its warning (row 32).
- "The service doesn't say what the access allows" has moved into the part that scrolls (row 33).
- The approval card has lost the length of the server's text (row 28).
- The changed-tool card has lost a choice and the advice that goes with it (row 29).
- Today's in-view check would count text hidden inside a 320-high box as read (answer 3).

"Built" is what the source says now. `{x}` is filled in by the build. Controls: A.5.15, A.5.34, A.8.24, A.8.28.

### A. "Words that need a second look"

| # | Text | Built, against the frame | Verdict |
|---|---|---|---|
| 1 | `ProgramReach` (DQ-331) | All facts are in the heading, the four points and the last line | **CONFIRMED** |
| 2 | `SiteReach` (DQ-376), heading | Built: "goes to its site and stays there by its owner's rules". Frame: "stays there, by its owner's rules", which as a heading can read as "it goes nowhere else" | **CHANGE**, heading only: "What an agent sends to a web server goes to its site, and is kept by its owner's rules." The points and last line are CONFIRMED |
| 3 | `ValueReach` (DQ-315) | The same words on three lines | **CONFIRMED** |
| 4 | `KeyReach` (DQ-374) | The same words on four lines | **CONFIRMED** |
| 5 | DQ-345 | No security fact is lost. With several settings, `{name}` is the first one still waiting | **CONFIRMED** |
| 6 | DQ-347, before a program | Built: "looks like a setting". Frame: "A setting", a stronger claim | **CHANGE**: "Looks like a setting for the server. Keep it in the keychain, or take it out if the server doesn't need it." |
| 7 | DQ-347, among arguments | Same facts | **CONFIRMED** |
| 8 | DQ-348 | The frame no longer says where it is saved | **CHANGE**: "A name that can change how programs load or whom they talk to, so Saffron gives a server no value of it. Left as an argument, it is saved in your connections file as plain text. If it is a key, take it out." Before a program it can't be left, so there: "… no value of it. Take it out." |

For 6 to 8 the name now stands only in the row above, so the group's accessible name must have it.

### B. Adding, addresses, values, folders

| # | Text | Built, against the frame | Verdict |
|---|---|---|---|
| 9 | Line over Add and connect | The frame drops "The site sees your IP address and when Saffron connects." It remains only among the key lines, which an http address doesn't have | **CHANGE**, keep the built text: "Saffron connects to this server now, so that its tools can be listed. No agent has it until you pick one. The site sees your IP address and when Saffron connects." |
| 10 | Line over Add and start; hints on keys and on the address | Same facts. The three `ValueReach` lines aren't drawn in the stdio form, but must show there once it has a value, as now | **CONFIRMED** |
| 11 | Another address (DQ-373); look-alike host; Use the kept keys | Same facts. Before and Now stay whole, one Before for each different old address | **CONFIRMED** |
| 12 | Another command (DQ-321), not drawn | Built as one sentence | **CHANGE**: "Saving this makes it another program:" · "Its server ends." · "Each tool on Allow asks once before that counts again." · "Its values wait until you say it may have them." · "A project's folder has to be allowed again." |
| 13 | A project folder (DQ-323) | Same facts, and it now names the folder. One button for each folder, with the path in its accessible name | **CONFIRMED** |
| 14 | Program not found; settings in the file; the old value (DQ-350 to DQ-353) | Same facts. Name the PATH only when the command is a name alone | **CONFIRMED** |

### C. A project's file, Import, Left over

| # | Text | Built, against the frame | Verdict |
|---|---|---|---|
| 15 | Origin, last commit, ignored keys, a key asked for, Accept starts nothing, counts | Same facts | **CONFIRMED** |
| 16 | A file accepted before | The frame has the Changed and New tags, but not the sentence | **CHANGE**, keep: "You accepted this file before, and it has changed since. What it lists now needs a new answer, and runs only after that." Also keep "No longer in the file: …" and the line that names couldn't be compared |
| 17 | "Before" | The frame joins the old command on one line, so nobody sees where an argument ends | **CHANGE**: "Before, as you accepted it", then the command, numbered arguments and value names, each on its own line, with "gone" |
| 18 | "Found at" | The frame drops that the command is only a name | **CHANGE**, keep over it: "The command is a name only. Looked for on your PATH, it is this program now:" |
| 19 | Fetches, fixed version | Same claim | **CONFIRMED** |
| 20 | Fetches, no fixed version | Same facts, but Import puts the package inside Saffron's sentence. An unfixed one is any word of the file, spaces included | **CHANGE**: keep the built sentence, with the package on its own line under it |
| 21 | It changed while you looked away; In use; Stop using this file; DQ-339 | Same facts. "A call is running in it now and is cut off." stays when it holds | **CONFIRMED** |
| 22 | Import: who could have written it; what is hidden; the risk line, now by the button; "Add it as it is" for a command | Same facts. For an address the built `AddressAsItIs` stays, and for a fixed version "Saffron wouldn't ask you then, and a fixed version doesn't mean that it is safe." Each hidden part keeps its own choice, and nothing is chosen beforehand | **CONFIRMED** |
| 23 | Import: `ImportReach` | **Not in the frame at all.** The owner required these facts wherever a key is taken in (ADR 0083, amendment 4) | **CHANGE**, over the list: · "Values from the file go to your keychain, and each is given only to its own server, which can pass it on." · "If a server repeats one in an answer, it is kept in the thread and sent to your model's provider, such as Anthropic." · "Other programs of yours, such as your other servers, can normally read them while your keychain is unlocked or the server runs." |
| 24 | Page footer without "Other tools' MCP settings are read only on import." | Drops a promise, hides no risk | **CONFIRMED** |
| 25 | Left over, the intro | "connections … that Saffron couldn't delete" names the wrong thing | **CHANGE**: "Their connection is gone, or Saffron couldn't delete them. They are given to nothing." |
| 26 | Left over, a sign-in | "it" can now mean a client id | **CHANGE**: "Something of it is still kept. {host} may still count this access; you can withdraw it there." |

Also for Left over: a sign-in can have nothing kept here and still count at its service. It isn't in the count (A-6), but the Left over row must be there while such a line exists. The messages that say "listed under Kept values nothing uses" must say "Left over".

### D. The approval card and the thread

| # | Text | Built, against the frame | Verdict |
|---|---|---|---|
| 27 | Title | It now names an agent, and a project's agent can have the same name as yours. A project's name is free text | **CHANGE**: keep the title. For a project's agent or workflow, its built line ("This agent comes from the project, so a connection's tool asks every time." or the workflow's) always shows, also beside a cut-off or changed line, which replaces it today. Cut the project's name at 30 characters as `SignInSentences.FromProject` does, with the whole name on a line below. The title wraps, never an ellipsis |
| 28 | Length of the server's text | Built: always said on a card that accepts a tool. The frame's changed card doesn't have it | **CHANGE**: "The server's text is {n} characters on {m} lines. Read all of it before you accept it." |
| 29 | Changed tool: choices | The frame lacks "Allow this tool in this thread", which is offered there today, and with it the advice about tools that write or send | **CHANGE**: keep the button and its line. AC-5 leaves the choices as they are |
| 30 | Changed tool: the reason | The description's sentence is right | **CONFIRMED**. The others: "This tool changed since you set it to Allow: what it takes is another now." · "…: its description and what it takes are both others now." · the built sentence for a tool not seen before |
| 31 | The input | The frame draws `id: "…"`. Built is the exact JSON that is sent | **CHANGE**: keep the exact JSON (AC-7) |

CONFIRMED on the card and row:
- "This tool is set to Ask me."
- What each wider button means.
- The cut-off line. A call both cut off and changed says both.
- The shorter line on a long input, provided the title counts as something to be read (answer 3).
- "Cut here. There was more, and the agent doesn't get it either." must stay under a cut description.
- The row's outcomes and "The server says:". A project's connection keeps its project's name in the row: "mail, from the project website · send".

### E. Sign-in, client id, removing, tools

| # | Text | Built, against the frame | Verdict |
|---|---|---|---|
| 32 | The "plain" dialog | It shows mcp.linear.app and linear.app. These hosts differ, so by AC-10 it is a warning. The frame has no mark and drops the last sentence | **CHANGE**: "**{server}** will be able to act as you at **{service}**. It asks for what is listed here. Saffron can't check that the two belong together." With the warn mark and no filled button whenever `HostsDiffer`. The last sentence stays when the hosts are the same. Saffron must not guess that two hosts are related |
| 33 | The warning dialog, nothing listed | The frame moves "The service doesn't say…" into the part that scrolls | **CHANGE**: "…, or at **{page}**, whose page opens. The service doesn't say what the access allows. Saffron can't check that they belong together." |
| 34 | More than this address; another service than last time | Same words, but the warn mark is gone | **CHANGE**: keep the mark on both |
| 35 | A project's choice; the list of what is asked; "For all of"; the Sign-in part, with "If the page … never said that it was done, sign out." | Same facts. Lines the frame doesn't draw stay: "reads as", the service's address, "There is more than fits here…" | **CONFIRMED** |
| 36 | A client id of your own | Same facts | **CONFIRMED** |
| 37 | Restart and Remove | Same facts. A web server keeps its own words | **CONFIRMED** |
| 38 | Tools: whose words they are and what Allow means; the project's agents' warning | Same facts | **CONFIRMED** |

## The four answers

**1. Copy.** Yes, copying the text as drawn is right. The build must keep to this:
- It copies the very string the card shows (`ServerText.ForCard`), never the raw input, description or schema, and as plain text only.
- Only a press copies. Nothing copied is logged.
- It never counts as reading, and never answers the card or moves the focus to a button that allows.
- The accessible name says it is the text as shown, since codes and marks make it differ from what is sent.
- Marks get their `text-secondary` colour from positions Core gives. If the UI looks for "[3 blank lines]" in the text, a server can write those words and have them look like Saffron's.

**2. Filled buttons.** No objection; both rules are safer than today. Conditions:
- The colour never stands for permission. A filled Allow once stays disabled, or takes no press, until all has been in view and the 400 ms guard has passed.
- "A warning" is any of: cut off, changed or not seen before, a long input, or a text that scrolls. In the dialog it includes the warnings inside the scrolling part.
- It is decided before the first paint. When a waiting card gets a cut-off line it is another card, as now.
- I advise the same for Save and Add and connect while the look-alike or "on this computer" line shows. The frame has Save filled beside that warning.

**3. Boxes of at most 320.** `CardWatch` measures where each part lies in the row and knows nothing of a scroll inside it. A box would count as read once its 320 are in view, with the rest unseen. The build must:
- Track each box by its own content. What counts is what shows through the box and the thread's view together, for 250 ms, with no gap. Ctrl+End doesn't count what it jumps over.
- Let Allow count only when every box is whole and everything outside them has been in view. **The title has to be added:** it isn't among the watched parts today, and it now holds the connection's and project's names.
- Make Show it scroll the box as well as the thread, to the next unseen part.
- Say the length whenever a box scrolls, not only over 2,000 characters: 900 characters can be 400 lines.
- Show that there is more (a scrollbar that stays, or a line). No sideways scroll and no ellipsis.
- Start each box at its top. Another width or text starts the reading again.
- Make each box a Tab stop with Page Up and Page Down.
- Not take "the buttons are always in view" as true: three boxes don't fit at 960 by 640. If the buttons are made to stick, what they cover doesn't count as seen.
- Test: a long input in a box, a jump to the end, a resize, two boxes, the minimum window.

**4. The warn rows.** A server can put nothing in them: its problem is one of Saffron's codes, and an unknown code becomes "It answered with an error". A connection's id is only a-z, 0-9 and hyphens, at most 32. The one free text is the **project's name**, which can come from a repository's author. Hidden characters are replaced, but it can be long, or read like a sentence of Saffron's at the start of the row. So:
- Saffron's words come first, and the name is cut at 30 characters as in row 27:
  - "The connections file of the project {name} waits for your answer, so nothing in it is used."
  - "The connections file of the project {name} has a problem, so its connections aren't used."
  - "{id}, from the project {name}, was left out: {reason}."
  - "2 tools of {id}, from the project {name}, aren't offered."
- The frame's row drops "Nothing in it is used"; the first sentence above keeps it.
- For your own connections the frame's words are CONFIRMED.
- `{reason}` is a short clause written for each code, not the long sentence cut by the program.
- The link goes by the stored reference, never by the text. It only opens the page: no start, no accept, no focus on Accept.

## Not checked
- **Semgrep: NOT RUN.** I had no shell, and this was a review of words with no diff.
- I ran no app and no tests. I looked at one render (`ConnectionsUse`, dark) and read the other three frames as HTML only.
- I didn't read the engine's sentences behind DQ-340 and DQ-342 one by one, or the older `Connections` frame.
- Features 0040 and 0042 I searched rather than read whole. 0039 and 0043 I read in part.
- The answers on boxes, Copy and links are conditions for the build. The code needs its own infosec review.
