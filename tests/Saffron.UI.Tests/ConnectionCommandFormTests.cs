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
    [InlineData("/opt/x\nTOKEN=" + Key + " /y")]
    [InlineData("/opt/x\u00a0TOKEN=" + Key + " /y")]
    [InlineData("/opt/x TO\\KEN=" + Key + " /y")]
    [InlineData("/opt/x T\"OK\"EN=" + Key + " /y")]
    [InlineData("/opt/x \u200bTOKEN=" + Key + " /y")]
    [InlineData("/opt/x \\\nTOKEN=" + Key + " /y")]
    [InlineData("/opt/x TOK\"EN\"=" + Key + " /y")]
    [InlineData("/usr/bin/docker run --env=\"TOKEN\"=" + Key + " img")]
    [InlineData("/opt/x TOKEN\\\n=" + Key + " /y")]
    [InlineData("/opt/x \"TOKEN\": \"" + Key + "\" /y")]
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

        if (line.IndexOfAny(['|', '\n', '\u00a0', '\u200b', ':']) < 0)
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
        Offers.Select(offer => (offer.Name, offer.CanKeep, offer.CanLeave)).ShouldBe([("TOKEN", true, false), ("MODE", true, false)]);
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
        Offers.ShouldHaveSingleItem().Note.ShouldBe("Its value has spaces in it. --mode, before it, stays as an argument.");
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
        (offer.CanKeep, offer.CanLeave).ShouldBe((false, true));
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

        Press(Offers[0].KeepCommand);
        Parts.Skip(1).ShouldBe(kept.Split('|'));

        Press(Form.PutBackCommand);
        Fields.Command.ShouldBe(line);
        Values.ShouldBeEmpty();
        await LookAsync();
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

    // --- infosec's review of the build: what a setting can look like, and when it is looked for

    /// <summary>However a setting stands in a field, Add doesn't write it before the user has said to leave it, and what is kept is the value alone.</summary>
    [Theory]
    [InlineData("  TOKEN=" + Key)]
    [InlineData("\tTOKEN=" + Key)]
    [InlineData("\u00a0TOKEN=" + Key)]
    [InlineData("\"TOKEN=" + Key + "\"")]
    [InlineData("'TOKEN=" + Key + "'")]
    [InlineData("  \"TOKEN=" + Key + "\"  ")]
    [InlineData("  \"TOKEN=" + Key + "\",")]
    [InlineData("'\"TOKEN=" + Key + "\"'")]
    [InlineData("TOKEN=\"" + Key + "\" ")]
    [InlineData("\"TOKEN\"=" + Key)]
    [InlineData("TOK'EN'=\"" + Key + "\"")]
    [InlineData("TO\\KEN=" + Key)]
    public async Task A_setting_in_arguments_is_found_however_it_stands_there(string line)
    {
        await OpenAddAsync();
        _ui.Post(() => (Add.Command, Add.Arguments) = ("npx", $"-y\n{line}\n-v"));
        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBeEmpty();
        Fields.Arguments.ShouldBe("-y\n-v");
        Press(Offers.ShouldHaveSingleItem().KeepCommand);
        Values.ShouldBe([("TOKEN", Key)]);
        await PressAsync(Add.SaveCommand);
        _settings.Calls.ShouldBe(["add v0 new npx [-y|-v] given TOKEN"]);
    }

    /// <summary>A setting further on in one argument, or written as JSON: the whole argument is held, and there is no keeping it apart.</summary>
    [Theory]
    [InlineData("npx foo TOKEN=" + Key)]
    [InlineData("export TOKEN=" + Key)]
    [InlineData("- TOKEN=" + Key)]
    [InlineData("-y foo \"TOKEN=" + Key + "\"")]
    [InlineData("export\tTOKEN='" + Key + "'; npx foo")]
    [InlineData("\"TOKEN\": \"" + Key + "\"")]
    [InlineData("  \"TOKEN\":\"" + Key + "\",")]
    [InlineData("{\"env\": {\"TOKEN\" : \"" + Key + "\"}}")]
    public async Task A_setting_further_on_in_an_argument_is_asked_about(string line)
    {
        await OpenAddAsync();
        _ui.Post(() => (Add.Command, Add.Arguments) = ("npx", $"-y\n{line}\n-v"));
        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBeEmpty();
        Fields.Arguments.ShouldBe("-y\n-v");
        ConnectionSettingOffer offer = Offers.ShouldHaveSingleItem();
        (offer.Name, offer.CanKeep, offer.CanLeave).ShouldBe(("TOKEN", false, true));
        offer.Note.ShouldContain("into Command");
        $"{offer.Text}{offer.Note}".ShouldNotContain(Key);
        Press(offer.TakeOutCommand);
        await PressAsync(Add.SaveCommand);
        _settings.Calls.ShouldBe(["add v0 new npx [-y|-v]"]);
    }

    [Fact]
    public async Task One_further_on_that_is_left_is_not_asked_about_again()
    {
        await OpenAddAsync();
        await TypeAsync("sh", "-c\nexport MODE=left; npx foo");
        Press(Offers.ShouldHaveSingleItem().LeaveCommand);
        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBe(["add v0 new sh [-c|export MODE=left; npx foo]"]);
    }

    [Theory]
    [InlineData("--opt=x")]
    [InlineData("https://x/?A=b")]
    [InlineData("/path/A=b")]
    [InlineData("--filter name=foo")]
    [InlineData("where id=5")]
    [InlineData("{\"port\": \"80\"}")]
    [InlineData("{\"PORT\": 80}")]
    [InlineData("say NAME= x")]
    [InlineData("Basic QUJDREVG==")]
    [InlineData("'Basic QUJDREVG=='")]
    public async Task What_is_no_setting_further_on_is_not_asked_about(string line)
    {
        await OpenAddAsync();
        await TypeAsync("npx", line);
        await PressAsync(Add.SaveCommand);
        _settings.Calls.ShouldBe([$"add v0 new npx [{line}]"]);
    }

    /// <summary>One in front that could be kept, and another one further on: neither is told apart from the other, so the whole argument is asked about.</summary>
    [Theory]
    [InlineData("npx", "DEBUG=1 TOKEN=" + Key + " npx foo", "-y")]
    [InlineData("npx", "\"DEBUG=1 TOKEN=" + Key + "\",", "-y")]
    [InlineData("npx", "sh DEBUG=1 TOKEN=" + Key, "-y")]
    [InlineData("npx", "NODE_OPTIONS=1 DEBUG=2 TOKEN=" + Key, "-y")]
    [InlineData("docker", "run\n-e\nDEBUG=1 TOKEN=" + Key, "run\n-y")]
    [InlineData("docker", "run\n-e DEBUG=1 TOKEN=" + Key, "run\n-y")]
    public async Task Two_settings_in_one_argument_are_named_and_answered_together(string command, string arguments, string without)
    {
        await OpenAddAsync();
        await TypeAsync(command, $"{arguments}\n-y");

        ConnectionSettingOffer offer = Offers.ShouldHaveSingleItem();
        (offer.CanKeep, offer.CanLeave).ShouldBe((false, true));
        offer.Text.ShouldContain("DEBUG");
        offer.Text.ShouldContain("TOKEN");
        offer.Name.ShouldEndWith("DEBUG and TOKEN");
        $"{offer.Text}{offer.Note}{offer.Name}{Fields.Arguments}".ShouldNotContain(Key);
        Press(offer.TakeOutCommand);
        await PressAsync(Add.SaveCommand);
        _settings.Calls.ShouldBe([$"add v0 new {command} [{without.Replace('\n', '|')}]"]);
    }

    [Fact]
    public async Task Two_settings_in_one_argument_after_an_option_say_that_it_stays()
    {
        await OpenAddAsync();
        await TypeAsync("npx", "--with\nDEBUG=1 MODE=x");
        Offers.ShouldHaveSingleItem().Note.ShouldEndWith("--with, before it, stays as an argument.");
    }

    [Fact]
    public async Task Two_settings_in_one_argument_can_be_left_as_they_stood()
    {
        await OpenAddAsync();
        await TypeAsync("docker", "run\n-e\nDEBUG=1 MODE=left\nimg");
        Press(Offers.ShouldHaveSingleItem().LeaveCommand);
        await PressAsync(Add.SaveCommand);
        _settings.Calls.ShouldBe(["add v0 new docker [run|-e|DEBUG=1 MODE=left|img]"]);
    }

    /// <summary>Before the program it can't be an argument, and what it would be as a value isn't clear.</summary>
    [Fact]
    public async Task Two_settings_in_one_word_before_the_program_can_only_be_taken_out()
    {
        await OpenAddAsync();
        await TypeAsync($"'DEBUG=1 TOKEN={Key}' npx -y");

        ConnectionSettingOffer offer = Offers.ShouldHaveSingleItem();
        (offer.Name, offer.CanKeep, offer.CanLeave).ShouldBe(("DEBUG and TOKEN", false, false));
        offer.Text.ShouldNotContain("As an argument");
        Press(offer.TakeOutCommand);
        Fields.Command.ShouldBe("npx -y");
    }

    /// <summary>An own setting that is only indented, or has docker's option in front, is one and not two.</summary>
    [Theory]
    [InlineData("npx", "  TOKEN=" + Key)]
    [InlineData("docker", "run\n-e TOKEN=" + Key)]
    public async Task One_setting_is_not_taken_for_two(string command, string arguments)
    {
        await OpenAddAsync();
        await TypeAsync(command, arguments);
        ConnectionSettingOffer offer = Offers.ShouldHaveSingleItem();
        (offer.Name, offer.CanKeep).ShouldBe(("TOKEN", true));
    }

    [Theory]
    [InlineData("TOKEN=" + Key + " npx foo", true)]
    [InlineData("TOKEN=\"" + Key + " b\"", true)]
    [InlineData("TOKEN=" + Key, false)]
    [InlineData("UV_TOKEN=" + Key + " b", false)]
    public async Task A_value_that_would_be_kept_with_white_space_in_it_says_so(string line, bool says)
    {
        await OpenAddAsync();
        await TypeAsync("npx", line);
        ConnectionSettingOffer offer = Offers.ShouldHaveSingleItem();
        offer.Note.Contains("Its value has spaces in it.", StringComparison.Ordinal).ShouldBe(says);
        if (says)
        {
            Press(offer.KeepCommand);
            Values.ShouldHaveSingleItem().Name.ShouldBe("TOKEN");
        }
    }

    [Fact]
    public async Task Two_settings_in_one_argument_of_a_saved_file_are_named_and_not_moved()
    {
        await ShowAsync(Row(arguments: ["MODE=x", $"DEBUG=1 TOKEN={Key} npx foo"]));
        _ui.Run(() => Detail.PlainSettings.Select(setting => (setting.Name, setting.CanMove, setting.HasNote)).ToArray()).ShouldBe([("MODE", true, false), ("DEBUG", false, true), ("TOKEN", false, true)]);

        await PressAsync(Detail.MoveAllCommand);
        _settings.Calls.ShouldBe(["move v0 notes 0:MODE"]);
    }

    /// <summary>In a line it is one word of it, in quotes.</summary>
    [Fact]
    public async Task One_further_on_in_a_word_of_a_line_is_held_too()
    {
        await OpenAddAsync();
        await TypeAsync($"sh -c 'export TOKEN={Key}; npx foo'");

        Fields.Command.ShouldBe("sh -c");
        ConnectionSettingOffer offer = Offers.ShouldHaveSingleItem();
        (offer.CanKeep, offer.Note.Contains("into Command", StringComparison.Ordinal)).ShouldBe((false, false));
        Press(offer.TakeOutCommand);
        Parts.ShouldBe(["sh", "-c"]);
    }

    [Fact]
    public async Task One_in_a_word_of_a_line_can_stay_and_a_corrected_line_asks_once()
    {
        await OpenAddAsync();
        await TypeAsync($"sh -c 'export TOKEN={Key}'");
        await TypeAsync("sh -c 'export TOKEN=b'");
        Press(Offers.ShouldHaveSingleItem().LeaveCommand);

        Parts.ShouldBe(["sh", "-c", "export TOKEN=b"]);
        Press(Form.SplitCommand);
        await PressAsync(Add.SaveCommand);
        _settings.Calls.ShouldBe(["add v0 new sh [-c|export TOKEN=b]"]);
    }

    [Theory]
    [InlineData("npx", "export TOKEN=" + Key)]
    [InlineData("npx", "\"TOKEN\": \"" + Key + "\"")]
    [InlineData("sh -c 'export TOKEN=" + Key + "'", "-y")]
    [InlineData("npx \"TOKEN\": \"" + Key + "\" | x", "-y")]
    public async Task One_further_on_in_a_saved_file_is_named_and_not_moved(string command, string argument)
    {
        await ShowAsync(Row(command: command, arguments: [argument]));
        _ui.Run(() => Detail.PlainSettings.Select(setting => (setting.Name, setting.CanMove, setting.HasNote)).ToArray()).ShouldBe([("TOKEN", false, true)]);
        if (command != "npx")
        {
            return;
        }

        Fields.Arguments.ShouldBe(argument);
        await TypeAsync(arguments: "-y");
        await PressAsync(Detail.SaveCommandCommand);
        _ui.Run(() => Detail.OldValue).ShouldStartWith("The old value of TOKEN was in a plain file");
    }

    /// <summary>The last look, straight at what would be written, with nothing looked at before it.</summary>
    [Theory]
    [InlineData("npx", "TOKEN=" + Key)]
    [InlineData("npx", "  TOKEN=" + Key)]
    [InlineData("npx", "\u200bTOKEN=" + Key)]
    [InlineData("npx", "\"TOKEN=" + Key + "\",")]
    [InlineData("npx", "'TOKEN=" + Key)]
    [InlineData("npx", "UV_TOKEN=" + Key)]
    [InlineData("docker", "run|-e|TOKEN=" + Key)]
    [InlineData("docker", "run|-eTOKEN=" + Key)]
    [InlineData("docker", "run|--env=\"TOKEN\"=" + Key)]
    [InlineData("npx", "\"TOKEN\"=" + Key)]
    [InlineData("npx", "-y foo TOKEN=" + Key)]
    [InlineData("npx", "\"TOKEN\": \"" + Key + "\"")]
    [InlineData("env", "podman|container|run|--env=TOKEN=" + Key)]
    [InlineData("env", "TOKEN=" + Key + "|npx")]
    [InlineData("TOKEN=" + Key, "")]
    [InlineData("\"TOKEN=" + Key + "\"", "")]
    [InlineData("TO\\KEN=" + Key, "")]
    [InlineData("TOKEN=" + Key + " npx", "")]
    [InlineData("npx \"TOKEN=" + Key, "")]
    [InlineData("docker run -eTOKEN=" + Key + " | x", "")]
    public async Task Nothing_is_handed_over_with_a_setting_nobody_left(string command, string arguments)
    {
        await OpenAddAsync();
        Press(Form.AddValueCommand);
        _ui.Post(() => (Form.Values[0].NameText, Form.Values[0].ValueText) = ("OTHER", Key));

        _ui.Run(() => Form.HandOver(command, arguments.Split('|'))).ShouldBeNull();

        _ui.Run(() => _page.Problem).ShouldBe(ConnectionSentences.ChooseFirst);
        Values.ShouldBe([("OTHER", Key)], "its values stay in their fields");
        _ui.Run(() => Form.HandOver("npx", ["-y", "--opt=x", "https://x/?a=b"])).ShouldNotBeNull().Count.ShouldBe(1);
    }

    [Fact]
    public async Task One_that_is_left_stands_as_it_was_typed()
    {
        await OpenAddAsync();
        await TypeAsync("npx", "  MODE=left\n\"MODE=left\"");
        Press(Offers[0].LeaveCommand);
        Press(Offers[0].LeaveCommand);
        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBe(["add v0 new npx [  MODE=left|\"MODE=left\"]"]);
    }

    [Theory]
    [InlineData("\"TOKEN=" + Key + "\"")]
    [InlineData("'TOKEN=" + Key + "'")]
    [InlineData("TOKEN='" + Key + "'")]
    [InlineData("  TOKEN=" + Key)]
    [InlineData("TO\\KEN=" + Key)]
    [InlineData("T\"OK\"EN=" + Key)]
    public async Task A_setting_alone_in_command_is_found_however_it_is_quoted(string text)
    {
        await OpenAddAsync();
        _ui.Post(() => Add.Command = text);
        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBeEmpty();
        Fields.Command.ShouldBeEmpty();
        Press(Offers.ShouldHaveSingleItem().KeepCommand);
        Values.ShouldBe([("TOKEN", Key)]);
    }

    [Theory]
    [InlineData("\"TOKEN=" + Key)]
    [InlineData("T\"OKEN=" + Key)]
    [InlineData("\u00a0TOKEN=" + Key)]
    public async Task One_in_a_text_that_is_not_understood_is_not_written(string text)
    {
        await OpenAddAsync();
        _ui.Post(() => Add.Command = text);
        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBeEmpty();
        _ui.Run(() => _page.Problem).ShouldBe(ConnectionSentences.NotAProgram);
    }

    /// <summary>A quote or a backslash alone makes no line: a program can have one in its name.</summary>
    [Theory]
    [InlineData("it's")]
    [InlineData("C:\\tools\\npx.cmd")]
    public async Task A_program_with_a_quote_or_a_backslash_is_one(string program)
    {
        await OpenAddAsync();
        _ui.Post(() => Add.Command = program);
        await PressAsync(Add.SaveCommand);
        _settings.Calls.ShouldBe([$"add v0 new {program} []"]);
    }

    [Fact]
    public async Task Arguments_nobody_looked_at_are_looked_at_after_a_split()
    {
        await OpenAddAsync();
        await TypeAsync("npx -y");
        TypeByHand(value => Add.Arguments = value, $"TOKEN={Key}");

        Press(Form.SplitCommand);
        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBeEmpty();
        Offers.ShouldHaveSingleItem().Name.ShouldBe("TOKEN");
        Fields.ShouldBe(("npx", "-y"));
    }

    [Theory]
    [InlineData("-eTOKEN=" + Key, "-eTOKEN")]
    [InlineData("  --env=TOKEN=" + Key, "--env=TOKEN")]
    public async Task Arguments_are_looked_at_again_when_the_command_is_dockers(string option, string kept)
    {
        await OpenAddAsync();
        await TypeAsync("npx", $"run\nMODE=x\n{option}\nimg");
        ConnectionSettingOffer mode = Offers.ShouldHaveSingleItem();
        _ui.Post(() => Add.Command = "docker");
        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBeEmpty();
        Offers.Select(offer => offer.Name).ShouldBe(["MODE", "TOKEN"]);
        Press(mode.LeaveCommand);
        Press(Offers[0].KeepCommand);
        Fields.Arguments.ShouldBe($"run\nMODE=x\n{kept}\nimg", "what waited is still where it stood");
        await PressAsync(Add.SaveCommand);
        _settings.Calls.ShouldBe([$"add v0 new docker [run|MODE=x|{kept}|img] given TOKEN"]);
    }

    /// <summary>The engine's answer about a line came while another text was there, and then the line is put back: one that is understood, and one that isn't.</summary>
    [Theory]
    [InlineData("/opt/a b", false)]
    [InlineData("/opt/a > b TOKEN=" + Key, true)]
    public async Task A_line_whose_answer_was_dropped_is_looked_at_again(string line, bool isRefused)
    {
        TaskCompletionSource answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.HoldProgramLength = answer.Task;
        await OpenAddAsync();
        Task looking = Task.CompletedTask;
        _ui.Post(() =>
        {
            Add.Command = line;
            looking = Form.RecogniseAsync();
            Add.Command = "/opt/a";
        });
        answer.SetResult();
        await looking.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        _ui.Post(() => Add.Command = line);
        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBeEmpty();
        _ui.Run(() => (Form.HasLine, Form.HasLineProblem)).ShouldBe((!isRefused, isRefused));
    }

    /// <summary>The reviewer's steps, by keyboard alone: Command comes last, and something was taken out of Arguments before.</summary>
    [Fact]
    public async Task Dockers_command_typed_after_its_arguments_has_them_looked_at()
    {
        await OpenAddAsync();
        await TypeAsync(arguments: $"run\nOTHER=1\n-eTOKEN={Key}\nimg");
        Press(Offers.ShouldHaveSingleItem().KeepCommand);
        _ui.Post(() => Add.Command = "docker");
        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBeEmpty();
        Offers.ShouldHaveSingleItem().Name.ShouldBe("TOKEN");
        Fields.Arguments.ShouldBe("run\n-eTOKEN\nimg");
    }

    /// <summary>A press that moves no focus, as a screen reader's: the key isn't left in plain sight.</summary>
    [Fact]
    public async Task A_split_looks_at_the_arguments_that_were_there()
    {
        await OpenAddAsync();
        await TypeAsync("npx -y");
        TypeByHand(value => Add.Arguments = value, $"TOKEN={Key}");
        _said.Clear();
        Press(Form.SplitCommand);

        Fields.ShouldBe(("npx", "-y"));
        Offers.ShouldHaveSingleItem().Name.ShouldBe("TOKEN");
        _said.ShouldBe([$"{ConnectionSentences.LineSplit} {ConnectionSentences.SettingsFound} {ConnectionWords.ValueReach}"]);
    }

    [Theory]
    [InlineData("npx -v TOKEN=" + Key, "TOKEN")]
    [InlineData("/opt/x", "")]
    public async Task Another_line_over_the_first_takes_its_open_offers_along(string now, string offered)
    {
        await OpenAddAsync();
        await TypeAsync($"npx -y MODE=x TOKEN={Key}", "KEY=y");
        ConnectionSettingOffer first = Offers[1];
        _said.Clear();
        _ui.Post(() =>
        {
            // As the field tells of a paste over all of it.
            Add.Command = offered.Length > 0 ? string.Empty : Add.Command;
            Add.Command = now;
        });
        await LookAsync();

        Offers.Select(offer => offer.Name).ShouldBe(offered.Length > 0 ? ["KEY", offered] : ["KEY"]);
        first.Value.ShouldBeEmpty();
        _said[0].ShouldBe(ConnectionSentences.SettingsWentWithLine);
    }

    /// <summary>Emptied with Backspace, or cut, and another command typed: what was taken out waits for its answer still.</summary>
    [Fact]
    public async Task A_command_that_is_emptied_by_hand_leaves_its_offers()
    {
        await OpenAddAsync();

        // The look the paste asks for is made here, so that the only post still to come below is the one that ends the emptying.
        using (_ui.Hold())
        {
            Task asked = _ui.QueuedAsync();
            Add.Command = $"TOKEN={Key} npx -y foo";
            await asked;
        }

        await LookAsync();
        ConnectionSettingOffer offer = Offers.ShouldHaveSingleItem();
        _said.Clear();
        using (_ui.Hold())
        {
            Task over = _ui.QueuedAsync();
            Add.Command = string.Empty;
            await over;
        }

        TypeByHand(value => Add.Command = value, "uvx foo");
        await LookAsync();

        Offers.ShouldBe([offer]);
        (offer.Value, _said.Contains(ConnectionSentences.SettingsWentWithLine)).ShouldBe((Key, false));
        Press(offer.KeepCommand);
        Values.ShouldBe([("TOKEN", Key)]);
        Fields.Command.ShouldBe("uvx foo");
    }

    /// <summary>The command was the setting alone, so nothing is left in the field: what is typed next is no other line over it.</summary>
    [Fact]
    public async Task A_program_typed_after_its_setting_was_taken_out_keeps_the_offer()
    {
        await OpenAddAsync();
        TypeByHand(value => Add.Command = value, $"TOKEN={Key}");
        await LookAsync();
        Fields.Command.ShouldBeEmpty();
        TypeByHand(value => Add.Command = value, "npx -y");
        await LookAsync();
        Offers.ShouldHaveSingleItem().Name.ShouldBe("TOKEN");
    }

    /// <summary>Something typed in front of a line, or at its end, is an edit of it: it ends, or begins, as before.</summary>
    [Theory]
    [InlineData("xnpx -y")]
    [InlineData("npx -yx")]
    public async Task Something_put_before_or_after_a_line_keeps_its_offers(string now)
    {
        await OpenAddAsync();
        await TypeAsync($"npx -y TOKEN={Key}");
        await TypeAsync(now);
        Offers.ShouldHaveSingleItem().Name.ShouldBe("TOKEN");
    }

    /// <summary>What was left there and then taken away is asked about when it comes back: that is another decision.</summary>
    [Fact]
    public async Task A_setting_that_was_left_and_removed_is_asked_about_again()
    {
        await OpenAddAsync();
        await TypeAsync("npx", "-y\nMODE=left");
        Press(Offers.ShouldHaveSingleItem().LeaveCommand);
        await LookAsync();
        Offers.ShouldBeEmpty();

        await TypeAsync(arguments: "-y");
        await TypeAsync(arguments: "-y\nMODE=left");
        Offers.ShouldHaveSingleItem().Name.ShouldBe("MODE");
    }

    /// <summary>The field tells of what is between, and the two lines begin the same: one name is asked about once.</summary>
    [Fact]
    public async Task A_corrected_line_asks_about_a_setting_once()
    {
        await OpenAddAsync();
        await TypeAsync($"npx -y TOKEN={Key}");
        await TypeAsync("npx -y foo TOKEN=left");

        ConnectionSettingOffer offer = Offers.ShouldHaveSingleItem();
        Press(offer.LeaveCommand);
        Fields.Command.ShouldBe("npx -y foo TOKEN=left");
    }

    [Fact]
    public async Task An_edit_of_the_line_keeps_its_offers()
    {
        await OpenAddAsync();
        await TypeAsync($"npx -y TOKEN={Key}");
        await TypeAsync("npx -y foo");
        Offers.ShouldHaveSingleItem().Name.ShouldBe("TOKEN");
    }

    [Theory]
    [InlineData("keep")]
    [InlineData("leave")]
    [InlineData("take out")]
    public async Task An_answered_offer_holds_no_value(string answer)
    {
        await OpenAddAsync();
        await TypeAsync(arguments: "MODE=left");
        ConnectionSettingOffer offer = Offers[0];
        offer.Value.ShouldBe("left");
        Press(answer switch { "keep" => offer.KeepCommand, "leave" => offer.LeaveCommand, _ => offer.TakeOutCommand });
        offer.Value.ShouldBeEmpty();
        Fields.Arguments.ShouldBe(answer == "leave" ? "MODE=left" : string.Empty);
    }

    /// <summary>The look a paste asked for comes after the form was emptied: what is typed since isn't its to look at.</summary>
    [Fact]
    public async Task A_look_that_was_asked_for_before_the_form_was_emptied_does_nothing()
    {
        await OpenAddAsync();
        Task queued;
        using (_ui.Hold())
        {
            queued = _ui.QueuedAsync();
            Add.Arguments = $"TOKEN={Key}";
            await queued;
            Add.Clear();
            TypeByHand(value => Add.Arguments = value, "MODE=left", held: true);
        }

        (Fields.Arguments, Offers.Length).ShouldBe(("MODE=left", 0));
    }

    /// <summary>A key typed by hand, and at once another connection: it goes, and its name stays, and nothing comes into the form later.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_was_not_looked_at_is_emptied_too_when_the_form_is_left(bool isPasted)
    {
        await OpenAddAsync();
        using (_ui.Hold())
        {
            Task queued = _ui.QueuedAsync();
            if (isPasted)
            {
                Add.Arguments = $"-y\nTOKEN={Key}";
                await queued;
            }
            else
            {
                TypeByHand(value => Add.Arguments = value, $"-y\nTOKEN={Key}", held: true);
            }

            _page.Groups[0].Rows[0].SelectCommand.Execute(null);
        }

        _ui.Run(() => (Add.Arguments, Add.Form.Offers.Count, Add.Form.WasEmptied)).ShouldBe(("-y", 0, true));
        _ui.Run(() => Add.Form.Values.Select(value => (value.Name, value.ValueText)).ToArray()).ShouldBe([("TOKEN", "")]);
    }

    private void TypeByHand(Action<string> set, string text, bool held = false)
    {
        for (int length = 1; length <= text.Length; length++)
        {
            string typed = text[..length];
            if (held)
            {
                set(typed);
            }
            else
            {
                _ui.Post(() => set(typed));
            }
        }
    }

    /// <summary>An Add, or a Save, waits for the engine to say what the program is, and the user has gone by then.</summary>
    [Theory]
    [InlineData("cancel")]
    [InlineData("another")]
    [InlineData("again")]
    public async Task An_add_that_waited_is_not_done_for_one_who_has_gone_on(string where)
    {
        TaskCompletionSource answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.HoldProgramLength = answer.Task;
        _settings.Programs.Add("/opt/a b");
        await OpenAddAsync();
        Task add = Task.CompletedTask;
        _ui.Post(() =>
        {
            Add.Command = "/opt/a b";
            add = Add.SaveCommand.ExecuteAsync(null);
            if (where == "another")
            {
                _page.Groups[0].Rows[0].SelectCommand.Execute(null);
            }
            else
            {
                Add.CancelCommand.Execute(null);
            }

            if (where == "again")
            {
                _page.OpenAddCommand.Execute(null);
            }

            _focus.Clear();
        });
        answer.SetResult();
        await add.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        _settings.Calls.ShouldBeEmpty();
        _ui.Run(() => _page.Problem).ShouldBeEmpty();
        _focus.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_save_that_waited_for_the_engine_is_not_done_for_one_who_has_gone_on()
    {
        TaskCompletionSource answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.HoldProgramLength = answer.Task;
        await ShowAsync(Row(), Row("web"));
        Task save = Task.CompletedTask;
        _ui.Post(() =>
        {
            Detail.CommandText = "/opt/a b";
            save = Detail.SaveCommandCommand.ExecuteAsync(null);
            _page.Groups[0].Rows[1].SelectCommand.Execute(null);
            _focus.Clear();
        });
        answer.SetResult();
        await save.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        (_settings.Calls.Count, _ui.Run(() => _page.Problem)).ShouldBe((0, string.Empty));
        _focus.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_parts_of_a_saved_command_take_no_focus_from_one_who_has_gone_on()
    {
        TaskCompletionSource answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.HoldProgramLength = answer.Task;
        await ShowAsync(Row(command: "/opt/a b"), Row("web"));
        Task shown = Task.CompletedTask;
        _ui.Post(() =>
        {
            shown = Detail.ShowPartsCommand.ExecuteAsync(null);
            _page.Groups[0].Rows[1].SelectCommand.Execute(null);
            _focus.Clear();
        });
        answer.SetResult();
        await shown.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        _ui.Run(() => _focus.Count).ShouldBe(0);
    }

    [Fact]
    public async Task An_option_that_stays_is_named_without_its_value()
    {
        await OpenAddAsync();
        await TypeAsync("npx", $"--api-key={Key}\nMODE=x\n--key {Key}\nMODE=y");

        Offers.Select(offer => offer.Note).ShouldBe(["--api-key, before it, stays as an argument.", "--key, before it, stays as an argument."]);
    }

    /// <summary>The first Save takes it out; it is put back and saved again before that is answered.</summary>
    [Fact]
    public async Task A_save_behind_another_save_looks_by_what_the_file_has_then()
    {
        await ShowAsync(Row(arguments: ["-y", $"TOKEN={Key}"]));
        TaskCompletionSource<ConnectionChange> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.Answer(() => answer.Task);
        Task first = Task.CompletedTask;
        Task second = Task.CompletedTask;
        _ui.Post(() =>
        {
            Detail.ArgumentsText = "-y";
            first = Detail.SaveCommandCommand.ExecuteAsync(null);
            Detail.ArgumentsText = $"-y\nTOKEN={Key}\n-v";
            second = Detail.SaveCommandCommand.ExecuteAsync(null);
        });
        answer.SetResult(ConnectionChange.Done with { Version = "v1" });
        await Task.WhenAll(first, second).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        _settings.Calls.ShouldBe(["command v0 notes npx [-y]"]);
        Offers.ShouldHaveSingleItem().Name.ShouldBe("TOKEN");
    }

    /// <summary>The file has the new command and its value's name: neither is asked for again, and why it isn't all done is said.</summary>
    [Fact]
    public async Task A_command_that_is_written_and_not_noted_is_the_commands_now()
    {
        await ShowAsync(Row(arguments: ["-y"]));
        await TypeAsync(arguments: $"-v\nTOKEN={Key}");
        Press(Offers[0].KeepCommand);
        _settings.Answer(new ConnectionChange(ConnectionChangeOutcome.NotSaved, "It wasn't noted.") { Version = "v1" });
        await PressAsync(Detail.SaveCommandCommand);

        _ui.Run(() => (Detail.IsCommandChanged, Detail.Form.HasMore, string.Join('|', Detail.Row.Arguments), _page.Problem)).ShouldBe((false, false, "-v", "It wasn't noted."));
    }

    /// <summary>What was typed since stays, and the row of a value the keychain has goes: left empty it would hold up the next Save.</summary>
    [Fact]
    public async Task A_kept_value_is_not_asked_for_again_when_the_command_is_written_and_not_noted()
    {
        await ShowAsync(Row(arguments: ["-y"]));
        await TypeAsync(arguments: $"-v\nTOKEN={Key}");
        Press(Offers[0].KeepCommand);
        TaskCompletionSource<ConnectionChange> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.Answer(() => answer.Task);
        Task save = Task.CompletedTask;
        _ui.Post(() =>
        {
            save = Detail.SaveCommandCommand.ExecuteAsync(null);
            Detail.ArgumentsText = "-v\n-w";
        });
        answer.SetResult(new ConnectionChange(ConnectionChangeOutcome.NotSaved, "It wasn't noted.") { Version = "v1" });
        await save.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        Fields.Arguments.ShouldBe("-v\n-w");
        _ui.Run(() => Detail.Form.Values.Count).ShouldBe(0);
    }

    [Fact]
    public async Task A_save_that_waited_for_a_move_is_not_done_for_one_who_has_gone_on()
    {
        await ShowAsync(Row(arguments: ["-y", "MODE=left"]), Row("web"));
        await TypeAsync(arguments: "-y\nMODE=left\n-v");
        TaskCompletionSource<ConnectionChange> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.Answer(() => answer.Task);
        Task save = Task.CompletedTask;
        ConnectionDetailViewModel first = Detail;
        _ui.Post(() =>
        {
            first.PlainSettings[0].MoveCommand.Execute(null);
            save = first.SaveCommandCommand.ExecuteAsync(null);
            _page.Groups[0].Rows[1].SelectCommand.Execute(null);
        });
        answer.SetResult(new ConnectionChange(ConnectionChangeOutcome.NotWritten, "It wasn't written."));
        await save.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        _settings.Calls.ShouldBe(["move v0 notes 1:MODE"]);
        _ui.Run(() => first.ArgumentsText).ShouldBe("-y\nMODE=left\n-v");
    }

    /// <summary>Save waits for the move, and looks at the fields by what the file has then.</summary>
    /// <param name="isKnown">False: the file has it, and only Saffron's own database failed after that.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_save_pressed_while_a_setting_is_moved_does_not_write_it_back(bool isKnown)
    {
        await ShowAsync(Row(arguments: ["-y", $"TOKEN={Key}"]));
        await TypeAsync(arguments: $"-y\nTOKEN={Key}\n-v");
        TaskCompletionSource<ConnectionChange> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.Answer(() => answer.Task);
        Task move = Task.CompletedTask;
        Task save = Task.CompletedTask;
        _ui.Post(() =>
        {
            move = Detail.PlainSettings[0].MoveCommand.ExecuteAsync(null);
            save = Detail.SaveCommandCommand.ExecuteAsync(null);
        });
        answer.SetResult(isKnown ? ConnectionChange.Done with { Version = "v1" } : new ConnectionChange(ConnectionChangeOutcome.NotSaved, "It wasn't noted.") { Version = "v1" });
        await Task.WhenAll(move, save).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        _settings.Calls.ShouldBe(["move v0 notes 1:TOKEN"]);
        Offers.ShouldHaveSingleItem().Name.ShouldBe("TOKEN");
        _ui.Run(() => _page.Problem).ShouldBe(ConnectionSentences.ChooseFirst);
    }

    /// <summary>It was left, and then moved while the fields held it: leaving it was about another file.</summary>
    [Fact]
    public async Task A_setting_that_was_left_and_then_moved_is_asked_about_again()
    {
        await ShowAsync(Row(arguments: ["-y"]));
        await TypeAsync(arguments: "-y\nMODE=left");
        Press(Offers.ShouldHaveSingleItem().LeaveCommand);
        TaskCompletionSource<ConnectionChange> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.Answer(() => answer.Task);
        Task save = Task.CompletedTask;
        _ui.Post(() =>
        {
            save = Detail.SaveCommandCommand.ExecuteAsync(null);
            Detail.ArgumentsText = "-y\nMODE=left\n-v";
        });
        answer.SetResult(ConnectionChange.Done with { Version = "v1" });
        await save.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        _settings.Answer(ConnectionChange.Done with { Version = "v2" });
        await PressAsync(_ui.Run(() => Detail.PlainSettings.Single().MoveCommand));
        Fields.Arguments.ShouldBe("-y\nMODE=left\n-v");

        await PressAsync(Detail.SaveCommandCommand);

        Offers.ShouldHaveSingleItem().Name.ShouldBe("MODE");
        _settings.Calls.ShouldBe(["command v0 notes npx [-y|MODE=left]", "move v1 notes 1:MODE"]);
    }

    [Theory]
    [InlineData("TOKEN=" + Key + " npx -y")]
    [InlineData("'TOKEN=" + Key + "' npx -y")]
    [InlineData("env TOKEN=" + Key + " npx -y")]
    public async Task A_setting_in_front_of_a_saved_line_is_named_and_its_old_value_too(string command)
    {
        await ShowAsync(Row(command: command));
        await _ui.Until(() => _page.Detail!.IsCommandALine);
        _ui.Run(() => Detail.PlainSettings.Select(setting => (setting.Name, setting.CanMove, setting.Note)).ToArray()).ShouldBe([("TOKEN", false, ConnectionSentences.SettingInLine)]);

        await PressAsync(Detail.ShowPartsCommand);
        Press(Offers[0].KeepCommand);
        Press(Form.SplitCommand);
        await PressAsync(Detail.SaveCommandCommand);

        _settings.Calls.ShouldBe(["command v0 notes npx [-y] given TOKEN"]);
        _ui.Run(() => Detail.OldValue).ShouldStartWith("TOKEN is in the keychain now. Its old value");
    }

    [Theory]
    [InlineData("TOKEN=" + Key + " npx -y | tee x")]
    [InlineData("npx \"TOKEN=" + Key)]
    [InlineData("'TOKEN=" + Key + "'")]
    public async Task A_setting_in_a_saved_command_that_can_not_be_split_is_named(string command)
    {
        await ShowAsync(Row(command: command));
        _ui.Run(() => Detail.PlainSettings.Select(setting => setting.Name).ToArray()).ShouldBe(["TOKEN"]);
    }

    [Theory]
    [InlineData("  TOKEN=" + Key)]
    [InlineData("\tTOKEN=" + Key)]
    [InlineData("\"TOKEN=" + Key + "\"")]
    [InlineData("'TOKEN=" + Key + "'")]
    public async Task A_setting_in_a_saved_file_is_named_however_it_stands_there(string argument)
    {
        await ShowAsync(Row(arguments: ["-y", argument]));
        _ui.Run(() => Detail.PlainSettings.Select(setting => (setting.Name, setting.CanMove)).ToArray()).ShouldBe([("TOKEN", true)]);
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

        Offers.Select(offer => (offer.Name, offer.CanKeep, offer.CanLeave)).ShouldBe([("TOKEN", true, true), ("OLD", false, true)]);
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
        (offer.CanKeep, offer.CanLeave).ShouldBe((false, true));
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
