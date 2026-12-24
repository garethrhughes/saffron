using System.Text;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Core.Definitions;
using Saffron.Core.Definitions.Import;
using Saffron.Engine.Testing;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Definitions;

/// <summary>Feature 0009, section 1: a folder read within 3a's limits; a bad file is named and the rest still plan (AC-1, AC-5, AC-9).</summary>
public sealed class ClaudeImportPlannerTests : IDisposable
{
    private static readonly YamlDotNetReader Yaml = new();

    private readonly string _root = Path.Combine(Path.GetTempPath(), "saffron-import-" + Guid.NewGuid().ToString("N"));

    public ClaudeImportPlannerTests() => Directory.CreateDirectory(_root);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string relative, string text)
    {
        string file = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    private static string Agent(string name, string body = "Do the work.") => $"---\nname: {name}\ndescription: The {name}.\n---\n\n{body}\n";

    private Task<ImportPlan> PlanAsync(string? folder = null) => ClaudeImportPlanner.PlanAsync(Yaml, folder ?? _root, ["sonnet"], Token);

    [Fact]
    public async Task Agents_the_shared_files_and_skills_are_planned_and_the_orchestrators_named()
    {
        Write("agents/developer.md", Agent("developer", "Read [rules](../RULES.md). Then git push."));
        Write("agents/reviewer.md", Agent("reviewer"));
        Write("agents/create-feature.md", Agent("create-feature"));
        Write("RULES.md", "# Rules\n\nCompare `<base>...HEAD`.\n");
        Write("rules/dotnet.md", "# .NET\n");
        Write("templates/docs/risk-register.md", "# Risks\n");
        Write("skills/ci-local/SKILL.md", "---\nname: ci-local\ndescription: Run CI.\n---\n\nRun it.\n");

        ImportPlan plan = await PlanAsync();

        plan.From.ShouldBe(Path.GetFileName(_root));
        plan.Agents.Select(agent => agent.Name).ShouldBe(["developer", "reviewer"]);
        plan.Skills.Select(skill => skill.Name).ShouldBe(["engineering-rules", "ci-local"]);
        plan.Skills[0].Files.Select(file => file.Path).ShouldBe(["SKILL.md", "RULES.md", "rules/dotnet.md", "templates/docs/risk-register.md"]);
        plan.Notices.ShouldContain(new ImportNotice(ImportNoticeKind.Orchestrator, "create-feature"));
        plan.ConflictLines.ShouldBe(2);

        // The rewrite: the note in the shared SKILL.md, the range in RULES.md; as written, neither.
        PlannedFile rules = plan.Skills[0].Files.Single(file => file.Path == "RULES.md");
        Encoding.UTF8.GetString(rules.Plain).ShouldContain("<base>...HEAD");
        Encoding.UTF8.GetString(rules.Rewritten).ShouldContain("Compare `HEAD`.");
        Encoding.UTF8.GetString(plan.Skills[0].Files[0].Rewritten).ShouldContain("In Saffron.");
        Encoding.UTF8.GetString(plan.Skills[0].Files[0].Plain).ShouldNotContain("In Saffron.");
        AgentParser.Parse(Yaml, "developer.md", plan.Agents[0].Plain).Instructions.ShouldContain("](engineering-rules/RULES.md)");
    }

    [Fact]
    public async Task A_folder_holding_a_claude_folder_is_read_through_it()
    {
        Write(".claude/agents/developer.md", Agent("developer"));

        (await PlanAsync()).Agents.ShouldHaveSingleItem().Name.ShouldBe("developer");
    }

    [Fact]
    public async Task A_bad_agent_is_named_with_its_reason_and_the_others_still_plan()
    {
        Write("agents/developer.md", Agent("developer"));
        Write("agents/broken.md", "no front matter");
        Write("agents/wrong.md", Agent("other"));
        File.WriteAllBytes(Path.Combine(_root, "agents", "latin.md"), [0x2D, 0x2D, 0x2D, 0x0A, 0xE9, 0x0A]);

        ImportPlan plan = await PlanAsync();

        plan.Agents.ShouldHaveSingleItem().Name.ShouldBe("developer");
        plan.Notices.Where(notice => notice.Kind == ImportNoticeKind.Problem).Select(notice => notice.Name).ShouldBe(["broken", "latin", "wrong"]);
        plan.Notices.Single(notice => notice.Name == "broken").Detail.ShouldBe("agents/broken.md, line 1: The file does not start with front matter (a line of ---).");
    }

    [Fact]
    public async Task A_link_is_never_followed()
    {
        string outside = Path.Combine(_root, "outside");
        Write("outside/secret.md", Agent("secret"));
        Write("agents/developer.md", Agent("developer"));
        File.CreateSymbolicLink(Path.Combine(_root, "agents", "secret.md"), Path.Combine(outside, "secret.md"));
        Directory.CreateDirectory(Path.Combine(_root, "skills"));
        Write("outside/linked/SKILL.md", "---\nname: linked\ndescription: x\n---\n\nx\n");
        Directory.CreateSymbolicLink(Path.Combine(_root, "skills", "linked"), Path.Combine(outside, "linked"));
        Directory.CreateSymbolicLink(Path.Combine(_root, "rules"), outside);

        ImportPlan plan = await PlanAsync();

        plan.Agents.ShouldHaveSingleItem().Name.ShouldBe("developer");
        plan.Skills.ShouldBeEmpty();
        plan.Notices.ShouldContain(notice => notice.Kind == ImportNoticeKind.Problem && notice.Name == "engineering-rules");
        AgentParser.Parse(Yaml, "developer.md", plan.Agents[0].Plain).Skills.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_linked_folder_to_import_from_is_refused()
    {
        string real = Path.Combine(_root, "real");
        Write("real/agents/developer.md", Agent("developer"));
        string link = Path.Combine(_root, "link");
        Directory.CreateSymbolicLink(link, real);

        (await Should.ThrowAsync<ImportFolderException>(() => PlanAsync(link))).Reason.ShouldBe(ImportRefusal.FolderUnreadable);
    }

    [Fact]
    public async Task An_agent_over_the_size_limit_is_a_problem()
    {
        Write("agents/big.md", Agent("big", new string('x', DefinitionStore.MaxAgentBytes)));

        ImportPlan plan = await PlanAsync();

        plan.Agents.ShouldBeEmpty();
        plan.Notices.ShouldHaveSingleItem().Detail.ShouldBe("agents/big.md: The file is larger than 256 KiB.");
    }

    [Fact]
    public async Task The_fingerprint_changes_when_a_source_file_does()
    {
        string file = Write("agents/developer.md", Agent("developer"));
        string before = (await PlanAsync()).Fingerprint;

        File.WriteAllText(file, Agent("developer", "Changed."));

        (await PlanAsync()).Fingerprint.ShouldNotBe(before);
    }

    [Fact]
    public async Task An_empty_folder_plans_nothing()
    {
        ImportPlan plan = await PlanAsync();

        plan.Agents.ShouldBeEmpty();
        plan.Skills.ShouldBeEmpty();
    }

    [Fact]
    public async Task Saffrons_own_folder_is_never_a_source_infosec_3c_M1()
    {
        Write(".saffron/agents/helper.md", "---\nname: helper\ndescription: Helps.\n---\n\nHelp.\n");

        // Picked as the project: the hidden-folder lookup passes over it, so there is nothing to import.
        ImportPlan plan = await PlanAsync();
        plan.Agents.ShouldBeEmpty();

        // Picked itself: refused, with its own reason.
        ImportFolderException refused = await Should.ThrowAsync<ImportFolderException>(() => PlanAsync(Path.Combine(_root, ".saffron")));
        refused.Reason.ShouldBe(ImportRefusal.AlreadySaffron);
    }

    [Fact]
    public async Task A_file_that_is_not_a_regular_file_is_a_problem_and_never_opened_infosec_3c_L2()
    {
        Write("agents/developer.md", Agent("developer"));
        string pipe = Write("agents/reviewer.md", Agent("reviewer"));

        FakeFileIdentityReader files = new();
        files.NotRegular(pipe);

        ImportPlan plan = await ClaudeImportPlanner.PlanAsync(Yaml, _root, ["sonnet"], Token, files.OpenRegularFile);

        plan.Agents.Select(agent => agent.Name).ShouldBe(["developer"]);
        plan.Notices.ShouldContain(notice => notice.Kind == ImportNoticeKind.Problem && notice.Name == "reviewer" && notice.Detail!.Contains("not a regular file"));
    }

    [Fact]
    public async Task A_file_larger_than_the_limit_is_refused_by_the_read_itself_infosec_3c_L2()
    {
        string file = Write("big.md", new string('x', 2048));

        await Should.ThrowAsync<DefinitionFormatException>(() => DefinitionStore.ReadFileAsync(file, 1024, Token));
        (await DefinitionStore.ReadFileAsync(file, 4096, Token)).Length.ShouldBe(2048);
    }

    /// <summary>A file that may have no second name is refused where nothing can say whether it has one (infosec over 6b's stream C, L-7).</summary>
    [Fact]
    public async Task A_file_whose_names_cannot_be_counted_is_refused_when_it_must_have_one()
    {
        string file = Path.Combine(_root, "one-name.yml");
        await File.WriteAllTextAsync(file, "a: b", Token);

        (await Should.ThrowAsync<DefinitionFormatException>(() => DefinitionStore.ReadFileAsync(file, 4096, Token, openRegular: null, onlyName: true))).Message.ShouldContain("second name");
        (await DefinitionStore.ReadFileAsync(file, 4096, Token)).Length.ShouldBe(4);
    }

    [Fact]
    public async Task A_write_never_replaces_what_appeared_since_it_was_looked_at_infosec_3c_L3()
    {
        string target = Path.Combine(_root, "target");
        Write("target/agents/developer.md", "mine");
        Should.Throw<IOException>(() => ImportWriter.WriteAgent(target, "developer", Encoding.UTF8.GetBytes("theirs"), replace: false));
        File.ReadAllText(Path.Combine(target, "agents", "developer.md")).ShouldBe("mine");
        Directory.GetFiles(Path.Combine(target, "agents")).Length.ShouldBe(1);

        Write("target/skills/ci-local/SKILL.md", "mine");
        await Should.ThrowAsync<IOException>(() => ImportWriter.WriteSkillAsync(target, "ci-local", [("SKILL.md", "theirs"u8.ToArray())], replacing: null, openRegular: null, Token));
        await Should.ThrowAsync<IOException>(() => ImportWriter.WriteSkillAsync(target, "ci-local", [("SKILL.md", "theirs"u8.ToArray())], replacing: "not-its-hash", openRegular: null, Token));
        File.ReadAllText(Path.Combine(target, "skills", "ci-local", "SKILL.md")).ShouldBe("mine");
        Directory.GetFileSystemEntries(Path.Combine(target, "skills")).Length.ShouldBe(1);
    }

    [Fact]
    public async Task Shared_files_that_would_be_too_deep_in_the_skill_are_a_problem_not_a_skill_that_cannot_load()
    {
        // Review 0001, 3c n-3: rules/ eight folders deep is nine inside engineering-rules, which Saffron could not load,
        // and every later import would keep it as changed.
        Write("agents/developer.md", Agent("developer"));
        Write("rules/1/2/3/4/5/6/7/8/deep.md", "# Deep\n");

        ImportPlan plan = await PlanAsync();

        plan.Skills.ShouldBeEmpty();
        plan.Notices.ShouldContain(new ImportNotice(
            ImportNoticeKind.Problem, ClaudeFormat.SharedSkill, $"RULES.md, rules/, templates/: The skill has folders more than {DefinitionStore.MaxSkillDepth} deep."));
    }

    [Fact]
    public async Task Shared_files_at_the_deepest_a_skill_allows_are_planned()
    {
        Write("agents/developer.md", Agent("developer"));
        Write("rules/1/2/3/4/5/6/7/deep.md", "# Deep\n");

        (await PlanAsync()).Skills.ShouldHaveSingleItem().Files.Select(file => file.Path).ShouldContain("rules/1/2/3/4/5/6/7/deep.md");
    }

    /// <summary>The two folders become one skill, whose folders are counted together: 49 pairs in each are 198, 50 are 202.</summary>
    [Theory]
    [InlineData(49, true)]
    [InlineData(50, false)]
    public async Task Shared_folders_are_counted_for_the_skill_made_of_both(int pairs, bool planned)
    {
        Write("agents/developer.md", Agent("developer"));
        for (int index = 0; index < pairs; index++)
        {
            Write($"rules/a{index}/b/f.md", "x");
            Write($"templates/a{index}/b/f.md", "x");
        }

        ImportPlan plan = await PlanAsync();

        (plan.Skills.Count > 0).ShouldBe(planned);
        plan.Notices.Contains(new ImportNotice(ImportNoticeKind.Problem, ClaudeFormat.SharedSkill, "RULES.md, rules/, templates/: The skill has more than 200 folders.")).ShouldBe(!planned);
    }

    [Fact]
    public async Task The_fingerprint_changes_when_the_providers_models_do()
    {
        // Review 0001, 3c n-4: the model list decides what an agent's model: becomes, so a change to it between the
        // preview and the import is a change to what would be written.
        Write("agents/developer.md", "---\nname: developer\ndescription: The developer.\nmodel: opus\n---\n\nDo the work.\n");
        string before = (await ClaudeImportPlanner.PlanAsync(Yaml, _root, ["sonnet"], Token)).Fingerprint;

        (await ClaudeImportPlanner.PlanAsync(Yaml, _root, ["sonnet", "opus"], Token)).Fingerprint.ShouldNotBe(before);
        (await ClaudeImportPlanner.PlanAsync(Yaml, _root, ["opus", "sonnet"], Token)).Fingerprint
            .ShouldBe((await ClaudeImportPlanner.PlanAsync(Yaml, _root, ["sonnet", "opus"], Token)).Fingerprint);
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task A_skill_being_replaced_that_cannot_be_read_once_moved_aside_is_put_back()
    {
        // Review 0001, 3c n-5: the old copy, moved aside under a temporary name, would have been swept by the next import.
        string target = Path.Combine(_root, "target");
        string skill = Path.Combine(target, "skills", "ci-local");
        Write("target/skills/ci-local/SKILL.md", "mine");
        string locked = Write("target/skills/ci-local/notes.md", "mine too");
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            await Should.ThrowAsync<UnauthorizedAccessException>(
                () => ImportWriter.WriteSkillAsync(target, "ci-local", [("SKILL.md", "theirs"u8.ToArray())], replacing: "its-hash", openRegular: null, Token));

            File.ReadAllText(Path.Combine(skill, "SKILL.md")).ShouldBe("mine");
            Directory.GetFileSystemEntries(Path.Combine(target, "skills")).Select(Path.GetFileName).ShouldBe(["ci-local"]);
        }
        finally
        {
            foreach (string file in Directory.EnumerateFiles(target, "notes.md", SearchOption.AllDirectories))
            {
                File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
    }

    [Fact]
    public async Task A_put_back_that_fails_keeps_the_old_copy_where_no_sweep_removes_it_and_the_first_failure_is_thrown()
    {
        // Review of the 0001 fixes, item 6 (infosec L-2): the put-back's own failure hid the first and left the old copy
        // under the temporary prefix, which the next import's sweep deletes.
        string target = Path.Combine(_root, "target");
        Write("target/skills/ci-local/SKILL.md", "mine");
        EventLogger logger = new();

        IOException thrown = await Should.ThrowAsync<IOException>(() => ImportWriter.WriteSkillAsync(
            target, "ci-local", [("SKILL.md", "theirs"u8.ToArray())], replacing: "not-its-hash", openRegular: null, Token, logger,
            putBack: (_, _) => throw new IOException("The put-back failed.")));
        ImportWriter.SweepLeftovers(target);

        thrown.Message.ShouldBe("The skill folder changed after it was looked at.");
        string kept = Directory.GetDirectories(Path.Combine(target, "skills")).ShouldHaveSingleItem();
        Path.GetFileName(kept).ShouldStartWith(".kept-");
        File.ReadAllText(Path.Combine(kept, "SKILL.md")).ShouldBe("mine");
        (int id, string message) = logger.Events.ShouldHaveSingleItem();
        id.ShouldBe(1112);
        message.ShouldNotContain(_root);
    }

    private sealed class EventLogger : ILogger
    {
        public List<(int Id, string Message)> Events { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Events.Add((eventId.Id, formatter(state, exception)));
    }
}
