using Saffron.Contracts.Common;

namespace Saffron.Contracts.Connections;

/// <summary>
/// Import a config (feature 0042, AC-24 to AC-32): the servers in another tool's settings file that the user picked, listed first, and those they choose added.
/// Nothing here gives the page a value: what comes from the file's <c>env</c> and <c>headers</c> is only ever named, and what looks like a key elsewhere is
/// left out of the texts and marked (<see cref="ImportPiece.Hidden"/>). One file at a time: reading another drops the one before it.
/// </summary>
public interface IConnectionImport
{
    /// <summary>
    /// Reads the file at <paramref name="path"/>, which the user picked, once, and holds its servers in memory until <see cref="Close"/> or until some are added.
    /// Writes nothing, starts and contacts nothing, and asks the keychain nothing. When another file is picked before this one is read, this one gives no list.
    /// </summary>
    /// <param name="cancellationToken">For a page that goes before there is a list to close: nothing is held then. A list it was given all the same is still to be closed.</param>
    Task<ConnectionImportRead> ReadAsync(string path, CancellationToken cancellationToken);

    /// <summary>What <see cref="ImportPiece.Hidden"/> hides, as drawn, when the user presses to see it. Null when the form can't be used (AC-26), or the list is closed.</summary>
    /// <param name="import"><see cref="ConnectionImport.Id"/>.</param>
    string? Show(string import, int row, ImportFormKind form, int hidden);

    /// <summary>
    /// Adds what the user chose: all of them to the file at once, or none; then their values to the keychain, which may show its prompt. What is left of an earlier
    /// connection of the same id is cleared first. No agent has them, each tool is on Ask me, and none is started or contacted. Once they are in the file the list
    /// is closed.
    /// </summary>
    /// <param name="version">Of the user's own group (<see cref="ConnectionGroup.Version"/>).</param>
    Task<ConnectionImportResult> AddAsync(string import, string version, IReadOnlyList<ImportChoice> choices, CancellationToken cancellationToken);

    /// <summary>The list has closed: what was read is dropped. Does nothing for one that is closed already.</summary>
    void Close(string import);
}

/// <param name="Import">Null when the file can't be used.</param>
/// <param name="Reason">Then why, as a sentence with nothing of the file in it.</param>
/// <param name="Line">Where, counted from 1; null when it is no one line.</param>
public sealed record ConnectionImportRead(ConnectionImport? Import, string? Reason = null, int? Line = null);

/// <summary>
/// What the picked file has. Every text is as drawn: hidden characters are visible as codes. In a name, what looks like a key is an ellipsis, with nothing to press.
/// </summary>
/// <param name="Id">Opaque.</param>
/// <param name="FileName">Without its folder.</param>
/// <param name="Rows">In the file's order. None is chosen from the start.</param>
/// <param name="Room">How many more connections the user's file can have. The list says so when more than that are chosen, before anything is written.</param>
public sealed record ConnectionImport(string Id, string FileName, IReadOnlyList<ImportRow> Rows, int Room)
{
    /// <summary>The file is where agents can write, or was reached through a link there: the list says first that an agent could have written it (AC-25).</summary>
    public bool AgentsCanWrite { get; init; }
}

/// <summary>One server of the file.</summary>
/// <param name="Row">To give back.</param>
/// <param name="Name">As the file calls it.</param>
/// <param name="Id">What it would be called here, which the user can change: <paramref name="Name"/> when that can be an id and is free.</param>
/// <param name="AsWritten">What the file says.</param>
public sealed record ImportRow(int Row, string Name, string Id, ImportForm AsWritten)
{
    /// <summary>
    /// For a command that is <c>mcp-remote</c> in its one exact shape: the web server it only reaches (AC-29). Shown beside <see cref="AsWritten"/>, which is kept
    /// unless the user chooses this one.
    /// </summary>
    public ImportForm? AsWebServer { get; init; }

    /// <summary>The other tool's settings for it that don't count here, by name: its switches, "always allow" lists, a working folder.</summary>
    public IReadOnlyList<string> LeftOut { get; init; } = [];

    /// <summary>How many more there are than <see cref="LeftOut"/> has: a file can have any number.</summary>
    public int MoreLeftOut { get; init; }

    /// <summary>Whether it can be chosen, in one form or the other.</summary>
    public bool CanBeAdded => AsWritten.Refused is null || AsWebServer is not null;
}

public enum ImportFormKind
{
    AsWritten,
    AsWebServer,
}

/// <summary>What a row would add.</summary>
public sealed record ImportForm
{
    /// <summary>Why it can't be added, as a sentence; null when it can. It never has a part of the file's text that was hidden.</summary>
    public string? Refused { get; init; }

    /// <summary>For a program: the command, then each argument, all of them. Empty for a web server.</summary>
    public IReadOnlyList<ImportText> Command { get; init; } = [];

    /// <summary>
    /// What the command runs, as for a project's file (feature 0040, AC-19): the row says when it fetches a package, which, and whether its version is fixed. Null for a
    /// web server and for a form that can't be used.
    /// </summary>
    public ConnectionCode? Code { get; init; }

    /// <summary>For a web server: its whole address, the canonical one when it can be used. Null for a program.</summary>
    public ImportText? Address { get; init; }

    /// <summary>The file says that its address is an SSE one, which Saffron doesn't connect to.</summary>
    public bool IsSse { get; init; }

    /// <summary>For a web server that can be used: its host, and what else the address says of it.</summary>
    public ImportHost? Host { get; init; }

    /// <summary>The values it is given, by name. Each is from the file, isn't shown, and goes to the keychain.</summary>
    public IReadOnlyList<ImportValue> Values { get; init; } = [];

    /// <summary>How many more there are than <see cref="Values"/> has. Only for a form that can't be used: no connection can have so many.</summary>
    public int MoreValues { get; init; }

    /// <summary>
    /// What looks like a key in the command or the address. For each the user says that it moves to the keychain, where <see cref="ImportKey.CanMove"/>, which is
    /// offered first; or, for the whole row, that it is added as it is (<see cref="ImportChoice.AsItIs"/>). Saffron doesn't recognise every key.
    /// </summary>
    public IReadOnlyList<ImportKey> Keys { get; init; } = [];
}

/// <summary>A command, an argument or an address in pieces: what can be drawn, and marks for what is hidden.</summary>
public sealed record ImportText(IReadOnlyList<ImportPiece> Pieces);

/// <param name="Text">To draw; empty for a mark.</param>
/// <param name="Hidden">For a mark, the number to give <see cref="IConnectionImport.Show"/>; null for a text.</param>
public sealed record ImportPiece(string Text, int? Hidden = null);

/// <summary>As <see cref="ConnectionWebRow"/>, without the address, which can have a hidden part.</summary>
public sealed record ImportHost(string Host, string? ReadableHost, bool IsThisComputer, bool IsEncrypted);

/// <param name="Name">As drawn.</param>
public sealed record ImportValue(string Name, ImportValueSource Source)
{
    /// <summary>
    /// For a header of the web server that a command only reaches (<see cref="ImportRow.AsWebServer"/>): the names under the entry's <c>env</c> that its value takes
    /// in, as drawn, in order. The page says of each that it goes to the site in this header. Empty for any other value.
    /// </summary>
    public IReadOnlyList<string> FilledFrom { get; init; } = [];
}

public enum ImportValueSource
{
    /// <summary>From the file.</summary>
    File,

    /// <summary>The file has none: it is empty, or names another place with <c>${…}</c>, which Saffron doesn't read. The connection is added and needs a value.</summary>
    Missing,

    /// <summary>What the file has can't be such a value, for its length or a character in it. The connection is added and needs a value.</summary>
    Unusable,
}

/// <param name="Hidden">Its mark, <see cref="ImportPiece.Hidden"/>, and the number for <see cref="ImportChoice.Move"/>.</param>
/// <param name="Name">The name it has beside it, as drawn, which it is kept under when it moves; null when it has none.</param>
public sealed record ImportKey(int Hidden, string? Name)
{
    /// <summary>It can be taken out of the command and given to the server by its name, as the Add form does (issue #86).</summary>
    public bool CanMove { get; init; }

    /// <summary>For one that can move, the option before it that stays in the command, as drawn: it may have been that option's. Null when there is none.</summary>
    public string? OptionBefore { get; init; }
}

/// <summary>One server the user chose.</summary>
/// <param name="Row"><see cref="ImportRow.Row"/>.</param>
/// <param name="Id">What to call it: <see cref="ImportRow.Id"/>, or what the user made of it.</param>
public sealed record ImportChoice(int Row, string Id, ImportFormKind Form = ImportFormKind.AsWritten)
{
    /// <summary>The keys that go to the keychain, by <see cref="ImportKey.Hidden"/>.</summary>
    public IReadOnlyList<int> Move { get; init; } = [];

    /// <summary>The user pressed "Add it as it is" for this one: every key that isn't in <see cref="Move"/> is written into the file, in plain text.</summary>
    public bool AsItIs { get; init; }
}

/// <param name="Change">How it went: <see cref="ConnectionChangeOutcome.Done"/> once all are in the file, whatever became of the values.</param>
/// <param name="Row">The row that stopped it, when it was one; else null.</param>
public sealed record ConnectionImportResult(ConnectionChange Change, int? Row = null)
{
    public IReadOnlyList<ImportedConnection> Added { get; init; } = [];

    /// <summary>Why the keychain didn't take a value; <see cref="SecretStoreProblem.None"/> when it took all it was given.</summary>
    public SecretStoreProblem Keychain { get; init; }

    /// <summary>Saffron's own database stopped taking anything once the file was written, so no value was kept from there on, whatever <see cref="Keychain"/> says.</summary>
    public bool IsDatabaseStopped { get; init; }
}

/// <param name="NeedsValues">The names of the values it has to be given still, as drawn.</param>
public sealed record ImportedConnection(int Row, ConnectionRef Ref, IReadOnlyList<string> NeedsValues);
