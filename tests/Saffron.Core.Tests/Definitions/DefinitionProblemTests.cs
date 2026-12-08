using Saffron.Core.Definitions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Definitions;

/// <summary>Infosec L-1 (feature 0015): a problem's file is drawn as its reason is, hidden characters replaced.</summary>
public sealed class DefinitionProblemTests
{
    [Fact]
    public void A_problems_file_draws_a_direction_mark_as_a_replacement_character()
    {
        new DefinitionProblem("agents/evil‮txt.md", 2, "Bad.").ToString().ShouldBe("agents/evil�txt.md, line 2: Bad.");
    }
}
