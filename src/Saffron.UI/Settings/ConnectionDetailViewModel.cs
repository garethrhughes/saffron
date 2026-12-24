using System.Collections.ObjectModel;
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
    private readonly Once _saveCommand = new();
    private readonly ConnectionAddAgentChip _addAgent;

    internal ConnectionDetailViewModel(ConnectionsViewModel page, ConnectionRow row)
    {
        _page = page;
        Project = page.ProjectNameOf(row.Ref.ProjectId);
        Called = page.Called(row.Ref);
        Row = row;
        CommandText = row.Command;
        ArgumentsText = ConnectionArguments.Join(row.Arguments);
        _addAgent = new ConnectionAddAgentChip(this);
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
        nameof(IsCommandChanged), nameof(KeptForLines), nameof(OffersKeptValues), nameof(IsRefusedFolder), nameof(ShowsToolsNote), nameof(ToolsNote), nameof(ShowsFromOutside), nameof(HasAllowedFolders), nameof(HasFolders))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(SaveCommandCommand))]
    public partial ConnectionRow Row { get; private set; }

    // --- the header

    public StatusMarkKind Mark => ConnectionSentences.MarkOf(Row.State);

    /// <summary>The mark beside the state in the header, where the frame draws a running server's as a tick.</summary>
    public StatusMarkKind StateMark => Row.State == ConnectionRunState.Running ? StatusMarkKind.Done : Mark;

    public bool IsRunning => Row.State == ConnectionRunState.Running;

    public bool IsFailed => Row.State == ConnectionRunState.Failed;

    public string State => ConnectionSentences.StateOf(Row.State);

    /// <summary>Why it is in its state. What needs a value or an answer is said where it is given.</summary>
    public string Reason => Row.State switch
    {
        ConnectionRunState.Failed => Row.Problem ?? string.Empty,
        ConnectionRunState.NeedsValue => Row.Values.Any(value => value.State == ConnectionValueState.Unknown) ? ConnectionSentences.NeedsUnlock : ConnectionSentences.NeedsValueReason,
        _ => string.Empty,
    };

    public bool HasReason => Reason.Length > 0;

    private bool IsUp => Row.State is ConnectionRunState.Running or ConnectionRunState.Starting;

    public string StartText => IsUp ? ConnectionSentences.Restart : ConnectionSentences.Start;

    public string StartName => $"{StartText} {Called}";

    public string RemoveName => $"{ConnectionSentences.Remove} {Called}";

    /// <summary>Not while a start could only be refused: a value it lacks, a folder it isn't allowed, or a system where nothing runs.</summary>
    public bool CanStart => _page.CanRun
        && Row.State != ConnectionRunState.NeedsAnswer
        && !(Row.State == ConnectionRunState.NeedsValue && Row.Values.Any(value => value.State is ConnectionValueState.Missing or ConnectionValueState.ForAnotherCommand));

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
                        $"{ConnectionSentences.Restart} {Called}?",
                        [new DialogRun(Called, DialogRunStyle.Strong), new DialogRun(ConnectionSentences.RestartBody)],
                        [],
                        [new DialogButton(ConnectionSentences.Cancel, DialogButtonKind.Ghost), new DialogButton(ConnectionSentences.RestartAnyway, DialogButtonKind.Danger)],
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
                [new DialogRun(Called, DialogRunStyle.Strong), new DialogRun(ConnectionSentences.RemoveBody)],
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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCommandChanged))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommandCommand))]
    public partial string CommandText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCommandChanged))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommandCommand))]
    public partial string ArgumentsText { get; set; }

    public bool CanEditCommand => !IsProjects && Row.CanEditCommand && ConnectionArguments.CanBeLines(Row.Arguments);

    public bool HoldsCommand => !CanEditCommand;

    /// <summary>The command and its arguments as drawn, one on each line, where they can't be changed here.</summary>
    public string CommandLines => string.Join('\n', Row.Arguments.Prepend(Row.Command));

    /// <summary>Why it can't be changed here.</summary>
    public string HeldText => IsProjects ? ConnectionSentences.CommandIsTheProjects : ConnectionSentences.CommandHeld;

    public string CommandName => $"{ConnectionSentences.CommandLabel} of {Called}";

    public string ArgumentsName => $"{ConnectionSentences.ArgumentsLabel} of {Called}, one on each line";

    public bool IsCommandChanged => CanEditCommand
        && (!string.Equals(CommandText.Trim(), Row.Command, StringComparison.Ordinal) || !ConnectionArguments.Parse(ArgumentsText).SequenceEqual(Row.Arguments, StringComparer.Ordinal));

    public string SaveCommandName => $"Save the command of {Called}";

    public string CancelCommandName => $"Cancel changing the command of {Called}";

    [RelayCommand(CanExecute = nameof(IsCommandChanged), AllowConcurrentExecutions = true)]
    private Task SaveCommandAsync() => _saveCommand.Run(HandOverCommandAsync, (CommandText, ArgumentsText));

    private Task HandOverCommandAsync()
    {
        string command = CommandText.Trim();
        if (command.Length == 0)
        {
            _page.Say(ConnectionSentences.CommandMissing);
            return Task.CompletedTask;
        }

        ConnectionRef connection = Ref;
        IReadOnlyList<string> arguments = ConnectionArguments.Parse(ArgumentsText);
        (string, string) typed = (CommandText, ArgumentsText);
        SeenConnection seen = See();
        _handedOver.Add((command, arguments));
        return _page.ChangeAsync(seen, (settings, version) => settings.SetCommandAsync(version, connection, command, arguments, CancellationToken.None), change =>
        {
            _handedOver.RemoveAt(0);
            if (!change.IsDone)
            {
                return;
            }

            // The engine's state follows; until then this is what the file has. What was typed since stays.
            _page.TookCommand(seen, command, arguments);
            bool untouched = !IsCommandChanged;
            if (seen.Runs(Row))
            {
                Row = Row with { Command = command, Arguments = arguments };
            }

            if ((CommandText, ArgumentsText) == typed)
            {
                TakeCommand(Row);
                _page.AskFocus(ConnectionsFocus.StartButton, Ref, seen);
            }
            else if (untouched)
            {
                // The file was changed and put back while this waited: the fields hold what it had, which nobody typed.
                TakeCommand(Row);
            }
        });
    }

    [RelayCommand]
    private void CancelCommand()
    {
        TakeCommand(Row);
        _page.AskFocus(ConnectionsFocus.StartButton, Ref);
    }

    /// <summary>What was typed as its command is let go.</summary>
    internal void Forget() => TakeCommand(Row);

    private void TakeCommand(ConnectionRow row)
    {
        CommandText = row.Command;
        ArgumentsText = ConnectionArguments.Join(row.Arguments);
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

    public string AddValueName => $"{ConnectionSentences.AddValue} for {Called}";

    /// <summary>Which names it is given is in its file, and only the user's own is changed here.</summary>
    public bool CanAddValueHere => !IsProjects && CanAddValue;

    public string KeptFor => ConnectionSentences.KeptFor(Called);

    /// <summary>The command that is run now, as the question about a file shows one: numbered, so that no argument passes for two.</summary>
    public IReadOnlyList<QuestionLine> KeptForLines => ConnectionQuestionLines.OfCommand(Row.Command, Row.Arguments);

    /// <summary>Some were entered for another command: the user can say that they are for this one.</summary>
    public bool OffersKeptValues => Row.Values.Any(value => value.State == ConnectionValueState.ForAnotherCommand);

    public string UseKeptName => $"{ConnectionSentences.UseKept} for {Called}";

    [RelayCommand]
    private void AddValue() => Enter(new ConnectionValueEntry(this, null, replaces: false));

    internal void EnterValue(ConnectionValueRow value) => Enter(new ConnectionValueEntry(this, value.Name, replaces: value.State != ConnectionValueState.Missing));

    private void Enter(ConnectionValueEntry entry)
    {
        ValueEntry?.Clear();
        _page.Say(null);
        ValueEntry = entry;
        _page.AskFocus(ConnectionsFocus.ValueField, entry);
        _page.Announce(entry.Reach);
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
        SeenConnection seen = See();
        return _page.ChangeAsync(seen, (settings, version) => settings.SaveValueAsync(version, connection, name, value, CancellationToken.None), change =>
        {
            entry.Answered();
            if (change.IsDone)
            {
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
        SeenConnection seen = See();
        return _page.ChangeAsync(seen, (settings, version) => settings.UseKeptValuesAsync(version, connection, CancellationToken.None), change => FocusStart(change, seen));
    }

    internal Task DeleteValueAsync(ConnectionValueRow value)
    {
        ConnectionRef connection = Ref;

        // Whatever the connection runs by then: a value the user wants gone goes.
        SeenConnection seen = _page.See(connection);
        return _page.AskAsync(
            ConnectionsViewModel.DeleteValueRequest(value.Name, Row.CallsRunning > 0),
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

    public bool HasFolders => IsRefusedFolder || HasAllowedFolders;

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
                return ConnectionSentences.ToolsNotListed;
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

    internal Task SetToolAsync(ConnectionToolLine line, ConnectionSwitch choice)
    {
        ConnectionRef connection = Ref;
        string tool = line.Row.Tool;
        string? definition = line.Row.Definition;
        line.Asked(choice);

        // Said once, beside the switch that was set (AC-7): the first Allow while this connection is on the page.
        if (choice == ConnectionSwitch.Allow && !Tools.Any(each => each.SaysWhatAllowMeans))
        {
            line.SaysWhatAllowMeans = true;
            _page.Announce(ConnectionSentences.AllowMeans);
        }
        else if (choice != ConnectionSwitch.Allow)
        {
            line.SaysWhatAllowMeans = false;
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

    private void OpenAgentMenu(List<OfferedAgent> agents)
    {
        List<PopoverItem> items = [];
        string? section = null;

        // A project's come last, so that nobody takes one of theirs for the user's.
        foreach ((ConnectionAgentRef agent, AgentChoice choice) in agents.OrderBy(offered => offered.Agent.Root == ConnectionAgentRoot.Project))
        {
            string origin = ConnectionSentences.OriginOf(agent.Root, _page.ProjectNameOf(agent.ProjectId));
            if (section != origin)
            {
                section = origin;
                items.Add(PopoverItem.Section(origin));
            }

            // What a project's agent says of itself is the project's to write; what matters is said in its place (AC-26).
            string said = agent.Root == ConnectionAgentRoot.Project ? ConnectionSentences.ProjectAgentWarning : choice.Description ?? string.Empty;
            bool given = Row.Agents.Contains(agent);
            items.Add(PopoverItem.Option(
                ConnectionSentences.NameOf(agent),
                new RelayCommand(() => _ = SetAgentAsync(agent, !given)),
                isCurrent: given,
                detail: choice.Unavailable ?? said,
                detailIsWarning: !choice.CanChoose,
                trailing: origin,
                isEnabled: choice.CanChoose || given));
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
        bool another = !string.Equals(before.Command, row.Command, StringComparison.Ordinal) || !before.Arguments.SequenceEqual(row.Arguments, StringComparer.Ordinal);
        bool usersOwn = another && _handedOver.Any(command => command.Command == row.Command && command.Arguments.SequenceEqual(row.Arguments, StringComparer.Ordinal));
        Row = row;
        if (another && !usersOwn)
        {
            // What was typed was for the command that was there: saving it now would undo a change the user hasn't seen, or give a value to another program.
            TakeCommand(row);
            if (changing || ValueEntry is not null)
            {
                if (ValueEntry is { } entry)
                {
                    CloseEntry(entry);
                }

                _page.Say(ConnectionSentences.CommandReplaced);
            }
        }
        else if (!changing)
        {
            TakeCommand(row);
        }

        ShowLists(row);
        OnPropertyChanged(nameof(CanChange));
        StartCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanStart));
        if (before.State != row.State && !opened)
        {
            _page.Announce($"{Called}: {State}" + (HasReason ? $". {Reason}" : string.Empty));
        }
    }

    private void ShowLists(ConnectionRow row)
    {
        Listed.Sync(Values, row.Values, (line, value) => line.Name == value.Name, value => new ConnectionValueLine(this, value), (line, value) => line.Show(value));
        Listed.Sync(FoldersToAllow, row.FoldersToAllow, (line, folder) => line.Folder == folder, folder => new ConnectionFolderRow(this, folder, ConnectionSentences.Allow, AllowFolderAsync, ConnectionWords.FolderRisk));
        Listed.Sync(AllowedFolders, row.AllowedFolders, (line, folder) => line.Folder == folder, folder => new ConnectionFolderRow(this, folder, ConnectionSentences.TakeBack, TakeBackFolderAsync));
        ShowTools(Math.Max(Tools.Count, ToolsAtOnce));
        Listed.Sync(Agents, row.Agents, (chip, agent) => chip.Agent == agent, agent => new ConnectionAgentChip(this, agent));
        Listed.Sync<ConnectionChip, ConnectionChip>(AgentChips, [.. Agents, _addAgent], ReferenceEquals, chip => chip);
        OnPropertyChanged(nameof(HasNoValues));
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
        foreach (ConnectionToolLine line in Tools)
        {
            line.SaysWhatAllowMeans = false;
        }

        ValueEntry?.Clear();
        ValueEntry = null;
        CloseAgentMenu();
    }
}
