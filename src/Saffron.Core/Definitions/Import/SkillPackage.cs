using System.Globalization;
using System.IO.Compression;
using Saffron.Contracts.Threads;
using Saffron.Core.Text;

namespace Saffron.Core.Definitions.Import;

/// <summary>A package extracted: the skill's folder (the package's top, or its one top folder) and what was left out.</summary>
/// <param name="LeftOut">The paths, inside the package, of the entries left out (a <c>.git</c>, a reserved name, <c>__MACOSX</c>).</param>
internal sealed record ExtractedPackage(string Folder, IReadOnlyList<string> LeftOut);

/// <summary>
/// A <c>.zip</c> or <c>.skill</c> package of one skill, extracted safely into a folder of Saffron's own (feature 0012,
/// section 2). Every entry is checked before a byte is written: a plain file or folder, a name a skill's file may have
/// (<see cref="SkillFolderFiles.Resolve"/>), named once, within 3a's limits and the zip-bomb guard. Anything else refuses the
/// whole package with its reason; what is never part of a skill is left out. Nothing extracted is ever run.
/// </summary>
internal static class SkillPackage
{
    public const long MostArchiveBytes = 16L * 1024 * 1024;

    public const int MostEntries = 1000;

    /// <summary>The most an entry over <see cref="RatioFloor"/> bytes may inflate, times its stored size.</summary>
    public const int MostRatio = 100;

    private const long RatioFloor = 1024;

    private const string MacLeftovers = "__MACOSX";

    private const int TypeMask = 0xF000;
    private const int RegularFile = 0x8000;
    private const int Directory = 0x4000;

    /// <summary>A name is checked as a path inside this stand-in folder; nothing is made there.</summary>
    private static readonly string CheckFolder = Path.Combine(Path.GetTempPath(), "saffron-package-check");

    private const string Damaged = "The package is damaged, or not a zip file.";

    /// <summary>Extracts <paramref name="archive"/> into <paramref name="destination"/>, which must not exist. Throws <see cref="ImportFolderException"/>.</summary>
    /// <param name="isRegularFile">Whether the path is a regular file, not followed through a link: a pipe is refused before it is opened, as an open would wait for good (infosec 3e step 2, L-5).</param>
    public static async Task<ExtractedPackage> ExtractAsync(string archive, string destination, CancellationToken cancellationToken, Func<string, bool>? isRegularFile = null)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(destination);
        FileInfo info = new(archive);
        if (!info.Exists || info.LinkTarget is not null || info.Length > MostArchiveBytes)
        {
            throw Refused("The package is gone, is a link, or is larger than 16 MiB.");
        }

        if (isRegularFile is not null && !isRegularFile(archive))
        {
            throw Refused("The package isn't a plain file.");
        }

        if (System.IO.Directory.Exists(destination) || File.Exists(destination))
        {
            throw new InvalidOperationException("The extraction folder is already there.");
        }

        bool made = false;
        try
        {
            await using FileStream stream = new(archive, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
            if (stream.Length > MostArchiveBytes)
            {
                throw Refused("The package is gone, is a link, or is larger than 16 MiB.");
            }

            using ZipArchive zip = new(stream, ZipArchiveMode.Read);
            Plan plan = PlanOf(zip);
            System.IO.Directory.CreateDirectory(destination);
            made = true;
            foreach ((string path, ZipArchiveEntry entry) in plan.Files)
            {
                string target = Path.Combine(destination, path.Replace('/', Path.DirectorySeparatorChar));
                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                byte[] bytes = await ReadAsync(entry, cancellationToken).ConfigureAwait(false);
                await using FileStream written = new(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous);
                await written.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            }

            return new ExtractedPackage(plan.Top.Length == 0 ? destination : Path.Combine(destination, plan.Top), plan.LeftOut);
        }
        catch (Exception failure) when (failure is InvalidDataException or IOException or UnauthorizedAccessException or ImportFolderException or NotSupportedException)
        {
            if (made)
            {
                System.IO.Directory.Delete(destination, recursive: true);
            }

            if (failure is ImportFolderException)
            {
                throw;
            }

            throw failure is InvalidDataException or NotSupportedException ? Refused(Damaged) : Refused("The package cannot be read, or unpacked.");
        }
    }

    private sealed record Plan(IReadOnlyList<(string Path, ZipArchiveEntry Entry)> Files, string Top, IReadOnlyList<string> LeftOut);

    private static Plan PlanOf(ZipArchive zip)
    {
        if (zip.Entries.Count > MostEntries)
        {
            throw Refused(string.Create(CultureInfo.InvariantCulture, $"The package has more than {MostEntries} entries."));
        }

        List<(string Path, ZipArchiveEntry Entry)> files = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        List<string> leftOut = [];
        long total = 0;
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            string name = entry.FullName;
            string shown = HiddenCharacters.Replace(name);
            int type = (entry.ExternalAttributes >> 16) & TypeMask;
            bool folder = name.EndsWith('/') || type == Directory;
            string path = name.EndsWith('/') ? name[..^1] : name;
            if (type != 0 && type != RegularFile && type != Directory)
            {
                throw Refused($"The package has a link, a device or a pipe: {shown}.");
            }

            if (entry.IsEncrypted)
            {
                throw Refused($"The package has an encrypted file: {shown}.");
            }

            string[] parts = path.Split('/');
            int skipped = Array.FindIndex(parts, part => SkillFolderFiles.IsLeftOut(part) || string.Equals(part, MacLeftovers, StringComparison.OrdinalIgnoreCase));
            string checkedPath = skipped < 0 ? path : string.Join('/', parts[..skipped]);
            if ((checkedPath.Length > 0 || skipped < 0) && SkillFolderFiles.Resolve(CheckFolder, checkedPath) is null)
            {
                throw Refused($"The package has a file Saffron won't write: {shown}.");
            }

            if (skipped >= 0)
            {
                string left = string.Join('/', parts[..(skipped + 1)]);
                if (!leftOut.Contains(left, StringComparer.Ordinal))
                {
                    leftOut.Add(left);
                }

                continue;
            }

            if (folder)
            {
                continue;
            }

            if (!seen.Add(path))
            {
                throw Refused($"The package has {shown} twice.");
            }

            files.Add((path, entry));
            if (files.Count > DefinitionStore.MaxSkillFiles)
            {
                throw Refused(string.Create(CultureInfo.InvariantCulture, $"The package has more than {DefinitionStore.MaxSkillFiles} files."));
            }

            total += entry.Length;
            if (entry.Length > DefinitionStore.MaxSkillBytes || total > DefinitionStore.MaxSkillBytes)
            {
                throw Refused(string.Create(CultureInfo.InvariantCulture, $"The package is larger than {DefinitionStore.MaxSkillBytes / (1024 * 1024)} MiB when unpacked."));
            }

            if (entry.Length > RatioFloor && entry.Length > Math.Max(entry.CompressedLength, 1) * MostRatio)
            {
                throw Refused(string.Create(CultureInfo.InvariantCulture, $"The package has a file that unpacks to more than {MostRatio} times its size: {shown}."));
            }
        }

        return new Plan(files, TopOf(files), leftOut);
    }

    /// <summary>The skill's folder in the package: its top when SKILL.md is there, else its one top folder with a SKILL.md.</summary>
    private static string TopOf(List<(string Path, ZipArchiveEntry Entry)> files)
    {
        if (files.Exists(file => file.Path == SkillParser.FileName))
        {
            return string.Empty;
        }

        List<string> tops = [.. files.Select(file => file.Path.Split('/')[0]).Distinct(StringComparer.Ordinal)];
        if (tops.Count == 1 && files.TrueForAll(file => file.Path.Contains('/', StringComparison.Ordinal))
            && files.Exists(file => file.Path == tops[0] + "/" + SkillParser.FileName))
        {
            return tops[0];
        }

        throw Refused("The package has no SKILL.md at its top or in its one folder.");
    }

    /// <summary>The entry's bytes; one that inflates past the size it declares is damaged.</summary>
    private static async Task<byte[]> ReadAsync(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        long declared = entry.Length;
        byte[] bytes = new byte[declared + 1];
        await using Stream stream = entry.Open();
        int read = 0;
        int got;
        while (read < bytes.Length && (got = await stream.ReadAsync(bytes.AsMemory(read), cancellationToken).ConfigureAwait(false)) > 0)
        {
            read += got;
        }

        if (read != declared)
        {
            throw new InvalidDataException("The entry is not the size it says.");
        }

        return bytes[..read];
    }

    private static ImportFolderException Refused(string reason) => new(ImportRefusal.FolderUnreadable, reason);
}
