using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Saffron.Core.Connections;
using Saffron.Engine.Testing;
using Saffron.Platform.Linux.Processes;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>Feature 0040, AC-13: a server that crashes takes its values with it. This process's own core-file limit is set, as the head sets Saffron's.</summary>
public sealed class ServerCrashTests : IAsyncDisposable
{
    private const string Canary = "made-up-value-crash-91af";

    private readonly ServersFixture _fixture = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    /// <summary>The one limit at which the kernel starts no crash handler it pipes to (<see cref="CoreFileLimit"/>).</summary>
    [Fact]
    public async Task A_server_has_the_core_file_limit_that_keeps_the_crash_handler_away()
    {
        CoreFileLimit.SetToLeast().ShouldBeTrue();
        await _fixture.StartAsync();

        (await _fixture.FactsAsync()).GetProperty("core").EnumerateArray().Select(limit => limit.GetInt64()).ShouldBe([1L, 1L]);
    }

    /// <summary>
    /// By hand, on a machine whose <c>core_pattern</c> pipes to systemd-coredump: the crash is real. The journal is asked for entries of the
    /// two processes this test makes and for no other. The second one crashes later with the limit at 0 and does get an entry, which is how the test
    /// knows that the first had its chance of one, and that a handler is there at all.
    /// </summary>
    [Fact(Explicit = true)]
    public async Task A_crash_puts_no_value_in_the_systems_journal()
    {
        _fixture.Values.There["TOKEN"] = Canary;
        using Process other = Process.Start(new ProcessStartInfo("/usr/bin/python3", ["-I", "-c", "import os, signal, resource; print(resource.setrlimit(resource.RLIMIT_CORE, (0, 0)) or 'ready', flush=True); input(); os.kill(os.getpid(), signal.SIGSEGV)"])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            Environment = { ["SAFFRON_TEST_CANARY"] = Canary },
        }).ShouldNotBeNull();
        (await other.StandardOutput.ReadLineAsync(Token)).ShouldBe("ready");
        CoreFileLimit.SetToLeast().ShouldBeTrue();
        await _fixture.WriteAsync(_fixture.Connection(ServersFixture.Id) + "    env: [TOKEN]\n");
        await _fixture.OfferAsync();
        JsonElement facts = await _fixture.FactsAsync();
        facts.GetProperty("environment").GetProperty("TOKEN").GetString().ShouldBe(Canary);

        (await _fixture.CallAsync("crash")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.Ended));
        await _fixture.Marks.NoneAsync();
        await other.StandardInput.WriteLineAsync();
        await other.WaitForExitAsync(Token);

        (await FirstEntryAsync(other.Id)).ShouldContain(Canary);
        (await JournalAsync(facts.GetProperty("pid").GetInt32())).ShouldBeEmpty();
    }

    /// <summary>Waits for the journal to have the crash of <paramref name="pid"/>.</summary>
    private static async Task<string> FirstEntryAsync(int pid)
    {
        using Process follow = Journal(pid, "--follow", "--lines=all");
        try
        {
            return (await follow.StandardOutput.ReadLineAsync(Token).AsTask().WaitAsync(Patience.Limit, Token)).ShouldNotBeNull();
        }
        finally
        {
            follow.Kill();
        }
    }

    private static async Task<string> JournalAsync(int pid)
    {
        using Process read = Journal(pid, "--quiet");
        string entries = await read.StandardOutput.ReadToEndAsync(Token);
        await read.WaitForExitAsync(Token);
        return entries;
    }

    private static Process Journal(int pid, params string[] options) => Process.Start(
        new ProcessStartInfo("journalctl", ["--boot", "--output=json", "--all", .. options, "COREDUMP_PID=" + pid.ToString(CultureInfo.InvariantCulture)]) { RedirectStandardOutput = true }).ShouldNotBeNull();
}
