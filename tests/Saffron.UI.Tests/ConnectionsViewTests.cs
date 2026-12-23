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
        _page = new ConnectionsViewModel(new ConnectionsServices(_settings, _world.Threads, new DialogPresenter(_keyboard), _keyboard, _ui));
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
        "Saffron keeps it in your keychain and gives it only to this server. If the server repeats it in an answer, it is kept in the thread and sent to your model's provider, such as Anthropic. "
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
}
