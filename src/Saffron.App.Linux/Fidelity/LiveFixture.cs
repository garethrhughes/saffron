using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode;
using Saffron.Providers.ClaudeCode.Processes;

namespace Saffron.App.Linux;

/// <summary>
/// Compiled only with SAFFRON_FIDELITY_HOOKS. What the <c>live</c> fixture changes in the real composition
/// (scripts/fidelity/check-live.sh): the CLI is started with the login folder it already has, in place of a token from
/// the keychain, and new threads use one named model. Read by <see cref="Composition.EngineServices"/> in a hooks build.
/// </summary>
/// <param name="LoginFolder">The CLI's own login folder, passed to it as its configuration folder. Saffron never reads it.</param>
/// <param name="ModelAlias">The model new threads use, when the provider offers it; null keeps the provider's default.</param>
public sealed record LiveOverrides(string LoginFolder, string? ModelAlias)
{
    /// <summary>Names the login folder (the same variable as tests/Saffron.Bridge.Tests/LiveCommandTests). Unset: no live turn can run.</summary>
    public const string LoginVariable = "SAFFRON_LIVE_CLI";

    /// <summary>The model alias for new threads (check-live.sh sets the cheapest).</summary>
    public const string ModelVariable = "SAFFRON_LIVE_MODEL";

    /// <summary>What Open folder answers, in place of the OS chooser: the throwaway repository check-live.sh made.</summary>
    public const string PickedFolderVariable = "SAFFRON_LIVE_PICK";

    /// <summary>What Import a config's file chooser answers, in place of the OS chooser (check-connections.sh).</summary>
    public const string PickedFileVariable = "SAFFRON_LIVE_PICK_FILE";

    /// <summary>
    /// What the in-memory secret store holds in place of a token, so the Providers card reads Connected. It is never a
    /// credential: <see cref="ExistingLoginLauncher"/> removes it from every start before the CLI sees it.
    /// </summary>
    public const string Placeholder = "live-fixture-placeholder-the-cli-uses-its-own-login";
}

/// <summary>
/// A turn's start as the adapter built it, with two changes: the token variable is removed and the configuration folder is
/// the CLI's existing login folder, as LiveCommandTests starts it. A start without the token variable (the version probe,
/// the preflight and its canary, which run with no login by design) is passed on unchanged.
/// </summary>
public sealed class ExistingLoginLauncher(IProcessLauncher inner, string loginFolder) : IProcessLauncher
{
    public IChildProcess Start(ProcessStart start)
    {
        ArgumentNullException.ThrowIfNull(start);
        if (!start.Environment.ContainsKey(SpawnContract.TokenVariable))
        {
            return inner.Start(start);
        }

        Dictionary<string, string> environment = new(start.Environment, StringComparer.Ordinal);
        environment.Remove(SpawnContract.TokenVariable);
        environment[SpawnContract.ConfigDirectoryVariable] = loginFolder;
        return inner.Start(start with { Environment = environment });
    }
}

/// <summary>The adapter as it is, but for which of its models is the default for a new thread. ProviderWrapperTests holds that no member is left out.</summary>
public sealed class DefaultModelProvider(IProvider inner, string modelAlias) : IProvider
{
    public ProviderId Id => inner.Id;

    public string DisplayName => inner.DisplayName;

    public ProviderCapabilities Capabilities => inner.Capabilities;

    public ICredentialScheme Credentials => inner.Credentials;

    public string RuntimeName => inner.RuntimeName;

    public string ModelFamilyName => inner.ModelFamilyName;

    public string AccountName => inner.AccountName;

    public IReadOnlyCollection<string> KnownToolNames => inner.KnownToolNames;

    public int RuntimeContractVersion => inner.RuntimeContractVersion;

    public string? TestedVersion => inner.TestedVersion;

    public string? RuntimeProjectFiles => inner.RuntimeProjectFiles;

    public string? SmallModelAlias => inner.SmallModelAlias;

    public CheckerSupport? Checker => inner.Checker;

    public async Task<IReadOnlyList<ModelInfo>> ModelsAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<ModelInfo> models = await inner.ModelsAsync(cancellationToken).ConfigureAwait(false);
        return models.Any(model => model.Alias == modelAlias)
            ? [.. models.Select(model => model with { IsDefault = model.Alias == modelAlias })]
            : models;
    }

    public bool IsTestedVersion(string version) => inner.IsTestedVersion(version);

    public bool PreflightBlocks(string code) => inner.PreflightBlocks(code);

    public bool PreflightLeftUnexpectedFile(string code) => inner.PreflightLeftUnexpectedFile(code);

    public Task<RuntimeResolution> ResolveRuntimeAsync(CancellationToken cancellationToken) => inner.ResolveRuntimeAsync(cancellationToken);

    public string? CheckRuntime(RuntimePin pin) => inner.CheckRuntime(pin);

    public string? VerifyRuntime(RuntimePin pin) => inner.VerifyRuntime(pin);

    public Task<PreflightResult> PreflightAsync(RuntimePin pin, CancellationToken cancellationToken) => inner.PreflightAsync(pin, cancellationToken);

    public IAsyncEnumerable<ProviderEvent> StreamAsync(TurnRequest request, ITurnHost host, CancellationToken cancellationToken) =>
        inner.StreamAsync(request, host, cancellationToken);

    public Task DeleteSessionDataAsync(SessionDataRef data, CancellationToken cancellationToken) => inner.DeleteSessionDataAsync(data, cancellationToken);

    public Task TidyAsync(SessionDataRef data, CancellationToken cancellationToken) => inner.TidyAsync(data, cancellationToken);

    public Task<TitleReply?> TitleAsync(TitleRequest request, ITurnHost host, CancellationToken cancellationToken) => inner.TitleAsync(request, host, cancellationToken);

    public Task<CheckReply?> CheckAsync(CheckRequest request, ITurnHost host, CancellationToken cancellationToken) => inner.CheckAsync(request, host, cancellationToken);
}
