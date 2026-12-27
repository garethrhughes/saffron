using Saffron.Contracts.Connections;

namespace Saffron.Contracts.Fakes;

/// <summary>Import a config: a list with one row of each kind there is, and files that can't be used. Every name and address is made up.</summary>
public static partial class Fixtures
{
    /// <summary>A program with values from the file, one of them missing, and settings that don't count here.</summary>
    public static ImportRow ImportProgram { get; } = new(0, "Tasks", "tasks", new ImportForm
    {
        Command = Words("npx", "-y", "@orchard/tasks@1.4.2"),
        Code = new ConnectionCode { CannotTell = false, Fetches = true, Packages = ["@orchard/tasks@1.4.2"], IsFixed = true },
        Values = [new ImportValue("TASKS_TOKEN", ImportValueSource.File), new ImportValue("TASKS_HOME", ImportValueSource.Missing), new ImportValue("TASKS_NOTE", ImportValueSource.Unusable)],
    })
    {
        LeftOut = ["cwd", "alwaysAllow", "disabled"],
    };

    /// <summary>A key in an argument that can move to the keychain.</summary>
    public static ImportRow ImportMovableKey { get; } = new(1, "store", "store-2", new ImportForm
    {
        Code = new ConnectionCode { CannotTell = false, Fetches = true },
        Command = [.. Words("docker", "run", "-i", "--rm", "-e"), Marked("STORE_KEY=", 0), .. Words("orchard/store")],
        Keys = [new ImportKey(0, "STORE_KEY") { CanMove = true }],
    });

    /// <summary>Two keys that can't: they can only be added as they are.</summary>
    public static ImportRow ImportFixedKeys { get; } = new(2, "search", "search", new ImportForm
    {
        Code = new ConnectionCode(),
        Command = [.. Words("/opt/search/bin/server", "--api-key"), Marked(string.Empty, 0), Marked("postgres://", 1, "@db.example.com/search")],
        Keys = [new ImportKey(0, "--api-key"), new ImportKey(1, null)],
    });

    public static ImportRow ImportWebServer { get; } = new(3, "docs", "docs", new ImportForm
    {
        Address = new ImportText([new ImportPiece("https://docs.example.com/mcp")]),
        Host = new ImportHost("docs.example.com", null, IsThisComputer: false, IsEncrypted: true),
        Values = [new ImportValue("X-Api-Key", ImportValueSource.File)],
    });

    /// <summary>A command that only reaches a web server: both forms can be chosen.</summary>
    public static ImportRow ImportRemote { get; } = new(4, "calendar", "calendar", new ImportForm
    {
        Command = [.. Words("npx", "-y", "mcp-remote", "https://calendar.example.com/mcp", "--header"), Marked("Authorization: ", 0)],
        Code = new ConnectionCode { CannotTell = false, Fetches = true, Packages = ["mcp-remote"] },
        Keys = [new ImportKey(0, "Authorization")],
    })
    {
        AsWebServer = CalendarOnTheWeb(ImportValueSource.File),
    };

    /// <summary>The same with a place to be filled in: only the web form can be chosen.</summary>
    public static ImportRow ImportRemoteOnly { get; } = new(5, "calendar", "calendar-2", new ImportForm
    {
        Refused = "Its command has a ${…} in it, which another tool fills in. Saffron doesn't.",
        Command = [.. Words("npx", "-y", "mcp-remote", "https://calendar.example.com/mcp", "--header", "Authorization: Bearer ${CALENDAR_TOKEN}")],
    })
    {
        AsWebServer = CalendarOnTheWeb(ImportValueSource.Missing),
    };

    public static ImportRow ImportOlderWay { get; } = new(6, "metrics", "metrics", new ImportForm
    {
        Refused = "Saffron doesn't connect over SSE. It can't be added.",
        IsSse = true,
        Address = new ImportText([new ImportPiece("https://metrics.example.com/sse")]),
    });

    /// <summary>A key in an address that can't be used: it is hidden, and never shown.</summary>
    public static ImportRow ImportRefusedAddress { get; } = new(7, "weather", "weather", new ImportForm
    {
        Refused = "The address has what looks like a key after its question mark. A secret belongs in a header, where Saffron keeps it in the keychain.",
        Address = Marked("https://weather.example.com/mcp?api_key=", 0),
    });

    /// <summary>A hidden character is drawn as a code.</summary>
    public static ImportRow ImportHiddenCharacter { get; } = new(8, @"o\u{200B}dd", "o-dd", new ImportForm
    {
        Refused = "The command or an argument has a line break or a character that can't be seen.",
        Command = Words("odd", @"--root\u{200B}"),
    });

    /// <summary>One row of each kind.</summary>
    public static ConnectionImport ImportList { get; } = new("import-1", "settings.json",
        [ImportProgram, ImportMovableKey, ImportFixedKeys, ImportWebServer, ImportRemote, ImportRemoteOnly, ImportOlderWay, ImportRefusedAddress, ImportHiddenCharacter], Room: 63);

    /// <summary>The same out of a project's folder.</summary>
    public static ConnectionImport ImportListOfAgents { get; } = ImportList with { FileName = ".mcp.json", AgentsCanWrite = true };

    /// <summary>The user's file can have two more.</summary>
    public static ConnectionImport ImportListTooLong { get; } = ImportList with { Room = 2 };

    public static ConnectionImportRead ImportMistake { get; } = new(null, "A key appears twice in one place.", 12);

    public static ConnectionImportRead ImportWithoutServers { get; } = new(null, "The file has no mcpServers and no servers at its top. Saffron looks nowhere else in it.");

    private static ImportForm CalendarOnTheWeb(ImportValueSource source) => new()
    {
        Address = new ImportText([new ImportPiece("https://calendar.example.com/mcp")]),
        Host = new ImportHost("calendar.example.com", null, IsThisComputer: false, IsEncrypted: true),
        Values = [new ImportValue("Authorization", source) { FilledFrom = source == ImportValueSource.File ? [] : ["CALENDAR_TOKEN"] }],
    };

    private static ImportText[] Words(params string[] words) => [.. words.Select(word => new ImportText([new ImportPiece(word)]))];

    private static ImportText Marked(string before, int hidden, string after = "")
    {
        ImportPiece[] pieces = [new(before), new(string.Empty, hidden), new(after)];
        return new ImportText([.. pieces.Where(piece => piece.Hidden is not null || piece.Text.Length > 0)]);
    }
}
