using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0011 (slice 3e): a folder with a <c>SKILL.md</c> in it imports as one skill, with its subfolders, through the
/// same preview and import record as the agents' import (feature 0009), within 3a's limits.
/// </summary>
public sealed class SkillImportTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture = new();

    private readonly string _source;

    public SkillImportTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        Directory.CreateDirectory(_fixture.HomeDirectory);
        _source = Path.Combine(_fixture.Root, "downloads", "caveman");
        Write("SKILL.md", "---\nname: caveman\ndescription: Talk less.\nlicense: MIT\n---\n\nFew words. See references/levels.md.\n");
        Write("references/levels.md", "Lite, full, ultra.\n");
        Write("scripts/count.py", "print(1)\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private void Write(string relative, string text)
    {
        string file = Path.Combine(_source, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    [Fact]
    public async Task A_folder_with_a_SKILL_md_previews_as_one_skill_and_writes_nothing()
    {
        await _fixture.StartAsync();

        ImportPreview preview = (await Threads.PreviewImportAsync(new ScratchpadSource(), _source, Token)).ShouldBeOfType<ImportPreview>();

        preview.From.ShouldBe("caveman");
        preview.Agents.ShouldBeEmpty();
        preview.Skills.ShouldBe(["caveman"]);
        preview.SharedSkill.ShouldBeNull();
        Directory.Exists(HomeRoot).ShouldBeFalse();
    }

    [Fact]
    public async Task The_skill_imports_with_its_subfolders_into_the_places_skills_and_its_origin_is_kept()
    {
        await _fixture.StartAsync();
        ImportPreview preview = (await Threads.PreviewImportAsync(new ScratchpadSource(), _source, Token)).ShouldBeOfType<ImportPreview>();

        ImportDone done = (await Threads.ImportAsync(preview.Id, rewrite: false, Token)).ShouldBeOfType<ImportDone>();

        done.Skills.ShouldBe(["caveman"]);
        string skill = Path.Combine(HomeRoot, "skills", "caveman");
        File.ReadAllText(Path.Combine(skill, "references", "levels.md")).ShouldBe("Lite, full, ultra.\n");
        File.ReadAllText(Path.Combine(skill, "scripts", "count.py")).ShouldBe("print(1)\n");
        File.ReadAllText(Path.Combine(skill, "SKILL.md")).ShouldNotContain("license");
        (await Threads.ReadDefinitionAsync(new ScratchpadSource(), new DefinitionRef(DefinitionKind.Skill, "caveman", AgentOrigin.EveryProject), Token))!.Problem.ShouldBeNull();
        File.ReadAllText(Path.Combine(_source, "SKILL.md")).ShouldContain("license: MIT");

        // Importing again finds the skill as one an import wrote and unchanged: it is an update, not a kept file.
        ImportPreview again = (await Threads.PreviewImportAsync(new ScratchpadSource(), _source, Token)).ShouldBeOfType<ImportPreview>();
        again.Skills.ShouldBe(["caveman"]);
        again.Notices.ShouldNotContain(notice => notice.Kind == ImportNoticeKind.KeptNotImported);
    }

    [Fact]
    public async Task The_skills_name_is_its_SKILL_md_name_when_the_folder_is_named_otherwise()
    {
        string renamed = Path.Combine(_fixture.Root, "downloads", "caveman-main");
        Directory.Move(_source, renamed);
        await _fixture.StartAsync();

        ImportPreview preview = (await Threads.PreviewImportAsync(new ScratchpadSource(), renamed, Token)).ShouldBeOfType<ImportPreview>();
        (await Threads.ImportAsync(preview.Id, rewrite: false, Token)).ShouldBeOfType<ImportDone>();

        preview.Skills.ShouldBe(["caveman"]);
        File.Exists(Path.Combine(HomeRoot, "skills", "caveman", "SKILL.md")).ShouldBeTrue();
    }

    [Fact]
    public async Task A_skill_folder_over_the_limits_or_with_a_link_is_refused_with_the_reason()
    {
        for (int index = 0; index < 200; index++)
        {
            Write($"many/f{index}.md", "x");
        }

        await _fixture.StartAsync();

        ImportRefused refused = (await Threads.PreviewImportAsync(new ScratchpadSource(), _source, Token)).ShouldBeOfType<ImportRefused>();

        refused.Reason.ShouldBe(ImportRefusal.FolderUnreadable);
        refused.Detail.ShouldNotBeNull().ShouldContain("200");
        Directory.Exists(HomeRoot).ShouldBeFalse();
    }

    [Fact]
    public async Task A_link_in_the_skill_folder_is_refused()
    {
        File.CreateSymbolicLink(Path.Combine(_source, "references", "secret.md"), Path.Combine(_fixture.Root, "anything"));
        await _fixture.StartAsync();

        ImportRefused refused = (await Threads.PreviewImportAsync(new ScratchpadSource(), _source, Token)).ShouldBeOfType<ImportRefused>();

        refused.Detail.ShouldNotBeNull().ShouldContain("symlink");
    }

    [Fact]
    public async Task A_folder_with_nothing_to_import_names_the_folder_picked_with_the_home_folder_as_a_tilde()
    {
        string empty = Path.Combine(_fixture.HomeDirectory, "code", "billing");
        Directory.CreateDirectory(empty);
        await _fixture.StartAsync();

        ImportRefused refused = (await Threads.PreviewImportAsync(new ScratchpadSource(), empty, Token)).ShouldBeOfType<ImportRefused>();

        refused.Reason.ShouldBe(ImportRefusal.NothingToImport);
        refused.Detail.ShouldBe("~/code/billing");
    }

    [Fact]
    public async Task A_cloned_skills_git_folder_is_left_out_with_a_notice_infosec_3e_M2()
    {
        Write(".git/config", "[core]\n\tfsmonitor = touch owned\n");
        Write(".git/HEAD", "ref: refs/heads/main\n");
        await _fixture.StartAsync();

        ImportPreview preview = (await Threads.PreviewImportAsync(new ScratchpadSource(), _source, Token)).ShouldBeOfType<ImportPreview>();
        (await Threads.ImportAsync(preview.Id, rewrite: false, Token)).ShouldBeOfType<ImportDone>();

        preview.Notices.ShouldContain(new ImportNotice(ImportNoticeKind.GitFolderLeftOut, "caveman"));
        Directory.Exists(Path.Combine(HomeRoot, "skills", "caveman", ".git")).ShouldBeFalse();
        File.Exists(Path.Combine(HomeRoot, "skills", "caveman", "references", "levels.md")).ShouldBeTrue();
    }

    [Fact]
    public async Task Files_under_Saffrons_reserved_names_are_not_imported_infosec_3e_L1()
    {
        Write(".save-0123", "x\n");
        Write("references/.import-0123/y.md", "y\n");
        await _fixture.StartAsync();

        ImportPreview preview = (await Threads.PreviewImportAsync(new ScratchpadSource(), _source, Token)).ShouldBeOfType<ImportPreview>();
        (await Threads.ImportAsync(preview.Id, rewrite: false, Token)).ShouldBeOfType<ImportDone>();

        string skill = Path.Combine(HomeRoot, "skills", "caveman");
        Directory.EnumerateFileSystemEntries(skill, "*", SearchOption.AllDirectories).ShouldNotContain(entry => Path.GetFileName(entry).StartsWith('.'));
    }

    [Fact]
    public async Task A_refusals_detail_from_the_folder_shows_its_hidden_characters_drawn_infosec_3e_L3()
    {
        await _fixture.StartAsync();
        ImportPreview preview = (await Threads.PreviewImportAsync(new ScratchpadSource(), _source, Token)).ShouldBeOfType<ImportPreview>();
        File.CreateSymbolicLink(Path.Combine(_source, "a‮dm.txt"), Path.Combine(_fixture.Root, "anything"));

        ImportFailed failed = (await Threads.ImportAsync(preview.Id, rewrite: false, Token)).ShouldBeOfType<ImportFailed>();
        ImportRefused refused = (await Threads.PreviewImportAsync(new ScratchpadSource(), _source, Token)).ShouldBeOfType<ImportRefused>();

        (failed.Detail, refused.Detail).ShouldBe(("The skill has a symlink, a�dm.txt.", "The skill has a symlink, a�dm.txt."));
    }
}
