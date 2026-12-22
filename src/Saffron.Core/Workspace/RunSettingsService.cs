using Saffron.Contracts.Workspace;

namespace Saffron.Core.Workspace;

/// <summary>Feature 0037, AC-8 and AC-16: not built yet, so nothing may call it. It is here so that a head can compose it.</summary>
internal sealed class RunSettingsService : IRunSettings
{
    private const string NotBuilt = "Feature 0037, AC-8: the running cap and the notifications switch are not built yet.";

    public Task<RunSettings> ReadAsync(CancellationToken cancellationToken) => throw new NotSupportedException(NotBuilt);

    public Task<RunSettings> SetRunningCapAsync(int cap, CancellationToken cancellationToken) => throw new NotSupportedException(NotBuilt);

    public Task<RunSettings> SetNotificationsAsync(bool enabled, CancellationToken cancellationToken) => throw new NotSupportedException(NotBuilt);
}
