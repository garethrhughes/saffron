# 0031 — A thread can allow reading, and builds and tests, without asking each time

**Date:** 2026-12-17
**Status:** Built (2026-12-17); reviewer PASS WITH COMMENTS and infosec APPROVED WITH COMMENTS after four rounds, fixed; R-083 accepted by the owner, 2026-12-18; merged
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
| `grep`, `egrep`, `fgrep` | the options listed in As built, Round 3 (D-21) | ugrep's options that run a program or read or write a config, `---FILE`, `-Q` (round 4) | no |
| `rg` | the options listed in As built, Round 3 (D-21) | `--pre`, `--pre-glob`, `--search-zip`/`-z` | no |
| `cat`, `head`, `tail`, `wc`, `ls`, `stat`, `pwd`, `true` | the options listed in As built, Round 3 (D-21); `echo` any word | `tail -f`/`-F`/`--follow` (never ends) | yes (not `tail`, `pwd`, `true`) |
| `file` | the options listed in As built, Round 3 (D-21) | `-C`/`--compile` (writes a magic file) | no |
| `find` | paths, tests, `-print`, `-print0`, `-printf`, `-ls`, `-prune`, operators | `-exec`, `-execdir`, `-ok`, `-okdir`, `-delete`, `-fprint`, `-fprint0`, `-fprintf`, `-fls` | no |
| `sed` | `-n`, `-E`, `-r`, `-e`, `-s`, `-z`, `-u`; a script of only `p` commands with line, `$`, range or `/re/` addresses, separated by `;` | `-i` (any form), any command but `p` (`w`, `W`, `e`, `r`, `R`, `s///w`, `s///e`) | no |
| `sort` | the options listed in As built, Round 3 (D-21) | `-o`, `--output`, `--compress-program`, `-T` | no |
| `uniq` | the options listed in As built, Round 3 (D-21), at most one operand (a second is an output file) | a second operand | no |
| `cut`, `tr`, `diff`, `which` | the options listed in As built, Round 3 (D-21); `which` only `-a`, `-s` | `diff -l`/`--paginate`; `which` only names | yes (`cut` only), `tr` takes no files |
| `cd` | one literal folder | `-`, no operand, anything with a glob | no |

Round 3 (D-21) replaced this table's "any option" entries: every row is now a positive list of options with their arity; the
lists as built are under [As built](#as-built), "Round 3".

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
  chip's list, as "Allowed for this thread: Reading · Builds and tests", each with Remove). Round 2 adds to the same question:
  the card's line naming the folder a command starts in ("Starts in tests/fixtures", under the command, Geist Mono 12,
  secondary text; D-16), and the list's "Removal not saved" section with Try again (D-17).

## Decisions

- D-1 Git stays out of Reading: its configuration and attributes can run programs (accepted on record, ADR 0072 point 2).
- D-2 Builds and tests implies Reading, so a build piped into `tail` is one allowance (accepted on record).
- D-3 A glob only in a glob-safe program's operands: a file named like an option is an injection (accepted on record).

Decisions taken while building (accepted on record, ADR 0042; each also in "As built"):

- D-4 `tail` is not glob-safe: a glob can expand to a file named `-f` or `--follow`, which never ends.
- D-5 `file` also refuses `-p`/`--preserve-date` (it sets a file's times) and `-S`/`--no-sandbox` (it turns off its own
  system-call filter), beside `-C`/`--compile`.
- D-6 A long option is refused by any abbreviation of a refused name (GNU getopt accepts unique prefixes: `sort --comp=`,
  `tail --fol`); a refused short option is refused anywhere in a cluster before an option that takes an argument.
- D-7 (superseded by D-10 in round 2) A build or test is not covered when an option names a program for it to run: go's
  `-exec`, `-toolexec`, `-vettool`; cargo's `--config`; npm's `--script-shell`. `dotnet`'s `-p:` properties are not refused
  (R-083). Infosec showed these refusals gave no real guarantee while `-p:PreBuildEvent=…`, `-ldflags=-extld=…` and npm's
  abbreviations stayed open.
- D-8 "Allow for this thread" for an allowance is its own answer (`AllowForThread`); on a card that offers none it is Allow
  once. Giving Builds and tests stores that one allowance, which covers reading; the list shows what was given.
- D-9 A workflow's own `run` step and a skill that asks before its scripts are asked about as before; an allowance neither
  covers them nor is offered on their cards. A withdrawal leaves the thread's set before its write, so it fails towards asking.

Round 2 (the coordinator's decisions on the reviewer's BLOCK and infosec's comments, 2026-12-18; accepted on record):

- D-10 (infosec M-1, M-2; reviewer Major 2) Builds and tests has a positive argument list per toolchain (`BuildArguments`),
  every option matched exactly, so a case change, prefix or abbreviation is not covered:
  - `dotnet build|test|restore`: one relative path (no leading `-`, `/` or `@`), `-c`/`--configuration`, `-f`/`--framework`,
    `-v`/`--verbosity` with a plain name, `--no-restore`, `--nologo`, `-tl` (and `-tl:on|off|auto`); for test also
    `--no-build` and `--filter`. A value goes on to MSBuild as a property, where `;` and `,` start another, so no value
    holds them (nor `%`, `$`, `@`, a space). Everything else, `-p:`, `/p:`, `-property`, `-restoreProperty`, `-logger`,
    `-dl`, `@file`, `-bl`, `-e`, `-s`, `--collect`, `--diag`, `-o` and `--results-directory` included, is not covered.
  - `go build|test|vet`: `-v`, `-race`, `-short`, `-run`, `-count`, `-timeout` (one dash or two, value after `=` or as the
    next word) and package paths; `-ldflags`, `-gccgoflags`, `-compiler`, `-o`, `-exec`, `-toolexec`, `-vettool`, `-args`
    are not.
  - `cargo build|test|check`: `-p`/`--package`, `--lib`, `--bins`, `--tests`, `--release`, `-q`, `--all`, `--workspace`;
    for test one name filter, then after `--` plain words only (no test-harness option, so `--nocapture` and `--logfile`
    are not covered).
  - `npm test` alone, with no further word.
  - `pytest` and `python -m pytest`: `-q`, `-v`, `-x` (alone or clustered), `-k`, `-m`, `--maxfail`, `--tb` and test paths or
    node ids; `-p`, `--basetemp`, `-o`/`--override-ini`, `--junitxml`, `-c`, `--rootdir`, `--confcutdir` and `@file` are not.
- D-11 (reviewer Major 1) grep's `--color`/`--colour` take their argument only after `=`; grep is not glob-safe.
- D-12 (reviewer Minor 1) tail refuses `+` only as an operand (the obsolete `+N[bcl][f]` form): `tail -n +5 f` is covered.
- D-13 (infosec L-1, L-2) diff refuses `-l` and every prefix of `--paginate`, and is not glob-safe; file refuses `-z`, `-Z`,
  `--uncompress` and `--uncompress-noreport`.
- D-14 (infosec L-3) A reading program, and `timeout`, are covered only when the sandbox's search path finds them in
  `/usr/bin` or `/bin`: not in any listed toolchain folder (itself, `shims`, `bin`), even one the sandbox would refuse, nor in
  `/usr/local/bin` (`SystemPrograms`). The shell's builtins (`cd`, `echo`, `pwd`, `true`) need no lookup; a build's program
  is found wherever the toolchains put it, as before.
- D-15 (infosec L-5) A word naming a device other than `/dev/null` is not covered: alone, after `=` or `:`, after a short
  option, or reached with `..`. A folder named `dev` inside the project (`scripts/dev/x`) is not a device.
- D-16 (infosec L-4) A card names the folder the command starts in, relative to the working folder, when an earlier `cd` left
  it elsewhere ("Starts in tests/fixtures", provisional, PLACEHOLDER; added to the designer question).
- D-17 (infosec L-6) A withdrawal's write is tried twice at once; if both fail, the allowance stays withdrawn in memory, the
  composer state lists it under "Removal not saved" in the permission chip's list with "Try again" (provisional), and
  withdrawing it again tries the write again. Giving it again clears the mark.
- D-18 (infosec I-1) Allowances are consulted, and offered, only for Saffron's own run tool, whose calls come with their folders.
- D-19 (reviewer R6) Giving an allowance settles the thread's other waiting commands it now covers: each is decided
  `by: thread_allowance` with the allowance's rule, as if it had come after the allowance. A waiting command it does not cover
  keeps its card.
- D-20 (the coordinator, 2026-12-18, accepted on record) dotnet build and test may name their one path as `--solution <path>`
  or `--project <path>`: relative, no `..` segment, no glob, and the same value rules as the path operand (no leading `-`, `/`
  or `@`, no `;`, `,` or space); dotnet restore may have `--locked-mode`. `dotnet test --solution Saffron.slnx --no-build` and
  `dotnet restore Saffron.slnx --locked-mode` are covered again.
- D-21 (the coordinator, 2026-12-18, accepted on record; reviewer B1) A reading program's options are a positive list, not
  "any option but those refused": each option short and long, with its arity (none; required, the next word or `=value`;
  optional, only after `=`), matched exactly. A GNU abbreviation of a listed long option is not covered, nor `--opt=value` for
  an option that takes nothing. An option not on the list is not covered. The refused lists stay as a second check: every word
  that starts with a dash, before or after `--` and an option's value included, is checked against the program's refused
  options (a refused long option by any prefix) and fails closed. This closes `--` taken as a value (`rg --replace -- --pre=sh`,
  `diff -L -- -l a b`, `tail --pid -- -f`). The lists come from each program's GNU manual and the forms agents use, kept small.
- D-22 (reviewer B3, infosec N-3) A word is tidied before the device check: `//` becomes `/` and `/./` is taken out, as the
  system reads it (`cat //dev/zero`, `cat /./dev/zero`). A word reaching `/proc/<anything>/` then `root`, `cwd`, `fd`,
  `map_files` or `task` is not covered (`/proc/self/root/dev/zero`, `/proc/self/fd/0`). grep and rg with the root as an operand
  (`/`, `//`, `/.`) are not covered; grep's `-d`/`--directories` and `-D`/`--devices` are not listed. A glob in a path from
  the root, after an option's `=` or `:` or a short option, or with a `..` segment is not covered (`wc /d?v/zero`, `ls /e*`).
- D-23 (reviewer B4) dotnet's bare path operand, like `--solution`'s, has no `..` segment.
- D-24 (infosec N-2) Under `timeout`, the shell's builtins (`cd`, `echo`, `pwd`, `true`) are looked up like any program:
  `timeout` runs a program by that name, not the builtin.
- D-25 (infosec N-4(c)) `CommandAllowances.Classify(string)`, which counts every program as found, is internal, for tests only.
- D-26 (reviewer B6) The engine's options carry `Programs` (`SystemPrograms`), passed to `ThreadEngine`; the engine tests'
  fixture gives a fixed set of `/usr/bin` programs, so they do not depend on what the host has installed.
- D-28 (infosec round 3, M-1) ugrep reads `---FILE` (a config file) and `--config…` in any argument, an option's value
  included. A refused long option is refused when its name is a prefix of the word's name (an abbreviation) or the word's
  name extends it (`--configXy`); for grep any word starting `---` is refused; ugrep's `-Q`/`--query` join grep's refused lists.
- D-29 (reviewer round 3) grep and rg refuse an operand that may reach the root: a path from the root with a `..` segment
  (`/usr/..`, `/../`), or a relative path that climbs above the working folder at any point (`../x`, `src/../..`), whose depth
  the classifier cannot know. `src/..` stays covered.
- D-27 (reviewer B2, infosec N-1) grep's `--group-separator` is not listed: its value is required in GNU grep and optional in
  ugrep, so the next word would be read differently.

## As built

**Where it is.** The classifier is `CommandAllowances.Classify` (`src/Saffron.Core/Permissions/CommandAllowances.cs`), with its
reader `ShellWords`, the option rules `ProgramOptions`/`Options` and the sed script check `SedScript`. `PermissionEngine.Evaluate`
takes the thread's allowances and decides after the thread's exact rules, so every fixed rule, the network, a skill's scripts
and a workflow's own run come first. Allowances are the table `thread_allowance` (migration 0012), read at load into
`ThreadEntry.Allowances`, given by `AnswerAsync(..., AllowForThread)` and withdrawn by `IThreadService.WithdrawAllowanceAsync`.
Events: `allowance_given` and `allowance_withdrawn` (`{"allowance":"reading"}`); the user's decision is `scope: thread`,
`rule: allowance:reading`; a command run under one is decided `by: thread_allowance`, `rule: allowance:<name>`; the
`request` names the offered allowance. The row reads "allowed for this thread · done" (`ToolCallDecision.AllowedByThreadAllowance`;
a project command's row is unchanged). The card draws "Allow for this thread" in Always allow's look, beside it for a plain
command and in its place otherwise, with the sentence under the rule line. While the thread holds one, the permission chip
becomes a button whose list (provisional placement) reads "Allowed for this thread", then each allowance with Remove.

**Options checked** against the local GNU manuals and `--help` (GNU grep 3.12, GNU sed 4.9, GNU findutils 4.10, file 5.46,
ripgrep 15.1, GNU diffutils 3.12, uutils coreutils 0.10 for `sort`, `uniq`, `cut`, `tr`, `head`, `tail`, `wc`, `ls`, `stat`,
`cat`). Changes to the table, with the reason:

| Program | Change | Why |
|---|---|---|
| `tail` | not glob-safe | a glob can expand to a file named `-f`, which follows for ever |
| `tail` | the old `+N…` form refused as an operand only (round 2) | `tail +5f` follows; `tail -n +5` does not |
| `file` | also `-p`/`--preserve-date`, `-S`/`--no-sandbox` refused | the first writes a file's times; the second turns off file's own syscall filter |
| `file` | also `-z`, `-Z`, `--uncompress`, `--uncompress-noreport` refused (round 2) | libmagic can start an external decompressor |
| `diff` | `-l` and `--paginate` (any prefix) refused; not glob-safe (round 2) | it starts `pr`; a glob could expand to a file named so |
| `grep` | not glob-safe; `--color`/`--colour` take no next word (round 2) | on a ugrep system a glob can expand to a file named `--filter=…`; their argument is optional and given only with `=` |
| every program | `/dev/…` other than `/dev/null` refused (round 2) | `/dev/zero` and the like tie up memory until the timeout |
| `rg` | also `--hostname-bin` refused | it runs the program it names (ripgrep 14+) |
| `grep` | ugrep's `--filter`, `--pager`, `--view`, `--config`, `--save-config`, `--format-open` refused | on a system whose `grep` is ugrep these run a program or write a file; GNU grep has none |
| every program | a refused long option is refused by any prefix | GNU getopt takes unique abbreviations |
| `sed` | long options refused; only `-n -E -r -s -z -u -e`; addresses `N`, `$`, `/re/` with `I`/`M`, a range's end also `+N`; a trailing `;` allowed | positive list; `-f` (a script file) and `--debug` are not listed |
| `find` | leading `-H`, `-L`, `-P`; `(`, `)` and `!` only quoted (unquoted they are refused by the structure rules), `,` either way; every listed test with its argument count | positive list |
| `which` | only `-a` and `-s` | Debian's `which` has no others |
| `cd` | no option (`-P`, `-L` refused) | "one literal folder" |
| builds | a positive argument list per toolchain (round 2, D-10), in place of round 1's refusals | an option can run a program, load code or write a named file |

**Structure, as read.** A trailing line break or white space is allowed; any other line break, a carriage return, a control,
bidirectional or zero-width character is not. Outside quotes a character above `~` is refused; inside quotes only letters,
digits, punctuation and symbols (no tab). A `~` is refused where the shell expands it (a word's start, after `=` or `:`); in a
word's middle it is literal (`FullyQualifiedName~X`). A `#` at a word's start (a comment) is refused. The four redirects must
each be a word of their own (since feature 0055, 2026-12-30, blanks may stand before the target of `> /dev/null` and `2> /dev/null`, and only when it is
`/dev/null` written out exactly). A `timeout <duration>` may lead any part, not only
the first; `timeout` with an option, or twice, is not covered.

**Round 2, as built.** `BuildArguments` holds D-10's lists; `SystemPrograms` D-14's lookup, which `ThreadEngine` builds from
the user's toolchain folders as listed at each command (`ProgramLookup`) and `PermissionEngine.Evaluate` takes as
`systemProgram` (with none, no reading program is covered). `Evaluate` consults allowances only when it is given the run
tool's folders (D-18). The card's `StartFolder` (D-16) comes from the same folders the folder check reads. `SettleCoveredAsync`
settles waiting commands after a give (D-19); `WithdrawAllowanceAsync` returns false when the withdrawal was not saved and the
composer state's `AllowancesNotSaved` lists it (D-17; log 1252 names the allowance only).

The brief's grep row said "keep a test that `--help` lists none"; it is not kept: what `grep --help` lists depends on the
machine's grep (GNU grep, ugrep, busybox) and version, so the test would pass or fail by machine and not by Saffron's code.
The option table was checked against GNU grep 3.12's `--help` and manual instead (reviewer Minor 3).

Not covered any more, which round 1 covered: `npm test -- …`; `cargo check --all-targets`; grep, egrep and fgrep with a glob anywhere (`grep -n X src/*.cs`);
diff with a glob; `cat scripts/../dev/x`-style climbs to a `dev` folder. Each asks as before.

**Tests.** Round 2 adds: in `CommandAllowancesTests` the D-10 forms (covered and not, one case per refused option the coordinator
named), D-11 to D-15's cases, `A_reading_program_counts_only_where_the_lookup_finds_it`, and refused options in the random-text
oracle's pieces (per program, unless the piece is the argument of the option before it); `SystemProgramsTests` (D-14);
`AllowancePermissionTests` for D-14 and D-18; in `ThreadAllowanceTests`, which now runs every command through the run tool,
`Giving_an_allowance_settles_the_other_waiting_commands_it_covers`, `A_card_names_the_folder_the_command_starts_in_when_it_is_not_the_working_folder`
and the three withdrawal tests; in `ThreadAllowanceCardTests` the start-folder line and "Removal not saved" with Try again.

**Round 3, as built.** `ProgramOptions` is a positive list per program (`Arity`: `None`, `Required`, `Optional`; D-21), with
`Operands` returning the operands so grep and rg can refuse the root (D-22). `CommandAllowances` tidies each word
(`Tidy`), refuses `/proc/…/root|cwd|fd|map_files|task` (`NamesAProcessRoot`) and a glob that reaches outside (`ReachesOutside`),
looks builtins up under `timeout` (D-24), and its text-only `Classify` is internal (D-25). `BuildArguments` refuses a `..`
segment in dotnet's bare path (D-23). `EngineOptions.Programs` reaches `ThreadEngine.Programs` (D-26).

The option lists (short options as one string; `=` marks a value; `[=]` a value only after `=`):

| Program | Short, none | Short, value | Long, none | Long, value | Refused wherever they stand | Glob-safe |
|---|---|---|---|---|---|---|
| `grep`, `egrep`, `fgrep` | `rRnilLcvwxEFGPHhoqsaI` | `efmABC` | `--recursive --dereference-recursive --line-number --ignore-case --no-ignore-case --files-with-matches --files-without-match --count --invert-match --word-regexp --line-regexp --extended-regexp --fixed-strings --basic-regexp --perl-regexp --with-filename --no-filename --only-matching --quiet --silent --no-messages --text` | `--regexp= --file= --max-count= --after-context= --before-context= --context= --include= --exclude= --exclude-dir=`; `--color[=] --colour[=]` | `--filter --filter-magic-label --pager --view --config --save-config --format-open`, and from round 4 `-Q --query` and any word starting `---` (ugrep) | no |
| `rg` | `nNiSslcvwxFHIoquaL` | `efmABCgtTMdj` | `--line-number --no-line-number --ignore-case --case-sensitive --smart-case --files-with-matches --files-without-match --count --count-matches --invert-match --word-regexp --line-regexp --fixed-strings --with-filename --no-filename --only-matching --quiet --hidden --no-ignore --follow --text --files --heading --no-heading --column --vimgrep --json --no-messages` | `--regexp= --file= --max-count= --after-context= --before-context= --context= --glob= --iglob= --type= --type-not= --max-columns= --max-depth= --threads= --color= --sort= --sortr=` | `-z --pre --pre-glob --search-zip --hostname-bin` | no |
| `cat` | `AbeEnstTuv` | | `--show-all --number-nonblank --show-ends --number --squeeze-blank --show-tabs --show-nonprinting` | | | yes |
| `head` | `qv`, and `-N` | `cn` | `--quiet --silent` | `--bytes= --lines=` | | yes |
| `tail` | `qv`, and `-N` | `cn` | `--quiet --silent` | `--bytes= --lines=` | `-f -F --follow`; an operand starting `+` | no |
| `wc` | `clmwL` | | `--bytes --chars --lines --words --max-line-length` | | | yes |
| `ls` | `aAlhdFRrtS1i` | | `--all --almost-all --human-readable --directory --recursive --reverse` | `--color[=]` | | yes |
| `stat` | `Lt` | `c` | `--dereference --terse` | `--format=` | | yes |
| `pwd` | `LP` | | | | | no |
| `true` | | | | | | no |
| `file` | `bLhiNkr` | `m` | `--brief --mime --mime-type --mime-encoding --dereference --no-dereference --keep-going --raw` | `--magic-file=` | `-C -p -S -z -Z --compile --preserve-date --no-sandbox --uncompress --uncompress-noreport` | no |
| `sort` | `bdfgiMhnrsuVcC` | `kt` | `--ignore-leading-blanks --dictionary-order --ignore-case --general-numeric-sort --ignore-nonprinting --month-sort --human-numeric-sort --numeric-sort --reverse --stable --unique --version-sort` | `--key= --field-separator=`; `--check[=]` | `-o -T --output --temporary-directory --compress-program` | no |
| `uniq` | `cdiu` | `fsw` | `--count --repeated --ignore-case --unique` | `--skip-fields= --skip-chars= --check-chars=` | a second operand | no |
| `cut` | `s` | `bcdf` | `--only-delimited --complement` | `--bytes= --characters= --delimiter= --fields= --output-delimiter=` | | yes |
| `tr` | `cCdst` | | `--complement --delete --squeeze-repeats --truncate-set1` | | | no |
| `diff` | `uqsiEbwBaNrcyp` | `UCx` | `--brief --report-identical-files --ignore-case --ignore-tab-expansion --ignore-space-change --ignore-all-space --ignore-blank-lines --text --new-file --recursive --side-by-side --normal --strip-trailing-cr --minimal --show-c-function` | `--exclude= --to-file= --from-file=`; `--unified[=] --context[=] --color[=]` | `-l --paginate` | no |

`echo`, `find`, `sed`, `which` and `cd` keep their own positive rules, unchanged. Not covered any more, which round 2 covered:
any option not listed above, among them `grep -d`/`-D`/`--binary-files`/`--label`/`--group-separator`/`-NUM`, `rg -r`/`-E`/`--type-add`,
`head`/`tail --verbose` (the architecture guard keeps that word to the CLI adapter; `-v` is listed), `tail -s`/`--pid`, `ls -I`/`-T`/`-w`, `file -F`/`-e`/`-f`, `sort -S`/`--random-source`, `diff -L`/`-X`/`-D`, `cut -O`; GNU
abbreviations of listed long options (`grep --line-n`); grep and rg over the root; a glob in a path from the root
(`ls /usr/*`); `dotnet build ../x.csproj`; `timeout 5 echo` where `echo` is not in the system's folders.

**Tests, round 3.** `CommandAllowancesTests`: `A_listed_option_with_its_arity_is_reading` (D-21's covered forms) and
`An_option_or_path_outside_the_lists_is_not_covered` (D-21; B1's eight cases; B2; the second check on a value and after `--`;
B3's cases; B4); `A_reading_program_counts_only_where_the_lookup_finds_it` gains `timeout 5 echo hi` and `timeout 5 true` with
the program not found (N-2); the random-text oracle gains the pieces `--`, `--label`, `--replace`, `--random-source`,
`--separator`, `--pre=sh`, `--compress-program=sh` and four device spellings, refused pieces now count wherever they stand,
and unlisted ones unless they are the value of the option before. `ThreadAllowanceTests`: `Giving_reading_leaves_a_waiting_builds_card`
and `Giving_an_allowance_leaves_a_covered_card_in_another_thread` (B5; the first fails with `Covers` taken out of
`SettleCoveredAsync`), `A_reading_program_the_system_folders_do_not_hold_is_offered_no_allowance` (B6; fails with the
engine not passing `Programs` on).

**Round 4, as built.** `ProgramOptions.RefusesConfigFile` (grep) and the two-way prefix check (D-28); `IsTheRoot` counts a
rooted path with `..` and a relative path that climbs out (D-29). The option tables were checked against GNU's manuals and
uutils coreutils 0.10; the reviewer probed uutils' `head`, `tail`, `cat`, `wc`, `ls`, `stat`, `sort`, `uniq`, `cut` and
`tr` in round 3 and found the arities match and no way past the lists. Another implementation or version is R-083's trigger.
A symbolic link committed in the work tree reaches what the text checks refuse (`ln -s /dev/zero z; cat z`): no text check
can see it. Its effect is limited to a command that runs until its timeout (R-083).
Tests: `grep -n -e ---x.cfg src`, `grep -f ---x.cfg y`, `grep -n -e --configXy src`, `grep -Q x .`, `grep --query x .`,
`grep -r x /../`, `grep -r x /usr/..`, `rg x /usr/..`, `grep -r x ../../../../../..`, `grep -r x src/../..`,
`grep -r x ../sibling` not covered; `grep -r x src/..` covered.

`CommandAllowancesTests` (a case per table row and per refused construct and option; the owner's shapes; a property
test of 20,000 random texts with a fixed seed), `AllowancePermissionTests` (the order of rules, AC-5, AC-8, AC-9),
`ThreadAllowanceMigrationTests`, `ThreadAllowanceTests` (engine: AC-3 to AC-8, restart, the event log, no command text in the
logs), `ThreadAllowanceCardTests` (UI: AC-3, AC-4's row, AC-6's list and Remove). The permission tests before this feature
pass unchanged; `MigrationTests`' list of tables gains `thread_allowance`.

