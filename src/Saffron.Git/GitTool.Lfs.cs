using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// Where git-lfs would send large files (ADR 0075, amendment 5; risk R-086). Its pre-push hook uploads them to <c>lfs.pushurl</c>, else
/// <c>lfs.url</c>, else the remote's <c>lfspushurl</c>, else its <c>lfsurl</c>, else the remote itself. All but <c>lfspushurl</c> may come from the project's
/// <c>.lfsconfig</c>, which git-lfs reads from the folder, else the index, else <c>HEAD</c>; for each key the user's own configuration wins
/// (git-lfs 3's source: <c>git/config.go</c>, <c>config/git_fetcher.go</c> and <c>lfsapi/endpoint_finder.go</c>). An agent can write that file,
/// and the panel names only the remote. Addresses are never logged.
/// </summary>
public sealed partial class GitTool
{
    private const string LfsConfigFile = ".lfsconfig";

    /// <summary>The scheme git-lfs gives a <c>git://</c> address, whoever set that address; the one other key it takes from the file that moves an upload.</summary>
    private const string GitScheme = "lfs.gitprotocol";

    /// <summary>
    /// The refusal of a push whose large files the project's file sends elsewhere, unless what it says of addresses is as at <paramref name="baseline"/>;
    /// null when the push may be made. An include refuses, changed or not: git-lfs follows it to a file that is not compared.
    /// </summary>
    private async Task<GitPushRefused?> LfsAddressRefusedAsync(string git, CommitPlace place, string remote, ConfigFacts config, ConfigBaseline? baseline, CancellationToken cancellationToken)
    {
        LfsConfig? now = await ReadLfsConfigAsync(git, place, cancellationToken).ConfigureAwait(false);
        if (now is null)
        {
            return null;
        }

        (bool chosen, string? address) = LfsAddress(now, config, remote);
        bool setsScheme = !config.LfsAddressKeys.Contains(GitScheme) && (now.ReadsMore || now.Values(GitScheme).Length > 0);
        if (!chosen && !setsScheme)
        {
            return null;
        }

        LfsConfig? before = now.ReadsMore ? null : await ReadLfsBaselineAsync(git, baseline, cancellationToken).ConfigureAwait(false);
        string[] keys = chosen ? ["lfs.pushurl", "lfs.url", $"remote.{remote}.lfsurl", GitScheme] : [GitScheme];
        if (before is not null && keys.Where(key => !config.LfsAddressKeys.Contains(key)).All(key => before.Values(key).SequenceEqual(now.Values(key))))
        {
            return null;
        }

        return new GitPushRefused(PushCodes.LfsAddressChanged, Reason: null) { LfsHost = address is null || setsScheme ? null : PushUrls.Where(address).Host };
    }

    /// <summary>Whether the project's file decides the address, and the address; null when it cannot be known from the file alone.</summary>
    private static (bool Chosen, string? Address) LfsAddress(LfsConfig file, ConfigFacts config, string remote)
    {
        foreach ((string key, bool isFiles) in new[] { ("lfs.pushurl", true), ("lfs.url", true), ($"remote.{remote}.lfspushurl", false), ($"remote.{remote}.lfsurl", true) })
        {
            if (config.LfsAddressKeys.Contains(key))
            {
                return (false, null);
            }

            if (isFiles && file.ReadsMore)
            {
                return (true, null);
            }

            string?[] set = isFiles ? file.Values(key) : [];
            if (set.Length > 0)
            {
                return (true, set[^1] ?? string.Empty);
            }
        }

        return (false, null);
    }

    /// <summary>The project's file as git-lfs would find it now; null when there is none.</summary>
    private async Task<LfsConfig?> ReadLfsConfigAsync(string git, CommitPlace place, CancellationToken cancellationToken)
    {
        FileInfo file = new(Path.Combine(place.WorkTree, LfsConfigFile));
        if (file.LinkTarget is not null || Directory.Exists(file.FullName))
        {
            return LfsConfig.Unknown;
        }

        if (file.Exists)
        {
            GitRun read = await _runner.RunAsync(git, "lfs_config", GitCommands.ConfigFile(file.FullName), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
            return read.Succeeded ? LfsConfig.Of(read) : LfsConfig.Unknown;
        }

        foreach (string revision in new[] { string.Empty, "HEAD" })
        {
            (LfsConfig? found, bool timedOut) = await ReadLfsBlobAsync(git, place.GitDirectory, revision, cancellationToken).ConfigureAwait(false);
            if (found is not null || timedOut)
            {
                return found ?? LfsConfig.Unknown;
            }
        }

        return null;
    }

    private async Task<LfsConfig?> ReadLfsBaselineAsync(string git, ConfigBaseline? baseline, CancellationToken cancellationToken) =>
        baseline is null || !Path.IsPathFullyQualified(baseline.GitDirectory) || !IsObjectId(baseline.Commit) ? null
            : (await ReadLfsBlobAsync(git, baseline.GitDirectory, baseline.Commit, cancellationToken).ConfigureAwait(false)).Found;

    /// <summary>The file in a commit, or in the index for an empty <paramref name="revision"/>. One that is not there or that git cannot read is none, as git-lfs has it.</summary>
    private async Task<(LfsConfig? Found, bool TimedOut)> ReadLfsBlobAsync(string git, string gitDirectory, string revision, CancellationToken cancellationToken)
    {
        GitRun named = await _runner.RunAsync(git, "lfs_config_id", GitCommands.FileId(gitDirectory, revision, LfsConfigFile), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        string id = named.Text.Trim();
        if (!named.Succeeded || !IsObjectId(id))
        {
            return (null, named.TimedOut);
        }

        GitRun read = await _runner.RunAsync(git, "lfs_config_blob", GitCommands.ConfigBlob(gitDirectory, id), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        return (read.Succeeded ? LfsConfig.Of(read) : null, read.TimedOut);
    }

    /// <param name="ReadsMore">It includes another file, or could not be read here as git-lfs would.</param>
    private sealed record LfsConfig(IReadOnlyList<KeyValuePair<string, string?>> Entries, bool ReadsMore)
    {
        public string?[] Values(string key) => [.. Entries.Where(entry => string.Equals(entry.Key, key, StringComparison.OrdinalIgnoreCase)).Select(entry => entry.Value)];

        public static LfsConfig Unknown { get; } = new([], ReadsMore: true);

        public static LfsConfig Of(GitRun read)
        {
            KeyValuePair<string, string?>[] entries = [.. GitConfigScan.PlainEntries(read.Output)];
            return new LfsConfig(entries, entries.Any(entry => IsIncludePath(entry.Key)));
        }
    }
}
