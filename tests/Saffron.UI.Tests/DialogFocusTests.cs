using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Where the keyboard is once a dialog has closed (feature 0041, AC-14). While one is open, a list can use the view that had the focus for another row: the
/// focus goes back only to what still shows what it did, and to the message box otherwise.
/// </summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class DialogFocusTests : IDisposable
{
    private static readonly TextLink One = new("https://one.example/a", "one.example") { IsEncrypted = true };
    private static readonly TextLink Two = new("https://two.example/b", "two.example") { IsEncrypted = true };

    private readonly Harness _harness = new();
    private readonly List<string> _went = [];
    private readonly Grid _list = new() { BindingContext = "the page" };

    // Held: a view knows its parent only as long as something else keeps it.
    private readonly ContentPage _page;
    private bool _takes = true;
    private bool _hasMessageBox = true;

    public DialogFocusTests()
    {
        ManualDispatch.Begin();
        DialogHost.CaptureFocus = () => () =>
        {
            _went.Add("back");
            return _takes;
        };
        DialogHost host = new() { Presenter = _harness.Dialogs, FocusElsewhere = Elsewhere };
        _page = new ContentPage { Content = new Grid { Children = { _list, host } } };
    }

    private bool Elsewhere()
    {
        _went.Add("elsewhere");
        return _hasMessageBox;
    }

    public void Dispose()
    {
        DialogHost.CaptureFocus = null;
        _harness.Dispose();
    }

    private static T Focused<T>(T view)
        where T : View
    {
        ((IView)view).IsFocused = true;
        return view;
    }

    private void WhileADialogIsOpen(Action happens)
    {
        _ = _harness.Dialogs.AskAsync(new DialogRequest("Delete it?", [], [], [new DialogButton("Cancel", DialogButtonKind.Ghost)], FocusedButton: 0, CancelButton: 0));
        ManualDispatch.Pump();
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        happens();
        _went.ShouldBeEmpty();
        _harness.Keyboard.Press(new KeyChord(KeyModifiers.None, KeyNames.Escape));
        ManualDispatch.Pump();
    }

    [Fact]
    public void It_goes_back_to_what_had_it()
    {
        _list.Add(Focused(new ContentButton { BindingContext = "row 1" }));

        WhileADialogIsOpen(() => { });

        _went.ShouldBe(["back"]);
    }

    /// <summary>What every list does: a row that is far from the view gives its view to another row, or hides it.</summary>
    [Theory]
    [InlineData("used for another row")]
    [InlineData("hidden")]
    [InlineData("in a row that is hidden")]
    [InlineData("taken away")]
    public void A_view_that_is_something_else_by_then_does_not_get_it(string what)
    {
        ContentButton button = Focused(new ContentButton());
        ContentView row = new() { Content = button, BindingContext = "row 1" };
        _list.Add(row);

        WhileADialogIsOpen(() =>
        {
            switch (what)
            {
                case "used for another row":
                    row.BindingContext = "row 2";
                    break;
                case "hidden":
                    button.IsVisible = false;
                    break;
                case "in a row that is hidden":
                    row.IsVisible = false;
                    break;
                default:
                    _list.Remove(row);
                    break;
            }
        });

        _went.ShouldBe(["elsewhere"]);
    }

    /// <summary>The side panel makes all its rows anew when a thread changes: the keyboard goes to the row of the thread or project it was on, wherever that is now.</summary>
    [Theory]
    [InlineData("the row's thread changes", true)]
    [InlineData("another thread changes", true)]
    [InlineData("another thread comes before it", true)]
    [InlineData("its thread is deleted", false)]
    public void A_row_of_the_side_panel_that_was_made_anew_gets_it(string what, bool isThere)
    {
        PopoverHeightTests.Prepare();
        using Harness harness = new(Fixtures.Create(Fixtures.WsNew)!);
        using WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        List<VisualElement> focused = [];
        void Apply(params WorkspaceDelta[] deltas) => harness.Ui.Post(() => workspace.Apply(new WorkspaceDeltaBatch(deltas)));
        Apply(new WorkspaceReset(harness.World.Workspace.Snapshot));
        SidePanelView panel = new() { BindingContext = workspace };
        _list.Add(panel);
        LaidOut.Attach(panel, focused.Add);
        ThreadRow thread = harness.World.Workspace.Snapshot.Projects[0].Threads[1];
        Focused(RowOf(thread.Id)!);
        ThreadRow first = new(new ThreadId("first"), "First", ThreadState.Working, ThreadStateReason.None);
        string project = harness.World.Workspace.Snapshot.Projects[0].Id;

        WhileADialogIsOpen(() =>
        {
            Apply(what switch
            {
                "the row's thread changes" => new ThreadRowChanged(thread with { State = ThreadState.NeedsYou }, project, 0),
                "another thread changes" => new ThreadRowChanged(harness.World.Workspace.Snapshot.Projects[0].Threads[0] with { State = ThreadState.Done }, project, 0),
                "another thread comes before it" => new ThreadRowChanged(first, project, 0),
                _ => new ThreadRowRemoved(thread.Id),
            });
            LaidOut.Attach(panel, focused.Add);
        });

        // The platform gives it back itself where the row has the same view.
        VisualElement? now = _went.SequenceEqual(["back"]) ? RowOf(thread.Id) : focused.SingleOrDefault();
        now.ShouldBe(RowOf(thread.Id));
        (now is not null).ShouldBe(isThere);
        _went.Contains("elsewhere").ShouldBe(!isThere);

        ContentButton? RowOf(ThreadId id) => harness.Ui.Run(() =>
            ((IVisualTreeElement)panel).GetVisualTreeDescendants().OfType<ContentButton>().SingleOrDefault(row => row.BindingContext is SidePanelEntry { Thread: { } its } && its == id));
    }

    /// <summary>"New thread" stands for no thread or project, and while its list was left alone it is the row it was (code review of the links, F5).</summary>
    [Fact]
    public void A_row_of_the_side_panel_that_stands_for_nothing_is_still_itself()
    {
        _list.Add(Focused(new ContentButton { BindingContext = new SidePanelEntry(SidePanelEntryKind.ScratchpadThread, "New thread") }));

        WhileADialogIsOpen(() => { });

        _went.ShouldBe(["back"]);
    }

    [Fact]
    public void A_row_that_was_made_anew_but_is_hidden_does_not_get_it()
    {
        SidePanelEntry Row() => new(SidePanelEntryKind.ScratchpadThread, "First") { Thread = new ThreadId("first") };
        ContentButton button = Focused(new ContentButton { BindingContext = Row() });
        ContentButton anew = new() { BindingContext = Row() };
        _list.Add(button);
        _list.Add(new ContentView { Content = anew, IsVisible = false });
        List<VisualElement> focused = [];
        LaidOut.Attach(anew, focused.Add);

        WhileADialogIsOpen(() => button.BindingContext = "another");

        focused.ShouldBeEmpty();
        _went.ShouldBe(["elsewhere"]);
    }

    /// <summary>A page of Settings has none: a button whose row was read again meanwhile is still the nearest there is, and the keyboard isn't lost.</summary>
    [Fact]
    public void Where_there_is_no_message_box_it_goes_back_all_the_same()
    {
        _hasMessageBox = false;
        ContentButton button = Focused(new ContentButton { BindingContext = "row 1" });
        _list.Add(button);

        WhileADialogIsOpen(() => button.BindingContext = "row 1, read again");

        _went.ShouldBe(["elsewhere", "back"]);
    }

    [Fact]
    public void A_view_that_does_not_take_it_leaves_it_to_the_message_box()
    {
        _takes = false;
        _list.Add(Focused(new ContentButton { BindingContext = "row 1" }));

        WhileADialogIsOpen(() => { });

        _went.ShouldBe(["back", "elsewhere"]);
    }

    /// <summary>A link reached by the keyboard, or its text or its cell by a press: the same row, or its view, with another link there.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void A_links_place_is_its_own_only_while_it_shows_that_link(bool byKeyboard, bool inTable)
    {
        ReplyBlockView view = new(inTable ? TextBlockKind.Table : TextBlockKind.Paragraph);
        _list.Add(view);
        AgentBlockRow row = Row(One, inTable);
        Show(view, row);
        SelectableLabel label = inTable ? view.Table!.CellsOf(1)[0] : view.OfType<SelectableLabel>().Last();
        View had = byKeyboard ? ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<ContentButton>().Single(stop => stop.IsVisible) : label;
        Focused(had);

        WhileADialogIsOpen(() =>
        {
            Show(view, Row(Two, inTable));
            Show(view, row);
        });
        _went.ShouldBe(["back"]);
        _went.Clear();

        WhileADialogIsOpen(() => Show(view, Row(Two, inTable)));
        _went.ShouldBe(["elsewhere"]);
        KeyboardFocus.GetShows(had).ShouldBeSameAs(Two);

        view.BindingContext = null;
        KeyboardFocus.GetShows(had).ShouldBeNull("nothing keeps a link that isn't shown");
    }

    private static AgentBlockRow Row(TextLink link, bool inTable)
    {
        TextSpan[] words = [new TextSpan("the plan", Link: link)];
        TextBlock block = !inTable
            ? new TextBlock(TextBlockKind.Paragraph, words)
            : new TextBlock(TextBlockKind.Table, [new TextSpan("source")]) { Table = new TextTable([ColumnAlignment.None], [new TableCell([new TextSpan("A")])], [[new TableCell(words)]]) };
        return new AgentBlockRow(2, 0, block) { OpenLink = (_, _) => { } };
    }

    private static void Show(ReplyBlockView view, AgentBlockRow row)
    {
        view.BindingContext = row;
        LaidOut.Attach(view);
        double height = ((IView)view).Measure(800, double.PositiveInfinity).Height;
        ((IView)view).Arrange(new Microsoft.Maui.Graphics.Rect(0, 0, 800, height));
        view.ShowPart(0, height);
        LaidOut.Attach(view);
    }
}
