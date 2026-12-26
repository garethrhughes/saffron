# 0045 — Slice 7b: your shell in the drawer

**Date:** 2026-12-26
**Status:** Draft. Not built before the owner has answered (see "For the owner") and infosec has read it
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
- **AC-2** It is the user's login shell from the system's account record, started as a login shell in the thread's working folder: the worktree, the checkout, or the Scratchpad thread's own folder. A folder that is gone gives a sentence and no shell.
- **AC-3** The child has descriptors 0, 1 and 2 only, a session and a controlling terminal of its own. Its environment is the one Saffron was started with, without every variable that Saffron or its runtime set
  or that names a Claude credential or setting, with `TERM=xterm-256color` and `COLORTERM=truecolor`. A test plants a descriptor and variables and finds none.
- **AC-4** Closing the drawer, another thread or another screen leaves shells running. A shell's tab says when it ended and how; "+" gives a new one. At most 8 shells in a thread and 24 in all.
- **AC-5** Closing a shell's tab, deleting the thread, removing its worktree and quitting end it: a hang-up to every process of its session, then after a grace a kill of what remains. When something else than the shell itself runs in it, Saffron asks first, naming the program.
  A program that left the session survives, as in any terminal; that is a known limit.

**The terminal**

- **AC-6** Engine: XTerm.NET, pinned exactly, in the new project `Saffron.Terminal`, the only place it appears; an architecture test holds it. S7's 28 correctness checks run as tests on every build.
- **AC-7** Parsing is never on the UI thread. In the drawer, p95 frame time stays under 16.7 ms while a large file prints. Ctrl+C reaches the program at once. Only changed rows are drawn. A program that floods is slowed by the terminal, not by memory.
- **AC-8** 10,000 lines of scrollback a shell, in memory only, gone with the tab. Nothing typed or printed is logged or stored.
- **AC-9** Colours: the 16 come from Saffron's roles, as in 7a; 256 and true colour are drawn as the program asks, which is a terminal's job.
- **AC-10** Every key goes to the shell but Ctrl+Shift+letter and Ctrl+` (to the composer) (DQ-6). Ctrl+Shift+C copies, Ctrl+Shift+V pastes. Input methods and dead keys work. Ctrl+D is the shell's (DQ-76).
- **AC-11** A resize of the drawer or window reaches the program, and text reflows.
- **AC-12** A screen reader gets the role "terminal", the text and the caret; output is announced at a bounded rate.

**What a program in it can't do**

- **AC-13** Off, each with a test: clipboard writes and reads, title and other answers that carry a program's text, notifications (OSC 9, 99, 777), images, file transfers, moving the window, opening a link. A title from a program is shown nowhere.
- **AC-14** A paste goes in brackets when the program asked for them, with escape characters removed. Without them, a paste of more than one line asks first and shows the text.

**Run again in my shell, and Take over**

- **AC-15** It puts the command on the prompt and never presses Return. The text is cleaned by S7's rule 1, pasted in brackets, and only when the shell itself is in the foreground and has asked for bracketed paste. Otherwise nothing is written, and Saffron says why.
  It goes to the shell tab shown last, or a new one, once that is ready by the same test: never after a wait of some seconds.
- **AC-16** If cleaning changed the text, or it has several lines, a dialog shows the exact text first. S7's 15 hostile texts are tests in bash and fish.
- **AC-17** "Take over in the terminal" on the rounds card opens the drawer with a shell and leaves the thread waiting as it is.

**Into the thread**

- **AC-18** Lines selected in a shell are attached as in 7a (AC-14 to AC-16 there), and only by the user's press. The chip says "from your shell", and so does the sentence to the agent. What is sent is what is drawn, cleaned as 7a's.
- **AC-19** Nothing of a shell reaches an agent in another way: not in a prompt, an event, a name or a draft.

**The page**

- **AC-20** Split shows two tabs side by side, as the frame does, down to 960 px, where it isn't offered with the right panel open. The accent line marks the one with the keys. Everything matches `WsTerminal` within 1 px, but for text inside a terminal, within 2 px.

## Streams

- **A** the pseudo-terminal, the engine's adapter, lifetime and limits. AC-1 to AC-8, AC-13, AC-15's test of the prompt.
- **B** the view: drawing, keys, selection, paste, accessibility. AC-7, AC-9 to AC-12, AC-14.
- **C** the page: tabs, "+", Split, Run again, Take over, chips. AC-4, AC-5, AC-15 to AC-20.

## For the owner

1. **R-099.** The shell is an ordinary terminal: it runs as the user, outside Saffron's sandbox, in a folder agents write to. The shell itself runs little by itself there. But a command the user types (`npm test`, `make`, a script) runs
   files an agent may have changed, with all the user's rights, where the agent's own run of it was held by the sandbox. "Run again in my shell" makes that one press easier.
2. **Lines from the shell go to the model's provider** when the user attaches them and presses Send. A shell can show what no agent has seen: other folders, keys, mail.
3. **A new dependency:** XTerm.NET, MIT, a year old, two main authors, pinned exactly.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | What the user types and sees in their own shell is held in memory; lines they attach are stored with the message and sent |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | The model's provider gets the lines the user attaches |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Scrollback goes with the tab; attached lines go with the thread, as 7a's |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The provider and the call are the ones a message already uses |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** PIA: [docs/privacy/0001-architecture-plan.md](../privacy/0001-architecture-plan.md)
