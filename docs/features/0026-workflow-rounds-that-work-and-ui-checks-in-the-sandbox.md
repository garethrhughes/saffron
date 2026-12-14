# 0026 — Workflow rounds that work, and UI checks in the sandbox

**Date:** 2026-12-15
**Status:** Planned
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
  "To run one of these, run its line exactly as written; it can then be allowed for this thread."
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

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | A check's output, already sent to the provider by a run step's record and the baseline, now reaches the developer step, cut to 200 lines |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The thread's own agents already read this output |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Nothing new is kept |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The headless check runs locally with no network |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It concerns tests and workflow rounds only |

**Result:** No PIA: test output already given to the thread's agents reaches one more step, and nothing leaves the machine.
