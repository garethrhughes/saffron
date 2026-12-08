using System.Security.Cryptography;
using Saffron.Core.Git;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Feature 0012, section 3 and AC-4: a skill's repository is cloned shallow, over https only, with no credential, no
/// global or system config, no hook, no submodule and no link checked out; its arguments are here and only here.
/// </summary>
// Needs the host: the real git, which Saffron refuses where its files are not root's, as in the sandbox's user namespace. The sandboxed check in .saffron/commands.yml leaves it out
// (-trait- Category=Host); CI runs it.
[Trait("Category", "Host")]
public sealed class GitCloneTests : IDisposable
{
    private const string Address = "https://github.com/owner/repo";
    private const string Folder = "/home/someone/.local/share/saffron/imports/a1/clone";
    private const string IsolatedHome = "/home/someone/.local/share/saffron/imports/a1/home";

    private static readonly byte[] Elf = [0x7F, (byte)'E', (byte)'L', (byte)'F'];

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
        Dictionary<string, string> environment = GitEnvironment.Build(
            new Dictionary<string, string> { ["HOME"] = "/home/someone", ["XDG_CONFIG_HOME"] = "/home/someone/.config", ["PATH"] = "/usr/bin" }, readOnly: false, [],
            isolatedHome: IsolatedHome);

        environment["GIT_CONFIG_GLOBAL"].ShouldBe("/dev/null");
        environment["GIT_CONFIG_NOSYSTEM"].ShouldBe("1");
        environment["GIT_TERMINAL_PROMPT"].ShouldBe("0");
        environment["GIT_LFS_SKIP_SMUDGE"].ShouldBe("1");
        environment["GIT_PROTOCOL_FROM_USER"].ShouldBe("0");
        environment.ShouldNotContainKey("GIT_ASKPASS");
        environment.ShouldNotContainKey("SSH_ASKPASS");
    }

    /// <summary>Infosec 3e step 2, M-1: curl reads <c>~/.netrc</c>, and a git older than 2.32 reads <c>~/.gitconfig</c> whatever <c>GIT_CONFIG_GLOBAL</c> says.</summary>
    [Fact]
    public void A_clones_home_and_config_home_are_saffrons_empty_folder_not_the_users()
    {
        Dictionary<string, string> environment = GitEnvironment.Build(
            new Dictionary<string, string> { ["HOME"] = "/home/someone", ["XDG_CONFIG_HOME"] = "/home/someone/.config", ["PATH"] = "/usr/bin" }, readOnly: false, [],
            isolatedHome: IsolatedHome);

        (environment["HOME"], environment["XDG_CONFIG_HOME"], environment["PATH"]).ShouldBe((IsolatedHome, IsolatedHome, "/usr/bin"));
    }

    /// <summary>Infosec 3e step 2, M-1: the clone's git runs with an empty home of Saffron's own beside the clone, and it is gone after.</summary>
    [Fact]
    public async Task A_clone_runs_with_an_empty_home_of_its_own_beside_the_clone()
    {
        string userConfig = Path.Combine(_sandbox.Home, ".config");
        Dictionary<string, string>? seen = null;
        bool homeWasEmpty = false;
        GitTool tool = await _sandbox.ToolAsync(change: options => options with
        {
            PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = _sandbox.PathValue, ["HOME"] = _sandbox.Home, ["XDG_CONFIG_HOME"] = userConfig },
            Starting = (given, environment) =>
            {
                if (given.Contains("clone"))
                {
                    seen = new Dictionary<string, string>(environment);
                    string home = environment.GetValueOrDefault("HOME", string.Empty);
                    homeWasEmpty = Directory.Exists(home) && !Directory.EnumerateFileSystemEntries(home).Any();
                }
            },
        });
        string into = _sandbox.Combine("imports", "a1", "clone");
        Directory.CreateDirectory(Path.GetDirectoryName(into)!);

        await Should.ThrowAsync<GitOperationException>(() => tool.CloneAsync("https://127.0.0.1:9/owner/repo", into, CloneLimits.Default, Token));

        seen.ShouldNotBeNull();
        seen["HOME"].ShouldStartWith(_sandbox.Combine("imports", "a1") + Path.DirectorySeparatorChar);
        seen["XDG_CONFIG_HOME"].ShouldBe(seen["HOME"]);
        homeWasEmpty.ShouldBeTrue();
        Directory.Exists(seen["HOME"]).ShouldBeFalse();
    }

    /// <summary>
    /// Infosec 3e step 2, M-1: a git older than 2.32 reads the user's <c>~/.gitconfig</c> whatever <c>GIT_CONFIG_GLOBAL</c> says,
    /// so no clone runs on it, even when the user chose to use that git anyway for everything else.
    /// </summary>
    [Theory]
    [InlineData("2.31.8")]
    [InlineData("unknown")]
    public async Task A_git_older_than_2_32_never_clones_even_when_chosen_anyway(string version)
    {
        string fake = _sandbox.Combine("fakebin", "git");
        Directory.CreateDirectory(Path.GetDirectoryName(fake)!);
        GitSandbox.WriteExecutable(fake, $"#!/bin/sh\necho 'git version {version}'\n");
        GitConsent consent = new(fake, version == "unknown" ? null : version, ExecutableSearch.Sha256(fake)!);
        bool cloneStarted = false;
        GitTool tool = await _sandbox.ToolAsync(
            change: options => options with { FindExecutable = (_, _) => fake, ReadFirstBytes = _ => Elf, Starting = (given, _) => cloneStarted |= given.Contains("clone") },
            consent: consent);
        tool.Availability.ChosenAnyway.ShouldBeTrue();

        GitOperationException refused = await Should.ThrowAsync<GitOperationException>(() => tool.CloneAsync(Address, _sandbox.Combine("clone"), CloneLimits.Default, Token));

        refused.Code.ShouldBe(CloneCodes.GitTooOld);
        cloneStarted.ShouldBeFalse();
    }

    /// <summary>Infosec 3e step 2, L-1: a real clone, from a local repository through the test-only seam, checks out no link.</summary>
    [Fact]
    public async Task A_real_clone_returns_its_commit_and_checks_out_a_link_as_a_plain_file()
    {
        string repository = _sandbox.Repository();
        File.CreateSymbolicLink(Path.Combine(repository, "secret"), "/etc/passwd");
        _sandbox.Commit(repository, "a link");
        string head = _sandbox.Git(repository, "rev-parse", "HEAD").Trim();
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { AllowLocalClone = true });
        string into = _sandbox.Combine("clone");

        string commit = await tool.CloneCheckedAsync("file://" + repository, into, CloneLimits.Default, Token);

        commit.ShouldBe(head);
        new FileInfo(Path.Combine(into, "secret")).LinkTarget.ShouldBeNull();
        (await File.ReadAllTextAsync(Path.Combine(into, "secret"), Token)).ShouldBe("/etc/passwd");
        Directory.Exists(Path.Combine(into, ".git")).ShouldBeFalse();
    }

    /// <summary>Infosec 3e step 2, L-1: a repository past the size cap is refused and leaves nothing.</summary>
    [Fact]
    public async Task A_real_clone_past_the_size_cap_is_refused_and_leaves_nothing()
    {
        string repository = _sandbox.Repository();
        await File.WriteAllBytesAsync(Path.Combine(repository, "big.bin"), RandomNumberGenerator.GetBytes(256 * 1024), Token);
        _sandbox.Commit(repository, "big");
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { AllowLocalClone = true });
        string into = _sandbox.Combine("clone");

        GitOperationException refused = await Should.ThrowAsync<GitOperationException>(() => tool.CloneCheckedAsync("file://" + repository, into, CloneLimits.Default with { MostBytes = 64 * 1024 }, Token));

        refused.Code.ShouldBe(CloneCodes.TooLarge);
        Directory.Exists(into).ShouldBeFalse();
    }

    /// <summary>Infosec 3e step 2, L-1: a repository of more files and folders than the cap is refused, however small, and leaves nothing.</summary>
    [Fact]
    public async Task A_real_clone_past_the_entry_cap_is_refused_and_leaves_nothing()
    {
        string repository = _sandbox.Repository();
        for (int index = 0; index < 120; index++)
        {
            await File.WriteAllTextAsync(Path.Combine(repository, $"f{index}.txt"), index.ToString(System.Globalization.CultureInfo.InvariantCulture), Token);
        }

        _sandbox.Commit(repository, "many");
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { AllowLocalClone = true });
        string into = _sandbox.Combine("clone");

        GitOperationException refused = await Should.ThrowAsync<GitOperationException>(() => tool.CloneCheckedAsync("file://" + repository, into, CloneLimits.Default with { MostEntries = 100 }, Token));

        refused.Code.ShouldBe(CloneCodes.TooManyEntries);
        Directory.Exists(into).ShouldBeFalse();
    }

    [Fact]
    public void A_clone_is_capped_at_10000_files_and_folders_by_default()
    {
        CloneLimits.Default.MostEntries.ShouldBe(10_000);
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
