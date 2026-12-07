using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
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
        ThreadEntry entry = new("t1", "Title", Made)
        {
            UnreadableCopy = new ThreadCopyRecord("t1", "reader", "home", new DefinitionFileCopy("reader.md", new string('a', 64), []), [], AgentFileMissing: true),
        };

        ThreadEngine.GrantedFor(entry).ShouldBeEmpty();
    }

    [Fact]
    public void The_built_in_assistant_is_granted_every_tool()
    {
        ThreadEntry entry = new("t1", "Title", Made);

        ThreadEngine.GrantedFor(entry).ShouldBe(ScratchpadPolicy.Tools);
    }
}
