using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>Feature 0004, section 3.1 (D-7): finding and pinning git, the version floor (R-051: older asks the user), and a change after the pin.</summary>
// Needs the host: the real git, which Saffron refuses where its files are not root's, as in the sandbox's user namespace. The sandboxed check in .saffron/commands.yml leaves it out
// (-trait- Category=Host); CI runs it.
[Trait("Category", "Host")]
public sealed class GitPinTests : IDisposable
{
    private static readonly byte[] Elf = [0x7F, (byte)'E', (byte)'L', (byte)'F'];

    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    [Fact]
    public async Task No_git_on_the_path_is_missing_and_every_probe_says_so()
    {
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { FindExecutable = (_, _) => null });

        tool.Availability.ShouldBe(new GitAvailability(GitStatus.Missing, null, GitRuntime.Missing));
        (await tool.ProbeAsync(_sandbox.Repository(), Token)).ShouldBe(new NotUsable(WorktreeUnavailable.GitMissing, GitRuntime.Missing));
    }

    [Fact]
    public async Task A_script_named_git_is_refused()
    {
        string fake = FakeGit("2.53.0");

        GitTool tool = await _sandbox.ToolAsync(change: options => options with { FindExecutable = (_, _) => fake });

        tool.Availability.ShouldBe(new GitAvailability(GitStatus.Refused, null, GitRuntime.RefusedScript, fake));
        (await tool.ProbeAsync(_sandbox.Repository(), Token)).ShouldBe(new NotUsable(WorktreeUnavailable.GitRefused, GitRuntime.RefusedScript));
    }

    [Fact]
    public async Task Git_2_35_2_or_newer_runs_with_no_prompt()
    {
        string fake = FakeGit("2.35.2");

        GitTool tool = await _sandbox.ToolAsync(change: options => options with { FindExecutable = (_, _) => fake, ReadFirstBytes = _ => Elf });

        tool.Availability.ShouldBe(new GitAvailability(GitStatus.Found, "2.35.2", null, fake));
    }

    /// <summary>R-051 (owner's answer, 2026-12-03): an older git is not refused; it waits for the user's "Use this git anyway".</summary>
    [Fact]
    public async Task A_git_older_than_2_35_2_waits_for_the_users_say_so_and_is_not_run_until_then()
    {
        string fake = FakeGit("2.34.1");

        GitTool tool = await _sandbox.ToolAsync(change: options => options with { FindExecutable = (_, _) => fake, ReadFirstBytes = _ => Elf });

        tool.Availability.ShouldBe(new GitAvailability(GitStatus.Unconfirmed, "2.34.1", GitRuntime.OlderThanFloor, fake, ExecutableSearch.Sha256(fake)));
        (await tool.ProbeAsync(_sandbox.Repository(), Token)).ShouldBe(new NotUsable(WorktreeUnavailable.GitRefused, GitRuntime.OlderThanFloor));
    }

    [Fact]
    public async Task A_git_whose_version_cannot_be_read_waits_for_the_users_say_so()
    {
        string fake = FakeGit("unknown");

        GitTool tool = await _sandbox.ToolAsync(change: options => options with { FindExecutable = (_, _) => fake, ReadFirstBytes = _ => Elf });

        tool.Availability.ShouldBe(new GitAvailability(GitStatus.Unconfirmed, null, GitRuntime.VersionUnknown, fake, ExecutableSearch.Sha256(fake)));
    }

    [Fact]
    public async Task A_git_that_does_not_answer_its_version_is_still_refused()
    {
        string fake = _sandbox.Combine("fakebin", "git");
        Directory.CreateDirectory(Path.GetDirectoryName(fake)!);
        GitSandbox.WriteExecutable(fake, "#!/bin/sh\nexit 1\n");

        GitTool tool = await _sandbox.ToolAsync(change: options => options with { FindExecutable = (_, _) => fake, ReadFirstBytes = _ => Elf });

        tool.Availability.ShouldBe(new GitAvailability(GitStatus.Refused, null, GitRuntime.RefusedNoVersion, fake));
    }

    [Theory]
    [InlineData("2.34.1")]
    [InlineData("unknown")]
    public async Task With_the_users_say_so_for_this_very_git_it_runs_and_says_it_was_chosen(string version)
    {
        string fake = FakeGit(version);
        string? shown = version == "unknown" ? null : version;
        GitConsent consent = new(fake, shown, ExecutableSearch.Sha256(fake)!);

        GitTool tool = await _sandbox.ToolAsync(change: options => options with { FindExecutable = (_, _) => fake, ReadFirstBytes = _ => Elf }, consent: consent);

        tool.Availability.ShouldBe(new GitAvailability(GitStatus.Found, shown, null, fake, ChosenAnyway: true));
    }

    /// <summary>The say-so is for one git binary: its path, its version and its content.</summary>
    [Theory]
    [InlineData("path")]
    [InlineData("version")]
    [InlineData("content")]
    public async Task A_say_so_for_another_git_does_not_count(string differs)
    {
        string fake = FakeGit("2.34.1");
        string digest = ExecutableSearch.Sha256(fake)!;
        GitConsent consent = differs switch
        {
            "path" => new GitConsent(fake + "-other", "2.34.1", digest),
            "version" => new GitConsent(fake, "2.34.0", digest),
            _ => new GitConsent(fake, "2.34.1", new string('0', 64)),
        };

        GitTool tool = await _sandbox.ToolAsync(change: options => options with { FindExecutable = (_, _) => fake, ReadFirstBytes = _ => Elf }, consent: consent);

        tool.Availability.Status.ShouldBe(GitStatus.Unconfirmed);
    }

    [Fact]
    public async Task A_say_so_is_not_needed_and_not_noted_for_a_git_that_is_new_enough()
    {
        string fake = FakeGit("2.53.0");
        GitConsent consent = new(fake, "2.53.0", ExecutableSearch.Sha256(fake)!);

        GitTool tool = await _sandbox.ToolAsync(change: options => options with { FindExecutable = (_, _) => fake, ReadFirstBytes = _ => Elf }, consent: consent);

        tool.Availability.ShouldBe(new GitAvailability(GitStatus.Found, "2.53.0", null, fake));
    }

    [Fact]
    public async Task A_git_writable_by_others_is_refused()
    {
        string fake = FakeGit("2.53.0");
        File.SetUnixFileMode(fake, File.GetUnixFileMode(fake) | UnixFileMode.OtherWrite);

        GitTool tool = await _sandbox.ToolAsync(change: options => options with { FindExecutable = (_, _) => fake, ReadFirstBytes = _ => Elf });

        tool.Availability.Code.ShouldBe("refused_mode");
    }

    [Fact]
    public async Task A_git_that_changes_after_the_pin_stops_every_git_call_until_resolved_again()
    {
        string fake = FakeGit("2.53.0");
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { FindExecutable = (_, _) => fake, ReadFirstBytes = _ => Elf });
        tool.Availability.Status.ShouldBe(GitStatus.Found);

        GitSandbox.WriteExecutable(fake, "#!/bin/sh\necho 'git version 2.53.0'\n# changed\n");

        (await tool.ProbeAsync(_sandbox.Combine(), Token)).ShouldBe(new NotUsable(WorktreeUnavailable.GitRefused, GitRuntime.Changed));
        tool.Availability.Status.ShouldBe(GitStatus.Changed);
        (await tool.ResolveAsync(null, Token)).Status.ShouldBe(GitStatus.Found);
    }

    /// <summary>A script that answers <c>--version</c> like git; ELF is faked by the options where a test needs it to pass.</summary>
    /// <summary>
    /// Infosec review of the third round, L-1: a resolve that started earlier and finishes last (a slow Check again behind a
    /// Stop using it) does not bring its answer back; the latest-started resolve's answer stands.
    /// </summary>
    [Fact]
    public async Task An_earlier_resolve_that_finishes_last_does_not_replace_the_latest_ones_answer()
    {
        string fake = FakeGit("2.34.1");
        GitConsent consent = new(fake, "2.34.1", ExecutableSearch.Sha256(fake)!);
        using SemaphoreSlim slowHashing = new(0);
        using ManualResetEventSlim release = new();
        int hashes = 0;
        GitTool tool = await _sandbox.ToolAsync(change: options => options with
        {
            FindExecutable = (_, _) => fake,
            ReadFirstBytes = _ => Elf,
            HashFile = file =>
            {
                if (Interlocked.Increment(ref hashes) == 2)
                {
                    slowHashing.Release();
                    release.Wait(Token);
                }

                return ExecutableSearch.Sha256(file);
            },
        });
        Task<GitAvailability> slow = Task.Run(() => tool.ResolveAsync(consent, Token), Token);
        await slowHashing.WaitAsync(Token);

        await tool.ResolveAsync(consent: null, Token);
        release.Set();
        await slow;

        tool.Availability.Status.ShouldBe(GitStatus.Unconfirmed);
    }

    private string FakeGit(string version)
    {
        string folder = _sandbox.Combine("fakebin");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "git");
        GitSandbox.WriteExecutable(path, $"#!/bin/sh\necho 'git version {version}'\n");
        return path;
    }
}
