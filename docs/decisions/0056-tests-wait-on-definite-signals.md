# 0056 — Tests wait on definite signals

**Date:** 2026-12-08
**Status:** Accepted on record (ADR 0042)
**Decided by:** the rule is Gareth Hughes's, 2026-12-07: "Adding a random delay seems like a hack that will fail
sometimes", and "Yes" to issue #19. How it is met (the hooks, the helpers, the placement rule) is Claude's, on record
(ADR 0042), pending review.
**Amends / Supersedes:** none. It adds to the test-tool choices of [0014](0014-tool-choices-and-rule-overrides.md) and
changes no settled decision.
**Privacy:** screening all No ([feature 0014](../features/0014-tests-wait-on-definite-signals.md#privacy-screening)).
**Risks:** none raised. Infosec L-1 (reflection by a string reaches the signals) is closed, accepted on record; infosec
APPROVED.
**Proposal:** none; a test-only change with small production hooks. The work is
[feature 0014](../features/0014-tests-wait-on-definite-signals.md), GitHub issue #19.

## Context

Two CI-only flaky tests on 2026-12-07 were real product races hidden behind `Task.Delay` and polling (corrections log
rows 46, 47). Issue #19 counted 59 `Task.Delay(` calls in 31 test files, and slice 4a added more. A test that sleeps
or polls passes on a fast machine, fails on a slow one, and hides the order the code really guarantees. Some points a
test must wait for (the engine choosing to wait on a turn's end, a snapshot or a folder) cannot be seen from outside.

## Options Considered

### Option A — Keep delays, tune them per machine
- **Summary:** longer timeouts and retries where CI is slow.
- **Pros:** no production change.
- **Cons:** still fails sometimes, which the owner refused; hides races.

### Option B — Definite signals, with the smallest production hooks where nothing else exists
- **Summary:** every wait is on something that happens: a completion source, a held write, a fake clock, a view delta,
  or an engine hook that carries no data.
- **Pros:** a test is red or green for its own reason; a removed guard turns its test red, not slow.
- **Cons:** a public hook type in Core; more test-support code.

## Decision

We will make every test wait on a definite signal, never on time (Option B).

1. **The rule.** No delay, sleep, longer timeout, retry or poll to make a test or the code pass. The only delays kept,
   each with a comment saying why:
   - a delay that is itself the thing under test: `UserConfigurationTests` (1.1 s, so a file's ctime moves),
     `RuntimePinningOnRealFilesTests` (20 ms, one kernel tick), and the hold in `LiveCommandTests`;
   - a wait on cancellation only (`Task.Delay(Timeout.Infinite, token)`), which ends only when the test cancels it;
   - `ScriptedProvider`'s token pacing for the fidelity head;
   - the harness's user-facing pacing (`EngineCommands`).
   A bound such as `Patience.Limit` stays only as a hang guard that turns a never into a failure; it orders nothing.
2. **Production hooks carry no data.**
   - `EngineSignals` (`src/Saffron.Core/Hosting`), seven `Action?` hooks: `GitStepQueued`, `FolderQueued`,
     `OwedSnapshotAwaited`, `BeforeTurnSnapshotAwaited`, `TurnEndAwaited`, `DeletionGateAwaited`, `PreflightShared`.
     Each is called synchronously on the engine's flow, must return at once and not throw. The heads set none.
   - `SignalledAwait` (internal, Core) calls its hook only when the await really suspends, so an engine that drops the
     task instead of awaiting it never signals, and its test goes red rather than passing on luck.
   - `GitOptions.ObservingStreams` and `StreamsObserved` (internal, `Saffron.Git`), around the runner's wait for a
     cancelled child's three streams.
3. **Placement.** A hook goes after the step it signals, or at the await itself, never before the step: a hook placed
   before a step still fires when the step is dropped, so it cannot catch that.
4. **Containment.** `EngineSignals` is public so the test projects can set it, with no `InternalsVisibleTo`.
   `CommandRunner`'s constructor that takes the signals is internal. `EngineSignalsPlacementTests`
   (`tests/Saffron.Architecture.Tests`) searches every `src/` project but Core and reads their built assemblies'
   metadata for any reference to `EngineSignals`, its members or a `Signals` property, which catches a target-typed
   `new()` the source search misses. Reflection by a string is not caught; nothing static can see it. This is infosec
   L-1, accepted on record and closed.
5. **Shared helpers**, so a test does not invent its own wait:
   - `EngineFixture.CommittedAsync`: completes when a condition holds of the database, looked at now and after each
     committed batch, for what the engine writes on its own;
   - `FakeGitTool.CalledAsync`: the fake git has been called with a verb a given number of times;
   - `FakeCommandSandbox.NextProgram`: the next command's program, which the test ends;
   - `NamedPipe`: a FIFO a test process blocks on until the test writes, in place of a sleep;
   - `InterceptingStore.HeldFlushAwaited` and `HeldFlushCommitted`: the engine awaits a held write, and that write has
     committed. "Awaited" alone also fires on `.AsTask()` left unawaited, so a test pairs it with "committed";
   - `FakeProvider.StopHold` and `StopReached`: a cancelled turn's stop is held, and has reached the hold;
   - `TestDispatcher.Run`, `RunAsync`, `Until` and `QueuedAsync`: act as the UI thread, wait for a condition after a
     post, and wait for a post to be queued while the dispatcher is held;
   - `ProcessExit` (a pidfd wait), with `WatchTagged` and `KillTagged`;
   - `SandboxRig.NewTag`, a tag unique to the test for the processes it holds.
6. **UI tests act on view models only through the test dispatcher** (`Ui.Post`, `Ui.Run`, `Ui.RunAsync`), as the
   real UI thread would. The exemptions are as listed in brief 0014's Notes: view models made without the dispatcher,
   making and disposing a view model, code inside a dispatcher `Hold()` or in a fake's callback, pure view tests, and
   subscribing a handler to an event.
7. **Held test processes** (blocked on a FIFO or an endless read) carry a tag unique to the test in their command line,
   and the test's end kills whatever still holds it through a pidfd (`ProcessExit.KillTagged`), never by name pattern.
8. **`[Fact(Timeout)]` is replaced by an in-test hang guard** (`.WaitAsync(bound)` inside the test) wherever the test
   holds a process or relies on its teardown: when xUnit's timeout fires it does not dispose the test class, so that
   teardown never ran. Tests that hold nothing keep their attribute.
9. **Races found and fixed in the bridge (`BridgeHost`).** `hub_lost` is written to standard error only while the
   bridge's input is still open, so a bridge the runtime closed first ends quietly; and `watchdog_failed` is written,
   as a code, when the watchdog's kill throws, without faulting the bridge's exit.
10. **Scripts too.** The libsecret check waits for the keyring's bus name with `gdbus wait` and orders its
    two-process steps with named pipes, not sleeps.

## Rationale

The owner's rule rules out Option A whatever it is tuned to. A signal is either sent or not, so a test built on one
fails for the reason it names, and a mutation that removes a guard shows red at once (corrections log, pattern 3; rows 45, 46).
The hooks hold no task text, tool I/O, file contents or secrets, the heads set none, and the architecture test keeps
them out of every assembly but Core, so they add no path for an agent and no data. Shared helpers keep each wait
written once, with its limits stated beside it (such as "awaited" also firing on `.AsTask()`).

## Consequences

- **Positive:** waits that had hidden real races (row 46) are gone; the bridge's two exits were found and fixed by
  this work; a red run no longer leaves processes behind; a UI race in the tests themselves ("Collection was modified", 4 in 20 runs) is now
  reproduced on demand by `Typing_while_a_list_read_is_posted_runs_after_the_post_and_never_during_it`.
- **Negative / trade-offs:** `EngineSignals` is a public type in Core that the app never uses. A new wait point needs a
  new hook, placed per point 3. `RealProcessTests` waits on a pidfd and runs on Linux only (macOS has none); a macOS
  check of the tree kill returns with the macOS CI job (brief 0014, Notes).
- **Risks:** reflection by a string can reach the hooks (L-1, accepted). The GUI drivers under `scripts/fidelity/`
  still sleep and poll; they are outside 0014 and tracked in issue #20.

## Related Decisions

- [0014](0014-tool-choices-and-rule-overrides.md): the test tools this adds to.
- [0042](0042-what-comes-to-the-owner.md): why this is on record.
- [0008](0008-process-boundaries.md): the bridge whose exits point 9 changes.
