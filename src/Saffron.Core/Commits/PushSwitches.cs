using System.Text.Json;
using System.Text.Json.Serialization;
using Saffron.Core.Storage;

namespace Saffron.Core.Commits;

/// <summary>
/// Each project's push switch (feature 0035, AC-9; ADR 0075, point 4, the owner's "Off, remembered"): off the first time in a
/// project, then as the user last left it there. Kept in the user's own Saffron settings beside the hooks answer, never in a
/// project file a repository could carry. A value that cannot be read is taken as off.
/// </summary>
/// <remarks>
/// Feature 0036 keeps the PR switch (<c>commit.pull_request.</c>, AC-7) and "Open as a draft" (<c>commit.draft.</c>, AC-6) the same way,
/// each under its own prefix; feature 0047's round D keeps where a project's new threads start so too.
/// </remarks>
internal sealed class PushSwitches(IThreadStore store, TimeProvider time, string prefix = PushSwitches.SettingPrefix)
{
    /// <summary>The push switch's key, before the project's id.</summary>
    public const string SettingPrefix = "commit.push.";

    /// <summary>The PR switch's key, before the project's id (feature 0036, AC-7).</summary>
    public const string PullRequestPrefix = "commit.pull_request.";

    /// <summary>"Open as a draft"'s key, before the project's id (feature 0036, AC-6).</summary>
    public const string DraftPrefix = "commit.draft.";

    /// <summary>A project's new threads start in the checkout, not a new worktree (feature 0047, round D): the key, before the project's id.</summary>
    public const string MyCheckoutPrefix = "workspace.my_checkout.";

    public async Task<bool> ReadAsync(string projectId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectId);
        string? json = await store.ReadSettingAsync(prefix + projectId, cancellationToken).ConfigureAwait(false);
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
            new WriteCommand([new SetSetting(prefix + projectId, JsonSerializer.Serialize(on, PushSwitchJson.Default.Boolean), time.GetUtcNow())], Flush: true),
            cancellationToken).ConfigureAwait(false);
    }
}

[JsonSerializable(typeof(bool))]
internal sealed partial class PushSwitchJson : JsonSerializerContext;
