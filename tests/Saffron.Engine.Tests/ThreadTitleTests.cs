using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0029 (ADR 0070): after a thread starts, the provider's small model is asked for its title, once, in the background.
/// A usable answer replaces the first-line title in the store and everywhere it is shown; anything else leaves it. Against the
/// fake provider, whose title operation the test scripts.
/// </summary>
public sealed class ThreadTitleTests : IAsyncDisposable
{
    private const string TaskText = "please could you look at src/Login.cs and fix the redirect after sign in\nIt loops for ever.";
    private const string FirstLine = "please could you look at src/Login.cs and fix the redirect a";
    private const string Named = "Fix the login redirect";

    private readonly EngineFixture _fixture = new();
    private readonly TaskCompletionSource _settled = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ThreadTitleTests()
    {
        _fixture.Signals.TitleSettled = () => _settled.TrySetResult();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private Task SettledAsync() => _settled.Task.WaitAsync(Patience.Limit, Token);

    private string StoredTitle(ThreadId thread) => _fixture.Column($"SELECT title FROM thread WHERE id = '{thread.Value}'").ShouldHaveSingleItem();

    private void Answer(string? text, string? code = null) =>
        _fixture.Provider.Titles = (_, _, _) => Task.FromResult<TitleReply?>(new TitleReply(text, code));

    private static string RowTitle(WorkspaceSnapshot snapshot, ThreadId thread) => snapshot.Scratchpad.Single(row => row.Id == thread).Title;

    [Fact]
    public async Task A_new_thread_starts_at_once_with_its_first_line_title_while_the_title_call_is_out()
    {
        await _fixture.StartAsync();
        TaskCompletionSource<TitleReply?> held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Titles = (_, _, _) =>
        {
            asked.TrySetResult();
            return held.Task;
        };

        ThreadId thread = await _fixture.StartThreadAsync(TaskText);
        await using ThreadView view = _fixture.Observe(thread);
        await asked.Task.WaitAsync(Patience.Limit, Token);
        await view.WaitForStateAsync(ThreadState.Done);

        // The turn ran to its end while the title call was still out; the title is the first line.
        view.Header!.Title.ShouldBe(FirstLine);
        RowTitle(await WorkspaceTests.SnapshotAsync(_fixture), thread).ShouldBe(FirstLine);
        StoredTitle(thread).ShouldBe(FirstLine);

        held.SetResult(new TitleReply(Named));
        await SettledAsync();
    }

    [Fact]
    public async Task A_usable_title_replaces_the_first_line_in_the_store_the_side_panel_and_the_header()
    {
        await _fixture.StartAsync();
        TaskCompletionSource<TitleReply?> held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Titles = (_, _, _) => held.Task;
        ThreadId thread = await _fixture.StartThreadAsync(TaskText);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(Token);
        bounded.CancelAfter(Patience.Limit);
        await using IAsyncEnumerator<WorkspaceDeltaBatch> deltas = _fixture.Engine.Workspace.ObserveAsync(bounded.Token).GetAsyncEnumerator(bounded.Token);
        (await deltas.MoveNextAsync()).ShouldBeTrue();

        held.SetResult(new TitleReply("\"**" + Named + "**\""));

        await view.WaitForAsync(seen => seen.Header?.Title == Named);
        ThreadRowChanged changed = await NextRowChangeAsync(deltas);
        changed.Row.Title.ShouldBe(Named);
        changed.Row.Id.ShouldBe(thread);
        await SettledAsync();
        StoredTitle(thread).ShouldBe(Named);
        RowTitle(await WorkspaceTests.SnapshotAsync(_fixture), thread).ShouldBe(Named);
    }

    [Fact]
    public async Task The_title_survives_a_restart()
    {
        await _fixture.StartAsync();
        Answer(Named);
        ThreadId thread = await _fixture.RunThreadAsync(TaskText);
        await SettledAsync();

        await _fixture.RestartAsync();

        RowTitle(await WorkspaceTests.SnapshotAsync(_fixture), thread).ShouldBe(Named);
        _fixture.Provider.TitleRequests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task The_call_is_sent_the_task_fenced_as_data_in_a_folder_of_its_own_with_the_turns_credential_and_pin()
    {
        await _fixture.StartAsync();
        Answer(Named);

        ThreadId thread = await _fixture.RunThreadAsync(TaskText);
        await SettledAsync();

        TitleRequest request = _fixture.Provider.TitleRequests.ShouldHaveSingleItem();
        request.Message.ShouldStartWith("Write a short title");
        int fence = request.Message.IndexOf("```text\n", StringComparison.Ordinal);
        fence.ShouldBeGreaterThan(0);
        request.Message.IndexOf(TaskText, StringComparison.Ordinal).ShouldBeGreaterThan(fence);
        request.WorkingDirectory.ShouldNotBe(_fixture.Paths.ScratchDirectory(thread.Value));
        request.ProviderStateDirectory.ShouldNotBe(_fixture.Paths.ProviderStateDirectory("fake", thread.Value));
        request.Credential.ShouldBe(_fixture.Provider.CredentialKind);
        TurnRequest turn = _fixture.Provider.Requests.ShouldHaveSingleItem();
        request.Runtime.ShouldBe(turn.Runtime);
        request.RuntimeUntestedAllowed.ShouldBe(turn.RuntimeUntestedAllowed);
    }

    [Fact]
    public async Task The_call_leaves_no_folder_or_runtime_file_behind()
    {
        await _fixture.StartAsync();
        Answer(Named);

        await _fixture.RunThreadAsync(TaskText);
        await SettledAsync();

        TitleRequest request = _fixture.Provider.TitleRequests.ShouldHaveSingleItem();
        Directory.Exists(request.WorkingDirectory).ShouldBeFalse();
        Directory.Exists(request.ProviderStateDirectory).ShouldBeFalse();
        _fixture.Provider.Deleted.ShouldContain(deleted => deleted.ProviderStateDirectory == request.ProviderStateDirectory);
    }

    [Fact]
    public async Task The_title_is_asked_for_once_per_thread_not_on_later_messages()
    {
        await _fixture.StartAsync();
        Answer(Named);
        ThreadId thread = await _fixture.RunThreadAsync(TaskText);
        await SettledAsync();

        await using ThreadView view = _fixture.Observe(thread);
        await _fixture.Engine.Threads.SendAsync(thread, "And another thing", Token);
        await view.WaitForTurnAsync(2, ThreadState.Done);

        _fixture.Provider.TitleRequests.Count.ShouldBe(1);
        StoredTitle(thread).ShouldBe(Named);
    }

    [Fact]
    public async Task Each_thread_gets_its_own_title()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Titles = (request, _, _) => Task.FromResult<TitleReply?>(
            new TitleReply(request.Message.Contains("first", StringComparison.Ordinal) ? "First named" : "Second named"));
        TaskCompletionSource both = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int settled = 0;
        _fixture.Signals.TitleSettled = () =>
        {
            if (Interlocked.Increment(ref settled) == 2)
            {
                both.TrySetResult();
            }
        };

        ThreadId first = await _fixture.RunThreadAsync("The first task");
        ThreadId second = await _fixture.RunThreadAsync("The second task");
        await both.Task.WaitAsync(Patience.Limit, Token);

        StoredTitle(first).ShouldBe("First named");
        StoredTitle(second).ShouldBe("Second named");
    }

    [Theory]
    [InlineData(null, "credential_missing")]
    [InlineData(null, "api_status_500")]
    [InlineData("", null)]
    [InlineData("   \n  ", null)]
    [InlineData("\"\"", null)]
    [InlineData(null, null)]
    public async Task A_failed_or_empty_answer_leaves_the_first_line_title(string? text, string? code)
    {
        await _fixture.StartAsync();
        Answer(text, code);

        ThreadId thread = await _fixture.RunThreadAsync(TaskText);
        await SettledAsync();

        StoredTitle(thread).ShouldBe(FirstLine);
        RowTitle(await WorkspaceTests.SnapshotAsync(_fixture), thread).ShouldBe(FirstLine);
    }

    [Fact]
    public async Task A_call_that_throws_leaves_the_first_line_title_and_the_thread_unharmed()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Titles = (_, _, _) => throw new IOException("The runtime could not be started.");

        ThreadId thread = await _fixture.RunThreadAsync(TaskText);
        await SettledAsync();

        StoredTitle(thread).ShouldBe(FirstLine);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        view.Failure.ShouldBeNull();
    }

    [Fact]
    public async Task A_long_answer_is_cut_to_sixty_characters()
    {
        await _fixture.StartAsync();
        Answer(string.Concat(Enumerable.Repeat("Refactor ", 34)));

        ThreadId thread = await _fixture.RunThreadAsync(TaskText);
        await SettledAsync();

        string stored = StoredTitle(thread);
        stored.Length.ShouldBeLessThanOrEqualTo(60);
        stored.ShouldStartWith("Refactor Refactor");
    }

    [Fact]
    public async Task An_answer_over_several_lines_keeps_only_its_first()
    {
        await _fixture.StartAsync();
        Answer("# " + Named + "\nThis names the task.");

        ThreadId thread = await _fixture.RunThreadAsync(TaskText);
        await SettledAsync();

        StoredTitle(thread).ShouldBe(Named);
    }

    [Fact]
    public async Task A_provider_without_the_operation_keeps_the_first_line_and_makes_no_folder()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Titles = null;

        ThreadId thread = await _fixture.RunThreadAsync(TaskText);
        await SettledAsync();

        StoredTitle(thread).ShouldBe(FirstLine);
        _fixture.Provider.Deleted.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_call_that_does_not_answer_in_time_is_cancelled_and_leaves_the_first_line()
    {
        // A clock moved by hand, in a fixture of the test's own: the thread's turn is left at work, which the timeout does not touch.
        ManualTimeProvider time = new();
        TaskCompletionSource settled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using EngineFixture fixture = new(time);
        fixture.Signals.TitleSettled = () => settled.TrySetResult();
        await fixture.StartAsync();
        TaskCompletionSource<CancellationToken> asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Provider.Titles = async (_, _, cancellationToken) =>
        {
            asked.TrySetResult(cancellationToken);
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new TitleReply(Named);
        };
        ThreadId thread = await fixture.StartThreadAsync(TaskText);
        CancellationToken call = await asked.Task.WaitAsync(Patience.Limit, Token);

        time.Advance(TimeSpan.FromSeconds(19));
        call.IsCancellationRequested.ShouldBeFalse();
        time.Advance(TimeSpan.FromSeconds(1));

        await settled.Task.WaitAsync(Patience.Limit, Token);
        call.IsCancellationRequested.ShouldBeTrue();
        fixture.Column($"SELECT title FROM thread WHERE id = '{thread.Value}'").ShouldBe([FirstLine]);
    }

    [Fact]
    public async Task Deleting_the_thread_cancels_the_call_and_a_late_answer_changes_nothing()
    {
        await _fixture.StartAsync();
        TaskCompletionSource<CancellationToken> asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Titles = async (_, _, cancellationToken) =>
        {
            asked.TrySetResult(cancellationToken);

            // A runtime that answers anyway once it is told to stop.
            await Task.Delay(Timeout.Infinite, cancellationToken).ContinueWith(_ => { }, TaskScheduler.Default);
            return new TitleReply(Named);
        };
        ThreadId thread = await _fixture.RunThreadAsync(TaskText);
        CancellationToken call = await asked.Task.WaitAsync(Patience.Limit, Token);

        await _fixture.Engine.Threads.DeleteAsync(thread, Token);

        call.IsCancellationRequested.ShouldBeTrue();
        _settled.Task.IsCompleted.ShouldBeTrue();
        _fixture.Column($"SELECT count(*) FROM thread WHERE id = '{thread.Value}'").ShouldBe(["0"]);
        (await WorkspaceTests.SnapshotAsync(_fixture)).Scratchpad.ShouldNotContain(row => row.Id == thread);
        TitleRequest request = _fixture.Provider.TitleRequests.ShouldHaveSingleItem();
        Directory.Exists(request.WorkingDirectory).ShouldBeFalse();
    }

    [Fact]
    public async Task Quitting_cancels_a_call_still_out()
    {
        await _fixture.StartAsync();
        TaskCompletionSource<CancellationToken> asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Titles = async (_, _, cancellationToken) =>
        {
            asked.TrySetResult(cancellationToken);
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new TitleReply(Named);
        };
        ThreadId thread = await _fixture.RunThreadAsync(TaskText);
        CancellationToken call = await asked.Task.WaitAsync(Patience.Limit, Token);

        await _fixture.CloseAsync();

        call.IsCancellationRequested.ShouldBeTrue();
        _settled.Task.IsCompleted.ShouldBeTrue();
        StoredTitle(thread).ShouldBe(FirstLine);
    }

    [Fact]
    public async Task A_thread_the_provider_refuses_makes_no_title_call()
    {
        _fixture.Secrets.DeleteAsync(_fixture.Provider.CredentialKind.Key, Saffron.Core.Secrets.SecretPrompt.Never, CancellationToken.None).IsCompleted.ShouldBeTrue();
        await _fixture.StartAsync();
        Answer(Named);

        StartThreadResult result = await _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), TaskText, Token);

        result.ShouldBe(new ThreadRefused(SendBlock.CredentialMissing));
        _fixture.Provider.TitleRequests.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_log_says_how_the_call_ended_and_never_the_task_or_the_title()
    {
        const string TaskCanary = "task-canary-wombat-8812";
        const string TitleCanary = "Title canary numbat";
        await _fixture.StartAsync();
        Answer(TitleCanary);

        await _fixture.RunThreadAsync("Look into the " + TaskCanary);
        await SettledAsync();
        await _fixture.CloseAsync();

        string logs = string.Concat(Directory.GetFiles(_fixture.LogDirectory).Select(File.ReadAllText));
        logs.ShouldContain("Thread title call ended");
        logs.ShouldContain("\"Outcome\":\"named\"");
        EngineFixture.FilesContaining(_fixture.LogDirectory, TaskCanary).ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.LogDirectory, TitleCanary).ShouldBeEmpty();
    }

    private static async Task<ThreadRowChanged> NextRowChangeAsync(IAsyncEnumerator<WorkspaceDeltaBatch> deltas)
    {
        while (await deltas.MoveNextAsync())
        {
            if (deltas.Current.Deltas.OfType<ThreadRowChanged>().FirstOrDefault(changed => changed.Row.Title == Named) is { } changed)
            {
                return changed;
            }
        }

        throw new ShouldAssertException("The workspace stream ended before the title changed.");
    }
}
