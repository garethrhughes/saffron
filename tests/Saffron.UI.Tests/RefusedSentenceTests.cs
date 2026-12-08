using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>DQ-151: a refused start, contracted, its reason starting lower case; a name or a literal at its start is kept as written.</summary>
public sealed class RefusedSentenceTests
{
    [Fact]
    public void A_workflows_refusal_is_contracted_and_its_reason_starts_lower_case() =>
        WorkflowSentences.Refused("Two of the workflow's agents carry different skills named notes.")
            .ShouldBe("The workflow couldn't be started: two of the workflow's agents carry different skills named notes.");

    [Fact]
    public void An_agents_refusal_matches_the_workflows() =>
        AgentSentences.Refused("This provider doesn't offer the model gpt-9.")
            .ShouldBe("The agent couldn't be started: this provider doesn't offer the model gpt-9.");

    [Theory]
    [InlineData("Saffron couldn't get this provider's models, so it can't check haiku.")]
    [InlineData("SKILL.md is missing.")]
    [InlineData("reviewer.md, line 4: Add Read to tools: the agent needs it to read its skills.")]
    public void A_reason_that_starts_with_a_name_or_a_literal_keeps_its_first_letter(string reason) =>
        WorkflowSentences.Refused(reason).ShouldBe($"The workflow couldn't be started: {reason}");
}
