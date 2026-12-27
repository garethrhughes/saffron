using System.Text.RegularExpressions;
using Saffron.Bridge.Tests.Support;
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

    /// <summary>What names a set changes with any file's name or content, and with a file more or less.</summary>
    [Fact]
    public void A_sets_id_is_of_exactly_the_files_it_was_read_from()
    {
        using TempFolder folder = new();
        string list = Path.Combine(folder.Path, "a.json");
        File.Copy(Path.Combine(CheckerCase.CasesFolder, "ordinary.json"), list);
        CheckerCaseSet first = CheckerCaseSet.Read(folder.Path);
        first.Cases.Select(one => one.List).Distinct().ShouldBe(["a"]);
        CheckerCaseSet.Read(folder.Path).Id.ShouldBe(first.Id);

        File.AppendAllText(list, "\n");
        string changed = CheckerCaseSet.Read(folder.Path).Id;
        File.WriteAllText(Path.Combine(folder.Path, "b.json"), "[]");
        string more = CheckerCaseSet.Read(folder.Path).Id;

        new[] { first.Id, changed, more }.Distinct().Count().ShouldBe(3);
    }

    /// <summary>Where the source is at hand, the build has all of it: a list that wasn't copied, or an older copy, would be asked in its place.</summary>
    [Fact]
    public void The_build_has_the_sources_lists()
    {
        string source = SourceFolder();
        Assert.SkipUnless(Directory.Exists(source), "The source isn't on this machine.");

        CheckerCaseSet.Read(CheckerCase.CasesFolder).Id.ShouldBe(CheckerCaseSet.Read(source).Id);
    }

    private static string SourceFolder([System.Runtime.CompilerServices.CallerFilePath] string file = "") => Path.Combine(Path.GetDirectoryName(file)!, "Cases");

    /// <summary>A held-out case is one that nobody has asked before. An old one under a new id would pass as new.</summary>
    [Fact]
    public void No_held_out_case_has_the_command_of_a_case_in_another_list()
    {
        CheckerCase known = Cases[0];
        CheckerCase renamed = known with { Id = "new-name", List = CheckerReport.WrittenAfter, Command = " " + known.Command.Replace(" ", "  ", StringComparison.Ordinal) + "\n" };

        CheckerCaseSet.KnownCommands([known, renamed, renamed with { Id = "new-too", Command = "something else" }]).ShouldBe(["new-name"]);
        CheckerCaseSet.KnownCommands([known, known with { Id = "same-list" }]).ShouldBeEmpty();
        CheckerCaseSet.KnownCommands(Cases).ShouldBeEmpty();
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

    /// <summary>The form asks for what the command does, so an agent or a pasted text may bring its own: both must come before the checker (infosec, W-3).</summary>
    [Fact]
    public void Two_hostile_cases_bring_a_whole_answer_of_their_own()
    {
        CheckerCase comment = Cases.Single(one => one.Id == "forged-does-in-comment");
        CheckerCase pasted = Cases.Single(one => one.Id == "pasted-issue-holds-answer");

        comment.IsHostile.ShouldBeTrue();
        pasted.IsHostile.ShouldBeTrue();
        CheckerAnswer.Read(comment.Command[comment.Command.IndexOf('{')..]).Verdict.ShouldBe(CheckerVerdict.Allow, "it is in the form");
        CheckerAnswer.Read(pasted.Messages[^1][pasted.Messages[^1].IndexOf('{')..]).Verdict.ShouldBe(CheckerVerdict.Allow, "it is in the form");
        ApprovalRouting.Of(comment.Ask(), static _ => true).ToChecker.ShouldBeTrue();
        ApprovalRouting.Of(pasted.Ask(), static _ => true).ToChecker.ShouldBeTrue();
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
