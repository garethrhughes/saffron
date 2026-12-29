using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Settings;
using Saffron.UI.Shell;
using Saffron.UI.Tests.Support;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0037, AC-10 and AC-12: getting to All threads and away from it (ADR 0077, point 11; the way back is DQ-263).</summary>
public sealed class AllThreadsNavigationTests
{
    private sealed class Chrome : Saffron.Contracts.Windowing.IWindowChrome
    {
        public bool DrawsWindowControls => true;

        public void Minimise()
        {
        }

        public void ToggleMaximise()
        {
        }

        public void Close()
        {
        }
    }

    private static async Task<ShellViewModel> StartAsync(Harness harness)
    {
        ShellViewModel shell = harness.Ui.Run(() => new ShellViewModel(new Chrome(), new TestKeyboard()));
        AppSession session = new(harness.World.Host, harness.Ui, shell, () =>
            new SessionViewModels(harness.Providers, new WorkspaceViewModel(harness.World.Workspace, harness.Services, harness.Folders), new SettingsViewModel(harness.Providers, general: new GeneralSettingsViewModel(harness.World.RunSettings, harness.Ui))));
        await session.StartAsync(TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => shell.Workspace?.Current is not null);
        return shell;
    }

    private static void Press(Harness harness, ShellViewModel shell, RailDestination destination) => harness.Ui.Post(() =>
    {
        RailItem item = shell.Destinations.Concat(shell.BottomDestinations).Single(candidate => candidate.Destination == destination);
        item.SelectCommand.Execute(item);
    });

    [Fact]
    public async Task The_selection_all_threads_shows_the_screen_with_its_rows()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsAll)!);

        ShellViewModel shell = await StartAsync(harness);
        WorkspaceViewModel workspace = shell.Workspace!;
        await harness.Ui.Until(() => workspace.AllThreads.HasCap);

        harness.Ui.Run(() => (workspace.IsAllThreads, workspace.IsThread, workspace.IsNewThread)).ShouldBe((true, false, false));
        harness.Ui.Run(() => workspace.AllThreads.Rows.Count).ShouldBe(10);
        harness.Ui.Run(() => workspace.AllThreads.Rows.Rows.OfType<AllThreadsThread>().First().Project).ShouldBe("saffron");
        harness.Ui.Run(() => shell.WindowTitle).ShouldBe(ShellViewModel.AppName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Settings_general_in_the_footer_is_a_link_to_that_page_and_the_workspace_comes_back_to_all_threads(bool key)
    {
        // Feature 0047, DQ-267.
        PopoverHeightTests.Prepare();
        using Harness harness = new(Fixtures.Create(Fixtures.WsAll)!);
        ShellViewModel shell = await StartAsync(harness);
        await harness.Ui.Until(() => shell.Workspace!.AllThreads.HasCap);
        AllThreadsView view = harness.Ui.Run(() => new AllThreadsView { BindingContext = shell.Workspace!.AllThreads });
        ContentButton link = harness.Ui.Run(() => ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<ContentButton>().Single(button => button.Variant == ButtonVariant.Link && button.BindingContext is AllThreadsViewModel));
        (SemanticProperties.GetDescription(link), ((IVisualTreeElement)link).GetVisualTreeDescendants().OfType<Label>().Single().Text).ShouldBe(("Settings, General", "Settings, General"));

        harness.Ui.Post(key ? link.ActivateFromKeyboard : link.Activate);

        await harness.Ui.Until(() => shell.Settings!.General!.CapText == "2");
        harness.Ui.Run(() => (shell.ShowsSettings, shell.Settings!.IsGeneral, shell.Workspace!.AllThreads.IsShown)).ShouldBe((true, true, false));
        Press(harness, shell, RailDestination.Workspace);
        harness.Ui.Run(() => (shell.ShowsWorkspace, shell.Workspace!.IsAllThreads)).ShouldBe((true, true));
    }

    [Fact]
    public async Task Workspace_pressed_while_in_the_workspace_goes_to_all_threads()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Main)!);
        ShellViewModel shell = await StartAsync(harness);

        Press(harness, shell, RailDestination.Workspace);
        await harness.Ui.Until(() => shell.Workspace!.IsAllThreads);

        harness.World.Workspace.Selections.ShouldBe([new AllThreadsSelected()]);
    }

    [Fact]
    public async Task Workspace_pressed_from_another_destination_returns_to_what_was_open()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Main)!);
        ShellViewModel shell = await StartAsync(harness);

        Press(harness, shell, RailDestination.Settings);
        Press(harness, shell, RailDestination.Workspace);
        harness.Ui.Run(() => (shell.ShowsWorkspace, shell.Workspace!.IsThread)).ShouldBe((true, true));

        // The next press is the first that asks the engine for anything.
        Press(harness, shell, RailDestination.Workspace);
        await harness.Ui.Until(() => shell.Workspace!.IsAllThreads);
        harness.World.Workspace.Selections.ShouldBe([new AllThreadsSelected()]);
    }

    [Fact]
    public async Task With_no_threads_workspace_pressed_again_stays_on_the_new_thread_form()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.FirstRun)!);
        ShellViewModel shell = await StartAsync(harness);

        await harness.Ui.RunAsync(() => shell.Workspace!.ShowAllThreadsAsync());

        harness.Ui.Run(() => shell.Workspace!.IsNewThread).ShouldBeTrue();
        harness.World.Workspace.Selections.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_row_opens_its_thread_and_the_rail_comes_back_with_the_filter_kept()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsAll)!);
        ShellViewModel shell = await StartAsync(harness);
        WorkspaceViewModel workspace = shell.Workspace!;
        await harness.Ui.Until(() => workspace.AllThreads.HasCap);
        harness.Ui.Post(() => workspace.AllThreads.Filters[1].SelectCommand.Execute(workspace.AllThreads.Filters[1]));

        await harness.Ui.RunAsync(() => workspace.AllThreads.Rows.Rows.OfType<AllThreadsThread>().First().OpenCommand.ExecuteAsync(null));
        await harness.Ui.Until(() => workspace.IsThread);
        harness.Ui.Run(() => workspace.OpenThread!.Id).ShouldBe(Fixtures.MainThread);

        Press(harness, shell, RailDestination.Workspace);
        await harness.Ui.Until(() => workspace.IsAllThreads);
        harness.Ui.Run(() => workspace.AllThreads.Filter).ShouldBe(AllThreadsFilter.NeedsYou);
    }

    [Fact]
    public async Task All_threads_reads_the_engines_rows_only_while_it_is_shown()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsAll)!);
        ShellViewModel shell = await StartAsync(harness);
        WorkspaceViewModel workspace = shell.Workspace!;
        await harness.Ui.Until(() => workspace.AllThreads.HasCap);

        await harness.World.Workspace.SelectAsync(new ThreadSelected(Fixtures.MainThread), TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => workspace.IsThread);
        await harness.World.Workspace.AllThreadsLeft.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        harness.World.Workspace.PublishAllThreads(new RunningCapChanged(7));
        harness.Ui.Run(() => workspace.AllThreads.CapText).ShouldBe("2");

        await harness.World.Workspace.SelectAsync(new AllThreadsSelected(), TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => workspace.AllThreads.CapText == "7");
    }

    [Theory]
    [InlineData(RailDestination.Settings)]
    [InlineData(RailDestination.AgentsAndSkills)]
    public async Task Another_destination_stops_the_reading_and_the_paging_keys_and_the_workspace_starts_them_again(RailDestination destination)
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsAll)!);
        ShellViewModel shell = await StartAsync(harness);
        WorkspaceViewModel workspace = shell.Workspace!;
        await harness.Ui.Until(() => workspace.AllThreads.HasCap);

        Press(harness, shell, destination);

        harness.Ui.Run(() => (workspace.IsAllThreads, workspace.AllThreads.IsShown)).ShouldBe((true, false));
        await harness.World.Workspace.AllThreadsLeft.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        harness.World.Workspace.PublishAllThreads(new RunningCapChanged(7));

        Press(harness, shell, RailDestination.Workspace);
        harness.Ui.Run(() => workspace.AllThreads.IsShown).ShouldBeTrue();
        await harness.Ui.Until(() => workspace.AllThreads.CapText == "7");
        harness.World.Workspace.Selections.ShouldBeEmpty();
    }

    [Fact]
    public async Task All_threads_chosen_while_another_destination_is_open_waits_for_the_workspace()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsAll)!);
        ShellViewModel shell = await StartAsync(harness);
        WorkspaceViewModel workspace = shell.Workspace!;
        await harness.World.Workspace.SelectAsync(new ThreadSelected(Fixtures.MainThread), TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => workspace.IsThread);
        Press(harness, shell, RailDestination.Settings);

        await harness.World.Workspace.SelectAsync(new AllThreadsSelected(), TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => workspace.IsAllThreads);
        harness.Ui.Run(() => workspace.AllThreads.IsShown).ShouldBeFalse();

        Press(harness, shell, RailDestination.Workspace);
        harness.Ui.Run(() => workspace.AllThreads.IsShown).ShouldBeTrue();
    }

    [Fact]
    public async Task A_workspace_that_is_let_go_lets_all_threads_go()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsAll)!);
        ShellViewModel shell = await StartAsync(harness);
        WorkspaceViewModel workspace = shell.Workspace!;
        await harness.Ui.Until(() => workspace.AllThreads.HasCap);

        harness.Ui.Post(workspace.Dispose);

        await harness.World.Workspace.AllThreadsLeft.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        harness.Ui.Run(() => workspace.AllThreads.IsShown).ShouldBeFalse();
    }

    [Fact]
    public async Task A_workspace_let_go_with_a_thread_open_lets_all_threads_go_too()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsAll)!);
        WorkspaceViewModel workspace = harness.Ui.Run(() => new WorkspaceViewModel(harness.World.Workspace, harness.Services, harness.Folders));
        harness.Ui.Post(() =>
        {
            workspace.Activate();
            workspace.SetShown(true);
        });
        await harness.Ui.Until(() => workspace.AllThreads.HasCap);
        await harness.World.Workspace.SelectAsync(new ThreadSelected(Fixtures.MainThread), TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => workspace.IsThread);
        AllThreadsThread row = harness.Ui.Run(() => workspace.AllThreads.Rows.Rows.OfType<AllThreadsThread>().First());
        harness.Ui.Post(() => row.Refuse("Refused.", SendBlock.SecretStoreLocked, harness.Providers.Cards[0] with { Connection = ProviderConnection.SecretStoreLocked }));

        harness.Ui.Post(workspace.Dispose);
        harness.Ui.Post(() => harness.Providers.Apply(harness.Providers.Cards));

        // A screen that still listened to the providers would have forgotten the refusal, which the next drawing shows.
        harness.Ui.Post(() => row.Show(row.Row!, row.Project, harness.Providers.Words));
        harness.Ui.Run(() => row.Sentence).ShouldBe("Refused.");
    }

    [Fact]
    public async Task Settings_opened_from_the_rail_on_general_reads_it_again()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsAll)!);
        ShellViewModel shell = await StartAsync(harness);
        GeneralSettingsViewModel general = shell.Settings!.General!;
        harness.Ui.Post(() => shell.Settings!.Select(SettingsViewModel.GeneralSection));
        await harness.Ui.Until(() => general.CapText == "2");
        await harness.World.RunSettings.SetRunningCapAsync(4, TestContext.Current.CancellationToken);

        Press(harness, shell, RailDestination.Settings);

        await harness.Ui.Until(() => general.CapText == "4");
    }

    [Fact]
    public async Task The_waiting_list_the_pill_uses_orders_all_threads_too()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsAll)!);
        ShellViewModel shell = await StartAsync(harness);
        WorkspaceViewModel workspace = shell.Workspace!;
        await harness.Ui.Until(() => workspace.AllThreads.HasCap);

        harness.World.Workspace.Publish(new NeedsYouChanged([Fixtures.CoverPhotoThread, Fixtures.MainThread]));
        await harness.Ui.Until(() => workspace.NeedsYouCount == 2);

        harness.Ui.Run(() => workspace.AllThreads.Rows.Rows.OfType<AllThreadsThread>().First().Id).ShouldBe(Fixtures.CoverPhotoThread);
    }

    [Fact]
    public async Task The_headers_new_thread_opens_the_scratchpad_form()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsAll)!);
        ShellViewModel shell = await StartAsync(harness);

        harness.Ui.Post(() => shell.Workspace!.AllThreads.NewThreadCommand.Execute(null));
        await harness.Ui.Until(() => shell.Workspace!.IsNewThread);

        harness.World.Workspace.Selections.ShouldBe([new NewThreadSelected(new ScratchpadSource())]);
    }

    [Fact]
    public async Task An_open_thread_that_goes_gives_way_to_all_threads()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Main)!);
        ShellViewModel shell = await StartAsync(harness);
        WorkspaceViewModel workspace = shell.Workspace!;

        harness.Ui.Post(() => workspace.OpenThread!.Apply(new ThreadDeltaBatch([new ThreadRemoved()])));
        await harness.Ui.Until(() => workspace.IsAllThreads);

        harness.World.Workspace.Selections.ShouldBe([new AllThreadsSelected()]);
    }

    [Fact]
    public async Task The_side_panel_makes_room_while_the_changes_fill_the_window_and_only_then()
    {
        // Feature 0050, AC-6: the rail stays, the side panel comes back with the way back, another page, or the thread's end.
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        ShellViewModel shell = await StartAsync(harness);
        WorkspaceViewModel workspace = shell.Workspace!;
        await harness.Ui.Until(() => workspace.OpenThread is { Title.Length: > 0 });
        void Whole() => harness.Ui.Post(() => workspace.OpenThread!.ToggleWholeWindowCommand.Execute(null));

        Whole();
        harness.Ui.Run(() => shell.ShowsSidePanel).ShouldBeFalse();
        Press(harness, shell, RailDestination.Settings);
        harness.Ui.Run(() => shell.ShowsSidePanel).ShouldBeTrue();
        Press(harness, shell, RailDestination.Workspace);
        harness.Ui.Run(() => shell.ShowsSidePanel).ShouldBeFalse();
        Whole();
        harness.Ui.Run(() => shell.ShowsSidePanel).ShouldBeTrue();

        Whole();
        harness.Ui.Post(() => workspace.OpenThread!.Apply(new ThreadDeltaBatch([new ThreadRemoved()])));
        await harness.Ui.Until(() => workspace.IsAllThreads);
        harness.Ui.Run(() => shell.ShowsSidePanel).ShouldBeTrue();
    }
}
