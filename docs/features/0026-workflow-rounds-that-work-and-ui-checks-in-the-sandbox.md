# 0026 — Workflow rounds that work, and UI checks in the sandbox

**Date:** 2026-12-15
**Status:** Built (2026-12-15): reviewer passed with comments, infosec approved with comments, after four rounds ([As built](#as-built-2026-12-15), [round 3](#as-built-round-3-2026-12-15), [round 4](#as-built-round-4-2026-12-15))
**Source:** Manual. Gareth Hughes, 2026-12-15: "check the ongoing thread in saffron, two reviews failed on a simple change
evaluate it". Claude found the causes, and the owner answered "Yes do that" and asked "is it possible to do the UI checks
in the sandbox?". All decisions are accepted on record ([ADR 0042](../decisions/0042-what-comes-to-the-owner.md)). None
changes a settled decision or the sandbox's boundary.
**Builds on:** feature 0016 (run steps, the preamble), feature 0018 (rounds), feature 0023 (the starting check, project
commands for the thread, Unix sockets), ADR 0056 (tests wait on definite signals).

## What happened

The thread was a Feature cycle on the agent chip's list, which opens as a 55 px strip. It took four rounds:

- **Round 1.** The check failed because the developer's feature doc reworded the standard privacy questions.
- **Round 2.** The reviewer blocked, rightly: the cause had not been found, and the tests could not fail.
- **Round 3.** The check failed on a flaky test, `StartingCheckTests.Carried_on_the_stage_list_and_the_report_say_the_check_failed_before_the_change`,
  which timed out at line 367 waiting for the gate. It passes alone and in the suite on the host.

Three things made it worse:

- **The developer never saw what failed.** It was given `checks.summary` ("Exited 1 after 39 s."), so each round it
  re-ran the whole check itself, as long `&&` chains that could not be allowed for the thread. That meant 9 approvals and
  about 15 minutes of waiting.
- **The developer could not check a layout fix.** The geometry check failed in the sandbox: Xvfb crashed loading the
  NVIDIA GL driver with no GPU devices, and the private bus failed with "Failed to query AppArmor policy: Read-only file
  system". With the bus down, the app took itself for a second instance and quit.
- **The review findings were probably lost.** The developer was given 6,206 characters in round 3 and 3,188 in round 4,
  after the reviewer was skipped.

The Feature cycle in `~/.saffron/workflows/feature.yml` now gives the developer `checks_output: checks.output`. That is
the user's own file, edited by Claude with the owner's yes.

## Acceptance criteria

- **AC-1 The flaky test.** Find why `StartingCheckTests.CarryOnAsync` can miss the gate. It may be another "wait for a
  state the view can skip", as in corrections-log row 94. Fix it to wait on a definite signal (ADR 0056). Look through
  `StartingCheckTests` for any other wait of the same shape. Add a corrections-log row with the cause.
- **AC-2 A skipped step's fields.** Establish, with a test, what a step's fields read as in a later round when an `if`
  passed it over in the round between. The case: reviewer runs in round 2, is skipped in round 3, and the developer in
  round 4 reads `reviewer.findings`.
  - The expected behaviour, decided on record: a field keeps its last value from the round it ran. `x is skipped` is
    true only for the latest round.
  - If the engine drops the value, fix it. Update `format.md` (the saffron-workflows skill) to say so either way.
- **AC-3 What a failed run gives an agent.** A run step's `output`, given to an agent through `with:`, is cut to its last
  200 lines, with a first line "(N earlier lines left out)". The full output stays in the run's own record.
  - Test it.
  - Note it in `format.md` beside `output`.
- **AC-4 Project commands by name.** The preamble's list of the project's commands (feature 0023) gains one sentence:
  "To run one of these, run its line exactly as written; if it is in the last commit, it can then be allowed for this thread." (as built, round 4)
  - The ForThread rule already matches the exact line.
  - Test the sentence, and test that an agent's call with that exact line is allowed by a thread rule.
- **AC-5 The headless check runs in the sandbox.** `scripts/fidelity/run-headless.sh`:
  - starts Xvfb with `-extension GLX`. The check already draws with `GSK_RENDERER=cairo`, so nothing uses GL;
  - starts the private bus with a config of its own, `scripts/fidelity/private-bus.conf`, which includes the standard
    session config and adds `<apparmor mode="disabled"/>`. It is a throwaway bus for one run;
  - makes `/tmp/.X11-unix` with mode 1777 if it is missing.

  Both changes apply outside the sandbox too. Prove the full `check-geometry.sh` still passes on the host. Claude has
  already shown it passing in a bwrap close to Saffron's (Main, WsApproval and WorkflowMenu, dark and light: every box and
  colour). The script copy used for that is in the scratchpad.
- **AC-6 A project command for it.** `.saffron/commands.yml` gains:

  ```
  ui: d=$(mktemp -d) && FRAMES="${FRAMES:-}" scripts/fidelity/check-geometry.sh "$d"
  ```

  or its equivalent, so `check-geometry.sh` gets an empty folder in the sandbox's own `/tmp`. Its comment says it needs a
  Debug build first. The Feature cycle's `check` is unchanged, because the geometry run is too slow for every round.
- **AC-7 Proof in Saffron's real sandbox.** A `[HostOnly]` test runs
  `FRAMES=Main THEMES=dark scripts/fidelity/check-geometry.sh <tmp>` through `LinuxCommandSandbox`, with the repository
  as the working folder, and asserts exit 0. It skips with a reason when Xvfb, xvfb-run, dbus-run-session, xwd or ffmpeg
  is missing, or the Debug app is not built. If the real sandbox needs anything more (fonts, the fontconfig cache, a
  folder), find it and record it. Never widen the sandbox for it without telling Claude first.
- **AC-8 Records.** The CHANGELOG has an entry, the feature brief has an "As built" section, and the corrections log is
  updated.

## As built, 2026-12-15

- **AC-1.** The race was not found. The incident ran inside Saffron's own sandbox, under `check`'s `dotnet test` of
  every assembly, at commit dd3770b with the same test code. The trace shows the wait at line 367 ran its whole 20 s
  (the first wait to run out), after the check's approval was answered: the view never showed the sign-off card.
  Reading the order of events ruled out a lost delta: every post is made under the thread's lock and handed to observers
  in order; the card is posted only once the store holds the question, and a view's snapshot leaves it out until then;
  a view's pump that threw would have replaced the timeout with its own exception on dispose, and did not. The
  credential write before the card (`MarkAcceptedAsync`) writes nothing on a first turn. Stress did not reproduce it:
  the class alone 72 times in 24 parallel copies in the real sandbox, the engine suite 4 times there and 6 times on two
  CPUs there, 3 times on two CPUs on the host, and 16 times in parallel on one CPU, all green. Two things remain
  unproven: the run step waiting on the command's pipes after it exited, and the thread resting in another state
  (Failed, say) with nothing to say so. The fix makes the second impossible to miss and the first visible:
  `ThreadView.WaitWhileAtWorkAsync` fails at once, with the state, when the view has seen the thread at work and then at
  rest as Done, Failed or Stopped, including when it is already so as the wait begins (a rest before the view sees the
  thread at work again, after a Retry, refutes nothing once it has; a test that retries waits for the work first); every card wait in
  `StartingCheckTests` uses it; and a wait on a view that runs out now says what the view showed (state and reason,
  which cards, items and batches). If it happens again, the message names where the thread stood. Corrections log 107.
- **AC-2.** The engine dropped a passed-over step's fields in five places: when the skip was applied, when a restart
  rebuilt the workflow, when a reference was resolved (it hid every skipped step), in the walker, which hid steps passed
  over in the same walk, and in Stages (`StageDetails.Given`), which rebuilt what a step was given by its own copy of the
  rule. So in round 4 the developer was sent `(none)` for `reviewer.findings`, most likely the 3,018 characters lost
  between rounds 3 and 4. Round 2 (decided on record, after the reviewer's Major 2 and infosec's M-1): conditions are
  unchanged and still read a step passed over in its latest execution as null, so an old pass can never end a loop;
  only `with:` is given the last fields, under a first line "(from round N; passed over since)". The round is the one
  the step's output was taken in, rebuilt from `step_started` after a restart. One rule, `GivenValues.ForAgent`, serves
  the composer and Stages, so Stages shows exactly what the agent was sent. Amends ADR 0058 point 2 and ADR 0061
  (Stages shows "(none)"), both noted. `format.md` states the rule; the skill's `review.md` names the bypass of copying
  an old verdict.
- **AC-3.** `RunStepOutput.ForAgent` cuts a run step's `output` to its last 200 lines after "(N earlier lines left out)"
  when an agent step is given it through `with:`; 200 lines or fewer go whole, and an agent step's own field named
  `output` is never cut. The run's record and the report keep it whole; Stages shows the cut, as sent. `format.md` says
  so beside `output`.
- **AC-4.** Round 2 (decided on record, extending ADR 0067 point 6 from run steps to an agent's call of the same line):
  an agent's call whose command is, byte for byte, a line of the thread's copy of `.saffron/commands.yml` gets the run
  step's offer, Allow for this thread, and its rule; compound lines such as `check` included, because the line is the
  project file's, not the agent's. A call with `network` set to anything but `false` (feature 0024), or whose input
  cannot be read, is never such a line. The preamble lists each command whole up to 2,000 characters; a longer one is
  listed as "(too long to list; run it by name through a workflow step)". A command with a line break or a hidden
  character is listed with them replaced, so it cannot be run exactly as listed and is asked about each time.
- **AC-5.** As planned. The real sandbox needed nothing more: no fonts, fontconfig cache or folder beyond `~/.dotnet`
  as a toolchain folder, which a user's settings give. The sandbox was not widened.
- **AC-6.** As planned.
- **AC-5, round 2.** `/tmp/.X11-unix` is made only where `SAFFRON_SANDBOX=1`; on the host it is the system's.
- **AC-7.** `HeadlessCheckProbeTests` fails before AC-5 ("the app did not produce a dump") and passes after it in about
  4 s. Host run of the same frame: 36 of 36 boxes within tolerance, 12 of 12 colours equal.
- **Found on the way.** With no session bus the Linux app takes itself for a second instance and quits
  (`Gtk4SingleInstance`), with nothing said. Corrections log 108; issue #29.

## As built, round 3, 2026-12-15

Decided on record after round 2's reviews, while the owner answers whether AC-4 may extend ADR 0067 point 6 (that ADR is
left as it is until then).

- **The last commit must list the line (infosec R2-1).** An agent's run of a listed line is offered Allow for this thread
  only when the last commit's `.saffron/commands.yml` (at HEAD of the thread's work tree, under the project's folder)
  lists the same name with the same line. The thread's copy is read from the working folder, which an earlier thread's
  agent could have written; the last commit is the user's. Core reads it through `IGitTool.ReadCommittedFileAsync`
  (`git cat-file blob HEAD:<path>`, which runs no filter; at most 64 KiB), never by running git itself. When the line is
  not there, the file was never committed, HEAD cannot be read or the folder is no repository, the call is asked as an
  ordinary command and the card's rule line ends "This line is not in the last commit's commands.yml." A workflow's run
  step meets the same check: without it, it is asked every time with no Allow for this thread, with the same note.
- **Only from the working folder (infosec R2-2, reviewer Minor 3).** A call counts as a listed line only through the run
  tool and only when it starts in the working folder; after an agent's `cd` it is an ordinary command.
- **Strict input (reviewer Minors 1 and 2).** The input must be one JSON object with no key given twice at any depth,
  and `network`, if given, must be `false`. Tests pin each case: another case, `network` as `true`, `"yes"`, `null`, `1`
  or an object, unreadable input, an array, a string, `null`, and duplicate keys in either order or nested. Each guard
  was broken once and its tests went red; the case test now asserts the card is an ordinary command's, because the HEAD
  check alone also refused it (corrections log 110).
- **The mark names the loop.** "(from round N of <loop>; passed over since)", the loop named by the id of its first
  step, or "the loop" when that step has none; a step in a loop inside a loop is of the inner one.
- **The preamble.** A command that can only be shown altered (a control character made a space, a hidden character
  drawn) is followed by "(shown altered; run it by name through a workflow step)", and the sentence that a listed line
  can be allowed for the thread appears only when at least one line is listed whole. Over 8,000 characters, the list
  names each command only: "name: (run it by name through a workflow step)".
- **The card (infosec R2-3).** Allow for this thread on an agent's listed line covers the workflow's run of the same
  line in the thread too, as the rule is the project command's; the card says so. PLACEHOLDER (DQ-230): "The project's
  own command, by its exact line. Allowed for this thread, it runs again here while it reads the same, from an agent or
  this thread's workflow."
- **Tests moved.** Round 2's three listed-line tests used the generic permission path; they now run through the run tool
  in `ListedLineTests`, since only the run tool counts. Tests that leaned on Allow for this thread in a folder with no
  commit now answer each card (`ToolchainSettingsTests`) or give the fake repository the committed file (`RunStepTests`,
  `StartingCheckTests`' AC-11 tests); their own claims are unchanged.

## As built, round 4, 2026-12-15

After the reviews of e60b33f (the merge of feature 0024): the reviewer passed with comments, infosec approved with comments.

- **Paths git never sees.** `ReadCommittedFileAsync` refuses a path with a `.`, `..` or empty part, a leading `:`, a
  backslash or NUL without starting git (git would resolve `./` against its folder). Tests read the runner's log for each;
  accepting any path turns all eight red.
- **A name with a hidden character.** The card and the stored rule name a project command by its cleaned name, so a raw
  name with a hidden character would never match its rule. Such a name is never offered Allow for this thread
  (`ThreadEngine.OffersThreadRule`); the commands file's names cannot hold one today, and the guard keeps it so.
- **One sentence per case.** The read now says whether the last commit was read (`CommittedFile.HeadRead`; on a failed
  read, `git rev-parse --verify HEAD^{commit}` asks). A line the read commit does not list ends the card with "This line
  is not in the last commit's commands.yml."; no repository, no commit or an unreadable one, with "This project has no
  commit to check this line against."
- **The preamble** says "…exactly as written; if it is in the last commit, it can then be allowed for this thread."
- **Risk R-079** (infosec F3-1): a cloned repository's committed command can be allowed for a thread with one approval;
  accepted on record, pending issue #28 (trust on first use). The reviewer's outer-round suggestion and infosec's F3-2
  (the Commit panel calling out `commands.yml` changes) are in issue #28, not built here.
- `GitCommands.CurrentBranch`'s summary is back above it.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | A check's output, already sent to the provider by a run step's record and the baseline, now reaches the developer step, cut to 200 lines |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The thread's own agents already read this output |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Nothing new is kept |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The headless check runs locally with no network |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It concerns tests and workflow rounds only |

**Result:** No PIA: test output already given to the thread's agents reaches one more step, and nothing leaves the machine.
