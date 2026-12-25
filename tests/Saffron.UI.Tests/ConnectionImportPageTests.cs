using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Fakes;
using Saffron.UI.Controls;
using Saffron.UI.Settings;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0042, AC-24 to AC-32: Import a config, as the page has it.</summary>
public sealed class ConnectionImportPageTests : IDisposable
{
    private const string Key = "made-up-value-42c3";

    private readonly TestDispatcher _ui = new();
    private readonly TestKeyboard _keyboard = new();
    private readonly FakeConnectionSettings _settings = new();
    private readonly FakeConnectionImport _import = new() { Next = new ConnectionImportRead(Fixtures.ImportList) };
    private readonly TestFolderPicker _files = new() { FileAnswer = "/home/me/settings.json" };
    private readonly FakeWorld _world = new(TimeProvider.System);
    private readonly List<string> _said = [];
    private readonly List<(ConnectionsFocus Focus, object? Item)> _focus = [];
    private readonly ConnectionsViewModel _page;

    public ConnectionImportPageTests()
    {
        _page = new ConnectionsViewModel(new ConnectionsServices(_settings, _settings, _world.Threads, new DialogPresenter(_keyboard), _keyboard, _ui) { Import = _import, FileChooser = _files });
        _page.Announced += _said.Add;
        _page.FocusAsked += (focus, item) => _focus.Add((focus, item));
        _import.Hidden[(1, ImportFormKind.AsWritten, 0)] = Key;
    }

    public void Dispose()
    {
        _ui.Post(_page.Hide);
        _said.ShouldAllBe(said => !said.Contains(Key, StringComparison.Ordinal) && !said.Contains("/home/me", StringComparison.Ordinal));
    }

    private ConnectionImportViewModel List => _ui.Run(() => _page.Import!);

    private ConnectionImportRow Row(ImportRow row) => _ui.Run(() => _page.Import!.Rows.Single(each => each.Row == row.Row));

    private void Press(IRelayCommand command) => _ui.Post(() => command.Execute(null));

    private Task PressAsync(IAsyncRelayCommand command) => _ui.RunAsync(() => command.ExecuteAsync(null));

    private async Task OpenAsync(ConnectionImport? import = null)
    {
        _import.Next = import is null ? _import.Next : new ConnectionImportRead(import);
        _ui.Post(_page.Show);
        await _ui.Until(() => _page.IsRead);
        await PressAsync(_page.OpenImportCommand);
        await _ui.Until(() => _page.Import is not { } open || open.Rows.Count == open.Count);
    }

    private string[] Texts(ImportRow row, QuestionLineKind kind) => _ui.Run(() => _page.Import!.Rows.Single(each => each.Row == row.Row).Lines.Where(line => line.Kind == kind).Select(line => line.Text).ToArray());

    private (string, string)[] Words(ImportRow row) => _ui.Run(() => _page.Import!.Rows.Single(each => each.Row == row.Row).Lines.Where(line => line.Kind == QuestionLineKind.Word).Select(line => (line.Label, line.Text)).ToArray());

    // --- picking

    [Fact]
    public async Task The_picked_file_is_read_and_its_servers_are_listed_with_none_chosen()
    {
        await OpenAsync();

        _import.Calls.ShouldBe(["read /home/me/settings.json"]);
        _ui.Run(() => (_page.ShowsNone, _page.ShowsImport, _page.Import!.Title)).ShouldBe((false, true, "Import from settings.json"));
        _ui.Run(() => List.Rows.Select(row => row.IsChosen).ToArray()).ShouldAllBe(chosen => !chosen);
        _ui.Run(() => List.Rows.Count).ShouldBe(Fixtures.ImportList.Rows.Count);
        _ui.Run(() => (List.AgentsCanWrite, List.AddCommand.CanExecute(null), List.ChosenText)).ShouldBe((false, false, "None chosen yet."));
        _focus[^1].Focus.ShouldBe(ConnectionsFocus.ImportList);
        _settings.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Cancelling_the_picker_leaves_the_page_as_it_is()
    {
        _files.FileAnswer = null;

        await OpenAsync();

        _import.Calls.ShouldBeEmpty();
        _ui.Run(() => (_page.Import, _page.Problem)).ShouldBe((null, string.Empty));
    }

    [Fact]
    public async Task A_file_that_cannot_be_used_says_why_with_its_line()
    {
        _import.Next = Fixtures.ImportMistake;
        await OpenAsync();
        _ui.Run(() => (_page.Import, _page.Problem)).ShouldBe((null, "Line 12: A key appears twice in one place. Nothing was imported."));

        _import.Next = Fixtures.ImportWithoutServers;
        await PressAsync(_page.OpenImportCommand);
        _ui.Run(() => _page.Problem).ShouldBe(Fixtures.ImportWithoutServers.Reason + " Nothing was imported.");
    }

    [Fact]
    public async Task A_file_agents_could_have_written_says_so_first()
    {
        await OpenAsync(Fixtures.ImportListOfAgents);

        _ui.Run(() => List.AgentsCanWrite).ShouldBeTrue();
        _said[^1].ShouldBe(ConnectionSentences.ImportByAgents);
    }

    // --- what a row says

    [Fact]
    public async Task A_program_is_there_whole_with_its_values_by_name_and_what_was_left_out()
    {
        await OpenAsync();

        Words(Fixtures.ImportProgram).ShouldBe([("Command", "npx"), ("1", "-y"), ("2", "@orchard/tasks@1.4.2"), ("Value", "TASKS_TOKEN"), ("Value", "TASKS_HOME"), ("Value", "TASKS_NOTE")]);
        _ui.Run(() => Row(Fixtures.ImportProgram).Lines.Where(line => line.Label == "Value").Select(line => line.Tag).ToArray())
            .ShouldBe([ConnectionSentences.FromTheFile, ConnectionSentences.NeededStill, ConnectionSentences.UnusableValue]);
        Texts(Fixtures.ImportProgram, QuestionLineKind.Note).ShouldBe(["Left out, as it doesn't count here: cwd, alwaysAllow and disabled."]);
    }

    [Fact]
    public async Task A_web_server_has_its_address_its_site_and_its_headers()
    {
        ImportForm local = new() { Address = new ImportText([new ImportPiece("http://localhost:3000/mcp")]), Host = new ImportHost("localhost", null, IsThisComputer: true, IsEncrypted: false) };
        await OpenAsync(Fixtures.ImportList with { Rows = [Fixtures.ImportWebServer, new ImportRow(9, "local", "local", local)] });

        Words(Fixtures.ImportWebServer).ShouldBe([("Address", "https://docs.example.com/mcp"), ("Site", "docs.example.com"), ("Header", "X-Api-Key")]);
        _ui.Run(() => List.Rows[1].Lines.Single(line => line.Kind == QuestionLineKind.Warning).Text).ShouldBe(ConnectionSentences.OnThisComputer);
    }

    [Fact]
    public async Task One_that_cannot_be_used_says_why_and_cannot_be_chosen()
    {
        await OpenAsync();

        foreach (ImportRow refused in (ImportRow[])[Fixtures.ImportOlderWay, Fixtures.ImportRefusedAddress, Fixtures.ImportHiddenCharacter])
        {
            ConnectionImportRow row = Row(refused);
            _ui.Run(() => (row.CanChoose, row.ChooseCommand.CanExecute(null), row.Refused, row.Marks.Count)).ShouldBe((false, false, refused.AsWritten.Refused!, 0));
            Press(row.ChooseCommand);
            _ui.Run(() => row.IsChosen).ShouldBeFalse();
        }

        Words(Fixtures.ImportRefusedAddress).ShouldBe([("Address", "https://weather.example.com/mcp?api_key=" + ConnectionSentences.HiddenMark)]);
    }

    [Fact]
    public async Task What_looks_like_a_key_is_shown_on_a_press_and_hidden_on_another()
    {
        await OpenAsync();
        ConnectionImportRow row = Row(Fixtures.ImportMovableKey);
        ConnectionImportMark mark = _ui.Run(() => row.Marks.Single());
        Words(Fixtures.ImportMovableKey)[5].ShouldBe(("5", "STORE_KEY=" + ConnectionSentences.HiddenMark));
        mark.ShowName.ShouldBe("Show what is hidden in STORE_KEY of store");

        Press(mark.ToggleCommand);
        Words(Fixtures.ImportMovableKey)[5].ShouldBe(("5", "STORE_KEY=" + Key));
        _import.Calls[^1].ShouldBe("show 1 AsWritten 0");
        mark.ShowName.ShouldBe("Hide what is shown in STORE_KEY of store");

        Press(mark.ToggleCommand);
        Words(Fixtures.ImportMovableKey)[5].ShouldBe(("5", "STORE_KEY=" + ConnectionSentences.HiddenMark));
    }

    // --- choosing

    [Fact]
    public async Task What_is_chosen_is_added_as_it_was_shown_and_the_page_goes_to_the_first()
    {
        await OpenAsync();
        Press(Row(Fixtures.ImportWebServer).ChooseCommand);
        Press(Row(Fixtures.ImportProgram).ChooseCommand);
        _ui.Post(() => Row(Fixtures.ImportProgram).Id = " my-tasks ");
        _ui.Run(() => (List.ChosenText, List.AddText)).ShouldBe(("2 chosen.", "Add 2 connections"));

        await PressAsync(List.AddCommand);

        _import.Calls.ShouldContain("add v0: my-tasks, docs");
        _import.Chosen.ShouldAllBe(choice => choice.Form == ImportFormKind.AsWritten && !choice.AsItIs && choice.Move.Count == 0);
        _ui.Run(() => _page.Import).ShouldBeNull();
        ConnectionsState after = FakeConnectionSettings.State(new ConnectionRow(ConnectionRef.User("docs"), string.Empty, [], ConnectionRunState.NotRunning) { Web = FakeConnectionSettings.WebOf("https://docs.example.com/mcp") },
            new ConnectionRow(ConnectionRef.User("my-tasks"), "npx", [], ConnectionRunState.NeedsValue));
        _settings.Publish(after with { Groups = [after.Groups[0] with { Version = "v0+" }] });
        await _ui.Until(() => _page.Detail?.Name == "my-tasks");
        _focus[^1].ShouldBe((ConnectionsFocus.ImportButton, null));
        _said.ShouldContain("2 connections were added. Nothing was started or contacted. One still needs values.");
    }

    [Fact]
    public async Task A_key_is_moved_or_added_as_it_is_and_never_without_a_word()
    {
        await OpenAsync();
        ConnectionImportRow row = Row(Fixtures.ImportMovableKey);
        Press(row.ChooseCommand);

        await PressAsync(List.AddCommand);
        _import.Calls.Count.ShouldBe(1, "nothing was asked but the reading");
        _ui.Run(() => (row.Problem, row.IsAsItIs)).ShouldBe((ConnectionSentences.KeyToDecide, false));
        _focus[^1].ShouldBe((ConnectionsFocus.ImportRow, row));

        Press(_ui.Run(() => row.Marks[0]).MoveCommand);
        _ui.Run(() => (row.Problem, row.OffersAsItIs, row.Marks[0].IsMoved)).ShouldBe((string.Empty, false, true));
        await PressAsync(List.AddCommand);
        _import.Chosen.Single().Move.ShouldBe([0]);
        _import.Chosen.Single().AsItIs.ShouldBeFalse();
    }

    [Fact]
    public async Task Keys_that_cannot_move_are_added_only_after_that_was_said_for_this_one()
    {
        await OpenAsync();
        ConnectionImportRow row = Row(Fixtures.ImportFixedKeys);
        _ui.Run(() => (row.Marks.Count, row.Marks.Any(mark => mark.CanMove), row.OffersAsItIs, row.IsAsItIs)).ShouldBe((2, false, true, false));
        Press(row.ChooseCommand);
        Press(row.AsItIsCommand);

        await PressAsync(List.AddCommand);

        (_import.Chosen.Single().AsItIs, _import.Chosen.Single().Move.Count).ShouldBe((true, 0));
    }

    [Fact]
    public async Task A_command_that_only_reaches_a_web_server_can_be_added_as_one()
    {
        await OpenAsync();
        ConnectionImportRow row = Row(Fixtures.ImportRemote);
        _ui.Run(() => (row.HasTwoForms, row.IsAsWebServer)).ShouldBe((true, false), "the command is kept unless the user says otherwise");
        Words(Fixtures.ImportRemote).ShouldContain(("Address", "https://calendar.example.com/mcp"));
        Words(Fixtures.ImportRemote).ShouldContain(("Command", "npx"));

        Press(row.ChooseCommand);
        Press(row.UseWebServerCommand);
        _ui.Run(() => (row.IsChosen, row.IsAsWebServer, row.OffersAsItIs)).ShouldBe((true, true, false), "the key is a header there, so nothing of it is left in the text");
        await PressAsync(List.AddCommand);

        (_import.Chosen.Single().Form, _import.Chosen.Single().AsItIs).ShouldBe((ImportFormKind.AsWebServer, false));
    }

    [Fact]
    public async Task One_whose_command_cannot_be_used_can_be_chosen_only_in_its_other_form()
    {
        await OpenAsync();
        ConnectionImportRow row = Row(Fixtures.ImportRemoteOnly);
        _ui.Run(() => (row.CanChoose, row.HasTwoForms)).ShouldBe((false, true));

        Press(row.UseWebServerCommand);
        Press(row.ChooseCommand);
        _ui.Run(() => (row.CanChoose, row.IsChosen)).ShouldBe((true, true));

        Press(row.UseCommandCommand);
        _ui.Run(() => (row.CanChoose, row.IsChosen)).ShouldBe((false, false));
    }

    [Fact]
    public async Task More_than_the_file_has_room_for_is_said_before_anything_is_written()
    {
        await OpenAsync(Fixtures.ImportListTooLong);
        foreach (ImportRow row in (ImportRow[])[Fixtures.ImportProgram, Fixtures.ImportWebServer, Fixtures.ImportRemote])
        {
            Press(Row(row).ChooseCommand);
        }

        _ui.Run(() => (List.HasTooMany, List.RoomText)).ShouldBe((true, "Your connections file has room for 2 more, and 3 are chosen."));
        await PressAsync(List.AddCommand);

        _import.Calls.Count.ShouldBe(1);
        _ui.Run(() => _page.Problem).ShouldBe("Your connections file has room for 2 more, and 3 are chosen.");
    }

    [Theory]
    [InlineData("", ConnectionSentences.NameMissing)]
    [InlineData("tasks", ConnectionSentences.TwoOfOneId)]
    public async Task A_name_is_asked_for_and_only_once(string id, string said)
    {
        await OpenAsync();
        Press(Row(Fixtures.ImportProgram).ChooseCommand);
        Press(Row(Fixtures.ImportWebServer).ChooseCommand);
        _ui.Post(() => Row(Fixtures.ImportWebServer).Id = id);

        await PressAsync(List.AddCommand);

        _import.Calls.Count.ShouldBe(1);
        _ui.Run(() => Row(Fixtures.ImportWebServer).Problem).ShouldBe(said);
    }

    // --- what comes of it

    [Fact]
    public async Task One_that_is_refused_says_why_at_its_row_and_the_list_stays()
    {
        await OpenAsync();
        _import.Answer = _ => Task.FromResult(new ConnectionImportResult(new ConnectionChange(ConnectionChangeOutcome.NotAccepted, "There is a connection with this name already."), 3));
        Press(Row(Fixtures.ImportProgram).ChooseCommand);
        Press(Row(Fixtures.ImportWebServer).ChooseCommand);

        await PressAsync(List.AddCommand);

        ConnectionImportRow row = Row(Fixtures.ImportWebServer);
        _ui.Run(() => (row.Problem, _page.Problem, row.IsChosen)).ShouldBe(("There is a connection with this name already.", "docs: There is a connection with this name already. Nothing was added.", true));
        _focus[^1].ShouldBe((ConnectionsFocus.ImportRow, row));
        _ui.Post(() => row.Id = "docs-2");
        _ui.Run(() => row.Problem).ShouldBeEmpty();
    }

    [Fact]
    public async Task Values_that_were_not_kept_are_said_and_the_connection_is_there()
    {
        await OpenAsync();
        _import.Answer = _ => Task.FromResult(new ConnectionImportResult(ConnectionChange.Done with { Version = "v1" })
        {
            Added = [new ImportedConnection(0, ConnectionRef.User("tasks"), ["TASKS_HOME", "TASKS_NOTE", "TASKS_TOKEN"])],
            Keychain = SecretStoreProblem.Locked,
        });
        Press(Row(Fixtures.ImportProgram).ChooseCommand);

        await PressAsync(List.AddCommand);

        _ui.Run(() => (_page.Import, _page.Problem)).ShouldBe((null, ConnectionSentences.ImportedWithoutValues));
        _said.ShouldContain("1 connection was added. Nothing was started or contacted. It still needs values.");
    }

    [Fact]
    public async Task A_list_that_is_closed_already_says_so_and_goes()
    {
        await OpenAsync();
        _import.Answer = _ => Task.FromResult(new ConnectionImportResult(new ConnectionChange(ConnectionChangeOutcome.Gone, "This list was closed. Pick the file again.")));
        Press(Row(Fixtures.ImportProgram).ChooseCommand);

        await PressAsync(List.AddCommand);

        _ui.Run(() => (_page.Import, _page.Problem)).ShouldBe((null, "This list was closed. Pick the file again."));
    }

    [Fact]
    public async Task Pressing_Add_twice_adds_once()
    {
        await OpenAsync();
        TaskCompletionSource<ConnectionImportResult> held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _import.Answer = _ => held.Task;
        Press(Row(Fixtures.ImportProgram).ChooseCommand);

        ConnectionImportViewModel list = List;
        Task first = PressAsync(list.AddCommand);
        Task second = PressAsync(list.AddCommand);
        held.SetResult(new ConnectionImportResult(ConnectionChange.Done with { Version = "v1" }) { Added = [new ImportedConnection(0, ConnectionRef.User("tasks"), [])] });
        await Task.WhenAll(first, second);

        _import.Calls.Count(call => call.StartsWith("add", StringComparison.Ordinal)).ShouldBe(1);
    }

    // --- leaving

    [Fact]
    public async Task Every_way_out_drops_what_was_read()
    {
        _settings.Publish(FakeConnectionSettings.State(new ConnectionRow(ConnectionRef.User("notes"), "/usr/bin/notes", [], ConnectionRunState.NotRunning)));
        Action[] ways =
        [
            () => _page.Import!.CancelCommand.Execute(null), () => _page.Groups[0].Rows[0].SelectCommand.Execute(null), () => _page.OpenAddCommand.Execute(null), _page.Hide,
        ];
        foreach (Action leave in ways)
        {
            await OpenAsync();
            ConnectionImportMark mark = _ui.Run(() => _page.Import!.Rows[1].Marks[0]);
            ConnectionImportRow row = Row(Fixtures.ImportMovableKey);
            Press(mark.ToggleCommand);

            _ui.Post(leave);

            await _ui.Until(() => _page.Import is null);
            await _ui.RunAsync(() => _page.Closing);
            _import.IsOpen.ShouldBeFalse();
            _ui.Run(() => row.Lines.Any(line => line.Text.Contains(Key, StringComparison.Ordinal))).ShouldBeFalse("nothing that was shown stays");
        }
    }

    [Fact]
    public async Task A_list_that_comes_after_the_user_went_elsewhere_is_closed_unseen()
    {
        TaskCompletionSource<ConnectionImportRead> held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _import.Reading = () => held.Task;
        _ui.Post(_page.Show);
        await _ui.Until(() => _page.IsRead);
        Task opening = PressAsync(_page.OpenImportCommand);
        await _import.Asked;
        Press(_page.OpenAddCommand);

        held.SetResult(new ConnectionImportRead(Fixtures.ImportList));
        await opening;

        _ui.Run(() => (_page.Import, _page.IsAdding)).ShouldBe((null, true));
        await _ui.RunAsync(() => _page.Closing);
        _import.IsOpen.ShouldBeFalse();
    }

    [Fact]
    public async Task While_the_users_file_has_a_mistake_nothing_is_imported()
    {
        await OpenAsync();
        Press(Row(Fixtures.ImportProgram).ChooseCommand);
        _settings.Publish(FakeConnectionSettings.State() with { Groups = [FakeConnectionSettings.State().Groups[0] with { Problems = [new ConnectionFileProblem(null, 3, "a mistake")] }] });

        await _ui.Until(() => !_page.CanChange);
        _ui.Run(() => (List.AddCommand.CanExecute(null), _page.OpenImportCommand.CanExecute(null))).ShouldBe((false, false));
    }

    [Fact]
    public async Task A_long_command_is_chosen_only_once_all_of_it_was_drawn()
    {
        ImportForm form = new() { Command = [.. Enumerable.Range(0, 200).Select(at => new ImportText([new ImportPiece("word" + at)]))] };
        await OpenAsync(Fixtures.ImportList with { Rows = [new ImportRow(0, "long", "long", form)] });
        ConnectionImportRow row = _ui.Run(() => List.Rows[0]);
        await _ui.Until(() => row.Lines.Count == ConnectionImportRow.LinesShown);
        _ui.Run(() => (row.HasMore, row.CanChoose, row.Lines.Count)).ShouldBe((true, false, ConnectionImportRow.LinesShown));

        List<(bool, int)> could = [];
        _ui.Post(() => row.ChooseCommand.CanExecuteChanged += (_, _) => could.Add((row.CanChoose, row.Lines.Count)));
        Press(row.ShowRestCommand);

        await _ui.Until(() => row.Lines.Count == 200);
        _ui.Run(() => (row.HasMore, row.CanChoose)).ShouldBe((false, true));
        could.ShouldBe([(true, 200)]);
    }

    [Fact]
    public async Task A_file_of_many_servers_is_drawn_a_part_at_a_time()
    {
        ConnectionImport many = Fixtures.ImportList with { Rows = [.. Enumerable.Range(0, 120).Select(at => Fixtures.ImportProgram with { Row = at, Id = "tasks-" + at })] };
        await OpenAsync(many);
        _ui.Run(() => (List.Rows.Count, List.HasMore)).ShouldBe((ConnectionImportViewModel.RowsShown, true));

        Press(List.ShowMoreCommand);

        await _ui.Until(() => _page.Import!.Rows.Count == 2 * ConnectionImportViewModel.RowsShown);
    }
}
