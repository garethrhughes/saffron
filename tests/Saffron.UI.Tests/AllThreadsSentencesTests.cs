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
        ThreadState state, ThreadStateReason reason = ThreadStateReason.None, string? step = null, RunErrorKind? failure = null, SendBlock block = SendBlock.None) =>
        AllThreadsSentences.For(
            new AllThreadsRow(new ThreadId("a"), "Title", null, state, reason, default, step is null ? null : new AllThreadsStep(2, step), failure, QueueBlock: block), Words);

    [Theory]
    [InlineData(ThreadStateReason.Approval, "developer", "Step 2 · developer wants to run a command")]
    [InlineData(ThreadStateReason.Approval, null, "The agent wants to run a command")]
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
    [InlineData("technical-writer", "Step 2 · technical-writer")]
    [InlineData(null, "Working")]
    public void A_working_thread_says_its_step(string? step, string sentence)
    {
        Of(ThreadState.Working, step: step).ShouldBe(sentence);
    }

    [Theory]
    [InlineData(RunErrorKind.ProviderError, "developer", "Step 2 · stopped, the provider dropped out")]
    [InlineData(RunErrorKind.ProviderError, null, "Stopped, the provider dropped out")]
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
    [InlineData(SendBlock.None, "Starts when a running thread finishes")]
    [InlineData(SendBlock.CredentialMissing, "Waits: add your Claude token in Settings")]
    [InlineData(SendBlock.CredentialRejected, "Waits: Anthropic didn't accept your Claude token")]
    [InlineData(SendBlock.SecretStoreUnavailable, "Waits: Saffron can't reach your keychain")]
    [InlineData(SendBlock.SecretStoreLocked, "Waits: your keychain is locked")]
    [InlineData(SendBlock.RuntimeMissing, "Waits: Claude Code isn't installed")]
    [InlineData(SendBlock.RuntimeNotTrusted, "Waits: Claude Code hasn't been checked")]
    [InlineData(SendBlock.IsolationNotChecked, "Waits: Claude Code hasn't been checked")]
    [InlineData(SendBlock.ProjectMissing, "Waits: the project's folder is missing")]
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
