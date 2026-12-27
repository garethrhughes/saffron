using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Connections;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Settings;

/// <summary>
/// Command and Arguments as the user types them, in the Add form and on a connection's page (issue #86, AC-31 to AC-43, AC-56 to AC-58). A whole command line
/// in Command is offered as its parts, and a setting <c>NAME=value</c> in either is taken out of the plain text at once and offered to the keychain. Nothing of
/// it is decided here, and nothing is written, until the user has answered.
/// </summary>
public sealed partial class ConnectionCommandForm : ObservableObject
{
    private readonly ConnectionsViewModel _page;
    private readonly Func<ConnectionRow?> _row;

    /// <summary>The arguments the user left as they are, by their text: not asked about again while they stand there.</summary>
    private readonly HashSet<string> _left = new(StringComparer.Ordinal);

    // Command, as a line that was understood; the text it was typed as; and one that is a single program, or isn't understood.
    private HeldText? _line;
    private string _typedLine = string.Empty;
    private readonly HashSet<ConnectionFormValue> _keptOfLine = [];
    private string? _program;
    private string? _refused;

    private HeldText? _lines;

    // While the engine is asked for the program: what Command holds, which look it is, and its answer.
    private string? _lookedFor;
    private int _look;
    private Task _looking = Task.CompletedTask;

    private bool _isSetting;

    // The fields are still to be looked at. Any look does that, and what is posted for it then does nothing: the text can be another by that time.
    private bool _isDue;
    private int _added;

    /// <param name="row">The connection as its file has it, whose own arguments aren't asked about; null in the Add form.</param>
    /// <param name="submit">What Enter does in a field.</param>
    internal ConnectionCommandForm(ConnectionsViewModel page, Func<ConnectionRow?> row, ICommand submit)
    {
        _page = page;
        _row = row;
        SubmitCommand = submit;
        Offers.CollectionChanged += (_, _) => ShowOffers();
    }

    /// <summary>The page this is on.</summary>
    public ConnectionsViewModel Page => _page;

    [ObservableProperty]
    public partial string Command { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Arguments { get; set; } = string.Empty;

    public ICommand SubmitCommand { get; }

    /// <summary>The settings that wait for an answer.</summary>
    public ObservableCollection<ConnectionSettingOffer> Offers { get; } = [];

    /// <summary>Those of the line in Command, or of one that stood there: under that field, in the box with its parts (DQ-345).</summary>
    public ObservableCollection<ConnectionSettingOffer> LineOffers { get; } = [];

    /// <summary>Those among the arguments, under theirs (DQ-347).</summary>
    public ObservableCollection<ConnectionSettingOffer> ArgumentOffers { get; } = [];

    public bool HasArgumentOffers => ArgumentOffers.Count > 0;

    public bool HasLineOffers => LineOffers.Count > 0;

    public bool HasValueRows => Values.Count > 0;

    /// <summary>There is a line to split, or something of one still waits.</summary>
    public bool ShowsLine => HasLine || LineOffers.Count > 0;

    /// <summary>There is something to say of what Command holds.</summary>
    public bool HasLineOrProblem => ShowsLine || HasLineProblem;

    /// <summary>Why the line can't be split yet; empty when it can.</summary>
    public string SplitWaitsFor => HasLine && Offers.FirstOrDefault(IsInLine) is { } first ? ConnectionSentences.ChooseBefore(first.Name) : string.Empty;

    public bool SplitWaits => SplitWaitsFor.Length > 0;

    /// <summary>The offers, each beside the field it came from; those that stay keep their rows.</summary>
    private void ShowOffers()
    {
        Keep(LineOffers, fromLine: true);
        Keep(ArgumentOffers, fromLine: false);

        void Keep(ObservableCollection<ConnectionSettingOffer> shown, bool fromLine)
        {
            ConnectionSettingOffer[] now = [.. Offers.Where(offer => offer.IsFromLine == fromLine)];
            foreach (ConnectionSettingOffer gone in shown.Except(now).ToArray())
            {
                shown.Remove(gone);
            }

            foreach ((int at, ConnectionSettingOffer offer) in now.Index())
            {
                if (at >= shown.Count || shown[at] != offer)
                {
                    shown.Insert(at, offer);
                }

                offer.IsFirst = at == 0;
            }
        }
    }

    /// <summary>The values that go to the keychain with the command.</summary>
    public ObservableCollection<ConnectionFormValue> Values { get; } = [];

    /// <summary>The parts of the line in Command; empty when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLine), nameof(ShowsLine), nameof(HasLineOrProblem), nameof(CanSplit), nameof(CanPutBack), nameof(SplitWaitsFor), nameof(SplitWaits))]
    public partial IReadOnlyList<QuestionLine> LineParts { get; private set; } = [];

    /// <summary>Command holds a line, and not the program alone.</summary>
    public bool HasLine => LineParts.Count > 0;

    /// <summary>Every setting of the line has its answer.</summary>
    public bool CanSplit => HasLine && !Offers.Any(IsInLine);

    private bool IsInLine(ConnectionSettingOffer offer) => _line?.Pieces.Any(piece => piece.Offer == offer) == true;

    /// <summary>Something of the line was taken out, and can stand there again.</summary>
    public bool CanPutBack => HasLine && !string.Equals(_typedLine, Command, StringComparison.Ordinal);

    /// <summary>Why the line in Command can't be split, with the sign; empty when there is nothing to say.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLineProblem), nameof(HasLineOrProblem), nameof(LineProblemWords))]
    public partial string LineProblem { get; private set; } = string.Empty;

    /// <summary>The sign at the end of <see cref="LineProblem"/>, which is drawn as one; empty when it is about none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LineProblemWords))]
    public partial string LineProblemSign { get; private set; } = string.Empty;

    public string LineProblemWords => LineProblem[..^LineProblemSign.Length];

    public bool HasLineProblem => LineProblem.Length > 0;

    /// <summary>Values were emptied as the form was left, and their names are here still.</summary>
    [ObservableProperty]
    public partial bool WasEmptied { get; private set; }

    /// <summary>Something here is, or may become, a value: what one can reach is said over it (AC-43).</summary>
    public bool HasValues => Offers.Count > 0 || Values.Count > 0;

    public string Reach { get; } = ConnectionWords.ValueReach;

    public IReadOnlyList<string> ReachPoints { get; } = ConnectionSentences.Points(ConnectionWords.ValueReach);

    public bool CanAddValue => Values.Count < ConnectionValueNames.MostOfAConnection;

    /// <summary>Goes up with every change of anything here. It stands for what is in the form where that itself must not be kept.</summary>
    internal int Revision { get; private set; }

    /// <summary>There is more here than the two fields say.</summary>
    public bool HasMore => HasValues || HasLine || HasLineProblem;

    internal void Changed()
    {
        Revision++;
        OnPropertyChanged(nameof(HasMore));
    }

    partial void OnCommandChanged(string oldValue, string newValue)
    {
        if (!_isSetting)
        {
            // Another text than the one that was offered: the offer isn't about it.
            if (HasLine || HasLineProblem)
            {
                LetLineGo();
            }

            if (newValue.Length == 0)
            {
                // Emptied by hand, with what was taken out of it still to be answered; or the field tells of a paste over all of it, whose text comes at once.
                _isPassing = true;
                Later(() => _isPassing = false);
            }
            else if (_isPassing || (oldValue?.Length > 0 && oldValue[0] != newValue[0] && oldValue[^1] != newValue[^1]))
            {
                // Nothing of the line is there any more, so what was taken out of it isn't either.
                _isPassing = false;
                ConnectionSettingOffer[] gone = [.. Offers.Where(offer => offer.IsFromLine)];
                Drop(gone);
                if (gone.Length > 0)
                {
                    _page.Announce(ConnectionSentences.SettingsWentWithLine);
                }
            }
        }

        Typed(oldValue, newValue);
    }

    /// <summary>The command has just become empty, and what goes on now isn't over: a text that comes yet takes the place of all of it.</summary>
    private bool _isPassing;

    /// <summary>These aren't asked about any more, and their values go.</summary>
    private void Drop(IReadOnlyList<ConnectionSettingOffer> offers)
    {
        foreach (ConnectionSettingOffer offer in offers)
        {
            offer.Value = string.Empty;
            Offers.Remove(offer);
        }

        if (offers.Count > 0)
        {
            OffersChanged();
        }
    }

    partial void OnArgumentsChanged(string oldValue, string newValue) => Typed(oldValue, newValue);

    private void Typed(string? before, string now)
    {
        Changed();
        if (_isSetting || !IsPaste(before ?? string.Empty, now))
        {
            return;
        }

        // Not while the field is telling of its text: it wouldn't take another one from here then.
        LookSoon();
    }

    /// <summary>Has both fields looked at once what goes on now is over.</summary>
    internal void LookSoon()
    {
        _isDue = true;
        Later(() =>
        {
            if (_isDue)
            {
                _ = RecogniseAsync();
            }
        });
    }

    /// <summary>Posted from another thread, as a post from the UI's own runs at once.</summary>
    private void Later(Action action)
    {
        IUiDispatcher ui = _page.Services.Ui;
        _ = Task.Run(() => ui.Post(action));
    }

    /// <summary>More than one character came in at once.</summary>
    private static bool IsPaste(string before, string now)
    {
        int same = before.AsSpan().CommonPrefixLength(now);
        int end = 0;
        while (end < Math.Min(before.Length, now.Length) - same && before[^(end + 1)] == now[^(end + 1)])
        {
            end++;
        }

        return now.Length - same - end > 1;
    }

    private void Set(string? command = null, string? arguments = null)
    {
        _isSetting = true;
        try
        {
            Command = command ?? Command;
            Arguments = arguments ?? Arguments;
        }
        finally
        {
            _isSetting = false;
        }
    }

    // --- recognising

    /// <summary>
    /// Looks at both fields: after a paste, when one loses the keyboard, and before anything is handed over. The task is done once all is known, which can take an
    /// answer of the engine's; it is another one when the text changes meanwhile. Call on the UI thread.
    /// </summary>
    /// <param name="itself">Also a command that is what the file has.</param>
    internal Task RecogniseAsync(bool itself = false)
    {
        _isDue = false;
        int offers = Offers.Count;
        bool hadValues = HasValues;
        bool hadLine = HasLine || HasLineProblem;
        ReadCommand(itself);
        ReadArguments();
        if (Offers.Count > offers)
        {
            Focus(ConnectionsFocus.FormShown);
            _page.Announce(SettingsFound(hadValues));
        }
        else if (!hadLine)
        {
            AnnounceLine();
        }

        return _looking;
    }

    /// <summary>With what a value can reach when that is drawn only now.</summary>
    private string SettingsFound(bool hadValues) => hadValues ? ConnectionSentences.SettingsFound : $"{ConnectionSentences.SettingsFound} {Reach}";

    private void AnnounceLine()
    {
        if (HasLine || HasLineProblem)
        {
            Focus(ConnectionsFocus.FormShown);
        }

        if (HasLine)
        {
            _page.Announce(ConnectionSentences.LineFound);
        }
        else if (HasLineProblem)
        {
            _page.Announce(ConnectionSentences.LineNotSplit);
        }
    }

    private void ReadCommand(bool itself)
    {
        string text = Command;
        if (text == _lookedFor || text == _program || text == _refused || (_line is not null && text == _line.Render()) || (!itself && _row() is { } row && text == row.Command))
        {
            return;
        }

        LetLineGo();
        _looking = Task.CompletedTask;
        _lookedFor = null;
        int start = text.AsSpan().IndexOfAnyExcept(' ', '\t');
        if (start < 0 || !(text.Trim().Any(char.IsWhiteSpace) || CommandSettings.NameOf(text) is not null || (text.Contains('=', StringComparison.Ordinal) && text.AsSpan().ContainsAny('"', '\'', '\\'))))
        {
            return;
        }

        CommandLineText read = CommandLineText.Read(text);
        if (read.Problem == CommandLineProblem.None)
        {
            TakeLine(text, read.Words, programEnd: 0);
        }

        if (text[start] == '/')
        {
            // A path with spaces in it: whether it is one, only the engine can tell. No setting is in what it is asked about.
            _looking = LookAsync(text, start, WithoutSettings(text)[start..], read);
        }
        else if (read.Problem == CommandLineProblem.None)
        {
            ShowParts();
        }
        else
        {
            Refuse(text, read);
        }
    }

    /// <summary>What of a text the engine may be asked about: up to the first setting, with nothing between words at its end.</summary>
    internal static string WithoutSettings(string text)
    {
        int at = 0;
        while (at < text.Length)
        {
            int end = at;
            while (end < text.Length && !char.IsWhiteSpace(text[end]))
            {
                end++;
            }

            // Wider than what is recognised: whatever is in front of the '=', unless it is a folder of the path.
            ReadOnlySpan<char> word = text.AsSpan(at, end - at);
            if (word.IndexOf('=') is >= 0 and int equals && !word[..equals].Contains('/'))
            {
                break;
            }

            at = end + 1;
        }

        return text[..Math.Min(at, CommandSettings.StartFurtherOn(text))].TrimEnd();
    }

    /// <summary>
    /// The names of the settings that stand in a command itself, which is a program when all is well: before the program of a line and after it. One that isn't
    /// understood is looked at word by word all the same.
    /// </summary>
    internal static IReadOnlyList<string> NamesIn(string command)
    {
        CommandLineText read = CommandLineText.Read(command);
        bool isRead = read.Problem == CommandLineProblem.None;
        string[] words = isRead ? [.. read.Words.Select(word => word.Text)] : command.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string[] inFront = [.. words.Select(CommandSettings.NameOf).TakeWhile(name => name is not null).OfType<string>()];
        string[] names = words.Length == inFront.Length ? inFront
            : [.. inFront, .. CommandSettings.In(words[inFront.Length], words[(inFront.Length + 1)..], quotes: !isRead).Select(setting => setting.Name)];
        return [.. names, .. CommandSettings.FurtherOn(string.Empty, isRead ? words : [command]).SelectMany(mention => mention.Names).Except(names, StringComparer.Ordinal)];
    }

    private Task LookAsync(string text, int start, string asked, CommandLineText read)
    {
        _lookedFor = Command;
        int look = ++_look;
        IConnectionSettings settings = _page.Services.Settings;
        return Task.Run(async () =>
        {
            int length = 0;
            try
            {
                length = await settings.ProgramLengthAsync(asked, CancellationToken.None).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // It is taken for a line then, which nothing is lost by.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                Subscription.Faulted?.Invoke(exception);
            }

            await _page.OnUiAsync(() =>
            {
                // None is awaited when another text was looked at since.
                if (look == _look && _lookedFor is not null)
                {
                    bool isThere = _lookedFor == Command;
                    _lookedFor = null;
                    if (isThere)
                    {
                        Found(text, length == 0 ? 0 : start + length, read);
                        AnnounceLine();
                    }
                    else
                    {
                        // The same text can come back, and is looked at anew then.
                        LetLineGo();
                    }
                }

                return true;
            }).ConfigureAwait(false);
        });
    }

    /// <param name="programEnd">Where the program ends in <paramref name="text"/>; 0 when there is none that is there.</param>
    private void Found(string text, int programEnd, CommandLineText read)
    {
        if (programEnd == text.TrimEnd(' ', '\t').Length)
        {
            LetLineGo();
            _program = Command;
            return;
        }

        if (_line is null)
        {
            CommandLineText rest = programEnd > 0 ? CommandLineText.Read(text, programEnd) : read;
            if (rest.Problem != CommandLineProblem.None)
            {
                Refuse(Command, rest);
                return;
            }

            TakeLine(text, rest.Words, programEnd);
        }
        else if (programEnd > read.Words[0].End && read.Words.All(word => word.End <= programEnd || word.Start >= programEnd))
        {
            // Its settings are out already: only the words that are the program become one.
            _line = _line.WithProgram(read.Words.Count(word => word.End <= programEnd), text[read.Words[0].Start..programEnd]);
        }

        ShowParts();
    }

    /// <summary>The line in Command isn't one any more, or is another. What was taken out of it keeps its offers.</summary>
    private void LetLineGo()
    {
        _line = null;
        _typedLine = string.Empty;
        _keptOfLine.Clear();
        _program = _refused = null;
        LineParts = [];
        LineProblemSign = LineProblem = string.Empty;
    }

    private void Refuse(string text, CommandLineText read)
    {
        _refused = text;
        LineProblem = ConnectionSentences.LineProblem(read.Problem, read.Sign);
        LineProblemSign = read.Problem == CommandLineProblem.Sign ? read.Sign : string.Empty;
        Changed();
    }

    /// <summary>Holds the line, with its settings out of the field.</summary>
    private void TakeLine(string text, IReadOnlyList<CommandWord> words, int programEnd)
    {
        _typedLine = text;
        _line = HeldText.OfWords(text, words, programEnd);
        List<HeldText.Piece> pieces = _line.Pieces;
        int at = 0;
        for (; at < pieces.Count && CommandSettings.NameOf(pieces[at].Text) is not null; at++)
        {
            Offer([pieces[at]], isInFront: true);
        }

        if (at + 1 < pieces.Count && CommandSettings.IsNamed(pieces[at].Text, CommandSettings.EnvironmentProgram) && CommandSettings.NameOf(pieces[at + 1].Text) is not null)
        {
            for (at++; at < pieces.Count && CommandSettings.NameOf(pieces[at].Text) is not null; at++)
            {
                Offer([pieces[at]], isInFront: false);
            }
        }

        if (at < pieces.Count)
        {
            OfferSettings(pieces[at].Text, [.. pieces.Skip(at + 1)], isLine: true, _ => true);
        }

        Set(command: _line.Render());
        Changed();

        void Offer(HeldText.Piece[] one, bool isInFront) => OfferSettings(string.Empty, one, isLine: true, _ => true, isInFront);
    }

    /// <summary>What the line comes to with the answers so far: <c>env</c> only for as long as a setting after it is left there.</summary>
    private string[] Words()
    {
        List<HeldText.Piece> pieces = _line!.Pieces;
        int env = pieces.FindIndex(piece => piece.Offer is null);
        bool isForEnv = env >= 0 && env + 1 < pieces.Count && pieces[env + 1].Offer is { Option: null, InPlace.Count: 0 } && CommandSettings.IsNamed(pieces[env].Text, CommandSettings.EnvironmentProgram);
        bool isLeft = isForEnv && pieces.Skip(env + 1).TakeWhile(piece => piece.Offer is not null).Any(piece => piece.Offer!.Answer == SettingAnswer.Leave);
        return [.. pieces.Where((_, index) => index != env || !isForEnv || isLeft).SelectMany(piece => piece.Arguments)];
    }

    private void ShowParts()
    {
        if (_lookedFor is not null)
        {
            // The program isn't known yet.
            _lookedFor = Command;
        }
        else if (_line is not null)
        {
            string[] words = Words();
            LineParts = words.Length == 0 ? [] : ConnectionQuestionLines.OfLine(words[0], words[1..]);
            if (words.Length == 0 && !Offers.Any(IsInLine))
            {
                // It was settings and nothing else.
                LetLineGo();
                Set(command: string.Empty);
            }
        }

        OnPropertyChanged(nameof(CanSplit));
        OnPropertyChanged(nameof(CanPutBack));
        OnPropertyChanged(nameof(SplitWaitsFor));
        OnPropertyChanged(nameof(SplitWaits));
        Changed();
    }

    /// <summary>Every time, also with the same text: another command can make a setting of an argument, and only what the user left isn't asked about.</summary>
    private void ReadArguments()
    {
        bool isHeld = _lines is not null && _lines.Render() == Arguments;
        HeldText lines = isHeld ? _lines! : HeldText.OfLines(Arguments);
        HeldText.Piece[] arguments = [.. lines.Pieces.Where(piece => !string.IsNullOrWhiteSpace(piece.Raw) && piece.Arguments.Any())];
        string[] line = _line is null ? [Command.Trim()] : Words();
        int offers = Offers.Count;
        IReadOnlyList<string> known = _row()?.Arguments ?? [];
        _left.RemoveWhere(text => arguments.All(piece => piece.Text != text) && _line?.Pieces.Any(piece => piece.Text == text) != true);
        OfferSettings(line.Length == 0 ? string.Empty : line[0], arguments, isLine: false, argument => !known.Contains(argument, StringComparer.Ordinal), before: line.Length < 2 ? [] : line[1..]);
        _lines = isHeld ? lines : null;
        if (Offers.Count > offers)
        {
            _lines = lines;
            Set(arguments: lines.Render());
            Changed();
        }
    }

    /// <summary>Takes the settings among these out of their text, each for an offer of its own.</summary>
    /// <param name="before">Arguments of the same command that come before them, and are looked at only for what they say of these.</param>
    private void OfferSettings(string program, HeldText.Piece[] pieces, bool isLine, Func<string, bool> asks, bool isInFront = false, string[]? before = null)
    {
        int from = before?.Length ?? 0;
        string[] arguments = [.. before ?? [], .. pieces.Select(piece => string.Join(' ', piece.Arguments))];
        Dictionary<int, CommandMention> several = CommandSettings.FurtherOn(program, arguments).Where(mention => mention.Place >= from).ToDictionary(mention => mention.Place);
        foreach (CommandSetting setting in CommandSettings.In(program, arguments, quotes: !isLine).Where(setting => setting.First >= from))
        {
            HeldText.Piece piece = pieces[setting.Place - from];
            if (!asks(piece.Text) || (!isInFront && _left.Contains(piece.Text)))
            {
                continue;
            }

            several.Remove(setting.Place, out CommandMention? mention);
            if (isLine)
            {
                DropOlder(mention?.Names ?? [setting.Name]);
            }

            bool isListed = _row()?.Values.Any(value => value.Name == setting.Name) == true;
            ConnectionSettingOffer offer = mention is null
                ? new(this, setting, piece.Text, setting.ValueIn(arguments), isLine, isInFront, isListed)
                : new(this, mention.Names, piece.Text, isLine, isInFront, setting);
            piece.Offer = offer;
            if (setting.First < setting.Place)
            {
                pieces[setting.First - from].OptionOf = offer;
            }

            Offers.Add(offer);
            OffersChanged();
        }

        foreach (CommandMention mention in several.Values.OrderBy(mention => mention.Place))
        {
            HeldText.Piece piece = pieces[mention.Place - from];
            if (asks(piece.Text) && !_left.Contains(piece.Text))
            {
                if (isLine)
                {
                    DropOlder(mention.Names);
                }

                piece.Offer = new ConnectionSettingOffer(this, mention.Names, piece.Text, isLine);
                Offers.Add(piece.Offer);
                OffersChanged();
            }
        }
    }

    /// <summary>The line was corrected: the older one's setting of one of the names isn't asked about beside it.</summary>
    private void DropOlder(IReadOnlyList<string> names) => Drop([.. Offers.Where(offer => offer.IsFromLine && offer.Names.Intersect(names, StringComparer.Ordinal).Any() && !IsInLine(offer))]);

    /// <summary>These went out of the file: that they were once left there doesn't count for writing them into it again.</summary>
    internal void TakenOut(IEnumerable<string> arguments) => _left.ExceptWith(arguments);

    private void OffersChanged()
    {
        OnPropertyChanged(nameof(HasValues));
        OnPropertyChanged(nameof(ShowsLine));
        OnPropertyChanged(nameof(HasLineOrProblem));
        OnPropertyChanged(nameof(HasArgumentOffers));
        OnPropertyChanged(nameof(HasLineOffers));
        OnPropertyChanged(nameof(HasValueRows));
        OnPropertyChanged(nameof(CanSplit));
        OnPropertyChanged(nameof(SplitWaitsFor));
        OnPropertyChanged(nameof(SplitWaits));
        OnPropertyChanged(nameof(CanAddValue));
        Changed();
    }

    // --- the user's answers

    internal void Answer(ConnectionSettingOffer offer, SettingAnswer answer)
    {
        int at = Offers.IndexOf(offer);
        if (at < 0)
        {
            return;
        }

        bool inLine = IsInLine(offer) && _line!.Render() == Command;
        bool inLines = _lines is not null && _lines.Render() == Arguments && _lines.Pieces.Any(piece => piece.Offer == offer);
        offer.Answer = answer;
        Offers.RemoveAt(at);
        if (answer == SettingAnswer.Leave)
        {
            _left.Add(offer.Argument);
        }
        else if (answer == SettingAnswer.Keep)
        {
            ConnectionFormValue value = new(this, ++_added, offer.Name) { ValueText = offer.Value };
            Values.Add(value);
            if (inLine)
            {
                _keptOfLine.Add(value);
            }
        }

        offer.Value = string.Empty;
        if (inLine)
        {
            Set(command: _line!.Render());
            ShowParts();
        }
        else if (inLines)
        {
            Set(arguments: _lines!.Render());
        }
        else if (answer != SettingAnswer.Keep)
        {
            PutElsewhere(offer, answer);
        }

        OffersChanged();
        if (Offers.Count > 0)
        {
            Focus(ConnectionsFocus.FormOffer, Offers[Math.Min(at, Offers.Count - 1)]);
        }
        else
        {
            Focus(offer.IsFromLine ? ConnectionsFocus.FormCommand : ConnectionsFocus.FormArguments);
        }
    }

    /// <summary>The text around it is another by now: it goes where docker's option still waits for it, and else to the end.</summary>
    private void PutElsewhere(ConnectionSettingOffer offer, SettingAnswer answer)
    {
        string[] stands = offer.Option is string option ? [option, .. offer.InPlace] : [.. offer.InPlace];
        List<string> lines = [.. ConnectionArguments.Parse(Arguments)];
        int at = stands.Length == 0 ? -1 : Enumerable.Range(0, lines.Count).FirstOrDefault(index => lines.Skip(index).Take(stands.Length).SequenceEqual(stands, StringComparer.Ordinal), -1);
        if (at >= 0)
        {
            lines.RemoveRange(at, stands.Length);
        }

        if (answer == SettingAnswer.Leave)
        {
            lines.InsertRange(at >= 0 ? at : lines.Count, offer.Option is string before ? [before, offer.Argument] : [offer.Argument]);
        }

        Set(arguments: ConnectionArguments.Join(lines));
    }

    /// <summary>The program into Command, and the arguments before those that are there (AC-35). Adds nothing.</summary>
    [RelayCommand]
    private void Split()
    {
        if (!CanSplit)
        {
            return;
        }

        bool hadValues = HasValues;
        int offers = Offers.Count;
        ReadArguments();
        string[] words = Words();
        HeldText after = _lines is not null && _lines.Render() == Arguments ? _lines : HeldText.OfLines(Arguments);
        IEnumerable<HeldText.Piece> stay = string.IsNullOrWhiteSpace(Arguments) ? [] : after.Pieces;
        HeldText lines = new([.. words.Skip(1).Select((word, index) => new HeldText.Piece(index == 0 ? string.Empty : "\n", word, word)), .. stay], string.Empty, "\n");
        LetLineGo();
        Set(words[0], lines.Render());
        _lines = lines;
        Changed();
        Focus(ConnectionsFocus.FormCommand);
        _page.Announce(Offers.Count == offers ? ConnectionSentences.LineSplit : $"{ConnectionSentences.LineSplit} {SettingsFound(hadValues)}");
    }

    /// <summary>The line as it was typed. What was taken out of it is let go: it is all offered again.</summary>
    [RelayCommand]
    private void PutBack()
    {
        if (!HasLine)
        {
            return;
        }

        string typed = _typedLine;
        foreach (HeldText.Piece piece in _line!.Pieces)
        {
            _left.Remove(piece.Text);
        }

        Drop([.. Offers.Where(IsInLine)]);
        foreach (ConnectionFormValue value in _keptOfLine.ToArray())
        {
            value.ValueText = string.Empty;
            Values.Remove(value);
        }

        LetLineGo();
        Set(command: typed);
        OffersChanged();
        Focus(ConnectionsFocus.FormCommand);
    }

    [RelayCommand]
    private void AddValue()
    {
        if (!CanAddValue)
        {
            return;
        }

        bool isFirst = !HasValues;
        ConnectionFormValue value = new(this, ++_added, name: null);
        Values.Add(value);
        OffersChanged();
        Focus(ConnectionsFocus.FormValue, value);
        if (isFirst)
        {
            _page.Announce(Reach);
        }
    }

    internal void Remove(ConnectionFormValue value)
    {
        int at = Values.IndexOf(value);
        value.ValueText = string.Empty;
        Values.Remove(value);
        WasEmptied &= Values.Count > 0;
        OffersChanged();
        if (Values.Count > 0)
        {
            Focus(ConnectionsFocus.FormValue, Values[Math.Clamp(at, 0, Values.Count - 1)]);
        }
        else
        {
            Focus(ConnectionsFocus.FormAddValue);
        }
    }

    private void Focus(ConnectionsFocus focus, object? item = null) => _page.AskFocus(focus, item);

    // --- handing over

    /// <summary>Whether the command can be handed over as the fields have it; when not, says why and takes the keyboard there (AC-36, AC-38). Everything is recognised by then.</summary>
    internal bool IsReady()
    {
        if (Offers.Count > 0)
        {
            return Not(ConnectionSentences.ChooseFirst, ConnectionsFocus.FormOffer, Offers[0]);
        }

        if (HasLine)
        {
            return Not(CanPutBack ? ConnectionSentences.SplitFirst : ConnectionSentences.SplitOrChange, ConnectionsFocus.FormSplit);
        }

        if (HasLineProblem)
        {
            return Not(ConnectionSentences.NotAProgram, ConnectionsFocus.FormCommand);
        }

        if (Values.FirstOrDefault(value => value.Name.Length == 0 || value.ValueText.Length == 0) is { } missing)
        {
            return Not(missing.Name.Length == 0 ? ConnectionSentences.ValueNameMissing : ConnectionSentences.ValueTextMissing, ConnectionsFocus.FormValue, missing);
        }

        return Values.GroupBy(value => value.Name, StringComparer.Ordinal).FirstOrDefault(name => name.Count() > 1) is not { } twice
            || Not(ConnectionSentences.TwoOfOneName, ConnectionsFocus.FormValue, twice.Last());

        bool Not(string why, ConnectionsFocus focus, object? item = null)
        {
            _page.Say(why);
            Focus(focus, item);
            return false;
        }
    }

    /// <summary>
    /// The one way to the engine: looks at exactly what will be written, whatever was looked at before. Null, with the reason said, while a setting is in it that
    /// neither the user has left there nor the file has; else the values, each out of its field in the same step (AC-44). The names stay until <see cref="Given"/>.
    /// </summary>
    internal IReadOnlyList<ConnectionNewValue>? HandOver(string command, IReadOnlyList<string> arguments)
    {
        bool isInCommand = NamesIn(command).Count > 0;
        if (isInCommand || NotLeft(command, arguments).Any(argument => !IsInFile(argument)))
        {
            _page.Say(ConnectionSentences.ChooseFirst);
            Focus(isInCommand ? ConnectionsFocus.FormCommand : ConnectionsFocus.FormArguments);
            return null;
        }

        WasEmptied = false;
        return [.. Values.Select(value => value.HandOver())];
    }

    /// <summary>A setting is in the fields that isn't asked about only because the file has it already.</summary>
    internal bool RestsOnFile => NotLeft(Command.Trim(), ConnectionArguments.Parse(Arguments)).Any(IsInFile);

    /// <summary>The arguments with a setting in them that the user hasn't left there.</summary>
    private IEnumerable<string> NotLeft(string command, IReadOnlyList<string> arguments) =>
        CommandSettings.In(command, arguments).Select(setting => setting.Place)
            .Concat(CommandSettings.FurtherOn(command, arguments).Select(mention => mention.Place))
            .Select(place => arguments[place])
            .Where(argument => !_left.Contains(argument));

    private bool IsInFile(string argument) => _row()?.Arguments.Contains(argument, StringComparer.Ordinal) == true;

    /// <summary>What to say of the values after a change that wasn't made: they were out of their fields already. Empty when there were none, or the file has their names.</summary>
    internal static string SaidOfValues(ConnectionChange change, IReadOnlyList<ConnectionNewValue> values, string notDone) =>
        change.IsWritten || values.Count == 0 ? string.Empty : change.LeavesValue ? ConnectionSentences.ValueLeft : notDone;

    /// <summary>The engine has kept them. One that was typed since stays.</summary>
    internal void Given(IReadOnlyList<ConnectionNewValue> values)
    {
        foreach (ConnectionFormValue value in Values.Where(value => value.ValueText.Length == 0 && values.Any(given => given.Name == value.Name)).ToArray())
        {
            Values.Remove(value);
        }

        OffersChanged();
    }

    /// <summary>Whether a value waits to be entered again after <see cref="HandOver"/>.</summary>
    internal ConnectionFormValue? FirstEmpty => Values.FirstOrDefault(value => value.ValueText.Length == 0);

    /// <summary>
    /// The user goes to another connection: every value goes, those in offers and in the plain text too, and their names stay (AC-56). A line stays in its field without them.
    /// </summary>
    internal void Leave()
    {
        // What was typed and not looked at yet holds a value as well.
        ReadCommand(itself: false);
        ReadArguments();
        foreach (ConnectionSettingOffer offer in Offers.ToArray())
        {
            offer.Value = string.Empty;
            Offers.Remove(offer);
            if (offer.CanKeep)
            {
                Values.Add(new ConnectionFormValue(this, ++_added, offer.Name));
                WasEmptied = true;
            }
        }

        foreach (ConnectionFormValue value in Values)
        {
            WasEmptied |= value.ValueText.Length > 0;
            value.ValueText = string.Empty;
        }

        LetLineGo();
        _lines = null;
        _lookedFor = null;
        OffersChanged();
    }

    /// <summary>The fields hold these now and nothing else is here.</summary>
    internal void Take(string command, IReadOnlyList<string> arguments)
    {
        foreach (ConnectionFormValue value in Values)
        {
            value.ValueText = string.Empty;
        }

        foreach (ConnectionSettingOffer offer in Offers)
        {
            offer.Value = string.Empty;
        }

        Offers.Clear();
        Values.Clear();
        LetLineGo();
        _left.Clear();
        _lines = null;
        _lookedFor = null;
        _isDue = false;
        WasEmptied = false;
        Set(command, ConnectionArguments.Join(arguments));
        OffersChanged();
    }
}
