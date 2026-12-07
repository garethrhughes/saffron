namespace Saffron.Bridge;

/// <summary>What the bridge was started with.</summary>
/// <param name="Endpoint">The hub's socket path (<c>SAFFRON_BRIDGE_ENDPOINT</c>), or null when it was not given.</param>
/// <param name="Capability">The run's capability (<c>SAFFRON_BRIDGE_CAPABILITY</c>), or null. Never printed.</param>
public sealed record BridgeSettings(string? Endpoint, string? Capability, TimeSpan ProgressInterval)
{
    /// <summary>How long the hub may take to answer the hello (it hashes the bridge's image first).</summary>
    public TimeSpan HelloTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Keeps the capability out of any printed form of the settings.</summary>
    public override string ToString() => $"BridgeSettings {{ ProgressInterval = {ProgressInterval} }}";
}

/// <summary>Kills the bridge's process group when the app has died (section 2.4, the watchdog of section 7.3).</summary>
public interface IGroupWatchdog
{
    /// <summary>
    /// True when the bridge's process group is its session (<c>getpgrp() == getsid(0)</c>): the runtime is the session
    /// leader and started the bridge in its own group (V2b-8). Otherwise the group is not the runtime's to kill.
    /// </summary>
    bool OwnsSessionGroup { get; }

    /// <summary><c>kill(0, SIGKILL)</c>: the runtime and everything in its group, the bridge included.</summary>
    void KillOwnGroup();
}

/// <summary>The bridge's life: reach the hub, serve MCP until the runtime closes standard input, fail closed throughout.</summary>
public static class BridgeHost
{
    public static async Task<int> RunAsync(
        BridgeSettings settings, Stream input, Stream output, TextWriter error, IGroupWatchdog watchdog, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(watchdog);

        HubConnection connection = await HubClient.ConnectAsync(settings, cancellationToken).ConfigureAwait(false);
        Task watching = Task.CompletedTask;
        await using (connection.Client)
        {
            IHubLink link = connection.Client is HubClient client ? client : new DeadHubLink(connection.FailureCode!);
            using McpServer server = new(link, output, error, new McpServerOptions(settings.ProgressInterval));
            if (connection.FailureCode is string code)
            {
                await ReportAsync(error, code).ConfigureAwait(false);
            }

            if (connection.FailureCode == BridgeCodes.HubUnreachable)
            {
                Watch(server, watchdog);
            }
            else if (connection.Client is HubClient connected)
            {
                watching = connected.Gone.ContinueWith(
                    async _ =>
                    {
                        // A connection we closed ourselves, the runtime having closed our input first, is not a lost hub.
                        if (server.InputOpen)
                        {
                            await ReportAsync(error, BridgeCodes.HubLost).ConfigureAwait(false);
                        }

                        await WatchAfterLossAsync(server, watchdog, error).ConfigureAwait(false);
                    },
                    CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
            }

            await server.RunAsync(input, cancellationToken).ConfigureAwait(false);
        }

        // The client is closed, so the hub's connection has ended: the bridge ends once its watch has decided, never
        // while that decision is still to come (issue #19).
        await watching.ConfigureAwait(false);
        return 0;
    }

    /// <summary>The app is gone. Only while the runtime still holds our input open, and only when the group is its session.</summary>
    private static void Watch(McpServer server, IGroupWatchdog watchdog)
    {
        if (server.InputOpen && watchdog.OwnsSessionGroup)
        {
            watchdog.KillOwnGroup();
        }
    }

    /// <summary>
    /// The watch once the hub has gone. It is the last thing the bridge does and the exit waits on it, so a kill that
    /// fails leaves the group to the runtime and never turns the bridge's exit into a crash: it is said on standard
    /// error as a code, never with the exception's message.
    /// </summary>
    private static async Task WatchAfterLossAsync(McpServer server, IGroupWatchdog watchdog, TextWriter error)
    {
        try
        {
            Watch(server, watchdog);
        }
#pragma warning disable CA1031 // Whatever the kill throws, the bridge still exits 0 (issue #19 review).
        catch (Exception)
#pragma warning restore CA1031
        {
            await ReportAsync(error, BridgeCodes.WatchdogFailed).ConfigureAwait(false);
        }
    }

    private static async Task ReportAsync(TextWriter error, string code)
    {
        try
        {
            await error.WriteLineAsync(code).ConfigureAwait(false);
            await error.FlushAsync().ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is IOException or ObjectDisposedException)
        {
            // Nobody reads our standard error any more.
        }
    }
}
