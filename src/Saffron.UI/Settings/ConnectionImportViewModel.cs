using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.UI.Design;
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

    /// <summary>And fewer servers when they have long commands: the window stands still while it draws, whoever's lines they are.</summary>
    public const int LinesShown = 500;

    private readonly ConnectionsViewModel _page;
    private readonly ConnectionImport _import;
    private readonly Once _add = new();
    private int _most;
    private int _revision;
    private bool _hasLeft;

    internal ConnectionImportViewModel(ConnectionsViewModel page, ConnectionImport import)
    {
        (_page, _import) = (page, import);
        page.PropertyChanged += OnPageChanged;
        _most = Next();
        DrawMore();
    }

    internal string Id => _import.Id;

    internal ConnectionsViewModel Page => _page;

    /// <summary>The heading, with the file's name.</summary>
    public string Title => ConnectionSentences.ImportTitle(_import.FileName);

    public string FileName => _import.FileName;

    public string IntroName => $"{Title}. {(AgentsCanWrite ? ConnectionSentences.ImportByAgents : ConnectionSentences.ImportText)}";

    /// <summary>Said before all else: whoever wrote the file chose what is in it (AC-25).</summary>
    public bool AgentsCanWrite => _import.AgentsCanWrite;

    public ObservableCollection<ConnectionImportRow> Rows { get; } = [];

    /// <summary>How many are drawn once the window has kept up.</summary>
    internal int Count => Math.Min(_most, _import.Rows.Count);

    public bool HasMore => _import.Rows.Count > _most;

    public string MoreText => ConnectionSentences.ShowMoreServers(Next());

    private ConnectionImportRow[] Chosen => [.. Rows.Where(row => row.IsChosen)];

    /// <summary>With how many more there is room for, said before anything is chosen, too (AC-43).</summary>
    public string ChosenText => ConnectionSentences.ChosenOf(Chosen.Length, _import.Rows.Count, _import.Room);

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

    /// <summary>What a mark hides, asked of the engine at the press, and held by the mark until it is hidden again.</summary>
    internal string? Reveal(int row, ImportFormKind form, int hidden) => _page.Services.Import?.Show(Id, row, form, hidden);

    [RelayCommand]
    private void ShowMore()
    {
        int before = Rows.Count;
        _most += Next();
        DrawMore();
        if (!HasMore && Rows.Count > before)
        {
            // Before the button goes, while it still has the keyboard.
            _page.AskFocus(ConnectionsFocus.ImportNew, Rows[before]);
        }

        OnPropertyChanged(nameof(HasMore));
        OnPropertyChanged(nameof(MoreText));
    }

    /// <summary>How many servers the next press draws, or the opening: at least one, while there are any.</summary>
    private int Next()
    {
        int lines = 0;
        return _import.Rows.Skip(_most).Take(RowsShown).TakeWhile((row, at) => (lines += ConnectionImportRow.LinesAtFirst(row)) <= LinesShown || at == 0).Count();
    }

    /// <summary>Which on the list <paramref name="row"/> is, from 1, when it shares its name; null when the name alone tells it from the others.</summary>
    internal int? PlaceOfNamesake(ImportRow row) =>
        _import.Rows.Any(other => other.Row != row.Row && other.Name == row.Name) ? _import.Rows.TakeWhile(other => other.Row != row.Row).Count() + 1 : null;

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

    /// <summary>The same for lines that are long: this many characters, or one line that has more.</summary>
    public const int CharactersShown = 8_000;

    /// <summary>One text of a form that can't be used is drawn no further than this, and says so. One that can be used is whole.</summary>
    public const int RefusedCharacters = 2_000;

    private readonly ConnectionImportViewModel _list;
    private readonly ImportRow _row;
    private readonly Dictionary<(ImportFormKind Form, int Hidden), ConnectionImportMark> _marks = [];
    private readonly List<QuestionLine> _all;
    private int _most;
    private bool _showsRest;

    internal ConnectionImportRow(ConnectionImportViewModel list, ImportRow row)
    {
        (_list, _row) = (list, row);
        SaidAs = list.PlaceOfNamesake(row) is { } place ? $"{row.Name}, number {place.ToString(CultureInfo.InvariantCulture)} on the list" : row.Name;
        Id = row.Id;
        MarksOf(row.AsWritten, ImportFormKind.AsWritten);
        if (row.AsWebServer is { } web)
        {
            MarksOf(web, ImportFormKind.AsWebServer);
        }

        _all = LinesOf();
        _most = Together(0, LinesShown);
        MarkCurrent();
        DrawMore();
    }

    internal int Row => _row.Row;

    /// <summary>As the file calls it.</summary>
    public string Name => _row.Name;

    /// <summary>What the names of its controls call it for a screen reader: with its place on the list when another server there has the same name.</summary>
    internal string SaidAs { get; }

    /// <summary>With its place, as two servers of one file can have the same name.</summary>
    public string DesignId => $"div:import {Row} {Name}";

    /// <summary>What it is to be called here.</summary>
    [ObservableProperty]
    public partial string Id { get; set; }

    internal string Called => Id.AsSpan().Trim().IsEmpty ? Name : Id.Trim();

    public string IdFieldName => $"{ConnectionSentences.IdHere}: {SaidAs}";

    /// <summary>What it runs or reaches, in one form or both, with every text of the file on a line of its own.</summary>
    public ObservableCollection<QuestionLine> Lines { get; } = [];

    /// <summary>Until the rest is drawn: what the keyboard goes to from its button can't take it before.</summary>
    public bool HasMore => _all.Count > _most || (_showsRest && Lines.Count < _all.Count);

    public string RestName => $"{ConnectionSentences.ShowRest}: {SaidAs}";

    /// <summary>What looks like a key in the form that would be added.</summary>
    public ObservableCollection<ConnectionImportMark> Marks { get; } = [];

    /// <summary>How it is reached, as the file has it.</summary>
    public string Transport => _row.AsWritten switch
    {
        { IsSse: true } => "sse",
        { Address: not null } => "http",
        { Command.Count: > 0 } => "stdio",
        _ => string.Empty,
    };

    /// <summary>The other tool's settings that don't count here; empty when there are none.</summary>
    public string LeftOut => _row.LeftOut.Count == 0 ? string.Empty : ConnectionSentences.LeftOutText(_row.LeftOut, _row.MoreLeftOut);

    public bool HasLeftOut => LeftOut.Length > 0;

    public bool HasMarks => Marks.Count > 0;

    public bool HasTwoForms => _row.AsWebServer is not null;

    /// <summary>It is added as the web server its command only reaches (AC-29).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAsCommand), nameof(CommandFormName), nameof(WebFormName))]
    public partial bool IsAsWebServer { get; private set; }

    public bool IsAsCommand => !IsAsWebServer;

    public string CommandFormName => $"{ConnectionSentences.AsCommand}: {SaidAs}" + (IsAsCommand ? ConnectionSentences.Selected : string.Empty);

    public string WebFormName => $"{ConnectionSentences.AsWebServer}: {SaidAs}" + (IsAsWebServer ? ConnectionSentences.Selected : string.Empty);

    private ImportFormKind Kind => IsAsWebServer ? ImportFormKind.AsWebServer : ImportFormKind.AsWritten;

    private ImportForm Form => IsAsWebServer ? _row.AsWebServer! : _row.AsWritten;

    /// <summary>Why the form that is chosen can't be added; empty when it can.</summary>
    public string Refused => Form.Refused is not string why ? string.Empty : HasTwoForms ? $"{why} {ConnectionSentences.OtherFormWorks}" : why;

    public bool IsRefused => Refused.Length > 0;

    /// <summary>For a screen reader: which server it is said of.</summary>
    public string RefusedName => $"{SaidAs}: {Refused}";

    public bool IsUsable => !IsRefused;

    public bool CanChoose => !IsRefused && Lines.Count == _all.Count;

    public double TickOpacity => CanChoose ? 1 : Metrics.Connections.CannotOpacity;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChooseName))]
    public partial bool IsChosen { get; private set; }

    public string ChooseName => $"{ConnectionSentences.AddThis} {SaidAs}, {(IsChosen ? "on" : "off")}";

    /// <summary>A key is in it that hasn't been moved, so it goes into the user's file unless this one isn't added.</summary>
    public bool OffersAsItIs => Marks.Any(mark => !mark.IsMoved);

    /// <summary>One answer for several parts stands under them, and for a single one beside its other answer.</summary>
    public bool OffersAsItIsForAll => OffersAsItIs && Marks.Count > 1;

    /// <summary>The user said so for this one (AC-28).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AsItIsName), nameof(AsItIsButton))]
    public partial bool IsAsItIs { get; private set; }

    public string AsItIsText => IsAsWebServer || _row.AsWritten.Address is not null ? ConnectionSentences.AddressAsItIs : ConnectionSentences.CommandAsItIs;

    public string AsItIsButton => IsAsItIs ? ConnectionSentences.Undo : ConnectionSentences.AddAsItIs;

    public string AsItIsName => ConnectionSentences.UndoOf(IsAsItIs, $"{ConnectionSentences.AddAsItIs}: {SaidAs}");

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
        SayOfMarks();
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
        foreach (string name in (string[])[nameof(Refused), nameof(RefusedName), nameof(IsRefused), nameof(IsUsable), nameof(AsItIsText)])
        {
            OnPropertyChanged(name);
        }

        ChoosableChanged();
        Changed();
    }

    private void ChoosableChanged()
    {
        OnPropertyChanged(nameof(CanChoose));
        OnPropertyChanged(nameof(TickOpacity));
        ChooseCommand.NotifyCanExecuteChanged();
    }

    // --- keys

    // One for each, for as long as the list is open: pressing Show leaves the line, and the keyboard, where they are.
    private void MarksOf(ImportForm form, ImportFormKind kind)
    {
        IEnumerable<ImportText> texts = form.Address is { } address ? [.. form.Command, address] : form.Command;
        foreach (int hidden in texts.SelectMany(text => text.Pieces).Select(piece => piece.Hidden).OfType<int>().Concat(form.Keys.Select(key => key.Hidden)).Distinct())
        {
            ImportKey? key = form.Keys.FirstOrDefault(each => each.Hidden == hidden);
            bool isOneOfMany = key?.Name is not null && form.Keys.Count(each => each.Name == key.Name) > 1;
            _marks.Add((kind, hidden), new ConnectionImportMark(this, kind, hidden, key, canShow: form.Refused is null, isOneOfMany));
        }
    }

    /// <summary>A refused form's marks can't be shown, moved or added.</summary>
    private void MarkCurrent()
    {
        Marks.Clear();
        if (Form.Refused is null)
        {
            foreach (ImportKey key in Form.Keys)
            {
                Marks.Add(_marks[(Kind, key.Hidden)]);
            }
        }

        OnPropertyChanged(nameof(HasMarks));
        SayOfMarks();
    }

    private void SayOfMarks()
    {
        OnPropertyChanged(nameof(OffersAsItIs));
        OnPropertyChanged(nameof(OffersAsItIsForAll));
        foreach (ConnectionImportMark mark in Marks)
        {
            mark.Say();
        }
    }

    /// <summary>What was said of the key that stays was said of another command.</summary>
    internal void Moved()
    {
        IsAsItIs = false;
        SayOfMarks();
        Changed();
    }

    internal string? Reveal(ImportFormKind kind, int hidden) => _list.Reveal(Row, kind, hidden);

    internal void HideAll()
    {
        foreach (ConnectionImportMark mark in _marks.Values)
        {
            mark.Hide();
        }
    }

    // --- lines

    [RelayCommand]
    private void ShowRest()
    {
        if (!_showsRest)
        {
            _showsRest = true;
            _most = int.MaxValue;
            DrawMore();
        }
    }

    /// <summary>How many lines from <paramref name="from"/> on are drawn together: at most <paramref name="lines"/>, and no more characters than the window keeps up with.</summary>
    private int Together(int from, int lines)
    {
        int count = 0;
        int characters = 0;
        while (count < lines && from + count < _all.Count && (count == 0 || characters + _all[from + count].Length <= CharactersShown))
        {
            characters += _all[from + count].Length;
            count++;
        }

        return count;
    }

    /// <summary>About how many lines <paramref name="row"/> has before the user asks for the rest.</summary>
    internal static int LinesAtFirst(ImportRow row)
    {
        static int Of(ImportForm? form) => form is null ? 0 : form.Command.Count + form.Values.Count + 1;
        return Math.Min(LinesShown, Of(row.AsWritten) + Of(row.AsWebServer));
    }

    private void DrawMore()
    {
        foreach (QuestionLine line in _all.Skip(Lines.Count).Take(Math.Min(Together(Lines.Count, LinesAtOnce), _most - Lines.Count)).ToArray())
        {
            Lines.Add(line);
        }

        if (Lines.Count < Math.Min(_most, _all.Count))
        {
            _list.Later(DrawMore);
        }
        else
        {
            ChoosableChanged();
            if (_showsRest)
            {
                _list.Page.AskFocus(ConnectionsFocus.ImportRest, this);
            }
        }

        OnPropertyChanged(nameof(HasMore));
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

        return [.. lines.Select((line, at) => line.Below(at == 0 ? null : lines[at - 1]))];
    }

    private IEnumerable<QuestionLine> LinesOf(ImportForm form, ImportFormKind kind)
    {
        bool isCut = form.Refused is not null;
        for (int at = 0; at < form.Command.Count; at++)
        {
            yield return Word(ConnectionQuestionLines.LabelOf(at), form.Command[at], kind, isCut);
        }

        if (form.Command.Count > 0 && form.Refused is null)
        {
            foreach (QuestionLine line in ConnectionQuestionLines.OfTheCode(form.Code ?? new ConnectionCode(), ConnectionSentences.ImportFetchesThis, ConnectionSentences.ImportFetchesUnknown, ConnectionSentences.ImportFixedVersion))
            {
                yield return line;
            }
        }

        if (form.Address is { } address)
        {
            yield return Word(ConnectionSentences.AddressLabel, address, kind, isCut);
        }

        if (form.Host is { } host)
        {
            yield return Word(ConnectionSentences.SiteLabel, host.Host, isCut);
            if (host.ReadableHost is string readable)
            {
                yield return Word(ConnectionSentences.ReadsAsLabel, readable, isCut);
            }

            if (host.IsThisComputer)
            {
                yield return new QuestionLine(QuestionLineKind.Warning, ConnectionSentences.OnThisComputer);
            }
        }

        foreach (ImportValue value in form.Values)
        {
            yield return Word(form.Address is null ? ConnectionSentences.ValueLabel : ConnectionSentences.KeyLabel, value.Name, isCut) with
            {
                Beside = value.Source switch
                {
                    ImportValueSource.File => ConnectionSentences.FromTheFile,
                    ImportValueSource.Missing => ConnectionSentences.NeededStill,
                    _ => ConnectionSentences.UnusableValue,
                },
            };
            foreach (string from in value.FilledFrom)
            {
                yield return Word(ConnectionSentences.FilledFromLabel, from, isCut) with { Beside = ConnectionSentences.SentInThisHeader };
            }
        }

        if (form.MoreValues > 0)
        {
            yield return new QuestionLine(QuestionLineKind.Note, ConnectionSentences.MoreValues(form.MoreValues));
        }
    }

    private QuestionLine Word(string label, ImportText text, ImportFormKind kind, bool isCut)
    {
        if (text.Pieces.All(piece => piece.Hidden is null))
        {
            return Word(label, string.Concat(text.Pieces.Select(piece => piece.Text)), isCut);
        }

        // Each on a line of its own: a mark is a part of the page, and no text of the file can look like one (AC-36).
        ImportLinePart[] parts = [.. text.Pieces.Where(piece => piece.Hidden is not null || piece.Text.Length > 0).Select(piece => piece.Hidden is int hidden ? new ImportLinePart(null, _marks[(kind, hidden)]) : new ImportLinePart(Cut(piece.Text, isCut), null))];
        return new QuestionLine(QuestionLineKind.Marked, string.Empty) { Label = label, Parts = parts, Beside = CutTag(text.Pieces.Max(piece => piece.Text.Length), isCut) };
    }

    private static QuestionLine Word(string label, string text, bool isCut) => new(QuestionLineKind.Word, text.Length > 0 ? Cut(text, isCut) : ConnectionSentences.EmptyArgument)
    {
        Label = label,
        IsEmpty = text.Length == 0,
        Beside = CutTag(text.Length, isCut),
    };

    // Never within a character of two halves.
    private static string Cut(string text, bool isCut) => !isCut || text.Length <= RefusedCharacters ? text : text[..(char.IsHighSurrogate(text[RefusedCharacters - 1]) ? RefusedCharacters - 1 : RefusedCharacters)];

    private static string CutTag(int length, bool isCut) => isCut && length > RefusedCharacters ? ConnectionSentences.CutAfter(RefusedCharacters) : string.Empty;
}

/// <summary>A piece of a text of the file as it is, or a mark in place of one.</summary>
public sealed record ImportLinePart(string? Text, ConnectionImportMark? Mark)
{
    public bool IsText => Mark is null;

    public bool IsMark => Mark is not null;

    internal int Length => Text?.Length ?? 0;
}

/// <summary>What can have a key in it, in a command or an address: hidden, until the user presses to see it.</summary>
public sealed partial class ConnectionImportMark : ObservableObject
{
    private readonly ConnectionImportRow _row;
    private readonly ImportFormKind _form;
    private readonly ImportKey? _key;
    private readonly bool _isOneOfMany;

    /// <param name="canShow">False in a form that can't be used: what is hidden there is never shown.</param>
    /// <param name="isOneOfMany">Another has the same name.</param>
    internal ConnectionImportMark(ConnectionImportRow row, ImportFormKind form, int hidden, ImportKey? key, bool canShow, bool isOneOfMany) =>
        (_row, _form, Hidden, _key, CanShow, _isOneOfMany) = (row, form, hidden, key, canShow, isOneOfMany);

    internal int Hidden { get; }

    /// <summary>The server it is in.</summary>
    public ConnectionImportRow Server => _row;

    /// <summary>What it stands beside, and what the user said of it. It can cover more than the key.</summary>
    public string Text => IsMoved ? ConnectionSentences.GoesToKeychain(Name) : _row.IsAsItIs ? ConnectionSentences.StaysAsItIs(Name) : ConnectionSentences.CanHaveAKey(Name);

    /// <summary>The one answer that is for the whole server, where this is the only thing hidden in it.</summary>
    public bool OffersAsItIs => _row.Marks.Count == 1 && !IsMoved;

    public bool HasButtons => CanMove || OffersAsItIs;

    internal void Say()
    {
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(OffersAsItIs));
        OnPropertyChanged(nameof(HasButtons));
    }

    // A line for a shell can leave a quote at it.
    private string? Name => _key?.Name?.Trim('\'', '"');

    public bool CanShow { get; }

    /// <summary>What it hides, while the user looks at it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown), nameof(IsHidden), nameof(ShowText), nameof(ShowName))]
    public partial string? Revealed { get; private set; }

    public bool IsShown => Revealed is not null;

    public bool IsHidden => Revealed is null;

    public string ShowText => IsShown ? ConnectionSentences.HideIt : ConnectionSentences.ShowIt;

    private string Mark => string.Create(System.Globalization.CultureInfo.CurrentCulture, $"mark {Hidden + 1}");

    private string Place => (Name is not string name ? Mark : _isOneOfMany ? $"{name}, {Mark}" : name)
        + (_form == ImportFormKind.AsWebServer && _row.HasTwoForms ? $", {ConnectionSentences.AsWebServer.ToLowerInvariant()}," : string.Empty);

    public string ShowName => $"{(IsShown ? "Hide what is shown" : "Show what is hidden")} in {Place} of {_row.SaidAs}";

    /// <summary>It can go to the keychain, under its name (AC-28). Offered before the other way.</summary>
    public bool CanMove => _key is { CanMove: true };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MoveName), nameof(MoveText))]
    public partial bool IsMoved { get; private set; }

    public string MoveText => IsMoved ? ConnectionSentences.Undo : ConnectionSentences.KeepInKeychain;

    public string MoveName => ConnectionSentences.UndoOf(IsMoved, $"{ConnectionSentences.KeepInKeychain}: {Place} of {_row.SaidAs}");

    /// <summary>What stays in the command without it.</summary>
    public string Note => _key?.OptionBefore is string option ? ConnectionSentences.OptionStays(option) : string.Empty;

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
    private void Toggle() => Revealed = IsShown || !CanShow ? null : _row.Reveal(_form, Hidden);

    internal void Hide() => Revealed = null;
}
