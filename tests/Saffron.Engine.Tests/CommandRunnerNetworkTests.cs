using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Saffron.Core.Commands;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0024, AC-7 and AC-9: the self-test's answer is kept per network flag, so a passing ordinary self-test does not stand
/// in for a network run, or the reverse; a network self-test is told so; a run with the network says so in the log, and only that.
/// </summary>
public sealed class CommandRunnerNetworkTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("saffron-runner-").FullName;
    private readonly FakeCommandSandbox _sandbox = new();
    private readonly Lines _log = new();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private CommandRunner Runner() => new(_sandbox, _log);

    private SandboxPolicy Probe => new(_folder, [], [], new Dictionary<string, string>(StringComparer.Ordinal) { ["PATH"] = CommandPolicy.SearchPath });

    [Fact]
    public async Task A_passing_ordinary_self_test_does_not_stand_in_for_a_network_run()
    {
        CommandRunner runner = Runner();
        await runner.CheckedAsync(() => (Probe, []));

        await runner.CheckedAsync(() => (Probe, []), network: true);

        _sandbox.Started.Select(policy => policy.Network).ShouldBe([false, true]);
    }

    [Fact]
    public async Task A_passing_network_self_test_does_not_stand_in_for_an_ordinary_run()
    {
        CommandRunner runner = Runner();
        await runner.CheckedAsync(() => (Probe, []), network: true);

        await runner.CheckedAsync(() => (Probe, []));

        _sandbox.Started.Select(policy => policy.Network).ShouldBe([true, false]);
    }

    [Fact]
    public async Task Each_flags_answer_is_kept_for_the_session()
    {
        CommandRunner runner = Runner();
        foreach (bool network in (bool[])[false, true, false, true])
        {
            await runner.CheckedAsync(() => (Probe, []), network);
        }

        _sandbox.SelfTests.ShouldBe(2);
    }

    [Fact]
    public async Task A_network_self_test_is_told_it_has_the_network_before_its_paths()
    {
        await Runner().CheckedAsync(() => (Probe, ["/hidden"]), network: true);

        _sandbox.SelfTestHiddenPaths.ShouldBe([CommandRunner.SelfTestNetworkMark, "/hidden"]);
    }

    [Fact]
    public async Task An_ordinary_self_test_is_not_told_so()
    {
        await Runner().CheckedAsync(() => (Probe, ["/hidden"]));

        _sandbox.SelfTestHiddenPaths.ShouldBe(["/hidden"]);
    }

    [Fact]
    public async Task A_run_with_the_network_says_so_in_one_information_line_with_no_command_or_host()
    {
        await Runner().RunAsync(Probe with { Network = true }, "echo example.org", _folder, TimeSpan.FromSeconds(30), live: null, TestContext.Current.CancellationToken);

        string line = _log.Entries.Where(entry => entry.Level == LogLevel.Information && entry.Message.Contains("network", StringComparison.Ordinal))
            .Select(entry => entry.Message).ShouldHaveSingleItem();
        line.ShouldNotContain("example.org");
    }

    [Fact]
    public async Task An_ordinary_run_has_no_network_line()
    {
        await Runner().RunAsync(Probe, "true", _folder, TimeSpan.FromSeconds(30), live: null, TestContext.Current.CancellationToken);

        _log.Entries.ShouldNotContain(entry => entry.Message.Contains("network", StringComparison.Ordinal));
    }

    private sealed class Lines : ILogger
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Enqueue((logLevel, formatter(state, exception)));
    }
}
