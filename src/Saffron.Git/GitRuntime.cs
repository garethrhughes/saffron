using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Saffron.Core.Diagnostics;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>The git Saffron checked, kept in memory only (feature 0004, section 3.1).</summary>
internal sealed record GitPin(string FoundPath, string TargetPath, FileIdentity Identity, string Version, string Sha256);

/// <summary>
/// Finding and pinning git (feature 0004, section 3.1; D-7): found on the captured PATH, its link chain walked with
/// the CLI's refusals, a native executable, <c>--version</c> asked under Saffron's environment and at least
/// 2.35.2, walked again, and hashed. Before every git call the target's identity is read again; a change stops
/// every git operation until the next resolve. Nothing is stored.
/// </summary>
internal sealed partial class GitRuntime(GitOptions options, IFileIdentityReader files, GitRunner runner, ILogger logger)
{
    public const string Missing = "git_missing";
    public const string Changed = "git_changed";
    public const string RefusedScript = "refused_script";
    public const string RefusedNoVersion = "refused_no_version";
    public const string RefusedTooOld = "git_too_old";
    public const string RefusedChangedDuringCheck = "refused_changed_during_check";
    public const string RefusedUnsupportedPlatform = "refused_unsupported_platform";
    public const string RefusedUnreadable = "refused_unreadable";

    /// <summary>The first release with <c>safe.directory</c> ownership checks (section 3.1).</summary>
    public static readonly Version Floor = Version.Parse(Contracts.Workspace.GitRequirements.Floor);

    private static readonly byte[] ElfMagic = [0x7F, (byte)'E', (byte)'L', (byte)'F'];

    private readonly Lock _gate = new();
    private GitPin? _pin;
    private GitAvailability _availability = GitAvailability.NotResolved;

    public GitAvailability Availability
    {
        get
        {
            lock (_gate)
            {
                return _availability;
            }
        }
    }

    public async Task<GitAvailability> ResolveAsync(CancellationToken cancellationToken)
    {
        (GitPin? pin, GitAvailability availability) = await FindAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            _pin = pin;
            _availability = availability;
        }

        return availability;
    }

    /// <summary>
    /// The pinned target, when git was found and is still the file that was checked; otherwise the reason, and from a
    /// change on every call refuses until the next <see cref="ResolveAsync"/> (<c>git_changed</c>).
    /// </summary>
    public (string? Executable, GitAvailability Availability) Current()
    {
        lock (_gate)
        {
            if (_pin is null)
            {
                return (null, _availability);
            }

            FileIdentity? now = files.Read(_pin.TargetPath);
            if (now is null || !FileChain.SameFile(now, _pin.Identity))
            {
                _availability = new GitAvailability(GitStatus.Changed, _pin.Version, Changed, _pin.FoundPath);
                _pin = null;
                Resolved(logger, Changed, string.Empty, 0, false);
                return (null, _availability);
            }

            return (_pin.TargetPath, _availability);
        }
    }

    /// <summary>The version number in what <c>git --version</c> printed, or null.</summary>
    public static Version? ParseVersion(string? line)
    {
        if (line is null)
        {
            return null;
        }

        Match match = VersionPattern().Match(line);
        return match.Success
            ? new Version(
                int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture),
                match.Groups[3].Success ? int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture) : 0)
            : null;
    }

    private async Task<(GitPin? Pin, GitAvailability Availability)> FindAsync(CancellationToken cancellationToken)
    {
        string? path = options.PassThroughEnvironment.GetValueOrDefault(GitEnvironment.PathVariable);
        string? found = options.FindExecutable("git", path);
        if (found is null)
        {
            return Refuse(GitStatus.Missing, Missing, null, 0, false, found: null);
        }

        if (!files.IsSupported)
        {
            return Refuse(GitStatus.Refused, RefusedUnsupportedPlatform, null, 0, false, found);
        }

        ChainWalk first = FileChain.Walk(found, files, options.ReadLinkTarget);
        if (first.Refusal is string refusal)
        {
            return Refuse(refusal == FileChain.Missing ? GitStatus.Missing : GitStatus.Refused, refusal == FileChain.Missing ? Missing : refusal, null, first.Hops, first.TargetPath != found, found);
        }

        string target = first.TargetPath!;
        if (options.ReadFirstBytes(target) is not byte[] start || !start.AsSpan().SequenceEqual(ElfMagic))
        {
            return Refuse(GitStatus.Refused, RefusedScript, null, first.Hops, target != found, found);
        }

        GitRun asked = await runner.RunAsync(target, "version", GitCommands.Version(), readOnly: true, [], options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        string? line = asked.Succeeded ? asked.Text.Split('\n', 2)[0].Trim() : null;
        Version? version = ParseVersion(line);
        if (version is null)
        {
            return Refuse(GitStatus.Refused, RefusedNoVersion, null, first.Hops, target != found, found);
        }

        string shown = version.ToString(3);
        if (version < Floor)
        {
            return Refuse(GitStatus.Refused, RefusedTooOld, shown, first.Hops, target != found, found);
        }

        ChainWalk second = FileChain.Walk(found, files, options.ReadLinkTarget);
        if (second.Refusal is not null || second.TargetPath != target || second.Target is null || !FileChain.SameFile(first.Target!, second.Target))
        {
            return Refuse(GitStatus.Refused, RefusedChangedDuringCheck, shown, second.Hops, target != found, found);
        }

        if (options.HashFile(target) is not string digest)
        {
            return Refuse(GitStatus.Refused, RefusedUnreadable, shown, second.Hops, target != found, found);
        }

        Resolved(logger, "ok", shown, second.Hops, target != found);
        return (new GitPin(found, target, second.Target, shown, digest), new GitAvailability(GitStatus.Found, shown, null, found));
    }

    private (GitPin? Pin, GitAvailability Availability) Refuse(GitStatus status, string code, string? version, int hops, bool differs, string? found)
    {
        Resolved(logger, code, version ?? string.Empty, hops, differs);
        return (null, new GitAvailability(status, version, code, found));
    }

    [GeneratedRegex(@"^git version (\d+)\.(\d+)(?:\.(\d+))?", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();

    [LoggerMessage(EventId = 6000, Level = LogLevel.Information, Message = "Git resolved: {Outcome}; version {GitVersion}; {Hops} link hops; found differs from target {FoundDiffers}")]
    private static partial void Resolved(ILogger logger, string outcome, string gitVersion, int hops, bool foundDiffers);
}
