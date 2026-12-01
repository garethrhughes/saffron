namespace Saffron.Git;

/// <summary>What the head gives Saffron's git at start-up (feature 0004, section 3). Nothing here is read from the environment by Saffron.Git itself.</summary>
public sealed record GitOptions
{
    /// <summary>The variables of <see cref="GitEnvironment.PassThroughNames"/> the head captured. PATH is where git is looked for.</summary>
    public required IReadOnlyDictionary<string, string> PassThroughEnvironment { get; init; }

    /// <summary>Finds a program on a PATH value. Called only when git is resolved (at start, on Check again). Replaced in tests.</summary>
    public Func<string, string?, string?> FindExecutable { get; init; } = ExecutableSearch.Find;

    /// <summary>A link's target as written in it, or null when the path is not a link. Replaced in tests.</summary>
    public Func<string, string?> ReadLinkTarget { get; init; } = path => new FileInfo(path).LinkTarget;

    /// <summary>The first bytes of a file (up to four), or null when it cannot be read: git must be a native executable.</summary>
    public Func<string, byte[]?> ReadFirstBytes { get; init; } = ExecutableSearch.FirstBytes;

    /// <summary>The SHA-256 of a file as lower-case hex, or null when it cannot be read. Kept in memory only.</summary>
    public Func<string, string?> HashFile { get; init; } = ExecutableSearch.Sha256;

    /// <summary>Every command but the two below (section 3.3).</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary><c>worktree add</c> and <c>worktree remove</c> check out or remove every file (section 3.3, R-037).</summary>
    public TimeSpan WorktreeTimeout { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>Standard output beyond this is not kept, and the command counts as failed (section 3.3).</summary>
    public int MostOutputBytes { get; init; } = 1 << 20;

    /// <summary>
    /// Variables added after the fixed environment, for tests only (<c>GIT_TEST_ASSUME_DIFFERENT_OWNER</c>, V2c-8). The
    /// heads never set it.
    /// </summary>
    internal IReadOnlyDictionary<string, string>? TestVariables { get; init; }
}
