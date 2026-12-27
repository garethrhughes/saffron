using Saffron.Contracts.Common;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>The Failed state's card, Retry and Stop the thread (feature 0002, sections 5.2 and 5.3, D-11, X-5; AC-16, AC-17).</summary>
public sealed class FailureAndRetryTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A turn that wrote a file, started a second call, and broke: the process exited with no result.</summary>
    private static FakeTurn BrokenAfterOneWrite() => new FakeTurn().Session()
        .Emit(ToolEventTests.Write("c1")).Emit(ToolEventTests.Done("c1"))
        .Emit(ToolEventTests.Write("c2", "second.txt"))
        .Emit(new TurnFailed(RunErrorKind.ProcessExited, Retryable: true, RetryAfter: null, "stream_ended"));

    /// <summary>AC-16: the card, the open call closed interrupted, and Retry resumes the session with the fixed text, recording no call again.</summary>
    [Fact]
    public async Task Retry_resumes_the_session_and_repeats_nothing()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(BrokenAfterOneWrite());
        ThreadId thread = await _fixture.StartThreadAsync("Write two files");
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Failed);

        view.Failure.ShouldBe(new FailureCard(RunErrorKind.ProcessExited, CanRetry: true, RetryAfter: null, ToolCallsFinished: 1));
        view.ToolCalls.Select(call => call.Status).ShouldBe([ToolCallStatus.Succeeded, ToolCallStatus.Interrupted]);
        _fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'tool_result' ORDER BY seq").ShouldBe(["succeeded", "interrupted"]);
        _fixture.Column("SELECT kind FROM event WHERE seq > (SELECT max(seq) FROM event WHERE kind = 'tool_call') ORDER BY seq").ShouldBe(["tool_result", "error", "step_finished", "state_changed"]);

        _fixture.Provider.Enqueue(FakeTurn.Reply("Done the second one."));
        (await _fixture.Engine.Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForTurnAsync(userMessages: 2, ThreadState.Done);

        TurnRequest retried = _fixture.Provider.Requests[^1];
        retried.Session.ShouldBe(new ResumeSession(_fixture.Provider.Requests[0].Session.ShouldBeOfType<NewSession>().Id.ToString()));
        retried.AfterPreamble().ShouldBe("Continue from where you stopped. Your last tool call may already have run: check before repeating a change.");
        retried.WorkingDirectory.ShouldBe(_fixture.Provider.Requests[0].WorkingDirectory);
        view.Failure.ShouldBeNull();
        UserMessageItem sent = view.Items.OfType<UserMessageItem>().Last();
        (sent.Text, sent.IsRetry, sent.At.HasValue).ShouldBe((string.Empty, true, true), "DQ-33: a Retry with no note draws the divider alone, with its time");
        _fixture.Column("SELECT json_extract(payload_json, '$.origin') FROM event WHERE kind = 'message' AND json_extract(payload_json, '$.role') = 'user' ORDER BY seq").ShouldBe(["<null>", "retry"]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'tool_call'").ShouldBe(["2"]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'tool_result'").ShouldBe(["2"]);
        view.Items.OfType<RunErrorItem>().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Retry_with_a_note_sends_the_note()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(BrokenAfterOneWrite());
        ThreadId thread = await _fixture.RunThreadAsync("Write two files", ThreadState.Failed);

        (await _fixture.Engine.Threads.RetryAsync(thread, "Only the second file is left.", Token)).ShouldBe(SendBlock.None);
        await _fixture.Provider.RequestedAsync(2);

        _fixture.Provider.Requests[^1].AfterPreamble().ShouldBe("Only the second file is left.");
        _fixture.Provider.Requests[^1].Session.ShouldBeOfType<ResumeSession>();
    }

    /// <summary>AC-17: with no session (the turn broke before one was verified), a new session gets the last typed message.</summary>
    [Fact]
    public async Task Retry_with_no_session_starts_a_new_one_with_the_last_typed_message()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Emit(new TurnFailed(RunErrorKind.TimedOut, Retryable: true, RetryAfter: null, "connect_timeout")));
        ThreadId thread = await _fixture.RunThreadAsync("The original question", ThreadState.Failed);
        _fixture.Column("SELECT provider_session FROM thread").ShouldBe(["<null>"]);

        (await _fixture.Engine.Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForTurnAsync(userMessages: 2, ThreadState.Done);

        _fixture.Provider.Requests[^1].Session.ShouldBeOfType<NewSession>();
        _fixture.Provider.Requests[^1].AfterPreamble().ShouldBe("The original question");
        view.Items.OfType<UserMessageItem>().Last().IsRetry.ShouldBeTrue();
        view.Items.OfType<UserMessageItem>().Last().Text.ShouldBe(string.Empty, "DQ-33: the divider shows the note alone, never the resent message");
    }

    /// <summary>Section 5.2: Core does not offer Retry for these kinds, even when a provider sends one as retryable (the third review added FolderUnsafe and RuntimeManaged; feature 0004 the last two).</summary>
    [Theory]
    [InlineData(RunErrorKind.CredentialRejected)]
    [InlineData(RunErrorKind.RuntimeIncompatible)]
    [InlineData(RunErrorKind.RuntimeNotTrusted)]
    [InlineData(RunErrorKind.ModelUnavailable)]
    [InlineData(RunErrorKind.FolderUnsafe)]
    [InlineData(RunErrorKind.RuntimeManaged)]
    [InlineData(RunErrorKind.SandboxUnavailable)]
    [InlineData(RunErrorKind.WorkspaceMissing)]
    [InlineData(RunErrorKind.SandboxCheckoutGit)]
    public async Task Retry_is_refused_for_an_error_that_cannot_be_retried(RunErrorKind kind)
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Fails(kind, retryable: true, code: "x"));
        ThreadId thread = await _fixture.RunThreadAsync(state: ThreadState.Failed);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Failure is not null);

        view.Failure!.CanRetry.ShouldBeFalse();
        (await _fixture.Engine.Threads.RetryAsync(thread, note: null, Token)).ShouldNotBe(SendBlock.None);
        _fixture.Provider.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Retry_is_refused_for_an_error_the_provider_said_not_to_retry_and_for_a_thread_that_did_not_fail()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Fails(RunErrorKind.ProviderError, retryable: false));
        ThreadId failed = await _fixture.RunThreadAsync(state: ThreadState.Failed);
        ThreadId done = await _fixture.RunThreadAsync("Fine");

        (await _fixture.Engine.Threads.RetryAsync(failed, note: null, Token)).ShouldBe(SendBlock.ThreadBusy);
        (await _fixture.Engine.Threads.RetryAsync(done, note: null, Token)).ShouldBe(SendBlock.ThreadBusy);
        _fixture.Provider.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Retry_after_a_usage_limit_does_not_wait_for_its_reset()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Fails(RunErrorKind.UsageLimit, retryable: true, retryAfter: DateTimeOffset.UtcNow.AddHours(1)));
        _fixture.Provider.Enqueue(FakeTurn.Fails(RunErrorKind.UsageLimit, retryable: true, retryAfter: DateTimeOffset.UtcNow.AddMinutes(-1)));
        ThreadId later = await _fixture.RunThreadAsync("One", ThreadState.Failed);
        ThreadId passed = await _fixture.RunThreadAsync("Two", ThreadState.Failed);

        // Delta 2026-12-01, DQ-18: Retry is enabled at once; a limit that has not reset fails the turn again.
        _fixture.Provider.Enqueue(FakeTurn.Fails(RunErrorKind.UsageLimit, retryable: true, retryAfter: DateTimeOffset.UtcNow.AddHours(1)));
        _fixture.Provider.Enqueue(FakeTurn.Fails(RunErrorKind.UsageLimit, retryable: true, retryAfter: DateTimeOffset.UtcNow.AddHours(1)));
        (await _fixture.Engine.Threads.RetryAsync(later, note: null, Token)).ShouldBe(SendBlock.None);
        (await _fixture.Engine.Threads.RetryAsync(passed, note: null, Token)).ShouldBe(SendBlock.None);
    }

    [Fact]
    public async Task Retry_is_refused_with_the_providers_block()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(BrokenAfterOneWrite());
        ThreadId thread = await _fixture.RunThreadAsync(state: ThreadState.Failed);
        await _fixture.Secrets.DeleteAsync(_fixture.Provider.CredentialKind.Key, SecretPrompt.Never, Token);

        (await _fixture.Engine.Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.CredentialMissing);
        _fixture.Provider.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_failed_thread_the_user_stopped_says_so_and_a_paused_one_does_not()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(BrokenAfterOneWrite());
        ThreadId failed = await _fixture.RunThreadAsync(state: ThreadState.Failed);
        (await AllThreadsRows.RowAsync(_fixture, failed, Token)).StoppedByUser.ShouldBeFalse();
        await _fixture.Engine.Threads.StopAsync(failed, Token);
        TurnGate never = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(never));
        ThreadId paused = await _fixture.StartThreadAsync();
        await never.Reached.WaitAsync(Patience.Limit, Token);
        await _fixture.Engine.Threads.PauseAsync(paused, Token);

        await AllThreadsRows.SaysWhoStoppedItAsync(_fixture, failed, byUser: true, Token);

        Contracts.Workspace.AllThreadsRow row = await AllThreadsRows.RowAsync(_fixture, paused, Token);
        (row.State, row.Reason, row.StoppedByUser).ShouldBe((ThreadState.Stopped, ThreadStateReason.Paused, false));
    }

    /// <summary>AC-17: Stop the thread is Failed to Stopped with reason none; the card goes and the error row stays. A later message continues the session.</summary>
    [Fact]
    public async Task Stop_the_thread_moves_failed_to_stopped_and_removes_the_card()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(BrokenAfterOneWrite());
        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Failed);

        await _fixture.Engine.Threads.StopAsync(thread, Token);
        await view.WaitForStateAsync(ThreadState.Stopped);

        view.Header!.Reason.ShouldBe(ThreadStateReason.None);
        view.Failure.ShouldBeNull();
        view.Items.OfType<RunErrorItem>().ShouldHaveSingleItem();
        _fixture.Column("SELECT state || '/' || coalesce(state_reason, 'none') FROM thread").ShouldBe(["stopped/none"]);
        (await _fixture.Engine.Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.ThreadBusy);

        _fixture.Provider.Enqueue(FakeTurn.Reply("Carrying on."));
        (await _fixture.Engine.Threads.SendAsync(thread, "Carry on", Token)).ShouldBe(SendBlock.None);
        await view.WaitForTurnAsync(userMessages: 2, ThreadState.Done);
        _fixture.Provider.Requests[^1].Session.ShouldBeOfType<ResumeSession>();
    }

    [Fact]
    public async Task Stop_does_nothing_to_a_thread_that_did_not_fail()
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync();

        await _fixture.Engine.Threads.StopAsync(thread, Token);

        _fixture.Column("SELECT state FROM thread").ShouldBe(["done"]);
    }

    [Fact]
    public async Task Sending_from_a_failed_thread_takes_the_card_away()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(BrokenAfterOneWrite());
        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Failed);

        await _fixture.Engine.Threads.SendAsync(thread, "Try something else", Token);
        await view.WaitForTurnAsync(userMessages: 2, ThreadState.Done);

        view.Failure.ShouldBeNull();
    }

    /// <summary>Section 5.2: the card is a projection of the events, so it is there after a restart.</summary>
    [Fact]
    public async Task The_card_survives_a_restart()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(BrokenAfterOneWrite());
        ThreadId thread = await _fixture.RunThreadAsync(state: ThreadState.Failed);

        await _fixture.RestartAsync();

        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        view.Failure.ShouldBe(new FailureCard(RunErrorKind.ProcessExited, CanRetry: true, RetryAfter: null, ToolCallsFinished: 1));
        view.ToolCalls.Select(call => call.Status).ShouldBe([ToolCallStatus.Succeeded, ToolCallStatus.Interrupted]);
    }

    /// <summary>Section 4.2: a call open when the app died is closed interrupted at the next start, and the card counts what finished.</summary>
    [Fact]
    public async Task A_call_open_when_the_app_died_is_closed_at_the_next_start()
    {
        await _fixture.StartAsync();
        TurnGate inCall = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session()
            .Emit(ToolEventTests.Read("c1")).Emit(ToolEventTests.Done("c1"))
            .Emit(ToolEventTests.Write("c2")).Wait(inCall));
        ThreadId thread = await _fixture.StartThreadAsync();
        await inCall.Reached.WaitAsync(TimeSpan.FromSeconds(20), Token);
        await _fixture.Store.FlushAsync(Token);

        await _fixture.StartAfterAKillAsync();

        _fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'tool_result' ORDER BY seq").ShouldBe(["succeeded", "interrupted"]);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        view.Header!.State.ShouldBe(ThreadState.Failed);
        view.Failure.ShouldBe(new FailureCard(RunErrorKind.Interrupted, CanRetry: true, RetryAfter: null, ToolCallsFinished: 1));
        view.ToolCalls.Select(call => call.Status).ShouldBe([ToolCallStatus.Succeeded, ToolCallStatus.Interrupted]);
        inCall.Release();
    }
}
