using System.Text;
using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// The PATH git's programs are found by: no folder that is relative to where a program runs, which is the work tree, and none an agent can
/// write, so a gpg, git-lfs or ssh put there is never the one git runs.
/// </summary>
[HostOnly(HostNeed.RealGit)]
public sealed class SearchPathTests : IDisposable
{
    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    private static CommitPlace Checkout(string repository) => new(repository, Path.Combine(repository, ".git"), Path.Combine(repository, ".git"), Branch: null);

    /// <summary>A repository with a changed file, and a filter that is git-lfs by its bare name.</summary>
    private string Repository(bool required)
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "config", "--global", "user.name", "Ada Example");
        _sandbox.Git(repository, "config", "--global", "user.email", "ada@example.invalid");
        _sandbox.Git(repository, "config", "--global", "filter.lfs.clean", "git-lfs clean -- %f");
        if (required)
        {
            _sandbox.Git(repository, "config", "--global", "filter.lfs.required", "true");
        }

        File.WriteAllText(Path.Combine(repository, ".gitattributes"), "*.dat filter=lfs\n");
        File.WriteAllText(Path.Combine(repository, "a.dat"), "one\n");
        return repository;
    }

    private Task<GitTool> ToolAsync(string path) => _sandbox.ToolAsync(change: options => options with
    {
        PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = path, ["HOME"] = _sandbox.Home },
    });

    private static Task<GitCommitOutcome> CommitAsync(GitTool tool, string repository) =>
        tool.CommitAsync(Checkout(repository), [Encoding.UTF8.GetBytes("a.dat")], "Change", new CommitOptions(RunHooks: false), Token);

    [Theory]
    [InlineData("./node_modules/.bin:PATH")]
    [InlineData("node_modules/.bin:PATH")]
    [InlineData("TREE/node_modules/.bin:PATH")]
    [InlineData("LINK:PATH")]
    public async Task A_program_an_agent_put_on_the_path_is_not_the_one_git_runs(string path)
    {
        string repository = Repository(required: true);
        string planted = Path.Combine(repository, "node_modules", ".bin");
        _sandbox.MarkerScript("filter-planted", Path.Combine(planted, "git-lfs"));
        string link = _sandbox.Combine("bin-link");
        File.CreateSymbolicLink(link, planted);
        string own = _sandbox.Combine("own-bin");
        _sandbox.MarkerScript("filter-own", Path.Combine(own, "git-lfs"));
        GitTool tool = await ToolAsync(
            path.Replace("TREE", repository, StringComparison.Ordinal).Replace("LINK", link, StringComparison.Ordinal).Replace("PATH", own + ":" + _sandbox.PathValue, StringComparison.Ordinal));

        (await CommitAsync(tool, repository)).ShouldBeOfType<GitCommitMade>();

        _sandbox.MarkersLeft().ShouldBe(["filter-own"]);
    }

    /// <summary>
    /// A PATH with git and what the marker scripts run, and nothing else: a machine with a real git-lfs on its PATH would find that one, as
    /// it should.
    /// </summary>
    private string PathWithoutGitLfs()
    {
        string tools = _sandbox.Combine("tools");
        Directory.CreateDirectory(tools);
        foreach (string name in (string[])["git", "cat", "touch"])
        {
            string found = _sandbox.PathValue.Split(':').Select(folder => Path.Combine(folder, name)).First(File.Exists);
            File.CreateSymbolicLink(Path.Combine(tools, name), found);
        }

        return tools;
    }

    [Theory]
    [InlineData(true)]
    // Git goes on without a filter that is not required, and commits the file as it is: not when Saffron is why it was not found.
    [InlineData(false)]
    public async Task A_program_only_found_in_a_folder_left_out_refuses_the_commit_and_says_so(bool required)
    {
        string repository = Repository(required);
        string head = _sandbox.Git(repository, "rev-parse", "HEAD");
        _sandbox.MarkerScript("filter-planted", Path.Combine(repository, "node_modules", ".bin", "git-lfs"));
        GitTool tool = await ToolAsync("./node_modules/.bin:" + PathWithoutGitLfs());

        GitCommitRefused refused = (await CommitAsync(tool, repository)).ShouldBeOfType<GitCommitRefused>();

        refused.Code.ShouldBe(CommitCodes.ProgramLeftOut);
        (_sandbox.Git(repository, "rev-parse", "HEAD"), _sandbox.Git(repository, "diff", "--cached", "--name-only"), _sandbox.MarkersLeft().Count).ShouldBe((head, "", 0));
    }

    [Fact]
    public async Task A_signing_program_only_found_in_a_folder_left_out_is_said_too()
    {
        string repository = Repository(required: false);
        File.Delete(Path.Combine(repository, ".gitattributes"));
        _sandbox.Git(repository, "config", "--global", "commit.gpgSign", "true");
        _sandbox.Git(repository, "config", "--global", "gpg.program", "my-signer");
        _sandbox.MarkerScript("signer", Path.Combine(repository, "bin", "my-signer"));
        GitTool tool = await ToolAsync("bin:" + _sandbox.PathValue);

        (await CommitAsync(tool, repository)).ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.ProgramLeftOut);

        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Fact]
    public async Task An_ssh_only_found_in_a_folder_left_out_refuses_the_push_and_says_so()
    {
        string repository = Repository(required: false);
        _sandbox.Git(repository, "remote", "add", "origin", "ssh://git@example.invalid/a/b.git");
        _sandbox.Git(repository, "config", "--global", "core.sshCommand", "my-ssh");
        _sandbox.MarkerScript("ssh", Path.Combine(repository, "bin", "my-ssh"));
        GitTool tool = await ToolAsync(Path.Combine(repository, "bin") + ":" + _sandbox.PathValue);
        PushDestination destination = (await tool.ReadPushDestinationAsync(Checkout(repository), Token)).ShouldBeOfType<PushDestinationFound>().Destination;

        GitPushRefused refused = (await tool.PushAsync(Checkout(repository), destination, new PushOptions(RunHooks: false), Token)).ShouldBeOfType<GitPushRefused>();

        refused.Code.ShouldBe(PushCodes.ProgramLeftOut);
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/home/ada/.asdf/shims:/home/ada/.nvm/versions/node/v24.1.0/bin:/home/ada/.pyenv/shims:/usr/bin:/bin", null)]
    [InlineData("/usr/bin:./node_modules/.bin:/bin", "/usr/bin:/bin")]
    [InlineData(":/usr/bin::/bin:", "/usr/bin:/bin")]
    // direnv's PATH_add bin in the project, beside its own.
    [InlineData("TREE/bin:/home/ada/tools:/usr/bin", "/home/ada/tools:/usr/bin")]
    [InlineData("/usr/..TREE/bin:/usr/bin", "/usr/bin")]
    [InlineData("TREE-tools/bin:/usr/bin", null)]
    // Nothing left: the system's own, never an unset PATH, which each program reads its own way.
    [InlineData(".:bin", "/usr/bin:/bin")]
    public void The_path_keeps_every_other_folder_in_its_order(string path, string? expected)
    {
        string repository = _sandbox.Repository();
        string written = path.Replace("TREE", repository, StringComparison.Ordinal);

        SearchPath.Clean(written, AgentTrees.Of(Checkout(repository))).ShouldBe(expected ?? written);
    }

    [Fact]
    public async Task No_call_of_git_is_given_a_relative_folder_whatever_it_is_for()
    {
        List<string> paths = [];
        GitTool tool = await _sandbox.ToolAsync(change: options => options with
        {
            PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = "./bin::" + _sandbox.PathValue, ["HOME"] = _sandbox.Home },
            Starting = (_, environment) => paths.Add(environment["PATH"]),
        });
        string repository = Repository(required: false);
        RepositoryFacts facts = (await tool.ProbeAsync(repository, Token)).ShouldBeOfType<Repository>().Facts;
        await tool.ListBasesAsync(facts, Token);
        await tool.ReadHooksAsync(Checkout(repository), Token);

        paths.ShouldNotBeEmpty();
        paths.ShouldAllBe(path => path == _sandbox.PathValue);
    }
}
