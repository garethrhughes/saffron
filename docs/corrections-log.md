# Corrections log

Every time an agent was wrong on this project, and every time the product owner had to
push back on a decision, with the cheapest check that would have caught it
([`RULES.md#evidence-corrections--decisions`](https://github.com/garethrhughes/skills/blob/main/RULES.md#evidence-corrections--decisions)).
**Read the Patterns before making a decision**; the Ledger is the evidence.

## Patterns

Seed patterns, generalised from one project's log and from the skills repository's own
review rounds. They are starting points: file this project's cases under them, drop
what never applies, and add a pattern only when none fits.

1. **Check scope and state before asserting them.** *Example:* an item called "out of
   scope" had a real contact point; an "is this a source checkout?" test answered yes for
   the project repository the skills were vendored into. **Check:** run the command that proves "done / out of
   scope / pre-existing"; test every symptom before ruling out another caller.
2. **Read the diff back.** *Example:* a commit said a section was amended; it was
   byte-identical. **Check:** `git diff` the passage; a refused write is not met.
3. **A test that cannot fail is worse than none.** *Example:* a conditional assertion
   never ran; a later guard made an earlier guard's test unable to fail; a "still the
   default?" test matched one marker string, so facts added under it were deleted. **Check:** break
   every enforcing line and watch it fail; re-run earlier mutations on the final head.
4. **Say what a mitigation does not cover.** *Example:* a check meant to cover two risks
   covered one. **Check:** construct each failure; trace what updates the field a
   retention rule keys on.
5. **Report failures, not the passing count.** *Example:* "235 passed" hid 5 failed.
   **Check:** quote the whole result line.
6. **A fix is a change.** *Example:* a fix replaced where it should have merged; a gate
   asked for evidence that only existed after the review it gated (a hosted CI run, a
   PR description, a PIA a fix PR had no step to write). **Check:** ask what else reads
   what you wrote and when each piece of evidence exists; grep every copy of a changed
   rule.
7. **Generating from a source of truth moves the risk.** *Example:* one conversion bug
   broke every generated item. **Check:** list the new failure modes first.
8. **Parse records before matching inside them.** *Example:* a regex crossed into the
   next entry. **Check:** split first; give every parser a count it must hit.
9. **Clean up what you start.** *Example:* a stray server made tests time out; a test
   harness built a path into a shell string, and `->` in a case name redirected its
   output into the owner's checkout. **Check:** list your own processes and ports; never
   kill by pattern; run subprocesses with argument lists and a scratch working directory.
10. **Cheap confirmation beats reasoning.** *Example:* three confident diagnoses, each
    refuted by a one-minute probe. **Check:** run the probe first.
11. **Never `cd`.** *Example:* a `cd` chain halted an unattended run after the rule was
    acknowledged. **Check:** absolute paths, `git -C`, `npm --prefix`; `git status` after
    a stash.
12. **Act outward only when asked.** *Example:* a push the owner had not asked for.
    **Check:** name the request (an owner-started feature cycle counts for its branch
    and PR); offer the lighter option.
13. **Local CI tests what you point it at.** *Example:* a runner tested the main
    checkout, not the branch; a test raced only on a loaded CI machine. **Check:** pass
    `--ref`, read the commit line; SKIPPED is NOT VERIFIED; assert async work settled.
14. **Gates are fixed before they run.** *Example:* a bar sized on a statistic its
    calibration never measured. **Check:** fixed sets, written split, held-out
    calibration; a first-run failure goes to the owner.
15. **Tools have defaults that change what they check.** *Example:* Vitest collected a
    `*.test.mjs` template under `.claude/`; Semgrep dropped files over 1 MB. **Check:**
    ship such files as `*.template`; compare `paths.scanned` with the diff; lift size
    limits.

16. **Moving a file moves its status too.** *Example:* a migration copied a git-ignored
    (private) `CLAUDE.md` into a new, shared `AGENTS.md` and said "commit"; a symlinked
    directory made it migrate the repository on the other side of the link. **Check:**
    before moving or rewriting, ask git about both ends (`git check-ignore`, tracked or
    not) and resolve paths the way the caller sees them; refuse and report when either
    end differs. Git has more than one "local only" state: ignored, and tracked but
    marked skip-worktree or assume-unchanged (`git ls-files -v`); check each.
17. **`set -e` stops on a helper's last command.** *Example:* a function's loop ended on
    `[ -f "$x" ] && echo "$x"`; when the last item failed the test, the function
    returned 1, the command substitution that called it failed, and the script exited
    with no message. **Check:** write conditions as `if ...; then ...; fi`, end every
    function with `return 0`, add an `ERR` trap that names the line, and test inputs
    whose last item takes the "no" branch.

## Ledger

Append, do not rewrite. File a recurrence under its pattern.

| # | What was claimed or done, and what was true | Pattern | The check that would have caught it |
|---|---|---|---|
| 1 | Slice 0 (developer agent, 2026-11-30): two early shell commands used `cd` although the rule had been read. No harm came of it (one listed NuGet versions, one created the solution file) | 11 | Read the command back for `cd` before sending it; every later command used absolute paths |
| 2 | Slice 0: after capturing the window with the corner fix switched off, the source file was restored but the head was not rebuilt, so the next three captures (2x, a probe, maximised and tiled) silently ran the unfixed binary. The tiled capture showing the old corners exposed it | 13 | After restoring a mutated file, rebuild and confirm the binary is the restored one before the next run |
| 3 | Slice 0: every `dotnet test` run until late in the slice used test executables with Microsoft.Testing.Platform's telemetry extension registered, on a project whose posture is "no telemetry". It arrives transitively with xunit.v3 and is on unless an environment variable opts out | 15 | List the resolved transitive packages (the lockfile) when adding a test framework, and read what each registers; the registration is now removed in `Directory.Build.targets` |
| 4 | Slice 0: every headless run through `dbus-run-session` left one `xdg-desktop-portal-kde` process behind (about 160 MB each), attached to the owner's real display, because the private bus was started with the desktop's `DISPLAY` and `WAYLAND_DISPLAY` in its environment and a service it activates outlives it. 29 had built up from this agent's runs before a hung pipe exposed them | 9 | Count your own processes before and after the first run of any script that starts a session bus; the fidelity scripts now run in their own session, hide the real display from the bus, and stop whatever is left in that session |
| 5 | Slice 2a (review, 2026-12-01): three tests meant to prove a refusal (the binary check just before a turn's start, the preflight's managed-settings check, slice 1's init-field check) used a fake process that never ends, so with the check broken they hung on a clock that never moves instead of failing. A hang reads as "slow", not as red | 3 | Break the check once and require red within seconds; give the fake a way to end (it exits when its input closes, or it is queued a turn that ends), or put a timeout on the test when the fake must ignore its input to prove a kill |
| 6 | Slice 2a (review): a mutation that did not compile under warnings-as-errors left the previous binary in place, and the test run that followed reported on the old build: the "mutant" that seemed to pass was never built. The fix round hit the same trap from the other side: a mutated file restored with `mv` from a copy kept the copy's older time, the incremental build skipped it, and the next run tested the mutant (caught because tests failed that should pass) | 13 | Read the build's result line before reading the tests' (`0 Error(s)`); after restoring a file, `touch` it and rebuild, then run the suite once more on the restored source |
| 7 | Slice 2a (review): two workstreams tested one contract value against different assumptions. The engine sends a program refused at resolve time as State Unusable with Trust Unsafe or UnsupportedPlatform; the view-model tests fed Found with that trust, so the card's "Can't be run" for the real shape was never seen | 1 | Feed view-model tests the engine's own output for each state (read it from the producer, not from the consumer's idea of it), or share one fixture between the two sides |
| 8 | Slice 2a fix round (developer agent, 2026-12-01): one command in the V-15 CLI run started with `cd` into the scratch folder, although the rule had been read. No harm came of it | 11 | Read the command back for `cd` before sending it |
| 9 | Slice 2a second review (2026-12-01): the F4 fix "refused" Glob patterns with braces or extended-glob groups. In 2a the tripwire sees a call only after the CLI ran it, so a refused verdict on a call that succeeded is a breach: the "refusal" could never prevent anything and killed every turn whose Glob used `src/**/*.{ts,tsx}`, the commonest pattern there is. The failure it was meant to prevent (a pattern reaching outside) was never constructed, nor was what the verdict does to an ordinary success | 4 | For a mitigation, write the case it prevents and the ordinary case beside it, and run both through the real path (here the adapter with a recorded success), not only the unit that decides; ask what "refused" means when the check runs after the act |
| 10 | Slice 2a second review: ADR 0020 was written at the start of the first fix range and not touched by the six fixes after it (the placeholder rules, ctime, ancestor folders, the approved pin, managed settings at spawn), so it described contract version 2 and a pin without ctime while the code was at 3; 0021 did not say a breach forgets the session | 6 | Before the last commit of a fix range, grep the ADRs and the feature doc for every name the range changed (`SpawnContract.Version`, the new codes) and read each passage against the code |
| 11 | Slice 2a second review: the real-file pinning tests built their chain under the test's output folder, inside the checkout, so they tested the checkout's ancestors as well. From a checkout under `/tmp` (root's, 1777) every case failed; under the owner's home they passed, which hid it | 13 | Run a test that reads real folders from a second checkout somewhere else (`/tmp`) once; build its files under a folder the test creates, and skip with the reason when the machine's own folders would fail the rule |
| 12 | Slice 2a first fix round (developer agent), reported by the second review: a command started with `cd /` although the rule had been read. No harm came of it | 11 | Read the command back for `cd` before sending it; `git -C` and absolute paths only |
| 13 | Slice 2a second fix round (developer agent, 2026-12-01): a test meant to see `TurnBreachedException` (an `OperationCanceledException`) saw `TaskCanceledException` twice, from two tool defaults: `Task.Run`'s proxy for an async lambda turns any cancellation into a bare cancelled task, and Shouldly's `ThrowAsync` reports any cancelled task as `TaskCanceledException`, whatever the exception was. The product code was right both times; the first diagnosis (the filter never ran) was refuted by a one-line probe | 15 | When a test asserts on the type of a cancellation, await the task directly in a `try`/`catch` (no `Task.Run` around an async lambda, no `ThrowAsync`); probe before changing the code under test |
| 14 | Slice 2a third review (2026-12-01): a mutant's freshness was judged by the test project's own DLL, which is not rewritten when only a project it references changes, so a fresh-looking test DLL said nothing about whether the mutated code had been built into the test bin | 13 | Check the time of the mutated production DLL in the test project's bin (`tests/<X>.Tests/bin/Debug/net11.0/<Production>.dll`) before and after the build, and read the build's `0 Error(s)` |
| 15 | Slice 2a third review: mutants written as a constant-false condition (`if (false && ...)`, `const bool off = false`) do not compile under warnings-as-errors (CS0162 unreachable code, CS8359 an expression always false), so the build fails and the old binary is tested, a variant of row 6 | 6 | Write a mutant's false condition so the compiler cannot fold it (`pattern.Length < 0`, `args.Length < 0`), then confirm the build's result line before reading the tests |
| 16 | Slice 2b review (2026-12-01): section 4.3's "plain command" was a denylist of command names plus a scan for shell syntax that treated single-quoted text as inert. Bash builtins evaluate quoted text (`test -v 'a[$(cmd)]'`, `printf -v`, `declare`, `read`, `let`, `trap`), and programs run commands named in options (`git -c alias.x='!cmd'`, `tar --to-command`, `rsync -e`), so each was "plain" and got a prefix offer that would have allowed any command. A denylist of command names misses builtins that evaluate quoted text | 4 | Test "plain command" claims against bash itself: run each candidate with an embedded `$(touch marker)` in `bash -c` and check for the marker; compare any builtin list with `bash -c 'compgen -b -k'` |
| 17 | Slice 2b review fixes (lead developer, 2026-12-01): twice (review fixes A, D) the production change was written before the new test had been seen red. Red was shown afterwards by restoring the old code (A: 78 failing) and by mutation (D), not in the order TDD asks for | 3 | Build and run the new test before touching the production file; keep that red run's output |
| 18 | Slice 2b, second review round (2026-12-01): the first fix round answered a leaking denylist with longer denylists. The reviewers found the same class of hole three times (builtins that evaluate quoted text; one-word rules that `Matches` stretched over any arguments although `Offer` only offered them for one word; versioned and missed names such as `vim.tiny`, `rvim`, `run-parts`), and options of "safe" subcommands that run commands (`go build -toolexec`, `npm install --script-shell`). A denylist of program names leaked three times in review; when a rule can be stretched, store the exact thing instead | 4 | Ask what a rule matches that the user never saw; if the answer needs a list of dangerous names, store the exact text the user approved |
| 19 | Slice 2b, third review round (2026-12-01): section 6.2 said the card "cannot show something other than what runs", but its escape list named control and bidirectional characters one range at a time and drew format characters (U+00AD, U+2060 to U+2064, tag characters), variation selectors, a combining mark with no letter before it and a lone surrogate as nothing, so two different commands could look the same. Another list of named dangers, as row 18 | 4 | Decide what to show by Unicode category, walking code points, and test the claim with one character from every category that draws nothing (Cf, Mn without a base, variation selectors, surrogates) |
| 20 | Slice 2b, third review round: R-030 said what an exact Always-allow rule does not cover (files the agent can edit) and missed the state the CLI keeps between Bash calls: after a `cd` the same exact text runs in another folder | 4 | Before saying what a rule names, list the state the runtime carries from one call to the next (working folder, environment, shell options) and ask whether the same text means the same act under each |
| 21 | Slice 2b design (architect, 2026-12-01): section 11's setup snippet for the pre-build checks did not work as written: the spike bridge built with `dotnet build` is framework-dependent and cannot start under `env -i` (no `DOTNET_ROOT`), so the CLI reported the server `failed`. The engine developer published it self-contained instead. The design had no shell and did not mark the snippet unverified | 10 | Run a setup snippet once under the exact environment it will be used in (`env -i`, the same PATH) before handing it over, or mark it unverified with the check that would prove it |
| 22 | Slice 2c review (2026-12-01): Saffron's config scan read the repository's configuration at the top level, where a conditional include (`includeIf "gitdir:**/worktrees/**"`, `onbranch:saffron/**`) does not apply, then `worktree add` ran in the new worktree where it does, and the included filter ran. **A config scan only holds where it is evaluated** | 4 | Refuse what cannot be evaluated in one place (any include); read the configuration again where the command runs (`--git-dir`/`--work-tree` of the new worktree) before it runs; a hostile-repo test with a positive control per condition |
| 23 | Slice 2c review: the git guard refused `GIT_DIR=x git …` but not `export GIT_DIR=x; git …` (nor `declare`, `typeset`, `readonly`, `local`, `set -a`). **A guard refusing `VAR=x git` must refuse `export VAR=x; git`**; and its asked list held forms that rewrite refs or config (`config`, `branch -f`, `reset`, `checkout -B`) | 18 | For every refusal, list the other spellings that reach the same state (environment set earlier in the command; the same subcommand with another option) and add each as a table row before calling it covered |
| 24 | Slice 2c review (infosec F1, F3): **Saffron's own git ran in a tree the agent can write.** `status` in a worktree descended into a nested repository an agent planted (its own filter ran), and git followed a `.git` link the agent could rewrite | 4 | Ask of every unsandboxed program Saffron runs: what in its working tree, config or discovery path can the agent or the repository write? Name the git folder and work tree explicitly, ignore submodules, check the link before running git there |
| 25 | Slice 2c review fixes (developer agent, 2026-12-01): the group C commit was made before the test run's result was read; three fake-git tests still passed short refs and failed. Amended before anything else ran. Earlier, in the integrated run, two shell steps used `(cd …)` in a subshell to hash files, although the rule had been read; no harm came of it | 5, 11 | Read the test summary's failed count before `git commit`; read each command back for `cd`, subshells included |
| 26 | Slice 2c review fixes: two guard mutants (an unused method; `if (false)`) did not compile under warnings-as-errors and the run reported the old binary's results as "survived"; caught because the build's error lines were hidden by the filter. Redone with mutants that compile; both red | 15 | Show the build's error count with every mutant's test result; write mutants that compile (`mentions < 0 &&`, `&& x.Length < 0`) |
| 27 | Slice 2c review, round 2 (2026-12-01): round 1's guard refused setting `GIT_*` and `GH_*` variables, but `PATH=.:$PATH; git status`, `HOME=…; git diff` and `XDG_CONFIG_HOME=x git diff` change which program runs or which configuration it reads, and a path (`./git`) names another program. **A guard on the environment must cover every variable that changes which program runs (PATH, HOME, XDG_CONFIG_HOME, shell functions), not just the tool's prefix** | 18 | List what decides which program a word runs and what it reads (PATH, functions, aliases, `hash`, HOME and XDG for its config, `exec`, `source`) and refuse any of them beside the guarded word; a table row for each |
| 28 | Slice 2c review fixes, round 2: the infosec example for the removal fallback (a submodule's `.git` folder at a gitlink path) does not make `git worktree remove --force` fail on git 2.53: the test passed before the fix. Checked by hand; a read-only folder an agent made does make it fail, and the test uses that | 10 | Run the reported reproduction by hand before writing the test from it; a test that passes before the fix proves nothing |
| 29 | Slice 2c review, round 3 (2026-12-01): two rounds closed spellings that set git's environment, and left `-C x`, `--git-dir=x/.git` and `cd x` allowed: an agent writes `x/.git/config` (`diff.external`) and points git at it. **Pointing git at another repository (-C, --git-dir, cd) is another way to put chosen config behind the git word**; and a per-command guard cannot see a `cd` made in an earlier Bash call (R-030) | 4, 18 | Ask what decides which repository a git command reads (cwd, `-C`, `--git-dir`, `GIT_DIR`, discovery) as well as which program runs; pin it outside the command (environment set by Saffron) rather than only refusing spellings |
| 30 | Slice 2c review, round 4 (2026-12-01): round 3 pinned git for project threads only; where there is no repository (Scratchpad, AC-7) git's discovery still found a `.git` the agent wrote in its folder | 4 | A pin must cover every kind, including "none": pin the absence too (a git folder that cannot exist) rather than leave discovery on |
| 31 | Slice 2c review, round 5 (2026-12-01): round 4's no-repository pin was built from `ClaudeCodeOptions.DataDirectory`, and when that option was null (the Windows and Mac head never set it) the pin was silently left out and git's discovery was back on: the fix failed open on a missing input | 4 | For every mitigation built from an optional input, write the case where the input is absent and make it fail closed (refuse the turn), with a test; check every head sets it |
