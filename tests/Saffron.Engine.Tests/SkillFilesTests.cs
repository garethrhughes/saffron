using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Definitions;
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
        Write("agents/developer.md", "---\nname: developer\ndescription: Builds it.\ntools: [Read]\nskills: [caveman]\n---\n\nBuild it.\n");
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

    /// <summary>An add that made one folder too many would leave a skill that no longer loads.</summary>
    [Fact]
    public async Task An_added_files_new_folders_count_towards_the_most_a_skill_has()
    {
        for (int index = 0; index < DefinitionStore.MaxSkillFolders - 2; index++)
        {
            Directory.CreateDirectory(Path.Combine(SkillFolder, "empty" + index));
        }

        await _fixture.StartAsync();

        DefinitionNotSaved refused = (await Threads.AddSkillFileAsync(Place, Caveman, "one/two/new.md", Token)).ShouldBeOfType<DefinitionNotSaved>();

        (refused.Reason, refused.Detail).ShouldBe((DefinitionSaveRefusal.Problem, "A skill has at most 200 folders."));
        Directory.Exists(Path.Combine(SkillFolder, "one")).ShouldBeFalse();
        (await Threads.AddSkillFileAsync(Place, Caveman, "one/new.md", Token)).ShouldBeOfType<DefinitionSaved>();
        (await Threads.AddSkillFileAsync(Place, Caveman, "one/another.md", Token)).ShouldBeOfType<DefinitionSaved>();
        (await Threads.AddSkillFileAsync(Place, Caveman, "two/new.md", Token)).ShouldBeOfType<DefinitionNotSaved>();
    }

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
        folder.Files.ShouldContain(new SkillFileRow("linked.md", SkillFileKind.Unreadable, SkillFileUnreadableReason.Link));
        (await Threads.ReadSkillFileAsync(Place, Caveman, "scripts/logo.png", Token)).ShouldBeNull();
        (await Threads.ReadSkillFileAsync(Place, Caveman, "references/huge.md", Token)).ShouldBeNull();
        (await Threads.ReadSkillFileAsync(Place, Caveman, "linked.md", Token)).ShouldBeNull();
    }

    [Theory]
    [InlineData("notes.")]
    [InlineData("notes ")]
    [InlineData("a:b.md")]
    [InlineData("refs./levels.md")]
    public async Task A_file_whose_name_Saffron_never_opens_is_listed_as_unreadable_review_0001_3e_m1(string relative)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows cannot make these names.");
        Write("skills/caveman/" + relative, "Text.\n");
        await _fixture.StartAsync();

        SkillFolder folder = (await Threads.ReadSkillAsync(Place, Caveman, Token)).ShouldNotBeNull();

        folder.Files.ShouldContain(new SkillFileRow(relative, SkillFileKind.Unreadable, SkillFileUnreadableReason.Name));
    }

    [Fact]
    public async Task A_folder_swapped_for_a_link_while_the_skill_is_listed_never_reads_the_file_outside_infosec_0015_L1()
    {
        Write("skills/caveman/d/f.md", "In the skill.\n");
        string outside = Path.Combine(_fixture.Root, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllBytes(Path.Combine(outside, "f.md"), [0, 1, 2]);
        await _fixture.StartAsync();
        string target = Path.Combine(SkillFolder, "d", "f.md");
        bool swapped = false;
        _fixture.Files.Looking = path =>
        {
            // Between the listing and the read of d/f.md, a command puts a link to the user's files where d was.
            if (path == target && !swapped)
            {
                Directory.Move(Path.Combine(SkillFolder, "d"), Path.Combine(SkillFolder, "d-old"));
                Directory.CreateSymbolicLink(Path.Combine(SkillFolder, "d"), outside);
                swapped = true;
            }
        };

        SkillFolder folder = (await Threads.ReadSkillAsync(Place, Caveman, Token)).ShouldNotBeNull();

        swapped.ShouldBeTrue();
        folder.Files.Single(row => row.Path == "d/f.md").ShouldBe(new SkillFileRow("d/f.md", SkillFileKind.Unreadable, SkillFileUnreadableReason.CannotRead));
    }

    /// <summary>Re-review of feature 0015, Minor 1: a subfolder swapped for a link after its parent was listed is not entered.</summary>
    [Fact]
    public async Task A_subfolder_swapped_for_a_link_before_it_is_entered_is_listed_as_a_link_and_not_entered()
    {
        Write("skills/caveman/d/f.md", "In the skill.\n");
        Write("skills/caveman/e.md", "After d, in the skill's own folder.\n");
        string outside = Path.Combine(_fixture.Root, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "secret.md"), "Mine.\n");
        await _fixture.StartAsync();

        // e.md sorts after d, so it is read once d was seen as a folder and before d is entered.
        string first = Path.Combine(SkillFolder, "e.md");
        bool swapped = false;
        _fixture.Files.Looking = path =>
        {
            // The parent's files are read before d is entered: a command puts a link to the user's files where d was.
            if (path == first && !swapped)
            {
                Directory.Move(Path.Combine(SkillFolder, "d"), Path.Combine(SkillFolder, "d-old"));
                Directory.CreateSymbolicLink(Path.Combine(SkillFolder, "d"), outside);
                swapped = true;
            }
        };

        SkillFolder folder = (await Threads.ReadSkillAsync(Place, Caveman, Token)).ShouldNotBeNull();

        swapped.ShouldBeTrue();
        folder.Files.ShouldContain(new SkillFileRow("d", SkillFileKind.Unreadable, SkillFileUnreadableReason.Link));
        folder.Files.Where(row => row.Path.StartsWith("d/", StringComparison.Ordinal)).ShouldBeEmpty();
    }

    /// <summary>DQ-138: a pipe is listed with the one reason that applies, that it is not a regular file.</summary>
    [Fact]
    public async Task A_pipe_in_a_skill_is_listed_as_not_a_regular_file()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "mkfifo is Linux here.");
        string pipe = Path.Combine(SkillFolder, "pipe.md");
        using (System.Diagnostics.Process fifo = System.Diagnostics.Process.Start("mkfifo", [pipe]))
        {
            await fifo.WaitForExitAsync(Token);
        }

        _fixture.Files.NotRegular(pipe);
        await _fixture.StartAsync();

        SkillFolder folder = (await Threads.ReadSkillAsync(Place, Caveman, Token)).ShouldNotBeNull();

        folder.Files.ShouldContain(new SkillFileRow("pipe.md", SkillFileKind.Unreadable, SkillFileUnreadableReason.NotRegularFile));
    }

    /// <summary>DQ-138: a regular file whose bytes cannot be read says so, not any other reason.</summary>
    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    public async Task A_file_that_cannot_be_read_is_listed_as_such()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "File modes are Unix only.");
        Write("skills/caveman/closed.md", "Text.\n");
        string closed = Path.Combine(SkillFolder, "closed.md");
        File.SetUnixFileMode(closed, UnixFileMode.None);
        try
        {
            await _fixture.StartAsync();

            SkillFolder folder = (await Threads.ReadSkillAsync(Place, Caveman, Token)).ShouldNotBeNull();

            folder.Files.ShouldContain(new SkillFileRow("closed.md", SkillFileKind.Unreadable, SkillFileUnreadableReason.CannotRead));
        }
        finally
        {
            File.SetUnixFileMode(closed, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    public async Task A_subfolder_that_cannot_be_read_is_listed_as_unreadable_and_the_rest_of_the_skill_still_shows_review_0001_3e_m2()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "File modes are Unix only.");
        string locked = Path.Combine(SkillFolder, "locked");
        Directory.CreateDirectory(locked);
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            await _fixture.StartAsync();

            SkillFolder folder = (await Threads.ReadSkillAsync(Place, Caveman, Token)).ShouldNotBeNull();

            folder.Files.ShouldBe([
                new SkillFileRow("SKILL.md", SkillFileKind.Text),
                new SkillFileRow("SOURCE.md", SkillFileKind.Text),
                new SkillFileRow("locked", SkillFileKind.Unreadable, SkillFileUnreadableReason.FolderUnreadable),
                new SkillFileRow("references/levels.md", SkillFileKind.Text)]);

            // The developer names it, but cannot be given a skill with a folder Saffron cannot read: its own row has the
            // problem, so it is not listed as carrying it (an agent is never given part of a skill).
            folder.CarriedBy.ShouldBeEmpty();
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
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
    [InlineData("SKILL.md.")]
    [InlineData("SKILL.md ")]
    [InlineData("SKILL.md:x")]
    [InlineData("references/.git/config")]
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

    [Theory]
    [InlineData("SKILL.md/notes.md", "SKILL.md")]
    [InlineData("references/levels.md/more/notes.md", "references/levels.md")]
    public async Task A_file_added_under_a_file_says_that_part_is_a_file_not_a_folder_review_0001_3e_n7(string path, string file)
    {
        await _fixture.StartAsync();

        DefinitionNotSaved refused = (await Threads.AddSkillFileAsync(Place, Caveman, path, Token)).ShouldBeOfType<DefinitionNotSaved>();

        (refused.Reason, refused.Detail).ShouldBe((DefinitionSaveRefusal.Problem, $"{file} is a file, not a folder."));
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

    [Fact]
    public async Task A_folder_swapped_for_a_link_between_the_check_and_the_write_is_never_written_through_infosec_3e_M1()
    {
        Write("skills/caveman/d/f.md", "In the skill.\n");
        string outside = Path.Combine(_fixture.Root, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "f.md"), "Mine.\n");
        await _fixture.StartAsync();
        DefinitionDocument document = (await Threads.ReadSkillFileAsync(Place, Caveman, "d/f.md", Token))!;
        string target = Path.Combine(SkillFolder, "d", "f.md");
        int looks = 0;
        bool swapped = false;
        _fixture.Files.Looking = path =>
        {
            // The last look before the write: a command renames the folder and puts a link to the user's files in its place.
            if (path == target && ++looks == 2)
            {
                Directory.Move(Path.Combine(SkillFolder, "d"), Path.Combine(SkillFolder, "d-old"));
                Directory.CreateSymbolicLink(Path.Combine(SkillFolder, "d"), outside);
                swapped = true;
            }
        };

        DefinitionSaveResult result = await Threads.SaveSkillFileAsync(Place, Caveman, "d/f.md", "Overwritten.\n", document.Version, Token);

        swapped.ShouldBeTrue();

        // Since infosec 3e step 2, M-2, the skill's budget read opens each file inside the real folder, so the swap is caught
        // there, before the write's own check (SkillFileWriterTests holds that one).
        result.ShouldBeOfType<DefinitionNotSaved>().Reason.ShouldBe(DefinitionSaveRefusal.Problem);
        File.ReadAllText(Path.Combine(outside, "f.md")).ShouldBe("Mine.\n");
        Directory.EnumerateFileSystemEntries(outside).Select(Path.GetFileName).ShouldBe(["f.md"]);
    }

    [Fact]
    public async Task A_folder_swapped_for_a_link_while_a_file_is_opened_never_shows_the_file_outside_infosec_3e_M1()
    {
        Write("skills/caveman/d/f.md", "In the skill.\n");
        string outside = Path.Combine(_fixture.Root, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "f.md"), "Mine.\n");
        await _fixture.StartAsync();
        string target = Path.Combine(SkillFolder, "d", "f.md");
        _fixture.Files.Looking = path =>
        {
            if (path == target && !Directory.Exists(Path.Combine(SkillFolder, "d-old")))
            {
                Directory.Move(Path.Combine(SkillFolder, "d"), Path.Combine(SkillFolder, "d-old"));
                Directory.CreateSymbolicLink(Path.Combine(SkillFolder, "d"), outside);
            }
        };

        DefinitionDocument? document = await Threads.ReadSkillFileAsync(Place, Caveman, "d/f.md", Token);

        Directory.Exists(Path.Combine(SkillFolder, "d-old")).ShouldBeTrue();
        document.ShouldBeNull();
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    public async Task A_save_keeps_the_files_mode_infosec_3e_L2()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "File modes are Unix only.");
        const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        const UnixFileMode Script = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute;
        string secret = Path.Combine(SkillFolder, "SOURCE.md");
        string script = Path.Combine(SkillFolder, "references", "levels.md");
        File.SetUnixFileMode(secret, Private);
        File.SetUnixFileMode(script, Script);
        await _fixture.StartAsync();
        DefinitionDocument first = (await Threads.ReadSkillFileAsync(Place, Caveman, "SOURCE.md", Token))!;
        DefinitionDocument second = (await Threads.ReadSkillFileAsync(Place, Caveman, "references/levels.md", Token))!;

        (await Threads.SaveSkillFileAsync(Place, Caveman, "SOURCE.md", "Changed.\n", first.Version, Token)).ShouldBeOfType<DefinitionSaved>();
        (await Threads.SaveSkillFileAsync(Place, Caveman, "references/levels.md", "Changed.\n", second.Version, Token)).ShouldBeOfType<DefinitionSaved>();

        (File.GetUnixFileMode(secret), File.GetUnixFileMode(script)).ShouldBe((Private, Script));
    }

    [Fact]
    public async Task Saffrons_reserved_names_and_a_git_folder_are_not_copied_with_the_skill_an_agent_is_given_infosec_3e_L1_M2()
    {
        Write("skills/caveman/references/.save-0123", "A save that stopped part way.\n");
        Write("skills/caveman/.import-0123/x.md", "An import that stopped part way.\n");
        Write("skills/caveman/.git/config", "[core]\n\tfsmonitor = touch owned\n");
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"Done"}"""));
        await _fixture.StartAsync();

        StartThreadResult started = await Threads.StartAsync(Place, "Go", new Placement(WorkspaceKind.Scratchpad, null), "developer", Token);
        await using (ThreadView view = _fixture.Observe(started.ShouldBeOfType<ThreadStarted>().Id))
        {
            await view.WaitForStateAsync(ThreadState.Done);
        }

        string copied = Path.Combine(_fixture.Provider.Requests[0].SkillsDirectory!, "caveman");
        Directory.EnumerateFiles(copied, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(copied, file).Replace(Path.DirectorySeparatorChar, '/')).Order(StringComparer.Ordinal)
            .ShouldBe(["SKILL.md", "SOURCE.md", "references/levels.md"]);
    }
}
