using System.Diagnostics;
using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Feature 0035, AC-5 to AC-8 and AC-14: choosing where a thread's branch goes, and pushing it, against real repositories and bare
/// remotes in a temporary folder. Never a real network or a real remote. Git's <c>file</c> protocol is allowed in the sandbox's own
/// home configuration only, never by Saffron.
/// </summary>
[HostOnly(HostNeed.RealGit)]
public sealed class PushTests : IDisposable
{
    private readonly GitSandbox _sandbox = new();

    public PushTests() =>
        File.WriteAllText(Path.Combine(_sandbox.Home, ".gitconfig"), "[protocol \"file\"]\n\tallow = always\n[user]\n\tname = Ada Example\n\temail = ada@example.invalid\n");

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    private static readonly PushOptions NoHooks = new(RunHooks: false);

    /// <summary>Far above what any run here needs to settle its pipes: reached only when a background process was not killed.</summary>
    private static readonly TimeSpan LongGrace = TimeSpan.FromSeconds(60);

    private static readonly PushOptions Hooks = new(RunHooks: true, HooksFacts.Outside);

    private static CommitPlace Checkout(string repository, string? branch = null) => new(repository, Path.Combine(repository, ".git"), Path.Combine(repository, ".git"), branch);

    /// <summary>An empty bare repository, as a remote.</summary>
    private string Bare(string name)
    {
        string folder = _sandbox.Combine(name + ".git");
        _sandbox.Git(_sandbox.Root, "init", "-q", "--bare", "-b", "main", folder);
        return folder;
    }

    private string Head(string repository, string reference = "HEAD") => _sandbox.Git(repository, "rev-parse", reference).Trim();

    private string? RemoteTip(string bare, string branch)
    {
        (int exit, string output, _) = _sandbox.PlainGit(bare, "rev-parse", "--verify", "-q", "refs/heads/" + branch);
        return exit == 0 ? output.Trim() : null;
    }

    private static async Task<PushDestination> DestinationAsync(GitTool tool, CommitPlace place) =>
        (await tool.ReadPushDestinationAsync(place, Token)).ShouldBeOfType<PushDestinationFound>().Destination;

    private static async Task<string> UnavailableAsync(GitTool tool, CommitPlace place) =>
        (await tool.ReadPushDestinationAsync(place, Token)).ShouldBeOfType<PushDestinationUnavailable>().Code;

    // AC-5: the destination.

    [Fact]
    public async Task A_repository_with_no_remote_has_no_destination()
    {
        string repository = _sandbox.Repository();
        GitTool tool = await _sandbox.ToolAsync();

        (await UnavailableAsync(tool, Checkout(repository))).ShouldBe(PushUnavailableCodes.NoRemote);
    }

    [Theory]
    [InlineData(HistoryForgery.Grafts)]
    [InlineData(HistoryForgery.Shallow)]
    public async Task What_there_is_to_push_is_counted_past_a_file_that_hides_it_and_the_push_itself_reads_the_users_grafts(string by)
    {
        // Feature 0057: whoever really uses grafts may not have the commits they leave out, and a push that goes by the true parents then fails.
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "backup", Bare("backup"));
        _sandbox.Git(repository, "push", "-q", "backup", "main");
        string known = Head(repository);
        _sandbox.Commit(repository, "one");
        _sandbox.Commit(repository, "two");
        HistoryForgery.Forge(_sandbox, repository, by, Head(repository), known);
        List<(string Command, bool Grafts)> started = [];
        GitTool tool = await _sandbox.ToolAsync(change: options => options with
        {
            Starting = (arguments, environment) => started.Add((GitCommands.Subcommand(arguments) ?? string.Empty, !environment.ContainsKey("GIT_GRAFT_FILE"))),
        });

        PushDestination destination = await DestinationAsync(tool, Checkout(repository));
        await tool.PushAsync(Checkout(repository), destination, NoHooks, Token);

        destination.CommitsAhead.ShouldBe(2);
        started.Where(call => call.Command == "push").ShouldNotBeEmpty();
        started.ShouldAllBe(call => call.Command != "push" || call.Grafts);
        started.ShouldContain(("rev-list", false));
    }

    [Fact]
    public async Task The_only_remote_is_chosen_with_a_branch_of_the_same_name_not_yet_known_there()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "backup", Bare("backup"));
        GitTool tool = await _sandbox.ToolAsync();

        PushDestination destination = await DestinationAsync(tool, Checkout(repository));

        destination.ShouldBe(new PushDestination("backup", "main", "main", UpstreamSet: false, Head(repository), DestinationKnown: false, CommitsAhead: null) { SetsUpstream = true, LocalFolder = true });
        destination.SomethingToPush.ShouldBeTrue();
    }

    [Fact]
    public async Task With_several_remotes_and_no_upstream_origin_is_chosen()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "fork", Bare("fork"));
        _sandbox.Git(repository, "remote", "add", "origin", Bare("origin"));
        GitTool tool = await _sandbox.ToolAsync();

        (await DestinationAsync(tool, Checkout(repository))).Remote.ShouldBe("origin");
    }

    [Fact]
    public async Task With_several_remotes_none_of_them_origin_and_no_upstream_there_is_no_destination()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "fork", Bare("fork"));
        _sandbox.Git(repository, "remote", "add", "backup", Bare("backup"));
        GitTool tool = await _sandbox.ToolAsync();

        (await UnavailableAsync(tool, Checkout(repository))).ShouldBe(PushUnavailableCodes.SeveralRemotes);
    }

    [Fact]
    public async Task The_branchs_upstream_is_chosen_over_origin()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", Bare("origin"));
        _sandbox.Git(repository, "remote", "add", "fork", Bare("fork"));
        _sandbox.Git(repository, "config", "branch.main.remote", "fork");
        _sandbox.Git(repository, "config", "branch.main.merge", "refs/heads/main");
        GitTool tool = await _sandbox.ToolAsync();

        PushDestination destination = await DestinationAsync(tool, Checkout(repository));

        (destination.Remote, destination.Branch, destination.DestinationBranch, destination.UpstreamSet, destination.SetsUpstream).ShouldBe(("fork", "main", "main", true, false));
    }

    [Fact]
    public async Task An_upstream_branch_of_another_name_is_never_pushed_to()
    {
        // Decided on record, pending the owner: as git's push.default=simple, never to a branch of another name.
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", Bare("origin"));
        _sandbox.Git(repository, "config", "branch.main.remote", "origin");
        _sandbox.Git(repository, "config", "branch.main.merge", "refs/heads/trunk");
        GitTool tool = await _sandbox.ToolAsync();

        (await UnavailableAsync(tool, Checkout(repository))).ShouldBe(PushUnavailableCodes.UpstreamNameDiffers);
    }

    [Fact]
    public async Task An_upstream_on_the_repository_itself_is_passed_over_for_the_only_remote()
    {
        // `git checkout --track` from a local branch sets branch.<b>.remote to "."; that is no place to push to.
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", Bare("origin"));
        _sandbox.Git(repository, "config", "branch.main.remote", ".");
        _sandbox.Git(repository, "config", "branch.main.merge", "refs/heads/base");
        GitTool tool = await _sandbox.ToolAsync();

        PushDestination destination = await DestinationAsync(tool, Checkout(repository));
        GitPushOutcome outcome = await tool.PushAsync(Checkout(repository), destination, NoHooks, Token);

        (destination.Remote, destination.DestinationBranch, destination.UpstreamSet, destination.SetsUpstream).ShouldBe(("origin", "main", false, false));
        outcome.ShouldBeOfType<GitPushed>().SetUpstream.ShouldBeFalse();
        _sandbox.Git(repository, "config", "branch.main.remote").Trim().ShouldBe(".", "the user's own upstream is never overwritten");
    }

    [Fact]
    public async Task A_detached_head_cannot_be_pushed()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", Bare("origin"));
        _sandbox.Git(repository, "checkout", "-q", "--detach");
        GitTool tool = await _sandbox.ToolAsync();

        (await UnavailableAsync(tool, Checkout(repository))).ShouldBe(PushUnavailableCodes.Detached);
    }

    [Fact]
    public async Task A_worktree_whose_checked_out_branch_is_not_the_threads_cannot_be_pushed()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", Bare("origin"));
        GitTool tool = await _sandbox.ToolAsync();

        (await UnavailableAsync(tool, Checkout(repository, branch: "saffron/other-0193a6"))).ShouldBe(PushUnavailableCodes.NotOnBranch);
    }

    [Fact]
    public async Task A_remote_whose_name_reads_as_an_option_is_never_handed_to_git()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "config", "remote.--force.url", Bare("forced"));
        GitTool tool = await _sandbox.ToolAsync();

        (await UnavailableAsync(tool, Checkout(repository))).ShouldBe(PushUnavailableCodes.InvalidName);
    }

    [Fact]
    public async Task A_branch_with_no_commit_cannot_be_pushed()
    {
        string repository = _sandbox.Combine("empty");
        Directory.CreateDirectory(repository);
        _sandbox.Git(repository, "init", "-q", "-b", "main");
        _sandbox.Git(repository, "remote", "add", "origin", Bare("origin"));
        GitTool tool = await _sandbox.ToolAsync();

        (await UnavailableAsync(tool, Checkout(repository))).ShouldBe(PushUnavailableCodes.NoCommits);
    }

    // AC-6: the push.

    [Fact]
    public async Task A_first_push_makes_the_branch_and_sets_the_upstream_and_the_next_one_fast_forwards()
    {
        string repository = _sandbox.Repository();
        string bare = Bare("origin");
        _sandbox.Git(repository, "remote", "add", "origin", bare);
        GitTool tool = await _sandbox.ToolAsync();
        PushDestination first = await DestinationAsync(tool, Checkout(repository));

        GitPushOutcome outcome = await tool.PushAsync(Checkout(repository), first, NoHooks, Token);

        outcome.ShouldBe(new GitPushed("origin", "main", "main", Head(repository), PushedAs.Created, HooksRan: false, SetUpstream: true));
        RemoteTip(bare, "main").ShouldBe(Head(repository));
        _sandbox.Git(repository, "config", "branch.main.remote").Trim().ShouldBe("origin");
        _sandbox.Git(repository, "config", "branch.main.merge").Trim().ShouldBe("refs/heads/main");

        _sandbox.Commit(repository, "second");
        PushDestination second = await DestinationAsync(tool, Checkout(repository));
        (second.UpstreamSet, second.DestinationKnown, second.CommitsAhead, second.SomethingToPush).ShouldBe((true, true, 1, true));

        (await tool.PushAsync(Checkout(repository), second, NoHooks, Token)).ShouldBeOfType<GitPushed>().ShouldSatisfyAllConditions(
            pushed => pushed.As.ShouldBe(PushedAs.FastForwarded),
            pushed => pushed.SetUpstream.ShouldBeFalse());
        RemoteTip(bare, "main").ShouldBe(Head(repository));
    }

    [Fact]
    public async Task A_branch_the_remote_already_has_is_up_to_date_and_has_nothing_to_push()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", Bare("origin"));
        GitTool tool = await _sandbox.ToolAsync();
        await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), NoHooks, Token);
        PushDestination again = await DestinationAsync(tool, Checkout(repository));

        again.SomethingToPush.ShouldBeFalse();
        (await tool.PushAsync(Checkout(repository), again, NoHooks, Token)).ShouldBeOfType<GitPushed>().As.ShouldBe(PushedAs.UpToDate);
    }

    [Fact]
    public async Task A_linked_worktree_pushes_the_threads_own_branch()
    {
        string repository = _sandbox.Repository();
        string bare = Bare("origin");
        _sandbox.Git(repository, "remote", "add", "origin", bare);
        string worktree = _sandbox.Combine("worktrees", "t1");
        _sandbox.Git(repository, "worktree", "add", "-q", "-b", "saffron/tidy-0193a6", worktree);
        _sandbox.Commit(worktree, "thread work");
        CommitPlace place = new(worktree, Path.Combine(repository, ".git", "worktrees", "t1"), Path.Combine(repository, ".git"), "saffron/tidy-0193a6");
        GitTool tool = await _sandbox.ToolAsync();

        PushDestination destination = await DestinationAsync(tool, place);
        GitPushOutcome outcome = await tool.PushAsync(place, destination, NoHooks, Token);

        outcome.ShouldBeOfType<GitPushed>().As.ShouldBe(PushedAs.Created);
        RemoteTip(bare, "saffron/tidy-0193a6").ShouldBe(Head(worktree));
        RemoteTip(bare, "main").ShouldBeNull();
    }

    [Fact]
    public async Task A_remote_hook_that_refuses_is_rejected_remote_with_its_reason()
    {
        string repository = _sandbox.Repository();
        string bare = Bare("origin");
        GitSandbox.WriteExecutable(Path.Combine(bare, "hooks", "pre-receive"), "#!/bin/sh\necho 'no pushes today' >&2\nexit 1\n");
        _sandbox.Git(repository, "remote", "add", "origin", bare);
        GitTool tool = await _sandbox.ToolAsync();

        GitPushOutcome outcome = await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), NoHooks, Token);

        outcome.ShouldBe(new GitPushRefused(PushCodes.RejectedRemote, "pre-receive hook declined"));
        RemoteTip(bare, "main").ShouldBeNull();
    }

    [Fact]
    public async Task A_remote_that_moved_on_is_rejected_as_non_fast_forward_and_left_as_it_was()
    {
        string repository = _sandbox.Repository();
        string bare = Bare("origin");
        _sandbox.Git(repository, "remote", "add", "origin", bare);
        GitTool tool = await _sandbox.ToolAsync();
        await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), NoHooks, Token);

        // Someone else pushes first.
        string other = _sandbox.Combine("other");
        _sandbox.Git(_sandbox.Root, "clone", "-q", bare, other);
        _sandbox.Commit(other, "theirs");
        _sandbox.Git(other, "push", "-q", "origin", "main");
        string theirs = Head(other);
        _sandbox.Commit(repository, "ours");

        GitPushOutcome outcome = await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), NoHooks, Token);

        outcome.ShouldBeOfType<GitPushRefused>().Code.ShouldBe(PushCodes.RejectedNonFastForward);
        RemoteTip(bare, "main").ShouldBe(theirs);
    }

    [Fact]
    public async Task A_remote_that_is_not_there_is_unreachable()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", _sandbox.Combine("nowhere", "remote.git"));
        GitTool tool = await _sandbox.ToolAsync();

        GitPushOutcome outcome = await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), NoHooks, Token);

        outcome.ShouldBeOfType<GitPushRefused>().Code.ShouldBe(PushCodes.Unreachable);
    }

    [Fact]
    public async Task A_branch_that_moved_since_the_destination_was_read_is_not_pushed()
    {
        string repository = _sandbox.Repository();
        string bare = Bare("origin");
        _sandbox.Git(repository, "remote", "add", "origin", bare);
        GitTool tool = await _sandbox.ToolAsync();
        PushDestination destination = await DestinationAsync(tool, Checkout(repository));
        _sandbox.Commit(repository, "after the panel looked");

        (await tool.PushAsync(Checkout(repository), destination, NoHooks, Token)).ShouldBe(new GitPushRefused(PushCodes.BranchMoved, Reason: null));
        RemoteTip(bare, "main").ShouldBeNull();
    }

    [Fact]
    public async Task A_destination_for_another_branch_than_the_one_checked_out_is_not_pushed()
    {
        string repository = _sandbox.Repository();
        string bare = Bare("origin");
        _sandbox.Git(repository, "remote", "add", "origin", bare);
        GitTool tool = await _sandbox.ToolAsync();
        PushDestination destination = await DestinationAsync(tool, Checkout(repository));
        _sandbox.Git(repository, "checkout", "-q", "-b", "elsewhere");

        (await tool.PushAsync(Checkout(repository), destination, NoHooks, Token)).ShouldBe(new GitPushRefused(PushCodes.NoDestination, Reason: null));
        RemoteTip(bare, "main").ShouldBeNull();
    }

    [Fact]
    public async Task A_destination_with_a_name_that_reads_as_an_option_is_refused_before_git_runs()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", Bare("origin"));
        List<string> started = [];
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { Starting = (arguments, _) => started.Add(GitCommands.Subcommand(arguments) ?? string.Empty) });
        PushDestination destination = await DestinationAsync(tool, Checkout(repository));

        GitPushOutcome outcome = await tool.PushAsync(Checkout(repository), destination with { Remote = "--mirror" }, NoHooks, Token);

        outcome.ShouldBe(new GitPushRefused(PushCodes.NoDestination, Reason: null));
        started.ShouldNotContain("push");
    }

    // AC-6: the environment of each call.

    [Fact]
    public async Task Only_the_push_has_the_network_and_the_session_variables_and_every_other_call_keeps_both_walls()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", Bare("origin"));
        List<(string Subcommand, IReadOnlyDictionary<string, string> Environment)> started = [];
        Dictionary<string, string> captured = new()
        {
            ["PATH"] = _sandbox.PathValue,
            ["HOME"] = _sandbox.Home,
            ["SSH_AUTH_SOCK"] = _sandbox.Combine("agent.sock"),
            ["DISPLAY"] = ":99",
            ["WAYLAND_DISPLAY"] = "wayland-99",
            ["DBUS_SESSION_BUS_ADDRESS"] = "unix:path=" + _sandbox.Combine("bus"),
            ["XDG_RUNTIME_DIR"] = _sandbox.Combine("run"),
        };
        GitTool tool = await _sandbox.ToolAsync(change: options => options with
        {
            PassThroughEnvironment = captured,
            Starting = (arguments, environment) => started.Add((GitCommands.Subcommand(arguments) ?? string.Empty, environment)),
        });

        await tool.ReadHooksAsync(Checkout(repository), Token);
        (await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), NoHooks, Token)).ShouldBeOfType<GitPushed>();

        started.Count(call => call.Subcommand == "push").ShouldBe(1);
        started.Count.ShouldBeGreaterThan(3);
        foreach ((string subcommand, IReadOnlyDictionary<string, string> environment) in started)
        {
            IReadOnlyList<string> keys = PairKeys(environment);
            if (subcommand == "push")
            {
                keys.ShouldNotContain("protocol.allow");
                keys.ShouldNotContain("credential.helper");
                foreach (string name in GitEnvironment.NetworkPassThroughNames)
                {
                    environment[name].ShouldBe(captured[name]);
                }
            }
            else
            {
                keys.ShouldContain("protocol.allow", subcommand);
                keys.ShouldContain("credential.helper", subcommand);
                environment.Keys.Intersect(GitEnvironment.NetworkPassThroughNames).ShouldBeEmpty(subcommand);
            }

            environment["GIT_TERMINAL_PROMPT"].ShouldBe("0");
        }
    }

    [Fact]
    public async Task The_push_runs_in_a_session_of_its_own_with_no_controlling_terminal()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", Bare("origin"));
        string seen = Path.Combine(_sandbox.Markers, "session");
        GitSandbox.WriteExecutable(Path.Combine(repository, ".git", "hooks", "pre-push"), $"#!/bin/sh\ns=$(cat /proc/$$/stat)\necho \"${{s##*) }}\" > '{seen}'\nexit 0\n");
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), Hooks, Token)).ShouldBeOfType<GitPushed>();

        (string hookSession, string hookTerminal) = SessionAndTerminal(File.ReadAllText(seen));
        (string ourSession, _) = SessionAndTerminal(File.ReadAllText("/proc/self/stat")[(File.ReadAllText("/proc/self/stat").LastIndexOf(')') + 2)..]);
        hookSession.ShouldNotBe(ourSession);
        hookTerminal.ShouldBe("0");
    }

    // AC-8: hooks.

    [Fact]
    public async Task A_pre_push_hook_is_named_and_runs_when_the_answer_is_run()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", Bare("origin"));
        _sandbox.MarkerScript("pre-push", Path.Combine(repository, ".git", "hooks", "pre-push"));
        GitTool tool = await _sandbox.ToolAsync();

        HooksFacts facts = await tool.ReadHooksAsync(Checkout(repository), Token);
        GitPushOutcome outcome = await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), Hooks, Token);

        (facts.WillRun, facts.PrePushWillRun).ShouldBe((true, true));
        outcome.ShouldBeOfType<GitPushed>().HooksRan.ShouldBeTrue();
        _sandbox.MarkersLeft().ShouldBe(["pre-push"]);
    }

    [Fact]
    public async Task A_pre_push_hook_does_not_run_when_the_answer_is_skip()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", Bare("origin"));
        _sandbox.MarkerScript("pre-push", Path.Combine(repository, ".git", "hooks", "pre-push"));
        _sandbox.MarkerScript("reference-transaction", Path.Combine(repository, ".git", "hooks", "reference-transaction"));
        GitTool tool = await _sandbox.ToolAsync();

        GitPushOutcome outcome = await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), NoHooks, Token);

        outcome.ShouldBeOfType<GitPushed>().HooksRan.ShouldBeFalse();
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_pre_push_hook_that_refuses_fails_the_push_with_its_reason()
    {
        string repository = _sandbox.Repository();
        string bare = Bare("origin");
        _sandbox.Git(repository, "remote", "add", "origin", bare);
        GitSandbox.WriteExecutable(Path.Combine(repository, ".git", "hooks", "pre-push"), "#!/bin/sh\necho 'error: tests failed' >&2\nexit 1\n");
        GitTool tool = await _sandbox.ToolAsync();

        GitPushOutcome outcome = await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), Hooks, Token);

        outcome.ShouldBeOfType<GitPushRefused>().Code.ShouldBe(PushCodes.Failed);
        RemoteTip(bare, "main").ShouldBeNull();
    }

    [Fact]
    public async Task A_hooks_folder_in_the_work_tree_that_changed_since_the_thread_started_runs_nothing_and_pushes_nothing()
    {
        string repository = _sandbox.Repository();
        string bare = Bare("origin");
        _sandbox.Git(repository, "remote", "add", "origin", bare);
        _sandbox.Git(repository, "config", "core.hooksPath", ".githooks");
        _sandbox.MarkerScript("tracked-hook", Path.Combine(repository, ".githooks", "pre-commit"));
        GitTool tool = await _sandbox.ToolAsync();
        HooksFacts started = await tool.ReadHooksAsync(Checkout(repository), Token);
        _sandbox.MarkerScript("planted-hook", Path.Combine(repository, ".githooks", "pre-push"));

        GitPushOutcome outcome = await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), new PushOptions(RunHooks: true, started.Fingerprint), Token);

        outcome.ShouldBe(new GitPushRefused(PushCodes.HooksChanged, Reason: null) { CanLeaveHooksOut = true });
        _sandbox.MarkersLeft().ShouldBeEmpty();
        RemoteTip(bare, "main").ShouldBeNull();
    }

    // ADR 0075, amendment 8 (issue #72): "Push without hooks".

    /// <summary>H-S7, for a push.</summary>
    [Theory]
    [InlineData("--global")]
    [InlineData("--local")]
    public async Task Changed_hooks_beside_one_in_the_configuration_are_refused_without_an_offer(string where)
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", Bare("origin"));
        _sandbox.Git(repository, "config", "core.hooksPath", ".githooks");
        GitTool tool = await _sandbox.ToolAsync();
        HooksFacts started = await tool.ReadHooksAsync(Checkout(repository), Token);
        _sandbox.MarkerScript("planted-hook", Path.Combine(repository, ".githooks", "pre-push"));
        _sandbox.MarkerScript("configured", _sandbox.Combine("configured-hook"));
        _sandbox.Git(repository, "config", where, "hook.mark.command", _sandbox.Combine("configured-hook"));
        _sandbox.Git(repository, "config", where, "hook.mark.event", "pre-push");

        GitPushOutcome outcome = await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), new PushOptions(RunHooks: true, started.Fingerprint), Token);

        outcome.ShouldBe(new GitPushRefused(PushCodes.HooksChanged, Reason: null));
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Changed_hooks_are_left_out_of_the_push_asked_for_and_hooks_as_they_were_never_are(bool changed)
    {
        string repository = _sandbox.Repository();
        string bare = Bare("origin");
        _sandbox.Git(repository, "remote", "add", "origin", bare);
        _sandbox.Git(repository, "config", "core.hooksPath", ".githooks");
        GitTool tool = await _sandbox.ToolAsync();
        string? before = (await tool.ReadHooksAsync(Checkout(repository), Token)).Fingerprint;
        _sandbox.MarkerScript("planted-hook", Path.Combine(repository, ".githooks", "pre-push"));
        _sandbox.MarkerScript("planted-transaction", Path.Combine(repository, ".githooks", "reference-transaction"));
        string? baseline = changed ? before : (await tool.ReadHooksAsync(Checkout(repository), Token)).Fingerprint;
        PushOptions options = new(RunHooks: true, baseline) { WithoutChangedHooks = true };

        GitPushOutcome outcome = await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), options, Token);

        _sandbox.MarkersLeft().ShouldBeEmpty();
        if (changed)
        {
            outcome.ShouldBeOfType<GitPushed>().HooksRan.ShouldBeFalse();
            RemoteTip(bare, "main").ShouldNotBeNull();
        }
        else
        {
            outcome.ShouldBe(new GitPushRefused(PushCodes.HooksNotChanged, Reason: null));
            RemoteTip(bare, "main").ShouldBeNull();
        }
    }

    // The limit and cancelling.

    [Fact]
    public async Task Cancelling_kills_git_and_answers_cancelled()
    {
        string repository = _sandbox.Repository();
        string bare = Bare("origin");
        _sandbox.Git(repository, "remote", "add", "origin", bare);
        string started = Fifo("started");
        string never = Fifo("never");
        GitSandbox.WriteExecutable(Path.Combine(repository, ".git", "hooks", "pre-push"), $"#!/bin/sh\necho go > '{started}'\ncat '{never}' > /dev/null\n");
        GitTool tool = await _sandbox.ToolAsync();
        PushDestination destination = await DestinationAsync(tool, Checkout(repository));
        using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);

        Task<GitPushOutcome> pushing = tool.PushAsync(Checkout(repository), destination, Hooks, cancel.Token);
        await StartedAsync(pushing, started);
        await cancel.CancelAsync();

        (await pushing).ShouldBe(new GitPushRefused(PushCodes.Cancelled, Reason: null));
        RemoteTip(bare, "main").ShouldBeNull();
    }

    /// <summary>
    /// Review of stream A, M-1: a hook's background process keeps git's standard error open after git is killed. Cancel kills git's
    /// whole process group, the background process with it, so the answer does not wait for it. The grace is far above what a run
    /// needs; were the group not killed, the call would return only after it, and the background process would still be running.
    /// </summary>
    [Fact]
    public async Task Cancelling_does_not_wait_for_what_a_hook_left_running_in_the_background()
    {
        // The pre-push hook leaves a process behind and ends, so that process is no longer in git's tree; the remote's hook holds the push.
        string repository = _sandbox.Repository();
        string bare = Bare("origin");
        _sandbox.Git(repository, "remote", "add", "origin", bare);
        string started = Fifo("started");
        string never = Fifo("never");
        string pid = _sandbox.Combine("sleeper.pid");
        GitSandbox.WriteExecutable(Path.Combine(repository, ".git", "hooks", "pre-push"), $"#!/bin/sh\nsleep 100000 &\necho $! > '{pid}'\n");
        GitSandbox.WriteExecutable(Path.Combine(bare, "hooks", "pre-receive"), $"#!/bin/sh\necho go > '{started}'\ncat '{never}' > /dev/null\n");
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { StreamsGrace = LongGrace });
        PushDestination destination = await DestinationAsync(tool, Checkout(repository));
        using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);

        try
        {
            Task<GitPushOutcome> pushing = tool.PushAsync(Checkout(repository), destination, Hooks, cancel.Token);
            await StartedAsync(pushing, started);
            await cancel.CancelAsync();

            (await pushing).ShouldBe(new GitPushRefused(PushCodes.Cancelled, Reason: null));
            Leftovers.Running(Leftovers.PidIn(pid).ShouldNotBeNull()).ShouldBeFalse("the hook's background process went with git's group");
        }
        finally
        {
            // Whatever failed, nothing is left running: a cancel kills the push, and the sleep is killed by its own pid.
            await cancel.CancelAsync();
            Leftovers.Kill(pid);
        }
    }

    [Fact]
    public async Task The_limit_does_not_wait_for_what_a_hook_left_running_in_the_background()
    {
        string repository = _sandbox.Repository();
        string bare = Bare("origin");
        _sandbox.Git(repository, "remote", "add", "origin", bare);
        string never = Fifo("never");
        string pid = _sandbox.Combine("sleeper.pid");
        GitSandbox.WriteExecutable(Path.Combine(repository, ".git", "hooks", "pre-push"), $"#!/bin/sh\nsleep 100000 &\necho $! > '{pid}'\n");
        GitSandbox.WriteExecutable(Path.Combine(bare, "hooks", "pre-receive"), $"#!/bin/sh\ncat '{never}' > /dev/null\n");
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { PushTimeout = TimeSpan.FromSeconds(5), StreamsGrace = LongGrace });

        try
        {
            (await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), Hooks, Token)).ShouldBe(new GitPushRefused(PushCodes.TimedOut, Reason: null));

            // The limit is generous, so the pre-push hook ran and left its process before it struck; if not, this says so.
            int sleeper = Leftovers.PidIn(pid).ShouldNotBeNull("the pre-push hook had started its background process before the limit");
            Leftovers.Running(sleeper).ShouldBeFalse("the hook's background process went with git's group");
        }
        finally
        {
            Leftovers.Kill(pid);
        }
    }

    /// <summary>
    /// Review of stream A, M-1 and N-1: git exits and a hook's background process holds its pipes open (git 2.53 gives a pre-push hook
    /// git's own standard output). The call returns after the grace, not when that process ends, and the porcelain line git printed
    /// before it exited is read: the push is reported. The default grace is used, far above what reading a line needs.
    /// </summary>
    [Fact]
    public async Task A_push_that_ends_does_not_wait_for_what_a_hook_left_running_past_the_grace()
    {
        string repository = _sandbox.Repository();
        string bare = Bare("origin");
        _sandbox.Git(repository, "remote", "add", "origin", bare);
        string pid = _sandbox.Combine("sleeper.pid");
        GitSandbox.WriteExecutable(Path.Combine(repository, ".git", "hooks", "pre-push"), $"#!/bin/sh\nsleep 100000 &\necho $! > '{pid}'\nexit 0\n");
        GitTool tool = await _sandbox.ToolAsync();

        try
        {
            GitPushOutcome outcome = await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), Hooks, Token);

            outcome.ShouldBeOfType<GitPushed>().As.ShouldBe(PushedAs.Created);
            RemoteTip(bare, "main").ShouldBe(Head(repository));
        }
        finally
        {
            Leftovers.Kill(pid);
        }
    }

    [Fact]
    public async Task Without_the_program_that_starts_a_session_git_is_unavailable_for_the_push()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", Bare("origin"));
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { NewSessionProgram = _sandbox.Combine("no-setsid") });

        (await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), NoHooks, Token)).ShouldBe(new GitPushRefused(PushCodes.GitUnavailable, Reason: null));
    }

    [Fact]
    public async Task Hooks_ran_only_when_a_pre_push_hook_was_there_to_run()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", Bare("origin"));
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), Hooks, Token)).ShouldBeOfType<GitPushed>().HooksRan.ShouldBeFalse();
    }

    /// <summary>Waits until the hook says it started; fails, never hangs, when the push ends first.</summary>
    private static async Task StartedAsync(Task<GitPushOutcome> pushing, string started)
    {
        Task<string> reading = Task.Run(() => File.ReadAllText(started), Token);
        Task first = await Task.WhenAny(pushing, reading);
        if (first == pushing)
        {
            // Unblock the reader: open the pipe's other end and close it.
            using (FileStream writer = new(started, FileMode.Open, FileAccess.Write))
            {
            }

            Assert.Fail($"The push ended before its hook started: {await pushing}");
        }

        (await reading).ShouldBe("go\n");
    }

    [Fact]
    public async Task A_push_past_its_limit_is_killed_and_timed_out()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", Bare("origin"));
        string never = Fifo("never");
        GitSandbox.WriteExecutable(Path.Combine(repository, ".git", "hooks", "pre-push"), $"#!/bin/sh\ncat '{never}' > /dev/null\n");
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { PushTimeout = TimeSpan.FromMilliseconds(300) });

        GitPushOutcome outcome = await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), Hooks, Token);

        outcome.ShouldBe(new GitPushRefused(PushCodes.TimedOut, Reason: null));
    }

    [Fact]
    public void The_push_limit_is_ten_minutes()
    {
        new GitOptions { PassThroughEnvironment = new Dictionary<string, string>() }.PushTimeout.ShouldBe(TimeSpan.FromMinutes(10));
    }

    // AC-14: the log.

    [Fact]
    public async Task The_log_says_the_outcome_the_remotes_name_and_whether_hooks_ran_and_never_a_url_or_gits_words()
    {
        string repository = _sandbox.Repository();
        string bare = Bare("origin");
        GitSandbox.WriteExecutable(Path.Combine(bare, "hooks", "pre-receive"), "#!/bin/sh\necho 'secret-hook-words' >&2\nexit 1\n");
        _sandbox.Git(repository, "remote", "add", "origin", "file://" + bare);
        _sandbox.Git(repository, "remote", "add", "spare", _sandbox.Combine("nowhere.git"));
        GitTool tool = await _sandbox.ToolAsync();

        await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), NoHooks, Token);

        string refused = _sandbox.Logger.Lines.Single(line => line.Id.Id == 6017).Text;
        refused.ShouldContain(PushCodes.RejectedRemote);
        refused.ShouldContain("origin");
        foreach ((_, string text) in _sandbox.Logger.Lines)
        {
            text.ShouldNotContain(bare);
            text.ShouldNotContain("file://");
            text.ShouldNotContain("secret-hook-words");
            text.ShouldNotContain("declined");
        }
    }

    [Fact]
    public async Task A_push_that_succeeds_is_logged_with_its_outcome_and_remote()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", Bare("origin"));
        GitTool tool = await _sandbox.ToolAsync();

        await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), NoHooks, Token);

        string line = _sandbox.Logger.Lines.Single(entry => entry.Id.Id == 6016).Text;
        line.ShouldContain("created");
        line.ShouldContain("origin");
    }

    [Fact]
    public async Task The_logged_remote_name_has_each_hidden_character_drawn_as_a_replacement()
    {
        // Infosec over feature 0035, N-1.
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "orig\u200Bin", Bare("origin"));
        GitTool tool = await _sandbox.ToolAsync();

        await tool.PushAsync(Checkout(repository), await DestinationAsync(tool, Checkout(repository)), NoHooks, Token);

        string line = _sandbox.Logger.Lines.Single(entry => entry.Id.Id == 6016).Text;
        line.ShouldContain("orig\uFFFDin");
        line.ShouldNotContain("\u200B");
    }

    private static IReadOnlyList<string> PairKeys(IReadOnlyDictionary<string, string> environment)
    {
        int count = int.Parse(environment["GIT_CONFIG_COUNT"], System.Globalization.CultureInfo.InvariantCulture);
        return [.. Enumerable.Range(0, count).Select(index => environment["GIT_CONFIG_KEY_" + index])];
    }

    /// <summary>The session id and the controlling terminal's number, from the fields of <c>/proc/&lt;pid&gt;/stat</c> after the name.</summary>
    private static (string Session, string Terminal) SessionAndTerminal(string afterName)
    {
        string[] fields = afterName.Trim().Split(' ');
        return (fields[3], fields[4]);
    }

    /// <summary>A named pipe in the sandbox: opening one end waits for the other, a definite signal between the test and a hook.</summary>
    private string Fifo(string name)
    {
        string path = _sandbox.Combine(name + ".fifo");
        using Process made = Process.Start("/usr/bin/mkfifo", [path]);
        made.WaitForExit();
        made.ExitCode.ShouldBe(0);
        return path;
    }
}
