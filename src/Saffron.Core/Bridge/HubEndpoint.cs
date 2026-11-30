using System.Text;
using Saffron.Core.Diagnostics;

namespace Saffron.Core.Bridge;

/// <summary>Where the hub's socket lives (logged as this, never as the path: log 1050).</summary>
public enum HubEndpointKind
{
    /// <summary><c>$XDG_RUNTIME_DIR/saffron</c>: a tmpfs only this user can open, gone at logout.</summary>
    XdgRuntime,

    /// <summary><c>&lt;data&gt;/run</c>, when the runtime folder is missing, not private, or too deep for <c>sun_path</c>.</summary>
    DataFolder,
}

/// <summary>The hub's socket (feature 0003, section 2.4, "Endpoint").</summary>
/// <param name="Directory">The 0700 folder that holds the socket.</param>
/// <param name="SocketPath">The socket itself, bound 0600. Not secret; never logged.</param>
public sealed record HubEndpoint(string Directory, string SocketPath, HubEndpointKind Kind)
{
    public const string RuntimeFolderName = "saffron";
    public const string DataFolderName = "run";
    public const string SocketName = "hub.sock";

    /// <summary>What <c>sun_path</c> holds, less its terminating zero.</summary>
    public const int MaxSocketPathBytes = 107;

    /// <summary>True when the path does not fit <c>sun_path</c>: the hub then refuses (<c>hub_path_too_long</c>) and every turn fails closed.</summary>
    public bool IsTooLong => Encoding.UTF8.GetByteCount(SocketPath) > MaxSocketPathBytes;

    /// <summary>The socket in <paramref name="directory"/>.</summary>
    public static HubEndpoint InFolder(string directory, HubEndpointKind kind) => new(directory, Path.Combine(directory, SocketName), kind);

    /// <summary>
    /// <c>$XDG_RUNTIME_DIR/saffron</c> when <paramref name="runtimeDirectory"/> is an absolute path to a real folder (not
    /// a link) owned by this user and not open to its group or others, and the socket's path there fits <c>sun_path</c>
    /// (X2b-I7); otherwise <c>&lt;data&gt;/run</c>, which the hub refuses if it does not fit either. The head reads the
    /// variable at start-up; Core never reads the environment.
    /// </summary>
    public static HubEndpoint Choose(string? runtimeDirectory, string dataDirectory, IFileIdentityReader files)
    {
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        ArgumentNullException.ThrowIfNull(files);
        if (!string.IsNullOrEmpty(runtimeDirectory) && Path.IsPathFullyQualified(runtimeDirectory)
            && files.Lookup(runtimeDirectory).Identity is { IsDirectory: true, IsLink: false } folder
            && folder.OwnerId == files.CurrentUserId
            && (folder.Mode & 0b000_111_111) == 0
            && InFolder(Path.Combine(runtimeDirectory, RuntimeFolderName), HubEndpointKind.XdgRuntime) is { IsTooLong: false } runtime)
        {
            return runtime;
        }

        return InFolder(Path.Combine(dataDirectory, DataFolderName), HubEndpointKind.DataFolder);
    }
}
