using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Feature 0036, AC-5: the message of the commit a place's branch is at, read locally, from which a pull request's title and body are
/// drafted when there is nothing to commit. Against real repositories in a temporary folder.
/// </summary>
[HostOnly(HostNeed.RealGit)]
public sealed class TipMessageTests : IDisposable
{
    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    private static CommitPlace Checkout(string repository, string? branch = null) => new(repository, Path.Combine(repository, ".git"), Path.Combine(repository, ".git"), branch);

    private void CommitWithMessage(string repository, string message)
    {
        string file = _sandbox.Combine("message.txt");
        File.WriteAllText(file, message);
        _sandbox.Git(repository, "-c", GitSandbox.Identity, "-c", GitSandbox.Email, "commit", "-q", "--allow-empty", "--cleanup=verbatim", "-F", file);
    }

    [Fact]
    public async Task The_whole_message_of_the_tip_is_read_with_its_trailing_line_ends_removed()
    {
        string repository = _sandbox.Repository();
        CommitWithMessage(repository, "Add the widget\n\nIt draws.\n- one\n- two\n\n");
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.ReadTipMessageAsync(Checkout(repository), Token)).ShouldBe("Add the widget\n\nIt draws.\n- one\n- two");
    }

    [Fact]
    public async Task A_linked_worktree_reads_its_own_branchs_tip()
    {
        string repository = _sandbox.Repository();
        string worktree = _sandbox.Combine("wt");
        _sandbox.Git(repository, "worktree", "add", "-q", "-b", "saffron/thread", worktree);
        CommitWithMessage(worktree, "On the thread's branch\n");
        GitTool tool = await _sandbox.ToolAsync();
        CommitPlace place = new(worktree, Path.Combine(repository, ".git", "worktrees", "wt"), Path.Combine(repository, ".git"), "saffron/thread");

        (await tool.ReadTipMessageAsync(place, Token)).ShouldBe("On the thread's branch");
    }

    [Fact]
    public async Task A_branch_with_no_commit_has_no_message()
    {
        string repository = _sandbox.Combine("empty");
        Directory.CreateDirectory(repository);
        _sandbox.Git(repository, "init", "-q", "-b", "main");
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.ReadTipMessageAsync(Checkout(repository), Token)).ShouldBeNull();
    }

    [Fact]
    public async Task The_users_signature_display_runs_no_signing_program_and_adds_nothing_to_the_message()
    {
        string repository = _sandbox.Repository();
        string gpg = _sandbox.MarkerScript("gpg");
        File.WriteAllText(Path.Combine(_sandbox.Home, ".gitconfig"), $"[log]\n\tshowSignature = true\n[gpg]\n\tprogram = {gpg}\n");
        CommitWithMessage(repository, "Plain message\n");
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.ReadTipMessageAsync(Checkout(repository), Token)).ShouldBe("Plain message");
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Fact]
    public async Task The_message_is_read_as_utf8_whatever_output_encoding_the_user_set()
    {
        string repository = _sandbox.Repository();
        File.WriteAllText(Path.Combine(_sandbox.Home, ".gitconfig"), "[i18n]\n\tlogOutputEncoding = ISO-8859-1\n");
        CommitWithMessage(repository, "Caf\u00e9 menu\n");
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.ReadTipMessageAsync(Checkout(repository), Token)).ShouldBe("Caf\u00e9 menu");
    }

    [Fact]
    public async Task The_message_is_never_logged()
    {
        string repository = _sandbox.Repository();
        CommitWithMessage(repository, "secret-message-words\n");
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.ReadTipMessageAsync(Checkout(repository), Token)).ShouldBe("secret-message-words");


        _sandbox.Logger.Lines.ShouldAllBe(line => !line.Text.Contains("secret-message-words"));
    }
}
