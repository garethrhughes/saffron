using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Threads;

/// <summary>Requests and decisions in the event log panel: names and counts, never a command, a word or a note (feature 0003, section 5.2).</summary>
public sealed class PermissionEventProjectionTests
{
    private const string Canary = "canary-in-a-permission-77c1";
    private static readonly DateTimeOffset At = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_request_shows_its_tool_rule_and_offer_only()
    {
        string payload = JsonSerializer.Serialize(new RequestPayload("c1", "Bash", "approval", "ask:every_command", "prefix", [Canary, "install"]), EventJson.Default.RequestPayload);

        EventLogRow row = EventProjection.ToRow(new StoredEvent("t1", 7, "step", EventKinds.Request, At, payload, RefSeq: 6));

        row.Fields.Select(field => field.Name + "=" + field.Value).ShouldBe(["tool=Bash", "rule=ask:every_command", "offer=prefix"]);
        EventProjection.ToItem(new StoredEvent("t1", 7, "step", EventKinds.Request, At, payload, RefSeq: 6)).ShouldBeNull();
    }

    [Fact]
    public void A_decision_shows_its_outcome_by_scope_and_note_length_only()
    {
        string payload = JsonSerializer.Serialize(new DecisionPayload("c1", 7, "deny", "user", null, null, Canary.Length, Canary), EventJson.Default.DecisionPayload);

        EventLogRow row = EventProjection.ToRow(new StoredEvent("t1", 8, "step", EventKinds.Decision, At, payload, RefSeq: 6));

        row.Fields.Select(field => field.Name + "=" + field.Value).ShouldBe(["outcome=deny", "by=user", "note_chars=" + Canary.Length]);
        row.Fields.ShouldNotContain(field => field.Value.Contains(Canary, StringComparison.Ordinal));
    }

    [Fact]
    public void A_decision_on_a_loop_whose_rounds_ran_out_shows_its_kind()
    {
        // Feature 0016 (review of stream A, nit): the row says what the decision answered.
        string payload = JsonSerializer.Serialize(new DecisionPayload(null, null, "accept", "user", null, null, 0, null, "rounds_exhausted"), EventJson.Default.DecisionPayload);

        EventLogRow row = EventProjection.ToRow(new StoredEvent("t1", 9, null, EventKinds.Decision, At, payload));

        row.Fields.Select(field => field.Name + "=" + field.Value).ShouldBe(["kind=rounds_exhausted", "outcome=accept", "by=user", "note_chars=0"]);
    }

    [Fact]
    public void A_decision_of_the_checkers_never_shows_its_reason()
    {
        // Feature 0046, AC-13.
        string payload = JsonSerializer.Serialize(
            new DecisionPayload("c1", null, "deny", "checker", null, null, 0, null) { Command = true, Checker = new CheckedPayload(Allowed: false, Canary), CommandKey = Canary }, EventJson.Default.DecisionPayload);

        EventLogRow row = EventProjection.ToRow(new StoredEvent("t1", 8, "step", EventKinds.Decision, At, payload, RefSeq: 6));

        row.Fields.ShouldContain(field => field.Name == "by" && field.Value == "checker");
        row.Fields.ShouldNotContain(field => field.Value.Contains(Canary, StringComparison.Ordinal));
    }

    [Fact]
    public void What_is_kept_of_an_answer_is_not_in_the_events_panel()
    {
        // Feature 0056, AC-5: the panel's detail stays as it was.
        CheckedPayload answer = new(Allowed: true, Canary, Network: true) { Model = Canary, Sites = [Canary] };

        Fields(EventKinds.Request, JsonSerializer.Serialize(
            new RequestPayload("c1", "run", "approval", "ask:network", "network", null) { Checker = "left_to_user", CheckerReason = Canary, CheckerModel = Canary, Sites = [Canary] }, EventJson.Default.RequestPayload))
            .ShouldBe(["tool=run", "rule=ask:network", "offer=network"]);
        Fields(EventKinds.Decision, JsonSerializer.Serialize(new DecisionPayload("c1", null, "allow", "checker", null, null, 0, null) { Checker = answer }, EventJson.Default.DecisionPayload))
            .ShouldBe(["outcome=allow", "by=checker", "note_chars=0"]);
        Fields(EventKinds.ToolResult, JsonSerializer.Serialize(new ToolResultPayload("c1", "succeeded", 2, "ok", false, 0) { Checker = answer }, EventJson.Default.ToolResultPayload))
            .ShouldBe(["call_seq=6", "outcome=succeeded", "output_chars=2", "in_blob=false"]);

        static IEnumerable<string> Fields(string kind, string payload) =>
            EventProjection.ToRow(new StoredEvent("t1", 8, "step", kind, At, payload, RefSeq: 6)).Fields.Select(field => field.Name + "=" + field.Value);
    }

    [Fact]
    public void A_turn_of_the_checkers_switch_shows_the_model_and_whether_it_was_tested()
    {
        Fields(new CheckerSwitchedPayload(On: true, "large", Untested: true)).ShouldBe(["on=true", "model=large", "untested=true"]);
        Fields(new CheckerSwitchedPayload(On: false)).ShouldBe(["on=false"]);
        Fields(new CheckerSwitchedPayload(On: true, "large", Untested: false) { Explanation = 1 }).ShouldBe(["on=true", "model=large", "untested=false", "explanation=1"]);

        static IEnumerable<string> Fields(CheckerSwitchedPayload switched) =>
            EventProjection.ToRow(new StoredEvent("t1", 8, null, EventKinds.CheckerSwitched, At, JsonSerializer.Serialize(switched, EventJson.Default.CheckerSwitchedPayload)))
                .Fields.Select(field => field.Name + "=" + field.Value);
    }
}
