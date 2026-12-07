using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>
/// Feature 0012, section 8 and AC-12: a command that names the folder of a carried skill that asks before its scripts run
/// is asked about every time, before the thread's Always-allow rules, and Always allow is not offered.
/// </summary>
public sealed class SkillScriptsPermissionTests
{
    private const string Skill = "/data/runs/t1/skills/caveman";

    private static readonly IReadOnlyList<string> Granted = ["Bash"];

    private static PermissionRequest Command(string command) => new("call-1", "Bash", ToolEffect.Runs, "target", "{}", ToolVerdict.Allowed, command, Reason: null, PermissionFlags.None);

    [Fact]
    public void A_command_naming_a_skill_that_asks_is_asked_about_even_with_a_matching_rule()
    {
        string command = "python3 " + Skill + "/scripts/count.py";

        PermissionEvaluation evaluation = PermissionEngine.Evaluate(Command(command), Granted, [CommandRule.Exact("r1", "Bash", command)], askFolders: [Skill]);

        evaluation.Outcome.ShouldBe(PermissionOutcome.Ask);
        evaluation.Rule.ShouldBe(PermissionRules.SkillScripts);
        evaluation.Offer!.Kind.ShouldBe(ApprovalOfferKind.None);
    }

    [Fact]
    public void The_card_says_why_it_asks()
    {
        PermissionRules.SentenceFor(PermissionRules.SkillScripts, ApprovalOfferKind.None).ShouldBe("This runs a file of a skill that asks before its scripts run.");
        PermissionRules.SentenceFor(PermissionRules.EveryCommand, ApprovalOfferKind.Exact).ShouldBe(PermissionRules.EveryCommandSentence);
    }

    [Fact]
    public void A_command_naming_another_folder_follows_the_thread_rules()
    {
        PermissionEvaluation evaluation = PermissionEngine.Evaluate(Command("ls"), Granted, [CommandRule.Exact("r1", "Bash", "ls")], askFolders: [Skill]);

        evaluation.Outcome.ShouldBe(PermissionOutcome.Allow);
    }

    [Fact]
    public void A_skill_whose_name_starts_the_same_is_not_caught()
    {
        PermissionEvaluation evaluation = PermissionEngine.Evaluate(Command("cat " + Skill + "-copy/x"), Granted, [CommandRule.Exact("r1", "Bash", "cat " + Skill + "-copy/x")], askFolders: [Skill]);

        evaluation.Outcome.ShouldBe(PermissionOutcome.Allow);
    }

    [Fact]
    public void The_folder_itself_is_caught()
    {
        PermissionEngine.Evaluate(Command("ls " + Skill), Granted, [CommandRule.Exact("r1", "Bash", "ls " + Skill)], askFolders: [Skill]).Rule.ShouldBe(PermissionRules.SkillScripts);
    }
}
