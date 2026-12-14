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

    // --- feature 0023, AC-11: a project's named command allowed for the thread

    [Fact]
    public void A_run_of_a_project_command_offers_allow_for_this_thread()
    {
        PermissionEvaluation evaluation = PermissionEngine.Evaluate(Command(Check), Granted, [], workflowRun: true, projectCommand: "check");

        (evaluation.Outcome, evaluation.Rule, evaluation.Offer!.Kind).ShouldBe((PermissionOutcome.Ask, PermissionRules.ProjectCommand, ApprovalOfferKind.ForThread));
    }

    [Fact]
    public void A_run_of_a_project_command_with_the_same_name_and_text_as_the_threads_rule_runs_without_asking()
    {
        PermissionEvaluation evaluation = PermissionEngine.Evaluate(
            Command(Check), Granted, [CommandRule.Exact("r1", CommandRules.ProjectCommandTool("check"), Check)], workflowRun: true, projectCommand: "check");

        (evaluation.Outcome, evaluation.By, evaluation.Rule).ShouldBe((PermissionOutcome.Allow, PermissionBy.ThreadRule, "r1"));
    }

    [Fact]
    public void A_run_of_a_project_command_whose_text_changed_is_asked_again()
    {
        PermissionEngine.Evaluate(Command(Check + " --all"), Granted, [CommandRule.Exact("r1", CommandRules.ProjectCommandTool("check"), Check)], workflowRun: true, projectCommand: "check")
            .Outcome.ShouldBe(PermissionOutcome.Ask);
    }

    [Fact]
    public void A_run_of_another_project_command_with_the_same_text_is_asked()
    {
        PermissionEngine.Evaluate(Command(Check), Granted, [CommandRule.Exact("r1", CommandRules.ProjectCommandTool("check"), Check)], workflowRun: true, projectCommand: "test")
            .Outcome.ShouldBe(PermissionOutcome.Ask);
    }

    [Fact]
    public void An_agents_command_with_the_same_text_as_a_project_commands_rule_is_asked()
    {
        PermissionEngine.Evaluate(Command(Check), Granted, [CommandRule.Exact("r1", CommandRules.ProjectCommandTool("check"), Check)])
            .Outcome.ShouldBe(PermissionOutcome.Ask);
    }

    [Fact]
    public void An_agents_call_named_as_a_listed_line_is_allowed_by_the_project_commands_rule()
    {
        // Feature 0026, AC-4: the engine names the project's command when the agent's line is the listed one, byte for byte.
        PermissionEngine.Evaluate(Command(Check), Granted, [CommandRule.Exact("r1", CommandRules.ProjectCommandTool("check"), Check)], projectCommand: "check")
            .By.ShouldBe(PermissionBy.ThreadRule);
    }

    [Fact]
    public void An_agents_call_named_as_a_listed_line_with_no_rule_is_offered_allow_for_this_thread()
    {
        PermissionEngine.Evaluate(Command(Check), Granted, [], projectCommand: "check").Offer!.Kind.ShouldBe(ApprovalOfferKind.ForThread);
    }

    [Fact]
    public void A_plain_run_step_with_a_project_commands_rule_of_the_same_text_is_asked_with_no_offer()
    {
        PermissionEvaluation evaluation = PermissionEngine.Evaluate(Command(Check), Granted, [CommandRule.Exact("r1", CommandRules.ProjectCommandTool("check"), Check)], workflowRun: true);

        (evaluation.Outcome, evaluation.Offer!.Kind).ShouldBe((PermissionOutcome.Ask, ApprovalOfferKind.None));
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
