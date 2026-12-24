using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Connections;

namespace Saffron.UI.Settings;

/// <summary>The Add form (feature 0040, AC-3; issue #86): a name, the command, its arguments, one on each line, and values for its server. What was typed stays when it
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
        if (!_save.IsCompleted && Form.Revision == _pressed)
        {
            return _save;
        }

        _save = AddAsync();
        _pressed = Form.Revision;
        return _save;
    }

    private Task AddAsync()
    {
        string name = Name.Trim();
        if (name.Length == 0 || Command.AsSpan().Trim().IsEmpty)
        {
            _page.Say(name.Length == 0 ? ConnectionSentences.NameMissing : ConnectionSentences.CommandMissing);
            return Task.CompletedTask;
        }

        // Again once an answer has come: the text can be another by then.
        Task looking = Form.RecogniseAsync();
        return !looking.IsCompleted ? AfterAsync(looking, _page.Moves) : Form.IsReady() ? HandOverAsync(name) : Task.CompletedTask;
    }

    /// <param name="moves">Where the user was at the press: it isn't done for one who has gone on, or closed the form.</param>
    private async Task AfterAsync(Task looking, int moves)
    {
        await looking.ConfigureAwait(false);
        await (await _page.OnUiAsync(() => _page.Moves == moves ? AddAsync() : Task.CompletedTask).ConfigureAwait(false)).ConfigureAwait(false);
    }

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

        ConnectionRef connection = ConnectionRef.User(name);
        int handedOver = _pressed = Form.Revision;
        SeenConnection seen = _page.See();
        return _page.ChangeAsync(seen, (settings, version) => settings.AddAsync(version, name, command, arguments, values, CancellationToken.None), change =>
        {
            // Another form, or another text in this one, is none of this answer's to close.
            bool untouched = Form.Revision == handedOver;
            bool open = _page.IsStill(seen);
            if (change.IsDone && untouched)
            {
                Clear();
                if (open)
                {
                    _page.Added(connection);
                }
            }

            _page.SayOf(change, open ? null : connection, ConnectionCommandForm.SaidOfValues(change, values, ConnectionSentences.NotAdded));
            if (open && untouched && !change.IsDone && change.Version is null && Form.FirstEmpty is { } empty)
            {
                _page.AskFocus(ConnectionsFocus.FormValue, empty);
            }
        }, quiet: true);
    }

    [RelayCommand]
    private void Cancel()
    {
        _page.Say(null);
        _page.CancelAdd();
    }

    internal void Clear()
    {
        Name = string.Empty;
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
