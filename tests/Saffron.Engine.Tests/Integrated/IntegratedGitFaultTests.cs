using System.Runtime.Versioning;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Core.Changes;
using Saffron.Core.Git;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Saffron.Git;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests.Integrated;

/// <summary>
/// Feature 0005, section 14.1: what stream B assumed of the real git tool where git fails, dies, waits or is not there,
/// and AC-7, with the engine and Saffron's real git together. Saffron's git here is a script in front of the real one,
/// which a flag file can make die at <c>update-index</c> as git does under a file that shrinks (V2d-12), or wait at
/// <c>diff-files</c>. Everything else it is given goes to the real git unchanged.
/// </summary>
[SupportedOSPlatform("linux")]
// Needs the host: the real git, which Saffron refuses where its files are not root's, as in the sandbox's user namespace. The sandboxed check in .saffron/commands.yml leaves it out
// (-trait- Category=Host); CI runs it.
[Trait("Category", "Host")]
public sealed class IntegratedGitFaultTests : IAsyncDisposable
{
    private static readonly byte[] Elf = [0x7F, (byte)'E', (byte)'L', (byte)'F'];

    private readonly string _flags = Directory.CreateTempSubdirectory("saffron-flags-").FullName;
    private RealGitWorld? _made;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private RealGitWorld World => _made ?? throw new InvalidOperationException("No world was made.");

    private EngineFixture Fixture => World.Fixture;

    private string Script => Path.Combine(_flags, "bin", "git");

    public async ValueTask DisposeAsync()
    {
        if (_made is not null)
        {
            await _made.DisposeAsync();
        }

        Directory.Delete(_flags, recursive: true);
    }

    [Fact]
    public async Task A_tree_changing_under_git_is_tried_once_more_by_the_engine_and_only_once()
    {
        // Assumption 1. Stream A's capture and stream B's recorder each retried a changing tree: four attempts and three
        // waits where the design has two and one (X2d-I3). One capture is now one attempt.
        await StartAsync(new ChangesOptions { TreeChangingRetryDelay = TimeSpan.FromMilliseconds(10) });
        ThreadId thread = await World.RunAsync(SnapshotWorld.Worktree);
        await World.RowsAsync(thread, attempts: 2);

        // Git dies once at the turn's end: the retry sweeps what it left and the snapshot is written.
        Flag("die-1");
        Fixture.Provider.Enqueue(World.Editing(folder => File.WriteAllText(Path.Combine(folder, "README.md"), "second turn\n")));
        await World.SendAsync(thread, turn: 2);
        (await World.AttemptsAsync(thread, 3))[2].Outcome.ShouldBe(SnapshotOutcomes.Written);
        Flags().ShouldBeEmpty();
        File.Exists(Path.Combine(World.SnapshotFolder(thread), "index.lock")).ShouldBeFalse();

        // Three deaths are on offer. The capture before the turn finds the folder as the last snapshot has it and updates
        // nothing; the turn's end takes two, the attempt and its one retry, and fails. The third is still there.
        Flag("die-1");
        Flag("die-2");
        Flag("die-3");
        Fixture.Provider.Enqueue(World.Editing(folder => File.WriteAllText(Path.Combine(folder, "README.md"), "third turn\n")));
        await World.SendAsync(thread, turn: 3);
        List<SnapshotPayload> attempts = await World.AttemptsAsync(thread, 4);
        attempts[3].ShouldBe(new SnapshotPayload(SnapshotKinds.AfterTurn, SnapshotOutcomes.Failed, Code: SnapshotCodes.TreeChanging));
        Flags().ShouldBe(["die-3"]);

        // AC-7: the turn ended as it would have, and the thread says its changes could not be recorded.
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        view.Failure.ShouldBeNull();
        (await ThreadSnapshotAsync(thread)).ChangesNotRecorded.ShouldBeTrue();
        ChangesSnapshot listed = await World.ListAsync(thread, ChangesScope.ThisRound);

        // What is listed is the last round that was recorded, with the failure said beside it (section 10.2).
        listed.Recording.ShouldBe(RecordingState.Failed);
        listed.Files.Select(file => file.Path).ShouldBe(["README.md"]);

        // With git well again the next turn records: what the failed attempt missed is in a marker before the turn, noted as a gap.
        File.Delete(Path.Combine(_flags, "die-3"));
        Fixture.Provider.Enqueue(World.Editing(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "fourth turn\n")));
        await World.SendAsync(thread, turn: 4);
        IReadOnlyList<SnapshotRecord> rows = await World.RowsAsync(thread, attempts: 6);
        rows.Select(row => (row.Kind, row.Gap)).ShouldBe(
            [(SnapshotKinds.Baseline, false), (SnapshotKinds.AfterTurn, false), (SnapshotKinds.AfterTurn, false), (SnapshotKinds.BeforeTurn, true), (SnapshotKinds.AfterTurn, false)]);
        (await ThreadSnapshotAsync(thread)).ChangesNotRecorded.ShouldBeFalse();
        (await World.ListAsync(thread, ChangesScope.ThisRound)).Files.Select(file => file.Path).ShouldBe(["src/a.txt"]);
    }

    [Fact]
    public async Task A_store_that_was_lost_and_then_met_a_failing_capture_is_still_known_to_be_new()
    {
        // Assumption 2 (X2d-I4). The capture that made the new store failed after making it. The next capture did not make
        // it, and used to say so: the engine then named a parent the new store does not have, and git refused every
        // snapshot of the thread from then on.
        await StartAsync(new ChangesOptions { TreeChangingRetryDelay = TimeSpan.FromMilliseconds(10) });
        Fixture.Provider.Enqueue(World.Editing(folder => File.WriteAllText(Path.Combine(folder, "README.md"), "first turn\n")));
        ThreadId thread = await World.RunAsync(SnapshotWorld.Worktree);
        IReadOnlyList<SnapshotRecord> rows = await World.RowsAsync(thread, attempts: 2);

        Directory.Delete(World.SnapshotFolder(thread), recursive: true);
        Flag("die-1");
        Flag("die-2");
        Fixture.Provider.Enqueue(World.Editing(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "second turn\n")));
        await World.SendAsync(thread, turn: 2);
        List<SnapshotPayload> attempts = await World.AttemptsAsync(thread, 4);

        // Before the turn: the store is made again, git dies twice, the attempt fails. After it: written, with no parent.
        Flags().ShouldBeEmpty();
        attempts[2].ShouldBe(new SnapshotPayload(SnapshotKinds.BeforeTurn, SnapshotOutcomes.Failed, Code: SnapshotCodes.TreeChanging));
        (attempts[3].Kind, attempts[3].Outcome, attempts[3].N, attempts[3].Gap).ShouldBe((SnapshotKinds.AfterTurn, SnapshotOutcomes.Written, 2, true));
        World.StoreGit(thread, "cat-file", "-p", attempts[3].Commit!).ShouldNotContain("parent ");
        World.TryPlainGit(World.Root, "--git-dir=" + World.Store(thread), "cat-file", "-e", rows[1].CommitId).Exit.ShouldNotBe(0);

        // And the thread goes on recording: the next snapshot's parent is in the new store.
        Fixture.Provider.Enqueue(World.Editing(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "third turn\n")));
        await World.SendAsync(thread, turn: 3);
        attempts = await World.AttemptsAsync(thread, 5);
        attempts[4].Outcome.ShouldBe(SnapshotOutcomes.Written);
        World.StoreGit(thread, "cat-file", "-p", attempts[4].Commit!).ShouldContain("parent " + attempts[3].Commit);
        (await World.ListAsync(thread, ChangesScope.ThisRound)).Files.Select(file => file.Path).ShouldBe(["src/a.txt"]);

        // The rounds whose snapshots went with the old store can no longer be read, and the panel says so (section 6.3).
        (await World.ListAsync(thread, ChangesScope.WholeThread)).Empty.ShouldBe(ChangesEmpty.Unreadable);
    }

    [Fact]
    public async Task Pausing_while_git_reads_the_tree_kills_git_and_ends_the_turn_as_stopped()
    {
        // Assumption 4: a cancelled call is git killed and OperationCanceledException, which the recorder takes as the
        // caller's own stop and not as a failure.
        await StartAsync();
        ThreadId thread = await World.RunAsync(SnapshotWorld.Worktree);
        await World.RowsAsync(thread, attempts: 2);
        Flag("slow");
        await using ThreadView view = Fixture.Observe(thread);

        (await World.Threads.SendAsync(thread, "More", Token)).ShouldBe(SendBlock.None);
        int waiting = await WaitingGitAsync();
        File.Delete(Path.Combine(_flags, "slow"));
        await World.Threads.PauseAsync(thread, Token);
        await view.WaitForStateAsync(ThreadState.Stopped);
        List<SnapshotPayload> attempts = await World.AttemptsAsync(thread, 3);

        // The provider was never given the folder; no event stands for the cancelled attempt; the stopped turn's end is recorded.
        Fixture.Provider.Requests.Count.ShouldBe(1);
        attempts.Select(attempt => (attempt.Kind, attempt.Outcome)).ShouldBe(
            [(SnapshotKinds.Baseline, SnapshotOutcomes.Written), (SnapshotKinds.AfterTurn, SnapshotOutcomes.Written), (SnapshotKinds.AfterTurn, SnapshotOutcomes.Written)]);
        // The git that waited is not left running once the stop is recorded. (That Saffron's git runner reaps a git it
        // killed before the call returns is what makes this check need no wait; this test does not prove that order.)
        Directory.Exists($"/proc/{waiting}").ShouldBeFalse("the waiting git is gone");
    }

    [Fact]
    public async Task A_capture_that_outlasts_its_budget_is_killed_recorded_as_timed_out_and_the_turn_starts()
    {
        // Assumption 11: the engine's budget for the moment (here 300 ms) ends a command long before git's own timeout for
        // it (60 s for a listing), and is recorded as `timed_out` all the same. The budget is the thing under test, on the
        // real clock: on a slow machine it may run out before git reaches diff-files, and that is a timed-out capture too.
        await StartAsync(new ChangesOptions { BeforeTurnBudget = TimeSpan.FromMilliseconds(300) });
        ThreadId thread = await World.RunAsync(SnapshotWorld.Worktree);
        await World.RowsAsync(thread, attempts: 2);
        Flag("slow");
        Fixture.Provider.Enqueue(World.Editing(folder =>
        {
            File.Delete(Path.Combine(_flags, "slow"));
            File.WriteAllText(Path.Combine(folder, "README.md"), "written after the wait\n");
        }));
        long started = Environment.TickCount64;

        await World.SendAsync(thread, turn: 2);
        List<SnapshotPayload> attempts = await World.AttemptsAsync(thread, 4);

        attempts[2].ShouldBe(new SnapshotPayload(SnapshotKinds.BeforeTurn, SnapshotOutcomes.Failed, Code: SnapshotCodes.TimedOut));
        (attempts[3].Kind, attempts[3].Outcome).ShouldBe((SnapshotKinds.AfterTurn, SnapshotOutcomes.Written));
        (Environment.TickCount64 - started).ShouldBeLessThan(20_000);

        // Feature 0014: whether git got as far as diff-files is read, not assumed. The attempt is over and its git was killed,
        // so the file is as it will stay: no id (the budget ran out first) or the id of the git that waited there.
        string pidFile = Path.Combine(_flags, "slow-pid");
        string said = File.Exists(pidFile) ? File.ReadAllText(pidFile).Trim() : string.Empty;
        if (said.Length > 0)
        {
            int waiting = int.Parse(said, System.Globalization.CultureInfo.InvariantCulture);

            // As above: the git that waited is not left running; the reap's order is not what this test proves.
            Directory.Exists($"/proc/{waiting}").ShouldBeFalse("the waiting git is gone");
        }
        (await World.ListAsync(thread, ChangesScope.ThisRound)).Files.Select(file => file.Path).ShouldBe(["README.md"]);
    }

    [Fact]
    public async Task A_git_that_changed_after_it_was_pinned_fails_the_snapshot_and_leaves_the_turn_alone()
    {
        // Assumption 10 and AC-7: `git_changed` from every member, the panel's "cannot run git", and a turn that is what
        // it would have been. Nothing of the file or its content is in a log.
        const string CanaryName = "canary-quokka-name.txt";
        const string CanaryLine = "canary-quokka-line-4417";
        await StartAsync();
        FakeTurn Turn(string text) => World.Acting(folder => File.WriteAllText(Path.Combine(folder, CanaryName), CanaryLine + "\n" + text + "\n"))
            .Emit(new Saffron.Core.Providers.MessageStarted()).Emit(new Saffron.Core.Providers.TextDelta("Done.")).Emit(new Saffron.Core.Providers.MessageCompleted("Done."))
            .Emit(new Saffron.Core.Providers.TurnCompleted());
        Fixture.Provider.Enqueue(Turn("one"));
        ThreadId thread = await World.RunAsync(SnapshotWorld.Worktree);
        IReadOnlyList<SnapshotRecord> rows = await World.RowsAsync(thread, attempts: 2);
        List<string> firstTurn = TurnEvents(thread);

        // The file Saffron pinned is no longer the file it checked.
        WriteScript(comment: "changed after the pin");
        Fixture.Provider.Enqueue(Turn("two"));
        await World.SendAsync(thread, turn: 2);
        List<SnapshotPayload> attempts = await World.AttemptsAsync(thread, 4);

        attempts.Skip(2).ShouldBe(
        [
            new SnapshotPayload(SnapshotKinds.BeforeTurn, SnapshotOutcomes.Failed, Code: SnapshotCodes.GitChanged),
            new SnapshotPayload(SnapshotKinds.AfterTurn, SnapshotOutcomes.Failed, Code: SnapshotCodes.GitChanged),
        ]);
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
            view.Failure.ShouldBeNull();
            view.Items.OfType<AgentMessageItem>().Count().ShouldBe(2);
        }

        // The second turn wrote what the first did, event for event, but for its snapshots.
        TurnEvents(thread).Skip(firstTurn.Count).Select(Kind).ShouldBe(firstTurn.Where(line => Kind(line) != "workspace").Select(Kind));
        (await ThreadSnapshotAsync(thread)).ChangesNotRecorded.ShouldBeTrue();
        (await World.ListAsync(thread, ChangesScope.ThisRound)).Empty.ShouldBe(ChangesEmpty.GitUnavailable);
        (await World.ListAsync(thread, ChangesScope.WholeThread)).Empty.ShouldBe(ChangesEmpty.GitUnavailable);

        // "Check again" finds git; the next turn records, and what was missed is noted.
        (await Fixture.Engine.Providers.CheckGitAsync(findAgain: true, Token)).State.ShouldBe(GitState.Ready);
        Fixture.Provider.Enqueue(Turn("three"));
        await World.SendAsync(thread, turn: 3);
        attempts = await World.AttemptsAsync(thread, 6);
        attempts.Skip(4).Select(attempt => (attempt.Kind, attempt.Outcome, attempt.Gap)).ShouldBe(
            [(SnapshotKinds.BeforeTurn, SnapshotOutcomes.Written, true), (SnapshotKinds.AfterTurn, SnapshotOutcomes.Written, null)]);
        (await ThreadSnapshotAsync(thread)).ChangesNotRecorded.ShouldBeFalse();
        ChangesSnapshot whole = await World.ListAsync(thread, ChangesScope.WholeThread);
        whole.Files.Select(file => file.Path).ShouldBe([CanaryName]);

        // The canary was really recorded and shown, so its absence from the logs means something.
        List<FileDiffDelta> shown = [.. (await World.OpenAsync(thread, ChangesScope.WholeThread, whole.Files[0].Id)).SelectMany(batch => batch.Deltas)];
        shown.OfType<DiffLinesAppended>().SelectMany(appended => appended.Lines).ShouldContain(line => line.Text == CanaryLine);
        await Fixture.CloseAsync();
        string logs = string.Concat(Directory.EnumerateFiles(Fixture.LogDirectory, "*", SearchOption.AllDirectories).Select(File.ReadAllText));
        logs.ShouldContain("\"Kind\":\"before_turn\",\"Code\":\"git_changed\",\"EventId\":{\"Id\":1069");
        logs.ShouldContain("Git private index seeded: {Seed}");


        // Section 12: a line about a thread's changes names the thread by its id, the correlation field, and by nothing else (X2d-I6).
        foreach (string name in new[] { "ChangesListed", "FileDiffRead" })
        {
            string[] lines = [.. logs.Split('\n').Where(line => line.Contains($"\"Name\":\"{name}\"", StringComparison.Ordinal))];
            lines.ShouldNotBeEmpty();
            lines.ShouldAllBe(line => line.Contains($"\"threadId\":\"{thread.Value}\"", StringComparison.Ordinal));
        }

        foreach (string secret in new[] { CanaryName, "canary-quokka", CanaryLine, rows[0].CommitId, rows[0].TreeId, rows[1].CommitId, "refs/saffron", World.Store(thread), World.WorkingDirectoryOf(thread) })
        {
            logs.ShouldNotContain(secret);
        }

        static string Kind(string line) => line.Split('|')[0];
    }

    [Fact]
    public async Task A_repository_that_went_during_a_turn_fails_the_snapshot_with_its_code_and_the_turn_is_unchanged()
    {
        // AC-7, "the repository broken": the objects the store borrows from are gone when the turn ends.
        await StartAsync();
        string objects = Path.Combine(World.Repository, ".git", "objects");
        Fixture.Provider.Enqueue(World.Editing(folder =>
        {
            File.WriteAllText(Path.Combine(folder, "README.md"), "written while the repository was there\n");
            Directory.Move(objects, objects + ".gone");
        }));

        ThreadId thread = await World.RunAsync(SnapshotWorld.Worktree);
        List<SnapshotPayload> attempts = await World.AttemptsAsync(thread, 2);

        attempts[0].Outcome.ShouldBe(SnapshotOutcomes.Written);
        attempts[1].ShouldBe(new SnapshotPayload(SnapshotKinds.AfterTurn, SnapshotOutcomes.Failed, Code: SnapshotCodes.RepositoryUnreachable));
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
            view.Failure.ShouldBeNull();
        }

        (await ThreadSnapshotAsync(thread)).ChangesNotRecorded.ShouldBeTrue();
        ChangesSnapshot listed = await World.ListAsync(thread, ChangesScope.ThisRound);
        (listed.Empty, listed.Recording).ShouldBe((ChangesEmpty.NoRoundYet, RecordingState.Failed));

        // The repository comes back: the turn's end that was missed is in the next marker.
        Directory.Move(objects + ".gone", objects);
        await World.SendAsync(thread, turn: 2);
        IReadOnlyList<SnapshotRecord> rows = await World.RowsAsync(thread, attempts: 4);
        rows.Select(row => (row.Kind, row.Gap)).ShouldBe([(SnapshotKinds.Baseline, false), (SnapshotKinds.BeforeTurn, true), (SnapshotKinds.AfterTurn, false)]);
        (await World.ListAsync(thread, ChangesScope.WholeThread)).Files.Select(file => file.Path).ShouldBe(["README.md"]);
    }

    [Fact]
    public async Task Without_git_a_project_thread_still_runs_and_the_panel_says_git_cannot_be_run()
    {
        // AC-7 and AC-9, "git missing": nothing is found on PATH when the engine starts.
        _made = new RealGitWorld(options => options with { FindExecutable = (_, _) => null });
        World.MakeRepository();
        await World.StartAsync();
        Fixture.Provider.Enqueue(World.Editing(folder => File.WriteAllText(Path.Combine(folder, "README.md"), "written without git\n")));

        ThreadId thread = await World.RunAsync(SnapshotWorld.Checkout);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);

        view.Failure.ShouldBeNull();
        Fixture.Column("SELECT count(*) FROM event WHERE kind = 'snapshot'").ShouldBe(["0"]);
        Directory.Exists(Fixture.Paths.SnapshotRoot).ShouldBeFalse();
        (await World.ListAsync(thread, ChangesScope.ThisRound)).Empty.ShouldBe(ChangesEmpty.GitUnavailable);
    }

    /// <summary>A world whose git is the script, with the repository made, the engine started and the project open.</summary>
    private async Task StartAsync(ChangesOptions? changes = null)
    {
        WriteScript(comment: "as pinned");
        _made = new RealGitWorld(options => options with { FindExecutable = (_, _) => Script, ReadFirstBytes = _ => Elf }, changes);
        World.MakeRepository();
        await World.StartAsync();
    }

    /// <summary>
    /// Saffron's git as a script in front of the real one (as stream A's <c>DyingToolAsync</c>). While a <c>die-*</c> file
    /// is among the flags, an <c>update-index</c> leaves an index lock, as a dying git does, removes one such file and is
    /// ended by SIGKILL (not the SIGBUS git really dies of: the exit code Saffron reads follows the same rule, and the
    /// system keeps no crash record of a kill). While <c>slow</c> is there, a <c>diff-files</c> says where it is and waits.
    /// </summary>
    private void WriteScript(string comment)
    {
        if (!File.Exists(Path.Combine(_flags, ReachedPipe)))
        {
            NamedPipe.Make(Path.Combine(_flags, ReachedPipe));
        }

        string real = ExecutableSearch.Find("git", Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin")!;
        Directory.CreateDirectory(Path.GetDirectoryName(Script)!);
        StandInExecutable.Write(Script, $$"""
            #!/bin/sh
            # {{comment}}
            case " $* " in
              *" update-index "*)
                for flag in '{{_flags}}'/die-*; do
                  if [ -e "$flag" ]; then
                    rm "$flag"
                    : > "$GIT_INDEX_FILE.lock"
                    kill -KILL $$
                  fi
                  break
                done;;
              *" diff-files "*)
                if [ -e '{{_flags}}/slow' ]; then
                  echo $$ > '{{_flags}}/slow-pid'
                  echo $$ > '{{_flags}}/{{ReachedPipe}}'
                  # The git that waits until it is killed: the thing under test, not a wait of the test's.
                  sleep 60
                fi;;
            esac
            exec '{{real}}' "$@"

            """);
    }

    private void Flag(string name) => File.WriteAllText(Path.Combine(_flags, name), string.Empty);

    private List<string> Flags() => [.. Directory.GetFiles(_flags, "die-*").Select(file => Path.GetFileName(file)!).Order(StringComparer.Ordinal)];

    /// <summary>
    /// A named pipe a slow <c>diff-files</c> writes its process id to (feature 0014): the write waits until the test reads
    /// it, so reading it is the definite moment git has reached its wait. A test that never reads leaves git waiting there
    /// until it is killed, as it would be in its <c>sleep</c>.
    /// </summary>
    private const string ReachedPipe = "slow-reached";

    /// <summary>The process id of the git that is waiting at <c>diff-files</c>, once it is.</summary>
    private async Task<int> WaitingGitAsync()
    {
        string said = await NamedPipe.ReadAsync(Path.Combine(_flags, ReachedPipe), Token);
        return int.Parse(said.Trim(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task<ThreadSnapshot> ThreadSnapshotAsync(ThreadId thread)
    {
        ThreadDeltaBatch first = await TurnTests.FirstAsync(World.Threads.ObserveAsync(thread, 50, Token));
        return first.Deltas.OfType<ThreadReset>().ShouldHaveSingleItem().Snapshot;
    }

    /// <summary>What the thread's turns themselves wrote, in order, as <c>kind|payload</c>: every event but the snapshots.</summary>
    private List<string> TurnEvents(ThreadId thread) =>
        Fixture.Column($"SELECT kind || '|' || length(payload_json) FROM event WHERE thread_id = '{thread.Value}' AND kind <> 'snapshot' ORDER BY seq");
}
