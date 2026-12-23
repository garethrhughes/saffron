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
    private readonly Once _start = new();
    private readonly Once _saveCommand = new();
    private readonly ConnectionAddAgentChip _addAgent;

    internal ConnectionDetailViewModel(ConnectionsViewModel page, ConnectionRow row)
    {
        _page = page;
        Row = row;
        CommandText = row.Command;
        ArgumentsText = ConnectionArguments.Join(row.Arguments);
        _addAgent = new ConnectionAddAgentChip(this);
        ShowLists(row);
    }

    public ConnectionRef Ref => Row.Ref;

    public string Name => Row.Ref.Id;

    /// <summary>The page this is on: what is true of the whole file is bound there.</summary>
    public ConnectionsViewModel Page => _page;

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(Mark), nameof(StateMark), nameof(IsRunning), nameof(IsFailed), nameof(State), nameof(Reason), nameof(HasReason), nameof(StartText), nameof(StartName), nameof(CanStart), nameof(CanEditCommand), nameof(HoldsCommand), nameof(CommandLines),
        nameof(IsCommandChanged), nameof(OffersKeptValues), nameof(IsRefusedFolder), nameof(ShowsToolsNote), nameof(ToolsNote), nameof(ShowsFromOutside), nameof(HasAllowedFolders), nameof(HasFolders))]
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

    public string StartName => $"{StartText} {Name}";

    public string RemoveName => $"{ConnectionSentences.Remove} {Name}";

    /// <summary>Not while a start could only be refused: a value it lacks, a folder it isn't allowed, or a system where nothing runs.</summary>
    public bool CanStart => _page.CanRun
        && Row.State != ConnectionRunState.NeedsAnswer
        && !(Row.State == ConnectionRunState.NeedsValue && Row.Values.Any(value => value.State is ConnectionValueState.Missing or ConnectionValueState.ForAnotherCommand));

    [RelayCommand(CanExecute = nameof(CanStart), AllowConcurrentExecutions = true)]
    private Task StartAsync() => _start.Run(() => RestartAsync(cutOffCalls: false));

    private Task RestartAsync(bool cutOffCalls)
    {
        ConnectionRef connection = Ref;
        return _page.ChangeAsync((settings, _) => settings.RestartAsync(connection, cutOffCalls, CancellationToken.None), change =>
        {
            if (change.Outcome == ConnectionChangeOutcome.CallsRunning && !cutOffCalls)
            {
                _ = _page.AskAsync(
                    new DialogRequest(
                        $"{ConnectionSentences.Restart} {Name}?",
                        [new DialogRun(Name, DialogRunStyle.Strong), new DialogRun(ConnectionSentences.RestartBody)],
                        [],
                        [new DialogButton(ConnectionSentences.Cancel, DialogButtonKind.Ghost), new DialogButton(ConnectionSentences.RestartAnyway, DialogButtonKind.Danger)],
                        FocusedButton: 0,
                        CancelButton: 0),
                    yes: 1,
                    () => RestartAsync(cutOffCalls: true));
            }
            else if (!change.IsDone)
            {
                _page.Say(ConnectionSentences.Of(change));
            }
        }, quiet: true);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task RemoveAsync()
    {
        ConnectionRef connection = Ref;
        return _page.AskAsync(
            new DialogRequest(
                $"{ConnectionSentences.Remove} {Name}?",
                [new DialogRun(Name, DialogRunStyle.Strong), new DialogRun(ConnectionSentences.RemoveBody)],
                Row.CallsRunning > 0 ? [[new DialogRun(ConnectionSentences.CutsOff)]] : [],
                [new DialogButton(ConnectionSentences.Cancel, DialogButtonKind.Ghost), new DialogButton(ConnectionSentences.Remove, DialogButtonKind.Danger)],
                FocusedButton: 0,
                CancelButton: 0),
            yes: 1,
            () => _page.ChangeAsync((settings, version) => settings.RemoveAsync(version, connection, CancellationToken.None), change =>
            {
                if (change.IsDone || change.Outcome == ConnectionChangeOutcome.ValueNotDeleted)
                {
                    _page.AskFocus(ConnectionsFocus.AddButton);
                }
            }));
    }

    // --- the command

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCommandChanged))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommandCommand))]
    public partial string CommandText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCommandChanged), nameof(ArgumentLines))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommandCommand))]
    public partial string ArgumentsText { get; set; }

    /// <summary>How many lines the arguments take, at least one: the field is as high.</summary>
    public int ArgumentLines => ArgumentsText.Count(character => character == '\n') + 1;

    public bool CanEditCommand => Row.CanEditCommand && ConnectionArguments.CanBeLines(Row.Arguments);

    public bool HoldsCommand => !CanEditCommand;

    /// <summary>The command and its arguments as drawn, one on each line, where they can't be changed here.</summary>
    public string CommandLines => string.Join('\n', Row.Arguments.Prepend(Row.Command));

    public string CommandName => $"{ConnectionSentences.CommandLabel} of {Name}";

    public string ArgumentsName => $"{ConnectionSentences.ArgumentsLabel} of {Name}, one on each line";

    public bool IsCommandChanged => CanEditCommand
        && (!string.Equals(CommandText.Trim(), Row.Command, StringComparison.Ordinal) || !ConnectionArguments.Parse(ArgumentsText).SequenceEqual(Row.Arguments, StringComparer.Ordinal));

    public string SaveCommandName => $"Save the command of {Name}";

    public string CancelCommandName => $"Cancel changing the command of {Name}";

    [RelayCommand(CanExecute = nameof(IsCommandChanged), AllowConcurrentExecutions = true)]
    private Task SaveCommandAsync() => _saveCommand.Run(HandOverCommandAsync);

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
        return _page.ChangeAsync((settings, version) => settings.SetCommandAsync(version, connection, command, arguments, CancellationToken.None), change =>
        {
            if (change.IsDone)
            {
                // The engine's state follows; until then this is what the file has.
                Row = Row with { Command = command, Arguments = arguments };
                TakeCommand(Row);
                _page.AskFocus(ConnectionsFocus.StartButton, Ref);
            }
        });
    }

    [RelayCommand]
    private void CancelCommand()
    {
        TakeCommand(Row);
        _page.AskFocus(ConnectionsFocus.StartButton, Ref);
    }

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
    [NotifyPropertyChangedFor(nameof(IsEnteringValue))]
    public partial ConnectionValueEntry? ValueEntry { get; private set; }

    public bool IsEnteringValue => ValueEntry is not null;

    public string AddValueName => $"{ConnectionSentences.AddValue} for {Name}";

    /// <summary>Some were entered for another command: the user can say that they are for this one.</summary>
    public bool OffersKeptValues => Row.Values.Any(value => value.State == ConnectionValueState.ForAnotherCommand);

    public string UseKeptName => $"{ConnectionSentences.UseKept} for {Name}";

    [RelayCommand]
    private void AddValue() => Enter(new ConnectionValueEntry(this, null, replaces: false));

    internal void EnterValue(ConnectionValueRow value) => Enter(new ConnectionValueEntry(this, value.Name, replaces: value.State != ConnectionValueState.Missing));

    private void Enter(ConnectionValueEntry entry)
    {
        ValueEntry?.Clear();
        _page.Say(null);
        ValueEntry = entry;
        _page.AskFocus(ConnectionsFocus.ValueField, entry);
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
        return _page.ChangeAsync((settings, version) => settings.SaveValueAsync(version, connection, name, value, CancellationToken.None), change =>
        {
            if (change.IsDone)
            {
                CloseEntry(entry);
            }
            else
            {
                _page.Say($"{ConnectionSentences.Of(change)} {ConnectionSentences.ValueCleared}");
                _page.AskFocus(ConnectionsFocus.ValueField, entry);
            }
        }, quiet: true);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task UseKeptValuesAsync()
    {
        ConnectionRef connection = Ref;
        return _page.ChangeAsync((settings, version) => settings.UseKeptValuesAsync(version, connection, CancellationToken.None), change => FocusStart(change));
    }

    internal Task DeleteValueAsync(ConnectionValueRow value)
    {
        ConnectionRef connection = Ref;
        return _page.AskAsync(
            new DialogRequest(
                ConnectionSentences.DeleteValueTitle,
                [new DialogRun(value.Name, DialogRunStyle.Literal), new DialogRun(ConnectionSentences.DeleteValueBody)],
                Row.CallsRunning > 0 ? [[new DialogRun(ConnectionSentences.CutsOff)]] : [],
                [new DialogButton(ConnectionSentences.Cancel, DialogButtonKind.Ghost), new DialogButton(ConnectionSentences.Delete, DialogButtonKind.Danger)],
                FocusedButton: 0,
                CancelButton: 0),
            yes: 1,
            () => _page.ChangeAsync((settings, _) => settings.DeleteValueAsync(connection, value.Name, CancellationToken.None), _ => _page.AskFocus(ConnectionsFocus.Value, value.Name)));
    }

    internal Task RemoveValueAsync(ConnectionValueRow value)
    {
        ConnectionRef connection = Ref;
        return _page.ChangeAsync((settings, version) => settings.RemoveValueNameAsync(version, connection, value.Name, CancellationToken.None), _ => _page.AskFocus(ConnectionsFocus.Value));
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
        return _page.ChangeAsync((settings, version) => settings.AllowFolderAsync(version, connection, folder.Path, CancellationToken.None), change => FocusStart(change));
    }

    private Task TakeBackFolderAsync(ConnectionFolder folder)
    {
        ConnectionRef connection = Ref;
        return _page.ChangeAsync((settings, version) => settings.TakeBackFolderAsync(version, connection, folder.Path, CancellationToken.None), change => FocusStart(change));
    }

    private void FocusStart(ConnectionChange change)
    {
        if (change.IsDone)
        {
            _page.AskFocus(ConnectionsFocus.StartButton, Ref);
        }
    }

    // --- tools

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

        return _page.ChangeAsync((settings, version) => settings.SetToolAsync(version, connection, tool, choice, definition, CancellationToken.None), line.Answered);
    }

    // --- agents

    public ObservableCollection<ConnectionAgentChip> Agents { get; } = [];

    /// <summary>The agents' chips and, last, Add.</summary>
    public ObservableCollection<ConnectionChip> AgentChips { get; } = [];

    public bool HasNoAgents => Agents.Count == 0;

    public PopoverList AgentMenu { get; } = new();

    [ObservableProperty]
    public partial bool IsAgentMenuOpen { get; private set; }

    public string AddAgentName => $"Give {Name} to an agent";

    /// <summary>The agents a thread of the Scratchpad could have, each with where it comes from (AC-8): Saffron's own, those it ships, and the user's.</summary>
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
        return Task.Run(async () =>
        {
            IReadOnlyList<AgentChoice>? agents = null;
            try
            {
                agents = await threads.ListAgentsAsync(new ScratchpadSource(), CancellationToken.None).ConfigureAwait(false);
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

    private void OpenAgentMenu(IReadOnlyList<AgentChoice>? agents)
    {
        List<PopoverItem> items = [];
        ConnectionAgentRoot? section = null;
        foreach (AgentChoice choice in agents ?? [])
        {
            if (choice.Kind != AgentChoiceKind.Agent || ConnectionSentences.AgentOf(choice.Origin, choice.Name) is not { } agent)
            {
                continue;
            }

            if (section != agent.Root)
            {
                section = agent.Root;
                items.Add(PopoverItem.Section(ConnectionSentences.OriginOf(agent.Root)));
            }

            bool given = Row.Agents.Contains(agent);
            items.Add(PopoverItem.Option(
                ConnectionSentences.NameOf(agent),
                new RelayCommand(() => _ = SetAgentAsync(agent, !given)),
                isCurrent: given,
                detail: choice.Unavailable ?? choice.Description ?? string.Empty,
                detailIsWarning: !choice.CanChoose,
                trailing: ConnectionSentences.OriginOf(agent.Root),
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
        return _page.ChangeAsync((settings, version) => settings.SetAgentAsync(version, connection, agent, given, CancellationToken.None), _ => _page.AskFocus(ConnectionsFocus.AgentChip));
    }

    // --- as it is now

    internal void Show(ConnectionRow row)
    {
        ConnectionRow before = Row;
        bool changing = IsCommandChanged;
        bool another = !string.Equals(before.Command, row.Command, StringComparison.Ordinal) || !before.Arguments.SequenceEqual(row.Arguments, StringComparer.Ordinal);
        Row = row;
        if (another || !changing)
        {
            // What was typed was for the command that was there: saving it now would undo a change the user hasn't seen.
            TakeCommand(row);
            if (another && changing)
            {
                _page.Say(ConnectionSentences.CommandReplaced);
            }
        }

        ShowLists(row);
        StartCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanStart));
        if (before.State != row.State)
        {
            _page.Announce($"{Name}: {State}" + (HasReason ? $". {Reason}" : string.Empty));
        }
    }

    private void ShowLists(ConnectionRow row)
    {
        Listed.Sync(Values, row.Values, (line, value) => line.Name == value.Name, value => new ConnectionValueLine(this, value), (line, value) => line.Show(value));
        Listed.Sync(FoldersToAllow, row.FoldersToAllow, (line, folder) => line.Folder == folder, folder => new ConnectionFolderRow(_page, folder, ConnectionSentences.Allow, AllowFolderAsync));
        Listed.Sync(AllowedFolders, row.AllowedFolders, (line, folder) => line.Folder == folder, folder => new ConnectionFolderRow(_page, folder, ConnectionSentences.TakeBack, TakeBackFolderAsync));
        Listed.Sync(Tools, row.Tools, (line, tool) => line.Row.Tool == tool.Tool, tool => new ConnectionToolLine(this, tool), (line, tool) => line.Show(tool));
        Listed.Sync(Agents, row.Agents, (chip, agent) => chip.Agent == agent, agent => new ConnectionAgentChip(this, agent));
        Listed.Sync<ConnectionChip, ConnectionChip>(AgentChips, [.. Agents, _addAgent], ReferenceEquals, chip => chip);
        OnPropertyChanged(nameof(HasNoValues));
        OnPropertyChanged(nameof(HasNoAgents));
        if (ValueEntry is { FixedName: string name } entry && row.Values.All(value => value.Name != name))
        {
            CloseEntry(entry);
        }
    }

    /// <summary>It leaves the page: nothing typed as a value stays, and no list stays open.</summary>
    internal void Leave()
    {
        ValueEntry?.Clear();
        ValueEntry = null;
        CloseAgentMenu();
    }
}
