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
        Write("agents/developer.md", "---\nname: developer\ndescription: Builds it.\nskills: [caveman]\n---\n\nBuild it.\n");
        Write("agents/reviewer.md", "---\nname: reviewer\ndescription: Reviews it.\n---\n\nReview it.\n");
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

        Read("agents/reviewer.md").ShouldBe("---\nname: reviewer\ndescription: Reviews it.\nskills: [caveman]\n---\n\nReview it.\n");
        SkillFolder page = (await Threads.ReadSkillAsync(Place, Caveman, Token)).ShouldNotBeNull();
        page.CarriedBy.ShouldBe(["developer", "reviewer"]);
        page.CanCarry.ShouldBeNull();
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
    public async Task A_command_that_names_a_carried_skill_that_asks_raises_the_card_with_no_always_allow()
    {
        Write("agents/runner.md", "---\nname: runner\ndescription: Runs it.\ntools: [Bash]\nskills: [caveman]\n---\n\nRun it.\n");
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
