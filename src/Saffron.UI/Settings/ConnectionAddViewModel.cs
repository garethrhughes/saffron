using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Connections;

namespace Saffron.UI.Settings;

/// <summary>The Add form (feature 0040, AC-3): a name, the command, and its arguments, one on each line. What was typed stays when it isn't accepted, and while
/// another connection is looked at; not once the page is left.</summary>
public sealed partial class ConnectionAddViewModel(ConnectionsViewModel page) : ObservableObject
{
    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Command { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Arguments { get; set; } = string.Empty;

    private Once _save = new();

    private (string Name, string Command, string Arguments) Typed => (Name, Command, Arguments);

    /// <summary>The form is on the page anew: what the one before it asked for is not its own.</summary>
    internal void Opened() => _save = new Once();

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task SaveAsync() => _save.Run(AddAsync, Typed);

    private Task AddAsync()
    {
        string name = Name.Trim();
        string command = Command.Trim();
        if (name.Length == 0 || command.Length == 0)
        {
            page.Say(name.Length == 0 ? ConnectionSentences.NameMissing : ConnectionSentences.CommandMissing);
            return Task.CompletedTask;
        }

        IReadOnlyList<string> arguments = ConnectionArguments.Parse(Arguments);
        ConnectionRef connection = ConnectionRef.User(name);
        (string, string, string) handedOver = Typed;
        SeenConnection seen = page.See();
        return page.ChangeAsync(seen, (settings, version) => settings.AddAsync(version, name, command, arguments, CancellationToken.None), change =>
        {
            // Another form, or another text in this one, is none of this answer's to close.
            bool untouched = Typed == handedOver;
            bool open = page.IsStill(seen);
            if (change.IsDone && untouched)
            {
                Clear();
                if (open)
                {
                    page.Added(connection);
                }
            }

            page.SayOf(change, open ? null : connection);
        }, quiet: true);
    }

    [RelayCommand]
    private void Cancel()
    {
        page.Say(null);
        page.CancelAdd();
    }

    internal void Clear() => Name = Command = Arguments = string.Empty;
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
