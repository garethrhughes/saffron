# 0072. A thread can allow reading, and builds and tests, without asking each time

**Status:** Accepted, by the owner (Gareth Hughes), 2026-12-17, as a security exception: answering postmortem 0002's
recommendation 8, "Allow for this thread (Recommended)", then of issue #42, "yes lets implement with create-feature". The
residual risk this leaves (R-083) was accepted by the owner on 2026-12-18, after infosec reviewed the build (feature 0031).
**Amends:** feature 0003 section 4.3 (Always allow stores the exact text of a plain command only; prefix rules deferred
"until a positive allowlist of safe forms is designed"), and feature 0023 AC-11 (Allow for this thread, which covers the
project's named commands only).
**Amended by:** [0092](0092-what-the-approving-agent-answers-and-what-runs-without-it.md), which amends point 1: while the approving agent is on, both kinds run without an allowance (feature 0056).

## Context

In the owner's agent-list thread (postmortem 0002) the owner answered 60 command approvals under "Ask before commands". 55 of
them offered only Allow once and Deny: the commands were not *plain* (feature 0003, 4.3), because they piped into `tail` or
`head`, joined two commands with `;` or `&&`, sent standard error to standard output with `2>&1`, or named files with a glob.
By program they were mostly `grep` (15), `dotnet build` (14), `sed` (9), `cat`, `ls`, `head` and `git status`. Waiting on
these was most of the time the thread spent on the owner.

Every command already runs in Saffron's sandbox (ADR 0038): the thread's working folder is the only writable project
folder, the home folder, Saffron's data and the credential folders are hidden, and there is no network beyond the registry
proxy (ADR 0068). An approval is therefore a judgement of what the agent means to do, not the only wall. A denylist of
program names leaked in every review, so the rule here is a positive allowlist of forms, parsed, failing closed.

## Decision

1. **Two kinds of thread allowance.** A thread can hold *Reading* and *Builds and tests*. Each is off when a thread starts,
   is given only by the user's answer on a command's approval card, covers only that thread (every step and agent of it),
   is kept with the thread, and can be withdrawn by the user at any time. Neither is ever given by a workflow file, an agent,
   a project file or a setting. They apply under "Ask before commands" and any other mode that asks; a mode that never asks
   is unchanged.
2. **Reading** covers a command whose every part is one of a fixed list of reading programs in a reading form (feature 0031
   lists them): searching, listing, printing and counting files (`grep`, `rg` without a preprocessor, `cat`, `head`, `tail`, `wc`, `ls`, `find`
   without any action that runs or writes, `sed -n` with print commands only, `sort` and `uniq` without an output file,
   `cut`, `tr`, `diff`, `stat`, `file`, `which`, `pwd`, `echo`, `true`, and `cd` to a literal folder), joined by `|`, `;`, `&&` or `||`, with `2>&1`,
   `2>/dev/null` and `>/dev/null` (a blank may stand before `/dev/null`: feature 0055) as the only redirects. Git is not in it (its configuration and attributes can run
   programs); `git status` and the like keep asking.
3. **Builds and tests** covers a command whose first part is a build or test of a known toolchain (`dotnet build`,
   `dotnet test`, `dotnet restore`, `cargo build`, `cargo test`, `cargo check`, `go build`, `go test`, `go vet`, `npm test`,
   `pytest`, `python -m pytest`), optionally under `timeout`, whose output may be piped into reading programs. These run the
   project's own code (as R-030 already says of an exact rule for `npm test`); they gain nothing the agent cannot already do
   by editing a file the thread's allowed check command runs.
4. **Anything else asks as today.** Command substitution, backticks, variables and `$` expansion, assignments, here-documents,
   subshells and braces, background `&`, any other redirect, a program not on the lists, a path to a program, a reading
   program in a form the list does not allow, or text Saffron cannot parse: the card offers what it offers now. A glob is
   allowed only as an argument of a program whose every option is read-only (feature 0031 names them), because a file the
   agent made can expand into an option.
5. **The card.** A command that one or both allowances would cover offers "Allow for this thread" beside Allow once and Deny;
   the card says which allowance it gives ("Allows reading commands for the rest of this thread", "Allows builds, tests and
   reading for the rest of this thread"). A command the thread's allowances already cover runs without a card, and its row
   says so ("allowed for this thread"). A command that needs the network (ADR 0068) still asks for that each time.
6. **Seen and withdrawn.** The thread shows which allowances it holds, and the user can withdraw either; a withdrawal takes
   effect for the next command. Giving and withdrawing are events in the thread's log, with the allowance's name only.
7. **The command's text is never logged** (AGENTS.md); the log names the allowance and the rule only.

## Consequences

- Most of a Feature cycle's routine commands run without a card once the user allows them once per thread.
- The classifier is a new security boundary for intent: it must parse, not match text, and its lists grow only by record.
- The residual risks (a reading command reading anything the sandbox shows the agent; a build running the project's code)
  go in the risk register when feature 0031 is built, for the owner to accept.
- A designer question asks where the thread's allowances are shown and withdrawn; the build places them provisionally.
