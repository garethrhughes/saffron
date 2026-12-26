# Spike S7: the user's shell tab

Run on 2026-12-26 for [ADR 0013](../../docs/decisions/0013-terminal.md) and proposal 0001, sections 9 and 15.
Throwaway code; nothing under `src/` or `tests/` changed.

## Verdict

**S7 passes: native works, so the xterm.js fallback is not triggered.** Build **A: the XTerm.NET engine with a view of Saffron's
own**, drawn by our own GTK handler (not MAUI's `GraphicsView`), over a pseudo-terminal opened with `posix_spawn` by P/Invoke.

- **A** draws a drawer-sized terminal at a p95 of about 3 to 4 ms while 60 MB is printed, and parses off the UI thread.
- **C (VTE)** is the more mature emulator, but it parses on the UI thread: p95 33 to 36 ms for coloured output, whatever the
  renderer or the size. It misses the 16.7 ms target, can't match the frame's text width, and is Linux only.
- **B** buys nothing A lacks today. It is the way out if XTerm.NET is abandoned; the licence (MIT) also allows a fork.

| # | Question | A: XTerm.NET, own view | C: VTE for GTK 4 |
|---|---|---|---|
| 1 | PTY | **Pass** | **Pass** (it adopts the same PTY) |
| 2 | Speed, p95 under 16.7 ms | **Pass** in the drawer; at the edge full-window with software drawing | **Fail** on coloured output |
| 3 | Correctness | **Pass**, 28 of 28; programs 12 of 12 | **Pass with gaps**, 26 of 28; programs 12 of 12 |
| 4 | Keys | **Pass**, 31 of 31 | **Pass**, 31 of 31 |
| 5 | Look | **Pass**, text within 2 px of the frame | **Partial**: whole-pixel cells, 3% narrow |
| 6 | Safety | **Pass**, with rules for Saffron (below) | **Pass**, same rules |
| 7 | Accessibility | **Pass, with a widget type of our own** (107 lines, built here) | **Pass** on 26.04; **none** in 24.04's version |
| 8 | Cost to finish, Linux (A = 1) | 1 | about 0.7, and a second terminal for Windows and macOS |

B was not built. It shares A's view and PTY, so rows 1, 2 (drawing), 4, 5 and 7 carry over. Its cost is about 2.5 to 3.

## Versions, and where numbers were taken

Ubuntu 26.04.1, .NET SDK 11.0.101, GTK 4.22.4, GTK backend 0.1.0-preview.16, XTerm.NET 3.0.7, Porta.Pty 2.2.6,
`libvte-2.91-gtk4-0` 0.84.0-2 (`apt-get download`, sha256 `9b038781...b393`, unpacked, never installed), fish 4.9.3, Ryzen 7 5800X.
Everything ran under **Xvfb** with a private bus and an empty HOME. There was **no GPU**: drawing is GTK's Cairo renderer, or
its GL renderer on software GL. Other work shared the machine, so runs were repeated and ranges are given.

## Candidates for A

| Package | Licence | State on 2026-12-26 | Fit |
|---|---|---|---|
| **XTerm.NET** 3.0.7 | MIT | 1 year old, 49 releases, last 2026-12-21; 45 stars; two main authors | Used. net10.0, no dependencies, nullable, `IsAotCompatible`, 2,035 test methods, about 31,000 lines |
| XtermSharp.Net 0.2.31 | MIT | Repository made 2026-12-09, 0 stars | Too new; needs NStack.Core |
| Terminal.Emulation 0.4.7 | MIT | 21 releases, last 2026-11-22 | Plausible second choice; not tried |
| VirtualTerminal 1.14.0 | Apache-2.0 | One author, 11 stars | Not tried |
| Hex1b 0.177 | MIT | Very active | A TUI framework that contains an emulator; brings QRCoder and logging |
| DeBlasis.GhosttyVt 1.4.x | MIT | Unofficial binding | Ships a native library; not tried |
| VtNetCore | see its repository | Targets .NET Standard 1.3 and 2.0 | No |

The risk in XTerm.NET is its youth and pace: major version 3 within a year. It needs an exact pin, one adapter project, and our
own correctness checks run on every bump.

## 1. The pseudo-terminal: pass

`Spike.Checks/PosixPty.cs`, P/Invoke only. **glibc's `posix_spawn` does the step managed code can't.** `POSIX_SPAWN_SETSID` makes
the child a session leader; its first file action then opens the terminal without `O_NOCTTY`, which on Linux makes it the
controlling terminal. `TIOCSCTTY`, `forkpty`, `setsid -c` and a mode of Saffron's bridge are not needed. It uses
`addclosefrom_np` (glibc 2.34; 24.04 has 2.39) and `addchdir_np`.

| Check | `posix_spawn` | Porta.Pty |
|---|---|---|
| Session leader, controlling terminal, foreground group | yes | yes |
| Descriptors in the child, with one left open without close-on-exec in the parent | 0, 1, 2 | 0, 1, 2 |
| Environment, with `SAFFRON_*` set both natively and through .NET | exactly the 8 given | exactly the 8 given, **only with `InheritEnvironment = false`**; the default passes everything on |
| Folder, starting size, resize seen as SIGWINCH, exit status 7 | yes | yes |
| Login shell | yes: `bash -l` run; an `argv[0]` that starts with `-` arrives as given | `-l` only; it sets `argv[0]` itself |
| Kill | ours to write | SIGHUP to the shell only |
| Native AOT | works, no warnings | works, no warnings; ships a native library per system |

**Ending a terminal.** Each shell job has a process group of its own, so killing one group is not enough. SIGHUP and SIGCONT to
every process of the session ended the shell and left a `nohup` job and one that ignores SIGHUP; SIGKILL to what remained ended
those. A process that called `setsid` itself leaves the session and survives. When Saffron itself was killed, the kernel hung
the shell up within about 100 ms.

Use `posix_spawn` on Linux. Porta.Pty is the candidate for Windows and macOS later. Neither was run there.

## 2. Speed: A passes, C fails

60 MB files of 4,000 distinct lines, printed with `cat`. "Colour" has 16, 256 and true colours in a third of its words. Frame time
is the frame clock's `before-paint` to `after-paint`, as in S2, on the UI thread. Three runs each; six for A in the drawer.

| p95 frame time, ms | A, own handler | A, `GraphicsView` | C, VTE |
|---|---|---|---|
| Drawer, 1136 x 300, plain | median 3.0 (2.4 to 15.3) | 2.4 to 3.4 | 13.8 to 14.0 |
| Drawer, colour | median 3.9 (3.0 to 12.9) | 3.9 to 5.1 | **32.9 to 36.4** |
| Whole window, 1440 x 900, plain | 18.1 to 19.3 | 16.9 to 18.8 | 20.9 to 29.0 |
| Whole window, colour | 15.2 to 17.9 | 19.4 to 20.0 | **42.9 to 48.9** |
| Whole window, colour, software GL (one run) | 11.9 | not run | 39.5 |

| Other figures | A, own handler | C, VTE |
|---|---|---|
| 60 MB printed, drawer | 0.75 to 1.7 s | 1.0 to 1.2 s |
| Ctrl+C to the prompt on screen, drawer | about 5 ms (the check's own step) | 25 to 39 ms |
| Ctrl+C, whole window | 1 to 14 ms | 30 to 43 ms |
| Delay of a callback posted to the UI thread, p95, drawer, colour | 1.4 to 4.3 ms | 24.5 to 26.8 ms |

- The high ends of A's drawer ranges came while other work loaded the machine; quiet runs were 2.4 to 4.2 ms.
- A's own drawing is 1 to 2 ms in the drawer and 3 to 5 ms full-window. The rest of a full-window frame is GTK copying the whole
  window in software: repainting a nearly empty one had a p95 of 8.2 ms. So the full-window miss is a software-drawing figure.
- VTE at one row high still had a p95 of 27 to 34 ms on colour, so its cost is parsing, not drawing. It repaints only what changed, and beats A when
  little does (0.3 ms). A should learn that: XTerm.NET reports which rows changed.
- The engine alone parsed 56 to 183 MiB/s. 10,000 lines at 155 columns take 36 MiB **per terminal**.
- Ctrl+C was written to the PTY; question 4 shows the key produces the same byte.

## 3. Correctness

`tools/check_vt.py`, the same 28 checks for each view: cursor addressing, wrap, insert and delete, scroll regions, origin mode,
alternate screen, line drawing, colours and cursor (read from pixels), six kinds of wide or combined character, reflow both ways,
bracketed paste, mouse press, drag and wheel, answers, scrollback cap, selection as text. **vttest itself was not run.**

- A: 28 of 28. C: 26 of 28. VTE counts an emoji joined with ZWJ as 4 cells and one with variation selector 16 as 1; many programs
  count 2. When narrowed, VTE moves the top of the text into scrollback.
- `tools/check_programs.py`, 12 of 12 in both: vim (open, edit, save, screen restored), less with a search, htop, top, bash job
  control, fish with Tab completion and no warning, resize.

## 4. Keys: pass

`tools/check_keys.py`, real key events, 31 of 31 in both: letters, Ctrl+C, D, Z, K, O, N, Space and \, Alt+letter, arrows (both
modes), Home, End, Page Up, Delete, F1, F5, F12, Shift+Tab, a dead key (é) and a Compose sequence (©).

A capture-phase key controller on the window kept Ctrl+Shift+D, T, E, K and Ctrl+`, and the program saw nothing. The design's rule
takes **every** Ctrl+Shift+letter, so Saffron must itself provide Ctrl+Shift+C and V, and GTK's Ctrl+Shift+U entry is lost.

## 5. Look

`tools/check_look.py` draws the frame's five lines beside the reference.

- **A**: cells are 7.2 x 20.4 px, exactly 12 px Geist Mono at 1.7. Every line's left and right edge is within 1 px of the frame,
  its top within 2 px. The spike's cursor fills the row; the frame's is 7 x 14, which is ours to draw.
- **C**: cells are whole pixels, 7 x 20 at best, so a 62-character line ends 12 px early.
- Both take our 16 colours, background, cursor and selection colours, cap scrollback at 10,000 lines and appear in Xvfb captures.
- VTE keeps scrollback in an unlinked file in `/tmp`, so what was printed reaches a disk or a memory disk. A keeps it in memory.

## 6. Safety: pass, with rules

`tools/check_safety.py`: 26 of 26 for C, 25 of 26 for A. In A every such request is an event, so nothing happens unless Saffron acts.

| A program tries to | A, as set in `Engine.cs` | C |
|---|---|---|
| Write or read the clipboard (OSC 52) | Off by two options; write is **on** by default | Not supported |
| Have the title typed back | Never answered (`WindowOptions` all off) | Answered with an empty title |
| Have other text of its own typed back | None as sent, and no newline. XTGETTCAP returns the name asked for, as hex digits only | None |
| Raise a notification | OSC 99 off by option. **OSC 9 still raises an event** (the one failed check): don't subscribe | Not raised |
| Open a link | Only reported; never open one without Saffron's own dialog (ADR 0084) | `allow_hyperlink` off, the default |
| Transfer files or show images | Image and file protocols off; three are **on** by default | Sixel off; nothing else |
| Resize or move the window | Off | Ignored |
| Hang it with huge or unfinished sequences | No | No |

**Paste.** Both remove ESC and the 8-bit CSI from a paste, so `ESC[201~` inside can't end the bracket. With bracketed paste off, a
newline is Return and the line runs.

**"Run again in my shell"** (`tools/check_runagain.py`: 15 hostile texts, bash and fish, both views):

| How the text is put on the prompt | bash | fish |
|---|---|---|
| Written as it is | 8 of 15 ran by themselves | 8 of 15 |
| Only wrapped in paste brackets | 1 ran (an embedded `ESC[201~`) | 2 ran (that, and Ctrl+C then a line) |
| **Cleaned, then pasted in brackets** | **none** | **none** |

Besides newlines, bash ran a line on Ctrl+O and on Ctrl+X Ctrl+E. The rules:

1. Turn line ends into `\n` and tabs into spaces. Drop every other control character (C0, DEL, C1), every invisible format
   character (Unicode Cf: bidi overrides, zero width), line and paragraph separators, and trailing newlines.
2. Paste it in brackets, and only when **the shell is at its prompt**: the terminal's foreground group (`TIOCGPGRP` on the master)
   is the shell's own, **and** bracketed paste is on. Otherwise the text goes to vim, ssh or a password prompt. The first test worked
   in bash and fish. A's engine tells the second; VTE has no call for it.
3. With bracketed paste off, refuse. A cleaned three-line command ran by itself in bash that way.
4. Never send Return, and show the user the cleaned text.

What cleaning can't fix: in bash `!` still expands on Return (`echo !touch` ran `echo touch ran`), so the line that runs can differ from
the line shown. And text the user had already typed stays in front of what is pasted.

## 7. Accessibility

Read over AT-SPI (`tools/check_a11y.py`). A plain drawing area is a nameless panel. With `AccessibleArea.cs`, a widget type registered
from .NET that implements `GtkAccessibleText` (GTK 4.14, which 24.04 has), A gives the role "terminal", the screen's text, the caret and
change events: the same kinds as VTE 0.84. VTE 0.76, which is 24.04's, has no accessibility calls or strings in its library. No
screen reader was run.

## 8. Cost to finish

Sizes are relative: S, M, L.

| Piece | A | B | C |
|---|---|---|---|
| PTY, ending a session, environment, login shell | M | M | M |
| Engine | S: adapter, pin, our checks in CI | **L+**: parser, buffer, reflow, widths, key and mouse encoding | S: bindings by hand (GirCore has none) |
| View: only changed rows drawn, cursor shapes, blink, underline styles, box characters | M | M | none |
| Selection by word and line, copy, paste, wheel, scroll bar, links | M | M | S |
| Keys and input methods, pre-edit shown at the cursor | M | M | S |
| Accessible text, limited in rate, with correct offsets | S to M | S to M | none (24.04: not possible) |
| Run again, at-prompt test | S | S | S, less certain |
| `.deb` dependency | none | none | `libvte-2.91-gtk4-0`, in `main`: 0.76 on 24.04, 0.84 on 26.04 |
| Windows and macOS | a drawing and key layer, and a PTY, each | the same | **a different terminal** |

B's size is judged from XTerm.NET: 31,400 lines, of which images, search and kitty extras could go. An honest subset is
5,000 to 7,000 lines and its tests, and then years of small corrections.

## Checks on this code

Both projects build with no warnings. Semgrep (`p/csharp`, `p/python`, `p/secrets`, `p/security-audit`): 0 findings in 26 files; it could
not parse five spans of `TermViews.cs` (new C# syntax). There are no unit tests: this is throwaway code.

## Unproven

- Frame times on a GPU, on Wayland, at 2x, or with several terminals printing at once.
- ibus or fcitx (only GTK's own dead keys and Compose), and Orca or any other screen reader.
- Ubuntu 24.04 itself: its packages were read, not run. The GTK head under Native AOT; only the engine and the PTY were.
- Windows and macOS, for everything here.
- XTerm.NET over years of use; the full vttest.

## Running it

`S` is this folder; every output folder must be new. Build `Spike.Checks` and `Spike.Terminal` with `-c Release`.

```bash
$S/Spike.Checks/bin/Release/net11.0/Spike.Checks pty <dir> $S/tools/child_report.py      # question 1; also: engine <file>, die <pidfile>
SPIKE_VTE=<unpacked>/libvte-2.91-gtk4.so.0 $S/tools/run.sh <dir> direct|canvas|vte python3 $S/tools/bench.py <folder with plain.txt and colour.txt>
SPIKE_CHILD="/bin/sh|-c|stty raw -echo; exec sleep 1000" $S/tools/run.sh <dir> direct python3 $S/tools/check_vt.py   # also check_keys, check_safety
$S/tools/run.sh <dir> direct python3 $S/tools/check_programs.py                          # also check_runagain.py bash|fish
```

`SPIKE_SIZE=1136x300` gives the drawer's size, `GTK_A11Y=atspi` turns accessibility on, `GSK_RENDERER=ngl XVFB_EXTRA="+extension GLX"`
uses software GL. The printed files are any text of 50 MB or more; ours were made at random and are not kept.
