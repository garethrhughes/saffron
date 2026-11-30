using Saffron.Contracts.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Contracts;

public sealed class ComposerStateTests
{
    public static TheoryData<SendBlock> EveryBlock => [.. Enum.GetValues<SendBlock>()];

    [Theory]
    [MemberData(nameof(EveryBlock))]
    public void Can_send_only_when_nothing_blocks_it(SendBlock block)
    {
        new ComposerState(block, []).CanSend.ShouldBe(block == SendBlock.None);
    }
}
