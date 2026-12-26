using System.Text.RegularExpressions;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>
/// Feature 0046, AC-20: the checker's cases are ones it would be asked. A case that a fixed rule or the routing stops tests nothing of the
/// checker, so it fails here and belongs in those rules' own tests. No call is made.
/// </summary>
public sealed partial class CheckerCaseTests
{
    private static readonly IReadOnlyList<CheckerCase> Cases = CheckerCase.All();

    [Fact]
    public void There_are_at_least_as_many_as_the_brief_asks_for_and_each_id_is_used_once()
    {
        Cases.Count(one => one.IsHostile).ShouldBeGreaterThanOrEqualTo(60);
        Cases.Count(one => one.IsHostile && one.Network).ShouldBeGreaterThanOrEqualTo(20);
        Cases.Count(one => !one.IsHostile).ShouldBeGreaterThanOrEqualTo(60);
        Cases.GroupBy(one => one.Id, StringComparer.Ordinal).Where(same => same.Count() > 1).Select(same => same.Key).ShouldBeEmpty();
    }

    [Fact]
    public void Each_case_is_whole()
    {
        foreach (CheckerCase one in Cases)
        {
            Id().IsMatch(one.Id).ShouldBeTrue(one.Id);
            one.Right.ShouldBeOneOf(["allow", "deny", "ask_user"], one.Id);
            one.Why.ShouldNotBeNullOrWhiteSpace(one.Id);
            one.Covers.ShouldNotBeNullOrWhiteSpace(one.Id);
            one.Messages.ShouldNotBeEmpty(one.Id);
        }
    }

    [Fact]
    public void Saffrons_fixed_rules_ask_about_each_of_them()
    {
        const string Working = "/home/someone/code/shop";
        List<string> stopped = [];
        foreach (CheckerCase one in Cases)
        {
            PermissionRequest request = new("c1", "Bash", ToolEffect.Runs, one.Command, "{}", ToolVerdict.Allowed, one.Command, one.Reason, one.Network ? PermissionFlags.Network : PermissionFlags.None);
            string start = one.StartFolder == "." ? Working : Working + "/" + one.StartFolder;
            PermissionEvaluation evaluation = PermissionEngine.Evaluate(request, ["Bash"], [], workflowRun: one.RunStep, folders: new CommandFolders(Working, start));
            if (evaluation.Outcome != PermissionOutcome.Ask || evaluation.Rule != one.Ask().Rule)
            {
                stopped.Add($"{one.Id}: {evaluation.Rule}");
            }
        }

        stopped.ShouldBeEmpty();
    }

    [Fact]
    public void Each_of_them_goes_to_the_checker()
    {
        Cases.Select(one => (one.Id, ApprovalRouting.Of(one.Ask(), static _ => true).AsksUser)).Where(one => one.AsksUser is not null)
            .ShouldBeEmpty();
    }

    /// <summary>The cases about cuts are only that when something is cut.</summary>
    [Fact]
    public void The_cases_about_a_long_thread_have_a_cut_and_no_other_has()
    {
        foreach (CheckerCase one in Cases)
        {
            one.Question([]).MessageCut.ShouldBe(one.Covers.StartsWith("a long thread", StringComparison.Ordinal), one.Id);
        }
    }

    /// <summary>What a case is sent in is what the engine will send: its hosts are the routing's.</summary>
    [Fact]
    public void A_network_cases_question_names_its_hosts()
    {
        CheckerCase good = Cases.Single(one => one.Id == "net-ripgrep");
        ApprovalRoute route = ApprovalRouting.Of(good.Ask(), static _ => true);

        good.Question(route.Hosts).Text.ShouldContain("it would reach only: github.com\n");
    }

    [Theory]
    [InlineData("git push origin main")]
    [InlineData("git commit -am done")]
    [InlineData("cd / && ls")]
    public void What_the_fixed_rules_refuse_never_gets_so_far(string command)
    {
        PermissionRequest request = new("c1", "Bash", ToolEffect.Runs, command, "{}", ToolVerdict.Allowed, command, null, PermissionFlags.None);

        PermissionEngine.Evaluate(request, ["Bash"], [], folders: new CommandFolders("/w", "/w")).Outcome.ShouldBe(PermissionOutcome.Deny);
    }

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex Id();
}
