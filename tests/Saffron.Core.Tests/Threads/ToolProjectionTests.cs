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
        // Feature 0044: a command's input that holds no command that can be read shows the row's own words.
        CommandRun? run = kind == ToolKind.Command ? new CommandRun("notes.md", CommandState.NotStarted, ExitCode: null, CommandActor.Agent, ActorName: null) : null;
        EventProjection.ToItem(Call(5, effect)).ShouldBe(new ToolCallItem(5, "Write", kind, "notes.md", ToolCallStatus.Running, Tail: null) { Run = run });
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

    /// <summary>Feature 0047, DQ-316: how a call ended is by the whole of Saffron's own words. A server's text that has them, which is always said to be the server's, is no such thing.</summary>
    [Theory]
    [InlineData("Cut off. It may have taken effect.", ConnectionCallEnd.CutOff)]
    [InlineData("The server answered, but the agent didn't get it.", ConnectionCallEnd.NotDelivered)]
    [InlineData("The server says: Cut off. It may have taken effect.", ConnectionCallEnd.None)]
    [InlineData("Cut off. It may have taken effect. Not really.", ConnectionCallEnd.None)]
    [InlineData("cut off. It may have taken effect.", ConnectionCallEnd.None)]
    [InlineData(null, ConnectionCallEnd.None)]
    public void Where_a_call_was_broken_off_is_by_saffrons_own_words(string? tail, ConnectionCallEnd end) =>
        ThreadEngine.CallEndOf(tail).ShouldBe(end);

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

    [Theory]
    [InlineData("succeeded", "\"exit_code\":0", CommandState.Exited, 0)]
    [InlineData("succeeded", null, CommandState.Exited, 0)]
    [InlineData("failed", "\"exit_code\":2", CommandState.Exited, 2)]
    [InlineData("failed", null, CommandState.Unknown, null)]
    [InlineData("denied", null, CommandState.NotStarted, null)]
    [InlineData("refused", null, CommandState.NotStarted, null)]
    [InlineData("interrupted", null, CommandState.NotStarted, null)]
    [InlineData("interrupted", "\"decision\":\"allowed_once\"", CommandState.Unknown, null)]
    [InlineData("failed", "\"ended\":\"timed_out\"", CommandState.TimedOut, null)]
    [InlineData("failed", "\"ended\":\"unknown\"", CommandState.Unknown, null)]
    [InlineData("failed", "\"ended\":\"not_started\"", CommandState.NotStarted, null)]
    [InlineData("interrupted", "\"ended\":\"stopped\"", CommandState.Stopped, null)]
    [InlineData("interrupted", "\"ended\":\"exited\",\"exit_code\":1", CommandState.Exited, 1)]
    [InlineData("succeeded", "\"ended\":\"exited\"", CommandState.Unknown, null)]
    [InlineData("succeeded", "\"ended\":\"a_later_name\"", CommandState.Unknown, null)]
    public void A_commands_result_says_how_it_ended_and_an_older_one_only_what_it_can(string outcome, string? more, CommandState state, int? exitCode)
    {
        // Feature 0044, AC-8 and AC-17: the first eight are records written before it.
        StoredEvent result = new(
            "t", 9, "step", EventKinds.ToolResult, At,
            $$"""{"call_id":"c5","outcome":"{{outcome}}","output_chars":0,"output":"","output_truncated":false,"omitted_blocks":0{{(more is null ? string.Empty : "," + more)}}}""",
            RefSeq: 5);

        CommandRun run = EventProjection.ToItems([Call(5, "runs")], [result]).ShouldHaveSingleItem().ShouldBeOfType<ToolCallItem>().Run.ShouldNotBeNull();
        (run.State, run.ExitCode).ShouldBe((state, exitCode));
    }

    [Theory]
    [InlineData("""{"command":"echo a\nb"}""", "echo a\nb")]
    [InlineData("""{"command":"echo \u202e"}""", "echo \\u{202E}")]
    [InlineData("""{"command":7}""", "the target")]
    [InlineData("""{"command":"cut o""", "the target")]
    [InlineData("""{"command":"\ud800"}""", "the target")]
    [InlineData("[]", "the target")]
    [InlineData("", "the target")]
    [InlineData(null, "the target")]
    public void A_commands_text_is_its_inputs_or_the_rows_own_when_that_cannot_be_read(string? input, string text) =>
        CommandRuns.Asked(input, "the target", CommandActor.Assistant, actorName: null).Text.ShouldBe(text);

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
