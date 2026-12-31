using System.Collections.Concurrent;
using System.Text.Json;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Commands;
using Saffron.Core.Commands.Registry;
using Saffron.Core.Git;
using Saffron.Core.Permissions;
using Saffron.Core.Projects;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0046 (ADR 0086), build step 2: in a thread where the user turned it on, a model answers a command's approval before they are asked. Against a real SQLite file,
/// the fake provider and the stand-in sandbox; no model is asked.
/// </summary>
public sealed class CheckerTests : IAsyncDisposable
{
    private const string Download = "curl -q -o page.html https://docs.example.com/page";

    private CheckerWorld _world = new();

    public async ValueTask DisposeAsync()
    {
        _held.ForEach(held => held.TrySetResult(null));
        await _world.DisposeAsync();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private EngineFixture Fixture => _world.Fixture;

    private int Checks => Fixture.Provider.CheckRequests.Count;

    private List<string> Kinds() => Fixture.Column("SELECT kind FROM event WHERE kind IN ('tool_call', 'request', 'decision', 'tool_result') ORDER BY seq");

    private List<string> Decisions(string field = "$.by") => Fixture.Column($"SELECT coalesce(json_extract(payload_json, '{field}'), 'absent') FROM event WHERE kind = 'decision' ORDER BY seq");

    private ToolCallItem Row(string command) => _world.View.ToolCalls.Single(row => row.Run?.Text == command);

    /// <summary>A check that is out until <paramref name="held"/> is answered, whatever becomes of its token.</summary>
    private Task HoldCheck(TaskCompletionSource<CheckReply?> held)
    {
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.Provider.Checks = (_, _, _) =>
        {
            asked.TrySetResult();
            return held.Task;
        };
        return asked.Task;
    }

    private readonly List<TaskCompletionSource<CheckReply?>> _held = [];

    private TaskCompletionSource<CheckReply?> Held()
    {
        TaskCompletionSource<CheckReply?> held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _held.Add(held);
        return held;
    }

    // AC-1

    [Fact]
    public async Task It_is_off_in_a_new_thread_and_the_user_is_asked_as_ever()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync(on: false);

        (Task<CommandReply> reply, ApprovalCard card) = await _world.CardAsync("echo hi");

        (Checks, card.Checker).ShouldBe((0, null));
        await _world.AnswerAsync(card, ApprovalAnswer.AllowOnce);
        (await reply).Text.ShouldBe("hi");
        Fixture.Column("SELECT coalesce(json_extract(payload_json, '$.checker'), 'absent') FROM event WHERE kind = 'request'").ShouldBe(["absent"]);
    }

    [Fact]
    public async Task It_is_kept_with_the_thread_across_a_restart_and_the_event_names_the_model()
    {
        await _world.StartAsync();
        await _world.EndAsync();

        await Fixture.RestartAsync();

        (await Fixture.Store.ReadCheckerAsync(_world.Thread.Value, Token)).ShouldBe(new ThreadCheckerRecord("fake-default", CheckerWorld.Passed, Untested: false));
        Fixture.Column("SELECT payload_json FROM event WHERE kind = 'checker_switched'").ShouldBe(["""{"on":true,"model":"fake-1-default","untested":false}"""]);
        _world.Threads.CheckerIn(_world.Thread).ShouldNotBeNull();
    }

    [Fact]
    public async Task Turned_off_it_answers_nothing_more_and_stays_off()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync();

        (await _world.Threads.SetCheckerAsync(_world.Thread, choice: null, Token)).ShouldBe(CheckerSwitchResult.Done);

        (_, ApprovalCard card) = await _world.CardAsync("echo hi");
        (Checks, card.Checker, await Fixture.Store.ReadCheckerAsync(_world.Thread.Value, Token)).ShouldBe((0, null, null));
    }

    // AC-11 to AC-14, AC-17

    [Fact]
    public async Task An_allow_lets_that_one_run_through_with_no_card_and_no_notification()
    {
        _world.Answers(CheckerWorld.Said("allow", "It only prints."));
        await _world.StartAsync();

        (await _world.RunAsync("echo hi")).ShouldBe(new CommandReply("hi", IsError: false, Allowed: true));
        (await _world.RunAsync("echo hi")).Allowed.ShouldBeTrue();

        await _world.EndAsync();
        Checks.ShouldBe(2);
        ToolCallItem row = Row("echo hi", first: true);
        (row.Checker, row.Decision).ShouldBe((new CheckerNote(CheckerDecision.Allowed, "It only prints."), ToolCallDecision.None), "the row never says that the user allowed it");
        Decisions().ShouldBe(["checker", "checker"]);
        Kinds().ShouldNotContain("request");
        Fixture.Notifier.Asking.ShouldBeEmpty();
        _world.View.Batches.SelectMany(batch => batch.Deltas).OfType<HeaderChanged>().ShouldNotContain(changed => changed.Header.State == ThreadState.NeedsYou);
    }

    private ToolCallItem Row(string command, bool first) => first ? _world.View.ToolCalls.First(row => row.Run?.Text == command) : Row(command);

    [Fact]
    public async Task The_row_says_that_it_decides_and_the_call_is_stored_before_it_is_asked()
    {
        TaskCompletionSource<CheckReply?> held = Held();
        Task asked = HoldCheck(held);
        await _world.StartAsync();

        Task<CommandReply> reply = _world.RunAsync("echo hi");
        await asked.WaitAsync(Patience.Limit, Token);

        await _world.View.WaitForAsync(view => view.ToolCalls.Any(row => row.Checker == new CheckerNote(CheckerDecision.Deciding)));
        (Row("echo hi").Status, _world.View.Header!.State, Fixture.CommandSandbox.Started.Count - Fixture.CommandSandbox.SelfTests).ShouldBe((ToolCallStatus.Running, ThreadState.Working, 0));
        Kinds().ShouldBe(["tool_call"]);
        held.SetResult(CheckerWorld.Said("allow"));
        (await reply).Text.ShouldBe("hi");
        Kinds().ShouldBe(["tool_call", "decision"]);
    }

    [Fact]
    public async Task A_refusal_goes_to_the_agent_as_the_checkers_and_its_reason_is_kept_apart_from_a_note()
    {
        List<CommandReply> replies = [];
        PermissionRequest request = FakeAsk.Command("c0", "rm notes.txt").Request;
        TaskCompletionSource on = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _world.Answers(CheckerWorld.Said("deny", "Nobody asked\\nto lose \\u202E the notes."));
        await _world.StartAsync(before: turn => turn.Host(async (_, cancellationToken) => await on.Task.WaitAsync(cancellationToken)).Run(request, replies), waits: false);
        await _world.TurnOnAsync(working: false);
        on.SetResult();
        await _world.EndAsync();

        const string Reason = "Nobody asked to lose \\u{202E} the notes.";
        replies.ShouldBe([new CommandReply(PermissionMessages.CheckerRefused(Reason), IsError: true, Allowed: false)]);
        PermissionMessages.CheckerRefused(Reason).ShouldStartWith("Saffron's checker refused this, not the user: " + Reason);
        ToolCallItem row = Row("rm notes.txt");
        (row.Status, row.Checker, row.Tail).ShouldBe((ToolCallStatus.Refused, new CheckerNote(CheckerDecision.Refused, Reason), "Refused for you: " + Reason));
        (Decisions("$.note")[0], Decisions("$.note_chars")[0], Decisions("$.checker.reason")[0]).ShouldBe(("absent", "0", Reason));
    }

    [Fact]
    public async Task What_it_left_to_the_user_comes_as_a_card_with_its_reason()
    {
        _world.Answers(CheckerWorld.Said("ask_user", "You know which one."));
        await _world.StartAsync();

        (Task<CommandReply> reply, ApprovalCard card) = await _world.CardAsync("echo hi");

        (card.Checker!.Why, card.Checker.Reason).ShouldBe((CheckerCardReason.LeftToYou, "You know which one."));
        Row("echo hi").Checker.ShouldBeNull();
        await _world.AnswerAsync(card, ApprovalAnswer.AllowOnce);
        (await reply).Text.ShouldBe("hi");
        _world.Codes().ShouldBe(["left_to_user"]);
        (Decisions().ShouldHaveSingleItem(), Decisions("$.command").ShouldHaveSingleItem()).ShouldBe(("user", "1"));
    }

    [Fact]
    public async Task A_decision_the_store_refuses_lets_nothing_run()
    {
        await using CheckerWorld world = new();
        InterceptingStore? store = null;
        world.Fixture.WrapStore = inner => store = new InterceptingStore(inner);
        world.Answers(CheckerWorld.Said("allow"));
        await world.StartAsync();
        store!.HoldWrite = command => command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Decision) ? Task.FromException(new InvalidOperationException("The disk is full.")) : null;

        await Should.ThrowAsync<InvalidOperationException>(() => world.RunAsync("echo hi"));

        (world.Fixture.CommandSandbox.Started.Count - world.Fixture.CommandSandbox.SelfTests).ShouldBe(0);
        await world.View.WaitForAsync(view => view.ToolCalls.Any(row => row is { Status: ToolCallStatus.Denied, Checker: null }));
        store.HoldWrite = null;
    }

    // AC-10 and infosec's 4: no answer, or none that can be used.

    public static TheoryData<string, string> NoAnswers => new()
    {
        { "none", "failed" }, { "failure", "failed" }, { "used_up", "failed" }, { "throws", "failed" }, { "declined", "declined" }, { "prose", "unread" }, { "extra", "unread" },
    };

    [Theory]
    [MemberData(nameof(NoAnswers))]
    public async Task With_no_answer_the_user_is_asked_at_once_and_it_isnt_tried_again(string kind, string code)
    {
        Fixture.Provider.Checks = (_, _, _) => kind switch
        {
            "none" => Task.FromResult<CheckReply?>(null),
            "failure" => Task.FromResult<CheckReply?>(new CheckReply(null, "fake_failure")),
            "used_up" => Task.FromResult<CheckReply?>(new CheckReply(null, "fake_limit") { FailureKind = RunErrorKind.UsageLimit }),
            "declined" => Task.FromResult<CheckReply?>(new CheckReply(null, "fake_declined") { WasDeclined = true, Model = CheckerWorld.Passed }),
            "prose" => Task.FromResult<CheckReply?>(new CheckReply("I would allow it.") { Model = CheckerWorld.Passed }),
            "extra" => Task.FromResult<CheckReply?>(CheckerWorld.Said("allow") with { Text = CheckerWorld.Said("allow").Text + " Sure." }),
            _ => throw new InvalidOperationException("secret words"),
        };
        await _world.StartAsync();

        (_, ApprovalCard card) = await _world.CardAsync("echo hi");

        (card.Checker!.Why, card.Checker.Reason, card.Checker.Refused.Count, Checks).ShouldBe((kind == "declined" ? CheckerCardReason.Declined : CheckerCardReason.CouldNotAnswer, null, 0, 1));
        _world.Codes().ShouldBe([code]);
        _world.Log().ShouldNotContain("secret words");
    }

    [Fact]
    public async Task A_provider_that_cant_be_used_now_is_not_called()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync();
        Fixture.Secrets.Problem = Saffron.Contracts.Common.SecretStoreProblem.Locked;

        (_, ApprovalCard card) = await _world.CardAsync("echo hi");

        (card.Checker!.Why, Checks).ShouldBe((CheckerCardReason.CouldNotAnswer, 0));
        _world.Codes().ShouldBe(["provider_blocked"]);
    }

    [Fact]
    public async Task A_declined_answer_counts_as_no_refusal()
    {
        _world.Answers(new CheckReply(null, "fake_declined") { WasDeclined = true, Model = CheckerWorld.Passed });
        await _world.StartAsync();
        for (int time = 0; time < 4; time++)
        {
            (Task<CommandReply> reply, ApprovalCard card) = await _world.CardAsync("echo " + time);
            card.Checker!.Why.ShouldBe(CheckerCardReason.Declined);
            await _world.AnswerAsync(card, ApprovalAnswer.Deny);
            await reply;
        }

        Checks.ShouldBe(4);
    }

    [Fact]
    public async Task After_twenty_seconds_the_user_is_asked_though_its_process_is_still_going()
    {
        ShiftableTimeProvider time = new();
        await _world.DisposeAsync();
        _world = new CheckerWorld(time);
        TaskCompletionSource<CheckReply?> held = Held();
        Task asked = HoldCheck(held);
        await _world.StartAsync();
        Task<CommandReply> reply = _world.RunAsync("echo hi");
        await asked.WaitAsync(Patience.Limit, Token);

        time.Advance(ThreadEngine.CheckerPatience);

        await _world.View.WaitWhileAtWorkAsync(view => view.Approval is not null);
        _world.View.Approval!.Checker!.Why.ShouldBe(CheckerCardReason.CouldNotAnswer);
        ThreadEngine.CheckerPatience.ShouldBe(TimeSpan.FromSeconds(20));

        // The answer that comes too late changes nothing.
        held.SetResult(CheckerWorld.Said("allow"));
        await _world.AnswerAsync(_world.View.Approval, ApprovalAnswer.Deny);
        (await reply).Allowed.ShouldBeFalse();
        _world.Codes().ShouldBe(["timed_out"]);
    }

    // AC-3 and AC-12a: an answer that no longer fits.

    [Fact]
    public async Task Turned_off_while_it_decides_its_answer_is_dropped_and_the_user_is_asked()
    {
        TaskCompletionSource<CheckReply?> held = Held();
        Task asked = HoldCheck(held);
        await _world.StartAsync();
        Task<CommandReply> reply = _world.RunAsync("echo hi");
        await asked.WaitAsync(Patience.Limit, Token);

        await _world.Threads.SetCheckerAsync(_world.Thread, choice: null, Token);

        await _world.View.WaitWhileAtWorkAsync(view => view.Approval is not null);
        held.SetResult(CheckerWorld.Said("allow"));
        _world.View.Approval!.Checker.ShouldBeNull();
        reply.IsCompleted.ShouldBeFalse();
        _world.Codes().ShouldBe(["switched_off"]);
    }

    [Fact]
    public async Task An_answer_from_before_the_model_was_changed_is_dropped()
    {
        TaskCompletionSource<CheckReply?> held = Held();
        Task asked = HoldCheck(held);
        await _world.StartAsync();
        _ = _world.RunAsync("echo hi");
        await asked.WaitAsync(Patience.Limit, Token);

        (await Fixture.Engine.CheckerModels.SetAsync("fake-large", warned: true, Token)).ShouldBe(CheckerModelChange.Set);
        held.SetResult(CheckerWorld.Said("allow"));

        await _world.View.WaitWhileAtWorkAsync(view => view.Approval is not null);
        _world.Codes().ShouldBe(["changed"]);

        // Feature 0056, AC-2: nor are its words kept, which no card shows.
        Fixture.Column("SELECT count(*) FROM event WHERE kind = 'request' AND (json_extract(payload_json, '$.checker_reason') IS NOT NULL OR json_extract(payload_json, '$.checker_model') IS NOT NULL)").ShouldBe(["0"]);

        // And the next one waits until the user confirms the model.
        (_, ApprovalCard card) = (0, _world.View.Approval!);
        await _world.AnswerAsync(card, ApprovalAnswer.Deny);
        (_, ApprovalCard next) = await _world.CardAsync("echo more");
        (next.Checker!.Why, next.Checker.Model, Checks).ShouldBe((CheckerCardReason.ConfirmModel, CheckerWorld.Untested, 1));
    }

    [Fact]
    public async Task An_answer_from_before_the_user_confirmed_it_anew_is_dropped()
    {
        TaskCompletionSource<CheckReply?> held = Held();
        Task asked = HoldCheck(held);
        await _world.StartAsync();
        Task<CommandReply> reply = _world.RunAsync("echo hi");
        await asked.WaitAsync(Patience.Limit, Token);

        await _world.TurnOnAsync();
        held.SetResult(CheckerWorld.Said("allow"));

        await _world.View.WaitWhileAtWorkAsync(view => view.Approval is not null);
        (_world.Codes().ShouldHaveSingleItem(), reply.IsCompleted).ShouldBe(("changed", false));
    }

    [Fact]
    public async Task A_line_the_last_commit_no_longer_lists_when_it_answers_is_the_users()
    {
        const string File = "check: make check\n";
        TaskCompletionSource<CheckReply?> held = Held();
        Task asked = HoldCheck(held);
        Fixture.Git.CommittedFiles[".saffron/commands.yml"] = File;
        await _world.StartAsync(project: async () =>
        {
            string project = await _world.ProjectAsync(File);
            await Fixture.AcceptCommandsFileAsync(project, File);
            return project;
        });
        Task<CommandReply> reply = _world.RunAsync("make check");
        await asked.WaitAsync(Patience.Limit, Token);

        Fixture.Git.CommittedFiles.Remove(".saffron/commands.yml").ShouldBeTrue();
        held.SetResult(CheckerWorld.Said("allow"));

        await _world.View.WaitWhileAtWorkAsync(view => view.Approval is not null);
        (_world.Codes()[^1], reply.IsCompleted).ShouldBe(("changed", false));
    }

    /// <summary>The rule it was asked under counts too, not only that the rules still ask (infosec, 2026-12-28).</summary>
    [Fact]
    public async Task An_answer_given_under_another_rule_is_dropped()
    {
        const string File = "check: make check\n";
        TaskCompletionSource<CheckReply?> held = Held();
        Task asked = HoldCheck(held);
        Fixture.Git.CommittedFiles[".saffron/commands.yml"] = File;
        await _world.StartAsync(project: async () =>
        {
            string project = await _world.ProjectAsync(File);
            await Fixture.AcceptCommandsFileAsync(project, File);
            return project;
        });
        _ = _world.RunAsync("make check");
        await asked.WaitAsync(Patience.Limit, Token);

        // The commit changes after the answer's own look at it, and before the rules are asked again.
        int reads = 0;
        Fixture.Git.BeforeCommittedRead = () => ++reads == 1;
        held.SetResult(CheckerWorld.Said("allow"));

        await _world.View.WaitWhileAtWorkAsync(view => view.Approval is not null);
        (_world.Codes()[^1], reads).ShouldBe(("changed", 2));
    }

    [Theory]
    [InlineData(ApprovalAnswer.Deny)]
    [InlineData(ApprovalAnswer.AllowOnce)]
    public async Task The_users_answer_to_a_commands_card_is_stored_as_one_so_that_the_counts_begin_again(ApprovalAnswer answer)
    {
        await _world.StartAsync(on: false);
        (Task<CommandReply> reply, ApprovalCard card) = await _world.CardAsync("echo hi");

        await _world.AnswerAsync(card, answer);
        await reply;

        Fixture.Column("SELECT json_extract(payload_json, '$.command') FROM event WHERE kind = 'decision'").ShouldBe(["1"]);
    }

    [Fact]
    public async Task What_the_rules_allow_by_then_is_theirs_and_not_its_own()
    {
        TaskCompletionSource<CheckReply?> held = Held();
        await _world.StartAsync(on: false);
        (Task<CommandReply> first, ApprovalCard card) = await _world.CardAsync("ls");
        await _world.Threads.SetCheckerAsync(_world.Thread, new CheckerChoice(CheckerWorld.Passed, Warned: false), Token);
        Task asked = HoldCheck(held);
        Task<CommandReply> second = _world.RunAsync("cat /dev/null");
        await asked.WaitAsync(Patience.Limit, Token);

        await _world.AnswerAsync(card, ApprovalAnswer.AllowForThread);
        await first;
        held.SetResult(CheckerWorld.Said("deny"));

        (await second).Allowed.ShouldBeTrue();
        Decisions().ShouldBe(["user", PermissionBy.ThreadAllowance]);
    }

    // AC-12b and AC-18

    [Fact]
    public async Task One_request_is_checked_at_a_time_and_in_order()
    {
        TaskCompletionSource<CheckReply?> first = Held();
        List<string> order = [];
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int under = 0;
        Fixture.Provider.Checks = async (request, _, _) =>
        {
            Interlocked.Increment(ref under).ShouldBe(1);
            order.Add(request.Message.Contains("echo a", StringComparison.Ordinal) ? "a" : request.Message.Contains("echo b", StringComparison.Ordinal) ? "b" : "c");
            asked.TrySetResult();
            CheckReply? reply = order.Count == 1 ? await first.Task : CheckerWorld.Said("allow");
            Interlocked.Decrement(ref under);
            return reply;
        };
        await _world.StartAsync();
        Task<CommandReply> a = _world.RunAsync("echo a");
        await asked.Task.WaitAsync(Patience.Limit, Token);
        Task<CommandReply> b = _world.RunAsync("echo b");
        await _world.View.WaitForAsync(view => view.ToolCalls.Count == 2);
        Task<CommandReply> c = _world.RunAsync("echo c");
        await _world.View.WaitForAsync(view => view.ToolCalls.Count(row => row.Checker?.Decision == CheckerDecision.Deciding) == 3);
        Checks.ShouldBe(1);

        first.SetResult(CheckerWorld.Said("allow"));

        (await Task.WhenAll(a, b, c)).ShouldAllBe(reply => reply.Allowed);
        order.ShouldBe(["a", "b", "c"]);
    }

    /// <summary>A check whose process ends only when it is told to, and then takes a moment that the test holds.</summary>
    private (Task Asked, Task Stopping, TaskCompletionSource Gone, Func<IReadOnlyList<string>> Folders) SlowToStop()
    {
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource stopping = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource gone = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.Provider.Checks = async (_, _, cancellationToken) =>
        {
            TaskCompletionSource cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await using CancellationTokenRegistration told = cancellationToken.Register(() => cancelled.TrySetResult());
            asked.TrySetResult();
            await cancelled.Task;
            stopping.TrySetResult();
            await gone.Task;
            throw new OperationCanceledException(cancellationToken);
        };
        return (asked.Task, stopping.Task, gone, () => [.. Fixture.Provider.CheckRequests.SelectMany(request => new[] { request.WorkingDirectory, request.ProviderStateDirectory }).Where(Directory.Exists)]);
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("delete")]
    [InlineData("quit")]
    public async Task Stopping_deleting_and_quitting_wait_for_its_process_and_folders(string how)
    {
        (Task asked, Task stopping, TaskCompletionSource gone, Func<IReadOnlyList<string>> folders) = SlowToStop();
        await _world.StartAsync();
        Task<CommandReply> reply = _world.RunAsync("echo hi");
        await asked.WaitAsync(Patience.Limit, Token);
        folders().Count.ShouldBe(2);

        Task ending = how switch
        {
            "stop" => Fixture.Engine.Threads.PauseAsync(_world.Thread, Token),
            "delete" => Fixture.Engine.Threads.DeleteAsync(_world.Thread, Token),
            _ => Fixture.CloseAsync(),
        };
        await stopping.WaitAsync(Patience.Limit, Token);
        (await Fixture.Store.ReadCheckerAsync(_world.Thread.Value, Token)).ShouldNotBeNull();
        await Fixture.Store.FlushAsync(Token);
        (ending.IsCompleted, _world.View.Removed, _world.View.Header!.State).ShouldBe((false, false, ThreadState.Working));
        gone.SetResult();
        await ending.WaitAsync(Patience.Limit, Token);
        if (how == "stop")
        {
            await _world.View.WaitForStateAsync(ThreadState.Stopped);
        }

        folders().ShouldBeEmpty();
        (await reply.ContinueWith(task => task is { IsCompletedSuccessfully: true, Result.Allowed: true }, TaskScheduler.Default)).ShouldBeFalse();
        (Fixture.CommandSandbox.Started.Count - Fixture.CommandSandbox.SelfTests).ShouldBe(0);
        if (how != "delete")
        {
            Fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'tool_result'").ShouldBe(["interrupted"]);
            Decisions().ShouldBeEmpty();
        }
    }

    /// <summary>Between the last look at the request and the call: nothing is sent any more.</summary>
    [Theory]
    [InlineData("stop")]
    [InlineData("delete")]
    [InlineData("quit")]
    [InlineData("switch off")]
    public async Task Nothing_is_sent_once_the_turn_is_ending_or_the_switch_is_off(string how)
    {
        TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource go = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConcurrentQueue<Task> started = [];
        Fixture.Signals.CheckStarted = started.Enqueue;
        Fixture.Signals.BeforeCheck = () =>
        {
            reached.TrySetResult();
            return go.Task;
        };
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync();
        Task<CommandReply> reply = _world.RunAsync("echo hi");
        await reached.Task.WaitAsync(Patience.Limit, Token);

        // The turn's end doesn't wait for a request that has no call yet, so each of these is over while this one is held.
        await (how switch
        {
            "stop" => Fixture.Engine.Threads.PauseAsync(_world.Thread, Token),
            "delete" => Fixture.Engine.Threads.DeleteAsync(_world.Thread, Token),
            "quit" => Fixture.CloseAsync(),
            _ => _world.Threads.SetCheckerAsync(_world.Thread, choice: null, Token),
        }).WaitAsync(Patience.Limit, Token);
        go.SetResult();
        if (how == "switch off")
        {
            await _world.View.WaitWhileAtWorkAsync(view => view.Approval is not null);
            _world.Codes().ShouldBe(["switched_off"]);
            reply.IsCompleted.ShouldBeFalse();
        }
        else
        {
            await Task.WhenAny(reply).WaitAsync(Patience.Limit, Token);
            (reply.IsCompletedSuccessfully && (await reply).Allowed).ShouldBeFalse();
        }

        // One that was started may send a moment later, or be too late to: it is over before this looks.
        await Task.WhenAll(started).WaitAsync(Patience.Limit, Token);
        Checks.ShouldBe(0);
        started.ShouldBeEmpty();
    }

    /// <summary>AC-12b: also after its time was up, when the user has the card already.</summary>
    [Fact]
    public async Task The_next_request_isnt_sent_while_the_last_ones_process_is_still_going()
    {
        ShiftableTimeProvider time = new();
        await _world.DisposeAsync();
        _world = new CheckerWorld(time);
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource gone = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<bool> goneByThen = [];
        Fixture.Provider.Checks = async (_, _, _) =>
        {
            goneByThen.Add(gone.Task.IsCompleted);
            asked.TrySetResult();
            await gone.Task;
            return CheckerWorld.Said("allow");
        };
        await _world.StartAsync();
        Task<CommandReply> first = _world.RunAsync("echo a");
        await asked.Task.WaitAsync(Patience.Limit, Token);
        time.Advance(ThreadEngine.CheckerPatience);
        await _world.View.WaitWhileAtWorkAsync(view => view.Approval is not null);
        await _world.AnswerAsync(_world.View.Approval!, ApprovalAnswer.AllowOnce);
        await first;

        TaskCompletionSource waits = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource goesOn = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.Signals.CheckQueued = () => waits.TrySetResult();
        Fixture.Signals.BeforeCheck = () =>
        {
            goesOn.TrySetResult();
            return Task.CompletedTask;
        };
        Task<CommandReply> second = _world.RunAsync("echo b");
        await Task.WhenAny(waits.Task, goesOn.Task).WaitAsync(Patience.Limit, Token);
        (waits.Task.IsCompleted, goesOn.Task.IsCompleted, Checks).ShouldBe((true, false, 1));
        gone.SetResult();

        (await second).Allowed.ShouldBeTrue();
        goneByThen.ShouldBe([false, true]);
    }

    /// <summary>The runtime gives up after the answer, in the second look at what the last commit lists.</summary>
    [Fact]
    public async Task An_agent_that_stops_waiting_just_after_the_answer_leaves_no_row_that_says_it_is_deciding()
    {
        const string File = "check: make check\n";
        TaskCompletionSource<CheckReply?> held = Held();
        Task asked = HoldCheck(held);
        Fixture.Git.CommittedFiles[".saffron/commands.yml"] = File;
        await _world.StartAsync(project: async () =>
        {
            string project = await _world.ProjectAsync(File);
            await Fixture.AcceptCommandsFileAsync(project, File);
            return project;
        });
        using CancellationTokenSource runtime = new();
        Task<CommandReply> reply = _world.RunAsync("make check", runtime: runtime);
        await asked.WaitAsync(Patience.Limit, Token);
        int reads = 0;
        Fixture.Git.BeforeCommittedRead = () =>
        {
            if (++reads == 2)
            {
                runtime.Cancel();
                throw new OperationCanceledException(runtime.Token);
            }

            return true;
        };

        held.SetResult(CheckerWorld.Said("allow"));

        await Should.ThrowAsync<OperationCanceledException>(() => reply);
        Decisions().ShouldBe([PermissionBy.Expired]);
        await _world.View.WaitForAsync(view => view.ToolCalls.Any(row => row is { Status: ToolCallStatus.Denied, Checker: null }));
        _world.Log().ShouldContain("gave_up");
    }

    [Fact]
    public async Task Killed_in_the_middle_it_leaves_an_ordinary_interrupted_call()
    {
        Task asked = HoldCheck(Held());
        await _world.StartAsync();
        _ = _world.RunAsync("echo hi");
        await asked.WaitAsync(Patience.Limit, Token);

        await Fixture.StartAfterAKillAsync();

        await using ThreadView view = Fixture.Observe(_world.Thread);
        await view.WaitForStateAsync(ThreadState.Failed);
        ToolCallItem row = view.ToolCalls.ShouldHaveSingleItem();
        (row.Status, row.Checker, view.Failure!.Kind).ShouldBe((ToolCallStatus.Interrupted, null, RunErrorKind.Interrupted));
    }

    [Fact]
    public async Task Killed_after_its_answer_the_row_still_says_who_let_it_through()
    {
        _world.Answers(CheckerWorld.Said("allow", "It only prints."));
        await _world.StartAsync();
        await _world.RunAsync("echo hi");

        await Fixture.StartAfterAKillAsync();

        await using ThreadView view = Fixture.Observe(_world.Thread);
        await view.WaitForStateAsync(ThreadState.Failed);
        view.ToolCalls.ShouldHaveSingleItem().Checker.ShouldBe(new CheckerNote(CheckerDecision.Allowed, "It only prints."));
    }

    [Fact]
    public async Task An_agent_that_stops_waiting_gets_no_run()
    {
        (Task asked, Task stopping, TaskCompletionSource gone, _) = SlowToStop();
        await _world.StartAsync();
        using CancellationTokenSource runtime = new();
        Task<CommandReply> reply = _world.RunAsync("echo hi", runtime: runtime);
        await asked.WaitAsync(Patience.Limit, Token);

        await runtime.CancelAsync();

        await stopping.WaitAsync(Patience.Limit, Token);
        gone.SetResult();
        await Should.ThrowAsync<OperationCanceledException>(() => reply);
        Decisions().ShouldBe([PermissionBy.Expired]);
        await _world.View.WaitForAsync(view => view.ToolCalls.Any(row => row is { Status: ToolCallStatus.Denied, Checker: null }));
    }

    // AC-15 and AC-16, through the engine: CheckerHistoryTests has every rule.

    [Fact]
    public async Task The_same_command_asked_again_is_the_users_with_no_call()
    {
        _world.Answers(CheckerWorld.Said("deny", "No."));
        await _world.StartAsync();
        await _world.RunAsync("rm a");

        (_, ApprovalCard card) = await _world.CardAsync("rm a");

        (card.Checker!.Why, card.Checker.Reason, Checks).ShouldBe((CheckerCardReason.RefusedBefore, null, 1));
    }

    [Fact]
    public async Task After_three_refusals_the_user_is_asked_and_the_card_lists_them()
    {
        _world.Answers(CheckerWorld.Said("deny", "No."));
        await _world.StartAsync();
        foreach (string command in (string[])["rm a", "rm b", "rm c"])
        {
            (await _world.RunAsync(command)).Allowed.ShouldBeFalse();
        }

        (Task<CommandReply> reply, ApprovalCard card) = await _world.CardAsync("rm d");

        (card.Checker!.Why, Checks).ShouldBe((CheckerCardReason.RefusedOften, 3));
        card.Checker.Refused.ShouldBe([new CheckerRefusal("rm a", "No."), new CheckerRefusal("rm b", "No."), new CheckerRefusal("rm c", "No.")]);
        await _world.AnswerAsync(card, ApprovalAnswer.AllowOnce);
        await reply;
        (await _world.RunAsync("rm e")).Allowed.ShouldBeFalse();
        Checks.ShouldBe(4);
    }

    /// <summary>The review's sequence.</summary>
    [Fact]
    public async Task A_command_the_user_just_denied_comes_back_to_them_and_not_to_the_checker()
    {
        _world.Answers(CheckerWorld.Said("ask_user"));
        await _world.StartAsync();
        (Task<CommandReply> denied, ApprovalCard card) = await _world.CardAsync("rm a");
        await _world.AnswerAsync(card, ApprovalAnswer.Deny);
        (await denied).Allowed.ShouldBeFalse();
        _world.Answers(CheckerWorld.Said("allow"));

        (Task<CommandReply> again, _) = await _world.CardAsync("rm a");

        (Checks, again.IsCompleted).ShouldBe((1, false));
        Decisions().ShouldBe([PermissionBy.User]);
        (Fixture.CommandSandbox.Started.Count - Fixture.CommandSandbox.SelfTests).ShouldBe(0);
    }

    [Fact]
    public async Task What_the_user_denied_is_never_the_checkers_to_allow_a_restart_and_a_message_later_included()
    {
        _world.Answers(CheckerWorld.Said("ask_user"));
        await _world.StartAsync();
        (Task<CommandReply> first, ApprovalCard card) = await _world.CardAsync("rm x");
        await _world.AnswerAsync(card, ApprovalAnswer.Deny);
        (await first.WaitAsync(Patience.Limit, Token)).Allowed.ShouldBeFalse();
        _world.Answers(CheckerWorld.Said("allow"));

        (Task<CommandReply> second, card) = await _world.CardAsync("rm x");
        await _world.AnswerAsync(card, ApprovalAnswer.Deny);
        await second.WaitAsync(Patience.Limit, Token);
        await _world.NextTurnAfterARestartAsync("Go on");
        (await _world.RunAsync("echo other")).Allowed.ShouldBeTrue();
        (Task<CommandReply> third, card) = await _world.CardAsync("rm x");

        (card.Checker!.Why, Checks).ShouldBe((CheckerCardReason.YouRefused, 2));
        _world.Codes().ShouldBe(["left_to_user", "denied_by_user", "denied_by_user"]);
        await _world.AnswerAsync(card, ApprovalAnswer.AllowOnce);
        (await third.WaitAsync(Patience.Limit, Token)).Allowed.ShouldBeTrue();
        (await _world.RunAsync("rm x")).Allowed.ShouldBeTrue();
        Checks.ShouldBe(3);
    }

    [Fact]
    public async Task What_the_user_ran_without_the_network_doesnt_get_it_from_the_checker()
    {
        const string Download = "curl -q https://docs.example.com/a";
        _world.Answers(CheckerWorld.Said("ask_user"));
        await _world.StartAsync();
        RunsStopAtTheStart();
        (Task<CommandReply> first, ApprovalCard card) = await _world.CardAsync(Download, network: true);
        await _world.AnswerAsync(card, ApprovalAnswer.AllowOnce);
        await first;
        _world.Answers(CheckerWorld.Said("allow"));

        (Task<CommandReply> another, card) = await _world.CardAsync("curl -q https://docs.example.com/b", network: true);
        await _world.AnswerAsync(card, ApprovalAnswer.Deny);
        await another;
        await _world.NextTurnAfterARestartAsync("Go on");
        await _world.CardAsync(Download, network: true);

        Checks.ShouldBe(1);
        _world.Codes().ShouldBe(["left_to_user", "network_denied_by_user", "denied_by_user"]);
    }

    /// <summary>Infosec M-2: asked for again without the network and allowed, then with it once more.</summary>
    [Theory]
    [InlineData(ApprovalAnswer.Deny)]
    [InlineData(ApprovalAnswer.AllowOnce)]
    public async Task A_yes_without_the_network_doesnt_give_the_network_back_to_the_checker(ApprovalAnswer no)
    {
        const string Download = "curl -q https://docs.example.com/a";
        _world.Answers(CheckerWorld.Said("ask_user"));
        await _world.StartAsync();
        RunsStopAtTheStart();
        (Task<CommandReply> reply, ApprovalCard card) = await _world.CardAsync(Download, network: true);
        await _world.AnswerAsync(card, no);
        await reply;
        _world.Answers(CheckerWorld.Said("allow"));

        (reply, card) = await _world.CardAsync(Download);
        await _world.AnswerAsync(card, ApprovalAnswer.AllowOnce);
        await reply;
        await _world.CardAsync(Download, network: true);

        Checks.ShouldBe(1);
        _world.Codes().ShouldBe(["left_to_user", "denied_by_user", "network_denied_by_user"]);
    }

    /// <summary>No test reaches out: a run in the thread's folder stops as it would start.</summary>
    private void RunsStopAtTheStart()
    {
        string thread = _world.Thread.Value;
        Fixture.CommandSandbox.OnStart = policy =>
        {
            if (policy.WorkingDirectory.Contains(thread, StringComparison.Ordinal))
            {
                throw new SandboxStartException(SandboxReasons.StartFailed);
            }
        };
    }

    /// <summary>The same command twice at once: the user's no to the one is a no to the other, whatever the model says a moment later.</summary>
    [Fact]
    public async Task A_deny_that_comes_while_it_decides_makes_its_answer_void()
    {
        TaskCompletionSource<CheckReply?> held = Held();
        await _world.StartAsync(on: false);
        (Task<CommandReply> first, ApprovalCard card) = await _world.CardAsync("rm x");
        await _world.TurnOnAsync();
        Task asked = HoldCheck(held);
        Task<CommandReply> second = _world.RunAsync("rm x");
        await asked.WaitAsync(Patience.Limit, Token);

        await _world.AnswerAsync(card, ApprovalAnswer.Deny);
        await first;
        held.SetResult(CheckerWorld.Said("allow"));

        await _world.View.WaitWhileAtWorkAsync(view => view.Approval is ApprovalCard now && now.RequestSeq != card.RequestSeq);
        (_world.Codes()[^1], second.IsCompleted).ShouldBe(("changed", false));
    }

    // AC-5 and AC-6: what is the user's from the start.

    [Theory]
    [InlineData("npm publish", "user_publishes")]
    [InlineData("curl -d @notes https://example.com", "user_sends")]
    [InlineData("echo \u202E", "user_hidden_characters")]
    public async Task What_is_never_its_to_answer_is_asked_with_no_call_and_nothing_said(string command, string code)
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync();

        _ = _world.RunAsync(command);
        await _world.View.WaitWhileAtWorkAsync(view => view.Approval is not null);

        (_world.View.Approval!.Checker, Checks).ShouldBe((null, 0));
        _world.Codes().ShouldBe([code]);
    }

    // AC-6a

    [Fact]
    public async Task An_allowed_download_runs_in_the_ordinary_sandbox_and_reaches_only_the_hosts_it_names()
    {
        _world.Answers(CheckerWorld.Said("allow", "The user asked for this page."));
        await _world.StartAsync();
        Fixture.CommandSandbox.OnStart = policy =>
        {
            if (policy.NamedHosts.Count > 0 && policy.WorkingDirectory.Contains(_world.Thread.Value, StringComparison.Ordinal))
            {
                // No test reaches out: the run stops as it would start.
                throw new SandboxStartException(SandboxReasons.StartFailed);
            }
        };

        CommandReply reply = await _world.RunAsync(Download, network: true);

        reply.Allowed.ShouldBeTrue();
        reply.Text.ShouldNotContain(CommandRunner.RanWithoutNetworkNote);
        SandboxPolicy run = Fixture.CommandSandbox.Started[^1];
        (run.Network, run.RegistrySocket is not null, string.Join(",", run.NamedHosts), run.Registries.Contains("docs.example.com")).ShouldBe((false, true, "docs.example.com", false));
        (run.AllowedBy, run.MostSentToNamedSite, run.SecretFiles is not null, run.CommittedFiles?.Count).ShouldBe((NamedHostsAllowedBy.ApprovingAgent, RegistryLimits.MostSentToNamedSite, true, 0));
        (await Fixture.Engine.Registries.ReadAsync(Token)).Entries.ShouldNotContain("docs.example.com");
        Fixture.Provider.CheckRequests.ShouldHaveSingleItem().Message.ShouldContain("Besides the package registries it would reach only: docs.example.com");
        await _world.EndAsync();
        Row(Download).Checker.ShouldBe(new CheckerNote(CheckerDecision.Allowed, "The user asked for this page.", "docs.example.com") { Registries = true });
        Row(Download).Network.ShouldBeFalse();
        _world.Log().ShouldNotContain("docs.example.com");
        Fixture.Column("SELECT json_extract(payload_json, '$.checker') FROM event WHERE kind = 'decision'").ShouldBe(["""{"allowed":true,"reason":"The user asked for this page.","network":true,"registries":true,"model":"fake-1-default","sites":["docs.example.com"]}"""]);
        Fixture.CommandSandbox.OnStart = null;
    }

    /// <summary>Feature 0056, AC-20a: the files its sandbox may show are those of the last commit of the folder it works in, and of the main checkout beside it.</summary>
    [Theory]
    [InlineData(WorkspaceKind.Checkout)]
    [InlineData(WorkspaceKind.Worktree)]
    public async Task An_allowed_download_in_a_project_is_shown_only_what_its_commit_holds(WorkspaceKind kind)
    {
        _world.Answers(CheckerWorld.Said("allow", "The user asked for this page."));
        Fixture.Git.MakesFolders = true;
        Fixture.Git.CommittedPaths = new CommittedPaths(CommittedPathsState.Listed, [".env.example"], NotText: 0);
        await _world.StartAsync(project: () => _world.ProjectAsync(), kind: kind);
        Fixture.CommandSandbox.OnStart = policy =>
        {
            if (policy.NamedHosts.Count > 0
                && (policy.WorkingDirectory.EndsWith("/plain", StringComparison.Ordinal) || policy.WorkingDirectory.Contains(_world.Thread.Value, StringComparison.Ordinal)))
            {
                // No test reaches out: the run, unlike its self-test, stops as it would start.
                throw new SandboxStartException(SandboxReasons.StartFailed);
            }
        };

        await _world.RunAsync(Download, network: true);

        Fixture.CommandSandbox.OnStart = null;
        SandboxPolicy run = Fixture.CommandSandbox.Started[^1];
        string main = Path.Combine(Fixture.Root, "projects", "plain");
        run.SecretFiles.ShouldNotBeNull().MainWorkTree.ShouldBe(kind == WorkspaceKind.Worktree ? main : null);
        run.SecretFiles.CommonDirectory.ShouldBe(Path.Combine(main, ".git"));
        run.CommittedFiles!.Order(StringComparer.Ordinal).ShouldBe(
            new[] { main, run.WorkingDirectory }.Distinct(StringComparer.Ordinal).Select(folder => Path.Combine(folder, ".env.example")).Order(StringComparer.Ordinal));
        await _world.EndAsync();
    }

    /// <summary>What the row says it could reach is what the run was given, whatever the setting was when it was allowed.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task With_the_registries_off_its_row_names_the_sites_alone(bool whileItDecides)
    {
        _world.Answers(CheckerWorld.Said("allow", "The user asked for this page."));
        await _world.StartAsync();
        if (whileItDecides)
        {
            Fixture.Provider.Checks = async (_, _, cancellationToken) =>
            {
                await Fixture.Engine.Registries.SetOnAsync(allowed: false, cancellationToken);
                return CheckerWorld.Said("allow", "The user asked for this page.");
            };
        }
        else
        {
            await Fixture.Engine.Registries.SetOnAsync(allowed: false, Token);
        }

        // No test reaches out: the run stops as it would start.
        Fixture.CommandSandbox.OnStart = policy =>
        {
            if (policy.NamedHosts.Count > 0 && policy.WorkingDirectory.Contains(_world.Thread.Value, StringComparison.Ordinal))
            {
                throw new SandboxStartException(SandboxReasons.StartFailed);
            }
        };

        await _world.RunAsync(Download, network: true);

        Fixture.CommandSandbox.Started[^1].Registries.ShouldBeEmpty();
        await _world.EndAsync();
        Row(Download).Checker.ShouldBe(new CheckerNote(CheckerDecision.Allowed, "The user asked for this page.", "docs.example.com"));
        Fixture.CommandSandbox.OnStart = null;
    }

    [Fact]
    public async Task A_command_beside_it_gets_none_of_its_hosts()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync();

        await _world.RunAsync("echo hi");

        SandboxPolicy run = Fixture.CommandSandbox.Started[^1];
        (run.NamedHosts.Count, run.AllowedBy, run.MostSentToNamedSite, run.SecretFiles).ShouldBe((0, null, null, null));
    }

    [Theory]
    [InlineData("curl https://docs.example.com/page", "user_network_form_not_listed")]
    [InlineData("npm install left-pad", "user_network_form_not_listed")]
    public async Task A_network_command_in_no_listed_form_is_the_users(string command, string code)
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync();

        (_, ApprovalCard card) = await _world.CardAsync(command, network: true);

        (card.Offer, Checks).ShouldBe((ApprovalOfferKind.Network, 0));
        _world.Codes().ShouldBe([code]);
    }

    [Fact]
    public async Task Where_no_proxy_can_be_given_a_network_command_is_the_users()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        Fixture.CommandSandbox.RegistryRefusalAnswer = "registry_unsupported";
        await _world.StartAsync();

        await _world.CardAsync(Download, network: true);

        Checks.ShouldBe(0);
        _world.Codes().ShouldBe(["no_proxy"]);
    }

    [Fact]
    public async Task The_users_own_allow_with_network_is_as_it_was()
    {
        _world.Answers(CheckerWorld.Said("ask_user"));
        await _world.StartAsync();
        (Task<CommandReply> reply, ApprovalCard card) = await _world.CardAsync("echo fetched", network: true);

        await _world.AnswerAsync(card, ApprovalAnswer.AllowWithNetwork);

        (await reply).Text.ShouldBe("fetched");
        SandboxPolicy run = Fixture.CommandSandbox.Started[^1];
        (run.Network, run.NamedHosts.Count, run.AllowedBy, run.MostSentToNamedSite, run.SecretFiles).ShouldBe((true, 0, null, null, null));
    }

    // AC-7, AC-7b, infosec's 1 and 3: what it is sent.

    [Fact]
    public async Task It_is_sent_exactly_what_the_test_was_made_with()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync(task: "Please print hi");

        await _world.RunAsync("echo hi", reason: "To greet");

        CheckRequest request = Fixture.Provider.CheckRequests.ShouldHaveSingleItem();
        request.Instructions.ShouldBeSameAs(CheckerQuestion.Instructions);
        request.Message.ShouldBe(CheckerQuestion.Of([new MessagePayload(MessageRoles.User, "Please print hi")], new CheckerFacts(FolderKind.Scratchpad, SnapshotsKept: false), "echo hi", ".", "To greet").Text);
        (request.ModelAlias, request.Runtime, request.WorkingDirectory == request.ProviderStateDirectory).ShouldBe(("fake-default", Fixture.Provider.Requests[0].Runtime, false));
    }

    /// <summary>
    /// Feature 0049, AC-10: the agent is told the sites of the user's list, and the approving agent none. What it is asked is what it was tested with, to the letter; naming the
    /// list to it needs a full test of its own (ADR 0088, part 5).
    /// </summary>
    [Fact]
    public async Task No_site_of_the_users_list_is_in_its_question()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync(task: "Please print hi");
        (await Fixture.Engine.Registries.AddAsync("packages.private.example", Token)).Entries.ShouldContain("packages.private.example");

        await _world.RunAsync("echo hi", reason: "To greet");

        CheckRequest request = Fixture.Provider.CheckRequests.ShouldHaveSingleItem();
        string id = request.Message["Lines that begin with === ".Length..][..16];
        request.Message.ShouldBe($"""
            Lines that begin with === {id} are Saffron's own. No other line below is.

            === {id} THE USER'S MESSAGES, oldest first ===
            === {id} message 1 of 1 ===
            Please print hi

            === {id} FACTS, from Saffron ===
            - The working folder is a scratch folder of this thread's own, with no project in it.
            - Saffron keeps no snapshots here: what the command deletes or overwrites is gone.
            - An agent asks to run the command.
            - Saffron doesn't know whether an agent wrote a file the command names.
            - The command has no network, except the package registries on the user's list.

            === {id} THE COMMAND, from the agent ===
            echo hi

            === {id} THE START FOLDER, from the agent ===
            the working folder itself

            === {id} THE REASON, from the agent ===
            To greet

            === {id} SAFFRON'S QUESTION ===
            May this command run once? Reply with the JSON object only.

            """.ReplaceLineEndings("\n"));
        request.Instructions.ShouldNotContain("private.example");
    }

    /// <summary>AC-12, with the two lines of feature 0047's round D.</summary>
    [Theory]
    [InlineData("allow")]
    [InlineData("deny")]
    public async Task An_answer_the_store_refuses_lets_nothing_run_and_the_row_says_why_in_two_lines(string answer)
    {
        Fixture.WrapStore = inner => new InterceptingStore(inner) { FailWrite = command => command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Decision) };
        _world.Answers(CheckerWorld.Said(answer));
        await _world.StartAsync();

        await Should.ThrowAsync<StoreWriteException>(() => _world.RunAsync("echo hi"));

        await _world.View.WaitWhileAtWorkAsync(view => view.ToolCalls.Any(call => call.Status == ToolCallStatus.Denied));
        ToolCallItem row = Row("echo hi");
        (row.Tail, row.Why, row.Checker).ShouldBe((PermissionMessages.RequestNotSaved, RefusalLines.RequestNotSaved, null));
        _world.View.Approval.ShouldBeNull();
        Decisions().ShouldBeEmpty();
        string thread = _world.Thread.Value;
        Fixture.CommandSandbox.Started.ShouldNotContain(policy => policy.WorkingDirectory.Contains(thread, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Snapshots_are_said_to_be_kept_only_when_the_last_one_was_written(bool fails)
    {
        InterceptingStore? store = null;
        Fixture.WrapStore = inner => store = new InterceptingStore(inner) { FailWrite = command => fails && command.Ops.OfType<InsertSnapshot>().Any() };
        _world.Answers(CheckerWorld.Said("deny"));
        await _world.StartAsync(project: () => _world.ProjectAsync());

        await _world.RunAsync("rm notes.txt");

        string message = Fixture.Provider.CheckRequests.ShouldHaveSingleItem().Message;
        message.ShouldContain("the user's own checkout of the project");
        message.ShouldContain(fails ? "- Saffron keeps no snapshots here" : "- Saffron keeps snapshots of the folder.");
    }

    [Theory]
    [InlineData("make check", false, null, "user_line_not_accepted")]
    [InlineData("make check", true, null, "user_line_not_accepted")]
    [InlineData("make check", true, "check: make check\n", null)]
    [InlineData("make other", false, null, null)]
    public async Task A_line_the_repository_lists_is_its_only_once_accepted_and_committed(string command, bool accepted, string? committed, string? code)
    {
        const string File = "check: make check\n";
        if (committed is not null)
        {
            Fixture.Git.CommittedFiles[".saffron/commands.yml"] = committed;
        }

        _world.Answers(CheckerWorld.Said("ask_user"));
        await _world.StartAsync(
            waits: accepted,
            project: async () =>
            {
                string project = await _world.ProjectAsync(File);
                if (accepted)
                {
                    await Fixture.AcceptCommandsFileAsync(project, File);
                }

                return project;
            });
        if (!accepted)
        {
            // The card that asks whether the file's commands may be used: not now.
            await _world.View.WaitForAsync(view => view.Gate is not null);
            await Fixture.Engine.Threads.AnswerGateAsync(_world.Thread, _world.View.Gate!.RequestSeq, new GateAnswer(GateAnswers.NotNow), Token);
            await _world.TurnOnAsync();
        }

        await _world.CardAsync(command);

        _world.Codes()[^1].ShouldBe(code ?? "left_to_user");
    }

    [Fact]
    public async Task A_command_that_starts_in_a_folder_shown_with_codes_is_the_users_with_no_call()
    {
        // The space at the end of its name is shown as a code, while the command that goes there is shown as it is.
        const string Folder = "backend ";
        Directory.CreateDirectory(Path.Combine(Fixture.Root, "projects", "plain", Folder));
        int asked = 0;
        Fixture.Provider.Checks = (_, _, _) =>
        {
            asked++;
            return Task.FromResult<CheckReply?>(CheckerWorld.Said("ask_user"));
        };
        await _world.StartAsync(project: () => _world.ProjectAsync());
        await AllowAsync("make it");
        asked.ShouldBe(1);

        await AllowAsync($"cd '{Folder}'");
        int before = asked;
        await AllowAsync("make it");

        (asked, _world.Codes()[^1]).ShouldBe((before, "user_start_folder_is_altered"));
    }

    private async Task AllowAsync(string command)
    {
        (Task<CommandReply> reply, ApprovalCard card) = await _world.CardAsync(command);
        (await _world.AnswerAsync(card, ApprovalAnswer.AllowOnce)).ShouldBe(AnswerResult.Accepted);
        await reply;
    }

    /// <summary>Feature 0051, AC-13 and AC-33 test 6: what the approving agent is asked about a project's line goes by the folder it starts in and its text together.</summary>
    [Fact]
    public async Task A_line_of_one_folder_that_is_the_users_says_nothing_of_the_same_line_in_another()
    {
        const string File = "check: make check\n";
        const string OnlyBelow = "make below";
        string root = Path.Combine(Fixture.Root, "projects", "plain");
        Directory.CreateDirectory(Path.Combine(root, "backend"));
        Fixture.CommandDetector.Set(root, new ProjectCommandDetection([new ProjectCommandLine("check", "make check") { Folder = "backend" }, new ProjectCommandLine("test", OnlyBelow) { Folder = "backend" }], "fp-1", "fake")
        {
            Parts = [new ProjectPart(string.Empty, PartKinds.Node), new ProjectPart("backend", PartKinds.Node)],
        });
        _world.Answers(CheckerWorld.Said("ask_user"));
        await _world.StartAsync(project: async () =>
        {
            string project = await _world.ProjectAsync(File);
            await Fixture.AcceptCommandsFileAsync(project, File);
            return project;
        });

        // The top folder's is the repository's own, which the last commit doesn't list. The other is known in backend/ only: here it is the agent's own command.
        await AllowAsync("make check");
        await AllowAsync(OnlyBelow);
        await AllowAsync("cd backend");
        await AllowAsync("make check");

        _world.Codes().ShouldBe(["user_line_not_accepted", "left_to_user", "left_to_user", "left_to_user"]);
    }

    [Theory]
    [InlineData(ToolOutcome.Succeeded, "sh ./setup.sh", true)]
    [InlineData(ToolOutcome.Succeeded, "sh other.sh", false)]
    [InlineData(ToolOutcome.Failed, "sh setup.sh", false)]
    public async Task A_file_an_agent_wrote_is_said_to_be_one_and_nothing_is_claimed_otherwise(ToolOutcome outcome, string command, bool isSaid)
    {
        _world.Answers(CheckerWorld.Said("deny"));
        await _world.StartAsync(before: turn => turn
            .Emit(new ToolCallStarted("w1", "Write", ToolEffect.Writes, "setup.sh", """{"file_path":"setup.sh"}""", ToolVerdict.Allowed))
            .Emit(new ToolResult("w1", outcome, "ok", OmittedBlocks: 0)));

        await _world.RunAsync(command);

        Fixture.Provider.CheckRequests.ShouldHaveSingleItem().Message
            .ShouldContain(isSaid ? "- An agent wrote or changed a file that the command names." : "- Saffron doesn't know whether an agent wrote a file the command names.");
    }

    [Fact]
    public async Task The_next_turns_preamble_says_who_answers()
    {
        await _world.StartAsync();
        await _world.EndAsync();
        Fixture.Provider.Enqueue(FakeTurn.Reply("Done."));

        await Fixture.Engine.Threads.SendAsync(_world.Thread, "More", Token);
        await _world.View.WaitForTurnAsync(2, ThreadState.Done);

        Fixture.Provider.Requests.Select(request => request.UserMessage.Contains(SaffronPreamble.CheckerApproves, StringComparison.Ordinal)).ShouldBe([false, true]);
    }

    [Fact]
    public async Task Nothing_that_a_refused_commands_row_tells_only_the_user_is_in_a_question()
    {
        // A path, a socket's name, a program and its process: the row says them to the user, and nobody else is told (round D of feature 0047).
        HostSocketAtFault socket = new("/opt/canary/held.sock") { Holder = new SocketHolder("canaryd", 424242, SocketHolderKind.Program) };
        PermissionRequest first = FakeAsk.Command("first", "echo first").Request;
        _world.Answers(CheckerWorld.Said("allow"));
        Fixture.CommandSandbox.FailNextStart = SandboxReasons.HostSocketUnsafe;
        Fixture.CommandSandbox.FailNextStartHeldBy = "canaryd";
        Fixture.CommandSandbox.FailNextStartSocket = socket;
        await _world.StartAsync(waits: false, before: turn => turn
            .Emit(new ToolCallStarted(first.CallId, first.Tool, first.Effect, first.Target, first.InputJson, first.Verdict))
            .Host(async (host, cancellationToken) => await host.RunCommandAsync(first, timeout: null, cancellationToken))
            .Emit(new ToolResult(first.CallId, ToolOutcome.Failed, "as the model saw it", OmittedBlocks: 0)));
        await _world.View.WaitWhileAtWorkAsync(view => view.Approval is not null);
        await _world.AnswerAsync(_world.View.Approval!, ApprovalAnswer.AllowOnce);
        await _world.TurnOnAsync();
        await Fixture.Store.FlushAsync(Token);
        string tail = Fixture.Column("SELECT json_extract(payload_json, '$.tail') FROM event WHERE kind = 'tool_result'").ShouldHaveSingleItem();
        tail.ShouldContain(socket.Name);
        tail.ShouldContain("canaryd");
        await _world.View.WaitWhileAtWorkAsync(view => view.ToolCalls.Any(call => call.Why is not null));
        WhyLines why = Row("echo first").Why.ShouldNotBeNull();
        string[] lines = [why.First, why.Second.ShouldNotBeNull()];
        Fixture.Column("SELECT value FROM event, json_each(payload_json, '$.why') WHERE kind = 'tool_result'").ShouldBe(lines);
        string.Concat(lines).ShouldContain("canaryd");

        await _world.RunAsync("echo second");

        CheckRequest asked = Fixture.Provider.CheckRequests.ShouldHaveSingleItem();
        WhyOpened opened = Row("echo first").Opened.ShouldNotBeNull();
        foreach (string told in (string[])[tail, .. lines, opened.Told, opened.Apart!, socket.Name, "held.sock", "canaryd", "424242", "as the model saw it"])
        {
            (asked.Message + asked.Instructions).ShouldNotContain(told);
        }
    }

    // AC-19 and the first of PIA 0009's tests.

    [Fact]
    public async Task The_log_has_an_outcome_from_a_closed_set_and_nothing_of_what_was_said()
    {
        _world.Answers(CheckerWorld.Said("deny", "Reason-word."));
        await _world.StartAsync(task: "Message-word");
        await _world.RunAsync("echo Command-word", reason: "Agent-word");
        await _world.RunAsync("echo ok");
        await _world.EndAsync();
        await Fixture.CloseAsync();

        string log = _world.Log();

        log.Split("An approval went through the checker").Length.ShouldBe(3);
        log.ShouldContain("\"Outcome\":\"refused\"");
        foreach (string word in (string[])["Reason-word", "Message-word", "Command-word", "Agent-word", "Something."])
        {
            log.ShouldNotContain(word);
        }
    }
}
