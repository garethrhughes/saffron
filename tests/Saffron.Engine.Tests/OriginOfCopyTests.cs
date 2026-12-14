using Saffron.Contracts.Threads;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// A copy's root name read back as where its definition came from (infosec re-review of slice 5a stream A, L-5): a name Saffron
/// does not know is taken as the project's, never as a trusted root.
/// </summary>
public sealed class OriginOfCopyTests
{
    [Theory]
    [InlineData("project", AgentOrigin.Project)]
    [InlineData("home", AgentOrigin.EveryProject)]
    [InlineData("saffron", AgentOrigin.Saffron)]
    [InlineData("", AgentOrigin.Project)]
    [InlineData("Home", AgentOrigin.Project)]
    [InlineData("elsewhere", AgentOrigin.Project)]
    public void A_root_name_is_read_back_and_an_unknown_one_is_the_projects(string root, AgentOrigin expected)
    {
        ThreadEngine.OriginOfCopy(root).ShouldBe(expected);
    }
}
