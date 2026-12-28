using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Connections;
using Saffron.UI.Controls;

namespace Saffron.UI.Settings;

/// <summary>One file's connections in the page's list, under a heading: the user's own, or a project's (feature 0040, AC-1).</summary>
public sealed partial class ConnectionListGroup(ConnectionGroup group, Action<ConnectionListRow> select, Action<ConnectionFileRow> selectFile) : ObservableObject
{
    private readonly bool _isUsers = group.ProjectId is null;

    public string? ProjectId { get; } = group.ProjectId;

    public bool IsProjects => !_isUsers;

    public string? ProjectName { get; } = group.ProjectName;

    /// <summary>What kind of heading it is, in capitals. A project's name is never in them (DQ-412): they can make two names look the same.</summary>
    public string Word => WordName.ToUpperInvariant();

    /// <summary>The project's name as it is written; null for the user's own.</summary>
    public string? HeadingProject { get; } = group.ProjectId is null ? null : group.ProjectName;

    /// <summary>What <see cref="Word"/> is read as.</summary>
    public string WordName { get; } = group is { ProjectId: not null, ProjectName: not null } ? ConnectionSentences.ProjectWord : HeadingOf(group);

    public bool HasHeadingProject => HeadingProject is not null;

    /// <summary>With a project's name after it, that says both to a screen reader.</summary>
    public bool ReadsWord => HeadingProject is null;

    /// <summary>The heading's accessible name.</summary>
    public string HeadingName { get; } = HeadingOf(group);

    /// <summary>The user's own is said over connections only; a project's is over its file too.</summary>
    [ObservableProperty]
    public partial bool HasHeading { get; private set; }

    public string DesignId { get; } = $"p:{HeadingOf(group)}";

    private static string HeadingOf(ConnectionGroup group) => group.ProjectId is null ? ConnectionSentences.YourConnections : ConnectionSentences.ProjectHeading(group.ProjectName);

    /// <summary>The project's file itself, over its connections; none for the user's own, which needs no answer.</summary>
    public ObservableCollection<ConnectionFileRow> FileRows { get; } = [];

    public ObservableCollection<ConnectionListRow> Rows { get; } = [];

    internal void Show(ConnectionGroup now)
    {
        Listed.Sync<ConnectionFileRow, ConnectionGroup>(FileRows, _isUsers ? [] : [now], (_, _) => true, file => new ConnectionFileRow(file, selectFile), (row, file) => row.Group = file);
        Listed.Sync(Rows, now.Connections, (row, there) => row.Ref == there.Ref, there => new ConnectionListRow(there, now.ProjectName, select), (row, there) => row.Row = there);
        HasHeading = IsProjects || Rows.Count > 0;
    }
}

/// <summary>A row of the list (DQ-316, DQ-413): its mark, its name, its state and why in words under that, and how it is reached.</summary>
public abstract partial class ConnectionsRow : ObservableObject
{
    public abstract string Name { get; }

    public abstract string DesignId { get; }

    public abstract IRelayCommand SelectCommand { get; }

    public abstract StatusMarkKind Mark { get; }

    public abstract string State { get; }

    /// <summary>A program or a web server, in the words of its form; a project's file, the folder it is in.</summary>
    public abstract string Transport { get; }

    /// <summary>It waits for the user: the state in the colour of the mark's diamond.</summary>
    public bool NeedsYou => Mark == StatusMarkKind.NeedsYou;

    public bool CannotBeUsed => Mark == StatusMarkKind.Stopped;

    /// <summary>What a screen reader is told after its state; the list has no room for it.</summary>
    public virtual string More => string.Empty;

    /// <summary>Why, as a clause; empty when there is nothing to say, or it would only say the state again.</summary>
    protected virtual string Why => string.Empty;

    /// <summary>The state, and why: the end is what is cut.</summary>
    public string Line => Why.Length == 0 ? State : $"{State}: {Why}";

    /// <summary>All of <see cref="Line"/>, where it can be cut.</summary>
    public string Tooltip => Why.Length == 0 ? string.Empty : Line;

    /// <summary>What it is called where its heading isn't read with it.</summary>
    protected abstract string Called { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial bool IsSelected { get; set; }

    public string AccessibleName => $"{Called}, {Line}" + (IsSelected ? ", selected" : string.Empty) + (More.Length > 0 ? $". {More}" : string.Empty);
}

/// <summary>One connection in the list.</summary>
public sealed partial class ConnectionListRow : ConnectionsRow
{
    private readonly string? _project;

    public ConnectionListRow(ConnectionRow row, string? project, Action<ConnectionListRow> select)
    {
        _project = project;
        Row = row;
        SelectCommand = new RelayCommand(() => select(this));
    }

    public ConnectionRef Ref => Row.Ref;

    public override string Name => Row.Ref.Id;

    public override string DesignId => $"button:connection {Called}";

    public override IRelayCommand SelectCommand { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Mark), nameof(NeedsYou), nameof(CannotBeUsed), nameof(State), nameof(Transport), nameof(Line), nameof(Tooltip), nameof(AccessibleName))]
    public partial ConnectionRow Row { get; set; }

    public override StatusMarkKind Mark => ConnectionSentences.MarkOf(Row);

    public override string State => ConnectionSentences.StateOf(Row);

    public override string Transport => Row.Web is null ? ConnectionSentences.Stdio : ConnectionSentences.Http;

    // "Needs a value" is its own reason, and so is a sign-in's state.
    protected override string Why => Row.State is ConnectionRunState.Failed or ConnectionRunState.NeedsAnswer && SignInSentences.StateOf(Row) is null ? Row.ShortProblem ?? string.Empty : string.Empty;

    protected override string Called => ConnectionSentences.Called(Row.Ref, _project);
}

/// <summary>A project's connections file in the list: whether it waits for the user, is used, or can't be (AC-19).</summary>
public sealed partial class ConnectionFileRow : ConnectionsRow
{
    public ConnectionFileRow(ConnectionGroup group, Action<ConnectionFileRow> select)
    {
        Group = group;
        SelectCommand = new RelayCommand(() => select(this));
    }

    public string ProjectId => Group.ProjectId!;

    public override string Name => ConnectionSentences.ProjectFile;

    public override string DesignId => $"button:{Called}";

    public override IRelayCommand SelectCommand { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Mark), nameof(NeedsYou), nameof(CannotBeUsed), nameof(State), nameof(Line), nameof(Tooltip), nameof(AccessibleName))]
    public partial ConnectionGroup Group { get; set; }

    private ProjectConnectionsFile File => Group.File!;

    public override StatusMarkKind Mark => ConnectionSentences.MarkOf(File.State);

    public override string State => ConnectionSentences.StateOf(File.State);

    public override string Transport => ConnectionSentences.ProjectPlace;

    public override string More => File is { State: ProjectFileState.Waiting, HasAcceptance: true } ? ConnectionSentences.WaitsAgain : string.Empty;

    protected override string Called => ConnectionSentences.FileOf(Group.ProjectName ?? string.Empty);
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
        string called = ConnectionSentences.Called(left.Connection, left.ProjectName);
        Name = left.Name;
        Of = called;
        Text = $"{called}: {left.Name}";
        DeleteName = $"Delete the kept value {left.Name} of {called}";
        DeleteCommand = new AsyncRelayCommand(() => _delete.Run(() => delete(this)), AsyncRelayCommandOptions.AllowConcurrentExecutions);
    }

    public ConnectionLeftover Leftover { get; }

    public string Name { get; }

    /// <summary>The connection it was for.</summary>
    public string Of { get; }

    /// <summary>Both, for the question before it is deleted.</summary>
    public string Text { get; }

    public string DeleteName { get; }

    public IAsyncRelayCommand DeleteCommand { get; }
}
