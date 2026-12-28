using Saffron.Contracts.Commits;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Commits;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0035 (slice 5b) as a thread carries it: a thread held at a <c>publish</c> step opens on its Commit panel, as Done does,
/// and says why it waits in its header and the side panel (AC-1, DQ-243); the Stages Publish row; and a push's transcript row
/// (AC-11, DQ-245).
/// </summary>
public sealed class PublishInThreadTests
{
    private static ThreadViewModel Shown(Harness harness)
    {
        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        return thread;
    }

    private static ThreadHeader HeldAtPublish(ThreadHeader header) =>
        header with { State = ThreadState.NeedsYou, Reason = ThreadStateReason.HeldPublish, PublishStep = "publish" };

    [Fact]
    public async Task A_thread_seen_working_that_reaches_a_publish_stop_opens_on_its_commit()
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        ThreadHeader done = world.Threads.HeaderOf(Fixtures.MainThread)!;
        world.Threads.AddThread(done with { State = ThreadState.Working }, [], new ComposerState(SendBlock.None, []));
        CommitState state = await world.Commits.ReadStateAsync(Fixtures.MainThread, CancellationToken.None);
        world.Commits.Set(state with { PublishStep = "publish" });
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.State == ThreadState.Working);

        world.Threads.Publish(Fixtures.MainThread, new HeaderChanged(HeldAtPublish(done)));
        await harness.Ui.Until(() => thread.ShowsCommit);

        harness.Ui.Run(() => (thread.IsChangesOpen, thread.Commit.IsPublishStop)).ShouldBe((true, true));
    }

    [Fact]
    public async Task A_publish_stop_with_nothing_to_commit_still_opens_on_its_commit()
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        ThreadHeader done = world.Threads.HeaderOf(Fixtures.MainThread)!;
        world.Threads.AddThread(done with { State = ThreadState.Working }, [], new ComposerState(SendBlock.None, []));
        CommitState state = await world.Commits.ReadStateAsync(Fixtures.MainThread, CancellationToken.None);
        world.Commits.Set(state with { Files = [], PublishStep = "publish" });
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.State == ThreadState.Working);

        world.Threads.Publish(Fixtures.MainThread, new HeaderChanged(HeldAtPublish(done)));
        await harness.Ui.Until(() => thread.ShowsCommit);

        harness.Ui.Run(() => thread.Commit.HasChanges).ShouldBeFalse();
    }

    [Fact]
    public async Task The_header_says_the_thread_is_waiting_for_you_to_publish()
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        ThreadHeader done = world.Threads.HeaderOf(Fixtures.MainThread)!;
        world.Threads.AddThread(HeldAtPublish(done), [], new ComposerState(SendBlock.None, []));
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.State == ThreadState.NeedsYou);

        harness.Ui.Run(() => thread.ActivityText).ShouldBe("Waiting for you to publish");
    }

    [Fact]
    public async Task A_thread_held_at_publish_shows_no_working_dot()
    {
        // Review of stream C, minor 7: in a compact header only the dot shows, and it means working.
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        ThreadHeader done = world.Threads.HeaderOf(Fixtures.MainThread)!;
        world.Threads.AddThread(HeldAtPublish(done), [], new ComposerState(SendBlock.None, []));
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.State == ThreadState.NeedsYou);

        harness.Ui.Run(() => (thread.HasActivity, thread.ShowsActivityDot)).ShouldBe((true, false));
        string xaml = File.ReadAllText(Saffron.Testing.RepositoryRoot.Combine("src", "Saffron.UI", "Threads", "ThreadView.xaml"));
        int region = xaml.IndexOf("span:thread-activity", StringComparison.Ordinal);
        xaml[region..xaml.IndexOf("</Border>", region, StringComparison.Ordinal)].ShouldContain("IsVisible=\"{Binding ShowsActivityDot}\"");
    }

    [Fact]
    public void The_side_panel_row_of_a_thread_held_at_publish_says_why_it_needs_you()
    {
        ThreadRow held = new(new ThreadId("held"), "Thread held", ThreadState.NeedsYou, ThreadStateReason.HeldPublish);
        using Harness harness = new(new FakeWorld());
        using WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        harness.Ui.Post(() => workspace.Apply(new WorkspaceDeltaBatch([new WorkspaceReset(new WorkspaceSnapshot([held], [], new ThreadSelected(held.Id), [], null))])));

        SidePanelEntry row = harness.Ui.Run(() => workspace.Entries.Single(entry => entry.Thread == held.Id));

        (row.ReasonText, row.MarkName).ShouldBe(("Waiting for you to publish", "Needs you: Waiting for you to publish"));
    }

    /// <summary>DQ-433: the square for a thread the user stopped; one that Saffron stopped, or that is paused, has no mark as before.</summary>
    [Theory]
    [InlineData(true, ThreadStateReason.None, StatusMarkKind.StoppedByUser, "Stopped by you")]
    [InlineData(false, ThreadStateReason.None, StatusMarkKind.None, "")]
    [InlineData(false, ThreadStateReason.Paused, StatusMarkKind.None, "")]
    public void The_side_panel_row_of_a_thread_the_user_stopped_has_the_square(bool byUser, ThreadStateReason reason, StatusMarkKind mark, string name)
    {
        ThreadRow stopped = new(new ThreadId("stopped"), "Thread stopped", ThreadState.Stopped, reason) { StoppedByUser = byUser };
        using Harness harness = new(new FakeWorld());
        using WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        harness.Ui.Post(() => workspace.Apply(new WorkspaceDeltaBatch([new WorkspaceReset(new WorkspaceSnapshot([stopped], [], new ThreadSelected(stopped.Id), [], null))])));

        SidePanelEntry row = harness.Ui.Run(() => workspace.Entries.Single(entry => entry.Thread == stopped.Id));

        (row.Mark, row.HasMark, row.HasMark ? row.MarkName : string.Empty).ShouldBe((mark, byUser, name));
    }

    /// <summary>DQ-433: and the word in the thread's header, which is no warning and has no dot.</summary>
    [Theory]
    [InlineData(true, "Stopped by you")]
    [InlineData(false, "")]
    public void The_header_of_a_thread_the_user_stopped_says_so(bool byUser, string word)
    {
        using Harness harness = new(new FakeWorld());
        ThreadHeader header = new(new ThreadId("stopped"), "Thread stopped", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Stopped, ThreadStateReason.None, CanPause: false) { StoppedByUser = byUser };
        harness.World.Threads.AddThread(header, [], new ComposerState(SendBlock.None, []));
        using ThreadViewModel thread = harness.Ui.Run(() => new ThreadViewModel(harness.Services, header.Id));
        harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(header, [], 1, HasOlder: false, new ComposerState(SendBlock.None, [])))])));

        harness.Ui.Run(() => (thread.ActivityText, thread.ShowsActivityDot, thread.IsActivityCalm)).ShouldBe((word, false, byUser));

        harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new HeaderChanged(header with { State = ThreadState.Done, StoppedByUser = false })])));
        harness.Ui.Run(() => (thread.ActivityText, thread.IsActivityCalm)).ShouldBe((string.Empty, false));
    }

    [Fact]
    public void The_side_panel_row_of_another_needs_you_thread_keeps_its_mark_name()
    {
        ThreadRow gate = new(new ThreadId("gate"), "Thread gate", ThreadState.NeedsYou, ThreadStateReason.Gate);
        using Harness harness = new(new FakeWorld());
        using WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        harness.Ui.Post(() => workspace.Apply(new WorkspaceDeltaBatch([new WorkspaceReset(new WorkspaceSnapshot([gate], [], new ThreadSelected(gate.Id), [], null))])));

        harness.Ui.Run(() => workspace.Entries.Single(entry => entry.Thread == gate.Id).MarkName).ShouldBe("Needs you");
    }

    [Fact]
    public async Task A_push_draws_a_row_naming_the_remote_and_the_destination()
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Title.Length > 0);

        world.Threads.Publish(Fixtures.MainThread, new ItemsAppended(
            [new PushItem(world.Threads.NextSeq(Fixtures.MainThread), "origin", "saffron/x", "saffron/x", "a1b2c3d", HooksRan: false, SetUpstream: true, DateTimeOffset.UnixEpoch)]));
        await harness.Ui.Until(() => thread.Rows.Rows.OfType<PushRow>().Any());

        PushRow row = harness.Ui.Run(() => thread.Rows.Rows.OfType<PushRow>().Single());
        (row.Pushed, row.Commit).ShouldBe(("Pushed to origin as saffron/x", "a1b2c3d"));
    }

    [Fact]
    public void The_contract_carries_the_pushs_data_and_the_ui_writes_its_sentence() =>
        // Review of stream C, minor 8: one copy of DQ-245's sentence, in CommitSentences.
        (typeof(PushItem).GetProperty("Sentence"), CommitSentences.PushedTo("origin", "saffron/x")).ShouldBe((null, "Pushed to origin as saffron/x"));

    [Fact]
    public async Task A_publish_row_in_stages_is_drawn_with_its_needs_you_mark_and_label()
    {
        FakeWorld world = Fixtures.Create(Fixtures.ThreadWithChanges)!;
        StageRow publish = new("publish-1", StageKind.Publish, "publish", "Publish", Number: 5, Round: null, StageMark.NeedsYou, "needs you");
        world.Stages.Publish(Fixtures.MainThread, Fixtures.RunViewStages with
        {
            Sections = [new StageSection(StageSectionKind.Steps, Title: null, Rounds: [], Condition: null, [publish])],
        });
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Title.Length > 0 && thread.Strip.HasArrived);

        harness.Ui.Post(() => thread.OpenStages(null));
        StageRowEntry row = harness.Ui.Run(() => thread.Stages.Entries.OfType<StageRowEntry>().Single());

        (row.Mark, row.AccessibleName).ShouldBe((StatusMarkKind.NeedsYou, "Publish, step 5, needs you, needs you, open"));
    }
}
