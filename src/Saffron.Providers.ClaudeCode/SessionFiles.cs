using Saffron.Core.Providers;

namespace Saffron.Providers.ClaudeCode;

/// <summary>
/// Removes what the CLI wrote for one thread (feature brief 0001, section 3.5, rows 5 and 6): the thread's
/// own configuration folder, which holds the transcript (a full second copy of the conversation, system
/// prompt included), and any folder the CLI named after the thread's working directory under its temp root and, from
/// feature 0004 (Z-5), under its cache root. A working folder other threads share (My checkout) names those two after
/// the project's path: they are left (R-041).
/// </summary>
public static class SessionFiles
{
    private const string TempFolderPrefix = "claude-";
    private const string CacheFolder = "claude-cli-nodejs";
    private const int ThreadKeyLength = 32;

    private static readonly System.Buffers.SearchValues<char> LowerHex = System.Buffers.SearchValues.Create("0123456789abcdef");

    /// <summary>Returns how many folders were removed.</summary>
    public static int Delete(SessionDataRef data, IReadOnlyList<string> tempRoots, IReadOnlyList<string>? cacheRoots = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(tempRoots);

        // A thread key is 32 hex characters made by Saffron. Anything else would turn the search under the temp
        // root, or the state folder check, into a delete of something that is not this thread's.
        if (data.ThreadKey.Length != ThreadKeyLength || data.ThreadKey.AsSpan().IndexOfAnyExcept(LowerHex) >= 0)
        {
            throw new ArgumentException("Not a thread key.", nameof(data));
        }

        string state = Path.TrimEndingDirectorySeparator(Path.GetFullPath(data.ProviderStateDirectory));
        if (!string.Equals(Path.GetFileName(state), data.ThreadKey, StringComparison.Ordinal))
        {
            throw new ArgumentException("The state folder is not this thread's.", nameof(data));
        }

        int removed = 0;
        if (Directory.Exists(state))
        {
            Directory.Delete(state, recursive: true);
            removed++;
        }

        if (data.WorkingDirectoryShared)
        {
            return removed;
        }

        foreach (string root in tempRoots.Distinct(StringComparer.Ordinal))
        {
            removed += DeleteUnder(root, data.ThreadKey);
        }

        foreach (string root in (cacheRoots ?? []).Distinct(StringComparer.Ordinal))
        {
            removed += DeleteNamed(root, data.ThreadKey);
        }

        return removed;
    }

    /// <summary>The CLI's cache root under the captured HOME (Z-5); none without one.</summary>
    public static IReadOnlyList<string> DefaultCacheRoots(IReadOnlyDictionary<string, string> passThrough)
    {
        ArgumentNullException.ThrowIfNull(passThrough);
        return passThrough.TryGetValue(SpawnContract.HomeVariable, out string? home) && Path.IsPathFullyQualified(home)
            ? [Path.Combine(home, ".cache", CacheFolder)]
            : [];
    }

    /// <summary>The machine's temp folders: the fixed one the CLI uses on Unix, the one the app was started with, and the platform's.</summary>
    public static IReadOnlyList<string> DefaultTempRoots(IReadOnlyDictionary<string, string> passThrough)
    {
        ArgumentNullException.ThrowIfNull(passThrough);
        List<string> roots = [Path.TrimEndingDirectorySeparator(Path.GetTempPath())];
        if (!OperatingSystem.IsWindows())
        {
            roots.Add("/tmp");
        }

        if (passThrough.TryGetValue(SpawnContract.TempDirectoryVariable, out string? configured) && Path.IsPathFullyQualified(configured))
        {
            roots.Add(Path.TrimEndingDirectorySeparator(configured));
        }

        return [.. roots.Distinct(StringComparer.Ordinal)];
    }

    private static int DeleteUnder(string tempRoot, string threadKey)
    {
        int removed = 0;
        foreach (string owner in Folders(tempRoot, TempFolderPrefix + "*"))
        {
            foreach (string folder in Folders(owner, "*" + threadKey + "*"))
            {
                try
                {
                    Directory.Delete(folder, recursive: true);
                    removed++;
                }
                catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
                {
                    // Another account's folder of the same name pattern: not this thread's, and not ours to remove.
                }
            }
        }

        return removed;
    }

    /// <summary>Folders directly under <paramref name="root"/> whose name holds the thread key.</summary>
    private static int DeleteNamed(string root, string threadKey)
    {
        int removed = 0;
        foreach (string folder in Folders(root, "*" + threadKey + "*"))
        {
            try
            {
                Directory.Delete(folder, recursive: true);
                removed++;
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                // Left; logged by count.
            }
        }

        return removed;
    }

    private static string[] Folders(string parent, string pattern)
    {
        try
        {
            return Directory.Exists(parent) ? Directory.GetDirectories(parent, pattern, SearchOption.TopDirectoryOnly) : [];
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
