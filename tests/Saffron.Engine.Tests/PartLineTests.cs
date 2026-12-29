using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Permissions;
using Saffron.Core.Projects;
using Saffron.Core.Providers;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0051, AC-13 and AC-33 test 6: a project's line is known by the folder it starts in and its text together, so an answer about one part's
/// line says nothing of another's that reads the same.
/// </summary>
public sealed class PartLineTests : IAsyncDisposable
{
    /// <summary>A compound line: never offered Always allow as an agent's own command, so the offer says whether it is the project's.</summary>
    private const string Line = "true && echo checked";

    private readonly EngineFixture _fixture = new();
    private readonly TaskCompletionSource _detected = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Allowing_a_parts_line_for_the_thread_allows_it_in_that_folder_only()
    {
        ThreadId thread = await StartAsync(["cd backend", Line, Line, "cd ../web", Line, "cd ..", Line], "backend", "web");

        List<(string? Folder, ApprovalOfferKind Offer)> asked = await AnswerAllAsync(thread);

        asked.ShouldBe([
            (null, ApprovalOfferKind.Exact), ("backend", ApprovalOfferKind.ForThread), ("backend", ApprovalOfferKind.Exact), ("web", ApprovalOfferKind.ForThread), ("web", ApprovalOfferKind.Exact), (null, ApprovalOfferKind.None),
        ]);
        _fixture.Column("SELECT folder FROM permission_rule WHERE exact_text = '" + Line + "' ORDER BY folder").ShouldBe(["backend", "web"]);
    }

    [Fact]
    public async Task The_top_folders_rule_is_not_a_parts()
    {
        ThreadId thread = await StartAsync([Line, "cd backend", Line], "", "backend");

        List<(string? Folder, ApprovalOfferKind Offer)> asked = await AnswerAllAsync(thread);

        asked.ShouldBe([(null, ApprovalOfferKind.ForThread), (null, ApprovalOfferKind.Exact), ("backend", ApprovalOfferKind.ForThread)]);
    }

    [Fact]
    public async Task A_part_whose_folder_cannot_be_shown_as_it_is_gets_no_rule_and_its_folder_is_shown_on_one_line_with_codes()
    {
        ThreadId thread = await StartAsync(["cd 'a\tb\u202E'", Line], "a\tb\u202E");

        List<(string? Folder, ApprovalOfferKind Offer)> asked = await AnswerAllAsync(thread);

        asked[^1].ShouldBe(("a\\u{0009}b\\u{202E}", ApprovalOfferKind.None));
    }

    private async Task<ThreadId> StartAsync(string[] commands, params string[] folders)
    {
        _fixture.Signals.CommandsDetected = () => _detected.TrySetResult();
        string root = Path.Combine(_fixture.Root, "projects", "plain");
        Array.ForEach(folders, folder => Directory.CreateDirectory(Path.Combine(root, folder)));
        _fixture.CommandDetector.Set(root, new ProjectCommandDetection([.. folders.Select(folder => new ProjectCommandLine("test", Line) { Folder = folder })], "fp-1", "fake")
        {
            Parts = [.. folders.Select(folder => new ProjectPart(folder, PartKinds.Node))],
        });
        await _fixture.StartAsync();
        string project = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(root, Token)).ProjectId;
        await _detected.Task.WaitAsync(Token);

        FakeTurn turn = new FakeTurn().Session();
        for (int index = 0; index < commands.Length; index++)
        {
            PermissionRequest request = FakeAsk.Command("c" + index, commands[index]).Request;
            turn.Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict));
            turn.Host(async (host, cancellationToken) => (await host.RunCommandAsync(request, timeout: null, cancellationToken)).Allowed.ShouldBeTrue());
            turn.Emit(new ToolResult(request.CallId, ToolOutcome.Succeeded, "as the model saw it", OmittedBlocks: 0));
        }

        _fixture.Provider.Enqueue(turn.Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted()));
        return (await _fixture.Engine.Threads.StartAsync(new ProjectSource(project), "Check it", new Placement(WorkspaceKind.Checkout, null), Token)).ShouldBeOfType<ThreadStarted>().Id;
    }

    /// <summary>Allows each command as it is asked, for the thread where that is offered, until the thread is done.</summary>
    private async Task<List<(string? Folder, ApprovalOfferKind Offer)>> AnswerAllAsync(ThreadId thread)
    {
        List<(string?, ApprovalOfferKind)> asked = [];
        await using ThreadView view = _fixture.Observe(thread);
        while (true)
        {
            await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null || seen.Header?.State == ThreadState.Done);
            if (view.Approval is not ApprovalCard card)
            {
                return asked;
            }

            asked.Add((card.StartFolder, card.Offer));
            ApprovalAnswer answer = card.Offer == ApprovalOfferKind.ForThread ? ApprovalAnswer.AlwaysAllow : ApprovalAnswer.AllowOnce;
            (await _fixture.Engine.Threads.AnswerAsync(thread, card.RequestSeq, answer, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await view.WaitForAsync(seen => seen.Approval?.RequestSeq != card.RequestSeq);
        }
    }
}
