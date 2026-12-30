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

    /// <summary>Feature 0055, AC-5.</summary>
    [Theory]
    [InlineData("cd /tmp/logs && ls")]
    [InlineData("mkdir -p /tmp/logs && cd '/tmp/logs' && ls")]
    [InlineData("cd /tmp")]
    [InlineData("cd web && pushd /tmp/a/../b")]
    [InlineData("(cd /tmp/logs; ls)")]
    [InlineData("bash -c 'cd /tmp/logs && ls'")]
    public void A_cd_to_tmp_stays_refused_and_is_told_that_full_paths_there_work(string command)
    {
        PermissionEngine.Evaluate(Command(command), Granted, [], folders: Folders)
            .ShouldBe(PermissionEvaluation.Deny(PermissionRules.LeavesWorkingFolder, PermissionMessages.LeavesForTmp));
        PermissionMessages.LeavesForTmp.ShouldBe(PermissionMessages.LeavesWorkingFolder + " Full paths under /tmp work without cd.");
    }

    [Theory]
    [InlineData("cd /tmp/../etc")]
    [InlineData("cd /tmpfiles")]
    [InlineData("cd /etc && ls /tmp/x")]
    [InlineData("cd $D/tmp")]
    [InlineData("cd ..; cd /tmp/x")]
    [InlineData("cat ../../x > /tmp/y")]
    public void Any_other_refused_cd_says_nothing_of_tmp(string command) =>
        PermissionEngine.Evaluate(Command(command), Granted, [], folders: Folders)
            .ShouldBe(PermissionEvaluation.Deny(PermissionRules.LeavesWorkingFolder, PermissionMessages.LeavesWorkingFolder));

    /// <summary>Feature 0055 (code review of part 4): a text the check can't read may well stay in the folder, so nobody is told that it leaves.</summary>
    [Theory]
    [InlineData("echo \"${x:-\"$y\"}\"")]
    [InlineData("echo \"${x//\\\"/}\"")]
    [InlineData("echo \"${a[$((i+1))]}\"")]
    [InlineData("echo ${ ls; }")]
    [InlineData("ls 'open")]
    [InlineData("bash -c 'echo \"${x:-\"$y\"}\"'")]
    [InlineData("bash -c \"$X\"")]
    [InlineData("ls ${x:-'a b'}; cd /tmp")]
    public void A_command_the_check_cant_read_is_refused_in_words_of_its_own(string command) =>
        PermissionEngine.Evaluate(Command(command), Granted, [], folders: Folders).ShouldBe(PermissionEvaluation.Deny(
            PermissionRules.LeavesWorkingFolder,
            "Saffron can't tell where this command goes, so it did not run. Write it more simply, without a quote or a bracket inside ${ }."));

    [Theory]
    [InlineData("cd /tmp/proj/web && ls")]
    [InlineData("ls /tmp/logs")]
    public void A_project_under_tmp_and_a_full_path_there_are_not_refused(string command) =>
        PermissionEngine.Evaluate(Command(command), Granted, [], folders: new CommandFolders("/tmp/proj", "/tmp/proj")).Outcome.ShouldBe(PermissionOutcome.Ask);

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
}
