using CommunityToolkit.Mvvm.Input;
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

/// <summary>Feature 0042, AC-2, AC-16, AC-17 and AC-21: a web server in the Add form.</summary>
public sealed class ConnectionWebFormTests : IDisposable
{
    private const string Key = "made-up-value-42a7";
    private const string Address = "https://docs.example.com/mcp";

    private readonly TestDispatcher _ui = new();
    private readonly TestKeyboard _keyboard = new();
    private readonly ManualTimeProvider _time = new();
    private readonly FakeConnectionSettings _settings = new();
    private readonly FakeWorld _world = new(TimeProvider.System);
    private readonly List<string> _said = [];
    private readonly List<(ConnectionsFocus Focus, object? Item)> _focus = [];
    private readonly ConnectionsViewModel _page;

    public ConnectionWebFormTests()
    {
        _page = new ConnectionsViewModel(new ConnectionsServices(_settings, _settings, _world.Threads, new DialogPresenter(_keyboard), _keyboard, _ui) { Time = _time });
        _page.Announced += _said.Add;
        _page.FocusAsked += (focus, item) => _focus.Add((focus, item));
    }

    public void Dispose()
    {
        _ui.Post(_page.Hide);
        _said.ShouldAllBe(said => !said.Contains(Key, StringComparison.Ordinal));
        _settings.Calls.ShouldAllBe(call => !call.Contains(Key, StringComparison.Ordinal));
        _ui.Run(() => _page.Problem).ShouldNotContain(Key);
    }

    private ConnectionAddViewModel Add => _page.Add;

    private ConnectionWebForm Web => _page.Add.Web;

    private void Press(IRelayCommand command) => _ui.Post(() => command.Execute(null));

    private Task PressAsync(IAsyncRelayCommand command) => _ui.RunAsync(() => command.ExecuteAsync(null));

    private async Task OpenAsync(string name = "docs", string address = Address, string? key = null, bool web = true)
    {
        _ui.Post(_page.Show);
        await _ui.Until(() => _page.IsRead);
        Press(_page.OpenAddCommand);
        if (web)
        {
            Press(Add.ChooseWebCommand);
        }

        _ui.Post(() => (Add.Name, Web.AddressField.Text) = (name, address));
        if (key is not null)
        {
            _ui.Post(() => Web.Keys[0].ValueText = key);
        }

        _said.Clear();
        _focus.Clear();
    }

    [Fact]
    public async Task The_form_begins_with_a_program_and_keeps_what_was_typed_for_each_kind()
    {
        await OpenAsync(web: false, address: string.Empty);
        _ui.Run(() => (Add.IsWeb, Add.IsProgram, Add.SaveText)).ShouldBe((false, true, ConnectionSentences.AddAndStart));
        _ui.Post(() => (Add.Command, Add.Arguments) = ("/usr/bin/notes", "--stdio"));

        Press(Add.ChooseWebCommand);
        _ui.Post(() => (Web.AddressField.Text, Web.Keys[0].Header, Web.Keys[0].ValueText) = (Address, "X-Api-Key", Key));
        Press(Add.ChooseProgramCommand);
        _ui.Run(() => (Add.Name, Add.Command, Add.Arguments)).ShouldBe(("docs", "/usr/bin/notes", "--stdio"));

        Press(Add.ChooseWebCommand);
        _ui.Run(() => (Web.AddressField.Text, Web.Keys[0].Header, Web.Keys[0].ValueText)).ShouldBe((Address, "X-Api-Key", Key));
        _ui.Run(() => (Add.IsWeb, Add.SaveText, Add.Text)).ShouldBe((true, ConnectionSentences.AddAndConnect, ConnectionSentences.AddWebText));
    }

    [Fact]
    public async Task It_is_added_with_its_key_in_Authorization_and_the_page_goes_to_it()
    {
        await OpenAsync(key: Key);
        _ui.Run(() => (Web.Keys.Single().Header, Web.Keys[0].SentAs)).ShouldBe((ConnectionHeaderNames.Authorization, ConnectionSentences.SentAsBearer));

        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBe([$"add web v0 docs {Address} given Authorization"]);
        _settings.Given.Single().Value.Reveal().ShouldBe(Key);
        await _ui.Until(() => _page.Detail is { IsWeb: true });
        _ui.Run(() => (_page.IsAdding, Web.Keys.Single().ValueText, Web.AddressField.Text, Add.IsWeb)).ShouldBe((false, string.Empty, string.Empty, false));
        _ui.Run(() => Web.Keys.Single().FieldName).ShouldBe("Key 1, hidden", "the next form counts its keys from the beginning");
    }

    /// <summary>A key typed for one address isn't added at another, and nothing is added for a user who has gone on (AC-13).</summary>
    [Theory]
    [InlineData("another address is typed")]
    [InlineData("another connection is opened")]
    [InlineData("nothing happens")]
    public async Task What_happens_while_the_address_is_read_counts(string what)
    {
        _settings.Publish(FakeConnectionSettings.State(new ConnectionRow(ConnectionRef.User("wiki"), "/usr/bin/wiki", [], ConnectionRunState.Running)));
        await OpenAsync(key: what == "another connection is opened" ? null : Key);
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.HoldAddress = held.Task;
        Task saving = PressAsync(Add.SaveCommand);

        switch (what)
        {
            case "another address is typed":
                _ui.Post(() => Web.AddressField.Text = "https://other.example.org/mcp");
                _ui.Post(() => Web.AddressField.Text = Address);
                break;
            case "another connection is opened":
                Press(_ui.Run(() => _page.Groups.Single().Rows.Single()).SelectCommand);
                break;
        }

        held.SetResult();
        await saving;

        bool isAdded = what == "nothing happens";
        _settings.Calls.Count(call => call.StartsWith("add", StringComparison.Ordinal)).ShouldBe(isAdded ? 1 : 0);
        _settings.Given.Count.ShouldBe(isAdded ? 1 : 0);
        if (what == "another address is typed")
        {
            _ui.Run(() => Web.Keys[0].ValueText).ShouldBe(Key, "the user goes on with the form");
        }
    }

    /// <summary>The form asked for anew takes a press of its own, and the one before it isn't done as well.</summary>
    [Fact]
    public async Task A_press_from_before_the_form_was_asked_for_again_is_let_go()
    {
        await OpenAsync(key: Key);
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.HoldAddress = held.Task;
        Task before = PressAsync(Add.SaveCommand);
        Press(_page.OpenAddCommand);
        held.SetResult();
        await before;
        _settings.Calls.ShouldBeEmpty();

        await PressAsync(Add.SaveCommand);

        _settings.Calls.Count(call => call.StartsWith("add", StringComparison.Ordinal)).ShouldBe(1);
        _settings.Given.Single().Value.Reveal().ShouldBe(Key);
    }

    [Fact]
    public async Task A_server_without_a_key_is_added_without_one()
    {
        await OpenAsync();

        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBe([$"add web v0 docs {Address}"]);
    }

    [Fact]
    public async Task More_headers_can_be_added_and_taken_out_again()
    {
        await OpenAsync(key: Key);
        Press(Web.AddKeyCommand);
        ConnectionWebKey second = _ui.Run(() => Web.Keys[1]);
        _focus[^1].ShouldBe((ConnectionsFocus.FormKey, second));
        _ui.Post(() => (second.Header, second.ValueText) = ("X-Team", "blue"));
        Press(Web.AddKeyCommand);
        Press(_ui.Run(() => Web.Keys[2]).RemoveCommand);

        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBe([$"add web v0 docs {Address} given Authorization,X-Team"]);
    }

    [Fact]
    public async Task No_more_headers_are_offered_than_a_connection_can_have()
    {
        await OpenAsync();
        for (int added = 1; added < ConnectionHeaderNames.MostOfAConnection; added++)
        {
            _ui.Run(() => Web.CanAddKey).ShouldBeTrue();
            Press(Web.AddKeyCommand);
        }

        _ui.Run(() => (Web.CanAddKey, Web.Keys.Count)).ShouldBe((false, ConnectionHeaderNames.MostOfAConnection));
    }

    [Theory]
    [InlineData("", Key, ConnectionSentences.HeaderMissing)]
    [InlineData("two words", Key, ConnectionSentences.NotAHeader)]
    [InlineData("Host", Key, ConnectionSentences.RefusedHeader)]
    [InlineData("mcp-session-id", Key, ConnectionSentences.RefusedHeader)]
    [InlineData("X-Api-Key", "", ConnectionSentences.KeyMissing)]
    [InlineData("X-Api-Key", "a\u00e9", "The value has a line break, or a character that can't be sent in a header.")]
    [InlineData("Authorization", "Bearer ", "The value is empty.")]
    public async Task A_key_that_cannot_be_sent_is_said_before_anything_is_handed_over(string header, string value, string said)
    {
        await OpenAsync();
        _ui.Post(() => (Web.Keys[0].Header, Web.Keys[0].ValueText) = (header, value));

        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBeEmpty();
        _ui.Run(() => (_page.Problem, Web.Keys[0].ValueText)).ShouldBe((said, value));
        _focus[^1].ShouldBe((ConnectionsFocus.FormKey, _ui.Run(() => Web.Keys[0])));
    }

    [Fact]
    public async Task One_header_twice_is_refused_whatever_its_capitals()
    {
        await OpenAsync(key: Key);
        Press(Web.AddKeyCommand);
        _ui.Post(() => (Web.Keys[1].Header, Web.Keys[1].ValueText) = ("authorization", "other"));

        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBeEmpty();
        _ui.Run(() => _page.Problem).ShouldBe(ConnectionSentences.TwoOfOneHeader);
    }

    [Fact]
    public async Task Over_http_no_key_goes_along_and_the_page_says_why()
    {
        await OpenAsync(address: "http://localhost:3000/mcp", key: Key);
        await _ui.Until(() => Web.AddressField.IsHttp);
        _ui.Run(() => (Web.ShowsKeys, Web.AddressField.IsThisComputer)).ShouldBe((false, true));
        _time.Advance(CardPointerGuard.Length);

        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBe(["add web v0 docs http://localhost:3000/mcp"]);
        _settings.Given.ShouldBeEmpty();
        _ui.Run(() => Web.Keys[0].ValueText).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_pasted_address_with_a_refused_part_says_which_at_once_and_typing_waits_for_the_end()
    {
        _settings.RefusedAddress = "The address has a user name or a password in it.";
        await OpenAsync(address: "h");
        await _ui.RunAsync(() => Web.AddressField.Settled);
        _ui.Run(() => Web.AddressField.IsRefused).ShouldBeFalse();

        _ui.Post(Web.AddressField.Left);
        await _ui.RunAsync(() => Web.AddressField.Settled);
        _ui.Run(() => Web.AddressField.Refused).ShouldBe(_settings.RefusedAddress);

        _ui.Post(() => Web.AddressField.Text = string.Empty);
        _ui.Run(() => Web.AddressField.IsRefused).ShouldBeFalse();
        _ui.Post(() => Web.AddressField.Text = "https://me:pw@docs.example.com");
        await _ui.RunAsync(() => Web.AddressField.Settled);
        _ui.Run(() => Web.AddressField.Refused).ShouldBe(_settings.RefusedAddress);
        _said.ShouldBe([_settings.RefusedAddress, _settings.RefusedAddress]);
    }

    [Fact]
    public async Task An_address_that_is_refused_is_not_handed_over_and_the_key_stays()
    {
        await OpenAsync(address: "docs.example.com", key: Key);

        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBeEmpty();
        _ui.Run(() => (Web.AddressField.IsRefused, Web.Keys[0].ValueText, _page.IsAdding)).ShouldBe((true, Key, true));
        _focus[^1].Focus.ShouldBe(ConnectionsFocus.FormAddress);
    }

    [Theory]
    [InlineData("", Address, ConnectionSentences.NameMissing)]
    [InlineData("docs", "", ConnectionSentences.AddressMissing)]
    public async Task A_name_and_an_address_are_asked_for(string name, string address, string said)
    {
        await OpenAsync(name, address);

        await PressAsync(Add.SaveCommand);

        _settings.Calls.ShouldBeEmpty();
        _ui.Run(() => _page.Problem).ShouldBe(said);
    }

    [Fact]
    public async Task When_it_is_not_added_the_page_says_that_the_key_is_to_be_entered_again()
    {
        await OpenAsync(key: Key);
        _settings.Answer(new ConnectionChange(ConnectionChangeOutcome.NotAccepted, "There is a connection with this name already."));

        await PressAsync(Add.SaveCommand);

        _ui.Run(() => _page.Problem).ShouldBe("There is a connection with this name already. " + ConnectionSentences.KeysNotAdded);
        _ui.Run(() => (_page.IsAdding, Web.AddressField.Text, Web.Keys[0].ValueText)).ShouldBe((true, Address, string.Empty));
        _focus[^1].ShouldBe((ConnectionsFocus.FormKey, _ui.Run(() => Web.Keys[0])));

        // Entered with nothing, it isn't added without its key: that was meant to have one.
        await PressAsync(Add.SaveCommand);
        _settings.Calls.Count.ShouldBe(1);
        _ui.Run(() => _page.Problem).ShouldBe(ConnectionSentences.KeyMissing);
    }

    /// <summary>Infosec M-1 (review 0003, answer 2): what warns of the address is to have been there before the press that adds it.</summary>
    [Theory]
    [InlineData("http://localhost:3000/mcp", false)]
    [InlineData("http://localhost:3000/mcp", true)]
    [InlineData("https://xn--orchrd-3ve.example.com/mcp", false)]
    [InlineData("https://xn--orchrd-3ve.example.com/mcp", true)]
    public async Task An_address_that_warns_is_not_added_by_a_press_from_before_the_warning(string address, bool byEnter)
    {
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.HoldAddress = held.Task;
        await OpenAsync(address: address);
        IAsyncRelayCommand press = byEnter ? (IAsyncRelayCommand)Web.AddressField.SubmitCommand : Add.SaveCommand;

        Task saving = PressAsync(press);
        held.SetResult();
        await saving;

        string warning = address.Contains("xn--", StringComparison.Ordinal) ? _ui.Run(() => Web.AddressField.ReadsAs) : ConnectionSentences.OnThisComputer;
        _settings.Calls.ShouldBeEmpty();
        _ui.Run(() => (Web.AddressField.Warns, _page.IsAdding)).ShouldBe((true, true));
        _said.ShouldBe([warning]);
        _focus[^1].Focus.ShouldBe(ConnectionsFocus.FormAddress);

        // The second half of a double click, and a key that is held.
        await PressAsync(press);
        _time.Advance(CardPointerGuard.Length);
        _keyboard.IsRepeat = true;
        await PressAsync(press);
        _settings.Calls.ShouldBeEmpty();
        _said.ShouldBe([warning]);

        _keyboard.IsRepeat = false;
        await PressAsync(press);
        _settings.Calls.ShouldBe([$"add web v0 docs {address}"]);
    }

    /// <summary>While a new text is read, what is known is still of the last one: its warning isn't the new one's.</summary>
    [Fact]
    public async Task A_warning_of_the_last_address_is_not_one_of_the_next()
    {
        await OpenAsync(address: "http://localhost:3000/mcp");
        await _ui.Until(() => Web.AddressField.Warns);
        _time.Advance(CardPointerGuard.Length);
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.HoldAddress = held.Task;
        _ui.Post(() => Web.AddressField.Text = "https://xn--orchrd-3ve.example.com/mcp");

        Task saving = PressAsync(Add.SaveCommand);
        held.SetResult();
        await saving;

        _settings.Calls.ShouldBeEmpty();
        _said.ShouldBe([_ui.Run(() => Web.AddressField.ReadsAs)]);
    }

    [Fact]
    public async Task An_address_that_warns_of_nothing_takes_one_press_however_early()
    {
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.HoldAddress = held.Task;
        await OpenAsync();

        Task saving = PressAsync(Add.SaveCommand);
        held.SetResult();
        await saving;

        _settings.Calls.ShouldBe([$"add web v0 docs {Address}"]);
    }

    [Fact]
    public async Task Pressing_twice_adds_it_once()
    {
        await OpenAsync();
        TaskCompletionSource<ConnectionChange> held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.Answer(() => held.Task);

        Task first = PressAsync(Add.SaveCommand);
        Task second = PressAsync(Add.SaveCommand);
        held.SetResult(ConnectionChange.Done);
        await Task.WhenAll(first, second);

        _settings.Calls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Looking_at_another_connection_empties_the_keys_and_keeps_the_rest()
    {
        _settings.Publish(FakeConnectionSettings.State(new ConnectionRow(ConnectionRef.User("notes"), "/usr/bin/notes", [], ConnectionRunState.Running)));
        await OpenAsync(key: Key);

        Press(_ui.Run(() => _page.Groups[0].Rows[0]).SelectCommand);
        Press(_page.OpenAddCommand);

        _ui.Run(() => (Add.IsWeb, Web.AddressField.Text, Web.Keys[0].Header, Web.Keys[0].ValueText, Web.WasEmptied)).ShouldBe((true, Address, "Authorization", string.Empty, true));
    }

    [Fact]
    public async Task Cancel_and_leaving_the_page_keep_nothing()
    {
        await OpenAsync(key: Key);
        ConnectionWebKey key = _ui.Run(() => Web.Keys[0]);

        Press(Add.CancelCommand);

        _ui.Run(() => (key.ValueText, Web.AddressField.Text, Web.Keys.Count, Web.WasEmptied)).ShouldBe((string.Empty, string.Empty, 1, false));
    }

    [Fact]
    public async Task What_the_key_can_reach_names_the_site()
    {
        await OpenAsync();
        await _ui.Until(() => Web.AddressField.Web is not null);
        _ui.Run(() => Web.Reach).ShouldBe(ConnectionWords.KeyReach("docs.example.com"));

        _ui.Post(() => Web.AddressField.Text = string.Empty);
        _ui.Run(() => Web.Reach).ShouldBe(ConnectionWords.KeyReach("this server"));
    }
}
