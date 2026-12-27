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

/// <summary>Feature 0043, AC-10, AC-23, AC-24, AC-27 and AC-28: signing in to a web server, on its connection's page. The sign-in is a stand-in: nothing is contacted or opened.</summary>
public sealed class ConnectionSignInPageTests : IDisposable
{
    private const string Id = "made-up-client-id-43c2";

    private static readonly ConnectionRef Docs = ConnectionRef.User("docs");
    private static readonly ConnectionRef Wiki = ConnectionRef.User("wiki");

    private readonly TestDispatcher _ui = new();
    private readonly TestKeyboard _keyboard = new();
    private readonly FakeConnectionSettings _settings = new();
    private readonly FakeConnectionSignIn _signIn;
    private readonly FakeWorld _world = new(TimeProvider.System);
    private readonly ManualTimeProvider _time = new();
    private readonly DialogPresenter _dialogs;
    private readonly List<string> _copied = [];
    private readonly List<string> _said = [];
    private readonly List<ConnectionsFocus> _focus = [];
    private readonly ConnectionsViewModel _page;

    public ConnectionSignInPageTests()
    {
        _signIn = new FakeConnectionSignIn(_settings);
        _dialogs = new DialogPresenter(_keyboard, _time);
        _page = new ConnectionsViewModel(new ConnectionsServices(_settings, _settings, _world.Threads, _dialogs, _keyboard, _ui) { SignIn = _signIn, Clipboard = new CopiedText(_copied), Time = _time });
        _page.Announced += _said.Add;
        _page.FocusAsked += (focus, _) => _focus.Add(focus);
    }

    public void Dispose()
    {
        _ui.Post(_page.Hide);
        _said.ShouldAllBe(said => !said.Contains(Id, StringComparison.Ordinal));
    }

    private static ConnectionRow Row(string name, ConnectionRef? connection = null, ConnectionRunState state = ConnectionRunState.NotRunning) =>
        new(connection ?? Docs, string.Empty, [], state) { Web = FakeConnectionSettings.WebOf("https://docs.example.com/mcp"), SignIn = SignInRows.All[name] };

    private ConnectionSignInViewModel SignIn => _page.Detail!.SignIn;

    private DialogRequest? Dialog => _ui.Run(() => _dialogs.Current);

    private string[] Lines => _ui.Run(() => SignIn.Lines.ToArray());

    private async Task ShowAsync(params ConnectionRow[] rows)
    {
        _settings.Publish(FakeConnectionSettings.State(rows));
        _ui.Post(_page.Show);
        await _ui.Until(() => _page.IsRead && _page.Detail is not null);
    }

    private Task PressAsync(IAsyncRelayCommand command) => _ui.RunAsync(() => command.ExecuteAsync(null));

    private void Press(IRelayCommand command) => _ui.Post(() => command.Execute(null));

    private void Tell(ConnectionSignInRow row) => _settings.PublishRow(Row("needed") with { SignIn = row });

    private async Task AskedAsync(ConnectionSignInQuestion question)
    {
        await ShowAsync(Row("needed"));
        _signIn.Next = question;
        await PressAsync(SignIn.SignInCommand);
        await _ui.Until(() => question.WantsClientId ? SignIn.Entry is not null : _dialogs.Current is not null);
    }

    private static string TextOf(DialogRequest dialog) => string.Join('\n',
        [dialog.Title, string.Concat(dialog.Body.Select(run => run.Text)), .. dialog.Warnings.Select(warning => string.Concat(warning.Select(run => run.Text))), .. dialog.Details!.Lines.Select(line => line.Said)]);

    // --- the states (AC-23)

    [Theory]
    [InlineData("needed", "Sign in needed")]
    [InlineData("cannot", "Not connected")]
    [InlineData("ended", "Sign in needed")]
    [InlineData("signed out", "Sign in needed")]
    [InlineData("signed in", "Not connected")]
    [InlineData("again", "Sign in again")]
    [InlineData("reading", "Asking how to sign in")]
    [InlineData("asking", "Waiting for your answer")]
    [InlineData("opening", "Opening your browser")]
    [InlineData("waiting", "Waiting for your browser")]
    [InlineData("finishing", "Finishing the sign-in")]
    [InlineData("again, waiting", "Waiting for your browser")]
    public async Task The_list_and_the_page_say_how_it_stands(string name, string state)
    {
        await ShowAsync(Row(name));

        _ui.Run(() => (_page.Groups.Single().Rows.Single().State, _page.Detail!.State)).ShouldBe((state, state));
    }

    [Theory]
    [InlineData("needed", "Sign in")]
    [InlineData("cannot", "")]
    [InlineData("ended", "Sign in")]
    [InlineData("signed in", "Sign out")]
    [InlineData("wants more", "Sign in again, Sign out")]
    [InlineData("again", "Sign in again, Sign out")]
    [InlineData("reading", "Cancel")]
    [InlineData("asking", "Answer, Cancel")]
    [InlineData("opening", "Cancel")]
    [InlineData("waiting", "Cancel")]
    [InlineData("finishing", "Cancel")]
    [InlineData("again, waiting", "Cancel")]
    public async Task Each_state_has_its_buttons_and_no_other(string name, string buttons)
    {
        await ShowAsync(Row(name));

        string[] shown = _ui.Run(() => ((string, bool)[])[(SignIn.SignInText, SignIn.CanSignIn), ("Answer", SignIn.CanAnswer), ("Cancel", SignIn.CanCancel), ("Sign out", SignIn.CanSignOut)])
            .Where(button => button.Item2).Select(button => button.Item1).ToArray();
        string.Join(", ", shown).ShouldBe(buttons);
    }

    private const string SaidDone = "If the page you signed in on never said that it was done, sign out.";
    private const string BothAreContacted = "When you press the button, Saffron asks this server and the service it names how to sign in, so both are contacted. You then see who gets the access, before your browser opens.";
    private const string InTheBrowser = "Sign in on the page in your browser. Saffron waits for five minutes at most, and you can go on with something else here.";
    private const string NotDeleted = "An access of this connection couldn't be deleted, so it is still in your keychain. Saffron uses it for nothing.";

    public static TheoryData<string, bool, string[]> Said => new()
    {
        { "cannot", false, ["This server wants you to sign in.", "A made-up reason why there can be none."] },
        { "wants more", false, ["You are signed in to accounts.example.com since 20 December 2026, 09:30.", SaidDone, "This server wants more than you allowed. When you sign in again, you see what is new first.", BothAreContacted] },
        { "address changed", false, ["This server wants you to sign in.", "This connection's address is another now, so Saffron deleted the access.",
            "Saffron has deleted an access here, or didn't keep one. accounts.example.com may still count it; you can withdraw it there.", BothAreContacted] },
        { "needed", true, ["This server wants you to sign in.", $"{NotDeleted} Press Sign out to try again.", BothAreContacted] },
        { "again", false, ["You were signed in to accounts.example.com since 20 December 2026, 09:30. Saffron can't use that access any more. Sign in again to go on.", BothAreContacted] },

        // Code review F3: while a sign-in is under way there is no Sign out to press, and nothing else to begin.
        { "waiting", true, ["This server wants you to sign in.", InTheBrowser, NotDeleted] },
        { "again, waiting", false, ["You were signed in to accounts.example.com since 20 December 2026, 09:30. Saffron can't use that access any more.", InTheBrowser] },
    };

    /// <summary>All that is said, word for word: a line that is missing is missed (code review F1).</summary>
    [Theory]
    [MemberData(nameof(Said))]
    public async Task Each_state_says_all_there_is_to_say(string name, bool isLeft, string[] said)
    {
        _settings.Publish(FakeConnectionSettings.State(Row(name)) with { SignInsLeft = isLeft ? [new ConnectionSignInLeft(Docs, IsKept: true)] : [] });
        _ui.Post(_page.Show);
        await _ui.Until(() => _page.IsRead && _page.Detail is not null);

        ((string[])[_ui.Run(() => SignIn.Standing), .. Lines]).ShouldBe(said);
    }

    [Fact]
    public async Task A_sign_in_under_way_beside_an_access_says_that_the_access_stays_and_how_its_service_reads()
    {
        await ShowAsync(Row("signed in") with
        {
            SignIn = SignInRows.All["signed in"] with { Service = SignInRows.Service with { ReadableHost = "\u0430ccounts.example.com" }, Attempt = SignInRows.All["waiting"].Attempt },
        });

        Lines.ShouldBe([
            "The site is accounts.example.com, which reads as \u0430ccounts.example.com. Look closely: its letters can look like others.", InTheBrowser, "The access you have now stays until then.", SaidDone]);
    }

    [Fact]
    public async Task Signed_in_says_where_and_since_when_and_what_to_do_when_the_page_never_said_it_was_done()
    {
        await ShowAsync(Row("signed in", state: ConnectionRunState.Running));

        _ui.Run(() => SignIn.Standing).ShouldBe("You are signed in to accounts.example.com since 20 December 2026, 09:30.");
        Lines.ShouldBe(["If the page you signed in on never said that it was done, sign out."]);
        _ui.Run(() => _page.Detail!.IsRunning).ShouldBeTrue();
    }

    [Fact]
    public async Task A_server_that_never_asked_has_no_such_part_and_neither_has_a_head_that_cannot_sign_in()
    {
        await ShowAsync(Row("not asked for"));
        _ui.Run(() => SignIn.IsShown).ShouldBeFalse();
        Tell(SignInRows.All["needed"]);
        await _ui.Until(() => SignIn.IsShown);

        ConnectionsViewModel other = new(new ConnectionsServices(_settings, _settings, _world.Threads, _dialogs, _keyboard, _ui));
        _ui.Post(other.Show);
        await _ui.Until(() => other.Detail is not null);
        _ui.Run(() => other.Detail!.SignIn.IsShown).ShouldBeFalse();
        _ui.Post(other.Hide);
    }

    [Fact]
    public async Task Before_the_press_it_says_that_both_are_contacted()
    {
        await ShowAsync(Row("needed"));
        Lines.ShouldBe([SignInSentences.ReadingFirst]);
        SignInSentences.ReadingFirst.ShouldContain("so both are contacted");
        _signIn.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_access_that_may_still_count_is_said_beside_one_the_user_is_signed_in_with()
    {
        await ShowAsync(Row("signed in") with { SignIn = SignInRows.All["signed in"] with { MayCountAt = new ConnectionSite("xn--a.example") { ReadableHost = "ä.example" }, Problem = "A made-up reason.", ProblemCode = "made_up" } });

        _ui.Run(() => SignIn.Standing).ShouldStartWith("You are signed in to");
        Lines.ShouldContain("A made-up reason.");
        Lines.ShouldContain(line => line.Contains("xn--a.example may still count it; you can withdraw it there."));
        Lines.ShouldContain(ConnectionSentences.HostReadsAs("xn--a.example", "ä.example"));
    }

    [Theory]
    [InlineData("sign_in_not_kept", "signed in", SignInSentences.NotKeptButSignedIn)]
    [InlineData("sign_in_not_saved", "signed in", SignInSentences.NotSavedButSignedIn)]
    [InlineData("sign_in_not_kept", "needed", "The engine's.")]
    [InlineData("sign_in_changed", "needed", "The engine's. Look at the connection before you sign in again.")]
    [InlineData("sign_in_file_not_read", "needed", "The engine's. Look at the file. An access that was kept already stays.")]
    [InlineData("sign_in_wants_client_id", "needed", "The engine's. Press Sign in: once Saffron has read what the service says, you can enter one.")]
    [InlineData("sign_in_denied", "again", "The engine's.")]
    public async Task Why_it_ended_never_contradicts_how_it_stands(string code, string state, string said)
    {
        await ShowAsync(Row("needed") with { SignIn = SignInRows.All[state] with { Problem = "The engine's.", ProblemCode = code } });

        Lines.ShouldContain(said);
        Lines.Count(line => line.Contains("The engine's.", StringComparison.Ordinal)).ShouldBe(said.StartsWith("The engine's.", StringComparison.Ordinal) ? 1 : 0);
    }

    [Fact]
    public void A_projects_access_is_not_promised_to_stay_when_its_file_cannot_be_read() =>
        SignInSentences.EndedOf(SignInRows.All["needed"] with { Problem = "It ended.", ProblemCode = "sign_in_file_not_read" }, isUsers: false).ShouldBe("It ended. Look at the file.");

    // --- the question (AC-10, AC-27)

    [Fact]
    public async Task The_dialog_says_first_who_will_act_as_the_user_and_where_as_a_warning()
    {
        await AskedAsync(SignInRows.Question);

        DialogRequest dialog = Dialog!;
        dialog.Body.ShouldBeEmpty();
        string.Concat(dialog.Warnings.Single().Select(run => run.Text)).ShouldBe(
            "docs.example.com will be able to act as you at accounts.example.com. It asks for what is listed here. Saffron can't check that the two belong together.");
        dialog.Warnings.Single().Where(run => run.Style == DialogRunStyle.Strong).Select(run => run.Text).ShouldBe(["docs.example.com", "accounts.example.com"]);
        dialog.Buttons.Select(button => button.Text).ShouldBe(["Cancel", "Use my own client id", "Open in browser"]);
        (dialog.FocusedButton, dialog.CancelButton).ShouldBe((0, 0));
        dialog.Details!.Lines.Select(line => line.Said).ShouldBe(["1 tool of this connection is on Allow, and 1 agent has it.", "Server: docs.example.com.", "Service: accounts.example.com.", "It asks for 2 things, in the service's own words:", "docs.read, new.", "docs.write, new."]);
    }

    [Fact]
    public void With_one_host_it_says_the_same_without_the_warning()
    {
        DialogRequest dialog = SignInDialog.For(SignInRows.Question with { HostsDiffer = false }, "docs", isUsers: true);

        dialog.Warnings.ShouldBeEmpty();
        string.Concat(dialog.Body.Select(run => run.Text)).ShouldContain("will be able to act as you at accounts.example.com");
    }

    /// <summary>The account at stake is the one at the page that opens, and the server's own service can name any (infosec B-1).</summary>
    [Fact]
    public void Another_page_that_opens_is_named_in_the_warning_itself()
    {
        DialogRequest dialog = SignInDialog.For(SignInRows.Question with { Page = new ConnectionSite("login.example.net") }, "docs", isUsers: true);

        IReadOnlyList<DialogRun> who = dialog.Warnings.Single();
        string.Concat(who.Select(run => run.Text)).ShouldBe(
            "docs.example.com will be able to act as you at accounts.example.com, or at login.example.net, whose page opens. It asks for what is listed here. Saffron can't check that they belong together.");
        who.Where(run => run.Style == DialogRunStyle.Strong).Select(run => run.Text).ShouldBe(["docs.example.com", "accounts.example.com", "login.example.net"]);
        dialog.Buttons[0].Hint!.ShouldStartWith(string.Concat(who.Select(run => run.Text)));
    }

    /// <summary>Nothing is listed, so nothing is promised of a list (infosec B-2).</summary>
    [Fact]
    public void A_service_that_says_nothing_of_the_access_is_said_to_in_what_never_scrolls()
    {
        DialogRequest dialog = SignInDialog.For(SignInRows.Question with { Scopes = [] }, "docs", isUsers: true);

        string.Concat(dialog.Warnings.Single().Select(run => run.Text)).ShouldBe(
            "docs.example.com will be able to act as you at accounts.example.com. The service doesn't say what the access allows. Saffron can't check that the two belong together.");
        TextOf(dialog).ShouldNotContain("listed");
        dialog.Details!.Lines.ShouldNotContain(line => line.Words == SignInSentences.NoScopes, "once is enough");
    }

    /// <summary>A folder's name can come from a repository's author: it can't push the rest out of view.</summary>
    [Theory]
    [InlineData(30, 0, "")]
    [InlineData(31, 29, "\u2026")]
    public void A_long_project_name_is_cut_in_the_warning_and_whole_in_the_details(int length, int kept, string mark)
    {
        string name = new('n', length);
        DialogRequest dialog = SignInDialog.For(SignInRows.Question with { ProjectName = name }, $"docs, from the project {name}", isUsers: false);

        string shown = kept == 0 ? name : name[..kept] + mark;
        dialog.Warnings[1].Single().Text.ShouldStartWith($"This connection comes from the project {shown}. Whoever");
        dialog.Details!.Lines.ShouldContain(DialogDetail.Fact("Connection", $"docs, from the project {name}"));
    }

    /// <summary>One character can be as wide as half the dialog, or as high as many lines: then the warning does without the name, and the details have it.</summary>
    [Theory]
    [InlineData("or\ufdfd", false)]
    [InlineData("o\u0301\u0301\u0301r", false)]
    [InlineData("or\U0001242B", false)]
    [InlineData("Ob\u00e4_2 (n)", true)]
    [InlineData("\u0441\u0430\u0434", true)]
    [InlineData("\u679c\u6a39\u5712", true)]
    public void A_project_is_named_in_the_warning_only_by_characters_of_an_ordinary_width(string name, bool isNamed)
    {
        DialogRequest dialog = SignInDialog.For(SignInRows.Question with { ProjectName = name }, $"d, from the project {name}", isUsers: false);

        dialog.Warnings[1].Single().Text.ShouldStartWith(isNamed ? $"This connection comes from the project {name}. Whoever" : "This connection comes from a project. Whoever");
        dialog.Details!.Lines.Contains(DialogDetail.Fact("Connection", $"d, from the project {name}")).ShouldBe(!isNamed);
    }

    [Fact]
    public void The_server_and_the_service_are_there_by_name_also_when_there_is_nothing_else_to_tell() =>
        SignInDialog.For(SignInRows.Question with { Scopes = [] }, "docs of orchard", isUsers: false).Details!.Lines
            .ShouldBe([DialogDetail.Fact("Server", "docs.example.com"), DialogDetail.Fact("Service", "accounts.example.com")]);

    /// <summary>Whatever warns of it, also what is further down than the window shows: the button must not look like the way on (review 0003, answer 2).</summary>
    [Theory]
    [InlineData("nothing", true)]
    [InlineData("hosts", false)]
    [InlineData("project", false)]
    [InlineData("another service", false)]
    [InlineData("for all of", false)]
    public void Open_in_browser_is_filled_only_while_nothing_warns(string what, bool isFilled)
    {
        ConnectionSignInQuestion question = SignInRows.Question with { HostsDiffer = what == "hosts", ProjectName = null };
        question = what switch
        {
            "project" => question with { ProjectName = "orchard" },
            "another service" => question with { LastService = new ConnectionSite("old.example.com") },
            "for all of" => question with { ForAllOf = "https://docs.example.com/" },
            _ => question,
        };

        SignInDialog.For(question, "docs", isUsers: what != "project").Buttons.Select(button => (button.Text, button.Kind))
            .ShouldBe([("Cancel", DialogButtonKind.Ghost), ("Use my own client id", DialogButtonKind.Ghost), ("Open in browser", isFilled ? DialogButtonKind.Filled : DialogButtonKind.Raised)]);
    }

    /// <summary>Two services can share a host: its name twice would say nothing (infosec B-5).</summary>
    [Fact]
    public void Another_service_at_the_same_host_is_told_by_both_addresses()
    {
        ConnectionSignInQuestion question = SignInRows.SameHostQuestion;
        DialogDetail[] lines = [.. SignInDialog.For(question, "docs", isUsers: true).Details!.Lines];

        lines.ShouldContain(DialogDetail.Warning("Last time you signed in at another service on the same host. Both addresses are below."));
        lines.ShouldContain(DialogDetail.Fact("Service last time", question.LastServiceAddress!));
        lines.ShouldContain(DialogDetail.Fact("Service this time", question.ServiceAddress));
        lines.Count(line => line.Words == question.ServiceAddress).ShouldBe(1);
        lines.ShouldNotContain(line => line.Words.Contains("This time it is", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("https://accounts.example.com/", false)]
    [InlineData("https://accounts.example.com/orchard", true)]
    public void The_services_path_is_shown_when_it_has_one(string address, bool isShown) =>
        SignInDialog.For(SignInRows.Question with { ServiceAddress = address }, "docs", isUsers: true).Details!.Lines
            .Contains(DialogDetail.Fact("Service's address", address)).ShouldBe(isShown);

    /// <summary>What others choose the length of can't push Saffron's own words out of the first view (infosec B-3).</summary>
    [Fact]
    public void Saffrons_own_short_sentences_come_before_what_others_choose_the_length_of()
    {
        DialogRequest dialog = SignInDialog.For(SignInRows.LongQuestion, "docs of orchard", isUsers: false);

        dialog.Warnings.Count.ShouldBe(2);
        string.Concat(dialog.Warnings[1].Select(run => run.Text)).ShouldContain(SignInSentences.ChosenByProject);
        string[] lines = [.. dialog.Details!.Lines.Select(line => line.Words)];
        lines.ShouldNotContain(line => line.Contains(SignInSentences.ChosenByProject, StringComparison.Ordinal));

        // Infosec W-1: a warning among them, before any address or long name; what it is about has its place further down.
        lines[..4].ShouldBe([
            "The access is for more than this connection's address. The address is below.", SignInSentences.Lasts, SignInSentences.OwnIdForAnother,
            "Last time you signed in at old.example.com. This time it is accounts.example.com."]);
        dialog.Details.Lines.ShouldContain(DialogDetail.Fact("For all of", "https://xn--orchrd-3ve.example.com:8443/"));
        SignInDialog.For(SignInRows.SameHostQuestion, new string('d', 40), isUsers: true).Details!.Lines[1].ShouldBe(DialogDetail.Warning(SignInSentences.AnotherAtTheSameHost));
        dialog.Details.Lines.ShouldContain(line => line.Kind == DialogDetailKind.Heading && line.Words == SignInSentences.ScopesTitle(2));
    }

    [Fact]
    public void A_projects_choice_is_a_warning_also_when_the_hosts_are_the_same()
    {
        DialogRequest dialog = SignInDialog.For(SignInRows.LongQuestion with { HostsDiffer = false }, "docs of orchard", isUsers: false);

        string.Concat(dialog.Warnings.Single().Select(run => run.Text)).ShouldBe($"This connection comes from the project orchard. {SignInSentences.ChosenByProject}");
        string.Concat(dialog.Body.Select(run => run.Text)).ShouldContain("will be able to act as you at");
    }

    [Fact]
    public void All_there_can_be_is_in_it_and_every_scope_is_whole()
    {
        ConnectionSignInScope[] scopes = [.. Enumerable.Range(0, 60).Select(at => new ConnectionSignInScope($"scope-{at}-" + new string('x', 900), at % 2 == 0))];
        DialogRequest dialog = SignInDialog.For(SignInRows.LongQuestion with { Scopes = scopes }, "docs of orchard", isUsers: false);

        string text = TextOf(dialog);
        foreach (string part in (string[])["Page that opens: login.example.net", "Server reads as: orch\u0430rd.example.com:8443.", "Service reads as: \u0430ccounts.example.com.", "Page that opens reads as: l\u043egin.example.net.", "Last service reads as: \u043eld.example.com.",
            "from the project orchard.", SignInSentences.ChosenByProject, "Last time you signed in at old.example.com. This time it is accounts.example.com.",
            SignInSentences.ForAllOf, "https://xn--orchrd-3ve.example.com:8443/", "until you withdraw it", SignInSentences.OwnIdForAnother, "It asks for 60 things"])
        {
            text.ShouldContain(part);
        }

        dialog.Details!.Lines.TakeLast(60).Select(line => (line.Words, line.Tag is not null)).ShouldBe(scopes.Select(scope => (scope.Shown, scope.IsNew)));
        dialog.Buttons[0].Hint!.ShouldContain(scopes[^1].Shown);
        dialog.Buttons[0].Hint!.ShouldStartWith("xn--orchrd-3ve.example.com:8443 will be able to act as you at accounts.example.com, or at login.example.net, whose page opens.");
        dialog.ToString().ShouldNotContain("example");
    }

    [Fact]
    public void A_projects_connection_is_said_to_be_one_also_when_nobody_knows_its_name()
    {
        ConnectionSignInQuestion question = SignInRows.Question with { ProjectName = null };

        TextOf(SignInDialog.For(question, "docs", isUsers: false)).ShouldContain(SignInSentences.ChosenByProject);
        TextOf(SignInDialog.For(question, "docs", isUsers: true)).ShouldNotContain(SignInSentences.ChosenByProject);
    }

    [Fact]
    public async Task Open_in_browser_answers_the_question_that_was_drawn()
    {
        await AskedAsync(SignInRows.Question);

        _ui.Post(() => _dialogs.Choose(SignInDialog.OpenButton));
        await _ui.Until(() => _page.Detail!.State == SignInSentences.Waiting);

        _signIn.Calls.ShouldBe(["start docs", "open docs q1"]);
        _said[^1].ShouldContain(SignInSentences.WaitingText);
    }

    [Fact]
    public async Task What_changed_in_the_question_is_drawn_before_it_can_be_answered()
    {
        await AskedAsync(SignInRows.Question);
        DialogRequest first = Dialog!;

        Tell(SignInRows.All["asking"] with { Attempt = new ConnectionSignInAttempt(ConnectionSignInStep.Asking, SignInRows.Question with { ToolsOnAllow = 7 }) });
        await _ui.Until(() => _dialogs.Current is not null && !ReferenceEquals(_dialogs.Current, first));

        TextOf(Dialog!).ShouldContain("7 tools of this connection are on Allow");
        _signIn.Calls.ShouldBe(["start docs"], "closing the old one is no answer of the user's");
    }

    [Fact]
    public void Another_scope_is_another_question_and_the_same_ones_in_a_new_list_are_not()
    {
        ConnectionSignInQuestion question = SignInRows.Question;

        SignInDialog.IsSame(question, question with { Scopes = [.. question.Scopes] }).ShouldBeTrue();
        SignInDialog.IsSame(question, question with { Scopes = [.. question.Scopes, new ConnectionSignInScope("admin", IsNew: true)] }).ShouldBeFalse();
        SignInDialog.IsSame(question, question with { Service = new ConnectionSite("elsewhere.example") }).ShouldBeFalse();
        SignInDialog.IsSame(question, null).ShouldBeFalse();
    }

    [Fact]
    public async Task The_same_question_told_again_stays_as_it_is_drawn()
    {
        await AskedAsync(SignInRows.Question);
        DialogRequest first = Dialog!;

        Tell(SignInRows.All["asking"] with { Problem = "Told again.", Attempt = new ConnectionSignInAttempt(ConnectionSignInStep.Asking, SignInRows.Question with { Scopes = [.. SignInRows.Question.Scopes] }) });
        await _ui.Until(() => SignIn.Lines.Contains("Told again."));

        Dialog.ShouldBeSameAs(first);
    }

    [Fact]
    public async Task Cancel_in_the_dialog_cancels_and_the_page_says_what_the_row_says()
    {
        await AskedAsync(SignInRows.Question);

        _ui.Post(() => _dialogs.Choose(SignInDialog.CancelButton));
        await _ui.Until(() => SignIn.CanSignIn);

        _signIn.Calls.ShouldBe(["start docs", "cancel docs"]);
        _said.ShouldAllBe(said => !said.Contains("ancelled", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_cancel_that_came_too_late_leaves_the_user_signed_in_and_the_page_says_so()
    {
        await ShowAsync(Row("waiting"));
        _signIn.Answer(ConnectionChange.Done);

        await PressAsync(SignIn.CancelCommand);
        _ui.Run(() => _page.Detail!.State).ShouldBe(SignInSentences.Waiting, "that Cancel returned says nothing");
        Tell(SignInRows.All["signed in"]);
        await _ui.Until(() => SignIn.CanSignOut);

        _ui.Run(() => (SignIn.Standing, _page.Problem)).ShouldBe(("You are signed in to accounts.example.com since 20 December 2026, 09:30.", string.Empty));
        _said[^1].ShouldContain(SignInSentences.SaidDone);
    }

    [Fact]
    public async Task A_cancel_that_was_refused_as_too_late_says_why_beside_how_it_stands()
    {
        await ShowAsync(Row("waiting"));
        _signIn.KeptBeforeCancel = SignInRows.All["signed in"];

        await PressAsync(SignIn.CancelCommand);
        await _ui.Until(() => SignIn.CanSignOut);

        _ui.Run(() => _page.Problem).ShouldNotBeEmpty();
        _ui.Run(() => SignIn.Standing).ShouldStartWith("You are signed in to accounts.example.com");
    }

    /// <summary>It ended by itself just before: there was nothing to cancel, and the row says how it stands.</summary>
    [Fact]
    public async Task A_cancel_of_a_sign_in_that_had_ended_says_nothing_of_its_own()
    {
        await ShowAsync(Row("waiting"));
        _signIn.Answer(new ConnectionChange(ConnectionChangeOutcome.Gone));

        await PressAsync(SignIn.CancelCommand);

        _ui.Run(() => _page.Problem).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_sign_in_that_ends_closes_its_dialog()
    {
        await AskedAsync(SignInRows.Question);

        Tell(SignInRows.All["ended"]);
        await _ui.Until(() => _dialogs.Current is null);

        _signIn.Calls.ShouldBe(["start docs"]);
        Lines.ShouldContain("A made-up reason why it ended.");
    }

    [Fact]
    public async Task For_a_user_who_went_elsewhere_nothing_opens_and_the_page_offers_the_question()
    {
        await ShowAsync(Row("needed"), Row("not asked for", Wiki));
        _signIn.Next = null;
        await PressAsync(SignIn.SignInCommand);
        await _ui.Until(() => SignIn.CanCancel);

        Press(_ui.Run(() => _page.Groups.Single().Rows.Last()).SelectCommand);
        _settings.Publish(FakeConnectionSettings.State(Row("asking"), Row("not asked for", Wiki)));
        await _ui.Until(() => _page.Groups.Single().Rows.First().State == SignInSentences.Asking);
        Dialog.ShouldBeNull();

        Press(_ui.Run(() => _page.Groups.Single().Rows.First()).SelectCommand);
        (Dialog, _ui.Run(() => SignIn.CanAnswer)).ShouldBe((null, true));
        Press(SignIn.AnswerCommand);
        Dialog!.Title.ShouldBe("Sign in to docs");
        _ui.Run(() => SignIn.CanAnswer).ShouldBeFalse();
    }

    [Fact]
    public async Task Leaving_the_page_closes_the_dialog_and_the_sign_in_goes_on()
    {
        await AskedAsync(SignInRows.Question);

        _ui.Post(_page.Hide);

        Dialog.ShouldBeNull();
        _signIn.Calls.ShouldBe(["start docs"]);
    }

    [Fact]
    public async Task Another_dialog_is_never_replaced()
    {
        await ShowAsync(Row("asking"));
        DialogRequest other = new("Something else?", [], [], [new DialogButton("Cancel", DialogButtonKind.Ghost)], 0, 0);
        _ui.Post(() => _ = _dialogs.ShowAsync(other));

        Press(SignIn.AnswerCommand);

        Dialog.ShouldBeSameAs(other);
        _ui.Run(() => SignIn.CanAnswer).ShouldBeTrue();
        await _ui.RunAsync(() => _page.ChangeAsync(_page.See(Docs), (_, _) => Task.FromResult(ConnectionChange.Done), quiet: true));
        _signIn.Calls.ShouldBeEmpty("the sign-in isn't cancelled for want of a place to ask");
    }

    [Fact]
    public async Task A_refused_start_is_said_and_opens_nothing_later()
    {
        await ShowAsync(Row("needed"));
        _signIn.Answer(new ConnectionChange(ConnectionChangeOutcome.SignInRunning, "Another sign-in is under way."));

        await PressAsync(SignIn.SignInCommand);
        await _ui.Until(() => _page.Problem.Contains("Another sign-in", StringComparison.Ordinal));
        Tell(SignInRows.All["asking"]);
        await _ui.Until(() => SignIn.CanAnswer);

        Dialog.ShouldBeNull();
    }

    /// <summary>What the user read is what they answer: the engine takes the answer for that question and no other.</summary>
    [Fact]
    public async Task The_answer_is_for_the_question_that_was_drawn_also_when_another_comes_before_it_is_handed_over()
    {
        await AskedAsync(SignInRows.Question);
        TaskCompletionSource<ConnectionChange> before = await AnswerBehindAnotherChangeAsync(SignInRows.Question with { Id = "q9" });

        before.SetResult(ConnectionChange.Done);

        await _ui.Until(() => _signIn.Calls.Count == 2);
        _signIn.Calls.ShouldBe(["start docs", "open docs q1"]);
    }

    /// <summary>A press on its way to the question that was there does nothing to the one that takes its place.</summary>
    [Fact]
    public async Task A_press_straight_after_another_question_opens_nothing()
    {
        await AskedAsync(SignInRows.Question);
        DialogRequest first = Dialog!;
        _time.Advance(CardPointerGuard.Length);
        _ui.Run(() => _dialogs.PressBegan(SignInDialog.OpenButton, isPointer: true)).ShouldBeTrue();
        Tell(SignInRows.All["asking"] with { Attempt = new ConnectionSignInAttempt(ConnectionSignInStep.Asking, SignInRows.Question with { Id = "q9" }) });
        await _ui.Until(() => _dialogs.Current is not null && !ReferenceEquals(_dialogs.Current, first));

        _ui.Run(() => _dialogs.Press(SignInDialog.OpenButton)).ShouldBeFalse();
        _ui.Run(() => _dialogs.PressBegan(SignInDialog.OpenButton, isPointer: true)).ShouldBeFalse();
        _ui.Run(() => _dialogs.Press(SignInDialog.OpenButton)).ShouldBeFalse();

        Dialog.ShouldNotBeNull();
        _signIn.Calls.ShouldBe(["start docs"]);
    }

    /// <summary>The service took no app by itself after all: the field opens for the user who pressed Open in browser.</summary>
    [Fact]
    public async Task An_answer_refused_for_want_of_a_client_id_leads_to_its_field()
    {
        await AskedAsync(SignInRows.Question);
        TaskCompletionSource<ConnectionChange> before = await AnswerBehindAnotherChangeAsync(SignInRows.ClientIdQuestion);
        _signIn.Answer(new ConnectionChange(ConnectionChangeOutcome.NotAccepted, "The sign-in service wants a client id."));

        before.SetResult(ConnectionChange.Done);

        await _ui.Until(() => SignIn.IsEntering);
        _ui.Run(() => SignIn.Entry!.Question.Id).ShouldBe("q3");
    }

    /// <summary>Presses Open in browser while another change goes on, and has the engine ask <paramref name="now"/> before the answer is its turn.</summary>
    private async Task<TaskCompletionSource<ConnectionChange>> AnswerBehindAnotherChangeAsync(ConnectionSignInQuestion now)
    {
        TaskCompletionSource<ConnectionChange> before = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(() => _ = _page.ChangeAsync(_page.See(Docs), (_, _) => before.Task));
        _ui.Post(() => _dialogs.Choose(SignInDialog.OpenButton));

        // The dialog is gone before the page has its answer: another question in between would have it asked anew, and nothing handed over.
        await _ui.Until(() => SignIn.CanAnswer);
        Tell(SignInRows.All["asking"] with { Attempt = new ConnectionSignInAttempt(ConnectionSignInStep.Asking, now) });
        await _ui.Until(() => _page.Detail!.Row.SignIn!.Attempt!.Question!.Id == now.Id);
        return before;
    }

    [Fact]
    public async Task When_the_question_goes_the_keyboard_is_asked_for_where_the_dialog_was()
    {
        await AskedAsync(SignInRows.Question);
        _focus.Clear();

        Tell(SignInRows.All["ended"]);
        await _ui.Until(() => _dialogs.Current is null);

        _ui.Run(() => _focus.ToArray()).ShouldContain(ConnectionsFocus.SignIn);
    }

    /// <summary>What a late Cancel says is about the connection that was left: it isn't said over another.</summary>
    [Theory]
    [InlineData(false, "The access was kept already.")]
    [InlineData(true, "")]
    public async Task What_a_late_Cancel_says_is_said_only_to_a_user_who_is_still_there(bool goes, string said)
    {
        HeldSignIn signIn = new();
        ConnectionsViewModel page = new(new ConnectionsServices(_settings, _settings, _world.Threads, _dialogs, _keyboard, _ui) { SignIn = signIn, Time = _time });
        _settings.Publish(FakeConnectionSettings.State(Row("waiting"), Row("not asked for", Wiki)));
        _ui.Post(page.Show);
        await _ui.Until(() => page.IsRead && page.Detail is not null);
        Task press = _ui.RunAsync(() => page.Detail!.SignIn.CancelCommand.ExecuteAsync(null));
        await signIn.Asked.Task;
        if (goes)
        {
            _ui.Post(() => page.Groups.Single().Rows.Last().SelectCommand.Execute(null));
        }

        signIn.Answer.SetResult(new ConnectionChange(ConnectionChangeOutcome.NotAccepted, "The access was kept already."));
        await press;

        _ui.Run(() => page.Problem).ShouldBe(said);
        _ui.Post(page.Hide);
    }

    // --- the client id (AC-24)

    [Fact]
    public async Task The_field_says_that_the_id_there_is_is_for_another_service()
    {
        await AskedAsync(SignInRows.ClientIdQuestion with { ClientId = ConnectionClientIdUse.ForAnother });

        ConnectionClientIdEntry entry = _ui.Run(() => SignIn.Entry!);
        entry.Intro.ShouldContain("The client id you entered is for another service, or for another address of this connection, so it isn't used.");
        entry.Kept.ShouldContain("Leave it empty to use none.");
    }

    /// <summary>The user went from the dialog to the field and is still there: another question opens by itself.</summary>
    [Fact]
    public async Task Another_question_opens_also_from_the_field()
    {
        await AskedAsync(SignInRows.Question);
        _ui.Post(() => _dialogs.Choose(SignInDialog.ClientIdButton));
        await _ui.Until(() => SignIn.Entry is not null);

        Tell(SignInRows.All["asking"] with { Attempt = new ConnectionSignInAttempt(ConnectionSignInStep.Asking, SignInRows.Question with { Id = "q9" }) });

        await _ui.Until(() => _dialogs.Current is not null);
        _ui.Run(() => SignIn.IsEntering).ShouldBeFalse();
    }

    [Fact]
    public async Task A_client_id_is_asked_for_at_the_service_by_name_and_goes_to_the_question_that_was_read()
    {
        await AskedAsync(SignInRows.ClientIdQuestion);

        ConnectionClientIdEntry entry = _ui.Run(() => SignIn.Entry!);
        Dialog.ShouldBeNull();
        (entry.Title, entry.CanGoBack).ShouldBe(("Your client id at accounts.example.com", false));
        entry.Intro.ShouldContain("accounts.example.com doesn't take Saffron by itself.");
        entry.Register.ShouldBe("Register an app with accounts.example.com. Choose a kind that has no client secret, often called native or desktop: Saffron can't take one.");
        _focus.ShouldContain(ConnectionsFocus.ClientId);

        _ui.Post(() => entry.Text = $"  {Id} ");
        _signIn.Next = SignInRows.ClientIdQuestion;
        await PressAsync(entry.SaveCommand);
        await _ui.Until(() => _dialogs.Current is not null);

        (_signIn.ClientId, _ui.Run(() => SignIn.IsEntering)).ShouldBe((Id, false));
        _signIn.Calls.ShouldBe(["start docs", "client id docs q3"]);
        TextOf(Dialog!).ShouldContain(SignInSentences.OwnIdUsed);
    }

    [Fact]
    public async Task A_refused_client_id_stays_to_be_corrected()
    {
        await AskedAsync(SignInRows.ClientIdQuestion);
        ConnectionClientIdEntry entry = _ui.Run(() => SignIn.Entry!);
        string tooLong = new('i', ConnectionSignInQuestion.MostClientIdCharacters + 1);
        _ui.Post(() => entry.Text = tooLong);
        _signIn.Answer(new ConnectionChange(ConnectionChangeOutcome.NotAccepted, "A client id has at most 512 characters."));

        await PressAsync(entry.SaveCommand);

        _ui.Run(() => (SignIn.Entry, entry.Text, _page.Problem)).ShouldBe((entry, tooLong, "A client id has at most 512 characters."));
    }

    [Fact]
    public async Task An_empty_field_is_nothing_to_use_unless_there_is_an_id_to_take_away()
    {
        await AskedAsync(SignInRows.ClientIdQuestion);
        await PressAsync(_ui.Run(() => SignIn.Entry!).SaveCommand);
        _ui.Run(() => _page.Problem).ShouldBe(SignInSentences.ClientIdMissing);
        _signIn.Calls.ShouldBe(["start docs"]);

        Tell(SignInRows.All["asking"] with { Attempt = new ConnectionSignInAttempt(ConnectionSignInStep.Asking, SignInRows.Question with { Id = "q9", ClientId = ConnectionClientIdUse.Used }) });
        await _ui.Until(() => _dialogs.Current is not null);
        Dialog!.Buttons[1].Text.ShouldBe("Change the client id");
        _ui.Post(() => _dialogs.Choose(SignInDialog.ClientIdButton));
        await _ui.Until(() => SignIn.Entry is not null);
        await PressAsync(_ui.Run(() => SignIn.Entry!).SaveCommand);

        _signIn.Calls[^1].ShouldBe("client id docs q9");
        _signIn.ClientId.ShouldBe(string.Empty);
    }

    [Fact]
    public async Task Back_from_the_field_shows_the_question_again()
    {
        await AskedAsync(SignInRows.Question);
        _ui.Post(() => _dialogs.Choose(SignInDialog.ClientIdButton));
        await _ui.Until(() => SignIn.Entry is not null);

        Press(_ui.Run(() => SignIn.Entry!).BackCommand);

        Dialog.ShouldNotBeNull();
        _signIn.Calls.ShouldBe(["start docs"]);
    }

    /// <summary>An id was taken, and then the engine says that one is wanted after all: the press on the question still opens the field.</summary>
    [Fact]
    public async Task The_question_can_be_answered_also_when_the_id_given_did_not_do()
    {
        await AskedAsync(SignInRows.ClientIdQuestion);
        _ui.Post(() => SignIn.Entry!.Text = Id);
        _signIn.Answer(ConnectionChange.Done);
        await PressAsync(_ui.Run(() => SignIn.Entry!).SaveCommand);
        await _ui.Until(() => SignIn.CanAnswer);

        Press(SignIn.AnswerCommand);

        _ui.Run(() => SignIn.IsEntering).ShouldBeTrue();
    }

    [Fact]
    public async Task Only_the_return_address_can_be_copied()
    {
        await AskedAsync(SignInRows.ClientIdQuestion);

        Press(_ui.Run(() => SignIn.Entry!).CopyCommand);

        _copied.ShouldBe(["http://127.0.0.1/callback"]);
    }

    // --- Sign out

    [Fact]
    public async Task Sign_out_asks_only_when_it_would_cut_off_a_call()
    {
        await ShowAsync(Row("signed in", state: ConnectionRunState.Running) with { CallsRunning = 1 });
        Press(SignIn.SignOutCommand);
        await _ui.Until(() => _dialogs.Current is not null);
        Dialog!.Buttons[0].Text.ShouldBe("Cancel");
        _signIn.Calls.ShouldBeEmpty();
        _ui.Post(() => _dialogs.Choose(1));
        await _ui.Until(() => SignIn.CanSignIn);

        _signIn.Calls.ShouldBe(["sign out docs"]);
    }

    [Theory]
    [InlineData(ConnectionChangeOutcome.NotSaved, "Not all of this was done.", "Not all of this was done. The access may be used again after Saffron restarts. Press Sign out again.")]
    [InlineData(ConnectionChangeOutcome.ValueNotDeleted, "The keychain didn't delete it.", "The keychain didn't delete it.")]
    public async Task A_sign_out_that_did_not_do_it_all_says_what_follows_and_can_be_pressed_again(ConnectionChangeOutcome outcome, string reason, string said)
    {
        await ShowAsync(Row("signed in"));
        _signIn.Answer(new ConnectionChange(outcome, reason));

        await PressAsync(SignIn.SignOutCommand);
        _ui.Run(() => _page.Problem).ShouldBe(said);

        // As the engine then has it: the row wants a sign-in, and the access is still to be deleted.
        _settings.Publish(FakeConnectionSettings.State(Row("needed")) with { SignInsLeft = [new ConnectionSignInLeft(Docs, IsKept: true)] });
        await _ui.Until(() => SignIn.CanSignIn);
        _ui.Run(() => SignIn.CanSignOut).ShouldBeTrue();
        const string StillKept = "An access of this connection couldn't be deleted, so it is still in your keychain. Saffron uses it for nothing. Press Sign out to try again.";
        Lines.ShouldContain(StillKept);

        // Infosec B-6: nothing beside that says that it was deleted.
        ConnectionSignInRow both = SignInRows.All["address changed"];
        _settings.Publish(FakeConnectionSettings.State(Row("address changed")) with { SignInsLeft = [new ConnectionSignInLeft(Docs, IsKept: true)] });
        await _ui.Until(() => SignIn.Lines.Contains(SignInSentences.UnusedForAddress));
        Lines.ShouldContain($"{both.MayCountAt!.Host} may still count this access; you can withdraw it there.");
        Lines.ShouldNotContain(line => line.Contains("deleted", StringComparison.Ordinal) && line != StillKept);

        await PressAsync(SignIn.SignOutCommand);
        await _ui.Until(() => !SignIn.CanSignOut);
        _signIn.Calls.ShouldBe(["sign out docs", "sign out docs"]);
    }

    /// <summary>The engine withholds the access from the press on, and it can't know of a press that waits here (infosec).</summary>
    [Fact]
    public async Task A_sign_out_is_asked_for_at_the_press_also_while_another_change_waits_for_the_keychain()
    {
        await ShowAsync(Row("signed in"));
        TaskCompletionSource<ConnectionChange> keychain = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task earlier = _ui.RunAsync(() => _page.ChangeAsync(_page.See(Docs), (_, _) => keychain.Task));

        Task press = PressAsync(SignIn.SignOutCommand);

        await _ui.Until(() => _signIn.Calls.Count == 1);
        _signIn.Calls.ShouldBe(["sign out docs"]);
        await press;

        // What is asked for after it still waits for the one before it.
        (earlier.IsCompleted, _ui.Run(() => _page.Before.IsCompleted)).ShouldBe((false, false));
        Task later = _ui.RunAsync(() => _page.ChangeAsync(_page.See(Docs), (_, _) => _signIn.StartAsync(Docs, CancellationToken.None)));
        keychain.SetResult(ConnectionChange.Done);
        await earlier;
        await later;
        _signIn.Calls.ShouldBe(["sign out docs", "start docs"]);
    }

    /// <summary>And for the Sign out itself, also when what was before it is done.</summary>
    [Fact]
    public async Task What_is_asked_for_after_a_sign_out_waits_for_it()
    {
        HeldSignIn signIn = new();
        ConnectionsViewModel page = await ShowHeldAsync(signIn, Row("signed in"));
        await _ui.RunAsync(() => page.ChangeAsync(page.See(Docs), (_, _) => Task.FromResult(ConnectionChange.Done), quiet: true));
        Task press = _ui.RunAsync(() => page.Detail!.SignIn.SignOutCommand.ExecuteAsync(null));
        await signIn.Asked.Task;

        _ui.Run(() => page.Before.IsCompleted).ShouldBeFalse();
        bool isAnswered = false;
        Task<bool> later = _ui.Run(() =>
        {
            TaskCompletionSource<bool> asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = page.ChangeAsync(page.See(Docs), (_, _) =>
            {
                asked.SetResult(isAnswered);
                return Task.FromResult(ConnectionChange.Done);
            });
            return asked.Task;
        });
        isAnswered = true;
        signIn.Answer.SetResult(ConnectionChange.Done);
        (await later).ShouldBeTrue();
        await press;
        _ui.Post(page.Hide);
    }

    /// <summary>The user changed their mind: the Sign in that waited before it isn't asked for after it, and no question opens (code review m1).</summary>
    [Fact]
    public async Task A_sign_out_drops_the_sign_in_that_waited()
    {
        await ShowAsync(Row("again"));
        TaskCompletionSource<ConnectionChange> keychain = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(() => _ = _page.ChangeAsync(_page.See(Docs), (_, _) => keychain.Task));
        Task start = PressAsync(SignIn.SignInCommand);

        await PressAsync(SignIn.SignOutCommand);
        keychain.SetResult(ConnectionChange.Done);
        await start;

        (_signIn.Calls.Count, _signIn.Calls[0], Dialog, _ui.Run(() => _page.Problem)).ShouldBe((1, "sign out docs", null, string.Empty));

        // One pressed after it is another.
        await _ui.Until(() => SignIn.CanSignIn);
        await PressAsync(SignIn.SignInCommand);
        await _ui.Until(() => _dialogs.Current is not null);
    }

    /// <summary>The one that was dropped has no turn yet, and the user presses Sign in again: that is a press of its own.</summary>
    [Fact]
    public async Task A_sign_in_after_the_sign_out_counts_while_the_dropped_one_still_waits()
    {
        await ShowAsync(Row("again"));
        TaskCompletionSource<ConnectionChange> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<ConnectionChange> second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(() => _ = _page.ChangeAsync(_page.See(Docs), (_, _) => first.Task));
        _ui.Post(() => _ = _page.ChangeAsync(_page.See(Docs), (_, _) => second.Task));
        Task dropped = PressAsync(SignIn.SignInCommand);
        await PressAsync(SignIn.SignOutCommand);
        await _ui.Until(() => SignIn.CanSignIn);

        Task again = PressAsync(SignIn.SignInCommand);
        first.SetResult(ConnectionChange.Done);
        second.SetResult(ConnectionChange.Done);
        await dropped;
        await again;

        _signIn.Calls.ShouldBe(["sign out docs", "start docs"]);
        await _ui.Until(() => _dialogs.Current is not null);
    }

    [Fact]
    public async Task A_sign_out_leaves_the_sign_in_of_another_connection_that_waits()
    {
        await ShowAsync(Row("again"), Row("signed in", Wiki));
        TaskCompletionSource<ConnectionChange> keychain = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(() => _ = _page.ChangeAsync(_page.See(Docs), (_, _) => keychain.Task));
        Task start = PressAsync(SignIn.SignInCommand);
        _ui.Post(() => _page.Groups.Single().Rows.Last().SelectCommand.Execute(null));

        await PressAsync(SignIn.SignOutCommand);
        keychain.SetResult(ConnectionChange.Done);
        await start;

        _signIn.Calls.ShouldBe(["sign out wiki", "start docs"]);
    }

    /// <summary>The same access has a Sign out on its page and one in the list: the second press comes to nothing, and leaves nothing behind.</summary>
    [Fact]
    public async Task A_sign_out_in_the_list_while_the_pages_waits_is_the_same_one()
    {
        HeldSignIn signIn = new();
        ConnectionsViewModel page = await ShowHeldAsync(signIn, Row("needed"));
        _settings.Publish(FakeConnectionSettings.State(Row("needed")) with { SignInsLeft = [new ConnectionSignInLeft(Docs, IsKept: true)] });
        await _ui.Until(() => page.SignInsLeft.Count == 1);
        Task press = _ui.RunAsync(() => page.Detail!.SignIn.SignOutCommand.ExecuteAsync(null));
        await signIn.Asked.Task;

        // Done as it is made: one that asked again would wait for the keychain as the first does.
        Task second = _ui.Run(() => page.SignInsLeft.Single().SignOutCommand.ExecuteAsync(null));

        (second.IsCompleted, _ui.Run(() => page.Waiting)).ShouldBe((true, 0));
        signIn.Answer.SetResult(ConnectionChange.Done);
        await press;
        signIn.SignOuts.ShouldBe(1);
        _ui.Post(page.Hide);
    }

    [Theory]
    [InlineData("not asked for", false, new string[0])]
    [InlineData("ended", false, new string[0])]
    [InlineData("needed", true, new[] { NotDeleted })]
    public async Task While_a_sign_out_waits_only_what_still_holds_is_said_beside_it(string withheld, bool isLeft, string[] more)
    {
        HeldSignIn signIn = new();
        ConnectionsViewModel page = await ShowHeldAsync(signIn, Row("signed in"));
        Task press = _ui.RunAsync(() => page.Detail!.SignIn.SignOutCommand.ExecuteAsync(null));
        await signIn.Asked.Task;

        _settings.Publish(FakeConnectionSettings.State(Row(withheld)) with { SignInsLeft = isLeft ? [new ConnectionSignInLeft(Docs, IsKept: true)] : [] });
        await _ui.Until(() => page.Detail!.Row.SignIn == SignInRows.All[withheld]);

        _ui.Run(() => page.Detail!.SignIn.IsShown).ShouldBeTrue();
        _ui.Run(() => page.Detail!.SignIn.Lines.ToArray()).ShouldBe(more);
        // The row under it that there is something to press is gone with the buttons (DQ-389).
        _ui.Run(() => (page.Detail!.SignIn.ShowsSigningOut, page.Detail.SignIn.HasState, page.Detail.SignIn.Said.EndsWith("Signing out waits for your keychain.", StringComparison.Ordinal))).ShouldBe((true, false, true));
        signIn.Answer.SetResult(ConnectionChange.Done);
        await press;
        _ui.Post(page.Hide);
    }

    [Theory]
    [InlineData("not asked for", "", StatusMarkKind.None, false)]
    [InlineData("needed", "Sign in needed", StatusMarkKind.NeedsYou, false)]
    [InlineData("again", "Sign in again", StatusMarkKind.NeedsYou, false)]
    [InlineData("signed in", "Signed in", StatusMarkKind.Done, true)]
    [InlineData("asking", "Waiting for your answer", StatusMarkKind.NeedsYou, false)]
    [InlineData("waiting", "Waiting for your browser", StatusMarkKind.Working, false)]
    public async Task Its_card_has_the_state_the_list_has(string state, string words, StatusMarkKind mark, bool isDone)
    {
        await ShowAsync(Row(state));

        _ui.Run(() => (SignIn.State, SignIn.HasState, SignIn.StateMark, SignIn.IsSignedIn)).ShouldBe((words, words.Length > 0, mark, isDone));
    }

    [Fact]
    public async Task After_a_sign_out_no_question_opens_by_itself()
    {
        await ShowAsync(Row("needed"));
        _signIn.Next = null;
        await PressAsync(SignIn.SignInCommand);
        await PressAsync(SignIn.SignOutCommand);

        Tell(SignInRows.All["asking"]);

        await _ui.Until(() => SignIn.CanAnswer);
        Dialog.ShouldBeNull();
    }

    /// <summary>The keychain can ask the user first, and that can take long (code review m2).</summary>
    [Theory]
    [InlineData("again")]
    [InlineData("needed")]
    [InlineData("wants more")]
    public async Task While_a_sign_out_waits_the_page_says_so_and_offers_no_sign_in(string withheld)
    {
        HeldSignIn signIn = new();
        ConnectionsViewModel page = await ShowHeldAsync(signIn, Row("again"), Row("not asked for", Wiki));
        ConnectionSignInViewModel Part() => page.Detail!.SignIn;
        Task press = _ui.RunAsync(() => Part().SignOutCommand.ExecuteAsync(null));
        await signIn.Asked.Task;

        // The engine withholds the access from the press on, and its row says so.
        _settings.Publish(FakeConnectionSettings.State(Row(withheld), Row("not asked for", Wiki)));
        await _ui.Until(() => page.Detail!.Row.SignIn == SignInRows.All[withheld]);
        _ui.Run(() => (Part().ShowsSigningOut, Part().CanSignIn, Part().CanAnswer, Part().CanCancel, Part().CanSignOut, Part().HasButtons)).ShouldBe((true, false, false, false, false, false));
        ((string[])[_ui.Run(() => Part().Standing), .. _ui.Run(() => Part().Lines.ToArray())]).ShouldNotContain(line => line.Contains("Sign in again", StringComparison.Ordinal) || line.Contains("When you", StringComparison.Ordinal));

        // Also for a user who comes back, and another press is the same one.
        _ui.Post(() => page.Groups.Single().Rows.Last().SelectCommand.Execute(null));
        _ui.Post(() => page.Groups.Single().Rows.First().SelectCommand.Execute(null));
        _ui.Run(() => (Part().ShowsSigningOut, Part().HasButtons)).ShouldBe((true, false));
        Task again = _ui.RunAsync(() => Part().SignOutCommand.ExecuteAsync(null));

        signIn.Answer.SetResult(new ConnectionChange(ConnectionChangeOutcome.ValueNotDeleted, "The keychain didn't delete it."));
        await press;
        await again;
        signIn.SignOuts.ShouldBe(1);
        _ui.Run(() => (Part().Lines.Any(line => line.Contains("waits for your keychain", StringComparison.Ordinal)), Part().CanSignIn, page.Problem)).ShouldBe((false, true, "The keychain didn't delete it."));
        _ui.Post(page.Hide);
    }

    private async Task<ConnectionsViewModel> ShowHeldAsync(HeldSignIn signIn, params ConnectionRow[] rows)
    {
        ConnectionsViewModel page = new(new ConnectionsServices(_settings, _settings, _world.Threads, _dialogs, _keyboard, _ui) { SignIn = signIn, Time = _time });
        _settings.Publish(FakeConnectionSettings.State(rows));
        _ui.Post(page.Show);
        await _ui.Until(() => page.IsRead && page.Detail is not null);
        return page;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Leaving_does_not_take_back_a_sign_out_that_was_pressed(bool isPageLeft)
    {
        HeldSignIn signIn = new();
        ConnectionsViewModel page = new(new ConnectionsServices(_settings, _settings, _world.Threads, _dialogs, _keyboard, _ui) { SignIn = signIn, Time = new ManualTimeProvider() });
        _settings.Publish(FakeConnectionSettings.State(Row("signed in"), Row("not asked for", Wiki)));
        _ui.Post(page.Show);
        await _ui.Until(() => page.IsRead && page.Detail is not null);
        Task press = _ui.RunAsync(() => page.Detail!.SignIn.SignOutCommand.ExecuteAsync(null));
        CancellationToken token = await signIn.Asked.Task;

        _ui.Post(isPageLeft ? page.Hide : () => page.Groups.Single().Rows.Last().SelectCommand.Execute(null));

        (token.CanBeCanceled, press.IsCompleted).ShouldBe((false, false));
        signIn.Answer.SetResult(ConnectionChange.Done);
        await press;
        _ui.Post(page.Hide);
    }

    [Fact]
    public async Task A_sign_out_that_finds_nothing_says_so()
    {
        await ShowAsync(Row("signed in"));
        _signIn.Answer(new ConnectionChange(ConnectionChangeOutcome.Gone));

        await PressAsync(SignIn.SignOutCommand);

        _ui.Run(() => _page.Problem).ShouldBe(ConnectionSentences.Of(new ConnectionChange(ConnectionChangeOutcome.Gone)));
        _ui.Run(() => _page.Problem).ShouldNotBeEmpty();
    }

    /// <summary>The row goes with its button: the next that can be signed out has the keyboard, then one before it, then what is there otherwise.</summary>
    [Fact]
    public async Task After_a_sign_out_in_the_list_the_keyboard_goes_to_the_next_there()
    {
        ConnectionSignInLeft[] left = [.. ((string[])["ash", "birch", "cedar"]).Select(name => new ConnectionSignInLeft(ConnectionRef.User(name), IsKept: true)), new(ConnectionRef.User("dogwood"), IsKept: false) { MayCountAt = SignInRows.Service }];
        _settings.Publish(FakeConnectionSettings.State(Row("not asked for")) with { SignInsLeft = left });
        _ui.Post(_page.Show);
        await _ui.Until(() => _page.SignInsLeft.Count == 4);
        List<string?> asked = [];
        _page.FocusAsked += (focus, item) => asked.Add(focus == ConnectionsFocus.Leftover ? (item as ConnectionSignInLeftRow)?.Text : focus.ToString());

        foreach (string name in (string[])["birch", "cedar", "ash"])
        {
            await PressAsync(_ui.Run(() => _page.SignInsLeft.Single(row => row.Text == name)).SignOutCommand);
            await _ui.Until(() => _page.SignInsLeft.All(row => row.Text != name));
        }

        _ui.Run(() => asked.ToArray()).ShouldBe(["cedar", "ash", null]);
    }

    [Fact]
    public async Task What_is_left_of_a_gone_connection_is_listed_and_signed_out_while_something_is_kept()
    {
        _settings.Publish(FakeConnectionSettings.State(Row("not asked for")) with { SignInsLeft = SignInRows.Left });
        _ui.Post(_page.Show);
        await _ui.Until(() => _page.IsRead);

        ConnectionSignInLeftRow[] rows = _ui.Run(() => _page.SignInsLeft.ToArray());
        rows.Select(row => (row.Text.Contains("orchard", StringComparison.Ordinal), row.CanSignOut)).ShouldBe([(false, true), (true, false)]);
        rows[1].Note.ShouldContain("Saffron has deleted an access here, or didn't keep one. login.example.net may still count it");
        rows[0].Note.ShouldBe("Something of it is still kept. accounts.example.com may still count this access; you can withdraw it there.");

        await PressAsync(rows[0].SignOutCommand);
        await _ui.Until(() => _page.SignInsLeft.Count == 1);
        _signIn.Calls.ShouldBe(["sign out mail"]);
    }

    // --- buttons in each other's place

    /// <summary>The second click of two comes down on what took the first one's place: it was meant for what was there (code review F2).</summary>
    [Theory]
    [InlineData("needed", ConnectionSignInButton.SignIn, "reading", ConnectionSignInButton.Cancel, "cancel docs")]
    [InlineData("finishing", ConnectionSignInButton.Cancel, "signed in", ConnectionSignInButton.SignOut, "sign out docs")]
    [InlineData("signed in", ConnectionSignInButton.SignOut, "needed", ConnectionSignInButton.SignIn, "start docs")]
    [InlineData("reading", ConnectionSignInButton.Cancel, "asking", ConnectionSignInButton.Answer, null)]
    public async Task A_press_that_was_on_its_way_to_another_button_does_nothing(string first, ConnectionSignInButton was, string then, ConnectionSignInButton now, string? call)
    {
        await ShowAsync(Row(first));
        _time.Advance(CardPointerGuard.Length);
        _ui.Post(() => SignIn.PressBegan(was, isPointer: true));
        _keyboard.HoldsFrames = true;
        Tell(SignInRows.All[then]);
        await _ui.Until(() => _page.Detail!.Row.SignIn == SignInRows.All[then]);

        // One that ends here and began on the other button, then one before this was painted, and one just after.
        _ui.Post(() => SignIn.Press(now));
        PressAsPointer(now);
        _ui.Post(_keyboard.Paint);
        _time.Advance(CardPointerGuard.Length - TimeSpan.FromMilliseconds(1));
        PressAsPointer(now);
        await _ui.RunAsync(() => _page.ChangeAsync(_page.See(Docs), (_, _) => Task.FromResult(ConnectionChange.Done), quiet: true));
        (_signIn.Calls.Count, Dialog).ShouldBe((0, null));

        _time.Advance(TimeSpan.FromMilliseconds(1));
        PressAsPointer(now);
        await _ui.Until(() => call is null ? _dialogs.Current is not null : _signIn.Calls.Count == 1);
        if (call is not null)
        {
            _signIn.Calls.ShouldBe([call]);
        }
    }

    /// <summary>The same button with other words, or a new one beside it: what was under the pointer was read as something else.</summary>
    [Theory]
    [InlineData(true, "again", true, ConnectionSignInButton.SignIn, "start docs")]
    [InlineData(false, "needed", true, ConnectionSignInButton.SignOut, "sign out docs")]
    public async Task A_change_of_one_button_alone_holds_presses_back_too(bool wasLeft, string then, bool isLeft, ConnectionSignInButton button, string call)
    {
        ConnectionSignInLeft[] left = [new(Docs, IsKept: true)];
        _settings.Publish(FakeConnectionSettings.State(Row("needed")) with { SignInsLeft = wasLeft ? left : [] });
        _ui.Post(_page.Show);
        await _ui.Until(() => _page.IsRead && _page.Detail is not null);
        _time.Advance(CardPointerGuard.Length);

        // It ends only after the change, and is told of no other beginning (infosec W-2).
        _ui.Post(() => SignIn.PressBegan(button, isPointer: true));
        _settings.Publish(FakeConnectionSettings.State(Row(then)) with { SignInsLeft = isLeft ? left : [] });
        await _ui.Until(() => _page.Detail!.Row.SignIn == SignInRows.All[then] && SignIn.CanSignOut);
        _ui.Post(() => SignIn.Press(button));
        PressAsPointer(button);
        await _ui.RunAsync(() => _page.ChangeAsync(_page.See(Docs), (_, _) => Task.FromResult(ConnectionChange.Done), quiet: true));
        _signIn.Calls.ShouldBeEmpty();

        _time.Advance(CardPointerGuard.Length);
        PressAsPointer(button);
        await _ui.Until(() => _signIn.Calls.Count == 1);
        _signIn.Calls.ShouldBe([call]);
    }

    /// <summary>A second Enter, and not one that is held: the keyboard has gone on to the next button by then.</summary>
    [Fact]
    public async Task A_new_press_of_a_key_waits_as_a_pointers_does()
    {
        await ShowAsync(Row("reading"));
        _time.Advance(CardPointerGuard.Length - TimeSpan.FromMilliseconds(1));
        PressBy(ConnectionSignInButton.Cancel, isPointer: false);
        await _ui.RunAsync(() => _page.ChangeAsync(_page.See(Docs), (_, _) => Task.FromResult(ConnectionChange.Done), quiet: true));
        _signIn.Calls.ShouldBeEmpty();

        _time.Advance(TimeSpan.FromMilliseconds(1));
        PressBy(ConnectionSignInButton.Cancel, isPointer: false);

        await _ui.Until(() => _signIn.Calls.Count == 1);
        _signIn.Calls.ShouldBe(["cancel docs"]);
    }

    /// <summary>The keyboard goes from Sign in to Cancel, so a key still held would press that too.</summary>
    [Fact]
    public async Task A_held_key_does_not_go_on_to_the_next_button()
    {
        await ShowAsync(Row("reading"));
        _time.Advance(CardPointerGuard.Length);
        _keyboard.IsRepeat = true;
        PressBy(ConnectionSignInButton.Cancel, isPointer: false);

        _keyboard.IsRepeat = false;
        await _ui.RunAsync(() => _page.ChangeAsync(_page.See(Docs), (_, _) => Task.FromResult(ConnectionChange.Done), quiet: true));
        _signIn.Calls.ShouldBeEmpty();
        PressBy(ConnectionSignInButton.Cancel, isPointer: false);
        await _ui.Until(() => _signIn.Calls.Count == 1);
    }

    /// <summary>What only the sentences change holds back nothing.</summary>
    [Fact]
    public async Task The_wait_begins_again_only_when_the_buttons_change()
    {
        await ShowAsync(Row("reading"));
        _time.Advance(CardPointerGuard.Length);
        _keyboard.HoldsFrames = true;
        Tell(SignInRows.All["finishing"]);
        await _ui.Until(() => SignIn.Lines.Contains(SignInSentences.FinishingText));

        PressAsPointer(ConnectionSignInButton.Cancel);

        await _ui.Until(() => _signIn.Calls.Count == 1);
        _signIn.Calls.ShouldBe(["cancel docs"]);
    }

    private void PressAsPointer(ConnectionSignInButton button) => PressBy(button, isPointer: true);

    private void PressBy(ConnectionSignInButton button, bool isPointer) => _ui.Post(() =>
    {
        SignIn.PressBegan(button, isPointer);
        SignIn.Press(button);
    });

    // --- the keyboard and the screen reader

    [Fact]
    public async Task The_keyboard_is_moved_only_when_the_buttons_change()
    {
        await ShowAsync(Row("wants more"));
        _focus.Clear();

        Tell(SignInRows.All["wants more"] with { IsOnlyUntilClosed = true });
        await _ui.Until(() => SignIn.WarnsOfClosing);
        _focus.ShouldNotContain(ConnectionsFocus.SignInChanging);

        List<(ConnectionsFocus, bool CanCancel)> asked = [];
        _page.FocusAsked += (focus, _) => asked.Add((focus, SignIn.CanCancel));
        Tell(SignInRows.All["waiting"]);
        await _ui.Until(() => SignIn.CanCancel);

        // On GTK4 what is asked for happens at once: where the keyboard was is looked at before, and where it goes after.
        asked.ShouldBe([(ConnectionsFocus.SignInChanging, false), (ConnectionsFocus.SignInChanged, true)]);
    }

    /// <summary>The page never takes the keyboard from a dialog that is open.</summary>
    [Fact]
    public async Task No_focus_is_asked_for_on_the_page_once_the_dialog_is_there()
    {
        List<ConnectionsFocus> under = [];
        _page.FocusAsked += (focus, _) =>
        {
            if (_dialogs.Current is not null && focus != ConnectionsFocus.SignInChanging)
            {
                under.Add(focus);
            }
        };

        await AskedAsync(SignInRows.Question);
        await _ui.RunAsync(() => _page.ChangeAsync(_page.See(Docs), (_, _) => Task.FromResult(ConnectionChange.Done), quiet: true));

        _ui.Run(() => under.ToArray()).ShouldBeEmpty();
        _focus.ShouldContain(ConnectionsFocus.SignInChanged);
    }

    /// <summary>What had the keyboard before the dialog goes with the press: the keyboard is asked for once the engine was, and what changes after moves it on.</summary>
    [Theory]
    [InlineData(SignInDialog.CancelButton, "cancel docs")]
    [InlineData(SignInDialog.OpenButton, "open docs q1")]
    public async Task After_the_dialog_the_keyboard_is_asked_for_when_the_answer_has_been_given(int button, string call)
    {
        await AskedAsync(SignInRows.Question);
        TaskCompletionSource<string> asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _page.FocusAsked += (focus, _) =>
        {
            if (focus == ConnectionsFocus.SignIn)
            {
                asked.TrySetResult(_signIn.Calls[^1]);
            }
        };

        _ui.Post(() => _dialogs.Choose(button));

        (await asked.Task.WaitAsync(TestContext.Current.CancellationToken)).ShouldBe(call);
    }

    [Fact]
    public async Task What_changes_is_said_once_with_all_that_stands_there()
    {
        await ShowAsync(Row("waiting"));
        _said.Clear();

        Tell(SignInRows.All["ended"]);
        await _ui.Until(() => SignIn.CanSignIn);
        Tell(SignInRows.All["ended"]);

        _said.Single().ShouldStartWith("docs: Sign in needed. This server wants you to sign in. A made-up reason why it ended.");
    }

    /// <summary>No button comes or goes, and the state's word is the same: what is said is new all the same.</summary>
    [Fact]
    public async Task A_new_sentence_is_said_also_when_nothing_else_changes()
    {
        await ShowAsync(Row("signed in"));
        _said.Clear();

        Tell(SignInRows.All["signed in"] with { IsOnlyUntilClosed = true });
        await _ui.Until(() => SignIn.WarnsOfClosing);

        _said.Single().ShouldEndWith("Saffron couldn't make sure that this access is kept. When it closes, you have to sign in again.");
    }

    /// <summary>An engine that takes its time over a Cancel or a Sign out; nothing else is asked for.</summary>
    private sealed class HeldSignIn : IConnectionSignIn
    {
        public TaskCompletionSource<CancellationToken> Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int SignOuts { get; private set; }

        public TaskCompletionSource<ConnectionChange> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<ConnectionChange> SignOutAsync(ConnectionRef connection, CancellationToken cancellationToken)
        {
            SignOuts++;
            Asked.TrySetResult(cancellationToken);
            return Answer.Task;
        }

        public Task<ConnectionChange> StartAsync(ConnectionRef connection, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ConnectionChange> OpenBrowserAsync(ConnectionRef connection, string question, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ConnectionChange> CancelAsync(ConnectionRef connection, CancellationToken cancellationToken) => SignOutAsync(connection, cancellationToken);

        public Task<ConnectionChange> SetClientIdAsync(ConnectionRef connection, string question, string clientId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
