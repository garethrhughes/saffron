using Saffron.Core.Commands;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

public sealed class SandboxMessagesTests
{
    [Fact]
    public void A_folder_too_large_to_check_for_sockets_says_so_and_why()
    {
        // Feature 0023, round 3: the row and the agent read the same sentence (the limit is proposed, for the owner).
        SandboxMessages.For(SandboxReasons.FolderTooLarge)
            .ShouldBe("Saffron could not check the project folder for sockets: it holds more than 1,000,000 files or folders nested deeper than 256.");
    }
}
