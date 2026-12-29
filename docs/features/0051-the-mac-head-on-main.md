# 0051 — The Mac head on main

**Date:** 2026-12-29
**Status:** Draft. Not built.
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
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Nothing is deleted or moved; a leftover development folder stays the user's |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | No network call is added |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is derived |

**Result:** No PIA: Saffron's own files move to the usual folder on a platform where nothing personal is handled yet.

## Open Questions

None for the owner.

## Notes

- **Before building:** the owner's Mac has SDK 11.0.100 and `global.json` pins 11.0.101 with no roll-forward, so 11.0.101 and its
  `maui` workload must be installed first. Xcode there is 27.3; the first build used 27.2, so whether the workload takes 27.3 is
  the first thing to find out.
- **The port:** a test merge on 2026-12-29 conflicted in `CHANGELOG.md` and `src/Saffron.UI/Shell/ShellViewModel.cs` only. A clean
  merge elsewhere doesn't show that it builds.
- **The data folder:** `Environment.SpecialFolder.LocalApplicationData` gives `~/Documents` on Mac Catalyst
  (`src/Saffron.Platform/AppPaths.cs`). `OperatingSystem.IsMacOS()` is not true in a Catalyst app; check for both.
- The comments in `Saffron.App.csproj` and `EngineServices.cs` that say the head was never built are out of date.
