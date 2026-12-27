using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Connections;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Settings;

/// <summary>
/// A project's connections file on the page (feature 0040, AC-18 to AC-23): the question while it waits for an answer, and "Stop using this file" once
/// one was given. What is accepted is the content that is drawn, by its digest, and only once all of it was: a file can hold more than a page.
/// </summary>
public sealed partial class ConnectionFileViewModel : ObservableObject
{
    /// <summary>How many lines are drawn before the user asks for more, and how many of them at a time.</summary>
    public const int LinesShown = 100;
    private const int LinesAtOnce = 20;

    private readonly ConnectionsViewModel _page;
    private readonly Once _accept = new();
    private readonly Once _stop = new();
    private IReadOnlyList<QuestionLine> _lines = [];
    private ShownQuestion? _shown;
    private int _most = LinesShown;
    private int _drawing;

    /// <param name="byItself">Not by a press of the user's, nor as the page opens.</param>
    internal ConnectionFileViewModel(ConnectionsViewModel page, ConnectionGroup group, bool byItself)
    {
        _page = page;
        Group = group;
        ShownQuestion? question = group.File!.Question is { } asked ? new ShownQuestion(asked) : null;
        Changes = question is null ? 0 : page.Seen.Changes(ProjectId, question, byItself);
        Draw(question);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(State), nameof(Mark), nameof(IsFailed), nameof(IsWaiting), nameof(ShowsQuestion), nameof(ShowsStop), nameof(Explanation), nameof(HasExplanation), nameof(IsTooLong), nameof(TooLongText), nameof(CanAccept), nameof(Origin), nameof(HasPrograms), nameof(HasWeb), nameof(AcceptText), nameof(ShownPath),
        nameof(IsChanged), nameof(HasRemoved), nameof(RemovedText), nameof(IsNotCompared), nameof(Counts), nameof(ProblemLines), nameof(HasProblems))]
    public partial ConnectionGroup Group { get; private set; }

    public string ProjectId => Group.ProjectId!;

    public string Project => Group.ProjectName ?? string.Empty;

    /// <summary>The heading, with whose file it is.</summary>
    public string Title => ConnectionSentences.FileOf(Project);

    /// <summary>The same as it is drawn: what it is, then whose.</summary>
    public string Whose => ConnectionSentences.OfTheProject(Project);

    public string ShownPath => Group.ShownPath;

    private ProjectConnectionsFile File => Group.File!;

    private ConnectionQuestion? Question => File.Question;

    public string State => ConnectionSentences.StateOf(File.State);

    public StatusMarkKind Mark => ConnectionSentences.MarkOf(File.State);

    public bool IsFailed => File.State == ProjectFileState.HasProblem;

    public bool IsWaiting => Question is not null;

    /// <summary>How many times the question has changed since the user could answer it, counted while the page is on screen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWithheld), nameof(WithheldText), nameof(ShowsQuestion), nameof(CanAccept))]
    private partial int Changes { get; set; }

    /// <summary>
    /// The question is another than the one the user could answer last, or came up by itself. A press on its way, a click too, was meant for something
    /// else, so there is nothing to press but <see cref="ShowNowCommand"/>, at the top of the page, until the user has asked to see it.
    /// </summary>
    public bool IsWithheld => Changes > 0;

    public string WithheldText => ConnectionSentences.WithheldText(Changes, _page.Seen.WasShown(ProjectId));

    public bool ShowsQuestion => IsWaiting && !IsWithheld;

    /// <summary>What an answered file, or one that can't be, means.</summary>
    public string Explanation => File.State switch
    {
        ProjectFileState.Accepted => ConnectionSentences.AcceptedText,
        ProjectFileState.HasProblem => ConnectionSentences.ProblemText,
        ProjectFileState.Gone => File.HasAcceptance ? ConnectionSentences.GoneText : ConnectionSentences.NeverUsedGoneText,
        _ => string.Empty,
    };

    public bool HasExplanation => Explanation.Length > 0;

    public bool HasProblems => Group.Problems.Count > 0;

    /// <summary>What is wrong in the file, each with its line.</summary>
    public string ProblemLines => string.Join('\n', Group.Problems.Select(problem => ConnectionSentences.FileProblem(ShownPath, problem)));

    // --- the question

    public string Origin => Question is { } question ? ConnectionSentences.CameFrom(Project, question.Connections.Count(each => each.Web is null), question.Connections.Count(each => each.Web is not null)) : string.Empty;

    /// <summary>It proposes a program, or can't be shown and may do so: what one can reach is said.</summary>
    public bool HasPrograms => Question is { } question && (question.Connections.Count == 0 || question.Connections.Any(each => each.Web is null));

    public bool HasWeb => Question is { } question && question.Connections.Any(each => each.Web is not null);

    public string AcceptText => !HasWeb ? ConnectionSentences.AcceptStartsNothing : HasPrograms ? ConnectionSentences.AcceptDoesNothingYet : ConnectionSentences.AcceptContactsNothing;

    /// <summary>What git says of the content that is drawn.</summary>
    [ObservableProperty]
    public partial string Commit { get; private set; } = ConnectionSentences.AskingGit;

    public bool IsChanged => Question is { IsChanged: true };

    public bool HasRemoved => Question is { Removed.Count: > 0 };

    public string RemovedText => Question is { } question ? ConnectionSentences.RemovedText(question.Removed) : string.Empty;

    /// <summary>That there is a likeness to one of the user's own may be missing.</summary>
    public bool IsNotCompared => Question is { ComparedWithYours: false };

    public bool IsTooLong => Question is { IsTooLong: true };

    public string TooLongText => Question is { } question ? ConnectionSentences.TooLong(question.Characters) : string.Empty;

    public string Counts => Question is { } question ? ConnectionSentences.Counts(question.Connections.Count, question.Characters, question.Lines) : string.Empty;

    /// <summary>What is drawn of the connections so far.</summary>
    public ObservableCollection<QuestionLine> Lines { get; } = [];

    /// <summary>The same, a card for each connection.</summary>
    public ObservableCollection<QuestionCard> Cards { get; } = [];

    /// <summary>The rest waits for a press: a file can have thousands of lines, and each holds the window for a moment.</summary>
    public bool HasMore => Left > 0;

    private int Left => Math.Max(0, _lines.Count - _most);

    public string MoreText => ConnectionSentences.ShowMore(Math.Min(Left, LinesShown));

    public string MoreName => $"{MoreText} of the {Title}";

    public string LeftText => ConnectionSentences.LinesLeft(Left);

    /// <summary>Only what is on the page whole can be accepted, so nothing can be while nothing is drawn.</summary>
    public bool CanAccept => !IsWithheld && Question is { IsTooLong: false } && Lines.Count > 0 && Lines.Count == _lines.Count;

    public string AcceptName => $"{ConnectionSentences.Accept} the {Title}";

    public string NotNowName => $"{ConnectionSentences.NotNow}: {Title}";

    public string StopName => $"{ConnectionSentences.StopUsing}: {Title}";

    /// <summary>A content of it was accepted, this one or an earlier one.</summary>
    public bool ShowsStop => File.HasAcceptance;

    public string ShowNowName => $"{ConnectionSentences.ShowNow}: {Title}";

    /// <summary>The user asks to see what it says now: from here on it can be answered.</summary>
    [RelayCommand]
    private void ShowNow()
    {
        if (!IsWithheld)
        {
            return;
        }

        _page.Seen.Looked(ProjectId);
        Changes = 0;
        Draw(_shown);

        // The list again, where Enter once more answers nothing, and the question is read from its beginning.
        _page.AskFocus(ConnectionsFocus.FileRow, ProjectId);
    }

    [RelayCommand]
    private void ShowMore()
    {
        _most += LinesShown;
        DrawMore();
        if (!HasMore)
        {
            _page.AskFocus(ConnectionsFocus.NotNow);
        }
    }

    /// <summary>Accepts what is drawn, by its digest: with another content in the file by then nothing is done, and the question is drawn anew.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task AcceptAsync()
    {
        if (!CanAccept || Question is not { } question)
        {
            return Task.CompletedTask;
        }

        string digest = question.Digest;
        string? first = question.Connections.Count > 0 ? question.Connections[0].Id : null;
        IProjectConnections files = _page.Services.Projects;
        return _accept.Run(
            () =>
            {
                SeenConnection seen = _page.See(project: ProjectId);
                return _page.ChangeAsync(
                    seen,
                    (_, _) => files.AcceptAsync(ProjectId, digest, CancellationToken.None),
                    change => Answered(change, seen, () => _page.Accepted(ProjectId, first)),
                    quiet: true);
            },
            digest);
    }

    [RelayCommand]
    private void NotNow() => _page.CloseFile(this);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task StopUsingAsync() => _stop.Run(async () =>
    {
        SeenConnection seen = _page.See(project: ProjectId);
        IProjectConnections files = _page.Services.Projects;
        DialogAnswer answer = await _page.Services.Dialogs.AskAsync(new DialogRequest(
            ConnectionSentences.StopUsingTitle,
            [new DialogRun(ConnectionSentences.StopUsingBody(Project))],
            Group.Connections.Any(row => row.CallsRunning > 0) ? [[new DialogRun(ConnectionSentences.CutsOff)]] : [],
            [new DialogButton(ConnectionSentences.Cancel, DialogButtonKind.Ghost), new DialogButton(ConnectionSentences.StopUsingIt, DialogButtonKind.Danger)],
            FocusedButton: 0,
            CancelButton: 0,
            Check: new DialogCheck(ConnectionSentences.DeleteValuesToo, ConnectionSentences.DeleteValuesDetail, IsChecked: false))).ConfigureAwait(false);
        await (await _page.OnUiAsync(() =>
        {
            if (answer.Button != 1)
            {
                _page.LetGo(seen);
                return Task.CompletedTask;
            }

            return _page.ChangeAsync(
                seen,
                (_, _) => files.StopUsingAsync(ProjectId, answer.Checked, CancellationToken.None),
                change => Answered(change, seen, () => _page.AskFocus(ConnectionsFocus.FileRow, ProjectId, seen)),
                quiet: true);
        }).ConfigureAwait(false)).ConfigureAwait(false);
    });

    /// <summary>Says what came of an answer, named when the user looks at something else by then.</summary>
    private void Answered(ConnectionChange change, SeenConnection seen, Action done)
    {
        string said = ConnectionSentences.Of(change);
        if (said.Length > 0)
        {
            _page.Say(_page.IsStill(seen) ? said : $"{Title}: {said}");
        }

        if (change.IsDone && _page.IsStill(seen))
        {
            done();
        }
    }

    // --- as it is now

    /// <param name="byItself">Not by a press of the user's, nor as the page opens.</param>
    internal void Show(ConnectionGroup group, bool byItself)
    {
        ProjectFileState was = File.State;
        ShownQuestion? now = group.File!.Question is { } question ? new ShownQuestion(question) : null;
        int changes = now is null ? 0 : _page.Seen.Changes(ProjectId, now, byItself);
        bool isNew = changes > Changes;
        if (_page.ShowsFile && ShowsQuestion && changes > 0)
        {
            // While what is about to go still has the keyboard.
            _page.AskFocus(ConnectionsFocus.ShowNow);
        }
        else if (_page.ShowsFile && IsWaiting && now is null)
        {
            _page.AskFocus(ConnectionsFocus.Replaced, ProjectId);
        }

        // What withholds it comes before the other content, and goes after it: there is no moment at which another question could be answered.
        if (changes > 0)
        {
            Changes = changes;
            Group = group;
        }
        else
        {
            Group = group;
            Changes = 0;
        }

        if (now is null ? _shown is not null : !now.IsSameAs(_shown))
        {
            Draw(now);
        }

        if (_page.ShowsFile && isNew)
        {
            AnnounceNew();
        }
        else if (_page.ShowsFile && was != File.State)
        {
            _page.Announce($"{Title}: {State}");
        }
    }

    /// <summary>Tells a screen reader that there is another question.</summary>
    internal void AnnounceNew() => _page.Announce($"{Title}: {WithheldText}");

    private void Draw(ShownQuestion? question)
    {
        _shown = question;
        _most = LinesShown;
        Put(question is null || IsWithheld ? [] : question.Lines);
        AskGit();
    }

    private void Put(IReadOnlyList<QuestionLine> lines)
    {
        _lines = lines;
        _drawing++;
        Lines.Clear();
        Cards.Clear();
        DrawMore();
        Redrawn?.Invoke();
    }

    /// <summary>All of the question is another. Raised on the UI thread.</summary>
    internal event Action? Redrawn;

    /// <summary>The next lines now, and the rest a batch at a time with the window drawn in between.</summary>
    private void DrawMore()
    {
        foreach (QuestionLine line in _lines.Skip(Lines.Count).Take(Math.Min(LinesAtOnce, _most - Lines.Count)).ToList())
        {
            Lines.Add(line);
            if (line.Kind == QuestionLineKind.Name)
            {
                Cards.Add(new QuestionCard(line));
            }
            else
            {
                Cards[^1].Add(line);
            }
        }

        OnPropertyChanged(nameof(HasMore));
        OnPropertyChanged(nameof(MoreText));
        OnPropertyChanged(nameof(MoreName));
        OnPropertyChanged(nameof(LeftText));
        OnPropertyChanged(nameof(CanAccept));
        if (Lines.Count < Math.Min(_most, _lines.Count))
        {
            // Posted from another thread: a post from the UI thread's own runs at once there, before anything is drawn.
            int drawing = _drawing;
            IUiDispatcher ui = _page.Services.Ui;
            _ = Task.Run(() => ui.Post(() =>
            {
                if (drawing == _drawing)
                {
                    DrawMore();
                }
            }));
        }
    }

    /// <summary>Asks git about the content that is drawn (AC-19). An answer about another one is dropped.</summary>
    internal void AskGit()
    {
        if (IsWithheld || Question is not { } question)
        {
            return;
        }

        Commit = ConnectionSentences.AskingGit;
        string digest = question.Digest;
        IProjectConnections files = _page.Services.Projects;
        IUiDispatcher ui = _page.Services.Ui;
        _ = Task.Run(async () =>
        {
            LastCommitAnswer answer;
            try
            {
                answer = await files.LastCommitAsync(ProjectId, digest, CancellationToken.None).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // The page says that it can't tell.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                Subscription.Faulted?.Invoke(exception);
                answer = new LastCommitAnswer(digest, CommittedContent.Unknown);
            }

            ui.Post(() =>
            {
                if (Question?.Digest == answer.Digest)
                {
                    Commit = ConnectionSentences.CommitOf(answer.Content);
                }
            });
        });
    }

    /// <summary>It leaves the page: nothing more is drawn of it.</summary>
    internal void Leave() => _drawing++;

    /// <summary>The page is back with it open: the rest is drawn, and git asked again.</summary>
    internal void Return()
    {
        AskGit();
        DrawMore();
    }
}
