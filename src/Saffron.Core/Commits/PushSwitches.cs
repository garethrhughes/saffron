using System.Text.Json;
using System.Text.Json.Serialization;
using Saffron.Core.Storage;

namespace Saffron.Core.Commits;

/// <summary>
/// Each project's push switch (feature 0035, AC-9; ADR 0075, point 4, the owner's "Off, remembered"): off the first time in a
/// project, then as the user last left it there. Kept in the user's own Saffron settings beside the hooks answer, never in a
/// project file a repository could carry. A value that cannot be read is taken as off.
/// </summary>
internal sealed class PushSwitches(IThreadStore store, TimeProvider time)
{
    /// <summary>The setting's key, before the project's id.</summary>
    public const string SettingPrefix = "commit.push.";

    public async Task<bool> ReadAsync(string projectId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectId);
        string? json = await store.ReadSettingAsync(SettingPrefix + projectId, cancellationToken).ConfigureAwait(false);
        if (json is null)
        {
            return false;
        }

        try
        {
            return JsonSerializer.Deserialize(json, PushSwitchJson.Default.Boolean);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public async Task SetAsync(string projectId, bool on, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectId);
        await store.WriteAsync(
            new WriteCommand([new SetSetting(SettingPrefix + projectId, JsonSerializer.Serialize(on, PushSwitchJson.Default.Boolean), time.GetUtcNow())], Flush: true),
            cancellationToken).ConfigureAwait(false);
    }
}

[JsonSerializable(typeof(bool))]
internal sealed partial class PushSwitchJson : JsonSerializerContext;
