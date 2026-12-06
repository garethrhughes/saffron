using Saffron.Contracts.Threads;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Threads;

public sealed class EventProjectionTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_returned_list_is_drawn_up_to_fifty_items_then_counted()
    {
        // Feature 0008; infosec review of 3b, L-3.
        string items = string.Join(',', Enumerable.Range(0, 60).Select(index => $"\"f{index}.cs\""));
        string payload = $$$"""{"outcome":"completed","output":{"files":[{{{items}}}],"tests":"passed"},"types":{"files":"paths","tests":"one_of"}}""";

        ReturnedItem returned = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>();

        returned.Fields[0].Kind.ShouldBe(ReturnedValueKind.Paths);
        returned.Fields[0].Lines.Count.ShouldBe(EventProjection.MaxShownLines + 1);
        returned.Fields[0].Lines[^1].ShouldBe("And 10 more.");
        returned.Fields[1].ShouldBe(new ReturnedField("tests", ReturnedValueKind.Status, ["passed"]), new ReturnedFieldComparer());
        EventProjection.ToItem(Event(EventKinds.StepFinished, """{"outcome":"completed"}""")).ShouldBeNull();
    }

    private sealed class ReturnedFieldComparer : IEqualityComparer<ReturnedField>
    {
        public bool Equals(ReturnedField? x, ReturnedField? y) => x is not null && y is not null && x.Name == y.Name && x.Kind == y.Kind && x.Lines.SequenceEqual(y.Lines);

        public int GetHashCode(ReturnedField obj) => obj.Name.GetHashCode(StringComparison.Ordinal);
    }

    [Fact]
    public void A_user_message_is_shown_as_typed()
    {
        EventProjection.ToItem(Event(EventKinds.Message, """{"role":"user","text":"**not** parsed"}""")).ShouldBe(new UserMessageItem(7, "**not** parsed"));
    }

    [Fact]
    public void An_agent_message_is_shown_as_closed_blocks()
    {
        AgentMessageItem item = EventProjection.ToItem(Event(EventKinds.Message, """{"role":"agent","text":"# Title\nBody","interrupted":true}""")).ShouldBeOfType<AgentMessageItem>();

        item.Blocks.Select(block => block.Kind).ShouldBe([TextBlockKind.Heading, TextBlockKind.Paragraph]);
        item.Blocks.ShouldAllBe(block => block.IsClosed);
        item.IsStreaming.ShouldBeFalse();
        item.WasInterrupted.ShouldBeTrue();
    }

    [Fact]
    public void An_error_keeps_its_kind_and_when_to_retry()
    {
        EventProjection.ToItem(Event(EventKinds.Error, """{"kind":"usage_limit","retryable":true,"retry_after":1796002200000,"code":"api_status_429"}"""))
            .ShouldBe(new RunErrorItem(7, RunErrorKind.UsageLimit, Retryable: true, DateTimeOffset.FromUnixTimeSeconds(1796002200)));
    }

    [Fact]
    public void An_error_kind_from_a_newer_build_still_reads_as_an_error()
    {
        EventProjection.ToItem(Event(EventKinds.Error, """{"kind":"not_invented_yet","retryable":false,"code":"x"}"""))
            .ShouldBe(new RunErrorItem(7, RunErrorKind.ProviderError, Retryable: false, RetryAfter: null));
    }

    [Theory]
    [InlineData(EventKinds.StepStarted)]
    [InlineData(EventKinds.StepFinished)]
    [InlineData(EventKinds.Usage)]
    [InlineData(EventKinds.StateChanged)]
    [InlineData("a_kind_from_a_later_slice")]
    public void Other_kinds_draw_nothing_in_the_thread(string kind)
    {
        EventProjection.ToItem(Event(kind, "{}")).ShouldBeNull();
    }

    [Fact]
    public void A_payload_that_cannot_be_read_draws_nothing_and_logs_no_fields()
    {
        EventProjection.ToItem(Event(EventKinds.Message, "not json")).ShouldBeNull();
        EventProjection.ToRow(Event(EventKinds.Message, "not json")).Fields.ShouldBeEmpty();
    }

    [Fact]
    public void The_log_row_of_a_message_has_its_size_and_never_its_text()
    {
        EventLogRow row = EventProjection.ToRow(Event(EventKinds.Message, """{"role":"agent","text":"twelve chars","interrupted":true}"""));

        row.ShouldSatisfyAllConditions(
            () => row.Seq.ShouldBe(7),
            () => row.At.ShouldBe(At),
            () => row.Kind.ShouldBe("message"),
            () => row.StepExecutionId.ShouldBe("step"),
            () => row.Fields.ShouldBe([new EventLogField("role", "agent"), new EventLogField("chars", "12"), new EventLogField("interrupted", "true")]));
    }

    [Fact]
    public void The_log_row_of_an_error_has_its_kind_and_code()
    {
        EventProjection.ToRow(Event(EventKinds.Error, """{"kind":"timed_out","retryable":true,"code":"idle_timeout"}""")).Fields
            .ShouldBe([new EventLogField("kind", "timed_out"), new EventLogField("code", "idle_timeout"), new EventLogField("retryable", "true")]);
    }

    [Fact]
    public void Every_error_kind_has_a_name_that_reads_back()
    {
        foreach (RunErrorKind kind in Enum.GetValues<RunErrorKind>())
        {
            RunErrorNames.Parse(RunErrorNames.Of(kind)).ShouldBe(kind);
        }

        RunErrorNames.Of(RunErrorKind.SecretStoreUnavailable).ShouldBe("secret_store_unavailable");
    }

    [Fact]
    public void Every_state_and_reason_has_a_name_that_reads_back()
    {
        foreach (ThreadState state in Enum.GetValues<ThreadState>())
        {
            ThreadStateNames.State(ThreadStateNames.Of(state)).ShouldBe(state);
        }

        foreach (ThreadStateReason reason in Enum.GetValues<ThreadStateReason>())
        {
            ThreadStateNames.Reason(ThreadStateNames.Of(reason)).ShouldBe(reason);
        }

        ThreadStateNames.Of(ThreadState.NeedsYou).ShouldBe("needs_you");
    }

    private static StoredEvent Event(string kind, string payload) => new("t", 7, "step", kind, At, payload);
}
