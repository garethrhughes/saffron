using System.IO.Compression;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0012, sections 5 to 8 (AC-6 to AC-12): Export, Duplicate, adding a skill to an agent, Safety's switch, the skill's
/// code listed, and a command that names a carried skill that asks before its scripts run asking every time.
/// </summary>
public sealed class SkillManagerTests : IAsyncDisposable
{
    private const string SkillText = "---\nname: caveman\ndescription: Talk less.\n---\n\nFew words.\n";

    private static readonly DefinitionRef Caveman = new(DefinitionKind.Skill, "caveman", AgentOrigin.EveryProject);

    private readonly EngineFixture _fixture = new();

    public SkillManagerTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        Directory.CreateDirectory(_fixture.HomeDirectory);
        Write("skills/caveman/SKILL.md", SkillText);
        Write("skills/caveman/references/levels.md", "Lite, full, ultra.\n");
        Write("agents/developer.md", "---\nname: developer\ndescription: Builds it.\ntools: [Read]\nskills: [caveman]\n---\n\nBuild it.\n");
        Write("agents/reviewer.md", "---\nname: reviewer\ndescription: Reviews it.\ntools: [Read]\n---\n\nReview it.\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private static ScratchpadSource Place { get; } = new();

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private void Write(string relative, string text)
    {
        string file = Path.Combine(HomeRoot, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private string Read(string relative) => File.ReadAllText(Path.Combine(HomeRoot, relative.Replace('/', Path.DirectorySeparatorChar)));

    [Fact]
    public async Task Export_writes_a_zip_of_the_skills_folder_under_its_name()
    {
        await _fixture.StartAsync();
        string file = Path.Combine(_fixture.HomeDirectory, "caveman");

        SkillExportResult result = await Threads.ExportSkillAsync(Place, Caveman, file, Token);

        result.ShouldBe(new SkillExportResult(true, "~/caveman.zip", null));
        using ZipArchive archive = ZipFile.OpenRead(file + ".zip");
        archive.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal).ShouldBe(["caveman/SKILL.md", "caveman/references/levels.md"]);
    }

    [Fact]
    public async Task Export_leaves_out_a_git_folder()
    {
        Write("skills/caveman/.git/config", "[core]\n");
        await _fixture.StartAsync();
        string file = Path.Combine(_fixture.HomeDirectory, "caveman.zip");

        (await Threads.ExportSkillAsync(Place, Caveman, file, Token)).Exported.ShouldBeTrue();

        using ZipArchive archive = ZipFile.OpenRead(file);
        archive.Entries.Select(entry => entry.FullName).ShouldNotContain(name => name.Contains(".git"));
    }

    [Fact]
    public async Task Export_refuses_a_skill_with_a_link_as_an_agent_would_and_writes_nothing()
    {
        string outside = Path.Combine(_fixture.Root, "secret.txt");
        File.WriteAllText(outside, "secret\n");
        File.CreateSymbolicLink(Path.Combine(HomeRoot, "skills", "caveman", "linked.md"), outside);
        await _fixture.StartAsync();
        string file = Path.Combine(_fixture.HomeDirectory, "caveman.zip");

        SkillExportResult result = await Threads.ExportSkillAsync(Place, Caveman, file, Token);

        result.Exported.ShouldBeFalse();
        result.Problem.ShouldBe("The skill has a symlink, linked.md.");
        File.Exists(file).ShouldBeFalse();
        Directory.EnumerateFiles(_fixture.HomeDirectory).ShouldBeEmpty();
    }

    [Fact]
    public async Task Export_never_writes_through_a_link()
    {
        string outside = Path.Combine(_fixture.Root, "other.zip");
        File.WriteAllText(outside, "keep\n");
        string file = Path.Combine(_fixture.HomeDirectory, "caveman.zip");
        File.CreateSymbolicLink(file, outside);
        await _fixture.StartAsync();

        (await Threads.ExportSkillAsync(Place, Caveman, file, Token)).Exported.ShouldBeFalse();

        File.ReadAllText(outside).ShouldBe("keep\n");
    }

    /// <summary>
    /// Infosec 3e step 2, M-2: a skill's folder swapped for a link to the user's files after Saffron looked at it, and before
    /// it opened the file in it (here, at the last look before the open), is refused: the user's file never reaches the zip.
    /// </summary>
    [Fact]
    public async Task Export_refuses_a_file_reached_through_a_folder_swapped_for_a_link_after_the_check()
    {
        string outside = Path.Combine(_fixture.Root, "ssh");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "levels.md"), "PRIVATE KEY\n");
        string references = Path.Combine(HomeRoot, "skills", "caveman", "references");
        string levels = Path.Combine(references, "levels.md");
        bool swapped = false;
        await _fixture.StartAsync();
        _fixture.Files.Looking = path =>
        {
            if (!swapped && path == levels)
            {
                swapped = true;
                Directory.Move(references, Path.Combine(_fixture.Root, "references-old"));
                Directory.CreateSymbolicLink(references, outside);
            }
        };
        string file = Path.Combine(_fixture.HomeDirectory, "caveman.zip");

        SkillExportResult result = await Threads.ExportSkillAsync(Place, Caveman, file, Token);

        swapped.ShouldBeTrue();
        result.ShouldBe(new SkillExportResult(false, null, "The file is not inside its folder."));
        File.Exists(file).ShouldBeFalse();
    }

    /// <summary>Infosec 3e step 2, L-4 (a): the chooser confirmed the name typed, not the one with <c>.zip</c> added; that file is never replaced unasked.</summary>
    [Fact]
    public async Task Export_refuses_to_replace_a_file_the_added_zip_names_and_keeps_it()
    {
        string existing = Path.Combine(_fixture.HomeDirectory, "caveman.zip");
        File.WriteAllText(existing, "keep\n");
        await _fixture.StartAsync();

        SkillExportResult result = await Threads.ExportSkillAsync(Place, Caveman, Path.Combine(_fixture.HomeDirectory, "caveman"), Token);

        result.ShouldBe(new SkillExportResult(false, null, "There's already a caveman.zip there. Choose it by its full name to replace it, or choose another name."));
        File.ReadAllText(existing).ShouldBe("keep\n");
    }

    /// <summary>Infosec 3e step 2, L-4 (b), feature 0012 section 5: a target whose folder is a link is refused.</summary>
    [Fact]
    public async Task Export_refuses_a_target_whose_folder_is_a_link()
    {
        string real = Path.Combine(_fixture.Root, "elsewhere");
        Directory.CreateDirectory(real);
        string linked = Path.Combine(_fixture.HomeDirectory, "exports");
        Directory.CreateSymbolicLink(linked, real);
        await _fixture.StartAsync();

        SkillExportResult result = await Threads.ExportSkillAsync(Place, Caveman, Path.Combine(linked, "caveman.zip"), Token);

        result.ShouldBe(new SkillExportResult(false, null, "Saffron doesn't write into a folder that's a link. Choose another folder."));
        Directory.EnumerateFileSystemEntries(real).ShouldBeEmpty();
    }

    /// <summary>Infosec 3e step 2, L-4 (c): an export stopped while it writes leaves no temporary file behind.</summary>
    [Fact]
    public async Task An_export_cancelled_while_it_writes_leaves_no_temporary_file()
    {
        HookedTime time = new();
        await using EngineFixture fixture = new(time) { HomeDirectory = _fixture.HomeDirectory };
        await fixture.StartAsync();
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        time.Now = () =>
        {
            if (Environment.StackTrace.Contains("ExportCoreAsync", StringComparison.Ordinal))
            {
                stop.Cancel();
            }
        };
        string target = Path.Combine(_fixture.Root, "out");
        Directory.CreateDirectory(target);

        await Should.ThrowAsync<OperationCanceledException>(() => fixture.Engine.Threads.ExportSkillAsync(Place, Caveman, Path.Combine(target, "caveman.zip"), stop.Token));

        Directory.EnumerateFileSystemEntries(target).ShouldBeEmpty();
    }

    /// <summary>A clock that calls <see cref="Now"/> each time it is read.</summary>
    private sealed class HookedTime : TimeProvider
    {
        public Action? Now { get; set; }

        public override DateTimeOffset GetUtcNow()
        {
            Now?.Invoke();
            return base.GetUtcNow();
        }
    }

    [Fact]
    public async Task Duplicate_copies_the_skill_as_name_copy_with_its_name_rewritten()
    {
        await _fixture.StartAsync();

        DefinitionSaved saved = (await Threads.DuplicateSkillAsync(Place, Caveman, Token)).ShouldBeOfType<DefinitionSaved>();
        DefinitionSaved second = (await Threads.DuplicateSkillAsync(Place, Caveman, Token)).ShouldBeOfType<DefinitionSaved>();

        saved.Ref.ShouldBe(new DefinitionRef(DefinitionKind.Skill, "caveman-copy", AgentOrigin.EveryProject));
        second.Ref.Name.ShouldBe("caveman-copy-2");
        Read("skills/caveman-copy/SKILL.md").ShouldBe(SkillText.Replace("name: caveman", "name: caveman-copy", StringComparison.Ordinal));
        Read("skills/caveman-copy/references/levels.md").ShouldBe("Lite, full, ultra.\n");
        (await Threads.ReadSkillAsync(Place, saved.Ref, Token)).ShouldNotBeNull().Origin.ShouldBeNull();
    }

    [Fact]
    public async Task Duplicate_refuses_a_copy_whose_name_would_pass_64_characters()
    {
        string name = new('a', 60);
        Write($"skills/{name}/SKILL.md", SkillText.Replace("name: caveman", "name: " + name, StringComparison.Ordinal));
        await _fixture.StartAsync();

        DefinitionNotSaved refused = (await Threads.DuplicateSkillAsync(Place, new DefinitionRef(DefinitionKind.Skill, name, AgentOrigin.EveryProject), Token)).ShouldBeOfType<DefinitionNotSaved>();

        refused.Reason.ShouldBe(DefinitionSaveRefusal.Problem);
        Directory.Exists(Path.Combine(HomeRoot, "skills", name + "-copy")).ShouldBeFalse();
    }

    [Fact]
    public async Task The_Add_chip_offers_the_agents_that_do_not_carry_it_and_adding_writes_the_agents_skills_line()
    {
        await _fixture.StartAsync();
        (await Threads.ReadSkillAsync(Place, Caveman, Token)).ShouldNotBeNull().CanCarry.ShouldBe(["reviewer"]);

        (await Threads.AddSkillToAgentAsync(Place, Caveman, "reviewer", Token)).ShouldBeOfType<DefinitionSaved>();

        Read("agents/reviewer.md").ShouldBe("---\nname: reviewer\ndescription: Reviews it.\ntools: [Read]\nskills: [caveman]\n---\n\nReview it.\n");
        SkillFolder page = (await Threads.ReadSkillAsync(Place, Caveman, Token)).ShouldNotBeNull();
        page.CarriedBy.ShouldBe(["developer", "reviewer"]);
        page.CanCarry.ShouldBeNull();
    }

    [Fact]
    public async Task The_Add_chip_does_not_offer_an_agent_that_cannot_read_a_skill()
    {
        // Review 0001, 3a m-1: an agent with skills and no Read does not load, so Add never makes one.
        Write("agents/talker.md", "---\nname: talker\ndescription: Talks.\n---\n\nTalk.\n");
        await _fixture.StartAsync();

        (await Threads.ReadSkillAsync(Place, Caveman, Token)).ShouldNotBeNull().CanCarry.ShouldBe(["reviewer"]);
        DefinitionNotSaved refused = (await Threads.AddSkillToAgentAsync(Place, Caveman, "talker", Token)).ShouldBeOfType<DefinitionNotSaved>();

        refused.Detail.ShouldBe("That agent can't carry this skill here.");
        Read("agents/talker.md").ShouldNotContain("skills");
    }

    /// <summary>DQ-118: an agent left out of the Add chip for having no Read is named, so it is not silently missing.</summary>
    [Fact]
    public async Task The_Add_chip_names_the_agents_left_out_for_having_no_Read()
    {
        Write("agents/talker.md", "---\nname: talker\ndescription: Talks.\n---\n\nTalk.\n");
        await _fixture.StartAsync();

        (await Threads.ReadSkillAsync(Place, Caveman, Token)).ShouldNotBeNull().NoRead.ShouldBe(["talker"]);
    }

    [Fact]
    public async Task The_Add_chip_does_not_offer_a_projects_agents_for_a_home_skill_the_project_has_its_own_of()
    {
        // Review 0001, 3e step 2 M-2: the project's own caveman, carried by none of its agents, would win over the home one.
        string project = Path.Combine(_fixture.Root, "projects", "app");
        string projectRoot = Path.Combine(project, AppIdentity.ProjectFolderName);
        Directory.CreateDirectory(Path.Combine(projectRoot, "skills", "caveman"));
        File.WriteAllText(Path.Combine(projectRoot, "skills", "caveman", "SKILL.md"), SkillText);
        Directory.CreateDirectory(Path.Combine(projectRoot, "agents"));
        File.WriteAllText(Path.Combine(projectRoot, "agents", "builder.md"), "---\nname: builder\ndescription: Builds it.\n---\n\nBuild it.\n");
        await _fixture.StartAsync();
        string projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(project, Token)).ProjectId;

        SkillFolder page = (await Threads.ReadSkillAsync(new ProjectSource(projectId), Caveman, Token)).ShouldNotBeNull();

        page.CanCarry.ShouldBe(["reviewer"]);
    }

    [Fact]
    public async Task Adding_a_home_skill_to_a_projects_agent_is_refused_when_the_project_has_its_own_of_that_name()
    {
        string project = Path.Combine(_fixture.Root, "projects", "app");
        string projectRoot = Path.Combine(project, AppIdentity.ProjectFolderName);
        Directory.CreateDirectory(Path.Combine(projectRoot, "skills", "caveman"));
        File.WriteAllText(Path.Combine(projectRoot, "skills", "caveman", "SKILL.md"), SkillText);
        Directory.CreateDirectory(Path.Combine(projectRoot, "agents"));
        string builder = "---\nname: builder\ndescription: Builds it.\n---\n\nBuild it.\n";
        File.WriteAllText(Path.Combine(projectRoot, "agents", "builder.md"), builder);
        await _fixture.StartAsync();
        string projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(project, Token)).ProjectId;

        (await Threads.AddSkillToAgentAsync(new ProjectSource(projectId), Caveman, "builder", Token)).ShouldBeOfType<DefinitionNotSaved>();

        File.ReadAllText(Path.Combine(projectRoot, "agents", "builder.md")).ShouldBe(builder);
    }

    [Fact]
    public async Task An_agent_that_already_carries_it_is_refused()
    {
        await _fixture.StartAsync();

        (await Threads.AddSkillToAgentAsync(Place, Caveman, "developer", Token)).ShouldBeOfType<DefinitionNotSaved>();

        Read("agents/developer.md").ShouldContain("skills: [caveman]\n");
    }

    [Fact]
    public async Task A_skill_asks_before_its_scripts_until_switched_off_and_its_code_is_listed()
    {
        Write("skills/caveman/scripts/count.py", "print(1)\n");
        Write("skills/caveman/scripts/tidy.sh", "#!/bin/sh\n");
        await _fixture.StartAsync();
        SkillFolder page = (await Threads.ReadSkillAsync(Place, Caveman, Token)).ShouldNotBeNull();
        page.AsksBeforeScripts.ShouldBeTrue();
        page.Scripts.ShouldBe(["scripts/count.py", "scripts/tidy.sh"]);

        (await Threads.SetSkillScriptsAskAsync(Place, Caveman, ask: false, Token)).ShouldBeOfType<DefinitionSaved>();

        Read("skills/caveman/SKILL.md").ShouldBe("---\nname: caveman\ndescription: Talk less.\nscripts: run\n---\n\nFew words.\n");
        (await Threads.ReadSkillAsync(Place, Caveman, Token)).ShouldNotBeNull().AsksBeforeScripts.ShouldBeFalse();
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    public async Task A_skill_whose_files_cannot_all_be_read_says_its_code_is_unknown_and_asks_review_0001_3e_step_2_m3()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "File modes are Unix only.");
        Write("skills/caveman/scripts/count.py", "print(1)\n");
        string locked = Path.Combine(HomeRoot, "skills", "caveman", "scripts");
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            await _fixture.StartAsync();

            SkillFolder page = (await Threads.ReadSkillAsync(Place, Caveman, Token)).ShouldNotBeNull();

            (page.ScriptsUnknown, page.Scripts, page.AsksBeforeScripts).ShouldBe((true, (IReadOnlyList<string>?)null, true));
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task A_command_that_names_a_carried_skill_that_asks_raises_the_card_with_no_always_allow()
    {
        Write("agents/runner.md", "---\nname: runner\ndescription: Runs it.\ntools: [Read, Bash]\nskills: [caveman]\n---\n\nRun it.\n");
        Write("skills/caveman/scripts/tidy.sh", "#!/bin/sh\n");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Host(async (host, cancellationToken) =>
        {
            string skills = _fixture.Provider.Requests[^1].SkillsDirectory!;
            await host.RequestPermissionAsync(FakeAsk.Command("call-1", "sh " + Path.Combine(skills, "caveman", "scripts", "tidy.sh")).Request, cancellationToken);
        }).Emit(new TurnCompleted()));

        ThreadId thread = (await Threads.StartAsync(Place, "Tidy", new Placement(WorkspaceKind.Scratchpad, null), "runner", Token)).ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);

        view.Approval!.RuleSentence.ShouldBe("This runs a file of a skill that asks before its scripts run.");
        view.Approval.Offer.ShouldBe(ApprovalOfferKind.None);
    }
}
