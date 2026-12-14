using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>Feature 0022, AC-9 and AC-10: the permission engine refuses a command that leaves the working folder, before any rule or the user.</summary>
public sealed class LeavesFolderPermissionTests
{
    private static readonly IReadOnlyList<string> Granted = ["Bash"];
    private static readonly CommandFolders Folders = new("/w/proj", "/w/proj");

    private static PermissionRequest Command(string command) =>
        new("call-1", "Bash", ToolEffect.Runs, command, "{}", ToolVerdict.Allowed, command, Reason: null, PermissionFlags.None);

    [Fact]
    public void A_command_that_climbs_out_of_the_folder_is_refused_with_its_reason_and_sentence()
    {
        PermissionEngine.Evaluate(Command("cd ../../../../"), Granted, [], folders: Folders)
            .ShouldBe(PermissionEvaluation.Deny(PermissionRules.LeavesWorkingFolder, PermissionMessages.LeavesWorkingFolder));
    }

    [Fact]
    public void The_reason_and_the_agents_sentence_are_the_briefs()
    {
        PermissionRules.LeavesWorkingFolder.ShouldBe("fixed:leaves_working_folder");
        PermissionMessages.LeavesWorkingFolder.ShouldBe(
            "Saffron refused this command: it leaves the project folder. Commands run inside the project folder; use paths inside it.");
    }

    [Fact]
    public void An_always_allow_rule_for_the_exact_command_cannot_allow_it()
    {
        PermissionEngine.Evaluate(Command("cd .."), Granted, [CommandRule.Exact("r1", "Bash", "cd ..")], folders: Folders)
            .Rule.ShouldBe(PermissionRules.LeavesWorkingFolder);
    }

    [Fact]
    public void A_workflows_run_step_that_leaves_the_folder_is_refused_and_never_asked_about()
    {
        PermissionEngine.Evaluate(Command("cd .. && make"), Granted, [], workflowRun: true, folders: Folders)
            .Outcome.ShouldBe(PermissionOutcome.Deny);
    }

    [Fact]
    public void A_command_that_stays_in_the_folder_goes_on_to_the_user()
    {
        PermissionEngine.Evaluate(Command("cd src && ls"), Granted, [], folders: Folders).Outcome.ShouldBe(PermissionOutcome.Ask);
    }

    [Fact]
    public void Its_row_says_why_in_the_agents_sentence()
    {
        PermissionRules.RowTailFor(PermissionEngine.Evaluate(Command("cd .."), Granted, [], folders: Folders))
            .ShouldBe(PermissionMessages.LeavesWorkingFolder);
    }
}
