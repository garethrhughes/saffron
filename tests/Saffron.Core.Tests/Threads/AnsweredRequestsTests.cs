using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Threads;

/// <summary>Feature 0056, AC-4: every request of a thread that was answered, from its stored events alone.</summary>
public sealed class AnsweredRequestsTests
{
    private const string Download = "curl -q -o page.html https://docs.example.com/page";
    private const string Asked = "ask:every_command";

    private readonly List<StoredEvent> _events = [];

    private long Add(string kind, string json, long? of = null)
    {
        _events.Add(new StoredEvent("t", _events.Count + 1, "s", kind, DateTimeOffset.UnixEpoch.AddSeconds(_events.Count + 1), json, RefSeq: of));
        return _events.Count;
    }

    private long Call(string command) => Add(EventKinds.ToolCall, JsonSerializer.Serialize(
        new ToolCallPayload("c", "run", "runs", command, "allowed", 1, JsonSerializer.Serialize(new Dictionary<string, string> { ["command"] = command }), false), EventJson.Default.ToolCallPayload));

    private long Request(long call, RequestPayload? request = null) =>
        Add(EventKinds.Request, JsonSerializer.Serialize(request ?? new RequestPayload("c", "run", "approval", Asked, "exact", null), EventJson.Default.RequestPayload), call);

    private void Decide(long call, string by, bool allowed = true, long? request = null, bool? network = null, CheckedPayload? answer = null) => Add(
        EventKinds.Decision,
        JsonSerializer.Serialize(new DecisionPayload("c", request, allowed ? "allow" : "deny", by, null, null, 0, null, Network: network) { Checker = answer }, EventJson.Default.DecisionPayload), call);

    private static RequestPayload Left(string reason, string site) =>
        new("c", "run", "approval", PermissionRules.Network, "network", null) { Checker = CheckerOutcomes.LeftToUser, CheckerReason = reason, CheckerModel = "m-" + reason, Sites = [site] };

    private IReadOnlyList<AnsweredRequest> Answers() => AnsweredRequests.Of(_events);

    private AnsweredRequest Only() => Answers().ShouldHaveSingleItem();

    [Fact]
    public void Each_value_of_who_decided_is_placed()
    {
        string[] values = [.. typeof(PermissionBy).GetFields().Where(field => field.IsLiteral).Select(field => (string)field.GetRawConstantValue()!)];

        values.Length.ShouldBeGreaterThanOrEqualTo(9);
        values.Where(by => !AnsweredRequests.TryPlace(by, out _)).ShouldBeEmpty("say whose answer it is, or that it is nobody's");
        AnsweredRequests.TryPlace("something_new", out AnswerGiver? nobody).ShouldBeFalse();
        nobody.ShouldBeNull();
    }

    [Theory]
    [InlineData(PermissionBy.Checker, AnswerGiver.ApprovingAgent)]
    [InlineData(PermissionBy.User, AnswerGiver.You)]
    [InlineData(PermissionBy.ThreadRule, AnswerGiver.ThreadRule)]
    [InlineData(PermissionBy.ThreadAllowance, AnswerGiver.ThreadAllowance)]
    [InlineData(PermissionBy.Unasked, AnswerGiver.Unasked)]
    [InlineData(PermissionBy.ConnectionSwitch, AnswerGiver.ConnectionSwitch)]
    public void An_answer_says_who_gave_it(string by, AnswerGiver giver)
    {
        Decide(Call("make"), by);

        Only().By.ShouldBe(giver);
    }

    [Theory]
    [InlineData(PermissionBy.Fixed)]
    [InlineData(PermissionBy.Stopped)]
    [InlineData(PermissionBy.Expired)]
    [InlineData(PermissionBy.AppClosed)]
    [InlineData("something_new")]
    public void What_nobody_answered_is_not_among_them(string by)
    {
        long call = Call("make");
        Decide(call, by, allowed: false, request: Request(call));

        Answers().ShouldBeEmpty();
    }

    [Fact]
    public void A_request_that_waits_and_a_workflows_own_question_are_not_among_them()
    {
        Request(Call("make"));
        long gate = Request(0, RequestPayload.ForGate("sign-off"));
        Add(EventKinds.Decision, JsonSerializer.Serialize(new DecisionPayload(null, gate, "approve", PermissionBy.User, null, null, 0, null, WorkflowDecisions.Gate), EventJson.Default.DecisionPayload));

        Answers().ShouldBeEmpty();
    }

    [Fact]
    public void The_approving_agents_answer_has_its_model_reason_and_sites()
    {
        long call = Call(Download);
        Decide(call, PermissionBy.Checker, answer: new CheckedPayload(true, "It was asked for.", Network: true) { Model = "exact-1", Sites = ["docs.example.com"] });

        AnsweredRequest answer = Only();

        (answer.CallSeq, answer.At, answer.Kind, answer.Asked, answer.AskedIsWhole, answer.AskedHoldsCodes).ShouldBe((call, DateTimeOffset.UnixEpoch.AddSeconds(2), ToolKind.Command, Download, true, false));
        (answer.Allowed, answer.By, answer.Model, answer.ModelNotNamed, answer.Reason).ShouldBe((true, AnswerGiver.ApprovingAgent, "exact-1", false, "It was asked for."));
        (answer.AskedForNetwork, answer.Opened, answer.CameToYou).ShouldBe((true, NetworkOpened.Sites, false));
        answer.Sites.ShouldBe(["docs.example.com"]);
    }

    [Fact]
    public void A_refused_download_has_the_sites_it_asked_for_and_opened_none()
    {
        Decide(Call(Download), PermissionBy.Checker, allowed: false, answer: new CheckedPayload(false, "Nobody asked.", Network: true) { Model = string.Empty, Sites = ["docs.example.com"] });

        AnsweredRequest answer = Only();

        (answer.Allowed, answer.AskedForNetwork, answer.Opened, answer.Model, answer.ModelNotNamed).ShouldBe((false, true, NetworkOpened.Nothing, null, true));
        answer.Sites.ShouldBe(["docs.example.com"]);
    }

    [Fact]
    public void What_it_left_to_the_user_has_its_reason_and_model_and_the_users_answer()
    {
        long call = Call("make");
        long request = Request(call, new RequestPayload("c", "run", "approval", Asked, "exact", null) { Checker = CheckerOutcomes.LeftToUser, CheckerReason = "You know which one.", CheckerModel = "exact-1" });
        Decide(call, PermissionBy.User, allowed: false, request: request);

        AnsweredRequest answer = Only();

        (answer.Allowed, answer.By, answer.CameToYou, answer.Why, answer.Reason, answer.Model).ShouldBe(
            (false, AnswerGiver.You, true, CheckerCardReason.LeftToYou, "You know which one.", "exact-1"));
    }

    [Fact]
    public void What_was_never_its_to_answer_came_to_the_user_with_nothing_said()
    {
        long call = Call("npm publish");
        Decide(call, PermissionBy.User, request: Request(call, new RequestPayload("c", "run", "approval", Asked, "exact", null) { Checker = CheckerOutcomes.Of(UserAskReason.Publishes) }));

        (Only().CameToYou, Only().Why, Only().Reason, Only().Model, Only().ModelNotNamed).ShouldBe((true, null, null, null, false));
    }

    [Theory]
    [InlineData(true, NetworkOpened.Everything)]
    [InlineData(false, NetworkOpened.Nothing)]
    public void The_users_answer_to_a_network_request_says_what_it_opened(bool network, NetworkOpened opened)
    {
        long call = Call("npm install left-pad");
        Decide(call, PermissionBy.User, request: Request(call, new RequestPayload("c", "run", "approval", PermissionRules.Network, "network", null) { NoSites = NoSitesCodes.NoneRead }), network: network);

        (Only().AskedForNetwork, Only().Opened, Only().Sites.Count, Only().CameToYou).ShouldBe((true, opened, 0, false));
    }

    [Fact]
    public void Sites_that_were_stored_are_not_read_from_the_command_again()
    {
        long call = Call(Download);
        Decide(call, PermissionBy.User, request: Request(call, new RequestPayload("c", "run", "approval", PermissionRules.Network, "network", null) { Sites = ["stored.example.com"] }), network: true);
        Decide(Call(Download), PermissionBy.Checker, answer: new CheckedPayload(true, "Fine.", Network: true) { Sites = ["stored.example.com"] });

        Answers().ShouldAllBe(answer => answer.Sites.Single() == "stored.example.com");
    }

    [Fact]
    public void Two_requests_open_at_once_keep_their_own_reason_and_sites_whichever_is_answered_first()
    {
        long first = Call("curl -q https://a.example.com");
        long second = Call("curl -q https://b.example.com");
        long firstAsked = Request(first, Left("first", "a.example.com"));
        long secondAsked = Request(second, Left("second", "b.example.com"));
        Decide(second, PermissionBy.User, allowed: false, request: secondAsked, network: false);
        Decide(first, PermissionBy.User, request: firstAsked, network: true);

        Answers().Select(answer => (answer.CallSeq, answer.Allowed, answer.Reason, answer.Model, answer.Sites.Single())).ShouldBe(
            [(second, false, "second", "m-second", "b.example.com"), (first, true, "first", "m-first", "a.example.com")]);
    }

    [Fact]
    public void An_answer_whose_request_is_not_there_is_listed_without_it()
    {
        Decide(Call("make"), PermissionBy.User, request: 99);

        (Only().Asked, Only().By, Only().Allowed, Only().CameToYou, Only().Reason).ShouldBe(("make", AnswerGiver.You, true, false, null));
    }

    [Fact]
    public void An_answer_that_names_another_calls_request_has_nothing_of_it()
    {
        long asked = Request(Call(Download), Left("first", "a.example.com"));
        Decide(Call("make"), PermissionBy.User, request: asked);

        (Only().Asked, Only().CameToYou, Only().Reason, Only().Model, Only().AskedForNetwork, Only().Sites.Count).ShouldBe(("make", false, null, null, false, 0));
    }

    /// <summary>What a model said counts only in a decision of the approving agent's that went the way it says.</summary>
    [Theory]
    [InlineData(PermissionBy.User, true, true)]
    [InlineData(PermissionBy.Checker, true, false)]
    [InlineData(PermissionBy.Checker, false, true)]
    public void A_models_answer_that_does_not_fit_its_decision_is_left_out(string by, bool allowed, bool said)
    {
        Decide(Call("make"), by, allowed, answer: new CheckedPayload(said, "Its words.", Network: true) { Model = "exact-1", Sites = ["a.example.com"] });

        (Only().Allowed, Only().Reason, Only().Model, Only().ModelNotNamed, Only().Sites.Count, Only().Opened).ShouldBe((allowed, null, null, false, 0, NetworkOpened.Nothing));
    }

    /// <summary>With its details left out, a yes of the approving agent's to a download still isn't said to have opened nothing.</summary>
    [Fact]
    public void An_approving_agents_yes_to_the_network_opened_sites_whatever_else_is_known()
    {
        Add(EventKinds.Decision, """{"call_id":"c","outcome":"allow","by":"checker","rule":"ask:network","note_chars":0}""", Call(Download));

        (Only().AskedForNetwork, Only().Opened, Only().Sites.Single()).ShouldBe((true, NetworkOpened.Sites, "docs.example.com"));
    }

    [Theory]
    [InlineData("maybe")]
    [InlineData("")]
    [InlineData("Allow")]
    public void An_outcome_that_is_neither_yes_nor_no_is_not_listed(string outcome)
    {
        Add(EventKinds.Decision, JsonSerializer.Serialize(new DecisionPayload("c", null, outcome, PermissionBy.User, null, null, 0, null), EventJson.Default.DecisionPayload), Call("make"));

        Answers().ShouldBeEmpty();
    }

    /// <summary>What is stored was cleaned as it was written; it is cleaned again as it is read, since the file is on the user's disk.</summary>
    [Fact]
    public void A_stored_model_reason_and_site_are_cleaned_as_they_are_read()
    {
        string[] sites = ["a\u202E.example.com", "Docs.Example.com", "*.example.com", "https://b.example.com", "", "ok.example.com"];
        Decide(Call(Download), PermissionBy.Checker, answer: new CheckedPayload(true, "a\u202Eb\nc", Network: true) { Model = "m\u202E1", Sites = sites });
        long left = Call(Download);
        Decide(left, PermissionBy.User, request: Request(left, Left("a\u202Eb\nc", "x") with { CheckerModel = "m\u202E1", Sites = sites }), network: false);

        Answers().Count.ShouldBe(2);
        Answers().ShouldAllBe(answer => answer.Reason == "a\\u{202E}b c" && answer.Model == "m\\u{202E}1" && answer.Sites.Single() == "ok.example.com");
    }

    [Theory]
    [InlineData(NoSitesCodes.NoneRead, false)]
    [InlineData(NoSitesCodes.NotRead, true)]
    public void No_sites_is_told_from_sites_Saffron_could_not_read(string code, bool notRead)
    {
        long call = Call(Download);
        Decide(call, PermissionBy.User, request: Request(call, new RequestPayload("c", "run", "approval", Asked, "exact", null) { NoSites = code }));

        (Only().AskedForNetwork, Only().Sites.Count, Only().SitesNotRead).ShouldBe((true, 0, notRead));
    }

    [Fact]
    public void An_older_request_for_the_network_is_told_by_its_rule()
    {
        long call = Call("npm install left-pad");
        Decide(call, PermissionBy.User, request: Request(call, new RequestPayload("c", "run", "approval", PermissionRules.Network, "network", null)));

        Only().AskedForNetwork.ShouldBeTrue();
    }

    /// <summary>
    /// The text of an older event isn't always the command: only its target is to hand, its input was cut, or a hidden character is drawn as a code. No site is ever named from
    /// such a text, by a row or by the list.
    /// </summary>
    [Theory]
    [InlineData("not to hand")]
    [InlineData("cut")]
    [InlineData("holds codes")]
    [InlineData("whole")]
    public void No_site_is_read_from_a_text_that_is_not_the_command(string how)
    {
        string command = how == "holds codes" ? "curl -q -A 'a\u202Eb' https://docs.example.com/page" : Download;
        string? input = how == "not to hand" ? null : JsonSerializer.Serialize(new Dictionary<string, string> { ["command"] = command });
        long call = Add(EventKinds.ToolCall, JsonSerializer.Serialize(new ToolCallPayload("c", "run", "runs", command, "allowed", 1, input, InputTruncated: how == "cut"), EventJson.Default.ToolCallPayload));
        ToolCallItem row = (ToolCallItem)EventProjection.ToItem(_events[^1])!;
        CheckedPayload said = new(true, "Fine.", Network: true);
        Decide(call, PermissionBy.Checker, answer: said);
        Add(EventKinds.ToolResult, JsonSerializer.Serialize(new ToolResultPayload("c", "succeeded", 0, string.Empty, false, 0) { Checker = said }, EventJson.Default.ToolResultPayload), call);

        string? named = how == "whole" ? "docs.example.com" : null;
        EventProjection.WithResult(row, _events[^1]).Checker!.Hosts.ShouldBe(named);
        Only().Sites.SingleOrDefault().ShouldBe(named);
        Only().AskedIsWhole.ShouldBe(how is "whole" or "holds codes");
    }

    [Fact]
    public void A_connections_call_is_of_that_kind()
    {
        long call = Add(EventKinds.ToolCall, JsonSerializer.Serialize(new ToolCallPayload("c", "notes__find", "runs", "notes \u00B7 find", "allowed", 2, "{}", false) { Connection = "notes" }, EventJson.Default.ToolCallPayload));
        Decide(call, PermissionBy.ConnectionSwitch);

        (Only().Kind, Only().Asked, Only().AskedIsWhole, Only().AskedHoldsCodes).ShouldBe((ToolKind.Connection, "notes \u00B7 find", false, false));
    }

    [Theory]
    [InlineData("notes \u00B7 fi\u202End", "notes \u00B7 fi\\u{202E}nd", true)]
    [InlineData("notes \u00B7 a\\u{202E}", "notes \u00B7 a\\u{202E}", false)]
    public void A_target_with_a_hidden_character_says_that_it_holds_codes(string target, string shown, bool holds)
    {
        long call = Add(EventKinds.ToolCall, JsonSerializer.Serialize(new ToolCallPayload("c", "notes__find", "other", target, "allowed", 2, "{}", false) { Connection = "notes" }, EventJson.Default.ToolCallPayload));
        Decide(call, PermissionBy.User);

        (Only().Asked, Only().AskedHoldsCodes).ShouldBe((shown, holds));
    }

    /// <summary>AC-3: a row, too, has the sites that were stored, and those of the command's text only when none were.</summary>
    [Theory]
    [InlineData("stored.example.com", "stored.example.com")]
    [InlineData("", null)]
    [InlineData(null, "docs.example.com")]
    public void A_row_reads_its_sites_from_what_was_stored(string? stored, string? shown)
    {
        ToolCallItem row = (ToolCallItem)EventProjection.ToItem(_events[(int)Call(Download) - 1])!;
        ToolResultPayload result = new("c", "succeeded", 0, string.Empty, false, 0)
        {
            Checker = new CheckedPayload(true, "Fine.", Network: true) { Sites = stored?.Split(',', StringSplitOptions.RemoveEmptyEntries) },
        };
        Add(EventKinds.ToolResult, JsonSerializer.Serialize(result, EventJson.Default.ToolResultPayload), row.Seq);

        EventProjection.WithResult(row, _events[^1]).Checker!.Hosts.ShouldBe(shown);
    }

    [Fact]
    public void A_command_with_a_hidden_character_is_drawn_with_its_code()
    {
        Decide(Call("echo \u202E"), PermissionBy.User);

        (Only().Asked, Only().AskedHoldsCodes).ShouldBe(("echo \\u{202E}", true));
    }

    /// <summary>The events of a thread stored before feature 0056, letter for letter as they were written then.</summary>
    [Fact]
    public void Events_from_before_the_new_fields_still_load()
    {
        string call = """{"call_id":"c1","tool":"run","effect":"runs","target":"COMMAND","verdict":"allowed","input_chars":60,"input":"{\"command\":\"COMMAND\"}","input_truncated":false}""".Replace("COMMAND", Download, StringComparison.Ordinal);
        long allowed = Add(EventKinds.ToolCall, call);
        Add(EventKinds.Decision, """{"call_id":"c1","outcome":"allow","by":"checker","rule":"ask:network","note_chars":0,"checker":{"allowed":true,"reason":"The user asked for this page.","network":true,"registries":true}}""", allowed);
        long left = Add(EventKinds.ToolCall, call);
        long request = Add(EventKinds.Request, """{"call_id":"c1","tool":"run","reason":"approval","rule":"ask:network","offer":"network","checker":"left_to_user"}""", left);
        Add(EventKinds.Decision, $$"""{"call_id":"c1","request_seq":{{request}},"outcome":"allow","by":"user","scope":"once","note_chars":0,"network":true,"command":true,"command_key":"ab"}""", left);

        IReadOnlyList<AnsweredRequest> answers = Answers();

        answers.Select(answer => (answer.By, answer.Allowed, answer.Opened, answer.CameToYou, answer.Why, answer.Reason, answer.Model, answer.ModelNotNamed)).ShouldBe(
        [
            (AnswerGiver.ApprovingAgent, true, NetworkOpened.Sites, false, null, "The user asked for this page.", null, false),
            (AnswerGiver.You, true, NetworkOpened.Everything, true, CheckerCardReason.LeftToYou, null, null, false),
        ]);
        answers.ShouldAllBe(answer => answer.Sites.Single() == "docs.example.com", "read from the command's text, as nothing else has them");
    }

    [Fact]
    public void An_event_that_cannot_be_read_costs_the_others_nothing()
    {
        Decide(Add(EventKinds.ToolCall, "{"), PermissionBy.User);
        Add(EventKinds.Decision, "{", 1);
        Decide(Call("make"), PermissionBy.User);

        Answers().Select(answer => answer.Asked).ShouldBe([string.Empty, "make"]);
    }

    [Fact]
    public void Nothing_of_an_answer_or_a_stored_event_is_in_its_text()
    {
        const string Canary = "canary-9";
        CheckedPayload answer = new(true, Canary, Network: true) { Model = Canary, Sites = [Canary] };
        Decide(Call(Canary), PermissionBy.Checker, answer: answer);

        string[] texts =
        [
            Only().ToString(), answer.ToString(),
            new ToolCallPayload("c", "run", "runs", Canary, "allowed", 9, Canary, false) { Name = Canary, Connection = Canary }.ToString(),
            new RequestPayload("c", "run", "approval", Asked, "exact", [Canary]) { CheckerReason = Canary, CheckerModel = Canary, Sites = [Canary] }.ToString(),
            new DecisionPayload("c", null, "deny", PermissionBy.User, null, null, 1, Canary) { Checker = answer }.ToString(),
            new ToolResultPayload("c", "failed", 9, Canary, false, 0, Canary, Reached: [Canary], Refused: [Canary]) { Checker = answer, Folder = Canary, Note = Canary, Told = Canary, Apart = Canary }.ToString(),
        ];

        texts.ShouldAllBe(text => !text.Contains(Canary, StringComparison.Ordinal));
    }
}
