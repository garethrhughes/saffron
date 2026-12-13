using System.Runtime.Versioning;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Engine.Testing;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests.Integrated;

/// <summary>
/// Feature 0016, section 7 (AC-8): a step given <c>thread.diff</c> is sent the whole thread's diff, from its first snapshot to
/// the tree at the step's start, as unified text. The engine, a real SQLite file, the fake provider and Saffron's real git
/// against a real repository in a temporary folder.
/// </summary>
[SupportedOSPlatform("linux")]
[HostOnly(HostNeed.RealGit)]
public sealed class ThreadDiffTests : IAsyncDisposable
{
    private const string Built = """{"summary":"Made it."}""";

    private readonly RealGitWorld _world = new();

    public ThreadDiffTests()
    {
        Fixture.HomeDirectory = Path.Combine(_world.Root, "user");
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
    public async Task A_step_given_the_diff_is_sent_every_change_since_the_first_snapshot_and_a_binary_file_as_changed()
    {
        _world.MakeRepository();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder =>
        {
            File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n");
            File.WriteAllText(Path.Combine(folder, "new.txt"), "fresh\n");
            File.Delete(Path.Combine(folder, "gone.txt"));
            File.WriteAllBytes(Path.Combine(folder, "blob.bin"), [0, 1, 2, 0, 255]);
        }).Emit(new Saffron.Core.Providers.OutputReturned(Built)).Emit(new Saffron.Core.Providers.TurnCompleted()));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        await RunAsync();

        string sent = Fixture.Provider.Requests[1].UserMessage;
        sent.ShouldContain("diff --git a/src/a.txt b/src/a.txt\n--- a/src/a.txt\n+++ b/src/a.txt\n@@ -1,2 +1,2 @@\n one\n-two\n+TWO\n");
        sent.ShouldContain("diff --git a/new.txt b/new.txt\n--- /dev/null\n+++ b/new.txt\n@@ -0,0 +1 @@\n+fresh\n");
        sent.ShouldContain("diff --git a/gone.txt b/gone.txt\n--- a/gone.txt\n+++ /dev/null\n");
        sent.ShouldContain("diff --git a/blob.bin b/blob.bin\nBinary file changed\n");
        sent.ShouldNotContain("(none)");
    }

    [Fact]
    public async Task With_no_change_the_step_is_given_none()
    {
        _world.MakeRepository();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        await RunAsync();

        Fixture.Provider.Requests[1].UserMessage.ShouldContain("(none)");
        Fixture.Provider.Requests[1].UserMessage.ShouldNotContain("diff --git");
    }

    [Fact]
    public async Task Stages_shows_none_for_a_step_that_was_sent_no_diff()
    {
        // Feature 0018, DQ-195 (re-review of stream A, Minor): "(none)" as sent, no size line.
        _world.MakeRepository();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        ThreadId thread = await RunAsync();

        StageDetail detail = (await Fixture.Engine.Stages.ReadStageDetailAsync(thread, await ReviewerKeyAsync(thread), Token))!;
        detail.DiffLine.ShouldBeNull();
        detail.Given!.ShouldContain("### changes\n```\n(none)\n```");
    }

    [Fact]
    public async Task Stages_says_how_many_characters_of_diff_the_step_was_sent()
    {
        // Feature 0018, DQ-195 (review of stream A, item 9): the size is the diff's as sent; the diff itself is not kept.
        _world.MakeRepository();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder => File.WriteAllText(Path.Combine(folder, "new.txt"), "fresh\n"))
            .Emit(new Saffron.Core.Providers.OutputReturned(Built)).Emit(new Saffron.Core.Providers.TurnCompleted()));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        ThreadId thread = await RunAsync();

        const string Opening = "### changes\n```\n";
        string sent = Fixture.Provider.Requests[1].UserMessage;
        int start = sent.IndexOf(Opening, StringComparison.Ordinal) + Opening.Length;
        int size = sent.IndexOf("\n```", start, StringComparison.Ordinal) - start;
        StageDetail detail = (await Fixture.Engine.Stages.ReadStageDetailAsync(thread, await ReviewerKeyAsync(thread), Token))!;
        size.ShouldBeGreaterThan(0);
        detail.DiffLine.ShouldBe(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"The thread's diff when this step began: {size:N0} characters. The diff itself isn't kept."));
    }

    private async Task<string> ReviewerKeyAsync(ThreadId thread)
    {
        await using IAsyncEnumerator<StagesView> views = Fixture.Engine.Stages.ObserveStagesAsync(thread, Token).GetAsyncEnumerator(Token);
        (await views.MoveNextAsync()).ShouldBeTrue();
        return views.Current.Sections.SelectMany(section => section.Rows).Single(row => row.Name == "reviewer").Key;
    }

    private async Task<ThreadId> RunAsync()
    {
        StartThreadResult result = await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it", SnapshotWorld.Worktree, "workflow:flow", Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        return thread;
    }
}
