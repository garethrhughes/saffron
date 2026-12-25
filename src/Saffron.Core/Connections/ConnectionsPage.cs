using Microsoft.Extensions.Logging;
using Saffron.Contracts.Connections;
using Saffron.Core.Definitions;
using Saffron.Core.Diagnostics;
using Saffron.Core.Git;
using Saffron.Core.Hosting;
using Saffron.Core.Projects;

namespace Saffron.Core.Connections;

/// <summary>What the Connections page is made of.</summary>
internal sealed record ConnectionsPageParts
{
    public required ConnectionsStore Definitions { get; init; }

    public required ConnectionFiles Files { get; init; }

    public required ProjectConnections ProjectFiles { get; init; }

    public required ProjectService Projects { get; init; }

    public required IGitTool Git { get; init; }

    public required IConnectionServers Servers { get; init; }

    public required ConnectionValues Values { get; init; }

    public required SignIns SignIns { get; init; }

    public ISignInWeb SignInWeb { get; init; } = new UnavailableSignInWeb();

    /// <summary>Opens the page of a sign-in in the user's browser; where there is none, no sign-in gets that far.</summary>
    public ISignInPageOpener SignInPages { get; init; } = new NoSignInPages();

    public required TimeProvider Time { get; init; }

    public required ILogger<SignInAttempts> SignInLogger { get; init; }

    public required AgentFolders Agents { get; init; }

    public required SeenConnectionTools Tools { get; init; }

    /// <summary>As <see cref="ConnectionClearing"/> takes it.</summary>
    public required Func<Func<ConnectionRef, bool>, CancellationToken, Task<bool>> Forget { get; init; }

    public required IYamlReader Yaml { get; init; }

    /// <summary>As <see cref="DefinitionStore"/>'s: null where there is no such opener.</summary>
    public required Func<string, string, FileOpening>? OpenRegular { get; init; }

    public required string? HomeDirectory { get; init; }

    public required EngineLifecycle Lifecycle { get; init; }

    public required ILogger<ConnectionSettingsService> Logger { get; init; }
}

/// <summary>The Connections page's side of the engine, put together: the settings of connections and the answers about projects' files take turns with each other.</summary>
internal sealed class ConnectionsPage
{
    public ConnectionsPage(ConnectionsPageParts parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        _time = parts.Time;
        SignInAttempts attempts = _attempts = new(new SignInParts
        {
            Kept = parts.SignIns,
            Web = parts.SignInWeb,
            Opener = parts.SignInPages,
            Files = parts.Files,
            Current = (connection, cancellationToken) => SignIns.CurrentAsync(parts.Files, connection, cancellationToken),
            Tools = parts.Tools,
            Servers = parts.Servers,
            ProjectName = project => parts.Projects.Find(project)?.Name,
            Time = parts.Time,
            Logger = parts.SignInLogger,
        });
        ConnectionStates states = new(parts.Files, parts.ProjectFiles, parts.Projects, parts.Servers, parts.Values, parts.Agents, parts.SignIns, attempts, parts.HomeDirectory, parts.Lifecycle);
        ConnectionChanges changes = new(states, parts.Lifecycle, parts.Logger);
        states.SignInRows = SignIn = new ConnectionSignInService(attempts, parts.SignIns, changes, parts.Servers);
        ConnectionClearing clearing = new(parts.Values, parts.SignIns, attempts, parts.ProjectFiles, parts.Forget);
        Settings = new ConnectionSettingsService(
            states, changes, parts.Definitions, parts.Files, parts.ProjectFiles, parts.Projects, parts.Servers, parts.Values, parts.SignIns, parts.Tools, clearing, parts.Lifecycle);
        Answers = new ProjectConnectionAnswers(changes, parts.ProjectFiles, parts.Projects, parts.Git, parts.Servers, parts.Values, parts.SignIns, parts.Tools, clearing, parts.Lifecycle);
        Import = new ConnectionImportService(changes, parts.Definitions, parts.Yaml, parts.Servers, parts.Values, clearing, parts.Agents, parts.OpenRegular, parts.Lifecycle);
    }

    private readonly SignInAttempts _attempts;
    private readonly TimeProvider _time;

    /// <summary>For a test, which can act in the moment something is told.</summary>
    internal SignInAttempts Attempts => _attempts;

    /// <summary>Saffron closes: a sign-in under way ends, and its port with it. A keychain that doesn't answer isn't waited for.</summary>
    public async Task EndSignInAsync() =>
        await ((Task)_attempts.EndAsync(_ => true, SignInCodes.Cancelled)).WaitAsync(ConnectionLimits.Quit, _time).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

    public ConnectionSettingsService Settings { get; }

    public ConnectionSignInService SignIn { get; }

    public ConnectionImportService Import { get; }

    public ProjectConnectionAnswers Answers { get; }
}
