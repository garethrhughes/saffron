using Saffron.Contracts.Fakes;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The side panel as the designer's answers of 2026-12-01 draw it: DQ-19 and DQ-59 (the empty panel), DQ-55 and DQ-60
/// (the refusal line), the footer when not connected, and the pill's target (items 18 and 19).
/// </summary>
public sealed class SidePanelAnswersTests
{
    private const string PickedFolder = "/home/someone/code/orchard";

    private static WorkspaceViewModel Create(Harness harness) => new(harness.World.Workspace, harness.Services, harness.Folders);

    private static WorkspaceDeltaBatch Reset(Harness harness) => new([new WorkspaceReset(harness.World.Workspace.Snapshot)]);

    private static ThreadRow Row(string id, ThreadState state = ThreadState.Done) => new(new ThreadId(id), "Thread " + id, state, ThreadStateReason.None);

    [Fact]
    public void An_empty_panel_says_no_threads_yet_and_always_shows_the_projects_label()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.FirstRun)!);
        using WorkspaceViewModel workspace = Create(harness);

        harness.Ui.Post(() => workspace.Apply(Reset(harness)));

        harness.Ui.Run(() => workspace.Entries.Select(entry => (entry.Kind, entry.Text)).ToList()).ShouldBe(
        [
            (SidePanelEntryKind.SectionLabel, "SCRATCHPAD"),
            (SidePanelEntryKind.EmptyNote, "No threads yet"),
            (SidePanelEntryKind.SectionLabel, "PROJECTS"),
        ]);
    }

    [Fact]
    public void Open_folder_reads_with_an_ellipsis()
    {
        using Harness harness = new();
        using WorkspaceViewModel workspace = Create(harness);

        harness.Ui.Run(() => workspace.OpenFolderText).ShouldBe("Open folder…");
    }

    public static TheoryData<ProjectRefusal, string> Refusals => new()
    {
        { ProjectRefusal.NotYours, "That folder isn't yours, so Saffron won't open it." },
        { ProjectRefusal.TooBroad, "That's too broad a folder. Pick a project folder inside it." },
        { ProjectRefusal.SaffronData, "That's Saffron's own data folder." },
        { ProjectRefusal.NotAFolder, "Saffron couldn't read that folder." },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task A_refusal_is_one_sentence_under_open_folder(ProjectRefusal refusal, string sentence)
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsNew)!);
        using WorkspaceViewModel workspace = Create(harness);
        harness.Folders.Answer = PickedFolder;
        harness.World.Workspace.NextAddResult = new ProjectNotAdded(refusal, null);

        await harness.Ui.RunAsync(() => workspace.OpenFolderAsync());
        await harness.Ui.Until(() => workspace.HasRefusal);

        harness.Ui.Run(() => workspace.RefusalText).ShouldBe(sentence);
    }

    [Fact]
    public async Task A_folder_already_open_names_its_project()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsNew)!);
        using WorkspaceViewModel workspace = Create(harness);
        harness.Ui.Post(() => workspace.Apply(Reset(harness)));
        harness.Folders.Answer = PickedFolder;
        harness.World.Workspace.NextAddResult = new ProjectNotAdded(ProjectRefusal.AlreadyOpen, "fragile");

        await harness.Ui.RunAsync(() => workspace.OpenFolderAsync());
        await harness.Ui.Until(() => workspace.HasRefusal);

        harness.Ui.Run(() => workspace.RefusalText).ShouldBe("That folder is already open as fragile.");
    }

    [Fact]
    public async Task The_refusal_goes_after_ten_seconds()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsNew)!);
        using WorkspaceViewModel workspace = Create(harness);
        harness.Folders.Answer = PickedFolder;
        harness.World.Workspace.NextAddResult = new ProjectNotAdded(ProjectRefusal.TooBroad, null);
        await harness.Ui.RunAsync(() => workspace.OpenFolderAsync());
        await harness.Ui.Until(() => workspace.HasRefusal);

        harness.Time.Advance(TimeSpan.FromSeconds(9));
        harness.Ui.Run(() => workspace.HasRefusal).ShouldBeTrue();
        harness.Time.Advance(TimeSpan.FromSeconds(1));

        await harness.Ui.Until(() => !workspace.HasRefusal);
    }

    [Fact]
    public async Task The_refusal_goes_at_the_next_pick()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsNew)!);
        using WorkspaceViewModel workspace = Create(harness);
        harness.Folders.Answer = PickedFolder;
        harness.World.Workspace.NextAddResult = new ProjectNotAdded(ProjectRefusal.TooBroad, null);
        await harness.Ui.RunAsync(() => workspace.OpenFolderAsync());
        await harness.Ui.Until(() => workspace.HasRefusal);

        harness.Folders.Answer = null;
        await harness.Ui.RunAsync(() => workspace.OpenFolderAsync());

        await harness.Ui.Until(() => !workspace.HasRefusal);
    }

    [Theory]
    [InlineData(ProviderConnection.Connected, StatusMarkKind.Connected, "Fake Provider", "Fake token")]
    [InlineData(ProviderConnection.NotConnected, StatusMarkKind.Waiting, "Not connected", "Add a token")]
    [InlineData(ProviderConnection.CredentialRejected, StatusMarkKind.Broken, "Not connected", "Token rejected")]
    public void The_footer_puts_the_words_left_and_the_reason_right(ProviderConnection connection, StatusMarkKind mark, string words, string reason)
    {
        using Harness harness = new();
        using WorkspaceViewModel workspace = Create(harness);

        harness.Ui.Post(() => workspace.Apply(new WorkspaceDeltaBatch([new ProviderFooterChanged(new ProviderFooter("Fake Provider", "Fake token", connection))])));

        harness.Ui.Run(() => (workspace.FooterMark, workspace.FooterName, workspace.FooterDetail)).ShouldBe((mark, words, reason));
    }

    /// <summary>
    /// Feature 0039 (code review of 8864107b): the footer's name says the state, which its mark shows by colour alone, and is set once, whole: a
    /// screen reader never gets one made before its parts were there.
    /// </summary>
    [Theory]
    [InlineData(ProviderConnection.Connected, "Fake Provider, Fake token, connected. Open Providers")]
    [InlineData(ProviderConnection.NotConnected, "Not connected, Add a token. Open Providers")]
    [InlineData(ProviderConnection.CredentialRejected, "Not connected, Token rejected. Open Providers")]
    public void The_footers_accessible_name_says_the_state_and_is_never_half_made(ProviderConnection connection, string name)
    {
        using Harness harness = new();
        using WorkspaceViewModel workspace = Create(harness);
        List<string> names = [];
        harness.Ui.Run(() =>
        {
            names.Add(workspace.FooterAccessibleName);
            workspace.PropertyChanged += (_, _) => names.Add(workspace.FooterAccessibleName);
            return true;
        });

        harness.Ui.Post(() => workspace.Apply(new WorkspaceDeltaBatch([new ProviderFooterChanged(new ProviderFooter("Fake Provider", "Fake token", connection))])));

        harness.Ui.Run(() => workspace.FooterAccessibleName).ShouldBe(name);
        names.Distinct().ShouldBe([string.Empty, name]);
    }

    [Fact]
    public void A_missing_runtime_is_named_by_the_provider_in_the_footer()
    {
        using Harness harness = new();
        using WorkspaceViewModel workspace = Create(harness);

        harness.Ui.Post(() => workspace.Apply(new WorkspaceDeltaBatch([new ProviderFooterChanged(new ProviderFooter("Fake Provider", "Fake token", ProviderConnection.RuntimeMissing))])));

        harness.Ui.Run(() => (workspace.FooterMark, workspace.FooterDetail)).ShouldBe((StatusMarkKind.Broken, harness.Providers.Words.Runtime + " not found"));
    }

    [Theory]
    [InlineData(ProviderConnection.SecretStoreUnavailable, "Keychain unavailable")]
    [InlineData(ProviderConnection.SecretStoreLocked, "Keychain locked")]
    public void A_keychain_that_cannot_be_used_draws_the_danger_dot_in_the_footer(ProviderConnection connection, string reason)
    {
        using Harness harness = new();
        using WorkspaceViewModel workspace = Create(harness);

        harness.Ui.Post(() => workspace.Apply(new WorkspaceDeltaBatch([new ProviderFooterChanged(new ProviderFooter("Fake Provider", "Fake token", connection))])));

        harness.Ui.Run(() => (workspace.FooterMark, workspace.FooterDetail)).ShouldBe((StatusMarkKind.Broken, reason));
    }

    [Fact]
    public void A_runtime_not_yet_checked_draws_the_ring_in_the_footer()
    {
        using Harness harness = new();
        using WorkspaceViewModel workspace = Create(harness);

        harness.Ui.Post(() => workspace.Apply(new WorkspaceDeltaBatch([new ProviderFooterChanged(new ProviderFooter("Fake Provider", "Fake token", ProviderConnection.RuntimeNotTrusted))])));

        harness.Ui.Run(() => (workspace.FooterMark, workspace.FooterDetail)).ShouldBe((StatusMarkKind.Waiting, harness.Providers.Words.Runtime + " not checked"));
    }

    [Fact]
    public void The_whole_footer_opens_providers()
    {
        using Harness harness = new();
        using WorkspaceViewModel workspace = Create(harness);

        harness.Ui.Post(() => workspace.OpenProvidersCommand.Execute(null));

        harness.ProvidersOpened.ShouldBe(1);
    }

    [Fact]
    public void The_pill_opens_the_thread_that_has_waited_longest_then_the_next()
    {
        ThreadRow first = Row("first", ThreadState.NeedsYou);
        ThreadRow second = Row("second", ThreadState.NeedsYou);
        using Harness harness = new(new FakeWorld());
        harness.Ui.Post(() => harness.World.Use(new FakeWorkspaceService(new WorkspaceSnapshot([second, first], [], new NewThreadSelected(new ScratchpadSource()), [first.Id, second.Id], null))));
        using WorkspaceViewModel workspace = Create(harness);
        harness.Ui.Post(() => workspace.Apply(Reset(harness)));

        harness.Ui.Run(() => (workspace.NextWaitingThread, workspace.NextWaitingTitle)).ShouldBe((first.Id, "Thread first"));

        harness.Ui.Post(() => workspace.Apply(new WorkspaceDeltaBatch([new SelectionChanged(new ThreadSelected(first.Id))])));
        harness.Ui.Run(() => (workspace.NextWaitingThread, workspace.NextWaitingTitle)).ShouldBe((second.Id, "Thread second"));

        harness.Ui.Post(() => workspace.Apply(new WorkspaceDeltaBatch([new SelectionChanged(new ThreadSelected(second.Id))])));
        harness.Ui.Run(() => workspace.NextWaitingThread).ShouldBe(first.Id);
    }

    [Fact]
    public async Task Opening_the_next_waiting_thread_selects_it()
    {
        ThreadRow first = Row("first", ThreadState.NeedsYou);
        using Harness harness = new(new FakeWorld());
        harness.Ui.Post(() => harness.World.Use(new FakeWorkspaceService(new WorkspaceSnapshot([first], [], new NewThreadSelected(new ScratchpadSource()), [first.Id], null))));
        using WorkspaceViewModel workspace = Create(harness);
        harness.Ui.Post(() => workspace.Apply(Reset(harness)));

        await harness.Ui.RunAsync(() => workspace.OpenNextWaitingAsync());

        harness.Ui.Run(() => harness.World.Workspace.Selections.ToList()).ShouldBe([new ThreadSelected(first.Id)]);
    }

    [Fact]
    public void The_open_threads_title_is_known_for_the_window_title()
    {
        ThreadRow open = Row("open");
        using Harness harness = new(new FakeWorld());
        using WorkspaceViewModel workspace = Create(harness);

        harness.Ui.Post(() => workspace.Apply(new WorkspaceDeltaBatch([new WorkspaceReset(new WorkspaceSnapshot([open], [], new NewThreadSelected(new ScratchpadSource()), [], null))])));
        harness.Ui.Run(() => workspace.OpenThreadTitle).ShouldBe(string.Empty);

        harness.Ui.Post(() => workspace.Apply(new WorkspaceDeltaBatch([new SelectionChanged(new ThreadSelected(open.Id))])));
        harness.Ui.Run(() => workspace.OpenThreadTitle).ShouldBe("Thread open");
    }
    [Fact]
    public void A_new_title_for_a_thread_shows_in_its_row_and_the_window_title_without_moving_it()
    {
        // Feature 0029: the small model's title arrives as the thread's row, sent where it already is.
        ThreadRow open = Row("open");
        ThreadRow other = Row("other");
        using Harness harness = new(new FakeWorld());
        using WorkspaceViewModel workspace = Create(harness);
        harness.Ui.Post(() => workspace.Apply(new WorkspaceDeltaBatch([new WorkspaceReset(new WorkspaceSnapshot([other, open], [], new ThreadSelected(open.Id), [], null))])));

        harness.Ui.Post(() => workspace.Apply(new WorkspaceDeltaBatch([new ThreadRowChanged(open with { Title = "Fix the login redirect" }, ProjectId: null, Index: 1)])));

        harness.Ui.Run(() => workspace.OpenThreadTitle).ShouldBe("Fix the login redirect");
        harness.Ui.Run(() => workspace.Entries.Where(entry => entry.Thread is not null).Select(entry => entry.Text).ToList()).ShouldBe(["Thread other", "Fix the login redirect"]);
    }
}
