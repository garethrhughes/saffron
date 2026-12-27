# 0045 — Slice 7b: your shell in the drawer

**Date:** 2026-12-26
**Status:** Built (2026-12-27); engine, view and page each reviewed by the code reviewer and infosec, findings fixed; driven on the real engine in bash and fish, not yet on a real desktop. The owner accepted all four points under "For the owner" (Gareth Hughes, 2026-12-26: "yes to all"). Infosec's review of the design, 2026-12-26: REQUIRES CHANGES, 6 High, 8 Medium, 4 Low, all taken into the criteria below.
**Decision:** [ADR 0085](../decisions/0085-slice-7-in-three-parts.md), points 1 and 8; [ADR 0013](../decisions/0013-terminal.md) as amended after spike [S7](../../spikes/s7-terminal/RESULT.md)
**Builds on:** feature [0044](0044-slice-7a-the-drawer-and-command-tabs.md) (the drawer, chips) · **Frames:** `WsTerminal`, `WsRounds` ("Take over in the terminal")
**Risk:** R-099

## Summary

The drawer gets the user's own terminal, in the thread's folder. They type there, agents never do. **It ends when** the user opens a shell, runs a program such as
vim in it, brings an agent's command to its prompt with "Run again in my shell", and sends lines of what it prints to the agent.

## Scope

**In:** shells, one or more in a thread; "+"; Split; copy, paste, scrollback; Run again in my shell; Take over in the terminal; attaching lines. Linux.
**Out:** background commands of agents (7c); choosing another shell or a profile; links and notifications from programs; images; Windows and macOS (slice 9); keeping a shell over a restart.

## Acceptance criteria

**Starting and ending**

- **AC-1** Only the user's press starts a shell: "+", the drawer when it is opened with no tab (it says so and offers "Open a shell"), Run again, or Take over. No agent, workflow, file or start-up does.
- **AC-2** It is the user's login shell from the system's account record, started as a login shell in the thread's working folder: the worktree, the checkout, or the Scratchpad thread's own folder. A folder that is gone, or that is now a link or another folder than the thread
  recorded, gives a sentence and no shell; so does an account whose shell is missing, `nologin` or `false`.
- **AC-2a** Before a shell starts, Saffron looks at its folder without running git. If the folder has a `.git`, or is itself a git folder, that isn't the thread's own protected repository, no shell starts until the user answers: "An agent may have made the git repository in this
  folder. Your shell's prompt can run programs that its settings name, as you. Open the shell here?" with Open in my home folder, Open here and Cancel, which has the focus. If Saffron can't tell, it asks. Tests: Scratchpad, a project that is no repository, a worktree, My checkout.
- **AC-3** The child has descriptors 0, 1 and 2 only, its own session and controlling terminal, and default signal handling. Its environment is the block the system recorded when Saffron's process started (`/proc/self/environ`), read once in the head, less every name that starts with
  `SAFFRON_`, `CLAUDE` or `ANTHROPIC_` and the launcher's own (`DESKTOP_STARTUP_ID`, `XDG_ACTIVATION_TOKEN`, `GIO_LAUNCHED_DESKTOP_FILE*`, `NOTIFY_SOCKET`, `LISTEN_*`, `INVOCATION_ID`, `JOURNAL_STREAM`), with `SHELL`, `TERM=xterm-256color` and `COLORTERM=truecolor` set. If that block can't
  be read, no shell starts. No value is in an argument or a log. The terminal's master descriptor is close-on-exec: with a shell open, a CLI turn, git, a connection's server and a sandboxed command don't have it. Tests plant a variable set natively, one set through .NET after the start, a bridge
  capability and an inheritable descriptor: none arrives. A package that sets variables before Saffron starts (AppImage) needs a rule of its own in slice 9.
- **AC-4** Closing the drawer, another thread or another screen leaves shells running. A shell's tab says when it ended and how; "+" gives a new one. At most 8 shells in a thread and 24 in all.
- **AC-5** Closing a shell's tab, deleting the thread, removing its worktree and quitting end it: a hang-up to every process of its session, then after a grace a kill of what remains. When something else than the shell itself runs in it, Saffron asks first, naming the program (cleaned as
  ADR 0067's names are, at most 32 characters, never logged). Quitting asks once for all shells; a quit by signal or logout doesn't ask. A program that left the session survives, as in any terminal, and after a crash of Saffron so does what ignores a hang-up: known limits.
- **AC-5a** Saffron never removes a worktree by itself while a shell of the thread is open. The merge watch waits, says "Kept while your shell is open", and looks again when the last one closes. With no shell open but a program still working in it, it says "Kept while a program still works in it". When the user deletes the thread or removes the worktree, its shells are ended first and only then is any folder
  removed. If something of a session can't be ended, the folder is kept and the user is told. No new shell starts once removal has begun.
- **AC-5b** Processes are found by session and signalled only after their start time is checked again, through a pidfd where the system has one. The shell isn't reaped until its session is empty, so its number can't become another program's. A process of another user (`sudo`) can't be signalled: the terminal
  is closed, and Saffron says what is still running.

**The terminal**

- **AC-6** Engine: XTerm.NET, pinned exactly, in the new project `Saffron.Terminal`, the only place it appears; an architecture test holds it. S7's correctness **and safety** checks run as tests on every build. A new version is taken only when it has been out 14 days or fixes a security fault, after reading its
  changes and advisories. Its source is kept where a fork can start from.
- **AC-7** Parsing is never on the UI thread. In the drawer, p95 frame time stays under 16.7 ms while a large file prints. Ctrl+C reaches the program at once. Only changed rows are drawn. A program that floods is slowed by the terminal, not by memory.
- **AC-7a** Reading never waits for writing. The engine's replies and the user's keys have separate bounded queues; replies past 64 KiB are dropped, keys never are. All shells together keep at most 512 MiB of scrollback; past it the oldest lines go, and the tab says so. Marks on a cell, link addresses, titles and
  sequence lengths are capped. An error in the engine ends that shell with a sentence, never Saffron. Tests: a program that asks for replies and never reads them, a million combining marks on one cell, endless distinct links, random bytes, widths from 1 to 1,000.
- **AC-8** 10,000 lines of scrollback a shell, in memory only, gone with the tab. Nothing typed or printed is logged or stored.
- **AC-9** Colours: the 16 come from Saffron's roles, as in 7a; 256 and true colour are drawn as the program asks, which is a terminal's job.
- **AC-10** Every key goes to the shell but Ctrl+Shift+letter, Ctrl+` (to the composer) (DQ-6), the Menu key, and, while the program uses the ordinary screen, Shift with Page Up, Page Down, Home and End, which scroll (DQ-399, DQ-400; feature 0047, round C). Ctrl+Shift+C copies, Ctrl+Shift+V pastes. Input methods and dead keys work. Ctrl+D is the shell's (DQ-76).
- **AC-10a** Only the user's own press or key moves the focus into or out of a shell. An approval, a dialog Saffron opens by itself, a new tab, a finished command or a notification never does; it is shown, and waits. An approval's buttons ignore a key already held or pressed as they appear. Test: a card arrives while
  keys are typed into a shell; every key reaches the shell and the card isn't answered.
- **AC-11** A resize of the drawer or window reaches the program, and text reflows.
- **AC-12** A screen reader gets the role "terminal", the text and the caret; output is announced at a bounded rate.

**What a program in it can't do**

- **AC-13** Off, each set by name and each with a test: clipboard writes and reads, notifications (OSC 9, 99, 777), images, file transfers, moving the window, opening a link. A title from a program is shown nowhere. A test fails when a new version of the engine adds an option or event Saffron hasn't decided on.
- **AC-13a** The terminal's bar, outside what a program can draw on, always says "Your shell" and the folder. Saffron draws none of its questions inside the terminal's area. The bar's "Waiting for you" shows over a full-screen program too. Tabs are named "Shell 1", "Shell 2", never by a program.
- **AC-13b** An answer to a program holds only text Saffron chose. XTGETTCAP answers known names only; any other request gets nothing.
- **AC-14** Every paste (keys, menu, middle press, drop) drops ESC and every other control character but line ends and tabs. With brackets on it goes in brackets. With brackets off, any paste that holds a line end, a final one included, asks first and shows the text. Tests: `ls\n`, Ctrl+C then a line, Ctrl+O, Ctrl+D,
  Ctrl+Z, both forms of the bracket's end.

**Run again in my shell, and Take over**

- **AC-15** Run again puts the command on the prompt and never sends Return. It uses the shell tab shown last only if all of these hold, checked together, after all output received so far is read, and in the same ordered queue as the user's keys: (a) the terminal's foreground group is the shell's own; (b) that process
  still runs the program file Saffron started (device and inode), and it is bash or fish, or another shell only once S7's hostile texts pass in it; (c) the terminal is in the mode a line editor sets (no line buffering, no echo), and bracketed paste is on; (d) nothing has been typed or pasted since the last Return or Ctrl+C;
  (e) the shell's folder is the one the agent's command ran in. Otherwise it opens a new shell in that folder. If that one doesn't pass either, nothing is written, Saffron says why and offers Copy. Never after a wait of some seconds. Tests: a nested shell, `exec` of another program, stand-ins for `ssh` and `tmux`, `read -s`,
  `read -e`, half a line typed, another folder, bash's vi mode and Ctrl+R, and Return pressed just before Run again.
- **AC-15a** It is offered only for a command that ran: never for one the user denied, or that the git guard, the folder check or the sandbox refused.
- **AC-16** The text is cleaned by S7's rule 1, with Core's `HiddenCharacters.IsHidden` deciding what is hidden. A dialog shows the exact text first, wrapped and whole, when cleaning changed it, when it has several lines, when it holds any character outside printable ASCII (each also shown as `\u{XXXX}`), when it holds `!` and
  the shell isn't fish ("Your shell may replace ! with a command from its history"), or when it is longer than the prompt's row. AC-15's test is made again after the dialog. S7's 15 hostile texts, a variation selector, a Hangul filler, a no-break space and a Cyrillic look-alike are tests in bash and fish.
- **AC-17** "Take over in the terminal" on the rounds card opens the drawer with a shell and leaves the thread waiting as it is.

**Into the thread**

- **AC-18** Lines selected in a shell are attached as in 7a (AC-14 to AC-16 there), and only by the user's press. The chip says "from your shell", and so does the sentence to the agent. What is sent is what is drawn, cleaned as 7a's.
- **AC-18a** Concealed cells are left out of what is copied or attached. Before Send, pressing a chip from a shell opens its exact text in Saffron's own colours. Under the chip is one quiet line: "This goes to {provider} when you send. Check it for passwords and keys." Saffron doesn't look for secrets and doesn't say that it does.
- **AC-19** Nothing of a shell reaches an agent, an event, a name or a draft in any other way than AC-18.

**The page**

- **AC-20** Split shows two tabs side by side, as the frame does, down to 960 px, where it isn't offered with the right panel open. The accent line marks the one with the keys. Everything matches `WsTerminal` within 1 px, but for text inside a terminal, within 2 px.
- **AC-21** While an agent's command runs in the folder, the terminal's bar says "An agent is working in this folder". The Changes panel says once, when a shell was opened in the thread: "Changes you make in your shell are shown here too." Tests: a file changed in a shell after a passing review makes the review not count; a commit
  made by hand in a shell is met by the Commit panel with a sentence, not an error; a repository made while a command runs behaves as ADR 0081 says.

## Decided while building (on record, ADR 0042)

- **A folder kept because a program couldn't be ended (AC-5a)** is removed at the next start, as any deletion that couldn't finish is: the user asked for it. Saffron looks again first, and keeps it longer while a process it can see still works in it. The sentence says so.
- **AC-15's wait.** Saffron waits for signals from a new shell, never for a time to pass before it writes. After a limit it gives up, says why and offers Copy, and nothing is written later.
- **AC-7a's queues.** Keys are never dropped and pastes are capped at 1 Mi characters each and 4 Mi waiting; past that a paste is refused in words. A program that reads nothing also gets no Ctrl+C written behind a paste that waits: closing the tab ends it.
- **Run again never offers the home folder,** as the command belongs in its own. In zsh and other shells it offers Copy only, until S7's hostile texts pass there.
- **The kitty keyboard protocol is off.** Bells and links aren't in the contracts.
- **The PTY, sessions and pidfds** are in `Saffron.Platform.Linux`, behind an interface in Core; `Saffron.Terminal` holds the engine's adapter and the queues.
- **"An agent is working in this folder"** is a fact on the shell's tab, from Core.
- **From infosec's review of the view (2026-12-27):** a draw that fails never stops the next frame; a paste's question names its shell and can be answered only for it; the desktop's primary selection is written only when the user selects by hand, never for Select all (0047, round C).
- **The way out by keyboard:** Ctrl and the key left of 1, whatever it types, but where its character has a control code (Portuguese's `\`), which stays the shell's. Ctrl+Shift+T works everywhere.
- **Keys typed while a paste waits** for the clipboard (2 s at most) are dropped if the paste asks or is refused, as they were meant to follow it; the page says so.
- **Drawing:** rows are made for at most 8 ms a frame, at least one; the others show what they had until then. A row that can't be drawn is blank and costs only itself. Of a letter with marks, the first 8 UTF-16 units are drawn (20 with an emoji); copying and a screen reader get all of it. A full drawer of such letters stays a little over a frame (p95 17.2 ms).
- **A shell whose picture can no longer be followed** takes no more input. Its last picture stays, with no cursor; the page says that Saffron can't show it, and closing the tab ends it.
- **A shell takes the keys only where the user left them.** One that opens late (Run again can wait 10 s for its prompt) shows its tab, and takes the keyboard only if the focus is still where it was at the press and no dialog is open. After Run again has put a command there, a Return counts only when pressed 400 ms or more after the command was shown (infosec, 2026-12-27). Other printing puts that off for at most 2 s, and the user's own typing after it doesn't, so a fast typist's Return counts.
- **A logout** (AC-5) is known by asking Plasma's session manager, 400 ms at most and starting no service; then nothing is asked. A quit looks at the shells for 3 s at most, asks when it can't tell what runs, and gives them 10 s to end; a shell that hangs as it starts is given up after 5 s, and ended if it comes later.
- **Marks and hidden characters** in a shell's lines, before and after Send, and in the paste and Run again dialogs: the first four marks of a character are drawn, more of them and invisible characters as codes. What is sent is unchanged.
- **Split** needs at least one shell and never shows two commands. A paste, close or Run again that meets an open question says so.
- **The clipboard is read** for 2 s and 3 MiB at most.
- **GTK 4.14** is the oldest the package takes: a screen reader gets nothing of the terminal before it.
- **For stream C, from the same review:** the paste dialog takes the keys before anything else can be typed, ignores a key already held, names the shell, and No is its default. Nothing but the user's press changes which shell a view with the keys shows. Hiding or disabling a control, or closing a dialog or card, never gives a shell the keys. Return held in the shell never sends a draft in the composer. Each with a test.
- **Run again, as built:** offered for commands recorded from this version on, as the folder a command ran in wasn't kept before (now kept with its result, relative to the thread's folder). After Ctrl+C at fish's prompt it opens a new shell until the next line has been run; when else it does is under Known limits. Its folder question also covers a `.git` between the command's folder and the thread's.
- **A sixth condition for Run again (AC-15):** the prompt's own text is exactly what it was when the shell first showed one; otherwise a new shell is opened. Both reviews showed that bash's continuation prompt (after `rm -rf \` and Return, say), `read -e` and fish's `read` pass the five. A prompt that changes, with git's state or the time, then always gets a new shell. So does a shell typed into before its first prompt, and one whose prompt is empty or ends in a row that is just `>`. What is on the screen after the cursor counts too: a prompt on the right that changes, a clock say, also always gets a new shell.
- **The engine is XTerm.NET 3.0.3** (2026-11-09): the newest that meets AC-6's 14 days when it was taken. The later ones, to 3.0.7, fix nothing Saffron uses; overline isn't drawn. The lockfile's hash holds the binary; the commit it names is only what the package says of itself.
- **What a closed tab left running** stays with its thread: a later delete counts it, and no worktree is removed by itself while it, or any program Saffron can see, works in the folder. A close waits 10 s at most for the terminal; past that the folder is kept.
- **fish 3** (Ubuntu 24.04 has 3.7) turns the marks on before it works its prompt out, so Run again also waits until fish has drawn something since; pressed while an open fish 3 shell still works its prompt out, it opens a new one.
- **Bracketed paste counts only for the process group that turned it on,** for pastes and for Run again.

## Known limits

- **Anything that draws exactly the shell's own prompt** can't be told from it. If a program does, a command put there by Run again lands in that program, without a Return. If a job in the background does, over a line that isn't finished (after `rm -rf \` or an open quote and Return, say), the command joins that line, and the user's Return runs both. The job has to know the prompt, and in fish to print the shell's marks as well; the user has to press Run again and then Return. The same holds after a program was killed before Saffron read that it turned the marks on.
- **Run again uses an open shell only when it knows that the line is empty:** the last line began at a prompt seen empty and at rest, and its one Return is all that was given since. After a Return pressed while a command runs, an answer typed to a program, or several lines pasted without marks, it opens a new shell, until one more line has been run from a resting prompt. In bash and fish 3 the same goes for a line, or a program, that was given a Ctrl, Alt, Escape or function key, or the mouse, as a key can be bound to a function that runs lines of its own. A fish that marks its prompts and commands (OSC 133, as fish 4 does) says when such a function is done, so there the line is still followed if the shell rests as Return is pressed.
- **After a program that was typed into, Run again wants one Return first.** Straight after `q` in less, or anything in vim, it opens a new shell, in bash and fish: what was typed may still be on its way. An empty Return at the prompt is enough, or one more command (in fish 4 the empty Return wasn't, from 479eaec0 until 2026-12-28). *Idea, not built, and for infosec first:* take the shell without that Return when its prompt is seen empty and at rest after the program.
- **A line that was typed at the prompt and then erased** still needs one real command in fish 4 before Run again uses that shell: a known line isn't looked at again, and fish marks no command for an empty one. Safe; it only opens a new shell.
- **Spaces with the cursor back before them look like an empty line,** as what stands after the cursor is compared without them. Harmless (infosec, 2026-12-28): such a line runs nothing, and it is only taken for empty once Return was pressed on it.
- **A prompt on the right counts,** so one that shows a time or a duration always gets a new shell. If a new shell's window gets another size before its first key, its prompt is known both as it was before and as it is at that key. A job started by the user's own start-up files could draw one of the two. In fish 4.9.3 a few wide prompts are still not known after such a resize, and get a new shell.
- **A question asked by the user's own start-up files,** when the first thing given is its answer, can be taken for the prompt; if the same question comes later, Run again can put the command into it, without a Return. Seen in fish 4.9.3; in fish 3 and bash it wasn't seen, but nothing rules it out. A first fix made ordinary shells unusable for Run again and was taken out. One to try: in fish 4, read the prompt again at each empty line until the first command mark confirms it.
- Under load, bash 5.3 sometimes turns its paste marks on after Ctrl+C without printing a new prompt, with the old text still on its line: Run again then doesn't take the line for empty and opens a new shell.
- Very rarely, after a Ctrl+C given just as a program ends, fish clears a command that Run again has just put on its prompt: the line is then empty and nothing has run.
- **A key's function that Saffron doesn't see:** in bash and fish 3, Tab, Backspace, Delete, Home, End and the arrows count as plain editing. If the user bound one to a function that runs a line, or if a fish 4 with its prompt marks off is still completing after Tab as Return is pressed, Saffron can take the Return for done too early. The prompt must still read exactly as the first one, with nothing unread, so what is left is a moment: a command put there then can land in what the shell starts next, without a Return.
- **Everything behind `ssh`, `tmux` or a container's shell is one process group:** if something there turned the marks on and the remote shell knows none, a paste of several lines runs line by line, unasked. Run again isn't offered to such a shell.
- An agent can make a repository after the shell was opened; a prompt that shows git's state then follows it unasked (R-099).
- The engine's table of combined characters is shared by all shells and holds 100,000: after that a new combination shows and copies as its base character until Saffron restarts.
- Run again doesn't know a prompt of two rows again after the window was narrowed so that its upper row wraps, nor after Ctrl+L, until the next prompt: it opens a new shell.
- Only Plasma's logout is recognised (GNOME's wasn't tried): elsewhere a logout that closes windows may be asked. A program that runs as the user could imitate Plasma's answer, which only skips the question.
- A shell that takes more than 0.4 s to show a command put on its prompt can get a new Return before the command is seen.
- On X11, a key held down in another window as the user comes to Saffron counts as a new press: a held Return reaches the shell.
- Of a character with many marks only the first are drawn, so two that differ can look alike; copying gives all of it. A screen that is slow to draw can show old and new rows together for a moment.
- A quit by a signal or a logout doesn't say what still runs.
- A `sudo` was tested with a stand-in. At the next start Saffron can't see another user's processes in a folder it kept.
- Ending programs needs pidfds (Linux 5.3); without them no shell starts. When only the shell has ended, its background jobs' output is no longer read.

- Bash's `!` can't be made safe by cleaning. A shell can leave its prompt between AC-15's test and the write: the text then lands in another program, without a Return.
- What a program shows can look like Saffron or like a password question, as in any terminal.
- Memory can be written to swap. The user's shell writes its own history file, Run again's commands included.
- Programs in this shell can't leave core dumps, and may open more files than in another terminal (524,288, not 1,024): they inherit Saffron's limits, and .NET raises the second before Saffron can read it.
- Text selected by hand in a shell can be read by every program that can read the desktop's primary selection, as in other terminals; what Select all takes isn't there. A program that runs as the user can read the screen over the accessibility bus.
- A connection's local server runs as the user, so it can read this terminal, type in it, or change the shell's start-up files.
- A program started here can hold a socket that makes agents' commands refuse (R-077).

## Streams

- **A** the pseudo-terminal, the engine's adapter, lifetime and limits. AC-1 to AC-8, AC-13, AC-15's test of the prompt.
- **B** the view: drawing, keys, selection, paste, accessibility. AC-7, AC-9 to AC-12, AC-14.
- **C** the page: tabs, "+", Split, Run again, Take over, chips. AC-4, AC-5, AC-15 to AC-20.

## For the owner

All four accepted: Gareth Hughes, 2026-12-26, "yes to all" ([ADR 0085](../decisions/0085-slice-7-in-three-parts.md), answers 3 to 6).

1. **The shell (R-099, a security exception).** The terminal is an ordinary one. What runs in it runs as you, with all your files, keys and logins, and Saffron's sandbox doesn't hold it. Agents write in the same folder. If you run `npm test`, `make` or a script there, you may run something an agent changed. Some things run without
   your asking: a prompt that shows git's state, or pressing Tab to complete a command, can start a program that a file in the folder names. Saffron asks first when it opens a shell on a git repository an agent may have made, but not when you move into one yourself. An agent's own commands can't read your terminal or type in it. A connection's
   local server can, because it also runs as you, and an agent might get it to.
2. **Run again in my shell (part of R-099).** This puts an agent's command on your prompt, and you press Return. In the sandbox it couldn't reach your home folder. In your shell it can, so the same command can do more harm. Saffron shows you anything unusual in it first, but can't tell whether a command is safe.
3. **Lines from the shell (data leaving the computer).** Lines you select in your shell and send go to the model's provider and are kept in the thread until you delete it. A shell can show what no agent has seen: passwords, keys, mail, other people's details. Saffron reminds you to check, but doesn't look for secrets. The lines can also hold text
   that tries to steer the agent.
4. **What you change in the shell.** Saffron can't tell your changes in the folder from the agent's. Yours appear in the thread's changes, are offered in its commit, and can go to the provider when a commit message is drafted or a workflow sends the changes to an agent. If you clone a repository there while an agent's command is running, a later
   command of that thread could change or delete it.

XTerm.NET is accepted on record with AC-6: MIT, a year old, one named publisher on NuGet, and it reads everything the terminal shows inside Saffron's own process.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | What the user types and sees in their own shell is held in memory; lines they attach are stored with the message and sent |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | The model's provider gets the lines the user attaches |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Scrollback goes with the tab; attached lines go with the thread, as 7a's |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The provider and the call are the ones a message already uses |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** PIA: [docs/privacy/0001-architecture-plan.md](../privacy/0001-architecture-plan.md)
