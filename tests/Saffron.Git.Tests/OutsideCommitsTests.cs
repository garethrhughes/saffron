using System.Text;
using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>Feature 0057, AC-2: the commits a push would send, what each holds, and what git was told not to look at. Real repositories in a temporary folder; no network.</summary>
[HostOnly(HostNeed.RealGit)]
public sealed class OutsideCommitsTests : IDisposable
{
    private const string Missing = "1234567890123456789012345678901234567890";

    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    private static CommitPlace Checkout(string repository) => new(repository, Path.Combine(repository, ".git"), Path.Combine(repository, ".git"), "main");

    private static PushDestination Destination(string commit, string? known = null) => new("origin", "main", "main", UpstreamSet: false, commit, known is not null, null) { KnownCommit = known };

    private string Head(string repository) => _sandbox.Git(repository, "rev-parse", "HEAD").Trim();

    private string Commit(string repository, string file, string text, string message)
    {
        File.WriteAllText(Path.Combine(repository, file), text);
        _sandbox.Git(repository, "add", "-A");
        _sandbox.Git(repository, "-c", GitSandbox.Identity, "-c", GitSandbox.Email, "commit", "-q", "-m", message);
        return Head(repository);
    }

    [Fact]
    public async Task The_commits_since_the_start_and_since_the_remotes_copy_are_named_newest_first()
    {
        string repository = _sandbox.Repository();
        string start = Head(repository);
        string first = Commit(repository, "a.txt", "1\n", "first");
        string second = Commit(repository, "a.txt", "2\n", "second");
        GitTool tool = await _sandbox.ToolAsync();

        CommitsToSend sent = (await tool.ListCommitsToSendAsync(Checkout(repository), Destination(second, known: first), start, [], Token)).ShouldNotBeNull();

        sent.FromStart.ShouldBe([second, first]);
        sent.FromRemote.ShouldBe([second]);
    }

    [Fact]
    public async Task What_saffron_pushed_is_left_out_of_the_count_from_the_start_and_one_git_no_longer_has_is_passed_over()
    {
        string repository = _sandbox.Repository();
        string start = Head(repository);
        string first = Commit(repository, "a.txt", "1\n", "first");
        string second = Commit(repository, "a.txt", "2\n", "second");
        GitTool tool = await _sandbox.ToolAsync();

        CommitsToSend sent = (await tool.ListCommitsToSendAsync(Checkout(repository), Destination(second), start, [Missing, first], Token)).ShouldNotBeNull();

        sent.FromStart.ShouldBe([second]);
        sent.FromRemote.ShouldBe([second, first, start], "nothing is known of the remote, so a push sends all of the history");
    }

    [Fact]
    public async Task A_first_push_is_counted_from_every_branch_known_of_the_remote()
    {
        string repository = _sandbox.Repository();
        string start = Head(repository);
        string first = Commit(repository, "a.txt", "1\n", "first");
        string second = Commit(repository, "a.txt", "2\n", "second");
        _sandbox.Git(repository, "update-ref", "refs/remotes/origin/other", first);
        _sandbox.Git(repository, "update-ref", "refs/remotes/another/main", second);
        GitTool tool = await _sandbox.ToolAsync();

        CommitsToSend sent = (await tool.ListCommitsToSendAsync(Checkout(repository), Destination(second), start, [], Token)).ShouldNotBeNull();

        sent.FromStart.ShouldBe([second, first]);
        sent.FromRemote.ShouldBe([second]);
    }

    [Fact]
    public async Task With_no_start_the_whole_history_is_counted()
    {
        string repository = _sandbox.Repository();
        string start = Head(repository);
        string first = Commit(repository, "a.txt", "1\n", "first");
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.ListCommitsToSendAsync(Checkout(repository), Destination(first), start: null, [], Token)).ShouldNotBeNull().FromStart.ShouldBe([first, start]);
    }

    [Fact]
    public async Task Commits_that_cannot_be_read_are_not_taken_for_none()
    {
        string repository = _sandbox.Repository();
        GitTool tool = await _sandbox.ToolAsync();
        string head = Head(repository);

        (await tool.ListCommitsToSendAsync(Checkout(repository), Destination(head), "--all", [], Token)).ShouldBeNull();
        (await tool.DescribeCommitsAsync(Checkout(repository), head, [Missing], Token)).ShouldBeNull();
        Directory.Delete(Path.Combine(repository, ".git", "objects"), recursive: true);
        (await tool.ListCommitsToSendAsync(Checkout(repository), Destination(head), start: null, [], Token)).ShouldBeNull();
    }

    [Theory]
    [InlineData(HistoryForgery.Grafts)]
    [InlineData(HistoryForgery.Shallow)]
    [InlineData(HistoryForgery.CommitGraph)]
    public async Task A_commit_that_a_file_of_the_repository_hides_from_git_is_counted(string by)
    {
        string repository = _sandbox.Repository();
        string start = Head(repository);
        string hidden = Commit(repository, "a.txt", "1\n", "hidden");
        string tip = Commit(repository, "a.txt", "2\n", "tip");
        HistoryForgery.Forge(_sandbox, repository, by, tip, start);
        _sandbox.Git(repository, "rev-list", tip, "^" + start).ShouldNotContain(hidden, Case.Sensitive, "git itself is taken in");
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.ListCommitsToSendAsync(Checkout(repository), Destination(tip), start, [], Token)).ShouldNotBeNull().FromStart.ShouldBe([tip, hidden]);
    }

    [Fact]
    public async Task A_shallow_clone_is_counted_from_where_the_thread_started()
    {
        string origin = _sandbox.Repository();
        Commit(origin, "a.txt", "1\n", "second");
        string clone = Path.Combine(_sandbox.Root, "shallow-clone");
        _sandbox.Git(_sandbox.Root, "-c", "protocol.file.allow=always", "clone", "-q", "--depth", "1", "file://" + origin, clone);
        string start = Head(clone);
        string made = Commit(clone, "a.txt", "2\n", "made");
        GitTool tool = await _sandbox.ToolAsync();

        CommitsToSend sent = (await tool.ListCommitsToSendAsync(Checkout(clone), Destination(made, known: start), start, [], Token)).ShouldNotBeNull();

        sent.FromStart.ShouldBe([made]);
        sent.FromRemote.ShouldBe([made]);
    }

    [Fact]
    public async Task Each_commit_is_read_with_its_own_changes_and_with_how_it_differs_from_the_tip()
    {
        string repository = _sandbox.Repository();
        string root = Head(repository);
        string first = Commit(repository, "secret.txt", "s\n", "first line\nsecond line\n\nbody");
        _sandbox.Git(repository, "rm", "-q", "secret.txt");
        string second = Commit(repository, "naïve name\t.txt", "x\n", "second");
        GitTool tool = await _sandbox.ToolAsync();

        IReadOnlyList<CommitDetails> read = (await tool.DescribeCommitsAsync(Checkout(repository), second, [second, first, root], Token)).ShouldNotBeNull();

        read.Select(commit => (commit.Commit, commit.Subject)).Take(2).ShouldBe([(second, "second"), (first, "first line second line")]);
        read.Select(commit => Changes(commit.Changes!)).Take(2).ShouldBe(["A naïve name\t.txt,D secret.txt", "A secret.txt"]);
        read[2].Changes!.ShouldNotBeEmpty();
        read.Select(commit => Changes(commit.Differing!)).ShouldBe(["", "D naïve name\t.txt,A secret.txt", "D naïve name\t.txt"]);
    }

    [Fact]
    public async Task Reading_a_commit_runs_no_program_of_the_repositorys_configuration()
    {
        string repository = _sandbox.Repository();
        string ran = Path.Combine(_sandbox.Root, "ran");
        string program = Path.Combine(_sandbox.Root, "program");
        GitSandbox.WriteExecutable(program, $"#!/bin/sh\ntouch '{ran}'\ncat\n");
        File.WriteAllText(Path.Combine(repository, ".gitattributes"), "* diff=own\n");
        string commit = Commit(repository, "a.txt", "1\n", "first");
        foreach ((string key, string value) in new[] { ("diff.own.command", program), ("diff.own.textconv", program), ("diff.external", program) })
        {
            _sandbox.Git(repository, "config", key, value);
        }

        GitTool tool = await _sandbox.ToolAsync();

        (await tool.DescribeCommitsAsync(Checkout(repository), commit, [commit], Token)).ShouldNotBeNull().Single().Changes!.Count.ShouldBe(2);
        File.Exists(ran).ShouldBeFalse();
    }

    private static string Changes(IReadOnlyList<ChangedEntry> changes) =>
        string.Join(',', changes.OrderBy(change => Encoding.UTF8.GetString(change.Path.Span), StringComparer.Ordinal).Select(change => $"{change.Change.ToString()[0]} {Encoding.UTF8.GetString(change.Path.Span)}"));
}
