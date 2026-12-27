using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;

namespace Saffron.UI.Settings;

/// <summary>A value the connection lists: its name and whether there is one, never anything of it (AC-12).</summary>
public sealed partial class ConnectionValueLine : ObservableObject
{
    public ConnectionValueLine(ConnectionDetailViewModel connection, ConnectionValueRow row)
    {
        Row = row;
        EnterCommand = new RelayCommand(() => connection.EnterValue(Row));
        DropCommand = new AsyncRelayCommand(
            () => Row.State == ConnectionValueState.Missing ? connection.RemoveValueAsync(Row) : connection.DeleteValueAsync(Row),
            AsyncRelayCommandOptions.AllowConcurrentExecutions);
        Connection = connection;
    }

    public ConnectionDetailViewModel Connection { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(State), nameof(IsHeldBack), nameof(Shown), nameof(EnterText), nameof(EnterName), nameof(DropText), nameof(DropName), nameof(DropsInFile), nameof(OffersDrop))]
    public partial ConnectionValueRow Row { get; set; }

    /// <summary>The engine's name for it.</summary>
    public string Name => Row.Name;

    /// <summary>The name to draw: a header's as its file has it.</summary>
    public string Shown => Row.Shown;

    /// <summary>It waits for the user: it was entered for something else.</summary>
    public bool IsHeldBack => Row.State == ConnectionValueState.ForAnotherCommand;

    public string State => ConnectionSentences.ValueStateOf(Row.State, Connection.IsWeb);

    public string EnterText => Row.State != ConnectionValueState.Missing ? ConnectionSentences.Replace : Connection.IsWeb ? ConnectionSentences.EnterKey : ConnectionSentences.Enter;

    private string What => Connection.IsWeb ? "key in" : "value of";

    /// <summary>The same press from where an old value is to be replaced (DQ-353), named by what it replaces.</summary>
    public string ReplaceText => ConnectionSentences.ReplaceOld(Name);

    public string ReplaceOldName => $"{ReplaceText}: the old value was in a plain file";

    public string EnterName => $"{(Row.State == ConnectionValueState.Missing ? "Enter" : "Replace")} the {What} {Shown} for {Connection.Called}";

    /// <summary>Delete for a value that is there; with none, its name can go from the connection.</summary>
    public string DropText => Row.State == ConnectionValueState.Missing ? ConnectionSentences.Remove : ConnectionSentences.Delete;

    public string DropName => Row.State == ConnectionValueState.Missing ? $"Remove {Shown} from {Connection.Called}" : $"Delete the {What} {Shown} for {Connection.Called}";

    /// <summary>Its last press writes the file, so it waits for a file without a mistake.</summary>
    public bool DropsInFile => Row.State == ConnectionValueState.Missing;

    public bool CanDrop => Connection.CanChange || !DropsInFile;

    /// <summary>A name with no value goes only from the user's own file.</summary>
    public bool OffersDrop => !(DropsInFile && Connection.IsProjects);

    /// <summary>Whose page it is, for the width.</summary>
    public ConnectionsViewModel Page => Connection.Page;

    public string DesignId => $"div:value {Shown}";

    internal void Show(ConnectionValueRow row)
    {
        Row = row;
        OnPropertyChanged(nameof(CanDrop));

        // The connection can have become the other kind, with a value of the same name.
        foreach (string name in (string[])[nameof(State), nameof(EnterText), nameof(EnterName), nameof(DropName)])
        {
            OnPropertyChanged(name);
        }
    }

    public IRelayCommand EnterCommand { get; }

    public IAsyncRelayCommand DropCommand { get; }
}

/// <summary>
/// A value being entered. The text is in the masked field until Save, which hands it over and empties the field in the same step; it is never
/// shown, and never kept when the entry closes, whatever closes it.
/// </summary>
public sealed partial class ConnectionValueEntry(ConnectionDetailViewModel connection, ConnectionValueRow? value, bool replaces) : ObservableObject
{
    /// <summary>The value this is for; null for one of a new name.</summary>
    public string? FixedName { get; } = value?.Name;

    public bool AsksName => FixedName is null;

    /// <summary>The web server it was opened for, which <see cref="Reach"/> names; null for a program's.</summary>
    internal ConnectionWebRow? Web { get; } = connection.Row.Web;

    public string Title { get; } = value is null ? connection.AddValueText : replaces ? $"Replace {value.Shown}" : $"Enter {value.Shown}";

    /// <summary>What a value can reach, whole and over the field (AC-13).</summary>
    public string Reach { get; } = connection.Row.Web is { } web ? ConnectionWords.KeyReach(web.Host) : ConnectionWords.ValueReach;

    /// <summary>The same, a point for each fact (DQ-315).</summary>
    public IReadOnlyList<string> ReachPoints { get; } = ConnectionSentences.Points(connection.Row.Web is { } site ? ConnectionWords.KeyReach(site.Host) : ConnectionWords.ValueReach);

    public bool Replaces { get; } = replaces;

    public string ReplaceText { get; } = connection.IsWeb ? ConnectionSentences.ReplaceKeyText : ConnectionSentences.ReplaceText;

    public string NameLabel { get; } = connection.IsWeb ? ConnectionSentences.HeaderLabel : ConnectionSentences.ValueNameLabel;

    public string ValueLabel { get; } = connection.IsWeb ? ConnectionSentences.KeyLabel : ConnectionSentences.ValueLabel;

    /// <summary>In which form the typed key will be sent, without it (feature 0042, AC-16); empty when there is nothing to say.</summary>
    public string SentAs => connection.IsWeb ? ConnectionSentences.SentAs(FixedName ?? NameText.Trim(), ValueText) : string.Empty;

    public bool HasSentAs => SentAs.Length > 0;

    public string FieldName { get; } = value is null ? $"{(connection.IsWeb ? ConnectionSentences.KeyLabel : ConnectionSentences.ValueLabel)} for {connection.Called}, hidden"
        : connection.IsWeb ? $"{ConnectionSentences.KeyLabel} in {value.Shown} for {connection.Called}, hidden" : $"Value of {value.Shown} for {connection.Called}, hidden";

    public string NameFieldName { get; } = $"{(connection.IsWeb ? ConnectionSentences.HeaderLabel : ConnectionSentences.ValueNameLabel)} for {connection.Called}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SentAs), nameof(HasSentAs))]
    public partial string NameText { get; set; } = string.Empty;

    /// <summary>What the masked field holds.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SentAs), nameof(HasSentAs))]
    public partial string ValueText { get; set; } = string.Empty;

    public string SaveName { get; } = $"Save the {(connection.IsWeb ? "key" : "value")} for {connection.Called}";

    public string CancelName { get; } = $"Cancel entering a {(connection.IsWeb ? "key" : "value")} for {connection.Called}";

    // How many values handed over from here the engine still has.
    private int _waiting;
    private Task _save = Task.CompletedTask;
    private string _handedOver = string.Empty;

    /// <summary>Nothing was typed here since the last hand-over, and that is answered.</summary>
    internal bool IsSettled => _waiting == 0 && IsUntouched;

    internal bool IsUntouched => ValueText.Length == 0 && NameText == _handedOver;

    /// <summary>With the field still empty from the press before, it is that press; with another value in it, the next.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task SaveAsync() => _waiting > 0 && IsUntouched ? _save : HandOverAsync();

    private Task HandOverAsync()
    {
        string name = FixedName ?? NameText.Trim();
        if (name.Length == 0 || ValueText.Length == 0)
        {
            connection.Page.Say(name.Length == 0 ? connection.IsWeb ? ConnectionSentences.HeaderMissing : ConnectionSentences.ValueNameMissing
                : connection.IsWeb ? ConnectionSentences.KeyMissing : ConnectionSentences.ValueTextMissing);
            return Task.CompletedTask;
        }

        SecretText typed = new(ValueText);
        ValueText = string.Empty;
        _handedOver = NameText;
        _waiting++;
        return _save = connection.SaveValueAsync(this, name, typed);
    }

    internal void Answered() => _waiting--;

    [RelayCommand]
    private void Cancel()
    {
        connection.Page.Say(null);
        connection.CloseEntry(this);
    }

    internal void Clear() => ValueText = string.Empty;
}

/// <summary>A setting that stands in the connection's file as plain text (issue #86, AC-50): its name, and Move it to the keychain or why not. Its value isn't here.</summary>
/// <param name="place">Where it stands, when it can be moved.</param>
public sealed class ConnectionPlainSetting(ConnectionDetailViewModel connection, ConnectionSettingPlace? place, string name, string note)
{
    public ConnectionDetailViewModel Connection { get; } = connection;

    public string Name { get; } = name;

    /// <summary>Why it can't be moved; empty when there is nothing to say.</summary>
    public string Note { get; } = note;

    public bool HasNote => Note.Length > 0;

    public bool CanMove => Place is not null;

    public string MoveName => $"Move {Name} of {Connection.Called} to the keychain";

    public IAsyncRelayCommand MoveCommand { get; } = new AsyncRelayCommand(() => place is null ? Task.CompletedTask : connection.MoveAsync([place]), AsyncRelayCommandOptions.AllowConcurrentExecutions);

    internal ConnectionSettingPlace? Place { get; } = place;

    internal bool IsSameAs(ConnectionPlainSetting other) => Name == other.Name && Note == other.Note && Place == other.Place;
}

/// <summary>A folder of the user's projects that the server is, or would be, given, with its one button.</summary>
public sealed class ConnectionFolderRow(ConnectionDetailViewModel connection, ConnectionFolder folder, string action, Func<ConnectionFolder, Task> act, string? hint = null)
{
    public ConnectionDetailViewModel Connection { get; } = connection;

    public ConnectionFolder Folder { get; } = folder;

    public string Path { get; } = folder.Shown;

    public string Action { get; } = action;

    public string ActionName { get; } = $"{action} {folder.Shown}";

    /// <summary>What the press risks, for a screen reader on the button itself.</summary>
    public string? Hint { get; } = hint;

    public IAsyncRelayCommand ActCommand { get; } = new AsyncRelayCommand(() => act(folder), AsyncRelayCommandOptions.AllowConcurrentExecutions);
}

/// <summary>A tool and its switch. Its name and description are the server's, drawn as text from outside (AC-6).</summary>
public sealed partial class ConnectionToolLine : ObservableObject
{
    /// <summary>A description longer than this, or of more lines than <see cref="FoldedLines"/>, is folded until the user opens it.</summary>
    public const int FoldedCharacters = 125;
    public const int FoldedLines = 2;

    private readonly ConnectionDetailViewModel _connection;

    public ConnectionToolLine(ConnectionDetailViewModel connection, ConnectionToolRow row)
    {
        _connection = connection;
        Row = row;
        Choice = row.Switch;
        OffCommand = new AsyncRelayCommand(() => SetAsync(ConnectionSwitch.Off), AsyncRelayCommandOptions.AllowConcurrentExecutions);
        AskCommand = new AsyncRelayCommand(() => SetAsync(ConnectionSwitch.Ask), AsyncRelayCommandOptions.AllowConcurrentExecutions);
        AllowCommand = new AsyncRelayCommand(() => SetAsync(ConnectionSwitch.Allow), AsyncRelayCommandOptions.AllowConcurrentExecutions);
    }

    public ConnectionDetailViewModel Connection => _connection;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Description), nameof(HasDescription), nameof(IsCut), nameof(Note), nameof(HasNote), nameof(IsLong), nameof(FoldText))]
    public partial ConnectionToolRow Row { get; private set; }

    /// <summary>The switch as drawn: what was pressed, until the engine answers.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOff), nameof(IsAsk), nameof(IsAllow), nameof(OffName), nameof(AskName), nameof(AllowName))]
    public partial ConnectionSwitch Choice { get; private set; }

    public string Name => Row.Shown;

    public string DesignId => $"div:tool {Name}";

    public string SwitchId => $"group:{Name}";

    /// <summary>The server's words, whole or their first lines.</summary>
    public string Description => IsLong && !IsOpen ? Folded(Row.Description) : Row.Description;

    /// <summary>Saffron keeps no more of it. Said while it is folded too: nobody would open one that looks whole.</summary>
    public bool IsCut => Row.DescriptionIsCut;

    public bool HasDescription => Row.Description.Length > 0;

    /// <summary>Saffron's own word where the server has none.</summary>
    public string Note => !Row.IsOffered ? ConnectionSentences.NoLongerOffered : Row.Definition is not null && !HasDescription ? ConnectionSentences.NoDescription : string.Empty;

    public bool HasNote => Note.Length > 0;

    public bool IsLong => Row.Description.Length > FoldedCharacters || Row.Description.Count(character => character == '\n') >= FoldedLines;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Description), nameof(FoldText), nameof(FoldName))]
    public partial bool IsOpen { get; private set; }

    /// <summary>How much there is, so that nothing the server says is out of sight unsaid.</summary>
    public string FoldText => IsOpen ? ConnectionSentences.ShowLess : ConnectionSentences.ShowAll(Row.Description.Length);

    public string FoldId => $"button:fold {Name}";

    public string FoldName => $"{FoldText} of the description of {Name}";

    public bool IsOff => Choice == ConnectionSwitch.Off;

    public bool IsAsk => Choice == ConnectionSwitch.Ask;

    public bool IsAllow => Choice == ConnectionSwitch.Allow;

    public string OffName => NameOf(ConnectionSentences.Off, IsOff);

    public string AskName => NameOf(ConnectionSentences.AskMe, IsAsk);

    public string AllowName => NameOf(ConnectionSentences.Allow, IsAllow);

    public IAsyncRelayCommand OffCommand { get; }

    public IAsyncRelayCommand AskCommand { get; }

    public IAsyncRelayCommand AllowCommand { get; }

    [RelayCommand]
    private void ToggleFold() => IsOpen = !IsOpen;

    private string NameOf(string choice, bool selected) => $"{Name}: {choice}" + (selected ? ", selected" : string.Empty);

    private Task SetAsync(ConnectionSwitch choice) => choice == Choice ? Task.CompletedTask : _connection.SetToolAsync(this, choice);

    internal void Asked(ConnectionSwitch choice)
    {
        _pending++;
        Choice = choice;
    }

    // Of presses that wait only the last is drawn; the engine's answer to it settles the switch.
    private int _pending;

    internal void Answered(ConnectionChange change)
    {
        _pending--;
        if (change.IsDone)
        {
            Row = Row with { Switch = _pending == 0 ? Choice : Row.Switch };
        }
        else if (_pending == 0)
        {
            Choice = Row.Switch;
        }
    }

    internal void Show(ConnectionToolRow row)
    {
        Row = row;
        if (_pending == 0)
        {
            Choice = row.Switch;
        }
    }

    private static string Folded(string text)
    {
        string first = string.Join('\n', text.Split('\n').Take(FoldedLines));
        return (first.Length > FoldedCharacters ? first[..CutAt(first)] : first).TrimEnd() + "…";
    }

    // Never between the two halves of a character.
    private static int CutAt(string text) => char.IsHighSurrogate(text[FoldedCharacters - 1]) ? FoldedCharacters - 1 : FoldedCharacters;
}

/// <summary>A chip under the agents: an agent's, or Add.</summary>
public abstract class ConnectionChip(ConnectionDetailViewModel connection)
{
    public ConnectionDetailViewModel Connection { get; } = connection;

    public abstract string Name { get; }

    public virtual string Origin => string.Empty;

    public bool HasOrigin => Origin.Length > 0;

    /// <summary>What a press does, with the agent and the connection in it.</summary>
    public abstract string ActionName { get; }

    public abstract IAsyncRelayCommand Command { get; }

    public virtual bool IsAdd => false;

    public bool IsAgent => !IsAdd;

    public string DesignId => IsAdd ? "button:Add" : $"span:{Name}";
}

/// <summary>An agent that has the connection. A press takes it away.</summary>
public sealed class ConnectionAgentChip(ConnectionDetailViewModel connection, ConnectionAgentRef agent) : ConnectionChip(connection)
{
    public ConnectionAgentRef Agent { get; } = agent;

    public override string Name { get; } = ConnectionSentences.NameOf(agent);

    /// <summary>Said beside the name only of one that isn't the user's: they can have one of the same name.</summary>
    public override string Origin { get; } = agent.Root is ConnectionAgentRoot.Saffron or ConnectionAgentRoot.Project ? OriginOf(connection, agent) : string.Empty;

    public string RemoveName { get; } = $"Take {connection.Called} away from {ConnectionSentences.NameOf(agent)}, {OriginOf(connection, agent)}";

    private static string OriginOf(ConnectionDetailViewModel connection, ConnectionAgentRef agent) => ConnectionSentences.OriginOf(agent.Root, connection.Page.ProjectNameOf(agent.ProjectId));

    public override string ActionName => RemoveName;

    public IAsyncRelayCommand RemoveCommand { get; } = new AsyncRelayCommand(() => connection.SetAgentAsync(agent, given: false), AsyncRelayCommandOptions.AllowConcurrentExecutions);

    public override IAsyncRelayCommand Command => RemoveCommand;
}

/// <summary>The dashed Add chip, after the agents: it opens the list to choose from.</summary>
public sealed class ConnectionAddAgentChip(ConnectionDetailViewModel connection) : ConnectionChip(connection)
{
    public override string Name => ConnectionSentences.AddAgent;

    public override string ActionName { get; } = connection.AddAgentName;

    public override IAsyncRelayCommand Command { get; } = connection.ToggleAgentMenuCommand;

    public override bool IsAdd => true;
}
