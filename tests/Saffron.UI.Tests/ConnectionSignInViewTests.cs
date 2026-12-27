using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Fakes;
using Saffron.UI.Controls;
using Saffron.UI.Settings;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0043, AC-10, AC-21, AC-23 and AC-24: what the Connections page draws of a sign-in, from its XAML.</summary>
public sealed class ConnectionSignInViewTests : IDisposable
{
    private const string Field = "Client id of docs at accounts.example.com";

    private readonly TestDispatcher _ui = new();
    private readonly TestKeyboard _keyboard = new();
    private readonly FakeConnectionSettings _settings = new();
    private readonly FakeWorld _world = new(TimeProvider.System);
    private readonly ManualTimeProvider _time = new();
    private readonly FakeConnectionSignIn _signIn;
    private readonly ConnectionsViewModel _page;
    private readonly ConnectionsView _view;

    static ConnectionSignInViewTests() => PopoverHeightTests.Prepare();

    public ConnectionSignInViewTests()
    {
        _signIn = new FakeConnectionSignIn(_settings);
        _page = new ConnectionsViewModel(new ConnectionsServices(_settings, _settings, _world.Threads, new DialogPresenter(_keyboard), _keyboard, _ui)
        {
            SignIn = _signIn,
            Clipboard = new CopiedText([]),
            Time = _time,
        });
        _view = _ui.Run(() => new ConnectionsView { BindingContext = _page });
    }

    public void Dispose() => _ui.Post(_page.Hide);

    private async Task ShowAsync(ConnectionSignInRow signIn, params ConnectionSignInLeft[] left)
    {
        ConnectionRow row = new(ConnectionRef.User("docs"), string.Empty, [], ConnectionRunState.NotRunning) { Web = FakeConnectionSettings.WebOf("https://docs.example.com/mcp"), SignIn = signIn };
        _settings.Publish(FakeConnectionSettings.State(row) with { SignInsLeft = left });
        _ui.Post(_page.Show);
        await _ui.Until(() => _page.IsRead && _page.Detail is not null);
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

    private string[] Names() => [.. Shown<View>().Where(part => part is Button or ContentButton or Entry or Editor).Select(part => SemanticProperties.GetDescription(part) ?? "(none)")];

    private string? Target(ConnectionsFocus focus, object? item = null) => _ui.Run(() => _view.TargetOf(focus, item) is { } target ? SemanticProperties.GetDescription(target) : null);

    public static TheoryData<string> States => [.. SignInRows.All.Keys];

    /// <summary>AC-23: every state is drawn whole, each control has a name of its own that says the connection, and the keyboard has somewhere to go.</summary>
    [Theory]
    [MemberData(nameof(States))]
    public async Task Each_state_is_drawn_with_named_controls_and_a_place_for_the_keyboard(string state)
    {
        await ShowAsync(SignInRows.All[state]);

        ConnectionSignInViewModel signIn = _ui.Run(() => _page.Detail!.SignIn);
        string[] texts = [.. Shown<Label>().Select(label => label.Text)];
        if (signIn.IsShown)
        {
            texts.ShouldContain(signIn.Standing);
            foreach (string line in signIn.Lines)
            {
                texts.ShouldContain(line);
            }
        }
        else
        {
            texts.ShouldNotContain(SignInSentences.Title);
        }

        string[] names = Names();
        names.ShouldNotContain("(none)");
        names.ShouldBeUnique();
        (string Name, bool IsThere)[] buttons = [(signIn.SignInName, signIn.CanSignIn), (signIn.AnswerName, signIn.CanAnswer), (signIn.CancelName, signIn.CanCancel), (signIn.SignOutName, signIn.CanSignOut)];
        foreach ((string name, bool isThere) in buttons)
        {
            name.ShouldContain("docs");
            names.Contains(name).ShouldBe(isThere, name);
        }

        if (buttons.FirstOrDefault(button => button.IsThere).Name is string first)
        {
            Target(ConnectionsFocus.SignIn).ShouldBe(first);
        }
    }

    [Fact]
    public async Task A_client_id_is_got_in_three_numbered_steps()
    {
        await ShowAsync(SignInRows.All["asking for an id"]);
        _ui.Post(() => _page.Detail!.SignIn.AnswerCommand.Execute(null));

        string[] texts = [.. Shown<Label>().Select(label => label.Text)];
        ConnectionClientIdEntry entry = _ui.Run(() => _page.Detail!.SignIn.Entry!);
        int[] places = [.. ((string[])["1.", entry.Register, "2.", SignInSentences.ReturnAddressText, "http://127.0.0.1/callback", SignInSentences.ReturnAddressPort, "3.", SignInSentences.EnterIt, entry.Kept]).Select(text => Array.IndexOf(texts, text))];
        places.ShouldAllBe(place => place >= 0);
        places.ShouldBe(places.Order());
    }

    /// <summary>A sentence can hold a host, which gains no hyphen where it wraps and is never read as markup.</summary>
    [Fact]
    public async Task What_can_hold_a_host_is_drawn_as_plain_text_without_hyphens()
    {
        string host = string.Join('.', Enumerable.Repeat("<b>long", 30));
        await ShowAsync(SignInRows.All["signed in"] with { Service = new ConnectionSite(host), MayCountAt = new ConnectionSite(host) });

        Label[] labels = [.. Shown<Label>().Where(label => label.Text?.Contains("<b>long", StringComparison.Ordinal) == true)];
        labels.Length.ShouldBe(2);
        labels.ShouldAllBe(label => label.TextType == TextType.Text && label.LineBreakMode == LineBreakMode.CharacterWrap && label.StyleClass.Contains(ControlClasses.NoHyphens));
    }

    [Fact]
    public async Task The_field_for_a_client_id_names_the_service_and_shows_the_exact_return_address()
    {
        await ShowAsync(SignInRows.All["asking for an id"]);
        Names().ShouldNotContain(Field);
        _ui.Post(() => _page.Detail!.SignIn.AnswerCommand.Execute(null));

        string[] names = Names();
        names.ShouldContain(Field);
        names.ShouldContain(SignInSentences.CopyName);
        names.ShouldNotContain(name => name.StartsWith(SignInSentences.Back, StringComparison.Ordinal), "the service wants one");
        names.ShouldBeUnique();
        Shown<Label>().ShouldContain(label => label.Text == "http://127.0.0.1/callback");
        Target(ConnectionsFocus.ClientId).ShouldBe(Field);
        Target(ConnectionsFocus.SignIn).ShouldBe(Field);
        Shown<Entry>().ShouldNotContain(entry => entry.IsPassword, "there is no field for a secret");
    }

    /// <summary>The keyboard goes on with the sign-in only when it was there: a user who types elsewhere keeps it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task When_the_buttons_change_the_keyboard_is_moved_only_from_the_sign_in(bool isThere)
    {
        ManualDispatch.Begin();
        await ShowAsync(SignInRows.All["reading"]);
        Button cancel = Shown<Button>().Single(each => SemanticProperties.GetDescription(each) == "Cancel signing in to docs");
        Button signIn = _ui.Run(() => ((IVisualTreeElement)_view).GetVisualTreeDescendants().OfType<Button>().Single(each => each.Text == "Sign in"));
        int asked = 0;
#pragma warning disable CS0618 // As in ConnectionsViewTests: what a view asks for when it is given the keyboard, with no platform behind it.
        signIn.FocusChangeRequested += (_, _) => asked++;
#pragma warning restore CS0618
        if (isThere)
        {
            _ui.Post(() => ((IElementController)cancel).SetValueFromRenderer(VisualElement.IsFocusedPropertyKey, true));
        }

        _settings.PublishRow(_page.Detail!.Row with { SignIn = SignInRows.All["needed"] });
        await _ui.Until(() => _page.Detail!.SignIn.CanSignIn);
        _ui.Post(ManualDispatch.Pump);

        asked.ShouldBe(isThere ? 1 : 0);
    }

    /// <summary>While a Sign out waits the sign-in has no button (DQ-389): another holds the keyboard, and gives it back when the user left it there.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_keyboard_comes_back_to_the_sign_in_once_it_has_a_button_again(bool isLeftThere)
    {
        ManualDispatch.Begin();
        await ShowAsync(SignInRows.All["signed in"]);
        Button signOut = Button("Sign out");
        VisualElement standIn = _ui.Run(() => _view.TargetOf(ConnectionsFocus.StartButton, null)).ShouldNotBeNull();
        Button signIn = Button("Sign in");
        List<string> asked = [];
#pragma warning disable CS0618 // As in ConnectionsViewTests: what a view asks for when it is given the keyboard, with no platform behind it.
        signIn.FocusChangeRequested += (_, _) => asked.Add("sign in");
        standIn.FocusChangeRequested += (_, _) => asked.Add("stand-in");
#pragma warning restore CS0618
        Focused(signOut, true);

        ConnectionSignInRow none = new(ConnectionSignInState.NotAskedFor);
        _settings.PublishRow(_page.Detail!.Row with { SignIn = none });
        await _ui.Until(() => !_page.Detail!.SignIn.HasButtons);
        _ui.Post(ManualDispatch.Pump);
        Focused(signOut, false);
        Focused(standIn, isLeftThere);

        _settings.PublishRow(_page.Detail!.Row with { SignIn = SignInRows.All["needed"] });
        await _ui.Until(() => _page.Detail!.SignIn.CanSignIn);
        _ui.Post(ManualDispatch.Pump);

        _ui.Run(() => asked.ToArray()).ShouldBe(isLeftThere ? ["stand-in", "sign in"] : ["stand-in"]);

        Button Button(string text) => _ui.Run(() => ((IVisualTreeElement)_view).GetVisualTreeDescendants().OfType<Button>().First(each => each.Text == text || (text == "Sign in" && each.Text == "Sign in again")));
        void Focused(VisualElement part, bool isFocused) => _ui.Post(() => ((IElementController)part).SetValueFromRenderer(VisualElement.IsFocusedPropertyKey, isFocused));
    }

    /// <summary>The sign-in ends while the user types an id: its field goes, and the keyboard must go elsewhere.</summary>
    [Fact]
    public async Task The_keyboard_in_the_field_counts_as_in_the_sign_in()
    {
        await ShowAsync(SignInRows.All["asking for an id"]);
        _ui.Post(() => _page.Detail!.SignIn.AnswerCommand.Execute(null));
        Entry field = Shown<Entry>().Single(entry => SemanticProperties.GetDescription(entry) == Field);
        ConnectionDetailView detail = _ui.Run(() => ((IVisualTreeElement)_view).GetVisualTreeDescendants().OfType<ConnectionDetailView>().Single());

        _ui.Run(() => detail.IsInSignIn).ShouldBeFalse();
        _ui.Post(() => ((IElementController)field).SetValueFromRenderer(VisualElement.IsFocusedPropertyKey, true));
        _ui.Run(() => detail.IsInSignIn).ShouldBeTrue();
    }

    /// <summary>Each button does its own work, and none for a press that began before the window had shown it for a moment (code review F2).</summary>
    [Theory]
    [InlineData("needed", "Sign in: docs", "start docs")]
    [InlineData("reading", "Cancel signing in to docs", "cancel docs")]
    [InlineData("signed in", "Sign out of docs", "sign out docs")]
    [InlineData("asking", "Read and answer: who gets the access for docs", null)]
    public async Task A_buttons_press_is_told_of_as_it_begins(string state, string name, string? call)
    {
        await ShowAsync(SignInRows.All[state]);
        Button button = Shown<Button>().Single(each => SemanticProperties.GetDescription(each) == name);
        Action<bool> began = PressStart.GetBegan(button).ShouldNotBeNull();
        _ui.Post(() => began(true));
        _time.Advance(CardPointerGuard.Length);
        _ui.Post(((IButtonController)button).SendClicked);
        await _ui.RunAsync(() => _page.ChangeAsync(_page.See(ConnectionRef.User("docs")), (_, _) => Task.FromResult(ConnectionChange.Done), quiet: true));
        (_signIn.Calls.Count, _ui.Run(() => _page.Services.Dialogs.Current)).ShouldBe((0, null));

        _ui.Post(() => began(true));
        _ui.Post(((IButtonController)button).SendClicked);

        await _ui.Until(() => call is null ? _page.Services.Dialogs.Current is not null : _signIn.Calls.Count == 1);
        _signIn.Calls.ShouldBe(call is null ? [] : [call]);
    }

    /// <summary>When a row goes, the next one's Sign out comes where its was: the second click of two was meant for the first (code review s1).</summary>
    [Fact]
    public async Task A_double_click_on_sign_out_in_the_list_signs_out_of_one()
    {
        ConnectionSignInLeft[] left = [new(ConnectionRef.User("ash"), IsKept: true), new(ConnectionRef.User("birch"), IsKept: true)];
        await ShowAsync(SignInRows.All["not asked for"], left);
        _ui.Post(() => _page.OpenLeftCommand.Execute(null));
        _time.Advance(CardPointerGuard.Length);

        Click("ash");
        await _ui.Until(() => _page.SignInsLeft.Count == 1);
        Click("birch");
        await _ui.RunAsync(() => _page.ChangeAsync(_page.See(ConnectionRef.User("docs")), (_, _) => Task.FromResult(ConnectionChange.Done), quiet: true));
        _signIn.Calls.ShouldBe(["sign out ash"]);

        _time.Advance(CardPointerGuard.Length);
        Click("birch");
        await _ui.Until(() => _signIn.Calls.Count == 2);
        _signIn.Calls.ShouldBe(["sign out ash", "sign out birch"]);

        void Click(string name)
        {
            ContentButton button = Shown<ContentButton>().Single(each => SemanticProperties.GetDescription(each) == $"Sign out of {name}, a sign-in nothing uses");
            _ui.Post(button.BeginPointerPress);
            _ui.Post(button.Activate);
        }
    }

    [Fact]
    public async Task What_is_left_of_sign_ins_is_listed_with_Sign_out_only_where_something_is_kept()
    {
        await ShowAsync(SignInRows.All["not asked for"], [.. SignInRows.Left]);

        _ui.Post(() => _page.OpenLeftCommand.Execute(null));

        ConnectionSignInLeftRow[] rows = _ui.Run(() => _page.SignInsLeft.ToArray());
        string[] texts = [.. Shown<Label>().Select(label => label.Text)];
        texts.ShouldContain("SIGN-INS");
        texts.ShouldContain("Their connection is gone, or Saffron couldn't delete them. They are given to nothing.");
        texts.ShouldContain(rows[0].Note);
        texts.ShouldContain(rows[1].Note);
        Names().ShouldContain(rows[0].SignOutName);
        Names().ShouldNotContain(rows[1].SignOutName);
        Target(ConnectionsFocus.Leftover, rows[0]).ShouldBe(rows[0].SignOutName);
    }

    /// <summary>It is there for where to withdraw the access, and the count is of what is still kept (DQ-326, DQ-383).</summary>
    [Fact]
    public async Task A_sign_in_of_which_nothing_is_kept_has_the_row_without_a_count()
    {
        await ShowAsync(SignInRows.All["not asked for"], new ConnectionSignInLeft(ConnectionRef.User("elm"), IsKept: false) { MayCountAt = new ConnectionSite("elm.example.com") });

        _ui.Run(() => (_page.HasLeftOver, _page.HasLeftOverCount, _page.LeftOverName)).ShouldBe((true, false, "Left over"));
    }
}
