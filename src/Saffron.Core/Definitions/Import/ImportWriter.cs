using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Diagnostics;

namespace Saffron.Core.Definitions.Import;

/// <summary>What the writer does with one planned agent or skill (feature 0009, section 6).</summary>
internal enum ImportAction
{
    /// <summary>Nothing of that name is in the target.</summary>
    Write,

    /// <summary>An earlier import wrote it and it is unchanged since: replaced.</summary>
    Update,

    /// <summary>An earlier import wrote it and it was changed since: kept.</summary>
    KeepChanged,

    /// <summary>No import wrote it, or it cannot be read as one: kept.</summary>
    KeepNotImported,
}

/// <summary>
/// Writes imported definitions into a root (<c>.saffron/</c>) without following a link (feature 0009, section 6; AC-7):
/// each file to a temporary name beside it and then moved into place, a skill as a temporary folder moved in whole.
/// </summary>
internal static partial class ImportWriter
{
    private const string TemporaryPrefix = ".import-";

    /// <summary>
    /// The prefix an old copy that could not be put back is kept under: <see cref="SweepLeftovers"/> never removes it, and it
    /// is no skill's name, so it is not listed (review of the 0001 fixes, item 6).
    /// </summary>
    private const string KeptPrefix = ".kept-";

    /// <summary>Whether <paramref name="root"/> and its <c>agents</c> and <c>skills</c> folders are no link (absent is fine).</summary>
    public static bool IsWritable(string root) =>
        Directory.Exists(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(root)))
        && !DefinitionStore.HasLinkFrom(root, Path.Combine(root, DefinitionStore.AgentsFolder, "_"))
        && !DefinitionStore.HasLinkFrom(root, Path.Combine(root, DefinitionStore.SkillsFolder, "_"));

    public static string AgentTarget(string root, string name) => Path.Combine(root, DefinitionStore.AgentsFolder, name + ".md");

    public static string SkillTarget(string root, string name) => Path.Combine(root, DefinitionStore.SkillsFolder, name);

    /// <summary>What to do with the agent file or skill folder at <paramref name="target"/>, given the import origins kept.</summary>
    /// <param name="openRegular">Opens what is there, as <see cref="DefinitionStore"/>'s: a pipe in its place is never waited on. Always given where there is one.</param>
    public static async Task<ImportAction> DecideAsync(
        string target, bool skill, IReadOnlyDictionary<string, string> writtenHashes, Func<string, string, FileOpening>? openRegular, CancellationToken cancellationToken)
    {
        bool exists = skill ? Directory.Exists(target) : File.Exists(target);
        if (!exists && !DefinitionStore.IsLink(target))
        {
            return ImportAction.Write;
        }

        if (DefinitionStore.IsLink(target) || !writtenHashes.TryGetValue(target, out string? written))
        {
            return ImportAction.KeepNotImported;
        }

        try
        {
            string current = skill
                ? DefinitionStore.ManifestHash(await DefinitionStore.ReadSkillFilesAsync(target, cancellationToken, openRegular).ConfigureAwait(false))
                : DefinitionStore.Hash(await DefinitionStore.ReadFileAsync(target, DefinitionStore.MaxAgentBytes, cancellationToken, openRegular).ConfigureAwait(false));
            return current == written ? ImportAction.Update : ImportAction.KeepChanged;
        }
        catch (Exception failure) when (failure is DefinitionFormatException or IOException or UnauthorizedAccessException)
        {
            return ImportAction.KeepChanged;
        }
    }

    /// <summary>
    /// Writes the agent file; returns its SHA-256. Without <paramref name="replace"/> a file that appeared since the target
    /// was looked at is never overwritten: the move fails (infosec 3c, L-3). With <paramref name="inside"/>, the agents
    /// folder's real path when its links were checked, the temporary file as opened must be in it, and the file moved into
    /// place must be too, or nothing is left (infosec 3e, M-1 (b)).
    /// </summary>
    public static string WriteAgent(string root, string name, byte[] bytes, bool replace, string? inside = null)
    {
        string folder = Path.Combine(root, DefinitionStore.AgentsFolder);
        Directory.CreateDirectory(folder);
        string target = AgentTarget(root, name);
        string temporary = Path.Combine(folder, $"{TemporaryPrefix}{Guid.NewGuid():N}");
        try
        {
            using (FileStream stream = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (inside is not null && !SkillFileWriter.OpenedInside(stream.SafeFileHandle, temporary, inside))
                {
                    throw new OutsideFolderException();
                }

                stream.Write(bytes);
            }

            File.Move(temporary, target, overwrite: replace);
        }
        catch (IOException)
        {
            File.Delete(temporary);
            throw;
        }

        if (inside is not null && !SkillFileWriter.LandedInside(target, inside))
        {
            File.Delete(target);
            throw new OutsideFolderException();
        }

        return DefinitionStore.Hash(bytes);
    }

    /// <summary>
    /// Writes the skill folder whole; returns its manifest hash. A folder there is replaced only when
    /// <paramref name="replacing"/> is its manifest hash, checked again after it is moved aside: otherwise it is put back
    /// and the write fails (infosec 3c, L-3).
    /// </summary>
    /// <param name="openRegular">As <see cref="DecideAsync"/>'s, for the folder being replaced.</param>
    /// <param name="logger">Told, by code only, when an old copy could not be put back.</param>
    /// <param name="putBack">How the old copy is moved back; null is <see cref="Directory.Move"/> (a test's failure).</param>
    public static async Task<string> WriteSkillAsync(
        string root, string name, IReadOnlyList<(string Path, byte[] Bytes)> files, string? replacing,
        Func<string, string, FileOpening>? openRegular, CancellationToken cancellationToken,
        ILogger? logger = null, Action<string, string>? putBack = null)
    {
        string folder = Path.Combine(root, DefinitionStore.SkillsFolder);
        Directory.CreateDirectory(folder);
        string temporary = Path.Combine(folder, $"{TemporaryPrefix}{Guid.NewGuid():N}");
        string fullTemporary = Path.GetFullPath(temporary) + Path.DirectorySeparatorChar;
        List<SkillFile> written = [];
        foreach ((string path, byte[] bytes) in files)
        {
            string file = Path.GetFullPath(Path.Combine(temporary, path.Replace('/', Path.DirectorySeparatorChar)));
            if (Path.IsPathRooted(path) || !file.StartsWith(fullTemporary, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("A skill file's path leaves its folder.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, bytes);
            written.Add(new SkillFile(path, bytes, DefinitionStore.Hash(bytes)));
        }

        string target = SkillTarget(root, name);
        string? old = null;
        if (Directory.Exists(target) || DefinitionStore.IsLink(target))
        {
            if (replacing is null || DefinitionStore.IsLink(target))
            {
                Directory.Delete(temporary, recursive: true);
                throw new IOException("The skill folder appeared after it was looked at.");
            }

            old = Path.Combine(folder, $"{TemporaryPrefix}{Guid.NewGuid():N}");
            Directory.Move(target, old);
            string? found;
            try
            {
                found = DefinitionStore.ManifestHash(await DefinitionStore.ReadSkillFilesAsync(old, cancellationToken, openRegular).ConfigureAwait(false));
            }
            catch (DefinitionFormatException)
            {
                found = null;
            }
            catch (Exception)
            {
                // Review 0001, 3c n-5: under its temporary name the old copy would be swept by the next import. It goes back.
                PutBack(old, target, temporary, logger, putBack);
                throw;
            }

            if (found != replacing)
            {
                PutBack(old, target, temporary, logger, putBack);
                throw new IOException("The skill folder changed after it was looked at.");
            }
        }

        try
        {
            Directory.Move(temporary, target);
        }
        catch (Exception) when (old is not null)
        {
            PutBack(old, target, temporary, logger, putBack);
            throw;
        }

        if (old is not null)
        {
            Directory.Delete(old, recursive: true);
        }

        return DefinitionStore.ManifestHash(written.OrderBy(file => file.Path, StringComparer.Ordinal));
    }

    /// <summary>The skill's old folder, moved aside, back in its place; the new one written beside it removed.</summary>
    /// <remarks>
    /// Called while a first failure is being thrown, so it never throws itself (review of the 0001 fixes, item 6): an old
    /// copy that cannot go back is kept under <see cref="KeptPrefix"/>, which no sweep removes, and the new one left
    /// under the temporary prefix is swept by the next import.
    /// </remarks>
    private static void PutBack(string old, string target, string temporary, ILogger? logger, Action<string, string>? putBack)
    {
        try
        {
            (putBack ?? Directory.Move)(old, target);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            KeepAside(old, logger ?? NullLogger.Instance, failure.HResult);
        }

        try
        {
            Directory.Delete(temporary, recursive: true);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Under the temporary prefix: the next import's sweep removes it.
        }
    }

    private static void KeepAside(string old, ILogger logger, int code)
    {
        try
        {
            Directory.Move(old, Path.Combine(Path.GetDirectoryName(old)!, $"{KeptPrefix}{Guid.NewGuid():N}"));
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Nothing more can be done for it here; the code logged is the put-back's.
        }

        OldCopyKept(logger, code);
    }

    [LoggerMessage(EventId = 1112, Level = LogLevel.Warning, Message = "A skill's old copy could not be put back after an import failed; it is kept aside: {Code}")]
    private static partial void OldCopyKept(ILogger logger, int code);

    /// <summary>Removes what an import that stopped part way left behind: temporary files and folders, never followed.</summary>
    public static void SweepLeftovers(string root)
    {
        foreach (string folder in new[] { Path.Combine(root, DefinitionStore.AgentsFolder), Path.Combine(root, DefinitionStore.SkillsFolder) })
        {
            if (!Directory.Exists(folder) || DefinitionStore.IsLink(folder))
            {
                continue;
            }

            foreach (string entry in Directory.EnumerateFileSystemEntries(folder, TemporaryPrefix + "*"))
            {
                if (DefinitionStore.IsLink(entry) || File.Exists(entry))
                {
                    File.Delete(entry);
                }
                else
                {
                    Directory.Delete(entry, recursive: true);
                }
            }
        }
    }
}
