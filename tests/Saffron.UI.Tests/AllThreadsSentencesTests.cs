using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0037, AC-12: a row's sentence. WsAll's own are the designer's; every other is provisional (DQ-260).</summary>
public sealed class AllThreadsSentencesTests
{
    private static readonly ProviderWords Words = new("Anthropic", "Claude token", "Claude Code", "2.1.332");

    private static string Of(
        ThreadState state, ThreadStateReason reason = ThreadStateReason.None, string? step = null, RunErrorKind? failure = null, SendBlock block = SendBlock.None,
        WaitingFor asks = WaitingFor.None) =>
        AllThreadsSentences.For(
            new AllThreadsRow(new ThreadId("a"), "Title", null, state, reason, default, step is null ? null : new AllThreadsStep(2, step), failure, QueueBlock: block, Asks: asks), Words);

    [Theory]
    [InlineData(ThreadStateReason.Approval, "developer", "Step 2 · developer needs your approval")]
    [InlineData(ThreadStateReason.Gate, "plan", "Step 2 · plan waits for your sign-off")]
    [InlineData(ThreadStateReason.Gate, null, "Waiting for your sign-off")]
    [InlineData(ThreadStateReason.Question, "check", "Step 2 · check has a question for you")]
    [InlineData(ThreadStateReason.Question, null, "The agent has a question for you")]
    [InlineData(ThreadStateReason.RoundsExhausted, "reviewer", "Step 2 · the loop stopped and asks you")]
    [InlineData(ThreadStateReason.RoundsExhausted, null, "The loop stopped and asks you")]
    [InlineData(ThreadStateReason.HeldSend, null, "Reply drafted, waiting to send")]
    [InlineData(ThreadStateReason.HeldPublish, "publish", "Waiting for you to publish")]
    [InlineData(ThreadStateReason.None, null, "Waiting for you")]
    public void A_waiting_thread_says_what_it_waits_for(ThreadStateReason reason, string? step, string sentence)
    {
        Of(ThreadState.NeedsYou, reason, step).ShouldBe(sentence);
    }

    [Theory]
    [InlineData(WaitingFor.Command, "developer", "Step 2 · developer wants to run a command")]
    [InlineData(WaitingFor.Command, null, "The agent wants to run a command")]
    [InlineData(WaitingFor.Edit, "developer", "Step 2 · developer wants to edit a file")]
    [InlineData(WaitingFor.Edit, null, "The agent wants to edit a file")]
    [InlineData(WaitingFor.OtherTool, "developer", "Step 2 · developer needs your approval")]
    [InlineData(WaitingFor.OtherTool, null, "The agent needs your approval")]
    public void An_approval_says_what_the_agent_asks_to_do(WaitingFor asks, string? step, string sentence)
    {
        Of(ThreadState.NeedsYou, ThreadStateReason.Approval, step, asks: asks).ShouldBe(sentence);
    }

    [Fact]
    public void The_projects_commands_wait_for_an_answer_with_no_step_named()
    {
        // The card stops the thread as a gate does, before its first step has begun.
        Of(ThreadState.NeedsYou, ThreadStateReason.Gate, "developer", asks: WaitingFor.ProjectCommands).ShouldBe("The project's commands wait for you");
    }

    [Theory]
    [InlineData("technical-writer", "Step 2 · technical-writer")]
    [InlineData(null, "Working")]
    public void A_working_thread_says_its_step(string? step, string sentence)
    {
        Of(ThreadState.Working, step: step).ShouldBe(sentence);
    }

    [Theory]
    [InlineData(RunErrorKind.ProviderError, "developer", "Step 2 · stopped, the provider dropped out")]
    [InlineData(RunErrorKind.ProviderError, null, "Stopped, the provider dropped out")]
    [InlineData(RunErrorKind.RunStatusUnknown, "tests", "Step 2 · stopped, how its command ended couldn't be read")]
    [InlineData(null, null, "Stopped")]
    [InlineData(null, "developer", "Step 2 · stopped")]
    [InlineData(RunErrorKind.CredentialRejected, null, "Stopped, Anthropic didn't accept your Claude token")]
    [InlineData(RunErrorKind.RuntimeMissing, null, "Stopped, Claude Code isn't installed")]
    public void A_failed_thread_says_why_it_stopped(RunErrorKind? failure, string? step, string sentence)
    {
        Of(ThreadState.Failed, step: step, failure: failure).ShouldBe(sentence);
    }

    [Fact]
    public void Every_kind_of_failure_has_words_of_its_own()
    {
        string[] sentences = [.. Enum.GetValues<RunErrorKind>().Select(kind => Of(ThreadState.Failed, failure: kind))];

        sentences.ShouldAllBe(sentence => sentence.StartsWith("Stopped, ") && !sentence.EndsWith('.'));
        sentences.Distinct().Count().ShouldBe(sentences.Length);
    }

    [Theory]
    [InlineData(ThreadStateReason.None, null, "Stopped")]
    [InlineData(ThreadStateReason.Paused, null, "Paused")]
    [InlineData(ThreadStateReason.Paused, "developer", "Step 2 · paused")]
    public void A_stopped_thread_says_whether_it_was_paused(ThreadStateReason reason, string? step, string sentence)
    {
        Of(ThreadState.Stopped, reason, step).ShouldBe(sentence);
    }

    [Theory]
    [InlineData(null, "Stopped by you")]
    [InlineData("developer", "Step 2 · stopped by you")]
    public void A_thread_the_user_stopped_says_so(string? step, string sentence)
    {
        AllThreadsRow row = new(new ThreadId("a"), "Title", null, ThreadState.Stopped, ThreadStateReason.None, default, step is null ? null : new AllThreadsStep(2, step), StoppedByUser: true);
        AllThreadsSentences.For(row, Words).ShouldBe(sentence);
    }

    [Theory]
    [InlineData(SendBlock.None, "Starts when a running thread finishes")]
    [InlineData(SendBlock.CredentialMissing, "Waits: add your Claude token in Settings")]
    [InlineData(SendBlock.CredentialRejected, "Waits: Anthropic didn't accept your Claude token")]
    [InlineData(SendBlock.SecretStoreUnavailable, "Waits: Saffron can't reach your keychain")]
    [InlineData(SendBlock.SecretStoreLocked, "Waits: your keychain is locked")]
    [InlineData(SendBlock.RuntimeMissing, "Waits: Claude Code isn't installed")]
    [InlineData(SendBlock.RuntimeNotTrusted, "Waits: Claude Code hasn't been checked")]
    [InlineData(SendBlock.IsolationNotChecked, "Waits: Saffron can't check Claude Code yet")]
    [InlineData(SendBlock.ProjectMissing, "Waits: the project's folder is missing")]
    [InlineData(SendBlock.PausedSinceReopened, "Paused when Saffron closed")]
    [InlineData(SendBlock.WorktreeFailed, "Waits: Saffron can't start it yet")]
    public void A_queued_thread_says_when_it_starts_or_what_holds_it(SendBlock block, string sentence)
    {
        Of(ThreadState.Queued, block: block).ShouldBe(sentence);
    }

    [Fact]
    public void A_done_thread_is_finished()
    {
        Of(ThreadState.Done, step: "reviewer").ShouldBe("Finished");
    }
}
