using System.Globalization;

namespace Saffron.Core.Providers;

/// <summary>
/// A tool's name is runtime data: a runtime can call a tool anything (infosec F6). Only a name the caller knows is
/// logged; any other is logged as <c>other</c> with its length.
/// </summary>
public static class ToolNames
{
    public static string ForLog(string name, IReadOnlyCollection<string> known)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(known);
        return known.Contains(name, StringComparer.Ordinal) ? name : string.Create(CultureInfo.InvariantCulture, $"other ({name.Length} characters)");
    }
}
