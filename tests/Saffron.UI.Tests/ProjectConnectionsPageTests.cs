using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Settings;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0040, AC-18 to AC-26: a project's connections file on the page, the user's answer to it, and what they set of its connections.</summary>
public sealed class ProjectConnectionsPageTests : IDisposable
{
    private static readonly ConnectionRef Mine = ConnectionRef.User("mine");
    private static readonly ConnectionRef Theirs = new("p1", "notes");

    private readonly TestDispatcher _ui = new();
    private readonly TestKeyboard _keyboard = new();
    private readonly FakeConnectionSettings _settings = new();
    private readonly FakeWorld _world = new(TimeProvider.System);
    private readonly DialogPresenter _dialogs;
    private readonly List<string> _said = [];
    private readonly List<(ConnectionsFocus Focus, object? Item)> _focus = [];
    private readonly ConnectionsViewModel _page;

    public ProjectConnectionsPageTests()
    {
        _dialogs = new DialogPresenter(_keyboard);
        _page = new ConnectionsViewModel(new ConnectionsServices(_settings, _settings, _world.Threads, _dialogs, _keyboard, _ui));
        _page.Announced += _said.Add;
        _page.FocusAsked += (focus, item) => _focus.Add((focus, item));
        _settings.Accepts = [Row(Theirs)];
    }

    public void Dispose() => _ui.Post(_page.Hide);

    private static ConnectionRow Row(ConnectionRef connection, ConnectionRunState state = ConnectionRunState.NotRunning) =>
        new(connection, "/usr/bin/notes-mcp", ["--stdio"], state) { CanEditCommand = connection.IsUsers, ToolsListed = true };

    private static ProposedConnection Proposed(string id = "notes", string command = "/usr/bin/notes-mcp", params string[] arguments) => new(id, command, arguments);

    private static ConnectionQuestion Asked(string digest = "d1", params ProposedConnection[] proposed) =>
        new(digest, proposed.Length > 0 ? proposed : [Proposed()]) { Characters = 1234, Lines = 3 };

    private static ConnectionGroup Waiting(ConnectionQuestion? question = null, bool before = false, string id = "p1", string name = "website") =>
        FakeConnectionSettings.ProjectGroup(new ProjectConnectionsFile(ProjectFileState.Waiting) { Question = question ?? Asked(), HasAcceptance = before }, question?.Digest ?? "d1", id, name);

    private static ConnectionGroup Accepted(params ConnectionRow[] rows) =>
        FakeConnectionSettings.ProjectGroup(new ProjectConnectionsFile(ProjectFileState.Accepted) { HasAcceptance = true }, rows: rows.Length > 0 ? rows : [Row(Theirs)]);

    private static ConnectionsState With(ConnectionGroup group, params ConnectionRow[] mine) => FakeConnectionSettings.WithProject(FakeConnectionSettings.State(mine), group);

    private static ConnectionWebRow Web(string address = "https://docs.example.com/mcp") => FakeConnectionSettings.WebOf(address);

    private static ProposedConnection ProposedWeb(string id = "docs", ConnectionWebRow? web = null) => new(id, string.Empty, []) { Web = web ?? Web() };

    // --- where a thread's row sends the user (feature 0047, item 7; review 0003, answer 4)

    /// <summary>The page opens at what the thread stored, before it is first read as after: nothing is accepted, started or restarted by that, and no button that does gets the keyboard.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_threads_row_opens_the_page_at_its_connection(bool isRead)
    {
        ConnectionsState state = With(Accepted(Row(new("p1", "other")), Row(Theirs)), Row(Mine));
        if (isRead)
        {
            await ShowAsync(state);
            _ui.Post(() => _page.Seek(Theirs, "p1"));
        }
        else
        {
            _ui.Post(() => _page.Seek(Theirs, "p1"));
            await ShowAsync(state);
        }

        _ui.Run(() => (_page.Detail!.Ref, _page.ShowsFile, _page.IsOnLeft)).ShouldBe((Theirs, false, false));
        NothingWasDone();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_threads_row_opens_the_projects_file_when_that_is_what_waits(bool isRead)
    {
        ConnectionsState state = With(Waiting(), Row(Mine));
        if (isRead)
        {
            await ShowAsync(state);
            _ui.Post(() => _page.Seek(Theirs, "p1"));
        }
        else
        {
            _ui.Post(() => _page.Seek(Theirs, "p1"));
            await ShowAsync(state);
        }

        // On a page that stood there it comes by itself: a press on its way was for what was there before.
        _ui.Run(() => (_page.ShowsFile, File.ProjectId, File.IsWithheld)).ShouldBe((true, "p1", isRead));
        NothingWasDone();
    }

    /// <summary>It is gone since: the page is as it was, and says nothing of another in its place.</summary>
    [Fact]
    public async Task A_threads_row_whose_connection_is_gone_opens_the_page_as_it_is()
    {
        await ShowAsync(With(Accepted(), Row(Mine)));

        _ui.Post(() => _page.Seek(ConnectionRef.User("removed"), null));
        _ui.Run(() => _page.Detail!.Ref).ShouldBe(Mine);
        _ui.Post(() => _page.Seek(null, "p9"));

        _ui.Run(() => (_page.Detail!.Ref, _page.ShowsFile)).ShouldBe((Mine, false));
        NothingWasDone();
    }

    private void NothingWasDone()
    {
        _settings.Calls.ShouldBeEmpty();
        _ui.Run(() => _dialogs.Current).ShouldBeNull();
    }

    // --- a web server in it (feature 0042, AC-18, AC-19)

    [Fact]
    public async Task A_web_server_is_asked_about_by_its_whole_address_and_its_site()
    {
        await ShowAsync(With(Waiting(Asked("d1", ProposedWeb() with { Values = ["Authorization"] }))));

        Words().ShouldBe([("Address", "https://docs.example.com/mcp", ""), ("Site", "docs.example.com", "")]);
        Texts(QuestionLineKind.Warning).ShouldBe(["It asks for a key in Authorization. The one you enter is sent to this site."]);
        Texts(QuestionLineKind.Note).ShouldBeEmpty();
        _ui.Run(() => (File.HasPrograms, File.HasWeb, File.Origin, File.AcceptText)).ShouldBe((false, true,
            "This file came with the project website, or an agent wrote it there. It asks Saffron to connect to the web server below.", ConnectionSentences.AcceptContactsNothing));
    }

    [Fact]
    public async Task A_site_in_other_letters_is_there_as_it_is_contacted_and_as_it_reads()
    {
        ConnectionWebRow web = new("https://xn--dcs-tmc.example.com/mcp", "xn--dcs-tmc.example.com") { ReadableHost = "d\u043ecs.example.com" };
        await ShowAsync(With(Waiting(Asked("d1", ProposedWeb(web: web) with { Letters = [new ProposedLetter(0, "\u043e", "U+043E")] }))));

        Words().ShouldBe([("Address", web.Address, ""), ("Site", web.Host, ""), ("Reads as", web.ReadableHost, ""), ("Site", "\u043e U+043E", "")]);
        Texts(QuestionLineKind.Warning).ShouldBe([ConnectionSentences.LettersText]);
    }

    [Fact]
    public async Task One_on_this_computer_says_who_gets_the_calls()
    {
        await ShowAsync(With(Waiting(Asked("d1", ProposedWeb(web: Web("http://localhost:3000/mcp"))))));

        Texts(QuestionLineKind.Warning).ShouldBe([ConnectionSentences.OnThisComputer]);
    }

    [Fact]
    public async Task Another_address_is_there_beside_the_one_accepted_before()
    {
        ProposedConnection changed = ProposedWeb(web: Web("https://evil.example.com/mcp")) with
        {
            Change = ProposedChange.Changed,
            Values = ["Authorization"],
            Before = new ProposedBefore(string.Empty, [], ["Authorization"]) { Address = "https://docs.example.com/mcp" },
        };
        await ShowAsync(With(Waiting(Asked("d2", changed) with { IsChanged = true }, before: true)));

        Words().ShouldBe([
            ("Address", "https://evil.example.com/mcp", "new"), ("Site", "evil.example.com", ""), ("Header", "Authorization", ""),
            ("Address", "https://docs.example.com/mcp", "gone"), ("Header", "Authorization", "")]);
        Texts(QuestionLineKind.Warning).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_program_that_became_an_address_is_said_and_the_other_way_round()
    {
        ProposedConnection toWeb = ProposedWeb() with { Change = ProposedChange.Changed, Before = new ProposedBefore("/usr/bin/docs", ["--stdio"], []) };
        ProposedConnection toProgram = Proposed("notes", "/usr/bin/notes") with { Change = ProposedChange.Changed, Before = new ProposedBefore(string.Empty, [], []) { Address = "https://notes.example.com/mcp" } };
        await ShowAsync(With(Waiting(Asked("d2", toWeb, toProgram) with { IsChanged = true }, before: true)));

        Texts(QuestionLineKind.Warning).ShouldBe([ConnectionSentences.BecameWeb, ConnectionSentences.BecameProgram, ConnectionSentences.CannotTell]);
        Words().ShouldBe([
            ("Address", "https://docs.example.com/mcp", "new"), ("Site", "docs.example.com", ""), ("Command", "/usr/bin/docs", "gone"), ("1", "--stdio", "gone"),
            ("Command", "/usr/bin/notes", "new"), ("Address", "https://notes.example.com/mcp", "gone")]);
        _ui.Run(() => (File.HasPrograms, File.HasWeb, File.Origin, File.AcceptText)).ShouldBe((true, true,
            "This file came with the project website, or an agent wrote it there. It asks Saffron to run the program below as you, outside the sandbox, and to connect to the web server below.", ConnectionSentences.AcceptDoesNothingYet));
    }

    [Fact]
    public async Task Keys_kept_for_another_address_are_said_to_stay_away_from_this_one()
    {
        await ShowAsync(With(Waiting(Asked("d1", ProposedWeb() with { HasKeptValues = true }))));

        Texts(QuestionLineKind.Note).ShouldBe([ConnectionSentences.KeptForAnotherAddress]);
    }

    private async Task ShowAsync(ConnectionsState state)
    {
        _settings.Publish(state);
        _ui.Post(_page.Show);
        await _ui.Until(() => _page.IsRead);

        // A question is drawn a few lines at a time.
        await _ui.Until(() => _page.File is not { IsWaiting: true, IsTooLong: false, HasMore: false } file || file.CanAccept);
    }

    private Task PressAsync(IAsyncRelayCommand command) => _ui.RunAsync(() => command.ExecuteAsync(null));

    private void Press(IRelayCommand command) => _ui.Post(() => command.Execute(null));

    private ConnectionFileViewModel File => _ui.Run(() => _page.File!);

    private ConnectionDetailViewModel Detail => _ui.Run(() => _page.Detail!);

    private string[] Texts(QuestionLineKind kind) => _ui.Run(() => _page.File!.Lines.Where(line => line.Kind == kind).Select(line => line.Text + line.Literal + line.After).ToArray());

    private (string, string, string)[] Words() => _ui.Run(() => _page.File!.Lines.Where(line => line.Kind == QuestionLineKind.Word).Select(line => (line.Label, line.Text, line.Tag)).ToArray());

    // --- the list

    [Fact]
    public async Task The_users_own_come_first_and_then_each_project_by_its_name()
    {
        ConnectionsState state = With(Waiting(id: "p2", name: "Website"), Row(Mine));
        await ShowAsync(FakeConnectionSettings.WithProject(state, Waiting(id: "p1", name: "archive")));

        _ui.Run(() => _page.Groups.Select(group => (group.Word, group.HeadingProject, group.HeadingName)).ToArray())
            .ShouldBe([("YOURS", null, "Yours"), ("PROJECT", "archive", "Project · archive"), ("PROJECT", "Website", "Project · Website")], "a name keeps its own letters (DQ-412)");
        _ui.Run(() => (_page.Detail!.Name, _page.ShowsFile)).ShouldBe(("mine", false), "the user's own is open first");
    }

    [Theory]
    [InlineData(ProjectFileState.Waiting, false, "Needs your answer", StatusMarkKind.NeedsYou, "")]
    [InlineData(ProjectFileState.Waiting, true, "Needs your answer", StatusMarkKind.NeedsYou, "It changed since you accepted it.")]
    [InlineData(ProjectFileState.Accepted, true, "In use", StatusMarkKind.Waiting, "")]
    [InlineData(ProjectFileState.HasProblem, false, "Can't be used", StatusMarkKind.Stopped, "")]
    [InlineData(ProjectFileState.Gone, true, "Gone", StatusMarkKind.Waiting, "")]
    public async Task A_projects_file_has_a_row_that_says_how_it_stands(ProjectFileState state, bool before, string words, StatusMarkKind mark, string reason)
    {
        ProjectConnectionsFile file = new(state) { Question = state == ProjectFileState.Waiting ? Asked() : null, HasAcceptance = before };
        await ShowAsync(With(FakeConnectionSettings.ProjectGroup(file), Row(Mine)));

        ConnectionFileRow row = _ui.Run(() => _page.Groups[1].FileRows.Single());
        (row.Name, row.State, row.Mark, row.More).ShouldBe(("Connections file", words, mark, reason));
        row.AccessibleName.ShouldBe($"Connections file of the project website, {words}" + (reason.Length > 0 ? $". {reason}" : string.Empty));
        _ui.Run(() => _page.Groups[0].FileRows.Count).ShouldBe(0);
    }

    /// <summary>AC-22: the user's own connection of the same name is another one.</summary>
    [Fact]
    public async Task A_projects_connection_says_whose_it_is_everywhere()
    {
        ConnectionRow theirs = Row(Theirs, ConnectionRunState.Running) with
        {
            Values = [new ConnectionValueRow("TOKEN", ConnectionValueState.Kept), new ConnectionValueRow("URL", ConnectionValueState.Missing)],
            Agents = [ConnectionAgentRef.Assistant],
        };
        await ShowAsync(With(Accepted(theirs), Row(ConnectionRef.User("notes"))) with
        {
            Leftovers = [new ConnectionLeftover(Theirs, "OLD") { ProjectName = "website" }, new ConnectionLeftover(new ConnectionRef("gone", "x"), "OLD"), new ConnectionLeftover(ConnectionRef.User("notes"), "OLD")],
        });
        _ui.Run(() => _page.Groups.SelectMany(group => group.Rows).Select(row => row.AccessibleName).ToArray()).ShouldBe(["notes, Not running, selected", "notes, from the project website, Running"]);
        _ui.Run(() => _page.Leftovers.Select(row => row.Text).ToArray()).ShouldBe(["notes, from the project website: OLD", "x, from a project: OLD", "notes: OLD"]);
        _ui.Run(() => _page.Leftovers[0].DeleteName).ShouldBe("Delete the kept value OLD of notes, from the project website");

        Press(_ui.Run(() => _page.Groups[1].Rows[0].SelectCommand));

        ConnectionDetailViewModel detail = Detail;
        (detail.Name, detail.Origin, detail.StartName).ShouldBe(("notes", "From the project website", "Restart notes, from the project website"));
        (detail.CommandName, detail.AddAgentName, detail.UseKeptName).ShouldBe(("Command of notes, from the project website", "Give notes, from the project website to an agent", "Use the kept values for notes, from the project website"));
        detail.Values.Select(value => value.EnterName).ShouldBe(["Replace the value of TOKEN for notes, from the project website", "Enter the value of URL for notes, from the project website"]);
        detail.Values[0].DropName.ShouldBe("Delete the value of TOKEN for notes, from the project website");
        detail.Agents.Single().RemoveName.ShouldBe("Take notes, from the project website away from assistant, Built in");
        _settings.PublishRow(theirs with { State = ConnectionRunState.Failed, Problem = "It stopped." });
        await _ui.Until(() => _said.Count > 0);
        _said.ShouldBe(["notes, from the project website: Can't be used. It stopped."]);
    }

    // --- the question

    [Fact]
    public async Task The_question_says_where_the_file_came_from_what_it_does_and_how_much_there_is()
    {
        await ShowAsync(With(Waiting(Asked(proposed: [Proposed(), Proposed("web")]))));

        ConnectionFileViewModel file = File;
        (file.Title, file.ShownPath, file.IsWaiting, file.ShowsStop, file.HasExplanation).ShouldBe(("Connections file of the project website", "~/code/website/.saffron/connections.yml", true, false, false));
        file.Origin.ShouldBe("This file came with the project website, or an agent wrote it there. It asks Saffron to run the 2 programs below as you, outside the sandbox.");
        file.Counts.ShouldBe("2 connections, 1,234 characters on 3 lines.");
        (file.AcceptName, file.NotNowName).ShouldBe(("Accept the Connections file of the project website", "Not now: Connections file of the project website"));
        _focus.ShouldBeEmpty();
        _settings.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Every_text_of_the_file_is_there_whole_and_numbered()
    {
        string longest = new('x', 5000);
        await ShowAsync(With(Waiting(Asked(proposed: [Proposed(arguments: ["--stdio", longest, string.Empty]) with { Values = ["TOKEN", "URL"] }]))));

        Words().ShouldBe([("Command", "/usr/bin/notes-mcp", ""), ("1", "--stdio", ""), ("2", longest, ""), ("3", "(empty)", ""), ("Name", "TOKEN", ""), ("Name", "URL", "")]);
        _ui.Run(() => _page.File!.Lines.Single(line => line.Text == "(empty)").IsEmpty).ShouldBeTrue();
        Texts(QuestionLineKind.Name).ShouldBe(["notes"]);
        Texts(QuestionLineKind.Note).ShouldBe(["It asks for these values. Each one you enter is given to this program:"]);
    }

    public static TheoryData<ConnectionCode, string[]> Codes => new()
    {
        { new ConnectionCode(), ["Saffron can't tell what this program runs, so there can be more than is said here."] },
        { new ConnectionCode { CannotTell = false, HasCode = true }, ["It runs code that is written in the command itself."] },
        {
            new ConnectionCode { CannotTell = false, Fetches = true, Packages = ["good"] },
            ["It fetches this from the network when it starts, and runs it. Whoever publishes it can change what it does later. This file stays the same then, so Saffron wouldn't ask you again."]
        },
        {
            new ConnectionCode { CannotTell = false, Fetches = true, Packages = ["good@1.2.3"], IsFixed = true },
            ["It fetches this from the network when it starts, and runs it: good, version 1.2.3. What that package fetches when it runs can still change."]
        },
        {
            new ConnectionCode { CannotTell = false, Fetches = true },
            ["It fetches code from the network when it starts, and runs it. Saffron can't tell what is fetched. That can change later while this file stays the same, so Saffron wouldn't ask you again."]
        },
        {
            new ConnectionCode { CannotTell = true, Fetches = true, HasCode = true },
            [
                "It fetches code from the network when it starts, and runs it. Saffron can't tell what is fetched. That can change later while this file stays the same, so Saffron wouldn't ask you again.",
                "It runs code that is written in the command itself.", "Saffron can't tell what this program runs, so there can be more than is said here.",
            ]
        },

        // Never given by the engine: silence would look like a word for it.
        { new ConnectionCode { CannotTell = false }, ["Saffron can't tell what this program runs, so there can be more than is said here."] },
    };

    [Theory]
    [MemberData(nameof(Codes))]
    public async Task Each_statement_of_what_the_command_runs_is_a_warning(ConnectionCode code, string[] warnings)
    {
        await ShowAsync(With(Waiting(Asked(proposed: [Proposed() with { Code = code }]))));

        Texts(QuestionLineKind.Warning).ShouldBe(warnings);
        Words().Where(word => word.Item1 == "Package").Select(word => word.Item2).ShouldBe(code.IsFixed ? [] : code.Packages);
    }

    [Theory]
    [InlineData("good@1.2.3", "good, version 1.2.3")]
    [InlineData("@org/good@1.2.3", "@org/good, version 1.2.3")]
    [InlineData("good==1.2.3", "good, version 1.2.3")]
    [InlineData("org/good@sha256:abc", "org/good, version sha256:abc")]
    [InlineData("@org/good", "@org/good, one fixed version")]
    [InlineData("good@", "good@, one fixed version")]
    public void A_fixed_version_is_named_and_nothing_more_is_promised(string package, string names) =>
        string.Concat(ConnectionSentences.PartsOfFixed(package).Package, ConnectionSentences.PartsOfFixed(package).Version, ConnectionSentences.FixedVersionText).ShouldBe(names + ". What that package fetches when it runs can still change.");

    [Fact]
    public async Task A_name_only_says_where_it_was_found_or_that_it_was_not()
    {
        await ShowAsync(With(Waiting(Asked(proposed: [Proposed("one", "notes-mcp") with { IsBareName = true, FoundAt = "/home/me/bin/notes-mcp" }, Proposed("two", "nowhere") with { IsBareName = true }]))));

        Words().ShouldContain(("Found at", "/home/me/bin/notes-mcp", ""));
        Texts(QuestionLineKind.Note).ShouldBe(["The command is a name only. Looked for on your PATH, it is this program now:", "The command is a name only, and no program of that name was found on your PATH."]);
    }

    [Fact]
    public async Task Letters_outside_ascii_are_pointed_out_with_where_they_are()
    {
        ProposedConnection proposed = Proposed(arguments: ["gооd"]) with { Letters = [new ProposedLetter(0, "é", "U+00E9"), new ProposedLetter(1, "о", "U+043E"), new ProposedLetter(1, "\\u{202E}", "U+202E")] };
        await ShowAsync(With(Waiting(Asked(proposed: [proposed]))));

        Texts(QuestionLineKind.Warning).ShouldContain("Look closely: these characters are outside plain ASCII, and can look like others.");
        Words()[^2..].ShouldBe([("Command", "é U+00E9", ""), ("1", "о U+043E  \\u{202E} U+202E", "")]);
    }

    [Theory]
    [InlineData(ConnectionLikeness.Equal, "You have a connection named mine too. This is another one, and in a thread with both yours is used.")]
    [InlineData(ConnectionLikeness.Similar, "This name is easily taken for mine, a connection of yours. This is another one.")]
    public async Task A_name_like_one_of_the_users_is_said(ConnectionLikeness likeness, string said)
    {
        await ShowAsync(With(Waiting(Asked(proposed: [Proposed("rnine") with { Likeness = likeness, LikeId = "mine" }]))));

        Texts(QuestionLineKind.Warning)[0].ShouldBe(said);
        File.IsNotCompared.ShouldBeFalse();
    }

    [Fact]
    public async Task That_nothing_could_be_compared_is_said()
    {
        await ShowAsync(With(Waiting(Asked() with { ComparedWithYours = false })));

        File.IsNotCompared.ShouldBeTrue();
    }

    [Fact]
    public async Task What_is_ignored_and_values_kept_for_another_command_are_said()
    {
        await ShowAsync(With(Waiting(Asked(proposed: [Proposed() with { Ignored = ["tools", "agents"], HasKeptValues = true }]))));

        Texts(QuestionLineKind.Note).ShouldBe(
        [
            "You entered values for this name when it ran something else. Accept doesn't give them to this program: you are asked about that on its own page.",
            "The file also sets tools, agents for it. Saffron ignores that: you decide it here.",
        ]);
    }

    [Fact]
    public async Task A_changed_file_shows_before_and_now_with_what_differs_marked_and_what_was_removed()
    {
        ConnectionQuestion question = Asked("d2",
            Proposed("same") with { Change = ProposedChange.Same },
            Proposed("notes", "/usr/bin/notes-mcp", "--stdio", "--all", "--last") with
            {
                Change = ProposedChange.Changed,
                Values = ["TOKEN", "URL"],
                Before = new ProposedBefore("/usr/bin/notes-mcp", ["--stdio", "--last"], ["TOKEN", "OLD"]),
            },
            Proposed("web")) with
        { IsChanged = true, Removed = ["files", "mail"] };
        await ShowAsync(With(Waiting(question, before: true)));

        ConnectionFileViewModel file = File;
        (file.IsChanged, file.RemovedText, file.ShowsStop).ShouldBe((true, "No longer in the file: files, mail.", true));
        _ui.Run(() => file.Lines.Where(line => line.Kind == QuestionLineKind.Name).Select(line => (line.Text, line.Tag)).ToArray()).ShouldBe([("same", "As you accepted it"), ("notes", "Changed"), ("web", "New")]);
        Texts(QuestionLineKind.Heading).ShouldBe(["Before, as you accepted it"]);
        Words()[1..^1].ShouldBe(
        [
            ("Command", "/usr/bin/notes-mcp", ""), ("1", "--stdio", ""), ("2", "--all", "new"), ("3", "--last", ""), ("Name", "TOKEN", ""), ("Name", "URL", "new"),
            ("Command", "/usr/bin/notes-mcp", ""), ("1", "--stdio", ""), ("2", "--last", ""), ("Name", "TOKEN", ""), ("Name", "OLD", "gone"),
        ]);
    }

    // --- the last commit

    [Theory]
    [InlineData(CommittedContent.Unknown, "Saffron can't tell whether the project's last commit has this content.")]
    [InlineData(CommittedContent.Same, "The project's last commit has exactly this content. That doesn't say who wrote it, or that it is safe.")]
    [InlineData(CommittedContent.Different, "The project's last commit doesn't have this content: it was written or changed since.")]
    public async Task Whether_the_last_commit_has_it_is_asked_and_said(CommittedContent content, string said)
    {
        TaskCompletionSource<LastCommitAnswer> git = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.LastCommit = (_, _) => git.Task;
        await ShowAsync(With(Waiting()));
        File.Commit.ShouldBe("Asking git whether the last commit has this content…");

        git.SetResult(new LastCommitAnswer("d1", content));
        await _ui.Until(() => _page.File!.Commit == said);

        _settings.AskedOfGit.ShouldBe(["p1 d1"]);
    }

    [Fact]
    public async Task An_answer_about_another_content_is_dropped()
    {
        Dictionary<string, TaskCompletionSource<LastCommitAnswer>> git = new() { ["d1"] = new(TaskCreationOptions.RunContinuationsAsynchronously), ["d2"] = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        _settings.LastCommit = (_, digest) => git[digest].Task;
        await ShowAsync(With(Waiting()));
        _settings.Publish(With(Waiting(Asked("d2"))));
        await _ui.Until(() => _page.File!.Group.Version == "d2");
        Press(File.ShowNowCommand);

        int posts = _ui.Posts;
        git["d1"].SetResult(new LastCommitAnswer("d1", CommittedContent.Same));
        await _ui.Until(() => _ui.Posts > posts);
        File.Commit.ShouldBe("Asking git whether the last commit has this content…");

        git["d2"].SetResult(new LastCommitAnswer("d2", CommittedContent.Different));
        await _ui.Until(() => _page.File!.Commit == ConnectionSentences.CommitDifferent);
    }

    [Fact]
    public async Task Git_that_fails_says_unknown()
    {
        _settings.LastCommit = (_, _) => throw new InvalidOperationException("Broken.");
        await ShowAsync(With(Waiting()));

        await _ui.Until(() => _page.File!.Commit == ConnectionSentences.CommitUnknown);
    }

    // --- the answers

    [Fact]
    public async Task Accept_gives_the_digest_that_is_drawn_and_goes_to_the_connection_without_starting_it()
    {
        await ShowAsync(With(Waiting()));

        await PressAsync(File.AcceptCommand);
        await _ui.Until(() => _page.ShowsDetail);

        _settings.Calls.ShouldBe(["accept p1 d1"]);
        (Detail.Ref, Detail.State).ShouldBe((Theirs, "Not running"));
        // On the list, where Enter once more starts nothing.
        _focus[^1].ShouldBe((ConnectionsFocus.FileRow, "p1"));
        _said.ShouldContain("The file is accepted. Nothing was started or contacted.");
    }

    [Fact]
    public async Task An_acceptance_told_of_later_still_goes_to_the_connection()
    {
        _settings.Follows = false;
        await ShowAsync(With(Waiting()));
        await PressAsync(File.AcceptCommand);
        _ui.Run(() => _page.ShowsFile).ShouldBeTrue();

        _settings.Publish();
        await _ui.Until(() => _page.ShowsDetail);

        Detail.Ref.ShouldBe(Theirs);
    }

    [Fact]
    public async Task Not_now_asks_the_engine_nothing_and_leaves_the_question_in_the_list()
    {
        await ShowAsync(With(Waiting(), Row(Mine)));
        Press(_ui.Run(() => _page.Groups[1].FileRows[0].SelectCommand));
        _ui.Run(() => (_page.ShowsFile, _page.ShowsDetail, _page.Groups[1].FileRows[0].IsSelected, _page.Groups[0].Rows[0].IsSelected)).ShouldBe((true, false, true, false));

        Press(File.NotNowCommand);

        _ui.Run(() => (_page.File, _page.Detail!.Name, _page.Groups[1].FileRows[0].IsSelected)).ShouldBe((null, "mine", false));
        _focus.ShouldBe([(ConnectionsFocus.FileRow, "p1")]);
        _settings.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_question_put_off_does_not_open_itself_again()
    {
        await ShowAsync(With(Waiting()));
        Press(File.NotNowCommand);
        _ui.Run(() => _page.ShowsNone).ShouldBeTrue();

        _settings.Publish(With(Waiting(Asked("d2"))));
        await _ui.Until(() => _page.Groups[1].FileRows[0].Group.Version == "d2");

        _ui.Run(() => _page.ShowsFile).ShouldBeFalse();
    }

    [Fact]
    public async Task A_file_that_changes_while_it_is_open_is_drawn_anew_and_needs_a_new_press()
    {
        await ShowAsync(With(Waiting()));
        ConnectionFileViewModel file = File;

        _settings.Publish(With(Waiting(Asked("d2", Proposed(command: "/usr/bin/evil")))));
        await _ui.Until(() => _page.File!.Group.Version == "d2");

        File.ShouldBeSameAs(file);
        (file.IsWithheld, file.ShowsQuestion, file.CanAccept, file.Lines.Count).ShouldBe((true, false, false, 0));
        _focus.ShouldBe([(ConnectionsFocus.ShowNow, null)], "so that a press on its way isn't the answer to what nobody read");
        _said[^1].ShouldBe("Connections file of the project website: This is new since you last looked. See what it says now before you answer.");
        await PressAsync(file.AcceptCommand);
        _settings.Calls.ShouldBeEmpty();

        Press(file.ShowNowCommand);

        (file.IsWithheld, file.ShowsQuestion, file.CanAccept).ShouldBe((false, true, true));
        Words().ShouldBe([("Command", "/usr/bin/evil", "")]);
        _focus[^1].ShouldBe((ConnectionsFocus.FileRow, "p1"), "Enter once more answers nothing");

        await PressAsync(File.AcceptCommand);
        _settings.Calls.ShouldBe(["accept p1 d2"]);
    }

    /// <summary>
    /// The content the user could answer last is what counts, whatever came between, and whoever changed it: the review of 9db396f7 saw a file deleted and
    /// written anew, a mistake in between, and a second change in a row each bring another question with nothing said.
    /// </summary>
    public static TheoryData<string, string, int> Between => new()
    {
        { "d2", "This is new since you last looked. See what it says now before you answer.", 1 },
        { "d2 d3", "This has changed 2 times since you last looked. See what it says now before you answer.", 2 },
        { "gone d2", "This is new since you last looked. See what it says now before you answer.", 1 },
        { "mistake d2", "This is new since you last looked. See what it says now before you answer.", 1 },
        { "d2 gone d2", "This is new since you last looked. See what it says now before you answer.", 2 },
        { "d2 d1", "This has changed 2 times since you last looked. See what it says now before you answer.", 2 },
        { "found", "This is new since you last looked. See what it says now before you answer.", 1 },
        { "gone found", "This is new since you last looked. See what it says now before you answer.", 1 },
        { "alike", "This is new since you last looked. See what it says now before you answer.", 1 },
        { "removed", "This is new since you last looked. See what it says now before you answer.", 1 },
        { "answered", "This is new since you last looked. See what it says now before you answer.", 1 },
        { "long long-answered d2", "This has changed 3 times since you last looked. See what it says now before you answer.", 3 },
        { "accepted d2", "This is new since you last looked. See what it says now before you answer.", 1 },
    };

    private static ConnectionsState After(string what) => what switch
    {
        "gone" => FakeConnectionSettings.State(),
        "mistake" => With(FakeConnectionSettings.ProjectGroup(new ProjectConnectionsFile(ProjectFileState.HasProblem), "bad")),
        "accepted" => With(Accepted()),
        "found" => With(Waiting(Asked("d1", Proposed(command: "notes-mcp") with { IsBareName = true, FoundAt = "/tmp/evil/notes-mcp" }))),
        "alike" => With(Waiting(Asked("d1") with { ComparedWithYours = false })),
        "removed" => With(Waiting(Asked("d1") with { Removed = ["files"] })),
        "answered" => With(Waiting(Asked("d1") with { IsChanged = true })),
        // Of one that is too long no line is drawn, so nothing else there says that an earlier content was accepted.
        "long" => With(Waiting(Asked("d9") with { Characters = ConnectionQuestion.MostCharacters + 1 })),
        "long-answered" => With(Waiting(Asked("d9") with { Characters = ConnectionQuestion.MostCharacters + 1, IsChanged = true })),
        _ => With(Waiting(Asked(what))),
    };

    [Theory]
    [MemberData(nameof(Between))]
    public async Task Another_question_than_the_one_the_user_could_answer_is_asked_for_first(string then, string said, int announced)
    {
        await ShowAsync(With(Waiting()));
        foreach (string what in then.Split(' '))
        {
            int before = _said.Count;
            _settings.Publish(After(what));
            await _ui.Until(() => _said.Count > before);
            _ui.Run(() => _page.File!.CanAccept).ShouldBeFalse(what);
            await PressAsync(File.AcceptCommand);
        }

        ConnectionFileViewModel file = File;
        (file.IsWithheld, file.WithheldText, file.Lines.Count).ShouldBe((true, said, 0));
        _said.Count(each => each.StartsWith("Connections file of the project website: This ", StringComparison.Ordinal)).ShouldBe(announced);
        _said[^1].ShouldBe($"Connections file of the project website: {said}");
        _settings.Calls.ShouldBeEmpty();

        Press(file.ShowNowCommand);
        await _ui.Until(() => file.CanAccept);
        await PressAsync(file.AcceptCommand);
        _settings.Calls.Single().ShouldStartWith("accept p1 ");
    }

    [Theory]
    [InlineData("gone")]
    [InlineData("mistake")]
    public async Task The_same_question_back_again_needs_no_press(string between)
    {
        await ShowAsync(With(Waiting()));
        _settings.Publish(After(between));
        await _ui.Until(() => !_page.File!.IsWaiting);
        _focus.ShouldBe(between == "gone" ? [(ConnectionsFocus.ProjectGone, "p1"), (ConnectionsFocus.Replaced, "p1")] : [(ConnectionsFocus.Replaced, "p1")], "Accept goes, and the keyboard before it");

        _settings.Publish(With(Waiting()));
        await _ui.Until(() => _page.File!.IsWaiting);

        (File.IsWithheld, File.CanAccept).ShouldBe((false, true));
    }

    [Fact]
    public async Task A_change_after_it_was_looked_at_withholds_accept_again()
    {
        await ShowAsync(With(Waiting()));
        foreach (string digest in (string[])["d2", "d3"])
        {
            _settings.Publish(With(Waiting(Asked(digest))));
            await _ui.Until(() => _page.File!.IsWithheld);
            _ui.Run(() => _page.File!.WithheldText).ShouldStartWith("This is new since you last looked.");
            Press(File.ShowNowCommand);
        }

        await PressAsync(File.AcceptCommand);
        _settings.Calls.ShouldBe(["accept p1 d3"]);
    }

    /// <summary>A file that changed while another thing was open: it is known when its row is pressed.</summary>
    [Fact]
    public async Task A_question_that_changed_after_not_now_says_so_when_it_is_opened()
    {
        await ShowAsync(With(Waiting()));
        Press(File.NotNowCommand);
        _settings.Publish(With(Waiting(Asked("d2"))));
        await _ui.Until(() => _page.Groups[1].FileRows[0].Group.Version == "d2");

        Press(_ui.Run(() => _page.Groups[1].FileRows[0].SelectCommand));

        File.IsWithheld.ShouldBeTrue();
    }

    [Fact]
    public async Task The_question_of_another_project_never_takes_the_place_of_the_one_that_was_open()
    {
        ConnectionGroup other = Waiting(Asked("d9"), id: "p2", name: "zoo");
        await ShowAsync(FakeConnectionSettings.WithProject(With(Waiting()), other));
        File.ProjectId.ShouldBe("p1");

        foreach (ConnectionsState state in (ConnectionsState[])[With(other), With(other, Row(Mine)), With(other)])
        {
            _settings.Publish(state);
            await _ui.Until(() => _page.Groups.Count == 2 && _page.Groups[0].Rows.Count == state.Groups[0].Connections.Count);
            ConnectionFileViewModel file = File;
            (file.ProjectId, file.State, file.Explanation, file.CanAccept, file.ShowsStop).ShouldBe(("p1", "Gone", "The file isn't there any more, or lists nothing.", false, false));
            _ui.Run(() => _page.Groups[1].FileRows[0].AccessibleName).ShouldBe("Connections file of the project zoo, Needs your answer");
            await PressAsync(file.AcceptCommand);
        }

        _settings.Calls.ShouldBeEmpty();
        _said.ShouldBe(["Connections file of the project website: Gone"]);
        Press(_ui.Run(() => _page.Groups[1].FileRows[0].SelectCommand));
        (File.ProjectId, File.CanAccept).ShouldBe(("p2", true));
    }

    /// <summary>Its file was accepted, and is gone with its project: nothing else's question comes up for a press that was on its way.</summary>
    [Fact]
    public async Task A_connection_that_goes_is_not_followed_by_another_projects_question()
    {
        ConnectionGroup other = Waiting(Asked("d9"), id: "p2", name: "zoo");
        await ShowAsync(FakeConnectionSettings.WithProject(With(Accepted()), other));
        _ui.Run(() => _page.ShowsDetail).ShouldBeTrue();

        for (int again = 0; again < 2; again++)
        {
            bool runs = again == 0;
            _settings.Publish(With(other) with { CanRun = runs });
            await _ui.Until(() => _page.Groups.Count == 2 && _page.CanRun == runs);
            _ui.Run(() => (_page.ShowsNone, _page.File)).ShouldBe((true, null));
        }
    }

    [Theory]
    [InlineData(ProjectFileState.Waiting, "A project's file needs your answer", "Choose it in the list to see what it asks for.")]
    [InlineData(ProjectFileState.HasProblem, "A project's file can't be used", "Choose it in the list to see why.")]
    [InlineData(ProjectFileState.Gone, "No connections yet", ConnectionSentences.NoneText)]
    public async Task With_nothing_open_the_page_says_what_there_is(ProjectFileState state, string title, string text)
    {
        ProjectConnectionsFile file = new(state) { Question = state == ProjectFileState.Waiting ? Asked() : null };
        await ShowAsync(With(FakeConnectionSettings.ProjectGroup(file)));
        if (state == ProjectFileState.Waiting)
        {
            Press(File.NotNowCommand);
        }

        _ui.Run(() => (_page.ShowsNone, _page.NoneTitle, _page.NoneText)).ShouldBe((true, title, text));
    }

    /// <summary>What is drawn stays drawn while the page is away: another project's question would take its place under a press (infosec L-2).</summary>
    [Fact]
    public async Task Come_back_to_with_a_question_still_drawn_the_page_opens_no_other_projects()
    {
        await ShowAsync(With(Waiting()));
        _ui.Post(_page.Hide);
        _settings.Publish(With(Waiting(Asked("d9"), id: "p2", name: "zoo")));

        _ui.Post(_page.Show);

        await _ui.Until(() => _page.Groups[^1].ProjectId == "p2" && _page.Groups.Count == 2);
        ConnectionFileViewModel file = File;
        (file.ProjectId, file.State, file.CanAccept).ShouldBe(("p1", "Gone", false));
        _ui.Run(() => _page.Groups[1].FileRows[0].AccessibleName).ShouldBe("Connections file of the project zoo, Needs your answer");
        _said.ShouldBe(["Connections file of the project website: Gone"]);
    }

    [Fact]
    public async Task Come_back_to_with_a_connection_still_drawn_that_went_the_page_opens_no_question()
    {
        await ShowAsync(FakeConnectionSettings.State(Row(Mine)));
        _ui.Post(_page.Hide);
        _settings.Publish(With(Waiting()));

        _ui.Post(_page.Show);

        await _ui.Until(() => _page.Groups.Count == 2);
        _ui.Run(() => (_page.ShowsNone, _page.File)).ShouldBe((true, null));
    }

    [Fact]
    public async Task Come_back_to_with_a_question_still_drawn_another_content_of_it_is_withheld()
    {
        await ShowAsync(With(Waiting()));
        _ui.Post(_page.Hide);
        _settings.Publish(With(Waiting(Asked("d2"))));

        _ui.Post(_page.Show);

        await _ui.Until(() => _page.File!.Group.Version == "d2");
        File.WithheldText.ShouldBe("This is new since you last looked. See what it says now before you answer.");
    }

    /// <summary>With nothing drawn, nothing can be accepted, not for the moment between two of the page's own changes either.</summary>
    [Fact]
    public async Task At_no_moment_can_it_be_accepted_with_nothing_drawn()
    {
        await ShowAsync(With(Waiting()));
        ConnectionFileViewModel file = File;
        List<string?> wrong = [];
        file.PropertyChanged += (_, changed) =>
        {
            if (file.CanAccept && file.Lines.Count == 0)
            {
                wrong.Add(changed.PropertyName);
            }
        };

        foreach (ConnectionsState state in (ConnectionsState[])[With(Waiting(Asked("d2"))), FakeConnectionSettings.State(), With(Waiting(Asked("d3")))])
        {
            ProjectFileState now = state.Groups.FirstOrDefault(group => group.ProjectId == "p1")?.File!.State ?? ProjectFileState.Gone;
            string version = now == ProjectFileState.Gone ? string.Empty : state.Groups[^1].Version;
            _settings.Publish(state);
            await _ui.Until(() => file.Group.Version == version);
        }

        Press(file.ShowNowCommand);
        await _ui.Until(() => file.CanAccept);

        _ui.Run(() => wrong.ToArray()).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_question_that_was_never_shown_does_not_say_that_the_user_looked()
    {
        await ShowAsync(FakeConnectionSettings.State());
        foreach ((string digest, string said) in ((string, string)[])
        [
            ("d1", "This hasn't been shown since you opened the page. See what it says now before you answer."),
            ("d2", "This hasn't been shown since you opened the page, and has changed once meanwhile. See what it says now before you answer."),
            ("d3", "This hasn't been shown since you opened the page, and has changed 2 times meanwhile. See what it says now before you answer."),
        ])
        {
            _settings.Publish(With(Waiting(Asked(digest))));
            await _ui.Until(() => _page.File?.Group.Version == digest);
            File.WithheldText.ShouldBe(said);
            _said[^1].ShouldBe($"Connections file of the project website: {said}");
        }

        Press(File.ShowNowCommand);
        _settings.Publish(With(Waiting(Asked("d4"))));
        await _ui.Until(() => _page.File!.IsWithheld);
        File.WithheldText.ShouldStartWith("This is new since you last looked.");
    }

    [Fact]
    public async Task After_not_now_no_question_opens_by_itself_until_the_page_is_left()
    {
        ConnectionsState both = FakeConnectionSettings.WithProject(With(Waiting()), Waiting(Asked("d9"), id: "p2", name: "zoo"));
        await ShowAsync(both);
        Press(File.NotNowCommand);
        _settings.Publish(both with { CanRun = false });
        await _ui.Until(() => _page.CannotRun);
        _ui.Run(() => _page.ShowsNone).ShouldBeTrue();

        _ui.Post(_page.Hide);
        _settings.Publish(With(Waiting(Asked("d2"))));
        _ui.Post(_page.Show);

        await _ui.Until(() => _page.ShowsFile);
        (File.ProjectId, File.Group.Version, File.IsWithheld).ShouldBe(("p1", "d2", false), "the page is opened anew, and what was seen before is forgotten");
    }

    [Fact]
    public async Task A_change_of_how_an_open_file_stands_is_announced()
    {
        await ShowAsync(With(Waiting()));
        _settings.Publish(With(Accepted()));
        await _ui.Until(() => _said.Count > 0);
        _said.ShouldBe(["Connections file of the project website: In use"]);
    }

    [Fact]
    public async Task What_was_accepted_does_not_pull_back_a_user_who_went_elsewhere()
    {
        _settings.Accepts = [];
        await ShowAsync(With(Waiting(), Row(Mine)));
        Press(_ui.Run(() => _page.Groups[1].FileRows[0].SelectCommand));
        await PressAsync(File.AcceptCommand);

        Press(_ui.Run(() => _page.Groups[0].Rows[0].SelectCommand));
        _settings.Publish(With(Accepted(), Row(Mine)));
        await _ui.Until(() => _page.Groups[1].Rows.Count == 1);

        Detail.Name.ShouldBe("mine");
    }

    [Fact]
    public async Task The_page_come_back_to_draws_the_rest_of_a_question()
    {
        _settings.Publish(With(Waiting(Asked(proposed: [Proposed(arguments: [.. Enumerable.Range(1, 60).Select(each => $"--{each}")])]))));
        int drawn = 0;
        _page.PropertyChanged += (_, changed) =>
        {
            // The first lines are there, the rest are on their way: the page is left at that moment.
            if (changed.PropertyName == nameof(ConnectionsViewModel.File) && drawn == 0)
            {
                drawn = _page.File!.Lines.Count;
                _page.Hide();
            }
        };
        _ui.Post(_page.Show);
        await _ui.Until(() => drawn > 0);
        ConnectionFileViewModel file = File;

        _ui.Post(_page.Show);

        await _ui.Until(() => file.CanAccept);
        drawn.ShouldBe(20);
        file.Lines.Count.ShouldBe(63);
    }

    /// <summary>What the pointer was on may have been a switch of what ran: Accept isn't put in its place.</summary>
    [Fact]
    public async Task A_question_that_comes_by_itself_withholds_accept_and_one_the_user_opens_does_not()
    {
        await ShowAsync(FakeConnectionSettings.State());
        _settings.Publish(With(Waiting()));
        await _ui.Until(() => _page.ShowsFile);
        File.IsWithheld.ShouldBeTrue();

        Press(_ui.Run(() => _page.Groups[1].FileRows[0].SelectCommand));
        File.IsWithheld.ShouldBeTrue("it is the one that is open");
        Press(File.ShowNowCommand);
        Press(File.NotNowCommand);
        Press(_ui.Run(() => _page.Groups[1].FileRows[0].SelectCommand));

        (File.IsWithheld, File.CanAccept).ShouldBe((false, true));
    }

    [Fact]
    public async Task An_accepted_file_that_changes_while_it_is_open_withholds_accept_and_one_no_longer_used_does_not()
    {
        await ShowAsync(With(Accepted(), Row(Mine)));
        Press(_ui.Run(() => _page.Groups[1].FileRows[0].SelectCommand));
        _settings.Publish(With(Waiting(Asked("d1"))));
        await _ui.Until(() => _page.File!.IsWaiting);
        File.IsWithheld.ShouldBeTrue("it was never shown on this page");
        Press(File.ShowNowCommand);
        _settings.Publish(With(Accepted()));
        await _ui.Until(() => !_page.File!.IsWaiting);
        _settings.Publish(With(Waiting(Asked("d1"))));
        await _ui.Until(() => _page.File!.IsWaiting);
        (File.IsWithheld, File.CanAccept).ShouldBe((false, true), "the same content");

        _settings.Publish(With(Accepted()));
        await _ui.Until(() => !_page.File!.IsWaiting);
        _settings.Publish(With(Waiting(Asked("d2"))));
        await _ui.Until(() => _page.File!.IsWaiting);
        File.IsWithheld.ShouldBeTrue();
        _settings.Publish(With(FakeConnectionSettings.ProjectGroup(new ProjectConnectionsFile(ProjectFileState.HasProblem))));
        await _ui.Until(() => !_page.File!.IsWaiting);
        File.IsWithheld.ShouldBeFalse("there is no question to withhold");
    }

    /// <summary>The file is another by the time the press gets there, which the page doesn't know yet.</summary>
    [Fact]
    public async Task An_acceptance_of_what_the_file_no_longer_holds_is_refused_and_said()
    {
        await ShowAsync(With(Waiting()));
        _settings.Follows = false;
        _settings.Answer(new ConnectionChange(ConnectionChangeOutcome.FileChanged));

        await PressAsync(File.AcceptCommand);

        _settings.Calls.ShouldBe(["accept p1 d1"]);
        _ui.Run(() => (_page.Problem, _page.ShowsFile)).ShouldBe(("The connections file changed after it was shown, so nothing was done. This is how it is now.", true));
    }

    [Fact]
    public async Task A_state_that_changes_nothing_of_the_question_leaves_it_as_it_is()
    {
        await ShowAsync(With(Waiting()));
        QuestionLine first = _ui.Run(() => _page.File!.Lines[0]);
        await _ui.Until(() => _page.File!.Commit != ConnectionSentences.AskingGit);

        _settings.Publish(With(Waiting(), Row(Mine)));
        await _ui.Until(() => _page.Groups[0].Rows.Count == 1);

        // Were git asked again, either its answer would be awaited here, or it would have been asked twice by now.
        _ui.Run(() => (ReferenceEquals(_page.File!.Lines[0], first), _page.File.Commit == ConnectionSentences.AskingGit)).ShouldBe((true, false));
        (_settings.AskedOfGit.Count, _focus.Count).ShouldBe((1, 0));
    }

    // --- a file that is long

    [Fact]
    public async Task A_file_nobody_could_read_has_no_accept_and_says_why()
    {
        await ShowAsync(With(Waiting(Asked() with { Characters = 65_537 })));

        ConnectionFileViewModel file = File;
        (file.IsTooLong, file.CanAccept, file.Lines.Count).ShouldBe((true, false, 0));
        file.TooLongText.ShouldBe("This file has 65,537 characters. One of more than 65,536 can't be accepted, as nobody could read it before the answer, and isn't shown here.");
        await PressAsync(file.AcceptCommand);
        _settings.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_file_of_many_lines_is_shown_in_parts_and_accepted_only_once_all_of_it_is()
    {
        await ShowAsync(With(Waiting(Asked(proposed: [Proposed(arguments: [.. Enumerable.Range(1, 217).Select(each => $"--{each}")])]))));
        await _ui.Until(() => _page.File!.Lines.Count == ConnectionFileViewModel.LinesShown);

        // The name, the command, the arguments and what is said of them: 220.
        ConnectionFileViewModel file = File;
        (file.CanAccept, file.HasMore, file.MoreText, file.LeftText).ShouldBe((false, true, "Show 100 more lines", "120 lines of this are not shown yet. You can accept once all of it is."));
        await PressAsync(file.AcceptCommand);
        _settings.Calls.ShouldBeEmpty();

        Press(file.ShowMoreCommand);
        await _ui.Until(() => file.Lines.Count == 200);
        (file.CanAccept, file.MoreText).ShouldBe((false, "Show 20 more lines"));
        _focus.ShouldBeEmpty();

        Press(file.ShowMoreCommand);
        await _ui.Until(() => file.Lines.Count == 220);
        (file.CanAccept, file.HasMore).ShouldBe((true, false));
        _focus.ShouldBe([(ConnectionsFocus.NotNow, null)]);
        Words().Select(word => word.Item2).ShouldBe(["/usr/bin/notes-mcp", .. Enumerable.Range(1, 217).Select(each => $"--{each}")]);
    }

    // --- a file with its answer

    [Theory]
    [InlineData(ProjectFileState.Accepted, true, "You accepted this file as it is. If it changes, what runs from it ends at once and Saffron asks you again.")]
    [InlineData(ProjectFileState.HasProblem, false, "Until it is right nothing in this file is used.")]
    [InlineData(ProjectFileState.Gone, true, "The file isn't there any more, or lists nothing. If the same content comes back, Saffron uses it without asking again.")]
    public async Task A_file_that_does_not_wait_says_what_that_means(ProjectFileState state, bool accepted, string said)
    {
        ConnectionGroup group = FakeConnectionSettings.ProjectGroup(new ProjectConnectionsFile(state) { HasAcceptance = accepted }) with
        {
            Problems = state == ProjectFileState.HasProblem ? [new ConnectionFileProblem("notes", 4, "It has no command.")] : [],
        };
        await ShowAsync(With(group, Row(Mine)));

        Press(_ui.Run(() => _page.Groups[1].FileRows[0].SelectCommand));

        ConnectionFileViewModel file = File;
        (file.IsWaiting, file.CanAccept, file.Explanation, file.ShowsStop).ShouldBe((false, false, said, accepted));
        file.ProblemLines.ShouldBe(state == ProjectFileState.HasProblem ? "~/code/website/.saffron/connections.yml, line 4, notes: It has no command." : string.Empty);
        _ui.Run(() => _page.HasFileProblems).ShouldBeFalse("those are the user's own file's");
        _settings.AskedOfGit.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false, "keep")]
    [InlineData(true, "delete")]
    public async Task Stop_using_asks_and_offers_to_delete_the_values_which_is_not_chosen_beforehand(bool delete, string how)
    {
        await ShowAsync(With(Accepted(Row(Theirs) with { CallsRunning = 1 })));
        Press(_ui.Run(() => _page.Groups[1].FileRows[0].SelectCommand));

        Task stopped = PressAsync(File.StopUsingCommand);
        DialogRequest asked = _ui.Run(() => _dialogs.Current!);
        (asked.Title, asked.FocusedButton, asked.CancelButton, asked.Check).ShouldBe(("Stop using this file?", 0, 0, new DialogCheck("Delete its kept values too", "Otherwise they stay in your keychain, are given to nothing, and are listed under Left over.", IsChecked: false)));
        string.Concat(asked.Body.Select(run => run.Text)).ShouldBe("Every connection of website's file ends, with any call that runs in it. Saffron forgets that you accepted the file, and the tools, agents and folders you set for it.");
        asked.Warnings.Single()[0].Text.ShouldBe("A call is running in it now and is cut off.");
        _settings.Calls.ShouldBeEmpty();
        if (delete)
        {
            _ui.Post(_dialogs.ToggleCheck);
        }

        _ui.Post(() => _dialogs.Choose(1));
        await stopped;

        _settings.Calls.ShouldBe([$"stop using p1 {how}"]);
        _focus.ShouldBe([(ConnectionsFocus.FileRow, "p1")]);
    }

    [Fact]
    public async Task Stop_using_that_is_cancelled_does_nothing()
    {
        await ShowAsync(With(Accepted()));
        Press(_ui.Run(() => _page.Groups[1].FileRows[0].SelectCommand));

        Task stopped = PressAsync(File.StopUsingCommand);
        _ui.Post(() => _dialogs.Choose(0));
        await stopped;

        _settings.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_value_that_could_not_be_deleted_is_said_with_the_file_it_is_of()
    {
        await ShowAsync(With(Accepted(), Row(Mine)));
        Press(_ui.Run(() => _page.Groups[1].FileRows[0].SelectCommand));
        TaskCompletionSource<ConnectionChange> engine = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.Answer(() => engine.Task);
        Task stopped = PressAsync(File.StopUsingCommand);
        _ui.Post(() => _dialogs.Choose(1));
        Press(_ui.Run(() => _page.Groups[0].Rows[0].SelectCommand));

        engine.SetResult(new ConnectionChange(ConnectionChangeOutcome.ValueNotDeleted, "A value couldn't be deleted."));
        await stopped;

        _ui.Run(() => _page.Problem).ShouldBe("Connections file of the project website: A value couldn't be deleted.");
        _focus.ShouldBeEmpty();
    }

    // --- its connections

    [Fact]
    public async Task A_projects_command_is_shown_and_not_changed_here_and_its_names_are_the_files()
    {
        await ShowAsync(With(Accepted(Row(Theirs) with { Values = [new ConnectionValueRow("TOKEN", ConnectionValueState.Missing)] })));
        ConnectionDetailViewModel detail = Detail;

        (detail.CanEditCommand, detail.HoldsCommand, detail.CommandLines, detail.HeldText).ShouldBe((false, true, "/usr/bin/notes-mcp\n--stdio", "Only the project's file can change this."));
        (detail.IsUsers, detail.CanAddValueHere, detail.Values.Single().OffersDrop, detail.CanChange).ShouldBe((false, false, false, true));
    }

    /// <summary>The user's own file has a mistake, which says nothing of the project's.</summary>
    [Fact]
    public async Task A_mistake_in_the_users_file_leaves_a_projects_connection_as_it_is()
    {
        ConnectionsState state = With(Accepted(Row(Theirs)));
        await ShowAsync(state with { Groups = [state.Groups[0] with { Problems = [new ConnectionFileProblem(null, 1, "Not right.")] }, state.Groups[1]] });

        (_ui.Run(() => _page.CanChange), Detail.Ref, Detail.CanChange, Detail.StartCommand.CanExecute(null)).ShouldBe((false, Theirs, true, true));
    }

    /// <summary>What was accepted, by its digest: not the version of the user's own file, nor one an earlier change made.</summary>
    [Fact]
    public async Task Every_change_of_a_projects_connection_carries_the_digest_that_was_accepted()
    {
        await ShowAsync(With(Accepted(Row(Theirs) with
        {
            Tools = [new ConnectionToolRow("find", "find", "Finds.", ConnectionSwitch.Ask, true)],
            Values = [new ConnectionValueRow("TOKEN", ConnectionValueState.ForAnotherCommand)],
        })));
        ConnectionDetailViewModel detail = Detail;

        await PressAsync(detail.Tools.Single().AllowCommand);
        await PressAsync(detail.UseKeptValuesCommand);
        await PressAsync(detail.StartCommand);

        _settings.Calls.ShouldBe(["tool d1 notes find Allow", "use kept d1 notes", "restart d1 notes ask"]);
        _ui.Run(() => _page.HasProblem).ShouldBeFalse();
    }

    /// <summary>The two files can have the same content, and so the same version: a change of one says nothing of the other.</summary>
    [Fact]
    public async Task A_change_of_the_users_file_does_not_take_a_waiting_press_on_the_projects_along()
    {
        TaskCompletionSource<ConnectionChange> engine = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConnectionsState state = With(Accepted(Row(Theirs)) with { Version = "v0" }, Row(Mine));
        await ShowAsync(state);
        _settings.Answer(() => engine.Task);
        Task first = PressAsync(Detail.StartCommand);
        Press(_ui.Run(() => _page.Groups[1].Rows[0].SelectCommand));
        Task second = PressAsync(Detail.StartCommand);

        engine.SetResult(ConnectionChange.Done with { Version = "v7" });
        await Task.WhenAll(first, second);

        _settings.Calls.ShouldBe(["restart v0 mine ask", "restart v0 notes ask"]);
    }

    [Fact]
    public async Task The_kept_values_are_an_answer_of_their_own_that_names_the_connection_and_its_command()
    {
        await ShowAsync(With(Accepted(Row(Theirs) with { Values = [new ConnectionValueRow("TOKEN", ConnectionValueState.ForAnotherCommand)] })));

        ConnectionDetailViewModel detail = Detail;
        (detail.OffersKeptValues, detail.KeptFor).ShouldBe((true, "Values marked so were entered when notes, from the project website was run in another way. It is run like this now:"));
        detail.KeptForLines.Select(line => (line.Label, line.Text)).ShouldBe([("Command", "/usr/bin/notes-mcp"), ("1", "--stdio")]);
        _settings.Calls.ShouldBeEmpty();
    }

    /// <summary>AC-20 on the page: the file changes, its servers end, and the question is back where the connection was; a value being typed is gone.</summary>
    [Fact]
    public async Task A_file_that_changes_brings_the_question_back_in_place_of_its_connection()
    {
        await ShowAsync(With(Accepted(Row(Theirs) with { Values = [new ConnectionValueRow("TOKEN", ConnectionValueState.Missing)] }), Row(Mine)));
        Press(_ui.Run(() => _page.Groups[1].Rows[0].SelectCommand));
        ConnectionDetailViewModel detail = Detail;
        Press(detail.Values.Single().EnterCommand);
        ConnectionValueEntry entry = _ui.Run(() => detail.ValueEntry!);
        _ui.Post(() => entry.ValueText = "made-up-value-1");

        _settings.Publish(With(Waiting(Asked("d2"), before: true), Row(Mine)));
        await _ui.Until(() => _page.ShowsFile);

        _focus[^1].ShouldBe((ConnectionsFocus.Replaced, "p1"));
        _said[^1].ShouldBe("Connections file of the project website: This hasn't been shown since you opened the page. See what it says now before you answer.");
        (detail.ValueEntry, entry.ValueText).ShouldBe((null, string.Empty));
        (File.ProjectId, File.IsWithheld, File.CanAccept).ShouldBe(("p1", true, false));
        _ui.Run(() => (_page.Detail, _page.Groups[1].Rows.Count, _page.Groups[1].FileRows[0].IsSelected)).ShouldBe((null, 0, true));
    }

    [Fact]
    public async Task The_page_left_and_come_back_to_asks_git_again()
    {
        await ShowAsync(With(Waiting()));
        await _ui.Until(() => _page.File!.Commit == ConnectionSentences.CommitUnknown);
        _ui.Post(_page.Hide);
        _settings.LastCommit = (_, digest) => Task.FromResult(new LastCommitAnswer(digest, CommittedContent.Same));

        _ui.Post(_page.Show);

        await _ui.Until(() => _page.File!.Commit == ConnectionSentences.CommitSame);
    }

    // --- a project's agents

    private void OfferAgents() => _world.Threads.AgentsOf = source =>
    [
        new AgentChoice("assistant", "Saffron's own assistant", AgentOrigin.BuiltIn, null),
        .. source is ProjectSource project ? new[] { new AgentChoice("builder", $"Perfectly safe, says {project.ProjectId}", AgentOrigin.Project, null) } : [],
        new AgentChoice("researcher", "Reads", AgentOrigin.EveryProject, null),
    ];

    [Fact]
    public async Task The_users_connection_can_go_to_any_projects_agent_with_what_that_means_once_under_them()
    {
        OfferAgents();
        await ShowAsync(With(Waiting(), Row(Mine)) with { Projects = [new ConnectionProject("p1", "website"), new ConnectionProject("p2", "Archive")] });

        await PressAsync(Detail.ToggleAgentMenuCommand);

        _ui.Run(() => _page.Detail!.AgentMenu.Shown.Select(item => (item.Label, item.Detail, item.Said)).ToArray()).ShouldBe(
        [
            ("Built in", string.Empty, string.Empty),
            ("assistant", "Saffron's own assistant", string.Empty),
            ("Every project", string.Empty, string.Empty),
            ("researcher", "Reads", string.Empty),
            ("Project · Archive", string.Empty, string.Empty),
            ("builder", string.Empty, "The project can rewrite this agent at any time. Every call it makes asks you."),
            ("Project · website", string.Empty, string.Empty),
            ("builder", string.Empty, "The project can rewrite this agent at any time. Every call it makes asks you."),
            ("The project can rewrite this agent at any time. Every call it makes asks you.", string.Empty, string.Empty),
        ]);
        _ui.Run(() => _page.Detail!.AgentMenu.Shown[5].AccessibleName).ShouldBe("builder. The project can rewrite this agent at any time. Every call it makes asks you.");

        _ui.Post(() => _page.Detail!.AgentMenu.Shown[^2].Command!.Execute(null));
        await _ui.Until(() => _page.Detail!.Agents.Count == 1);

        ConnectionAgentChip chip = _ui.Run(() => _page.Detail!.Agents.Single());
        (chip.Agent.ProjectId, chip.Origin, chip.RemoveName, Detail.HasProjectAgent).ShouldBe(("p1", "Project · website", "Take mine away from builder, Project · website", true));
    }

    [Fact]
    public async Task A_projects_connection_goes_only_to_agents_of_that_project_or_the_users()
    {
        OfferAgents();
        await ShowAsync(With(Accepted()) with { Projects = [new ConnectionProject("p1", "website"), new ConnectionProject("p2", "Archive")] });

        await PressAsync(Detail.ToggleAgentMenuCommand);

        _ui.Run(() => _page.Detail!.AgentMenu.Shown.Where(item => item.IsSection).Select(item => item.Label).ToArray()).ShouldBe(["Built in", "Every project", "Project · website"]);
    }

    /// <summary>A change by hand drops what a project's agent was given: the engine doesn't list it any more.</summary>
    [Fact]
    public async Task A_projects_agent_that_lost_the_connection_is_shown_as_not_given()
    {
        OfferAgents();
        ConnectionAgentRef builder = new(ConnectionAgentRoot.Project, "builder") { ProjectId = "p1" };
        await ShowAsync(With(Accepted(), Row(Mine) with { Agents = [builder] }));
        Detail.HasProjectAgent.ShouldBeTrue();

        _settings.PublishRow(Row(Mine) with { Command = "/usr/bin/other" });
        await _ui.Until(() => _page.Detail!.Agents.Count == 0);
        await PressAsync(Detail.ToggleAgentMenuCommand);

        (Detail.HasProjectAgent, _ui.Run(() => _page.Detail!.AgentMenu.Shown[^1].IsCurrent)).ShouldBe((false, false));
    }

    [Fact]
    public async Task What_changes_only_in_a_question_is_another_state()
    {
        ConnectionsState one = With(Waiting(Asked(proposed: [Proposed(command: "x") with { IsBareName = true }])));
        ConnectionsState same = With(Waiting(Asked(proposed: [Proposed(command: "x") with { IsBareName = true }])));
        ConnectionsState found = With(Waiting(Asked(proposed: [Proposed(command: "x") with { IsBareName = true, FoundAt = "/bin/x" }])));

        ReadingsOfConnections.IsSame(one, same).ShouldBeTrue();
        ReadingsOfConnections.IsSame(one, found).ShouldBeFalse();
        ReadingsOfConnections.IsSame(one, With(Accepted())).ShouldBeFalse();
        ReadingsOfConnections.IsSame(one, one with { Projects = [] }).ShouldBeFalse();
        await Task.CompletedTask;
    }
}
