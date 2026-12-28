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
            "Allow this folder /home/me/code",
            "Command of notes",
            "Arguments of notes, one on each line",
            "Take back /home/me/other",
            "Add a value for notes",
            "Replace the value of NOTES_KEY for notes",
            "Delete the value of NOTES_KEY for notes",
            "Enter the value of NOTES_URL for notes",
            "Remove NOTES_URL from notes",
            $"{Outside}: Off",
            $"{Outside}: Ask me, selected",
            $"{Outside}: Allow",
            "Show all 400 characters of the description of send",
            "send: Off",
            "send: Ask me",
            "send: Allow, selected",
            "Take notes away from assistant, Built in",
            "Take notes away from reviewer, Built in",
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
    public async Task What_can_read_a_value_stands_whole_between_its_masked_field_and_save(string button, string field, string? nameField)
    {
        await ShowAsync(Full);
        IReadOnlyList<string> points = ConnectionSentences.Points(ConnectionWords.ValueReach);
        points.ShouldAllBe(point => Texts(point).Length == 0);

        ContentButton press = Named<ContentButton>(button);
        _ui.Post(() => press.Command!.Execute(null));

        Entry value = Named<Entry>(field);
        _ui.Run(() => value.IsPassword).ShouldBeTrue();
        Button save = Shown<Button>().Single(button => button.Text == ConnectionSentences.Save);
        points.Count.ShouldBe(3);
        foreach (Label reach in points.Select(point => Texts(point).Single()))
        {
            _ui.Run(() => (reach.LineBreakMode, reach.MaxLines)).ShouldBe((LineBreakMode.CharacterWrap, -1));
            PlaceOf(reach).ShouldBeInRange(PlaceOf(value), PlaceOf(save));
        }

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
        PlaceOf(risk).ShouldBeLessThan(PlaceOf(Named<Button>("Allow this folder /home/me/code")));

        _settings.PublishRow(Full with { FoldersToAllow = [] });
        await _ui.Until(() => !_page.Detail!.IsRefusedFolder);
        Texts(ConnectionWords.FolderRisk).ShouldBeEmpty();
        Named<ContentButton>("Take back /home/me/other").ShouldNotBeNull();
    }

    /// <summary>What the user reads and what the button allows are one thing, also when there are two (DQ-323).</summary>
    [Fact]
    public async Task Each_folder_that_was_refused_has_its_own_card_with_its_path_and_its_button()
    {
        await ShowAsync(Full with { FoldersToAllow = [new ConnectionFolder("/home/me/code", "/home/me/code"), new ConnectionFolder("/home/me/more", "/home/me/more")] });

        foreach (string path in (string[])["/home/me/code", "/home/me/more"])
        {
            Button allow = Named<Button>($"Allow this folder {path}");
            string[] said = _ui.Run(() => Tree((VerticalStackLayout)allow.Parent).OfType<Label>().Select(label => label.Text ?? string.Concat(label.FormattedText?.Spans.Select(span => span.Text) ?? [])).ToArray());
            said.ShouldContain($"{ConnectionSentences.FolderRefused}{path}{ConnectionSentences.FolderRefusedAfter}");
            said.ShouldContain(ConnectionWords.FolderRisk);
        }
    }

    /// <summary>A word of Saffron's stands in a pill apart from the file's, so no name in the file can look as if it had one (DQ-331).</summary>
    [Fact]
    public async Task What_is_new_and_what_is_gone_is_said_in_a_pill_beside_the_files_own_text()
    {
        ProposedConnection changed = new("notes New", "/bin/x", ["--a", "new"]) { Change = ProposedChange.Changed, Before = new ProposedBefore("/bin/x", ["--a"], []) };
        await ShowAsync(Asking(new ConnectionQuestion("d2", [changed]) { IsChanged = true }, before: true));

        TagPill[] pills = Shown<TagPill>();
        _ui.Run(() => pills.Select(pill => (((Layout)pill.Parent).Children.OfType<Label>().First().Text, pill.Text)).ToArray()).ShouldBe([("notes New", "Changed"), ("new", "new")]);
    }

    /// <summary>In one paragraph with whose words the names are, before any switch is set (DQ-324).</summary>
    [Fact]
    public async Task What_allow_means_stands_over_the_tools()
    {
        await ShowAsync(Full);

        Label said = Texts("Names and descriptions are the server's own words. Allow means agents that have this connection use the tool without asking you: better not for one that writes files, runs commands or sends things.").Single();
        PlaceOf(said).ShouldBeLessThan(PlaceOf(Named<ContentButton>($"{Outside}: Allow")));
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
            "stdio, a program on this computer, selected", "http, a server on the web", "Name of the connection", "Command of the connection", "Arguments of the connection, one on each line", "Add a value for the server", "Cancel adding a connection", "Add and start",
        ]);
        _ui.Run(() => _view.TargetOf(ConnectionsFocus.AddForm, null)).ShouldBeSameAs(Named<Entry>("Name of the connection"));
    }

    // --- issue #86: the form under Command and Arguments, and what a connection's page says of them

    private const string Canary = "made-up-value-86ff";

    /// <summary>No text on the page has it; a masked field may.</summary>
    private void HoldsNoCanary() => _ui.Run(() => Tree(_view).All(part =>
        part is Entry { IsPassword: true } || !$"{(part as Label)?.Text} {(part as InputView)?.Text} {SemanticProperties.GetDescription(part)} {SemanticProperties.GetHint(part)}".Contains(Canary, StringComparison.Ordinal))).ShouldBeTrue();

    [Fact]
    public async Task A_command_line_is_drawn_as_its_parts_and_a_setting_waits_without_its_value()
    {
        await ShowAsync(Full);
        _ui.Post(() =>
        {
            _page.OpenAddCommand.Execute(null);
            _page.Add.Command = $"TOKEN={Canary} npx --mode MODE={Canary} -y";
            _page.Add.Arguments = $"UV_PUBLISH_TOKEN={Canary}";
        });
        await _ui.RunAsync(() => _page.Add.Form.RecogniseAsync());

        HoldsNoCanary();
        Names().Skip(2).ShouldBe(
        [
            "stdio, a program on this computer, selected", "http, a server on the web", "Name of the connection", "Command of the connection",
            "Keep TOKEN in the keychain", "Take out TOKEN",
            "Keep MODE in the keychain", "Leave MODE as an argument", "Take out MODE",
            "Split the command line into the command and its arguments", "Put the command line back as it was typed",
            "Arguments of the connection, one on each line",
            "Leave UV_PUBLISH_TOKEN as an argument", "Take out UV_PUBLISH_TOKEN",
            "Add a value for the server", "Cancel adding a connection", "Add and start",
        ]);
        Button split = Named<Button>("Split the command line into the command and its arguments");
        _ui.Run(() => split.IsEnabled).ShouldBeFalse();
        Texts(ConnectionSentences.LineFound).ShouldHaveSingleItem();
        Texts("--mode, before it, stays as an argument.").ShouldHaveSingleItem();
        Texts(ConnectionSentences.ChooseBefore("TOKEN")).ShouldHaveSingleItem();
        _ui.Run(() => Tree(Named<Button>("Keep MODE in the keychain").Parent).OfType<Button>().Any(button => ControlClasses.GetClass(button) == ControlClasses.TextFilled)).ShouldBeFalse("none of the answers is Saffron's");
        ConnectionSettingOffer second = _ui.Run(() => _page.Add.Form.Offers[1]);
        _ui.Run(() => _view.TargetOf(ConnectionsFocus.FormOffer, second)).ShouldBeOfType<Border>().ShouldSatisfyAllConditions(
            card => KeyboardStop.GetIsRead(card).ShouldBeTrue("a second press on what asked for it must not answer"),
            card => AutomationProperties.GetIsInAccessibleTree(card).ShouldBe(true),
            card => SemanticProperties.GetDescription(card).ShouldBe(second.Said),
            card => card.GetVisualTreeDescendants().ShouldContain(Named<Button>("Keep MODE in the keychain")));

        _ui.Post(() =>
        {
            foreach (ConnectionSettingOffer offer in _page.Add.Form.Offers.ToArray())
            {
                (offer.CanKeep ? offer.KeepCommand : offer.TakeOutCommand).Execute(null);
            }
        });
        _ui.Run(() => split.IsEnabled).ShouldBeTrue();
        _ui.Run(() => _view.TargetOf(ConnectionsFocus.FormSplit, null)).ShouldBeSameAs(split);
        Entry value = Named<Entry>("Value of TOKEN, hidden");
        _ui.Run(() => (value.IsPassword, value.Text)).ShouldBe((true, Canary));
        HoldsNoCanary();
    }

    /// <summary>Typed a letter at a time, it is no paste: that the field was left is what recognises it (AC-32).</summary>
    [Theory]
    [InlineData(true, "Command")]
    [InlineData(true, "Arguments")]
    [InlineData(false, "Command")]
    [InlineData(false, "Arguments")]
    public async Task A_field_that_is_left_is_looked_at(bool isAdding, string which)
    {
        await ShowAsync(Full);
        if (isAdding)
        {
            Press("Add connection");
        }

        string whose = isAdding ? "the connection" : "notes";
        InputView field = which == "Command" ? Named<Entry>($"Command of {whose}") : Named<Editor>($"Arguments of {whose}, one on each line");
        ConnectionCommandForm form = _ui.Run(() => isAdding ? _page.Add.Form : _page.Detail!.Form);
        _ui.Post(() => field.Text = string.Empty);
        foreach (char letter in $"TOKEN={Canary}")
        {
            _ui.Post(() => field.Text += letter);
        }

        _ui.Run(() => form.Offers.Count).ShouldBe(0);
        _ui.Post(() => KeyboardFocus.HasLeft(field));
        await _ui.Until(() => form.Offers.Count == 1);

        HoldsNoCanary();
    }

    [Fact]
    public async Task A_value_by_hand_asks_for_its_name_first()
    {
        await ShowAsync(Full);
        _ui.Post(() =>
        {
            _page.OpenAddCommand.Execute(null);
            _page.Add.Form.AddValueCommand.Execute(null);
        });
        ConnectionFormValue row = _ui.Run(() => _page.Add.Form.Values[0]);

        VisualElement? first = _ui.Run(() => _view.TargetOf(ConnectionsFocus.FormValue, row));
        _ui.Run(() => (first as Entry)?.IsPassword).ShouldBe(false);
        _ui.Post(() => row.NameText = "TOKEN");
        VisualElement? then = _ui.Run(() => _view.TargetOf(ConnectionsFocus.FormValue, row));
        _ui.Run(() => (then as Entry)?.IsPassword).ShouldBe(true);
        _ui.Run(() => Shown<Label>().Select(label => label.Text).Intersect(ConnectionSentences.Points(ConnectionWords.ValueReach)).Count()).ShouldBe(3, "what can read it, whole");
    }

    [Fact]
    public async Task A_line_that_is_not_understood_is_said_under_its_field()
    {
        await ShowAsync(Full);
        _ui.Post(() =>
        {
            _page.OpenAddCommand.Execute(null);
            _page.Add.Command = "npx a && b";
        });
        await _ui.RunAsync(() => _page.Add.Form.RecogniseAsync());

        string said = _ui.Run(() => _page.Add.Form.LineProblem);
        int place = PlaceOf(Shown<Label>().Single(label => SemanticProperties.GetDescription(label) == said));
        place.ShouldBeGreaterThan(PlaceOf(Named<Entry>("Command of the connection")));
        place.ShouldBeLessThan(PlaceOf(Named<Editor>("Arguments of the connection, one on each line")));
        Names().ShouldNotContain("Split the command line into the command and its arguments");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("/home/me/.asdf/shims/npx")]
    public async Task A_program_that_was_not_found_is_shown_with_the_one_that_could_be_used(string? usual)
    {
        await ShowAsync(Full with { Command = "npx", State = ConnectionRunState.Failed, Problem = "Its program wasn't found, or can't be run.", MissingProgram = new ConnectionMissingProgram(true, usual) });

        Label said = Named<Label>("The program wasn't found. Saffron looked for npx in the folders of the PATH it was started with, which on a desktop can be other ones than in a terminal.");
        _ui.Run(() => (said.TextType, said.LineBreakMode)).ShouldBe((TextType.Text, LineBreakMode.CharacterWrap));
        Names().Count(name => name == $"Use this program for notes: {usual}").ShouldBe(usual is null ? 0 : 1);
        Texts(ConnectionSentences.UseChangesCommand).Length.ShouldBe(usual is null ? 0 : 1);
        if (usual is not null)
        {
            PlaceOf(Texts(ConnectionSentences.UseChangesCommand).Single()).ShouldBeLessThan(PlaceOf(Named<Button>($"Use this program for notes: {usual}")));
        }
    }

    [Fact]
    public async Task Settings_in_the_file_are_named_with_a_button_each_and_never_a_value()
    {
        // The arguments' own field has them, as the file does: this is about the box under it.
        ConnectionRow row = Full with { Arguments = [$"TOKEN={Canary}", $"KEY={Canary}", $"UV_X={Canary}"] };
        await ShowAsync(row);

        Names().Where(name => name.Contains("keychain", StringComparison.Ordinal)).ShouldBe(["Move TOKEN of notes to the keychain", "Move KEY of notes to the keychain", "Move all of them to the keychain: the settings of notes"]);
        Texts(ConnectionSentences.MoveChangesCommand).ShouldHaveSingleItem();
        _ui.Run(() => SemanticProperties.GetHint(Named<ContentButton>("Move TOKEN of notes to the keychain"))).ShouldBe(ConnectionSentences.MoveChangesCommand, "it stands under the buttons");
        Texts(ConnectionSentences.SettingRefused).ShouldHaveSingleItem();
        _ui.Run(() => Tree(_view).OfType<Label>().Any(label => IsShown(label) && label.Text?.Contains(Canary, StringComparison.Ordinal) == true)).ShouldBeFalse();

        ContentButton move = Named<ContentButton>("Move TOKEN of notes to the keychain");
        await _ui.RunAsync(() => ((IAsyncRelayCommand)move.Command!).ExecuteAsync(null));
        Texts(_ui.Run(() => _page.Detail!.OldValue)).ShouldHaveSingleItem();
        _ui.Run(() => Shown<Label>().Select(label => label.Text).Intersect(ConnectionSentences.OldValueSteps).Count()).ShouldBe(3);

        // The last of the three steps is a press (DQ-353).
        await _ui.Until(() => _page.Detail!.OldValues.Count == 1);
        Button replace = Named<Button>("Replace TOKEN: the old value was in a plain file");
        _ui.Post(() => replace.Command!.Execute(null));
        _ui.Run(() => _page.Detail!.ValueEntry!.FixedName).ShouldBe("TOKEN");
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

    /// <summary>What there is to do after Move it to the keychain is to replace the value that was in the file, also when the engine's state comes after the answer.</summary>
    [Fact]
    public async Task After_a_move_the_focus_goes_to_replace_the_old_value()
    {
        await ShowAsync(Full with { State = ConnectionRunState.NeedsValue, FoldersToAllow = [], CanEditCommand = true, Arguments = ["MODE=x"] });
        List<VisualElement?> asked = [];
        _page.FocusAsked += (focus, item) => asked.Add(_view.TargetOf(focus, item));

        await _ui.RunAsync(() => _page.Detail!.PlainSettings.Single().MoveCommand.ExecuteAsync(null));
        await _ui.Until(() => _page.Detail!.OldValues.Count == 1);

        _ui.Run(() => asked[^1]).ShouldBeSameAs(Named<Button>("Replace MODE: the old value was in a plain file"));
        int before = asked.Count;
        _settings.PublishRow(_ui.Run(() => _page.Detail!.Row) with { State = ConnectionRunState.Starting });
        await _ui.Until(() => _page.Detail!.Row.State == ConnectionRunState.Starting);
        asked.Count.ShouldBe(before, "once");
    }

    /// <summary>A name longer than a line goes on over the next one, and nothing lies over it.</summary>
    [Fact]
    public async Task A_projects_long_name_takes_the_lines_it_needs()
    {
        await ShowAsync(FakeConnectionSettings.WithProject(
            FakeConnectionSettings.State(), FakeConnectionSettings.ProjectGroup(new ProjectConnectionsFile(ProjectFileState.Accepted) { HasAcceptance = true }, name: new string('w', 255))));

        // DQ-412: the word in capitals, the name as it is written.
        Label heading = _ui.Run(() => Tree(_view).OfType<Label>().Single(label => SemanticProperties.GetDescription(label) == "Project · " + new string('w', 255)));
        _ui.Run(() => heading.Text).ShouldBe(new string('w', 255));
        _ui.Run(() => _page.Groups.Select(group => (group.Word, group.HeadingProject)).ToArray()).ShouldBe([("YOURS", null), ("PROJECT", new string('w', 255))]);
        (heading.HeightRequest, heading.LineBreakMode).ShouldBe((-1, LineBreakMode.CharacterWrap));
        _ui.Run(() => _page.Groups.Select(group => (group.HeadingName == "Yours", group.HasHeading)).ToArray()).ShouldBe([(true, false), (false, true)]);
    }

    /// <summary>DQ-429: one mark for a point, wherever it stands.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Every_point_has_the_same_mark(bool isLoud) =>
        _ui.Run(() => ((Label)new PointList { IsLoud = isLoud, Points = ["one"] }.Children.OfType<Grid>().Single().Children[0]).Text).ShouldBe("•");

    /// <summary>One is narrower than two: every step's words begin at the same place.</summary>
    [Fact]
    public void The_steps_begin_under_each_other()
    {
        double[] widths = _ui.Run(() => new PointList { IsNumbered = true, Points = ["one", "two", "three"] }.Children.OfType<Grid>().Select(row => ((Label)row.Children[0]).WidthRequest).ToArray());

        widths.ShouldBe([Metrics.Connections.StepNumberWidth, Metrics.Connections.StepNumberWidth, Metrics.Connections.StepNumberWidth]);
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
        string[] said = ["Saving this makes it another program:", "Its server ends.", "Each tool on Allow asks once before that counts again.", "Its values wait until you say it may have them.", "A project's folder has to be allowed again."];
        await ShowAsync(Full);
        said.ShouldAllBe(text => Texts(text).Length == 0);

        _ui.Post(() => _page.Detail!.CommandText = "/usr/bin/mine");

        said.ShouldAllBe(text => Texts(text).Length == 1);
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

    // --- the list (DQ-316) and Left over (DQ-326, DQ-383)

    [Fact]
    public async Task A_row_has_its_state_under_its_name_and_why_and_its_transport_at_the_right()
    {
        await ShowAsync(
            Full,
            Full with { Ref = ConnectionRef.User("semgrep"), State = ConnectionRunState.Failed, Problem = "A sentence only its page has.", ShortProblem = "it stopped" },
            Full with { Ref = ConnectionRef.User("web"), State = ConnectionRunState.NeedsValue, Web = FakeConnectionSettings.WebOf("https://docs.example.com/mcp") });

        _ui.Run(() => _page.Groups[0].Rows.Select(row => (row.Name, row.State, row.Transport, row.Mark)).ToArray()).ShouldBe(
        [
            ("notes", "Not running", "stdio", StatusMarkKind.Waiting),
            ("semgrep", "Can't be used", "stdio", StatusMarkKind.Stopped),
            ("web", "Needs a key", "http", StatusMarkKind.NeedsYou),
        ]);
        ContentButton broken = Named<ContentButton>("semgrep, Can't be used: it stopped");
        Tooltip.GetText(broken).ShouldBe("Can't be used: it stopped");
        _ui.Run(() => Tree(broken).OfType<Label>().Where(IsShown).Select(label => label.Text).ToArray()).ShouldBe(["semgrep", "Can't be used: it stopped", "stdio"]);
        Label state = _ui.Run(() => Tree(broken).OfType<Label>().Single(label => label.Text == "Can't be used: it stopped"));

        // H-S19: one line, whose end is what is cut, never the state.
        _ui.Run(() => state.LineBreakMode).ShouldBe(LineBreakMode.TailTruncation);
        Label calm = Texts("Not running")[0];
        _ui.Run(() => (state.TextColor == Role("Color.Danger"), calm.TextColor == Role("Color.TextSecondary"))).ShouldBe((true, true));

        static Color Role(string key) => (Color)Application.Current!.Resources[key];
    }

    [Fact]
    public async Task The_headings_say_whose_the_connections_are()
    {
        ConnectionsState state = FakeConnectionSettings.WithProject(FakeConnectionSettings.State(Full), FakeConnectionSettings.ProjectGroup(new ProjectConnectionsFile(ProjectFileState.Accepted) { HasAcceptance = true }));
        await ShowAsync(state);

        _ui.Run(() => Texts("YOURS").Concat(Texts("website")).Select(SemanticProperties.GetDescription).ToArray()).ShouldBe(["Yours", "Project · website"]);
        _ui.Run(() => _page.Groups[1].FileRows[0].Transport).ShouldBe(".saffron/");
        Texts("Saved in ~/.saffron/connections.yml. Keys you enter are kept in your keychain, not in this file.").Length.ShouldBe(1);
    }

    [Fact]
    public async Task What_is_left_over_is_one_row_with_a_count_that_opens_a_page_of_its_own()
    {
        await ShowAsync(FakeConnectionSettings.State(Full) with
        {
            Leftovers = [new ConnectionLeftover(ConnectionRef.User("mail"), "KEY")],
            SignInsLeft = [],
        });
        Texts("KEY").ShouldBeEmpty();

        _ui.Post(() => Named<ContentButton>("Left over, 1").Activate());

        Names().ShouldContain("Left over, 1, selected");
        Names().ShouldContain("notes, Not running");
        Texts("Their connection is gone, or Saffron couldn't delete them. They are given to nothing.").Length.ShouldBe(1);
        (Texts("KEY").Length, Texts("mail").Length).ShouldBe((1, 1));
        _settings.Calls.ShouldBeEmpty();
        ContentButton delete = Named<ContentButton>("Delete the kept value KEY of mail");
        _ui.Run(() => _view.TargetOf(ConnectionsFocus.Leftover, _page.Leftovers[0])).ShouldBeSameAs(delete);
        _ui.Run(() => _view.TargetOf(ConnectionsFocus.Leftover, null)).ShouldBeSameAs(Named<ContentButton>("Add connection"));

        _ui.Post(() => Named<ContentButton>("notes, Not running").Activate());
        Names().ShouldContain("Left over, 1");
        Names().ShouldContain("Remove notes");
    }

    [Fact]
    public async Task A_change_of_the_connections_does_not_close_it()
    {
        ConnectionsState state = FakeConnectionSettings.State(Full) with { Leftovers = [new ConnectionLeftover(ConnectionRef.User("mail"), "KEY")] };
        await ShowAsync(state);
        _ui.Post(() => _page.OpenLeftCommand.Execute(null));

        _settings.Publish(FakeConnectionSettings.State(Full with { State = ConnectionRunState.Running }) with { Leftovers = state.Leftovers });
        await _ui.Until(() => _page.Groups[0].Rows[0].State == "Running");

        _page.IsOnLeft.ShouldBeTrue();
        Texts("KEY").Length.ShouldBe(1);
    }

    /// <summary>What was beneath doesn't come under a press on its way.</summary>
    [Fact]
    public async Task When_the_last_of_it_goes_its_row_goes_and_its_page_says_that_nothing_is_left()
    {
        await ShowAsync(FakeConnectionSettings.State(Full) with { Leftovers = [new ConnectionLeftover(ConnectionRef.User("mail"), "KEY")] });
        _ui.Post(() => _page.OpenLeftCommand.Execute(null));

        _settings.Publish(FakeConnectionSettings.State(Full));
        await _ui.Until(() => !_page.HasLeftOver);

        Texts("Nothing is left over any more.").Length.ShouldBe(1);
        Names().ShouldNotContain("Remove notes");
        Names().ShouldNotContain("Left over");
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

        Button allow = Named<Button>("Allow this folder /home/me/code");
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
    [InlineData(0, 19.2, true)]
    [InlineData(16, 19.2, true)]
    [InlineData(64, 64, true)]
    [InlineData(230, 230, true)]
    [InlineData(250, 230.4, false)]
    public void The_arguments_box_is_as_high_as_its_wrapped_text_up_to_a_point(double natural, double height, bool fits)
    {
        Editor editor = _ui.Run(() => (Editor)new ConnectionDetailView().FindByName("ArgumentsEditor"));
        editor.AutoSize.ShouldBe(EditorAutoSizeOption.TextChanges);

        _ui.Run(() => ConnectionFields.ApplyNaturalHeight(editor, natural)).ShouldBe(fits);

        ((ScrollView)editor.Parent).HeightRequest.ShouldBe(height, 0.001);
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
            "It fetches this from the network when it starts, and runs it: good, version 1.2.3. What that package fetches when it runs can still change.",
            "What you accept runs as you. It can:",
            .. ConnectionWords.ProgramReachPoints,
            "Saffron can't tell whether it is safe, or notice if the program itself changes.",
            "1 connection, 40 characters on 4 lines.",
        ];
        Label Said(string text) => _ui.Run(() => Tree(_view).OfType<Label>().Single(label => IsShown(label) && (label.Text ?? string.Concat(label.FormattedText?.Spans.Select(span => span.Text) ?? [])) == text));
        int[] places = [.. said.Select(text => PlaceOf(Said(text))), accept];
        places.ShouldBe(places.Order());
        _ui.Run(() => said.All(text => Said(text).LineBreakMode is LineBreakMode.CharacterWrap or LineBreakMode.WordWrap)).ShouldBeTrue("nothing is cut");
    }

    [Fact]
    public async Task Every_warning_has_the_mark_and_the_files_words_are_drawn_as_text_with_their_number()
    {
        ConnectionCode all = new() { CannotTell = true, Fetches = true, HasCode = true };
        await ShowAsync(Asking(Fetching with { Connections = [Fetching.Connections[0] with { Code = all, Likeness = ConnectionLikeness.Equal, LikeId = "notes", Letters = [new ProposedLetter(2, "о", "U+043E")] }], ComparedWithYours = false }));

        foreach (string warning in (string[])[ConnectionSentences.FetchesUnknown, ConnectionSentences.HasCode, ConnectionSentences.CannotTell, ConnectionSentences.LettersText, ConnectionSentences.LikeYours(ConnectionLikeness.Equal, "notes"), ConnectionSentences.NotCompared, ConnectionWords.ProgramReachTitle])
        {
            Label said = Texts(warning).Single();
            _ui.Run(() => Tree((Grid)said.Parent).OfType<StatusMark>().Single().Kind).ShouldBe(StatusMarkKind.Caution, warning);
        }

        Label word = Texts(Outside).Single();
        _ui.Run(() => (word.TextType, word.LineBreakMode, word.MaxLines, word.StyleClass.Contains(ControlClasses.NoHyphens))).ShouldBe((TextType.Text, LineBreakMode.CharacterWrap, -1, true));
        _ui.Run(() => ((Grid)word.Parent.Parent).Children.OfType<Label>().First().Text).ShouldBe("2");
        Texts("о U+043E").Length.ShouldBe(1);
    }

    [Fact]
    public async Task A_changed_file_is_drawn_with_before_and_now_and_what_went()
    {
        ProposedConnection changed = new("notes", "/bin/new", ["--a"]) { Change = ProposedChange.Changed, Before = new ProposedBefore("/bin/old", ["--a"], []) };
        await ShowAsync(Asking(new ConnectionQuestion("d2", [changed]) { IsChanged = true, Removed = ["mail"] }, before: true));

        Element[] order = [Texts(ConnectionSentences.ChangedSince).Single(), Texts("No longer in the file: mail.").Single(), Texts("Changed").Single(), Texts("/bin/new").Single(), Texts("new").Single(),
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
            "Take notes, from the project website away from builder, Project · website",
            "Give notes, from the project website to an agent",
        ]);
        (Texts("From the project website").Length, Texts("Project · website").Length).ShouldBe((1, 1), "under its name, and in the agent's chip");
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

    /// <summary>At the minimum window the heading and the state leave no room for a word beside them.</summary>
    [Fact]
    public async Task Whose_file_it_is_goes_under_its_heading_where_there_is_no_room_beside_it()
    {
        await ShowAsync(Asking(Fetching));

        Label whose = _ui.Run(() => Tree(_view).OfType<ConnectionFileView>().SelectMany(Tree).OfType<Label>().Single(label => DesignId.GetId(label) == "span:whose file"));

        _ui.Run(() => whose.Parent).ShouldBeOfType<WrapRow>();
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

    /// <summary>Start is dead once a value waits for another command: the keyboard, which a change of the command had just put there, goes to what is alive.</summary>
    [Theory]
    [InlineData("Start notes", "Remove notes")]
    [InlineData("Remove notes", null)]
    public async Task The_keyboard_leaves_a_start_that_goes_dead(string from, string? to)
    {
        await ShowAsync(Full with { Values = [new ConnectionValueRow("KEY", ConnectionValueState.Kept)] });
        ((IView)Named<View>(from)).IsFocused = true;
        List<string> asked = [];
        _ui.Post(() => Follow(asked));

        _settings.PublishRow(Full with { State = ConnectionRunState.NeedsValue, Values = [new ConnectionValueRow("KEY", ConnectionValueState.ForAnotherCommand)] });
        await _ui.Until(() => !_page.Detail!.CanStart && (to is null || asked.Count > 0));

        asked.ShouldBe(to is null ? [] : [to]);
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
