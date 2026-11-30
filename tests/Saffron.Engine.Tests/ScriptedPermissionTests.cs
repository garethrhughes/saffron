using Saffron.Contracts.Common;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>The scripted provider asks the host before a command, as the adapter does through the bridge (feature 0003, section 8.3).</summary>
public sealed class ScriptedPermissionTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("saffron-scripted-").FullName;
    private readonly ScriptedProvider _provider = new();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task The_ask_word_asks_the_host_about_a_command_before_the_call_is_reported()
    {
        AnsweringHost host = new(new PermissionAllowed());

        List<ProviderEvent> events = await PlayAsync("ask-first, then run it", host);

        PermissionRequest asked = host.Requests.ShouldHaveSingleItem();
        asked.Effect.ShouldBe(ToolEffect.Runs);
        asked.Command.ShouldBe(ScriptedProvider.AskedCommand);
        events.OfType<ToolResult>().ShouldHaveSingleItem().Outcome.ShouldBe(ToolOutcome.Succeeded);
    }

    [Fact]
    public async Task A_denial_from_the_host_is_reported_as_a_denied_call_with_its_message()
    {
        AnsweringHost host = new(new PermissionDenied("The user denied this."));

        List<ProviderEvent> events = await PlayAsync("ask-first, then run it", host);

        ToolResult result = events.OfType<ToolResult>().ShouldHaveSingleItem();
        result.Outcome.ShouldBe(ToolOutcome.Denied);
        result.Text.ShouldBe("The user denied this.");
        events[^1].ShouldBeOfType<TurnCompleted>();
    }

    private async Task<List<ProviderEvent>> PlayAsync(string message, ITurnHost host)
    {
        TurnRequest request = new()
        {
            RunId = new RunId("run-1"),
            Session = new NewSession(Guid.NewGuid()),
            UserMessage = message,
            ModelAlias = "sonnet",
            WorkingDirectory = _folder,
            ProviderStateDirectory = Path.Combine(_folder, "state"),
            Credential = _provider.Credentials.Kinds[0],
        };
        List<ProviderEvent> events = [];
        await foreach (ProviderEvent item in _provider.StreamAsync(request, host, TestContext.Current.CancellationToken))
        {
            events.Add(item);
        }

        return events;
    }

    /// <summary>Hands back a token and answers every request with <paramref name="decision"/>.</summary>
    private sealed class AnsweringHost(PermissionDecision decision) : ITurnHost
    {
        public List<PermissionRequest> Requests { get; } = [];

        public ValueTask<SecretReadResult> ReadCredentialAsync(CredentialKind kind, CancellationToken cancellationToken) =>
            ValueTask.FromResult<SecretReadResult>(new SecretFound(new SecretText("seeded-token")));

        public ValueTask<PermissionDecision> RequestPermissionAsync(PermissionRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return ValueTask.FromResult(decision);
        }

        public BridgeRun OpenBridge(RunId run, IBridgeHandler handler) => throw new NotSupportedException();

        public ValueTask NoteProcessAsync(ProcessMark mark, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask ForgetProcessAsync(RunId run, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
