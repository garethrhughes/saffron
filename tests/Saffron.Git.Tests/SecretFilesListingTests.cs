using Saffron.Core.Commands;
using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>Feature 0056, AC-20a: a real git says which files the last commit holds, by their path on the host, whatever the ignore files and the index say.</summary>
[HostOnly(HostNeed.RealGit)]
public sealed class SecretFilesListingTests : IDisposable
{
    private readonly GitSandbox _sandbox = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _sandbox.Dispose();

    [Fact]
    public async Task Only_what_the_last_commit_holds_is_committed_from_any_folder_of_the_repository()
    {
        string repository = _sandbox.Repository();
        Directory.CreateDirectory(Path.Combine(repository, "sub"));
        File.WriteAllText(Path.Combine(repository, ".env.example"), "x");
        File.WriteAllText(Path.Combine(repository, "sub", ".env.example"), "x");
        _sandbox.Commit(repository, "examples");
        File.WriteAllText(Path.Combine(repository, ".env"), "x");

        // What an agent could do: say that it isn't ignored, and stage it.
        File.WriteAllText(Path.Combine(repository, ".gitignore"), "!.env");
        _sandbox.Git(repository, "add", ".env");
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = (await tool.ProbeAsync(Path.Combine(repository, "sub"), Token)).ShouldBeOfType<Repository>().Facts;

        IReadOnlySet<string>? committed = await new SecretFiles(tool, facts).CommittedAsync([], Token);

        committed!.Where(path => Path.GetFileName(path).StartsWith(".env", StringComparison.Ordinal)).Order(StringComparer.Ordinal)
            .ShouldBe([Path.Combine(repository, ".env.example"), Path.Combine(repository, "sub", ".env.example")]);
    }

    /// <summary>Three work trees of one repository, each on a commit of its own: the thread's, the main one, and the one the command starts in.</summary>
    [Fact]
    public async Task Each_work_tree_is_judged_by_its_own_last_commit()
    {
        string main = _sandbox.Repository();
        string own = Path.Combine(_sandbox.Root, "own");
        string started = Path.Combine(_sandbox.Root, "started");
        _sandbox.Git(main, "worktree", "add", "-q", "--detach", own);
        _sandbox.Git(main, "worktree", "add", "-q", "--detach", started);
        foreach ((string tree, string name) in ((string, string)[])[(main, ".env.main"), (own, ".env.own"), (started, ".env.started")])
        {
            File.WriteAllText(Path.Combine(tree, name), "x");
            _sandbox.Commit(tree, name);
        }

        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = (await tool.ProbeAsync(own, Token)).ShouldBeOfType<Repository>().Facts;

        IReadOnlySet<string>? committed = await new SecretFiles(tool, facts).CommittedAsync([new LinkedWorktree(started, Path.Combine(main, ".git", "worktrees", "started"))], Token);

        committed!.Where(path => Path.GetFileName(path).StartsWith(".env", StringComparison.Ordinal)).Order(StringComparer.Ordinal)
            .ShouldBe(((string[])[Path.Combine(main, ".env.main"), Path.Combine(own, ".env.own"), Path.Combine(started, ".env.started")]).Order(StringComparer.Ordinal));
    }
}
