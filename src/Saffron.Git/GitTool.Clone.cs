using Microsoft.Extensions.Logging;
using Saffron.Core.Definitions.Import;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// A skill's repository, cloned for an import (feature 0012, section 3; ADR 0028's rules for untrusted content): a public
/// https address only, shallow, isolated from the user's and the system's git config and from the user's home folder, with
/// no credential, no hook, no submodule and no link checked out; its folder watched while git runs and the clone stopped
/// past the size or the entry cap. Git's words never leave this class.
/// </summary>
public sealed partial class GitTool
{
    private static readonly TimeSpan SizeCheckInterval = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// The first git that reads only the global config <c>GIT_CONFIG_GLOBAL</c> names (infosec 3e step 2, M-1): an older one
    /// reads the user's <c>~/.gitconfig</c> too, so it never clones, whatever the user's say-so for it elsewhere.
    /// </summary>
    public static readonly Version CloneFloor = new(2, 32, 0);

    /// <summary>The empty home folder of a clone's git, beside the clone in Saffron's own folder for it.</summary>
    internal const string CloneHomeFolder = "git-home";

    private static readonly EnumerationOptions EveryEntry = new()
    {
        RecurseSubdirectories = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        IgnoreInaccessible = true,
    };

    public Task<string> CloneAsync(string address, string folder, CloneLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentException.ThrowIfNullOrEmpty(folder);
        ArgumentNullException.ThrowIfNull(limits);
        if (GitAddress.Check(address) is not string checkedAddress)
        {
            CloneFailed(_logger, CloneCodes.NotHttps);
            throw new GitOperationException(CloneCodes.NotHttps);
        }

        return CloneCheckedAsync(checkedAddress, folder, limits, cancellationToken);
    }

    /// <summary>The clone, once the address is checked; internal so a test can show git's own https-only rule holds without the check.</summary>
    internal async Task<string> CloneCheckedAsync(string address, string folder, CloneLimits limits, CancellationToken cancellationToken)
    {
        (string? git, GitAvailability availability) = _runtime.Current();
        if (git is null)
        {
            CloneFailed(_logger, CloneCodes.Unavailable);
            throw new GitOperationException(CloneCodes.Unavailable);
        }

        if (!Version.TryParse(availability.Version, out Version? version) || version < CloneFloor)
        {
            CloneFailed(_logger, CloneCodes.GitTooOld);
            throw new GitOperationException(CloneCodes.GitTooOld);
        }

        string full = Path.GetFullPath(folder);
        string home = Path.Combine(Path.GetDirectoryName(full) ?? throw new GitOperationException(CloneCodes.Failed), CloneHomeFolder);
        if (Directory.Exists(full) || File.Exists(full) || Directory.Exists(home) || File.Exists(home))
        {
            throw new GitOperationException(CloneCodes.Failed);
        }

        try
        {
            CreatePrivateFolder(home);
            string commit = await CloneIntoAsync(git, address, full, home, limits, cancellationToken).ConfigureAwait(false);
            CloneDone(_logger);
            return commit;
        }
        catch (GitOperationException failure)
        {
            CloneFailed(_logger, failure.Code);
            Remove(full);
            throw;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            CloneFailed(_logger, CloneCodes.Failed);
            Remove(full);
            throw new GitOperationException(CloneCodes.Failed, failure);
        }
        catch (OperationCanceledException)
        {
            Remove(full);
            throw;
        }
        finally
        {
            Remove(home);
        }
    }

    private async Task<string> CloneIntoAsync(string git, string address, string folder, string home, CloneLimits limits, CancellationToken cancellationToken)
    {
        GitCall isolated = new(IsolatedHome: home);
        using CloneWatch watch = new(folder, limits);
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, watch.Over.Token);
        Task watching = watch.RunAsync(either.Token);
        GitRun run;
        try
        {
            run = await _runner.RunAsync(
                git, "clone", GitCommands.Clone(address, folder, _options.AllowLocalClone), readOnly: false, [], limits.Timeout, either.Token, isolated).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (watch.Code is string over && !cancellationToken.IsCancellationRequested)
        {
            throw new GitOperationException(over);
        }
        finally
        {
            await either.CancelAsync().ConfigureAwait(false);
            await watching.ConfigureAwait(false);
        }

        if (!run.Succeeded)
        {
            throw new GitOperationException(run.TimedOut ? CloneCodes.TimedOut : CloneFailure(run.ErrorText));
        }

        // A last look once git is done: a clone that passed a cap between two looks is refused all the same.
        if (CloneWatch.Exceeded(CloneWatch.Measure(folder, default), limits) is string passed)
        {
            throw new GitOperationException(passed);
        }

        string gitDirectory = Path.Combine(folder, ".git");
        GitRun head = await _runner.RunAsync(git, "clone_head", GitCommands.CloneHead(gitDirectory), readOnly: true, [], _options.CommandTimeout, cancellationToken, isolated).ConfigureAwait(false);
        string commit = head.Text.Trim();
        if (!head.Succeeded || commit.Length is not (40 or 64) || !commit.All(Uri.IsHexDigit))
        {
            throw new GitOperationException(CloneCodes.Failed);
        }

        // The clone's git folder is never part of the skill, and nothing reads the folder while it is there.
        Directory.Delete(gitDirectory, recursive: true);
        return commit.ToLowerInvariant();
    }

    /// <summary>The fixed code for a clone git refused: one that wants a credential says so; anything else is a failure.</summary>
    internal static string CloneFailure(string errorText) =>
        errorText.Contains("could not read Username", StringComparison.Ordinal) || errorText.Contains("Authentication failed", StringComparison.Ordinal)
        || errorText.Contains("terminal prompts disabled", StringComparison.Ordinal)
            ? CloneCodes.NeedsCredentials
            : CloneCodes.Failed;

    private static void CreatePrivateFolder(string folder)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(folder);
            return;
        }

        Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static void Remove(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Left for the engine's sweep of its imports folder at the next start.
        }
    }

    /// <summary>
    /// What a clone's folder holds, looked at while git runs: it stops the clone, through <see cref="Over"/>, once the folder
    /// passes either cap (infosec 3e step 2, L-1). A look that fails keeps the last look's numbers, never zero.
    /// </summary>
    private sealed class CloneWatch(string folder, CloneLimits limits) : IDisposable
    {
        public CancellationTokenSource Over { get; } = new();

        /// <summary>The cap that was passed: <see cref="CloneCodes.TooLarge"/> or <see cref="CloneCodes.TooManyEntries"/>; null until one is.</summary>
        public string? Code { get; private set; }

        public async Task RunAsync(CancellationToken stop)
        {
            (long Bytes, int Entries) last = default;
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    await Task.Delay(SizeCheckInterval, stop).ConfigureAwait(false);
                    last = Measure(folder, last);
                    if (Exceeded(last, limits) is string code)
                    {
                        Code = code;
                        await Over.CancelAsync().ConfigureAwait(false);
                        return;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // The clone ended.
            }
        }

        public static string? Exceeded((long Bytes, int Entries) measured, CloneLimits limits) =>
            measured.Bytes > limits.MostBytes ? CloneCodes.TooLarge : measured.Entries > limits.MostEntries ? CloneCodes.TooManyEntries : null;

        /// <summary>The bytes of every file and the count of every file and folder, links not followed; <paramref name="last"/> when the look fails.</summary>
        public static (long Bytes, int Entries) Measure(string folder, (long Bytes, int Entries) last)
        {
            if (!Directory.Exists(folder))
            {
                return last;
            }

            try
            {
                long bytes = 0;
                int entries = 0;
                foreach (FileSystemInfo entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", EveryEntry))
                {
                    entries++;
                    if (entry is FileInfo file)
                    {
                        bytes += file.Length;
                    }
                }

                return (Math.Max(bytes, last.Bytes), Math.Max(entries, last.Entries));
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                return last;
            }
        }

        public void Dispose() => Over.Dispose();
    }

    [LoggerMessage(EventId = 6012, Level = LogLevel.Information, Message = "A skill's repository was cloned")]
    private static partial void CloneDone(ILogger logger);

    [LoggerMessage(EventId = 6013, Level = LogLevel.Warning, Message = "A skill's repository was not cloned: {Code}")]
    private static partial void CloneFailed(ILogger logger, string code);
}
