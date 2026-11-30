using System.ComponentModel;
using Microsoft.Extensions.Logging;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Core.Timing;
using Saffron.Providers.ClaudeCode.Processes;
using Saffron.Providers.ClaudeCode.Runtime;

namespace Saffron.Providers.ClaudeCode;

/// <summary>
/// Pinning the CLI (feature 0002, sections 2.2 and 2.3; risk R-020). Resolving is the only PATH search the
/// adapter makes; checking re-walks the pinned chain and starts nothing. Neither logs a path.
/// </summary>
public sealed partial class ClaudeCodeProvider
{
    public const string RuntimeMissing = "runtime_missing";
    public const string RuntimeChanged = "runtime_changed";
    public const string RefusedScript = "refused_script";
    public const string RefusedNoVersion = "refused_no_version";
    public const string RefusedChangedDuringCheck = "refused_changed_during_check";
    public const string RefusedUnsupportedPlatform = "refused_unsupported_platform";

    /// <summary>The target could not be read whole to take its content hash (feature 0003, D-14).</summary>
    public const string RefusedUnreadable = "refused_unreadable";

    /// <summary>The first four bytes of an ELF file: the only native executable this adapter pins on Linux (D-6).</summary>
    private static readonly byte[] ElfMagic = [0x7F, (byte)'E', (byte)'L', (byte)'F'];

    public async Task<RuntimeResolution> ResolveRuntimeAsync(CancellationToken cancellationToken)
    {
        string? found = FindExecutable();
        if (found is null)
        {
            RuntimeChecked(_logger, "resolve", RuntimeMissing, string.Empty, 0, false);
            return new RuntimeResolution(null, RuntimeMissing, null, null, null);
        }

        if (!_files.IsSupported)
        {
            RuntimeChecked(_logger, "resolve", RefusedUnsupportedPlatform, string.Empty, 0, false);
            return new RuntimeResolution(null, RefusedUnsupportedPlatform, found, null, null);
        }

        ChainWalk first = Walk(found);
        RuntimeResolution Refused(string code, string? version = null)
        {
            RuntimeChecked(_logger, "resolve", code, version ?? string.Empty, first.Hops, first.TargetPath is not null && first.TargetPath != found);
            return new RuntimeResolution(null, code, found, first.TargetPath, version);
        }

        if (first.Refusal is string refusal)
        {
            return Refused(refusal);
        }

        string target = first.TargetPath!;
        if (_options.ReadFirstBytes(target) is not byte[] start || !start.AsSpan().SequenceEqual(ElfMagic))
        {
            // A script runs an interpreter found on PATH, which the pin does not cover.
            return Refused(RefusedScript);
        }

        (bool started, string? version, bool exitedCleanly) = await AskVersionAsync(target, cancellationToken).ConfigureAwait(false);
        if (!started || version is null || !exitedCleanly)
        {
            return Refused(RefusedNoVersion, version);
        }

        ChainWalk second = Walk(found);
        if (second.Refusal is not null || second.TargetPath != target || second.Target is null || !FileChain.SameFile(first.Target!, second.Target))
        {
            return Refused(RefusedChangedDuringCheck, version);
        }

        // R-024 (feature 0003, D-14): the content hash, taken now, checked at every start and against the running image.
        if (_options.HashFile(target) is not string digest)
        {
            return Refused(RefusedUnreadable, version);
        }

        FileIdentity identity = second.Target;
        RuntimePin pin = new(
            found, target, identity.Device, identity.Inode, identity.Size, identity.ModifiedUnixMs, version, _time.GetUtcNow().ToUnixTimeMilliseconds(), identity.ChangedUnixMs, digest);
        RuntimeChecked(_logger, "resolve", "ok", version, second.Hops, target != found);
        return new RuntimeResolution(pin, null, found, target, version);
    }

    /// <summary>
    /// Section 2.3, with V-1: the chain is walked again from the found path, because an update re-points the link
    /// and leaves the pinned file where it was. Every refusal applies again; then the final target's path,
    /// device, inode, size and modification time must be the pin's.
    ///
    /// What this does not cover: the check and the start are two steps, so a file swapped between them is
    /// started (risk R-024). A rewrite in place that keeps the size and resets the modification time is seen by the
    /// status-change time (infosec F7), which no user call can set; one by root that also resets the clock is not.
    /// </summary>
    public string? CheckRuntime(RuntimePin pin)
    {
        ArgumentNullException.ThrowIfNull(pin);
        if (!_files.IsSupported)
        {
            RuntimeChecked(_logger, "check", RefusedUnsupportedPlatform, pin.Version, 0, false);
            return RefusedUnsupportedPlatform;
        }

        ChainWalk walk = Walk(pin.FoundPath);
        string? code = walk.Refusal switch
        {
            // What was pinned is no longer there: the user re-resolves.
            FileChain.Missing => RuntimeChanged,
            string refusal => refusal,
            null when walk.TargetPath != pin.ResolvedPath || walk.Target is null || !SameAsPin(walk.Target, pin) => RuntimeChanged,

            // A pin stored before its content hash existed shows Changed until the user checks again (D-14).
            null when pin.Sha256 is null => RuntimeChanged,
            null => null,
        };
        RuntimeChecked(_logger, "check", code ?? "ok", pin.Version, walk.Hops, walk.TargetPath is not null && walk.TargetPath != pin.FoundPath);
        return code;
    }

    /// <summary>
    /// <see cref="CheckRuntime"/>, then the whole file read again and its content hash compared with the pin (R-024): at
    /// every app start. About 200 ms for the 402 MB CLI on a warm cache (V2b-12), so not before every spawn, where the
    /// running image is hashed instead.
    /// </summary>
    public string? VerifyRuntime(RuntimePin pin)
    {
        if (CheckRuntime(pin) is string refused)
        {
            return refused;
        }

        string? code = string.Equals(_options.HashFile(pin.ResolvedPath), pin.Sha256, StringComparison.OrdinalIgnoreCase) ? null : RuntimeChanged;
        RuntimeChecked(_logger, "verify", code ?? "ok", pin.Version, 0, false);
        return code;
    }

    private static bool SameAsPin(FileIdentity identity, RuntimePin pin) =>
        identity.Device == pin.Device && identity.Inode == pin.Inode && identity.Size == pin.Size && identity.ModifiedUnixMs == pin.ModifiedUnixMs
        && identity.ChangedUnixMs == pin.ChangedUnixMs;

    private ChainWalk Walk(string found) => FileChain.Walk(found, _files, _options.ReadLinkTarget);

    /// <summary>
    /// Starts <paramref name="executable"/> with <c>--version</c> under the probe environment (no token, Saffron's
    /// own configuration folder) and reads its first line within the probe time.
    /// </summary>
    private async Task<(bool Started, string? Version, bool ExitedCleanly)> AskVersionAsync(string executable, CancellationToken cancellationToken)
    {
        IChildProcess process;
        try
        {
            PrivateFiles.CreateDirectory(_options.ProbeStateDirectory);
            process = _launcher.Start(new ProcessStart(
                executable, ["--version"], SpawnContract.Environment(_options.PassThroughEnvironment, _options.ProbeStateDirectory, token: null), _options.ProbeStateDirectory));
        }
        catch (Win32Exception)
        {
            return (false, null, false);
        }

        await using (process.ConfigureAwait(false))
        {
            long answerBy = Deadline.In(_time, _options.ProbeTimeout);
            process.CloseInput();
            Task<string?> firstLine = process.ReadLineAsync(CancellationToken.None).AsTask();
            (bool answered, string? line) = await WithinAsync(firstLine, answerBy, cancellationToken).ConfigureAwait(false);
            string? version = answered ? VersionIn(line) : null;
            if (version is null)
            {
                process.KillTree();
                return (true, null, false);
            }

            (bool exited, int exitCode) = await WithinAsync(process.WaitForExitAsync(CancellationToken.None), Deadline.In(_time, _options.ExitWait), cancellationToken).ConfigureAwait(false);
            return (true, version, exited && exitCode == 0);
        }
    }

    [LoggerMessage(EventId = 4014, Level = LogLevel.Information, Message = "CLI runtime {Action}: {Outcome}; version {CliVersion}; {Hops} link hops; found differs from target {FoundDiffers}")]
    private static partial void RuntimeChecked(ILogger logger, string action, string outcome, string cliVersion, int hops, bool foundDiffers);
}
