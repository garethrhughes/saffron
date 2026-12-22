using System.Text.Json;
using Saffron.Core.Workflows;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>Feature 0036, AC-9: a <c>publish</c> step's <c>pull_request:</c> runs, and the step's output names the pull request.</summary>
public sealed class PublishPullRequestTests
{
    private static readonly YamlDotNetReader Yaml = new();

    [Fact]
    public void A_publish_step_with_pull_request_asks_for_one_and_one_without_does_not()
    {
        WorkflowDefinition workflow = WorkflowParser.Parse(Yaml, "flow.yml", "name: P\nsteps:\n  - agent: developer\n  - id: pr\n    publish:\n      pull_request: {}\n  - id: plain\n    publish: {}\n");

        workflow.Steps.OfType<PublishBlock>().Select(step => step.PullRequest).ShouldBe([true, false]);
    }

    [Fact]
    public void The_output_names_whether_a_pull_request_was_opened_and_its_number_and_link()
    {
        JsonElement output = PublishOutput.Of(committed: true, "c1", pushed: true, "origin", "saffron/t", new PublishedPullRequest(12, "https://github.com/o/r/pull/12"));

        output.GetRawText().ShouldBe(
            """{"committed":true,"commit":"c1","pushed":true,"remote":"origin","branch":"saffron/t","opened":true,"pull_request":{"number":12,"url":"https://github.com/o/r/pull/12"}}""");
    }

    [Fact]
    public void With_no_pull_request_the_output_says_none_was_opened()
    {
        PublishOutput.Nothing.GetRawText().ShouldBe("""{"committed":false,"commit":null,"pushed":false,"remote":null,"branch":null,"opened":false,"pull_request":null}""");
    }

    [Fact]
    public void The_types_name_the_new_fields_for_conditions_and_the_returned_block()
    {
        (PublishOutput.Types["opened"], PublishOutput.Types["pull_request"], PublishOutput.Types["pull_request.number"], PublishOutput.Types["pull_request.url"])
            .ShouldBe(("boolean", "object", "number", "text"));
    }
}
