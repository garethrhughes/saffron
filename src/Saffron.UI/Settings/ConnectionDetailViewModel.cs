using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Settings;

/// <summary>
/// The connection on the page (Connections.dc.html, the MCP server view): its state, its command, its values, the folders it was refused for,
/// its tools and its agents. Brought up to date in place by <see cref="Show"/>, so what the user types stays.
/// </summary>
public sealed partial class ConnectionDetailViewModel : ObservableObject
{
    private static readonly KeyChord EscapeChord = new(KeyModifiers.None, KeyNames.Escape);

    private readonly ConnectionsViewModel _page;
    private IDisposable? _menuEscape;
    private int _menuAsked;

    /// <summary>The commands handed over and not answered yet: a state that has one shows the user's own change.</summary>
    private readonly List<(string Command, IReadOnlyList<string> Arguments)> _handedOver = [];
    private bool _addsTools;
    private readonly Once _start = new();
    private Task _saveCommand = Task.CompletedTask;
    private int _pressed;
    private readonly ConnectionAddAgentChip _addAgent;

    internal ConnectionDetailViewModel(ConnectionsViewModel page, ConnectionRow row)
    {
        _page = page;
        Project = page.ProjectNameOf(row.Ref.ProjectId);
        Called = page.Called(row.Ref);
        Row = row;
        AddressField = new ConnectionAddressField(page, AddressName, ConnectionSentences.AddressHere, SaveAddressCommand);
        Form = new ConnectionCommandForm(page, () => Row, SaveCommandCommand);
        TakeCommand(row);
        AddressField.Take(row.Web);
        AddressField.Changed += OnAddressChanged;
        AddressField.PropertyChanged += (_, changed) =>
        {
            if (changed.PropertyName == nameof(ConnectionAddressField.Warns))
            {
                OnPropertyChanged(nameof(FillsSaveAddress));
            }
        };
        Form.PropertyChanged += OnFormChanged;
        _addAgent = new ConnectionAddAgentChip(this);
        SignIn = new ConnectionSignInViewModel(this);
        ShowLists(row);
    }

    public ConnectionRef Ref => Row.Ref;

    public string Name => Row.Ref.Id;

    /// <summary>The project that brings it, as drawn; null for the user's own.</summary>
    public string? Project { get; }

    public bool IsProjects => !Ref.IsUsers;

    public bool IsUsers => Ref.IsUsers;

    /// <summary>Under the name (AC-22).</summary>
    public string Origin => IsProjects ? ConnectionSentences.FromProject(Project) : string.Empty;

    /// <summary>What every control and message here names it: a project's says whose it is.</summary>
    public string Called { get; }

    /// <summary>Something of it can be changed: the user's file has no mistake, or it is a project's, which is here only while its file is accepted.</summary>
    public bool CanChange => IsProjects || _page.CanChange;

    /// <summary>The page this is on.</summary>
    public ConnectionsViewModel Page => _page;

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(Mark), nameof(StateMark), nameof(IsRunning), nameof(IsFailed), nameof(State), nameof(Reason), nameof(HasReason), nameof(StartText), nameof(StartName), nameof(CanStart), nameof(CanEditCommand), nameof(HoldsCommand), nameof(CommandLines),
        nameof(IsCommandChanged), nameof(KeptForLines), nameof(OffersKeptValues), nameof(IsRefusedFolder), nameof(ShowsToolsNote), nameof(ToolsNote), nameof(ShowsFromOutside), nameof(HasAllowedFolders),
        nameof(IsMissingProgram), nameof(IsMissingName), nameof(LookedForAfter), nameof(ShowsReason), nameof(HasUsualPlace), nameof(UsualPlace), nameof(UseProgramName), nameof(CanShowParts))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(SaveCommandCommand))]
    public partial ConnectionRow Row { get; private set; }

    // --- the header

    public StatusMarkKind Mark => ConnectionSentences.MarkOf(Row);

    /// <summary>The mark beside the state in the header, where the frame draws a running server's as a tick.</summary>
    public StatusMarkKind StateMark => IsRunning ? StatusMarkKind.Done : Mark;

    public bool IsRunning => Row.State == ConnectionRunState.Running && SignInSentences.StateOf(Row) is null;

    public bool IsFailed => Row.State == ConnectionRunState.Failed && SignInSentences.StateOf(Row) is null;

    public string State => ConnectionSentences.StateOf(Row);

    /// <summary>Why it is in its state. What needs a value or an answer is said where it is given.</summary>
    public string Reason => Row.State switch
    {
        ConnectionRunState.Failed when SignInSentences.AsksForSignInCodes.Contains(Row.ProblemCode) && SignInSentences.StateOf(Row) is not null => string.Empty,
        ConnectionRunState.Failed => Row.Problem ?? string.Empty,
        ConnectionRunState.NeedsValue => Row.Values.Any(value => value.State == ConnectionValueState.Unknown) ? ConnectionSentences.NeedsUnlock : IsWeb ? ConnectionSentences.NeedsKeyReason : ConnectionSentences.NeedsValueReason,
        _ => string.Empty,
    };

    public bool HasReason => Reason.Length > 0;

    private bool IsUp => Row.State is ConnectionRunState.Running or ConnectionRunState.Starting;

    public string StartText => IsWeb ? IsUp ? ConnectionSentences.Reconnect : ConnectionSentences.Connect : IsUp ? ConnectionSentences.Restart : ConnectionSentences.Start;

    public string StartName => $"{StartText} {Called}";

    public string RemoveName => $"{ConnectionSentences.Remove} {Called}";

    /// <summary>Not while a start could only be refused: a value it lacks, a folder it isn't allowed, or a system where nothing runs.</summary>
    public bool CanStart => CanStartWith(Row);

    private bool CanStartWith(ConnectionRow row) => _page.CanRun
        && row.State != ConnectionRunState.NeedsAnswer
        && !(row.State == ConnectionRunState.NeedsValue && row.Values.Any(value => value.State is ConnectionValueState.Missing or ConnectionValueState.ForAnotherCommand or ConnectionValueState.ForAnotherPlace));

    [RelayCommand(CanExecute = nameof(CanStart), AllowConcurrentExecutions = true)]
    private Task StartAsync() => _start.Run(() => RestartAsync(See(), cutOffCalls: false));

    private Task RestartAsync(SeenConnection seen, bool cutOffCalls)
    {
        ConnectionRef connection = Ref;
        return _page.ChangeAsync(seen, (settings, version) => settings.RestartAsync(version, connection, cutOffCalls, CancellationToken.None), change =>
        {
            // Asked only where the user still looks at it; elsewhere it is said that it wasn't restarted.
            if (change.Outcome == ConnectionChangeOutcome.CallsRunning && !cutOffCalls && _page.IsStill(seen))
            {
                SeenConnection asked = See();
                _ = _page.AskAsync(
                    new DialogRequest(
                        IsWeb ? $"{ConnectionSentences.Reconnect} {Called}?" : $"{ConnectionSentences.Restart} {Called} now?",
                        [new DialogRun(Called, DialogRunStyle.Strong), new DialogRun(IsWeb ? ConnectionSentences.ReconnectBody : ConnectionSentences.RestartBody)],
                        [],
                        [new DialogButton(ConnectionSentences.Cancel, DialogButtonKind.Ghost), new DialogButton(IsWeb ? ConnectionSentences.ReconnectAnyway : ConnectionSentences.RestartAnyway, DialogButtonKind.Danger)],
                        FocusedButton: 0,
                        CancelButton: 0),
                    yes: 1,
                    () => RestartAsync(asked, cutOffCalls: true),
                    asked);
            }
            else
            {
                _page.SayOf(change, connection);
            }
        }, quiet: true);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task RemoveAsync()
    {
        ConnectionRef connection = Ref;
        SeenConnection seen = See();
        return _page.AskAsync(
            new DialogRequest(
                $"{ConnectionSentences.Remove} {Called}?",
                [new DialogRun(Called, DialogRunStyle.Strong), new DialogRun(IsWeb ? ConnectionSentences.RemoveWebBody : ConnectionSentences.RemoveBody)],
                Row.CallsRunning > 0 ? [[new DialogRun(ConnectionSentences.CutsOff)]] : [],
                [new DialogButton(ConnectionSentences.Cancel, DialogButtonKind.Ghost), new DialogButton(ConnectionSentences.Remove, DialogButtonKind.Danger)],
                FocusedButton: 0,
                CancelButton: 0),
            yes: 1,
            () => _page.ChangeAsync(seen, (settings, version) => settings.RemoveAsync(version, connection, CancellationToken.None), change =>
            {
                if (change.IsDone || change.Outcome == ConnectionChangeOutcome.ValueNotDeleted)
                {
                    _page.AskFocus(ConnectionsFocus.AddButton, seen: seen);
                }
            }),
            seen);
    }

    // --- the command

    /// <summary>The command, its arguments and the values that come with them.</summary>
    public ConnectionCommandForm Form { get; }

    public string CommandText
    {
        get => Form.Command;
        set => Form.Command = value;
    }

    public string ArgumentsText
    {
        get => Form.Arguments;
        set => Form.Arguments = value;
    }

    private void OnFormChanged(object? sender, PropertyChangedEventArgs changed)
    {
        if (changed.PropertyName is nameof(ConnectionCommandForm.Command) or nameof(ConnectionCommandForm.Arguments))
        {
            OnPropertyChanged(changed.PropertyName == nameof(ConnectionCommandForm.Command) ? nameof(CommandText) : nameof(ArgumentsText));
        }

        if (changed.PropertyName == nameof(ConnectionCommandForm.HasMore))
        {
            OnPropertyChanged(nameof(IsCommandChanged));
            SaveCommandCommand.NotifyCanExecuteChanged();
        }
    }

    public bool CanEditCommand => IsProgram && !IsProjects && Row.CanEditCommand && ConnectionArguments.CanBeLines(Row.Arguments);

    public bool HoldsCommand => IsProgram && !CanEditCommand;

    /// <summary>The command and its arguments as drawn, one on each line, where they can't be changed here.</summary>
    public string CommandLines => string.Join('\n', Row.Arguments.Prepend(Row.Command));

    /// <summary>Why it can't be changed here.</summary>
    public string HeldText => IsProjects ? ConnectionSentences.CommandIsTheProjects : ConnectionSentences.CommandHeld;

    public string CommandName => $"{ConnectionSentences.CommandLabel} of {Called}";

    public string ArgumentsName => $"{ConnectionSentences.ArgumentsLabel} of {Called}, one on each line";

    public bool IsCommandChanged => CanEditCommand
        && (Form.HasMore || !string.Equals(CommandText.Trim(), Row.Command, StringComparison.Ordinal) || !ConnectionArguments.Parse(ArgumentsText).SequenceEqual(Row.Arguments, StringComparer.Ordinal));

    public string SaveCommandName => $"Save the command of {Called}";

    public string CancelCommandName => $"Cancel changing the command of {Called}";

    [RelayCommand(CanExecute = nameof(IsCommandChanged), AllowConcurrentExecutions = true)]
    private Task SaveCommandAsync()
    {
        // With nothing changed since, another press is the same one.
        if (!_saveCommand.IsCompleted && Form.Revision == _pressed)
        {
            return _saveCommand;
        }

        _saveCommand = CheckCommandAsync();
        _pressed = Form.Revision;
        return _saveCommand;
    }

    private Task CheckCommandAsync()
    {
        if (CommandText.AsSpan().Trim().IsEmpty)
        {
            _page.Say(ConnectionSentences.CommandMissing);
            return Task.CompletedTask;
        }

        if (!_replacing.IsCompleted && Form.RestsOnFile)
        {
            // That can take the setting out of the file: it wouldn't be asked about now, and would be written back then.
            return AfterAsync(_replacing, _page.Moves);
        }

        // Again once an answer has come: the text can be another by then.
        Task looking = Form.RecogniseAsync(itself: true);
        return !looking.IsCompleted ? AfterAsync(looking, _page.Moves) : Form.IsReady() ? HandOverCommandAsync() : Task.CompletedTask;
    }

    /// <param name="moves">Where the user was at the press: Save isn't done for one who has gone on.</param>
    private async Task AfterAsync(Task known, int moves)
    {
        await known.ConfigureAwait(false);
        await (await _page.OnUiAsync(() => _page.Moves == moves && IsCommandChanged ? CheckCommandAsync() : Task.CompletedTask).ConfigureAwait(false)).ConfigureAwait(false);
    }

    private Task HandOverCommandAsync()
    {
        string command = CommandText.Trim();
        if (command.Length == 0)
        {
            // It was a setting and nothing else.
            _page.Say(ConnectionSentences.CommandMissing);
            return Task.CompletedTask;
        }

        ConnectionRef connection = Ref;
        IReadOnlyList<string> arguments = ConnectionArguments.Parse(ArgumentsText);
        if (Form.HandOver(command, arguments) is not { } values)
        {
            return Task.CompletedTask;
        }

        int handedOver = _pressed = Form.Revision;
        return ReplaceCommandAsync(
            command, arguments, [.. values.Select(value => value.Name)],
            (settings, version) => settings.SetCommandAsync(version, connection, command, arguments, values, CancellationToken.None),
            (change, seen) =>
            {
                bool untouched = Form.Revision == handedOver;
                if (change.IsWritten)
                {
                    Form.Given(values);
                }
                else if (untouched && Form.FirstEmpty is { } empty)
                {
                    _page.AskFocus(ConnectionsFocus.FormValue, empty, seen);
                }

                return untouched;
            },
            change => ConnectionCommandForm.SaidOfValues(change, values, ConnectionSentences.NotSavedValues));
    }

    /// <summary>Has the connection run by another command, and once the file has it shows that, unless something else was typed since.</summary>
    /// <param name="kept">The names of the values that go to the keychain with it.</param>
    /// <param name="answered">Run with the answer; whether the fields can be given what the file has now.</param>
    /// <param name="more">What is said after the reason when it wasn't done.</param>
    private Task ReplaceCommandAsync(
        string command, IReadOnlyList<string> arguments, IReadOnlyList<string> kept, Func<IConnectionSettings, string, Task<ConnectionChange>> change, Func<ConnectionChange, SeenConnection, bool> answered, Func<ConnectionChange, string> more, string? thenReplace = null)
    {
        ConnectionRef connection = Ref;
        SeenConnection seen = See();
        IReadOnlyList<string> before = Row.Arguments;
        string[] gone = [.. SettingsIn(Row.Command, Row.Arguments).Except(SettingsIn(command, arguments), StringComparer.Ordinal)];
        _handedOver.Add((command, arguments));
        return _replacing = _page.ChangeAsync(seen, change, answer =>
        {
            _handedOver.RemoveAt(0);
            bool canTake = answered(answer, seen);
            _page.SayOf(answer, connection, more(answer));

            // The file has it also when only Saffron's own database failed after that.
            if (!answer.IsWritten)
            {
                return;
            }

            OldValueLeft(gone, kept);
            Form.TakenOut(before.Except(arguments, StringComparer.Ordinal));

            // The engine's state follows; until then this is what the file has. What was typed since stays.
            _page.TookRun(seen, row => row with { Command = command, Arguments = arguments });
            bool untouched = !IsCommandChanged;
            if (seen.Runs(Row))
            {
                Row = Row with { Command = command, Arguments = arguments };
                ShowPlainSettings(Row);
            }

            if (canTake)
            {
                TakeCommand(Row);
                if (thenReplace is null)
                {
                    _page.AskFocus(ConnectionsFocus.StartButton, Ref, seen);
                }
                else
                {
                    // What there is to do next. It may come with the engine's state only, after this.
                    _toReplace = OldValues.Any(value => value.Name == thenReplace) ? null : (thenReplace, seen);
                    _page.AskFocus(ConnectionsFocus.ReplaceOld, thenReplace, seen);
                }
            }
            else if (untouched)
            {
                // The file was changed and put back while this waited: the fields hold what it had, which nobody typed.
                TakeCommand(Row);
            }
        }, quiet: true);
    }

    [RelayCommand]
    private void CancelCommand()
    {
        TakeCommand(Row);
        _page.AskFocus(ConnectionsFocus.StartButton, Ref);
    }

    /// <summary>What was typed as its command is let go.</summary>
    internal void Forget()
    {
        TakeCommand(Row);
        AddressField.Take(Row.Web);
        _oldGone.Clear();
        _oldMoved.Clear();
        ShowOldValue();
    }

    private void TakeCommand(ConnectionRow row) => Form.Take(row.Command, row.Arguments);

    // --- settings that stand in the command as plain text (issue #86, AC-50 to AC-54)

    /// <summary>Each setting among the arguments, and those in a command that is a whole line.</summary>
    public ObservableCollection<ConnectionPlainSetting> PlainSettings { get; } = [];

    public bool HasPlainSettings => PlainSettings.Count > 0;

    public string PlainSettingsText => IsProjects ? ConnectionSentences.PlainSettingsOfProject : ConnectionSentences.PlainSettingsText;

    /// <summary>One can be moved, so what a move changes is said.</summary>
    public bool CanMoveAny => PlainSettings.Any(setting => setting.CanMove);

    public bool CanMoveAll => PlainSettings.Count(setting => setting.CanMove) > 1;

    /// <summary>The saved command is a line, and no program with a space in its path. Told by the engine, for the command that is there.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShowParts))]
    public partial bool IsCommandALine { get; private set; }

    public bool CanShowParts => IsCommandALine && CanEditCommand;

    public string MoveAllName => $"{ConnectionSentences.MoveAll}: the settings of {Called}";

    public string ShowPartsName => $"{ConnectionSentences.ShowParts}: the command of {Called}";

    /// <summary>What to do about values that were in the file until the user took them out here; empty when there are none (AC-53).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOldValue), nameof(OldValueText))]
    public partial string OldValue { get; private set; } = string.Empty;

    /// <summary>Who could see them (DQ-353).</summary>
    public string OldValueText => ConnectionSentences.OldValueText(_oldGone.Count);

    /// <summary>Those of them that have a row here, so that the last step is a press.</summary>
    public ObservableCollection<ConnectionValueLine> OldValues { get; } = [];

    public bool HasOldValue => OldValue.Length > 0;

    private readonly List<string> _oldMoved = [];
    private readonly List<string> _oldGone = [];
    private string? _askedAbout;

    /// <summary>The last change of the command that was handed over.</summary>
    private Task _replacing = Task.CompletedTask;

    /// <summary>The names of the settings of a command as it is run: with those in its first text, which a line has there.</summary>
    private static IEnumerable<string> SettingsIn(string command, IReadOnlyList<string> arguments) =>
        [.. ConnectionCommandForm.NamesIn(command), .. CommandSettings.In(command, arguments).Select(setting => setting.Name), .. CommandSettings.FurtherOn(command, arguments).SelectMany(mention => mention.Names)];

    private void ShowPlainSettings(ConnectionRow row)
    {
        IReadOnlyList<CommandMention> several = CommandSettings.FurtherOn(row.Command, row.Arguments);
        CommandSetting[] found = [.. CommandSettings.In(row.Command, row.Arguments).Where(setting => several.All(mention => mention.Place != setting.Place))];
        List<ConnectionPlainSetting> shown = [.. ConnectionCommandForm.NamesIn(row.Command).Select(name => new ConnectionPlainSetting(this, null, name, ConnectionSentences.SettingInLine))];
        foreach (CommandSetting setting in found)
        {
            string note = !CanEditCommand ? string.Empty
                : setting.IsRefused ? ConnectionSentences.SettingRefused
                : row.Values.Any(value => value.Name == setting.Name) ? ConnectionSentences.SettingListed
                : found.Count(other => other.Name == setting.Name) > 1 ? ConnectionSentences.SettingTwice
                : string.Empty;
            shown.Add(new ConnectionPlainSetting(this, CanEditCommand && note.Length == 0 ? new ConnectionSettingPlace(setting.Place, setting.Name) : null, setting.Name, note));
        }

        shown.AddRange(several.SelectMany(mention => mention.Names).Select(name => new ConnectionPlainSetting(this, null, name, CanEditCommand ? ConnectionSentences.SettingInArgument : string.Empty)));
        Listed.Sync(PlainSettings, shown, (line, now) => line.IsSameAs(now), now => now);
        OnPropertyChanged(nameof(HasPlainSettings));
        OnPropertyChanged(nameof(CanMoveAny));
        OnPropertyChanged(nameof(CanMoveAll));
        AskWhetherALine(row.Command);
    }

    private void AskWhetherALine(string command)
    {
        if (_askedAbout == command)
        {
            return;
        }

        _askedAbout = command;
        IsCommandALine = false;
        if (!command.Any(char.IsWhiteSpace))
        {
            return;
        }

        IConnectionSettings settings = _page.Services.Settings;
        string asked = ConnectionCommandForm.WithoutSettings(command);
        _ = Task.Run(async () =>
        {
            int length;
            try
            {
                length = await settings.ProgramLengthAsync(asked, CancellationToken.None).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // The page doesn't say it then. Save finds out again.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                Subscription.Faulted?.Invoke(exception);
                return;
            }

            await _page.OnUiAsync(() => IsCommandALine = _askedAbout == command && length < command.Length).ConfigureAwait(false);
        });
    }

    /// <summary>The saved command is looked at as if it had just been pasted.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ShowPartsAsync()
    {
        int moves = _page.Moves;
        Task looking = Form.RecogniseAsync(itself: true);
        await looking.ConfigureAwait(false);
        await _page.OnUiAsync(() =>
        {
            if (_page.Moves == moves)
            {
                _page.AskFocus(Form.Offers.Count > 0 ? ConnectionsFocus.FormOffer : Form.HasLine ? ConnectionsFocus.FormSplit : ConnectionsFocus.FormCommand, Form.Offers.FirstOrDefault());
            }

            return true;
        }).ConfigureAwait(false);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task MoveAllAsync() => MoveAsync([.. PlainSettings.Select(setting => setting.Place).OfType<ConnectionSettingPlace>()]);

    /// <summary>Hands over where each stands and its name, and no value: the engine reads that from the file.</summary>
    internal Task MoveAsync(IReadOnlyList<ConnectionSettingPlace> places)
    {
        ConnectionRef connection = Ref;
        CommandSetting[] moved = [.. CommandSettings.In(Row.Command, Row.Arguments).Where(setting => places.Contains(new ConnectionSettingPlace(setting.Place, setting.Name)))];
        if (moved.Length == 0 || IsHandedOver)
        {
            return Task.CompletedTask;
        }

        bool changing = IsCommandChanged;
        return ReplaceCommandAsync(
            Row.Command, CommandSettings.Without(Row.Arguments, moved), [.. moved.Select(setting => setting.Name)],
            (settings, version) => settings.MoveSettingsAsync(version, connection, places, CancellationToken.None),
            (change, _) =>
            {
                if (change.IsDone)
                {
                    _page.Announce(ConnectionSentences.Moved);
                }

                return !changing && !IsCommandChanged;
            },
            _ => string.Empty,
            thenReplace: moved[0].Name);
    }

    /// <summary>A change of the command is on its way: a second press on what it was made for is the same press.</summary>
    private bool IsHandedOver => _handedOver.Count > 0;

    private void OldValueLeft(IReadOnlyList<string> gone, IReadOnlyList<string> kept)
    {
        foreach (string name in gone.Where(name => !_oldGone.Contains(name)))
        {
            _oldGone.Add(name);
            if (kept.Contains(name))
            {
                _oldMoved.Add(name);
            }
        }

        ShowOldValue();
    }

    // The value just moved, whose Replace gets the keyboard once it is there.
    private (string Name, SeenConnection Seen)? _toReplace;

    private void ShowOldValue()
    {
        OldValue = _oldGone.Count == 0 ? string.Empty : ConnectionSentences.OldValue(_oldMoved, _oldGone);
        Listed.Sync(OldValues, [.. Values.Where(value => _oldGone.Contains(value.Name))], (shown, now) => shown == now, now => now);
        if (_toReplace is { } waits && OldValues.Any(value => value.Name == waits.Name))
        {
            _toReplace = null;
            _page.AskFocus(ConnectionsFocus.ReplaceOld, waits.Name, waits.Seen);
        }
    }

    /// <summary>A new value was entered for the name.</summary>
    private void Replaced(string name)
    {
        _oldGone.Remove(name);
        _oldMoved.Remove(name);
        ShowOldValue();
    }

    // --- a program that wasn't found (AC-47, AC-48)

    public bool IsMissingProgram => Row.MissingProgram is not null;

    public bool IsMissingName => Row.MissingProgram is { IsNameOnly: true };

    public bool HasUsualPlace => UsualPlace.Length > 0;

    public string UsualPlace => CanEditCommand ? Row.MissingProgram?.UsualPlace ?? string.Empty : string.Empty;

    /// <summary>What was looked for, and where when that was the PATH.</summary>
    public string LookedForAfter => IsMissingName ? ConnectionSentences.LookedForInPath : ".";

    /// <summary>Why it can't be used, where nothing else on the page says it.</summary>
    public bool ShowsReason => HasReason && !IsMissingProgram && !IsRefusedFolder;

    public string UseProgramName => $"{ConnectionSentences.UseThisProgram} for {Called}: {UsualPlace}";

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task UseProgramAsync()
    {
        string program = UsualPlace;
        if (program.Length == 0 || IsHandedOver)
        {
            return Task.CompletedTask;
        }

        ConnectionRef connection = Ref;
        IReadOnlyList<string> arguments = Row.Arguments;
        bool changing = IsCommandChanged;
        return ReplaceCommandAsync(
            program, arguments, [], (settings, version) => settings.SetCommandAsync(version, connection, program, arguments, [], CancellationToken.None), (_, _) => !changing && !IsCommandChanged, _ => string.Empty);
    }

    // --- its values

    public ObservableCollection<ConnectionValueLine> Values { get; } = [];

    public bool HasNoValues => Values.Count == 0;

    /// <summary>The value being entered; null while none is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEnteringValue), nameof(CanAddValue), nameof(CanAddValueHere))]
    public partial ConnectionValueEntry? ValueEntry { get; private set; }

    public bool IsEnteringValue => ValueEntry is not null;

    /// <summary>Another can be added: not while one is, which is what the button does. It stays while a value the connection has is entered.</summary>
    public bool CanAddValue => ValueEntry is not { AsksName: true };

    /// <summary>The values' heading: what a program is given in its environment, a web server is sent in headers.</summary>
    public string ValuesTitle => IsWeb ? ConnectionSentences.KeysTitle : ConnectionSentences.Environment;

    /// <summary>The same as the frame draws it, in capitals.</summary>
    public string ValuesHeading => ValuesTitle.ToUpperInvariant();

    public string NoValuesText => IsWeb ? ConnectionSentences.NoKeys : ConnectionSentences.NoValues;

    public string AddValueText => IsWeb ? ConnectionSentences.AddKey : ConnectionSentences.AddValue;

    public string AddValueName => $"{AddValueText} for {Called}";

    /// <summary>Which names it is given is in its file, and only the user's own is changed here.</summary>
    public bool CanAddValueHere => !IsProjects && CanAddValue && TakesKeys;

    public string KeptFor => IsWeb ? ConnectionSentences.KeysKeptFor(Called) : ConnectionSentences.KeptFor(Called);

    /// <summary>The command that is run now, as the question about a file shows one: numbered, so that no argument passes for two.</summary>
    public IReadOnlyList<QuestionLine> KeptForLines => IsWeb ? KeptForAddresses : ConnectionQuestionLines.OfCommand(Row.Command, Row.Arguments);

    /// <summary>Some were entered for another command: the user can say that they are for this one.</summary>
    public bool OffersKeptValues => Row.Values.Any(value => value.State == ConnectionValueState.ForAnotherCommand);

    public string UseKeptName => $"{UseKept} for {Called}";

    /// <summary>The one value that waits, which the user can enter anew in place of using it; several each have their own button in their rows.</summary>
    private ConnectionValueLine? HeldBack => Values.Where(line => line.IsHeldBack).ToArray() is [var one] ? one : null;

    public bool OffersNewValue => HeldBack is not null;

    public string EnterNewText => IsWeb ? ConnectionSentences.EnterKey : ConnectionSentences.Enter;

    public string EnterNewName => HeldBack is { } line ? $"{EnterNewText} in the place of the kept one: {line.Shown}" : EnterNewText;

    [RelayCommand]
    private void EnterNew() => HeldBack?.EnterCommand.Execute(null);

    [RelayCommand]
    private void AddValue() => Enter(new ConnectionValueEntry(this, null, replaces: false));

    internal void EnterValue(ConnectionValueRow value) => Enter(new ConnectionValueEntry(this, value, replaces: value.State != ConnectionValueState.Missing));

    private void Enter(ConnectionValueEntry entry)
    {
        ValueEntry?.Clear();
        _page.Say(null);
        ValueEntry = entry;
        _page.AskFocus(ConnectionsFocus.ValueField, entry);
        _page.Announce(entry.Reach);
    }

    /// <summary>A key is for the address that was there as it was asked for: with another, whoever changed it, what was typed goes, and that is said.</summary>
    private void CloseEntryOfAnotherAddress()
    {
        if (ValueEntry is { } entry && entry.Web?.Address != Row.Web?.Address)
        {
            // The keyboard isn't moved: the user can be typing in the address.
            entry.Clear();
            ValueEntry = null;
            _page.Say(ConnectionSentences.KeyEntryClosed);
        }
    }

    internal void CloseEntry(ConnectionValueEntry entry)
    {
        entry.Clear();
        if (ReferenceEquals(ValueEntry, entry))
        {
            ValueEntry = null;
            _page.AskFocus(ConnectionsFocus.Value, entry.FixedName);
        }
    }

    internal Task SaveValueAsync(ConnectionValueEntry entry, string name, Saffron.Contracts.Common.SecretText value)
    {
        ConnectionRef connection = Ref;
        SeenConnection seen = _page.See(Ref, Row with { Web = entry.Web }, sendsKey: true);
        return _page.ChangeAsync(seen, (settings, version) => settings.SaveValueAsync(version, connection, name, value, CancellationToken.None), change =>
        {
            entry.Answered();
            if (change.IsDone)
            {
                Replaced(name);

                // Another value typed or handed over since keeps its entry.
                if (entry.IsSettled)
                {
                    CloseEntry(entry);
                }

                return;
            }

            _page.SayOf(change, connection, entry.IsUntouched ? ConnectionSentences.ValueCleared : string.Empty);
            if (entry.IsSettled && ReferenceEquals(ValueEntry, entry))
            {
                _page.AskFocus(ConnectionsFocus.ValueField, entry, seen);
            }
        }, quiet: true);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task UseKeptValuesAsync()
    {
        ConnectionRef connection = Ref;
        SeenConnection seen = _page.See(Ref, Row, sendsKey: true);
        return _page.ChangeAsync(seen, (settings, version) => settings.UseKeptValuesAsync(version, connection, CancellationToken.None), change => FocusStart(change, seen));
    }

    internal Task DeleteValueAsync(ConnectionValueRow value)
    {
        ConnectionRef connection = Ref;

        // Whatever the connection runs by then: a value the user wants gone goes.
        SeenConnection seen = _page.See(connection);
        return _page.AskAsync(
            ConnectionsViewModel.DeleteValueRequest(value.Shown, Row.CallsRunning > 0),
            yes: 1,
            () => _page.ChangeAsync(seen, (settings, _) => settings.DeleteValueAsync(connection, value.Name, CancellationToken.None), _ => _page.AskFocus(ConnectionsFocus.Value, value.Name, seen)),
            seen);
    }

    internal Task RemoveValueAsync(ConnectionValueRow value)
    {
        ConnectionRef connection = Ref;
        SeenConnection seen = See();
        return _page.ChangeAsync(seen, (settings, version) => settings.RemoveValueNameAsync(version, connection, value.Name, CancellationToken.None), _ => _page.AskFocus(ConnectionsFocus.Value, seen: seen));
    }

    // --- folders

    /// <summary>The last start was refused for these, and the user can allow each.</summary>
    public ObservableCollection<ConnectionFolderRow> FoldersToAllow { get; } = [];

    public ObservableCollection<ConnectionFolderRow> AllowedFolders { get; } = [];

    public bool IsRefusedFolder => Row.FoldersToAllow.Count > 0;

    public bool HasAllowedFolders => Row.AllowedFolders.Count > 0;


    private Task AllowFolderAsync(ConnectionFolder folder)
    {
        ConnectionRef connection = Ref;
        SeenConnection seen = See();
        return _page.ChangeAsync(seen, (settings, version) => settings.AllowFolderAsync(version, connection, folder.Path, CancellationToken.None), change => FocusStart(change, seen));
    }

    private Task TakeBackFolderAsync(ConnectionFolder folder)
    {
        ConnectionRef connection = Ref;
        SeenConnection seen = See();
        return _page.ChangeAsync(seen, (settings, version) => settings.TakeBackFolderAsync(version, connection, folder.Path, CancellationToken.None), change => FocusStart(change, seen));
    }

    /// <summary>What the user sees of this connection now, for the press that is being made.</summary>
    private SeenConnection See() => _page.See(Ref, Row);

    private void FocusStart(ConnectionChange change, SeenConnection seen)
    {
        if (change.IsDone)
        {
            _page.AskFocus(ConnectionsFocus.StartButton, Ref, seen);
        }
    }

    // --- tools

    /// <summary>How many tools are drawn at a time: each holds the window for some milliseconds, and a server can have a hundred.</summary>
    private const int ToolsAtOnce = 10;

    public ObservableCollection<ConnectionToolLine> Tools { get; } = [];

    /// <summary>The names below are the server's: said once, over the list.</summary>
    public bool ShowsFromOutside => Row.Tools.Count > 0;

    public string ToolsNote
    {
        get
        {
            if (!Row.ToolsListed)
            {
                return IsWeb ? ConnectionSentences.ToolsNotListedYet : ConnectionSentences.ToolsNotListed;
            }

            List<string> notes = [];
            if (Row.Tools.Count == 0 && Row.ToolsLeftOut == 0)
            {
                notes.Add(ConnectionSentences.NoTools);
            }

            if (Row.ToolsLeftOut > 0)
            {
                notes.Add(ConnectionSentences.LeftOut(Row.ToolsLeftOut));
            }

            if (Row.HasMoreTools)
            {
                notes.Add(ConnectionSentences.MoreTools);
            }

            return string.Join(' ', notes);
        }
    }

    public bool ShowsToolsNote => ToolsNote.Length > 0;

    private bool _saidWhatAllowMeans;

    internal Task SetToolAsync(ConnectionToolLine line, ConnectionSwitch choice)
    {
        ConnectionRef connection = Ref;
        string tool = line.Row.Tool;
        string? definition = line.Row.Definition;
        line.Asked(choice);

        // It stands over the tools (DQ-324). To a screen reader it is said at the first Allow while this connection is on the page.
        if (choice == ConnectionSwitch.Allow && !_saidWhatAllowMeans)
        {
            _saidWhatAllowMeans = true;
            _page.Announce(ConnectionSentences.AllowMeans);
        }

        return _page.ChangeAsync(See(), (settings, version) => settings.SetToolAsync(version, connection, tool, choice, definition, CancellationToken.None), line.Answered);
    }

    // --- agents

    public ObservableCollection<ConnectionAgentChip> Agents { get; } = [];

    /// <summary>The agents' chips and, last, Add.</summary>
    public ObservableCollection<ConnectionChip> AgentChips { get; } = [];

    public bool HasNoAgents => Agents.Count == 0;

    /// <summary>A project's agent has it, which that project can rewrite (AC-26).</summary>
    public bool HasProjectAgent => Agents.Any(chip => chip.Agent.Root == ConnectionAgentRoot.Project);

    public PopoverList AgentMenu { get; } = new();

    [ObservableProperty]
    public partial bool IsAgentMenuOpen { get; private set; }

    public string AddAgentName => $"Give {Called} to an agent";

    /// <summary>
    /// The agents that can be given it, each with where it comes from (AC-8, AC-25): Saffron's own, those it ships and the user's, and then each
    /// project's; for a project's connection, that project's only.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ToggleAgentMenuAsync()
    {
        if (IsAgentMenuOpen)
        {
            CloseAgentMenu();
            return Task.CompletedTask;
        }

        int asked = ++_menuAsked;
        IThreadService threads = _page.Services.Threads;
        string?[] projects = Ref.ProjectId is string own ? [own] : [null, .. _page.Projects.OrderBy(project => project.Name, StringComparer.CurrentCultureIgnoreCase).Select(project => project.Id)];
        return Task.Run(async () =>
        {
            List<OfferedAgent> agents = [];
            try
            {
                foreach (string? project in projects)
                {
                    foreach (AgentChoice choice in await threads.ListAgentsAsync(project is null ? new ScratchpadSource() : new ProjectSource(project), CancellationToken.None).ConfigureAwait(false))
                    {
                        // What isn't a project's own is the same in each, and listed once.
                        if (choice.Kind == AgentChoiceKind.Agent && ConnectionSentences.AgentOf(choice.Origin, choice.Name, project) is { } agent && agents.All(there => there.Agent != agent))
                        {
                            agents.Add(new OfferedAgent(agent, choice));
                        }
                    }
                }
            }
#pragma warning disable CA1031 // The list says that they couldn't be read.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                Subscription.Faulted?.Invoke(exception);
            }

            await _page.OnUiAsync(() =>
            {
                if (asked == _menuAsked)
                {
                    OpenAgentMenu(agents);
                }

                return true;
            }).ConfigureAwait(false);
        });
    }

    /// <summary>An agent to choose, with what the engine says of it.</summary>
    private sealed record OfferedAgent(ConnectionAgentRef Agent, AgentChoice Choice);

    private static int PlaceOf(ConnectionAgentRoot root) => root switch
    {
        ConnectionAgentRoot.Assistant => 0,
        ConnectionAgentRoot.Saffron => 1,
        ConnectionAgentRoot.Home => 2,
        _ => 3,
    };

    private void OpenAgentMenu(List<OfferedAgent> agents)
    {
        List<PopoverItem> items = [];
        string? section = null;

        // In the order of the headings. A project's come last, so that nobody takes one of theirs for the user's.
        foreach ((ConnectionAgentRef agent, AgentChoice choice) in agents.OrderBy(offered => PlaceOf(offered.Agent.Root)))
        {
            string origin = ConnectionSentences.OriginOf(agent.Root, _page.ProjectNameOf(agent.ProjectId));
            if (section != origin)
            {
                section = origin;
                items.Add(PopoverItem.Section(origin));
            }

            // What a project's agent says of itself is the project's to write; what matters is said once, under them, and with each to a screen reader (AC-26, DQ-338).
            bool isProjects = agent.Root == ConnectionAgentRoot.Project;
            bool given = Row.Agents.Contains(agent);
            items.Add(PopoverItem.Option(
                ConnectionSentences.NameOf(agent),
                new RelayCommand(() => _ = SetAgentAsync(agent, !given)),
                isCurrent: given,
                detail: choice.Unavailable ?? (isProjects ? string.Empty : choice.Description ?? string.Empty),
                detailIsWarning: !choice.CanChoose,
                isEnabled: choice.CanChoose || given,
                said: isProjects ? ConnectionSentences.ProjectAgentWarning : string.Empty));
        }

        if (agents.Any(offered => offered.Agent.Root == ConnectionAgentRoot.Project))
        {
            items.Add(PopoverItem.Note(ConnectionSentences.ProjectAgentWarning));
        }

        AgentMenu.Show(ConnectionSentences.AgentsMenu, items.Count == 0 ? [PopoverItem.Empty(ConnectionSentences.AgentsUnread)] : items, width: Design.Metrics.Connections.AgentMenuWidth);
        IsAgentMenuOpen = true;
        _menuEscape ??= _page.Services.Keyboard.Register(EscapeChord, () =>
        {
            if (!IsAgentMenuOpen)
            {
                return false;
            }

            CloseAgentMenu();
            _page.AskFocus(ConnectionsFocus.AgentChip);
            return true;
        });
    }

    [RelayCommand]
    private void CloseAgentMenu()
    {
        _menuAsked++;
        _menuEscape?.Dispose();
        _menuEscape = null;
        IsAgentMenuOpen = false;
        AgentMenu.Clear();
    }

    internal Task SetAgentAsync(ConnectionAgentRef agent, bool given)
    {
        CloseAgentMenu();
        ConnectionRef connection = Ref;
        SeenConnection seen = See();
        return _page.ChangeAsync(seen, (settings, version) => settings.SetAgentAsync(version, connection, agent, given, CancellationToken.None), _ => _page.AskFocus(ConnectionsFocus.AgentChip, seen: seen));
    }

    // --- as it is now

    /// <param name="opened">It comes back to the page: what changed meanwhile is no news.</param>
    internal void Show(ConnectionRow row, bool opened = false)
    {
        ConnectionRow before = Row;
        bool changing = IsCommandChanged;
        bool changingAddress = IsAddressChanged;
        bool another = !SeenConnection.RunAlike(before, row);
        bool usersOwn = another && (row.Web is { } web ? before.Web is not null && _handedOverAddresses.Contains(web.Address)
            : _handedOver.Any(command => command.Command == row.Command && command.Arguments.SequenceEqual(row.Arguments, StringComparer.Ordinal)));
        if (CanStart && !CanStartWith(row) && !opened)
        {
            _page.AskFocus(ConnectionsFocus.StartGone);
        }

        string stateBefore = State;
        string signInBefore = SignIn.Said;
        bool changesSignIn = !opened && SignIn.ChangesButtons(row.SignIn);
        if (changesSignIn)
        {
            // Its buttons come and go with its state: the keyboard goes on with what is there after.
            _page.AskFocus(ConnectionsFocus.SignInChanging);
        }

        Row = row;
        SignIn.Show();
        if (changesSignIn)
        {
            _page.AskFocus(ConnectionsFocus.SignInChanged);
        }

        // Last: the dialog it can open has the keyboard then, and gives it back to what has it now.
        SignIn.Follow();
        if (another && !usersOwn)
        {
            // What was typed was for the command that was there: saving it now would undo a change the user hasn't seen, or give a value to another program.
            TakeCommand(row);
            AddressField.Take(row.Web);
            if (changing || changingAddress || ValueEntry is not null)
            {
                if (ValueEntry is { } entry)
                {
                    CloseEntry(entry);
                }

                _page.Say(row.Web is null ? ConnectionSentences.CommandReplaced : ConnectionSentences.AddressReplaced);
            }
        }
        else
        {
            CloseEntryOfAnotherAddress();
            if (!changing)
            {
                TakeCommand(row);
            }

            if (!changingAddress)
            {
                AddressField.Take(row.Web);
            }
        }

        ShowLists(row);
        OnPropertyChanged(nameof(CanChange));
        StartCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanStart));
        bool signInSays = SignIn.IsShown && SignIn.Said != signInBefore;
        if ((State != stateBefore || signInSays) && !opened)
        {
            _page.Announce($"{Called}: {State}" + (HasReason ? $". {Reason}" : string.Empty) + (signInSays ? $". {SignIn.Said}" : string.Empty));
        }
    }

    private void ShowLists(ConnectionRow row)
    {
        Listed.Sync(Values, row.Values, (line, value) => line.Name == value.Name, value => new ConnectionValueLine(this, value), (line, value) => line.Show(value));
        ShowOldValue();
        Listed.Sync(FoldersToAllow, row.FoldersToAllow, (line, folder) => line.Folder == folder, folder => new ConnectionFolderRow(this, folder, ConnectionSentences.AllowFolder, AllowFolderAsync, ConnectionWords.FolderRisk));
        Listed.Sync(AllowedFolders, row.AllowedFolders, (line, folder) => line.Folder == folder, folder => new ConnectionFolderRow(this, folder, ConnectionSentences.TakeBack, TakeBackFolderAsync));
        ShowPlainSettings(row);
        ShowTools(Math.Max(Tools.Count, ToolsAtOnce));
        Listed.Sync(Agents, row.Agents, (chip, agent) => chip.Agent == agent, agent => new ConnectionAgentChip(this, agent));
        Listed.Sync<ConnectionChip, ConnectionChip>(AgentChips, [.. Agents, _addAgent], ReferenceEquals, chip => chip);
        foreach (string changed in (string[])[nameof(HasNoValues), nameof(OffersNewValue), nameof(EnterNewText), nameof(EnterNewName)])
        {
            OnPropertyChanged(changed);
        }

        OnPropertyChanged(nameof(HasNoAgents));
        OnPropertyChanged(nameof(HasProjectAgent));
        if (ValueEntry is { FixedName: string name } entry && row.Values.All(value => value.Name != name))
        {
            CloseEntry(entry);
        }
    }

    /// <summary>The first <paramref name="count"/> now, and the rest a batch at a time with the window drawn in between.</summary>
    private void ShowTools(int count)
    {
        Listed.Sync(Tools, [.. Row.Tools.Take(count)], (line, tool) => line.Row.Tool == tool.Tool, tool => new ConnectionToolLine(this, tool), (line, tool) => line.Show(tool));
        if (Tools.Count < Row.Tools.Count && !_addsTools)
        {
            _addsTools = true;

            // Posted from another thread: a post from the UI thread's own runs at once there, before anything is drawn.
            IUiDispatcher ui = _page.Services.Ui;
            _ = Task.Run(() => ui.Post(() =>
            {
                _addsTools = false;
                ShowTools(Tools.Count + ToolsAtOnce);
            }));
        }
    }

    /// <summary>It is about to be drawn anew: only as many tools as are drawn at once, and <see cref="Show"/> brings the rest.</summary>
    internal void Fold()
    {
        while (Tools.Count > ToolsAtOnce)
        {
            Tools.RemoveAt(Tools.Count - 1);
        }
    }

    /// <summary>It leaves the page: nothing typed as a value stays, and no list stays open. What was typed as a command does.</summary>
    internal void Leave()
    {
        _saidWhatAllowMeans = false;
        ValueEntry?.Clear();
        ValueEntry = null;
        SignIn.Leave();
        Form.Leave();
        CloseAgentMenu();
    }
}
