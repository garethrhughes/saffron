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

    /// <summary>
    /// The file to lay for <paramref name="link"/>: when it is a link that resolves into <paramref name="ownRun"/>, to a regular
    /// file of at most <see cref="LargestFile"/> bytes of UTF-8, that file's path and content; else null.
    /// </summary>
    public static SandboxFile? LaidFor(string link, string ownRun)
    {
        ArgumentException.ThrowIfNullOrEmpty(link);
        ArgumentException.ThrowIfNullOrEmpty(ownRun);
        try
        {
            if (new FileInfo(link).LinkTarget is null || FolderPaths.Resolved(link) is not string resolved
                || !resolved.StartsWith(ownRun, StringComparison.Ordinal) || resolved.Split('/').Any(step => step is "." or ".."))
            {
                return null;
            }

            // A regular file only: never a folder, and never a pipe or device, whose open could wait or whose read never end.
            if (Posix.Lstat(resolved) is not { IsRegular: true })
            {
                return null;
            }

            using FileStream stream = new(resolved, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length > LargestFile)
            {
                return null;
            }

            byte[] content = new byte[stream.Length];
            stream.ReadExactly(content);
            return new SandboxFile(resolved, StrictUtf8.GetString(content));
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or DecoderFallbackException or NotSupportedException)
        {
            return null;
        }
    }
}
