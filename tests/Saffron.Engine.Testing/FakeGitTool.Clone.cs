using Saffron.Core.Git;

namespace Saffron.Engine.Testing;

/// <summary>
/// A clone in memory (feature 0012, section 3): an address the test names is a folder on disk, copied into the clone's
/// folder as git would check it out (no <c>.git</c>, which the real tool removes); any other address fails as an unknown
/// host does. <see cref="CloneFailure"/> makes the next clone fail with any code.
/// </summary>
public sealed partial class FakeGitTool
{
    private readonly Dictionary<string, (string Folder, string Commit)> _remotes = new(StringComparer.Ordinal);

    /// <summary>When set, the next <see cref="CloneAsync"/> fails with this code and makes nothing.</summary>
    public string? CloneFailure { get; set; }

    /// <summary>Every address a clone was asked for, as given.</summary>
    public List<string> Cloned { get; } = [];

    /// <summary>Names <paramref name="folder"/> as the repository at <paramref name="address"/>, at <paramref name="commit"/>.</summary>
    public void AddRemote(string address, string folder, string commit)
    {
        lock (_gate)
        {
            _remotes[address] = (folder, commit);
        }
    }

    public Task<string> CloneAsync(string address, string folder, CloneLimits limits, CancellationToken cancellationToken)
    {
        (string Folder, string Commit) remote;
        lock (_gate)
        {
            _calls.Add("clone");
            Cloned.Add(address);
            if (CloneFailure is string code)
            {
                CloneFailure = null;
                return Task.FromException<string>(new GitOperationException(code));
            }

            if (!_remotes.TryGetValue(address, out remote))
            {
                return Task.FromException<string>(new GitOperationException(CloneCodes.Failed));
            }
        }

        if (Directory.Exists(folder))
        {
            return Task.FromException<string>(new GitOperationException(CloneCodes.Failed));
        }

        Copy(remote.Folder, folder);
        return CloneHold is { } hold ? HeldAsync(hold, remote.Commit, cancellationToken) : Task.FromResult(remote.Commit);
    }

    /// <summary>When set, a clone writes its folder, then waits for this or for its cancellation, as a long fetch would.</summary>
    public Task? CloneHold { get; set; }

    /// <summary>Completed when a held clone has written its folder and begins to wait for <see cref="CloneHold"/> (feature 0014).</summary>
    public TaskCompletionSource CloneHeld { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task<string> HeldAsync(Task hold, string commit, CancellationToken cancellationToken)
    {
        CloneHeld.TrySetResult();
        await hold.WaitAsync(cancellationToken).ConfigureAwait(false);
        return commit;
    }

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string entry in Directory.EnumerateFileSystemEntries(from))
        {
            string name = Path.GetFileName(entry);
            if (name == ".git")
            {
                continue;
            }

            string target = Path.Combine(to, name);
            if (Directory.Exists(entry))
            {
                Copy(entry, target);
            }
            else
            {
                File.Copy(entry, target);
            }
        }
    }
}
