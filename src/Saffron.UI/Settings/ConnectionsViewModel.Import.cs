using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Input;
using Saffron.Contracts.Workspace;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Settings;

/// <summary>Import a config (feature 0042, AC-24): the picker, the list in place of a connection, and what comes of it.</summary>
public sealed partial class ConnectionsViewModel
{
    private readonly Once _open = new();

    /// <summary>The servers of the file the user picked; null when none is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsImport), nameof(ShowsDetail), nameof(ShowsFile), nameof(ShowsNone))]
    public partial ConnectionImportViewModel? Import { get; private set; }

    public bool ShowsImport => !IsAdding && Import is not null;

    /// <summary>This head has a file picker and an engine that reads one.</summary>
    public bool OffersImport => _services is { Import: not null, FileChooser: not null };

    private bool CanImport => CanChange && OffersImport;

    private static readonly KeyChord EscapeChord = new(KeyModifiers.None, KeyNames.Escape);
    private IDisposable? _importEscape;
    private CancellationTokenSource? _reading;

    /// <summary>What the last import did, until the user does something else.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImportDone), nameof(HasNotices))]
    public partial string ImportDone { get; private set; } = string.Empty;

    public bool HasImportDone => ImportDone.Length > 0;

    /// <summary>The same as it is drawn: a sentence, the one connection that needs values, and what it needs.</summary>
    public string ImportDoneText { get; private set; } = string.Empty;

    public string ImportDoneName { get; private set; } = string.Empty;

    public string ImportDoneAfter { get; private set; } = string.Empty;

    /// <summary>The first that has to be given values, whose page a link goes to; null when none has.</summary>
    private ConnectionRef? _needing;

    public bool HasNeeding => _needing is not null;

    public string OpenNeedingText => _needing is { } there ? ConnectionSentences.OpenConnection(there.Id) : string.Empty;

    [RelayCommand]
    private void OpenNeeding()
    {
        if (_needing is { } wanted)
        {
            Seek(wanted, null);
        }
    }

    /// <summary>Done when every list that was left has been dropped by the engine.</summary>
    internal Task Closing { get; private set; } = Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanImport), AllowConcurrentExecutions = true)]
    private Task OpenImportAsync() => _open.Run(async () =>
    {
        IFileChooser files = _services.FileChooser!;
        IConnectionImport import = _services.Import!;
        int moves = _moves;
        string? path = await files.PickFileAsync(CancellationToken.None).ConfigureAwait(false);
        if (path is null)
        {
            return;
        }

        CancellationTokenSource reading = new();
        bool goesOn = await OnUiAsync(() =>
        {
            if (_moves != moves || _subscription is null)
            {
                return false;
            }

            // Reading drops the one before it.
            Say(null);
            CloseImport();
            _reading = reading;
            return true;
        }).ConfigureAwait(false);
        if (goesOn)
        {
            await Closing.ConfigureAwait(false);
            ConnectionImportRead read = await ReadImportAsync(import, path, reading.Token).ConfigureAwait(false);
            await OnUiAsync(() =>
            {
                TakeImport(read, moves);
                return true;
            }).ConfigureAwait(false);
        }
    });

    private static Task<ConnectionImportRead> ReadImportAsync(IConnectionImport import, string path, CancellationToken cancellationToken) => Task.Run(async () =>
    {
        try
        {
            return await import.ReadAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The user went elsewhere: nobody waits for it.
            return new ConnectionImportRead(null);
        }
#pragma warning disable CA1031 // The page says that it couldn't be done; nothing of the file is shown.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            Subscription.Faulted?.Invoke(exception);
            return new ConnectionImportRead(null, ConnectionSentences.NotDone);
        }
    });

    private void TakeImport(ConnectionImportRead read, int moves)
    {
        _reading = _moves == moves ? null : _reading;
        if (_moves != moves || _subscription is null)
        {
            // The user went elsewhere meanwhile.
            if (read.Import is { } unseen)
            {
                Drop(unseen.Id, Task.CompletedTask);
            }

            return;
        }

        if (read.Import is not { } import)
        {
            Say(ConnectionSentences.NotImported(read.Reason ?? ConnectionSentences.NotDone, read.Line));
            return;
        }

        Moved();
        LeaveAdd();
        Detail?.Leave();
        Import = new ConnectionImportViewModel(this, import);
        _importEscape = _services.Keyboard.Register(EscapeChord, () =>
        {
            CancelImport();
            return true;
        });
        MarkSelection();
        Announce(import.AgentsCanWrite ? ConnectionSentences.ImportByAgents : ConnectionSentences.ServersListed(import.Rows.Count));
        AskFocus(ConnectionsFocus.ImportList);
    }

    /// <summary>The list goes, and the engine drops what it read: once nothing of it is being added any more.</summary>
    private void CloseImport()
    {
        _reading?.Cancel();
        _reading = null;
        _importEscape?.Dispose();
        _importEscape = null;
        if (Import is { } open)
        {
            open.Leave();
            Import = null;
            Drop(open.Id, open.Adding);
            MarkSelection();
        }
    }

    private void Drop(string id, Task after)
    {
        IConnectionImport import = _services.Import!;
        Task before = Closing;
        Closing = Task.Run(async () =>
        {
            await before.ConfigureAwait(false);
            await after.ConfigureAwait(false);
            try
            {
                import.Close(id);
            }
#pragma warning disable CA1031 // Nothing on the page depends on it.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                Subscription.Faulted?.Invoke(exception);
            }
        });
    }

    internal void CancelImport()
    {
        Say(null);
        Moved();
        AskFocus(ConnectionsFocus.ImportButton);
    }

    /// <summary>They are in the file. The page goes to the first, now or when the engine tells of it, if the user is still at the list.</summary>
    internal void Imported(ConnectionImportViewModel list, ConnectionImportResult result, SeenConnection seen)
    {
        bool isStill = IsStill(seen);
        if (isStill && ReferenceEquals(Import, list))
        {
            Moved();
            if (result.Added is [{ } first, ..])
            {
                _wanted = first.Ref;
                if (_state?.Groups[0].Connections.FirstOrDefault(row => row.Ref == first.Ref) is { } there)
                {
                    _wanted = null;
                    Open(there);
                }
            }

            AskFocus(ConnectionsFocus.ImportButton);
        }

        SayOf(result.Change, null);
        if (result.IsDatabaseStopped)
        {
            Say(ConnectionSentences.ImportedWithoutDatabase);
        }
        else if (result.Keychain != SecretStoreProblem.None)
        {
            Say(ConnectionSentences.ImportedWithoutValues);
        }

        (string, IReadOnlyList<string>)[] all = [.. result.Added.Select(added => (added.Ref.Id, added.NeedsValues))];
        (ImportDoneText, ImportDoneName, ImportDoneAfter) = ConnectionSentences.ImportedParts(all);
        _needing = result.Added.FirstOrDefault(added => added.NeedsValues.Count > 0)?.Ref;
        foreach (string name in (string[])[nameof(ImportDoneText), nameof(ImportDoneName), nameof(ImportDoneAfter), nameof(HasNeeding), nameof(OpenNeedingText)])
        {
            OnPropertyChanged(name);
        }

        ImportDone = ConnectionSentences.ImportedText(all);
        Announce(ImportDone);
    }

    /// <summary>The engine has the list no more.</summary>
    internal void ImportGone(ConnectionImportViewModel list, ConnectionChange change)
    {
        if (ReferenceEquals(Import, list))
        {
            Moved();
            AskFocus(ConnectionsFocus.ImportButton);
        }

        Say(change.Reason ?? ConnectionSentences.Of(change));
    }
}
