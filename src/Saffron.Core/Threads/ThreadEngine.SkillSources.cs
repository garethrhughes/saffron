using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Core.Definitions;
using Saffron.Core.Definitions.Import;
using Saffron.Core.Diagnostics;
using Saffron.Core.Git;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>
/// A skill imported from a <c>.zip</c> or <c>.skill</c> package or a public https Git address, and Import again (feature
/// 0012, sections 1 to 4): the package is unpacked, or the repository cloned, into a folder of Saffron's own under
/// <c>&lt;data&gt;/imports/</c>, which is then previewed and imported exactly as a picked folder. The held preview owns that
/// folder: it is removed when the preview is imported, dropped or expires, and at start.
/// </summary>
internal sealed partial class ThreadEngine
{
    private const string ImportsFolder = "imports";
    private const string PackageFolder = "skill";
    private const string CloneFolder = "clone";

    public const string HttpsOnly = "Saffron imports from public https addresses only. Clone it yourself and import the folder.";

    public Task<ImportPreviewResult> PreviewSkillPackageImportAsync(ThreadSource into, string file, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(into);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        return Task.Run(() => PreviewPackageAsync(into, file, onlySkill: null, cancellationToken), CancellationToken.None);
    }

    public Task<ImportPreviewResult> PreviewSkillGitImportAsync(ThreadSource into, string address, string? folder, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(address);
        return Task.Run(() => PreviewGitAsync(into, address, folder, onlySkill: null, cancellationToken), CancellationToken.None);
    }

    public Task<ImportPreviewResult> PreviewImportAgainAsync(ThreadSource place, DefinitionRef skill, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(skill);
        return Task.Run(
            async () =>
            {
                ThreadSource into = skill.Origin == AgentOrigin.EveryProject ? new ScratchpadSource() : place;
                if (await OriginOfAsync(place, skill, cancellationToken).ConfigureAwait(false) is not ImportOriginRecord origin)
                {
                    return (ImportPreviewResult)new ImportRefused(ImportRefusal.FolderUnreadable, "No import wrote this skill, so there is nothing to import it again from.");
                }

                return origin.SourceKind switch
                {
                    ImportSourceKind.File => await PreviewPackageAsync(into, origin.Source, skill.Name, cancellationToken).ConfigureAwait(false),
                    ImportSourceKind.Git => await PreviewGitAsync(into, origin.Source, origin.SourceFolder, skill.Name, cancellationToken).ConfigureAwait(false),
                    _ => await PreviewFromAsync(
                        into, origin.Source, new ImportSourceNote(ImportSourceKind.Folder, origin.Source, PickedPath(origin.Source), null, null, null, skill.Name, []),
                        cancellationToken).ConfigureAwait(false),
                };
            },
            CancellationToken.None);
    }

    private async Task<ImportPreviewResult> PreviewPackageAsync(ThreadSource into, string file, string? onlySkill, CancellationToken cancellationToken)
    {
        string full = Path.GetFullPath(file);
        string scratch = NewScratch();
        ExtractedPackage package;
        try
        {
            package = await SkillPackage.ExtractAsync(full, Path.Combine(scratch, PackageFolder), cancellationToken, projects.RegularFileCheck).ConfigureAwait(false);
        }
        catch (ImportFolderException refused)
        {
            PrivateFiles.DeleteDirectory(scratch);
            return new ImportRefused(refused.Reason, refused.Detail is null ? null : Shown(refused.Detail));
        }
        catch
        {
            PrivateFiles.DeleteDirectory(scratch);
            throw;
        }

        ImportSourceNote note = new(ImportSourceKind.File, full, PickedPath(full), null, null, scratch, onlySkill, package.LeftOut);
        return await PreviewOwnedAsync(into, package.Folder, note, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ImportPreviewResult> PreviewGitAsync(ThreadSource into, string address, string? folder, string? onlySkill, CancellationToken cancellationToken)
    {
        if (GitAddress.Check(address) is not string checkedAddress)
        {
            return new ImportRefused(ImportRefusal.FolderUnreadable, HttpsOnly);
        }

        string? inside = string.IsNullOrWhiteSpace(folder) ? null : folder.Trim().Trim('/');
        if (inside is { Length: 0 })
        {
            inside = null;
        }

        // The folder inside the repository by the rules of a skill's own paths: no .., no hidden character, no reserved name.
        if (inside is not null && SkillFolderFiles.Resolve(Path.Combine(paths.DataDirectory, ImportsFolder), inside) is null)
        {
            return new ImportRefused(ImportRefusal.FolderUnreadable, "The folder inside the repository isn't one Saffron reads: a name with a hidden character, a reserved name, or a path that leaves the repository.");
        }

        string scratch = NewScratch();
        string clone = Path.Combine(scratch, CloneFolder);
        string commit;
        try
        {
            commit = await git.CloneAsync(checkedAddress, clone, CloneLimits.Default, cancellationToken).ConfigureAwait(false);
        }
        catch (GitOperationException failure)
        {
            PrivateFiles.DeleteDirectory(scratch);
            SkillNotFetched(logger, failure.Code);
            return new ImportRefused(ImportRefusal.FolderUnreadable, CloneSentence(failure.Code));
        }
        catch
        {
            PrivateFiles.DeleteDirectory(scratch);
            throw;
        }

        string skillFolder = inside is null ? clone : SkillFolderFiles.Resolve(clone, inside)!;
        string shown = GitAddress.Shown(checkedAddress) + (inside is null ? string.Empty : " · " + inside);
        if (!Directory.Exists(skillFolder) || (inside is not null && DefinitionStore.HasLinkFrom(clone, skillFolder)) || !File.Exists(Path.Combine(skillFolder, SkillParser.FileName)))
        {
            PrivateFiles.DeleteDirectory(scratch);
            return new ImportRefused(ImportRefusal.FolderUnreadable, inside is null
                ? "The repository has no SKILL.md at its top. Name the folder inside it that holds the skill."
                : "The repository has no SKILL.md in that folder.");
        }

        ImportSourceNote note = new(ImportSourceKind.Git, checkedAddress, shown, commit, inside, scratch, onlySkill, []);
        return await PreviewOwnedAsync(into, skillFolder, note, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The preview of a folder the engine made; the folder is dropped if anything but a held preview comes of it.</summary>
    private async Task<ImportPreviewResult> PreviewOwnedAsync(ThreadSource into, string folder, ImportSourceNote note, CancellationToken cancellationToken)
    {
        try
        {
            return await PreviewFromAsync(into, folder, note, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            DropScratch(note);
            throw;
        }
    }

    /// <summary>The fixed sentence for a clone's fixed code (section 3). Never git's words, never the address.</summary>
    private static string CloneSentence(string code) => code switch
    {
        CloneCodes.NotHttps or CloneCodes.NeedsCredentials => HttpsOnly,
        CloneCodes.TimedOut => "The repository took longer than a minute to fetch.",
        CloneCodes.TooLarge => "The repository is larger than 64 MiB. Clone it yourself and import the skill's folder.",
        CloneCodes.TooManyEntries => "The repository has more than 10,000 files and folders. Clone it yourself and import the skill's folder.",
        CloneCodes.GitTooOld => "Saffron needs git 2.32 or newer to fetch a repository. Update git, or clone it yourself and import the folder.",
        CloneCodes.Unavailable => "Saffron can't run git, so it can't fetch the repository.",
        _ => "The repository could not be fetched. Check the address, or clone it yourself and import the folder.",
    };

    /// <summary>The import record of a skill in a place, or null when no import wrote it.</summary>
    private async Task<ImportOriginRecord?> OriginOfAsync(ThreadSource place, DefinitionRef skill, CancellationToken cancellationToken)
    {
        // A shipped skill was never imported, and Saffron's own root is no import's target (feature 0019, AC-8).
        if (skill.Origin == AgentOrigin.Saffron || SkillFolderOf(place, skill) is not (string root, string folder))
        {
            return null;
        }

        IReadOnlyList<ImportOriginRecord> origins = await store.ReadImportOriginsAsync(root + Path.DirectorySeparatorChar, cancellationToken).ConfigureAwait(false);
        return origins.FirstOrDefault(origin => origin.Kind == OriginSkill && origin.Target == folder);
    }

    /// <summary>The page's "Where this one came from" (section 4), as the user knows the source.</summary>
    private SkillOrigin OriginShown(ImportOriginRecord origin) => origin.SourceKind switch
    {
        ImportSourceKind.Git => new SkillOrigin(
            SkillSourceKind.Git, Shown(GitAddress.Shown(origin.Source)), origin.SourceFolder is null ? null : Shown(origin.SourceFolder), origin.SourceCommit, CanImportAgain: true),
        ImportSourceKind.File => new SkillOrigin(SkillSourceKind.File, Shown(PickedPath(origin.Source)), null, null, CanImportAgain: true),
        _ => new SkillOrigin(SkillSourceKind.Folder, Shown(PickedPath(origin.Source)), null, null, CanImportAgain: true),
    };

    /// <summary>The plan as the user knows its source: the file or the address, not Saffron's own folder; a package's git folder left out is said.</summary>
    private static Planned WithSource(Planned planned, ImportSourceNote? source)
    {
        if (source is null || source.Scratch is null)
        {
            return planned;
        }

        List<ImportNotice> notices = [.. planned.Notices];
        if (planned.Plan.Skills.Count == 1 && source.LeftOut.Any(path => SkillFolderFiles.IsGitFolder(path[(path.LastIndexOf('/') + 1)..])))
        {
            notices.Add(new ImportNotice(ImportNoticeKind.GitFolderLeftOut, planned.Plan.Skills[0].Name));
        }

        return planned with { Plan = planned.Plan with { From = source.ShownFrom }, Notices = [.. notices] };
    }

    private string NewScratch()
    {
        string imports = Path.Combine(paths.DataDirectory, ImportsFolder);
        PrivateFiles.CreateDirectory(imports);
        string scratch = Path.Combine(imports, Guid.CreateVersion7(time.GetUtcNow()).ToString("N"));
        PrivateFiles.CreateDirectory(scratch);
        return scratch;
    }

    private static void DropScratch(ImportSourceNote? source)
    {
        if (source?.Scratch is not string scratch)
        {
            return;
        }

        try
        {
            PrivateFiles.DeleteDirectory(scratch);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Removed at the next start.
        }
    }

    /// <summary>Removes every package's and clone's folder: none is held across a restart.</summary>
    private void DropEveryScratch()
    {
        try
        {
            PrivateFiles.DeleteDirectory(Path.Combine(paths.DataDirectory, ImportsFolder));
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Tried again at the next start.
        }
    }

    [LoggerMessage(EventId = 1110, Level = LogLevel.Information, Message = "A skill's repository was not fetched for import: {Code}")]
    private static partial void SkillNotFetched(ILogger logger, string code);

    /// <summary>
    /// What an import from a package, a clone or Import again records and shows: the source as recorded (the file's full path,
    /// the address), as shown in the preview, the commit and folder inside a repository, Saffron's own folder it owns, and the
    /// one skill Import again expects.
    /// </summary>
    private sealed record ImportSourceNote(
        ImportSourceKind Kind, string Recorded, string ShownFrom, string? Commit, string? Folder, string? Scratch, string? OnlySkill, IReadOnlyList<string> LeftOut);
}
