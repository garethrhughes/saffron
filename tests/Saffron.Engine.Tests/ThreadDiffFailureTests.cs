using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Git;
using Saffron.Core.Providers;
using Saffron.Core.Workflows;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0016, section 7 (AC-8), review of stream C (Blocker 1, Major 5): a step given <c>thread.diff</c> is told when the
/// diff could not be read, and never given "(none)" or an old diff in its place; a long diff is cut with its note and still
/// says how many files are left out, and no more than a set number of files is read. The engine, a real SQLite file, the
/// fake provider and git in memory.
/// </summary>
public sealed class ThreadDiffFailureTests : IAsyncDisposable
{
    private const string Built = """{"summary":"Made it."}""";
    private const string Unreadable = "(The diff could not be read.)";

    private readonly SnapshotWorld _world = new();

    public ThreadDiffFailureTests()
    {
        Fixture.HomeDirectory = Path.Combine(Fixture.Root, "user");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Diffed
            steps:
              - agent: developer
              - agent: reviewer
                with:
                  changes: thread.diff
            """);
    }

    private EngineFixture Fixture => _world.Fixture;

    private string HomeRoot => Path.Combine(Fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    [Fact]
    public async Task With_every_snapshot_after_the_baseline_failed_the_reviewer_is_told_the_diff_could_not_be_read()
    {
        // The developer's own snapshot and the reviewer's both fail: the newest row is still the baseline.
        await _world.StartAsync();
        Fixture.Provider.Enqueue(Developing(folder =>
        {
            SnapshotWorld.Write(folder, "a.txt", "changed\n");
            _world.Git.FailNextCapture(SnapshotCodes.TimedOut, times: 2);
        }));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        string sent = await ReviewerIsSentAsync();

        sent.ShouldContain(Unreadable);
        sent.ShouldNotContain("(none)");
        sent.ShouldNotContain("diff --git");
    }

    [Fact]
    public async Task With_the_baseline_failed_the_first_row_is_a_late_baseline_and_the_reviewer_is_told_the_diff_could_not_be_read()
    {
        // Re-review of stream C, Minor: the baseline fails, so the developer's own snapshot is the thread's first row, a late
        // baseline that misses what the developer changed. The reviewer's start changed nothing, so its newest row is that
        // one: only the check that the first row is the baseline keeps "(none)" from being sent.
        await _world.StartAsync();
        _world.Git.FailNextCapture(SnapshotCodes.TimedOut);
        Fixture.Provider.Enqueue(Developing(folder => SnapshotWorld.Write(folder, "a.txt", "changed\n")));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        (ThreadId thread, string sent) = await ReviewerIsSentWithThreadAsync();

        // The failed baseline and the developer's late baseline are written before the reviewer's start; what the reviewer's
        // own end adds is not part of this.
        await Fixture.CommittedAsync(() => _world.SnapshotEvents(thread).Count >= 2, "2 snapshot events");
        (await Fixture.Store.ReadSnapshotsAsync(thread.Value, Token))[0].Kind.ShouldBe(SnapshotKinds.LateBaseline);
        sent.ShouldContain(Unreadable);
        sent.ShouldNotContain("(none)");
    }

    [Fact]
    public async Task With_no_snapshot_failed_the_reviewer_is_sent_the_diff()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(Developing(folder => SnapshotWorld.Write(folder, "a.txt", "changed\n")));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        string sent = await ReviewerIsSentAsync();

        sent.ShouldContain("diff --git a/a.txt b/a.txt\n--- /dev/null\n+++ b/a.txt\n");
        sent.ShouldNotContain(Unreadable);
    }

    [Fact]
    public async Task When_the_list_of_changes_cannot_be_read_the_reviewer_is_told_so()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(Developing(folder =>
        {
            SnapshotWorld.Write(folder, "a.txt", "changed\n");
            _world.Git.FailNextList(SnapshotCodes.GitFailed);
        }));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        string sent = await ReviewerIsSentAsync();

        sent.ShouldContain(Unreadable);
        sent.ShouldNotContain("(none)");
    }

    [Fact]
    public async Task A_diff_past_64_KiB_is_cut_with_its_note_and_still_says_how_many_more_files_changed()
    {
        await _world.StartAsync();
        string line = new string('x', 79) + "\n";
        Fixture.Provider.Enqueue(Developing(folder =>
        {
            for (int file = 0; file < 40; file++)
            {
                SnapshotWorld.Write(folder, $"f{file:D2}.txt", string.Concat(Enumerable.Repeat(line, 40)));
            }
        }));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        string sent = await ReviewerIsSentAsync();

        sent.ShouldContain(StepMessage.CutNote);
        sent.ShouldMatch(@"\(\d+ more files changed\.\)");
        sent.ShouldContain("diff --git a/f00.txt b/f00.txt");
        sent.ShouldNotContain("diff --git a/f39.txt b/f39.txt");
    }

    [Fact]
    public async Task No_more_than_a_hundred_files_are_read_for_the_diff_and_the_rest_are_counted()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(Developing(folder =>
        {
            for (int file = 0; file < 150; file++)
            {
                SnapshotWorld.Write(folder, $"f{file:D3}.txt", "one\n");
            }
        }));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        string sent = await ReviewerIsSentAsync();

        _world.Git.Calls.Count(call => call == "patch").ShouldBe(100);
        sent.ShouldContain("diff --git a/f099.txt b/f099.txt");
        sent.ShouldNotContain("diff --git a/f100.txt");
        sent.ShouldContain("(50 more files changed.)");
    }

    private FakeTurn Developing(Action<string> act) => _world.Acting(act).Emit(new OutputReturned(Built)).Emit(new TurnCompleted());

    private async Task<string> ReviewerIsSentAsync() => (await ReviewerIsSentWithThreadAsync()).Sent;

    private async Task<(ThreadId Thread, string Sent)> ReviewerIsSentWithThreadAsync()
    {
        StartThreadResult result = await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it", SnapshotWorld.Worktree, "workflow:flow", Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        return (thread, Fixture.Provider.Requests[1].UserMessage);
    }
}
