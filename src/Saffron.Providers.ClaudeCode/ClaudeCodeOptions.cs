using Saffron.Contracts.Common;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;

namespace Saffron.Providers.ClaudeCode;

/// <summary>What the head gives the adapter at start-up. Nothing here is read from the environment by the adapter itself.</summary>
public sealed record ClaudeCodeOptions
{
    /// <summary>The pass-through variables the head captured, from <see cref="SpawnContract.CapturePassThrough"/>.</summary>
    public required IReadOnlyDictionary<string, string> PassThroughEnvironment { get; init; }

    /// <summary>A folder Saffron owns for the CLI's configuration when it is only asked its version, so the user's own CLI folder is not touched.</summary>
    public required string ProbeStateDirectory { get; init; }

    /// <summary>
    /// Where the CLI may write outside its state folder: it keeps task output in a folder named after the working
    /// directory under <c>claude-&lt;uid&gt;</c> in the temp root (S3). Null means the machine's temp folders.
    /// </summary>
    public IReadOnlyList<string>? TempRoots { get; init; }

    /// <summary>Finds a program on a PATH value. Replaced in tests.</summary>
    public Func<string, string?, string?> FindExecutable { get; init; } = ExecutableOnPath.Find;

    /// <summary>How long the CLI has to answer when asked its version.</summary>
    public TimeSpan ProbeTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>When a turn is stopped: how long the CLI has to answer the interrupt with its result (feature brief 0001, section 4.5).</summary>
    public TimeSpan InterruptWait { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>How long the CLI has to exit once its standard input is closed, before its process tree is killed.</summary>
    public TimeSpan ExitWait { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long the adapter waits for a killed process to be gone before it gives up and says the exit was not
    /// seen. This is not a grace period: the wait ends the moment the process is gone.
    /// </summary>
    public TimeSpan KillWait { get; init; } = TimeSpan.FromSeconds(5);
}

/// <summary>Looks for a program the way a shell would, on a PATH value the head captured.</summary>
public static class ExecutableOnPath
{
    private const UnixFileMode AnyExecute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

    private static readonly string[] WindowsExtensions = [".exe", ".cmd"];

    /// <summary>The full path of <paramref name="name"/> in the first folder of <paramref name="path"/> that has it, or null.</summary>
    public static string? Find(string name, string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        foreach (string folder in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Path.IsPathFullyQualified(folder))
            {
                continue;
            }

            if (OperatingSystem.IsWindows())
            {
                foreach (string extension in WindowsExtensions)
                {
                    string candidate = Path.Combine(folder, name + extension);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
            else
            {
                string candidate = Path.Combine(folder, name);
                if (File.Exists(candidate) && (File.GetUnixFileMode(candidate) & AnyExecute) != 0)
                {
                    return candidate;
                }
            }
        }

        return null;
    }
}

/// <summary>
/// The one way this adapter signs in for now: the subscription token from <c>claude setup-token</c> (ADR 0006).
/// The API key is a second kind, in slice 9.
/// </summary>
public sealed class ClaudeCredentialScheme : ICredentialScheme
{
    private const int ShortestPlausibleToken = 20;

    public static CredentialKind Token { get; } = new("claude-token", "Claude token", "Paste the token from `claude setup-token`", new SecretKey("claude-token", "default"));

    public IReadOnlyList<CredentialKind> Kinds { get; } = [Token];

    /// <summary>Shape only: one unbroken run of printable characters of a plausible length. The first run against the provider is what checks it (decision A-13).</summary>
    public CredentialShape Check(CredentialKind kind, SecretText value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.IsEmpty)
        {
            return CredentialShape.Empty;
        }

        string token = value.Reveal();
        if (token.Length < ShortestPlausibleToken)
        {
            return CredentialShape.Malformed;
        }

        foreach (char c in token)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c) || c > '~')
            {
                return CredentialShape.Malformed;
            }
        }

        return CredentialShape.Ok;
    }
}
