using System.Text;
using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// The user's git settings where an agent can write (owner, 2026-12-23; ADR 0075, amendment 7, point 7): a file git reads them from, or one they
/// include, in one of the project's folders can gain a filter or a hook between Saffron's look and git's run. So no worktree is made there, and one
/// that is there is neither looked at nor removed with git.
/// </summary>
[HostOnly(HostNeed.RealGit)]
public sealed class SettingsInProjectTests : IDisposable
{
    private const string Branch = "saffron/h-000001";

    private static readonly string[] Changing = ["worktree", "reset", "branch", "update-ref"];

    private readonly GitSandbox _sandbox = new();
    private readonly List<string> _started = [];

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    private string Settings => Path.Combine(_sandbox.Home, ".gitconfig");

    private string Worktree => _sandbox.Combine("wt");

    /// <summary>Saffron's git; <paramref name="before"/> is told each call's subcommand once its environment is made and before git starts.</summary>
    private Task<GitTool> ToolAsync(Action<string>? before = null) => _sandbox.ToolAsync(change: options => options with
    {
        Starting = (arguments, _) =>
        {
            string subcommand = GitCommands.Subcommand(arguments) ?? string.Empty;
            _started.Add(subcommand);
            before?.Invoke(subcommand);
        },
    });

    private static async Task<RepositoryFacts> FactsAsync(GitTool tool, string folder) => (await tool.ProbeAsync(folder, Token)).ShouldBeOfType<Repository>().Facts;

    private Task<WorktreeRecord> AddAsync(GitTool tool, RepositoryFacts facts) => tool.AddWorktreeAsync(facts, "t1", Worktree, Branch, "refs/heads/main", Token);

    private static CommitPlace Checkout(string repository) => new(repository, Path.Combine(repository, ".git"), Path.Combine(repository, ".git"), Branch: null);

    /// <summary>A repository whose committed attributes put its <c>.dat</c> files through the filter <c>mine</c>.</summary>
    private string Filtered(string name = "repo")
    {
        string repository = _sandbox.Repository(name);
        File.WriteAllText(Path.Combine(repository, ".gitattributes"), "*.dat filter=mine\n");
        File.WriteAllText(Path.Combine(repository, "a.dat"), "one\n");
        _sandbox.Commit(repository, "filtered");
        return repository;
    }

    private void Include(string path, string? condition = null) =>
        File.AppendAllText(Settings, (condition is null ? "[include]" : $"[includeIf \"{condition}\"]") + $"\n\tpath = {path}\n");

    /// <summary>Puts a settings file of the user's, or one it includes, where an agent working on <paramref name="project"/> can write, with nothing in it that names a program.</summary>
    private void Place(string how, string project)
    {
        string inProject = Path.Combine(project, "tools", "gitconfig");
        Directory.CreateDirectory(Path.GetDirectoryName(inProject)!);
        switch (how)
        {
            case "included":
                File.WriteAllText(inProject, "[user]\n\tname = Ada Example\n");
                Include(inProject);
                break;
            case "included, empty":
                File.WriteAllText(inProject, string.Empty);
                Include(inProject);
                break;
            case "included, not there yet":
                Include(inProject);
                break;
            case "included for another folder":
                Include(inProject, "gitdir:/nowhere/");
                break;
            case "included by the system's":
                File.WriteAllText(_sandbox.SystemConfiguration, $"[include]\n\tpath = {inProject}\n");
                break;
            case "included from another worktree":
                string other = _sandbox.Combine("other");
                _sandbox.Git(project, "worktree", "add", "-q", "-b", "other", other);
                Include(Path.Combine(other, "gitconfig"));
                break;
            case "a link into it":
                File.WriteAllText(inProject, "[user]\n\tname = Ada Example\n");
                File.CreateSymbolicLink(Settings, inProject);
                break;
            case "a link into it, empty":
                File.WriteAllText(inProject, string.Empty);
                File.CreateSymbolicLink(Settings, inProject);
                break;
            case "a link through it":
                // The file is outside, but the link an agent can point elsewhere is in the project.
                File.WriteAllText(_sandbox.Combine("real.gitconfig"), "[user]\n\tname = Ada Example\n");
                File.CreateSymbolicLink(inProject, _sandbox.Combine("real.gitconfig"));
                File.CreateSymbolicLink(Settings, inProject);
                break;
            case "included by a user's name" or "included by a user's name, empty" or "included by a user's name, not there yet":
                WriteFor(how, inProject);
                Include(GitSandbox.ByUserName(inProject));
                break;
            case "included back through a link" or "included back through a link, empty" or "included back through a link, not there yet":
                // As text the path is ~/gitconfig; git leaves the link to the kernel, which goes to the project's own folder.
                string beside = Path.Combine(project, "gitconfig");
                WriteFor(how, beside);
                File.CreateSymbolicLink(Path.Combine(_sandbox.Home, "link"), Path.GetDirectoryName(inProject)!);
                Include("link/../gitconfig");
                break;
            case "included below git's own folder":
                Include("%(prefix)/../../../../../../../.." + inProject);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(how), how, "No such place.");
        }
    }

    public static TheoryData<string> Places =>
    [
        "included", "included, empty", "included, not there yet", "included for another folder", "included by the system's", "included from another worktree",
        "a link into it", "a link into it, empty", "a link through it",
        "included by a user's name", "included by a user's name, empty", "included by a user's name, not there yet",
        "included back through a link", "included back through a link, empty", "included back through a link, not there yet", "included below git's own folder",
    ];

    private static void WriteFor(string how, string file)
    {
        if (!how.EndsWith("not there yet", StringComparison.Ordinal))
        {
            File.WriteAllText(file, how.EndsWith("empty", StringComparison.Ordinal) ? string.Empty : "[user]\n\tname = Ada Example\n");
        }
    }

    [Theory]
    [MemberData(nameof(Places))]
    public async Task No_worktree_is_made_and_nothing_is_committed_where_the_users_settings_are_in_the_project(string how)
    {
        string project = Filtered();
        Place(how, project);
        GitTool tool = await ToolAsync();
        RepositoryFacts facts = await FactsAsync(tool, project);
        _started.Clear();

        (await Should.ThrowAsync<GitOperationException>(() => AddAsync(tool, facts))).Code.ShouldBe(WorktreeCodes.SettingsInProject);

        _started.ShouldNotContain(subcommand => Changing.Contains(subcommand));
        (Directory.Exists(Worktree), _sandbox.Git(project, "branch", "--list", Branch)).ShouldBe((false, ""));
        File.WriteAllText(Path.Combine(project, "a.txt"), "one\n");
        (await tool.CommitAsync(Checkout(project), [Encoding.UTF8.GetBytes("a.txt")], "Change", new CommitOptions(RunHooks: false), Token))
            .ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.ConfigurationInTree);
    }

    [Fact]
    public async Task Settings_only_the_new_worktree_shows_refuse_its_checkout_and_leave_nothing()
    {
        string project = Filtered();
        File.WriteAllText(_sandbox.Combine("conditional"), $"[include]\n\tpath = {Path.Combine(project, "team.gitconfig")}\n");
        Include(_sandbox.Combine("conditional"), $"gitdir:{project}/.git/worktrees/");
        GitTool tool = await ToolAsync();
        RepositoryFacts facts = await FactsAsync(tool, project);
        _started.Clear();

        (await Should.ThrowAsync<GitOperationException>(() => AddAsync(tool, facts))).Code.ShouldBe(WorktreeCodes.SettingsInProject);

        (Directory.Exists(Worktree), _sandbox.Git(project, "branch", "--list", Branch), _started.Contains("reset")).ShouldBe((false, "", false));
    }

    [Theory]
    [InlineData(".gitconfig")]
    [InlineData(".config/git/config")]
    public async Task A_project_that_is_the_home_folder_gets_no_worktree_even_while_its_settings_file_is_empty(string file)
    {
        string settings = _sandbox.Combine("home", file);
        _sandbox.Repository("home");
        Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
        File.WriteAllText(settings, string.Empty);
        GitTool tool = await ToolAsync();

        (await Should.ThrowAsync<GitOperationException>(async () => await AddAsync(tool, await FactsAsync(tool, _sandbox.Home)))).Code.ShouldBe(WorktreeCodes.SettingsInProject);

        Directory.Exists(Worktree).ShouldBeFalse();
    }

    [Fact]
    public async Task The_systems_own_settings_file_in_the_project_refuses_the_worktree()
    {
        string project = Filtered();
        string settings = Path.Combine(project, "etc", "gitconfig");
        Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
        File.WriteAllText(settings, "[user]\n\tname = Ada Example\n");
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { TestVariables = new Dictionary<string, string> { ["GIT_CONFIG_SYSTEM"] = settings } });
        RepositoryFacts facts = await FactsAsync(tool, project);

        (await Should.ThrowAsync<GitOperationException>(() => AddAsync(tool, facts))).Code.ShouldBe(WorktreeCodes.SettingsInProject);
    }

    [Fact]
    public async Task An_empty_settings_file_in_a_configuration_home_reached_back_through_a_link_refuses_the_worktree()
    {
        // As text the place is home/own/git/config, which is not there; git's file is the project's.
        string project = Filtered();
        string link = Path.Combine(_sandbox.Home, "link");
        Directory.CreateDirectory(Path.Combine(project, "tools"));
        Directory.CreateDirectory(Path.Combine(project, "own", "git"));
        File.WriteAllText(Path.Combine(project, "own", "git", "config"), string.Empty);
        File.CreateSymbolicLink(link, Path.Combine(project, "tools"));
        GitTool tool = await _sandbox.ToolAsync(change: options => options with
        {
            PassThroughEnvironment = new Dictionary<string, string>(options.PassThroughEnvironment) { ["XDG_CONFIG_HOME"] = link + "/../own" },
        });
        RepositoryFacts facts = await FactsAsync(tool, project);

        (await Should.ThrowAsync<GitOperationException>(() => AddAsync(tool, facts))).Code.ShouldBe(WorktreeCodes.SettingsInProject);
    }

    // A project that holds the place of a settings file the user does not have is like any other, and one put there as git starts is not read.

    [Theory]
    [InlineData(".gitconfig", ".config/git/config", "smudge", "reset")]
    [InlineData(".config/git/config", ".gitconfig", "smudge", "reset")]
    [InlineData(".gitconfig", ".config/git/config", "clean", "status")]
    public async Task A_settings_file_made_in_the_project_as_git_starts_is_not_read(string planted, string other, string variable, string before)
    {
        _sandbox.Git(Filtered("home"), "status");
        string? toPlant = null;
        GitTool tool = await ToolAsync(subcommand =>
        {
            if (toPlant is not null && subcommand == before)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(toPlant)!);
                File.WriteAllText(toPlant, $"[filter \"mine\"]\n\t{variable} = {_sandbox.MarkerScript("filter-planted")}\n");
            }
        });
        File.Exists(Path.Combine(_sandbox.Home, other)).ShouldBeFalse();
        RepositoryFacts facts = await FactsAsync(tool, _sandbox.Home);
        toPlant = before == "reset" ? Path.Combine(_sandbox.Home, planted) : null;

        WorktreeRecord made = await AddAsync(tool, facts);
        toPlant = Path.Combine(_sandbox.Home, planted);
        if (before == "status")
        {
            // The same length: only then does git put the file through the filter to compare it.
            File.WriteAllText(Path.Combine(made.Path, "a.dat"), "two\n");
            (await tool.InspectAsync(made, Token)).UncommittedChanges.ShouldBe(1);
        }

        File.Exists(toPlant).ShouldBeTrue();
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Fact]
    public async Task Where_only_one_of_the_two_places_is_in_the_project_the_users_own_file_is_still_read()
    {
        // The project is ~/.config: the settings are in ~/.gitconfig, and a filter there runs as anywhere.
        _sandbox.Git(_sandbox.Home, "config", "--global", "user.name", "Ada Example");
        string project = Filtered(Path.Combine("home", ".config"));
        File.AppendAllText(Settings, $"[filter \"mine\"]\n\tsmudge = {_sandbox.MarkerScript("filter-user")}\n");
        GitTool tool = await ToolAsync();

        await AddAsync(tool, await FactsAsync(tool, project));

        _sandbox.MarkersLeft().ShouldBe(["filter-user"]);
    }

    /// <summary>
    /// Git's own trace is set in the user's settings, to any file, and can hold any text of theirs: a look at a project that holds them would add an
    /// agent's text to a file outside it, such as the user's shell start-up file.
    /// </summary>
    [Theory]
    [InlineData("normalTarget")]
    [InlineData("perfTarget")]
    [InlineData("eventTarget")]
    public async Task No_look_writes_the_trace_that_settings_in_the_project_ask_for(string target)
    {
        string home = _sandbox.Repository("home");
        string trace = _sandbox.Combine("trace");
        File.WriteAllText(Settings, $"[trace2]\n\t{target} = {trace}\n\tconfigParams = x.*\n[x]\n\ty = $(id)\n");
        _sandbox.Git(home, "status");
        File.Exists(trace).ShouldBeTrue("The control: git writes it.");
        File.Delete(trace);
        GitTool tool = await ToolAsync();

        RepositoryFacts facts = await FactsAsync(tool, home);
        await tool.ListBasesAsync(facts, Token);
        await tool.ReadHooksAsync(Checkout(home), Token);
        await tool.ReadTipMessageAsync(Checkout(home), Token);
        await tool.ReadPushDestinationAsync(Checkout(home), Token);
        await GitSandbox.SnapshotAsync(tool, _sandbox.Place(home), 1);
        await Should.ThrowAsync<GitOperationException>(() => AddAsync(tool, facts));

        File.Exists(trace).ShouldBeFalse();
    }

    // One made before the settings came into the project.

    private async Task<(GitTool Tool, WorktreeRecord Made, string Project)> MadeThenIncludedAsync()
    {
        string project = Filtered();
        GitTool tool = await ToolAsync();
        WorktreeRecord made = await AddAsync(tool, await FactsAsync(tool, project));
        File.WriteAllText(Path.Combine(made.Path, "a.dat"), "changed\n");
        string file = Path.Combine(project, "team.gitconfig");
        string program = _sandbox.MarkerScript("planted");
        File.WriteAllText(file, $"[filter \"mine\"]\n\tclean = {program}\n[hook \"tx\"]\n\tcommand = {program}\n\tevent = reference-transaction\n\tevent = post-index-change\n");
        Include(file);
        _started.Clear();
        return (tool, made, project);
    }

    /// <summary>Moves the user's settings into a file outside that git includes for one git folder alone; for none, leaves them.</summary>
    private void ShowOnlyFor(string? gitFolder, string project)
    {
        if (gitFolder is not null)
        {
            string outside = _sandbox.Combine("conditional");
            File.Move(Settings, outside);
            Include(outside, "gitdir:" + Path.Combine(project, gitFolder));
        }
    }

    private async Task NotLookedAtAsync(GitTool tool, WorktreeRecord made)
    {
        WorktreeFacts facts = await tool.InspectAsync(made, Token);

        (facts.SettingsInProject, facts.ChangesChecked, _started.Contains("status")).ShouldBe((true, false, false));
    }

    [Fact]
    public async Task A_worktree_already_there_is_not_looked_at_and_its_changes_are_not_known()
    {
        (GitTool tool, WorktreeRecord made, _) = await MadeThenIncludedAsync();

        WorktreeFacts facts = await tool.InspectAsync(made, Token);

        (facts.Present, facts.ChangesChecked, facts.SettingsInProject, facts.RemovalRefused, facts.FiltersReachTree).ShouldBe((true, false, true, false, false));
        (_started.Contains("status"), _sandbox.MarkersLeft().Count).ShouldBe((false, 0));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(".git")]
    [InlineData(".git/worktrees/wt")]
    public async Task The_users_removal_deletes_the_folder_without_git_and_leaves_the_branch(string? shownOnlyFor)
    {
        (GitTool tool, WorktreeRecord made, string project) = await MadeThenIncludedAsync();
        ShowOnlyFor(shownOnlyFor, project);
        await NotLookedAtAsync(tool, made);

        (await tool.RemoveAsync(made, deleteBranch: true, Token)).ShouldBe(new GitOutcome(WorktreeRemoved: true, BranchDeleted: false, WorktreeCodes.SettingsInProject));

        _started.ShouldNotContain(subcommand => Changing.Contains(subcommand));
        (Directory.Exists(made.Path), Directory.Exists(Path.Combine(project, ".git", "worktrees", "wt")), _sandbox.MarkersLeft().Count).ShouldBe((false, false, 0));
        _sandbox.Git(project, "rev-parse", Branch).Trim().ShouldBe(made.BaseCommit);
    }

    [Theory]
    [InlineData(null)]
    // Each of its two looks refuses what it alone is shown: the common folder, and the worktree's own.
    [InlineData(".git")]
    [InlineData(".git/worktrees/wt")]
    public async Task The_removal_after_a_merge_keeps_the_worktree(string? shownOnlyFor)
    {
        (GitTool tool, WorktreeRecord made, string project) = await MadeThenIncludedAsync();
        ShowOnlyFor(shownOnlyFor, project);

        (await tool.RemoveCleanAsync(made, Token)).ShouldBe(new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, WorktreeCodes.SettingsInProject));

        _started.ShouldNotContain(subcommand => Changing.Contains(subcommand));
        (File.ReadAllText(Path.Combine(made.Path, "a.dat")), _sandbox.MarkersLeft().Count).ShouldBe(("changed\n", 0));
        await NotLookedAtAsync(tool, made);
    }

    [Fact]
    public async Task Keeping_the_worktree_when_the_thread_goes_unlocks_it_and_runs_nothing()
    {
        (GitTool tool, WorktreeRecord made, string project) = await MadeThenIncludedAsync();

        (await tool.UnlockAsync(made, Token)).Code.ShouldBeNull();

        Directory.Exists(made.Path).ShouldBeTrue();
        _sandbox.MarkersLeft().ShouldBeEmpty();
        File.Exists(Path.Combine(project, ".git", "worktrees", "wt", "locked")).ShouldBeFalse();
    }
}
