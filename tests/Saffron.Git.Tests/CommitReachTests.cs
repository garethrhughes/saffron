using System.Text;
using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Issue #47 (infosec over feature 0035, R-086): the commit runs the user's signing program and filters as the user, so what the push
/// refuses the commit refuses too: a program, or a configuration file, inside the work tree, which an agent can write. The user's own
/// signing program, git-lfs and git-crypt, outside the tree, still run: each is a stand-in here.
/// </summary>
[HostOnly(HostNeed.RealGit)]
public sealed class CommitReachTests : IDisposable
{
    private const string Pointer = "stand-in pointer\n";

    private readonly GitSandbox _sandbox = new();

    public CommitReachTests() =>
        File.WriteAllText(UserConfigFile, "[user]\n\tname = Ada Example\n\temail = ada@example.invalid\n");

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    private string UserConfigFile => Path.Combine(_sandbox.Home, ".gitconfig");

    private static CommitPlace Checkout(string repository) => new(repository, Path.Combine(repository, ".git"), Path.Combine(repository, ".git"), Branch: null);

    private string Head(string repository) => _sandbox.Git(repository, "rev-parse", "HEAD").Trim();

    private string Changed()
    {
        string repository = _sandbox.Repository();
        File.WriteAllText(Path.Combine(repository, "a.dat"), "one\n");
        return repository;
    }

    private static Task<GitCommitOutcome> CommitAsync(GitTool tool, string repository, params string[] paths) => tool.CommitAsync(
        Checkout(repository), [.. paths.Select(path => (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes(path))], "Change", new CommitOptions(RunHooks: false), Token);

    /// <summary>The commit refused with <paramref name="code"/>: no commit, nothing staged, no program run.</summary>
    private async Task RefusedAsync(string repository, string code)
    {
        string before = Head(repository);
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await CommitAsync(tool, repository, "a.dat");

        outcome.ShouldBe(new GitCommitRefused(code, Reason: null));
        (Head(repository), _sandbox.Git(repository, "diff", "--cached", "--name-only"), string.Join(',', _sandbox.MarkersLeft())).ShouldBe((before, "", ""));
    }

    [Theory]
    [InlineData("[gpg]\n\tprogram = PROGRAM\n")]
    [InlineData("[gpg]\n\tformat = ssh\n[gpg \"ssh\"]\n\tprogram = PROGRAM\n[user]\n\tsigningKey = key::ssh-ed25519 AAAA\n")]
    [InlineData("[gpg]\n\tformat = ssh\n[gpg \"ssh\"]\n\tdefaultKeyCommand = PROGRAM\n")]
    public async Task A_signing_program_in_the_tree_refuses_a_signed_commit(string signing)
    {
        string repository = Changed();
        string program = _sandbox.MarkerScript("signer", Path.Combine(repository, "tools", "sign.sh"));
        File.AppendAllText(UserConfigFile, "[commit]\n\tgpgSign = true\n" + signing.Replace("PROGRAM", program, StringComparison.Ordinal));

        await RefusedAsync(repository, CommitCodes.RepositoryUnsupported);
    }

    [Theory]
    [InlineData("clean")]
    [InlineData("smudge")]
    [InlineData("process")]
    public async Task A_filter_of_the_users_whose_program_is_in_the_tree_refuses_the_commit(string variable)
    {
        string repository = Changed();
        _sandbox.MarkerScript("filter-tree", Path.Combine(repository, "tools", "filter.sh"));
        File.WriteAllText(Path.Combine(repository, ".gitattributes"), "*.dat filter=mine\n");
        File.AppendAllText(UserConfigFile, $"[filter \"mine\"]\n\t{variable} = ./tools/filter.sh %f\n");

        await RefusedAsync(repository, CommitCodes.RepositoryUnsupported);
    }

    [Fact]
    public async Task A_filter_from_a_file_of_the_tree_the_user_includes_refuses_the_commit_and_says_the_configuration_is_there()
    {
        // The program itself is outside: an agent need only name it in the included file, and pick it in .gitattributes.
        string repository = Changed();
        File.WriteAllText(Path.Combine(repository, "team.gitconfig"), $"[filter \"mine\"]\n\tclean = {_sandbox.MarkerScript("filter-outside")}\n");
        File.WriteAllText(Path.Combine(repository, ".gitattributes"), "*.dat filter=mine\n");
        File.AppendAllText(UserConfigFile, $"[include]\n\tpath = {Path.Combine(repository, "team.gitconfig")}\n");

        await RefusedAsync(repository, CommitCodes.ConfigurationInTree);
    }

    [Fact]
    public async Task A_project_that_is_the_home_folder_refuses_the_commit_and_the_push_for_the_configuration_in_it()
    {
        _sandbox.Git(_sandbox.Home, "init", "-q", "-b", "main");
        _sandbox.Git(_sandbox.Home, "commit", "-q", "--allow-empty", "-m", "first");
        _sandbox.Git(_sandbox.Home, "remote", "add", "origin", "https://example.invalid/a.git");
        File.WriteAllText(Path.Combine(_sandbox.Home, "a.dat"), "one\n");

        await RefusedAsync(_sandbox.Home, CommitCodes.ConfigurationInTree);
        GitTool tool = await _sandbox.ToolAsync();
        (await tool.ReadPushDestinationAsync(Checkout(_sandbox.Home), Token)).ShouldBe(new PushDestinationUnavailable(PushUnavailableCodes.ConfigurationInTree));
    }

    // The user's own, outside the tree.

    [Fact]
    public async Task A_signed_commit_with_the_users_own_program_is_made_and_signed()
    {
        string repository = Changed();
        string signer = _sandbox.Combine("bin", "gpg-stand-in");
        Directory.CreateDirectory(Path.GetDirectoryName(signer)!);
        GitSandbox.WriteExecutable(signer, "#!/bin/sh\ncat > /dev/null\nprintf '\\n[GNUPG:] SIG_CREATED D\\n' >&2\nprintf -- '-----BEGIN PGP SIGNATURE-----\\nstand-in\\n-----END PGP SIGNATURE-----\\n'\n");
        File.AppendAllText(UserConfigFile, $"[commit]\n\tgpgSign = true\n[gpg]\n\tprogram = {signer}\n");
        GitTool tool = await _sandbox.ToolAsync();

        (await CommitAsync(tool, repository, "a.dat")).ShouldBeOfType<GitCommitMade>();

        _sandbox.Git(repository, "cat-file", "commit", "HEAD").ShouldContain("gpgsig -----BEGIN PGP SIGNATURE-----");
    }

    [Theory]
    [InlineData("git-lfs", "git-lfs clean -- %f", "git-lfs smudge -- %f")]
    [InlineData("git-crypt", "\"git-crypt\" clean --key-name=clean", "\"git-crypt\" smudge --key-name=clean")]
    [InlineData("git-crypt", "\"BIN/git-crypt\" clean", "\"BIN/git-crypt\" smudge")]
    public async Task Git_lfs_and_git_crypt_of_the_users_run_even_with_a_file_named_as_their_subcommand(string program, string clean, string smudge)
    {
        string repository = Changed();
        string bin = _sandbox.Combine("tools");
        Directory.CreateDirectory(bin);
        GitSandbox.WriteExecutable(Path.Combine(bin, program), "#!/bin/sh\ncat > /dev/null\nprintf 'stand-in pointer\\n'\n");
        // A project's own cleaning script, say: an argument of git-lfs, never a file it opens.
        File.WriteAllText(Path.Combine(repository, "clean"), "#!/bin/sh\n");
        File.WriteAllText(Path.Combine(repository, "smudge"), "#!/bin/sh\n");
        File.WriteAllText(Path.Combine(repository, ".gitattributes"), "*.dat filter=big\n");
        _sandbox.Git(repository, "config", "--global", "filter.big.clean", clean.Replace("BIN", bin, StringComparison.Ordinal));
        _sandbox.Git(repository, "config", "--global", "filter.big.smudge", smudge.Replace("BIN", bin, StringComparison.Ordinal));
        _sandbox.Git(repository, "config", "--global", "filter.big.required", "true");
        GitTool tool = await _sandbox.ToolAsync(change: options => options with
        {
            PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = bin + ":" + _sandbox.PathValue, ["HOME"] = _sandbox.Home },
        });

        (await CommitAsync(tool, repository, "a.dat")).ShouldBeOfType<GitCommitMade>();

        _sandbox.Git(repository, "cat-file", "blob", "HEAD:a.dat").ShouldBe(Pointer);
    }

    [Theory]
    [InlineData("git-lfs filter-process", false)]
    [InlineData("git-lfs smudge --skip -- %f", false)]
    [InlineData("/usr/bin/git-lfs clean -- %f", false)]
    // Fails closed: a script with a slash reads as a path in the tree.
    [InlineData("sed -e s/a/b/", true)]
    [InlineData("sh clean", true)]
    [InlineData("git-lfs clean; sh clean", true)]
    [InlineData("git-lfs clean\nsh clean", true)]
    [InlineData("./git-lfs clean -- %f", true)]
    [InlineData("TREE/bin/git-crypt clean", true)]
    [InlineData("git-lfs clean ./x", true)]
    [InlineData("not-git-lfs clean", true)]
    public void A_filters_program_reaches_the_tree_by_what_it_runs_and_not_by_the_word_clean(string command, bool reaches)
    {
        string repository = Changed();
        File.WriteAllText(Path.Combine(repository, "clean"), "#!/bin/sh\n");

        TreeReach found = GitTool.ConfigReachesTree(
            [new ConfigEntry("global", "file:" + UserConfigFile, "filter.lfs.clean", command.Replace("TREE", repository, StringComparison.Ordinal))], Checkout(repository));

        found.ShouldBe(reaches ? TreeReach.Program : TreeReach.None);
    }

    // The nit: where the push goes, looked at again.

    [Theory]
    [InlineData("https://other.invalid/a/b.git")]
    [InlineData("https://host.invalid/other/b.git")]
    public async Task A_push_whose_address_changed_since_the_destination_was_read_is_refused_before_git_runs(string changed)
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", "https://host.invalid/a/b.git");
        List<string> started = [];
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { Starting = (arguments, _) => started.Add(GitCommands.Subcommand(arguments) ?? string.Empty) });
        PushDestination destination = (await tool.ReadPushDestinationAsync(Checkout(repository), Token)).ShouldBeOfType<PushDestinationFound>().Destination;
        _sandbox.Git(repository, "config", "remote.origin.pushurl", changed);

        GitPushOutcome outcome = await tool.PushAsync(Checkout(repository), destination, new PushOptions(RunHooks: false), Token);

        outcome.ShouldBe(new GitPushRefused(PushCodes.DestinationChanged, Reason: null));
        started.ShouldNotContain("push");
    }
}
