using Saffron.Bridge;

// saffron-bridge (feature 0003, section 2): the one stdio MCP server the runtime is given. The endpoint and the
// capability come from the environment the runtime passes on (V2b-7), read here once and never printed.
if (!BridgeArguments.TryParse(args, out TimeSpan progressInterval))
{
    await Console.Error.WriteLineAsync(BridgeCodes.Usage);
    return 2;
}

BridgeSettings settings = new(
    Environment.GetEnvironmentVariable("SAFFRON_BRIDGE_ENDPOINT"),
    Environment.GetEnvironmentVariable("SAFFRON_BRIDGE_CAPABILITY"),
    progressInterval);

await using Stream input = Console.OpenStandardInput();
await using Stream output = Console.OpenStandardOutput();
return await BridgeHost.RunAsync(settings, input, output, Console.Error, new ProcessGroupWatchdog(), CancellationToken.None);
