using System.Diagnostics;
using System.Runtime.CompilerServices;
using Saffron.Contracts.Common;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;

namespace Saffron.Engine.Testing;

/// <summary>
/// A provider for running the whole app with the real engine and no model: it stands where the CLI adapter
/// does and answers from a script chosen by a word in the user's message, at the pace of a real stream. It
/// carries the adapter's own names so the screens read as they will with the real one. Like the adapter it
/// reads the credential through the host, writes a transcript under its state folder and (when asked to)
/// keeps a child process for the length of a turn, which it kills when the turn is cancelled.
/// Words: "reject" (the token is refused), "limit" (usage limit with a reset time), "broken" (a provider
/// error part-way), "differ" (the final text is not what streamed), "short" (one quick line); anything else
/// is a long formatted reply.
/// </summary>
public sealed class ScriptedProvider : IProvider
{
    public const string TranscriptFileName = "transcript.jsonl";
    public const string RejectWord = "reject";
    public const string LimitWord = "limit";
    public const string BrokenWord = "broken";
    public const string DifferWord = "differ";
    public const string ShortWord = "short";
    public const string FinalTextThatDiffers = "Final text that differs.";
    public const string ShortReply = "Done.";

    /// <summary>Seconds the turn's child process would sleep if nothing stopped it; also how a check finds it.</summary>
    public const string ChildSleepSeconds = "86399";

    // About fifty seconds of stream: long enough for a script that reads the window over AT-SPI to pause it.
    private const int LongReplyRepeats = 40;
    private static readonly TimeSpan TokenInterval = TimeSpan.FromMilliseconds(10);
    private static readonly TimeSpan LimitResetsIn = TimeSpan.FromHours(1);

    private static readonly string[] ReplyBlocks =
    [
        "## Provider interface\n\n",
        "Both findings stand. I'll move the model list behind `provider.models()` so core never names a vendor, then add the cancel test to the **shared** suite.\n\n",
        "- Core asks the provider for its models.\n",
        "- A contract test covers *cancelling* a stream part-way.\n\n",
        "```ts\nconst models = await provider.models()\nconst model = models.find((m) => m.id === session.model)\n```\n\n",
        "That keeps every model call behind one interface.\n\n",
    ];

    private readonly Scheme _scheme = new();

    public ProviderId Id { get; } = new("anthropic");

    public string DisplayName => "Anthropic";

    public ProviderCapabilities Capabilities { get; } = new(ExecutesTools: false, StructuredOutput: false, Resume: true, StreamsToolOutput: false, ReportsExitCodes: false, StreamsThinkingText: false);

    public ICredentialScheme Credentials => _scheme;

    public RuntimeProbe Runtime { get; init; } = new("Claude Code", RuntimeState.Found, "2.1.332", IsTestedVersion: true);

    /// <summary>True to hold a real child process for the length of each turn, as the adapter holds the CLI.</summary>
    public bool SpawnsChild { get; init; }

    public Task<IReadOnlyList<ModelInfo>> ModelsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ModelInfo>>([new ModelInfo("opus", false), new ModelInfo("sonnet", true), new ModelInfo("haiku", false)]);

    public Task<RuntimeProbe> ProbeRuntimeAsync(CancellationToken cancellationToken) => Task.FromResult(Runtime);

    public int RuntimeContractVersion => 2;

    public bool IsTestedVersion(string version) => true;

    public Task<RuntimeResolution> ResolveRuntimeAsync(CancellationToken cancellationToken) => throw new NotSupportedException("Step 0 stub: built in workstream B.");

    public string? CheckRuntime(RuntimePin pin) => throw new NotSupportedException("Step 0 stub: built in workstream B.");

    public Task<PreflightResult> PreflightAsync(RuntimePin pin, CancellationToken cancellationToken) => throw new NotSupportedException("Step 0 stub: built in workstream B.");

    public IAsyncEnumerable<ProviderEvent> StreamAsync(TurnRequest request, ITurnHost host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(host);
        if (request.GrantedTools.Count > 0)
        {
            throw new NotSupportedException("The scripted provider has no tools.");
        }

        return PlayAsync(request, host, cancellationToken);
    }

    public Task DeleteSessionDataAsync(SessionDataRef data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (Directory.Exists(data.ProviderStateDirectory))
        {
            Directory.Delete(data.ProviderStateDirectory, recursive: true);
        }

        return Task.CompletedTask;
    }

    /// <summary>The whole text of the long reply, as the deltas add up to it.</summary>
    public static string LongReply() => string.Concat(Enumerable.Repeat(string.Concat(ReplyBlocks), LongReplyRepeats));

    private async IAsyncEnumerable<ProviderEvent> PlayAsync(TurnRequest request, ITurnHost host, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (Runtime.State != RuntimeState.Found)
        {
            yield return new TurnFailed(RunErrorKind.RuntimeMissing, Retryable: false, RetryAfter: null, "runtime_missing");
            yield break;
        }

        SecretReadResult credential = await host.ReadCredentialAsync(request.Credential, cancellationToken).ConfigureAwait(false);
        if (credential is not SecretFound)
        {
            yield return credential is SecretNotFound
                ? new TurnFailed(RunErrorKind.CredentialMissing, Retryable: false, RetryAfter: null, "credential_missing")
                : new TurnFailed(RunErrorKind.SecretStoreUnavailable, Retryable: false, RetryAfter: null, "secret_store_unavailable");
            yield break;
        }

        Directory.CreateDirectory(request.ProviderStateDirectory);
        await File.AppendAllTextAsync(Path.Combine(request.ProviderStateDirectory, TranscriptFileName), request.UserMessage + "\n", cancellationToken).ConfigureAwait(false);
        using Process? child = SpawnsChild ? Process.Start(new ProcessStartInfo("sleep", ChildSleepSeconds) { UseShellExecute = false }) : null;
        try
        {
            string session = request.Session is ResumeSession resumed ? resumed.Handle : ((NewSession)request.Session).Id.ToString();
            yield return new SessionStarted(session, Runtime.Version ?? string.Empty);
            string message = request.UserMessage.ToLowerInvariant();
            if (message.Contains(RejectWord, StringComparison.Ordinal))
            {
                yield return new TurnFailed(RunErrorKind.CredentialRejected, Retryable: false, RetryAfter: null, "api_status_401");
                yield break;
            }

            if (message.Contains(LimitWord, StringComparison.Ordinal))
            {
                yield return new LimitStatus(LimitState.Rejected, DateTimeOffset.UtcNow + LimitResetsIn);
                yield return new TurnFailed(RunErrorKind.UsageLimit, Retryable: true, DateTimeOffset.UtcNow + LimitResetsIn, "api_status_429");
                yield break;
            }

            yield return new MessageStarted();
            if (message.Contains(ShortWord, StringComparison.Ordinal))
            {
                yield return new TextDelta(ShortReply);
                yield return new MessageCompleted(ShortReply);
                yield return Usage();
                yield return new TurnCompleted();
                yield break;
            }

            string reply = LongReply();
            bool breaks = message.Contains(BrokenWord, StringComparison.Ordinal);
            bool differs = message.Contains(DifferWord, StringComparison.Ordinal);
            string[] tokens = Tokens(breaks || differs ? ReplyBlocks[1] : reply);
            foreach (string token in tokens)
            {
                await Task.Delay(TokenInterval, cancellationToken).ConfigureAwait(false);
                yield return new TextDelta(token);
            }

            if (breaks)
            {
                yield return new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "api_status_500");
                yield break;
            }

            yield return new MessageCompleted(differs ? FinalTextThatDiffers : reply);
            yield return Usage();
            yield return new TurnCompleted();
        }
        finally
        {
            if (child is { HasExited: false })
            {
                child.Kill(entireProcessTree: true);
            }
        }
    }

    private static UsageReported Usage() =>
        new(new TurnUsage(2, 81, 649, 3029, TimeSpan.FromMilliseconds(1528), TimeSpan.FromMilliseconds(1214)));

    // Words with the white space that follows them, so the tokens joined are the text exactly.
    private static string[] Tokens(string text)
    {
        List<string> tokens = [];
        int start = 0;
        for (int index = 1; index < text.Length; index++)
        {
            if (!char.IsWhiteSpace(text[index]) && char.IsWhiteSpace(text[index - 1]))
            {
                tokens.Add(text[start..index]);
                start = index;
            }
        }

        tokens.Add(text[start..]);
        return [.. tokens];
    }

    private sealed class Scheme : ICredentialScheme
    {
        public IReadOnlyList<CredentialKind> Kinds { get; } = [new CredentialKind("claude-token", "Claude token", "Paste the token from `claude setup-token`", new SecretKey("claude-token", "default"))];

        public CredentialShape Check(CredentialKind kind, SecretText value) =>
            value.IsEmpty ? CredentialShape.Empty : value.Reveal().Any(char.IsWhiteSpace) ? CredentialShape.Malformed : CredentialShape.Ok;
    }
}
