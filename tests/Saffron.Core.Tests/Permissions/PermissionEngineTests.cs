using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>The evaluation order of feature 0003, section 4.2: fixed rules, the folder, the thread's rules, then the user.</summary>
public sealed class PermissionEngineTests
{
    private static readonly IReadOnlyList<string> Granted = ["Read", "Grep", "Glob", "Edit", "Write", "Bash"];

    [Fact]
    public void A_tool_not_granted_to_the_turn_is_denied_by_the_fixed_rule()
    {
        PermissionEvaluation evaluation = Evaluate(Request("WebFetch", ToolEffect.Network, ToolVerdict.NotGranted));

        evaluation.ShouldBe(PermissionEvaluation.Deny(PermissionRules.NotGranted, PermissionMessages.NotGranted));
    }

    [Fact]
    public void A_tool_the_runtime_calls_granted_but_absent_from_the_turn_is_denied_whatever_its_verdict()
    {
        // The adapter's verdict said Allowed, yet Core never granted the tool: Core's own list decides.
        PermissionEvaluation evaluation = PermissionEngine.Evaluate(Request("Bash", ToolEffect.Runs, ToolVerdict.Allowed, command: "ls"), ["Read"], []);

        evaluation.Rule.ShouldBe(PermissionRules.NotGranted);
        evaluation.Outcome.ShouldBe(PermissionOutcome.Deny);
    }

    [Theory]
    [InlineData(ToolVerdict.OutsideFolder, PermissionRules.OutsideFolder, PermissionMessages.OutsideFolder)]
    [InlineData(ToolVerdict.Protected, PermissionRules.Protected, PermissionMessages.Protected)]
    [InlineData(ToolVerdict.NotGranted, PermissionRules.NotGranted, PermissionMessages.NotGranted)]
    [InlineData(ToolVerdict.Repository, PermissionRules.GitDir, PermissionMessages.GitDir)]
    public void A_call_the_folder_policy_refused_is_denied_by_its_fixed_rule(ToolVerdict verdict, string rule, string message)
    {
        Evaluate(Request("Edit", ToolEffect.Writes, verdict)).ShouldBe(PermissionEvaluation.Deny(rule, message));
    }

    [Theory]
    [InlineData("Grep")]
    [InlineData("Glob")]
    public void A_search_refused_for_a_git_folder_is_told_what_to_do_instead(string tool) =>
        Evaluate(Request(tool, ToolEffect.Reads, ToolVerdict.Repository)).ShouldBe(PermissionEvaluation.Deny(PermissionRules.GitDir, PermissionMessages.GitDirSearch));

    [Fact]
    public void A_search_a_version_was_not_checked_for_says_so_and_what_to_do_instead() =>
        Evaluate(Request("Grep", ToolEffect.Reads, ToolVerdict.SearchUnproven)).ShouldBe(PermissionEvaluation.Deny(
            PermissionRules.GitDir,
            "Saffron hasn't checked this version of Claude Code for this kind of search, so it was refused. Name file types in it, as in **/*.cs."));

    [Fact]
    public void A_command_asking_to_run_outside_the_sandbox_is_denied_even_with_a_matching_rule()
    {
        PermissionRequest request = Request("Bash", ToolEffect.Runs, ToolVerdict.Allowed, command: "ls", flags: PermissionFlags.UnsandboxedRequested);

        PermissionEvaluation evaluation = PermissionEngine.Evaluate(request, Granted, [CommandRule.Exact("r1", "Bash", "ls")]);

        evaluation.ShouldBe(PermissionEvaluation.Deny(PermissionRules.Unsandboxed, PermissionMessages.Unsandboxed));
    }

    [Fact]
    public void A_background_command_is_denied()
    {
        PermissionRequest request = Request("Bash", ToolEffect.Runs, ToolVerdict.Allowed, command: "npm start", flags: PermissionFlags.Background);

        Evaluate(request).ShouldBe(PermissionEvaluation.Deny(PermissionRules.Background, PermissionMessages.Background));
    }

    [Theory]
    [InlineData("Read", ToolEffect.Reads)]
    [InlineData("Grep", ToolEffect.Reads)]
    [InlineData("Write", ToolEffect.Writes)]
    [InlineData("Edit", ToolEffect.Writes)]
    public void Reads_and_writes_inside_the_folder_are_allowed_by_the_fixed_rule(string tool, ToolEffect effect)
    {
        Evaluate(Request(tool, effect, ToolVerdict.Allowed)).ShouldBe(PermissionEvaluation.Allow(PermissionBy.Fixed, PermissionRules.Folder));
    }

    [Fact]
    public void A_command_on_a_machine_where_commands_cannot_run_is_refused_by_a_fixed_rule_before_any_thread_rule()
    {
        PermissionRequest request = Request("Bash", ToolEffect.Runs, ToolVerdict.Allowed, command: "ls");
        CommandRule always = CommandRule.Exact("r1", "Bash", "ls");

        PermissionEvaluation evaluation = PermissionEngine.Evaluate(request, Granted, [always], commandsUnavailable: "Commands can't run here.");

        evaluation.ShouldBe(PermissionEvaluation.Deny(PermissionRules.SandboxUnavailable, "Commands can't run here."));
    }

    [Fact]
    public void A_file_tool_still_works_where_commands_cannot_run()
    {
        PermissionEngine.Evaluate(Request("Read", ToolEffect.Reads, ToolVerdict.Allowed), Granted, [], commandsUnavailable: "x")
            .ShouldBe(PermissionEvaluation.Allow(PermissionBy.Fixed, PermissionRules.Folder));
    }

    [Fact]
    public void A_command_with_no_rule_asks_the_user_with_the_offer()
    {
        PermissionEvaluation evaluation = Evaluate(Request("Bash", ToolEffect.Runs, ToolVerdict.Allowed, command: "npm install --save-dev msw"));

        evaluation.Outcome.ShouldBe(PermissionOutcome.Ask);
        evaluation.Rule.ShouldBe(PermissionRules.EveryCommand);
        evaluation.Offer.ShouldBe(new CommandOffer(ApprovalOfferKind.Exact, null));
    }

    [Fact]
    public void A_command_a_thread_rule_matches_is_allowed_by_that_rule()
    {
        PermissionRequest request = Request("Bash", ToolEffect.Runs, ToolVerdict.Allowed, command: "ls -la");

        PermissionEvaluation evaluation = PermissionEngine.Evaluate(request, Granted, [CommandRule.Exact("r-ls", "Bash", "ls -la")]);

        evaluation.ShouldBe(PermissionEvaluation.Allow(PermissionBy.ThreadRule, "r-ls"));
    }

    [Fact]
    public void A_longer_command_than_an_exact_rule_still_asks()
    {
        PermissionRequest request = Request("Bash", ToolEffect.Runs, ToolVerdict.Allowed, command: "ls; touch x");

        PermissionEngine.Evaluate(request, Granted, [CommandRule.Exact("r-ls", "Bash", "ls")]).Outcome.ShouldBe(PermissionOutcome.Ask);
    }

    [Fact]
    public void A_git_commit_is_refused_before_an_exact_thread_rule()
    {
        // Feature 0004, section 6.2: the guard runs before the thread's rules, so an Always allow made in 2b cannot let it through.
        PermissionRequest request = Request("Bash", ToolEffect.Runs, ToolVerdict.Allowed, command: "git commit -m x");

        PermissionEvaluation evaluation = PermissionEngine.Evaluate(request, Granted, [CommandRule.Exact("r1", "Bash", "git commit -m x")]);

        evaluation.ShouldBe(PermissionEvaluation.Deny(PermissionRules.GitPublish, PermissionMessages.GitPublish));
    }

    [Fact]
    public void A_command_naming_git_in_a_way_saffron_cannot_read_is_refused_as_unsure_before_a_thread_rule()
    {
        PermissionRequest request = Request("Bash", ToolEffect.Runs, ToolVerdict.Allowed, command: "sh -c 'git push'");

        PermissionEvaluation evaluation = PermissionEngine.Evaluate(request, Granted, [CommandRule.Exact("r1", "Bash", "sh -c 'git push'")]);

        evaluation.ShouldBe(PermissionEvaluation.Deny(PermissionRules.GitUnsure, PermissionMessages.GitBeside) with { GitCause = GitCause.Beside });
    }

    [Fact]
    public void A_background_git_push_is_refused_as_background_first()
    {
        // Section 6.2: the guard comes after the unsandboxed and background checks.
        PermissionRequest request = Request("Bash", ToolEffect.Runs, ToolVerdict.Allowed, command: "git push", flags: PermissionFlags.Background);

        Evaluate(request).Rule.ShouldBe(PermissionRules.Background);
    }

    [Fact]
    public void Read_only_git_asks_the_user_as_any_command()
    {
        PermissionEvaluation evaluation = Evaluate(Request("Bash", ToolEffect.Runs, ToolVerdict.Allowed, command: "git status"));

        evaluation.Outcome.ShouldBe(PermissionOutcome.Ask);
        evaluation.Rule.ShouldBe(PermissionRules.EveryCommand);
    }

    [Fact]
    public void Read_only_git_with_an_exact_thread_rule_is_allowed_by_it()
    {
        PermissionRequest request = Request("Bash", ToolEffect.Runs, ToolVerdict.Allowed, command: "git status");

        PermissionEngine.Evaluate(request, Granted, [CommandRule.Exact("r-st", "Bash", "git status")]).ShouldBe(PermissionEvaluation.Allow(PermissionBy.ThreadRule, "r-st"));
    }

    [Fact]
    public void A_command_with_no_text_is_denied()
    {
        Evaluate(Request("Bash", ToolEffect.Runs, ToolVerdict.Allowed, command: null)).Rule.ShouldBe(PermissionRules.NotGranted);
    }

    [Theory]
    [InlineData(ToolEffect.Network)]
    [InlineData(ToolEffect.Other)]
    public void A_granted_tool_with_another_effect_is_denied(ToolEffect effect)
    {
        Evaluate(Request("Bash", effect, ToolVerdict.Allowed, command: "ls")).Rule.ShouldBe(PermissionRules.NotGranted);
    }

    [Fact]
    public void A_users_deny_message_carries_the_note_when_there_is_one()
    {
        PermissionMessages.UserDenied(null).ShouldBe("The user denied this.");
        PermissionMessages.UserDenied("  ").ShouldBe("The user denied this.");
        PermissionMessages.UserDenied("use pnpm").ShouldBe("The user denied this. Their note: use pnpm");
    }

    private static PermissionEvaluation Evaluate(PermissionRequest request) => PermissionEngine.Evaluate(request, Granted, []);

    private static PermissionRequest Request(string tool, ToolEffect effect, ToolVerdict verdict, string? command = null, PermissionFlags flags = PermissionFlags.None) =>
        new("call-1", tool, effect, "target", "{}", verdict, command, Reason: null, flags);
}
