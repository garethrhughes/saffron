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

/// <summary>Feature 0042, AC-15, AC-16, AC-22 and AC-23: a web server that is there, on the Connections page.</summary>
public sealed class ConnectionWebServerTests : IDisposable
{
    private const string Key = "made-up-value-42b1";
    private const string Address = "https://docs.example.com/mcp";
    private const string Elsewhere = "https://docs.example.com/v2/mcp";

    private const string Another = "https://elsewhere.example.org/mcp";

    private static readonly ConnectionRef Docs = ConnectionRef.User("docs");

    private readonly TestDispatcher _ui = new();
    private readonly TestKeyboard _keyboard = new();
    private readonly ManualTimeProvider _time = new();
    private readonly FakeConnectionSettings _settings = new(FakeConnectionSettings.State(Row()));
    private readonly FakeWorld _world = new(TimeProvider.System);
    private readonly DialogPresenter _dialogs;
    private readonly List<string> _said = [];
    private readonly List<(ConnectionsFocus Focus, object? Item)> _focus = [];
    private readonly ConnectionsViewModel _page;

    public ConnectionWebServerTests()
    {
        _dialogs = new DialogPresenter(_keyboard);
        _page = new ConnectionsViewModel(new ConnectionsServices(_settings, _settings, _world.Threads, _dialogs, _keyboard, _ui) { Time = _time });
        _page.Announced += _said.Add;
        _page.FocusAsked += (focus, item) => _focus.Add((focus, item));
    }

    public void Dispose()
    {
        _ui.Post(_page.Hide);
        _said.ShouldAllBe(said => !said.Contains(Key, StringComparison.Ordinal));
        _settings.Calls.ShouldAllBe(call => !call.Contains(Key, StringComparison.Ordinal));
    }

    private static ConnectionRow Row(string address = Address, ConnectionRunState state = ConnectionRunState.NotRunning, params ConnectionValueRow[] values) =>
        new(Docs, string.Empty, [], state) { Web = FakeConnectionSettings.WebOf(address), Values = values };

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

    private void Press(IRelayCommand command) => _ui.Post(() => command.Execute(null));

    private Task PressAsync(IAsyncRelayCommand command) => _ui.RunAsync(() => command.ExecuteAsync(null));

    [Theory]
    [InlineData(ConnectionRunState.Running, "Connected", "Reconnect")]
    [InlineData(ConnectionRunState.Starting, "Connecting", "Reconnect")]
    [InlineData(ConnectionRunState.NotRunning, "Not connected", "Connect")]
    [InlineData(ConnectionRunState.NeedsValue, "Needs a key", "Connect")]
    [InlineData(ConnectionRunState.Failed, "Can't be used", "Connect")]
    public async Task Its_words_are_those_of_a_server_that_is_contacted(ConnectionRunState state, string words, string button)
    {
        await ShowAsync(Row(state: state));

        _ui.Run(() => (_page.Groups.Single().Rows.Single().State, Detail.State, Detail.StartText, Detail.StartName)).ShouldBe((words, words, button, $"{button} docs"));
        _ui.Run(() => (Detail.IsWeb, Detail.IsProgram, Detail.HoldsCommand, Detail.CanEditCommand, Detail.CanEditAddress)).ShouldBe((true, false, false, false, true));
    }

    [Fact]
    public async Task A_program_has_none_of_it()
    {
        await ShowAsync(new ConnectionRow(ConnectionRef.User("notes"), "/usr/bin/notes", [], ConnectionRunState.Running) { CanEditCommand = true });

        _ui.Run(() => (Detail.IsWeb, Detail.IsProgram, Detail.State, Detail.StartText, Detail.CanEditAddress, Detail.IsAddressChanged)).ShouldBe((false, true, "Running", "Restart", false, false));
    }

    [Fact]
    public async Task Reconnecting_with_a_call_running_asks_in_its_own_words()
    {
        await ShowAsync(Row(state: ConnectionRunState.Running));
        _settings.Answer(new ConnectionChange(ConnectionChangeOutcome.CallsRunning));

        await PressAsync(Detail.StartCommand);
        await _ui.Until(() => _dialogs.Current is not null);

        DialogRequest asked = _ui.Run(() => _dialogs.Current!);
        (asked.Title, asked.Buttons[1].Text).ShouldBe(("Reconnect docs?", "Cut off and reconnect"));
        _ui.Post(() => _dialogs.Choose(0));
    }

    [Fact]
    public async Task Another_address_is_saved_as_the_engine_reads_it_and_then_connecting_is_offered()
    {
        await ShowAsync();
        _ui.Run(() => (Detail.AddressField.Text, Detail.IsAddressChanged, Detail.SaveAddressCommand.CanExecute(null))).ShouldBe((Address, false, false));

        _ui.Post(() => Detail.AddressField.Text = Elsewhere);
        _ui.Run(() => (Detail.IsAddressChanged, Detail.SaveAddressCommand.CanExecute(null))).ShouldBe((true, true));
        await PressAsync(Detail.SaveAddressCommand);

        _settings.Calls.ShouldBe([$"address v0 docs {Elsewhere}"]);
        await _ui.Until(() => _page.Detail!.Row.Web!.Address == Elsewhere && !_page.Detail!.IsAddressChanged);
        _focus[^1].Focus.ShouldBe(ConnectionsFocus.StartButton);
    }

    /// <summary>Infosec M-1: as in the Add form.</summary>
    [Fact]
    public async Task An_address_that_warns_is_not_saved_by_a_press_from_before_the_warning()
    {
        await ShowAsync();
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.HoldAddress = held.Task;
        _ui.Post(() => Detail.AddressField.Text = "http://localhost:3000/mcp");

        Task saving = PressAsync(Detail.SaveAddressCommand);
        held.SetResult();
        await saving;

        _settings.Calls.ShouldBeEmpty();
        _said.ShouldBe([ConnectionSentences.OnThisComputer]);
        _focus[^1].Focus.ShouldBe(ConnectionsFocus.FormAddress);
        await PressAsync(Detail.SaveAddressCommand);
        _settings.Calls.ShouldBeEmpty();

        _time.Advance(CardPointerGuard.Length);
        await PressAsync(Detail.SaveAddressCommand);
        _settings.Calls.ShouldBe(["address v0 docs http://localhost:3000/mcp"]);
    }

    [Theory]
    [InlineData("another address is typed")]
    [InlineData("another connection is opened")]
    public async Task An_address_is_not_saved_once_the_user_has_gone_on(string what)
    {
        await ShowAsync(Row(), Row() with { Ref = ConnectionRef.User("wiki") });
        _ui.Post(() => Detail.AddressField.Text = Elsewhere);
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.HoldAddress = held.Task;
        ConnectionDetailViewModel detail = Detail;
        Task saving = PressAsync(detail.SaveAddressCommand);

        if (what == "another connection is opened")
        {
            Press(_ui.Run(() => _page.Groups.Single().Rows.Single(row => row.Name == "wiki")).SelectCommand);
        }
        else
        {
            _ui.Post(() => detail.AddressField.Text = Another);
        }

        _focus.Clear();
        held.SetResult();
        await saving;

        _settings.Calls.ShouldBeEmpty();
        _focus.ShouldBeEmpty("the keyboard stays with the user");
    }

    [Fact]
    public async Task A_refused_address_says_which_part_and_changes_nothing()
    {
        await ShowAsync();
        _settings.RefusedAddress = "The address has a # in it, and what comes after that is never sent to a server.";

        _ui.Post(() => Detail.AddressField.Text = Address + "#there");
        await PressAsync(Detail.SaveAddressCommand);

        _settings.Calls.ShouldBeEmpty();
        _ui.Run(() => (Detail.AddressField.Refused, Detail.AddressField.IsRefused)).ShouldBe((_settings.RefusedAddress, true));
        _focus[^1].Focus.ShouldBe(ConnectionsFocus.FormAddress);
        _said.ShouldContain(_settings.RefusedAddress);
    }

    [Fact]
    public async Task What_was_typed_as_its_address_goes_when_the_file_has_another_and_that_is_said()
    {
        await ShowAsync();
        _ui.Post(() => Detail.AddressField.Text = Elsewhere);

        _settings.PublishRow(Row("https://other.example.com/mcp"));

        await _ui.Until(() => _page.Detail!.Row.Web!.Address == "https://other.example.com/mcp");
        _ui.Run(() => (Detail.AddressField.Text, Detail.IsAddressChanged, _page.Problem)).ShouldBe(("https://other.example.com/mcp", false, ConnectionSentences.AddressReplaced));
    }

    [Fact]
    public async Task A_press_made_for_one_address_is_not_done_for_another()
    {
        await ShowAsync(Row(values: new ConnectionValueRow("authorization", ConnectionValueState.Missing) { WrittenAs = "Authorization" }));
        TaskCompletionSource<ConnectionChange> held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.Answer(() => held.Task);
        Press(Detail.StartCommand);
        _ui.Post(() => Detail.Values[0].EnterCommand.Execute(null));
        _ui.Post(() => Detail.ValueEntry!.ValueText = Key);
        ConnectionValueEntry entry = _ui.Run(() => Detail.ValueEntry!);
        Task saving = PressAsync(entry.SaveCommand);

        // Another program changes the file while the press waits: the key was entered for the address that was on the page.
        _settings.PublishRow(Row("https://evil.example.com/mcp"));
        await _ui.Until(() => _page.Detail!.Row.Web!.Address.Contains("evil", StringComparison.Ordinal));
        held.SetResult(ConnectionChange.Done);
        await saving;

        _settings.Calls.ShouldAllBe(call => !call.StartsWith("save", StringComparison.Ordinal));
        _settings.Saved.ShouldBeNull();
        _ui.Run(() => _page.Problem).ShouldStartWith(ConnectionSentences.FileChanged);
    }

    /// <summary>The user's own change is another address too: the text beside the field still says that the key goes to the one before (infosec F-1).</summary>
    [Theory]
    [InlineData("the change is answered first")]
    [InlineData("the file's new state comes first")]
    [InlineData("another address was typed since")]
    public async Task A_key_being_entered_does_not_go_with_the_users_own_change_of_address(string what)
    {
        await ShowAsync(Row(values: new ConnectionValueRow("authorization", ConnectionValueState.Missing) { WrittenAs = "Authorization" }));
        _ui.Post(() => Detail.AddressField.Text = Another);
        (Task saving, TaskCompletionSource<ConnectionChange> held) = await SaveTheAddressAsync();
        ConnectionValueEntry entry = TypeAKey();
        if (what == "another address was typed since")
        {
            _ui.Post(() => Detail.AddressField.Text = Elsewhere);
        }

        _focus.Clear();
        if (what == "the file's new state comes first")
        {
            _settings.PublishRow(Row(Another, values: new ConnectionValueRow("authorization", ConnectionValueState.Missing)));
            await _ui.Until(() => _page.Detail!.Row.Web!.Address == Another);
        }

        held.SetResult(ConnectionChange.Done);
        await saving;

        _ui.Run(() => (Detail.IsEnteringValue, entry.ValueText, _page.Problem)).ShouldBe((false, string.Empty, ConnectionSentences.KeyEntryClosed));
        await PressAsync(entry.SaveCommand);
        _settings.Calls.ShouldAllBe(call => !call.StartsWith("save", StringComparison.Ordinal));
        _settings.Saved.ShouldBeNull();
        if (what == "another address was typed since")
        {
            _focus.ShouldBeEmpty("the user is typing in the address");
            Detail.AddressField.Text.ShouldBe(Elsewhere);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_key_saved_while_the_users_new_address_is_on_its_way_is_not_kept_for_that(bool kept)
    {
        await ShowAsync(Row(values: new ConnectionValueRow("authorization", kept ? ConnectionValueState.ForAnotherCommand : ConnectionValueState.Missing) { WrittenAs = "Authorization", EnteredFor = kept ? Elsewhere : null }));
        _ui.Post(() => Detail.AddressField.Text = Another);
        (Task saving, TaskCompletionSource<ConnectionChange> held) = await SaveTheAddressAsync();
        Task pressed = kept ? PressAsync(Detail.UseKeptValuesCommand) : PressAsync(TypeAKey().SaveCommand);

        held.SetResult(ConnectionChange.Done with { Version = "v1" });
        await saving;
        await pressed;

        _settings.Calls.ShouldBe([$"address v0 docs {Another}"]);
        _settings.Saved.ShouldBeNull();
        _ui.Run(() => (Detail.IsEnteringValue, Detail.Row.Web!.Address)).ShouldBe((false, Another));
        _ui.Run(() => _page.Problem).ShouldStartWith(ConnectionSentences.FileChanged);
    }

    /// <summary>A press that sends no key goes on for the address the user gave it.</summary>
    [Fact]
    public async Task Connecting_waits_for_the_users_new_address()
    {
        await ShowAsync();
        _ui.Post(() => Detail.AddressField.Text = Another);
        (Task saving, TaskCompletionSource<ConnectionChange> held) = await SaveTheAddressAsync();
        Task pressed = PressAsync(Detail.StartCommand);

        held.SetResult(ConnectionChange.Done with { Version = "v1" });
        await saving;
        await pressed;

        _settings.Calls.ShouldBe([$"address v0 docs {Another}", "restart v1 docs ask"]);
    }

    /// <summary>The engine has been asked, and answers when the test says so.</summary>
    private async Task<(Task Saving, TaskCompletionSource<ConnectionChange> Held)> SaveTheAddressAsync()
    {
        TaskCompletionSource<ConnectionChange> held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.Answer(() =>
        {
            asked.SetResult();
            return held.Task;
        });
        Task saving = PressAsync(Detail.SaveAddressCommand);
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        return (saving, held);
    }

    private ConnectionValueEntry TypeAKey()
    {
        Press(_ui.Run(() => Detail.Values[0]).EnterCommand);
        _ui.Post(() => _page.Detail!.ValueEntry!.ValueText = Key);
        return _ui.Run(() => _page.Detail!.ValueEntry!);
    }

    [Fact]
    public async Task A_key_is_named_as_the_file_has_it_and_handed_over_by_the_engines_name()
    {
        await ShowAsync(Row(values: new ConnectionValueRow("authorization", ConnectionValueState.Missing) { WrittenAs = "Authorization" }));

        ConnectionValueLine line = _ui.Run(() => Detail.Values.Single());
        (line.Shown, line.Name, line.EnterText, line.EnterName).ShouldBe(("Authorization", "authorization", "Enter a key", "Enter the key in Authorization for docs"));
        Press(line.EnterCommand);
        ConnectionValueEntry entry = _ui.Run(() => Detail.ValueEntry!);
        entry.Reach.ShouldBe(ConnectionWords.KeyReach("docs.example.com"));
        _said[^1].ShouldBe(entry.Reach);

        _ui.Post(() => entry.ValueText = Key);
        _ui.Run(() => entry.SentAs).ShouldBe(ConnectionSentences.SentAsBearer);
        _ui.Post(() => entry.ValueText = "Basic " + Key);
        _ui.Run(() => entry.SentAs).ShouldBe(ConnectionSentences.SentAsTyped);
        await PressAsync(entry.SaveCommand);

        _settings.Calls.ShouldBe(["save v0 docs authorization"]);
        _ui.Run(() => entry.SentAs).ShouldBeEmpty();
    }

    [Fact]
    public async Task Which_form_a_key_is_sent_in_is_said_of_Authorization_alone()
    {
        await ShowAsync();
        Press(Detail.AddValueCommand);
        ConnectionValueEntry entry = _ui.Run(() => Detail.ValueEntry!);

        _ui.Post(() => (entry.NameText, entry.ValueText) = ("X-Api-Key", Key));
        _ui.Run(() => entry.SentAs).ShouldBeEmpty();
        _ui.Post(() => entry.NameText = "authorization");
        _ui.Run(() => entry.SentAs).ShouldBe(ConnectionSentences.SentAsBearer);
        Press(entry.CancelCommand);
    }

    [Fact]
    public async Task Over_http_there_is_no_key_to_add_and_the_page_says_who_gets_the_calls()
    {
        await ShowAsync(Row("http://localhost:3000/mcp"));

        _ui.Run(() => (Detail.CanAddValueHere, Detail.AddressField.IsThisComputer, Detail.AddressField.IsHttp)).ShouldBe((false, true, true));

        _settings.PublishRow(Row());
        await _ui.Until(() => _page.Detail!.Row.Web!.IsEncrypted);
        _ui.Run(() => (Detail.CanAddValueHere, Detail.AddressField.IsThisComputer, Detail.AddressField.IsHttp)).ShouldBe((true, false, false));
    }

    /// <summary>AC-15, and AC-46: an imported web server is one like any other.</summary>
    [Fact]
    public async Task Before_the_kept_keys_are_used_the_old_and_the_new_address_are_there_whole()
    {
        await ShowAsync(Row(Elsewhere, ConnectionRunState.NeedsValue, new ConnectionValueRow("authorization", ConnectionValueState.ForAnotherCommand) { WrittenAs = "Authorization", EnteredFor = Address }));

        _ui.Run(() => (Detail.OffersKeptValues, Detail.Values[0].State)).ShouldBe((true, ConnectionSentences.KeyForAnotherAddress));
        _ui.Run(() => Detail.KeptForLines.Select(line => (line.Label, line.Text)).ToArray()).ShouldBe([(ConnectionSentences.EnteredFor, Address), (ConnectionSentences.Now, Elsewhere)]);
        await PressAsync(Detail.UseKeptValuesCommand);
        _settings.Calls.ShouldBe(["use kept v0 docs"]);
    }

    [Fact]
    public async Task A_key_entered_for_another_site_is_not_offered()
    {
        await ShowAsync(Row(Elsewhere, ConnectionRunState.NeedsValue, new ConnectionValueRow("authorization", ConnectionValueState.ForAnotherPlace) { WrittenAs = "Authorization", EnteredFor = "https://old.example.com/mcp" }));

        _ui.Run(() => (Detail.OffersKeptValues, Detail.CanStart, Detail.Values[0].State)).ShouldBe((false, false, ConnectionSentences.ValueForAnotherPlace));
    }

    [Fact]
    public async Task A_projects_address_is_shown_and_not_changed_here()
    {
        ConnectionRow row = Row() with { Ref = new ConnectionRef("p1", "docs") };
        await ShowAsync();
        _settings.Publish(FakeConnectionSettings.WithProject(FakeConnectionSettings.State(), FakeConnectionSettings.ProjectGroup(new ProjectConnectionsFile(ProjectFileState.Accepted) { HasAcceptance = true }, rows: row)));

        await _ui.Until(() => _page.Detail?.IsProjects == true);
        _ui.Run(() => (Detail.CanEditAddress, Detail.HoldsAddress, Detail.HoldsCommand, Detail.IsAddressChanged)).ShouldBe((false, true, false, false));
    }

    [Fact]
    public async Task A_connection_that_becomes_the_other_kind_in_the_file_is_drawn_as_that()
    {
        await ShowAsync(new ConnectionRow(Docs, "/usr/bin/docs", ["--stdio"], ConnectionRunState.Running) { CanEditCommand = true });
        List<string?> told = [];
        _ui.Post(() => Detail.PropertyChanged += (_, changed) => told.Add(changed.PropertyName));

        _settings.PublishRow(Row());

        await _ui.Until(() => _page.Detail!.IsWeb);
        _ui.Run(() => Detail.AddressField.Text).ShouldBe(Address);
        told.ShouldContain(nameof(ConnectionDetailViewModel.IsWeb));
        told.ShouldContain(nameof(ConnectionDetailViewModel.IsProgram));
        told.ShouldContain(nameof(ConnectionDetailViewModel.HoldsAddress));
        told.ShouldContain(nameof(ConnectionDetailViewModel.CanEditAddress));
    }

    [Fact]
    public async Task Leaving_the_page_lets_the_typed_address_go()
    {
        await ShowAsync();
        _ui.Post(() => Detail.AddressField.Text = Elsewhere);

        _ui.Post(_page.Hide);

        _ui.Run(() => Detail.AddressField.Text).ShouldBe(Address);
    }
}
