using Saffron.Core.Git;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Feature 0012, section 3 and AC-4: a skill's repository is cloned shallow, over https only, with no credential, no
/// global or system config, no hook, no submodule and no link checked out; its arguments are here and only here.
/// </summary>
public sealed class GitCloneTests : IDisposable
{
    private const string Address = "https://github.com/owner/repo";
    private const string Folder = "/home/someone/.local/share/saffron/imports/a1/clone";

    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    [Fact]
    public void The_clone_is_shallow_https_only_and_runs_nothing()
    {
        GitCommands.Clone(Address, Folder).ShouldBe(
        [
            "--no-pager",
            "-c", "protocol.allow=never", "-c", "protocol.https.allow=always", "-c", "http.followRedirects=false", "-c", "core.symlinks=false",
            "-c", "transfer.fsckObjects=true", "-c", "core.hooksPath=/dev/null", "-c", "core.fsmonitor=false", "-c", "credential.helper=",
            "-c", "submodule.recurse=false",
            "clone", "--depth", "1", "--single-branch", "--no-tags", "--no-recurse-submodules", "--template=", "--quiet", "--", Address, Folder,
        ]);
    }

    [Fact]
    public void The_commit_is_read_through_the_clones_own_git_folder()
    {
        GitCommands.CloneHead(Folder + "/.git").ShouldBe(["--no-pager", "--git-dir=" + Folder + "/.git", "rev-parse", "--verify", "--end-of-options", "HEAD^{commit}"]);
    }

    [Fact]
    public void A_clone_reads_neither_the_users_nor_the_systems_config_and_never_prompts()
    {
        Dictionary<string, string> environment = GitEnvironment.Build(new Dictionary<string, string> { ["HOME"] = "/home/someone", ["PATH"] = "/usr/bin" }, readOnly: false, [], isolated: true);

        environment["GIT_CONFIG_GLOBAL"].ShouldBe("/dev/null");
        environment["GIT_CONFIG_NOSYSTEM"].ShouldBe("1");
        environment["GIT_TERMINAL_PROMPT"].ShouldBe("0");
        environment["GIT_LFS_SKIP_SMUDGE"].ShouldBe("1");
        environment["GIT_PROTOCOL_FROM_USER"].ShouldBe("0");
        environment.ShouldNotContainKey("GIT_ASKPASS");
        environment.ShouldNotContainKey("SSH_ASKPASS");
    }

    [Theory]
    [InlineData("file:///tmp/repo")]
    [InlineData("ext::sh -c touch% /tmp/x")]
    [InlineData("git@github.com:owner/repo.git")]
    [InlineData("http://github.com/owner/repo")]
    public async Task An_address_that_is_not_https_never_starts_git(string address)
    {
        bool started = false;
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { Starting = (_, _) => started = true });
        started = false;

        GitOperationException refused = await Should.ThrowAsync<GitOperationException>(() => tool.CloneAsync(address, _sandbox.Combine("clone"), CloneLimits.Default, Token));

        refused.Code.ShouldBe(CloneCodes.NotHttps);
        started.ShouldBeFalse();
        Directory.Exists(_sandbox.Combine("clone")).ShouldBeFalse();
    }

    [Fact]
    public async Task Git_itself_refuses_any_transport_but_https_in_a_clone()
    {
        string repository = _sandbox.Repository();
        GitTool tool = await _sandbox.ToolAsync();
        string into = _sandbox.Combine("clone");

        // Past the address check, as if it had a hole: git's own protocol rule still refuses the local transport.
        GitOperationException refused = await Should.ThrowAsync<GitOperationException>(() => tool.CloneCheckedAsync("file://" + repository, into, CloneLimits.Default, Token));

        refused.Code.ShouldBe(CloneCodes.Failed);
        Directory.Exists(into).ShouldBeFalse();
    }

    [Fact]
    public async Task A_host_that_does_not_answer_fails_with_a_fixed_code_and_leaves_no_folder()
    {
        IReadOnlyList<string>? arguments = null;
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { Starting = (given, _) => arguments ??= given.Contains("clone") ? given : null });
        string into = _sandbox.Combine("clone");

        GitOperationException refused = await Should.ThrowAsync<GitOperationException>(() => tool.CloneAsync("https://127.0.0.1:9/owner/repo", into, CloneLimits.Default, Token));

        refused.Code.ShouldBe(CloneCodes.Failed);
        Directory.Exists(into).ShouldBeFalse();
        arguments.ShouldNotBeNull().ShouldContain("--depth");
    }

    [Fact]
    public void A_refusal_that_wants_a_credential_says_so()
    {
        GitTool.CloneFailure("fatal: could not read Username for 'https://github.com': terminal prompts disabled\n").ShouldBe(CloneCodes.NeedsCredentials);
        GitTool.CloneFailure("remote: Repository not found.\nfatal: Authentication failed for 'https://x/'\n").ShouldBe(CloneCodes.NeedsCredentials);
        GitTool.CloneFailure("fatal: unable to access 'https://x/': Failed to connect\n").ShouldBe(CloneCodes.Failed);
    }
}
