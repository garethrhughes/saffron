# 0043 — Live checks and the nightly run

**Date:** 2026-12-03
**Status:** Accepted on record (ADR 0042); point 4, the nightly run, parked by [0047](0047-park-the-nightly-run.md)
**Decided by:** Claude (developer agent), under [ADR 0042](0042-what-comes-to-the-owner.md): routine, none of the three
kinds that go to the owner
**Amends:** nothing settled. Adds a Debug-only fixture and a correction to the GTK4 backend

## Context

Slice 2's manual checks (M-A to M-D in features 0002 to 0005) were run by hand on the owner's machine. ADR 0042 asks
for them to be automated where a machine can judge them: a live end-to-end drive of the app, and a nightly run that
reports failures as GitHub issues.

## Decision

1. **A live fixture, Debug only.** `--fidelity-fixture live` (`src/Saffron.App.Linux/Fidelity/LiveFixture.cs`,
   compiled only with `SAFFRON_FIDELITY_HOOKS`) runs the real engine, the real Claude Code adapter, Saffron's sandbox
   and git on a fixture data folder, with the banner "FIXTURE live: not your real data". Three things differ from the
   real composition, all in the fixture:
   - **The CLI's existing login.** A process-launcher decorator takes a turn's token variable out of the CLI's
     environment and sets `CLAUDE_CONFIG_DIR` to the login folder the script names (`SAFFRON_LIVE_CLI`, default
     `~/.claude`), the way `LiveCommandTests` passes it. The secret store is in memory and holds a placeholder, so the
     engine's credential check passes; no real token exists in the app and no keychain is read. Starts without the
     token variable (the probe, the preflight, the isolation canary) pass through unchanged, so the preflight still
     proves a fresh config folder is not logged in.
   - **Model haiku** is the default for new threads (`SAFFRON_LIVE_MODEL`).
   - **Open folder** answers with the throwaway repository (`SAFFRON_LIVE_PICK`).
   The adapter is unchanged. The one seam outside `Fidelity/` is an `#if SAFFRON_FIDELITY_HOOKS` block in
   `Composition/EngineServices.cs` that wraps the launcher and the provider when the fixture registered its overrides;
   a Release build has neither. The fixture reads its three environment variables itself, like the other fixtures.
2. **Where a live run may run.** Only in a throwaway root under `/var/tmp`, never in a repository or a real project
   (feature 0004, Z-1); the script deletes the root and the CLI's session folders for it by name, and checks that the
   throwaway repository and this repository are as they were. The CLI binary is pinned for the run.
3. **What a live check is.** Narrow prompts; checks read outcomes from AT-SPI, the database (read-only) and the disk,
   never the model's wording; one retry for a model reason, reported. Cost is estimated from the `usage` events at
   Claude Haiku 4.5 list prices (the database holds tokens, not cost).
4. **The nightly run** clones `main` to a throwaway folder and runs the local check set and the live checks there. It
   reports through one `nightly` issue on the public repository, holding only step names, check ids and names, the
   commit and the CLI version. A systemd user timer at 02:30, not made up when missed (`Persistent=false`), so it never
   starts while the owner is working after a night with the machine off.
5. **A correction found by the live drive** (`src/Saffron.Platform.Linux/Corrections/AccessibleTextResetCrashes.cs`).
   With an AT-SPI client reading the window, GTK 4.22 crashes (SIGSEGV in `gtk_string_accessible_value_get`) when an
   accessible text property that was set is reset. The backend resets the description and help text whenever
   `SemanticProperties.Description` or `Hint` clears; the top bar's "needs you" pill clears its hint when a request is
   answered, so answering a request with a screen reader running closed the app. Reproduced under gdb (the reset of
   property 19, help text, then `g_return_if_fail_warning`). The correction maps semantics as the backend does, but sets
   a cleared text to the empty string instead of resetting it; `GenericContainersHaveNoAccessibleName` and the button
   handler clear the same way. Unit tests hold the decision; the live drive holds the behaviour (Allow once with the
   pill read over AT-SPI).

6. **CLI 2.1.334 stays out of `TestedVersions`.** M-B6 was run as far as contract 9 and this run allow; V2b-6, V2b-15,
   V2b-16, V2b-18 and M-C5 were not (feature 0003, section 12, "M-B6 on CLI 2.1.334"). The live run uses
   "Use this version anyway" in its own data folder instead.
   *Amended 2026-12-03 (R-055, accepted on record under ADR 0042):* V2b-6, V2b-15, V2b-16 and V2b-18 passed under
   contract 9 on 2.1.334 and 2.1.335 (`spikes/s3-cli/v2b9/`); both are now in `TestedVersions`. M-C5 stays open (issue #4).

## Consequences

- **Positive:** M-A1 to M-A3, M-B1 to M-B5, M-C1, M-C3, M-D1 and M-D3 to M-D5, the log canaries and the card's
  announcement are checked by a machine on every nightly run, against the CLI the owner actually has installed.
- **Negative:** the nightly run spends a few cents of the owner's subscription each night, and a CLI update that is
  not yet in `TestedVersions` is run with "Use this version anyway" in the fixture's own data folder (never the owner's).
- **Not automated:** M-A5 (waits for a CLI update that adds a tool), M-A6 (a no-token start: `check-engine.sh`), M-B6
  and M-C5 (spike-level CLI checks per version; see feature 0003, section 12), M-C2 and M-D2 (My checkout on a scratch
  clone with the owner's own uncommitted work), M-C4's Keep branch, the system notification (the private bus has no
  notification server).
