using System.Text;
using Saffron.Core.Commands;
using Saffron.Core.Diagnostics;

namespace Saffron.Sandbox;

/// <summary>
/// Feature 0024, AC-5 (ADR 0068, point 3): names resolve in a network run. The host's <c>/etc/resolv.conf</c> is often a link
/// into <c>/run</c> (on Ubuntu, <c>/run/systemd/resolve/stub-resolv.conf</c>), which every command sees as its own empty
/// folder. For a network run only, the file the link resolves to is laid, read-only, at its own path, holding what the host's
/// holds as the run starts: one of the policy's files in the sandbox's own <c>/run</c>, so nothing else of the host's
/// <c>/run</c> is shown and the socket cover's view of the mounts is unchanged. A plain file, or a link that resolves
/// elsewhere, is already shown by the read-only root; one that is missing, not a regular file, or larger than a resolver file
/// is is left out, and the run goes on without it. Never a folder.
/// </summary>
internal static class ResolvConf
{
    /// <summary>Where the host's resolver settings are.</summary>
    public const string HostPath = "/etc/resolv.conf";

    /// <summary>The sandbox's own run folder, which it makes empty.</summary>
    public const string OwnRun = "/run/";

    /// <summary>The largest file laid: a resolver file is a few lines; anything larger is not one.</summary>
    public const int LargestFile = 64 * 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary><paramref name="policy"/> with the resolver file laid when it is a network run (<see cref="LaidFor"/>); else as it is.</summary>
    public static SandboxPolicy WithResolver(SandboxPolicy policy, string link = HostPath, string ownRun = OwnRun)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return policy.Network && LaidFor(link, ownRun) is SandboxFile file ? policy with { Files = [.. policy.Files, file] } : policy;
    }

    /// <summary>The most links followed from <see cref="HostPath"/>, as the kernel's own limit.</summary>
    private const int MostLinks = 40;

    /// <summary>
    /// The file to lay for <paramref name="link"/>: when it is a chain of links that ends, inside <paramref name="ownRun"/>, at a
    /// regular file of at most <see cref="LargestFile"/> bytes of UTF-8, that file's path and content; else null. Every link
    /// on the way must sit outside <paramref name="ownRun"/> (the read-only root shows those; a link inside the sandbox's own
    /// <c>/run</c> would be missing there, and only the file is laid, review round 2). The file is opened without following a
    /// link and judged on its handle: a pipe or a device is never read, and nothing waits on one.
    /// </summary>
    public static SandboxFile? LaidFor(string link, string ownRun)
    {
        ArgumentException.ThrowIfNullOrEmpty(link);
        ArgumentException.ThrowIfNullOrEmpty(ownRun);
        try
        {
            if (EndOfChain(link, ownRun) is not string resolved || FolderPaths.Resolved(link) != resolved
                || !resolved.StartsWith(ownRun, StringComparison.Ordinal))
            {
                return null;
            }

            return Posix.ReadRegularFile(resolved, LargestFile) is byte[] content ? new SandboxFile(resolved, StrictUtf8.GetString(content)) : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or DecoderFallbackException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Where the chain of links from <paramref name="link"/> ends, one link at a time; null when the first step is not a link,
    /// a link on the way sits inside <paramref name="ownRun"/>, or the chain is longer than the kernel would follow.
    /// </summary>
    private static string? EndOfChain(string link, string ownRun)
    {
        string current = link;
        for (int step = 0; step <= MostLinks; step++)
        {
            if (Posix.Lstat(current) is not { IsLink: true })
            {
                return step == 0 ? null : current;
            }

            if (step > 0 && current.StartsWith(ownRun, StringComparison.Ordinal))
            {
                return null;
            }

            string target = new FileInfo(current).LinkTarget!;
            current = Path.GetFullPath(target, Path.GetDirectoryName(current)!);
        }

        return null;
    }
}
