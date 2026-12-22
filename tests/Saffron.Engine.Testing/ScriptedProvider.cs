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
/// is a long formatted reply. "tools" (feature 0002): a Write and a Read that succeed and an Edit outside the
/// folder that is denied, then a short reply. "ask-first" (feature 0003, section 8.3): a command the host is asked about
/// before it is reported, then a short reply.
/// </summary>
public sealed class ScriptedProvider : IProvider
{
    public const string TranscriptFileName = "transcript.jsonl";
    public const string RejectWord = "reject";
    public const string LimitWord = "limit";
    public const string BrokenWord = "broken";
    public const string DifferWord = "differ";
    public const string ShortWord = "short";
    public const string ToolsWord = "tools";
    public const string AskWord = "ask-first";

    /// <summary>The command the "ask" script asks the host about.</summary>
    public const string AskedCommand = "date +%F > today.txt";
    public const string FinalTextThatDiffers = "Final text that differs.";
    public const string ShortReply = "Done.";

    /// <summary>Seconds the turn's child process would sleep if nothing stopped it; also how a check finds it.</summary>
    public const string ChildSleepSeconds = "86399";

    // About fifty seconds of stream: long enough for a script that reads the window over AT-SPI to pause it.
    private const int LongReplyRepeats = 40;
    // Scripted pacing, not a wait of a test's (feature 0014): the fidelity head shows this provider streaming as a person
    // would see it, a token at a time. No test waits on the interval; each waits for the turn's own events.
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

    /// <summary>What the runtime looks like: found, missing or unusable. A resolution, the preflight and the card follow from it.</summary>
    public ScriptedRuntime Runtime { get; init; } = new("Claude Code", RuntimeState.Found, "2.1.332", IsTestedVersion: true);

    public string RuntimeName => Runtime.Name;

    /// <summary>As the CLI adapter it stands in for: the first-run card reads "Connect Claude to start" (DQ-15).</summary>
    public string AccountName => "Claude";

    public IReadOnlyCollection<string> KnownToolNames => ScratchpadPolicy.Tools;

    /// <summary>True to hold a real child process for the length of each turn, as the adapter holds the CLI.</summary>
    public bool SpawnsChild { get; init; }

    public Task<IReadOnlyList<ModelInfo>> ModelsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ModelInfo>>([new ModelInfo("opus", false), new ModelInfo("sonnet", true), new ModelInfo("haiku", false)]);

    public int RuntimeContractVersion => 2;

    public bool IsTestedVersion(string version) => Runtime.IsTestedVersion && string.Equals(version, Runtime.Version, StringComparison.Ordinal);

    /// <summary>A made-up install under a made-up home folder: nothing of this machine.</summary>
    public Task<RuntimeResolution> ResolveRuntimeAsync(CancellationToken cancellationToken)
    {
        const string Found = "/home/someone/.local/bin/claude";
        string target = "/home/someone/.local/share/claude/versions/" + (Runtime.Version ?? "unknown");
        return Task.FromResult(Runtime.State switch
        {
            RuntimeState.Missing => new RuntimeResolution(Pin: null, "runtime_missing", FoundPath: null, ResolvedPath: null, Version: null),
            RuntimeState.Unusable => new RuntimeResolution(Pin: null, "refused_no_version", Found, target, Runtime.Version),
            _ => new RuntimeResolution(new RuntimePin(Found, target, 2049, 4242, 1_000_000, 1_760_000_000_000, Runtime.Version ?? string.Empty, 1_760_000_000_000), RefusedCode: null, Found, target, Runtime.Version),
        });
    }

    public string? CheckRuntime(RuntimePin pin) => null;

    public Task<PreflightResult> PreflightAsync(RuntimePin pin, CancellationToken cancellationToken) => Task.FromResult(new PreflightResult(Passed: true, Code: null, WorktreeIsolationChecked: true));

    public IAsyncEnumerable<ProviderEvent> StreamAsync(TurnRequest request, ITurnHost host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(host);
        if (request.GrantedTools.Count > 0 && !request.GrantedTools.Where(tool => tool != ScratchpadPolicy.CheckTool).ToHashSet(StringComparer.Ordinal).SetEquals(ScratchpadPolicy.Tools))
        {
            throw new NotSupportedException("The scripted provider accepts no tools or exactly the Scratchpad's, with or without the file check.");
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

            if (message.Contains(ToolsWord, StringComparison.Ordinal))
            {
                yield return new ToolCallStarted("call-1", "Write", ToolEffect.Writes, "notes/todo.md", """{"file_path":"notes/todo.md","content":"- one"}""", ToolVerdict.Allowed);
                await Task.Delay(TokenInterval, cancellationToken).ConfigureAwait(false);
                yield return new ToolResult("call-1", ToolOutcome.Succeeded, "File created", OmittedBlocks: 0);
                yield return new ToolCallStarted("call-2", "Read", ToolEffect.Reads, "notes/todo.md", """{"file_path":"notes/todo.md"}""", ToolVerdict.Allowed);
                await Task.Delay(TokenInterval, cancellationToken).ConfigureAwait(false);
                yield return new ToolResult("call-2", ToolOutcome.Succeeded, "- one", OmittedBlocks: 0);
                yield return new ToolCallStarted("call-3", "Edit", ToolEffect.Writes, "/etc/hosts", """{"file_path":"/etc/hosts","old_string":"a","new_string":"b"}""", ToolVerdict.OutsideFolder);
                yield return new ToolResult("call-3", ToolOutcome.Denied, "Path /etc/hosts is outside the working directory", OmittedBlocks: 0);
            }

            bool asks = message.Contains(AskWord, StringComparison.Ordinal);
            if (asks)
            {
                const string Input = """{"command":"date +%F > today.txt","description":"Write today's date to a file"}""";
                PermissionDecision decision = await host.RequestPermissionAsync(
                    new PermissionRequest("call-ask-1", "Bash", ToolEffect.Runs, AskedCommand, Input, ToolVerdict.Allowed, AskedCommand, "Write today's date to a file", PermissionFlags.None),
                    cancellationToken).ConfigureAwait(false);
                yield return new ToolCallStarted("call-ask-1", "Bash", ToolEffect.Runs, AskedCommand, Input, ToolVerdict.Allowed);
                yield return decision is PermissionDenied denied
                    ? new ToolResult("call-ask-1", ToolOutcome.Denied, denied.Message, OmittedBlocks: 0)
                    : new ToolResult("call-ask-1", ToolOutcome.Succeeded, string.Empty, OmittedBlocks: 0);
            }

            yield return new MessageStarted();
            if (asks || message.Contains(ShortWord, StringComparison.Ordinal) || message.Contains(ToolsWord, StringComparison.Ordinal))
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

/// <summary>What the scripted provider pretends its runtime is: found, missing or unusable, and its version.</summary>
public sealed record ScriptedRuntime(string Name, RuntimeState State, string? Version, bool IsTestedVersion);
