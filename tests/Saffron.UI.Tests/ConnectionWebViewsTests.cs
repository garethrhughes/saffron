using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Fakes;
using Saffron.UI.Controls;
using Saffron.UI.Settings;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0042, AC-17, AC-21, AC-22 and AC-33: what the Connections page draws of a web server, from its XAML.</summary>
public sealed class ConnectionWebViewsTests : IDisposable
{
    private static readonly ConnectionRow Docs = new(ConnectionRef.User("docs"), string.Empty, [], ConnectionRunState.NeedsValue)
    {
        Web = FakeConnectionSettings.WebOf("https://docs.example.com/mcp"),
        Values = [new ConnectionValueRow("authorization", ConnectionValueState.Missing) { WrittenAs = "Authorization" }],
    };

    private readonly TestDispatcher _ui = new();
    private readonly TestKeyboard _keyboard = new();
    private readonly ManualTimeProvider _time = new();
    private readonly FakeConnectionSettings _settings = new();
    private readonly FakeWorld _world = new(TimeProvider.System);
    private readonly List<string> _said = [];
    private readonly ConnectionsViewModel _page;
    private readonly ConnectionsView _view;

    static ConnectionWebViewsTests() => PopoverHeightTests.Prepare();

    public ConnectionWebViewsTests()
    {
        _page = new ConnectionsViewModel(new ConnectionsServices(_settings, _settings, _world.Threads, new DialogPresenter(_keyboard), _keyboard, _ui) { Time = _time });
        _page.Announced += _said.Add;
        _view = _ui.Run(() => new ConnectionsView { BindingContext = _page });
    }

    public void Dispose() => _ui.Post(_page.Hide);

    private async Task ShowAsync(params ConnectionRow[] rows)
    {
        _settings.Publish(FakeConnectionSettings.State(rows));
        _ui.Post(_page.Show);
        await _ui.Until(() => _page.IsRead);
    }

    private async Task OpenWebFormAsync()
    {
        await ShowAsync();
        _ui.Post(() => _page.OpenAddCommand.Execute(null));
        _ui.Post(() => _page.Add.ChooseWebCommand.Execute(null));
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

    private string[] Names() => _ui.Run(() => Shown<View>().Where(part => part is Button or ContentButton or Entry or Editor).Select(part => SemanticProperties.GetDescription(part) ?? "(none)").ToArray());

    private bool Says(string text) => _ui.Run(() => Shown<Label>().Any(label => label.Text == text));

    [Fact]
    public async Task The_form_has_the_fields_of_the_kind_that_is_chosen_and_no_others()
    {
        await ShowAsync();
        _ui.Post(() => _page.OpenAddCommand.Execute(null));
        Names().ShouldContain("stdio, a program on this computer, selected");
        Names().ShouldContain(ConnectionSentences.CommandField);
        Names().ShouldNotContain(ConnectionSentences.AddressFieldName);

        _ui.Post(() => _page.Add.ChooseWebCommand.Execute(null));

        string[] names = Names();
        names.ShouldContain("http, a server on the web, selected");
        names.ShouldContain(ConnectionSentences.AddressFieldName);
        names.ShouldContain("Header, key 1");
        names.ShouldContain("Key 1, hidden");
        names.ShouldContain(ConnectionSentences.AddAndConnect);
        names.ShouldNotContain(ConnectionSentences.CommandField);
        names.ShouldNotContain(ConnectionSentences.ArgumentsField);
        names.ShouldNotContain("(none)");
        names.ShouldBeUnique();
    }

    [Fact]
    public async Task A_key_is_masked_and_what_can_read_it_is_said_with_its_field()
    {
        await OpenWebFormAsync();

        Entry key = Shown<Entry>().Single(entry => SemanticProperties.GetDescription(entry) == "Key 1, hidden");
        _ui.Run(() => (key.IsPassword, SemanticProperties.GetHint(key))).ShouldBe((true, ConnectionWords.KeyReach("this server")));
        string[] read = _ui.Run(() => Shown<Label>().Select(label => label.Text ?? string.Empty).ToArray());
        foreach (string point in ConnectionSentences.Points(ConnectionWords.KeyReach("this server")))
        {
            read.ShouldContain(point);
        }

        Shown<Entry>().Count(entry => entry.IsPassword).ShouldBe(1);
    }

    /// <summary>DQ-296 and review 0003, answer 2: known in the same step as the line it is about, before either is drawn.</summary>
    [Theory]
    [InlineData("https://docs.example.com/mcp", true)]
    [InlineData("https://xn--orchrd-3ve.example.com/mcp", false)]
    [InlineData("http://localhost:3000/mcp", false)]
    public async Task Add_and_connect_is_filled_only_where_the_address_warns_of_nothing(string address, bool filled)
    {
        await OpenWebFormAsync();
        Button add = Shown<Button>().Single(button => SemanticProperties.GetDescription(button) == "Add and connect");

        _ui.Post(() => _page.Add.Web.AddressField.Text = address);
        await _ui.RunAsync(() => _page.Add.Web.AddressField.Settled);

        _ui.Run(() => ControlClasses.GetClass(add)).ShouldBe(filled ? ControlClasses.TextFilled : ControlClasses.TextRaised);
        Shown<MarkedLine>().Count(line => line.IsWarning).ShouldBe(filled ? 0 : 1);
        _ui.Post(() => _page.Add.ChooseProgramCommand.Execute(null));
        _ui.Run(() => ControlClasses.GetClass(add)).ShouldBe(ControlClasses.TextFilled, "the address isn't what is added then");
    }

    /// <summary>Infosec M-1: a press that began before the warning was there isn't the next one, however long it is held; a new one is, by the pointer or a key.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task A_press_begun_before_the_warning_uses_no_address(bool adds, bool isPointer)
    {
        const string address = "http://localhost:3000/mcp";
        if (adds)
        {
            await OpenWebFormAsync();
            _ui.Post(() => _page.Add.Name = "docs");
        }
        else
        {
            await ShowAsync(Docs);
        }

        ConnectionAddressField field = adds ? _page.Add.Web.AddressField : _page.Detail!.AddressField;
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.HoldAddress = held.Task;
        _ui.Post(() => field.Text = address);
        Button button = Shown<Button>().Single(each => SemanticProperties.GetDescription(each) == (adds ? "Add and connect" : "Save the address of docs"));
        Action<bool> began = PressStart.GetBegan(button).ShouldNotBeNull();

        _ui.Post(() => began(isPointer));
        held.SetResult();
        await _ui.Until(() => field.Warns);
        _time.Advance(CardPointerGuard.Length * 2);
        _ui.Post(((IButtonController)button).SendClicked);
        await _ui.Until(() => _said.Count > 0);

        // It says so before it is done, and until then another press is the same one.
        await ((IAsyncRelayCommand)button.Command).ExecutionTask.ShouldNotBeNull().WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _ui.RunAsync(() => _page.ChangeAsync(_page.See(), (_, _) => Task.FromResult(ConnectionChange.Done), quiet: true));
        _settings.Calls.ShouldBeEmpty();

        _ui.Post(() => began(isPointer));
        _keyboard.IsRepeat = !isPointer;
        _ui.Post(((IButtonController)button).SendClicked);
        await _ui.Until(() => _settings.Calls.Count > 0);
        _settings.Calls.ShouldBe([adds ? $"add web v0 docs {address}" : $"address v0 docs {address}"]);
    }

    [Fact]
    public async Task Over_http_the_keys_are_not_there()
    {
        await OpenWebFormAsync();
        _ui.Post(() => _page.Add.Web.AddressField.Text = "http://localhost:3000/mcp");
        await _ui.Until(() => _page.Add.Web.AddressField.IsHttp);

        Shown<Entry>().ShouldAllBe(entry => !entry.IsPassword);
        Says(ConnectionSentences.OnThisComputer).ShouldBeTrue();
        Says(ConnectionSentences.NoKeyOverHttp).ShouldBeTrue();
    }

    [Fact]
    public async Task The_keyboard_goes_to_what_is_asked_for()
    {
        await OpenWebFormAsync();
        ConnectionWebKey key = _ui.Run(() => _page.Add.Web.Keys[0]);

        string? Target(ConnectionsFocus focus, object? item) => _ui.Run(() => _view.TargetOf(focus, item) is { } target ? SemanticProperties.GetDescription(target) : null);
        Target(ConnectionsFocus.FormAddress, null).ShouldBe(ConnectionSentences.AddressFieldName);
        Target(ConnectionsFocus.FormKey, key).ShouldBe("Key 1, hidden");
        _ui.Post(() => key.Header = string.Empty);
        Target(ConnectionsFocus.FormKey, key).ShouldBe("Header, key 1");
        Target(ConnectionsFocus.FormKey, null).ShouldBe(ConnectionSentences.AddFormKeyName);
    }

    [Fact]
    public async Task A_web_servers_page_has_its_address_and_nothing_of_a_program()
    {
        await ShowAsync(Docs);

        string[] names = Names();
        names.ShouldContain("Address of docs");
        names.ShouldContain("Connect docs");
        names.ShouldContain("Enter the key in Authorization for docs");
        names.ShouldNotContain("Command of docs");
        names.ShouldNotContain("(none)");
        names.ShouldBeUnique();
        Says("KEYS").ShouldBeTrue();
        Says("Authorization").ShouldBeTrue();
        Says("authorization").ShouldBeFalse();
        foreach (string programs in (string[])[ConnectionSentences.Environment, ConnectionSentences.CommandLabel, ConnectionSentences.ArgumentsLabel, ConnectionSentences.NeedsValueReason, ConnectionSentences.ToolsNotListed])
        {
            Says(programs).ShouldBeFalse(programs);
        }

        _ui.Run(() => SemanticProperties.GetDescription(_view.TargetOf(ConnectionsFocus.FormAddress, null)!)).ShouldBe("Address of docs");
    }

    [Fact]
    public async Task Another_address_can_be_saved_or_let_go()
    {
        await ShowAsync(Docs);
        _ui.Post(() => _page.Detail!.AddressField.Text = "https://docs.example.com/v2");

        Names().ShouldContain("Save the address of docs");
        Names().ShouldContain("Cancel changing the address of docs");
        Says(ConnectionSentences.AddressChangeText).ShouldBeTrue();
        ConnectionSentences.AddressChangePoints.ShouldAllBe(point => Says(point));

        _ui.Post(() => _page.Detail!.CancelAddressCommand.Execute(null));
        Names().ShouldNotContain("Save the address of docs");
    }

    /// <summary>The same rule as the form's: nothing that warns has a button beside it that looks like the way on (review 0003, answer 2).</summary>
    [Fact]
    public async Task Save_of_another_address_is_filled_only_while_nothing_beside_it_warns()
    {
        await ShowAsync(Docs);
        async Task<string?> TypeAsync(string address)
        {
            _ui.Post(() => _page.Detail!.AddressField.Text = address);
            await _ui.RunAsync(() => _page.Detail!.AddressField.TellAsync());
            return _ui.Run(() => ControlClasses.GetClass(Shown<Button>().Single(button => SemanticProperties.GetDescription(button) == "Save the address of docs")));
        }

        (await TypeAsync("https://docs.example.com/v2")).ShouldBe(ControlClasses.TextSmallFilled);
        (await TypeAsync("http://localhost:3000/mcp")).ShouldBe(ControlClasses.TextSmallRaised);
        Says(ConnectionSentences.OnThisComputer).ShouldBeTrue();
        (await TypeAsync("https://docs.example.com/v3")).ShouldBe(ControlClasses.TextSmallFilled);
    }

    [Fact]
    public async Task A_key_being_entered_on_its_page_says_where_it_goes_and_how_it_is_sent()
    {
        await ShowAsync(Docs);
        _ui.Post(() => _page.Detail!.Values[0].EnterCommand.Execute(null));
        _ui.Post(() => _page.Detail!.ValueEntry!.ValueText = "made-up");

        ConnectionSentences.Points(ConnectionWords.KeyReach("docs.example.com")).ShouldAllBe(point => Says(point));
        Says(ConnectionSentences.SentAsBearer).ShouldBeTrue();
        Shown<Entry>().Single(entry => entry.IsPassword).IsVisible.ShouldBeTrue();
    }

    [Fact]
    public async Task A_projects_question_has_a_text_of_what_a_site_gets_only_for_a_web_server()
    {
        ProjectConnectionsFile File(params ProposedConnection[] proposed) => new(ProjectFileState.Waiting) { Question = new ConnectionQuestion("d" + proposed.Length, proposed) };
        ProposedConnection web = new("docs", string.Empty, []) { Web = FakeConnectionSettings.WebOf("https://docs.example.com/mcp") };
        _settings.Publish(FakeConnectionSettings.WithProject(FakeConnectionSettings.State(), FakeConnectionSettings.ProjectGroup(File(web))));
        _ui.Post(_page.Show);
        await _ui.Until(() => _page.File is { CanAccept: true });

        (Says(ConnectionWords.SiteReachTitle) && ConnectionWords.SiteReachPoints.All(Says) && Says(ConnectionWords.SiteReachEnd), Says(ConnectionWords.ProgramReachTitle), Says(ConnectionSentences.AcceptContactsNothing)).ShouldBe((true, false, true));
    }
}
