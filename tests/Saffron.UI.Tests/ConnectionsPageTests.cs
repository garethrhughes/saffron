using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Settings;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0040: the Connections page in Settings, on a service that answers from memory.</summary>
public sealed class ConnectionsPageTests : IDisposable
{
    private const string Secret = "made-up-value-7c1f";

    private static readonly ConnectionRef Notes = ConnectionRef.User("notes");

    private readonly TestDispatcher _ui = new();
    private readonly TestKeyboard _keyboard = new();
    private readonly FakeConnectionSettings _settings = new(FakeConnectionSettings.State(Row()));
    private readonly FakeWorld _world = new(TimeProvider.System);
    private readonly DialogPresenter _dialogs;
    private readonly RecordingOpener _files = new();
    private readonly List<string> _said = [];
    private readonly List<(ConnectionsFocus Focus, object? Item)> _focus = [];
    private readonly ConnectionsViewModel _page;

    public ConnectionsPageTests()
    {
        _dialogs = new DialogPresenter(_keyboard);
        _page = new ConnectionsViewModel(new ConnectionsServices(_settings, _settings, _world.Threads, _dialogs, _keyboard, _ui, _files));
        _page.Announced += _said.Add;
        _page.FocusAsked += (focus, item) => _focus.Add((focus, item));
    }

    public void Dispose() => _ui.Post(_page.Hide);

    private static ConnectionRow Row(string id = "notes", ConnectionRunState state = ConnectionRunState.Running) =>
        new(ConnectionRef.User(id), "/usr/bin/notes-mcp", ["--stdio", "--vault=home"], state) { CanEditCommand = true, ToolsListed = true };

    private static ConnectionToolRow Tool(string name, ConnectionSwitch choice = ConnectionSwitch.Ask, bool offered = true, string description = "Finds notes.") =>
        new(name, name, offered ? description : string.Empty, choice, offered) { Definition = offered ? "seen-" + name : null };

    private async Task ShowAsync(params ConnectionRow[] rows)
    {
        if (rows.Length > 0)
        {
            _settings.Publish(FakeConnectionSettings.State(rows));
        }

        _ui.Post(_page.Show);
        await _ui.Until(() => _page.IsRead);
    }

    private Task PressAsync(IAsyncRelayCommand command) => _ui.RunAsync(() => command.ExecuteAsync(null));

    private void Press(IRelayCommand command) => _ui.Post(() => command.Execute(null));

    private ConnectionDetailViewModel Detail => _ui.Run(() => _page.Detail!);

    private Task ChooseAsync(int button)
    {
        _ui.Post(() => _dialogs.Choose(button));
        return Task.CompletedTask;
    }

    // --- AC-1, AC-2: the list

    [Theory]
    [InlineData(ConnectionRunState.Running, "Running", StatusMarkKind.Connected)]
    [InlineData(ConnectionRunState.NotRunning, "Not running", StatusMarkKind.Waiting)]
    [InlineData(ConnectionRunState.Starting, "Starting", StatusMarkKind.Working)]
    [InlineData(ConnectionRunState.NeedsValue, "Needs a value", StatusMarkKind.NeedsYou)]
    [InlineData(ConnectionRunState.NeedsAnswer, "Needs your answer", StatusMarkKind.NeedsYou)]
    public async Task A_connection_has_its_state_in_words_and_as_a_mark(ConnectionRunState state, string words, StatusMarkKind mark)
    {
        await ShowAsync(Row(state: state));

        ConnectionListRow row = _ui.Run(() => _page.Groups.Single().Rows.Single());
        (row.Name, row.State, row.Mark, row.Line).ShouldBe(("notes", words, mark, words));
        row.AccessibleName.ShouldBe($"notes, {words}, selected");
        (Detail.State, Detail.Mark).ShouldBe((words, mark));
    }

    [Fact]
    public async Task One_that_cannot_be_used_says_why_in_the_list_and_on_the_page()
    {
        await ShowAsync(Row(state: ConnectionRunState.Failed) with { Problem = "A sentence only its page has.", ShortProblem = "its program wasn't found, or can't be run" });

        // DQ-413, H-S19: the state first, and nothing of the sentence; whole in the tooltip and for a screen reader.
        const string line = "Can't be used: its program wasn't found, or can't be run";
        ConnectionListRow row = _ui.Run(() => _page.Groups.Single().Rows.Single());
        (row.State, row.Line, row.Tooltip, row.Mark).ShouldBe(("Can't be used", line, line, StatusMarkKind.Stopped));
        row.AccessibleName.ShouldBe($"notes, {line}, selected");
        Detail.Reason.ShouldBe("A sentence only its page has.");
    }

    /// <summary>DQ-413: a reason that only repeats the state is left out.</summary>
    [Theory]
    [InlineData(ConnectionRunState.NeedsAnswer, false, "Needs your answer: why")]
    [InlineData(ConnectionRunState.NeedsValue, false, "Needs a value")]
    [InlineData(ConnectionRunState.Failed, true, "Sign in needed")]
    public async Task A_reason_stands_after_the_state_unless_it_only_repeats_it(ConnectionRunState state, bool needsSignIn, string line)
    {
        await ShowAsync(Row(state: state) with { Problem = "Why.", ShortProblem = "why", SignIn = needsSignIn ? new ConnectionSignInRow(ConnectionSignInState.Needed) : null });

        ConnectionListRow row = _ui.Run(() => _page.Groups.Single().Rows.Single());
        (row.Line, row.Tooltip).ShouldBe((line, line == row.State ? string.Empty : line));
    }

    [Fact]
    public async Task Showing_the_page_only_looks_and_hiding_it_stops_that()
    {
        await ShowAsync();
        _ui.Run(() => (_page.Groups.Single().HeadingName, _page.Detail!.Name, _page.ShowsDetail)).ShouldBe(("Yours", "notes", true));

        _settings.Readers.ShouldBe(1);

        TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.ReaderLeft += ended.SetResult;
        _ui.Post(_page.Hide);
        await ended.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        _settings.Readers.ShouldBe(0);
        _settings.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task With_no_connection_the_page_says_so_and_offers_to_add_one()
    {
        _settings.Publish(FakeConnectionSettings.Empty());
        _ui.Run(() => (_page.ShowsWaiting, _page.ShowsNone)).ShouldBe((true, false));

        await ShowAsync();

        _ui.Run(() => (_page.ShowsWaiting, _page.ShowsNone, _page.ShowsDetail, _page.OpenAddCommand.CanExecute(null))).ShouldBe((false, true, false, true));
    }

    [Fact]
    public async Task A_row_opens_its_connection_and_the_choice_outlives_the_next_state()
    {
        await ShowAsync(Row(), Row("web"));

        Press(_ui.Run(() => _page.Groups[0].Rows[1].SelectCommand));
        _settings.PublishRow(Row("web", ConnectionRunState.NotRunning));
        await _ui.Until(() => _page.Detail!.State == "Not running");

        _ui.Run(() => (_page.Detail!.Name, _page.Groups[0].Rows[0].IsSelected, _page.Groups[0].Rows[1].IsSelected)).ShouldBe(("web", false, true));
    }

    [Fact]
    public async Task A_state_that_changes_is_said_to_the_screen_reader()
    {
        await ShowAsync(Row(state: ConnectionRunState.Starting));

        _settings.PublishRow(Row());
        await _ui.Until(() => _page.Detail!.State == "Running");

        _said.ShouldBe(["notes: Running"]);
    }

    [Fact]
    public async Task What_cannot_be_read_is_said()
    {
        _settings.Breaks = true;
        _ui.Post(_page.Show);
        await UntilReadingEndsAsync();

        _ui.Run(() => (_page.HasStopped, _page.HasNotices, _page.ShowsWaiting)).ShouldBe((true, true, false), "with Try again beside it");
        _said.ShouldBe(["Couldn't read your connections."]);
        _settings.Reads.ShouldBe(2);

        _settings.Breaks = false;
        Press(_page.ReadAgainCommand);
        await _ui.Until(() => _page.IsRead);
        _ui.Run(() => (_page.HasStopped, _page.ShowsDetail)).ShouldBe((false, true));
    }

    [Fact]
    public async Task Where_connections_cannot_run_the_page_says_so_and_offers_no_start()
    {
        _settings.Publish(FakeConnectionSettings.State(Row(state: ConnectionRunState.NotRunning)) with { CanRun = false });

        await ShowAsync();

        _ui.Run(() => (_page.CannotRun, _page.Detail!.CanStart, _page.Detail!.StartCommand.CanExecute(null), _page.CanChange)).ShouldBe((true, false, false, true));
    }

    // --- AC-3: Add

    private async Task FillAddAsync(string name = "web", string command = "npx", string arguments = "-y\nweb-mcp@1.2.3\n\n")
    {
        await ShowAsync();
        Press(_page.OpenAddCommand);
        _ui.Post(() => (_page.Add.Name, _page.Add.Command, _page.Add.Arguments) = (name, command, arguments));
    }

    [Fact]
    public async Task Add_gives_the_name_the_command_and_a_line_for_each_argument_and_goes_to_it()
    {
        await FillAddAsync();
        _ui.Run(() => (_page.IsAdding, _page.ShowsDetail, _page.Groups[0].Rows[0].IsSelected)).ShouldBe((true, false, false));

        await PressAsync(_page.Add.SaveCommand);

        _settings.Calls.ShouldBe(["add v0 web npx [-y|web-mcp@1.2.3]"]);
        await _ui.Until(() => _page.Detail!.Name == "web");
        _ui.Run(() => (_page.IsAdding, _page.Detail!.State, _page.HasProblem, _page.Add.Name)).ShouldBe((false, "Starting", false, string.Empty));
        _focus.ShouldBe([(ConnectionsFocus.AddForm, null), (ConnectionsFocus.StartButton, ConnectionRef.User("web"))]);
    }

    [Fact]
    public async Task An_addition_that_is_refused_says_why_and_keeps_what_was_typed()
    {
        await FillAddAsync("Web");
        _settings.Answer(new ConnectionChange(ConnectionChangeOutcome.NotAccepted, "The name Web is not right."));

        await PressAsync(_page.Add.SaveCommand);

        _ui.Run(() => (_page.IsAdding, _page.Problem, _page.Add.Name, _page.Add.Command)).ShouldBe((true, "The name Web is not right.", "Web", "npx"));
        _said.ShouldBe(["The name Web is not right."]);
    }

    [Fact]
    public async Task An_addition_on_a_system_that_starts_nothing_says_so_though_it_was_added()
    {
        await FillAddAsync();
        _settings.Answer(new ConnectionChange(ConnectionChangeOutcome.Done, "Nothing was started.") { Version = "v1" });

        await PressAsync(_page.Add.SaveCommand);

        _ui.Run(() => (_page.IsAdding, _page.Problem)).ShouldBe((false, "Nothing was started."));
    }

    [Theory]
    [InlineData("", "npx", "Enter a name first.")]
    [InlineData("web", " ", "Enter a command first.")]
    public async Task Add_with_a_field_empty_asks_for_it_and_asks_the_engine_nothing(string name, string command, string said)
    {
        await FillAddAsync(name, command);

        await PressAsync(_page.Add.SaveCommand);

        _settings.Calls.ShouldBeEmpty();
        _ui.Run(() => _page.Problem).ShouldBe(said);
    }

    [Fact]
    public async Task Cancelling_an_addition_forgets_it_and_goes_back_to_the_button()
    {
        await FillAddAsync();

        Press(_page.Add.CancelCommand);

        _ui.Run(() => (_page.IsAdding, _page.Add.Name, _page.ShowsDetail)).ShouldBe((false, string.Empty, true));
        _focus[^1].Focus.ShouldBe(ConnectionsFocus.AddButton);
    }

    // --- AC-4, AC-5: Restart and Remove

    [Theory]
    [InlineData(ConnectionRunState.Running, "Restart")]
    [InlineData(ConnectionRunState.Starting, "Restart")]
    [InlineData(ConnectionRunState.NotRunning, "Start")]
    [InlineData(ConnectionRunState.Failed, "Start")]
    public async Task The_button_starts_what_does_not_run_and_restarts_what_does(ConnectionRunState state, string text)
    {
        await ShowAsync(Row(state: state));
        (Detail.StartText, Detail.StartName).ShouldBe((text, text + " notes"));

        await PressAsync(Detail.StartCommand);

        _settings.Calls.ShouldBe(["restart v0 notes ask"]);
        _dialogs.Current.ShouldBeNull();
    }

    [Fact]
    public async Task Restart_with_a_call_running_asks_first_and_then_cuts_it_off()
    {
        await ShowAsync();
        _settings.Answer(new ConnectionChange(ConnectionChangeOutcome.CallsRunning, "A call is running in it, and would be cut off."));

        await PressAsync(Detail.StartCommand);
        _ui.Run(() => _dialogs.Current!.Title).ShouldBe("Restart notes now?");
        _ui.Run(() => (_dialogs.FocusIndex, _page.HasProblem)).ShouldBe((0, false));
        _ui.Run(() => string.Concat(_dialogs.Current!.Body.Select(run => run.Text))).ShouldBe("notes has a call running. Restarting cuts it off, and it may have taken effect already.");
        _settings.Calls.ShouldBe(["restart v0 notes ask"]);

        await ChooseAsync(1);
        await _ui.Until(() => _page.Detail!.State == "Starting");
        _settings.Calls.ShouldBe(["restart v0 notes ask", "restart v0 notes cut"]);
    }

    [Fact]
    public async Task A_restart_that_fails_another_way_says_why()
    {
        await ShowAsync();
        _settings.Answer(new ConnectionChange(ConnectionChangeOutcome.NotAccepted, "Nothing was started."));

        await PressAsync(Detail.StartCommand);

        _ui.Run(() => (_page.Problem, _dialogs.Current)).ShouldBe(("Nothing was started.", null));
    }

    [Theory]
    [InlineData(ConnectionValueState.Missing, false)]
    [InlineData(ConnectionValueState.ForAnotherCommand, false)]
    [InlineData(ConnectionValueState.Unknown, true)]
    public async Task Start_waits_for_the_values_but_can_ask_a_locked_keychain(ConnectionValueState state, bool can)
    {
        await ShowAsync(Row(state: ConnectionRunState.NeedsValue) with { Values = [new ConnectionValueRow("TOKEN", state)] });

        (Detail.CanStart, Detail.StartCommand.CanExecute(null)).ShouldBe((can, can));
    }

    [Fact]
    public async Task Remove_asks_with_cancel_chosen_and_cancel_changes_nothing()
    {
        await ShowAsync(Row() with { CallsRunning = 1 });

        Task removed = PressAsync(Detail.RemoveCommand);
        DialogRequest asked = _ui.Run(() => _dialogs.Current!);
        (asked.Title, asked.FocusedButton, asked.CancelButton, asked.Warnings.Count).ShouldBe(("Remove notes?", 0, 0, 1));
        string.Concat(asked.Body.Select(run => run.Text)).ShouldBe("notes goes out of your connections file. Its server ends, and its values are deleted from your keychain. This can't be undone.");
        asked.Warnings[0][0].Text.ShouldBe("A call is running in it now and is cut off.");
        await ChooseAsync(0);
        await removed;

        _settings.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Remove_takes_it_away_and_the_page_goes_to_another()
    {
        await ShowAsync(Row(), Row("web"));

        Task removed = PressAsync(Detail.RemoveCommand);
        await ChooseAsync(1);
        await removed;

        _settings.Calls.ShouldBe(["remove v0 notes"]);
        await _ui.Until(() => _page.Detail!.Name == "web");
        _focus[^1].Focus.ShouldBe(ConnectionsFocus.AddButton);
    }

    [Fact]
    public async Task A_value_that_could_not_be_deleted_is_said_and_offered_again()
    {
        await ShowAsync();
        _settings.Answer(new ConnectionChange(ConnectionChangeOutcome.ValueNotDeleted, "The keychain didn't delete a value, so it is still there.") { Version = "v1" });
        Task removed = PressAsync(Detail.RemoveCommand);
        await ChooseAsync(1);
        await removed;
        _ui.Run(() => _page.Problem).ShouldBe("The keychain didn't delete a value, so it is still there.");

        ConnectionsState left = FakeConnectionSettings.Empty();
        _settings.Publish(left with { Groups = [left.Groups[0] with { Version = "v1" }], Leftovers = [new ConnectionLeftover(Notes, "TOKEN")] });
        await _ui.Until(() => _page.HasLeftovers);
        ConnectionLeftoverRow row = _ui.Run(() => _page.Leftovers.Single());
        (row.Text, row.DeleteName).ShouldBe(("notes: TOKEN", "Delete the kept value TOKEN of notes"));

        Task deleted = PressAsync(row.DeleteCommand);
        await ChooseAsync(1);
        await deleted;
        _settings.Calls[^1].ShouldBe("delete notes TOKEN");
        await _ui.Until(() => !_page.HasLeftovers);
    }

    // --- AC-6, AC-7, AC-30: tools

    [Fact]
    public async Task Tools_are_listed_with_their_switches_and_one_the_server_lacks_says_so()
    {
        await ShowAsync(Row() with { Tools = [Tool("search", ConnectionSwitch.Allow), Tool("gone", ConnectionSwitch.Off, offered: false), Tool("mute", description: "")] });

        _ui.Run(() => _page.Detail!.Tools.Select(tool => (tool.Name, tool.Choice, tool.Description, tool.Note)).ToArray()).ShouldBe(
        [
            ("search", ConnectionSwitch.Allow, "Finds notes.", string.Empty),
            ("gone", ConnectionSwitch.Off, string.Empty, "The server doesn't offer this tool now."),
            ("mute", ConnectionSwitch.Ask, string.Empty, "The server doesn't describe it."),
        ]);
        (Detail.ShowsFromOutside, Detail.ShowsToolsNote).ShouldBe((true, false));
    }

    [Theory]
    [InlineData(false, 0, false, "The tools are listed once it has started.")]
    [InlineData(true, 0, false, "It offers no tools.")]
    [InlineData(true, 1, false, "1 more tool can't be used and isn't listed.")]
    [InlineData(true, 3, true, "3 more tools can't be used and aren't listed. It has more tools than Saffron lists.")]
    public async Task What_is_not_in_the_list_of_tools_is_said(bool listed, int leftOut, bool more, string note)
    {
        await ShowAsync(Row() with { ToolsListed = listed, ToolsLeftOut = leftOut, HasMoreTools = more });

        Detail.ToolsNote.ShouldBe(note);
    }

    [Fact]
    public async Task A_switch_gives_back_the_tool_as_the_page_showed_it()
    {
        await ShowAsync(Row() with { Tools = [new ConnectionToolRow("se\u200Barch", "se[U+200B]arch", "Finds.", ConnectionSwitch.Ask, true) { Definition = "seen" }] });
        ConnectionToolLine tool = _ui.Run(() => _page.Detail!.Tools.Single());
        (tool.Name, tool.AskName, tool.AllowName).ShouldBe(("se[U+200B]arch", "se[U+200B]arch: Ask me, selected", "se[U+200B]arch: Allow"));

        await PressAsync(tool.OffCommand);

        _settings.Calls.ShouldBe(["tool v0 notes se\u200Barch Off"]);
        _settings.Definition.ShouldBe("seen");
        _ui.Run(() => (tool.IsOff, tool.IsAsk, tool.OffName)).ShouldBe((true, false, "se[U+200B]arch: Off, selected"));
    }

    [Fact]
    public async Task The_first_allow_says_once_what_it_means()
    {
        await ShowAsync(Row() with { Tools = [Tool("search"), Tool("write")] });
        ConnectionToolLine[] tools = _ui.Run(() => _page.Detail!.Tools.ToArray());

        await PressAsync(tools[0].AllowCommand);
        await PressAsync(tools[1].AllowCommand);

        _said.ShouldBe([ConnectionSentences.AllowMeans]);
        ConnectionSentences.ToolsFromOutside.ShouldEndWith(ConnectionSentences.AllowMeans);
        ConnectionSentences.AllowMeans.ShouldContain("without asking you");
        ConnectionSentences.AllowMeans.ShouldContain("writes files, runs commands or sends things");
    }

    [Fact]
    public async Task A_switch_that_was_not_set_goes_back_and_says_so()
    {
        await ShowAsync(Row() with { Tools = [Tool("search")] });
        ConnectionToolLine tool = _ui.Run(() => _page.Detail!.Tools.Single());
        _settings.Answer(new ConnectionChange(ConnectionChangeOutcome.NotWritten, "The connections file couldn't be written."));

        await PressAsync(tool.AllowCommand);

        _ui.Run(() => (tool.IsAsk, _page.Problem)).ShouldBe((true, "The connections file couldn't be written."));
    }

    [Fact]
    public async Task Two_presses_before_an_answer_go_in_order_each_with_the_version_the_one_before_made()
    {
        await ShowAsync(Row() with { Tools = [Tool("search"), Tool("write")] });
        ConnectionToolLine[] tools = _ui.Run(() => _page.Detail!.Tools.ToArray());
        TaskCompletionSource<ConnectionChange> held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.Answer(() => held.Task);
        _settings.Answer(ConnectionChange.Done with { Version = "v2" });

        Task first = PressAsync(tools[0].OffCommand);
        Task second = PressAsync(tools[1].AllowCommand);
        _ui.Run(() => (tools[0].IsOff, tools[1].IsAllow)).ShouldBe((true, true));
        held.SetResult(ConnectionChange.Done with { Version = "v1" });
        await Task.WhenAll(first, second);

        _settings.Calls.ShouldBe(["tool v0 notes search Off", "tool v1 notes write Allow"]);
    }

    [Fact]
    public async Task A_state_from_before_the_change_does_not_take_it_back()
    {
        await ShowAsync(Row() with { Tools = [Tool("search")] });
        ConnectionToolLine tool = _ui.Run(() => _page.Detail!.Tools.Single());
        _settings.Answer(ConnectionChange.Done with { Version = "v1" });
        await PressAsync(tool.OffCommand);

        int posts = _ui.Run(() => _ui.Posts);
        _settings.Publish();
        await _ui.Until(() => _ui.Posts > posts);

        _ui.Run(() => tool.IsOff).ShouldBeTrue();
        await PressAsync(tool.AskCommand);
        _settings.Calls[^1].ShouldBe("tool v1 notes search Ask");
    }

    [Fact]
    public async Task A_file_that_changed_is_shown_as_it_is_and_the_next_press_goes_with_that()
    {
        await ShowAsync(Row() with { Tools = [Tool("search")] });
        ConnectionToolLine tool = _ui.Run(() => _page.Detail!.Tools.Single());
        _settings.Answer(ConnectionChange.Done with { Version = "v1" });
        await PressAsync(tool.OffCommand);

        // Another program put back the file of v0, which the page took for a late state.
        _settings.Publish();
        await _ui.Until(() => _ui.Posts > 0);
        _settings.Answer(new ConnectionChange(ConnectionChangeOutcome.FileChanged, "The connections file has changed. Look at it again."));
        await PressAsync(tool.AllowCommand);

        _ui.Run(() => _page.Problem).ShouldBe("The connections file changed after it was shown, so nothing was done. This is how it is now.");
        await _ui.Until(() => tool.IsAsk);
        await PressAsync(tool.AllowCommand);
        _settings.Calls[^1].ShouldBe("tool v0 notes search Allow");
        _ui.Run(() => _page.HasProblem).ShouldBeFalse();
    }

    [Fact]
    public async Task A_long_description_is_folded_with_how_long_it_is_and_opens_whole()
    {
        string words = string.Join(' ', Enumerable.Repeat("words", 60));
        await ShowAsync(Row() with { Tools = [Tool("search", description: words)] });
        ConnectionToolLine tool = _ui.Run(() => _page.Detail!.Tools.Single());
        (tool.IsLong, tool.FoldText).ShouldBe((true, "Show all 359 characters"));
        tool.Description.ShouldEndWith("…");
        tool.Description.Length.ShouldBeLessThanOrEqualTo(ConnectionToolLine.FoldedCharacters + 1);

        Press(tool.ToggleFoldCommand);

        (tool.Description, tool.FoldText, tool.FoldName).ShouldBe((words, "Show less", "Show less of the description of search"));
    }

    // --- AC-8: agents

    [Fact]
    public async Task The_list_of_agents_says_where_each_comes_from_and_has_the_assistant_and_no_workflow_or_project_agent()
    {
        _world.Threads.Agents =
        [
            new AgentChoice("assistant", "Saffron's own assistant", AgentOrigin.BuiltIn, null),
            new AgentChoice("local", "The project's", AgentOrigin.Project, null),
            new AgentChoice("researcher", "Reads", AgentOrigin.EveryProject, null),
            new AgentChoice("broken", null, AgentOrigin.EveryProject, "It has no description."),
            new AgentChoice("developer", "Builds", AgentOrigin.Saffron, null),
            new AgentChoice("build", "Steps", AgentOrigin.Saffron, null) { Kind = AgentChoiceKind.Workflow },
        ];
        await ShowAsync(Row() with { Agents = [ConnectionAgentRef.Assistant] });

        await PressAsync(Detail.ToggleAgentMenuCommand);

        _ui.Run(() => _page.Detail!.AgentMenu.Shown.Select(item => (item.Label, item.Trailing, item.IsCurrent, item.IsEnabled)).ToArray()).ShouldBe(
        [
            ("Built in", string.Empty, false, true),
            ("assistant", string.Empty, true, true),
            ("developer", string.Empty, false, true),
            ("Every project", string.Empty, false, true),
            ("researcher", string.Empty, false, true),
            ("broken", string.Empty, false, false),
        ]);
    }

    [Theory]
    [InlineData(AgentOrigin.BuiltIn, "assistant", "Assistant:")]
    [InlineData(AgentOrigin.EveryProject, "researcher", "Home:researcher")]
    [InlineData(AgentOrigin.Saffron, "developer", "Saffron:developer")]
    public async Task Choosing_an_agent_gives_it_the_connection_and_its_chip_takes_it_back(AgentOrigin origin, string name, string agent)
    {
        _world.Threads.Agents = [new AgentChoice(name, null, origin, null)];
        await ShowAsync();
        Detail.HasNoAgents.ShouldBeTrue();
        await PressAsync(Detail.ToggleAgentMenuCommand);

        _ui.Post(() => _page.Detail!.AgentMenu.Shown[1].Command!.Execute(null));
        await _ui.Until(() => _page.Detail!.Agents.Count == 1);

        _settings.Calls.ShouldBe([$"agent v0 notes {agent} give"]);
        _ui.Run(() => (_page.Detail!.IsAgentMenuOpen, _page.Detail!.HasNoAgents)).ShouldBe((false, false));
        ConnectionAgentChip chip = _ui.Run(() => _page.Detail!.Agents.Single());
        (chip.Name, chip.HasOrigin).ShouldBe((name, origin == AgentOrigin.Saffron));
        chip.RemoveName.ShouldStartWith($"Take notes away from {name}, ");

        await PressAsync(chip.RemoveCommand);
        _settings.Calls[^1].ShouldBe($"agent v1 notes {agent} take");
    }

    [Fact]
    public void An_origin_nobody_placed_is_not_guessed()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => ConnectionSentences.AgentOf((AgentOrigin)99, "x", null));
        Enum.GetValues<AgentOrigin>().Select(origin => ConnectionSentences.AgentOf(origin, "x", "p1")?.Root).ShouldBe(
            [ConnectionAgentRoot.Assistant, ConnectionAgentRoot.Project, ConnectionAgentRoot.Home, ConnectionAgentRoot.Saffron]);
    }

    [Fact]
    public async Task Escape_closes_the_list_of_agents_and_focus_goes_back_to_its_button()
    {
        await ShowAsync();
        await PressAsync(Detail.ToggleAgentMenuCommand);

        _ui.Run(() => _keyboard.Press(new KeyChord(KeyModifiers.None, KeyNames.Escape))).ShouldBeTrue();

        _ui.Run(() => _page.Detail!.IsAgentMenuOpen).ShouldBeFalse();
        _focus[^1].Focus.ShouldBe(ConnectionsFocus.AgentChip);
        _keyboard.Listening(new KeyChord(KeyModifiers.None, KeyNames.Escape)).ShouldBe(0);
    }

    // --- AC-29: the command and the folders

    [Fact]
    public async Task Another_command_is_saved_with_its_arguments_and_kept_values_wait_for_the_users_word()
    {
        await ShowAsync(Row() with { Values = [new ConnectionValueRow("TOKEN", ConnectionValueState.Kept)] });
        (Detail.IsCommandChanged, Detail.SaveCommandCommand.CanExecute(null)).ShouldBe((false, false));

        _ui.Post(() => _page.Detail!.ArgumentsText = "--stdio\n--vault=work\n");
        Detail.IsCommandChanged.ShouldBeTrue();
        await PressAsync(Detail.SaveCommandCommand);

        _settings.Calls.ShouldBe(["command v0 notes /usr/bin/notes-mcp [--stdio|--vault=work]"]);
        await _ui.Until(() => _page.Detail!.OffersKeptValues);
        (Detail.IsCommandChanged, Detail.Values.Single().State).ShouldBe((false, "kept, but entered for another command"));

        await PressAsync(Detail.UseKeptValuesCommand);
        _settings.Calls[^1].ShouldBe("use kept v1 notes");
        await _ui.Until(() => !_page.Detail!.OffersKeptValues);
    }

    [Fact]
    public async Task A_command_that_changed_in_the_file_takes_the_place_of_one_being_typed_and_says_so()
    {
        await ShowAsync();
        _ui.Post(() => _page.Detail!.CommandText = "/usr/bin/mine");

        _settings.PublishRow(Row() with { Arguments = ["--other"] });
        await _ui.Until(() => _page.HasProblem);

        (Detail.CommandText, Detail.ArgumentsText, _page.Problem).ShouldBe(("/usr/bin/notes-mcp", "--other", "The command was changed in the file. This is how it is now."));
    }

    [Fact]
    public async Task What_is_typed_stays_while_the_state_goes_on()
    {
        await ShowAsync(Row(state: ConnectionRunState.Starting));
        _ui.Post(() => _page.Detail!.CommandText = "/usr/bin/mine");

        _settings.PublishRow(Row());
        await _ui.Until(() => _page.Detail!.State == "Running");

        (Detail.CommandText, Detail.IsCommandChanged).ShouldBe(("/usr/bin/mine", true));
        Press(Detail.CancelCommandCommand);
        (Detail.CommandText, Detail.IsCommandChanged).ShouldBe(("/usr/bin/notes-mcp", false));
    }

    [Theory]
    [InlineData(false, "--a")]
    [InlineData(true, "")]
    [InlineData(true, " ")]
    public async Task A_command_the_page_cannot_give_back_as_it_is_is_changed_in_the_file(bool can, string argument)
    {
        await ShowAsync(Row() with { CanEditCommand = can, Arguments = [argument] });

        (Detail.CanEditCommand, Detail.HoldsCommand, Detail.CommandLines).ShouldBe((false, true, "/usr/bin/notes-mcp\n" + argument));
    }

    [Fact]
    public async Task A_folder_it_was_refused_for_is_allowed_by_its_path_and_taken_back()
    {
        ConnectionFolder folder = new("/home/me/pro\u200Bject", "/home/me/pro[U+200B]ject");
        await ShowAsync(Row(state: ConnectionRunState.NeedsAnswer) with { FoldersToAllow = [folder] });
        (Detail.IsRefusedFolder, Detail.CanStart).ShouldBe((true, false));
        ConnectionFolderRow row = _ui.Run(() => _page.Detail!.FoldersToAllow.Single());
        (row.Path, row.ActionName).ShouldBe(("/home/me/pro[U+200B]ject", "Allow this folder /home/me/pro[U+200B]ject"));

        await PressAsync(row.ActCommand);
        _settings.Calls.ShouldBe(["allow v0 notes /home/me/pro\u200Bject"]);
        await _ui.Until(() => _page.Detail!.AllowedFolders.Count == 1);

        await PressAsync(_ui.Run(() => _page.Detail!.AllowedFolders.Single().ActCommand));
        _settings.Calls[^1].ShouldBe("take back v1 notes /home/me/pro\u200Bject");
    }

    [Theory]
    [InlineData("folder_may_be_code")]
    [InlineData("agents_can_change")]
    public async Task For_a_folder_that_may_be_code_nothing_is_offered(string code)
    {
        await ShowAsync(Row(state: ConnectionRunState.Failed) with { Problem = "It would run code from there.", ProblemCode = code });

        (Detail.IsRefusedFolder || Detail.HasAllowedFolders, Detail.Reason).ShouldBe((false, "It would run code from there."));
    }

    // --- AC-12 to AC-15: values

    [Fact]
    public async Task A_new_value_is_handed_over_once_and_its_field_is_empty_from_then_on()
    {
        await ShowAsync();
        Press(Detail.AddValueCommand);
        ConnectionValueEntry entry = Detail.ValueEntry!;
        (entry.AsksName, entry.Reach).ShouldBe((true, ConnectionWords.ValueReach));
        _focus[^1].ShouldBe((ConnectionsFocus.ValueField, entry));
        _ui.Post(() => (entry.NameText, entry.ValueText) = (" TOKEN ", Secret));
        TaskCompletionSource<ConnectionChange> held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.Answer(() => held.Task);

        Task saved = PressAsync(entry.SaveCommand);

        _ui.Run(() => entry.ValueText).ShouldBeEmpty();
        held.SetResult(ConnectionChange.Done with { Version = "v1" });
        await saved;
        _settings.Calls.ShouldBe(["save v0 notes TOKEN"]);
        _settings.Saved!.Reveal().ShouldBe(Secret);
        Detail.IsEnteringValue.ShouldBeFalse();
        _focus[^1].Focus.ShouldBe(ConnectionsFocus.Value);
    }

    [Fact]
    public async Task A_value_that_was_not_kept_is_said_and_has_to_be_entered_again()
    {
        await ShowAsync(Row() with { Values = [new ConnectionValueRow("TOKEN", ConnectionValueState.Kept)] });
        ConnectionValueLine line = _ui.Run(() => _page.Detail!.Values.Single());
        (line.State, line.EnterText, line.DropText, line.EnterName).ShouldBe(("value kept in your system keychain", "Replace", "Delete", "Replace the value of TOKEN for notes"));
        Press(line.EnterCommand);
        ConnectionValueEntry entry = Detail.ValueEntry!;
        (entry.Replaces, entry.AsksName, entry.Title).ShouldBe((true, false, "Replace TOKEN"));
        _ui.Post(() => entry.ValueText = Secret);
        _settings.Answer(new ConnectionChange(ConnectionChangeOutcome.ValueNotKept, "The keychain didn't take the value, so it isn't kept.", SecretStoreProblem.Locked));

        await PressAsync(entry.SaveCommand);

        _ui.Run(() => (_page.Problem, entry.ValueText, _page.Detail!.IsEnteringValue)).ShouldBe(
            ("The keychain didn't take the value, so it isn't kept. For your safety the field was emptied: enter the value again.", string.Empty, true));
        _said.Count(said => said != ConnectionWords.ValueReach).ShouldBe(1);
    }

    [Fact]
    public async Task What_was_typed_as_a_value_is_gone_when_its_entry_the_connection_or_the_page_is_left()
    {
        await ShowAsync(Row(), Row("web"));

        foreach (Action leave in (Action[])[() => _page.Detail!.ValueEntry!.CancelCommand.Execute(null), () => _page.Groups[0].Rows[1].SelectCommand.Execute(null), () => _page.OpenAddCommand.Execute(null), _page.Hide])
        {
            _ui.Post(() => _page.Groups[0].Rows[0].SelectCommand.Execute(null));
            Press(Detail.AddValueCommand);
            ConnectionValueEntry entry = Detail.ValueEntry!;
            _ui.Post(() => entry.ValueText = Secret);

            _ui.Post(leave);

            _ui.Run(() => (entry.ValueText, _page.Detail!.ValueEntry)).ShouldBe((string.Empty, null));
        }
    }

    [Fact]
    public async Task No_value_or_an_empty_name_is_asked_for_and_nothing_is_handed_over()
    {
        await ShowAsync();
        Press(Detail.AddValueCommand);
        ConnectionValueEntry entry = Detail.ValueEntry!;

        await PressAsync(entry.SaveCommand);
        _ui.Run(() => _page.Problem).ShouldBe("Enter the variable's name first.");
        _ui.Post(() => entry.NameText = "TOKEN");
        await PressAsync(entry.SaveCommand);
        _ui.Run(() => _page.Problem).ShouldBe("Enter a value first.");

        _settings.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Delete_asks_and_a_name_without_a_value_can_be_removed()
    {
        await ShowAsync(Row() with { Values = [new ConnectionValueRow("TOKEN", ConnectionValueState.Kept)] });

        Task deleted = PressAsync(_ui.Run(() => _page.Detail!.Values.Single().DropCommand));
        _ui.Run(() => _dialogs.Current!.Title).ShouldBe("Delete this value?");
        _ui.Run(() => string.Concat(_dialogs.Current!.Body.Select(run => run.Text))).ShouldBe("TOKEN is deleted from your keychain. A server that has it ends at once, with any call that runs in it.");
        _settings.Calls.ShouldBeEmpty();
        await ChooseAsync(1);
        await deleted;
        _settings.Calls.ShouldBe(["delete notes TOKEN"]);
        await _ui.Until(() => _page.Detail!.Values.Single().State == "no value yet");
        ConnectionValueLine line = _ui.Run(() => _page.Detail!.Values.Single());
        (line.EnterText, line.DropText, line.DropName).ShouldBe(("Enter a value", "Remove", "Remove TOKEN from notes"));

        await PressAsync(line.DropCommand);
        _settings.Calls[^1].ShouldBe("remove name v0 notes TOKEN");
        await _ui.Until(() => _page.Detail!.HasNoValues);
    }

    [Theory]
    [InlineData(SecretStoreProblem.Locked, "Unlock", true)]
    [InlineData(SecretStoreProblem.NoProvider, "Try again", true)]
    [InlineData(SecretStoreProblem.NotSupportedOnThisPlatform, "Try again", false)]
    public async Task A_keychain_that_cannot_be_asked_is_said_and_only_a_press_may_prompt(SecretStoreProblem problem, string button, bool shows)
    {
        _settings.Publish(_settings.Current with { Keychain = problem });
        await ShowAsync();
        _ui.Run(() => (_page.HasKeychainProblem, _page.KeychainButton, _page.ShowsKeychainButton)).ShouldBe((true, button, shows));
        _settings.Calls.ShouldBeEmpty();

        await PressAsync(_page.LookAgainCommand);

        _settings.Calls.ShouldBe(["look prompt"]);
    }

    // --- AC-9, AC-10: the file

    [Fact]
    public async Task A_file_with_a_mistake_is_named_with_its_line_and_opened_and_nothing_can_be_changed()
    {
        ConnectionsState state = FakeConnectionSettings.State(Row());
        _settings.Publish(state with { Groups = [state.Groups[0] with { Problems = [new ConnectionFileProblem("web", 12, "It has no command.")] }] });
        await ShowAsync();

        _ui.Run(() => (_page.HasFileProblems, _page.CanChange, _page.OpenAddCommand.CanExecute(null), _page.FileProblems.Single().Text)).ShouldBe(
            (true, false, false, "~/.saffron/connections.yml, line 12, web: It has no command."));

        await PressAsync(_page.OpenFileCommand);
        _files.Opened.ShouldBe(["/home/me/.saffron/connections.yml"]);
        _ui.Run(() => _page.HasProblem).ShouldBeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_file_that_cannot_be_opened_is_named_with_where_it_is(bool hasOpener)
    {
        _files.Opens = false;
        ConnectionsViewModel page = new(new ConnectionsServices(_settings, _settings, _world.Threads, _dialogs, _keyboard, _ui, hasOpener ? _files : null));
        _ui.Post(page.Show);
        await _ui.Until(() => page.IsRead);

        await PressAsync(page.OpenFileCommand);

        _ui.Run(() => page.Problem).ShouldBe("Saffron couldn't open the file. It is /home/me/.saffron/connections.yml");
        _ui.Post(page.Hide);
    }

    [Theory]
    [InlineData(ConnectionChangeOutcome.FormNotChangeable, true)]
    [InlineData(ConnectionChangeOutcome.FileHasProblem, true)]
    [InlineData(ConnectionChangeOutcome.NotWritten, false)]
    public async Task What_has_to_be_changed_in_the_file_offers_it(ConnectionChangeOutcome outcome, bool offers)
    {
        await ShowAsync(Row() with { Tools = [Tool("search")] });
        _settings.Answer(new ConnectionChange(outcome, "Not so.") { Line = 4 });

        await PressAsync(_ui.Run(() => _page.Detail!.Tools.Single().OffCommand));

        _ui.Run(() => (_page.Problem, _page.ProblemIsInFile)).ShouldBe(("Line 4: Not so.", offers));
    }

    [Fact]
    public async Task An_engine_that_throws_is_a_sentence_and_the_next_press_still_goes()
    {
        await ShowAsync(Row() with { Tools = [Tool("search")] });
        _settings.Answer(() => Task.FromException<ConnectionChange>(new InvalidOperationException(Secret)));
        ConnectionToolLine tool = _ui.Run(() => _page.Detail!.Tools.Single());

        await PressAsync(tool.OffCommand);
        _ui.Run(() => (_page.Problem, tool.IsAsk)).ShouldBe(("That couldn't be done.", true));
        await PressAsync(tool.OffCommand);

        _ui.Run(() => (_page.HasProblem, tool.IsOff)).ShouldBe((false, true));
    }

    // --- in Settings

    [Fact]
    public async Task Settings_opens_the_page_and_leaving_it_stops_it()
    {
        SettingsViewModel settings = new(new ProviderDirectory(_world.Providers, _ui), connections: _page);
        _ui.Run(() => settings.IsBuilt).ShouldBeTrue();

        _ui.Post(() => settings.Select("Connections"));
        await _ui.Until(() => _page.IsRead);
        _ui.Run(() => (settings.IsConnections, settings.IsBuilt, settings.IsProviders)).ShouldBe((true, true, false));
        Press(Detail.AddValueCommand);
        ConnectionValueEntry entry = Detail.ValueEntry!;
        _ui.Post(() => entry.ValueText = Secret);

        _ui.Post(settings.Leave);
        _ui.Run(() => entry.ValueText).ShouldBeEmpty();
        settings.Detach();
    }

    [Fact]
    public void Without_the_page_the_section_is_not_built()
    {
        SettingsViewModel settings = new(new ProviderDirectory(_world.Providers, _ui));

        _ui.Post(() => settings.Select("Connections"));

        _ui.Run(() => (settings.IsConnections, settings.IsBuilt)).ShouldBe((false, false));
        settings.Detach();
    }

    // --- a press while the one before it is being done

    /// <summary>A button that goes dead under the keyboard's focus loses it, so each stays enabled and a second press is the same press.</summary>
    [Fact]
    public async Task A_second_press_while_the_first_is_done_asks_nothing_more_and_no_button_goes_dead()
    {
        await ShowAsync(Row() with { Tools = [Tool("find")] });
        ConnectionToolLine line = _ui.Run(() => Detail.Tools.Single());
        TaskCompletionSource<ConnectionChange> held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.Answer(() => held.Task);

        Task first = PressAsync(Detail.StartCommand);
        Task second = PressAsync(Detail.StartCommand);
        Task tool = PressAsync(line.AllowCommand);

        _ui.Run(() => Detail.StartCommand.CanExecute(null) && line.AllowCommand.CanExecute(null)).ShouldBeTrue();
        held.SetResult(ConnectionChange.Done);
        await Task.WhenAll(first, second, tool);
        _settings.Calls.ShouldBe(["restart v0 notes ask", "tool v0 notes find Allow"]);
    }

    [Fact]
    public async Task A_form_sent_twice_adds_once()
    {
        await ShowAsync(Row());
        Press(_page.OpenAddCommand);
        _ui.Post(() => (_page.Add.Name, _page.Add.Command) = ("mail", "/usr/bin/mail-mcp"));

        // The engine answers once both presses are made: a form that was added is empty, and a press of it then is another matter.
        TaskCompletionSource<ConnectionChange> held = HoldAnswer();
        Task first = PressAsync(_page.Add.SaveCommand);
        await UntilAskedAsync();
        Task second = PressAsync(_page.Add.SaveCommand);
        held.SetResult(ConnectionChange.Done);
        await Task.WhenAll(first, second);

        _settings.Calls.ShouldBe(["add v0 mail /usr/bin/mail-mcp []"]);
        _ui.Run(() => (_page.Problem, _page.IsAdding)).ShouldBe((string.Empty, false));
    }

    // --- a press that waits, and a file another program changes meanwhile

    private static ConnectionRow Busy => Row() with
    {
        Tools = [Tool("search")],
        Agents = [ConnectionAgentRef.Assistant],
        Values = [new ConnectionValueRow("TOKEN", ConnectionValueState.ForAnotherCommand)],
        FoldersToAllow = [new ConnectionFolder("/home/me/code", "/home/me/code")],
        AllowedFolders = [new ConnectionFolder("/home/me/other", "/home/me/other")],
    };

    private async Task<Task> PressAsync(string what)
    {
        ConnectionDetailViewModel detail = Detail;
        switch (what)
        {
            case "a value":
                Press(detail.Values.Single().EnterCommand);
                _ui.Post(() => detail.ValueEntry!.ValueText = Secret);
                return PressAsync(detail.ValueEntry!.SaveCommand);
            case "the kept values":
                return PressAsync(detail.UseKeptValuesCommand);
            case "a command":
                _ui.Post(() => detail.CommandText = "/usr/bin/mine");
                return PressAsync(detail.SaveCommandCommand);
            case "a folder":
                return PressAsync(detail.FoldersToAllow.Single().ActCommand);
            case "a folder back":
                return PressAsync(detail.AllowedFolders.Single().ActCommand);
            case "a tool":
                return PressAsync(detail.Tools.Single().AllowCommand);
            case "an agent":
                return PressAsync(detail.Agents.Single().RemoveCommand);
            case "Remove":
                Task removed = PressAsync(detail.RemoveCommand);
                await ChooseAsync(1);
                return removed;
            default:
                throw new ArgumentOutOfRangeException(nameof(what), what, "Not a press.");
        }
    }

    public static TheoryData<string> Presses => ["a value", "the kept values", "a command", "a folder", "a folder back", "a tool", "an agent", "Remove"];

    /// <summary>The engine's next answer, given when the test says so.</summary>
    private TaskCompletionSource<ConnectionChange> HoldAnswer()
    {
        TaskCompletionSource<ConnectionChange> held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.Answer(() =>
        {
            asked.SetResult();
            return held.Task;
        });
        _asked = asked.Task;
        return held;
    }

    private Task _asked = Task.CompletedTask;

    /// <summary>The engine has the change whose answer was held last: what comes now comes while it is being made.</summary>
    private Task UntilAskedAsync() => _asked.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

    /// <summary>Holds the engine at a Restart, with the press waiting behind it.</summary>
    private async Task<(Task Pressed, TaskCompletionSource<ConnectionChange> Restart)> WaitBehindRestartAsync(string press)
    {
        await ShowAsync(Busy);
        TaskCompletionSource<ConnectionChange> held = HoldAnswer();
        _ = PressAsync(Detail.StartCommand);
        await UntilAskedAsync();
        return (await PressAsync(press), held);
    }

    [Theory]
    [MemberData(nameof(Presses))]
    public async Task A_press_that_waited_goes_with_the_version_the_user_saw_when_another_program_changed_the_file(string press)
    {
        (Task pressed, TaskCompletionSource<ConnectionChange> restart) = await WaitBehindRestartAsync(press);

        ConnectionsState state = FakeConnectionSettings.State(Busy, Row("web"));
        _settings.Publish(state with { Groups = [state.Groups[0] with { Version = "v9" }] });
        await _ui.Until(() => _page.Groups[0].Rows.Count == 2);
        restart.SetResult(ConnectionChange.Done);
        await pressed;

        _settings.Calls.Count.ShouldBe(2);
        _settings.Calls[1].ShouldContain(" v0 ");
        _ui.Run(() => _page.Problem).ShouldStartWith("The connections file changed after it was shown, so nothing was done.");
        _settings.Current.Groups[0].Version.ShouldBe("v9");
    }

    [Theory]
    [MemberData(nameof(Presses))]
    public async Task A_press_that_waited_is_not_asked_for_when_the_connection_runs_another_command_by_then(string press)
    {
        (Task pressed, TaskCompletionSource<ConnectionChange> restart) = await WaitBehindRestartAsync(press);

        // The version stays, so that only the command tells.
        _settings.PublishRow(Busy with { Command = "/usr/bin/other" });
        await _ui.Until(() => _page.Detail!.Row.Command == "/usr/bin/other");
        restart.SetResult(ConnectionChange.Done);
        await pressed;

        _settings.Calls.ShouldBe(["restart v0 notes ask"]);
        _ui.Run(() => _page.Problem).ShouldStartWith("The connections file changed after it was shown, so nothing was done.");
    }

    [Fact]
    public async Task What_was_asked_in_a_dialog_is_for_the_connection_as_it_was_when_it_asked()
    {
        await ShowAsync(Row());
        Task removed = PressAsync(Detail.RemoveCommand);

        _settings.PublishRow(Row() with { Arguments = ["--other"] });
        await _ui.Until(() => _page.Detail!.Row.Arguments.Count == 1);
        await ChooseAsync(1);
        await removed;

        _settings.Calls.ShouldBeEmpty();
        _ui.Run(() => _page.Problem).ShouldStartWith("The connections file changed");
    }

    [Fact]
    public async Task A_restart_that_waited_does_not_start_a_command_nobody_saw()
    {
        await ShowAsync(Busy with { FoldersToAllow = [] });
        TaskCompletionSource<ConnectionChange> held = HoldAnswer();
        Task tool = await PressAsync("a tool");
        Task restart = PressAsync(Detail.StartCommand);
        await UntilAskedAsync();

        _settings.PublishRow(Busy with { Command = "/usr/bin/other" });
        await _ui.Until(() => _page.Detail!.Row.Command == "/usr/bin/other");
        held.SetResult(ConnectionChange.Done with { Version = "v1" });
        await Task.WhenAll(tool, restart);

        _settings.Calls.ShouldBe(["tool v0 notes search Allow"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_waits_behind_the_users_own_new_command_goes_on_with_it(bool stateFirst)
    {
        await ShowAsync(Busy);
        TaskCompletionSource<ConnectionChange> held = HoldAnswer();
        Task command = await PressAsync("a command");
        Task tool = await PressAsync("a tool");
        Task restart = PressAsync(Detail.StartCommand);

        await UntilAskedAsync();
        if (stateFirst)
        {
            ConnectionsState state = FakeConnectionSettings.State(Busy with { Command = "/usr/bin/mine" });
            _settings.Publish(state with { Groups = [state.Groups[0] with { Version = "v1" }] });
            await _ui.Until(() => _page.Detail!.Row.Command == "/usr/bin/mine");
            _ui.Run(() => _page.HasProblem).ShouldBeFalse("the user made that change");
        }

        _settings.Answer(ConnectionChange.Done with { Version = "v2" });
        held.SetResult(ConnectionChange.Done with { Version = "v1" });
        await Task.WhenAll(command, tool, restart);

        _settings.Calls.ShouldBe(["command v0 notes /usr/bin/mine [--stdio|--vault=home]", "tool v1 notes search Allow", "restart v2 notes ask"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_command_that_changes_under_a_value_being_entered_empties_and_closes_it_and_says_why(bool typed)
    {
        await ShowAsync(Row());
        Press(Detail.AddValueCommand);
        ConnectionValueEntry entry = Detail.ValueEntry!;
        if (typed)
        {
            _ui.Post(() => (entry.NameText, entry.ValueText) = ("TOKEN", Secret));
        }

        _settings.PublishRow(Row() with { Command = "/usr/bin/other" });
        await _ui.Until(() => _page.Detail!.Row.Command == "/usr/bin/other");

        _ui.Run(() => (entry.ValueText, _page.Detail!.IsEnteringValue, _page.Problem)).ShouldBe((string.Empty, false, "The command was changed in the file. This is how it is now."));
        await PressAsync(entry.SaveCommand);
        _settings.Calls.ShouldBeEmpty();
    }

    // --- an answer that comes late

    [Fact]
    public async Task An_addition_that_took_long_leaves_the_next_form_alone()
    {
        await FillAddAsync("mail");
        TaskCompletionSource<ConnectionChange> held = HoldAnswer();
        TaskCompletionSource<ConnectionChange> heldToo = HoldAnswer();
        Task first = PressAsync(_page.Add.SaveCommand);
        Press(_page.Add.CancelCommand);
        Press(_page.OpenAddCommand);
        _ui.Post(() => (_page.Add.Name, _page.Add.Command) = ("web", "/usr/bin/web"));
        Task second = PressAsync(_page.Add.SaveCommand);
        int focused = _focus.Count;

        held.SetResult(ConnectionChange.Done with { Version = "v1" });
        await first;

        _ui.Run(() => (_page.IsAdding, _page.Add.Name, _page.Add.Command)).ShouldBe((true, "web", "/usr/bin/web"));
        _focus.Count.ShouldBe(focused);
        heldToo.SetResult(ConnectionChange.Done with { Version = "v2" });
        await second;
        _settings.Calls.Count.ShouldBe(2, "a press on another form is another press");
        _ui.Run(() => (_page.IsAdding, _page.Add.Name)).ShouldBe((false, string.Empty));
        _focus[^1].ShouldBe((ConnectionsFocus.StartButton, ConnectionRef.User("web")));
    }

    [Fact]
    public async Task A_form_opened_again_with_the_same_text_is_a_form_of_its_own()
    {
        await FillAddAsync("mail");
        TaskCompletionSource<ConnectionChange> held = HoldAnswer();
        Task first = PressAsync(_page.Add.SaveCommand);
        Press(_ui.Run(() => _page.Groups[0].Rows[0].SelectCommand));
        Press(_page.OpenAddCommand);
        _settings.Answer(new ConnectionChange(ConnectionChangeOutcome.NotAccepted, "There is a connection of that name."));

        Task again = PressAsync(_page.Add.SaveCommand);
        held.SetResult(ConnectionChange.Done with { Version = "v1" });
        await Task.WhenAll(first, again);

        _ui.Run(() => (_page.IsAdding, _page.Problem)).ShouldBe((true, "There is a connection of that name."));
        _settings.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task What_is_typed_into_the_form_while_it_is_added_stays()
    {
        await FillAddAsync("mail");
        TaskCompletionSource<ConnectionChange> held = HoldAnswer();
        Task added = PressAsync(_page.Add.SaveCommand);
        _ui.Post(() => _page.Add.Name = "web");

        held.SetResult(ConnectionChange.Done with { Version = "v1" });
        await added;

        _ui.Run(() => (_page.IsAdding, _page.Add.Name)).ShouldBe((true, "web"));
    }

    [Fact]
    public async Task An_addition_that_failed_after_its_form_was_left_is_said_with_its_name()
    {
        await FillAddAsync("mail");
        TaskCompletionSource<ConnectionChange> held = HoldAnswer();
        Task added = PressAsync(_page.Add.SaveCommand);
        Press(_ui.Run(() => _page.Groups[0].Rows[0].SelectCommand));

        held.SetResult(new ConnectionChange(ConnectionChangeOutcome.NotWritten, "It couldn't be written."));
        await added;

        _ui.Run(() => _page.Problem).ShouldBe("mail: It couldn't be written.");
    }

    [Fact]
    public async Task What_is_typed_into_the_command_after_save_stays_and_another_save_waits_its_turn()
    {
        await ShowAsync();
        TaskCompletionSource<ConnectionChange> held = HoldAnswer();
        Task first = await PressAsync("a command");
        _ui.Post(() => _page.Detail!.CommandText = "/usr/bin/mine-2");
        int focused = _focus.Count;
        Task again = PressAsync(Detail.SaveCommandCommand);
        Task twice = PressAsync(Detail.SaveCommandCommand);
        _ui.Post(() => _page.Detail!.CommandText = "/usr/bin/mine-3");
        TaskCompletionSource<ConnectionChange> heldToo = HoldAnswer();

        held.SetResult(ConnectionChange.Done with { Version = "v1" });
        await first;
        _ui.Run(() => (_page.Detail!.CommandText, _page.Detail!.IsCommandChanged)).ShouldBe(("/usr/bin/mine-3", true));
        heldToo.SetResult(ConnectionChange.Done with { Version = "v2" });
        await Task.WhenAll(again, twice);

        _settings.Calls.ShouldBe(["command v0 notes /usr/bin/mine [--stdio|--vault=home]", "command v1 notes /usr/bin/mine-2 [--stdio|--vault=home]"]);
        _ui.Run(() => _page.Detail!.CommandText).ShouldBe("/usr/bin/mine-3");
        _focus.Count.ShouldBe(focused);
    }

    [Fact]
    public async Task A_value_typed_again_while_the_first_is_kept_stays_and_is_saved_after_it()
    {
        await ShowAsync(Row() with { Values = [new ConnectionValueRow("TOKEN", ConnectionValueState.Missing)] });
        Press(_ui.Run(() => _page.Detail!.Values.Single().EnterCommand));
        ConnectionValueEntry entry = Detail.ValueEntry!;
        _ui.Post(() => entry.ValueText = "first-made-up");
        TaskCompletionSource<ConnectionChange> held = HoldAnswer();
        TaskCompletionSource<ConnectionChange> heldToo = HoldAnswer();

        Task first = PressAsync(entry.SaveCommand);
        Task same = PressAsync(entry.SaveCommand);
        _ui.Run(() => _page.HasProblem).ShouldBeFalse("a second Enter is the same press");
        _ui.Post(() => entry.ValueText = Secret);
        Task again = PressAsync(entry.SaveCommand);
        held.SetResult(ConnectionChange.Done with { Version = "v1" });
        await Task.WhenAll(first, same);
        _ui.Run(() => _page.Detail!.ValueEntry).ShouldBe(entry, "the second value isn't kept yet");
        _ui.Post(() => entry.ValueText = "third");
        heldToo.SetResult(ConnectionChange.Done with { Version = "v2" });
        await again;

        _ui.Run(() => (_page.Detail!.ValueEntry, entry.ValueText)).ShouldBe((entry, "third"));
        _settings.Calls.ShouldBe(["save v0 notes TOKEN", "save v1 notes TOKEN"]);
        _settings.Saved!.Reveal().ShouldBe(Secret);
    }

    [Fact]
    public async Task What_was_typed_as_a_command_or_an_addition_is_there_again_after_looking_at_another_connection()
    {
        await ShowAsync(Row(), Row("web"));
        IRelayCommand[] open = _ui.Run(() => _page.Groups[0].Rows.Select(row => row.SelectCommand).ToArray());
        _ui.Post(() => (_page.Detail!.CommandText, _page.Detail!.ArgumentsText) = ("/usr/bin/mine", "--a"));

        Press(open[1]);
        _ui.Run(() => _page.Detail!.CommandText).ShouldBe("/usr/bin/notes-mcp");
        _settings.PublishRow(Row(state: ConnectionRunState.Starting));
        await _ui.Until(() => _page.Groups[0].Rows[0].State == "Starting");
        Press(open[0]);
        _said.ShouldBeEmpty("what changed while another was open is in the row that was pressed");
        _ui.Run(() => (_page.Detail!.CommandText, _page.Detail!.ArgumentsText, _page.Detail!.IsCommandChanged)).ShouldBe(("/usr/bin/mine", "--a", true));

        Press(_page.OpenAddCommand);
        _ui.Post(() => _page.Add.Name = "mail");
        Press(open[1]);
        Press(_page.OpenAddCommand);
        _ui.Run(() => _page.Add.Name).ShouldBe("mail");

        // Kept only for the command it was typed over.
        Press(open[1]);
        _settings.PublishRow(Row() with { Command = "/usr/bin/other" });
        await _ui.Until(() => _page.Groups[0].Rows[0].Row.Command == "/usr/bin/other");
        Press(open[0]);
        _ui.Run(() => (_page.Detail!.CommandText, _page.Problem)).ShouldBe(("/usr/bin/other", "The command was changed in the file. This is how it is now."));
    }

    [Fact]
    public async Task A_handler_that_throws_ends_no_later_change()
    {
        await ShowAsync(Row() with { Tools = [Tool("search"), Tool("write")] });
        ConnectionToolLine[] tools = _ui.Run(() => _page.Detail!.Tools.ToArray());
        static void Throw(string text) => throw new InvalidOperationException("A screen reader that isn't there.");
        _page.Announced += Throw;
        _settings.Answer(new ConnectionChange(ConnectionChangeOutcome.NotWritten, "Not so."));

        await PressAsync(tools[0].OffCommand);
        _page.Announced -= Throw;
        await PressAsync(tools[1].OffCommand);

        _settings.Calls.ShouldBe(["tool v0 notes search Off", "tool v0 notes write Off"]);
        _ui.Run(() => (tools[0].IsAsk, tools[1].IsOff)).ShouldBe((true, true), "the switch that wasn't set goes back all the same");
    }

    [Fact]
    public async Task What_went_wrong_stays_when_a_press_that_waited_goes_well()
    {
        await ShowAsync(Row() with { Tools = [Tool("search"), Tool("write")] });
        ConnectionToolLine[] tools = _ui.Run(() => _page.Detail!.Tools.ToArray());
        TaskCompletionSource<ConnectionChange> held = HoldAnswer();
        Task first = PressAsync(tools[0].OffCommand);
        Task second = PressAsync(tools[1].OffCommand);

        held.SetResult(new ConnectionChange(ConnectionChangeOutcome.NotWritten, "Not so."));
        await Task.WhenAll(first, second);

        _ui.Run(() => _page.Problem).ShouldBe("Not so.");
        await PressAsync(tools[1].AskCommand);
        _ui.Run(() => _page.HasProblem).ShouldBeFalse();
    }

    [Fact]
    public async Task A_state_that_stops_coming_is_said_and_read_again()
    {
        await ShowAsync();

        _settings.Break();
        await _ui.Until(() => _said.Count == 1);
        _settings.PublishRow(Row(state: ConnectionRunState.Failed) with { Problem = "Gone." });
        await _ui.Until(() => _page.Detail!.IsFailed);

        _said[0].ShouldBe("Couldn't read your connections.");
        _ui.Run(() => (_page.IsUnread, _page.HasNotices, _page.IsRead)).ShouldBe((false, false, true));
        _settings.Readers.ShouldBe(1);
    }

    // A page that never stops reading is caught by the count, not by the clock.
    private async Task UntilReadingEndsAsync()
    {
        const int far = 12;
        for (Task? before = null; _settings.Reads < far && _ui.Run(() => _page.Reading) is { } reading && reading != before; before = reading)
        {
            await reading.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_reading_that_fails_each_time_is_tried_once_more_by_itself_and_said_each_time(int states)
    {
        // New objects each time and something in every list, as the engine makes them.
        static ConnectionsState Made(ConnectionRunState state)
        {
            ConnectionsState made = FakeConnectionSettings.State(Row(state: state) with
            {
                Tools = [Tool("search")],
                Agents = [ConnectionAgentRef.Assistant],
                Values = [new ConnectionValueRow("TOKEN", ConnectionValueState.Kept)],
                FoldersToAllow = [new ConnectionFolder("/home/me/code", "/home/me/code")],
                AllowedFolders = [new ConnectionFolder("/home/me/other", "/home/me/other")],
            });
            return made with
            {
                Groups = [made.Groups[0] with { Problems = [new ConnectionFileProblem("web", 12, "It has no command.")] }],
                Leftovers = [new ConnectionLeftover(Notes, "OLD")],
            };
        }

        _settings.GivesThenBreaks = [.. new[] { ConnectionRunState.Running, ConnectionRunState.NotRunning }.Take(states).Select(state => (Func<ConnectionsState>)(() => Made(state)))];

        _ui.Post(_page.Show);
        await UntilReadingEndsAsync();

        _settings.Reads.ShouldBe(2);
        _said.Count(said => said == "Couldn't read your connections.").ShouldBe(2);
        _ui.Run(() => _page.HasStopped).ShouldBeTrue();

        Press(_page.ReadAgainCommand);
        await UntilReadingEndsAsync();

        _settings.Reads.ShouldBe(4, "the user's press earns another");
        _said.Count(said => said == "Couldn't read your connections.").ShouldBe(4);
    }

    /// <summary>A second failure after a reading that gave what was known already: not read again by itself, but the page has stopped, and says so.</summary>
    [Fact]
    public async Task A_later_failure_after_a_recovery_is_said_too()
    {
        await ShowAsync();
        _settings.Break();
        await _ui.Until(() => _settings.Reads == 2 && !_page.IsUnread);

        _settings.Break();
        await _ui.Until(() => _page.IsUnread);
        await UntilReadingEndsAsync();

        _settings.Reads.ShouldBe(2);
        _said.Count(said => said == "Couldn't read your connections.").ShouldBe(2);
    }

    [Fact]
    public async Task Something_new_after_a_failure_earns_another_reading()
    {
        await ShowAsync();
        _settings.Break();
        await _ui.Until(() => _settings.Reads == 2 && !_page.IsUnread);
        _settings.PublishRow(Row(state: ConnectionRunState.Failed) with { Problem = "Gone." });
        await _ui.Until(() => _page.Detail!.IsFailed);

        _settings.Break();
        await _ui.Until(() => _settings.Reads == 3 && !_page.IsUnread);

        _said.Count(said => said == "Couldn't read your connections.").ShouldBe(2);
    }

    [Fact]
    public async Task An_addition_the_state_tells_of_late_takes_nobody_from_what_they_opened_since()
    {
        await ShowAsync(Row(), Row("web"));
        _settings.Follows = false;
        Press(_page.OpenAddCommand);
        _ui.Post(() => (_page.Add.Name, _page.Add.Command) = ("mail", "npx"));
        await PressAsync(_page.Add.SaveCommand);
        Press(_ui.Run(() => _page.Groups[0].Rows[1].SelectCommand));
        Press(Detail.AddValueCommand);
        _ui.Post(() => _page.Detail!.ValueEntry!.ValueText = Secret);

        _settings.Publish();
        await _ui.Until(() => _page.Groups[0].Rows.Count == 3);

        _ui.Run(() => (_page.Detail!.Name, _page.Detail!.ValueEntry?.ValueText)).ShouldBe(("web", Secret));
    }

    [Fact]
    public async Task What_was_typed_as_a_command_outlives_a_file_that_cannot_be_read_for_a_moment()
    {
        ConnectionsState good = FakeConnectionSettings.State(Row(), Row("web"));
        await ShowAsync(Row(), Row("web"));
        Press(_ui.Run(() => _page.Groups[0].Rows[1].SelectCommand));
        _ui.Post(() => _page.Detail!.CommandText = "/usr/bin/mine");

        _settings.Publish(good with { Groups = [good.Groups[0] with { Connections = [], Problems = [new ConnectionFileProblem(null, 3, "It can't be read.")] }] });
        await _ui.Until(() => _page.HasFileProblems);
        _settings.Publish(good);
        await _ui.Until(() => !_page.HasFileProblems);

        _ui.Run(() => (_page.Detail!.Name, _page.Detail!.CommandText)).ShouldBe(("web", "/usr/bin/mine"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_users_new_command_is_in_its_field_though_the_file_was_changed_and_put_back_while_it_waited(bool stateFirst)
    {
        (Task pressed, TaskCompletionSource<ConnectionChange> restart) = await WaitBehindRestartAsync("a command");
        _settings.PublishRow(Busy with { Command = "/usr/bin/other" });
        await _ui.Until(() => _page.Detail!.CommandText == "/usr/bin/other");
        _settings.PublishRow(Busy);
        await _ui.Until(() => _page.Detail!.CommandText == "/usr/bin/notes-mcp");

        TaskCompletionSource<ConnectionChange> saved = HoldAnswer();
        restart.SetResult(ConnectionChange.Done);
        await UntilAskedAsync();
        if (stateFirst)
        {
            _settings.PublishRow(Busy with { Command = "/usr/bin/mine" });
            await _ui.Until(() => _page.Detail!.Row.Command == "/usr/bin/mine");
        }

        saved.SetResult(ConnectionChange.Done with { Version = "v1" });
        await pressed;

        _ui.Run(() => (_page.Detail!.CommandText, _page.Detail!.IsCommandChanged)).ShouldBe(("/usr/bin/mine", false));
    }

    [Fact]
    public async Task Nothing_typed_outlives_the_page()
    {
        await ShowAsync(Row(), Row("web"));
        IRelayCommand[] open = _ui.Run(() => _page.Groups[0].Rows.Select(row => row.SelectCommand).ToArray());
        _ui.Post(() => _page.Detail!.CommandText = "/usr/bin/mine");
        Press(open[1]);
        _ui.Post(() => (_page.Detail!.CommandText, _page.Detail!.ArgumentsText) = ("/usr/bin/mine", "--token=typed"));
        Press(_page.OpenAddCommand);
        _ui.Post(() => (_page.Add.Name, _page.Add.Command, _page.Add.Arguments) = ("mail", "npx", "--token=typed"));

        _ui.Post(_page.Hide);

        _ui.Run(() => (_page.IsAdding, _page.Add.Name, _page.Add.Command, _page.Add.Arguments)).ShouldBe((false, string.Empty, string.Empty, string.Empty));
        _ui.Run(() => (_page.Detail!.Name, _page.Detail!.CommandText, _page.Detail!.ArgumentsText)).ShouldBe(("web", "/usr/bin/notes-mcp", "--stdio\n--vault=home"));
        _ui.Post(_page.Show);
        Press(open[0]);
        _ui.Run(() => (_page.Detail!.Name, _page.Detail!.CommandText)).ShouldBe(("notes", "/usr/bin/notes-mcp"));
    }

    [Fact]
    public async Task A_change_that_failed_is_said_with_its_connections_name_and_moves_no_focus_once_another_is_open()
    {
        await ShowAsync(Row(), Row("web"));
        Press(Detail.AddValueCommand);
        ConnectionValueEntry entry = Detail.ValueEntry!;
        _ui.Post(() => (entry.NameText, entry.ValueText) = ("TOKEN", Secret));
        TaskCompletionSource<ConnectionChange> held = HoldAnswer();
        Task saved = PressAsync(entry.SaveCommand);
        Press(_ui.Run(() => _page.Groups[0].Rows[1].SelectCommand));
        int focused = _focus.Count;

        held.SetResult(new ConnectionChange(ConnectionChangeOutcome.ValueNotKept, "The keychain didn't take it."));
        await saved;

        _ui.Run(() => _page.Problem).ShouldStartWith("notes: The keychain didn't take it.");
        _said[^1].ShouldStartWith("notes: ");
        _focus.Count.ShouldBe(focused);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_restart_asks_nothing_once_its_connection_or_the_page_was_left(bool page)
    {
        await ShowAsync(Row(), Row("web"));
        TaskCompletionSource<ConnectionChange> held = HoldAnswer();
        Task restart = PressAsync(Detail.StartCommand);
        _ui.Post(page ? _page.Hide : () => _page.Groups[0].Rows[1].SelectCommand.Execute(null));

        held.SetResult(new ConnectionChange(ConnectionChangeOutcome.CallsRunning, "A call is running in it, and would be cut off."));
        await restart;

        _ui.Run(() => (_dialogs.Current, _page.Problem)).ShouldBe((null, page ? "A call is running in it, and would be cut off." : "notes: A call is running in it, and would be cut off."));
        _said.Count.ShouldBe(page ? 0 : 1);
    }

    [Fact]
    public async Task A_kept_value_nothing_uses_is_deleted_only_after_asking_and_focus_goes_to_the_next()
    {
        ConnectionLeftover[] left = [new(Notes, "TOKEN"), new(ConnectionRef.User("mail"), "KEY")];
        _settings.Publish(FakeConnectionSettings.State(Row("web")) with { Leftovers = left });
        await ShowAsync();
        ConnectionLeftoverRow[] rows = _ui.Run(() => _page.Leftovers.ToArray());

        Task cancelled = PressAsync(rows[0].DeleteCommand);
        DialogRequest asked = _ui.Run(() => _dialogs.Current!);
        (asked.Title, asked.FocusedButton, asked.CancelButton).ShouldBe(("Delete this value?", 0, 0));
        string.Concat(asked.Body.Select(run => run.Text)).ShouldBe("notes: TOKEN is deleted from your keychain. A server that has it ends at once, with any call that runs in it.");
        rows[0].DeleteCommand.CanExecute(null).ShouldBeTrue("a button that goes dead loses the keyboard's focus");
        await ChooseAsync(0);
        await cancelled;
        _settings.Calls.ShouldBeEmpty();

        Task deleted = PressAsync(rows[0].DeleteCommand);
        await ChooseAsync(1);
        await deleted;
        _settings.Calls.ShouldBe(["delete notes TOKEN"]);
        _focus[^1].ShouldBe((ConnectionsFocus.Leftover, rows[1]));

        Task last = PressAsync(rows[1].DeleteCommand);
        await ChooseAsync(1);
        await last;
        _focus[^1].ShouldBe((ConnectionsFocus.Leftover, null));
    }

    [Fact]
    public async Task What_a_value_can_reach_is_said_to_the_screen_reader_when_its_entry_opens()
    {
        await ShowAsync();

        Press(Detail.AddValueCommand);

        _said.ShouldBe([ConnectionWords.ValueReach]);
    }

    [Fact]
    public async Task Many_tools_come_in_batches_in_their_order_so_the_window_goes_on()
    {
        ConnectionToolRow[] tools = [.. Enumerable.Range(0, 100).Select(number => Tool($"tool-{number}"))];
        await ShowAsync();
        int added = 0;
        int most = 0;
        _ui.Run(() => _page.Detail!.Tools).CollectionChanged += (_, _) => most = Math.Max(most, ++added);
        _ui.Posting = () => added = 0;

        _settings.PublishRow(Row() with { Tools = tools });
        await _ui.Until(() => _page.Detail!.Tools.Count == 100);

        _ui.Run(() => _page.Detail!.Tools.Select(tool => tool.Name).ToArray()).ShouldBe(tools.Select(tool => tool.Shown));
        most.ShouldBeLessThanOrEqualTo(10);

        // Opened again it begins with the first ones too.
        _settings.Publish(FakeConnectionSettings.State(Row() with { Tools = tools }, Row("web")));
        await _ui.Until(() => _page.Groups[0].Rows.Count == 2);
        Press(_ui.Run(() => _page.Groups[0].Rows[1].SelectCommand));
        int bound = 0;
        _page.PropertyChanged += (_, change) => bound = change.PropertyName == nameof(ConnectionsViewModel.Detail) ? _page.Detail!.Tools.Count : bound;
        Press(_ui.Run(() => _page.Groups[0].Rows[0].SelectCommand));
        await _ui.Until(() => _page.Detail!.Tools.Count == 100);
        bound.ShouldBe(10);
    }

    private sealed class RecordingOpener : IFileOpener
    {
        public bool Opens { get; set; } = true;

        public List<string> Opened { get; } = [];

        public Task<bool> OpenAsync(string path, CancellationToken cancellationToken)
        {
            Opened.Add(path);
            return Task.FromResult(Opens);
        }
    }
}
