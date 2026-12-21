using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0026, AC-4 (round 2, extending ADR 0067 point 6; round 3, infosec R2-1 and R2-2, reviewer Minors 1 to 3): an agent's
/// run of a listed project command's exact line is offered Allow for this thread only when the line is the thread's copy's,
/// the last commit's <c>.saffron/commands.yml</c> lists it too, it starts in the working folder, and its input is plainly the
/// run tool's with no network asked for and no key given twice. Anything else is asked as an ordinary command.
/// </summary>
public sealed class ListedLineTests : IAsyncDisposable
{
    /// <summary>A compound line, as the repository's own check is: never offered Always allow as an agent's own command.</summary>
    private const string Check = "true && echo checked";

    private const string CommittedPath = ".saffron/commands.yml";

    private const string File = "check: \"" + Check + "\"\n";

    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static PermissionRequest Run(string callId, string command, string? input = null) =>
        input is null ? FakeAsk.Command(callId, command).Request
            : new PermissionRequest(callId, "Bash", ToolEffect.Runs, command, input, ToolVerdict.Allowed, command, null, PermissionFlags.None);

    private static string Input(string fields) => "{\"command\":\"" + System.Text.Json.JsonEncodedText.Encode(Check) + "\"" + fields + "}";

    [Fact]
    public async Task An_agents_run_of_a_listed_and_committed_line_is_offered_allow_for_this_thread_and_then_runs_without_asking()
    {
        (ThreadId thread, ThreadView view) = await AskedAsync([Run("c1", Check)]);
        await using (view)
        {
            view.Approval!.Offer.ShouldBe(ApprovalOfferKind.ForThread);
            (await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval.RequestSeq, ApprovalAnswer.AlwaysAllow, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await view.WaitForStateAsync(ThreadState.Done);

            TaskCompletionSource<CommandReply> again = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _fixture.Provider.Enqueue(Ending(Running((Run("c2", Check), again)), ("c2", again.Task)));
            (await _fixture.Engine.Threads.SendAsync(thread, "Check it again", Token)).ShouldBe(SendBlock.None);
            (await again.Task.WaitAsync(Token)).Allowed.ShouldBeTrue();
            await view.WaitForTurnAsync(2, ThreadState.Done);
        }

        _fixture.Column("SELECT json_extract(payload_json, '$.by') FROM event WHERE kind = 'decision' ORDER BY seq").ShouldBe(["user", "thread_rule"]);
    }

    [Fact]
    public async Task The_card_for_a_listed_line_says_its_rule_covers_the_workflows_run_of_the_command_too()
    {
        // Infosec R2-3: the rule is the project's command's, which a workflow's run of it meets too. PLACEHOLDER (DQ-230).
        (_, ThreadView view) = await AskedAsync([Run("c1", Check)]);
        await using (view)
        {
            view.Approval!.RuleSentence.ShouldBe(PermissionRules.ListedLineSentence);
        }
    }

    [Fact]
    public async Task An_agents_run_one_character_off_a_listed_line_is_asked_as_an_ordinary_command()
    {
        (_, ThreadView view) = await AskedAsync([Run("c1", Check + " ")]);
        await using (view)
        {
            // Asked as an ordinary command: not even a listed line the last commit lacks.
            view.Approval!.RuleSentence.ShouldBe(PermissionRules.SentenceFor(view.Approval.Offer));
        }
    }

    [Fact]
    public async Task An_agents_run_of_a_listed_line_in_another_case_is_asked_as_an_ordinary_command()
    {
        // Reviewer Minor 1 (I2): the match is byte for byte.
        (_, ThreadView view) = await AskedAsync([Run("c1", Check.ToUpperInvariant())]);
        await using (view)
        {
            // Asked as an ordinary command: not even a listed line the last commit lacks.
            view.Approval!.RuleSentence.ShouldBe(PermissionRules.SentenceFor(view.Approval.Offer));
        }
    }

    [Theory]
    [InlineData(",\"network\":true")]
    [InlineData(",\"network\":\"yes\"")]
    [InlineData(",\"network\":null")]
    [InlineData(",\"network\":1")]
    [InlineData(",\"network\":{}")]
    public async Task An_agents_run_of_a_listed_line_that_gives_network_as_anything_but_false_is_not_offered_allow_for_this_thread(string fields)
    {
        // Feature 0024 adds `network` to the run tool (reviewer Minor 1, I4).
        (_, ThreadView view) = await AskedAsync([Run("c1", Check, Input(fields))]);
        await using (view)
        {
            view.Approval!.Offer.ShouldNotBe(ApprovalOfferKind.ForThread);
        }
    }

    [Fact]
    public async Task An_agents_run_of_a_listed_line_with_the_network_gets_the_network_card_never_the_projects_rule()
    {
        // Feature 0024 (merged): the bridge marks a network run; its own card comes first and is never remembered.
        PermissionRequest networked = new("c1", "Bash", ToolEffect.Runs, Check, Input(",\"network\":true"), ToolVerdict.Allowed, Check, "restore", PermissionFlags.Network);
        (_, ThreadView view) = await AskedAsync([networked]);
        await using (view)
        {
            view.Approval!.Offer.ShouldBe(ApprovalOfferKind.Network);
        }
    }

    [Fact]
    public async Task An_agents_run_of_a_listed_line_with_network_false_is_offered_allow_for_this_thread()
    {
        (_, ThreadView view) = await AskedAsync([Run("c1", Check, Input(",\"network\":false"))]);
        await using (view)
        {
            view.Approval!.Offer.ShouldBe(ApprovalOfferKind.ForThread);
        }
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("[\"true && echo checked\"]")]
    [InlineData("\"true && echo checked\"")]
    [InlineData("null")]
    public async Task An_agents_run_of_a_listed_line_whose_input_is_unreadable_or_not_an_object_is_not_offered_allow_for_this_thread(string input)
    {
        // Reviewer Minor 1 (I5, I6).
        (_, ThreadView view) = await AskedAsync([Run("c1", Check, input)]);
        await using (view)
        {
            view.Approval!.Offer.ShouldNotBe(ApprovalOfferKind.ForThread);
        }
    }

    [Theory]
    [InlineData(",\"network\":false,\"network\":true")]
    [InlineData(",\"network\":true,\"network\":false")]
    [InlineData(",\"network\":false,\"network\":false")]
    [InlineData(",\"command\":\"true && echo checked\"")]
    [InlineData(",\"timeout\":5,\"timeout\":6")]
    [InlineData(",\"options\":{\"a\":1,\"a\":2}")]
    public async Task An_agents_run_of_a_listed_line_whose_input_gives_a_key_twice_is_not_offered_allow_for_this_thread(string fields)
    {
        // Reviewer Minor 2: which of two values counts is the reader's choice, so neither is trusted.
        (_, ThreadView view) = await AskedAsync([Run("c1", Check, Input(fields))]);
        await using (view)
        {
            view.Approval!.Offer.ShouldNotBe(ApprovalOfferKind.ForThread);
        }
    }

    // --- Round 3, infosec R2-1: the last commit's file must list the line too

    [Fact]
    public async Task A_listed_line_the_last_commits_file_does_not_hold_is_asked_as_an_ordinary_command_with_a_note()
    {
        (_, ThreadView view) = await AskedAsync([Run("c1", Check)], committed: "check: \"make\"\n");
        await using (view)
        {
            view.Approval!.Offer.ShouldNotBe(ApprovalOfferKind.ForThread);
            view.Approval.RuleSentence.ShouldEndWith(PermissionRules.NotInLastCommitNote);
        }
    }

    [Fact]
    public async Task A_listed_line_under_another_name_in_the_last_commits_file_is_asked_as_an_ordinary_command()
    {
        (_, ThreadView view) = await AskedAsync([Run("c1", Check)], committed: "test: \"" + Check + "\"\n");
        await using (view)
        {
            view.Approval!.Offer.ShouldNotBe(ApprovalOfferKind.ForThread);
        }
    }

    [Fact]
    public async Task A_listed_line_whose_commands_file_was_never_committed_is_asked_as_an_ordinary_command_with_a_note()
    {
        (_, ThreadView view) = await AskedAsync([Run("c1", Check)], committed: null);
        await using (view)
        {
            view.Approval!.Offer.ShouldNotBe(ApprovalOfferKind.ForThread);
            view.Approval.RuleSentence.ShouldEndWith(PermissionRules.NotInLastCommitNote);
        }
    }

    [Fact]
    public async Task A_listed_line_whose_last_commit_cannot_be_read_is_asked_as_an_ordinary_command_saying_there_is_no_commit()
    {
        // Round 4: one sentence per case; here HEAD could not be read.
        _fixture.Git.HeadUnreadable = true;
        (_, ThreadView view) = await AskedAsync([Run("c1", Check)]);
        await using (view)
        {
            (view.Approval!.Offer != ApprovalOfferKind.ForThread, view.Approval.RuleSentence.EndsWith(PermissionRules.NoCommitNote, StringComparison.Ordinal)).ShouldBe((true, true));
        }
    }

    [Fact]
    public async Task A_listed_line_in_a_folder_that_is_no_repository_is_asked_as_an_ordinary_command_saying_there_is_no_commit()
    {
        (_, ThreadView view) = await AskedAsync([Run("c1", Check)], repository: false);
        await using (view)
        {
            (view.Approval!.Offer != ApprovalOfferKind.ForThread, view.Approval.RuleSentence.EndsWith(PermissionRules.NoCommitNote, StringComparison.Ordinal)).ShouldBe((true, true));
        }
    }

    [Fact]
    public void A_project_command_whose_name_has_a_hidden_character_is_never_offered_a_thread_rule()
    {
        // Round 4 (reviewer): the card names the cleaned name, so a rule stored by it would never match the raw one. The
        // commands file's names cannot hold one today; the guard keeps it so.
        (ThreadEngine.OffersThreadRule("check\u200B", ThreadEngine.LastCommit.Lists), ThreadEngine.OffersThreadRule("check", ThreadEngine.LastCommit.Lists))
            .ShouldBe((false, true));
    }

    [Fact]
    public void A_project_command_the_last_commit_does_not_list_or_with_no_commit_is_never_offered_a_thread_rule()
    {
        (ThreadEngine.OffersThreadRule("check", ThreadEngine.LastCommit.DoesNotList), ThreadEngine.OffersThreadRule("check", ThreadEngine.LastCommit.None))
            .ShouldBe((false, false));
    }

    [Fact]
    public async Task An_ordinary_command_carries_no_note_about_the_last_commit()
    {
        (_, ThreadView view) = await AskedAsync([Run("c1", "echo other")], committed: null);
        await using (view)
        {
            view.Approval!.RuleSentence.ShouldNotContain(PermissionRules.NotInLastCommitNote);
        }
    }

    // --- Round 3, infosec R2-2 and reviewer Minor 3: only from the working folder

    [Fact]
    public async Task A_listed_line_run_after_the_agent_moved_to_another_folder_is_not_offered_allow_for_this_thread()
    {
        (ThreadId thread, ThreadView view) = await AskedAsync([Run("c1", "mkdir -p sub && cd sub"), Run("c2", Check)]);
        await using (view)
        {
            long first = view.Approval!.RequestSeq;
            (await _fixture.Engine.Threads.AnswerAsync(thread, first, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await view.WaitForAsync(seen => seen.Approval is not null && seen.Approval.RequestSeq != first);
            view.Approval!.Offer.ShouldNotBe(ApprovalOfferKind.ForThread);
        }
    }

    /// <summary>
    /// A git project (by default) whose commands file lists <see cref="Check"/> as <c>check</c>, its last commit holding
    /// <paramref name="committed"/> (null: none), and a one-agent thread there running <paramref name="calls"/> in turn,
    /// waited for until its first card.
    /// </summary>
    private async Task<(ThreadId Thread, ThreadView View)> AskedAsync(IReadOnlyList<PermissionRequest> calls, string? committed = File, bool repository = true)
    {
        await _fixture.StartAsync();
        string folder = Path.Combine(_fixture.Root, "projects", "plain");
        Directory.CreateDirectory(folder);
        WorkflowFiles.Write(Path.Combine(folder, AppIdentity.ProjectFolderName, "commands.yml"), File);
        if (repository)
        {
            string common = Path.Combine(folder, ".git");
            _fixture.Git.AddRepository(folder, new RepositoryFacts(folder, common, common, string.Empty, "main", null), [new BaseBranch("main", false)]);
            if (committed is not null)
            {
                _fixture.Git.CommittedFiles[CommittedPath] = committed;
            }
        }

        string project = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(folder, Token)).ProjectId;
        await _fixture.AcceptCommandsFileAsync(project, File);
        List<(PermissionRequest, TaskCompletionSource<CommandReply>)> running = [.. calls.Select(call => (call, new TaskCompletionSource<CommandReply>(TaskCreationOptions.RunContinuationsAsynchronously)))];
        _fixture.Provider.Enqueue(Ending(Running([.. running]), [.. running.Select(call => (call.Item1.CallId, call.Item2.Task))]));
        StartThreadResult started = await _fixture.Engine.Threads.StartAsync(new ProjectSource(project), "Check it", new Placement(WorkspaceKind.Checkout, null), Token);
        ThreadId thread = started.ShouldBeOfType<ThreadStarted>().Id;
        ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        return (thread, view);
    }

    /// <summary>A turn that reports each call and runs it through the host's run tool, in turn.</summary>
    private static FakeTurn Running(params (PermissionRequest Request, TaskCompletionSource<CommandReply> Reply)[] calls)
    {
        FakeTurn turn = new FakeTurn().Session();
        foreach ((PermissionRequest request, TaskCompletionSource<CommandReply> reply) in calls)
        {
            turn.Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict));
            turn.Host(async (host, cancellationToken) => reply.TrySetResult(await host.RunCommandAsync(request, timeout: null, cancellationToken)));
        }

        return turn;
    }

    private static FakeTurn Ending(FakeTurn turn, params (string CallId, Task<CommandReply> Reply)[] results)
    {
        foreach ((string callId, Task<CommandReply> reply) in results)
        {
            turn.Host(async (_, _) => await reply);
            turn.Emit(new ToolResult(callId, ToolOutcome.Succeeded, "as the model saw it", OmittedBlocks: 0));
        }

        return turn.Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted());
    }
}
