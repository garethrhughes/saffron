using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Fakes;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Settings;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0040: what the Connections page draws, from its XAML: names for every control, text from outside, what stands over a field or a button.</summary>
public sealed class ConnectionsViewTests : IDisposable
{
    private const string Outside = "[send](http://x) \\u{202E}averyveryverylongword";

    private static readonly ConnectionRow Full = new(ConnectionRef.User("notes"), "/usr/bin/notes-mcp", ["--stdio", "--vault=home"], ConnectionRunState.NotRunning)
    {
        CanEditCommand = true,
        ToolsListed = true,
        Values = [new ConnectionValueRow("NOTES_KEY", ConnectionValueState.Kept), new ConnectionValueRow("NOTES_URL", ConnectionValueState.Missing)],
        FoldersToAllow = [new ConnectionFolder("/home/me/code", "/home/me/code")],
        AllowedFolders = [new ConnectionFolder("/home/me/other", "/home/me/other")],
        Tools = [new ConnectionToolRow("find", Outside, Outside, ConnectionSwitch.Ask, true) { Definition = "one" }, new ConnectionToolRow("send", "send", new string('x', 400), ConnectionSwitch.Allow, true) { Definition = "two" }],
        Agents = [ConnectionAgentRef.Assistant, new ConnectionAgentRef(ConnectionAgentRoot.Saffron, "reviewer")],
    };

    private readonly TestDispatcher _ui = new();
    private readonly TestKeyboard _keyboard = new();
    private readonly FakeConnectionSettings _settings = new();
    private readonly FakeWorld _world = new(TimeProvider.System);
    private readonly ConnectionsViewModel _page;
    private readonly ConnectionsView _view;

    static ConnectionsViewTests() => PopoverHeightTests.Prepare();

    public ConnectionsViewTests()
    {
        _page = new ConnectionsViewModel(new ConnectionsServices(_settings, _settings, _world.Threads, new DialogPresenter(_keyboard), _keyboard, _ui));
        _view = _ui.Run(() => new ConnectionsView { BindingContext = _page });
    }

    public void Dispose() => _ui.Post(_page.Hide);

    private async Task ShowAsync(ConnectionsState state)
    {
        _settings.Publish(state);
        _ui.Post(_page.Show);
        await _ui.Until(() => _page.IsRead);
    }

    private Task ShowAsync(params ConnectionRow[] rows) => ShowAsync(FakeConnectionSettings.State(rows));

    private static IEnumerable<Element> Tree(IVisualTreeElement part) => part.GetVisualTreeDescendants().OfType<Element>();

    /// <summary>What is on screen: neither it nor what holds it is hidden.</summary>
    private static bool IsShown(Element part)
    {
        for (Element? at = part; at is not null; at = at.Parent)
        {
            if (at is VisualElement { IsVisible: false })
            {
                return false;
            }
        }

        return true;
    }

    private T[] Shown<T>() where T : Element => _ui.Run(() => Tree(_view).OfType<T>().Where(IsShown).ToArray());

    private string[] Names() => _ui.Run(() => Tree(_view).Where(part => part is Button or ContentButton or Entry or Editor && IsShown(part)).Select(part => SemanticProperties.GetDescription(part) ?? "(none)").ToArray());

    private Label[] Texts(string text) => _ui.Run(() => Tree(_view).OfType<Label>().Where(label => IsShown(label) && label.Text == text).ToArray());

    /// <summary>Where a part comes as the page is read, which is also the keyboard's order.</summary>
    private int PlaceOf(Element part) => _ui.Run(() => Tree(_view).ToList().IndexOf(part));

    private T Named<T>(string name) where T : Element => Shown<T>().Single(part => _ui.Run(() => SemanticProperties.GetDescription(part)) == name);

    [Fact]
    public async Task Every_control_has_a_name_that_says_what_it_is_for()
    {
        await ShowAsync(Full);

        Names().ShouldBe(
        [
            "Add connection",
            "notes, Not running, selected",
            "Start notes",
            "Remove notes",
            "Command of notes",
            "Arguments of notes, one on each line",
            "Allow /home/me/code",
            "Take back /home/me/other",
            "Replace the value of NOTES_KEY for notes",
            "Delete the value of NOTES_KEY for notes",
            "Enter the value of NOTES_URL for notes",
            "Remove NOTES_URL from notes",
            "Add a value for notes",
            $"{Outside}: Off",
            $"{Outside}: Ask me, selected",
            $"{Outside}: Allow",
            "Show all 400 characters of the description of send",
            "send: Off",
            "send: Ask me",
            "send: Allow, selected",
            "Take notes away from assistant, Saffron's own",
            "Take notes away from reviewer, Ships with Saffron",
            "Give notes to an agent",
        ]);
    }

    [Fact]
    public async Task The_servers_words_are_drawn_as_text_and_break_without_a_hyphen()
    {
        await ShowAsync(Full);

        Label[] outside = Texts(Outside);

        outside.Length.ShouldBe(2);
        _ui.Run(() => outside.All(label => label.TextType == TextType.Text && label.FormattedText is null && label.StyleClass.Contains(ControlClasses.NoHyphens))).ShouldBeTrue();
        // A word longer than the line would be drawn over the switch beside it.
        _ui.Run(() => outside.Select(label => label.LineBreakMode)).ShouldAllBe(mode => mode == LineBreakMode.CharacterWrap);
        PlaceOf(Texts(ConnectionSentences.ToolsFromOutside).Single()).ShouldBeLessThan(PlaceOf(outside[0]));
    }

    [Fact]
    public async Task Add_a_value_is_away_while_one_is_being_added_and_back_for_the_focus_after()
    {
        await ShowAsync(Full);
        ContentButton add = Named<ContentButton>("Add a value for notes");

        _ui.Post(() => add.Command!.Execute(null));

        Names().ShouldNotContain("Add a value for notes");

        _ui.Post(() => _page.Detail!.ValueEntry!.CancelCommand.Execute(null));

        _ui.Run(() => _view.TargetOf(ConnectionsFocus.Value, null)).ShouldBeSameAs(Named<ContentButton>("Add a value for notes"));
    }

    [Fact]
    public async Task Add_a_value_stays_while_another_value_is_being_replaced()
    {
        await ShowAsync(Full);
        ContentButton replace = Named<ContentButton>("Replace the value of NOTES_KEY for notes");

        _ui.Post(() => replace.Command!.Execute(null));

        Names().ShouldContain("Add a value for notes");
    }

    [Theory]
    [InlineData("Replace the value of NOTES_KEY for notes", "Value of NOTES_KEY for notes, hidden", null)]
    [InlineData("Enter the value of NOTES_URL for notes", "Value of NOTES_URL for notes, hidden", null)]
    [InlineData("Add a value for notes", "Value for notes, hidden", "Name of the variable for notes")]
    public async Task What_can_read_a_value_stands_whole_over_its_masked_field(string button, string field, string? nameField)
    {
        await ShowAsync(Full);
        Texts(ConnectionWords.ValueReach).ShouldBeEmpty();

        ContentButton press = Named<ContentButton>(button);
        _ui.Post(() => press.Command!.Execute(null));

        Entry value = Named<Entry>(field);
        _ui.Run(() => value.IsPassword).ShouldBeTrue();
        Label reach = Texts(ConnectionWords.ValueReach).Single();
        _ui.Run(() => (reach.LineBreakMode, reach.MaxLines)).ShouldBe((LineBreakMode.WordWrap, -1));
        PlaceOf(reach).ShouldBeLessThan(PlaceOf(value));
        Names().Any(name => name == "Name of the variable for notes").ShouldBe(nameField is not null);
        _ui.Run(() => _view.TargetOf(ConnectionsFocus.ValueField, null)).ShouldBeSameAs(nameField is null ? value : Named<Entry>(nameField));
    }

    [Fact]
    public void What_can_read_a_value_is_what_the_owner_was_promised() => ConnectionWords.ValueReach.ShouldBe(
        "Saffron keeps it in your keychain and gives it only to this server, which can pass it on. If the server repeats it in an answer, it is kept in the thread and sent to your model's provider, such as Anthropic. "
        + "Other programs of yours, such as your other servers, can normally read it while the server runs or your keychain is unlocked.");

    [Fact]
    public async Task The_page_says_what_it_has_now_and_no_services()
    {
        await ShowAsync(Full);

        Texts("MCP servers your agents can reach. An agent gets only the ones you give it.").Length.ShouldBe(1);
    }

    [Fact]
    public async Task What_a_folder_risks_stands_over_the_button_that_allows_it()
    {
        await ShowAsync(Full);

        Label risk = Texts(ConnectionWords.FolderRisk).Single();
        PlaceOf(risk).ShouldBeLessThan(PlaceOf(Named<ContentButton>("Allow /home/me/code")));

        _settings.PublishRow(Full with { FoldersToAllow = [] });
        await _ui.Until(() => !_page.Detail!.IsRefusedFolder);
        Texts(ConnectionWords.FolderRisk).ShouldBeEmpty();
        Named<ContentButton>("Take back /home/me/other").ShouldNotBeNull();
    }

    [Fact]
    public async Task What_allow_means_is_under_the_tool_whose_switch_was_set()
    {
        await ShowAsync(Full);
        Texts(ConnectionSentences.AllowMeans).ShouldBeEmpty();

        ContentButton allow = Named<ContentButton>($"{Outside}: Allow");
        await _ui.RunAsync(() => ((IAsyncRelayCommand)allow.Command!).ExecuteAsync(null));

        Label said = Texts(ConnectionSentences.AllowMeans).Single();
        _ui.Run(() => (said.BindingContext as ConnectionToolLine)?.Name).ShouldBe(Outside);
        Names().ShouldContain($"{Outside}: Allow, selected");
    }

    [Fact]
    public async Task Without_a_connection_the_page_says_what_one_is_and_offers_the_first()
    {
        await ShowAsync();

        Names().ShouldBe(["Add connection"]);
        Texts(ConnectionSentences.NoneTitle).Length.ShouldBe(1);
    }

    [Fact]
    public async Task The_add_form_takes_the_place_of_the_connection()
    {
        await ShowAsync(Full);

        ContentButton add = Named<ContentButton>("Add connection");
        _ui.Post(() => add.Command!.Execute(null));

        Names().ShouldBe(
        [
            "Add connection", "notes, Not running",
            "Name of the connection", "Command of the connection", "Arguments of the connection, one on each line", "Add and start", "Cancel adding a connection",
        ]);
        _ui.Run(() => _view.TargetOf(ConnectionsFocus.AddForm, null)).ShouldBeSameAs(Named<Entry>("Name of the connection"));
    }

    [Fact]
    public async Task A_file_with_a_mistake_says_so_over_everything_and_holds_what_writes_it()
    {
        ConnectionsState state = FakeConnectionSettings.State(Full);
        await ShowAsync(state with { Groups = [state.Groups[0] with { Problems = [new ConnectionFileProblem("notes", 4, "Unknown field.")] }] });

        Texts("~/.saffron/connections.yml, line 4, notes: Unknown field.").Length.ShouldBe(1);
        Button open = Named<Button>("Open the connections file");
        PlaceOf(open).ShouldBeLessThan(PlaceOf(Named<Button>("Start notes")));

        string[] dead = _ui.Run(() => Tree(_view).Where(part => part is Button or ContentButton or Entry or Editor && IsShown(part) && !((VisualElement)part).IsEnabled).Select(SemanticProperties.GetDescription).ToArray())!;
        string[] writes = [.. Names().Where(name => name is not ("notes, Not running, selected" or "Start notes") && name != "Open the connections file" && !name.StartsWith("Show all", StringComparison.Ordinal) && !name.StartsWith("Delete", StringComparison.Ordinal))];
        dead.Order().ShouldBe(writes.Order());
    }

    [Theory]
    [InlineData(SecretStoreProblem.Locked, "Unlock: the system keychain")]
    [InlineData(SecretStoreProblem.NoProvider, "Try again: the system keychain")]
    public async Task A_keychain_that_cant_be_asked_has_its_button(SecretStoreProblem problem, string button)
    {
        await ShowAsync(FakeConnectionSettings.State(Full) with { Keychain = problem });

        Named<Button>(button).ShouldNotBeNull();
    }

    [Fact]
    public async Task Focus_goes_to_what_is_there_after_a_press()
    {
        await ShowAsync(Full with { State = ConnectionRunState.NeedsValue, FoldersToAllow = [] });

        _ui.Run(() => _view.TargetOf(ConnectionsFocus.StartButton, null)).ShouldBeSameAs(Named<Button>("Remove notes"), "Start is dead while a value is missing");
        _ui.Run(() => _view.TargetOf(ConnectionsFocus.Value, "NOTES_KEY")).ShouldBeSameAs(Named<ContentButton>("Replace the value of NOTES_KEY for notes"));
        _ui.Run(() => _view.TargetOf(ConnectionsFocus.Value, null)).ShouldBeSameAs(Named<ContentButton>("Add a value for notes"));
        _ui.Run(() => _view.TargetOf(ConnectionsFocus.AgentChip, null)).ShouldBeSameAs(Named<ContentButton>("Give notes to an agent"));

        _settings.PublishRow(Full with { State = ConnectionRunState.NotRunning, FoldersToAllow = [], Values = [] });
        await _ui.Until(() => _page.Detail!.CanStart);
        _ui.Run(() => _view.TargetOf(ConnectionsFocus.StartButton, null)).ShouldBeSameAs(Named<Button>("Start notes"));
    }

    private void Press(string name)
    {
        ContentButton button = Named<ContentButton>(name);
        _ui.Post(() => button.Command!.Execute(null));
    }

    [Theory]
    [InlineData("Off")]
    [InlineData("Ask me")]
    [InlineData("Allow")]
    public async Task Each_part_of_a_switch_sets_what_it_says(string choice)
    {
        await ShowAsync(Full with { Tools = [new ConnectionToolRow("find", "find", "Finds.", choice == "Off" ? ConnectionSwitch.Ask : ConnectionSwitch.Off, true)] });

        ContentButton button = Named<ContentButton>($"find: {choice}");
        await _ui.RunAsync(() => ((IAsyncRelayCommand)button.Command!).ExecuteAsync(null));

        _settings.Calls.ShouldBe([$"tool v0 notes find {choice.Split(' ')[0]}"]);
        _ui.Run(() => button.GetVisualTreeDescendants().OfType<Label>().Single().Text).ShouldBe(choice);
    }

    [Theory]
    [InlineData("Replace the value of NOTES_KEY for notes", 1)]
    [InlineData("Enter the value of NOTES_URL for notes", 0)]
    public async Task When_the_old_value_ends_is_said_where_one_is_replaced(string button, int said)
    {
        await ShowAsync(Full);

        Press(button);

        Texts("A call that is running finishes with the old value. Delete or Restart ends it at once.").Length.ShouldBe(said);
    }

    [Fact]
    public async Task What_another_command_means_is_said_while_one_is_typed()
    {
        const string Text = "It is another program then: its server ends, each tool on Allow asks once before that counts again, its values wait until you say it may have them, and a project's folder has to be allowed again.";
        await ShowAsync(Full);
        Texts(Text).ShouldBeEmpty();

        _ui.Post(() => _page.Detail!.CommandText = "/usr/bin/mine");

        Texts(Text).Length.ShouldBe(1);
        Named<Button>("Save the command of notes").ShouldNotBeNull();
    }

    [Fact]
    public async Task What_the_kept_values_were_entered_for_is_said_over_the_button_that_uses_them()
    {
        await ShowAsync(Full with { Values = [new ConnectionValueRow("NOTES_KEY", ConnectionValueState.ForAnotherCommand)] });

        Label said = Texts("Values marked so were entered when notes was run in another way. It is run like this now:").Single();
        Label[] words = [.. ((string[])["Command", "/usr/bin/notes-mcp", "1", "--stdio", "2", "--vault=home"]).Select(text => Tree(_view).OfType<Label>().Last(label => label.Text == text))];
        int[] places = [PlaceOf(said), .. words.Select(PlaceOf)];
        places.ShouldBe(places.Order());
        PlaceOf(words[^1]).ShouldBeLessThan(PlaceOf(Named<Button>("Use the kept values for notes")));
    }

    [Fact]
    public async Task What_came_of_a_change_and_what_is_not_listed_are_drawn()
    {
        await ShowAsync(Full with { ToolsLeftOut = 1 });
        Texts("1 more tool can't be used and isn't listed.").Length.ShouldBe(1);
        _settings.Answer(new ConnectionChange(ConnectionChangeOutcome.FormNotChangeable, "Change it in the file."));

        await _ui.RunAsync(() => _page.Detail!.Tools[0].OffCommand.ExecuteAsync(null));

        Texts("Change it in the file.").Length.ShouldBe(1);
        Named<Button>("Open the connections file").ShouldNotBeNull();
    }

    [Theory]
    [InlineData(SecretStoreProblem.Locked, "Your keychain is locked, so Saffron can't tell which values are there.")]
    [InlineData(SecretStoreProblem.NotSupportedOnThisPlatform, "Keeping values isn't built for this operating system yet.")]
    [InlineData(SecretStoreProblem.NoProvider, "Saffron can't reach a system keychain on this computer, so it can't keep values. Start a Secret Service provider such as GNOME Keyring or KWallet, then try again.")]
    public async Task What_is_wrong_with_the_keychain_is_drawn(SecretStoreProblem problem, string said)
    {
        await ShowAsync(FakeConnectionSettings.State(Full) with { Keychain = problem });

        Texts(said).Length.ShouldBe(1);
    }

    [Fact]
    public async Task Kept_values_nothing_uses_are_drawn_each_with_its_delete()
    {
        await ShowAsync(FakeConnectionSettings.State(Full) with { Leftovers = [new ConnectionLeftover(ConnectionRef.User("mail"), "KEY")] });

        Texts("Kept values nothing uses").Length.ShouldBe(1);
        Texts("Their connection is gone, or they couldn't be deleted.").Length.ShouldBe(1);
        Texts("mail: KEY").Length.ShouldBe(1);
        Button delete = Named<Button>("Delete the kept value KEY of mail");
        _ui.Run(() => _view.TargetOf(ConnectionsFocus.Leftover, _page.Leftovers[0])).ShouldBeSameAs(delete);
        _ui.Run(() => _view.TargetOf(ConnectionsFocus.Leftover, null)).ShouldBeSameAs(Named<ContentButton>("Add connection"));
    }

    [Fact]
    public async Task With_the_file_wrong_focus_goes_past_the_add_button_that_is_dead()
    {
        ConnectionsState state = FakeConnectionSettings.State(Full);
        await ShowAsync(state with { Groups = [state.Groups[0] with { Problems = [new ConnectionFileProblem("notes", 4, "Unknown field.")] }] });

        _ui.Run(() => _view.TargetOf(ConnectionsFocus.Leftover, null)).ShouldBeSameAs(Named<ContentButton>("notes, Not running, selected"));
    }

    [Theory]
    [InlineData(400)]
    [InlineData(20)]
    public async Task A_description_that_was_cut_says_so_folded_or_not(int length)
    {
        await ShowAsync(Full with { Tools = [new ConnectionToolRow("send", "send", new string('x', length), ConnectionSwitch.Ask, true) { DescriptionIsCut = true }, new ConnectionToolRow("find", "find", "Finds.", ConnectionSwitch.Ask, true)] });

        Texts("Cut here. There was more, and the agent doesn't get it either.").Length.ShouldBe(1);
    }

    [Fact]
    public async Task What_a_folder_risks_is_the_hint_of_its_allow_button()
    {
        await ShowAsync(Full);

        ContentButton allow = Named<ContentButton>("Allow /home/me/code");
        ContentButton takeBack = Named<ContentButton>("Take back /home/me/other");
        _ui.Run(() => SemanticProperties.GetHint(allow)).ShouldBe(ConnectionWords.FolderRisk);
        _ui.Run(() => SemanticProperties.GetHint(takeBack)).ShouldBeNullOrEmpty();
    }

    [Fact]
    public async Task Where_a_key_goes_is_said_under_the_arguments_of_a_connection_too()
    {
        await ShowAsync(Full);

        Label said = Texts("One on each line, without quotes. Put no key here: it goes under Environment.").Single();
        PlaceOf(said).ShouldBeGreaterThan(PlaceOf(Named<Editor>("Arguments of notes, one on each line")));
    }

    [Fact]
    public async Task A_page_that_can_no_longer_be_read_says_so_over_what_it_last_read_and_can_try_again()
    {
        await ShowAsync(Full);
        TaskCompletionSource said = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _page.Announced += _ => said.TrySetResult();

        // The page starts again by itself, and that fails as well.
        _settings.Breaks = true;
        _settings.Break();
        await said.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _ui.Run(() => _page.Reading).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        Texts("Couldn't read your connections.").Length.ShouldBe(1);
        Named<Button>("Start notes").ShouldNotBeNull();
        _settings.Breaks = false;
        Button again = Named<Button>("Try again: your connections");
        _ui.Post(() => again.Command!.Execute(null));
        await _ui.Until(() => !_page.IsUnread);
        Texts("Couldn't read your connections.").ShouldBeEmpty();
        _settings.Reads.ShouldBe(3, "the first, one more by itself, and the press");
    }

    [Fact]
    public async Task A_page_that_was_never_read_can_try_again_too()
    {
        _settings.Breaks = true;
        _ui.Post(_page.Show);
        await _ui.Until(() => _page.IsUnread);

        Texts("Couldn't read your connections.").Length.ShouldBe(1);
        Texts("Reading your connections…").ShouldBeEmpty();
        Named<Button>("Try again: your connections").ShouldNotBeNull();
    }

    [Theory]
    [InlineData(1440 - 56 - 260, 640)]
    [InlineData(960 - 56 - 260, 276)]
    public void The_column_is_the_frames_or_what_the_window_leaves(double page, double column) => ConnectionsView.DetailColumn(page).ShouldBe(column);

    [Theory]
    [InlineData(640, 0, 1)]
    [InlineData(276, 1, 0)]
    public void In_a_narrow_column_the_state_and_the_arguments_go_under_what_they_were_beside(double column, int row, int place)
    {
        ConnectionDetailView detail = _ui.Run(() =>
        {
            ConnectionDetailView view = new();
            view.FitColumn(column, rest: 30);
            return view;
        });

        foreach (string part in (string[])["StateLine", "ArgumentsField"])
        {
            BindableObject moved = (BindableObject)detail.FindByName(part);
            (Grid.GetRow(moved), Grid.GetColumn(moved)).ShouldBe((row, place), part);
        }

        ((View)detail.FindByName("Column")).Margin.ShouldBe(new Thickness(0, 0, 30, 0));
    }

    [Theory]
    [InlineData(0, 16, true)]
    [InlineData(16, 16, true)]
    [InlineData(64, 64, true)]
    [InlineData(192, 192, true)]
    [InlineData(208, 192, false)]
    public void The_arguments_box_is_as_high_as_its_wrapped_text_up_to_a_point(double natural, double height, bool fits)
    {
        Editor editor = _ui.Run(() => (Editor)new ConnectionDetailView().FindByName("ArgumentsEditor"));
        editor.AutoSize.ShouldBe(EditorAutoSizeOption.TextChanges);

        _ui.Run(() => ConnectionFields.ApplyNaturalHeight(editor, natural)).ShouldBe(fits);

        ((ScrollView)editor.Parent).HeightRequest.ShouldBe(height);
    }

    [Fact]
    public void Another_editor_is_not_the_connections_to_size() => _ui.Run(() => ConnectionFields.ApplyNaturalHeight(new Editor(), 40)).ShouldBeNull();

    // --- a project's file (AC-18 to AC-26)

    private static ConnectionsState Asking(ConnectionQuestion question, bool before = false) => FakeConnectionSettings.WithProject(
        FakeConnectionSettings.State(), FakeConnectionSettings.ProjectGroup(new ProjectConnectionsFile(ProjectFileState.Waiting) { Question = question, HasAcceptance = before }, question.Digest));

    private static ConnectionsState WithTheirs(ConnectionRow row) => FakeConnectionSettings.WithProject(
        FakeConnectionSettings.State(), FakeConnectionSettings.ProjectGroup(new ProjectConnectionsFile(ProjectFileState.Accepted) { HasAcceptance = true }, rows: row));

    private static readonly ConnectionQuestion Fetching = new(
        "d1",
        [new ProposedConnection("notes", "npx", ["-y", Outside]) { Code = new ConnectionCode { CannotTell = false, Fetches = true, Packages = ["good@1.2.3"], IsFixed = true }, Values = ["TOKEN"] }])
    { Characters = 40, Lines = 4 };

    [Fact]
    public async Task The_question_has_not_now_before_accept_and_neither_looks_like_the_one_to_press()
    {
        await ShowAsync(Asking(Fetching));

        Names().ShouldBe(["Add connection", "Connections file of the project website, Needs your answer, selected", "Not now: Connections file of the project website", "Accept the Connections file of the project website"]);
        Button accept = Named<Button>("Accept the Connections file of the project website");
        Button notNow = Named<Button>("Not now: Connections file of the project website");
        _ui.Run(() => (ControlClasses.GetClass(accept), ControlClasses.GetClass(notNow), accept.IsFocused)).ShouldBe((ControlClasses.TextRaised, ControlClasses.TextRaised, false));
    }

    /// <summary>What the owner accepted this by (2026-12-24) stands on the page, and before the buttons.</summary>
    [Fact]
    public async Task What_an_accepted_program_can_reach_stands_before_the_buttons_with_where_it_came_from()
    {
        await ShowAsync(Asking(Fetching));

        int accept = PlaceOf(Named<Button>("Accept the Connections file of the project website"));
        string[] said =
        [
            "This file came with the project website, or an agent wrote it there. It asks Saffron to run the program below as you, outside the sandbox.",
            "This names version 1.2.3 of good. What that package fetches when it runs can still change.",
            "What you accept runs as you. It can reach your files, your SSH keys and your Claude login and, while your keychain is unlocked, your Claude and GitHub tokens and the keys of your other connections. It can also change your connections file and Saffron's records. Saffron can't tell whether it is safe, or notice if the program itself changes. What its tools say can also steer an agent, for example into using your other connections.",
            "1 connection, 40 characters on 4 lines.",
        ];
        int[] places = [.. said.Select(text => PlaceOf(Texts(text).Single())), accept];
        places.ShouldBe(places.Order());
        _ui.Run(() => said.All(text => Tree(_view).OfType<Label>().Single(label => label.Text == text).LineBreakMode is LineBreakMode.CharacterWrap or LineBreakMode.WordWrap)).ShouldBeTrue("nothing is cut");
    }

    [Fact]
    public async Task Every_warning_has_the_mark_and_the_files_words_are_drawn_as_text_with_their_number()
    {
        ConnectionCode all = new() { CannotTell = true, Fetches = true, HasCode = true };
        await ShowAsync(Asking(Fetching with { Connections = [Fetching.Connections[0] with { Code = all, Likeness = ConnectionLikeness.Equal, LikeId = "notes", Letters = [new ProposedLetter(2, "о", "U+043E")] }], ComparedWithYours = false }));

        foreach (string warning in (string[])[ConnectionSentences.FetchesUnknown, ConnectionSentences.HasCode, ConnectionSentences.CannotTell, ConnectionSentences.LettersText, ConnectionSentences.LikeYours(ConnectionLikeness.Equal, "notes"), ConnectionSentences.NotCompared, ConnectionWords.ProgramReach])
        {
            Label said = Texts(warning).Single();
            _ui.Run(() => ((Grid)said.Parent).Children.OfType<StatusMark>().Single().Kind).ShouldBe(StatusMarkKind.Caution, warning);
        }

        Label word = Texts(Outside).Single();
        _ui.Run(() => (word.TextType, word.LineBreakMode, word.MaxLines, word.StyleClass.Contains(ControlClasses.NoHyphens))).ShouldBe((TextType.Text, LineBreakMode.CharacterWrap, -1, true));
        _ui.Run(() => ((Grid)word.Parent).Children.OfType<Label>().First().Text).ShouldBe("2");
        Texts("о U+043E").Length.ShouldBe(1);
    }

    [Fact]
    public async Task A_changed_file_is_drawn_with_before_and_now_and_what_went()
    {
        ProposedConnection changed = new("notes", "/bin/new", ["--a"]) { Change = ProposedChange.Changed, Before = new ProposedBefore("/bin/old", ["--a"], []) };
        await ShowAsync(Asking(new ConnectionQuestion("d2", [changed]) { IsChanged = true, Removed = ["mail"] }, before: true));

        Element[] order = [Texts(ConnectionSentences.ChangedSince).Single(), Texts("No longer in the file: mail.").Single(), Texts("Changed").Single(), Texts("Now").Single(), Texts("/bin/new").Single(), Texts("new").Single(),
            Texts("Before, as you accepted it").Single(), Texts("/bin/old").Single(), Texts("gone").Single(), Named<Button>("Accept the Connections file of the project website"), Named<Button>("Stop using this file: Connections file of the project website")];
        order.Select(PlaceOf).ShouldBe(order.Select(PlaceOf).Order());
    }

    [Fact]
    public async Task A_file_too_long_to_read_is_drawn_with_no_accept()
    {
        await ShowAsync(Asking(Fetching with { Characters = 70_000 }));

        Names().ShouldBe(["Add connection", "Connections file of the project website, Needs your answer, selected", "Not now: Connections file of the project website"]);
        Texts(ConnectionSentences.TooLong(70_000)).Length.ShouldBe(1);
    }

    /// <summary>The same as the user's own, but for what only the project's file decides.</summary>
    [Fact]
    public async Task A_projects_connection_is_drawn_with_its_project_and_nothing_that_changes_its_file()
    {
        ConnectionAgentRef builder = new(ConnectionAgentRoot.Project, "builder") { ProjectId = "p1" };
        await ShowAsync(WithTheirs(Full with { Ref = new ConnectionRef("p1", "notes"), CanEditCommand = false, FoldersToAllow = [], AllowedFolders = [], Tools = [], Agents = [builder] }));

        Names().ShouldBe(
        [
            "Add connection",
            "Connections file of the project website, In use",
            "notes, from the project website, Not running, selected",
            "Start notes, from the project website",
            "Replace the value of NOTES_KEY for notes, from the project website",
            "Delete the value of NOTES_KEY for notes, from the project website",
            "Enter the value of NOTES_URL for notes, from the project website",
            "Take notes, from the project website away from builder, From the project website",
            "Give notes, from the project website to an agent",
        ]);
        Texts("From the project website").Length.ShouldBe(2, "under its name, and in the agent's chip");
        Texts("/usr/bin/notes-mcp\n--stdio\n--vault=home").Length.ShouldBe(1);
        Texts("Only the project's file can change this.").Length.ShouldBe(1);
        Texts("A project's agent has it. The project can rewrite that agent at any time, so every call it makes asks you, a tool on Allow too.").Length.ShouldBe(1);
    }

    [Fact]
    public async Task Focus_after_an_answer_goes_to_the_files_row()
    {
        await ShowAsync(Asking(Fetching));

        ContentButton row = Named<ContentButton>("Connections file of the project website, Needs your answer, selected");

        _ui.Run(() => _view.TargetOf(ConnectionsFocus.FileRow, "p1")).ShouldBeSameAs(row);
    }

    /// <summary>The keyboard was in what a changed file took away: it goes to the file's row, and stays where it is anywhere else.</summary>
    [Fact]
    public async Task Focus_in_a_connection_that_is_replaced_goes_to_its_files_row()
    {
        ConnectionRow theirs = Full with { Ref = new ConnectionRef("p1", "notes"), CanEditCommand = false };
        ConnectionsState state = WithTheirs(theirs);
        await ShowAsync(state with { Groups = [state.Groups[0] with { Connections = [Full] }, state.Groups[1]] });
        _ui.Post(() => _page.Groups[1].Rows[0].SelectCommand.Execute(null));
        string file = "Connections file of the project website, In use";

        foreach ((string name, bool goes) in (ReadOnlySpan<(string, bool)>)[("Start notes, from the project website", true), ("notes, from the project website, Not running, selected", true), ("notes, Not running", false), ("Add connection", false)])
        {
            IView has = Named<View>(name);
            has.IsFocused = true;
            _ui.Run(() => _view.AfterReplaced("p1")).ShouldBe(goes ? Named<ContentButton>(file) : null, name);
            has.IsFocused = false;
        }
    }

    /// <summary>A press that would go to Accept, or to what shows more, goes to Not now; the keyboard anywhere else stays there.</summary>
    [Theory]
    [InlineData("Accept the Connections file of the project website", true)]
    [InlineData("Show the last line of the Connections file of the project website", true)]
    [InlineData("Not now: Connections file of the project website", false)]
    [InlineData("Add connection", false)]
    public async Task The_keyboard_leaves_what_answers_for_not_now(string name, bool goes)
    {
        ConnectionQuestion question = name.StartsWith("Show", StringComparison.Ordinal)
            ? Fetching with { Connections = [new ProposedConnection("notes", "x", [.. Enumerable.Range(1, 98).Select(each => $"{each}")])] }
            : Fetching;
        await ShowAsync(Asking(question));
        await _ui.Until(() => _page.File!.CanAccept || _page.File.Lines.Count == ConnectionFileViewModel.LinesShown);
        ConnectionFileView file = Tree(_view).OfType<ConnectionFileView>().Single();
        IView has = Named<View>(name);

        has.IsFocused = true;

        _ui.Run(file.AfterAccept).ShouldBe(goes ? Named<Button>("Not now: Connections file of the project website") : null);
    }

    [Fact]
    public async Task A_change_puts_one_button_where_the_question_was_and_the_keyboard_on_it()
    {
        await ShowAsync(Asking(Fetching));
        ConnectionFileView file = Tree(_view).OfType<ConnectionFileView>().Single();
        IView accept = Named<Button>("Accept the Connections file of the project website");
        accept.IsFocused = true;
        _ui.Run(() => file.IsInQuestion).ShouldBeTrue();

        _settings.Publish(Asking(Fetching with { Digest = "d2" }));
        await _ui.Until(() => _page.File!.IsWithheld);

        Names().ShouldBe(["Add connection", "Connections file of the project website, Needs your answer, selected", "Show what it says now: Connections file of the project website"]);
        Texts(ConnectionSentences.WithheldText(1, wasShown: true)).Length.ShouldBe(1);
        accept.IsFocused = false;
        _ui.Run(() => file.IsInQuestion).ShouldBeFalse();
    }

    /// <summary>What the page asks the keyboard to go to, by the wiring itself: the parts are asked for it.</summary>
    [Theory]
    [InlineData("change", "Accept the Connections file of the project website", "Show what it says now: Connections file of the project website")]
    [InlineData("change", "Connections file of the project website, Needs your answer, selected", null)]
    [InlineData("mistake", "Not now: Connections file of the project website", "Connections file of the project website, Can't be used, selected")]
    [InlineData("gone", "Accept the Connections file of the project website", "Add connection")]
    [InlineData("gone", "Connections file of the project website, Needs your answer, selected", "Add connection")]
    [InlineData("gone", "Add connection", null)]
    [InlineData("change mistake", "Show what it says now: Connections file of the project website", "Connections file of the project website, Can't be used, selected")]
    [InlineData("change gone", "Show what it says now: Connections file of the project website", "Add connection")]
    public async Task The_keyboard_goes_from_what_goes_to_what_is_there(string what, string from, string? to)
    {
        await ShowAsync(Asking(Fetching));
        string[] steps = what.Split(' ');
        foreach (string earlier in steps[..^1])
        {
            _settings.Publish(After(earlier));
            await _ui.Until(() => _page.File!.IsWithheld);
        }

        IView has = Named<View>(from);
        has.IsFocused = true;
        List<string> asked = [];
        _ui.Post(() => Follow(asked));

        _settings.Publish(After(steps[^1]));
        await _ui.Until(() => steps[^1] == "change" ? _page.File!.IsWithheld : _page.File!.Group.File!.State != ProjectFileState.Waiting);
        if (to is not null)
        {
            await _ui.Until(() => asked.Count > 0);
        }

        asked.ShouldBe(to is null ? [] : [to]);

        static ConnectionsState After(string step) => step switch
        {
            "change" => Asking(Fetching with { Digest = "d2" }),
            "mistake" => FakeConnectionSettings.WithProject(FakeConnectionSettings.State(), FakeConnectionSettings.ProjectGroup(new ProjectConnectionsFile(ProjectFileState.HasProblem))),
            _ => FakeConnectionSettings.State(),
        };
    }

    /// <summary>Each part that is asked to take the keyboard, by its name at that time.</summary>
    private void Follow(List<string> asked)
    {
        foreach (VisualElement part in Tree(_view).OfType<VisualElement>().Where(part => part is Button or ContentButton))
        {
            Watch(part);
        }

        _view.DescendantAdded += (_, added) =>
        {
            if (added.Element is VisualElement part and (Button or ContentButton))
            {
                Watch(part);
            }
        };

#pragma warning disable CS0618 // Without a platform it is what says that a part was asked.
        // What is asked has it from then on.
        void Watch(VisualElement part) => part.FocusChangeRequested += (_, request) =>
        {
            request.Result = true;
            asked.Add(SemanticProperties.GetDescription(part) ?? "(none)");
            foreach (IView had in Tree(_view).OfType<VisualElement>().Where(other => other.IsFocused))
            {
                had.IsFocused = false;
            }

            ((IView)part).IsFocused = true;
        };
#pragma warning restore CS0618
    }

    [Fact]
    public async Task The_last_press_of_show_more_gives_the_keyboard_to_not_now_and_each_new_question_is_read_from_its_beginning()
    {
        await ShowAsync(Asking(Fetching with { Connections = [new ProposedConnection("notes", "x", [.. Enumerable.Range(1, 98).Select(each => $"{each}")])] }));
        await _ui.Until(() => _page.File!.Lines.Count == ConnectionFileViewModel.LinesShown);
        List<string> asked = [];
        List<double> scrolled = [];
        ScrollView page = _ui.Run(() => Tree(Tree(_view).OfType<ConnectionFileView>().Single()).OfType<ScrollView>().Single());
        _ui.Post(() =>
        {
            Follow(asked);
            page.ScrollToRequested += (_, request) => scrolled.Add(request.ScrollY);
        });
        Button more = Named<Button>("Show the last line of the Connections file of the project website");
        ((IView)more).IsFocused = true;

        _ui.Post(() => more.Command!.Execute(null));
        await _ui.Until(() => _page.File!.CanAccept);

        asked.ShouldBe(["Not now: Connections file of the project website"]);
        scrolled.ShouldBeEmpty("what the user reads stays where it is");
        _settings.Publish(Asking(Fetching with { Digest = "d2" }));
        await _ui.Until(() => _page.File!.IsWithheld);
        scrolled.ShouldBe([0]);
    }
}
