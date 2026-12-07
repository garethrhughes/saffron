using System.Diagnostics;
using System.Globalization;
using Saffron.Contracts.Common;
using Saffron.Core.Secrets;
using Saffron.Platform.Linux.Secrets;

namespace Saffron.Engine.Harness;

/// <summary>
/// Drives the real <see cref="LibsecretSecretStore"/> for <c>scripts/secrets/check-libsecret.sh</c>. It prints
/// outcomes, lengths and milliseconds, never a value. It refuses to run on the user's own session bus: the
/// store addresses items with service=saffron, which is what the app's real items carry.
/// </summary>
internal static class SecretsCommand
{
    public const string IsolationVariable = "SAFFRON_HARNESS_PRIVATE_BUS";

    private const string UserRuntimePrefix = "/run/user/";

    public static async Task<int> RunAsync(string[] arguments, Func<string, string?> environment)
    {
        SessionBusEnvironment bus = new(environment(SessionBusEnvironment.AddressVariable), environment(SessionBusEnvironment.RuntimeDirectoryVariable));
        if (environment(IsolationVariable) != "1"
            || (bus.SessionBusAddress?.Contains(UserRuntimePrefix, StringComparison.Ordinal) ?? false)
            || (bus.RuntimeDirectory?.StartsWith(UserRuntimePrefix, StringComparison.Ordinal) ?? false))
        {
            Console.Error.WriteLine("refusing: the secrets command runs only on a private bus, from scripts/secrets/check-libsecret.sh");
            return 99;
        }

        if (arguments.Length < 3)
        {
            Console.Error.WriteLine("usage: secrets <get|exists|set|delete> <kind> <id> [--prompt]   (set reads the value from standard input)");
            return 2;
        }

        SecretPrompt prompt = arguments.Contains("--prompt") ? SecretPrompt.Allowed : SecretPrompt.Never;
        SecretKey key = new(arguments[1], arguments[2]);
        using LibsecretSecretStore store = new(bus);
        long started = Stopwatch.GetTimestamp();
        string outcome;
        switch (arguments[0])
        {
            case "get":
                outcome = Described(await store.GetAsync(key, prompt, CancellationToken.None));
                break;
            case "exists":
                outcome = await store.ExistsAsync(key, prompt, CancellationToken.None) switch
                {
                    SecretPresent => "Present",
                    SecretAbsent => "Absent",
                    SecretPresenceUnknown unknown => "Unavailable(" + unknown.Problem + ")",
                    _ => "Unknown",
                };
                break;
            case "get-twice":
                // One process, two reads, with a wait between them for the script to lock or unlock the keyring:
                // the second read must tell what the keyring is now, not what the first read saw. The last two
                // arguments are named pipes the script made (feature 0014): this says on the first that the first read
                // is done, then reads the second, which waits until the script has changed the keyring and writes to it.
                string first = Described(await store.GetAsync(key, prompt, CancellationToken.None));
                await File.WriteAllTextAsync(arguments[^2], "read\n");
                await File.ReadAllTextAsync(arguments[^1]);
                outcome = first + " then " + Described(await store.GetAsync(key, prompt, CancellationToken.None));
                break;
            case "set":
                string value = (await Console.In.ReadToEndAsync()).TrimEnd('\n');
                outcome = Named(await store.SetAsync(key, new SecretText(value), "Saffron harness " + key.Kind, prompt, CancellationToken.None));
                break;
            case "delete":
                outcome = Named(await store.DeleteAsync(key, prompt, CancellationToken.None));
                break;
            default:
                Console.Error.WriteLine("unknown operation");
                return 2;
        }

        long milliseconds = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        Console.WriteLine($"{arguments[0]}: {outcome} in {milliseconds.ToString(CultureInfo.InvariantCulture)} ms");
        return 0;
    }

    private static string Described(SecretReadResult result) => result switch
    {
        SecretFound found => "Found length=" + found.Value.Reveal().Length.ToString(CultureInfo.InvariantCulture),
        SecretNotFound => "NotFound",
        SecretUnavailable unavailable => "Unavailable(" + unavailable.Problem + ")",
        _ => "Unknown",
    };

    private static string Named(SecretStoreProblem problem) => problem == SecretStoreProblem.None ? "Done" : "Unavailable(" + problem + ")";
}
