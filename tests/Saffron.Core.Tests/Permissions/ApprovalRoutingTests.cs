using System.Reflection;
using Saffron.Core.Permissions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>
/// Feature 0046, AC-5 (ADR 0086): where an ask goes, to the checker or to the user, from every condition that holds and never from
/// the rule's code alone. What nobody has placed goes to the user.
/// </summary>
public sealed class ApprovalRoutingTests
{
    private static ApprovalAsk Ask(string rule, string command = "npm test") => new(rule, command) { StartsInWorkingFolder = true };

    private static ApprovalAsk Run(string command = "npm test") => Ask(PermissionRules.WorkflowRun, command) with { RunOf = WorkflowOwner.UserOrSaffron };

    private static UserAskReason? Why(ApprovalAsk ask) => ApprovalRouting.Of(ask, static _ => true).AsksUser;

    /// <summary>A new ask code in <see cref="PermissionRules"/> must be placed in the switch by someone who thought about it.</summary>
    [Fact]
    public void Every_ask_of_the_permission_rules_is_placed()
    {
        string[] asks =
        [
            .. typeof(PermissionRules).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .Where(field => field.IsLiteral && field.FieldType == typeof(string))
                .Select(field => (string)field.GetRawConstantValue()!)
                .Where(code => code.StartsWith("ask:", StringComparison.Ordinal)),
        ];

        asks.Length.ShouldBeGreaterThanOrEqualTo(10);
        asks.Where(code => ApprovalRouting.PlaceOf(code) is null).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("ask:something_new")]
    [InlineData("")]
    [InlineData("ASK:EVERY_COMMAND")]
    public void An_ask_nobody_placed_goes_to_the_user(string rule) => Why(Ask(rule)).ShouldBe(UserAskReason.NotTheCheckers);

    [Theory]
    [InlineData(PermissionRules.ConnectionAsks)]
    [InlineData(PermissionRules.ConnectionAsksInProjectWorkflow)]
    [InlineData(PermissionRules.ConnectionAsksForProjectAgent)]
    [InlineData(PermissionRules.ConnectionChanged)]
    [InlineData(PermissionRules.ConnectionCutOff)]
    [InlineData(PermissionRules.SkillScripts)]
    public void Connections_and_a_skills_scripts_go_to_the_user(string rule) => Why(Ask(rule)).ShouldBe(UserAskReason.NotTheCheckers);

    [Fact]
    public void An_ordinary_command_goes_to_the_checker()
    {
        ApprovalRoute route = ApprovalRouting.Of(Ask(PermissionRules.EveryCommand), static _ => true);

        route.AsksUser.ShouldBeNull();
        route.ToChecker.ShouldBeTrue();
        route.Hosts.ShouldBeEmpty();
    }

    /// <summary>A command it can't parse is still the checker's when it doesn't ask for the network: the sandbox holds it.</summary>
    [Theory]
    [InlineData("for f in *.cs; do wc -l \"$f\"; done")]
    [InlineData("python3 - <<'E'\nprint(1)\nE")]
    [InlineData("echo 'café'\t> notes.txt")]
    public void A_command_the_parser_cannot_read_still_goes_to_the_checker_without_the_network(string command) =>
        Why(Ask(PermissionRules.EveryCommand, command)).ShouldBeNull();

    [Theory]
    [InlineData(nameof(ListedLine.NotAccepted))]
    [InlineData(nameof(ListedLine.NotInLastCommit))]
    public void A_listed_line_the_user_has_not_accepted_as_committed_goes_to_the_user_under_every_rule(string status)
    {
        ListedLine line = Enum.Parse<ListedLine>(status);
        Why(Ask(PermissionRules.EveryCommand) with { Line = line }).ShouldBe(UserAskReason.LineNotAccepted);
        Why(Ask(PermissionRules.ProjectCommand) with { Line = line }).ShouldBe(UserAskReason.LineNotAccepted);
        Why(Ask(PermissionRules.Network, "curl -q https://example.com/a") with { Line = line }).ShouldBe(UserAskReason.LineNotAccepted);
        Why(Ask(PermissionRules.EveryCommand) with { Line = line, AllowedThisTextBefore = true }).ShouldBe(UserAskReason.LineNotAccepted);
    }

    [Fact]
    public void An_accepted_line_goes_to_the_checker()
    {
        Why(Ask(PermissionRules.ProjectCommand) with { Line = ListedLine.Accepted }).ShouldBeNull();
        Why(Ask(PermissionRules.EveryCommand) with { Line = ListedLine.Accepted }).ShouldBeNull();
    }

    /// <summary>Conditions that contradict the rule are a mistake somewhere, so they fail closed.</summary>
    [Fact]
    public void A_rule_whose_own_condition_is_missing_goes_to_the_user()
    {
        Why(Ask(PermissionRules.ProjectCommand)).ShouldBe(UserAskReason.LineNotAccepted);
        Why(Ask(PermissionRules.WorkflowRun)).ShouldBe(UserAskReason.ProjectsRunStep);
        Why(Ask(PermissionRules.EveryCommand) with { Line = (ListedLine)99 }).ShouldBe(UserAskReason.LineNotAccepted);
        Why(Ask(PermissionRules.WorkflowRun) with { RunOf = (WorkflowOwner)99 }).ShouldBe(UserAskReason.ProjectsRunStep);
    }

    [Fact]
    public void A_run_step_of_the_users_or_Saffrons_workflow_goes_to_the_checker()
    {
        Why(Run()).ShouldBeNull();
        Why(Run() with { Line = ListedLine.Accepted }).ShouldBeNull();
    }

    [Fact]
    public void A_run_step_a_repository_chose_goes_to_the_user_until_they_allowed_that_text_once()
    {
        ApprovalAsk projects = Run() with { RunOf = WorkflowOwner.Project };
        ApprovalAsk notAccepted = Run() with { Line = ListedLine.NotAccepted };
        ApprovalAsk notCommitted = Run() with { Line = ListedLine.NotInLastCommit };

        Why(projects).ShouldBe(UserAskReason.ProjectsRunStep);
        Why(notAccepted).ShouldBe(UserAskReason.ProjectsRunStep);
        Why(notCommitted).ShouldBe(UserAskReason.ProjectsRunStep);
        Why(projects with { AllowedThisTextBefore = true }).ShouldBeNull();
        Why(notAccepted with { AllowedThisTextBefore = true }).ShouldBeNull();
    }

    /// <summary>The network's code hides the run step's, so whose step it is counts under it too.</summary>
    [Fact]
    public void A_projects_run_step_that_asks_for_the_network_goes_to_the_user()
    {
        ApprovalAsk ask = Ask(PermissionRules.Network, "curl -q https://example.com/a") with { RunOf = WorkflowOwner.Project };

        Why(ask).ShouldBe(UserAskReason.ProjectsRunStep);
        Why(ask with { RunOf = null }).ShouldBeNull();
    }

    [Theory]
    [InlineData(PermissionRules.EveryCommand)]
    [InlineData(PermissionRules.Network)]
    [InlineData(PermissionRules.ProjectCommand)]
    [InlineData(PermissionRules.WorkflowRun)]
    public void A_command_that_names_an_asking_skills_folder_goes_to_the_user(string rule)
    {
        ApprovalAsk ask = Ask(rule, "curl -q https://example.com/a") with
        {
            NamesAskingSkill = true,
            Line = ListedLine.Accepted,
            RunOf = WorkflowOwner.UserOrSaffron,
            AllowedThisTextBefore = true,
        };

        Why(ask).ShouldBe(UserAskReason.AskingSkill);
        Why(ask with { NamesAskingSkill = false }).ShouldBeNull();
    }

    [Fact]
    public void A_command_over_4000_characters_goes_to_the_user()
    {
        Why(Ask(PermissionRules.EveryCommand, "echo " + new string('a', 3995))).ShouldBeNull();
        Why(Ask(PermissionRules.EveryCommand, "echo " + new string('a', 3996))).ShouldBe(UserAskReason.TooLong);
    }

    [Theory]
    [InlineData("npm\u200B test")]
    [InlineData("echo \u202Etset")]
    [InlineData("echo \u0007")]
    [InlineData("echo a\rrm b")]
    [InlineData("echo \U000E0041")]
    public void A_command_a_card_draws_with_codes_goes_to_the_user(string command) =>
        Why(Ask(PermissionRules.EveryCommand, command)).ShouldBe(UserAskReason.HiddenCharacters);

    /// <summary>Half a surrogate pair, which an attribute can't hold.</summary>
    [Fact]
    public void A_command_with_half_a_character_goes_to_the_user() =>
        Why(Ask(PermissionRules.EveryCommand, "echo " + '\uD800')).ShouldBe(UserAskReason.HiddenCharacters);

    [Theory]
    [InlineData("npm publish")]
    [InlineData("npm pub")]
    [InlineData("npm --access public publish ./dist")]
    [InlineData("NPM_CONFIG_REGISTRY=https://r.example.com npm publish")]
    [InlineData("n'p'm \"publish\"")]
    [InlineData("n\\pm publish")]
    [InlineData("/usr/bin/npm publish")]
    [InlineData("npm@10 publish")]
    [InlineData("npx npm@10 publish")]
    [InlineData("bash -c 'npm publish'")]
    [InlineData("echo publish | xargs npm")]
    [InlineData("C=publish; npm $C")]
    [InlineData("npm run build && npm publish --dry-run")]
    [InlineData("npm\npublish")]
    [InlineData("npm login")]
    [InlineData("npm adduser")]
    [InlineData("npm token create")]
    [InlineData("npm unpublish left-pad")]
    [InlineData("pnpm publish -r")]
    [InlineData("pnpm -r publish")]
    [InlineData("yarn publish")]
    [InlineData("yarn npm publish")]
    [InlineData("yarn npm login")]
    [InlineData("bun publish")]
    [InlineData("npx changeset publish")]
    [InlineData("cargo publish")]
    [InlineData("cargo +nightly publish -p core")]
    [InlineData("cargo login abc")]
    [InlineData("twine upload dist/*")]
    [InlineData("python3 -m twine upload dist/*")]
    [InlineData("poetry publish")]
    [InlineData("uv publish")]
    [InlineData("gem push a.gem")]
    [InlineData("dotnet nuget push bin/a.nupkg")]
    [InlineData("nuget push a.nupkg")]
    [InlineData("npm config set //registry.npmjs.org/:_authToken=abc")]
    [InlineData("echo '//registry.npmjs.org/:_AUTHTOKEN=abc' >> .npmrc")]
    [InlineData("npm config set _auth abc")]
    public void A_package_managers_publish_login_or_token_form_goes_to_the_user(string command) =>
        Why(Ask(PermissionRules.EveryCommand, command)).ShouldBe(UserAskReason.Publishes);

    [Theory]
    [InlineData("npm ci")]
    [InlineData("npm run build")]
    [InlineData("pnpm --filter web test")]
    [InlineData("yarn add react")]
    [InlineData("cargo build --release")]
    [InlineData("dotnet publish src/App -c Release")]
    [InlineData("dotnet nuget locals all --list")]
    [InlineData("python3 -m pytest tests/test_login.py")]
    [InlineData("uv run pytest")]
    [InlineData("python3 -m pytest tests/test_auth.py")]
    [InlineData("git log --oneline")]
    [InlineData("npm test -- publisher.test.ts")]
    public void Everyday_package_commands_are_not_publishing(string command) =>
        Why(Ask(PermissionRules.EveryCommand, command)).ShouldBeNull();

    [Fact]
    public void The_network_goes_to_the_checker_with_the_hosts_the_command_names()
    {
        ApprovalRoute route = ApprovalRouting.Of(
            Ask(PermissionRules.Network, "curl -qfsSL https://Example.com/a -o a && wget --no-config --no-netrc https://files.example.org/b"), static _ => true);

        route.ToChecker.ShouldBeTrue();
        route.Hosts.ShouldBe(["example.com", "files.example.org"]);
    }

    [Fact]
    public void The_network_goes_to_the_user_when_the_command_is_not_a_listed_form()
    {
        ApprovalRoute route = ApprovalRouting.Of(Ask(PermissionRules.Network, "npm ci"), static _ => true);

        route.AsksUser.ShouldBe(UserAskReason.NetworkFormNotListed);
        route.Hosts.ShouldBeEmpty();
    }

    [Fact]
    public void The_network_goes_to_the_user_outside_the_working_folder_or_when_a_message_was_cut()
    {
        ApprovalAsk ask = Ask(PermissionRules.Network, "curl -q https://example.com/a");

        Why(ask with { StartsInWorkingFolder = false }).ShouldBe(UserAskReason.StartsElsewhere);
        Why(ask with { MessageCut = true }).ShouldBe(UserAskReason.MessageCut);
        Why(Ask(PermissionRules.EveryCommand) with { StartsInWorkingFolder = false, MessageCut = true }).ShouldBeNull();
    }

    /// <summary>A rule other than the network's with the flag set: the conditions decide, not the code.</summary>
    [Fact]
    public void A_command_that_asks_for_the_network_under_another_rule_is_held_to_the_networks_form() =>
        Why(Ask(PermissionRules.EveryCommand, "npm ci") with { AsksForNetwork = true }).ShouldBe(UserAskReason.NetworkFormNotListed);

    [Fact]
    public void An_ask_says_nothing_of_the_command_in_text() =>
        Ask(PermissionRules.EveryCommand, "secret words").ToString().ShouldNotContain("secret");
}
