using System.Diagnostics;
using Microsoft.Extensions.Logging;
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

    [Fact]
    public void A_limit_that_could_not_be_set_is_said_once_in_the_log_and_one_that_was_set_is_not()
    {
        // Infosec F-8: the head sets the limit before there is a log, and its answer was dropped.
        Lines failed = new();
        Lines worked = new();

        CoreFileLimit.Report(wasSet: false, failed);
        CoreFileLimit.Report(wasSet: true, worked);

        failed.Written.ShouldBe([(2303, LogLevel.Warning, "The core-file limit could not be set to zero: were Saffron or a git it runs to crash, the system may keep a dump of its memory")]);
        worked.Written.ShouldBeEmpty();
    }

    private sealed class Lines : ILogger
    {
        public List<(int Id, LogLevel Level, string Text)> Written { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            Written.Add((eventId.Id, logLevel, formatter(state, exception)));
        }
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
