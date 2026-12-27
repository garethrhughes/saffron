using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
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
        _ui.Run(() => (List.AgentsCanWrite, List.AddCommand.CanExecute(null), List.ChosenText)).ShouldBe((false, false, "0 of 9 chosen. Room for 63 more."));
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
        _ui.Run(() => Row(Fixtures.ImportProgram).Lines.Where(line => line.Label == "Value").Select(line => line.Beside).ToArray())
            .ShouldBe([ConnectionSentences.FromTheFile, ConnectionSentences.NeededStill, ConnectionSentences.UnusableValue]);
        Texts(Fixtures.ImportProgram, QuestionLineKind.Note).ShouldBeEmpty();
        _ui.Run(() => (Row(Fixtures.ImportProgram).HasLeftOut, Row(Fixtures.ImportProgram).LeftOut)).ShouldBe((true, "Left out, as it doesn't count here: cwd, alwaysAllow and disabled."));
    }

    [Fact]
    public async Task A_web_server_has_its_address_its_site_and_its_headers()
    {
        ImportForm local = new() { Address = new ImportText([new ImportPiece("http://localhost:3000/mcp")]), Host = new ImportHost("localhost", null, IsThisComputer: true, IsEncrypted: false) };
        await OpenAsync(Fixtures.ImportList with { Rows = [Fixtures.ImportWebServer, new ImportRow(9, "local", "local", local)] });

        Words(Fixtures.ImportWebServer).ShouldBe([("Address", "https://docs.example.com/mcp"), ("Site", "docs.example.com"), ("Key", "X-Api-Key")]);
        _ui.Run(() => List.Rows[1].Lines.Single(line => line.Kind == QuestionLineKind.Warning).Text).ShouldBe(ConnectionSentences.OnThisComputer);
    }

    /// <summary>AC-46: a site whose letters look like another's is there as it is contacted, and as it reads.</summary>
    [Fact]
    public async Task A_site_that_reads_otherwise_is_there_both_ways()
    {
        ImportForm form = new() { Address = new ImportText([new ImportPiece("https://xn--orchrd-3ve.example.com/mcp")]), Host = new ImportHost("xn--orchrd-3ve.example.com", "orch\u0430rd.example.com", IsThisComputer: false, IsEncrypted: true) };
        await OpenAsync(Fixtures.ImportList with { Rows = [new ImportRow(0, "tasks", "tasks", form)] });

        Words(Fixtures.ImportProgram).ShouldBe([("Address", "https://xn--orchrd-3ve.example.com/mcp"), ("Site", "xn--orchrd-3ve.example.com"), ("Reads as", "orch\u0430rd.example.com")]);
    }

    /// <summary>A line for a shell can leave a quote at the name: it isn't a part of that.</summary>
    [Fact]
    public async Task A_mark_is_named_without_a_quote_of_its_line()
    {
        ImportForm form = new() { Command = [new ImportText([new ImportPiece("'Authorization: "), new ImportPiece(string.Empty, 0)])], Keys = [new ImportKey(0, "'Authorization")] };
        await OpenAsync(Fixtures.ImportList with { Rows = [new ImportRow(0, "x", "x", form)] });

        _ui.Run(() => (List.Rows[0].Marks[0].Text, List.Rows[0].Marks[0].ShowName)).ShouldBe(("Authorization can have a key in it. Say what to do with it first.", "Show what is hidden in Authorization of x"));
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

        ConnectionImportRow address = Row(Fixtures.ImportRefusedAddress);
        QuestionLine line = _ui.Run(() => address.Lines.Single());
        (line.Kind, line.Label, line.Parts[0].Text).ShouldBe((QuestionLineKind.Marked, "Address", "https://weather.example.com/mcp?api_key="));
        ConnectionImportMark mark = line.Parts[1].Mark!;
        mark.CanShow.ShouldBeFalse();
        Press(mark.ToggleCommand);
        _ui.Run(() => mark.Revealed).ShouldBeNull();
        _import.Calls.ShouldNotContain(call => call.StartsWith("show", StringComparison.Ordinal));
    }

    /// <summary>AC-36, AC-40.</summary>
    [Fact]
    public async Task What_can_be_a_key_is_shown_on_a_press_and_hidden_on_another()
    {
        await OpenAsync();
        ConnectionImportRow row = Row(Fixtures.ImportMovableKey);
        ConnectionImportMark mark = _ui.Run(() => row.Marks.Single());
        QuestionLine line = _ui.Run(() => row.Lines.Single(each => each.Kind == QuestionLineKind.Marked));
        line.Label.ShouldBe("5");
        line.Parts.Select(part => part.Text).ShouldBe(["STORE_KEY=", null]);
        line.Parts[1].Mark.ShouldBe(mark, "the one the keychain is offered for");
        mark.Text.ShouldBe("STORE_KEY can have a key in it. Say what to do with it first.");
        mark.ShowName.ShouldBe("Show what is hidden in STORE_KEY of store");

        Press(mark.ToggleCommand);
        _ui.Run(() => (mark.Revealed, mark.IsShown, mark.ShowText)).ShouldBe((Key, true, ConnectionSentences.HideIt));
        _ui.Run(() => row.Lines.Single(each => each.Kind == QuestionLineKind.Marked)).ShouldBeSameAs(line, "the keyboard stays where it is");
        _import.Calls[^1].ShouldBe("show 1 AsWritten 0");
        mark.ShowName.ShouldBe("Hide what is shown in STORE_KEY of store");

        Press(mark.ToggleCommand);
        _ui.Run(() => (mark.Revealed, mark.IsShown)).ShouldBe((null, false));
    }

    /// <summary>AC-36: text of the file that looks like a mark is a text.</summary>
    [Fact]
    public async Task Text_that_looks_like_a_mark_is_text()
    {
        const string Fake = "hidden  Show \u2022\u2022\u2022\u2022";
        ImportForm form = new() { Command = [new ImportText([new ImportPiece("/bin/x")]), new ImportText([new ImportPiece(Fake)])] };
        await OpenAsync(Fixtures.ImportList with { Rows = [new ImportRow(0, "x", "x", form)] });

        _ui.Run(() => List.Rows[0].Lines[1]).ShouldSatisfyAllConditions(line => line.Kind.ShouldBe(QuestionLineKind.Word), line => line.Text.ShouldBe(Fake), line => line.Parts.ShouldBeEmpty());
    }

    /// <summary>AC-36: what isn't there says so.</summary>
    [Fact]
    public async Task What_is_not_all_there_says_so()
    {
        string longText = new string('a', ConnectionImportRow.RefusedCharacters - 1) + "\U0001F600" + "rest";
        ImportForm refused = new() { Refused = "No.", Command = [new ImportText([new ImportPiece(longText)])], Values = [new ImportValue("A", ImportValueSource.File)], MoreValues = 3 };
        ImportForm whole = new() { Command = [new ImportText([new ImportPiece(longText)])] };
        await OpenAsync(Fixtures.ImportList with { Rows = [new ImportRow(0, "x", "x", refused) { LeftOut = ["cwd", "env"], MoreLeftOut = 1200 }, new ImportRow(1, "y", "y", whole)] });

        QuestionLine cut = _ui.Run(() => List.Rows[0].Lines[0]);
        (cut.Text, cut.Beside).ShouldBe((new string('a', ConnectionImportRow.RefusedCharacters - 1), ConnectionSentences.CutAfter(ConnectionImportRow.RefusedCharacters)));
        _ui.Run(() => List.Rows[0].Lines.Where(line => line.Kind == QuestionLineKind.Note).Select(line => line.Text).ToArray())
            .ShouldBe([ConnectionSentences.MoreValues(3)]);
        _ui.Run(() => List.Rows[0].LeftOut).ShouldBe(ConnectionSentences.LeftOutText(["cwd", "env"], 1200));
        ConnectionSentences.LeftOutText(["cwd", "env"], 1200).ShouldEndWith("cwd, env and 1,200 more.");
        QuestionLine all = _ui.Run(() => List.Rows[1].Lines[0]);
        (all.Text, all.Beside).ShouldBe((longText, string.Empty));
    }

    [Fact]
    public async Task Each_says_how_it_is_reached_and_one_over_sse_is_named_as_that()
    {
        await OpenAsync();

        _ui.Run(() => (Row(Fixtures.ImportProgram).Transport, Row(Fixtures.ImportWebServer).Transport, Row(Fixtures.ImportOlderWay).Transport)).ShouldBe(("stdio", "http", "sse"));
        _ui.Run(() => (Row(Fixtures.ImportOlderWay).Refused, Row(Fixtures.ImportOlderWay).TickOpacity, Row(Fixtures.ImportProgram).TickOpacity)).ShouldBe(("Saffron doesn't connect over SSE. It can't be added.", 0.4, 1));
    }

    /// <summary>With one hidden part the two answers stand together under it. With more, what is said of all of them stands once under them (DQ-377).</summary>
    [Fact]
    public async Task Both_answers_to_a_hidden_part_stand_together_and_each_can_be_taken_back()
    {
        await OpenAsync();
        ConnectionImportRow one = Row(Fixtures.ImportMovableKey), many = Row(Fixtures.ImportFixedKeys);
        ConnectionImportMark mark = _ui.Run(() => one.Marks[0]);
        _ui.Run(() => (mark.OffersAsItIs, one.OffersAsItIsForAll, many.Marks.Any(each => each.OffersAsItIs), many.OffersAsItIsForAll)).ShouldBe((true, false, false, true));

        Press(one.AsItIsCommand);
        _ui.Run(() => (one.IsAsItIs, one.AsItIsButton)).ShouldBe((true, "Undo"));
        Press(one.AsItIsCommand);
        _ui.Run(() => (one.IsAsItIs, one.AsItIsButton)).ShouldBe((false, "Add it as it is"));

        Press(mark.MoveCommand);
        _ui.Run(() => (mark.IsMoved, mark.MoveText, mark.OffersAsItIs)).ShouldBe((true, "Undo", false));
    }

    /// <summary>AC-37: whose value goes to the site, in which header.</summary>
    [Fact]
    public async Task A_header_names_what_it_is_filled_from()
    {
        await OpenAsync();

        QuestionLine[] lines = _ui.Run(() => Row(Fixtures.ImportRemoteOnly).Lines.ToArray());
        int header = Array.FindIndex(lines, line => line.Label == "Key");
        (lines[header].Text, lines[header].Beside).ShouldBe(("Authorization", ConnectionSentences.NeededStill));
        (lines[header + 1].Label, lines[header + 1].Text, lines[header + 1].Beside).ShouldBe(("From", "CALENDAR_TOKEN", ConnectionSentences.SentInThisHeader));
        lines.ShouldContain(line => line.Label == "Site" && line.Text == "calendar.example.com");
    }

    /// <summary>AC-47: which package, whether its version is fixed, that it can change all the same, and code in the command itself.</summary>
    [Fact]
    public async Task A_command_that_fetches_or_holds_code_says_so()
    {
        string[] Of(ConnectionCode? code, string? refused = null)
        {
            ImportForm form = new() { Refused = refused, Command = [new ImportText([new ImportPiece("run")])], Code = code };
            _import.Next = new ConnectionImportRead(Fixtures.ImportList with { Rows = [new ImportRow(0, "x", "x", form)] });
            return _ui.Run(() => new ConnectionImportViewModel(_page, _import.Next.Import!).Rows[0].Lines.Skip(1).Select(line => line.Text + line.Literal + line.After).ToArray());
        }

        await OpenAsync();
        Of(new ConnectionCode { CannotTell = false, Fetches = true, Packages = ["a"] }).ShouldBe([ConnectionSentences.ImportFetchesThis, "a"]);
        Of(new ConnectionCode { CannotTell = false, Fetches = true }).ShouldBe([ConnectionSentences.ImportFetchesUnknown]);
        string[] isFixed = Of(new ConnectionCode { CannotTell = false, Fetches = true, Packages = ["a@1.0.0"], IsFixed = true });
        isFixed.ShouldBe(["It fetches this from the network when it starts, and runs it: a, version 1.0.0. What that package fetches when it runs can still change. Saffron wouldn't ask you then, and a fixed version doesn't mean that it is safe."]);
        Of(new ConnectionCode { CannotTell = false, HasCode = true }).ShouldBe([ConnectionSentences.HasCode]);
        Of(new ConnectionCode { HasCode = true, Fetches = true }).ShouldBe([ConnectionSentences.ImportFetchesUnknown, ConnectionSentences.HasCode, ConnectionSentences.CannotTell]);
        Of(null).ShouldBe([ConnectionSentences.CannotTell], "silence would look like a word for it");
        Of(null, "No.").ShouldBeEmpty();
    }

    /// <summary>One file can name two servers the same, in two of its folders: each control says which it is of.</summary>
    [Fact]
    public async Task Two_servers_of_one_name_are_told_apart_by_a_screen_reader()
    {
        await OpenAsync();
        ConnectionImportRow one = Row(Fixtures.ImportRemote), other = Row(Fixtures.ImportRemoteOnly), alone = Row(Fixtures.ImportProgram);

        one.Name.ShouldBe(other.Name);
        string[] Said(ConnectionImportRow row) => _ui.Run(() =>
            new[] { row.ChooseName, row.IdFieldName, row.RestName, row.CommandFormName, row.WebFormName, row.AsItIsName, row.DesignId }.Concat(row.Marks.SelectMany(mark => new[] { mark.ShowName, mark.MoveName })).ToArray());
        Said(one).Intersect(Said(other)).ShouldBeEmpty();
        Said(one)[0].ShouldBe("Add calendar, number 5 on the list, off");
        Said(alone)[0].ShouldBe($"Add {alone.Name}, off");
    }

    /// <summary>AC-38: what was agreed to was agreed to of another command.</summary>
    [Fact]
    public async Task Moving_a_key_takes_back_as_it_is()
    {
        await OpenAsync();
        ConnectionImportRow row = Row(Fixtures.ImportMovableKey);
        ConnectionImportMark mark = _ui.Run(() => row.Marks.Single());
        Press(row.AsItIsCommand);
        Press(mark.MoveCommand);
        Press(mark.MoveCommand);

        _ui.Run(() => (mark.IsMoved, row.OffersAsItIs, row.IsAsItIs)).ShouldBe((false, true, false));
    }

    /// <summary>AC-38: it was said of the other form.</summary>
    [Fact]
    public async Task The_other_form_takes_back_as_it_is()
    {
        await OpenAsync();
        ConnectionImportRow row = Row(Fixtures.ImportRemote);
        Press(row.AsItIsCommand);
        _ui.Run(() => (row.HasTwoForms, row.IsAsItIs)).ShouldBe((true, true));

        Press(row.UseWebServerCommand);
        _ui.Run(() => row.IsAsItIs).ShouldBeFalse();
        Press(row.UseCommandCommand);

        _ui.Run(() => (row.OffersAsItIs, row.IsAsItIs)).ShouldBe((true, false));
    }

    // --- choosing

    [Fact]
    public async Task What_is_chosen_is_added_as_it_was_shown_and_the_page_goes_to_the_first()
    {
        await OpenAsync();
        Press(Row(Fixtures.ImportWebServer).ChooseCommand);
        Press(Row(Fixtures.ImportProgram).ChooseCommand);
        _ui.Post(() => Row(Fixtures.ImportProgram).Id = " my-tasks ");
        _ui.Run(() => (List.ChosenText, List.AddText)).ShouldBe(("2 of 9 chosen. Room for 61 more.", "Add 2 connections"));

        await PressAsync(List.AddCommand);

        _import.Calls.ShouldContain("add v0: my-tasks, docs");
        _import.Chosen.ShouldAllBe(choice => choice.Form == ImportFormKind.AsWritten && !choice.AsItIs && choice.Move.Count == 0);
        _ui.Run(() => _page.Import).ShouldBeNull();
        ConnectionsState after = FakeConnectionSettings.State(new ConnectionRow(ConnectionRef.User("docs"), string.Empty, [], ConnectionRunState.NotRunning) { Web = FakeConnectionSettings.WebOf("https://docs.example.com/mcp") },
            new ConnectionRow(ConnectionRef.User("my-tasks"), "npx", [], ConnectionRunState.NeedsValue));
        _settings.Publish(after with { Groups = [after.Groups[0] with { Version = "v0+" }] });
        await _ui.Until(() => _page.Detail?.Name == "my-tasks");
        _focus[^1].ShouldBe((ConnectionsFocus.ImportButton, null));
        const string Done = "2 connections were added. Nothing was started or contacted. You still have to enter values for my-tasks (TASKS_HOME and TASKS_NOTE).";
        _said.ShouldContain(Done);
        _ui.Run(() => (_page.ImportDone, _page.HasNotices)).ShouldBe((Done, true));

        // The link goes to the first that needs something, from wherever the user is by then (DQ-377).
        _ui.Run(() => _page.HasNeeding).ShouldBeTrue();
        _ui.Post(() => _page.Groups[0].Rows[0].SelectCommand.Execute(null));
        await _ui.Until(() => _page.Detail?.Name == "docs");
        Press(_page.OpenNeedingCommand);
        await _ui.Until(() => _page.Detail?.Name == "my-tasks");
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

    /// <summary>AC-44: the keychain's no and the database's are two things.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Values_that_were_not_kept_are_said_and_the_connection_is_there(bool isDatabase)
    {
        await OpenAsync();
        _import.Answer = _ => Task.FromResult(new ConnectionImportResult(ConnectionChange.Done with { Version = "v1" })
        {
            Added = [new ImportedConnection(0, ConnectionRef.User("tasks"), ["TASKS_HOME", "TASKS_NOTE", "TASKS_TOKEN"])],
            Keychain = isDatabase ? SecretStoreProblem.None : SecretStoreProblem.Locked,
            IsDatabaseStopped = isDatabase,
        });
        Press(Row(Fixtures.ImportProgram).ChooseCommand);

        await PressAsync(List.AddCommand);

        _ui.Run(() => (_page.Import, _page.Problem)).ShouldBe((null, isDatabase ? ConnectionSentences.ImportedWithoutDatabase : ConnectionSentences.ImportedWithoutValues));
        _said.ShouldContain("1 connection was added. Nothing was started or contacted. You still have to enter values for tasks (TASKS_HOME, TASKS_NOTE and TASKS_TOKEN).");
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
            () => _page.Import!.CancelCommand.Execute(null), () => _keyboard.Press(new KeyChord(KeyModifiers.None, KeyNames.Escape)).ShouldBeTrue(), () => _page.Groups[0].Rows[0].SelectCommand.Execute(null), () => _page.OpenAddCommand.Execute(null), _page.Hide,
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
            _ui.Run(() => (row.Marks[0].Revealed, mark.Revealed)).ShouldBe((null, null), "nothing that was shown stays");
            _keyboard.Listening(new KeyChord(KeyModifiers.None, KeyNames.Escape)).ShouldBe(0);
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

    /// <summary>AC-41: the reading itself ends, on every way out of the page's import.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Leaving_stops_a_reading_quietly(bool hides)
    {
        CancellationToken given = default;
        TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _import.ReadingUntil = async token =>
        {
            given = token;
            await using CancellationTokenRegistration end = token.Register(ended.SetResult);
            await ended.Task;
            throw new OperationCanceledException(token);
        };
        _ui.Post(_page.Show);
        await _ui.Until(() => _page.IsRead);
        Task opening = PressAsync(_page.OpenImportCommand);
        await _import.Asked;

        _ui.Post(hides ? _page.Hide : () => _page.OpenAddCommand.Execute(null));

        await opening;
        given.IsCancellationRequested.ShouldBeTrue();
        _ui.Run(() => (_page.Import, _page.Problem)).ShouldBe((null, string.Empty));
    }

    /// <summary>AC-42: another change came first. Nothing is tried again by itself; the user's next press is of what is there now.</summary>
    [Fact]
    public async Task A_file_that_changed_meanwhile_waits_for_another_press()
    {
        await OpenAsync();
        _import.Answer = _ => Task.FromResult(new ConnectionImportResult(new ConnectionChange(ConnectionChangeOutcome.FileChanged)));
        Press(Row(Fixtures.ImportProgram).ChooseCommand);
        await PressAsync(List.AddCommand);

        _import.Calls.Count(call => call.StartsWith("add", StringComparison.Ordinal)).ShouldBe(1);
        _ui.Run(() => (_page.HasProblem, Row(Fixtures.ImportProgram).IsChosen)).ShouldBe((true, true));

        ConnectionsState now = FakeConnectionSettings.State();
        _settings.Publish(now with { Groups = [now.Groups[0] with { Version = "v9" }] });
        await _ui.Until(() => _page.See().Version == "v9");
        _import.Answer = null;
        await PressAsync(List.AddCommand);

        _import.Calls.ShouldContain("add v9: tasks");
        _ui.Run(() => _page.Import).ShouldBeNull();
    }

    /// <summary>AC-43: said before anything is chosen.</summary>
    [Fact]
    public async Task How_many_there_is_room_for_is_said_from_the_start()
    {
        await OpenAsync(Fixtures.ImportListTooLong);

        _ui.Run(() => List.ChosenText).ShouldBe("0 of 9 chosen. Room for 2 more.");
    }

    /// <summary>AC-43: long lines are drawn a part at a time too, and can't be chosen before.</summary>
    [Fact]
    public async Task Long_arguments_are_drawn_a_part_at_a_time()
    {
        string argument = new('a', ConnectionImportRow.CharactersShown / 2);
        ImportForm form = new() { Command = [.. Enumerable.Range(0, 5).Select(_ => new ImportText([new ImportPiece(argument)]))], Code = new ConnectionCode() };
        await OpenAsync(Fixtures.ImportList with { Rows = [new ImportRow(0, "long", "long", form)] });
        ConnectionImportRow row = _ui.Run(() => List.Rows[0]);

        _ui.Run(() => (row.Lines.Count, row.HasMore, row.CanChoose)).ShouldBe((2, true, false));
        Press(row.ShowRestCommand);
        await _ui.Until(() => row.CanChoose);
        _ui.Run(() => (row.Lines.Count, row.HasMore)).ShouldBe((6, false));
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

        await _ui.Until(() => row.Lines.Count == 201);
        _ui.Run(() => (row.HasMore, row.CanChoose)).ShouldBe((false, true));
        could.ShouldBe([(true, 201)]);
    }

    /// <summary>AC-33: the button goes only when what comes after it can take the keyboard.</summary>
    [Fact]
    public async Task Show_the_rest_hands_the_keyboard_on_before_it_goes()
    {
        ImportForm form = new() { Command = [.. Enumerable.Range(0, 200).Select(at => new ImportText([new ImportPiece("word" + at)]))] };
        await OpenAsync(Fixtures.ImportList with { Rows = [new ImportRow(0, "long", "long", form)] });
        ConnectionImportRow row = _ui.Run(() => List.Rows[0]);
        await _ui.Until(() => row.Lines.Count == ConnectionImportRow.LinesShown);
        List<(object? Item, bool CanChoose)> asked = [];
        List<bool> shown = [];
        _ui.Post(() =>
        {
            _page.FocusAsked += (focus, item) => asked.Add((focus == ConnectionsFocus.ImportRest ? item : focus, row.CanChoose));
            row.PropertyChanged += (_, changed) =>
            {
                if (changed.PropertyName == nameof(row.HasMore) && !row.HasMore)
                {
                    shown.Add(asked.Count == 1);
                }
            };
        });

        Press(row.ShowRestCommand);
        Press(row.ShowRestCommand);

        await _ui.Until(() => !row.HasMore);
        asked.ShouldBe([(row, true)]);
        shown.ShouldAllBe(after => after);
        _ui.Run(() => row.Lines.Count).ShouldBe(201);
    }

    [Fact]
    public async Task The_last_more_servers_hand_the_keyboard_to_the_first_new_one()
    {
        await OpenAsync(Fixtures.ImportList with { Rows = [.. Enumerable.Range(0, 120).Select(at => Fixtures.ImportProgram with { Row = at, Id = "tasks-" + at })] });
        ConnectionImportViewModel list = List;
        _focus.Clear();
        Press(list.ShowMoreCommand);
        await _ui.Until(() => list.Rows.Count == 100);
        _focus.ShouldBeEmpty("the button is still there");
        bool? wasThere = null;
        _ui.Post(() => list.PropertyChanged += (_, changed) => wasThere ??= changed.PropertyName == nameof(list.HasMore) ? _focus.Count == 1 : null);

        Press(list.ShowMoreCommand);

        _focus.ShouldBe([(ConnectionsFocus.ImportNew, _ui.Run(() => list.Rows[100]))]);
        wasThere.ShouldBe(true);
    }

    /// <summary>AC-43: with long commands fewer are drawn together, and none is left out.</summary>
    [Fact]
    public async Task Fewer_servers_are_drawn_together_when_their_commands_are_long()
    {
        ImportForm form = new() { Command = [.. Enumerable.Range(0, 49).Select(at => new ImportText([new ImportPiece("word" + at)]))] };
        await OpenAsync(Fixtures.ImportList with { Rows = [.. Enumerable.Range(0, 25).Select(at => new ImportRow(at, "long", "long-" + at, form))] });
        ConnectionImportViewModel list = List;
        await _ui.Until(() => list.Rows.Count == 10);
        _ui.Run(() => (List.HasMore, List.MoreText)).ShouldBe((true, ConnectionSentences.ShowMoreServers(10)));

        Press(List.ShowMoreCommand);
        await _ui.Until(() => list.Rows.Count == 20);
        _ui.Run(() => (List.HasMore, List.MoreText)).ShouldBe((true, ConnectionSentences.ShowMoreServers(5)));
        Press(List.ShowMoreCommand);
        await _ui.Until(() => list.Rows.Count == 25);
        _ui.Run(() => List.HasMore).ShouldBeFalse();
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
