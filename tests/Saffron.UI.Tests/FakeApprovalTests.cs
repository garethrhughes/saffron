using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The fake thread service's side of the approval card (feature 0003, sections 6.2 and 8.3), which the UI stream
/// builds against until the engine's arrives.
/// </summary>
public sealed class FakeApprovalTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_waiting_approval_fixture_shows_the_card_the_waiting_row_and_a_thread_that_needs_you()
    {
        FakeThreadService threads = Fixtures.Create(Fixtures.WaitingApproval)!.Threads;

        ThreadSnapshot snapshot = await FirstSnapshotAsync(threads);

        snapshot.Header.State.ShouldBe(ThreadState.NeedsYou);
        snapshot.Header.Reason.ShouldBe(ThreadStateReason.Approval);
        snapshot.Composer.Block.ShouldBe(SendBlock.AwaitingApproval);
        ApprovalCard card = snapshot.Approval.ShouldNotBeNull();
        card.Input.ShouldBe("npm install --save-dev msw");
        card.Offer.ShouldBe(ApprovalOfferKind.Prefix);
        card.OfferLabel.ShouldBe("npm install");
        snapshot.Items.OfType<ToolCallItem>().Single(item => item.Seq == card.CallSeq).Status.ShouldBe(ToolCallStatus.WaitingForYou);
    }

    [Theory]
    [InlineData(Fixtures.WaitingApprovalExact, ApprovalOfferKind.Exact)]
    [InlineData(Fixtures.WaitingApprovalNoOffer, ApprovalOfferKind.None)]
    public async Task The_other_offers_have_their_own_fixtures_with_no_offer_label(string fixture, ApprovalOfferKind offer)
    {
        ThreadSnapshot snapshot = await FirstSnapshotAsync(Fixtures.Create(fixture)!.Threads);

        snapshot.Approval.ShouldNotBeNull().Offer.ShouldBe(offer);
        snapshot.Approval.OfferLabel.ShouldBeNull();
    }

    [Fact]
    public async Task Allowing_the_waiting_call_runs_its_row_removes_the_card_and_sets_the_thread_working()
    {
        FakeThreadService threads = Fixtures.Create(Fixtures.WaitingApproval)!.Threads;
        ApprovalCard card = (await FirstSnapshotAsync(threads)).Approval!;

        AnswerResult result = await threads.AnswerAsync(Fixtures.ScriptedThread, card.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Cancel);

        result.ShouldBe(AnswerResult.Accepted);
        ThreadSnapshot after = await FirstSnapshotAsync(threads);
        after.Approval.ShouldBeNull();
        after.Header.State.ShouldBe(ThreadState.Working);
        after.Composer.Block.ShouldBe(SendBlock.ThreadBusy);
        after.Items.OfType<ToolCallItem>().Single(item => item.Seq == card.CallSeq).Status.ShouldBe(ToolCallStatus.Running);
        threads.Answers.ShouldHaveSingleItem().ShouldBe(new AnswerCall(Fixtures.ScriptedThread, card.RequestSeq, ApprovalAnswer.AllowOnce, null));
    }

    [Fact]
    public async Task Denying_with_a_note_marks_the_row_denied_with_the_notes_first_line()
    {
        FakeThreadService threads = Fixtures.Create(Fixtures.WaitingApproval)!.Threads;
        ApprovalCard card = (await FirstSnapshotAsync(threads)).Approval!;

        await threads.AnswerAsync(Fixtures.ScriptedThread, card.RequestSeq, ApprovalAnswer.Deny, "Use a fake timer instead\nno packages", Cancel);

        ToolCallItem row = (await FirstSnapshotAsync(threads)).Items.OfType<ToolCallItem>().Single(item => item.Seq == card.CallSeq);
        row.Status.ShouldBe(ToolCallStatus.Denied);
        row.Tail.ShouldBe("Denied: Use a fake timer instead");
    }

    [Fact]
    public async Task With_two_waiting_the_card_moves_to_the_second_and_the_thread_still_needs_you()
    {
        FakeThreadService threads = Fixtures.Create(Fixtures.TwoWaiting)!.Threads;
        ApprovalCard first = (await FirstSnapshotAsync(threads)).Approval!;
        first.MoreWaiting.ShouldBe(1);

        await threads.AnswerAsync(Fixtures.ScriptedThread, first.RequestSeq, ApprovalAnswer.Deny, note: null, Cancel);

        ThreadSnapshot after = await FirstSnapshotAsync(threads);
        ApprovalCard second = after.Approval.ShouldNotBeNull();
        second.RequestSeq.ShouldNotBe(first.RequestSeq);
        second.MoreWaiting.ShouldBe(0);
        after.Header.State.ShouldBe(ThreadState.NeedsYou);
        after.Items.OfType<ToolCallItem>().Single(item => item.Seq == first.CallSeq).Tail.ShouldBe("Denied by you");
    }

    [Fact]
    public async Task An_answer_to_a_request_that_is_not_waiting_is_not_pending_and_changes_nothing()
    {
        FakeThreadService threads = Fixtures.Create(Fixtures.WaitingApproval)!.Threads;
        ApprovalCard card = (await FirstSnapshotAsync(threads)).Approval!;

        AnswerResult result = await threads.AnswerAsync(Fixtures.ScriptedThread, card.RequestSeq + 100, ApprovalAnswer.AllowOnce, note: null, Cancel);

        result.ShouldBe(AnswerResult.NotPending);
        (await FirstSnapshotAsync(threads)).Approval.ShouldBe(card);
    }

    private static async Task<ThreadSnapshot> FirstSnapshotAsync(FakeThreadService threads)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        await foreach (ThreadDeltaBatch batch in threads.ObserveAsync(Fixtures.ScriptedThread, 100, stop.Token))
        {
            return batch.Deltas.OfType<ThreadReset>().Single().Snapshot;
        }

        throw new InvalidOperationException("No reset.");
    }
}
