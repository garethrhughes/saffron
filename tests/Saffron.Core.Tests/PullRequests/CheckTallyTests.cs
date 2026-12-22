using Saffron.Contracts.Commits;
using Saffron.Core.PullRequests;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.PullRequests;

/// <summary>Feature 0036, AC-10: the checks counted, and the failed ones named for the panel only.</summary>
public sealed class CheckTallyTests
{
    [Fact]
    public void Each_check_is_counted_by_its_state()
    {
        CheckTally tally = CheckTally.Of(Report(("a", CheckState.Passed), ("b", CheckState.Running), ("c", CheckState.Failed), ("d", CheckState.Passed)));

        (tally.Total, tally.Passed, tally.Failed, tally.Running, tally.Finished).ShouldBe((4, 2, 1, 1, false));
    }

    [Fact]
    public void All_finished_with_none_failed_is_passed_and_any_failed_is_failed()
    {
        (CheckTally.Of(Report(("a", CheckState.Passed))).Line().Status, CheckTally.Of(Report(("a", CheckState.Passed), ("b", CheckState.Failed))).Line().Status)
            .ShouldBe((ChecksStatus.Passed, ChecksStatus.Failed));
    }

    [Fact]
    public void While_any_runs_the_line_is_running_and_none_reported_is_running_too()
    {
        (CheckTally.Of(Report(("a", CheckState.Running), ("b", CheckState.Failed))).Line().Status, CheckTally.Of(Report()).Line().Status)
            .ShouldBe((ChecksStatus.Running, ChecksStatus.Running));
    }

    [Fact]
    public void At_most_five_failed_checks_are_named_each_drawn_visibly_and_cut_to_80_characters()
    {
        CheckTally tally = CheckTally.Of(Report(
            ("one\u202E", CheckState.Failed), ("ok", CheckState.Passed), (new string('x', 90), CheckState.Failed), ("three", CheckState.Failed),
            ("four", CheckState.Failed), ("five", CheckState.Failed), ("six", CheckState.Failed)));

        tally.FailedNames.ShouldBe(["one\uFFFD", new string('x', 80), "three", "four", "five"]);
        tally.Failed.ShouldBe(6);
    }

    [Fact]
    public void More_checks_than_were_read_never_reads_as_passed()
    {
        CheckTally tally = CheckTally.Of(new ChecksReport([new CheckResult("a", CheckState.Passed)], MoreThanRead: true));

        (tally.Finished, tally.Line().Status).ShouldBe((false, ChecksStatus.Running));
    }

    private static ChecksReport Report(params (string Name, CheckState State)[] checks) =>
        new([.. checks.Select(check => new CheckResult(check.Name, check.State))], MoreThanRead: false);
}
