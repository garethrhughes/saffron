using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>
/// Feature 0024, AC-2 (ADR 0068, point 1): a command that asks for the network always comes to the user, whatever rule would
/// allow it, and its card offers no rule to keep. A fixed rule that denies still denies.
/// </summary>
public sealed class NetworkPermissionTests
{
    private static readonly IReadOnlyList<string> Granted = ["Read", "Bash"];

    private static PermissionRequest Command(string command, PermissionFlags flags = PermissionFlags.Network) =>
        new("call-1", "Bash", ToolEffect.Runs, command, "{}", ToolVerdict.Allowed, command, "Install the packages", flags);

    private static (PermissionOutcome, string, ApprovalOfferKind?) Shape(PermissionEvaluation evaluation) => (evaluation.Outcome, evaluation.Rule, evaluation.Offer?.Kind);

    private static readonly (PermissionOutcome, string, ApprovalOfferKind?) AsksForTheNetwork = (PermissionOutcome.Ask, PermissionRules.Network, ApprovalOfferKind.Network);

    [Fact]
    public void A_network_call_with_no_rule_asks_with_the_network_offer()
    {
        Shape(PermissionEngine.Evaluate(Command("npm ci"), Granted, [])).ShouldBe(AsksForTheNetwork);
    }

    [Fact]
    public void A_network_call_an_always_allow_rule_matches_still_asks()
    {
        Shape(PermissionEngine.Evaluate(Command("npm ci"), Granted, [CommandRule.Exact("r1", "Bash", "npm ci")])).ShouldBe(AsksForTheNetwork);
    }

    [Fact]
    public void A_network_call_an_allow_for_this_thread_rule_matches_still_asks()
    {
        PermissionEvaluation evaluation = PermissionEngine.Evaluate(
            Command("make check"), Granted, [CommandRule.Exact("r1", CommandRules.ProjectCommandTool("check"), "make check")], workflowRun: true, projectCommand: "check");

        Shape(evaluation).ShouldBe(AsksForTheNetwork);
    }

    [Fact]
    public void A_network_call_naming_a_skill_that_asks_before_its_scripts_still_asks_for_the_network()
    {
        Shape(PermissionEngine.Evaluate(Command("bash /skills/s/run.sh"), Granted, [], askFolders: ["/skills/s"])).ShouldBe(AsksForTheNetwork);
    }

    [Fact]
    public void A_network_call_the_git_guard_refuses_is_still_refused()
    {
        PermissionEngine.Evaluate(Command("git push"), Granted, [CommandRule.Exact("r1", "Bash", "git push")])
            .ShouldBe(PermissionEvaluation.Deny(PermissionRules.GitPublish, PermissionMessages.GitPublish));
    }

    [Fact]
    public void A_network_call_leaving_the_working_folder_is_still_refused()
    {
        PermissionEngine.Evaluate(Command("cd ../../../../"), Granted, [], folders: new CommandFolders("/w/proj", "/w/proj")).Rule.ShouldBe(PermissionRules.LeavesWorkingFolder);
    }

    [Fact]
    public void A_network_call_where_commands_cannot_run_is_refused()
    {
        PermissionEngine.Evaluate(Command("npm ci"), Granted, [], commandsUnavailable: "no sandbox").Rule.ShouldBe(PermissionRules.SandboxUnavailable);
    }

    [Fact]
    public void A_network_call_asking_to_leave_the_sandbox_is_refused()
    {
        PermissionEngine.Evaluate(Command("npm ci", PermissionFlags.Network | PermissionFlags.UnsandboxedRequested), Granted, [])
            .Rule.ShouldBe(PermissionRules.Unsandboxed);
    }

    [Fact]
    public void A_call_without_the_network_flag_is_allowed_by_its_rule_as_before()
    {
        PermissionEngine.Evaluate(Command("npm ci", PermissionFlags.None), Granted, [CommandRule.Exact("r1", "Bash", "npm ci")])
            .ShouldBe(PermissionEvaluation.Allow(PermissionBy.ThreadRule, "r1"));
    }

    [Fact]
    public void The_network_cards_rule_line_says_what_the_network_reaches_and_that_hidden_folders_stay_hidden()
    {
        PermissionRules.SentenceFor(PermissionRules.Network, ApprovalOfferKind.Network).ShouldBe(
            "With the network it can reach the internet, your local network and services on this computer, which may let it act as you. The folders the sandbox hides stay hidden.");
    }
}
