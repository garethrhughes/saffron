using System.Text;
using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Feature 0036, AC-17: the names the commits waiting to be pushed change, read locally between two commits, so the panel can warn when
/// they touch GitHub Actions. Against real repositories in a temporary folder.
/// </summary>
[HostOnly(HostNeed.RealGit)]
public sealed class NamesChangedTests : IDisposable
{
    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    private static CommitPlace Checkout(string repository) => new(repository, Path.Combine(repository, ".git"), Path.Combine(repository, ".git"), "main");

    private string Head(string repository) => _sandbox.Git(repository, "rev-parse", "HEAD").Trim();

    private void CommitAll(string repository, string message)
    {
        _sandbox.Git(repository, "add", "-A");
        _sandbox.Git(repository, "-c", GitSandbox.Identity, "-c", GitSandbox.Email, "commit", "-q", "-m", message);
    }

    private static string Names(IReadOnlyList<ReadOnlyMemory<byte>>? names) => string.Join(",", names!.Select(name => Encoding.UTF8.GetString(name.Span)));

    [Fact]
    public async Task Every_name_the_commits_between_change_is_read_a_rename_by_both_names()
    {
        string repository = _sandbox.Repository();
        File.WriteAllText(Path.Combine(repository, "old.txt"), "same text\nfor a rename\n");
        CommitAll(repository, "old");
        string from = Head(repository);
        Directory.CreateDirectory(Path.Combine(repository, ".github", "workflows"));
        File.WriteAllText(Path.Combine(repository, ".github", "workflows", "ci.yml"), "on: push\n");
        CommitAll(repository, "ci");
        _sandbox.Git(repository, "mv", "old.txt", "new.txt");
        CommitAll(repository, "rename");
        GitTool tool = await _sandbox.ToolAsync();

        IReadOnlyList<ReadOnlyMemory<byte>>? names = await tool.ReadNamesChangedAsync(Checkout(repository), from, Head(repository), Token);

        Names(names).ShouldBe(".github/workflows/ci.yml,new.txt,old.txt");
    }

    [Fact]
    public async Task The_same_commit_twice_changes_no_name()
    {
        string repository = _sandbox.Repository();
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.ReadNamesChangedAsync(Checkout(repository), Head(repository), Head(repository), Token))!.Count.ShouldBe(0);
    }

    [Theory]
    [InlineData("--output=/tmp/x")]
    [InlineData("HEAD")]
    [InlineData("")]
    public async Task Anything_but_two_object_ids_is_not_given_to_git(string from)
    {
        string repository = _sandbox.Repository();
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.ReadNamesChangedAsync(Checkout(repository), from, Head(repository), Token)).ShouldBeNull();
    }

    [Fact]
    public async Task A_commit_the_repository_does_not_have_reads_nothing()
    {
        string repository = _sandbox.Repository();
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.ReadNamesChangedAsync(Checkout(repository), new string('b', 40), Head(repository), Token)).ShouldBeNull();
    }
}
