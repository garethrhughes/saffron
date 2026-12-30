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
        Decide(call, PermissionBy.User, request: Request(call, new RequestPayload("c", "run", "approval", PermissionRules.Network, "network", null) { Sites = [] }), network: network);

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
            new RequestPayload("c", "run", "approval", Asked, "exact", [Canary]) { CheckerReason = Canary, CheckerModel = Canary, Sites = [Canary] }.ToString(),
            new DecisionPayload("c", null, "deny", PermissionBy.User, null, null, 1, Canary) { Checker = answer }.ToString(),
        ];

        texts.ShouldAllBe(text => !text.Contains(Canary, StringComparison.Ordinal));
    }
}
