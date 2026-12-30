using System.Text.Json;
using System.Text.Json.Serialization;

namespace Saffron.Core.Projects;

/// <summary>
/// A part of a project (feature 0051, AC-1; ADR 0089, point 1): a folder with marker files of its own. Its folder's name is the
/// repository's, or the user's own on their disk: never logged, never in an exception's text, and never in a command line.
/// </summary>
/// <param name="Folder">Below the project's folder, '/' between names; empty for the top folder.</param>
/// <param name="Kind">Its toolchains, of <see cref="PartKinds"/>'s closed set, joined by '+'; empty for a top folder with none.</param>
public sealed record ProjectPart(string Folder, string Kind)
{
    /// <summary>The top folder's, and what <c>project.commands.&lt;name&gt;</c> means.</summary>
    public const string Top = "";

    /// <summary>The user left it out of the check, in Settings (AC-24). Nothing else sets it.</summary>
    public bool LeftOut { get; init; }

    /// <summary>Found past <see cref="ProjectPartFinder.MostParts"/> or the most files to read: it has no commands (AC-3).</summary>
    public bool PastCap { get; init; }

    /// <summary>Neither its folder nor a line is written out by accident.</summary>
    public override string ToString() => $"{nameof(ProjectPart)} {{ {nameof(Kind)} = {Kind} }}";
}

/// <summary>The kinds a part can have, in the order they are named.</summary>
public static class PartKinds
{
    public const string Dotnet = "dotnet";
    public const string Node = "node";
    public const string Rust = "rust";
    public const string Go = "go";
    public const string Python = "python";
    public const string Make = "make";

    public const char Separator = '+';

    /// <summary>The kinds as the user reads them: ".NET, Node". A word this build doesn't know is left out.</summary>
    public static string Shown(string kind)
    {
        ArgumentNullException.ThrowIfNull(kind);
        return string.Join(", ", kind.Split(Separator).Select(Name).Where(name => name is not null));
    }

    private static string? Name(string kind) => kind switch
    {
        Dotnet => ".NET",
        Node => "Node",
        Rust => "Rust",
        Go => "Go",
        Python => "Python",
        Make => "Make",
        _ => null,
    };
}

/// <summary>Why the folders below the top one were looked through, or were not (AC-3). The names are stored: never renamed.</summary>
public enum PartsLookState
{
    /// <summary>The whole list was looked through.</summary>
    Whole,

    /// <summary>There were more files than Saffron lists: only the top folder was looked at.</summary>
    Cut,

    /// <summary>The list was not there in time: only the top folder was looked at.</summary>
    Late,

    /// <summary>The list could not be made: only the top folder was looked at.</summary>
    Failed,
}

/// <summary>How the parts were found and what was not looked at (AC-3, AC-4): counts, and the folders not known to be covered.</summary>
/// <param name="Over">Folders with project files past a cap.</param>
/// <param name="TooDeep">Folders with project files below <see cref="ProjectPartFinder.MostFoldersDeep"/> folders, but for those a part above builds and tests.</param>
/// <param name="Skipped">Folders with project files in a folder Saffron skips, that the last commit holds (AC-2).</param>
/// <param name="NotText">Names that aren't valid UTF-8.</param>
public sealed record ProjectPartsLook(PartsLookState State, int Over = 0, int TooDeep = 0, int Skipped = 0, int NotText = 0)
{
    public static ProjectPartsLook Whole { get; } = new(PartsLookState.Whole);

    /// <summary>
    /// The folders another part's workspace names, whose tests Saffron can't tell its check runs: "Not known to be covered" (AC-4).
    /// At most <see cref="ProjectPartFinder.MostMembersKept"/>; the rest are in <see cref="MoreMembers"/>.
    /// </summary>
    public IReadOnlyList<PartMember> Members { get; init; } = [];

    public int MoreMembers { get; init; }

    /// <summary>Folders with project files in the last commit that aren't on the disk now, or that a link stands in for, on the way or as the file (infosec L-3).</summary>
    public int NotThere { get; init; }

    /// <summary>Folders with project files that are there, and that couldn't be read: too many entries, no permission, or a file too large (infosec, second look).</summary>
    public int Unread { get; init; }

    /// <summary>The look at a thread's start failed or took too long, so the thread took the parts found before (AC-5).</summary>
    public bool KeptFromBefore { get; init; }

    /// <summary>
    /// In a thread's copy: the folders of the parts that weren't usable in the thread's own folder when it started (AC-16), so they were never there to be lost. Not in a
    /// project's own, nor in a copy from before piece 2.
    /// </summary>
    public IReadOnlyList<string> Absent { get; init; } = [];

    public bool Equals(ProjectPartsLook? other) =>
        other is not null && (State, Over, TooDeep, Skipped, NotText, NotThere, Unread, MoreMembers, KeptFromBefore) == (other.State, other.Over, other.TooDeep, other.Skipped, other.NotText, other.NotThere, other.Unread, other.MoreMembers, other.KeptFromBefore)
        && Members.SequenceEqual(other.Members) && Absent.SequenceEqual(other.Absent, StringComparer.Ordinal);

    public override int GetHashCode() => HashCode.Combine(State, Over, TooDeep, Skipped, NotText + NotThere + Unread, Members.Count + MoreMembers + Absent.Count, KeptFromBefore);

    /// <summary>As stored; the same look always gives the same text.</summary>
    public string Write() => JsonSerializer.Serialize(this, PartsJson.Default.ProjectPartsLook);

    /// <summary>What <see cref="Write"/> wrote; null for none, or for text that is not one.</summary>
    public static ProjectPartsLook? Read(string? stored)
    {
        if (stored is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(stored, PartsJson.Default.ProjectPartsLook);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Its counts only: a member's folder is never written out by accident.</summary>
    public override string ToString() => $"{nameof(ProjectPartsLook)} {{ {State}, {Over}, {TooDeep}, {Skipped}, {NotText}, {NotThere}, {Unread}, {Members.Count + MoreMembers} }}";
}

/// <param name="Of">The folder of the part whose workspace names it, or whose pytest may look in it.</param>
public sealed record PartMember(string Folder, string Of)
{
    /// <summary>It has Python tests, and is below a part that runs pytest, whose settings may keep it out. Whether a workspace names it too isn't said.</summary>
    public bool IsBelowPytest { get; init; }

    public override string ToString() => nameof(PartMember);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, UseStringEnumConverter = true)]
[JsonSerializable(typeof(ProjectPartsLook))]
internal sealed partial class PartsJson : JsonSerializerContext;
