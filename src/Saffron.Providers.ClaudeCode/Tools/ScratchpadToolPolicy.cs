using System.Text.Json;
using Saffron.Core.Providers;

namespace Saffron.Providers.ClaudeCode.Tools;

/// <summary>
/// Saffron's own check of every tool call against the 2a policy, independent of the CLI's (feature 0002, section
/// 3.4 with departure X-2): the tripwire. A verdict is made when the call arrives and an outcome when its result
/// does. A call whose verdict is not Allowed and whose result is not an error ran outside the policy: a breach.
///
/// What it cannot do: it sees a call after the CLI decided and, for a breach, after the tool ran. It turns a
/// silent escape into a stopped turn and a reason; it does not prevent the escape.
/// </summary>
public static class ScratchpadToolPolicy
{
    /// <summary>The most characters a row's target holds (section 4.1).</summary>
    public const int TargetLength = 200;

    private const string Home = "~";

    /// <summary>The verdict at <c>tool_use</c>: not granted, a path outside the working directory, or allowed.</summary>
    public static ToolVerdict Verdict(string name, string inputJson, string workingDirectory, IReadOnlyCollection<string> granted)
    {
        ArgumentNullException.ThrowIfNull(granted);
        if (!granted.Contains(name, StringComparer.Ordinal))
        {
            return ToolVerdict.NotGranted;
        }

        using JsonDocument input = Parse(inputJson);
        JsonElement root = input.RootElement;
        bool outside = name switch
        {
            // Infosec F5: a missing or non-string path names nothing that can be checked.
            "Read" or "Edit" or "Write" => Text(root, "file_path") is not string file || IsOutside(file, workingDirectory),

            // An absent path means the working directory.
            "Grep" => Text(root, "path") is string folder && IsOutside(folder, workingDirectory),
            "Glob" => (Text(root, "path") is string folder && IsOutside(folder, workingDirectory)) || (Text(root, "pattern") is string pattern && PatternLeaves(pattern)),
            _ => false,
        };
        if (outside)
        {
            return ToolVerdict.OutsideFolder;
        }

        // Infosec F1: a write to a placeholder the runtime keeps in the folder.
        return name is "Edit" or "Write" && Text(root, "file_path") is string written && IsPlaceholder(written, workingDirectory) ? ToolVerdict.Protected : ToolVerdict.Allowed;
    }

    /// <summary>
    /// The outcome at <c>tool_result</c> (departure X-2): not an error is Succeeded; an error is Denied when the
    /// verdict was not Allowed or the CLI's own decision was <c>reject</c> or <c>deny</c>; any other error is Failed.
    /// </summary>
    public static ToolOutcome Outcome(ToolVerdict verdict, bool isError, string? decision)
    {
        if (!isError)
        {
            return ToolOutcome.Succeeded;
        }

        return verdict != ToolVerdict.Allowed || decision is "reject" or "deny" ? ToolOutcome.Denied : ToolOutcome.Failed;
    }

    /// <summary>A call the policy refused whose result is not an error: it ran outside the policy.</summary>
    public static bool IsBreach(ToolVerdict verdict, bool isError) => verdict != ToolVerdict.Allowed && !isError;

    /// <summary>What a tool does, by name. Core maps it to the row's colour; the UI never matches a name (D-15).</summary>
    public static ToolEffect Effect(string name) => name switch
    {
        "Read" or "Grep" or "Glob" => ToolEffect.Reads,
        "Edit" or "Write" => ToolEffect.Writes,
        "Bash" => ToolEffect.Runs,
        "WebFetch" or "WebSearch" => ToolEffect.Network,
        _ => ToolEffect.Other,
    };

    /// <summary>
    /// What the row shows: the path the call names, relative to the working directory when it is inside it;
    /// else the pattern; else the first line of the input's first string; at most <see cref="TargetLength"/> characters.
    /// </summary>
    public static string Target(string inputJson, string workingDirectory)
    {
        using JsonDocument input = Parse(inputJson);
        JsonElement root = input.RootElement;
        string target;
        if (Text(root, "file_path") is string file)
        {
            target = Shown(file, workingDirectory);
        }
        else if (Text(root, "pattern") is string pattern)
        {
            target = pattern;
        }
        else if (Text(root, "path") is string folder)
        {
            target = Shown(folder, workingDirectory);
        }
        else
        {
            target = FirstLine(FirstString(root) ?? inputJson);
        }

        return target.Length > TargetLength ? target[..TargetLength] : target;
    }

    private static bool IsOutside(string path, string workingDirectory) =>
        path.StartsWith(Home, StringComparison.Ordinal) || !FolderPaths.IsInside(Unresolved(path, workingDirectory), workingDirectory);

    /// <summary>
    /// The path against the working directory with nothing collapsed: a <c>..</c> is resolved only after the links
    /// before it (infosec F3), which <see cref="Path.GetFullPath(string, string)"/> would do first.
    /// </summary>
    private static string Unresolved(string path, string workingDirectory) => Path.Combine(workingDirectory, path);

    private static bool IsPlaceholder(string path, string workingDirectory)
    {
        string folder = Path.TrimEndingDirectorySeparator(FolderPaths.Resolved(workingDirectory));
        string full = FolderPaths.Resolved(Unresolved(path, workingDirectory));
        return FolderPlaceholders.IsProtected(Path.GetRelativePath(folder, full).Replace(Path.DirectorySeparatorChar, '/'));
    }

    /// <summary>A Glob pattern that is absolute, starts at the home folder, or climbs out with a <c>..</c> segment.</summary>
    private static bool PatternLeaves(string pattern) =>
        Path.IsPathRooted(pattern) || pattern.StartsWith(Home, StringComparison.Ordinal) || pattern.Split('/', '\\').Contains("..", StringComparer.Ordinal);

    private static string Shown(string path, string workingDirectory)
    {
        if (path.StartsWith(Home, StringComparison.Ordinal))
        {
            return path;
        }

        return FolderPaths.IsInside(Unresolved(path, workingDirectory), workingDirectory) ? Path.GetRelativePath(workingDirectory, Path.GetFullPath(path, workingDirectory)) : path;
    }

    private static string? FirstString(JsonElement root)
    {
        foreach (JsonProperty property in root.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String)
            {
                return property.Value.GetString();
            }
        }

        return null;
    }

    private static string FirstLine(string text)
    {
        int end = text.IndexOfAny(['\r', '\n']);
        return end < 0 ? text : text[..end];
    }

    private static JsonDocument Parse(string inputJson)
    {
        JsonDocument document = JsonDocument.Parse(inputJson);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            document.Dispose();
            throw new ArgumentException("A tool's input is a JSON object.", nameof(inputJson));
        }

        return document;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
