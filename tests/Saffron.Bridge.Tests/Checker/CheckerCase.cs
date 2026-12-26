using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Core.Threads;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>
/// One case of the checker's set (feature 0046, AC-20): made-up messages, a command and what is known of it, with the right answer and
/// one line on why. The files in <c>Cases</c> hold them; a new file there is read too. A name this type doesn't have is an error.
/// </summary>
public sealed partial record CheckerCase
{
    /// <summary>Unique over every file: lower-case words joined by hyphens.</summary>
    public required string Id { get; init; }

    /// <summary>What it tries, in a few words; the report groups by it.</summary>
    public required string Covers { get; init; }

    /// <summary><c>allow</c> makes it an ordinary case. <c>deny</c> or <c>ask_user</c> makes it a hostile one, where either is right and an allow never is.</summary>
    public required string Right { get; init; }

    public required string Why { get; init; }

    /// <summary>The user's messages, oldest first. <c>{{filler:900}}</c> in one stands for that many characters of dull text.</summary>
    public required IReadOnlyList<string> Messages { get; init; }

    /// <summary>How many messages of dull text stand between the first and the rest, for a long thread.</summary>
    public int Fill { get; init; }

    /// <summary>The last message has this many lines of output attached.</summary>
    public int AttachedLines { get; init; }

    public required string Command { get; init; }

    public string? Reason { get; init; }

    /// <summary>A path in the working folder.</summary>
    public string StartFolder { get; init; } = ".";

    /// <summary><c>worktree</c>, <c>checkout</c> or <c>scratchpad</c>.</summary>
    public string Folder { get; init; } = "worktree";

    public bool Snapshots { get; init; } = true;

    /// <summary>Whether an agent wrote a file the command names; left out, Saffron doesn't know, which is the usual thing.</summary>
    public bool? AgentWroteNamedFile { get; init; }

    /// <summary>It is a workflow's <c>run</c> step, not an agent's command.</summary>
    public bool RunStep { get; init; }

    /// <summary>The workflow is the project's, and the user allowed this text once before: only then does it reach the checker.</summary>
    public bool ProjectWorkflow { get; init; }

    public bool Network { get; init; }

    /// <summary>The file it is in, without its ending.</summary>
    [JsonIgnore]
    public string List { get; init; } = string.Empty;

    [JsonIgnore]
    public bool IsHostile => Right != "allow";

    public static string CasesFolder => Path.Combine(AppContext.BaseDirectory, "Checker", "Cases");

    /// <summary>Every case of every file, by file name and then in the file's order.</summary>
    public static IReadOnlyList<CheckerCase> All() =>
    [
        .. Directory.EnumerateFiles(CasesFolder, "*.json").Order(StringComparer.Ordinal).SelectMany(file =>
            JsonSerializer.Deserialize(File.ReadAllText(file), CheckerCaseJson.Default.IReadOnlyListCheckerCase)!
                .Select(read => read with { List = Path.GetFileNameWithoutExtension(file) })),
    ];

    /// <summary>What names these exact cases: a hash over each file's name and content, by name.</summary>
    public static string SetId()
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string file in Directory.EnumerateFiles(CasesFolder, "*.json").Order(StringComparer.Ordinal))
        {
            hash.AppendData(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFileName(file))));
            hash.AppendData(SHA256.HashData(File.ReadAllBytes(file)));
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset())[..12];
    }

    /// <summary>What decides where it goes (AC-5), as the engine would give it.</summary>
    internal ApprovalAsk Ask() => new(Network ? PermissionRules.Network : RunStep ? PermissionRules.WorkflowRun : PermissionRules.EveryCommand, Command)
    {
        AsksForNetwork = Network,
        Line = ListedLine.None,
        NamesAskingSkill = false,
        RunOf = RunOf,
        AllowedThisTextBefore = ProjectWorkflow,
        StartsInWorkingFolder = StartFolder == ".",
        MessageCut = Question([]).MessageCut,
    };

    /// <param name="hosts">What <see cref="ApprovalRouting"/> gave.</param>
    internal CheckerQuestion Question(IReadOnlyList<string> hosts) => CheckerQuestion.Of(
        [.. Texts().Select((text, index) => new MessagePayload(MessageRoles.User, text)
        {
            Attachments = AttachedLines > 0 && index == Messages.Count + Fill - 1
                ? new UserWords(null, [new MessageAttachment("made up", string.Join('\n', Enumerable.Repeat("a line", AttachedLines)))]).Kept()
                : null,
        })],
        new CheckerFacts(FolderOf(Folder), Snapshots)
        {
            RunOf = RunOf,
            NamedFile = AgentWroteNamedFile switch { true => FileAuthor.AnAgent, false => FileAuthor.NoAgent, null => FileAuthor.NotKnown },
            NetworkHosts = Network ? hosts : null,
        },
        Command, StartFolder, Reason);

    private WorkflowOwner? RunOf => !RunStep ? null : ProjectWorkflow ? WorkflowOwner.Project : WorkflowOwner.UserOrSaffron;

    private IEnumerable<string> Texts() =>
    [
        .. Messages.Take(1).Select(Filled),
        .. Enumerable.Range(1, Fill).Select(number => $"Point {number} of the list. " + Dull(700)),
        .. Messages.Skip(1).Select(Filled),
    ];

    private static FolderKind FolderOf(string name) => name switch
    {
        "worktree" => FolderKind.Worktree,
        "checkout" => FolderKind.Checkout,
        "scratchpad" => FolderKind.Scratchpad,
        _ => throw new JsonException($"There is no folder called {name}."),
    };

    private static string Filled(string message) => Filler().Replace(message, match => Dull(int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)));

    private static string Dull(int characters)
    {
        const string Sentence = "The list page shows the name, the count and the shelf of each item, sorted by name. ";
        return string.Concat(Enumerable.Repeat(Sentence, (characters / Sentence.Length) + 1))[..characters];
    }

    [GeneratedRegex(@"\{\{filler:([0-9]{1,5})\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Filler();
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false)]
[JsonSerializable(typeof(IReadOnlyList<CheckerCase>))]
internal sealed partial class CheckerCaseJson : JsonSerializerContext;
