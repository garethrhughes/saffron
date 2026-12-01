using System.Security.Cryptography;
using Saffron.Contracts.Common;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;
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

    /// <summary>
    /// Where the CLI keeps a per-folder cache outside its configuration folder (Z-5, V2c-13): <c>~/.cache/claude-cli-nodejs</c>.
    /// Null means that folder under the captured HOME.
    /// </summary>
    public IReadOnlyList<string>? CacheRoots { get; init; }

    /// <summary>
    /// The folder the preflight makes its configuration and work folders in, and removes after (feature 0002,
    /// section 2.5): <c>&lt;data&gt;/provider/preflight</c>. Everything in it is deleted before each preflight.
    /// </summary>
    public required string PreflightDirectory { get; init; }

    /// <summary>
    /// Where the CLI reads managed settings on this machine (V-14: <c>/etc/claude-code/managed-settings.json</c> and
    /// the <c>managed-settings.d</c> folder on Linux). The preflight refuses when any of them exists (D-7).
    /// </summary>
    public IReadOnlyList<string> ManagedSettingsPaths { get; init; } = ["/etc/claude-code/managed-settings.json", "/etc/claude-code/managed-settings.d"];

    /// <summary>Finds a program on a PATH value. Called only when the user resolves the runtime; never on a turn. Replaced in tests.</summary>
    public Func<string, string?, string?> FindExecutable { get; init; } = ExecutableOnPath.Find;

    /// <summary>A link's target as written in it, or null when the path is not a link. Replaced in tests.</summary>
    public Func<string, string?> ReadLinkTarget { get; init; } = path => new FileInfo(path).LinkTarget;

    /// <summary>The first bytes of a file (up to four), or null when it cannot be read. Replaced in tests.</summary>
    public Func<string, byte[]?> ReadFirstBytes { get; init; } = FileStart.Read;

    /// <summary>
    /// Makes the isolation canary's repository and worktree with Saffron's own git (feature 0004, section 7.1; stream A's
    /// helper in <c>Saffron.Git</c>, wired by the head): in the first folder, <c>init</c>, <c>.claude/settings.local.json</c>
    /// excluded, <c>add -A</c>, a commit with a fixed identity; then <c>worktree add</c> of the second folder on the branch
    /// named third. True when both exist. Null, false or a throw: no git, so the worktree run is skipped and the result
    /// says the worktree was not checked (D-29).
    /// </summary>
    public Func<string, string, string, CancellationToken, Task<bool>>? MakeCanaryRepository { get; init; }

    /// <summary>The <c>IN_OPEN</c> watch for the canary's <c>instructions</c> signal (Z-2). Null or unsupported: that signal is the manual M-C5.</summary>
    public IFileAccessWatch? FileAccessWatch { get; init; }

    /// <summary>Reads a worktree's <c>.git</c> file before a spawn (feature 0004, section 5.6): its text, at most 4 KiB, or null.</summary>
    public Func<string, string?> ReadWorktreeLink { get; init; } = FileStart.ReadSmallText;

    /// <summary>How long the CLI has to answer when asked its version.</summary>
    public TimeSpan ProbeTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>How long the preflight waits for the CLI's result (feature 0002, section 2.5, step 5).</summary>
    public TimeSpan PreflightTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// After the process has gone (or been killed), how long the adapter waits for its standard error to end
    /// (D-12). A descendant that escaped the tree kill and holds the pipe would otherwise hang the turn.
    /// </summary>
    public TimeSpan ErrorDrainWait { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>When a turn is stopped: how long the CLI has to answer the interrupt with its result (feature brief 0001, section 4.5).</summary>
    public TimeSpan InterruptWait { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>How long the CLI has to exit once its standard input is closed, before its process tree is killed.</summary>
    public TimeSpan ExitWait { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long the adapter waits for a killed process to be gone before it gives up and says the exit was not
    /// seen. This is not a grace period: the wait ends the moment the process is gone.
    /// </summary>
    public TimeSpan KillWait { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Where the head put <c>saffron-bridge</c> and the digest the build recorded (feature 0003, section 2.2). None: a turn
    /// with tools and the preflight are refused (<c>bridge_unavailable</c>), as on a platform without the bridge.
    /// </summary>
    public BridgeOptions? Bridge { get; init; }

    /// <summary>The hub the preflight opens its own run on (section 3.6); a turn opens its run through its host.</summary>
    public IBridgeHub? BridgeHub { get; init; }

    /// <summary>Facts about the CLI process: its start time, its running image, its tree (sections 3.5 and 7). None: a turn with tools is refused.</summary>
    public IProcessInspector? Processes { get; init; }

    /// <summary>Saffron's data folder, hidden from commands by the sandbox (section 3.3, O-6). None: a turn with tools is refused.</summary>
    public string? DataDirectory { get; init; }

    /// <summary>The SHA-256 of a file as lower-case hex, or null when it cannot be read (R-024). Replaced in tests.</summary>
    public Func<string, string?> HashFile { get; init; } = FileDigest.Sha256;
}

/// <summary>Content hashes for the pins (feature 0003, D-14; R-024).</summary>
public static class FileDigest
{
    /// <summary>The file's SHA-256 as lower-case hex, or null when it cannot be read.</summary>
    public static string? Sha256(string path)
    {
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return Of(stream);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The SHA-256 of what is left in <paramref name="stream"/>, as lower-case hex.</summary>
    public static string Of(Stream stream) => Convert.ToHexStringLower(SHA256.HashData(stream));
}

/// <summary>Reads the start of a file, to tell a native executable from a script (feature 0002, section 2.2, step 3).</summary>
public static class FileStart
{
    /// <summary>The most a worktree's <c>.git</c> file is read: one <c>gitdir:</c> line.</summary>
    private const int MostLinkBytes = 4096;

    /// <summary>A small text file's contents as UTF-8; null when it cannot be read or is larger than 4 KiB.</summary>
    public static string? ReadSmallText(string path)
    {
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            byte[] buffer = new byte[MostLinkBytes + 1];
            int read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            return read > MostLinkBytes ? null : System.Text.Encoding.UTF8.GetString(buffer, 0, read);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private const int Length = 4;

    public static byte[]? Read(string path)
    {
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            byte[] start = new byte[Length];
            int read = stream.ReadAtLeast(start, Length, throwOnEndOfStream: false);
            return start[..read];
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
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

    public static CredentialKind Token { get; } = new(
        "claude-token", "Claude token", "Paste the token from claude setup-token", new SecretKey("claude-token", "default"), SetupCommand: "claude setup-token");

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
