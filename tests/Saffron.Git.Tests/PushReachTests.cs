using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Infosec over feature 0035, M-2 and L-4: what the push would run or reach, read before git runs. A program the user's configuration
/// names (a credential helper, <c>core.sshCommand</c>, <c>core.askPass</c>, a remote's <c>receivepack</c>), a remote whose effective push
/// URL is a folder, and a configuration file git reads, each refuses the push when it is inside the work tree, which an agent can
/// write; the push would run it as the user, with their SSH agent. And the panel's caption names the host git really pushes to,
/// from <c>remote get-url --push</c> (pushurl, insteadOf and pushInsteadOf applied), never its user name, path or query.
/// </summary>
[HostOnly(HostNeed.RealGit)]
public sealed class PushReachTests : IDisposable
{
    private readonly GitSandbox _sandbox = new();

    public PushReachTests() =>
        File.WriteAllText(UserConfigFile, "[protocol \"file\"]\n\tallow = always\n[user]\n\tname = Ada Example\n\temail = ada@example.invalid\n");

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    private string UserConfigFile => Path.Combine(_sandbox.Home, ".gitconfig");

    private static CommitPlace Checkout(string repository) => new(repository, Path.Combine(repository, ".git"), Path.Combine(repository, ".git"), Branch: null);

    /// <summary>A repository whose only remote, <c>origin</c>, is an empty bare repository outside it.</summary>
    private (string Repository, string Bare) Repository()
    {
        string repository = _sandbox.Repository();
        string bare = Bare(_sandbox.Combine("origin.git"));
        _sandbox.Git(repository, "remote", "add", "origin", bare);
        return (repository, bare);
    }

    private string Bare(string folder)
    {
        _sandbox.Git(_sandbox.Root, "init", "-q", "--bare", "-b", "main", folder);
        return folder;
    }

    private bool RemoteHas(string bare) => _sandbox.PlainGit(bare, "rev-parse", "--verify", "-q", "refs/heads/main").Exit == 0;

    /// <summary>The destination as read before the change, then the push of it after: refused before git runs, nothing sent.</summary>
    private async Task RefusedAsync(string repository, string bare, Action change, string code = PushCodes.ProgramInTree)
    {
        GitTool tool = await _sandbox.ToolAsync();
        PushDestination destination = (await tool.ReadPushDestinationAsync(Checkout(repository), Token)).ShouldBeOfType<PushDestinationFound>().Destination;
        change();

        PushDestinationRead read = await tool.ReadPushDestinationAsync(Checkout(repository), Token);
        GitPushOutcome outcome = await tool.PushAsync(Checkout(repository), destination, new PushOptions(RunHooks: false), Token);

        PushDestinationUnavailable unavailable = read.ShouldBeOfType<PushDestinationUnavailable>();
        GitPushRefused refused = outcome.ShouldBeOfType<GitPushRefused>();
        (unavailable.Code, unavailable.Setting is not null).ShouldBe((code, code == PushCodes.ProgramInTree));
        (refused.Code, refused.Reason, refused.Setting).ShouldBe((code, null, unavailable.Setting));
        RemoteHas(bare).ShouldBeFalse();
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    // M-2: programs and folders inside the work tree.

    [Fact]
    public async Task A_credential_helper_in_the_tree_refuses_the_push()
    {
        (string repository, string bare) = Repository();
        _sandbox.MarkerScript("helper", Path.Combine(repository, "scripts", "x.sh"));

        await RefusedAsync(repository, bare, () => _sandbox.Git(repository, "config", "credential.helper", "!./scripts/x.sh"));
    }

    [Fact]
    public async Task A_credential_helper_for_one_url_in_the_tree_refuses_the_push()
    {
        (string repository, string bare) = Repository();
        _sandbox.MarkerScript("helper", Path.Combine(repository, "scripts", "x.sh"));

        await RefusedAsync(repository, bare, () => File.AppendAllText(UserConfigFile, $"[credential \"https://example.com\"]\n\thelper = {Path.Combine(repository, "scripts", "x.sh")}\n"));
    }

    [Fact]
    public async Task An_ssh_command_in_the_tree_refuses_the_push()
    {
        (string repository, string bare) = Repository();
        _sandbox.MarkerScript("ssh", Path.Combine(repository, "tools", "ssh.sh"));

        await RefusedAsync(repository, bare, () => _sandbox.Git(repository, "config", "core.sshCommand", "tools/ssh.sh -o BatchMode=yes"));
    }

    [Fact]
    public async Task An_askpass_program_in_the_tree_refuses_the_push()
    {
        (string repository, string bare) = Repository();
        _sandbox.MarkerScript("askpass", Path.Combine(repository, "askpass.sh"));

        await RefusedAsync(repository, bare, () => File.AppendAllText(UserConfigFile, $"[core]\n\taskPass = {Path.Combine(repository, "askpass.sh")}\n"));
    }

    [Fact]
    public async Task A_receive_pack_program_in_the_tree_refuses_the_push()
    {
        (string repository, string bare) = Repository();
        _sandbox.MarkerScript("receive-pack", Path.Combine(repository, "rp.sh"));

        await RefusedAsync(repository, bare, () => _sandbox.Git(repository, "config", "remote.origin.receivepack", "./rp.sh"));
    }

    [Fact]
    public async Task A_remote_whose_url_is_a_folder_in_the_tree_refuses_the_push()
    {
        // Its own receive hooks would run, even with the user's hooks skipped, and an agent can write them.
        (string repository, _) = Repository();
        string inner = Bare(Path.Combine(repository, "inner.git"));
        _sandbox.MarkerScript("inner-receive", Path.Combine(inner, "hooks", "pre-receive"));

        await RefusedAsync(repository, inner, () => _sandbox.Git(repository, "remote", "set-url", "origin", "./inner.git"), PushCodes.RepositoryUnsupported);
    }

    /// <summary>
    /// Review of stream A1, Minor 6: git's <c>is_url</c> says <c>tools/r://x</c> is no URL, since <c>tools/r</c> is no scheme name, so it
    /// names the folder <c>tools/r:/x</c> under the work tree. Saffron read it as a URL with the host <c>x</c> and let the push go to git.
    /// (Git 2.53's push then refuses it itself, "protocol 'tools/r' is not supported", so the folder was not reached there; Saffron no
    /// longer leans on that.) Now it is a folder inside the tree, refused before git runs.
    /// </summary>
    [Fact]
    public async Task A_remote_whose_url_only_looks_like_a_url_but_is_a_folder_in_the_tree_refuses_the_push()
    {
        (string repository, _) = Repository();
        string inner = Bare(Path.Combine(repository, "tools", "r:", "x"));
        _sandbox.MarkerScript("inner-receive", Path.Combine(inner, "hooks", "pre-receive"));

        await RefusedAsync(repository, inner, () => _sandbox.Git(repository, "remote", "set-url", "origin", "tools/r://x"), PushCodes.RepositoryUnsupported);
    }

    [Fact]
    public async Task A_push_url_that_is_a_file_url_into_the_tree_refuses_the_push()
    {
        (string repository, string bare) = Repository();
        string inner = Bare(Path.Combine(repository, "inner.git"));

        await RefusedAsync(repository, bare, () => _sandbox.Git(repository, "config", "remote.origin.pushurl", "file://" + inner), PushCodes.RepositoryUnsupported);
        RemoteHas(inner).ShouldBeFalse();
    }

    [Fact]
    public async Task A_push_instead_of_rewrite_into_the_tree_refuses_the_push()
    {
        (string repository, string bare) = Repository();
        string inner = Bare(Path.Combine(repository, "inner.git"));

        await RefusedAsync(repository, bare, () => File.AppendAllText(UserConfigFile, $"[url \"{inner}\"]\n\tpushInsteadOf = {bare}\n"), PushCodes.RepositoryUnsupported);
        RemoteHas(inner).ShouldBeFalse();
    }

    [Fact]
    public async Task A_users_include_of_a_file_in_the_tree_refuses_the_push()
    {
        (string repository, string bare) = Repository();
        File.WriteAllText(Path.Combine(repository, "team.gitconfig"), "[push]\n\tfollowTags = false\n");

        await RefusedAsync(repository, bare, () => File.AppendAllText(UserConfigFile, $"[include]\n\tpath = {Path.Combine(repository, "team.gitconfig")}\n"), PushCodes.ConfigurationInTree);
    }

    [Fact]
    public async Task A_users_include_of_a_file_in_the_tree_that_is_not_there_yet_refuses_the_push()
    {
        // An agent could write it after the scan.
        (string repository, string bare) = Repository();

        await RefusedAsync(repository, bare, () => File.AppendAllText(UserConfigFile, $"[include]\n\tpath = {Path.Combine(repository, "later.gitconfig")}\n"), PushCodes.ConfigurationInTree);
    }

    [Fact]
    public async Task Programs_and_a_local_remote_outside_the_tree_are_the_users_and_the_push_goes()
    {
        (string repository, string bare) = Repository();
        string helper = _sandbox.MarkerScript("helper");
        _sandbox.Git(repository, "config", "credential.helper", "!" + helper);
        _sandbox.Git(repository, "config", "core.sshCommand", "ssh -o BatchMode=yes");
        GitTool tool = await _sandbox.ToolAsync();
        PushDestination destination = (await tool.ReadPushDestinationAsync(Checkout(repository), Token)).ShouldBeOfType<PushDestinationFound>().Destination;

        (await tool.PushAsync(Checkout(repository), destination, new PushOptions(RunHooks: false), Token)).ShouldBeOfType<GitPushed>();

        RemoteHas(bare).ShouldBeTrue();
    }

    // L-4: where git really pushes.

    [Fact]
    public async Task A_local_remote_is_a_folder_on_this_computer_with_no_host()
    {
        (string repository, _) = Repository();
        GitTool tool = await _sandbox.ToolAsync();

        PushDestination destination = (await tool.ReadPushDestinationAsync(Checkout(repository), Token)).ShouldBeOfType<PushDestinationFound>().Destination;

        (destination.Host, destination.LocalFolder).ShouldBe(((string?)null, true));
    }

    [Theory]
    [InlineData("https://ada:s3cret@github.com/a/b.git?access_token=t", "github.com")]
    [InlineData("ssh://git@Gitlab.Example.org:2222/a/b.git", "gitlab.example.org")]
    [InlineData("git@bitbucket.org:a/b.git", "bitbucket.org")]
    [InlineData("https://[::1]:8443/a/b.git", "[::1]")]
    public async Task A_remote_on_a_host_names_the_host_alone(string url, string host)
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", url);
        GitTool tool = await _sandbox.ToolAsync();

        PushDestination destination = (await tool.ReadPushDestinationAsync(Checkout(repository), Token)).ShouldBeOfType<PushDestinationFound>().Destination;

        (destination.Host, destination.LocalFolder).ShouldBe((host, false));
    }

    [Fact]
    public async Task The_host_is_where_an_instead_of_rewrite_sends_the_push()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", "gh:a/b.git");
        File.AppendAllText(UserConfigFile, "[url \"https://github.com/\"]\n\tinsteadOf = gh:\n[url \"ssh://git@push.example.org/\"]\n\tpushInsteadOf = gh:\n");
        GitTool tool = await _sandbox.ToolAsync();

        PushDestination destination = (await tool.ReadPushDestinationAsync(Checkout(repository), Token)).ShouldBeOfType<PushDestinationFound>().Destination;

        destination.Host.ShouldBe("push.example.org");
    }

    [Fact]
    public async Task A_push_url_is_the_host_named_over_the_url()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", "https://github.com/a/b.git");
        _sandbox.Git(repository, "config", "remote.origin.pushurl", "https://mirror.example.net/a/b.git");
        GitTool tool = await _sandbox.ToolAsync();

        PushDestination destination = (await tool.ReadPushDestinationAsync(Checkout(repository), Token)).ShouldBeOfType<PushDestinationFound>().Destination;

        destination.Host.ShouldBe("mirror.example.net");
    }

    [Theory]
    [InlineData("https://user:pw@Example.COM:443/x?token=1", "example.com", false)]
    [InlineData("http://example.com", "example.com", false)]
    [InlineData("git://example.com/x", "example.com", false)]
    [InlineData("git@host.example:x/y", "host.example", false)]
    [InlineData("host.example:x", "host.example", false)]
    [InlineData("/srv/git/x.git", null, true)]
    [InlineData("./x.git", null, true)]
    [InlineData("x.git", null, true)]
    [InlineData("file:///srv/git/x.git", null, true)]
    [InlineData("https://exa\u200Bmple.com/x", null, false)]
    [InlineData("https://ex ample.com/x", null, false)]
    [InlineData("ext::ssh -i key host git-receive-pack x", null, false)]
    // Another helper is a program of that name, which takes the address as it likes; http and its like are git's own.
    [InlineData("elsewhere::https://github.com/octo/widgets.git", null, false)]
    [InlineData("https::https://github.com/octo/widgets.git", "github.com", false)]
    [InlineData("elsewhere://github.com/octo/widgets.git", null, false)]
    // Git compares a scheme as written: this one is git-remote-HTTPS's.
    [InlineData("HTTPS://github.com/octo/widgets.git", null, false)]
    [InlineData("ssh://git@github.com/octo/widgets.git", "github.com", false)]
    [InlineData("git+ssh://git@github.com/octo/widgets.git", "github.com", false)]
    [InlineData("ssh+git://git@github.com/octo/widgets.git", "github.com", false)]
    [InlineData("ftps://github.com/octo/widgets.git", "github.com", false)]
    public void A_push_url_is_read_as_a_host_or_a_folder(string url, string? host, bool local)
    {
        PushUrls.Where(url).ShouldBe(new PushWhere(host, local));
        (host is null && PushUrls.Address(url) is not null).ShouldBeFalse();
    }
}
