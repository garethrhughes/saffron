using System.Globalization;
using Saffron.Contracts.Connections;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// Import a config in memory (feature 0042, AC-24 to AC-32): gives the list it was told to (<see cref="Next"/>), keeps what was asked in order, and adds whatever is
/// chosen. It checks no choice: that is the engine's. As the engine's, it has one list at a time, a closed one has nothing, and what is hidden in a form that can't be
/// used is never shown.
/// </summary>
public sealed class FakeConnectionImport : IConnectionImport
{
    private readonly Lock _gate = new();
    private readonly List<string> _calls = [];
    private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private ConnectionImport? _open;

    /// <summary>What reading any file gives.</summary>
    public ConnectionImportRead Next { get; set; } = new(null, "The file isn't there any more.");

    /// <summary>What the marks hide, by row, form and mark; one that isn't here is drawn as such.</summary>
    public Dictionary<(int Row, ImportFormKind Form, int Hidden), string> Hidden { get; } = [];

    /// <summary>What adding answers, in place of all of them being added. The list stays open unless the file has them.</summary>
    public Func<IReadOnlyList<ImportChoice>, Task<ConnectionImportResult>>? Answer { get; set; }

    /// <summary>What reading waits for, in place of <see cref="Next"/> at once.</summary>
    public Func<Task<ConnectionImportRead>>? Reading { get; set; }

    /// <summary>The same, told when the page wants it no more.</summary>
    public Func<CancellationToken, Task<ConnectionImportRead>>? ReadingUntil { get; set; }

    /// <summary>Done when a file was asked for.</summary>
    public Task Asked => _asked.Task;

    /// <summary>What was asked, in order.</summary>
    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls];
            }
        }
    }

    /// <summary>What the last adding was given.</summary>
    public IReadOnlyList<ImportChoice> Chosen { get; private set; } = [];

    public bool IsOpen => _open is not null;

    public async Task<ConnectionImportRead> ReadAsync(string path, CancellationToken cancellationToken)
    {
        Did($"read {path}");
        _asked.TrySetResult();
        ConnectionImportRead read = ReadingUntil is { } until ? await until(cancellationToken) : Reading is { } reading ? await reading() : Next;
        _open = read.Import;
        return read;
    }

    public string? Show(string import, int row, ImportFormKind form, int hidden)
    {
        Did(string.Create(CultureInfo.InvariantCulture, $"show {row} {form} {hidden}"));
        ImportRow? shown = _open?.Id == import ? _open.Rows.FirstOrDefault(each => each.Row == row) : null;
        ImportForm? of = form == ImportFormKind.AsWebServer ? shown?.AsWebServer : shown?.AsWritten;
        IEnumerable<ImportText> texts = [.. of?.Command ?? [], .. of?.Address is ImportText address ? [address] : Array.Empty<ImportText>()];
        return of is not { Refused: null } || !texts.Any(text => text.Pieces.Any(piece => piece.Hidden == hidden)) ? null : Hidden.GetValueOrDefault((row, form, hidden), "made-up-for-the-fixture");
    }

    public async Task<ConnectionImportResult> AddAsync(string import, string version, IReadOnlyList<ImportChoice> choices, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(choices);
        Did($"add {version}: {string.Join(", ", choices.Select(choice => choice.Id))}");
        Chosen = choices;
        if (_open is not ConnectionImport open || open.Id != import)
        {
            return new ConnectionImportResult(new ConnectionChange(ConnectionChangeOutcome.Gone, "This list was closed. Pick the file again."));
        }

        ConnectionImportResult result = Answer is null
            ? new ConnectionImportResult(ConnectionChange.Done with { Version = version + "+" }) { Added = [.. choices.Select(choice => new ImportedConnection(choice.Row, ConnectionRef.User(choice.Id), NeededBy(open, choice)))] }
            : await Answer(choices);
        _open = result.Change.IsWritten ? null : _open;
        return result;
    }

    public void Close(string import)
    {
        Did("close");
        _open = _open?.Id == import ? null : _open;
    }

    private static string[] NeededBy(ConnectionImport open, ImportChoice choice)
    {
        ImportRow? row = open.Rows.FirstOrDefault(each => each.Row == choice.Row);
        ImportForm? form = choice.Form == ImportFormKind.AsWebServer ? row?.AsWebServer : row?.AsWritten;
        return [.. (form?.Values ?? []).Where(value => value.Source != ImportValueSource.File).Select(value => value.Name)];
    }

    private void Did(string what)
    {
        lock (_gate)
        {
            _calls.Add(what);
        }
    }
}
