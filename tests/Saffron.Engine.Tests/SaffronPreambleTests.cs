using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0016, AC-14 (ADR 0058, point 11): Saffron's fixed preamble is on every agent turn, a one-agent thread's and a
/// workflow step's alike, once, before what the step is given and before the task; it is never stored, shown or logged.
/// </summary>
public sealed class SaffronPreambleTests : IAsyncDisposable
{
    private const string Task = "Add a dark theme";
    private const string Built = """{"summary":"Made it."}""";
    private const string Passed = """{"verdict":"pass"}""";

    /// <summary>The paragraph the owner's agents carried before the preamble (ADR 0058, point 11): an agent file may still have it.</summary>
    private const string OldGitParagraph = "> **Inside Saffron.** You run as one step of a Saffron workflow. Saffron owns git: never create a branch, commit,\n"
        + "> push or open a pull request, and ignore any line below that says to.\n\n";

    private readonly EngineFixture _fixture = new();

    public SaffronPreambleTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n", body: "Make the change.");
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: one_of, values: [pass, block] }\n", body: OldGitParagraph + "Review the change.");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "cycle.yml"),
            "name: Cycle\nsteps:\n  - agent: developer\n  - id: ok\n    gate:\n      show: [developer.summary]\n  - agent: reviewer\n    with:\n      summary: developer.summary\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task A_one_agent_threads_turn_is_sent_the_preamble_once_before_the_users_message()
    {
        await _fixture.StartAsync();

        await _fixture.RunThreadAsync(Task);

        string sent = _fixture.Provider.Requests.Single().UserMessage;
        sent.ShouldBe(SaffronPreamble.For(step: null) + SaffronPreamble.Separator + Task);
        Occurrences(sent, SaffronPreamble.Heading).ShouldBe(1);
    }

    [Fact]
    public async Task A_one_agent_threads_preamble_says_saffron_owns_git_and_names_no_step()
    {
        string preamble = SaffronPreamble.For(step: null);

        preamble.ShouldStartWith(SaffronPreamble.Heading);
        preamble.ShouldContain(SaffronPreamble.Git);
        preamble.ShouldNotContain("step ");
    }

    [Fact]
    public async Task Every_later_message_of_a_one_agent_thread_is_sent_the_preamble_again()
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync(Task);

        (await _fixture.Engine.Threads.SendAsync(thread, "And the icons", Token)).ShouldBe(SendBlock.None);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(shown => shown.Items.OfType<UserMessageItem>().Count() == 2 && shown.Header?.State == ThreadState.Done);

        _fixture.Provider.Requests[1].UserMessage.ShouldBe(SaffronPreamble.For(step: null) + SaffronPreamble.Separator + "And the icons");
    }

    [Fact]
    public async Task Each_workflow_step_is_sent_the_preamble_with_its_number_before_its_values_and_the_task_last()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        ThreadId thread = await StartWorkflowAsync();
        await ApproveGateAsync(thread);

        string developer = _fixture.Provider.Requests[0].UserMessage;
        string reviewer = _fixture.Provider.Requests[1].UserMessage;
        developer.ShouldBe(SaffronPreamble.For(new PreambleStep(1, 3, ShownAtGate: true)) + SaffronPreamble.Separator + Task);
        reviewer.ShouldStartWith(SaffronPreamble.For(new PreambleStep(3, 3, ShownAtGate: false)) + SaffronPreamble.Separator + "## What you are given");
        reviewer.ShouldEndWith("## Your task\n\n" + Task);
        Occurrences(reviewer, SaffronPreamble.Heading).ShouldBe(1);
    }

    [Fact]
    public async Task A_message_after_the_workflow_ended_is_sent_the_one_agent_preamble_naming_no_step()
    {
        // Review of stream D, s1: no step runs then, so none is named; the last step's agent answers as a one-agent turn.
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        ThreadId thread = await StartWorkflowAsync();
        await ApproveGateAsync(thread);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Passed));

        (await _fixture.Engine.Threads.SendAsync(thread, "And the icons", Token)).ShouldBe(SendBlock.None);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(shown => shown.Items.OfType<UserMessageItem>().Count() == 2 && shown.Header?.State == ThreadState.Done);

        _fixture.Provider.Requests[2].UserMessage.ShouldStartWith(SaffronPreamble.For(step: null) + SaffronPreamble.Separator);
    }

    [Fact]
    public void A_step_is_told_its_number_and_the_count_and_one_a_gate_shows_is_told_to_ask_in_its_fields()
    {
        string shown = SaffronPreamble.For(new PreambleStep(2, 5, ShownAtGate: true));
        string notShown = SaffronPreamble.For(new PreambleStep(2, 5, ShownAtGate: false));

        shown.ShouldContain("step 2 of 5");
        shown.ShouldContain(SaffronPreamble.AskInFields);
        notShown.ShouldNotContain(SaffronPreamble.AskInFields);
        shown.ShouldContain(SaffronPreamble.Git);
    }

    [Fact]
    public void The_preamble_carries_no_vendor_or_runtime_words()
    {
        string all = SaffronPreamble.For(null) + SaffronPreamble.For(new PreambleStep(1, 2, ShownAtGate: true));

        foreach (string word in new[] { "Claude", "Anthropic", "CLI", "Bash", "MCP", "bwrap", "sandbox" })
        {
            all.ShouldNotContain(word, Case.Insensitive);
        }
    }

    [Fact]
    public async Task An_agent_file_with_the_old_git_paragraph_gets_the_same_preamble_as_one_without()
    {
        // Point 11: the preamble is Core's, so the paragraph in the reviewer's file, kept or deleted, changes nothing.
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        await ApproveGateAsync(await StartWorkflowAsync());
        string kept = Preamble(_fixture.Provider.Requests[1].UserMessage);

        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: one_of, values: [pass, block] }\n", body: "Review the change.");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        await ApproveGateAsync(await StartWorkflowAsync());

        Preamble(_fixture.Provider.Requests[3].UserMessage).ShouldBe(kept);
    }

    [Fact]
    public async Task The_preamble_is_never_stored_or_logged()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        ThreadId thread = await StartWorkflowAsync();
        await ApproveGateAsync(thread);
        await _fixture.CloseAsync();

        string marker = SaffronPreamble.Git[..40];
        EngineFixture.FilesContaining(_fixture.LogDirectory, marker).ShouldBeEmpty();
        _fixture.Column($"SELECT count(*) FROM event WHERE payload_json LIKE '%{SaffronPreamble.Heading}%'").ShouldBe(["0"]);
        _fixture.Column($"SELECT count(*) FROM message_in_flight WHERE text LIKE '%{SaffronPreamble.Heading}%'").ShouldBe(["0"]);
    }

    private static string Preamble(string sent) => sent[..sent.IndexOf(SaffronPreamble.Separator, StringComparison.Ordinal)];

    private static int Occurrences(string text, string part)
    {
        int count = 0;
        for (int at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private async Task<ThreadId> StartWorkflowAsync()
    {
        StartThreadResult result = await _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), Task, new Placement(WorkspaceKind.Scratchpad, null), "workflow:cycle", Token);
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    /// <summary>Waits for the gate's card, approves it, and waits for the thread to end Done.</summary>
    private async Task ApproveGateAsync(ThreadId thread)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(shown => shown.Gate is not null);
        (await _fixture.Engine.Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);
        await view.WaitForStateAsync(ThreadState.Done);
    }
}
