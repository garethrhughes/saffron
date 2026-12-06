using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0008, section 6: the returned block and the asked-again line (PLACEHOLDERS, DQ-86).</summary>
public sealed class ReturnedRowTests : IDisposable
{
    private static readonly ThreadId Id = new("t1");
    private static readonly ComposerState Free = new(SendBlock.None, []);
    private static readonly ThreadHeader Done = new(Id, "Change", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false);

    private static readonly ReturnedItem Returned = new(
        9,
        [
            new ReturnedField("summary", ReturnedValueKind.Text, ["Both findings fixed."]),
            new ReturnedField("tests", ReturnedValueKind.Status, ["passed"]),
            new ReturnedField("files_changed", ReturnedValueKind.Paths, ["src/a.cs", "b.md"]),
            new ReturnedField("score", ReturnedValueKind.Value, ["3.5"]),
        ]);

    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    private ThreadViewModel Shown(params ThreadItem[] items)
    {
        _harness.World.Threads.AddThread(Done, items, Free);
        ThreadViewModel thread = new(_harness.Services, Id);
        thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(Done, items, items[0].Seq, HasOlder: false, Free))]));
        return thread;
    }

    private static View Bound(TranscriptRow row)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return view;
    }

    private static IEnumerable<Label> Labels(View view) => ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Label>();

    [Fact]
    public void A_miss_is_one_line_and_the_returned_block_follows_the_agents_message()
    {
        ThreadViewModel thread = Shown(
            new UserMessageItem(1, "Change it"),
            new AgentMessageItem(4, [], IsStreaming: false, WasInterrupted: false, "sonnet"),
            new AskedAgainItem(6),
            new AgentMessageItem(8, [], IsStreaming: false, WasInterrupted: false, "sonnet"),
            Returned);

        thread.Rows.Rows.Select(row => row.GetType().Name).ShouldBe(
            ["UserMessageRow", "ModelLineRow", "AskedAgainRow", "ModelLineRow", "ReturnedRow"]);
        thread.Rows.Rows.OfType<AskedAgainRow>().Single().Text.ShouldBe("Asked again: the reply did not match the declared fields.");
    }

    [Fact]
    public void The_block_lists_each_field_in_order_and_is_read_as_one()
    {
        ReturnedRow row = new(Returned);
        View view = Bound(row);

        Labels(view).Select(label => label.Text).ShouldBe(
            ["RETURNED", "summary", "Both findings fixed.", "tests", "passed", "files_changed", "src/a.cs", "b.md", "score", "3.5"]);
        SemanticProperties.GetDescription(view).ShouldBe("Returned. summary: Both findings fixed. tests: passed. files_changed: src/a.cs, b.md. score: 3.5.");
    }

    [Fact]
    public void A_rebound_block_shows_only_the_new_fields()
    {
        View view = Bound(new ReturnedRow(Returned));

        view.BindingContext = new ReturnedRow(new ReturnedItem(12, [new ReturnedField("summary", ReturnedValueKind.Text, ["Hello"])]));

        Labels(view).Select(label => label.Text).ShouldBe(["RETURNED", "summary", "Hello"]);
    }

    [Fact]
    public void A_second_miss_says_the_agent_did_not_return_its_fields_and_offers_retry()
    {
        string body = RunSentences.ForFailureCard(new FailureCard(RunErrorKind.OutputInvalid, CanRetry: true, null, ToolCallsFinished: 3), _harness.Services.Providers.Words, TimeZoneInfo.Utc);

        body.ShouldBe("The agent did not return the fields it declares.");
    }
}
