using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Settings;

/// <summary>
/// Import a config on the page (feature 0042, AC-24 to AC-32): the servers in the file the user picked, none of them chosen. A key is only ever named or marked,
/// until the user presses to see it; what is chosen is added at once or not at all, and nothing is started or contacted.
/// </summary>
public sealed partial class ConnectionImportViewModel : ObservableObject
{
    /// <summary>How many servers are drawn before the user asks for more, and how many of them at a time.</summary>
    public const int RowsShown = 50;
    private const int RowsAtOnce = 5;

    private readonly ConnectionsViewModel _page;
    private readonly ConnectionImport _import;
    private readonly Once _add = new();
    private int _most = RowsShown;
    private int _revision;
    private bool _hasLeft;

    internal ConnectionImportViewModel(ConnectionsViewModel page, ConnectionImport import)
    {
        (_page, _import) = (page, import);
        page.PropertyChanged += OnPageChanged;
        DrawMore();
    }

    internal string Id => _import.Id;

    internal ConnectionsViewModel Page => _page;

    /// <summary>The heading, with the file's name.</summary>
    public string Title => ConnectionSentences.ImportTitle(_import.FileName);

    public string IntroName => $"{Title}. {(AgentsCanWrite ? ConnectionSentences.ImportByAgents : ConnectionSentences.ImportText)}";

    /// <summary>Said before all else: whoever wrote the file chose what is in it (AC-25).</summary>
    public bool AgentsCanWrite => _import.AgentsCanWrite;

    public ObservableCollection<ConnectionImportRow> Rows { get; } = [];

    /// <summary>How many are drawn once the window has kept up.</summary>
    internal int Count => Math.Min(_most, _import.Rows.Count);

    public bool HasMore => _import.Rows.Count > _most;

    public string MoreText => ConnectionSentences.ShowMoreServers(Math.Min(_import.Rows.Count - Count, RowsShown));

    private ConnectionImportRow[] Chosen => [.. Rows.Where(row => row.IsChosen)];

    public string ChosenText => ConnectionSentences.ChosenOf(Chosen.Length);

    public string AddText => ConnectionSentences.AddChosen(Chosen.Length);

    /// <summary>More are chosen than the user's file has room for (AC-30).</summary>
    public bool HasTooMany => Chosen.Length > _import.Room;

    public string RoomText => HasTooMany ? ConnectionSentences.RoomFor(_import.Room, Chosen.Length) : string.Empty;

    private bool CanAdd => _page.CanChange && Chosen.Length > 0;

    /// <summary>Done when nothing is being added.</summary>
    internal Task Adding { get; private set; } = Task.CompletedTask;

    private void OnPageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs changed)
    {
        if (changed.PropertyName == nameof(ConnectionsViewModel.CanChange))
        {
            AddCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>Another choice than the one the last press was about.</summary>
    internal void Changed()
    {
        _revision++;
        OnPropertyChanged(nameof(ChosenText));
        OnPropertyChanged(nameof(AddText));
        OnPropertyChanged(nameof(HasTooMany));
        OnPropertyChanged(nameof(RoomText));
        AddCommand.NotifyCanExecuteChanged();
    }

    /// <summary>What a mark hides, asked of the engine at the press; nothing of it is kept here but in the line it is drawn in.</summary>
    internal string? Reveal(int row, ImportFormKind form, int hidden) => _page.Services.Import?.Show(Id, row, form, hidden);

    [RelayCommand]
    private void ShowMore()
    {
        _most += RowsShown;
        DrawMore();
        OnPropertyChanged(nameof(HasMore));
        OnPropertyChanged(nameof(MoreText));
    }

    /// <summary>The next servers now, and the rest a few at a time with the window drawn in between.</summary>
    private void DrawMore()
    {
        foreach (ImportRow row in _import.Rows.Skip(Rows.Count).Take(Math.Min(RowsAtOnce, Count - Rows.Count)).ToArray())
        {
            Rows.Add(new ConnectionImportRow(this, row));
        }

        if (Rows.Count < Count)
        {
            Later(DrawMore);
        }
    }

    /// <summary>After the window was drawn. From another thread: a post from the UI thread's own runs at once there.</summary>
    internal void Later(Action draw)
    {
        IUiDispatcher ui = _page.Services.Ui;
        _ = Task.Run(() => ui.Post(() =>
        {
            if (!_hasLeft)
            {
                draw();
            }
        }));
    }

    [RelayCommand]
    private void Cancel() => _page.CancelImport();

    [RelayCommand(CanExecute = nameof(CanAdd), AllowConcurrentExecutions = true)]
    private Task AddAsync() => IsReady() ? _add.Run(HandOverAsync, _revision) : Task.CompletedTask;

    /// <summary>Whether what is chosen can be handed over; when not, says why at the row and takes the keyboard there. Nothing is written until all of it can.</summary>
    private bool IsReady()
    {
        if (HasTooMany)
        {
            _page.Say(RoomText);
            return false;
        }

        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (ConnectionImportRow row in Chosen)
        {
            string id = row.Id.Trim();
            string? why = id.Length == 0 ? ConnectionSentences.NameMissing : !ids.Add(id) ? ConnectionSentences.TwoOfOneId : row.HasUndecided ? ConnectionSentences.KeyToDecide : null;
            if (why is not null)
            {
                Refuse(row, why, $"{row.Called}: {why}");
                return false;
            }
        }

        return true;
    }

    private void Refuse(ConnectionImportRow row, string why, string said)
    {
        row.Refuse(why);
        _page.Say(said);
        _page.AskFocus(ConnectionsFocus.ImportRow, row);
    }

    private Task HandOverAsync()
    {
        IConnectionImport import = _page.Services.Import!;
        ConnectionImportRow[] chosen = Chosen;
        ImportChoice[] choices = [.. chosen.Select(row => row.Choice)];
        SeenConnection seen = _page.See();
        ConnectionImportResult? result = null;
        return Adding = _page.ChangeAsync(
            seen,
            async (_, version) =>
            {
                result = await import.AddAsync(Id, version, choices, CancellationToken.None).ConfigureAwait(false);
                return result.Change;
            },
            change =>
            {
                if (change.IsWritten && result is not null)
                {
                    _page.Imported(this, result, seen);
                }
                else if (change.Outcome == ConnectionChangeOutcome.Gone)
                {
                    _page.ImportGone(this, change);
                }
                else if (!_hasLeft && result?.Row is int at && chosen.FirstOrDefault(row => row.Row == at) is { } stopped)
                {
                    string why = ConnectionSentences.Of(change);
                    Refuse(stopped, why, $"{stopped.Called}: {why} {ConnectionSentences.NothingAdded}");
                }
                else
                {
                    _page.SayOf(change, null, ConnectionSentences.NothingAdded);
                }
            },
            quiet: true);
    }

    /// <summary>The list goes: what a mark showed goes with it.</summary>
    internal void Leave()
    {
        _hasLeft = true;
        _page.PropertyChanged -= OnPageChanged;
        foreach (ConnectionImportRow row in Rows)
        {
            row.HideAll();
        }
    }
}

/// <summary>One server of the picked file: what it runs or reaches, whole, and what the user says of it.</summary>
public sealed partial class ConnectionImportRow : ObservableObject
{
    /// <summary>How many lines are drawn before the user asks for the rest. Only what is on the page whole can be chosen.</summary>
    public const int LinesShown = 60;
    private const int LinesAtOnce = 20;

    private readonly ConnectionImportViewModel _list;
    private readonly ImportRow _row;
    private readonly HashSet<(ImportFormKind Form, int Hidden)> _shown = [];
    private int _most = LinesShown;
    private readonly int _count;

    internal ConnectionImportRow(ConnectionImportViewModel list, ImportRow row)
    {
        (_list, _row) = (list, row);
        Id = row.Id;
        _count = LinesOf().Count;
        MarkCurrent();
        DrawMore();
    }

    internal int Row => _row.Row;

    /// <summary>As the file calls it.</summary>
    public string Name => _row.Name;

    public string DesignId => $"div:import {Name}";

    /// <summary>What it is to be called here.</summary>
    [ObservableProperty]
    public partial string Id { get; set; }

    internal string Called => Id.AsSpan().Trim().IsEmpty ? Name : Id.Trim();

    public string IdFieldName => $"{ConnectionSentences.IdHere}: {Name}";

    /// <summary>What it runs or reaches, in one form or both, with every text of the file on a line of its own.</summary>
    public ObservableCollection<QuestionLine> Lines { get; } = [];

    public bool HasMore => _count > _most;

    public string RestName => $"{ConnectionSentences.ShowRest}: {Name}";

    /// <summary>What looks like a key in the form that would be added.</summary>
    public ObservableCollection<ConnectionImportMark> Marks { get; } = [];

    public bool HasMarks => Marks.Count > 0;

    public bool HasTwoForms => _row.AsWebServer is not null;

    /// <summary>It is added as the web server its command only reaches (AC-29).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAsCommand), nameof(CommandFormName), nameof(WebFormName))]
    public partial bool IsAsWebServer { get; private set; }

    public bool IsAsCommand => !IsAsWebServer;

    public string CommandFormName => $"{ConnectionSentences.AsCommand}: {Name}" + (IsAsCommand ? ConnectionSentences.Selected : string.Empty);

    public string WebFormName => $"{ConnectionSentences.AsWebServer}: {Name}" + (IsAsWebServer ? ConnectionSentences.Selected : string.Empty);

    private ImportFormKind Kind => IsAsWebServer ? ImportFormKind.AsWebServer : ImportFormKind.AsWritten;

    private ImportForm Form => IsAsWebServer ? _row.AsWebServer! : _row.AsWritten;

    /// <summary>Why the form that is chosen can't be added; empty when it can.</summary>
    public string Refused => Form.Refused is not string why ? string.Empty : HasTwoForms ? $"{why} {ConnectionSentences.OtherFormWorks}" : why;

    public bool IsRefused => Refused.Length > 0;

    public bool IsUsable => !IsRefused;

    public bool CanChoose => !IsRefused && Lines.Count == _count;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChooseName))]
    public partial bool IsChosen { get; private set; }

    public string ChooseName => $"{ConnectionSentences.AddThis} {Name}, {(IsChosen ? "on" : "off")}";

    /// <summary>A key is in it that hasn't been moved, so it goes into the user's file unless this one isn't added.</summary>
    public bool OffersAsItIs => Marks.Any(mark => !mark.IsMoved);

    /// <summary>The user said so for this one (AC-28).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AsItIsName))]
    public partial bool IsAsItIs { get; private set; }

    public string AsItIsText => IsAsWebServer || _row.AsWritten.Address is not null ? ConnectionSentences.AddressAsItIs : ConnectionSentences.CommandAsItIs;

    public string AsItIsName => $"{ConnectionSentences.AddAsItIs}: {Name}, {(IsAsItIs ? "on" : "off")}";

    internal bool HasUndecided => OffersAsItIs && !IsAsItIs;

    /// <summary>Why it wasn't added; empty when there is nothing to say.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; private set; } = string.Empty;

    public bool HasProblem => Problem.Length > 0;

    internal ImportChoice Choice => new(Row, Id.Trim(), Kind) { Move = [.. Marks.Where(mark => mark.IsMoved).Select(mark => mark.Hidden)], AsItIs = OffersAsItIs && IsAsItIs };

    partial void OnIdChanged(string value) => Changed();

    internal void Refuse(string why) => Problem = why;

    private void Changed()
    {
        Problem = string.Empty;
        _list.Changed();
    }

    [RelayCommand(CanExecute = nameof(CanChoose))]
    private void Choose()
    {
        if (CanChoose)
        {
            IsChosen = !IsChosen;
            Changed();
        }
    }

    [RelayCommand]
    private void AsItIs()
    {
        IsAsItIs = !IsAsItIs;
        Changed();
    }

    [RelayCommand]
    private void UseCommand() => Use(web: false);

    [RelayCommand]
    private void UseWebServer() => Use(web: true);

    private void Use(bool web)
    {
        if (IsAsWebServer == web || (web && !HasTwoForms))
        {
            return;
        }

        HideAll();
        IsAsWebServer = web;

        // It was said of the other form.
        IsAsItIs = false;
        IsChosen &= !IsRefused;
        MarkCurrent();
        foreach (string name in (string[])[nameof(Refused), nameof(IsRefused), nameof(IsUsable), nameof(AsItIsText)])
        {
            OnPropertyChanged(name);
        }

        ChoosableChanged();
        Changed();
    }

    private void ChoosableChanged()
    {
        OnPropertyChanged(nameof(CanChoose));
        ChooseCommand.NotifyCanExecuteChanged();
    }

    // --- keys

    /// <summary>A refused form's marks can't be shown, moved or added.</summary>
    private void MarkCurrent()
    {
        Marks.Clear();
        if (Form.Refused is null)
        {
            foreach (ImportKey key in Form.Keys)
            {
                Marks.Add(new ConnectionImportMark(this, key));
            }
        }

        OnPropertyChanged(nameof(HasMarks));
        OnPropertyChanged(nameof(OffersAsItIs));
    }

    internal void Moved()
    {
        OnPropertyChanged(nameof(OffersAsItIs));
        Changed();
    }

    internal bool IsShown(int hidden) => _shown.Contains((Kind, hidden));

    internal void Toggle(int hidden)
    {
        if (!_shown.Remove((Kind, hidden)))
        {
            _shown.Add((Kind, hidden));
        }

        Redraw();
    }

    internal void HideAll()
    {
        if (_shown.Count > 0)
        {
            _shown.Clear();
            Redraw();
            foreach (ConnectionImportMark mark in Marks)
            {
                mark.Changed();
            }
        }
    }

    // --- lines

    [RelayCommand]
    private void ShowRest()
    {
        _most = int.MaxValue;
        DrawMore();
    }

    private void DrawMore()
    {
        List<QuestionLine> all = LinesOf();
        foreach (QuestionLine line in all.Skip(Lines.Count).Take(Math.Min(LinesAtOnce, Math.Min(_most, all.Count) - Lines.Count)).ToArray())
        {
            Lines.Add(line);
        }

        OnPropertyChanged(nameof(HasMore));
        if (Lines.Count < Math.Min(_most, all.Count))
        {
            _list.Later(DrawMore);
        }
        else
        {
            ChoosableChanged();
        }
    }

    /// <summary>Only the lines that say something else now.</summary>
    private void Redraw()
    {
        List<QuestionLine> all = LinesOf();
        for (int at = 0; at < Lines.Count; at++)
        {
            if (Lines[at] != all[at])
            {
                Lines[at] = all[at];
            }
        }
    }

    private List<QuestionLine> LinesOf()
    {
        List<QuestionLine> lines = [];
        if (HasTwoForms)
        {
            lines.Add(new QuestionLine(QuestionLineKind.Heading, ConnectionSentences.AsCommand));
        }

        lines.AddRange(LinesOf(_row.AsWritten, ImportFormKind.AsWritten));
        if (_row.AsWebServer is { } web)
        {
            lines.Add(new QuestionLine(QuestionLineKind.Heading, ConnectionSentences.AsWebServer));
            lines.AddRange(LinesOf(web, ImportFormKind.AsWebServer));
        }

        if (_row.LeftOut.Count > 0)
        {
            lines.Add(new QuestionLine(QuestionLineKind.Note, ConnectionSentences.LeftOutText(_row.LeftOut)));
        }

        return lines;
    }

    private IEnumerable<QuestionLine> LinesOf(ImportForm form, ImportFormKind kind)
    {
        for (int at = 0; at < form.Command.Count; at++)
        {
            string text = TextOf(form.Command[at], kind);
            yield return new QuestionLine(QuestionLineKind.Word, text.Length > 0 ? text : ConnectionSentences.EmptyArgument) { Label = ConnectionQuestionLines.LabelOf(at), IsEmpty = text.Length == 0 };
        }

        if (form.Address is { } address)
        {
            yield return new QuestionLine(QuestionLineKind.Word, TextOf(address, kind)) { Label = ConnectionSentences.AddressLabel };
        }

        if (form.Host is { } host)
        {
            yield return new QuestionLine(QuestionLineKind.Word, host.Host) { Label = ConnectionSentences.SiteLabel };
            if (host.ReadableHost is string readable)
            {
                yield return new QuestionLine(QuestionLineKind.Word, readable) { Label = ConnectionSentences.ReadsAsLabel };
            }

            if (host.IsThisComputer)
            {
                yield return new QuestionLine(QuestionLineKind.Warning, ConnectionSentences.OnThisComputer);
            }
        }

        foreach (ImportValue value in form.Values)
        {
            yield return new QuestionLine(QuestionLineKind.Word, value.Name)
            {
                Label = form.Address is null ? ConnectionSentences.ValueLabel : ConnectionSentences.HeaderLabel,
                Tag = value.Source switch
                {
                    ImportValueSource.File => ConnectionSentences.FromTheFile,
                    ImportValueSource.Missing => ConnectionSentences.NeededStill,
                    _ => ConnectionSentences.UnusableValue,
                },
            };
        }
    }

    private string TextOf(ImportText text, ImportFormKind kind) =>
        string.Concat(text.Pieces.Select(piece => piece.Hidden is not int hidden ? piece.Text : _shown.Contains((kind, hidden)) && _list.Reveal(Row, kind, hidden) is string shown ? shown : ConnectionSentences.HiddenMark));
}

/// <summary>What looks like a key in a command or an address: hidden, until the user presses to see it.</summary>
public sealed partial class ConnectionImportMark : ObservableObject
{
    private readonly ConnectionImportRow _row;
    private readonly ImportKey _key;

    internal ConnectionImportMark(ConnectionImportRow row, ImportKey key) => (_row, _key) = (row, key);

    internal int Hidden => _key.Hidden;

    /// <summary>What it stands beside; without a name, that there is one.</summary>
    public string Text => ConnectionSentences.LooksLikeAKey(_key.Name);

    private bool IsShown => _row.IsShown(Hidden);

    public string ShowText => IsShown ? ConnectionSentences.HideIt : ConnectionSentences.ShowIt;

    private string Place => _key.Name ?? string.Create(System.Globalization.CultureInfo.CurrentCulture, $"mark {Hidden + 1}");

    public string ShowName => $"{(IsShown ? "Hide what is shown" : "Show what is hidden")} in {Place} of {_row.Name}";

    /// <summary>It can go to the keychain, under its name (AC-28). Offered before the other way.</summary>
    public bool CanMove => _key.CanMove;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MoveName))]
    public partial bool IsMoved { get; private set; }

    public string MoveName => $"{ConnectionSentences.KeepInKeychain}: {Place} of {_row.Name}, {(IsMoved ? "on" : "off")}";

    /// <summary>What stays in the command without it.</summary>
    public string Note => _key.OptionBefore is string option ? ConnectionSentences.OptionStays(option) : string.Empty;

    public bool HasNote => Note.Length > 0;

    [RelayCommand]
    private void Move()
    {
        if (CanMove)
        {
            IsMoved = !IsMoved;
            _row.Moved();
        }
    }

    [RelayCommand]
    private void Toggle()
    {
        _row.Toggle(Hidden);
        Changed();
    }

    internal void Changed()
    {
        OnPropertyChanged(nameof(ShowText));
        OnPropertyChanged(nameof(ShowName));
    }
}
