# 0031 — A thread can allow reading, and builds and tests, without asking each time

**Date:** 2026-12-17
**Status:** Planned
**Source:** Issue #42; postmortem 0002, recommendation 8; the owner, 2026-12-17: "Allow for this thread (Recommended)", then
"yes lets implement with create-feature".
**Decision:** [ADR 0072](../decisions/0072-allow-reading-and-builds-for-a-thread.md) (a security exception: the owner accepts
the residual risk once infosec has reviewed this build).
**Builds on:** feature 0003 (permissions: the approval card, plain commands, Always allow, section 4.3), feature 0023 AC-11
(Allow for this thread for a project's named command), features 0024 and 0025 (a command's network), ADR 0038 (the sandbox).

## Summary

The approval card for a command that is only reading, or a known build or test whose output is read, offers "Allow for this
thread". Once given, later commands of the same kind in that thread run without a card. The thread shows what it allows, and
the user can withdraw it. Everything else asks as today.

## Background / Motivation

In the owner's agent-list thread 55 of 60 approvals offered only Allow once, because the command piped, chained, redirected
standard error or used a glob, which feature 0003 treats as not plain. The programs were mostly `grep`, `dotnet build`, `sed -n`,
`cat`, `ls` and `head`. Feature 0003 deferred prefix rules "until a positive allowlist of safe forms is designed"; this is that
allowlist, held per thread, never across threads.

## Scope

**In**
- A classifier in Core (`Saffron.Core/Permissions`) that parses a Bash command and returns which allowance covers it:
  *Reading*, *Builds and tests* (which needs Reading too when it pipes into reading programs), or none. It fails closed.
- Two thread allowances, stored with the thread, given from the card, shown on the thread, withdrawable; their events.
- The card's offer and wording; the row's "allowed for this thread" for a command run under an allowance.

**Out**
- Git commands of any kind (they keep asking; GitGuard is unchanged).
- Allowances across threads, per project or in settings; a workflow or agent asking for one.
- The network: a command that wants the network still asks for it each time (feature 0024).
- macOS and Windows (commands are paused there).

## The classifier (ADR 0072, points 2 to 4)

Parse, don't match text. A command is covered only when Saffron's parser reads all of it. Whatever it cannot read is not
covered. Reuse what `GitGuard` and `CommandRules` already parse where it fits; issue #35's gap (`[ ]` and `{ }`) means not
covered here, never covered by accident.

**Structure allowed:** simple commands joined by `|`, `;`, `&&`, `||`; words that are unquoted, single-quoted or
double-quoted with nothing that expands inside; the redirects `2>&1`, `2>/dev/null`, `>/dev/null`, `&>/dev/null` and nothing
else; a leading `timeout <duration>` before a covered command. **Not allowed anywhere:** `$` in any form outside single
quotes, backticks, `$(`, `<(`, `>(`, assignments (`A=b cmd`, `export`), here-documents and here-strings, `( )`, `{ }`, `&` to
the background, `!`, `[[ ]]`, `[ ]`, any other redirect or file descriptor, a program named by a path or containing `/`,
`eval`, `exec`, `source`, `.`, `sudo`, `env`, `xargs`, `command`, `builtin`, `nohup`, and a line break other than at the end.

**Reading programs and forms.** Each entry is a positive rule: the options it accepts, and what counts as an operand. An
option not listed for a program makes the part not covered.
| Program | Allowed | Notably refused | Glob-safe |
|---|---|---|---|
| `grep`, `egrep`, `fgrep` | any option but those refused | none known to write or run; keep a test that `--help` lists none | yes |
| `rg` | any option but those refused | `--pre`, `--pre-glob`, `--search-zip`/`-z` | no |
| `cat`, `head`, `tail`, `wc`, `ls`, `stat`, `pwd`, `true`, `echo` | any option | `tail -f`/`-F`/`--follow` (never ends) | yes |
| `file` | any option but those refused | `-C`/`--compile` (writes a magic file) | no |
| `find` | paths, tests, `-print`, `-print0`, `-printf`, `-ls`, `-prune`, operators | `-exec`, `-execdir`, `-ok`, `-okdir`, `-delete`, `-fprint`, `-fprint0`, `-fprintf`, `-fls` | no |
| `sed` | `-n`, `-E`, `-r`, `-e`, `-s`, `-z`, `-u`; a script of only `p` commands with line, `$`, range or `/re/` addresses, separated by `;` | `-i` (any form), any command but `p` (`w`, `W`, `e`, `r`, `R`, `s///w`, `s///e`) | no |
| `sort` | any option but those refused | `-o`, `--output`, `--compress-program`, `-T` | no |
| `uniq` | options, at most one operand (a second is an output file) | a second operand | no |
| `cut`, `tr`, `diff`, `which` | any option | `diff --to-file` is fine; `which` only names | yes (`cut`, `diff`), `tr` takes no files |
| `cd` | one literal folder | `-`, no operand, anything with a glob | no |

A **glob** (`*`, `?`, `[`) outside quotes is allowed only in an operand of a glob-safe program, and never in its first
operand position for `grep` (the pattern). Developer: confirm each listed program's options against its GNU manual and say
in the PR where the table changed.

**Builds and tests** (first part of the command only, optionally under `timeout`): `dotnet build|test|restore`, `cargo
build|test|check`, `go build|test|vet`, `npm test`, `pytest`, `python -m pytest`, `python3 -m pytest`, with any arguments
that pass the structure rules. Later parts may only be reading programs (for example `dotnet build X 2>&1 | tail -20`).

## Acceptance Criteria

- **AC-1** The classifier returns Reading for each reading form in the table and Builds and tests for each build form, alone,
  piped into reading programs, chained with `;`, `&&`, `||`, with the allowed redirects and `timeout`. A test per row of the
  table, and a test of the commands the owner's thread used, reduced to their shapes (`grep -rn X src | head -20`,
  `dotnet build path 2>&1 | tail -5`, `sed -n '10,40p' file`, `ls dir/*.cs`).
- **AC-2** The classifier returns none for every construct in "Not allowed anywhere", each refused option in the table,
  a glob in a non-glob-safe program, a program not listed, a path to a program, git in any part, a build or test anywhere but
  the first part, and text it cannot parse. A test per item; and a property-style test that random shell text never returns
  an allowance unless every part is listed.
- **AC-3** On a command card, when the command is covered by an allowance the thread does not hold, the card offers "Allow for
  this thread" beside Allow once and Deny, and says which allowance it gives: "Allows reading commands for the rest of this
  thread" or "Allows builds, tests and reading for the rest of this thread". It replaces "Always allow" on that card only
  when the command is not plain; for a plain command both are offered (Always allow keeps its meaning). A project command's
  card (feature 0023 AC-11) is unchanged.
- **AC-4** Pressing it runs the command and stores the allowance with the thread. A later command in that thread that the
  held allowances cover runs with no card; its row reads "allowed for this thread". A command in another thread asks.
  Builds and tests includes Reading.
- **AC-5** A covered command that asks for the network (feature 0024) still asks for the network; the allowance never gives
  it.
- **AC-6** The thread shows its allowances while it holds any, with a way to withdraw each (placement provisional, DQ in the
  designer's note). After a withdrawal the next covered command asks again. Restarting the app keeps a thread's allowances.
- **AC-7** Giving and withdrawing are events in the thread's log naming the allowance only; a command run under one is
  decided by a rule named for the allowance. No command text, path or output in the app's logs (M-B5 covers it live).
- **AC-8** A workflow step's agent, a project file, an agent file or a setting cannot give or hold an allowance; a thread copy
  (ADR 0011) starts with none.
- **AC-9** With no allowance held, every card and decision is as before this feature (the existing permission tests pass
  unchanged).

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | The thread stores which of two allowances it holds and when they were given or withdrawn; no command text is logged |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | Commands run in the same sandbox and see what they saw before; only whether the user is asked changes |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | The allowances are kept and deleted with the thread |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | An allowance never gives the network |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It classifies command text only |

**Result:** No PIA: two per-thread flags on the user's own machine, nothing new sent or logged.

## Open Questions

- Placement of the thread's allowances and the withdraw control: a designer question (provisional: under the permission
  chip's list, as "Allowed for this thread: Reading · Builds and tests", each with Remove).

## Decisions

- D-1 Git stays out of Reading: its configuration and attributes can run programs (accepted on record, ADR 0072 point 2).
- D-2 Builds and tests implies Reading, so a build piped into `tail` is one allowance (accepted on record).
- D-3 A glob only in a glob-safe program's operands: a file named like an option is an injection (accepted on record).
