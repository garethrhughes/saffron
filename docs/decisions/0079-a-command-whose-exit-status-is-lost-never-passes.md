# 0079. A command whose exit status is lost never passes

**Status:** Accepted on record ([0042](0042-what-comes-to-the-owner.md)), 2026-12-22. The wording in points 3 and 4 is a placeholder (DQ-270).
**Amends:** [0069](0069-workflow-loops-escape-when-stuck.md)'s exit status (feature 0028, round 5, as built).
**Issue:** #58. Amendment 1, below: #34.

## Context

An agent, and a workflow's check, read a command's exit status to decide whether a build or test passed. Two things tell it: the
sandbox process's own code, and a line the command's shell wrote from its EXIT trap. .NET once reported 0 for a shell that exited 1
(feature 0028), so a non-zero from either was taken. Measured in review (2026-12-22): of 19,200 runs of `exit 7` under load, the
runtime's code was wrong 9 times and the status line was right every time. But a 0 with no line was still read as success.

- **The trap's line is often missing.** A shell killed by SIGKILL or SIGSEGV, replaced with `exec`, given its own EXIT trap, or whose
  copy of the control stream was closed writes none. With a wrong 0 from the runtime each of those failures read as a pass (reproduced
  with the stand-in sandbox, which can report every process as having exited 0).
- **It could not simply be required.** `exec true` and a command with its own EXIT trap end normally without it.
- **What issue #58 saw was most likely not a lost status.** A test run started under `nohup` ignores SIGHUP, and so does every program it
  starts. Bash can neither trap nor die of a signal ignored when it starts, so `kill -HUP $$` did nothing and the command's true status
  was 0. `nohup dotnet test` fails that one row, and no other, every time. How the run in the issue was started is not on record.

## Decision

1. **A shell of Saffron's own, outside the command's, writes the status.** The sandbox starts a small bash that runs the command's shell
   as its child and writes the child's status on the control stream, however the child ended. It catches the signals the command's shell
   traps, so one sent to the process group does not end it. The command's shell writes only the folder it ended in.
2. **A 0 needs that line.** The process's non-zero code, or any non-zero line, is the exit code, as before. A 0 with no status line is
   *unknown*: no exit code, not a timeout, and an error.
3. **Unknown is said.** The agent's result is an error that begins "Saffron couldn't read how this command ended, so it doesn't count as
   passed. Run it again." The command's row is failed and says the same. The stored `tool_result` has no `exit_code`.
4. **A workflow's `run` step fails, and offers Retry** (`run_status_unknown`, code `exit_status_unknown`). Its card says "Saffron couldn't read how the workflow's command
   ended, so it doesn't count as passed. Retry runs it again.", never that the command couldn't run. It returns nothing, so no condition,
   `finish`, baseline or label can read an answer into it. The same holds for an optional check and the check before the first step.
5. **The sandbox's self-test ends with a mark of its own.** Its first line says only that the script ran. It passes when its last line,
   printed after every probe, is there too, so a script that died early with a wrong 0 is not kept as a pass for the session.
6. **A status line proves the command ran.** The sandbox's own words on the control stream ("bwrap: ...") are read as "never started"
   only when no status line is there.

## Alternatives

- **A made-up non-zero exit code.** Smaller, but false; and with an accepted baseline a non-zero code can still be judged 0.
- **An exit code of null, as a timeout has.** The stages would say "timed out", and a workflow's own condition (`exit_code == 1`) could
  still take it for a pass.
- **bwrap's `--json-status-fd`.** It needs a descriptor .NET's process start cannot pass, and works for one sandbox only.

## Consequences

- Each command starts one more bash. A command's `$PPID` is that shell, and `SHLVL` is one higher.
- A command that ends normally keeps its status, whatever it does to its own shell, traps or descriptors, and however much its
  background programs write on the control stream meanwhile: the lines are read as they arrive, not looked for in kept text. The one
  exception is a command that kills Saffron's outer shell: it reads as that shell's death (137).
- A command killed by the kernel's OOM killer reads 137, whether its shell or a program it started was killed.
- A command that sets out to write on the control stream still can (feature 0006, infosec F-6). Its shell's own code can write on
  bash's saved copy, fd 10. Any program it starts can open that copy through `/proc/<its shell's pid>/fd/10`, as it always could, and
  now the outer shell's as well, `/proc/<outer pid>/fd/3`. A non-zero from the process still wins over a forged 0.
- So point 6 narrows a false "did not start"; it does not close it. A command that writes the sandbox's words and also kills the outer
  shell leaves no status line and still reads as refused, although it ran. (Closed by [0080](0080-a-host-socket-that-closes-as-a-command-starts.md),
  point 2: the outer shell's first line says the command's shell was started.)
- Not changed: Saffron started under `nohup` passes the ignored SIGHUP to commands, as any program does. (Changed by amendment 1.)
- Not changed here: a check with a real non-zero status is still judged against its baseline by 0069's rules. Since
  [0069's amendment 3](0069-workflow-loops-escape-when-stuck.md#amendment-3-accepted-on-record-2026-12-22-a-failing-check-that-was-cut-short-is-never-judged-as-0)
  a signal's status never judges as 0 (issue #60).

## Amendment 1 (accepted on record, 2026-12-23): a command's signals are a terminal's

Issue #34. .NET's runtime ignores SIGPIPE, and what a program is started with ignored it goes on ignoring, so `yes | head -1` printed
"Broken pipe" and gave `PIPESTATUS` `1 0`. Measured in a command: SIGPIPE was the only signal ignored, and none was blocked.

1. **The command's shell starts with every signal at its default.** The outer shell starts it through `/usr/bin/env --default-signal`,
   which becomes that shell. A shell cannot do this itself, and changing it in Saffron's own process would change it for the whole app
   while anything starts. All of them, not SIGPIPE alone: SIGHUP, ignored when Saffron was started under `nohup`, is put back too.
   Nothing blocked is unblocked, as nothing was. `env` is coreutils, which the self-test and any Linux system already need; the option
   came in 8.31 (2019). It is tried first on `true` (about 4 ms a command, as the review measured it), so an older `env` leaves the signals as before.
2. **The outer shell goes on ignoring SIGPIPE**, said in its own script now. At its default, a control stream no one reads would end it
   before it exits with the command's status. The command's shell ignores it only while it writes the folder it ended in.
3. **What changes.** Every command, an agent's and a workflow's (project commands), with or without the network or registries. The
   forwarder and the scoped mode are .NET and still ignore SIGPIPE themselves. The self-tests' script does not go through this shell
   and is unchanged. Programs that ignore SIGPIPE themselves (.NET, Python) still see a write error.
4. **A status of 141 is an ordinary non-zero status.** `set -o pipefail; tests | head` ends with 141 where it ended with the test
   runner's own write error, often 1. As every status from 124, it is never judged as passed against a baseline
   ([0069](0069-workflow-loops-escape-when-stuck.md), amendment 3), which is right: the runner was stopped before its end. Without
   `pipefail` the pipeline's status is its last stage's, as before.
