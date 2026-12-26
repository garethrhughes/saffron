using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Connections;

namespace Saffron.UI.Settings;

/// <summary>The Add form (feature 0040, AC-3; issue #86; feature 0042, AC-21): a name, and a command with its arguments, one on each line, and values, or an address with keys. What was typed stays when it
/// isn't accepted, and while another connection is looked at, but for the values; not once the page is left.</summary>
public sealed partial class ConnectionAddViewModel : ObservableObject
{
    private readonly ConnectionsViewModel _page;

    // The press that runs, and the form's revision as it left it: another press with nothing changed since is the same one.
    private Task _save = Task.CompletedTask;
    private int _pressed;

    internal ConnectionAddViewModel(ConnectionsViewModel page)
    {
        _page = page;
        Form = new ConnectionCommandForm(page, () => null, SaveCommand);
        Form.PropertyChanged += OnFormChanged;
        Web = new ConnectionWebForm(page, SaveCommand);
        Web.AddressField.PropertyChanged += (_, changed) =>
        {
            if (changed.PropertyName == nameof(ConnectionAddressField.Warns))
            {
                OnPropertyChanged(nameof(FillsSave));
            }
        };
    }

    /// <summary>It is a server on the web, not a program. What was typed for the other kind stays while the form is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProgram), nameof(StdioName), nameof(HttpName), nameof(Text), nameof(SaveText), nameof(FillsSave))]
    public partial bool IsWeb { get; private set; }

    public bool IsProgram => !IsWeb;

    public string StdioName => ConnectionSentences.StdioName + (IsWeb ? string.Empty : ConnectionSentences.Selected);

    public string HttpName => ConnectionSentences.HttpName + (IsWeb ? ConnectionSentences.Selected : string.Empty);

    public string Text => IsWeb ? ConnectionSentences.AddWebText : ConnectionSentences.AddText;

    /// <summary>Nothing beside the button warns. Known in the same step as what it warns of is drawn.</summary>
    public bool FillsSave => !IsWeb || !Web.AddressField.Warns;

    public string SaveText => IsWeb ? ConnectionSentences.AddAndConnect : ConnectionSentences.AddAndStart;

    /// <summary>The address, and the keys.</summary>
    public ConnectionWebForm Web { get; }

    /// <summary>Goes up with every change of anything in the form.</summary>
    private int Revision => Form.Revision + Web.Revision;

    [RelayCommand]
    private void ChooseProgram() => Choose(web: false);

    [RelayCommand]
    private void ChooseWeb() => Choose(web: true);

    private void Choose(bool web)
    {
        if (IsWeb != web)
        {
            // What was said is about the other kind.
            _page.Say(null);
            IsWeb = web;
            Web.Changed();
        }
    }

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>The command, its arguments and the values.</summary>
    public ConnectionCommandForm Form { get; }

    public string Command
    {
        get => Form.Command;
        set => Form.Command = value;
    }

    public string Arguments
    {
        get => Form.Arguments;
        set => Form.Arguments = value;
    }

    private void OnFormChanged(object? sender, PropertyChangedEventArgs changed)
    {
        if (changed.PropertyName is nameof(Command) or nameof(Arguments))
        {
            OnPropertyChanged(changed.PropertyName);
        }
    }

    partial void OnNameChanged(string value) => Form.Changed();

    /// <summary>The form is on the page anew: what the one before it asked for is not its own.</summary>
    internal void Opened() => _save = Task.CompletedTask;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task SaveAsync()
    {
        if (!_save.IsCompleted && Revision == _pressed)
        {
            return _save;
        }

        _pressed = Revision;
        _save = AddAsync();
        _pressed = Revision;
        return _save;
    }

    private Task AddAsync()
    {
        string name = Name.Trim();
        if (name.Length == 0 || (IsWeb ? Web.AddressField.Text : Command).AsSpan().Trim().IsEmpty)
        {
            _page.Say(name.Length == 0 ? ConnectionSentences.NameMissing : IsWeb ? ConnectionSentences.AddressMissing : ConnectionSentences.CommandMissing);
            return Task.CompletedTask;
        }

        if (IsWeb)
        {
            return AddWebAsync(name, Revision, _page.Moves);
        }

        // Again once an answer has come: the text can be another by then.
        Task looking = Form.RecogniseAsync();
        return !looking.IsCompleted ? AfterAsync(looking, _page.Moves) : Form.IsReady() ? HandOverAsync(name) : Task.CompletedTask;
    }

    /// <param name="moves">Where the user was at the press: it isn't done for one who has gone on, or closed the form.</param>
    private async Task AfterAsync(Task looking, int moves)
    {
        await looking.ConfigureAwait(false);
        await (await _page.OnUiAsync(() => _page.Moves == moves && IsProgram ? AddAsync() : Task.CompletedTask).ConfigureAwait(false)).ConfigureAwait(false);
    }

    /// <summary>Not done for a form that is another by the time its address has been read: its user goes on.</summary>
    private async Task AddWebAsync(string name, int revision, int moves)
    {
        ConnectionWebRow? web = await Web.AddressField.TellAsync().ConfigureAwait(false);
        await (await _page.OnUiAsync(() =>
        {
            if (Revision != revision || _page.Moves != moves)
            {
                return Task.CompletedTask;
            }

            if (web is null)
            {
                _page.AskFocus(ConnectionsFocus.FormAddress);
                return Task.CompletedTask;
            }

            return Web.IsReady(web) ? HandOverWebAsync(name, web.Address, Web.HandOver(web)) : Task.CompletedTask;
        }).ConfigureAwait(false)).ConfigureAwait(false);
    }

    private Task HandOverWebAsync(string name, string address, IReadOnlyList<ConnectionNewValue> keys) =>
        HandOverAsync(name, (settings, version) => settings.AddWebAsync(version, name, address, keys, CancellationToken.None),
            change => change.IsWritten || keys.Count == 0 ? string.Empty : change.LeavesValue ? ConnectionSentences.KeyLeft : ConnectionSentences.KeysNotAdded,
            () => Web.FirstEmpty is { } empty ? (ConnectionsFocus.FormKey, empty) : null);

    private Task HandOverAsync(string name)
    {
        string command = Command.Trim();
        if (command.Length == 0)
        {
            // It was a setting and nothing else.
            _page.Say(ConnectionSentences.CommandMissing);
            return Task.CompletedTask;
        }

        IReadOnlyList<string> arguments = ConnectionArguments.Parse(Arguments);
        if (Form.HandOver(command, arguments) is not { } values)
        {
            return Task.CompletedTask;
        }

        return HandOverAsync(name, (settings, version) => settings.AddAsync(version, name, command, arguments, values, CancellationToken.None),
            change => ConnectionCommandForm.SaidOfValues(change, values, ConnectionSentences.NotAdded), () => Form.FirstEmpty is { } empty ? (ConnectionsFocus.FormValue, empty) : null);
    }

    /// <param name="saidOfValues">What to say of the values that were out of their fields already.</param>
    /// <param name="toEnterAgain">The field of the first of them.</param>
    private Task HandOverAsync(string name, Func<IConnectionSettings, string, Task<ConnectionChange>> add, Func<ConnectionChange, string> saidOfValues, Func<(ConnectionsFocus Focus, object Item)?> toEnterAgain)
    {
        ConnectionRef connection = ConnectionRef.User(name);
        int handedOver = _pressed = Revision;
        SeenConnection seen = _page.See();
        return _page.ChangeAsync(seen, add, change =>
        {
            // Another form, or another text in this one, is none of this answer's to close.
            bool untouched = Revision == handedOver;
            bool open = _page.IsStill(seen);
            if (change.IsDone && untouched)
            {
                Clear();
                if (open)
                {
                    _page.Added(connection);
                }
            }

            _page.SayOf(change, open ? null : connection, saidOfValues(change));
            if (open && untouched && !change.IsDone && change.Version is null && toEnterAgain() is { } empty)
            {
                _page.AskFocus(empty.Focus, empty.Item);
            }
        }, quiet: true);
    }

    [RelayCommand]
    private void Cancel()
    {
        _page.Say(null);
        _page.CancelAdd();
    }

    /// <summary>The user goes to another connection: the values and keys go, and the rest of what was typed stays.</summary>
    internal void Leave()
    {
        Form.Leave();
        Web.Leave();
    }

    internal void Clear()
    {
        Name = string.Empty;
        IsWeb = false;
        Web.Clear();
        Form.Take(string.Empty, []);
    }
}

/// <summary>Arguments as the page writes them: one on each line, exactly as it is; a line with nothing on it is none.</summary>
public static class ConnectionArguments
{
    public static IReadOnlyList<string> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return [.. text.ReplaceLineEndings("\n").Split('\n').Where(line => !string.IsNullOrWhiteSpace(line))];
    }

    public static string Join(IReadOnlyList<string> arguments) => string.Join('\n', arguments);

    /// <summary>Whether <see cref="Parse"/> gives them back as they are.</summary>
    public static bool CanBeLines(IReadOnlyList<string> arguments) => Parse(Join(arguments)).SequenceEqual(arguments, StringComparer.Ordinal);
}
