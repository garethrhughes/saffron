using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Fakes;
using Saffron.UI.Controls;
using Saffron.UI.Settings;
using Saffron.UI.Tests.Support;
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
    private readonly FakeConnectionSettings _settings = new();
    private readonly FakeWorld _world = new(TimeProvider.System);
    private readonly ConnectionsViewModel _page;
    private readonly ConnectionsView _view;

    static ConnectionWebViewsTests() => PopoverHeightTests.Prepare();

    public ConnectionWebViewsTests()
    {
        _page = new ConnectionsViewModel(new ConnectionsServices(_settings, _settings, _world.Threads, new DialogPresenter(_keyboard), _keyboard, _ui));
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
    public async Task A_key_is_masked_and_what_can_read_it_stands_over_its_field()
    {
        await OpenWebFormAsync();

        Entry key = Shown<Entry>().Single(entry => SemanticProperties.GetDescription(entry) == "Key 1, hidden");
        _ui.Run(() => (key.IsPassword, SemanticProperties.GetHint(key))).ShouldBe((true, ConnectionWords.KeyReach("this server")));
        Element[] read = Shown<Element>();
        int reach = Array.FindIndex(read, part => part is Label label && label.Text == ConnectionWords.KeyReach("this server"));
        reach.ShouldBeInRange(0, Array.IndexOf(read, key));
        Shown<Entry>().Count(entry => entry.IsPassword).ShouldBe(1);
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
        Says(ConnectionSentences.KeysTitle).ShouldBeTrue();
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

        _ui.Post(() => _page.Detail!.CancelAddressCommand.Execute(null));
        Names().ShouldNotContain("Save the address of docs");
    }

    [Fact]
    public async Task A_key_being_entered_on_its_page_says_where_it_goes_and_how_it_is_sent()
    {
        await ShowAsync(Docs);
        _ui.Post(() => _page.Detail!.Values[0].EnterCommand.Execute(null));
        _ui.Post(() => _page.Detail!.ValueEntry!.ValueText = "made-up");

        Says(ConnectionWords.KeyReach("docs.example.com")).ShouldBeTrue();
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

        (Says(ConnectionWords.SiteReach), Says(ConnectionWords.ProgramReach), Says(ConnectionSentences.AcceptContactsNothing)).ShouldBe((true, false, true));
    }
}
