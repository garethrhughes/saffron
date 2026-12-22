using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>A probe test leaves nothing in <c>/var/tmp</c> when it ends as it should (issue #31).</summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
public sealed class SandboxRigTests
{
    [Fact]
    public async Task A_rig_whose_command_made_a_name_that_is_not_utf8_leaves_nothing_behind()
    {
        SandboxRig rig = new();
        using (rig)
        {
            (await rig.ShAsync("mkdir -p \"$(printf 'a\\377b')/c\" && echo made")).Kept.ShouldBe("made\n");
        }

        Directory.Exists(rig.Root).ShouldBeFalse();
    }
}
