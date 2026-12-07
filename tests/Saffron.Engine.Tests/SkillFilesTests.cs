using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0011 (slice 3e): a skill's files against the engine: listed with their subfolders, each text file opened and
/// saved into its own file inside the skill's folder only, a file added, a new skill, and a skill folder imported.
/// </summary>
public sealed class SkillFilesTests : IAsyncDisposable
{
    private const string SkillText = "---\nname: caveman\ndescription: Talk less.\n---\n\nFew words.\n";

    private readonly EngineFixture _fixture = new();

    public SkillFilesTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        Directory.CreateDirectory(_fixture.HomeDirectory);
        Write("skills/caveman/SKILL.md", SkillText);
        Write("skills/caveman/SOURCE.md", "Where it came from.\n");
        Write("skills/caveman/references/levels.md", "Lite, full, ultra.\n");
        Write("agents/developer.md", "---\nname: developer\ndescription: Builds it.\nskills: [caveman]\n---\n\nBuild it.\n");
        Write("agents/reviewer.md", "---\nname: reviewer\ndescription: Reviews it.\n---\n\nReview it.\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    private string SkillFolder => Path.Combine(HomeRoot, "skills", "caveman");

    private static readonly ThreadSource Place = new ScratchpadSource();

    private static readonly DefinitionRef Caveman = new(DefinitionKind.Skill, "caveman", AgentOrigin.EveryProject);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private void Write(string relative, string text) => WriteBytes(relative, System.Text.Encoding.UTF8.GetBytes(text));

    private void WriteBytes(string relative, byte[] bytes)
    {
        string file = Path.Combine(HomeRoot, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, bytes);
    }

    private string Read(string relative) => File.ReadAllText(Path.Combine(HomeRoot, relative.Replace('/', Path.DirectorySeparatorChar)));

    [Fact]
    public async Task A_skill_lists_its_files_with_their_subfolders_SKILL_md_first_and_the_agents_that_carry_it()
    {
        await _fixture.StartAsync();

        SkillFolder folder = (await Threads.ReadSkillAsync(Place, Caveman, Token)).ShouldNotBeNull();

        folder.ShownPath.ShouldBe($"~/{AppIdentity.GlobalFolderName}/skills/caveman/");
        folder.Files.ShouldBe([
            new SkillFileRow("SKILL.md", SkillFileKind.Text),
            new SkillFileRow("SOURCE.md", SkillFileKind.Text),
            new SkillFileRow("references/levels.md", SkillFileKind.Text)]);
        folder.CarriedBy.ShouldBe(["developer"]);
    }

    [Fact]
    public async Task A_binary_an_oversized_or_a_linked_file_is_listed_as_such_and_never_opens()
    {
        WriteBytes("skills/caveman/scripts/logo.png", [0x89, 0x50, 0x4E, 0x47, 0x00, 0x1A]);
        Write("skills/caveman/references/huge.md", new string('a', (256 * 1024) + 1));
        string outside = Path.Combine(_fixture.Root, "secret.txt");
        File.WriteAllText(outside, "secret\n");
        File.CreateSymbolicLink(Path.Combine(SkillFolder, "linked.md"), outside);
        await _fixture.StartAsync();

        SkillFolder folder = (await Threads.ReadSkillAsync(Place, Caveman, Token)).ShouldNotBeNull();

        folder.Files.ShouldContain(new SkillFileRow("scripts/logo.png", SkillFileKind.Binary));
        folder.Files.ShouldContain(new SkillFileRow("references/huge.md", SkillFileKind.TooLarge));
        folder.Files.ShouldContain(new SkillFileRow("linked.md", SkillFileKind.Unreadable));
        (await Threads.ReadSkillFileAsync(Place, Caveman, "scripts/logo.png", Token)).ShouldBeNull();
        (await Threads.ReadSkillFileAsync(Place, Caveman, "references/huge.md", Token)).ShouldBeNull();
        (await Threads.ReadSkillFileAsync(Place, Caveman, "linked.md", Token)).ShouldBeNull();
    }

    [Fact]
    public async Task A_file_in_a_subfolder_opens_as_its_text_with_its_path()
    {
        await _fixture.StartAsync();

        DefinitionDocument document = (await Threads.ReadSkillFileAsync(Place, Caveman, "references/levels.md", Token)).ShouldNotBeNull();

        document.Text.ShouldBe("Lite, full, ultra.\n");
        document.File.ShouldBe("references/levels.md");
        document.ShownPath.ShouldBe($"~/{AppIdentity.GlobalFolderName}/skills/caveman/references/levels.md");
        document.Problem.ShouldBeNull();
    }

    [Theory]
    [InlineData("../developer.md")]
    [InlineData("references/../../../agents/developer.md")]
    [InlineData("/etc/passwd")]
    [InlineData("references\\levels.md")]
    [InlineData("references//levels.md")]
    [InlineData("./SOURCE.md")]
    [InlineData("SOURCE‮.md")]
    [InlineData(".save-1234")]
    [InlineData("")]
    public async Task A_path_that_could_leave_the_skill_or_hides_a_character_is_never_read_or_written(string path)
    {
        await _fixture.StartAsync();
        string before = Read("agents/developer.md");

        (await Threads.ReadSkillFileAsync(Place, Caveman, path, Token)).ShouldBeNull();
        (await Threads.SaveSkillFileAsync(Place, Caveman, path, "overwritten\n", "any", Token)).ShouldBeOfType<DefinitionNotSaved>();
        (await Threads.AddSkillFileAsync(Place, Caveman, path, Token)).ShouldBeOfType<DefinitionNotSaved>();

        Read("agents/developer.md").ShouldBe(before);
        Directory.EnumerateFileSystemEntries(_fixture.HomeDirectory, "*", SearchOption.AllDirectories)
            .ShouldNotContain(entry => File.Exists(entry) && File.ReadAllText(entry) == "overwritten\n");
    }

    [Fact]
    public async Task A_file_saves_into_its_own_file_only_and_never_over_a_change_on_disk()
    {
        await _fixture.StartAsync();
        DefinitionDocument document = (await Threads.ReadSkillFileAsync(Place, Caveman, "references/levels.md", Token))!;

        DefinitionSaved saved = (await Threads.SaveSkillFileAsync(Place, Caveman, "references/levels.md", "Lite and full.\n", document.Version, Token)).ShouldBeOfType<DefinitionSaved>();

        Read("skills/caveman/references/levels.md").ShouldBe("Lite and full.\n");
        Read("skills/caveman/SOURCE.md").ShouldBe("Where it came from.\n");
        Directory.EnumerateFileSystemEntries(SkillFolder, ".save-*", SearchOption.AllDirectories).ShouldBeEmpty();
        DefinitionNotSaved stale = (await Threads.SaveSkillFileAsync(Place, Caveman, "references/levels.md", "Again.\n", document.Version, Token)).ShouldBeOfType<DefinitionNotSaved>();
        stale.Reason.ShouldBe(DefinitionSaveRefusal.ChangedOnDisk);
        (await Threads.SaveSkillFileAsync(Place, Caveman, "references/levels.md", "Again.\n", saved.Version, Token)).ShouldBeOfType<DefinitionSaved>();
    }

    [Fact]
    public async Task SKILL_md_saves_only_when_it_loads()
    {
        await _fixture.StartAsync();
        DefinitionDocument document = (await Threads.ReadSkillFileAsync(Place, Caveman, "SKILL.md", Token))!;

        DefinitionNotSaved refused = (await Threads.SaveSkillFileAsync(Place, Caveman, "SKILL.md", "---\nname: other\ndescription: x\n---\n", document.Version, Token)).ShouldBeOfType<DefinitionNotSaved>();

        refused.Reason.ShouldBe(DefinitionSaveRefusal.Problem);
        refused.Line.ShouldNotBeNull();
        Read("skills/caveman/SKILL.md").ShouldBe(SkillText);
    }

    [Fact]
    public async Task A_save_through_a_linked_subfolder_is_refused()
    {
        string outside = Path.Combine(_fixture.Root, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "notes.md"), "Mine.\n");
        Directory.CreateSymbolicLink(Path.Combine(SkillFolder, "linked"), outside);
        await _fixture.StartAsync();

        (await Threads.ReadSkillFileAsync(Place, Caveman, "linked/notes.md", Token)).ShouldBeNull();
        DefinitionNotSaved refused = (await Threads.SaveSkillFileAsync(Place, Caveman, "linked/notes.md", "Theirs.\n", "any", Token)).ShouldBeOfType<DefinitionNotSaved>();

        refused.Reason.ShouldBe(DefinitionSaveRefusal.Unwritable);
        File.ReadAllText(Path.Combine(outside, "notes.md")).ShouldBe("Mine.\n");
        (await Threads.AddSkillFileAsync(Place, Caveman, "linked/new.md", Token)).ShouldBeOfType<DefinitionNotSaved>();
        File.Exists(Path.Combine(outside, "new.md")).ShouldBeFalse();
    }

    [Fact]
    public async Task A_save_that_takes_the_skill_past_its_size_limit_is_refused()
    {
        for (int index = 0; index < 16; index++)
        {
            Write($"skills/caveman/data/part{index}.md", new string('b', 250 * 1024));
        }

        await _fixture.StartAsync();
        DefinitionDocument document = (await Threads.ReadSkillFileAsync(Place, Caveman, "SOURCE.md", Token))!;

        DefinitionNotSaved refused = (await Threads.SaveSkillFileAsync(Place, Caveman, "SOURCE.md", new string('c', 200 * 1024), document.Version, Token)).ShouldBeOfType<DefinitionNotSaved>();

        refused.Reason.ShouldBe(DefinitionSaveRefusal.Problem);
        refused.Detail.ShouldNotBeNull().ShouldContain("4 MiB");
        Read("skills/caveman/SOURCE.md").ShouldBe("Where it came from.\n");
    }

    [Fact]
    public async Task A_file_is_added_empty_with_its_folders_and_an_existing_one_is_never_replaced()
    {
        await _fixture.StartAsync();

        (await Threads.AddSkillFileAsync(Place, Caveman, "scripts/run.sh", Token)).ShouldBeOfType<DefinitionSaved>();

        Read("skills/caveman/scripts/run.sh").ShouldBeEmpty();
        (await Threads.ReadSkillAsync(Place, Caveman, Token))!.Files.ShouldContain(new SkillFileRow("scripts/run.sh", SkillFileKind.Text));
        (await Threads.AddSkillFileAsync(Place, Caveman, "SOURCE.md", Token)).ShouldBeOfType<DefinitionNotSaved>().Reason.ShouldBe(DefinitionSaveRefusal.NameTaken);
        Read("skills/caveman/SOURCE.md").ShouldBe("Where it came from.\n");
    }

    [Fact]
    public async Task A_file_past_the_skills_file_count_or_depth_is_not_added()
    {
        for (int index = 0; index < 197; index++)
        {
            Write($"skills/caveman/many/f{index}.md", "x");
        }

        await _fixture.StartAsync();

        (await Threads.AddSkillFileAsync(Place, Caveman, "one-too-many.md", Token)).ShouldBeOfType<DefinitionNotSaved>().Detail.ShouldNotBeNull().ShouldContain("200");
        (await Threads.AddSkillFileAsync(Place, Caveman, "a/b/c/d/e/f/g/h/i/deep.md", Token)).ShouldBeOfType<DefinitionNotSaved>();
        File.Exists(Path.Combine(SkillFolder, "one-too-many.md")).ShouldBeFalse();
    }

    [Fact]
    public async Task A_new_skill_is_made_from_a_template_with_the_next_free_name_and_loads()
    {
        await _fixture.StartAsync();

        DefinitionSaved first = (await Threads.NewSkillAsync(Place, Token)).ShouldBeOfType<DefinitionSaved>();
        DefinitionSaved second = (await Threads.NewSkillAsync(Place, Token)).ShouldBeOfType<DefinitionSaved>();

        first.Ref.ShouldBe(new DefinitionRef(DefinitionKind.Skill, "new-skill", AgentOrigin.EveryProject));
        second.Ref.Name.ShouldBe("new-skill-2");
        Read("skills/new-skill/SKILL.md").ShouldStartWith("---\nname: new-skill\n");
        (await Threads.ReadDefinitionAsync(Place, first.Ref, Token))!.Problem.ShouldBeNull();
        (await Threads.ListDefinitionsAsync(Place, Token)).Skills.Select(row => row.Ref.Name).ShouldBe(["caveman", "new-skill", "new-skill-2"]);
    }

    [Fact]
    public async Task A_new_agent_still_offers_the_agent_template()
    {
        await _fixture.StartAsync();

        (await Threads.NewAgentAsync(Place, Token)).ShouldBeOfType<DefinitionSaved>().Ref.Kind.ShouldBe(DefinitionKind.Agent);
    }
}
