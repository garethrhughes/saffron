using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Fakes;
using Saffron.UI.Commits;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Design.Generated;
using Saffron.UI.Shell;
using Saffron.UI.Threads;

namespace Saffron.App.Linux;

/// <summary>
/// Fidelity hooks (ADR 0015), compiled only with SAFFRON_FIDELITY_HOOKS. With a fixture the app shows that
/// fixture's content on the fakes. With <c>--fidelity-out</c> it also waits for layout to settle, writes the
/// box of every element that carries a design id to <c>geometry.json</c>, the points whose colour the
/// capture must show to <c>colours.json</c>, with <c>--fidelity-measure</c> the frame times of a streaming
/// fixture to <c>perf.json</c>, and then an empty <c>ready</c> file. The script that launched it captures
/// the screen and stops the process.
/// </summary>
public sealed partial class Gtk4Shell
{
    private const string GeometryFileName = "geometry.json";
    private const string ColoursFileName = "colours.json";
    private const string PerfFileName = "perf.json";
    private const string ReadyFileName = "ready";
    private const string HomeMissedFileName = "home-missed";
    private const string ColouredScrollersFileName = "coloured-scrollers";
    private const int BoxDecimals = 3;
    private const double FrameBudgetMilliseconds = 16.7;
    private const string ChangesFixturePrefix = "changes-";
    private const double TopTolerance = 0.5;

    // Layout and font loading finish within a few frames; the spike measured content laid out about 1 s after start.
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(1500);

    /// <summary>
    /// Where a capture must show a role's colour, as a point inside the element with that design id: an inset
    /// from its left or right edge and its top or bottom edge (negative counts from the far edge), or the
    /// centre when both are zero. Each point is on a flat fill, clear of text and antialiased edges.
    /// </summary>
    private static readonly (string Id, string Role, Func<SaffronPalette, Color> Colour, double X, double Y)[] ColourPoints =
    [
        ("header:top-bar", "rail-bg", palette => palette.RailBg, 46, 22),
        ("nav:Destinations", "rail-bg", palette => palette.RailBg, 3, 400),
        ("button:New thread", "rail-action", palette => palette.RailAction, 6, 6),
        ("aside:Projects and threads", "panel-bg", palette => palette.PanelBg, 4, 300),
        ("aside:Settings sections", "panel-bg", palette => palette.PanelBg, 4, 300),
        ("main", "surface", palette => palette.Surface, 6, 200),
        ("header:thread", "surface", palette => palette.Surface, -6, 6),
        ("header:providers", "surface", palette => palette.Surface, -6, 6),
        ("header:all threads", "surface", palette => palette.Surface, -6, 6),
        ("header:general", "surface", palette => palette.Surface, -6, 6),
        ("header:connections", "surface", palette => palette.Surface, -6, 6),
        ("header:projects", "surface", palette => palette.Surface, -6, 6),
        ("header:sandbox", "surface", palette => palette.Surface, -6, 6),
        ("group:share_note", "surface-raised", palette => palette.SurfaceRaised, -44, 1),
        ("div:Filter", "surface-raised", palette => palette.SurfaceRaised, 120, 1),
        ("button:header New thread", "primary", palette => palette.Primary, 5, 5),
        ("mark:Model calls behind a Provider", "warn", palette => palette.Warn, 0, 0),
        ("mark:Document the workflow file", "warn", palette => palette.Warn, 0, 0),
        ("action:Model calls behind a Provider", "surface-raised", palette => palette.SurfaceRaised, 4, 14),
        ("button:Start now", "surface-raised", palette => palette.SurfaceRaised, 4, 14),
        ("span:Working", "warn", palette => palette.Warn, 0, 0),
        ("span:Needs you", "warn", palette => palette.Warn, 0, 0),
        ("span:Connected", "ok", palette => palette.Ok, 0, 0),
        ("textarea:#nt-task", "surface-alt", palette => palette.SurfaceAlt, -8, -8),
        ("input:#dr-msg", "surface-alt", palette => palette.SurfaceAlt, -8, -4),
        ("button:Start thread", "primary", palette => palette.Primary, 5, 5),
        ("button:Send", "primary", palette => palette.Primary, 5, 5),
        ("button:Pause", "surface-raised", palette => palette.SurfaceRaised, 4, 16),
        ("button:Replace token", "surface-raised", palette => palette.SurfaceRaised, 4, 16),
        ("button:Disconnect", "surface-alt", palette => palette.SurfaceAlt, 4, 16),
        ("div:Workflow", "surface-alt", palette => palette.SurfaceAlt, 4, 4),
        ("nav:Stages", "surface-alt", palette => palette.SurfaceAlt, 4, -8),
        ("div:Terminal", "term-bg", palette => palette.TermBg, 4, -60),
    ];

    /// <summary>The right panel's two views: in a window under 1180 wide they lie over the thread (DQ-71, DQ-81).</summary>
    /// Stages (feature 0018) lies over the thread's middle and right panes in the same way while it is open.
    /// The terminal drawer (feature 0044) takes the place of the thread's lower part, and maximised of all of it.
    private static readonly string[] Overlays = ["aside:Changes", "aside:Events", "nav:Stages", "section:Stage detail", "div:Terminal"];

    partial void AfterAttach(Page page, Gtk.Window window)
    {
        if (page.BindingContext is not ShellViewModel shell)
        {
            return;
        }

        // With no fixture the head runs on the engine, and the dump is of whatever that shows.
        FakeWorld? world = _services.GetService<FakeWorld>();
        WhenStarted(shell, () =>
        {
            if (world?.Screen == FixtureScreen.Providers)
            {
                shell.OpenProviders();
            }
            else if (world?.Screen == FixtureScreen.General)
            {
                shell.Settings?.Select(Saffron.UI.Settings.SettingsViewModel.GeneralSection);
                shell.SelectedDestination = RailDestination.Settings;
            }
            else if (world?.Screen == FixtureScreen.Sandbox)
            {
                shell.Settings?.Select(Saffron.UI.Settings.SettingsViewModel.SandboxSection);
                shell.SelectedDestination = RailDestination.Settings;
            }
            else if (world?.Screen == FixtureScreen.Projects)
            {
                shell.Settings?.Select(Saffron.UI.Settings.SettingsViewModel.ProjectsSection);
                shell.SelectedDestination = RailDestination.Settings;
                if (shell.Settings?.Projects is { } projects)
                {
                    _ = options.FidelityFixture == Fixtures.ProjectRemoving ? AskToRemoveAsync(projects) : OpenProjectAsync(projects);
                }
            }
            else if (world?.Screen == FixtureScreen.Connections)
            {
                shell.Settings?.Select(Saffron.UI.Settings.SettingsViewModel.ConnectionsSection);
                shell.SelectedDestination = RailDestination.Settings;
                if (shell.Settings?.Connections is { } connections)
                {
                    WhenConnectionsRead(connections, () => OpenPartOfConnections(connections, options.FidelityFixture));
                }
            }
            else if (world?.Screen == FixtureScreen.Agents)
            {
                shell.Agents?.OpenWhenShown(Fixtures.OpenedDefinition(options.FidelityFixture), Fixtures.EditedDefinition(options.FidelityFixture));
                shell.SelectedDestination = RailDestination.AgentsAndSkills;
            }

            // The Changes panel is closed at start (feature 0005, O-12); its fixtures are drawn with it open.
            if (world is not null && options.FidelityFixture is { } fixture && OpensChangesPanel(fixture) && shell.Workspace is { } workspace)
            {
                workspace.ChangesPanel.IsOpen = true;
            }

            // WorkflowRows' Workflows section is the agent chip's list, drawn open (AC-8, AC-12; stream B review, finding 2).
            if (world is not null && options.FidelityFixture is Fixtures.WorkflowMenu or Fixtures.AgentMenu or Fixtures.WorkflowNeverStarts && shell.Workspace is { } menuWorkspace)
            {
                WhenNewThread(menuWorkspace, form => form.ShowAgentsAgain());
            }

            // Feature 0046: the permission chip's list, the warning a press in it shows, and the setting's list, drawn open.
            if (world is not null && options.FidelityFixture is Fixtures.AnswersList or Fixtures.AnswersBefore or Fixtures.AnswersWarning && shell.Workspace is { } answersWorkspace)
            {
                WhenOpenThread(answersWorkspace, thread => WhenChipOpens(thread.Composer, () =>
                {
                    thread.Composer.ToggleAllowanceListCommand.Execute(null);
                    if (options.FidelityFixture == Fixtures.AnswersWarning)
                    {
                        thread.Composer.AllowanceList.Shown.First(item => item.Label == "Answer for me").Command?.Execute(null);
                    }
                }));
            }

            if (world is not null && options.FidelityFixture == Fixtures.AnswersNewThread && shell.Workspace is { } formWorkspace)
            {
                WhenNewThread(formWorkspace, form => WhenChipOpens(form.Composer, () => form.Composer.ToggleAllowanceListCommand.Execute(null)));
            }

            if (world is not null && options.FidelityFixture == Fixtures.AnswersSetting)
            {
                WhenLaidOut(page, window, () => ((IVisualTreeElement)page).GetVisualTreeDescendants().OfType<ContentButton>()
                    .First(button => DesignId.GetId(button) == "button:answers-model").ActivateFromKeyboard());
            }

            // All threads with a filter that has nothing in it (feature 0037, DQ-262): Done chosen, as a click would.
            if (world is not null && options.FidelityFixture == Fixtures.AllThreadsEmpty && shell.Workspace is { } allWorkspace)
            {
                Saffron.UI.Workspace.AllThreadsFilterItem done = allWorkspace.AllThreads.Filters.First(item => item.Filter == Saffron.UI.Workspace.AllThreadsFilter.Done);
                done.SelectCommand.Execute(done);
            }

            // ThreadHeader's and Details' ⋯ menu, drawn open on the thread with changes.
            if (world is not null && options.FidelityFixture == Fixtures.ThreadMoreMenu && shell.Workspace is { } menuThreadWorkspace)
            {
                WhenOpenThread(menuThreadWorkspace, thread => thread.ToggleMoreMenuCommand.Execute(null));
            }

            // RunView and StagesDetails: Stages open on Reviewer, round 1, once the thread's workflow has arrived (feature 0018).
            if (world is not null && (options.FidelityFixture == Fixtures.StagesOpen || options.FidelityFixture == Fixtures.StagesHeadline)
                && shell.Workspace is { } stagesWorkspace)
            {
                WhenOpenThread(stagesWorkspace, thread => WhenStagesArrive(thread, () => thread.OpenStages(Fixtures.ReviewerRoundOneKey)));
            }

            // ChangesWindow (feature 0050): the whole thread's changes, in the whole window.
            if (world is not null && options.FidelityFixture is Fixtures.ChangesWindow or Fixtures.ChangesRequestGoes && shell.Workspace is { } wholeWorkspace)
            {
                WhenOpenThread(wholeWorkspace, thread =>
                {
                    thread.Changes.SelectScope(Saffron.Contracts.Changes.ChangesScope.WholeThread);
                    thread.ToggleWholeWindowCommand.Execute(null);
                    if (options.FidelityFixture == Fixtures.ChangesRequestGoes)
                    {
                        KeyboardFocus.Moved += () =>
                        {
                            if (thread.HasWaitingRequest && ((IVisualTreeElement)page).GetVisualTreeDescendants().OfType<WaitingRequestBar>().Any(KeyboardFocus.IsIn))
                            {
                                world.Threads.Publish(Fixtures.MainThread, new Saffron.Contracts.Threads.ApprovalChanged(null));
                            }
                        };
                    }
                });
            }

            // The same, on What it was given (review of 3206997, Minor 7), short and past the tab's room.
            if (world is not null && (options.FidelityFixture == Fixtures.StagesGiven || options.FidelityFixture == Fixtures.StagesGivenLong)
                && shell.Workspace is { } givenWorkspace)
            {
                WhenOpenThread(givenWorkspace, thread => WhenStagesArrive(thread, () =>
                {
                    thread.OpenStages(Fixtures.ReviewerRoundOneKey);
                    thread.Stages.ShowGivenCommand.Execute(null);
                }));
            }

            // ManyThreads, DQ-268: the draft held before the panel is first shown, as when a notification opens the thread.
            if (world is not null && options.FidelityFixture is Fixtures.HeldDraft or Fixtures.HeldPullRequest && shell.Workspace is { } heldWorkspace)
            {
                WhenOpenThread(heldWorkspace, thread =>
                {
                    thread.Commit.HoldDrafts();
                    heldWorkspace.ChangesPanel.IsOpen = true;
                });
            }

            // The fullest publish stop (final review of feature 0035 stream C): Commit pressed once the panel can commit, refused by git; and
            // the same with hooks that changed (ADR 0075, amendment 8).
            if (world is not null && options.FidelityFixture is Fixtures.WsDoneWarningsStopFull or Fixtures.WsDoneWarningsStopHooks or Fixtures.WsDoneHooks or Fixtures.WsDoneNoWayOut && shell.Workspace is { } fullWorkspace)
            {
                WhenOpenThread(fullWorkspace, thread => WhenCanCommit(thread.Commit, () => thread.Commit.CommitCommand.Execute(null)));
            }

            // Feature 0057, AC-2: the list of the commits Saffron didn't make, opened from its line as a press would.
            if (world is not null && options.FidelityFixture == Fixtures.WsDoneOutsideList && shell.Workspace is { } outsideWorkspace)
            {
                WhenOpenThread(outsideWorkspace, thread => WhenOutsideShows(thread.Commit, () => thread.Commit.ShowOutsideCommitsCommand.Execute(null)));
            }

            // DQ-534: a refused command's row opened, as a press would.
            if (world is not null && options.FidelityFixture == Fixtures.RefusedOpened && shell.Workspace is { } openedRowWorkspace)
            {
                WhenOpenThread(openedRowWorkspace, thread => WhenRow<ToolCallRow>(thread, row => row.Seq == Fixtures.RefusedOpenedSeq, row => row.ToggleCommand.Execute(null)));
            }

            // Feature 0036 (DQ-253): Open a pull request pressed once the title is drafted; the fixture refuses it for want of a token.
            if (world is not null && options.FidelityFixture == Fixtures.WsDonePullRequestToken && shell.Workspace is { } tokenWorkspace)
            {
                WhenOpenThread(tokenWorkspace, thread => WhenCanOpen(thread.Commit, () => thread.Commit.OpenPullRequestCommand.Execute(null)));
            }

            // Feature 0047, round B (DQ-218): the review rule's rows, opened by Change once the panel has arrived.
            if (world is not null && options.FidelityFixture == Fixtures.WsDoneRule && shell.Workspace is { } ruleWorkspace)
            {
                WhenOpenThread(ruleWorkspace, thread => WhenRuleShows(thread.Commit, () => thread.Commit.EditRuleCommand.Execute(null)));
            }

            // WorkflowCards' file view (DQ-193, DQ-194): the sign-off card's plan link opened, as a click would.
            if (world is not null && (options.FidelityFixture == Fixtures.FileView || options.FidelityFixture == Fixtures.FileViewRefused
                || options.FidelityFixture == Fixtures.FileViewLarge)
                && shell.Workspace is { } fileWorkspace)
            {
                WhenOpenThread(fileWorkspace, thread => WhenGateCard(thread, card => card.Fields.SelectMany(field => field.Links).First().OpenCommand.Execute(null)));
            }

            // The report opened to be read (feature 0050, AC-11): drawn, or its source with why.
            if (world is not null && options.FidelityFixture is Fixtures.FileViewFormatted or Fixtures.FileViewNotFormatted && shell.Workspace is { } reportWorkspace)
            {
                WhenOpenThread(reportWorkspace, thread => WhenStagesArrive(thread, () => thread.Strip.OpenReportCommand.Execute(null)));
            }

            // Issues #83 and #84: the box the drive types in, and its text set from code when the drive asks.
            WatchMessageBox(shell, options.FidelityFixture);
            NotifyWhenAsked(shell, options);
            ShowTerminal(shell, world, options.FidelityFixture);
            ShowUserShell(page, shell, world, options);
            ShowShellPage(shell, world, options.FidelityFixture);

            // WorkflowRows' refused start: the workflow chosen from that list, and a draft started, which the fixture refuses.
            if (world is not null && options.FidelityFixture == Fixtures.WorkflowRefused && shell.Workspace is { } refusedWorkspace)
            {
                WhenNewThread(refusedWorkspace, StartRefusedWorkflow);
            }

            if (options.FidelityOutputDirectory is not { } directory)
            {
                world?.Start();
                return;
            }

            WhenLaidOut(page, window, () => page.Dispatcher.DispatchDelayed(SettleTime, () => _ = DumpAsync(page, window, world, directory)));
        });
    }

    /// <summary>
    /// Once the elements that carry a design id have been given their places and drawn. On a busy machine that can come later than
    /// <see cref="SettleTime"/> after the start, and every box was then read as it is before: 0 by 0 until GTK lays the window out, then 1 by 1
    /// until MAUI arranges what is in it, which is after the first frame.
    /// </summary>
    private static void WhenLaidOut(Page page, Gtk.Window window, Action action)
    {
        bool HasSizes() => ((IVisualTreeElement)page).GetVisualTreeDescendants().OfType<VisualElement>().Any(element =>
            DesignId.GetId(element) is not null && element.Handler?.PlatformView is Gtk.Widget widget && widget.GetMapped() && widget.GetWidth() > 1 && widget.GetHeight() > 1);
        if (window.GetFrameClock() is not { } clock || HasSizes())
        {
            action();
            return;
        }

        void OnAfterPaint(Gdk.FrameClock sender, EventArgs args)
        {
            if (HasSizes())
            {
                clock.OnAfterPaint -= OnAfterPaint;
                action();
            }
        }

        clock.OnAfterPaint += OnAfterPaint;
    }

    // SettingsProjectCommands: a project open, the user's own lint command half typed, as presses would. On the UI thread throughout.
    private static async Task OpenProjectAsync(Saffron.UI.Settings.ProjectsSettingsViewModel projects)
    {
        // The page is made before the Workspace has read its projects, and a project's commands are drawn after its answer came.
        await projects.RefreshAsync();
        Saffron.UI.Settings.ProjectSettingsItem opened = await WhenThereAsync(projects.Projects, project => project.Id == Fixtures.OpenedProject);
        await opened.ToggleCommand.ExecuteAsync(null);
        Saffron.UI.Settings.ProjectCommandItem lint = await WhenThereAsync(projects.Opened!.Commands, command => command.Name == "lint");
        lint.EditCommand.Execute(null);
        lint.Text = "dotnet format --verify-no-changes";
    }

    private static async Task AskToRemoveAsync(Saffron.UI.Settings.ProjectsSettingsViewModel projects)
    {
        await projects.RefreshAsync();
        (await WhenThereAsync(projects.Projects, project => project.Id == Fixtures.RemovedProject)).RemoveCommand.Execute(null);
    }

    private static async Task<T> WhenThereAsync<T>(System.Collections.ObjectModel.ObservableCollection<T> items, Func<T, bool> isIt)
        where T : class
    {
        TaskCompletionSource<T> there = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void Look()
        {
            if (items.FirstOrDefault(isIt) is { } item)
            {
                there.TrySetResult(item);
            }
        }

        void OnChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs change) => Look();
        items.CollectionChanged += OnChanged;
        Look();
        T found = await there.Task;
        items.CollectionChanged -= OnChanged;
        return found;
    }

    private static void WhenConnectionsRead(Saffron.UI.Settings.ConnectionsViewModel connections, Action action)
    {
        if (connections.IsRead)
        {
            action();
            return;
        }

        void OnChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(connections.IsRead) && connections.IsRead)
            {
                connections.PropertyChanged -= OnChanged;
                action();
            }
        }

        connections.PropertyChanged += OnChanged;
    }

    // What a press opens on the page (feature 0040): the field for a value, the question before a removal, the Add form.
    private static void OpenPartOfConnections(Saffron.UI.Settings.ConnectionsViewModel connections, string? fixture)
    {
        switch (fixture)
        {
            case Fixtures.ConnectionsValue:
                connections.Detail?.Values[0].EnterCommand.Execute(null);
                break;
            case Fixtures.ConnectionsServers:
                connections.Groups[0].Rows[2].SelectCommand.Execute(null);
                break;
            case Fixtures.ConnectionsLeft:
                connections.OpenLeftCommand.Execute(null);
                break;
            case Fixtures.ConnectionsRemoving:
                connections.Detail?.RemoveCommand.Execute(null);
                break;
            case Fixtures.ConnectionsAdding:
                connections.OpenAddCommand.Execute(null);
                break;
            case Fixtures.ConnectionsAddingWeb:
                connections.OpenAddCommand.Execute(null);
                connections.Add.Name = "docs";
                connections.Add.ChooseWebCommand.Execute(null);
                connections.Add.Web.AddressField.Text = Fixtures.WebAddress;
                connections.Add.Web.Keys[0].ValueText = Fixtures.TypedKey;
                break;
            case Fixtures.ConnectionsImport:
                connections.OpenImportCommand.Execute(null);
                break;
            case Fixtures.ConnectionsLine:
                connections.OpenAddCommand.Execute(null);
                connections.Add.Name = "embeddings";
                connections.Add.Command = Fixtures.PastedLine;
                break;
            case Fixtures.ConnectionsSetting:
                connections.OpenAddCommand.Execute(null);
                connections.Add.Name = "embeddings";
                connections.Add.Command = "npx";
                connections.Add.Arguments = Fixtures.PastedSettings;
                break;
            case Fixtures.ConnectionsQuestion or Fixtures.ConnectionsQuestionWeb or Fixtures.ConnectionsQuestionUnclear or Fixtures.ConnectionsQuestionChanged:
                connections.Groups[1].FileRows[0].SelectCommand.Execute(null);
                break;
            case Fixtures.ConnectionsSignInDialog or Fixtures.ConnectionsSignInClientId:
                connections.Detail?.SignIn.AnswerCommand.Execute(null);
                break;
            case Fixtures.ConnectionsSignInDialogAll:
            case Fixtures.ConnectionsSignInDialogLongest:
                connections.Groups[1].Rows[0].SelectCommand.Execute(null);
                connections.Detail?.SignIn.AnswerCommand.Execute(null);
                break;
            case Fixtures.ConnectionsProject:
                connections.Groups[1].Rows[0].SelectCommand.Execute(null);
                break;
            default:
                break;
        }
    }

    private static void StartRefusedWorkflow(NewThreadViewModel form)
    {
        void OnChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName != nameof(NewThreadViewModel.OpenMenu) || form.OpenMenu != ChipMenu.Agent)
            {
                return;
            }

            form.PropertyChanged -= OnChanged;
            form.Menu.Shown.First(item => item.Label == "Plan, build and review").Command?.Execute(null);
            form.Composer.Text = "Put model calls behind a Provider";
            _ = form.Composer.SubmitAsync();
        }

        form.PropertyChanged += OnChanged;
        form.ShowAgentsAgain();
    }

    // The thread once the workspace shows it: the fixture selects it as the engine starts.
    private static void WhenOpenThread(Saffron.UI.Workspace.WorkspaceViewModel workspace, Action<ThreadViewModel> action)
    {
        if (workspace.OpenThread is { } shown)
        {
            action(shown);
            return;
        }

        void OnChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(workspace.OpenThread) && workspace.OpenThread is { } thread)
            {
                workspace.PropertyChanged -= OnChanged;
                action(thread);
            }
        }

        workspace.PropertyChanged += OnChanged;
    }

    // The new-thread form once the workspace shows it: the fixture selects it as the engine starts.
    private static void WhenNewThread(Saffron.UI.Workspace.WorkspaceViewModel workspace, Action<NewThreadViewModel> action)
    {
        if (workspace.NewThread is { } shown)
        {
            action(shown);
            return;
        }

        void OnChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(workspace.NewThread) && workspace.NewThread is { } form)
            {
                workspace.PropertyChanged -= OnChanged;
                action(form);
            }
        }

        workspace.PropertyChanged += OnChanged;
    }

    // The sign-off card once the thread's rows hold it.
    private static void WhenGateCard(ThreadViewModel thread, Action<GateCardRow> action) => WhenRow(thread, _ => true, action);

    private static void WhenRow<TRow>(ThreadViewModel thread, Func<TRow, bool> isIt, Action<TRow> action)
        where TRow : TranscriptRow
    {
        bool done = false;
        void Look()
        {
            if (!done && thread.Rows.Rows.OfType<TRow>().FirstOrDefault(isIt) is { } card)
            {
                done = true;
                thread.Rows.WasReset -= Look;
                thread.Rows.Inserted -= OnInserted;
                action(card);
            }
        }

        void OnInserted(int index, int count) => Look();

        thread.Rows.WasReset += Look;
        thread.Rows.Inserted += OnInserted;
        Look();
    }

    // The composer once the thread's own has arrived, with the permission chip a button.
    private static void WhenChipOpens(ComposerViewModel composer, Action action)
    {
        bool Opens() => composer.Chips.Any(chip => chip.Id == Saffron.Contracts.Threads.ComposerChipIds.Permissions && chip.HasMenu);
        if (Opens())
        {
            action();
            return;
        }

        void OnChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(ComposerViewModel.Chips) && Opens())
            {
                composer.PropertyChanged -= OnChanged;
                action();
            }
        }

        composer.PropertyChanged += OnChanged;
    }

    // The Commit panel once it can commit: its state and draft have arrived.
    private static void WhenCanCommit(CommitViewModel panel, Action action)
    {
        if (panel.CanCommit)
        {
            action();
            return;
        }

        void OnChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(CommitViewModel.CanCommit) && panel.CanCommit)
            {
                panel.PropertyChanged -= OnChanged;
                action();
            }
        }

        panel.PropertyChanged += OnChanged;
    }

    // The rule with its suggestion there, which stands behind Change (DQ-501).
    private static void WhenRuleShows(CommitViewModel panel, Action action)
    {
        if (panel.SuggestionLine.Count > 0)
        {
            action();
            return;
        }

        void OnChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (panel.SuggestionLine.Count > 0)
            {
                panel.PropertyChanged -= OnChanged;
                action();
            }
        }

        panel.PropertyChanged += OnChanged;
    }

    // The line with its list, as a person would press it.
    private static void WhenOutsideShows(CommitViewModel panel, Action action)
    {
        if (panel.ShowsOutsideList)
        {
            action();
            return;
        }

        void OnChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (panel.ShowsOutsideList)
            {
                panel.PropertyChanged -= OnChanged;
                action();
            }
        }

        panel.PropertyChanged += OnChanged;
    }

    // The Open offer with its title drafted, as a person would press it.
    private static void WhenCanOpen(CommitViewModel panel, Action action)
    {
        bool Ready() => panel.ShowsOpenOffer && panel.CanSendPullRequest && !panel.IsDraftingPullRequest && panel.PullRequestTitle.Length > 0;
        if (Ready())
        {
            action();
            return;
        }

        void OnChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (Ready())
            {
                panel.PropertyChanged -= OnChanged;
                action();
            }
        }

        panel.PropertyChanged += OnChanged;
    }

    // The thread's strip and Stages once the engine's first value is shown.
    private static void WhenStagesArrive(ThreadViewModel thread, Action action)
    {
        if (thread.Strip.HasArrived)
        {
            action();
            return;
        }

        void OnChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(WorkflowStripViewModel.HasArrived) && thread.Strip.HasArrived)
            {
                thread.Strip.PropertyChanged -= OnChanged;
                action();
            }
        }

        thread.Strip.PropertyChanged += OnChanged;
    }

    // Main's strip is drawn with its Changes panel open, as Main's frame is.
    private static bool OpensChangesPanel(string fixture) =>
        fixture == Fixtures.ThreadWithChanges || fixture == Fixtures.WorkflowStrip || fixture.StartsWith(ChangesFixturePrefix, StringComparison.Ordinal);

    private static void WhenStarted(ShellViewModel shell, Action action)
    {
        if (shell.Stage != AppStage.Starting)
        {
            action();
            return;
        }

        void OnChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(ShellViewModel.Stage) && shell.Stage != AppStage.Starting)
            {
                shell.PropertyChanged -= OnChanged;
                action();
            }
        }

        shell.PropertyChanged += OnChanged;
    }

    private async Task DumpAsync(Page page, Gtk.Window window, FakeWorld? world, string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            if (world is not null && options.FidelityMeasureSeconds is { } changesSeconds && MeasuresChanges(options.FidelityFixture) && page.BindingContext is ShellViewModel shell)
            {
                world.Start();
                await MeasureChangesAsync(page, shell, TimeSpan.FromSeconds(changesSeconds), Path.Combine(directory, PerfFileName));
            }
            else if (world is not null && options.FidelityMeasureSeconds is { } seconds && FindTranscript(page) is { } list)
            {
                await MeasureAsync(list, world, TimeSpan.FromSeconds(seconds), Path.Combine(directory, PerfFileName));
            }
            else if (world is not null && options.FidelityFixture == Fixtures.CardAfterScroll && FindTranscript(page) is { } readBack)
            {
                await CardAfterScrollAsync(readBack, world, directory);
            }
            else if (world is not null && options.FidelityFixture == Fixtures.ToolRows && FindTranscript(page) is { } calls)
            {
                await ShowToolRowsAsync(page, window, calls, world, directory);
            }
            else if (world is not null && options.FidelityFixture is Fixtures.ReplySite or Fixtures.ReplyCopied or Fixtures.ReplyLinkWarning or Fixtures.ReplyLinkFailed or Fixtures.ReplyLinkFull)
            {
                await ShowPartOfReplyAsync(page, world, options.FidelityFixture);
            }
            else if (options.FidelityFixture == Fixtures.Fades)
            {
                await LayUnderFadesAsync(page);
            }
            else
            {
                world?.Start();
            }

            Dictionary<string, Rect> boxes = WriteGeometry(page, window, Path.Combine(directory, GeometryFileName));
            WriteColours(boxes, _palette, Path.Combine(directory, ColoursFileName));

            // A scroll view with a colour paints 40 px at each end over what it scrolls (feature 0047): check-geometry.sh reads this marker and fails the frame.
            string[] coloured = [.. ((IVisualTreeElement)page).GetVisualTreeDescendants().OfType<ScrollView>().Where(scroller => scroller.BackgroundColor is not null || scroller.Background is { IsEmpty: false }).Select(scroller => $"{scroller.GetType().Name} in {scroller.Parent?.GetType().Name}")];
            if (coloured.Length > 0)
            {
                await File.WriteAllLinesAsync(Path.Combine(directory, ColouredScrollersFileName), coloured);
            }

            if (world is not null)
            {
                AnswerTheTextDrive(page, window, world, options.FidelityFixture, directory);
            }

            await File.WriteAllTextAsync(Path.Combine(directory, ReadyFileName), string.Empty);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            FidelityDumpFailed(logger, exception.GetType().Name);
        }
    }

    /// <summary>
    /// Feature 0027: the user reads back to the top of a long thread (Home, as the key does), and once the view is there the
    /// thread stops for them with an approval card. The dump that follows must show the card whole, at the bottom.
    /// </summary>
    private static async Task CardAfterScrollAsync(VirtualList list, FakeWorld world, string directory)
    {
        TaskCompletionSource atTop = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnScrolled(object? sender, ScrolledEventArgs args)
        {
            // Home shows the first row at the top, with the transcript's top padding scrolled past (VirtualList restores row 0's
            // anchor at its offset plus TopInset), so that is where Home lands.
            if (args.ScrollY <= list.TopInset + TopTolerance)
            {
                atTop.TrySetResult();
            }
        }

        list.Scrolled += OnScrolled;
        list.HandleKey(ListKey.Home);
        try
        {
            await atTop.Task.WaitAsync(SettleTime);
        }
        catch (TimeoutException)
        {
            // The scenario did not run as written: check-geometry.sh reads this marker and fails the frame (round 2, item 7).
            await File.WriteAllTextAsync(Path.Combine(directory, HomeMissedFileName), string.Empty);
        }

        list.Scrolled -= OnScrolled;
        world.Threads.Publish(Fixtures.ScriptedThread, [.. Fixtures.CardArrives]);
        await Task.Delay(SettleTime);
    }

    private static VirtualList? FindTranscript(Page page) =>
        ((IVisualTreeElement)page).GetVisualTreeDescendants().OfType<VirtualList>().FirstOrDefault(list => list.TakesPagingKeys && list.IsVisible && list.Height > 0);

    /// <summary>One entry per design id: the box GTK allocated and drew, in window coordinates.</summary>
    private static Dictionary<string, Rect> WriteGeometry(Page page, Gtk.Window window, string path)
    {
        Dictionary<string, Rect> visible = [];
        using FileStream stream = File.Create(path);
        using Utf8JsonWriter json = new(stream, new JsonWriterOptions { Indented = true });
        json.WriteStartArray();
        foreach (IVisualTreeElement element in ((IVisualTreeElement)page).GetVisualTreeDescendants())
        {
            if (element is not VisualElement visual || DesignId.GetId(visual) is not { } id
                || visual.Handler?.PlatformView is not Gtk.Widget widget || !widget.ComputeBounds(window, out Graphene.Rect bounds))
            {
                continue;
            }

            // An element that is not on screen (a hidden page, a pooled row) is left out: the same id may be
            // carried by the one that is, and an expected element that is missing still fails the comparison.
            bool shown = visual.IsVisible && widget.GetMapped();
            if (!shown)
            {
                continue;
            }

            visible.TryAdd(id, new Rect(bounds.GetX(), bounds.GetY(), bounds.GetWidth(), bounds.GetHeight()));

            json.WriteStartObject();
            json.WriteString("id", id);
            json.WriteString("type", visual.GetType().Name);
            json.WriteBoolean("visible", shown);
            json.WriteNumber("x", Math.Round(bounds.GetX(), BoxDecimals));
            json.WriteNumber("y", Math.Round(bounds.GetY(), BoxDecimals));
            json.WriteNumber("w", Math.Round(bounds.GetWidth(), BoxDecimals));
            json.WriteNumber("h", Math.Round(bounds.GetHeight(), BoxDecimals));
            json.WriteEndObject();
        }

        json.WriteEndArray();
        return visible;
    }

    /// <summary>The points to sample in the capture and the colour each must be, from the generated palette.</summary>
    private static void WriteColours(Dictionary<string, Rect> boxes, SaffronPalette palette, string path)
    {
        using FileStream stream = File.Create(path);
        using Utf8JsonWriter json = new(stream, new JsonWriterOptions { Indented = true });
        json.WriteStartArray();
        foreach ((string id, string role, Func<SaffronPalette, Color> colour, double x, double y) in ColourPoints)
        {
            if (!boxes.TryGetValue(id, out Rect box))
            {
                continue;
            }

            bool centre = x == 0 && y == 0;
            double pointX = Math.Round(centre ? box.Center.X : x < 0 ? box.Right + x : box.Left + x, BoxDecimals);
            double pointY = Math.Round(centre ? box.Center.Y : y < 0 ? box.Bottom + y : box.Top + Math.Min(y, box.Height / 2), BoxDecimals);
            if (Overlays.Any(overlay => overlay != id && boxes.TryGetValue(overlay, out Rect over) && over.Contains(pointX, pointY)))
            {
                // Under the right panel where it overlays the thread (DQ-81): the capture shows the panel there.
                continue;
            }

            if (boxes.TryGetValue("main", out Rect main) && pointY > main.Bottom)
            {
                // Scrolled out of the window: the capture has nothing there.
                continue;
            }

            json.WriteStartObject();
            json.WriteString("id", id);
            json.WriteString("role", role);
            json.WriteString("expected", Hex(colour(palette)));
            json.WriteNumber("x", pointX);
            json.WriteNumber("y", pointY);
            json.WriteEndObject();
        }

        WriteFades(json, boxes, palette);
        json.WriteEndArray();
    }

    /// <summary>
    /// Frame time while the fixture streams: each frame from the GTK frame clock's before-paint to its
    /// after-paint, as spike S2 measured it. Also what the panel did meanwhile: how often the tail row and any
    /// other row were measured, how many row views exist, and whether the view ended at the bottom.
    /// </summary>
    private static async Task MeasureAsync(VirtualList list, FakeWorld world, TimeSpan duration, string path)
    {
        if (list.Handler?.PlatformView is not Gtk.ScrolledWindow scrolled || scrolled.GetFrameClock() is not { } clock)
        {
            world.Start();
            return;
        }

        List<double> frames = [];
        long started = 0;
        int tailMeasures = 0;
        int otherMeasures = 0;
        void OnBefore(Gdk.FrameClock sender, EventArgs args) => started = Stopwatch.GetTimestamp();
        void OnAfter(Gdk.FrameClock sender, EventArgs args)
        {
            if (started != 0)
            {
                frames.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
        }

        // A row that is closed is frozen (AC-24): it may be measured once, when its block closes and its
        // formatting is applied (or, for a row loaded with the thread, when it first comes into range), and
        // never again. A row that already has its height when the stream starts has had that one measure.
        int closingMeasures = 0;
        int closedRowRemeasures = 0;
        HashSet<object> frozen = new(ReferenceEqualityComparer.Instance);
        for (int index = 0; index < (list.Source?.Count ?? 0); index++)
        {
            if (list.HasMeasuredHeight(index))
            {
                frozen.Add(list.Source!.RowAt(index));
            }
        }

        void OnMeasured(int index)
        {
            if (list.Source is not { } source || index >= source.Count)
            {
                return;
            }

            object row = source.RowAt(index);
            if (row is AgentBlockRow { IsClosed: false })
            {
                tailMeasures++;
                return;
            }

            otherMeasures++;
            if (frozen.Add(row))
            {
                closingMeasures++;
            }
            else
            {
                closedRowRemeasures++;
            }
        }

        int rowsBefore = list.Source?.Count ?? 0;
        clock.OnBeforePaint += OnBefore;
        clock.OnAfterPaint += OnAfter;
        list.RowMeasured += OnMeasured;
        world.Start();
        await Task.Delay(duration);
        clock.OnBeforePaint -= OnBefore;
        clock.OnAfterPaint -= OnAfter;
        list.RowMeasured -= OnMeasured;

        Gtk.Adjustment adjustment = scrolled.GetVadjustment()!;
        double[] sorted = [.. frames.Order()];
        double Percentile(double p) => sorted.Length == 0 ? 0 : sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(p * sorted.Length) - 1)];
        using FileStream stream = File.Create(path);
        using Utf8JsonWriter json = new(stream, new JsonWriterOptions { Indented = true });
        json.WriteStartObject();
        json.WriteNumber("seconds", duration.TotalSeconds);
        json.WriteNumber("tokensPerSecond", world.TokensPerSecond);
        json.WriteNumber("frames", sorted.Length);
        json.WriteNumber("frameMsP50", Math.Round(Percentile(0.5), BoxDecimals));
        json.WriteNumber("frameMsP95", Math.Round(Percentile(0.95), BoxDecimals));
        json.WriteNumber("frameMsMax", Math.Round(sorted.Length == 0 ? 0 : sorted[^1], BoxDecimals));
        json.WriteNumber("framesOverBudget", sorted.Count(frame => frame > FrameBudgetMilliseconds));
        json.WriteNumber("rowsAtStart", rowsBefore);
        json.WriteNumber("rowsAtEnd", list.Source?.Count ?? 0);
        // The row of dots is under it.
        bool lastIsOpen = list.Source is { } rows && Enumerable.Range(0, rows.Count).TakeLast(2).Any(index => rows.RowAt(index) is AgentBlockRow { IsClosed: false });
        json.WriteBoolean("lastRowIsOpen", lastIsOpen);
        json.WriteNumber("tailRowMeasures", tailMeasures);
        json.WriteNumber("otherRowMeasures", otherMeasures);
        json.WriteNumber("closingMeasures", closingMeasures);
        json.WriteNumber("closedRowRemeasures", closedRowRemeasures);
        json.WriteNumber("rowViewsRealised", list.RealisedCount);
        json.WriteNumber("rowViewsCreated", list.PooledViews);
        json.WriteBoolean("stickToBottom", list.StickToBottom);
        json.WriteBoolean("atBottom", Math.Abs(adjustment.GetValue() + adjustment.GetPageSize() - adjustment.GetUpper()) < 1.5);
        json.WriteNumber("scrollExtent", Math.Round(adjustment.GetUpper(), 1));
        json.WriteEndObject();
    }

    [LoggerMessage(EventId = 2001, Level = LogLevel.Error, Message = "The fidelity dump could not be written: {Reason}")]
    private static partial void FidelityDumpFailed(ILogger logger, string reason);
}
