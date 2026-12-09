using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>
/// Feature 0016, section 6 (infosec L-3, final review): a workflow's <c>run</c> step is asked about every round, after the
/// fixed rules and before the thread's Always-allow rules, and Always allow is not offered. An earlier agent step can change
/// what an approved plain command such as <c>./check.sh</c> runs, so an earlier yes is never carried forward.
/// </summary>
public sealed class WorkflowRunPermissionTests
{
    private const string Check = "./check.sh";

    private static readonly IReadOnlyList<string> Granted = ["Bash"];

    private static PermissionRequest Command(string command) => new("run-1", "Bash", ToolEffect.Runs, command, "{}", ToolVerdict.Allowed, command, Reason: null, PermissionFlags.None);

    [Fact]
    public void A_run_step_is_asked_about_even_with_a_matching_exact_rule_and_offers_no_always_allow()
    {
        PermissionEvaluation evaluation = PermissionEngine.Evaluate(Command(Check), Granted, [CommandRule.Exact("r1", "Bash", Check)], workflowRun: true);

        (evaluation.Outcome, evaluation.Rule, evaluation.Offer!.Kind).ShouldBe((PermissionOutcome.Ask, PermissionRules.WorkflowRun, ApprovalOfferKind.None));
    }

    [Fact]
    public void A_run_step_the_git_guard_refuses_is_still_denied()
    {
        PermissionEngine.Evaluate(Command("git push"), Granted, [], workflowRun: true).Outcome.ShouldBe(PermissionOutcome.Deny);
    }

    [Fact]
    public void An_agents_own_command_with_a_matching_exact_rule_is_still_allowed()
    {
        PermissionEngine.Evaluate(Command(Check), Granted, [CommandRule.Exact("r1", "Bash", Check)]).Outcome.ShouldBe(PermissionOutcome.Allow);
    }

    [Fact]
    public void The_card_says_a_workflow_command_asks_every_time()
    {
        PermissionRules.SentenceFor(PermissionRules.WorkflowRun, ApprovalOfferKind.None).ShouldBe(PermissionRules.WorkflowRunSentence);
    }
}
