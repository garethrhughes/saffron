using Saffron.Contracts.Threads;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Threads;

/// <summary>Tool calls in the thread and in the event log panel (feature 0002, section 4.5).</summary>
public sealed class ToolProjectionTests
{
    private const string Canary = "canary-in-a-payload-31f7";
    private static readonly DateTimeOffset At = new(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("reads", ToolKind.File)]
    [InlineData("writes", ToolKind.File)]
    [InlineData("runs", ToolKind.Command)]
    [InlineData("network", ToolKind.Other)]
    [InlineData("other", ToolKind.Other)]
    public void A_call_is_a_running_row_whose_kind_comes_from_its_effect(string effect, ToolKind kind)
    {
        EventProjection.ToItem(Call(5, effect)).ShouldBe(new ToolCallItem(5, "Write", kind, "notes.md", ToolCallStatus.Running, Tail: null));
    }

    [Fact]
    public void A_result_is_not_a_row()
    {
        EventProjection.ToItem(Result(6, 5, "succeeded")).ShouldBeNull();
    }

    [Theory]
    [InlineData("succeeded", ToolCallStatus.Succeeded)]
    [InlineData("failed", ToolCallStatus.Failed)]
    [InlineData("denied", ToolCallStatus.Denied)]
    [InlineData("interrupted", ToolCallStatus.Interrupted)]
    [InlineData("refused", ToolCallStatus.Refused)]
    public void A_result_sets_the_status_and_tail_of_its_call(string outcome, ToolCallStatus status)
    {
        string? tail = outcome is "failed" or "denied" ? "why it stopped" : null;

        List<ThreadItem> items = EventProjection.ToItems([Call(5), Call(8)], [Result(9, 5, outcome, tail)]);

        items.ShouldBe(
        [
            new ToolCallItem(5, "Write", ToolKind.File, "notes.md", status, tail),
            new ToolCallItem(8, "Write", ToolKind.File, "notes.md", ToolCallStatus.Running, Tail: null),
        ]);
    }

    [Theory]
    [InlineData("allowed_once", ToolCallDecision.AllowedOnce)]
    [InlineData("always_allowed", ToolCallDecision.AlwaysAllowed)]
    [InlineData("denied_by_you", ToolCallDecision.DeniedByYou)]
    [InlineData("a_later_name", ToolCallDecision.None)]
    public void A_results_decision_says_who_decided_its_call(string name, ToolCallDecision decision)
    {
        StoredEvent result = new(
            "t", 9, "step", EventKinds.ToolResult, At,
            $$"""{"call_id":"c5","outcome":"succeeded","output_chars":0,"output":"","output_truncated":false,"omitted_blocks":0,"decision":"{{name}}"}""",
            RefSeq: 5);

        EventProjection.ToItems([Call(5)], [result]).ShouldHaveSingleItem().ShouldBeOfType<ToolCallItem>().Decision.ShouldBe(decision);
    }

    [Fact]
    public void A_retry_message_is_marked_as_one_with_its_time()
    {
        EventProjection.ToItem(new StoredEvent("t", 3, null, EventKinds.Message, At, """{"role":"user","text":"note","origin":"retry"}"""))
            .ShouldBe(new UserMessageItem(3, "note", IsRetry: true, At));
    }

    [Fact]
    public void A_retrys_item_text_is_the_users_note_alone()
    {
        // DQ-33: without a session the sent text is the last typed message and the note; the divider shows the note.
        EventProjection.ToItem(new StoredEvent("t", 3, null, EventKinds.Message, At, """{"role":"user","text":"Tidy my notes\n\nSkip the archive","origin":"retry","note":"Skip the archive"}"""))
            .ShouldBe(new UserMessageItem(3, "Skip the archive", IsRetry: true, At));
    }

    [Fact]
    public void A_retry_with_no_note_has_empty_text()
    {
        EventProjection.ToItem(new StoredEvent("t", 3, null, EventKinds.Message, At, """{"role":"user","text":"Tidy my notes","origin":"retry","note":""}"""))
            .ShouldBe(new UserMessageItem(3, string.Empty, IsRetry: true, At));
    }

    [Fact]
    public void An_older_retry_with_the_fixed_text_has_empty_text()
    {
        string payload = System.Text.Json.JsonSerializer.Serialize(new MessagePayload(MessageRoles.User, ThreadEngine.RetryText, Origin: MessageOrigins.Retry), EventJson.Default.MessagePayload);

        EventProjection.ToItem(new StoredEvent("t", 3, null, EventKinds.Message, At, payload)).ShouldBe(new UserMessageItem(3, string.Empty, IsRetry: true, At));
    }

    [Fact]
    public void The_log_rows_of_a_call_and_its_result_have_sizes_and_names_and_never_content()
    {
        EventLogRow call = EventProjection.ToRow(Call(5) with { BlobRef = "abc" });
        EventLogRow result = EventProjection.ToRow(Result(6, 5, "denied", tail: Canary));

        call.Fields.ShouldBe(
        [
            new EventLogField("tool", "Write"), new EventLogField("effect", "writes"), new EventLogField("verdict", "allowed"),
            new EventLogField("input_chars", "40"), new EventLogField("in_blob", "true"),
        ]);
        result.Fields.ShouldBe(
        [
            new EventLogField("call_seq", "5"), new EventLogField("outcome", "denied"), new EventLogField("output_chars", "31"), new EventLogField("in_blob", "false"),
        ]);
        call.Fields.Concat(result.Fields).ShouldAllBe(field => !field.Value.Contains("canary") && !field.Value.Contains("notes.md"));
    }

    private static StoredEvent Call(long seq, string effect = "writes") => new(
        "t", seq, "step", EventKinds.ToolCall, At,
        $$"""{"call_id":"c{{seq}}","tool":"Write","effect":"{{effect}}","target":"notes.md","verdict":"allowed","input_chars":40,"input":"{\"content\":\"{{Canary}}\"}","input_truncated":false}""");

    private static StoredEvent Result(long seq, long call, string outcome, string? tail = null) => new(
        "t", seq, "step", EventKinds.ToolResult, At,
        $$"""{"call_id":"c{{call}}","outcome":"{{outcome}}","output_chars":31,"output":"{{Canary}} and more","output_truncated":false,"omitted_blocks":0{{(tail is null ? string.Empty : ",\"tail\":\"" + tail + "\"")}}}""",
        RefSeq: call);
}
