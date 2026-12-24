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

/// <summary>Issue #86, AC-31 to AC-58: a command line, settings and values in the Add form and on a connection's page, on a service that answers from memory.</summary>
public sealed class ConnectionCommandFormTests : IDisposable
{
    private const string Key = "made-up-value-86ff";

    private static readonly ConnectionRef Notes = ConnectionRef.User("notes");

    private readonly TestDispatcher _ui = new();
    private readonly TestKeyboard _keyboard = new();
    private readonly FakeConnectionSettings _settings = new(FakeConnectionSettings.State(Row()));
    private readonly FakeWorld _world = new(TimeProvider.System);
    private readonly List<string> _said = [];
    private readonly List<(ConnectionsFocus Focus, object? Item)> _focus = [];
    private readonly ConnectionsViewModel _page;

    public ConnectionCommandFormTests()
    {
        _page = new ConnectionsViewModel(new ConnectionsServices(_settings, _settings, _world.Threads, new DialogPresenter(_keyboard), _keyboard, _ui));
        _page.Announced += _said.Add;
        _page.FocusAsked += (focus, item) => _focus.Add((focus, item));
    }

    public void Dispose()
    {
        _ui.Post(_page.Hide);
        foreach (string said in _said)
        {
            said.ShouldNotContain(Key);
            said.ShouldNotContain("TOKEN");
        }

        _settings.Calls.ShouldAllBe(call => !call.Contains(Key, StringComparison.Ordinal) || call.Contains("left", StringComparison.Ordinal));
        _settings.AskedForPrograms.ShouldAllBe(text => !text.Contains(Key, StringComparison.Ordinal));
    }

    private static ConnectionRow Row(string id = "notes", string command = "npx", params string[] arguments) =>
        new(ConnectionRef.User(id), command, arguments, ConnectionRunState.NotRunning) { CanEditCommand = true };

    private ConnectionAddViewModel Add => _page.Add;

    private ConnectionCommandForm Form => _ui.Run(() => _page.IsAdding ? _page.Add.Form : _page.Detail!.Form);

    private ConnectionDetailViewModel Detail => _ui.Run(() => _page.Detail!);

    private async Task ShowAsync(params ConnectionRow[] rows)
    {
        if (rows.Length > 0)
        {
            _settings.Publish(FakeConnectionSettings.State(rows));
        }

        _ui.Post(_page.Show);
        await _ui.Until(() => _page.IsRead);
    }

    private async Task OpenAddAsync()
    {
        await ShowAsync();
        Press(_page.OpenAddCommand);
        _ui.Post(() => Add.Name = "new");
        _said.Clear();
        _focus.Clear();
    }

    private void Press(IRelayCommand command) => _ui.Post(() => command.Execute(null));

    private Task PressAsync(IAsyncRelayCommand command) => _ui.RunAsync(() => command.ExecuteAsync(null));

    /// <summary>The field is left, and what is asked of the engine about it is answered.</summary>
    private Task LookAsync() => _ui.RunAsync(() => Form.RecogniseAsync());

    private async Task TypeAsync(string? command = null, string? arguments = null)
    {
        ConnectionCommandForm form = Form;
        _ui.Post(() =>
        {
            form.Command = command ?? form.Command;
            form.Arguments = arguments ?? form.Arguments;
        });
        await LookAsync();
    }

    private (string Command, string Arguments) Fields => _ui.Run(() => (_page.IsAdding ? _page.Add.Form : _page.Detail!.Form) is { } form ? (form.Command, form.Arguments) : default);

    private string[] Parts => _ui.Run(() => (_page.IsAdding ? _page.Add.Form : _page.Detail!.Form).LineParts.Select(part => part.Text).ToArray());

    private ConnectionSettingOffer[] Offers => _ui.Run(() => (_page.IsAdding ? _page.Add.Form : _page.Detail!.Form).Offers.ToArray());

    private (string Name, string Value)[] Values => _ui.Run(() => (_page.IsAdding ? _page.Add.Form : _page.Detail!.Form).Values.Select(value => (value.NameText, value.ValueText)).ToArray());

    // --- AC-32: when

    [Fact]
    public async Task A_paste_is_looked_at_by_itself_and_typing_is_not()
    {
        await OpenAddAsync();
        foreach (string typed in new[] { "n", "np", "npx", "npx ", "npx -", "npx -y" })
        {
            _ui.Post(() => Add.Command = typed);
        }

        _ui.Post(() => Add.Arguments = "T");
        _ui.Run(() => (Add.Form.HasLine, Add.Form.HasValues)).ShouldBe((false, false));

        _ui.Post(() => Add.Arguments = $"T\nTOKEN={Key}");
        await _ui.Until(() => Add.Form.Offers.Count == 1);

        Fields.ShouldBe(("npx -y", "T"));
        _ui.Run(() => Add.Form.HasLine).ShouldBeTrue("both fields are looked at");
    }

    // --- AC-33, AC-35, AC-36: a line

    [Fact]
    public async Task A_line_is_offered_as_its_parts_and_split_into_the_fields()
    {
        await OpenAddAsync();
        await TypeAsync("npx -y '@a/b c'", "--mine");

        Parts.ShouldBe(["npx", "-y", "@a/b c"]);
        Fields.ShouldBe(("npx -y '@a/b c'", "--mine"));
        _ui.Run(() => (Form.CanSplit, Form.CanPutBack)).ShouldBe((true, false));
        _said.ShouldBe([ConnectionSentences.LineFound]);
        _focus.Select(each => each.Focus).ShouldBe([ConnectionsFocus.FormShown], "recognising moves no focus");

        await PressAsync(Add.SaveCommand);
        _settings.Calls.ShouldBeEmpty();
        _ui.Run(() => _page.Problem).ShouldBe(ConnectionSentences.SplitOrChange);
        _focus[^1].Focus.ShouldBe(ConnectionsFocus.FormSplit);

        Press(Form.SplitCommand);
        Fields.ShouldBe(("npx", "-y\n@a/b c\n--mine"));
        _focus[^1].Focus.ShouldBe(ConnectionsFocus.FormCommand);
        _ui.Run(() => Form.HasLine).ShouldBeFalse();
        _settings.Calls.ShouldBeEmpty("it adds nothing");

        await PressAsync(Add.SaveCommand);
        _settings.Calls.ShouldBe(["add v0 new npx [-y|@a/b c|--mine]"]);
        _settings.AskedForPrograms.ShouldBeEmpty("no path is in it");
    }

    [Fact]
    public async Task Another_text_takes_the_offer_away()
    {
        await OpenAddAsync();
        await TypeAsync("npx -y");
        _ui.Post(() => Add.Command = "npx -");
        _ui.Run(() => (Form.HasLine, Form.CanSplit)).ShouldBe((false, false));
    }

    [Theory]
    [InlineData("npx a | b", ": |")]
    [InlineData("npx 'a", "a quote isn't closed")]
    [InlineData("npx ''", "an argument is empty")]
    public async Task A_line_that_is_not_understood_stays_as_it_is_and_is_not_added(string line, string said)
    {
        await OpenAddAsync();
        await TypeAsync(line);

        _ui.Run(() => Form.LineProblem).ShouldContain(said);
        _said.ShouldBe([ConnectionSentences.LineNotSplit], "without the sign");
        await PressAsync(Add.SaveCommand);

        Fields.Command.ShouldBe(line);
        _settings.Calls.ShouldBeEmpty();
        _ui.Run(() => _page.Problem).ShouldBe(ConnectionSentences.NotAProgram);
        _focus[^1].Focus.ShouldBe(ConnectionsFocus.FormCommand);
    }

    [Theory]
    [InlineData("/opt/My App/server")]
    [InlineData("/opt/My App (1)/server")]
    public async Task A_program_with_a_space_in_its_path_is_one_program_when_it_is_there(string program)
    {
        _settings.Programs.Add(program);
        await OpenAddAsync();
        _ui.Post(() => Add.Command = program);
        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBe([$"add v0 new {program} []"]);

        // Its page asks the same of the saved command once it is open.
        _settings.AskedForPrograms.Distinct().ShouldBe([program]);
    }

    [Theory]
    [InlineData("/opt/My App/server -y", "/opt/My App/server", "-y")]
    [InlineData("  /opt/My App/server  -y", "/opt/My App/server", "-y")]
    [InlineData("/opt/My App/server", "/opt/My", "App/server")]
    [InlineData("/opt/npx -y", "/opt/npx", "-y")]
    public async Task What_is_there_is_the_program_and_the_rest_its_arguments(string line, string program, string arguments)
    {
        _settings.Programs.Add(line.Contains(" -y", StringComparison.Ordinal) ? program : "/opt/other");
        await OpenAddAsync();
        await TypeAsync(line);
        _ui.Run(() => _page.Problem).ShouldBeEmpty();

        Parts.ShouldBe([program, arguments]);
        Press(Form.SplitCommand);
        Fields.ShouldBe((program, arguments));
    }

    [Fact]
    public async Task A_sign_in_a_path_that_is_there_is_part_of_it()
    {
        _settings.Programs.Add("/opt/My App (1)/server");
        await OpenAddAsync();
        await TypeAsync($"/opt/My App (1)/server TOKEN={Key} -y");

        Parts.ShouldBe(["/opt/My App (1)/server", "-y"]);
        Fields.Command.ShouldBe("/opt/My App (1)/server -y");
        _settings.AskedForPrograms.ShouldBe(["/opt/My App (1)/server"]);
        Offers.ShouldHaveSingleItem();
    }

    /// <summary>The key is out of the plain text before the engine is asked, and is never in what it is asked.</summary>
    [Theory]
    [InlineData("/opt/x TOKEN=" + Key + " /y")]
    [InlineData("/opt/x 'TOKEN=" + Key + "' /y")]
    [InlineData("/usr/bin/docker run -eTOKEN=" + Key + " img")]
    [InlineData("/usr/bin/docker run --env=\"TOKEN=" + Key + "\" img")]
    [InlineData("/opt/x TOKEN=" + Key + " | y")]
    public async Task No_setting_is_in_a_path_that_is_looked_up(string line)
    {
        TaskCompletionSource answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.HoldProgramLength = answer.Task;
        await OpenAddAsync();
        Task looking = Task.CompletedTask;
        _ui.Post(() =>
        {
            Add.Command = line;
            looking = Form.RecogniseAsync();
        });

        if (!line.Contains('|', StringComparison.Ordinal))
        {
            Fields.Command.ShouldNotContain(Key);
        }

        _ui.Run(() => Form.HasLine).ShouldBeFalse("the program isn't known yet");
        answer.SetResult();
        await looking.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        _settings.AskedForPrograms.ShouldHaveSingleItem();
    }

    /// <summary>The first text is a line, the second one program; the engine's answer about the first comes after the second was typed.</summary>
    [Theory]
    [InlineData("npx")]
    [InlineData("/opt/c")]
    public async Task An_answer_about_another_text_is_dropped(string now)
    {
        TaskCompletionSource answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.HoldProgramLength = answer.Task;
        await OpenAddAsync();
        Task looking = Task.CompletedTask;
        _ui.Post(() =>
        {
            Add.Command = "/opt/a b";
            looking = Form.RecogniseAsync();
            Add.Command = now;
        });
        answer.SetResult();
        await looking.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        Fields.Command.ShouldBe(now);
        _ui.Run(() => (Form.HasLine, Form.HasLineProblem)).ShouldBe((false, false));
    }

    /// <summary>A setting is answered while the engine is still asked: the program is known all the same.</summary>
    [Fact]
    public async Task An_answer_to_a_setting_does_not_lose_the_program()
    {
        TaskCompletionSource answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.HoldProgramLength = answer.Task;
        _settings.Programs.Add("/opt/a b");
        await OpenAddAsync();
        Task looking = Task.CompletedTask;
        _ui.Post(() =>
        {
            Add.Command = "/opt/a b -y MODE=left";
            looking = Form.RecogniseAsync();
            Form.Offers[0].LeaveCommand.Execute(null);
        });
        answer.SetResult();
        await looking.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        Parts.ShouldBe(["/opt/a b", "-y", "MODE=left"]);
    }

    // --- AC-37 to AC-41: settings

    [Fact]
    public async Task A_setting_in_front_of_the_program_is_kept_or_taken_out()
    {
        await OpenAddAsync();
        await TypeAsync($"TOKEN={Key} MODE=x npx -y");

        Fields.Command.ShouldBe("npx -y");
        Offers.Select(offer => (offer.Name, offer.CanKeep, offer.CanLeave, offer.CanTakeOut)).ShouldBe([("TOKEN", true, false, true), ("MODE", true, false, true)]);
        _said.ShouldBe([$"{ConnectionSentences.SettingsFound} {ConnectionWords.ValueReach}"]);
        _ui.Run(() => (Form.HasLine, Form.CanSplit)).ShouldBe((true, false));

        await PressAsync(Add.SaveCommand);
        (_settings.Calls.Count, _ui.Run(() => _page.Problem)).ShouldBe((0, ConnectionSentences.ChooseFirst));
        _focus[^1].ShouldBe((ConnectionsFocus.FormOffer, Offers[0]));

        ConnectionSettingOffer second = Offers[1];
        Press(Offers[0].KeepCommand);
        _focus[^1].ShouldBe((ConnectionsFocus.FormOffer, second));
        Press(second.TakeOutCommand);
        _focus[^1].Focus.ShouldBe(ConnectionsFocus.FormCommand);
        Values.ShouldBe([("TOKEN", Key)]);
        Press(Form.SplitCommand);
        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBe(["add v0 new npx [-y] given TOKEN"]);
        _settings.Given.ShouldHaveSingleItem().Value.Reveal().ShouldBe(Key);
        Values.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true, "npx", "-y")]
    [InlineData(false, "env", "MODE=left\nnpx\n-y")]
    public async Task Env_goes_with_the_last_of_its_settings(bool keep, string command, string arguments)
    {
        await OpenAddAsync();
        await TypeAsync($"env TOKEN={Key} MODE=left npx -y");

        Press(Offers[0].KeepCommand);
        Press(keep ? Offers[0].KeepCommand : Offers[0].LeaveCommand);
        Press(Form.SplitCommand);

        Fields.ShouldBe((command, arguments));
        await LookAsync();
        Offers.ShouldBeEmpty("what was left isn't asked about again");
    }

    [Fact]
    public async Task A_setting_that_is_left_goes_back_where_it_was_as_it_was()
    {
        await OpenAddAsync();
        await TypeAsync("npx --mode MODE=\"left x\" -y");
        Offers.ShouldHaveSingleItem().Note.ShouldBe("--mode, before it, stays as an argument.");
        Fields.Command.ShouldBe("npx --mode -y");

        Press(Offers[0].LeaveCommand);

        Fields.Command.ShouldBe("npx --mode MODE=\"left x\" -y");
        Parts.ShouldBe(["npx", "--mode", "MODE=left x", "-y"]);
        await TypeAsync(arguments: "a\nMODE='left'\n\nb");
        (Fields.Arguments, Offers.Single().Note).ShouldBe(("a\n\nb", ConnectionSentences.QuotesLeftOut));
        Press(Offers[0].LeaveCommand);
        Fields.Arguments.ShouldBe("a\nMODE='left'\n\nb");
        await LookAsync();
        Offers.ShouldBeEmpty();
    }

    [Fact]
    public async Task With_another_text_around_it_a_setting_goes_to_the_end()
    {
        await OpenAddAsync();
        await TypeAsync(arguments: "MODE=left\na");
        _ui.Post(() => Add.Arguments = "a\nb");

        Press(Offers[0].LeaveCommand);

        Fields.Arguments.ShouldBe("a\nb\nMODE=left");
    }

    [Fact]
    public async Task A_name_no_value_can_have_is_hidden_too_and_the_keychain_is_not_offered()
    {
        await OpenAddAsync();
        await TypeAsync("npx", $"UV_PUBLISH_TOKEN={Key}");

        Fields.Arguments.ShouldBeEmpty();
        ConnectionSettingOffer offer = Offers.ShouldHaveSingleItem();
        (offer.CanKeep, offer.CanLeave, offer.CanTakeOut).ShouldBe((false, true, true));
        offer.Text.ShouldStartWith("UV_PUBLISH_TOKEN is a name that can change");
        await PressAsync(Add.SaveCommand);
        _settings.Calls.ShouldBeEmpty();
        Press(offer.TakeOutCommand);
        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBe(["add v0 new npx []"]);
    }

    [Theory]
    [InlineData("docker run -i -e TOKEN=" + Key + " img", "docker run -i -e TOKEN img", "run|-i|-e|TOKEN|img", "run|-i|img")]
    [InlineData("docker run -eTOKEN=" + Key + " img", "docker run -eTOKEN img", "run|-eTOKEN|img", "run|img")]
    [InlineData("podman container run --env=TOKEN=" + Key + " img", "podman container run --env=TOKEN img", "container|run|--env=TOKEN|img", "container|run|img")]
    public async Task Docker_is_told_the_name(string line, string shown, string kept, string takenOut)
    {
        await OpenAddAsync();
        await TypeAsync(line);
        Fields.Command.ShouldBe(shown);
        Offers.ShouldHaveSingleItem().HasNote.ShouldBeFalse();

        // There is no Take it out for one that can be kept: that is done to the value's row, and the argument in the field.
        Press(Offers[0].KeepCommand);
        Parts.Skip(1).ShouldBe(kept.Split('|'));

        Press(Form.PutBackCommand);
        Fields.Command.ShouldBe(line);
        Values.ShouldBeEmpty();
        await TypeAsync(line.Replace("TOKEN", "UV_TOKEN", StringComparison.Ordinal));
        Press(Offers[0].TakeOutCommand);
        Parts.Skip(1).ShouldBe(takenOut.Split('|'));
    }

    [Fact]
    public async Task Dockers_option_and_its_setting_are_two_arguments_wherever_they_go()
    {
        await OpenAddAsync();
        await TypeAsync("docker", "run\n-e MODE=left\nimg");
        Fields.Arguments.ShouldBe("run\n-e\nMODE\nimg");
        _ui.Post(() => Add.Arguments = "run\n-e\nMODE\nother");

        Press(Offers[0].LeaveCommand);

        Fields.Arguments.ShouldBe("run\n-e MODE=left\nother", "as it was typed, where the option stands");
    }

    [Fact]
    public async Task A_line_that_is_put_back_is_offered_again_with_all_of_it()
    {
        string line = $"TOKEN={Key} npx MODE=left";
        await OpenAddAsync();
        await TypeAsync(line);
        _ui.Run(() => Form.CanPutBack).ShouldBeTrue();
        Press(Offers[0].KeepCommand);
        Press(Offers[0].LeaveCommand);

        Press(Form.PutBackCommand);

        Fields.Command.ShouldBe(line);
        _ui.Run(() => (Form.HasLine, Form.HasValues)).ShouldBe((false, false));
        await PressAsync(Add.SaveCommand);
        Offers.Select(offer => offer.Name).ShouldBe(["TOKEN", "MODE"]);
        _settings.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_setting_alone_is_no_program()
    {
        await OpenAddAsync();
        await TypeAsync($"TOKEN={Key}");

        Fields.Command.ShouldBeEmpty();
        Press(Offers[0].KeepCommand);
        await PressAsync(Add.SaveCommand);

        (_settings.Calls.Count, _ui.Run(() => (_page.Problem, Form.HasLine))).ShouldBe((0, (ConnectionSentences.CommandMissing, false)));
        Values.ShouldBe([("TOKEN", Key)]);
    }

    // --- AC-42 to AC-45: values

    [Fact]
    public async Task A_value_is_added_by_hand_and_two_of_one_name_are_refused()
    {
        await OpenAddAsync();
        _ui.Post(() => Add.Command = "npx");
        Press(Form.AddValueCommand);
        _said.ShouldBe([ConnectionWords.ValueReach]);
        ConnectionFormValue first = _ui.Run(() => Form.Values[0]);
        _focus[^1].ShouldBe((ConnectionsFocus.FormValue, first));
        await PressAsync(Add.SaveCommand);
        _ui.Run(() => _page.Problem).ShouldBe(ConnectionSentences.ValueNameMissing);
        _ui.Post(() => first.NameText = " TOKEN ");
        await PressAsync(Add.SaveCommand);
        _ui.Run(() => _page.Problem).ShouldBe(ConnectionSentences.ValueTextMissing);
        _ui.Post(() => first.ValueText = Key);
        await TypeAsync(arguments: "TOKEN=other");
        Press(Offers[0].KeepCommand);

        await PressAsync(Add.SaveCommand);
        _ui.Run(() => _page.Problem).ShouldBe(ConnectionSentences.TwoOfOneName);
        _settings.Calls.ShouldBeEmpty();

        Press(_ui.Run(() => Form.Values[1].RemoveCommand));
        await PressAsync(Add.SaveCommand);
        _settings.Calls.ShouldBe(["add v0 new npx [] given TOKEN"]);
        first.ToString().ShouldNotBeNull().ShouldNotContain(Key);
    }

    [Theory]
    [InlineData(false, ConnectionSentences.NotAdded)]
    [InlineData(true, ConnectionSentences.ValueLeft)]
    public async Task A_refusal_empties_the_values_and_keeps_the_rest(bool leaves, string said)
    {
        await OpenAddAsync();
        await TypeAsync("npx", $"-y\nTOKEN={Key}");
        Press(Offers[0].KeepCommand);
        _settings.Answer(new ConnectionChange(ConnectionChangeOutcome.ValueNotKept, "The keychain didn't take a value.", SecretStoreProblem.Locked) { LeavesValue = leaves });

        await PressAsync(Add.SaveCommand);

        _ui.Run(() => _page.Problem).ShouldBe($"The keychain didn't take a value. {said}");
        Values.ShouldBe([("TOKEN", "")]);
        (Fields, _ui.Run(() => Add.Name)).ShouldBe((("npx", "-y"), "new"));
        _focus[^1].Focus.ShouldBe(ConnectionsFocus.FormValue);
    }

    /// <summary>The fields are empty from the moment the values are handed over, and a second press is the same one.</summary>
    [Fact]
    public async Task A_second_press_hands_over_nothing()
    {
        await OpenAddAsync();
        await TypeAsync("npx", $"TOKEN={Key}");
        Press(Offers[0].KeepCommand);
        TaskCompletionSource<ConnectionChange> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.Answer(() => answer.Task);
        Task one = Task.CompletedTask;
        Task two = Task.CompletedTask;
        _ui.Post(() => one = Add.SaveCommand.ExecuteAsync(null));
        Values.ShouldBe([("TOKEN", "")]);
        _ui.Post(() => two = Add.SaveCommand.ExecuteAsync(null));
        answer.SetResult(ConnectionChange.Done);
        await Task.WhenAll(one, two).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        _settings.Calls.ShouldHaveSingleItem();
        _ui.Run(() => _page.Problem).ShouldBeEmpty();
    }

    // --- AC-56: left

    [Fact]
    public async Task Going_to_another_connection_empties_the_values_and_keeps_their_names()
    {
        await OpenAddAsync();
        await TypeAsync($"TOKEN={Key} npx -y", $"KEY={Key}\nUV_X={Key}\n-v");
        Press(Offers.Single(offer => offer.Name == "KEY").KeepCommand);
        ConnectionSettingOffer waiting = Offers[0];

        Press(_ui.Run(() => _page.Groups[0].Rows[0].SelectCommand));
        Press(waiting.KeepCommand);
        Press(_page.OpenAddCommand);

        Values.ShouldBe([("KEY", ""), ("TOKEN", "")]);
        Offers.ShouldBeEmpty();
        _ui.Run(() => Form.WasEmptied).ShouldBeTrue();
        Fields.ShouldBe(("npx -y", "-v"));

        _ui.Post(_page.Hide);
        _ui.Run(() => (Add.Name, Add.Command, Add.Arguments, Add.Form.Values.Count, Add.Form.WasEmptied)).ShouldBe(("", "", "", 0, false));
    }

    // --- AC-58: a connection's own page

    [Fact]
    public async Task On_a_connections_page_only_what_is_new_is_asked_about()
    {
        await ShowAsync(Row(arguments: ["-y", "MODE=old"]) with { Values = [new ConnectionValueRow("OLD", ConnectionValueState.Kept)] });
        await TypeAsync(arguments: $"-y\nMODE=old\nTOKEN={Key}\nOLD={Key}");

        Offers.Select(offer => (offer.Name, offer.CanKeep, offer.CanLeave, offer.CanTakeOut)).ShouldBe([("TOKEN", true, true, false), ("OLD", false, true, true)]);
        Offers[1].Text.ShouldContain(ConnectionSentences.SettingListed);
        _ui.Run(() => Detail.IsCommandChanged).ShouldBeTrue();
        await PressAsync(Detail.SaveCommandCommand);
        _settings.Calls.ShouldBeEmpty();
        Press(Offers[1].TakeOutCommand);
        Press(Offers[0].KeepCommand);
        Fields.Arguments.ShouldBe("-y\nMODE=old");

        await PressAsync(Detail.SaveCommandCommand);

        _settings.Calls.ShouldBe(["command v0 notes npx [-y|MODE=old] given TOKEN"]);
        await _ui.Until(() => _page.Detail!.Row.Values.Count == 2);
        _ui.Run(() => (Detail.IsCommandChanged, Detail.Form.HasMore)).ShouldBe((false, false));
        Detail.Row.Values.ShouldBe([new ConnectionValueRow("OLD", ConnectionValueState.ForAnotherCommand), new ConnectionValueRow("TOKEN", ConnectionValueState.Kept)]);
    }

    [Fact]
    public async Task A_refused_save_asks_for_the_new_values_again()
    {
        await ShowAsync();
        await TypeAsync("/opt/x", $"TOKEN={Key}");
        Press(Offers[0].KeepCommand);
        _settings.Answer(new ConnectionChange(ConnectionChangeOutcome.NotWritten, "It wasn't written."));

        await PressAsync(Detail.SaveCommandCommand);

        _ui.Run(() => _page.Problem).ShouldBe($"It wasn't written. {ConnectionSentences.NotSavedValues}");
        (Fields.Command, Values.Single()).ShouldBe(("/opt/x", ("TOKEN", "")));
        _ui.Run(() => Detail.HasOldValue).ShouldBeFalse();
    }

    [Fact]
    public async Task Cancel_and_another_connection_empty_the_new_values()
    {
        await ShowAsync(Row(), Row("web"));
        await TypeAsync(arguments: $"TOKEN={Key}");
        Press(Offers[0].KeepCommand);
        Press(_ui.Run(() => _page.Groups[0].Rows[1].SelectCommand));
        Press(_ui.Run(() => _page.Groups[0].Rows[0].SelectCommand));
        Values.ShouldBe([("TOKEN", "")]);

        Press(Detail.CancelCommandCommand);
        _ui.Run(() => (Detail.Form.HasMore, Detail.IsCommandChanged)).ShouldBe((false, false));
    }

    // --- AC-47, AC-48

    [Fact]
    public async Task A_program_elsewhere_is_used_on_the_users_press()
    {
        await ShowAsync(Row(arguments: ["-y"]) with
        {
            State = ConnectionRunState.Failed,
            Problem = "Its program wasn't found, or can't be run.",
            MissingProgram = new ConnectionMissingProgram(IsNameOnly: true, "/home/me/.asdf/shims/npx"),
            Values = [new ConnectionValueRow("OLD", ConnectionValueState.Kept)],
        });
        _ui.Run(() => (Detail.IsMissingProgram, Detail.IsMissingName, Detail.HasUsualPlace, Detail.UsualPlace)).ShouldBe((true, true, true, "/home/me/.asdf/shims/npx"));

        await PressAsync(Detail.UseProgramCommand);

        _settings.Calls.ShouldBe(["command v0 notes /home/me/.asdf/shims/npx [-y]"]);
        await _ui.Until(() => !_page.Detail!.IsMissingProgram);
        _ui.Run(() => (Detail.CommandText, Detail.OffersKeptValues, Detail.State)).ShouldBe(("/home/me/.asdf/shims/npx", true, "Not running"));
        _said.ShouldAllBe(said => !said.Contains("npx", StringComparison.Ordinal));
    }

    // --- AC-50 to AC-54

    [Fact]
    public async Task A_setting_in_the_file_is_named_and_moved()
    {
        await ShowAsync(Row(arguments: ["-y", $"TOKEN={Key}", "MODE=fast", "OLD=x", "UV_X=y", "TWO=1", "TWO=2"]) with { Values = [new ConnectionValueRow("OLD", ConnectionValueState.Kept)] });

        _ui.Run(() => Detail.PlainSettings.Select(setting => (setting.Name, setting.CanMove, setting.Note)).ToArray()).ShouldBe(
        [
            ("TOKEN", true, ""), ("MODE", true, ""), ("OLD", false, ConnectionSentences.SettingListed), ("UV_X", false, ConnectionSentences.SettingRefused),
            ("TWO", false, ConnectionSentences.SettingTwice), ("TWO", false, ConnectionSentences.SettingTwice),
        ]);
        await PressAsync(_ui.Run(() => Detail.PlainSettings[0].MoveCommand));

        _settings.Calls.ShouldBe(["move v0 notes 1:TOKEN"]);
        _settings.Given.ShouldBeEmpty("no value is handed over");
        await _ui.Until(() => _page.Detail!.Values.Any(value => value.Name == "TOKEN"));
        _ui.Run(() => (Detail.OldValue, Detail.ArgumentsText, Detail.IsCommandChanged)).ShouldBe(
        (
            "TOKEN is in the keychain now. Its old value was in a plain file, and while the server ran, other programs and other accounts on this computer could see it. Backups and older copies of the file may still have it. Make a new one at the service it is for, turn the old one off there, and enter the new one here.",
            "-y\nMODE=fast\nOLD=x\nUV_X=y\nTWO=1\nTWO=2", false));
        _said.ShouldContain(ConnectionSentences.Moved);

        // The next one goes on from there, and it stands until the value is replaced.
        await PressAsync(_ui.Run(() => Detail.PlainSettings[0].MoveCommand));
        _settings.Calls[^1].ShouldBe("move v1 notes 1:MODE");
        await _ui.Until(() => _page.Detail!.Values.Any(value => value.Name == "MODE"));
        _ui.Run(() => Detail.OldValue).ShouldStartWith("TOKEN, MODE are in the keychain now. The old value of TOKEN, MODE was");
        _ui.Post(() =>
        {
            Detail.Values.Single(value => value.Name == "TOKEN").EnterCommand.Execute(null);
            Detail.ValueEntry!.ValueText = "new";
        });
        await PressAsync(_ui.Run(() => Detail.ValueEntry!.SaveCommand));
        _ui.Run(() => Detail.OldValue).ShouldStartWith("MODE is in the keychain now. Its old value");
        _ui.Post(_page.Hide);
        _ui.Run(() => Detail.HasOldValue).ShouldBeFalse();
    }

    /// <summary>The fields still have it, with what was typed: Save doesn't put it back into the file unseen.</summary>
    [Fact]
    public async Task A_setting_moved_while_the_command_is_changed_is_asked_about_at_save()
    {
        await ShowAsync(Row(arguments: ["-y", $"TOKEN={Key}"]));
        await TypeAsync(arguments: $"-y\nTOKEN={Key}\n-v");
        await PressAsync(_ui.Run(() => Detail.PlainSettings[0].MoveCommand));
        await _ui.Until(() => _page.Detail!.Values.Count == 1);
        Fields.Arguments.ShouldBe($"-y\nTOKEN={Key}\n-v", "what was typed stays");

        await PressAsync(Detail.SaveCommandCommand);

        _settings.Calls.ShouldBe(["move v0 notes 1:TOKEN"]);
        ConnectionSettingOffer offer = Offers.ShouldHaveSingleItem();
        (offer.CanKeep, offer.CanLeave, offer.CanTakeOut).ShouldBe((false, true, true));
        Press(offer.TakeOutCommand);
        await PressAsync(Detail.SaveCommandCommand);
        _settings.Calls[^1].ShouldBe("command v1 notes npx [-y|-v]");
    }

    [Fact]
    public async Task All_of_them_are_moved_in_one_change()
    {
        await ShowAsync(Row(arguments: [$"TOKEN={Key}", "-y", $"KEY={Key}", "UV_X=y"]));
        _ui.Run(() => (Detail.CanMoveAny, Detail.CanMoveAll)).ShouldBe((true, true));

        await PressAsync(Detail.MoveAllCommand);

        _settings.Calls.ShouldBe(["move v0 notes 0:TOKEN,2:KEY"]);
        await _ui.Until(() => _page.Detail!.PlainSettings.Count == 1);
        _ui.Run(() => (Detail.CanMoveAny, Detail.CanMoveAll)).ShouldBe((false, false));
    }

    [Fact]
    public async Task A_setting_deleted_by_hand_is_said_to_have_been_in_the_file()
    {
        await ShowAsync(Row(arguments: ["-y", $"TOKEN={Key}"]));
        await TypeAsync(arguments: "-y");
        await PressAsync(Detail.SaveCommandCommand);

        _ui.Run(() => Detail.OldValue).ShouldStartWith("The old value of TOKEN was in a plain file");
    }

    [Fact]
    public async Task A_saved_command_line_is_said_to_be_one_and_shown_in_its_parts()
    {
        _settings.Programs.Add("/usr/bin/npx");
        await ShowAsync(Row(command: $"/usr/bin/npx -y TOKEN={Key}"));
        await _ui.Until(() => _page.Detail!.IsCommandALine);
        _ui.Run(() => Detail.PlainSettings.Select(setting => (setting.Name, setting.CanMove, setting.Note)).Single()).ShouldBe(("TOKEN", false, ConnectionSentences.SettingInLine));
        await LookAsync();
        Offers.ShouldBeEmpty("it is asked for");

        await PressAsync(Detail.ShowPartsCommand);
        _focus[^1].Focus.ShouldBe(ConnectionsFocus.FormOffer);
        Press(Offers[0].KeepCommand);
        Press(Form.SplitCommand);
        await PressAsync(Detail.SaveCommandCommand);

        _settings.Calls.ShouldBe(["command v0 notes /usr/bin/npx [-y] given TOKEN"]);
        _ui.Run(() => (Detail.IsCommandALine, Detail.OldValue)).ShouldSatisfyAllConditions(
            now => now.IsCommandALine.ShouldBeFalse(), now => now.OldValue.ShouldStartWith("TOKEN is in the keychain now. Its old value"));
    }

    [Fact]
    public async Task A_saved_program_with_a_space_is_no_line()
    {
        _settings.Programs.Add("/opt/My App/server");
        await ShowAsync(Row(command: "/opt/My App/server"), Row("web", command: "/opt/My App/gone"));
        Press(_ui.Run(() => _page.Groups[0].Rows[1].SelectCommand));
        await _ui.Until(() => _page.Detail!.IsCommandALine);
        Press(_ui.Run(() => _page.Groups[0].Rows[0].SelectCommand));
        _ui.Post(() => Detail.ArgumentsText = "-y");
        await PressAsync(Detail.SaveCommandCommand);

        _ui.Run(() => Detail.IsCommandALine).ShouldBeFalse();
        _settings.Calls.ShouldBe(["command v0 notes /opt/My App/server [-y]"]);
    }

    [Fact]
    public async Task Of_a_projects_file_it_is_only_said()
    {
        ConnectionGroup group = FakeConnectionSettings.ProjectGroup(new ProjectConnectionsFile(ProjectFileState.Accepted), rows: new ConnectionRow(new ConnectionRef("p1", "docs"), "npx", ["TOKEN=x"], ConnectionRunState.NotRunning));
        _settings.Publish(FakeConnectionSettings.WithProject(FakeConnectionSettings.Empty(), group));
        await ShowAsync();
        await _ui.Until(() => _page.Detail is not null);

        _ui.Run(() => (Detail.HasPlainSettings, Detail.CanMoveAny, Detail.PlainSettings[0].HasNote, Detail.PlainSettingsText)).ShouldBe((true, false, false, ConnectionSentences.PlainSettingsOfProject));
        await PressAsync(Detail.MoveAllCommand);
        _settings.Calls.ShouldBeEmpty();
    }
}
