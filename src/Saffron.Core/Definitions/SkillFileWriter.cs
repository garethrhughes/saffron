using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;
using Saffron.Core.Diagnostics;

namespace Saffron.Core.Definitions;

/// <summary>An agent's or a skill's file would have been written, or was, outside its folder: nothing is left there.</summary>
internal sealed class OutsideFolderException() : IOException("The file is not inside its folder.");

/// <summary>
/// Writes one file of a skill (feature 0011) where the skill's folder really is (infosec 3e, M-1 (b)): a temporary file
/// beside it, made new, checked on the open file to be inside the folder, given the old file's mode (L-2), then moved
/// into place and checked again; a file that ends up outside is removed. A project's skill is also written only while no
/// command runs in the project (M-1 (a), the caller's lease). Never logs a name or a file's content.
/// </summary>
internal static partial class SkillFileWriter
{
    private const string TemporaryPrefix = ".save-";

    /// <summary>Read, write and run for the owner, the group and others; a set-id or sticky bit is never carried over.</summary>
    private const UnixFileMode Permissions =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
        | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    /// <summary>
    /// Replaces the file at <paramref name="full"/>, inside <paramref name="folder"/>, with <paramref name="bytes"/>, keeping
    /// its mode. <paramref name="folder"/> is the skill's folder as resolved when the caller checked it had no link on its
    /// way (<see cref="FolderPaths.Resolved"/>). <paramref name="window"/> is for tests: it runs between the checks and the
    /// move, as a running command could.
    /// </summary>
    public static async Task ReplaceAsync(string folder, string full, byte[] bytes, ILogger logger, CancellationToken cancellationToken, Action? window = null)
    {
        UnixFileMode? mode = OperatingSystem.IsWindows() ? null : File.GetUnixFileMode(full) & Permissions;
        await WriteAsync(folder, full, bytes, mode, replace: true, logger, window, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Adds an empty file at <paramref name="relative"/> inside <paramref name="folder"/>, making each folder on its way one
    /// at a time, none of them a link; never over a file that is there. When the add is refused, the folders it made are
    /// taken away (infosec 3e, info). <paramref name="window"/> is for tests, as in <see cref="ReplaceAsync"/>.
    /// </summary>
    public static async Task AddEmptyAsync(string folder, string relative, ILogger logger, CancellationToken cancellationToken, Action? window = null)
    {
        string full = SkillFolderFiles.Resolve(folder, relative) ?? throw new OutsideFolderException();
        List<string> made = [];
        try
        {
            string current = folder;
            foreach (string part in relative.Split('/')[..^1])
            {
                current = Path.Combine(current, part);
                if (DefinitionStore.IsLink(current) || File.Exists(current))
                {
                    throw new OutsideFolderException();
                }

                if (!Directory.Exists(current))
                {
                    Directory.CreateDirectory(current);
                    made.Add(current);
                }
            }

            await WriteAsync(folder, full, [], mode: null, replace: false, logger, window, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            RemoveMade(made, logger);
            throw;
        }
    }

    /// <summary>
    /// Whether the file open on <paramref name="handle"/> is inside <paramref name="folder"/>, the folder's real path as it
    /// was when its links were checked (so a folder at or above it swapped since is caught too). On Linux this is the path
    /// of the open file itself, so a swap after any check is still caught; elsewhere <paramref name="path"/> resolved now.
    /// </summary>
    internal static bool OpenedInside(SafeFileHandle handle, string path, string folder) => IsUnder(OpenedPath(handle, path), folder);

    /// <summary>
    /// Where the file open on <paramref name="handle"/> really is: on Linux the path of the open file itself, elsewhere
    /// <paramref name="path"/> resolved now. Null when that cannot be told.
    /// </summary>
    internal static string? OpenedPath(SafeFileHandle handle, string path)
    {
        ArgumentNullException.ThrowIfNull(handle);
        string? opened = null;
        if (OperatingSystem.IsLinux())
        {
            string descriptor = "/proc/self/fd/" + handle.DangerousGetHandle().ToInt64().ToString(CultureInfo.InvariantCulture);
            opened = new FileInfo(descriptor).LinkTarget;
        }

        return opened ?? FolderPaths.Resolved(path);
    }

    /// <summary>Whether a real path is inside the real folder <paramref name="folder"/>, compared ordinally with the folder plus a separator.</summary>
    private static bool IsUnder(string? real, string folder) =>
        real is not null && real.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    /// <summary>Whether the file moved to <paramref name="path"/> is no link and is, resolved now, inside the real folder <paramref name="folder"/>.</summary>
    internal static bool LandedInside(string path, string folder) => !DefinitionStore.IsLink(path) && IsUnder(FolderPaths.Resolved(path), folder);

    private static async Task WriteAsync(string folder, string full, byte[] bytes, UnixFileMode? mode, bool replace, ILogger logger, Action? window, CancellationToken cancellationToken)
    {
        string temporary = Path.Combine(Path.GetDirectoryName(full)!, TemporaryPrefix + Guid.NewGuid().ToString("N"));
        bool moved = false;
        try
        {
            FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, Options = FileOptions.Asynchronous };
            FileStream stream = new(temporary, options);
            await using (stream.ConfigureAwait(false))
            {
                if (!OpenedInside(stream.SafeFileHandle, temporary, folder))
                {
                    throw new OutsideFolderException();
                }

                if (mode is UnixFileMode kept && !OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(stream.SafeFileHandle, kept);
                }

                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            }

            window?.Invoke();

            // Never over a file that appeared since it was looked at, when adding (infosec 3c, L-3).
            File.Move(temporary, full, overwrite: replace);
            moved = true;
            if (!LandedInside(full, folder))
            {
                File.Delete(full);
                throw new OutsideFolderException();
            }
        }
        finally
        {
            if (!moved)
            {
                RemoveTemporary(temporary, logger);
            }
        }
    }

    /// <summary>A failed write leaves nothing in the skill, which an agent would otherwise be given (infosec 3d, L-1); a removal that fails is logged by its code only (infosec 3e, info).</summary>
    private static void RemoveTemporary(string temporary, ILogger logger)
    {
        try
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            TemporaryLeft(logger, failure.HResult);
        }
    }

    private static void RemoveMade(List<string> made, ILogger logger)
    {
        for (int index = made.Count - 1; index >= 0; index--)
        {
            try
            {
                if (Directory.Exists(made[index]) && !DefinitionStore.IsLink(made[index]))
                {
                    Directory.Delete(made[index], recursive: false);
                }
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                TemporaryLeft(logger, failure.HResult);
            }
        }
    }

    [LoggerMessage(EventId = 1102, Level = LogLevel.Warning, Message = "A skill's temporary file or folder could not be removed: {Code}")]
    private static partial void TemporaryLeft(ILogger logger, int code);
}
