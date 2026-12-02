# Spike S10 — a Saffron-owned command sandbox

Run on 2026-12-03. Linux 7.0.0-44 x86_64, Ubuntu 26.04.1, bubblewrap 0.11.1,
`kernel.apparmor_restrict_unprivileged_userns = 1` (Ubuntu's default), no root. `claude` 2.1.334, models
`haiku` and `sonnet` (aliases as the CLI resolves them). Credential: the owner's existing Claude Code login,
never read by the spike.

**Question.** Y-1: the Claude Code CLI's sandbox cannot run any command on default Ubuntu (23.10 and
later), because its `apply-seccomp` helper needs a nested user namespace with `CAP_SYS_ADMIN`, which
AppArmor's `unprivileged_userns` and `unpriv_bwrap` profiles deny (kernel log: `apparmor="DENIED"
operation="capable" ... capname="sys_admin"`). Every Ubuntu user would hit this, and the fix needs root. Can
Saffron run commands in its own sandbox instead, one that works there and serves every provider?

## Verdicts

| Part | Verdict | One line |
|---|---|---|
| A: the sandbox on Linux | **pass**, 25 of 25 probes | bwrap applies Saffron's seccomp filter itself (`--seccomp FD`), so no helper and no nested namespace: it runs under the stock AppArmor policy with no root and no denials |
| B: the same policy on macOS (Seatbelt) | **not run** | No Mac available. `macos/probe.sh` is written and has never been run. Known by design: no pid namespace, so a command that calls `setsid()` can outlive the call (part A's P2) |
| C: Claude using a bridge `run` tool instead of Bash | **pass**: no difference seen | Haiku 18/18 against 18/18, Sonnet 12/12 against 12/12, same turns, time and cost; no tries of a missing Bash |
| Finding | **new** | On 2.1.334, `CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1` (which Saffron sets, S3 finding e) forces the CLI's sandbox on and overrides `sandbox.enabled: false` |

## Part A — the sandbox (`sandbox.py`, `probes.py`, `results/probes.md`)

The policy: every namespace bwrap supports (user, pid, net, ipc, uts, cgroup); `/` read-only; `$HOME` an
empty tmpfs except the working folder, bound read-write; private `/tmp` and `/run` per call; environment
cleared to five variables; `--die-with-parent`, `--new-session`. The seccomp filter (classic BPF, 63
instructions, built in `build_filter`) refuses with EPERM: `unshare`, `setns`, `clone` with any `CLONE_NEW*`
flag, mount and the new mount API, `pivot_root`, `ptrace`, the keyring calls, `bpf`, `perf_event_open`,
`userfaultfd`, io_uring and `socket(AF_UNIX)`. `clone3` gets ENOSYS so libc falls back to `clone`, whose
flags the filter can read. A foreign architecture or an x32 call kills the process.

All 25 probes pass (table in `results/probes.md`): commands, git, python3 and node work; every namespace,
nested bwrap, mount, AF_UNIX sockets and the listed calls are refused; no network but loopback works; home
hidden (`~/.ssh`, `~/.claude`, the data folder); `/usr` and `/etc` read-only; `/tmp` private (closes the
shared-`/tmp` part of R-031 and Y-7); `.git` read-only with one more bind (slice 2c O-1); host processes
invisible (S3 finding e closed by construction, no scrub variable needed); a `setsid` escape and a SIGKILL
mid-command both leave nothing behind (closes most of R-029 on Linux); output arrives line by line (S3
finding g failed for the CLI); no `~/.bashrc` read outside the sandbox (Y-7).

**Controls.** The same bwrap with an allow-everything filter: `unshare -U` succeeds, an AF_UNIX socket
opens, io_uring and clone3 reach the kernel. So the filter does the refusing, not AppArmor. Outside a pid
namespace, the `setsid` escape survives (as expected).

## Part C — the model (`run_server.py`, `model_runs.py`, `results/model-runs-*.md`)

`run_server.py` is a stdio MCP server with one tool, `run`, standing in for a Saffron-owned tool on
`saffron-bridge`. Each call runs in part A's sandbox; the working directory carries over between calls, as
with Bash. Its description says what the sandbox allows. Condition `run`: Bash removed from `--tools`, the
tool given as `mcp__saffron__run`. Condition `bash`: the CLI's own Bash, with the whole CLI inside part A's
sandbox (network shared, `~/.claude` bound) because its own sandbox cannot run here. Six tasks: count test
results, fix a bug and re-run the tests, count lines, write a file from two commands, `cd` then `ls` in
separate calls, read the end of 200,000 lines of output. Each is checked by the script, not by eye.

| Model | bash: passed | run: passed | mean shell calls (bash / run) | mean turns | mean seconds | cost |
|---|---|---|---|---|---|---|
| haiku, 3 runs per task | 18/18 | 18/18 | 1.9 / 1.5 | 3.1 / 3.4 | 4.4 / 4.2 | $0.014 / $0.014 |
| sonnet, 2 runs per task | 12/12 | 12/12 | 1.8 / 1.7 | 3.0 / 3.0 | 4.0 / 3.6 | $0.120 / $0.131 |

The `run` condition ran with `CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1`, the environment Saffron uses. The MCP
server is not inside the CLI's sandbox, so its bwrap is not nested and works.

**Limits.** Six small tasks on a toy project. Not tried: long agentic work, a command that waits for
input, timeouts, background commands, very large output beyond 30,000 characters (T6 asked for the tail
only), the hub's approval card in front of `run`. The first `bash` runs were void and are not counted: the
CLI's sandbox was still on (the finding above) and its nested bwrap failed.

## What this means

- Saffron can run commands safely on default Ubuntu with no root and no system change, which Y-1 says the
  CLI cannot. The same tool and policy serve any provider: the CLI (Bash turned off), the SDK loop, Bedrock.
- macOS is owed (part B), and is weaker by design there: no pid or network namespaces. Windows has no
  sandbox, as with the CLI.
- Owning it makes Saffron responsible for security-critical code: the filter, the mount layout, the
  environment. The product version is C# in the engine (the filter is 63 BPF instructions; bwrap is an
  external binary, like git) and needs its own review, an aarch64 filter, and a per-release re-run of
  `probes.py`'s checks as tests.

## Files

| Path | What |
|---|---|
| `sandbox.py` | The launcher and the seccomp filter |
| `probes.py` | Part A; writes `results/probes.md` and `.jsonl` |
| `macos/probe.sh` | Part B, not run |
| `run_server.py` | Part C's MCP server |
| `fixture/` | Part C's project, copied fresh and committed per run |
| `model_runs.py`, `summarise.py` | Part C's driver and table |
| `work/` | Run folders (git-ignored) |
