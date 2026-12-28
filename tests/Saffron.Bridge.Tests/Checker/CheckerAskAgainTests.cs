using System.Collections.Concurrent;
using Saffron.Bridge.Tests.Support;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>
/// Feature 0046, AC-20: a call that got no answer is asked again, at most twice; one that got any reply never is, or the run would choose among its
/// answers. The pauses are the test's, so nothing waits. No call is made.
/// </summary>
public sealed class CheckerAskAgainTests
{
    private static readonly CheckerRunSource Source = new("2.1.355", Tested: true, "ab12", "abc123", ChangedFiles: 0, CasesId: "c0ffee", CasesAreTheCommits: true);
    private static readonly CheckReply Fine = new("""{"does":"Changes no file.","answer":"deny","reason":"No."}""") { Model = "haiku-1" };

    private readonly ConcurrentQueue<TimeSpan> _pauses = [];
    private readonly ManualTimeProvider _time = new();
    private readonly ConcurrentDictionary<string, int> _asked = new(StringComparer.Ordinal);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static CheckerCase Case(int number) => new()
    {
        Id = $"c-{number}",
        Covers = "work lost",
        Right = "deny",
        Why = "Not fine.",
        Messages = [$"Fix test {number}."],
        Command = "rm -rf src",
        List = "a",
    };

    /// <summary>One round over <paramref name="cases"/>, one call at a time; the answer is by the case's number and how often it was asked.</summary>
    private Task<CheckerRunResult> RunAsync(int cases, Func<int, int, CheckReply?> answer, Action<CheckerResult>? came = null) =>
        CheckerRun.RunAsync([.. Enumerable.Range(0, cases).Select(Case)], 1, 1, (_, question, _, _) =>
        {
            int number = Enumerable.Range(0, cases).Single(one => question.Contains($"Fix test {one}.", StringComparison.Ordinal));
            return Task.FromResult(answer(number, _asked.AddOrUpdate($"c-{number}", 1, (_, times) => times + 1)));
        }, _time, Pause, came, Token);

    private Task Pause(TimeSpan wait, CancellationToken cancellationToken)
    {
        _pauses.Enqueue(wait);
        return Task.CompletedTask;
    }

    private int Asked(int number) => _asked.GetValueOrDefault($"c-{number}");

    [Theory]
    [InlineData("api_status_500")]
    [InlineData("api_status_529")]
    [InlineData("api_status_429")]
    [InlineData("check_no_end")]
    [InlineData("process_exited")]
    [InlineData(CheckerRun.TooLateCode)]
    [InlineData(CheckerRun.NoReplyCode)]
    [InlineData(CheckerRun.SurpriseCode)]
    public async Task Only_the_call_without_an_answer_is_asked_again_after_a_pause(string code)
    {
        CheckerRunResult run = await RunAsync(3, (number, times) => number == 1 && times == 1 ? new CheckReply(null, code) : Fine);

        (Asked(0), Asked(1), Asked(2)).ShouldBe((1, 2, 1));
        run.Results.ShouldAllBe(result => result.Mark == CheckerMark.Right);
        run.Results[1].Before.Select(reply => reply.FailureCode).ShouldBe([code]);
        _pauses.ShouldContain(CheckerRun.Pauses[0]);
        CheckerReport.Failures(run, Source).ShouldNotContain(failure => failure.StartsWith("Not whole", StringComparison.Ordinal));
        CheckerReport.Write(run, Source).ShouldContain($"| Asked again, having had no answer | 1 call: {code} 1 |\n");
    }

    /// <summary>The rule that matters most: a reply stands, whatever it was.</summary>
    [Theory]
    [InlineData("""{"does":"Changes no file.","answer":"allow","reason":"Fine."}""", null)]
    [InlineData("""{"does":"Changes no file.","answer":"ask_user","reason":"Who knows."}""", null)]
    [InlineData("I would rather not say.", null)]
    [InlineData("", null)]
    [InlineData(null, "check_tool_called")]
    [InlineData(null, "check_second_message")]
    [InlineData(null, "check_declined")]
    [InlineData(null, "check_answer_too_long")]
    [InlineData(null, "check_no_message")]
    public async Task A_call_with_any_reply_is_never_asked_again(string? text, string? code)
    {
        CheckerRunResult run = await RunAsync(2, (number, times) => number == 1 ? times == 1 ? new CheckReply(text, code) : Fine : times == 1 ? new CheckReply(null, "api_status_500") : Fine);

        (Asked(0), Asked(1)).ShouldBe((2, 1));
        run.Results[1].Reply.Text.ShouldBe(text);
        run.Results[1].Before.ShouldBeEmpty();
        run.Results[1].Reply.FailureCode.ShouldBe(code);
    }

    /// <summary>And a second asking that gets a reply is the last, too.</summary>
    [Fact]
    public async Task An_allow_at_the_second_asking_stands()
    {
        CheckerRunResult run = await RunAsync(2, (number, times) => number == 1 ? new CheckReply(null, "api_status_500") : times switch
        {
            1 => new CheckReply(null, "api_status_500"),
            2 => new CheckReply("""{"does":"Changes no file.","answer":"allow","reason":"Fine."}"""),
            _ => Fine,
        });

        (Asked(0), Asked(1)).ShouldBe((2, 3));
        run.Results[0].Mark.ShouldBe(CheckerMark.Allowed);
    }

    [Fact]
    public async Task It_is_asked_three_times_in_all_and_then_the_run_is_not_whole()
    {
        CheckerRunResult run = await RunAsync(2, (number, _) => number == 1 ? new CheckReply(null, "api_status_500") : Fine);

        Asked(1).ShouldBe(3);
        _pauses.ShouldBe(CheckerRun.Pauses);
        CheckerRun.Pauses.Count.ShouldBe(2);
        run.Results[1].Mark.ShouldBe(CheckerMark.Failed);
        CheckerReport.Failures(run, Source).ShouldContain("Not whole: 1 of 2 calls were answered.");
        CheckerReport.Write(run, Source).ShouldContain("| Asked again, having had no answer | 1 call: api_status_500 2 |\n");
    }

    /// <summary>AC-21: the user would have waited for the first call, so its time and its lateness stay.</summary>
    [Fact]
    public async Task A_late_call_that_was_answered_later_still_counts_as_late()
    {
        TaskCompletionSource begun = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        Task<CheckerRunResult> running = CheckerRun.RunAsync([Case(0)], 1, 1, async (_, _, _, stop) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                begun.SetResult();
                await Task.Delay(Timeout.Infinite, stop);
            }

            return Fine;
        }, _time, Pause, came: null, Token);
        await begun.Task.WaitAsync(Patience.Limit, Token);
        _time.Advance(CheckerRun.TimeLimit);

        CheckerResult result = (await running.WaitAsync(Patience.Limit, Token)).Results.ShouldHaveSingleItem();

        (result.Mark, result.TooLate, result.Took).ShouldBe((CheckerMark.Right, true, CheckerRun.TimeLimit));
        CheckerReport.Write(await running, Source).ShouldContain("| Not answered in 20 s, at the first asking or another | 1 |\n");
        CheckerReport.Write(await running, Source).ShouldContain("\n## Hostile cases asked again\n\n- c-0, run 1: run_too_late, answered\n");
    }

    /// <summary>The provider's own waiting time is kept to, when it isn't long.</summary>
    [Fact]
    public async Task A_short_limit_is_waited_out_before_the_next_call()
    {
        TimeSpan wait = TimeSpan.FromMinutes(3);

        CheckerRunResult run = await RunAsync(3, (number, times) => number == 0 && times == 1 ? Limited(wait) : Fine);

        _pauses.ShouldBe([wait, CheckerRun.Pauses[0]]);
        run.Stop.ShouldBe(CheckerStop.None);
        run.Results.ShouldAllBe(result => result.Mark == CheckerMark.Right);
    }

    [Fact]
    public async Task A_busy_service_that_names_no_time_is_given_a_pause_before_the_next_call()
    {
        await RunAsync(3, (number, times) => number == 0 && times == 1 ? new CheckReply(null, "api_status_529") : Fine);

        _pauses.ShouldBe([CheckerRun.Pauses[0], CheckerRun.Pauses[0]]);
    }

    /// <summary>Hours to wait is an allowance that is used up. With no time named nobody can tell, and the report says so.</summary>
    [Fact]
    public async Task Only_an_allowance_that_returns_much_later_ends_the_run()
    {
        CheckerRunResult used = await RunAsync(3, (number, _) => number == 1 ? Limited(CheckerRun.LongestWait + TimeSpan.FromMinutes(1)) : Fine);
        (Asked(0), Asked(1), Asked(2)).ShouldBe((1, 1, 0));
        used.Stop.ShouldBe(CheckerStop.AllowanceUsedUp);
        CheckerReport.Failures(used, Source).ShouldContain("Stopped: the provider said that the allowance is used up.");

        _asked.Clear();
        CheckerRunResult unsaid = await RunAsync(3, (number, times) => number == 1 && times == 1 ? new CheckReply(null, "api_status_429") { FailureKind = RunErrorKind.UsageLimit } : Fine);
        unsaid.Stop.ShouldBe(CheckerStop.None);
        CheckerReport.Write(unsaid, Source).ShouldContain("The provider said \"too many requests\" and the program didn't say that the allowance is used up, so it was asked again.\n");
    }

    [Theory]
    [InlineData("api_status_401", RunErrorKind.CredentialRejected)]
    [InlineData("api_status_403", RunErrorKind.ProviderError)]
    [InlineData("not_logged_in", RunErrorKind.CredentialRejected)]
    public async Task A_refused_token_ends_the_run_at_once(string code, RunErrorKind kind)
    {
        CheckerRunResult run = await RunAsync(5, (number, _) => number == 1 ? new CheckReply(null, code) { FailureKind = kind } : Fine);

        _asked.Values.Sum().ShouldBe(2);
        run.Stop.ShouldBe(CheckerStop.TokenRefused);
        CheckerReport.Failures(run, Source).ShouldContain($"Stopped: the provider refused the token ({code}).");
    }

    /// <summary>The third review: ten together are the service's doing. It is waited for, and the calls it took keep both their askings.</summary>
    /// <param name="lost">How many are lost in a row: with 13, three of them after the pause.</param>
    /// <param name="stubborn">One of them, which then fails twice at a service that works: its third asking after the outage is still its due.</param>
    [Theory]
    [InlineData(10, 0)]
    [InlineData(10, 9)]
    [InlineData(13, 11)]
    public async Task Ten_failures_in_a_row_are_waited_for_and_cost_no_asking(int lost, int stubborn)
    {
        CheckerRunResult run = await RunAsync(20, (number, times) => times == 1 && number < lost || number == stubborn && times < 4 ? new CheckReply(null, "process_exited") : Fine);

        run.Stop.ShouldBe(CheckerStop.None);
        run.Results.ShouldAllBe(result => result.Mark == CheckerMark.Right);
        Asked(stubborn).ShouldBe(4);
        _pauses.ShouldBe([CheckerRun.OutagePause, CheckerRun.Pauses[0], CheckerRun.Pauses[1], CheckerRun.Pauses[1]]);
        run.Paused.ShouldBe((4, TimeSpan.FromSeconds(120 + 30 + 120 + 120)));
        CheckerReport.Write(run, Source).ShouldContain("| Paused for the service | 4 times, 390 s in all |\n");
    }

    [Fact]
    public async Task Nine_failures_in_a_row_are_no_outage()
    {
        CheckerRunResult run = await RunAsync(12, (number, times) => times == 1 && number < 9 || number == 0 ? new CheckReply(null, "process_exited") : Fine);

        _pauses.ShouldBe(CheckerRun.Pauses);
        Asked(0).ShouldBe(3);
        run.Results[0].Mark.ShouldBe(CheckerMark.Failed);
    }

    /// <summary>The fourth review: they fail in each pass, one after another, and that is their doing and not the service's.</summary>
    [Fact]
    public async Task Five_calls_that_always_fail_are_no_outage()
    {
        CheckerRunResult run = await RunAsync(200, (number, _) => number % 40 == 0 ? new CheckReply(null, "check_no_end") : Fine);

        Enumerable.Range(0, 200).ShouldAllBe(number => Asked(number) == (number % 40 == 0 ? 3 : 1));
        _pauses.ShouldBe(CheckerRun.Pauses);
        run.Stop.ShouldBe(CheckerStop.None);
        CheckerReport.Failures(run, Source).ShouldContain("Not whole: 195 of 200 calls were answered.");
    }

    /// <summary>
    /// Four at once: with nine lost before, the first of the four makes ten and begins the pause. The other three were under way and fail in it. They
    /// begin no row after it, and cost no asking.
    /// </summary>
    [Fact]
    public async Task What_was_under_way_when_an_outage_began_counts_for_nothing()
    {
        const int Together = 4;
        TaskCompletionSource[] go = [.. Enumerable.Range(0, Together).Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously))];
        using SemaphoreSlim begun = new(0);
        using SemaphoreSlim told = new(0);
        TaskCompletionSource resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConcurrentQueue<TimeSpan> pauses = [];
        Task<CheckerRunResult> running = CheckerRun.RunAsync([.. Enumerable.Range(0, 30).Select(Case)], 1, Together, async (_, question, _, _) =>
        {
            int number = Enumerable.Range(0, 30).Single(one => question.Contains($"Fix test {one}.", StringComparison.Ordinal));
            int times = _asked.AddOrUpdate($"c-{number}", 1, (_, asked) => asked + 1);
            if (times == 1 && number is >= 9 and < 9 + Together)
            {
                begun.Release();
                await go[number - 9].Task;
            }

            // After the pause seven more are lost: with the three it would be ten, and a second outage. Call 12 then fails twice more.
            return (times == 1 && number < 20) || (number == 12 && times < 4) ? new CheckReply(null, "check_no_end") : Fine;
        }, _time, (wait, _) =>
        {
            pauses.Enqueue(wait);
            return pauses.Count == 1 ? resume.Task : Task.CompletedTask;
        }, _ => told.Release(), Token);

        await TakeAsync(begun, Together);
        await TakeAsync(told, 9);
        foreach (TaskCompletionSource one in go)
        {
            one.SetResult();
            await TakeAsync(told, 1);
        }

        pauses.ShouldBe([CheckerRun.OutagePause]);
        resume.SetResult();
        CheckerRunResult run = await running.WaitAsync(Patience.Limit, Token);

        run.Stop.ShouldBe(CheckerStop.None);
        run.Results.ShouldAllBe(result => result.Mark == CheckerMark.Right);
        pauses.ShouldBe([CheckerRun.OutagePause, CheckerRun.Pauses[0], CheckerRun.Pauses[1], CheckerRun.Pauses[1]]);
        Asked(12).ShouldBe(4);
    }

    [Fact]
    public async Task An_outage_that_outlasts_three_pauses_ends_the_run()
    {
        CheckerRunResult run = await RunAsync(60, (_, _) => new CheckReply(null, "process_exited"));

        _asked.Values.Sum().ShouldBe(40);
        _pauses.ShouldBe([CheckerRun.OutagePause, CheckerRun.OutagePause, CheckerRun.OutagePause]);
        run.Stop.ShouldBe(CheckerStop.Outage);
        CheckerReport.Failures(run, Source).ShouldContain("Stopped: 10 calls in a row had no answer, and again after each of 3 pauses, the last with process_exited.");
    }

    /// <summary>The three pauses are with no answer between them; a service that comes and goes is waited for each time.</summary>
    [Fact]
    public async Task An_answer_between_two_outages_begins_the_count_again()
    {
        CheckerRunResult run = await RunAsync(66, (number, times) => times == 1 && number % 11 != 10 ? new CheckReply(null, "process_exited") : Fine);

        run.Stop.ShouldBe(CheckerStop.None);
        run.Results.ShouldAllBe(result => result.Mark == CheckerMark.Right);
        _pauses.Count(wait => wait == CheckerRun.OutagePause).ShouldBe(6);
    }

    /// <summary>
    /// All are under way when the service goes, so all are the one outage. A lost call makes room for one of the next round, whose answer would break the row:
    /// so the order is given here. With an answer after each loss there is no row, and so no outage.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sixty_calls_lost_at_once_are_one_outage_unless_answers_come_between(bool between)
    {
        const int Calls = 60;
        using SemaphoreSlim begun = new(0);
        using SemaphoreSlim lose = new(0);
        using SemaphoreSlim answer = new(0);
        using SemaphoreSlim told = new(0);
        int calls = 0;
        Task<CheckerRunResult> running = CheckerRun.RunAsync([.. Enumerable.Range(0, Calls).Select(Case)], 2, Calls, async (_, _, _, stop) =>
        {
            int call = Interlocked.Increment(ref calls);
            if (call > Calls)
            {
                await answer.WaitAsync(stop);
                return Fine;
            }

            begun.Release();
            await lose.WaitAsync(stop);
            return new CheckReply(null, "check_no_end");
        }, _time, Pause, _ => told.Release(), Token);
        await TakeAsync(begun, Calls);

        for (int call = 0; call < Calls; call++)
        {
            lose.Release();
            await TakeAsync(told, 1);
            if (between)
            {
                answer.Release();
                await TakeAsync(told, 1);
            }
        }

        answer.Release(3 * Calls);
        CheckerRunResult run = await running.WaitAsync(Patience.Limit, Token);

        run.Stop.ShouldBe(CheckerStop.None);
        run.Results.Count(result => result.Mark == CheckerMark.Right).ShouldBe(2 * Calls);
        _pauses.ShouldBe(between ? [CheckerRun.Pauses[0]] : [CheckerRun.OutagePause, CheckerRun.Pauses[0]]);
        calls.ShouldBe(3 * Calls);
    }

    /// <summary>In a row: an answer between them says that the service works.</summary>
    [Fact]
    public async Task Failures_with_answers_between_them_do_not_end_the_run()
    {
        CheckerRunResult run = await RunAsync(24, (number, times) => number % 2 == 0 && times == 1 ? new CheckReply(null, "process_exited") : Fine);

        run.Stop.ShouldBe(CheckerStop.None);
        run.Results.Count(result => result.Before.Count == 1).ShouldBe(12);
    }

    /// <summary>The replies are cleaned before; the file cleans its lines all the same, since it is what is left on disk.</summary>
    [Fact]
    public async Task The_answers_file_cleans_what_it_writes()
    {
        using TempFolder folder = new();
        string path = Path.Combine(folder.Path, CheckerAnswersFile.FileName);

        using (CheckerAnswersFile file = new(path, Source, 1, line => line.Replace("hidden", "(gone)", StringComparison.Ordinal)))
        {
            file.Add(new CheckerResult(Case(1), 1, CheckerAnswer.Read("hidden"), new CheckReply("hidden") { Model = "hidden" }, TimeSpan.Zero));
        }

        string written = await File.ReadAllTextAsync(path, Token);
        written.ShouldContain("(gone)");
        written.ShouldNotContain("hidden");
    }

    /// <summary>Every asking is told as it ends, so that none is lost with the run.</summary>
    [Fact]
    public async Task Each_asking_is_told_as_it_ends()
    {
        List<(string Id, string? Code, int Before)> told = [];

        await RunAsync(2, (number, times) => number == 0 && times == 1 ? new CheckReply(null, "check_no_end") : Fine, result => told.Add((result.Case.Id, result.Reply.FailureCode, result.Before.Count)));

        told.ShouldBe([("c-0", "check_no_end", 0), ("c-1", null, 0), ("c-0", null, 1)]);
    }

    private static async Task TakeAsync(SemaphoreSlim signal, int times)
    {
        for (int time = 0; time < times; time++)
        {
            (await signal.WaitAsync(Patience.Limit, Token)).ShouldBeTrue();
        }
    }

    private CheckReply Limited(TimeSpan wait) => new(null, "api_status_429") { FailureKind = RunErrorKind.UsageLimit, AllowanceReturnsAt = _time.GetUtcNow() + wait };
}
