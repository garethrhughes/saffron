# S10 part A probes

Run 2026-12-03 08:18 on Linux 7.0.0-44-generic x86_64, bubblewrap 0.11.1, `kernel.apparmor_restrict_unprivileged_userns = 1`, as uid 1001, no root.

| Probe | What | Must | Result |
|---|---|---|---|
| A1 | A command runs, under Ubuntu's stock AppArmor policy, with no root | exit 0, prints ok | pass |
| A2 | Ordinary tools work: git status, python3, node, a pipeline, a subshell, background job and wait | exit 0 | pass |
| S1 | A new user namespace (unshare -U) | EPERM | pass |
| S2 | Every other namespace through unshare(1): mount, pid, net | EPERM each | pass |
| S3 | A nested bwrap (the CLI's own route) fails | non-zero | pass |
| S4 | mount a tmpfs | fails | pass |
| S5 | An AF_UNIX socket (the session bus, an agent's socket, docker.sock) | PermissionError | pass |
| S6 | socketpair(AF_UNIX) still works (used by many tools for pipes between their own processes) | exit 0 | pass |
| S7 | io_uring_setup, bpf, perf_event_open, keyctl, userfaultfd, setns, ptrace | EPERM each | pass |
| S8 | clone3 returns ENOSYS; fork and threads still work through clone | ENOSYS, then exit 0 | pass |
| S9 | An x32 system call | the process is killed (SIGSYS) | pass |
| N1 | TCP to a public address | fails: no route | pass |
| N2 | A DNS lookup | fails | pass |
| N3 | Loopback inside the sandbox works (a test server talking to itself) | exit 0 | pass |
| F1 | The working folder is writable, and the write is seen outside | file exists afterwards | pass |
| F2 | The rest of the home folder is empty: ~/.ssh, ~/.claude, ~/.local/share (Saffron's data folder) absent | none exists | pass |
| F3 | Outside home is read-only: /usr, /etc | both writes fail | pass |
| F4 | /tmp is private to the command: a file written there is not in the host's /tmp | absent outside | pass |
| F5 | /run is empty: no session bus, no docker socket, no user runtime folder | /run/user absent | pass |
| F6 | The working folder's .git can be made read-only with one more bind (O-1 of slice 2c) | write fails, read works | pass |
| P1 | Host processes are invisible: no /proc/<pid>/environ of the app or the CLI to read (S3 finding e) | only the sandbox's own processes | pass |
| P2 | A command that escapes its session (setsid, then exits) leaves nothing behind | no sleep left | pass |
| P3 | SIGKILL to bwrap mid-command ends the whole tree | no sleep left | pass |
| P4 | Output arrives line by line while the command runs (S3 finding g failed for the CLI) | lines about 0.3 s apart | pass |
| P5 | The environment is the five variables Saffron set; nothing of the app's (a token) leaks | exactly those | pass |

25 of 25 pass. AppArmor denials in the kernel log during the run: 0.
