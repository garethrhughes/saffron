# 0052 — The Mac head on main

**Date:** 2026-12-29
**Status:** Built, 2026-12-29; merged as pull request #112. Numbered 0051 until main took that number (2026-12-30); its first commits say 0051. Works on the owner's Mac; AC-3's resizing confirmed by the owner, 2026-12-29. Reviewed and fixed, 2026-12-29: reviewer PASS WITH COMMENTS on the code, infosec APPROVED. AC-8's issues are filed (#107 to #111). AC-7 passed on Linux, 2026-12-30 (CI run 52616107119: build, tests, sandbox, fidelity in three themes, Semgrep).
**Source:** Manual (Gareth Hughes, 2026-12-29) · GitHub: #8
**Related proposal:** [0005](../proposals/0005-saffron-on-the-mac.md), part 1

## Summary

Main builds and opens on a Mac, showing the shell with its own title bar, and keeps its data where a Mac app should.

## Background / Motivation

The first Mac build is one commit, `b9fb4546` on `mac-catalyst-first-run`, made on 2026-12-03. Main has moved 1,655 commits
since. Every later Mac part needs a head that builds from main. The first run also put its data in `~/Documents` (#8), which has
to be right before anything worth keeping is written there.

## Scope

**In scope**
- `b9fb4546` ported onto main: the scene set-up, the top bar as title bar, the traffic lights, `IWindowChrome.LeadingInset`.
- Whatever else main needs to build and open on a Mac.
- The Mac lockfile, made with the pinned SDK.
- The data folder.

**Out of scope**
- Commands, turns, the keychain, file identity and the folder picker: they go on refusing as now.
- Styling (#12). What is seen is added to the issue.
- Turning on Mac CI (M-5 of the proposal). The Windows lockfile, which can't be made on a Mac.

## Acceptance Criteria

- **AC-1** Given a Mac with the SDK in `global.json` and the `maui` workload, when `Saffron.Desktop.slnf` is restored with
  `--locked-mode` and built, then both succeed with no warnings. `global.json` is not changed for it.
- **AC-2** Given that build, when the app is opened, then the shell is on screen within its window, and the log has no error but
  those of the parts that are out of scope, which are named in this brief.
- **AC-3** Given the open window, when it is resized, loses and regains focus, or enters and leaves full screen, then the traffic
  lights are 12 px from the left and centred in the 44 px bar, and cover nothing.
  (Amended as built: in full screen the lights are in macOS's own strip, where they are left alone, and the bar closes their gap.)
- **AC-4** Given a Mac, when Saffron starts, then its database, logs and every other file of its own are under
  `~/Library/Application Support/<the channel's name>`, and nothing is made in `~/Documents`. A test holds the path for macOS and
  Mac Catalyst; Linux and Windows paths are unchanged.
- **AC-5** Given a folder left in `~/Documents` by the first Mac build, when Saffron starts, then it neither reads, moves nor
  deletes it. The changelog says where it is.
- **AC-6** Given a platform part that isn't built, when it is used, then it still refuses with its own reason, as before.
- **AC-7** Given Linux, when the pull request's commands in `AGENTS.md` run, then all pass and the top bar is where it was.
- **AC-8** Given a Mac, when the test projects that CI's paused Mac job names are run, then each result is written in this brief.
  A failure is fixed here or has an issue; none is skipped without a reason.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | The same files as before, in another folder |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | No turn or command runs on a Mac yet |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Nothing is deleted or moved; the first Mac builds' folder in `~/Documents` (one development log and an empty database) is no longer Saffron's to clear and stays until the user deletes it, as the changelog and the inventory say |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | No network call is added |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** No PIA: Saffron's own files move to the usual folder on a platform where nothing personal is handled yet.

## Open Questions

None. Answered by the owner, 2026-12-30:

- **Apple silicon only, for now.** A Release build also made an Intel app, which the lockfile didn't hold and which would probably crash
  as its window opens. So the head is built for Apple silicon only (`RuntimeIdentifier`).

## Notes

- **Before building:** the owner's Mac has SDK 11.0.100 and `global.json` pins 11.0.101 with no roll-forward, so 11.0.101 and its
  `maui` workload must be installed first. Xcode there is 27.3; the first build used 27.2, so whether the workload takes 27.3 is
  the first thing to find out.
- **The port:** a test merge on 2026-12-29 conflicted in `CHANGELOG.md` and `src/Saffron.UI/Shell/ShellViewModel.cs` only. A clean
  merge elsewhere doesn't show that it builds.
- **The data folder:** `Environment.SpecialFolder.LocalApplicationData` gives `~/Documents` on Mac Catalyst
  (`src/Saffron.Platform/AppPaths.cs`). `OperatingSystem.IsMacOS()` is not true in a Catalyst app; check for both.

## As built (2026-12-29, macOS 27.2.1, arm64, SDK 11.0.101, Xcode 27.3)

- **AC-1:** the workload takes Xcode 27.3 and names its target `maccatalyst27.3`, so the lockfile was made again. Restore is locked
  and the app builds with no warnings.
- **Found on the way:** the Mac SDK left Saffron's own agents, skills and workflows out of the app, with a warning only.
  `SaffronDefaultsInMacBundle` in `Saffron.App.csproj` puts all 15 files beside the assemblies, where the engine looks.
- **AC-2:** the shell opens and the engine says `Ready`. The log names two parts that aren't built: the provider's runtime
  (`refused_unsupported_platform`, #10) and the secret store (`NotSupportedOnThisPlatform`, #9). #12's three styling faults are still there.
- **AC-3:** measured in the window's pixels: 12 px from the left, centre at 22 px, in front, behind another app, and opened behind one
  (that last case was wrong at first; `NSWindowDidUpdateNotification` places them). The owner then found that they jumped while the
  window was resized and that full screen was wrong. Reproduced: each of 80 resize steps drew them at AppKit's own place first, and in
  full screen the 44 px layout was forced on AppKit's own 32 px strip. Now they are put back inside AppKit's layout, before it draws
  (80 of 80 right, but only the red one was measured, and the owner saw the green one still move: it is the last that AppKit moves,
  so nothing put it right before the draw. The window's resize message now does, and all three are right in 40 of 40, and in 19 of
  19 after full screen), are left alone in full screen, and the bar closes the gap they leave. They are right again after full screen.
  After the reviews, full screen is read from the window itself, since macOS says nothing when it gives up going in or out, and only the
  app's own window is touched. Measured again: 40 of 40 before and 40 of 40 after full screen, and an About panel keeps its own lights.
  The red button ends the app, so the window is never opened again in the same run. A window that gave up on full screen was not reproduced.
- **AC-4, AC-5:** data is in `~/Library/Application Support/Saffron Dev`; the folder in `~/Documents` kept its date.
- **AC-8:** as the paused CI job runs them. Architecture also needs the Linux projects and the engine's tests built; all of it builds on a Mac.

| Project | Passed | Failed | Skipped |
|---|---|---|---|
| UI | 5,855 | 0 | 0 |
| Storage.Sqlite | 159 | 0 | 0 |
| Architecture | 141 | 0 | 0 |
| Fidelity.Compare | 124 | 0 | 0 |
| Tokens.Generator | 107 | 0 | 0 |
| Platform | 52 | 0 | 0 |
| Core | 8,054 | 26 | 161 |
| Sandbox | 324 | 37 | 361 |

  The 63 failures, none fixed here, each with an issue:
  - **32, the temporary folder (#107).** On a Mac `/var` leads to `/private/var`, and the tests compare the path as written with the path as
    resolved. 31 pass with `TMPDIR` in a folder with no link; one test names `/var/tmp` itself. Such paths matter to parts 4 to 6.
  - **26, Linux's own calls (#108):** `ResolvConfTests`, `HostFilesTests` and `HostSocketTests`, most for want of `statx`. They test the Linux
    sandbox and should be marked as Linux only (part 3).
  - **2, the tests' own ways (#109):** `LeftoverTidyTests.A_stripped_exclude_file…` runs GNU `stat -c`, which a Mac's `stat` doesn't have.
    `ConnectionsStoreWriteTests.What_a_crash_left…` makes two files whose names differ only in case, which are one file on a Mac's usual disk.
  - **1, a real gap, before part 8 (#110):** `ConnectionImportTests.A_file_opened_elsewhere…`. `SkillFileWriter.OpenedPath` asks Linux where the open
    file really is; elsewhere it resolves the name again, so a file swapped in between is not noticed (R-058). `fcntl(F_GETPATH)` can tell on a Mac.
    No agent can use it today: a Mac has no file opener yet, and no agent can run.
  - **2, a real gap, before part 8 (#111):** the two `ProjectConnectionsTests` on a file that couldn't be watched. On a Mac .NET's watcher gives no
    error for a folder it can't read, so a connections file there would not be read again when it changes. The fix should take such a folder as not accepted, not as unchanged.

  Skipped, by the reason each test gives: in Core, 88 need the stand-in sandbox's bash, 72 the proxy's Linux socket, 1 the Linux watcher; in
  Sandbox, 332 need bwrap, 22 the forwarder and 3 the Linux app's build, 2 libseccomp, 2 Linux itself.
