using Saffron.Core.Definitions;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Threads;

/// <summary>DQ-151: the sentence when the chosen agent didn't load, in the designer's contracted form.</summary>
public sealed class AgentRefusalTests
{
    [Fact]
    public void An_agent_that_did_not_load_with_no_problem_named_says_it_couldnt_be_loaded()
    {
        ThreadEngine.RefusalOf(new AgentLoad(null, null, null)).ShouldBe("The agent couldn't be loaded.");
    }

    [Fact]
    public void An_agent_that_did_not_load_says_its_files_problem()
    {
        ThreadEngine.RefusalOf(new AgentLoad(null, null, new DefinitionProblem("ghost", null, "No agent of this name.")))
            .ShouldBe("ghost: No agent of this name.");
    }
}
