using Saffron.Contracts.Threads;
using Saffron.Core.Git;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>Feature 0055, AC-8: what may stand beside git depends on the git the sandbox finds.</summary>
public sealed class GitBesideTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Theory]
    [InlineData("2.32.0", "/usr/bin/git", null, true)]
    [InlineData("2.53.0", "/bin/git", null, true)]
    [InlineData("2.31.8", "/usr/bin/git", null, false)]
    [InlineData(null, "/usr/bin/git", null, false)]
    [InlineData("2.53.0", "/opt/git/bin/git", null, false)]
    [InlineData("2.53.0", null, null, false)]
    [InlineData("2.53.0", "/usr/bin/git", "/usr/local/bin/git", false)]
    public async Task A_program_beside_git_is_asked_about_only_where_gits_settings_can_be_pinned(string? version, string? found, string? ahead, bool asked)
    {
        _fixture.Git.Found = new GitAvailability(GitStatus.Found, version, null, found, ChosenAnyway: version is null);
        _fixture.Programs = new SystemPrograms(() => [], FakeCommandSandbox.HostPlatform, path => path.StartsWith("/usr/bin/", StringComparison.Ordinal) || path == ahead);
        await _fixture.StartAsync();
        FakeAsk ask = FakeAsk.Command("c1", "npm test; git status");
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new ToolCallStarted("c1", ask.Request.Tool, ask.Request.Effect, ask.Request.Target, ask.Request.InputJson, ask.Request.Verdict)).Ask(ask)
            .Emit(new ToolResult("c1", ToolOutcome.Succeeded, "ok", OmittedBlocks: 0)).Emit(new TurnCompleted()));

        ThreadId thread = await _fixture.StartThreadAsync("Test it");
        await using ThreadView view = _fixture.Observe(thread);

        // Whichever comes, in one wait: one left behind for a card that never comes would run out, and shorten every later wait of the run.
        await view.WaitForAsync(seen => seen.Approval is not null || seen.Header?.State == ThreadState.Done);
        (view.Approval is not null).ShouldBe(asked);
        if (asked)
        {
            (await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        }

        (await ask.Decided.WaitAsync(Token) is PermissionDenied).ShouldBe(!asked);
        _fixture.Column("SELECT json_extract(payload_json, '$.rule') FROM event WHERE kind = 'decision'").Contains(PermissionRules.GitUnsure).ShouldBe(!asked);
    }
}
