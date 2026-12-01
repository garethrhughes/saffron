using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>Feature 0004, section 3.1 (D-7): finding and pinning git, the version floor, and a change after the pin.</summary>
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

        tool.Availability.ShouldBe(new GitAvailability(GitStatus.Refused, null, GitRuntime.RefusedScript));
        (await tool.ProbeAsync(_sandbox.Repository(), Token)).ShouldBe(new NotUsable(WorktreeUnavailable.GitRefused, GitRuntime.RefusedScript));
    }

    [Theory]
    [InlineData("2.35.1", GitStatus.Refused, GitRuntime.RefusedTooOld)]
    [InlineData("2.35.2", GitStatus.Found, null)]
    public async Task A_git_older_than_2_35_2_is_refused(string version, GitStatus status, string? code)
    {
        string fake = FakeGit(version);

        GitTool tool = await _sandbox.ToolAsync(change: options => options with { FindExecutable = (_, _) => fake, ReadFirstBytes = _ => Elf });

        tool.Availability.ShouldBe(new GitAvailability(status, version, code));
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

        File.AppendAllText(fake, "# changed\n");

        (await tool.ProbeAsync(_sandbox.Combine(), Token)).ShouldBe(new NotUsable(WorktreeUnavailable.GitRefused, GitRuntime.Changed));
        tool.Availability.Status.ShouldBe(GitStatus.Changed);
        (await tool.ResolveAsync(Token)).Status.ShouldBe(GitStatus.Found);
    }

    /// <summary>A script that answers <c>--version</c> like git; ELF is faked by the options where a test needs it to pass.</summary>
    private string FakeGit(string version)
    {
        string folder = _sandbox.Combine("fakebin");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "git");
        File.WriteAllText(path, $"#!/bin/sh\necho 'git version {version}'\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }
}
