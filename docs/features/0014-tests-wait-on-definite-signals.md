# 0014 — Tests wait on definite signals, not delays

**Date:** 2026-12-07
**Status:** In Progress
**Source:** GitHub:[#19](https://github.com/garethrhughes/saffron/issues/19). Approved by Gareth Hughes, 2026-12-07 ("Yes"), to be done after slice 4a.
**Related proposal:** None. A test-only change with at most small production hooks; no architecture, schema, module boundary or security posture changes, so no proposal (create-feature, "Skip this step").

## Summary

Every test that sleeps or polls (`Task.Delay`, `Thread.Sleep`, `SpinWait`, "look again until" helpers, long timeouts used to
absorb races) waits instead on a definite signal: a `TaskCompletionSource`, a held write (`InterceptingStore.HoldWrite`), a held
secret-store answer (`InMemorySecretStore.AfterSet`, `AfterDelete`, `HoldExists`), `ManualTimeProvider.ArmedAtAsync`, a view
delta, or the smallest production hook where nothing else exists.

## Background / Motivation

The owner's rule (2026-12-07): no delay, sleep, longer timeout, retry or poll to make anything pass ("Adding a random delay seems
like a hack that will fail sometimes"). On 2026-12-07 two CI-only flaky tests turned out to be real product races (6265a92: a lost
credential rejection on quit; 360bd11: a stale tool-ceiling timer in the stream loop). The issue counted 59 `Task.Delay(` calls in
31 files; slice 4a added more. A test that polls passes on a fast machine and fails on a slow one, and it hides the order the code
really guarantees.

## Scope

**In scope**
- Every `Task.Delay`, `Thread.Sleep`, `SpinWait`/`SpinUntil` and polling helper under `tests/`, including the test-support
  projects (`Saffron.Engine.Testing`, `Saffron.Engine.Harness`, fixtures and rigs).
- Smallest production hooks where a test cannot otherwise observe the point it waits for.
- Fixing the order in production code for any real race found, with a test that fails without the fix.

**Out of scope**
- Delays that are the thing under test, such as a real timeout value fed to a `ManualTimeProvider`, a fake provider's scripted
  pause driven by a fake clock, or a real-process timing test. Each one kept says why in a comment.
- The harness's interactive commands where a delay is user-facing pacing rather than a test wait (kept with a reason, if any).

## Acceptance Criteria

- **AC-1** Given the test projects, when they are searched for `Task.Delay(`, `Thread.Sleep(`, `SpinWait` and poll-until loops,
  then each remaining one carries a comment saying why it is the thing under test, and none waits for another task to get somewhere.
- **AC-2** Given a rewritten test, when the guard or behaviour it checks is removed, then that test fails for its own reason.
- **AC-3** Given the touched test classes, when they are run 20 times in a row, then none fails.
- **AC-4** Given a real race found in production code, when the fix is removed, then a new test fails; with the fix it passes.
- **AC-5** Given any production hook added, then it carries no task text, tool I/O, file contents or secrets, is not reachable
  by an agent, and infosec has checked it.
- **AC-6** The full gate passes: restore in locked mode, build with warnings as errors, test, `dotnet format --verify-no-changes`,
  and the privacy guard; CI is green on the pushed commit.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | Tests and test-only signals; no new data. |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | No access changes. |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | No retention changes. |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | No network or third party. |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing derived. |

**Result:** No PIA: the change is to how tests wait, plus signal hooks that carry no data. The hooks (`EngineSignals`) are public so that
the test projects can set them; no access modifier or `InternalsVisibleTo` limits them (`CommandRunner`'s constructor that takes
them is internal). `EngineSignalsPlacementTests` (tests/Saffron.Architecture.Tests) keeps compiled references to them out of the
heads and every other `src/` project but `Saffron.Core`: it searches their source, and reads their built assemblies' metadata
for any reference to `EngineSignals`, its members or a `Signals` property (which catches a target-typed `new()` the source search
misses). Reflection by a string is not caught: nothing static can see it (infosec L-1, decided on record).

## Open Questions

None.

## Decisions

- No proposal: a test-only change (accepted on record, ADR 0042).
- A shared wait helper, if one is adopted, gets an ADR in Step 5.

## Notes

- Issue #19 is the list; grep afresh, since slice 4a added tests. The `ChangedLines` one is already fixed (4a1030f).
- Commits go straight to `main` (the owner's standing choice).
- `RealProcessTests` (the CLI adapter's tree kill on a real process) now runs on Linux only: it waits on a pidfd, which macOS
  does not have. When the macOS CI job returns, restore a macOS check of the tree kill (for example a kqueue `EVFILT_PROC`
  wait on the child) so that path is tested again.
- A process a test holds blocked (on a FIFO or an endless sleep) carries a tag unique to the test in its command line, and the
  test's end kills whatever still holds it (`ProcessExit.KillTagged`), so a red run never leaves one running.
- **UI tests act on the UI thread.** The test dispatcher runs a post on whatever thread posts it, so a test that read or wrote a view
  model from its own thread could do so at the same time as a background read's post: the race behind a "Collection was modified"
  seen 4 times in 20 runs. The rule: in a UI test whose view model posts through the harness dispatcher (`Harness.Ui`), every
  statement that reads or changes that view model goes through `Ui.Post`, `Ui.Run` or `Ui.RunAsync`. Proven red first:
  `Typing_while_a_list_read_is_posted_runs_after_the_post_and_never_during_it` lets a held list post go in the middle of an edit;
  typed from the test's thread it failed with that exception, typed through the dispatcher it passes.
- **Exempt from that rule, and why:**
  - A view model made without the dispatcher (`ShellViewModel`, `ProviderCardViewModel`; so `ShellViewModelTests`,
    `ProviderRuntimeRowTests` and the provider-card tests in `WorkspaceAndSettingsTests`): nothing posts to it from another thread;
    it changes only in the test's own calls or in work the test awaits.
  - Making and disposing a view model (`new`, `using`, a helper that builds one) before anything is posted to it, or at the end.
  - Code inside a dispatcher `Hold()`, where no post runs until it is let go, and inside callbacks that the fakes run on their own
    threads.
  - Pure view tests with no view model behind a dispatcher.
  - Subscribing a handler (`+=`) to a view model's event: a field-like event adds its handler atomically, and the handler
    itself runs wherever the event is raised (two such, in `AgentsDestinationTests` and `ChangesPanelTests`).
