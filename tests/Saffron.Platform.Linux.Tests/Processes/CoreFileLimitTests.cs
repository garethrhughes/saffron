using System.Diagnostics;
using Saffron.Platform.Linux.Processes;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Processes;

/// <summary>
/// Feature 0005, Z2d-2: after the call a child of this process has a core-file limit of zero, soft and hard, so the
/// system keeps no dump of it. The call lowers this test process's own limit, which nothing here needs.
/// </summary>
public sealed class CoreFileLimitTests
{
    [Fact]
    public void A_child_started_after_the_call_can_leave_no_core_file_and_cannot_raise_the_limit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "setrlimit is called on Linux only.");

        CoreFileLimit.SetToZero().ShouldBeTrue();

        Shell("ulimit -S -c").ShouldBe("0");
        Shell("ulimit -H -c").ShouldBe("0");
        Shell("ulimit -c unlimited 2>/dev/null; ulimit -S -c").ShouldBe("0");

        // A second call is as good as the first.
        CoreFileLimit.SetToZero().ShouldBeTrue();
    }

    private static string Shell(string command)
    {
        ProcessStartInfo start = new("/bin/sh") { UseShellExecute = false, RedirectStandardOutput = true };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(command);
        using Process process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        return output;
    }
}
