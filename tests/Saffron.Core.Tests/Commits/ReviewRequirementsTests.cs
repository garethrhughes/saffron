using Saffron.Contracts.Commits;
using Saffron.Core.Commits;
using Saffron.Core.Definitions;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commits;

/// <summary>Feature 0020, AC-1: what a rule's requirement and a repository's suggestion file may say.</summary>
public sealed class ReviewRequirementsTests
{
    private static readonly IYamlReader Yaml = new YamlDotNetReader();

    [Theory]
    [InlineData("reviewer", """verdict in ["pass", "pass_with_comments"]""")]
    [InlineData("security-review", "findings_count == 0")]
    [InlineData("reviewer", "blocking == false")]
    [InlineData("reviewer", "counts.blocking <= 0")]
    public void A_condition_in_the_workflow_grammar_naming_the_fields_directly_is_read(string agent, string condition) =>
        ReviewRuleService.Check([new ReviewRequirement(agent, condition)]).ShouldBeNull();

    [Theory]
    [InlineData("Reviewer", "verdict == \"pass\"")]
    [InlineData("reviewer", "")]
    [InlineData("reviewer", "reviewer.verdict == \"pass\"")]
    [InlineData("reviewer", "verdict ==")]
    [InlineData("reviewer", "$(rm -rf ~)")]
    [InlineData("reviewer", "verdict == \"pass\" and summary != \"\"")]
    [InlineData("reviewer", "verdict is skipped")]
    public void A_requirement_that_cannot_be_read_is_refused_with_a_sentence(string agent, string condition) =>
        ReviewRuleService.Check([new ReviewRequirement(agent, condition)]).ShouldNotBeNullOrWhiteSpace();

    [Fact]
    public void A_rule_names_one_reviewer_at_least() => ReviewRuleService.Check([]).ShouldNotBeNull();

    [Fact]
    public void A_rule_names_at_most_eight() =>
        ReviewRuleService.Check([.. Enumerable.Range(0, ReviewRuleView.MostReviewers + 1).Select(n => new ReviewRequirement($"r{n}", "verdict == \"pass\""))]).ShouldNotBeNull();

    [Fact]
    public void The_suggestion_file_lists_reviewers_with_their_conditions()
    {
        IReadOnlyList<ReviewRequirement> suggested = ReviewRuleService.ParseSuggestion(
            Yaml, "reviewers:\n  - agent: security\n    condition: verdict == \"pass\"\n  - agent: reviewer\n    condition: 'verdict in [\"pass\"]'\n");

        suggested.ShouldBe([new("security", "verdict == \"pass\""), new("reviewer", "verdict in [\"pass\"]")]);
    }

    [Theory]
    [InlineData("reviewers: []\n")]
    [InlineData("reviewers:\n  - agent: security\n")]
    [InlineData("reviewers:\n  - agent: security\n    condition: verdict == \"pass\"\n    run: rm -rf ~\n")]
    [InlineData("reviewers:\n  - agent: security\n    condition: verdict == \"pass\"\nremove: [reviewer]\n")]
    [InlineData("- agent: security\n")]
    public void A_suggestion_file_that_says_anything_else_is_refused(string text) =>
        Should.Throw<DefinitionFormatException>(() => ReviewRuleService.ParseSuggestion(Yaml, text));

    [Fact]
    public void A_condition_with_a_hidden_character_is_refused_and_the_problem_shows_none()
    {
        ReviewRequirements.Parse(new ReviewRequirement("reviewer", "summary != \"a\u202Eb\""), out string? problem).ShouldBeNull();
        problem.ShouldNotBeNull();

        ReviewRequirements.Parse(new ReviewRequirement("re\u202Eviewer", "verdict == \"pass\""), out string? named).ShouldBeNull();
        named.ShouldNotBeNull().ShouldNotContain("\u202E");
    }
}
