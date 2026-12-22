using System.Text;
using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Infosec over feature 0035, M-1: hooks defined in git's configuration (<c>hook.&lt;name&gt;.command</c> and <c>.event</c>, git-hook(1)).
/// <c>core.hooksPath=/dev/null</c> does not turn them off and <c>--no-verify</c> skips only some, so any <c>hook.*</c> key the user's or
/// the repository's configuration has is taken as a hook that will run: the hooks question is asked, Skip refuses the commit or
/// push, and Run refuses one whose command reaches into the work tree. The git these tests run may not have configuration hooks
/// yet; the keys are written all the same, and the scan and the refusals are what is tested.
/// </summary>
[HostOnly(HostNeed.RealGit)]
public sealed class ConfigHookTests : IDisposable
{
    private const string Message = "Change a";

    private readonly GitSandbox _sandbox = new();

    public ConfigHookTests() =>
        File.WriteAllText(Path.Combine(_sandbox.Home, ".gitconfig"), "[protocol \"file\"]\n\tallow = always\n[user]\n\tname = Ada Example\n\temail = ada@example.invalid\n");

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    private static CommitPlace Checkout(string repository) => new(repository, Path.Combine(repository, ".git"), Path.Combine(repository, ".git"), Branch: null);

    private static IReadOnlyList<ReadOnlyMemory<byte>> Paths(params string[] paths) => [.. paths.Select(path => (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes(path))];

    private string Head(string repository) => _sandbox.Git(repository, "rev-parse", "HEAD").Trim();

    /// <summary>A repository with a change to <c>a.txt</c> and an empty bare remote, <c>origin</c>, outside it.</summary>
    private (string Repository, string Bare) Repository()
    {
        string repository = _sandbox.Repository();
        File.WriteAllText(Path.Combine(repository, "a.txt"), "one\n");
        string bare = _sandbox.Combine("origin.git");
        _sandbox.Git(_sandbox.Root, "init", "-q", "--bare", "-b", "main", bare);
        _sandbox.Git(repository, "remote", "add", "origin", bare);
        return (repository, bare);
    }

    private static byte[] Scan(params (string Scope, string Entry)[] entries)
    {
        StringBuilder text = new();
        foreach ((string scope, string entry) in entries)
        {
            text.Append(scope).Append('\0').Append(entry).Append('\0');
        }

        return Encoding.UTF8.GetBytes(text.ToString());
    }

    // The scan.

    [Fact]
    public void A_hook_key_in_any_scope_but_the_command_lines_is_a_configuration_hook()
    {
        GitConfigScan.Parse(Scan(("global", "hook.lint.command\nnpm run lint"), ("global", "hook.lint.event\npre-commit"))).HasConfigHooks.ShouldBeTrue();
        GitConfigScan.Parse(Scan(("local", "hook.x.event\npre-push"))).HasConfigHooks.ShouldBeTrue();
        GitConfigScan.Parse(Scan(("system", "Hook.Up.Command\n/usr/bin/up"))).HasConfigHooks.ShouldBeTrue();
        GitConfigScan.Parse(Scan(("command", "hook.x.command\n/bin/true"), ("local", "core.bare\nfalse"))).HasConfigHooks.ShouldBeFalse();
        GitConfigScan.Parse(Scan(("local", "hooks.x\ny"), ("local", "core.hookspath\n/h"))).HasConfigHooks.ShouldBeFalse();
    }

    [Fact]
    public void The_scan_keeps_every_configuration_hooks_command()
    {
        ConfigFacts facts = GitConfigScan.Parse(Scan(
            ("global", "hook.lint.command\nnpm run lint"), ("local", "hook.lint.event\npre-commit"), ("local", "hook.own.command\n./scripts/hook.sh"), ("command", "hook.c.command\nignored")));

        facts.HookCommands.ShouldBe(["npm run lint", "./scripts/hook.sh"]);
    }

    // Whether a command reaches into the work tree.

    [Theory]
    [InlineData("./scripts/hook.sh", true)]
    [InlineData("scripts/hook.sh --fast", true)]
    [InlineData("sh hook.sh", true)]
    [InlineData("/bin/sh -c 'exec \"$PWD/x\"'", true)]
    [InlineData("${PWD}/x", true)]
    [InlineData("$(pwd)/x", true)]
    [InlineData("TREE/bin/check", true)]
    [InlineData("npm run lint", false)]
    [InlineData("/usr/bin/true", false)]
    [InlineData("~/bin/check", false)]
    [InlineData("../outside.sh", false)]
    [InlineData("sh -c 'make check'", false)]
    // An option's or a leading variable's value is the path, not the whole word.
    [InlineData("/usr/local/bin/hook --root=/etc", false)]
    [InlineData("hook --root=TREE/x", true)]
    [InlineData("hook --root=./x", true)]
    [InlineData("hook --root=conf/x", true)]
    [InlineData("hook --root=hook.sh", true)]
    [InlineData("hook -c/x=/etc", true)]
    [InlineData("HOOK_ROOT=/etc hook", false)]
    [InlineData("A=1 HOOK_ROOT=/etc hook", false)]
    [InlineData("HOOK_ROOT=TREE/x hook", true)]
    [InlineData("HOOK_ROOT=conf/x hook", true)]
    [InlineData("true; HOOK_ROOT=/etc hook", false)]
    [InlineData("sh ROOT=/etc", true)]
    // A variable that decides what is run or loaded: relative is refused with no slash in it too.
    [InlineData("PATH=/opt/bin:$PATH hook", false)]
    [InlineData("PATH=/opt/bin:~/bin:/usr/bin hook", false)]
    [InlineData("PATH=bin:$PATH hook", true)]
    [InlineData("PATH=/usr/bin: hook", true)]
    [InlineData("PATH= hook", true)]
    [InlineData("PATH=/usr/bin:TREE/bin hook", true)]
    [InlineData("PATH=/usr/bin:./bin hook", true)]
    [InlineData("env PATH=/usr/bin:bin hook", true)]
    [InlineData("PYTHONPATH=/opt/lib hook", false)]
    [InlineData("PYTHONPATH=lib hook", true)]
    [InlineData("PYTHONPATH=/opt/lib:TREE/lib hook", true)]
    [InlineData("LD_PRELOAD=/opt/x.so hook", false)]
    [InlineData("LD_PRELOAD=x.so hook", true)]
    [InlineData("LD_PRELOAD=TREE/x.so hook", true)]
    [InlineData("BASH_ENV=/etc/env hook", false)]
    [InlineData("BASH_ENV=env.sh hook", true)]
    [InlineData("NODE_OPTIONS=--max-old-space-size=4096 hook", false)]
    [InlineData("NODE_OPTIONS=--require=/opt/x.js hook", false)]
    [InlineData("NODE_OPTIONS='--require /opt/x.js' hook", false)]
    [InlineData("NODE_OPTIONS=--require=x hook", true)]
    [InlineData("NODE_OPTIONS='--import x' hook", true)]
    [InlineData("NODE_OPTIONS='-r ./x.js' hook", true)]
    [InlineData("PERL5OPT=-Mlib=lib hook", true)]
    [InlineData("PERL5OPT=-I/opt/lib hook", false)]
    [InlineData("PERL5OPT=-ITREE/lib hook", true)]
    [InlineData("RUBYOPT=-Ilib hook", true)]
    public void A_command_reaches_the_tree_when_a_word_of_it_names_a_path_there(string command, bool reaches)
    {
        (string repository, _) = Repository();
        Directory.CreateDirectory(Path.Combine(repository, "scripts"));
        File.WriteAllText(Path.Combine(repository, "hook.sh"), "#!/bin/sh\n");

        WorkTreeReach.CommandReaches(command.Replace("TREE", repository, StringComparison.Ordinal), AgentTrees.Of(Checkout(repository))).ShouldBe(reaches);
    }

    [Fact]
    public void A_command_naming_the_git_folder_is_not_taken_as_the_tree()
    {
        (string repository, _) = Repository();

        WorkTreeReach.CommandReaches(Path.Combine(repository, ".git", "hooks", "lint"), AgentTrees.Of(Checkout(repository))).ShouldBeFalse();
    }

    // The facts the panel and the hooks question read.

    [Fact]
    public async Task A_configuration_hook_is_taken_to_run_on_commits_and_pushes()
    {
        (string repository, _) = Repository();
        _sandbox.Git(repository, "config", "hook.lint.command", "/usr/bin/true");
        _sandbox.Git(repository, "config", "hook.lint.event", "pre-commit");
        GitTool tool = await _sandbox.ToolAsync();

        HooksFacts facts = await tool.ReadHooksAsync(Checkout(repository), Token);

        (facts.WillRun, facts.PrePushWillRun).ShouldBe((true, true));
    }

    // Skip.

    [Fact]
    public async Task With_hooks_skipped_a_configuration_hook_refuses_the_commit()
    {
        (string repository, _) = Repository();
        string before = Head(repository);
        _sandbox.Git(repository, "config", "hook.lint.command", _sandbox.MarkerScript("config-hook"));
        _sandbox.Git(repository, "config", "hook.lint.event", "post-commit");
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, new CommitOptions(RunHooks: false), Token);

        outcome.ShouldBe(new GitCommitRefused(CommitCodes.RepositoryUnsupported, Reason: null));
        Head(repository).ShouldBe(before);
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Fact]
    public async Task With_hooks_skipped_a_configuration_hook_in_the_users_own_configuration_refuses_the_push()
    {
        (string repository, string bare) = Repository();
        File.AppendAllText(Path.Combine(_sandbox.Home, ".gitconfig"), $"[hook \"tx\"]\n\tcommand = {_sandbox.MarkerScript("config-hook")}\n\tevent = reference-transaction\n");
        GitTool tool = await _sandbox.ToolAsync();
        PushDestination destination = (await tool.ReadPushDestinationAsync(Checkout(repository), Token)).ShouldBeOfType<PushDestinationFound>().Destination;

        GitPushOutcome outcome = await tool.PushAsync(Checkout(repository), destination, new PushOptions(RunHooks: false), Token);

        outcome.ShouldBe(new GitPushRefused(PushCodes.RepositoryUnsupported, Reason: null));
        _sandbox.PlainGit(bare, "rev-parse", "--verify", "-q", "refs/heads/main").Exit.ShouldNotBe(0);
    }

    // Run.

    [Fact]
    public async Task With_hooks_run_a_configuration_hook_whose_command_is_in_the_tree_refuses_the_commit()
    {
        (string repository, _) = Repository();
        string before = Head(repository);
        _sandbox.MarkerScript("tree-hook", Path.Combine(repository, "scripts", "hook.sh"));
        _sandbox.Git(repository, "config", "hook.lint.command", "./scripts/hook.sh");
        _sandbox.Git(repository, "config", "hook.lint.event", "pre-commit");
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, new CommitOptions(RunHooks: true, HooksFacts.Outside), Token);

        outcome.ShouldBe(new GitCommitRefused(CommitCodes.RepositoryUnsupported, Reason: null));
        Head(repository).ShouldBe(before);
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Fact]
    public async Task With_hooks_run_a_configuration_hook_whose_command_is_in_the_tree_refuses_the_push()
    {
        (string repository, string bare) = Repository();
        _sandbox.MarkerScript("tree-hook", Path.Combine(repository, "scripts", "hook.sh"));
        _sandbox.Git(repository, "config", "hook.check.command", Path.Combine(repository, "scripts", "hook.sh"));
        _sandbox.Git(repository, "config", "hook.check.event", "pre-push");
        GitTool tool = await _sandbox.ToolAsync();
        PushDestination destination = (await tool.ReadPushDestinationAsync(Checkout(repository), Token)).ShouldBeOfType<PushDestinationFound>().Destination;

        GitPushOutcome outcome = await tool.PushAsync(Checkout(repository), destination, new PushOptions(RunHooks: true, HooksFacts.Outside), Token);

        outcome.ShouldBe(new GitPushRefused(PushCodes.RepositoryUnsupported, Reason: null));
        _sandbox.PlainGit(bare, "rev-parse", "--verify", "-q", "refs/heads/main").Exit.ShouldNotBe(0);
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Fact]
    public async Task With_hooks_run_a_configuration_hook_outside_the_tree_lets_the_commit_and_the_push_through()
    {
        (string repository, string bare) = Repository();
        _sandbox.Git(repository, "config", "hook.lint.command", "/usr/bin/true");
        _sandbox.Git(repository, "config", "hook.lint.event", "pre-commit");
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome committed = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, new CommitOptions(RunHooks: true, HooksFacts.Outside), Token);
        PushDestination destination = (await tool.ReadPushDestinationAsync(Checkout(repository), Token)).ShouldBeOfType<PushDestinationFound>().Destination;
        GitPushOutcome pushed = await tool.PushAsync(Checkout(repository), destination, new PushOptions(RunHooks: true, HooksFacts.Outside), Token);

        committed.ShouldBeOfType<GitCommitMade>();
        pushed.ShouldBeOfType<GitPushed>();
        _sandbox.Git(bare, "rev-parse", "refs/heads/main").Trim().ShouldBe(Head(repository));
    }
}
