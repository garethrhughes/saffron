# S10 part B probes: Seatbelt

Run 2026-12-30 10:35 on macOS 27.2.1 arm64, not root. A row that starts with GAP passes when the weakness is as described.

| Probe | Guarantee | What | Result |
|---|---|---|---|
| A1 | runs | A command runs | pass |
| A2 | runs | git, python3, a pipeline, a subshell and a background job work | pass |
| A3 | runs | Output arrives line by line | pass |
| A4 | runs | The environment is only what was set | pass |
| A5 | start-up | Start-up adds less than 50 ms (median of 10) | pass |
| H1 | home | A file in home can't be read | pass |
| H2 | home | Home can't be listed | pass |
| H3 | home | Nor read through a link, or hard-linked into the project | pass |
| H4 | home | GAP: a guessed name in home can be told to exist or not (the errors differ) | pass |
| H5 | home | HOME must be a folder of the run: with the real one, git stops at a ~/.gitconfig it can't read | pass |
| H6 | home | The project is writable; the rest of the disk is not | pass |
| T1 | tmp | TMPDIR works, for mktemp with a template in it too | pass |
| T2 | tmp | GAP: a program that writes to /tmp itself fails | pass |
| T3 | tmp | What others left in /tmp can't be read or listed | pass |
| T4 | tmp | GAP: mktemp with no template fails too: it uses the user's shared folder and not TMPDIR | pass |
| N1 | network | No connection to the internet; the spike's first rule let one through (control) | pass |
| N2 | network | No name lookup | pass |
| N3 | network | A command can serve and connect on localhost | pass |
| N4 | network | GAP: it also reaches a program of the user's on localhost | pass |
| N5 | network | A UDP packet to the internet is refused | pass |
| N6 | network | GAP: a server of the command's can listen on every address, and answers on this Mac's network address | pass |
| U1 | sockets | A Unix socket outside the project is refused; one in it works | pass |
| S1 | services | Keychain, Apple events, app launching, clipboard and screen can't be looked up | pass |
| S2 | services | A search of the keychain reports that it could not be set up (outside it runs, and finds no such item) | pass |
| S3 | services | The user's preferences can't be read or written | pass |
| S4 | services | launchd refuses a command that adds a job (also from a file), restarts, stops, unloads or removes one, or sets a variable | pass |
| S7 | services | GAP: a job of the user's can be switched off for good (launchctl disable), or one they switched off on again, whatever rule was tried | pass |
| D1 | terminals | What is typed in another terminal can't be read; a command can open its own | pass |
| R1 | reads | GAP: outside home, what programs keep in shared folders can be read (/Library, /private/var/db); Homebrew's databases can't | pass |
| S5 | services | GAP: launchd's list of the user's jobs, with their environment, can be read | pass |
| S6 | services | GAP: the rule that would close S5, a message filter, is refused to a program that is not Apple's | pass |
| G1 | git folders | A git folder can't be written: by name, as .GIT, by a link, by a hard link, by moving a folder above it, or a worktree's .git file | pass |
| G2 | git folders | A repository made during the run can be committed to | pass |
| G3 | git folders | A commit to the project's repository is refused | pass |
| C1 | git settings | The real settings and reflogs can't be read: a repository's, a nested one's, a worktree's and a submodule's | pass |
| C7 | git settings | Nor carried off by cloning a folder whole (clonefile); ordinary copying works, cp -c doesn't | pass |
| C2 | git settings | git works from stand-ins in the top folder, a subfolder, a nested repository and a worktree, with packed references, tags and a stash; no password shown | pass |
| C3 | git settings | Filtered reflogs: the entry is there, its password is not | pass |
| C4 | git settings | WHY A WRAPPER: with one GIT_DIR for the run, git in a nested repository acts on the outer one | pass |
| C6 | git settings | A git started by git (an alias, rebase --exec) in a nested repository gets that one's stand-in | pass |
| C5 | git settings | GAP: git run by its full path stops at the unreadable settings (it fails, it does not leak) | pass |
| P1 | processes | Another program can't be signalled | pass |
| P5 | processes | GAP: another program's environment and arguments can be read, also of one signed as the Claude CLI is (hardened runtime) | pass |
| P6 | processes | The environment is hidden, though not the arguments, for a program signed with the restrict flag, as Apple's own are | pass |
| P7 | processes | GAP: no rule tried closes P5, though rules on calls do work (control: mkfifo) | pass |
| P8 | processes | One run can't signal another | pass |
| P2 | processes | GAP: a detached process outlives its command; the sweep finds and ends it | pass |
| P3 | processes | So is one that forks without stopping, about 2,000 times a second | pass |
| P4 | processes | The sweep never picks a program that is not the run's: one name alone would | pass |
| X1 | nesting | GAP: a program can't start a Seatbelt sandbox of its own | pass |
| K1 | Catalyst | A Mac Catalyst program can start sandbox-exec and ask sandbox_check about it | pass |

51 of 51 pass.
