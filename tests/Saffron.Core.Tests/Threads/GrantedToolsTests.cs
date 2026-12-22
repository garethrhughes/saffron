using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Core.Workflows;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Threads;

/// <summary>
/// The tools a turn's request is built with (feature 0007, AC-4 and AC-10). A thread whose copy cannot be read never
/// gets the assistant's tools: the turn already fails before the provider starts, and this is the guard behind that
/// (review 0001 fixes, infosec L-3).
/// </summary>
public sealed class GrantedToolsTests
{
    private static readonly DateTimeOffset Made = new(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_thread_whose_copy_cannot_be_read_is_granted_no_tools()
    {
        ThreadEntry entry = new("t1", "Title", Made, new RunSlots(static () => 1))
        {
            UnreadableCopy = new ThreadCopyRecord("t1", "reader", "home", new DefinitionFileCopy("reader.md", new string('a', 64), []), [], AgentFileMissing: true),
        };

        ThreadEngine.GrantedFor(entry).ShouldBeEmpty();
    }

    [Fact]
    public void A_workflow_thread_whose_copy_cannot_be_read_is_granted_no_tools()
    {
        // Feature 0013, section 3: the turn fails before the provider starts; this is the guard behind that.
        ThreadEntry entry = new("t1", "Title", Made, new RunSlots(static () => 1)) { UnreadableWorkflow = UnreadableWorkflow() };

        ThreadEngine.GrantedFor(entry).ShouldBeEmpty();
    }

    [Fact]
    public void A_workflow_thread_whose_copy_cannot_be_read_is_granted_no_tools_whatever_agent_it_holds()
    {
        ThreadEntry entry = new("t1", "Title", Made, new RunSlots(static () => 1)) { UnreadableWorkflow = UnreadableWorkflow(), Agent = Reader() };

        ThreadEngine.GrantedFor(entry).ShouldBeEmpty();
    }

    [Fact]
    public void A_workflow_thread_with_no_steps_agent_is_never_granted_the_assistants_tools()
    {
        WorkflowDefinition definition = new("cycle", "Cycle", null, [], [new AgentBlock("reader", 3, "reader", [], StepContext.Fresh, null)]);
        ThreadEntry entry = new("t1", "Title", Made, new RunSlots(static () => 1)) { Workflow = new ThreadWorkflow(definition, new Dictionary<string, ThreadAgent>(), "Task") };

        ThreadEngine.GrantedFor(entry).ShouldBeEmpty();
    }

    [Fact]
    public void A_workflow_steps_agent_is_granted_its_own_tools()
    {
        WorkflowDefinition definition = new("cycle", "Cycle", null, [], [new AgentBlock("reader", 3, "reader", [], StepContext.Fresh, null)]);
        ThreadEntry entry = new("t1", "Title", Made, new RunSlots(static () => 1)) { Workflow = new ThreadWorkflow(definition, new Dictionary<string, ThreadAgent>(), "Task"), Agent = Reader() };

        ThreadEngine.GrantedFor(entry).ShouldBe(["Read"]);
    }

    [Fact]
    public void The_built_in_assistant_is_granted_every_tool()
    {
        ThreadEntry entry = new("t1", "Title", Made, new RunSlots(static () => 1));

        ThreadEngine.GrantedFor(entry).ShouldBe(ScratchpadPolicy.Tools);
    }

    private static WorkflowCopyRecord UnreadableWorkflow() =>
        new("t1", "cycle", "home", new DefinitionFileCopy("cycle.yml", new string('a', 64), []), [], [], "{}", FileMissing: true);

    private static ThreadAgent Reader() => new(
        "reader", new string('b', 64), ["Read"], "Read.", new ThreadCopyRecord("t1", "reader", "home", new DefinitionFileCopy("reader.md", new string('b', 64), []), []), [],
        Saffron.Core.Definitions.ReturnsDeclaration.Default);
}
