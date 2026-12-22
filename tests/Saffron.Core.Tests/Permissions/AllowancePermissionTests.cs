using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>
/// Feature 0031 (ADR 0072): how the thread's allowances decide a command, after every fixed rule, the network, a skill's
/// scripts and a workflow's own run; and what the card offers when they do not.
/// </summary>
public sealed class AllowancePermissionTests
{
    private static readonly IReadOnlyList<string> Granted = ["Read", "Bash"];

    /// <summary>Round 2: the run tool's folders (infosec I-1) and every reading program found in /usr/bin (infosec L-3), unless a test says otherwise.</summary>
    private static readonly CommandFolders Folders = new("/work", "/work");

    private static PermissionEvaluation Evaluate(
        PermissionRequest request, IReadOnlyCollection<string> granted, IReadOnlyList<CommandRule> threadRules, string? commandsUnavailable = null,
        IReadOnlyList<string>? askFolders = null, bool workflowRun = false, CommandFolders? folders = null, string? projectCommand = null,
        IReadOnlyCollection<ThreadAllowance>? allowances = null, Func<string, bool>? systemProgram = null) =>
        PermissionEngine.Evaluate(
            request, granted, threadRules, commandsUnavailable, askFolders, workflowRun, folders ?? Folders, projectCommand, allowances, systemProgram ?? (_ => true));

    private static PermissionRequest Command(string command, PermissionFlags flags = PermissionFlags.None) =>
        new("call-1", "Bash", ToolEffect.Runs, command, "{}", ToolVerdict.Allowed, command, null, flags);

    [Fact]
    public void A_reading_command_runs_under_the_reading_allowance_by_a_rule_named_for_it()
    {
        Evaluate(Command("grep -rn X src | head -20"), Granted, [], allowances: [ThreadAllowance.Reading])
            .ShouldBe(PermissionEvaluation.Allow(PermissionBy.ThreadAllowance, "allowance:reading"));
    }

    [Fact]
    public void A_build_runs_under_the_builds_and_tests_allowance()
    {
        Evaluate(Command("dotnet build path 2>&1 | tail -5"), Granted, [], allowances: [ThreadAllowance.BuildsAndTests])
            .ShouldBe(PermissionEvaluation.Allow(PermissionBy.ThreadAllowance, "allowance:builds_and_tests"));
    }

    [Fact]
    public void Builds_and_tests_includes_reading()
    {
        Evaluate(Command("ls dir/*.cs"), Granted, [], allowances: [ThreadAllowance.BuildsAndTests]).Outcome.ShouldBe(PermissionOutcome.Allow);
    }

    [Fact]
    public void Reading_does_not_cover_a_build_and_offers_builds_and_tests()
    {
        PermissionEvaluation evaluation = Evaluate(Command("dotnet test 2>&1 | tail -5"), Granted, [], allowances: [ThreadAllowance.Reading]);

        (evaluation.Outcome, evaluation.Offer!.Allowance).ShouldBe((PermissionOutcome.Ask, ThreadAllowance.BuildsAndTests));
    }

    [Fact]
    public void A_command_no_allowance_covers_asks_with_no_allowance_offered()
    {
        PermissionEvaluation evaluation = Evaluate(Command("rm -rf bin | cat"), Granted, [], allowances: [ThreadAllowance.BuildsAndTests]);

        evaluation.ShouldBe(PermissionEvaluation.Ask(new CommandOffer(ApprovalOfferKind.None, null)));
    }

    [Fact]
    public void A_command_that_is_not_plain_offers_its_allowance_in_place_of_always_allow()
    {
        Evaluate(Command("sed -n '10,40p' file | head"), Granted, []).Offer
            .ShouldBe(new CommandOffer(ApprovalOfferKind.None, null) { Allowance = ThreadAllowance.Reading });
    }

    [Fact]
    public void A_plain_command_offers_always_allow_and_its_allowance()
    {
        Evaluate(Command("ls -la"), Granted, []).Offer.ShouldBe(new CommandOffer(ApprovalOfferKind.Exact, null) { Allowance = ThreadAllowance.Reading });
    }

    [Fact]
    public void A_held_allowance_offers_nothing_more_for_what_it_covers_but_runs_it()
    {
        Evaluate(Command("cat a"), Granted, [], allowances: [ThreadAllowance.Reading]).By.ShouldBe(PermissionBy.ThreadAllowance);
    }

    [Fact]
    public void An_exact_rule_still_decides_first_by_its_own_id()
    {
        Evaluate(Command("ls -la"), Granted, [CommandRule.Exact("r1", "Bash", "ls -la")], allowances: [ThreadAllowance.Reading])
            .ShouldBe(PermissionEvaluation.Allow(PermissionBy.ThreadRule, "r1"));
    }

    // AC-5: the allowance never gives the network.
    [Fact]
    public void A_covered_command_that_asks_for_the_network_still_asks_for_the_network()
    {
        PermissionEvaluation evaluation = Evaluate(Command("dotnet restore", PermissionFlags.Network), Granted, [], allowances: [ThreadAllowance.BuildsAndTests]);

        (evaluation.Outcome, evaluation.Rule, evaluation.Offer!.Kind, evaluation.Offer.Allowance).ShouldBe((PermissionOutcome.Ask, PermissionRules.Network, ApprovalOfferKind.Network, (ThreadAllowance?)null));
    }

    [Fact]
    public void The_git_guard_refuses_before_any_allowance()
    {
        Evaluate(Command("git push"), Granted, [], allowances: [ThreadAllowance.BuildsAndTests]).Rule.ShouldBe(PermissionRules.GitPublish);
    }

    /// <summary>
    /// Feature 0035, AC-12: Saffron now pushes from the panel, and an agent still never does. Every spelling is refused under every
    /// thread allowance, an exact Always-allow rule for the same text, the network flag, a workflow's own run and a project command.
    /// </summary>
    [Theory]
    [InlineData("git push")]
    [InlineData("git push origin main")]
    [InlineData("git -C x push")]
    [InlineData("git --git-dir=.git push origin HEAD")]
    [InlineData("git push --force")]
    [InlineData("git push --force-with-lease origin main")]
    [InlineData("git push -u origin HEAD:refs/heads/main")]
    [InlineData("dotnet build && git push")]
    [InlineData("git -c core.hooksPath=/dev/null push")]
    public void An_agents_push_is_refused_under_every_allowance_and_rule(string command)
    {
        IReadOnlyCollection<ThreadAllowance>[] held = [[], [ThreadAllowance.Reading], [ThreadAllowance.BuildsAndTests], Enum.GetValues<ThreadAllowance>()];
        CommandRule always = CommandRule.Exact("r1", "Bash", command);
        foreach (IReadOnlyCollection<ThreadAllowance> allowances in held)
        {
            foreach (PermissionFlags flags in (PermissionFlags[])[PermissionFlags.None, PermissionFlags.Network])
            {
                Evaluate(Command(command, flags), Granted, [always], allowances: allowances).ShouldSatisfyAllConditions(
                    evaluation => evaluation.Outcome.ShouldBe(PermissionOutcome.Deny),
                    evaluation => evaluation.Rule.ShouldBe(PermissionRules.GitPublish));
                Evaluate(Command(command, flags), Granted, [always], workflowRun: true, projectCommand: "test", allowances: allowances)
                    .Rule.ShouldBe(PermissionRules.GitPublish);
            }
        }
    }

    /// <summary>
    /// Feature 0036, AC-18 (review of stream B, M2): Saffron asks the user's credential helper for a host token, and an agent never does.
    /// Every spelling is refused under every thread allowance, an exact Always-allow rule for the same text, the network flag, a workflow's
    /// own run and a project command.
    /// </summary>
    [Theory]
    [InlineData("git credential fill")]
    [InlineData("printf 'protocol=https\\nhost=github.com\\n\\n' | git credential fill")]
    [InlineData("git -C x credential fill")]
    [InlineData("git -c credential.helper=store credential fill")]
    [InlineData("ls && git credential fill < req.txt")]
    public void An_agents_credential_fill_is_refused_under_every_allowance_and_rule(string command)
    {
        IReadOnlyCollection<ThreadAllowance>[] held = [[], [ThreadAllowance.Reading], [ThreadAllowance.BuildsAndTests], Enum.GetValues<ThreadAllowance>()];
        CommandRule always = CommandRule.Exact("r1", "Bash", command);
        foreach (IReadOnlyCollection<ThreadAllowance> allowances in held)
        {
            foreach (PermissionFlags flags in (PermissionFlags[])[PermissionFlags.None, PermissionFlags.Network])
            {
                Evaluate(Command(command, flags), Granted, [always], allowances: allowances).Outcome.ShouldBe(PermissionOutcome.Deny, $"{allowances.Count} {flags}");
                Evaluate(Command(command, flags), Granted, [always], workflowRun: true, projectCommand: "test", allowances: allowances).Outcome
                    .ShouldBe(PermissionOutcome.Deny, $"run {allowances.Count} {flags}");
            }
        }
    }

    [Fact]
    public void A_covered_command_leaving_the_working_folder_is_still_refused()
    {
        Evaluate(Command("cat ../../../../etc/passwd"), Granted, [], folders: new CommandFolders("/w/proj", "/w/proj"), allowances: [ThreadAllowance.Reading])
            .Rule.ShouldBe(PermissionRules.LeavesWorkingFolder);
    }

    [Fact]
    public void A_covered_command_naming_a_skill_that_asks_still_asks_with_no_allowance_offered()
    {
        PermissionEvaluation evaluation = Evaluate(Command("cat /skills/s/run.sh"), Granted, [], askFolders: ["/skills/s"], allowances: [ThreadAllowance.Reading]);

        (evaluation.Rule, evaluation.Offer!.Allowance).ShouldBe((PermissionRules.SkillScripts, (ThreadAllowance?)null));
    }

    // AC-8: a workflow's own run step is asked every round; no allowance covers it or is offered on its card.
    [Fact]
    public void A_workflow_run_step_is_not_covered_by_an_allowance()
    {
        PermissionEvaluation evaluation = Evaluate(Command("dotnet test"), Granted, [], workflowRun: true, allowances: [ThreadAllowance.BuildsAndTests]);

        (evaluation.Rule, evaluation.Offer!.Allowance).ShouldBe((PermissionRules.WorkflowRun, (ThreadAllowance?)null));
    }

    [Fact]
    public void A_project_commands_card_is_unchanged()
    {
        Evaluate(Command("dotnet test"), Granted, [], projectCommand: "check", allowances: [])
            .ShouldBe(new PermissionEvaluation(PermissionOutcome.Ask, null, PermissionRules.ProjectCommand, null, new CommandOffer(ApprovalOfferKind.ForThread, null)));
    }

    [Fact]
    public void Another_tool_than_a_command_is_not_touched_by_an_allowance()
    {
        PermissionRequest read = new("call-1", "Read", ToolEffect.Reads, "a.txt", "{}", ToolVerdict.Allowed, null, null, PermissionFlags.None);

        Evaluate(read, Granted, [], allowances: [ThreadAllowance.Reading]).Rule.ShouldBe(PermissionRules.Folder);
    }

    // Round 2, infosec I-1: allowances are consulted only for Saffron's own run tool, whose calls come with their folders.
    [Fact]
    public void A_command_without_the_run_tools_folders_is_neither_covered_nor_offered_an_allowance()
    {
        PermissionEngine.Evaluate(Command("grep -rn X src"), Granted, [], folders: null, allowances: [ThreadAllowance.Reading], systemProgram: _ => true)
            .ShouldBe(PermissionEvaluation.Ask(new CommandOffer(ApprovalOfferKind.Exact, null)));
    }

    // Round 2, infosec L-3: a reading program counts only when the sandbox's PATH finds it in /usr/bin or /bin.
    [Fact]
    public void A_reading_program_found_outside_the_system_folders_is_neither_covered_nor_offered()
    {
        PermissionEngine.Evaluate(Command("grep -rn X src"), Granted, [], folders: Folders, allowances: [ThreadAllowance.Reading], systemProgram: name => name != "grep")
            .ShouldBe(PermissionEvaluation.Ask(new CommandOffer(ApprovalOfferKind.Exact, null)));
    }

    [Fact]
    public void With_no_way_to_find_programs_no_reading_command_is_covered()
    {
        PermissionEngine.Evaluate(Command("cat a.txt"), Granted, [], folders: Folders, allowances: [ThreadAllowance.Reading], systemProgram: null)
            .Outcome.ShouldBe(PermissionOutcome.Ask);
    }

    [Fact]
    public void A_build_is_covered_wherever_its_program_is_found()
    {
        PermissionEngine.Evaluate(Command("dotnet build"), Granted, [], folders: Folders, allowances: [ThreadAllowance.BuildsAndTests], systemProgram: _ => false)
            .Outcome.ShouldBe(PermissionOutcome.Allow);
    }

    [Fact]
    public void A_shell_builtin_needs_no_program_found()
    {
        PermissionEngine.Evaluate(Command("cd src && echo here"), Granted, [], folders: Folders, allowances: [ThreadAllowance.Reading], systemProgram: _ => false)
            .Outcome.ShouldBe(PermissionOutcome.Allow);
    }

    [Fact]
    public void A_timeout_found_outside_the_system_folders_is_not_covered()
    {
        PermissionEngine.Evaluate(Command("timeout 5 cat a.txt"), Granted, [], folders: Folders, allowances: [ThreadAllowance.Reading], systemProgram: name => name != "timeout")
            .Outcome.ShouldBe(PermissionOutcome.Ask);
    }
}
