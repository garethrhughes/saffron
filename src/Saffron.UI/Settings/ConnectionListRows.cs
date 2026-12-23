using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Connections;
using Saffron.UI.Controls;

namespace Saffron.UI.Settings;

/// <summary>One file's connections in the page's list, under a heading: the user's own, or a project's (feature 0040, AC-1).</summary>
public sealed class ConnectionListGroup(string? projectId, Action<ConnectionListRow> select) : ObservableObject
{
    public string? ProjectId { get; } = projectId;

    /// <summary>The heading as the frame draws it, in capitals.</summary>
    public string Heading { get; } = ConnectionSentences.Servers.ToUpperInvariant();

    /// <summary>The heading's accessible name.</summary>
    public string HeadingName { get; } = ConnectionSentences.Servers;

    public ObservableCollection<ConnectionListRow> Rows { get; } = [];

    internal void Show(ConnectionGroup group) =>
        Listed.Sync(Rows, group.Connections, (row, now) => row.Ref == now.Ref, now => new ConnectionListRow(now, select), (row, now) => row.Row = now);
}

/// <summary>One connection in the list: its mark, its name, its state in words and, when it can't be used, why.</summary>
public sealed partial class ConnectionListRow : ObservableObject
{
    public ConnectionListRow(ConnectionRow row, Action<ConnectionListRow> select)
    {
        Row = row;
        SelectCommand = new RelayCommand(() => select(this));
    }

    public ConnectionRef Ref => Row.Ref;

    public string Name => Row.Ref.Id;

    public string DesignId => $"button:connection {Name}";

    public IRelayCommand SelectCommand { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Mark), nameof(State), nameof(Reason), nameof(HasReason), nameof(AccessibleName))]
    public partial ConnectionRow Row { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial bool IsSelected { get; set; }

    public StatusMarkKind Mark => ConnectionSentences.MarkOf(Row.State);

    public string State => ConnectionSentences.StateOf(Row.State);

    public string Reason => Row.State == ConnectionRunState.Failed ? Row.Problem ?? string.Empty : string.Empty;

    public bool HasReason => Reason.Length > 0;

    public string AccessibleName => $"{Name}, {State}" + (IsSelected ? ", selected" : string.Empty) + (HasReason ? $". {Reason}" : string.Empty);
}

/// <summary>One mistake in a connections file, as the page says it.</summary>
public sealed record ConnectionFileNotice(ConnectionFileProblem Problem, string Text);

/// <summary>A kept value nothing uses, with Delete (AC-12).</summary>
public sealed class ConnectionLeftoverRow
{
    private readonly Once _delete = new();

    public ConnectionLeftoverRow(ConnectionLeftover left, Func<ConnectionLeftoverRow, Task> delete)
    {
        ArgumentNullException.ThrowIfNull(left);
        Leftover = left;
        Text = $"{left.Connection.Id}: {left.Name}";
        DeleteName = $"Delete the kept value {left.Name} of {left.Connection.Id}";
        DeleteCommand = new AsyncRelayCommand(() => _delete.Run(() => delete(this)), AsyncRelayCommandOptions.AllowConcurrentExecutions);
    }

    public ConnectionLeftover Leftover { get; }

    /// <summary>The connection it was for, and its name.</summary>
    public string Text { get; }

    public string DeleteName { get; }

    public IAsyncRelayCommand DeleteCommand { get; }
}
