using Saffron.Core.Diagnostics;

namespace Saffron.Git;

/// <summary>A path a configuration value names, read as git reads it, or known not to be (ADR 0075, amendment 7, point 11).</summary>
internal static class GitPath
{
    /// <summary>
    /// Git, or the shell it gives a command to, finds the path in a way Saffron does not follow: below the home of a named user (<c>~name/x</c>, from the
    /// password database), below git's own folder (<c>%(prefix)/x</c>), or with a mark before it (<c>:(optional)x</c>). Callers take it to be where an agent can write.
    /// </summary>
    public static bool IsReadOtherwise(string written)
    {
        ArgumentNullException.ThrowIfNull(written);
        return written is ['~', not '/', ..] || written.StartsWith("%(prefix)/", StringComparison.Ordinal) || written.StartsWith(":(", StringComparison.Ordinal);
    }

    /// <summary>
    /// The full path of <paramref name="written"/>: <c>~/</c> from the user's home and a relative one from <paramref name="from"/>. Its <c>..</c> are
    /// left in it: .NET takes them off the text, while the kernel follows a link before one first.
    /// </summary>
    public static string Full(string written, string from)
    {
        ArgumentNullException.ThrowIfNull(written);
        string expanded = written == "~" || written.StartsWith("~/", StringComparison.Ordinal)
            ? Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), written[1..].TrimStart('/'))
            : written;
        return Path.IsPathRooted(expanded) ? expanded : Path.Join(from, expanded);
    }

    /// <summary>The path's <c>..</c> taken off its text lead where the kernel goes: no link before one goes elsewhere. False when that cannot be told.</summary>
    public static bool IsPlain(string full) =>
        !full.Split(Path.DirectorySeparatorChar).Contains("..") || (FolderPaths.Resolved(full) is string real && real == FolderPaths.Resolved(Path.GetFullPath(full)));
}
