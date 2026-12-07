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
internal static class ImportWriter
{
    private const string TemporaryPrefix = ".import-";

    /// <summary>Whether <paramref name="root"/> and its <c>agents</c> and <c>skills</c> folders are no link (absent is fine).</summary>
    public static bool IsWritable(string root) =>
        Directory.Exists(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(root)))
        && !DefinitionStore.HasLinkFrom(root, Path.Combine(root, DefinitionStore.AgentsFolder, "_"))
        && !DefinitionStore.HasLinkFrom(root, Path.Combine(root, DefinitionStore.SkillsFolder, "_"));

    public static string AgentTarget(string root, string name) => Path.Combine(root, DefinitionStore.AgentsFolder, name + ".md");

    public static string SkillTarget(string root, string name) => Path.Combine(root, DefinitionStore.SkillsFolder, name);

    /// <summary>What to do with the agent file or skill folder at <paramref name="target"/>, given the import origins kept.</summary>
    public static async Task<ImportAction> DecideAsync(string target, bool skill, IReadOnlyDictionary<string, string> writtenHashes, CancellationToken cancellationToken)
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
                ? DefinitionStore.ManifestHash(await DefinitionStore.ReadSkillFilesAsync(target, cancellationToken).ConfigureAwait(false))
                : DefinitionStore.Hash(await DefinitionStore.ReadFileAsync(target, DefinitionStore.MaxAgentBytes, cancellationToken).ConfigureAwait(false));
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
    public static async Task<string> WriteSkillAsync(string root, string name, IReadOnlyList<(string Path, byte[] Bytes)> files, string? replacing, CancellationToken cancellationToken)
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
                found = DefinitionStore.ManifestHash(await DefinitionStore.ReadSkillFilesAsync(old, cancellationToken).ConfigureAwait(false));
            }
            catch (DefinitionFormatException)
            {
                found = null;
            }
            catch (Exception)
            {
                // Review 0001, 3c n-5: under its temporary name the old copy would be swept by the next import. It goes back.
                PutBack(old, target, temporary);
                throw;
            }

            if (found != replacing)
            {
                PutBack(old, target, temporary);
                throw new IOException("The skill folder changed after it was looked at.");
            }
        }

        try
        {
            Directory.Move(temporary, target);
        }
        catch (Exception) when (old is not null)
        {
            PutBack(old, target, temporary);
            throw;
        }

        if (old is not null)
        {
            Directory.Delete(old, recursive: true);
        }

        return DefinitionStore.ManifestHash(written.OrderBy(file => file.Path, StringComparer.Ordinal));
    }

    /// <summary>The skill's old folder, moved aside, back in its place; the new one written beside it removed.</summary>
    private static void PutBack(string old, string target, string temporary)
    {
        Directory.Move(old, target);
        Directory.Delete(temporary, recursive: true);
    }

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
