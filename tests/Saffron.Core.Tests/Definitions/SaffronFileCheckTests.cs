using System.Text;
using Saffron.Core.Definitions;
using Saffron.Core.Diagnostics;
using Saffron.Core.Projects;
using Saffron.Engine.Testing;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Definitions;

/// <summary>
/// Feature 0038, AC-5 to AC-9 (ADR 0082, points 4, 6 and 7): what the check answers about one of Saffron's own files, which paths it
/// takes, and that nothing it read outside the working folder is ever in an answer.
/// </summary>
public sealed class SaffronFileCheckTests : IDisposable
{
    /// <summary>In every file outside the working folder a check may read, on every line of it: none of it may reach an answer.</summary>
    private const string Mark = "canary-7f3a";

    private const string Agent = "---\nname: helper\ndescription: Helps.\ntools: [Read]\n---\nHelp.\n";
    private const string Workflow = "name: Release\nsteps:\n  - agent: helper\n";
    private const string Skill = "---\nname: notes\ndescription: Notes.\n---\nNotes.\n";

    private readonly string _folder = Directory.CreateTempSubdirectory("saffron-file-check-").FullName;
    private readonly List<string> _read = [];
    private readonly FakeFileIdentityReader _files = new();
    private readonly DefinitionStore _store;
    private readonly SaffronFileCheck _check;

    public SaffronFileCheckTests()
    {
        Directory.CreateDirectory(Work);
        bool IsRegular(string path)
        {
            _read.Add(path);
            return File.Exists(path) && !path.EndsWith(".pipe.md", StringComparison.Ordinal);
        }

        FileOpening Open(string root, string relative)
        {
            string path = Path.Combine(root, relative);
            return IsRegular(path) ? _files.OpenRegularFile(root, relative) : FileOpening.Refused(FileOpenRefusal.NotRegular);
        }

        _store = new DefinitionStore(new YamlDotNetReader(), Open, _ => Task.FromResult<IReadOnlyCollection<string>>(["large"]));
        _check = new SaffronFileCheck(_store, IsRegular);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Work => Path.Combine(_folder, "work");

    private string Home => Path.Combine(_folder, "home", ".saffron");

    private string Shipped => Path.Combine(_folder, "app", "defaults");

    private DefinitionRoot Project => new(DefinitionRootKind.Project, Path.Combine(Work, ".saffron")) { StoredCommands = StoredProjectCommands.None };

    private IReadOnlyList<DefinitionRoot> Roots => [Project, new(DefinitionRootKind.Home, Home), new(DefinitionRootKind.Saffron, Shipped)];

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(".saffron/agents/helper.md", SaffronFileKind.Agent)]
    [InlineData(".saffron/workflows/release.yml", SaffronFileKind.Workflow)]
    [InlineData(".saffron/skills/notes/SKILL.md", SaffronFileKind.Skill)]
    [InlineData(".saffron/commands.yml", SaffronFileKind.Commands)]
    public async Task A_file_Saffron_loads_is_answered_as_loading(string path, object kind)
    {
        WriteAll();

        SaffronFileAnswer answer = await CheckAsync(path);

        (answer.Kind, answer.Code).ShouldBe(((SaffronFileKind)kind, SaffronFileCode.Loads));
        answer.Text.ShouldStartWith(path + " loads.");
    }

    [Fact]
    public async Task A_commands_file_that_loads_is_never_said_to_be_accepted()
    {
        // ADR 0082, point 9.
        WriteAll();

        (await CheckAsync(".saffron/commands.yml")).Text.ShouldContain("Only the user accepts a project's commands");
    }

    [Theory]
    [InlineData(".saffron/agents/helper.md", "---\nname: helper\ndescription: Helps.\ntools: [Fetch]\n---\nHelp.\n", ".saffron/agents/helper.md, line 4: ")]
    [InlineData(".saffron/agents/helper.md", "---\nname: helper\ndescription: Helps.\ntools: [Read]\nmodel: huge\n---\nHelp.\n", ".saffron/agents/helper.md, line 5: This provider doesn't offer the model huge.")]
    [InlineData(".saffron/agents/helper.md", "---\nname: helper\ndescription: Helps.\ntools: [Read]\nskills: [gone]\n---\nHelp.\n", ".saffron/agents/helper.md, line 5: The skill gone is not in this project's or every project's skills.")]
    [InlineData(".saffron/skills/notes/SKILL.md", "---\nname: notes\n---\nNotes.\n", ".saffron/skills/notes/SKILL.md")]
    [InlineData(".saffron/commands.yml", "check: [\n", ".saffron/commands.yml")]
    [InlineData(".saffron/workflows/release.yml", "name: Release\nsteps:\n  - agent: nobody\n", ".saffron/workflows/release.yml, line 3: The agent nobody cannot be used: nobody: No agent of this name.")]
    [InlineData(".saffron/workflows/release.yml", "name: Release\nsteps:\n  - agent: helper\n  - call: other\n", ".saffron/workflows/release.yml, line 4: ")]
    [InlineData(".saffron/workflows/release.yml", "name: Release\nsteps:\n  - id: test\n    run: project.commands.lint\n", ".saffron/workflows/release.yml, line 3: Runs project.commands.lint, which this project's .saffron/commands.yml doesn't have.")]
    public async Task A_file_Saffron_does_not_load_is_answered_with_its_line_and_reason(string path, string text, string problem)
    {
        WriteAll();
        Write(Work, path, text);

        SaffronFileAnswer answer = await CheckAsync(path);

        answer.Code.ShouldBe(SaffronFileCode.DoesNotLoad);
        answer.Text.ShouldStartWith(path + " does not load.");
        answer.Text.ShouldContain("```\n" + problem);
        answer.Text.ShouldEndWith("\n```");
    }

    [Fact]
    public async Task A_projects_broken_agent_is_the_workflows_problem_with_the_agents_line_and_reason()
    {
        WriteAll();
        Write(Work, ".saffron/agents/helper.md", "---\nname: helper\ndescription: Helps.\ntools: [Fetch]\n---\nHelp.\n");

        SaffronFileAnswer answer = await CheckAsync(".saffron/workflows/release.yml");

        answer.Text.ShouldContain(".saffron/workflows/release.yml, line 3: The agent helper cannot be used: .saffron/agents/helper.md, line 4: ");
    }

    /// <summary>AC-7: one sentence for them all, and nothing outside the working folder, or by a link, is opened.</summary>
    [Theory]
    [InlineData("/etc/passwd")]
    [InlineData("OUTSIDE/.saffron/agents/helper.md")]
    [InlineData("WORK/.saffron/agents/helper.md")]
    [InlineData("../work/.saffron/agents/helper.md")]
    [InlineData(".saffron/../.saffron/agents/helper.md")]
    [InlineData(".saffron/agents/../agents/helper.md")]
    [InlineData("./.saffron/agents/helper.md")]
    [InlineData(".saffron//agents/helper.md")]
    [InlineData(".saffron/agents/helper.md/")]
    [InlineData(".saffron\\agents\\helper.md")]
    [InlineData(" .saffron/agents/helper.md")]
    [InlineData(".saffron/agents/helper.md\n")]
    [InlineData(".saffron/agents/helper.md\0")]
    [InlineData("~/.saffron/agents/helper.md")]
    [InlineData(".Saffron/agents/helper.md")]
    [InlineData(".saffron/Agents/helper.md")]
    [InlineData(".saffron/agents/Helper.md")]
    [InlineData(".saffron/agents/helper.MD")]
    [InlineData(".saffron/skills/notes/skill.md")]
    [InlineData(".saffron/skills/notes/other.md")]
    [InlineData(".saffron/skills/notes")]
    [InlineData(".saffron/skills/notes/sub/SKILL.md")]
    [InlineData(".saffron/workflows/release.yaml")]
    [InlineData(".saffron/agents/helper.yml")]
    [InlineData(".saffron/agents/.git/config")]
    [InlineData(".git/config")]
    [InlineData(".saffron/commands.yaml")]
    [InlineData(".saffron/drafts/release.yml")]
    [InlineData(".saffron/agents/missing.md")]
    [InlineData(".saffron/agents/folder.md")]
    [InlineData(".saffron/agents/a.pipe.md")]
    [InlineData(".saffron/agents/linked.md")]
    [InlineData(".saffron/agents/dangling.md")]
    [InlineData(".saffron/skills/linked/SKILL.md")]
    [InlineData("")]
    public async Task Any_other_path_is_refused_with_one_sentence_and_nothing_outside_is_opened(string path)
    {
        WriteAll();
        Write(Home, "agents/helper.md", Mark);
        Write(Home, "skills/linked/SKILL.md", Mark);
        Directory.CreateDirectory(Path.Combine(Work, ".saffron", "agents", "folder.md"));
        Write(Work, ".saffron/agents/a.pipe.md", "not a regular file, as the reader says");
        File.CreateSymbolicLink(Path.Combine(Work, ".saffron", "agents", "linked.md"), Path.Combine(Home, "agents", "helper.md"));
        File.CreateSymbolicLink(Path.Combine(Work, ".saffron", "agents", "dangling.md"), Path.Combine(_folder, "nowhere"));
        Directory.CreateSymbolicLink(Path.Combine(Work, ".saffron", "skills", "linked"), Path.Combine(Home, "skills", "linked"));
        _read.Clear();

        SaffronFileAnswer answer = await CheckAsync(path.Replace("OUTSIDE", _folder, StringComparison.Ordinal).Replace("WORK", Work, StringComparison.Ordinal));

        answer.ShouldBe(new SaffronFileAnswer(answer.Kind, SaffronFileCode.Refused, SaffronFileCheck.RefusedPath));
        _read.ShouldAllBe(read => read.StartsWith(Work + "/", StringComparison.Ordinal));
        _read.ShouldNotContain(read => read.Contains("linked", StringComparison.Ordinal) || read.Contains("dangling", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(".saffron")]
    [InlineData(".saffron/agents")]
    public async Task A_folder_on_the_way_that_is_a_link_or_a_git_folder_is_refused(string folder)
    {
        WriteAll();
        string there = Path.Combine(Work, folder);
        foreach (string entry in (string[])["HEAD", "objects/x", "refs/x"])
        {
            Write(there, entry, "x");
        }

        (await CheckAsync(".saffron/agents/helper.md")).Code.ShouldBe(SaffronFileCode.Refused);
        string moved = Path.Combine(_folder, "moved");
        Directory.Move(there, moved);
        File.Delete(Path.Combine(moved, "HEAD"));
        Directory.CreateSymbolicLink(there, moved);
        _read.Clear();

        (await CheckAsync(".saffron/agents/helper.md")).Code.ShouldBe(SaffronFileCode.Refused);
        _read.ShouldBeEmpty();
    }

    /// <summary>
    /// AC-8: a workflow in the project names an agent from outside, or the project's agent a skill from outside, broken in every way a
    /// loader has a reason for. Only the name, which the checked file gives itself, is told.
    /// </summary>
    [Theory]
    [InlineData("home")]
    [InlineData("shipped")]
    public async Task Nothing_of_a_broken_agent_outside_the_project_is_in_the_answer(string root)
    {
        foreach ((string how, Action<string> broken) in BrokenAgents())
        {
            Reset();
            WriteAll();
            File.Delete(Path.Combine(Work, ".saffron", "agents", "helper.md"));
            broken(root == "home" ? Home : Shipped);

            SaffronFileAnswer answer = await CheckAsync(".saffron/workflows/release.yml");

            answer.Code.ShouldBe(SaffronFileCode.DoesNotLoad, how);
            NothingOutside(answer, how);
            answer.Text.ShouldContain(".saffron/workflows/release.yml, line 3: The agent helper, outside this project, does not load; the user can see why on the Agents and skills screen.", customMessage: how);
        }
    }

    [Theory]
    [InlineData("home", ".saffron/agents/helper.md", ".saffron/agents/helper.md, line 5: The skill notes, outside this project, does not load;")]
    [InlineData("shipped", ".saffron/agents/helper.md", ".saffron/agents/helper.md, line 5: The skill notes, outside this project, does not load;")]
    [InlineData("home", ".saffron/workflows/release.yml", ".saffron/workflows/release.yml, line 3: The agent helper cannot be used: .saffron/agents/helper.md, line 5: The skill notes, outside this project, does not load;")]
    [InlineData("shipped", ".saffron/workflows/release.yml", ".saffron/workflows/release.yml, line 3: The agent helper cannot be used: .saffron/agents/helper.md, line 5: The skill notes, outside this project, does not load;")]
    public async Task Nothing_of_a_broken_skill_outside_the_project_is_in_the_answer(string root, string path, string told)
    {
        foreach ((string how, Action<string> broken) in BrokenSkills())
        {
            Reset();
            WriteAll();
            Directory.Delete(Path.Combine(Work, ".saffron", "skills", "notes"), recursive: true);
            Write(Work, ".saffron/agents/helper.md", "---\nname: helper\ndescription: Helps.\ntools: [Read]\nskills: [notes]\n---\nHelp.\n");
            broken(root == "home" ? Home : Shipped);

            SaffronFileAnswer answer = await CheckAsync(path);

            answer.Code.ShouldBe(SaffronFileCode.DoesNotLoad, how);
            NothingOutside(answer, how);
            answer.Text.ShouldContain(told, customMessage: how);
        }
    }

    /// <summary>AC-8: an outside agent's own broken skill, and a linked project folder that falls through to the home agent.</summary>
    [Fact]
    public async Task Nothing_of_an_outside_agents_own_broken_skill_is_in_the_answer()
    {
        foreach ((string how, Action<string> broken) in BrokenSkills())
        {
            Reset();
            WriteAll();
            Directory.Delete(Path.Combine(Work, ".saffron", "agents"), recursive: true);
            Directory.CreateSymbolicLink(Path.Combine(Work, ".saffron", "agents"), Path.Combine(Home, "agents"));
            Write(Home, "agents/helper.md", $"---\nname: helper\ndescription: {Mark}\ntools: [Read]\nskills: [notes]\n---\n{Mark}\n");
            broken(Home);

            SaffronFileAnswer answer = await CheckAsync(".saffron/workflows/release.yml");

            answer.Code.ShouldBe(SaffronFileCode.DoesNotLoad, how);
            NothingOutside(answer, how);
            answer.Text.ShouldContain("\n.saffron/workflows/release.yml, line 3: The agent helper, outside this project, does not load; the user can see why on the Agents and skills screen.\n", customMessage: how);
        }
    }

    /// <summary>AC-8: the agent outside loads, and the workflow does not agree with what it returns: only the workflow's own words are told.</summary>
    [Theory]
    [InlineData("  - id: ship\n    publish:\n      pull_request: { body_from: first.gone }\n", "line 5: body_from names first.gone, which first does not return.")]
    [InlineData("  - report:\n      from: all\n      headline: { title: Review, field: first.gone }\n", "line 5: first.gone is not a one_of or boolean field that first returns, so a headline cannot name it.")]
    public async Task Nothing_of_an_outside_agent_that_loads_is_in_the_answer(string step, string told)
    {
        WriteAll();
        File.Delete(Path.Combine(Work, ".saffron", "agents", "helper.md"));
        Write(Home, "agents/helper.md", $"---\nname: helper\ndescription: {Mark}\ntools: [Read]\nreturns:\n  {Mark.Replace('-', '_')}: {{ type: text }}\n---\n{Mark}\n");
        Write(Work, ".saffron/workflows/release.yml", "name: Release\nsteps:\n  - id: first\n    agent: helper\n" + step);

        SaffronFileAnswer answer = await CheckAsync(".saffron/workflows/release.yml");

        NothingOutside(answer, step);
        answer.Text.ShouldNotContain(Mark.Replace('-', '_'));
        answer.Text.ShouldContain(told);
    }

    /// <summary>
    /// A file in the project that is not simply read: one sentence for them all, with no name of what was found. What a problem quotes
    /// is told only when the loader says it is the checked file's own (the review of feature 0038).
    /// </summary>
    [Fact]
    public async Task A_file_that_cannot_simply_be_read_is_one_sentence_with_no_entrys_name()
    {
        foreach ((string how, string path, Action broken) in (IEnumerable<(string, string, Action)>)
        [
            ("a link beside SKILL.md", ".saffron/skills/notes/SKILL.md", () => File.CreateSymbolicLink(Path.Combine(Work, ".saffron", "skills", "notes", Mark), "/" + Mark)),
            ("what is no regular file beside it", ".saffron/skills/notes/SKILL.md", () => Write(Work, $".saffron/skills/notes/{Mark}.pipe.md", Mark)),
            ("a skill's link, for the agent that lists it", ".saffron/agents/lister.md", () => File.CreateSymbolicLink(Path.Combine(Work, ".saffron", "skills", "notes", Mark), "/" + Mark)),
            ("an agent not to be read", ".saffron/agents/helper.md", () => NotToBeRead(Path.Combine(Work, ".saffron", "agents", "helper.md"))),
            ("a workflow not to be read", ".saffron/workflows/release.yml", () => NotToBeRead(Path.Combine(Work, ".saffron", "workflows", "release.yml"))),
            ("commands not to be read", ".saffron/commands.yml", () => NotToBeRead(Path.Combine(Work, ".saffron", "commands.yml"))),
            ("commands a link, for the workflow that runs one", ".saffron/workflows/runs.yml", LinkedCommands),
        ])
        {
            Reset();
            WriteAll();
            Write(Work, ".saffron/agents/lister.md", "---\nname: lister\ndescription: Lists.\ntools: [Read]\nskills: [notes]\n---\nList.\n");
            Write(Work, ".saffron/workflows/runs.yml", "name: Runs\nsteps:\n  - id: test\n    run: project.commands.check\n");
            broken();

            SaffronFileAnswer answer = await CheckAsync(path);

            answer.Code.ShouldBe(SaffronFileCode.DoesNotLoad, how);
            NothingOutside(answer, how);
            answer.Text.ShouldContain(DefinitionStore.NotSimplyRead, customMessage: how);
            answer.Text.ShouldNotContain("symlink", customMessage: how);
        }

        void NotToBeRead(string file)
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(file, UnixFileMode.None);
            }
        }

        void LinkedCommands()
        {
            File.Delete(Path.Combine(Work, ".saffron", "commands.yml"));
            File.CreateSymbolicLink(Path.Combine(Work, ".saffron", "commands.yml"), "/" + Mark);
        }
    }

    [Fact]
    public async Task Hidden_characters_are_marks_and_the_fence_is_longer_than_any_in_the_reason()
    {
        WriteAll();
        Write(Work, ".saffron/agents/helper.md", "---\nname: helper\ndescription: Helps.\ntools: [Read]\nmodel: \"a\\u202E```b\"\n---\nHelp.\n");

        (await CheckAsync(".saffron/agents/helper.md")).Text.ShouldEndWith("\n````\n.saffron/agents/helper.md, line 5: This provider doesn't offer the model a\uFFFD```b.\n````");
    }

    [Theory]
    [InlineData("b")]
    [InlineData("`")]
    [InlineData("\U0001F600")]
    public void A_long_reason_is_cut_inside_its_fence(string repeated)
    {
        // AC-11: at most 2,000 characters, the fence and what is said around it included.
        string text = SaffronFileCheck.Quoted("Lead.\n", string.Concat(Enumerable.Repeat(repeated, 5000)));

        text.Length.ShouldBeInRange(repeated == "`" ? 0 : SaffronFileCheck.LongestAnswer - 2, SaffronFileCheck.LongestAnswer);
        string fence = text["Lead.\n".Length..text.IndexOf('\n', "Lead.\n".Length)];
        fence.Trim('`').ShouldBeEmpty();
        text.ShouldEndWith("…\n" + fence);
        text.EnumerateRunes().ShouldNotContain(System.Text.Rune.ReplacementChar);
    }

    [Fact]
    public async Task A_check_writes_nothing()
    {
        // AC-9, for the folders: the working folder and both outside roots are as they were.
        WriteAll();
        Write(Home, "agents/other.md", Agent);
        string before = Snapshot();

        foreach (string path in (string[])[".saffron/agents/helper.md", ".saffron/workflows/release.yml", ".saffron/skills/notes/SKILL.md", ".saffron/commands.yml", ".saffron/agents/missing.md"])
        {
            await CheckAsync(path);
        }

        Snapshot().ShouldBe(before);
    }

    private string Snapshot() => string.Join('\n', Directory.EnumerateFileSystemEntries(_folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
        .Select(entry => $"{entry} {File.GetLastWriteTimeUtc(entry):O} {(File.Exists(entry) ? File.ReadAllText(entry) : string.Empty)}"));

    /// <summary>Every way an agent's file is refused, each with the mark in all it can be in.</summary>
    private static IEnumerable<(string How, Action<string> Broken)> BrokenAgents()
    {
        void With(string root, string text) => Write(root, "agents/helper.md", text);
        yield return ("no front matter", root => With(root, Mark));
        yield return ("not YAML", root => With(root, $"---\nname: [{Mark}\n---\n{Mark}\n"));
        yield return ("an unknown key", root => With(root, $"---\nname: helper\n{Mark}: x\n---\n{Mark}\n"));
        yield return ("another name", root => With(root, $"---\nname: {Mark}\ndescription: {Mark}\n---\n{Mark}\n"));
        yield return ("an unknown tool", root => With(root, $"---\nname: helper\ndescription: {Mark}\ntools: [{Mark}]\n---\n{Mark}\n"));
        yield return ("a model not offered", root => With(root, $"---\nname: helper\ndescription: {Mark}\nmodel: {Mark}\n---\n{Mark}\n"));
        yield return ("a returned field", root => With(root, $"---\nname: helper\ndescription: {Mark}\nreturns:\n  summary: {{ type: {Mark} }}\n---\n{Mark}\n"));
        yield return ("a skill that is not there", root => With(root, $"---\nname: helper\ndescription: {Mark}\ntools: [Read]\nskills: [{Mark}]\n---\n{Mark}\n"));
        yield return ("writes and does not read", root => With(root, $"---\nname: helper\ndescription: {Mark}\ntools: [Write]\n---\n{Mark}\n"));
        yield return ("not text", NotText);
        void NotText(string root)
        {
            With(root, Mark);
            File.WriteAllBytes(Path.Combine(root, "agents", "helper.md"), [.. Encoding.ASCII.GetBytes(Mark), 0xFF, 0xFE]);
        }

        yield return ("too large", root => With(root, Mark + new string('x', DefinitionStore.MaxAgentBytes)));
        yield return ("a link", ALink);
        void ALink(string root)
        {
            Write(root, Mark + ".md", Mark);
            Directory.CreateDirectory(Path.Combine(root, "agents"));
            File.CreateSymbolicLink(Path.Combine(root, "agents", "helper.md"), Path.Combine(root, Mark + ".md"));
        }

        yield return ("not to be read", NotToBeRead);
        void NotToBeRead(string root)
        {
            With(root, Mark);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(Path.Combine(root, "agents", "helper.md"), UnixFileMode.None);
            }
        }
    }

    private static IEnumerable<(string How, Action<string> Broken)> BrokenSkills()
    {
        void With(string root, string text) => Write(root, "skills/notes/SKILL.md", text);
        yield return ("no front matter", root => With(root, Mark));
        yield return ("another name", root => With(root, $"---\nname: {Mark}\ndescription: {Mark}\n---\n{Mark}\n"));
        yield return ("an unknown key", root => With(root, $"---\nname: notes\n{Mark}: x\n---\n{Mark}\n"));
        yield return ("no SKILL.md", root => Write(root, $"skills/notes/{Mark}.md", Mark));
        yield return ("a link in it", ALinkInIt);
        void ALinkInIt(string root)
        {
            With(root, Skill);
            File.CreateSymbolicLink(Path.Combine(root, "skills", "notes", Mark), "/" + Mark);
        }

        yield return ("a linked folder", ALinkedFolder);
        void ALinkedFolder(string root)
        {
            Directory.CreateDirectory(Path.Combine(root, "skills"));
            Directory.CreateSymbolicLink(Path.Combine(root, "skills", "notes"), Path.Combine(root, Mark));
        }

        yield return ("too deep", TooDeep);
        void TooDeep(string root)
        {
            With(root, Skill);
            Write(root, "skills/notes/" + string.Concat(Enumerable.Repeat(Mark + "/", DefinitionStore.MaxSkillDepth + 1)) + "x", Mark);
        }
    }

    private void NothingOutside(SaffronFileAnswer answer, string how)
    {
        answer.Text.ShouldNotContain(Mark, customMessage: how);
        answer.Text.ShouldNotContain(_folder, customMessage: how);
        answer.Text.ShouldNotContain("Saffron/", Case.Sensitive, how);
    }

    private void WriteAll()
    {
        Write(Work, ".saffron/agents/helper.md", Agent);
        Write(Work, ".saffron/workflows/release.yml", Workflow);
        Write(Work, ".saffron/skills/notes/SKILL.md", Skill);
        Write(Work, ".saffron/commands.yml", "check: npm test\n");
    }

    private void Reset()
    {
        foreach (string folder in Directory.GetDirectories(_folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        Directory.CreateDirectory(Work);
    }

    private static void Write(string root, string path, string text)
    {
        string file = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private Task<SaffronFileAnswer> CheckAsync(string path) => _check.CheckAsync(Work, Roots, path, scratchpad: false, Token);
}
