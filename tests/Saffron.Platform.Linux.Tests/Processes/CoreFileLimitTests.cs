using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Saffron.Platform.Linux.Processes;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Processes;

/// <summary>
/// Feature 0005, Z2d-2, and feature 0040, AC-13: after the call a child of this process has a core-file limit of one byte, soft and hard:
/// too small for a file, and the one limit at which Linux does not start a crash handler that is given dumps by a pipe. The call lowers this test process's own limit, which nothing here needs.
/// </summary>
public sealed class CoreFileLimitTests
{
    [Fact]
    public void A_child_started_after_the_call_can_leave_no_core_file_and_cannot_raise_the_limit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "setrlimit is called on Linux only.");

        CoreFileLimit.SetToLeast().ShouldBeTrue();

        Limit("true").Soft.ShouldBe("1");
        Limit("true").Hard.ShouldBe("1");
        Limit("ulimit -c unlimited 2>/dev/null").Soft.ShouldBe("1");

        // A second call is as good as the first.
        CoreFileLimit.SetToLeast().ShouldBeTrue();
    }

    [Fact]
    public void A_limit_that_could_not_be_set_is_said_once_in_the_log_and_one_that_was_set_is_not()
    {
        // Infosec F-8: the head sets the limit before there is a log, and its answer was dropped.
        Lines failed = new();
        Lines worked = new();

        CoreFileLimit.Report(wasSet: false, failed);
        CoreFileLimit.Report(wasSet: true, worked);

        failed.Written.ShouldBe([(2303, LogLevel.Warning, "The core-file limit could not be set: were Saffron or a program it runs to crash, the system may keep a dump of its memory, or its environment with the values of a connection in it")]);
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

    /// <summary>In bytes, as the system has it: a shell's own <c>ulimit</c> counts in blocks.</summary>
    private static (string Soft, string Hard) Limit(string after)
    {
        string[] words = Shell(after + "; grep '^Max core file size' /proc/self/limits").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return (words[4], words[5]);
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
