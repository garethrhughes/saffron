using System.Text.Json;
using System.Text.Json.Serialization;
using Saffron.Contracts.Commits;
using Saffron.Core.Storage;

namespace Saffron.Core.Commits;

/// <summary>
/// Each project's answer to "Run my git hooks on Saffron's commits?" (ADR 0063, point 9; risk R-071), kept in the user's own Saffron
/// settings beside the review rule, never in a project file a repository could carry. An answer that cannot be read is treated as never asked, so the user is asked
/// again.
/// </summary>
internal sealed class HooksAnswers(IThreadStore store, TimeProvider time)
{
    /// <summary>The setting's key, before the project's id.</summary>
    public const string SettingPrefix = "commit.hooks.";

    private const string Run = "run";
    private const string Skip = "skip";

    public async Task<HooksAnswer> ReadAsync(string projectId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectId);
        string? json = await store.ReadSettingAsync(SettingPrefix + projectId, cancellationToken).ConfigureAwait(false);
        if (json is null)
        {
            return HooksAnswer.NotAsked;
        }

        try
        {
            return JsonSerializer.Deserialize(json, HooksAnswerJson.Default.String) switch
            {
                Run => HooksAnswer.Run,
                Skip => HooksAnswer.Skip,
                _ => HooksAnswer.NotAsked,
            };
        }
        catch (JsonException)
        {
            return HooksAnswer.NotAsked;
        }
    }

    public async Task SetAsync(string projectId, HooksAnswer answer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectId);
        string value = answer switch
        {
            HooksAnswer.Run => Run,
            HooksAnswer.Skip => Skip,
            _ => throw new ArgumentOutOfRangeException(nameof(answer), answer, "An answer is run or skip."),
        };
        await store.WriteAsync(
            new WriteCommand([new SetSetting(SettingPrefix + projectId, JsonSerializer.Serialize(value, HooksAnswerJson.Default.String), time.GetUtcNow())], Flush: true),
            cancellationToken).ConfigureAwait(false);
    }
}

[JsonSerializable(typeof(string))]
internal sealed partial class HooksAnswerJson : JsonSerializerContext;
