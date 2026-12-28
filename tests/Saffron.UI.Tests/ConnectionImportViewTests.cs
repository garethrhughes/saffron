using Microsoft.Maui.Controls;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Fakes;
using Saffron.UI.Controls;
using Saffron.UI.Settings;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0042, AC-24 to AC-28 and AC-33: what the list of Import a config draws, from its XAML.</summary>
public sealed class ConnectionImportViewTests : IDisposable
{
    private readonly TestDispatcher _ui = new();
    private readonly TestKeyboard _keyboard = new();
    private readonly FakeConnectionSettings _settings = new();
    private readonly FakeConnectionImport _import = new() { Next = new ConnectionImportRead(Fixtures.ImportListOfAgents) };
    private readonly FakeWorld _world = new(TimeProvider.System);
    private readonly ConnectionsViewModel _page;
    private readonly ConnectionsView _view;

    static ConnectionImportViewTests() => PopoverHeightTests.Prepare();

    public ConnectionImportViewTests()
    {
        _page = new ConnectionsViewModel(new ConnectionsServices(_settings, _settings, _world.Threads, new DialogPresenter(_keyboard), _keyboard, _ui)
        {
            Import = _import,
            FileChooser = new TestFolderPicker { FileAnswer = "/home/me/.mcp.json" },
        });
        _view = _ui.Run(() => new ConnectionsView { BindingContext = _page });
    }

    public void Dispose() => _ui.Post(_page.Hide);

    private async Task OpenAsync()
    {
        _ui.Post(_page.Show);
        await _ui.Until(() => _page.IsRead);
        await _ui.RunAsync(() => _page.OpenImportCommand.ExecuteAsync(null));
        await _ui.Until(() => _page.Import is not null);

        // The servers are drawn a few at a time, each time after a turn of its own: each is waited for, so that a long list on a busy machine is not one long wait.
        (int drawn, int all) = Drawn();
        while (drawn < all)
        {
            int before = drawn;
            await _ui.Until(() => _page.Import!.Rows.Count > before);
            (drawn, all) = Drawn();
        }

        (int, int) Drawn() => _ui.Run(() => (_page.Import!.Rows.Count, _page.Import.Count));
    }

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

    private T[] Shown<T>() where T : Element => _ui.Run(() => ((IVisualTreeElement)_view).GetVisualTreeDescendants().OfType<T>().Where(IsShown).ToArray());

    private string?[] Names() => _ui.Run(() => Shown<View>().Where(part => part is Button or ContentButton or Entry).Select(part => SemanticProperties.GetDescription(part)).ToArray());

    [Fact]
    public async Task Every_control_says_what_it_is_of()
    {
        await OpenAsync();

        string?[] names = Names();
        names.ShouldAllBe(name => !string.IsNullOrEmpty(name));
        foreach (string name in (string[])["Import a config", "Name in Saffron: Tasks", "Add Tasks, off", "Show what is hidden in STORE_KEY of store", "Keep it in the keychain: STORE_KEY of store", "Add it as it is: search", "Cancel importing"])
        {
            names.ShouldContain(name);
        }
    }

    [Fact]
    public async Task Whoever_could_have_written_the_file_is_said_before_all_that_is_in_it()
    {
        await OpenAsync();

        string?[] texts = _ui.Run(() => Shown<Label>().Select(label => label.Text).ToArray());
        int warned = Array.IndexOf(texts, ConnectionSentences.ImportByAgents);
        warned.ShouldBeInRange(0, Array.IndexOf(texts, "Tasks"));
        texts.Count(text => text == ConnectionSentences.CommandAsItIs).ShouldBeGreaterThan(0);
        foreach (string said in (string[])[ConnectionSentences.ImportText, ConnectionSentences.ImportKeys, .. ConnectionSentences.ImportReachPoints])
        {
            Array.IndexOf(texts, said).ShouldBeInRange(warned, Array.IndexOf(texts, "Tasks"));
        }
    }

    [Fact]
    public async Task Texts_of_the_file_are_never_read_as_markup_or_given_hyphens()
    {
        await OpenAsync();

        string[] outside = [.. Fixtures.ImportList.Rows.Select(row => row.Name), "@orchard/tasks@1.4.2", @"--root\u{200B}"];
        Label[] labels = [.. Shown<Label>().Where(label => outside.Contains(_ui.Run(() => label.Text)))];
        labels.Length.ShouldBeGreaterThanOrEqualTo(outside.Length);
        _ui.Run(() => labels.All(label => label.TextType == TextType.Text && label.LineBreakMode == LineBreakMode.CharacterWrap && label.StyleClass?.Contains("no-hyphens") == true)).ShouldBeTrue();
    }

    /// <summary>AC-39: also when nothing in the file was recognised.</summary>
    [Fact]
    public async Task That_not_every_key_is_recognised_is_said_when_none_was()
    {
        _import.Next = new ConnectionImportRead(Fixtures.ImportList with { Rows = [Fixtures.ImportProgram] });
        await OpenAsync();

        Shown<ImportMarkView>().ShouldBeEmpty();
        _ui.Run(() => Shown<Label>().Select(label => label.Text).ToArray()).ShouldContain(ConnectionSentences.ImportKeys);
        ConnectionSentences.ImportKeys.ShouldContain("can't recognise every key");
    }

    /// <summary>AC-36: a mark is a part of the page with a button of its own, and shows what it hides in itself.</summary>
    [Fact]
    public async Task A_mark_is_a_box_with_a_button_and_never_a_text_of_the_line()
    {
        await OpenAsync();

        ImportMarkView[] marks = Shown<ImportMarkView>();
        _ui.Run(() => marks.Select(mark => ((IVisualTreeElement)mark).GetVisualTreeDescendants().OfType<ContentButton>().Any(IsShown)).ToArray())
            .ShouldBe([true, true, true, true, false], "the last is of an address that can't be used");
        _import.Hidden[(1, ImportFormKind.AsWritten, 0)] = "made-up";
        ContentButton show = _ui.Run(() => ((IVisualTreeElement)marks[0]).GetVisualTreeDescendants().OfType<ContentButton>().Single());

        _ui.Post(() => show.Command!.Execute(null));

        _ui.Run(() => ((IVisualTreeElement)marks[0]).GetVisualTreeDescendants().OfType<Label>().Where(IsShown).Select(label => label.Text).ToArray()).ShouldBe(["made-up", ConnectionSentences.HideIt]);
        _ui.Run(() => IsShown(show)).ShouldBeTrue("the keyboard is still on it");
    }

    [Fact]
    public async Task The_keyboard_begins_at_the_top_and_goes_to_what_is_missing()
    {
        await OpenAsync();
        ConnectionImportRow store = _ui.Run(() => _page.Import!.Rows[1]);
        ConnectionImportRow search = _ui.Run(() => _page.Import!.Rows[2]);
        ConnectionImportRow tasks = _ui.Run(() => _page.Import!.Rows[0]);

        string? Target(ConnectionsFocus focus, object? item) => _ui.Run(() => SemanticProperties.GetDescription(_view.TargetOf(focus, item)!));
        Target(ConnectionsFocus.ImportList, null)!.ShouldStartWith("Import from .mcp.json. " + ConnectionSentences.ImportByAgents);
        Target(ConnectionsFocus.ImportRow, store).ShouldBe("Keep it in the keychain: STORE_KEY of store");
        Target(ConnectionsFocus.ImportRow, search).ShouldBe("Add it as it is: search");
        Target(ConnectionsFocus.ImportRow, tasks).ShouldBe("Name in Saffron: Tasks");
        Target(ConnectionsFocus.ImportButton, null).ShouldBe("Import a config");
    }

    /// <summary>AC-33: what the keyboard goes to when a button that showed more goes, if it was on that.</summary>
    [Fact]
    public async Task After_showing_more_the_keyboard_is_in_the_server_it_was_for()
    {
        ImportForm many = new() { Command = [.. Enumerable.Range(0, ConnectionImportRow.LinesShown + 1).Select(at => new ImportText([new ImportPiece("word" + at)]))] };
        _import.Next = new ConnectionImportRead(Fixtures.ImportList with { Rows = [Fixtures.ImportProgram with { Row = 0 }, new ImportRow(1, "refused", "refused", many with { Refused = "No." }), new ImportRow(2, "long", "long", many), .. Enumerable.Range(3, 60).Select(at => Fixtures.ImportProgram with { Row = at })] });
        await OpenAsync();
        ConnectionImportRow[] rows = _ui.Run(() => _page.Import!.Rows.ToArray());
        await _ui.Until(() => rows[2].Lines.Count == ConnectionImportRow.LinesShown);
        string? After(ConnectionsFocus focus, object? item) => _ui.Run(() => _view.AfterMore(focus, item) is { } to ? SemanticProperties.GetDescription(to) : null);
        void Focus(string name) => _ui.Post(() => ((IView)((IVisualTreeElement)_view).GetVisualTreeDescendants().OfType<Button>().Single(button => SemanticProperties.GetDescription(button) == name)).IsFocused = true);

        After(ConnectionsFocus.ImportRest, rows[1]).ShouldBeNull("the keyboard is elsewhere and stays");
        After(ConnectionsFocus.ImportNew, rows[0]).ShouldBeNull();

        Focus(rows[1].RestName);
        After(ConnectionsFocus.ImportRest, rows[1]).ShouldBe("refused: No.");
        Focus(rows[2].RestName);
        After(ConnectionsFocus.ImportRest, rows[2]).ShouldBe(rows[2].IdFieldName, "it can't be ticked yet");
        Focus(_ui.Run(() => _page.Import!.MoreText));
        After(ConnectionsFocus.ImportNew, rows[0]).ShouldBe(rows[0].ChooseName);
    }

    [Fact]
    public async Task As_it_is_is_offered_only_while_a_key_would_stay_in_the_command()
    {
        await OpenAsync();
        const string AsItIs = "Add it as it is: store";
        Names().ShouldContain(AsItIs);

        _ui.Run(() => { _page.Import!.Rows[1].Marks[0].MoveCommand.Execute(null); return 0; });

        Names().ShouldNotContain(AsItIs);
    }

    [Fact]
    public async Task What_can_not_be_chosen_has_a_dead_tick()
    {
        ImportForm whole = new() { Command = [.. Enumerable.Range(0, ConnectionImportRow.LinesShown + 1).Select(at => new ImportText([new ImportPiece("word" + at)]))] };
        _import.Next = new ConnectionImportRead(Fixtures.ImportList with { Rows = [new ImportRow(0, "long", "long", whole), Fixtures.ImportOlderWay with { Row = 1 }] });
        await OpenAsync();
        await _ui.Until(() => _page.Import!.Rows[0].HasMore);

        ContentButton[] ticks = [.. Shown<ContentButton>().Where(button => _ui.Run(() => SemanticProperties.GetDescription(button)?.EndsWith(", off", StringComparison.Ordinal) == true))];
        _ui.Run(() => ticks.Select(tick => (SemanticProperties.GetDescription(tick), tick.IsEnabled)).ToArray()).ShouldBe([("Add long, off", false), ("Add metrics, off", false)]);
    }

    [Fact]
    public async Task Without_a_file_picker_it_is_not_offered()
    {
        ConnectionsViewModel page = new(new ConnectionsServices(_settings, _settings, _world.Threads, new DialogPresenter(_keyboard), _keyboard, _ui));
        ConnectionsView view = _ui.Run(() => new ConnectionsView { BindingContext = page });
        _ui.Post(page.Show);
        await _ui.Until(() => page.IsRead);

        _ui.Run(() => ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Button>().Single(button => SemanticProperties.GetDescription(button) == "Import a config").IsVisible).ShouldBeFalse();
        _ui.Post(page.Hide);
    }
}
