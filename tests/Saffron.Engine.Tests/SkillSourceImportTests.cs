using System.IO.Compression;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Git;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0012, sections 1 to 4 (AC-1 to AC-5): a skill from a <c>.zip</c> or <c>.skill</c> package and from a public https
/// Git address goes through the same preview and import as a picked folder; Saffron's own folder for it is removed whatever
/// comes of it; the record names the source the user knows, and Import again previews from it.
/// </summary>
public sealed class SkillSourceImportTests : IAsyncDisposable
{
    private const string Address = "https://github.com/someone/skills";
    private const string Commit = "0123456789abcdef0123456789abcdef01234567";
    private const string SkillText = "---\nname: caveman\ndescription: Talk less.\n---\n\nFew words.\n";
    private const string Marker = "address-marker-6e1f";

    private static readonly DefinitionRef Caveman = new(DefinitionKind.Skill, "caveman", AgentOrigin.EveryProject);

    private readonly EngineFixture _fixture = new();

    public SkillSourceImportTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        Directory.CreateDirectory(_fixture.HomeDirectory);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private static ScratchpadSource Place { get; } = new();

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    private string Imports => Path.Combine(_fixture.Paths.DataDirectory, "imports");

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private string Package(string name, params (string Path, string Text)[] entries)
    {
        string file = Path.Combine(_fixture.HomeDirectory, "Downloads", name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using ZipArchive archive = ZipFile.Open(file, ZipArchiveMode.Create);
        foreach ((string path, string text) in entries)
        {
            using StreamWriter writer = new(archive.CreateEntry(path).Open());
            writer.Write(text);
        }

        return file;
    }

    private string Repository(string inside = "")
    {
        string folder = Path.Combine(_fixture.Root, "remote", inside);
        Directory.CreateDirectory(Path.Combine(folder, "references"));
        File.WriteAllText(Path.Combine(folder, "SKILL.md"), SkillText);
        File.WriteAllText(Path.Combine(folder, "references", "levels.md"), "Lite, full, ultra.\n");
        _fixture.Git.AddRemote(Address, Path.Combine(_fixture.Root, "remote"), Commit);
        return folder;
    }

    private bool NoScratchLeft => !Directory.Exists(Imports) || !Directory.EnumerateFileSystemEntries(Imports).Any();

    [Fact]
    public async Task A_package_previews_from_its_file_and_imports_its_one_top_folder()
    {
        string file = Package("caveman.skill", ("caveman/SKILL.md", SkillText), ("caveman/references/levels.md", "Lite.\n"));
        await _fixture.StartAsync();

        ImportPreview preview = (await Threads.PreviewSkillPackageImportAsync(Place, file, Token)).ShouldBeOfType<ImportPreview>();
        preview.From.ShouldBe("~/Downloads/caveman.skill");
        preview.Skills.ShouldBe(["caveman"]);
        Directory.Exists(HomeRoot).ShouldBeFalse();

        (await Threads.ImportAsync(preview.Id, rewrite: false, Token)).ShouldBeOfType<ImportDone>().Skills.ShouldBe(["caveman"]);

        File.ReadAllText(Path.Combine(HomeRoot, "skills", "caveman", "references", "levels.md")).ShouldBe("Lite.\n");
        NoScratchLeft.ShouldBeTrue();
    }

    [Fact]
    public async Task A_package_with_a_path_that_leaves_it_is_refused_and_leaves_nothing()
    {
        string file = Package("evil.zip", ("SKILL.md", SkillText), ("../escape.md", "x\n"));
        await _fixture.StartAsync();

        ImportRefused refused = (await Threads.PreviewSkillPackageImportAsync(Place, file, Token)).ShouldBeOfType<ImportRefused>();

        refused.Reason.ShouldBe(ImportRefusal.FolderUnreadable);
        refused.Detail.ShouldNotBeNull().ShouldContain("won't write");
        NoScratchLeft.ShouldBeTrue();
        File.Exists(Path.Combine(_fixture.Paths.DataDirectory, "imports", "escape.md")).ShouldBeFalse();
    }

    [Fact]
    public async Task A_packages_git_folder_is_left_out_and_said()
    {
        string file = Package("caveman.zip", ("SKILL.md", SkillText), (".git/config", "[core]\n\tfsmonitor = touch /tmp/x\n"));
        await _fixture.StartAsync();

        ImportPreview preview = (await Threads.PreviewSkillPackageImportAsync(Place, file, Token)).ShouldBeOfType<ImportPreview>();

        preview.Notices.ShouldContain(new ImportNotice(ImportNoticeKind.GitFolderLeftOut, "caveman"));
    }

    [Fact]
    public async Task A_dropped_preview_takes_its_folder_with_it()
    {
        string file = Package("caveman.zip", ("SKILL.md", SkillText));
        await _fixture.StartAsync();
        (await Threads.PreviewSkillPackageImportAsync(Place, file, Token)).ShouldBeOfType<ImportPreview>();
        Directory.EnumerateDirectories(Imports).Count().ShouldBe(1);

        // A new preview for the place drops the one before it.
        (await Threads.PreviewSkillPackageImportAsync(Place, file, Token)).ShouldBeOfType<ImportPreview>();

        Directory.EnumerateDirectories(Imports).Count().ShouldBe(1);
    }

    [Fact]
    public async Task A_package_preview_let_go_without_importing_takes_its_folder_with_it()
    {
        // Review 0001, 3e step 2 m-1 (and 3c m-1): Cancel, Close or Pick another lets the preview go at once.
        string file = Package("caveman.zip", ("SKILL.md", SkillText));
        await _fixture.StartAsync();
        ImportPreview preview = (await Threads.PreviewSkillPackageImportAsync(Place, file, Token)).ShouldBeOfType<ImportPreview>();

        await Threads.DiscardImportAsync(preview.Id, Token);

        NoScratchLeft.ShouldBeTrue();
        (await Threads.ImportAsync(preview.Id, rewrite: false, Token)).ShouldBe(new ImportFailed(ImportRefusal.PreviewExpired));
    }

    [Fact]
    public async Task A_clone_preview_let_go_without_importing_takes_its_folder_with_it()
    {
        Repository();
        await _fixture.StartAsync();
        ImportPreview preview = (await Threads.PreviewSkillGitImportAsync(Place, Address, null, Token)).ShouldBeOfType<ImportPreview>();

        await Threads.DiscardImportAsync(preview.Id, Token);

        NoScratchLeft.ShouldBeTrue();
    }

    [Fact]
    public async Task A_folder_left_by_a_stopped_app_is_removed_at_start()
    {
        Directory.CreateDirectory(Path.Combine(Imports, "left", "skill"));

        await _fixture.StartAsync();

        NoScratchLeft.ShouldBeTrue();
    }

    [Fact]
    public async Task A_Git_address_is_cloned_and_its_folder_imported_with_the_commit_recorded()
    {
        Repository(Path.Combine("skills", "caveman"));
        await _fixture.StartAsync();

        ImportPreview preview = (await Threads.PreviewSkillGitImportAsync(Place, Address, "skills/caveman", Token)).ShouldBeOfType<ImportPreview>();
        preview.From.ShouldBe("github.com/someone/skills · skills/caveman");
        (await Threads.ImportAsync(preview.Id, rewrite: false, Token)).ShouldBeOfType<ImportDone>();

        SkillOrigin origin = (await Threads.ReadSkillAsync(Place, Caveman, Token)).ShouldNotBeNull().Origin.ShouldNotBeNull();
        origin.ShouldBe(new SkillOrigin(SkillSourceKind.Git, "github.com/someone/skills", "skills/caveman", Commit, CanImportAgain: true));
        NoScratchLeft.ShouldBeTrue();
    }

    /// <summary>Review 0001, 3e step 2 m-5: a clone cancelled while it fetches leaves no folder behind.</summary>
    [Fact]
    public async Task A_clone_cancelled_while_it_fetches_leaves_nothing()
    {
        Repository();
        _fixture.Git.CloneHold = new TaskCompletionSource().Task;
        await _fixture.StartAsync();
        using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);

        Task<ImportPreviewResult> preview = Threads.PreviewSkillGitImportAsync(Place, Address, null, cancel.Token);

        // The clone has written its folder and is fetching on: a folder is there to be left behind.
        await _fixture.Git.CloneHeld.Task.WaitAsync(Patience.Limit, Token);
        Directory.EnumerateFileSystemEntries(Imports, "*", SearchOption.AllDirectories).ShouldContain(entry => entry.EndsWith("SKILL.md", StringComparison.Ordinal));
        await cancel.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => preview);
        NoScratchLeft.ShouldBeTrue();
    }

    [Theory]
    [InlineData("git@github.com:someone/skills.git")]
    [InlineData("file:///tmp/skills")]
    [InlineData("https://user:secret@github.com/someone/skills")]
    [InlineData("/home/someone/skills")]
    public async Task An_address_that_is_not_public_https_is_refused_before_any_clone(string address)
    {
        await _fixture.StartAsync();

        ImportRefused refused = (await Threads.PreviewSkillGitImportAsync(Place, address, null, Token)).ShouldBeOfType<ImportRefused>();

        refused.Detail.ShouldBe("Saffron imports from public https addresses only. Clone it yourself and import the folder.");
        _fixture.Git.Cloned.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_repository_that_wants_a_credential_says_https_only_and_leaves_nothing()
    {
        _fixture.Git.CloneFailure = CloneCodes.NeedsCredentials;
        await _fixture.StartAsync();

        ImportRefused refused = (await Threads.PreviewSkillGitImportAsync(Place, Address, null, Token)).ShouldBeOfType<ImportRefused>();

        refused.Detail.ShouldBe("Saffron imports from public https addresses only. Clone it yourself and import the folder.");
        NoScratchLeft.ShouldBeTrue();
    }

    /// <summary>Infosec 3e step 2, L-5: a pipe chosen as the package is refused before it is opened; opening it would wait for good.</summary>
    [Fact]
    public async Task A_pipe_chosen_as_a_package_is_refused_without_being_opened()
    {
        string pipe = Path.Combine(_fixture.HomeDirectory, "caveman.zip");
        using (System.Diagnostics.Process made = System.Diagnostics.Process.Start("mkfifo", [pipe]))
        {
            await made.WaitForExitAsync(Token);
            made.ExitCode.ShouldBe(0);
        }

        _fixture.Files.NotRegular(pipe);
        await _fixture.StartAsync();

        Task<ImportPreviewResult> preview = Threads.PreviewSkillPackageImportAsync(Place, pipe, Token);
        try
        {
            ImportRefused refused = (await preview.WaitAsync(TimeSpan.FromSeconds(10), Token)).ShouldBeOfType<ImportRefused>();
            refused.Detail.ShouldBe("The package isn't a plain file.");
            NoScratchLeft.ShouldBeTrue();
        }
        finally
        {
            if (!preview.IsCompleted)
            {
                // The old open is waiting for a writer: one comes and goes, so the test's thread is not left behind.
                await using FileStream writer = new(pipe, FileMode.Open, FileAccess.Write);
            }
        }
    }

    /// <summary>Infosec 3e step 2, M-1 and L-1: a git too old to clone safely, and a repository of too many files, each say so in a sentence of their own.</summary>
    [Theory]
    [InlineData(CloneCodes.GitTooOld, "Saffron needs git 2.32 or newer to fetch a repository. Update git, or clone it yourself and import the folder.")]
    [InlineData(CloneCodes.TooManyEntries, "The repository has more than 10,000 files and folders. Clone it yourself and import the skill's folder.")]
    public async Task A_clone_refused_by_git_version_or_entry_count_says_why_and_leaves_nothing(string code, string sentence)
    {
        _fixture.Git.CloneFailure = code;
        await _fixture.StartAsync();

        ImportRefused refused = (await Threads.PreviewSkillGitImportAsync(Place, Address, null, Token)).ShouldBeOfType<ImportRefused>();

        refused.Detail.ShouldBe(sentence);
        NoScratchLeft.ShouldBeTrue();
    }

    [Fact]
    public async Task A_folder_inside_the_repository_that_leaves_it_is_refused_before_any_clone()
    {
        Repository();
        await _fixture.StartAsync();

        (await Threads.PreviewSkillGitImportAsync(Place, Address, "../outside", Token)).ShouldBeOfType<ImportRefused>();

        _fixture.Git.Cloned.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_repository_with_no_SKILL_md_where_named_says_so()
    {
        Repository(Path.Combine("skills", "caveman"));
        await _fixture.StartAsync();

        ImportRefused refused = (await Threads.PreviewSkillGitImportAsync(Place, Address, null, Token)).ShouldBeOfType<ImportRefused>();

        refused.Detail.ShouldNotBeNull().ShouldContain("no SKILL.md");
        NoScratchLeft.ShouldBeTrue();
    }

    [Fact]
    public async Task Import_again_from_a_repository_updates_an_unchanged_skill()
    {
        string remote = Repository();
        await _fixture.StartAsync();
        await Threads.ImportAsync(((ImportPreview)await Threads.PreviewSkillGitImportAsync(Place, Address, null, Token)).Id, rewrite: false, Token);
        File.WriteAllText(Path.Combine(remote, "references", "levels.md"), "Lite only.\n");

        ImportPreview again = (await Threads.PreviewImportAgainAsync(Place, Caveman, Token)).ShouldBeOfType<ImportPreview>();
        (await Threads.ImportAsync(again.Id, rewrite: false, Token)).ShouldBeOfType<ImportDone>();

        _fixture.Git.Cloned.ShouldBe([Address, Address]);
        File.ReadAllText(Path.Combine(HomeRoot, "skills", "caveman", "references", "levels.md")).ShouldBe("Lite only.\n");
    }

    [Fact]
    public async Task Import_again_keeps_a_skill_changed_here()
    {
        Repository();
        await _fixture.StartAsync();
        await Threads.ImportAsync(((ImportPreview)await Threads.PreviewSkillGitImportAsync(Place, Address, null, Token)).Id, rewrite: false, Token);
        File.WriteAllText(Path.Combine(HomeRoot, "skills", "caveman", "references", "levels.md"), "Mine.\n");

        ImportPreview again = (await Threads.PreviewImportAgainAsync(Place, Caveman, Token)).ShouldBeOfType<ImportPreview>();

        again.Skills.ShouldBeEmpty();
        again.Notices.ShouldContain(new ImportNotice(ImportNoticeKind.KeptChanged, "caveman"));
    }

    [Fact]
    public async Task Import_again_from_a_package_updates_an_unchanged_skill()
    {
        string file = Package("caveman.skill", ("caveman/SKILL.md", SkillText), ("caveman/references/levels.md", "Lite.\n"));
        await _fixture.StartAsync();
        await Threads.ImportAsync(((ImportPreview)await Threads.PreviewSkillPackageImportAsync(Place, file, Token)).Id, rewrite: false, Token);
        File.Delete(file);
        Package("caveman.skill", ("caveman/SKILL.md", SkillText), ("caveman/references/levels.md", "Lite only.\n"));

        ImportPreview again = (await Threads.PreviewImportAgainAsync(Place, Caveman, Token)).ShouldBeOfType<ImportPreview>();
        (await Threads.ImportAsync(again.Id, rewrite: false, Token)).ShouldBeOfType<ImportDone>();

        File.ReadAllText(Path.Combine(HomeRoot, "skills", "caveman", "references", "levels.md")).ShouldBe("Lite only.\n");
    }

    [Fact]
    public async Task Import_again_from_a_picked_folder_named_otherwise_than_its_skill_updates_it()
    {
        // A download named caveman-main holds the skill caveman (feature 0011): its name is its SKILL.md's.
        string folder = Path.Combine(_fixture.HomeDirectory, "Downloads", "caveman-main");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "SKILL.md"), SkillText);
        await _fixture.StartAsync();
        await Threads.ImportAsync(((ImportPreview)await Threads.PreviewImportAsync(Place, folder, Token)).Id, rewrite: false, Token);
        File.WriteAllText(Path.Combine(folder, "SKILL.md"), SkillText + "More.\n");

        ImportPreview again = (await Threads.PreviewImportAgainAsync(Place, Caveman, Token)).ShouldBeOfType<ImportPreview>();
        (await Threads.ImportAsync(again.Id, rewrite: false, Token)).ShouldBeOfType<ImportDone>();

        File.ReadAllText(Path.Combine(HomeRoot, "skills", "caveman", "SKILL.md")).ShouldContain("More.");
    }

    [Fact]
    public async Task A_skill_made_here_has_no_origin_and_no_import_again()
    {
        Directory.CreateDirectory(Path.Combine(HomeRoot, "skills", "caveman"));
        File.WriteAllText(Path.Combine(HomeRoot, "skills", "caveman", "SKILL.md"), SkillText);
        await _fixture.StartAsync();

        (await Threads.ReadSkillAsync(Place, Caveman, Token)).ShouldNotBeNull().Origin.ShouldBeNull();
        (await Threads.PreviewImportAgainAsync(Place, Caveman, Token)).ShouldBeOfType<ImportRefused>();
    }

    [Fact]
    public async Task Nothing_of_the_address_reaches_a_log()
    {
        string address = "https://example.org/" + Marker;
        _fixture.Git.AddRemote(address, Path.Combine(_fixture.Root, "nowhere"), Commit);
        _fixture.Git.CloneFailure = CloneCodes.Failed;
        await _fixture.StartAsync();
        await Threads.PreviewSkillGitImportAsync(Place, address, null, Token);
        await _fixture.Engine.StopAsync(Token);

        foreach (string file in Directory.EnumerateFiles(_fixture.LogDirectory))
        {
            string log = await File.ReadAllTextAsync(file, Token);
            log.ShouldNotContain(Marker);
            log.ShouldContain("clone_failed");
        }
    }
}
