using Microsoft.Extensions.Logging;
using Saffron.Core.Definitions.Import;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// A skill's repository, cloned for an import (feature 0012, section 3; ADR 0028's rules for untrusted content): a public
/// https address only, shallow, isolated from the user's and the system's git config, with no credential, no hook, no
/// submodule and no link checked out; its folder watched while git runs and the clone stopped past the size cap. Git's
/// words never leave this class.
/// </summary>
public sealed partial class GitTool
{
    private static readonly TimeSpan SizeCheckInterval = TimeSpan.FromMilliseconds(200);

    private static readonly EnumerationOptions EveryFile = new()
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

        if (Directory.Exists(folder) || File.Exists(folder))
        {
            throw new GitOperationException(CloneCodes.Failed);
        }

        try
        {
            string commit = await CloneIntoAsync(git, address, folder, limits, cancellationToken).ConfigureAwait(false);
            CloneDone(_logger);
            return commit;
        }
        catch (GitOperationException failure)
        {
            CloneFailed(_logger, failure.Code);
            Remove(folder);
            throw;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            CloneFailed(_logger, CloneCodes.Failed);
            Remove(folder);
            throw new GitOperationException(CloneCodes.Failed, failure);
        }
        catch (OperationCanceledException)
        {
            Remove(folder);
            throw;
        }
    }

    private async Task<string> CloneIntoAsync(string git, string address, string folder, CloneLimits limits, CancellationToken cancellationToken)
    {
        GitCall isolated = new(Isolated: true);
        using CancellationTokenSource tooLarge = new();
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, tooLarge.Token);
        Task watch = WatchSizeAsync(folder, limits.MostBytes, tooLarge, either.Token);
        GitRun run;
        try
        {
            run = await _runner.RunAsync(git, "clone", GitCommands.Clone(address, folder), readOnly: false, [], limits.Timeout, either.Token, isolated).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (tooLarge.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new GitOperationException(CloneCodes.TooLarge);
        }
        finally
        {
            await either.CancelAsync().ConfigureAwait(false);
            await watch.ConfigureAwait(false);
        }

        if (!run.Succeeded)
        {
            throw new GitOperationException(run.TimedOut ? CloneCodes.TimedOut : CloneFailure(run.ErrorText));
        }

        if (SizeOf(folder) > limits.MostBytes)
        {
            throw new GitOperationException(CloneCodes.TooLarge);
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

    /// <summary>Stops the clone, through <paramref name="tooLarge"/>, once its folder passes <paramref name="mostBytes"/>.</summary>
    private static async Task WatchSizeAsync(string folder, long mostBytes, CancellationTokenSource tooLarge, CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await Task.Delay(SizeCheckInterval, stop).ConfigureAwait(false);
                if (SizeOf(folder) > mostBytes)
                {
                    await tooLarge.CancelAsync().ConfigureAwait(false);
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The clone ended.
        }
    }

    private static long SizeOf(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return 0;
        }

        try
        {
            return new DirectoryInfo(folder).EnumerateFiles("*", EveryFile).Sum(file => file.Length);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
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

    [LoggerMessage(EventId = 6012, Level = LogLevel.Information, Message = "A skill's repository was cloned")]
    private static partial void CloneDone(ILogger logger);

    [LoggerMessage(EventId = 6013, Level = LogLevel.Warning, Message = "A skill's repository was not cloned: {Code}")]
    private static partial void CloneFailed(ILogger logger, string code);
}
