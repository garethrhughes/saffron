using System.Text.Json;

namespace Saffron.Core.Workflows;

/// <summary>
/// What a <c>publish</c> step returns (feature 0035, AC-2; ADR 0075, point 1): <c>{ committed, commit, pushed, remote, branch }</c>,
/// kept on its <c>step_finished</c> like an agent's returned JSON, so later conditions and <c>with:</c> read it. The remote is
/// named, never its URL.
/// </summary>
public static class PublishOutput
{
    /// <summary>True when the step's answer made a commit.</summary>
    public const string Committed = "committed";

    /// <summary>The commit made, or the commit pushed when nothing was committed; null for neither.</summary>
    public const string Commit = "commit";

    /// <summary>True when the step's answer pushed the branch.</summary>
    public const string Pushed = "pushed";

    /// <summary>The remote pushed to, by name; null when nothing was pushed.</summary>
    public const string Remote = "remote";

    /// <summary>The branch committed on or pushed; null for neither.</summary>
    public const string Branch = "branch";

    /// <summary>Each field's type, in order, for the thread's returned block, a gate's shown field and <c>body_from</c>'s check.</summary>
    public static IReadOnlyDictionary<string, string> Types { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [Committed] = "boolean",
        [Commit] = "text",
        [Pushed] = "boolean",
        [Remote] = "text",
        [Branch] = "text",
    };

    /// <summary>What the step returns when it sent nothing: "Finish without publishing", and a step with nothing to publish.</summary>
    public static JsonElement Nothing { get; } = Of(committed: false, commit: null, pushed: false, remote: null, branch: null);

    /// <summary>The step's output. Confidential as any step's output is: never logged.</summary>
    public static JsonElement Of(bool committed, string? commit, bool pushed, string? remote, string? branch)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteBoolean(Committed, committed);
            WriteText(writer, Commit, commit);
            writer.WriteBoolean(Pushed, pushed);
            WriteText(writer, Remote, remote);
            WriteText(writer, Branch, branch);
            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());
        return document.RootElement.Clone();
    }

    private static void WriteText(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(name);
        }
        else
        {
            writer.WriteString(name, value);
        }
    }
}
