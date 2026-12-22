using Saffron.Contracts.Commits;
using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// ADR 0081, point 11: a repository that keeps its branches outside its git folder (<c>extensions.refStorage</c> with an address) is one Saffron's own
/// git does nothing in. An older git stops at such a setting by itself, and the answer is the same. One in the git folder, as files or
/// reftables, works as ever, linked worktrees and submodules included.
/// </summary>
[HostOnly(HostNeed.RealGit)]
public sealed class ReferencesElsewhereTests : IDisposable
{
    private readonly GitSandbox _sandbox = new();

    public ReferencesElsewhereTests() =>
        File.WriteAllText(Path.Combine(_sandbox.Home, ".gitconfig"), "[user]\n\tname = Ada Example\n\temail = ada@example.invalid\n");

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    private static readonly IReadOnlyList<ReadOnlyMemory<byte>> Changed = ["a.txt"u8.ToArray()];

    private static CommitPlace Checkout(string repository) => new(repository, Path.Combine(repository, ".git"), Path.Combine(repository, ".git"), Branch: null);

    [Theory]
    [InlineData("files")]
    [InlineData("reftable")]
    public async Task Nothing_is_done_in_a_repository_whose_branches_moved_out_of_its_git_folder(string format)
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(_sandbox.Root, "init", "-q", "--bare", "-b", "main", _sandbox.Combine("origin.git"));
        _sandbox.Git(repository, "remote", "add", "origin", _sandbox.Combine("origin.git"));
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = (await tool.ProbeAsync(repository, Token)).ShouldBeOfType<Repository>().Facts;
        string path = _sandbox.Combine("made");
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", path, "saffron/r-000001", "refs/heads/main", Token);
        PushDestination shown = (await tool.ReadPushDestinationAsync(Checkout(repository), Token)).ShouldBeOfType<PushDestinationFound>().Destination;
        File.WriteAllText(Path.Combine(repository, "a.txt"), "one\n");
        // As git lays one out, so that a git that knows of it finds a repository here.
        _sandbox.Git(_sandbox.Root, "init", "-q", "--bare", "--ref-format=" + format, _sandbox.Combine("elsewhere"));
        string[] held = Held();
        File.AppendAllText(Path.Combine(repository, ".git", "config"), $"[core]\n\trepositoryFormatVersion = 1\n[extensions]\n\trefStorage = {format}://{_sandbox.Combine("elsewhere")}\n");

        (await tool.ProbeAsync(repository, Token)).ShouldBe(new NotUsable(WorktreeUnavailable.RepositoryUnsupported, ReferenceStorage.ElsewhereCode));
        (await tool.ProbeAsync(Directory.CreateDirectory(Path.Combine(repository, "src")).FullName, Token))
            .ShouldBe(new NotUsable(WorktreeUnavailable.RepositoryUnsupported, ReferenceStorage.ElsewhereCode));
        (await Should.ThrowAsync<GitOperationException>(() => tool.AddWorktreeAsync(facts, "t2", _sandbox.Combine("second"), "saffron/r-000002", "refs/heads/main", Token)))
            .Code.ShouldBe(SnapshotCodes.RepositoryUnsupported);
        GitOutcome clean = await tool.RemoveCleanAsync(made, Token);
        bool kept = Directory.Exists(path);
        GitOutcome removed = await tool.RemoveAsync(made, deleteBranch: true, Token);
        GitCommitOutcome committed = await tool.CommitAsync(Checkout(repository), Changed, "Change", new CommitOptions(RunHooks: false), Token);
        PushDestinationRead read = await tool.ReadPushDestinationAsync(Checkout(repository), Token);
        GitPushOutcome pushed = await tool.PushAsync(Checkout(repository), shown, new PushOptions(RunHooks: false), Token);
        GitOperationException captured = await Should.ThrowAsync<GitOperationException>(() => tool.CaptureTreeAsync(_sandbox.Place(repository, "t3"), Token));

        (clean, kept).ShouldBe((new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, SnapshotCodes.RepositoryUnsupported), true));
        // The user's own removal deletes Saffron's folder without git, as for any configuration Saffron refuses, and leaves the branch.
        removed.ShouldBe(new GitOutcome(WorktreeRemoved: true, BranchDeleted: false, SnapshotCodes.RepositoryUnsupported));
        Directory.Exists(_sandbox.Combine("second")).ShouldBeFalse();
        committed.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.RepositoryUnsupported);
        read.ShouldBeOfType<PushDestinationUnavailable>().Code.ShouldBe(PushUnavailableCodes.RepositoryUnsupported);
        pushed.ShouldBeOfType<GitPushRefused>().Code.ShouldBe(PushCodes.RepositoryUnsupported);
        captured.Code.ShouldBe(SnapshotCodes.RepositoryUnsupported);
        Held().ShouldBe(held);
    }

    private string[] Held() =>
        [.. Directory.EnumerateFiles(_sandbox.Combine("elsewhere"), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(file => file + " " + Convert.ToHexString(File.ReadAllBytes(file)))];

    /// <summary>One git itself made so, which works in it: no other rule of Saffron's is what refuses it.</summary>
    [Theory]
    [InlineData("files")]
    [InlineData("reftable")]
    public async Task One_that_git_made_so_is_refused_though_git_works_in_it(string format)
    {
        _sandbox.NeedsGit(2, 54, "references outside the git folder");
        string repository = _sandbox.Combine("repo");
        Directory.CreateDirectory(_sandbox.Combine("elsewhere"));
        (int exit, _, string error) = _sandbox.PlainGitWith(
            new Dictionary<string, string> { ["GIT_REFERENCE_BACKEND"] = $"{format}://{_sandbox.Combine("elsewhere")}" }, _sandbox.Root, "init", "-q", "-b", "main", repository);
        exit.ShouldBe(0, error);
        Directory.EnumerateFileSystemEntries(_sandbox.Combine("elsewhere")).ShouldNotBeEmpty();
        GitTool tool = await _sandbox.ToolAsync();

        // With no commit yet, too: that is no other reason to say, as a command could write there all the same.
        (await tool.ProbeAsync(repository, Token)).ShouldBe(new NotUsable(WorktreeUnavailable.RepositoryUnsupported, ReferenceStorage.ElsewhereCode));
        _sandbox.Commit(repository, "first");
        (await tool.ProbeAsync(repository, Token)).ShouldBe(new NotUsable(WorktreeUnavailable.RepositoryUnsupported, ReferenceStorage.ElsewhereCode));
        (await Should.ThrowAsync<GitOperationException>(() => tool.CaptureTreeAsync(_sandbox.Place(repository, "t1"), Token))).Code.ShouldBe(SnapshotCodes.RepositoryUnsupported);
    }

    [Theory]
    [InlineData("files", "plain")]
    [InlineData("reftable", "plain")]
    [InlineData("files", "worktree")]
    [InlineData("reftable", "worktree")]
    [InlineData("files", "submodule")]
    [InlineData("reftable", "submodule")]
    public async Task One_with_its_branches_in_its_git_folder_works_as_ever(string format, string kind)
    {
        string repository = _sandbox.Combine("repo");
        _sandbox.Git(_sandbox.Root, "init", "-q", "-b", "main", "--ref-format=" + format, repository);
        _sandbox.Commit(repository, "first");
        string project = repository;
        if (kind == "worktree")
        {
            project = _sandbox.Combine("own");
            _sandbox.Git(repository, "worktree", "add", "-q", "-b", "own", project);
        }
        else if (kind == "submodule")
        {
            project = _sandbox.Repository("above");
            _sandbox.Git(project, "-c", "protocol.file.allow=always", "submodule", "--quiet", "add", "--ref-format=" + format, repository, "mod");
            _sandbox.Commit(project, "with a submodule");
        }

        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = (await tool.ProbeAsync(project, Token)).ShouldBeOfType<Repository>().Facts;
        File.WriteAllText(Path.Combine(project, "a.txt"), "one\n");

        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("made"), "saffron/r-000001", "refs/heads/main", Token);
        (await tool.CaptureTreeAsync(_sandbox.Place(project, "t2") with { SourceGitDirectory = facts.GitDirectory, CommonDirectory = facts.CommonDirectory }, Token)).Head.ShouldBe(_sandbox.Git(project, "rev-parse", "HEAD").Trim());
        (await tool.CommitAsync(new CommitPlace(project, facts.GitDirectory, facts.CommonDirectory, Branch: null), Changed, "Change", new CommitOptions(RunHooks: false), Token))
            .ShouldBeOfType<GitCommitMade>();
        GitOutcome removed = await tool.RemoveAsync(made, deleteBranch: true, Token);

        (removed.WorktreeRemoved, removed.BranchDeleted).ShouldBe((true, true));
    }
}
