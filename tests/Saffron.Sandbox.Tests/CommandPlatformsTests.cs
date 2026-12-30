using Saffron.Core.Commands;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>Feature 0054: each platform's values, written out. A folder moved between the two lists changes which programs are trusted by name.</summary>
public sealed class CommandPlatformsTests
{
    [Fact]
    public void Linuxs()
    {
        CommandPlatform linux = CommandPlatforms.Linux;

        (linux.SearchPath, string.Join(':', linux.SystemFolders), string.Join(' ', linux.SignalReset), linux.TrialProgram)
            .ShouldBe(("/usr/local/bin:/usr/bin:/bin", "/usr/bin:/bin", "/usr/bin/env --default-signal", "/bin/true"));
    }

    [Fact]
    public void A_macs()
    {
        CommandPlatform mac = CommandPlatforms.Mac;

        (mac.SearchPath, string.Join(':', mac.SystemFolders), mac.SignalReset[0], mac.TrialProgram)
            .ShouldBe(("/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin", "/usr/bin:/bin:/usr/sbin:/sbin", "/usr/bin/perl", "/usr/bin/true"));
        mac.SignalReset[2].ShouldEndWith("; exit 127");
    }
}
