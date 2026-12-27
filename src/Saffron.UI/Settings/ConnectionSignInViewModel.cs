using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Settings;

/// <summary>The buttons of <see cref="ConnectionSignInViewModel"/> that take each other's place.</summary>
public enum ConnectionSignInButton
{
    SignIn,
    Answer,
    Cancel,
    SignOut,
}

/// <summary>
/// Signing in to a web server, on its connection's page (feature 0043, AC-10, AC-23, AC-24, AC-27, AC-28). What it says is always the row's state and never what a press
/// returned: a Cancel can come too late. The dialog opens by itself only for the user who pressed here and is still here; for any other the page has a button.
/// </summary>
public sealed partial class ConnectionSignInViewModel : ObservableObject
{
    private readonly ConnectionDetailViewModel _connection;
    private readonly ConnectionsViewModel _page;
    private readonly IConnectionSignIn? _signIn;
    private Once _start = new();
    private readonly Once _cancel = new();
    private readonly Once _signOut = new();

    /// <summary>The question that is drawn, and the dialog it is drawn in. An answer is given for this one and no other.</summary>
    private ConnectionSignInQuestion? _drawn;
    private DialogRequest? _dialog;

    /// <summary>The last press of Sign in.</summary>
    private SeenConnection? _started;

    /// <summary>Where the user was as they pressed Sign in or Read and answer; null when nothing is to open by itself.</summary>
    private int? _follows;

    /// <summary>The buttons as they were last told of.</summary>
    private (bool SignIn, bool Answer, bool Cancel, bool SignOut) _buttons;

    /// <summary>The buttons take each other's place: Cancel comes where Sign in was, and Sign out where Cancel was. A press meant for the one doesn't count for the other.</summary>
    private readonly PressesInPlace _presses;
    private (bool SignIn, string SignInText, bool Answer, bool Cancel, bool SignOut) _drawnButtons;

    /// <summary>A client id was taken, and the question that has it isn't here yet.</summary>
    private bool _isIdGiven;

    internal ConnectionSignInViewModel(ConnectionDetailViewModel connection)
    {
        _connection = connection;
        _page = connection.Page;
        _signIn = _page.Services.SignIn;
        _presses = new PressesInPlace(_page.Services.Time, _page.Services.Keyboard);
        Show();
    }

    private ConnectionSignInRow? Row => _signIn is null ? null : _connection.Row.SignIn;

    private ConnectionSignInQuestion? Question => Row?.Attempt is { Step: ConnectionSignInStep.Asking, Question: { } asked } ? asked : null;

    /// <summary>An access of this connection couldn't be deleted (<see cref="ConnectionsState.SignInsLeft"/>).</summary>
    private bool IsLeft => _page.IsSignInLeft(_connection.Ref);

    /// <summary>The user signed out, and the keychain hasn't answered yet: it can be asking them first.</summary>
    private bool IsSigningOut => _page.IsSigningOut(_connection.Ref);

    /// <summary>There is something to say: the server asked for a sign-in, or something is left of one.</summary>
    public bool IsShown => Row is { } row && (IsLeft || IsSigningOut || row != new ConnectionSignInRow(ConnectionSignInState.NotAskedFor));

    /// <summary>How it stands, in one sentence.</summary>
    public string Standing => Row is { } row ? SignInSentences.StandingOf(row, _page.Services.Time.LocalTimeZone, isOffered: row.Attempt is null && !IsSigningOut) : string.Empty;

    /// <summary>All else there is to say of it, a line each.</summary>
    public IReadOnlyList<string> Lines { get; private set; } = [];

    public bool HasLines => Lines.Count > 0;

    /// <summary>In a word or two, beside the heading, as the list has it; empty when the server hasn't asked for one, or while the user's Sign out waits.</summary>
    public string State => IsSigningOut ? string.Empty : Row switch
    {
        { Attempt: { } attempt } => SignInSentences.StateOf(attempt.Step),
        { State: ConnectionSignInState.SignedIn } => SignInSentences.SignedIn,
        { State: ConnectionSignInState.Again } => SignInSentences.Again,
        { State: ConnectionSignInState.Needed } => SignInSentences.Needed,
        _ => string.Empty,
    };

    public bool HasState => State.Length > 0;

    public StatusMarkKind StateMark => !HasState ? StatusMarkKind.None
        : Row!.Attempt is { Step: not ConnectionSignInStep.Asking } ? StatusMarkKind.Working
        : IsSignedIn ? StatusMarkKind.Done
        : StatusMarkKind.NeedsYou;

    /// <summary>Its colour's other half: in use, not waiting for anybody.</summary>
    public bool IsSignedIn => HasState && Row is { Attempt: null, State: ConnectionSignInState.SignedIn };

    /// <summary>The access can't be counted on once Saffron has closed (DQ-387): over the buttons, with the mark.</summary>
    public bool WarnsOfClosing => Row is { IsOnlyUntilClosed: true };

    /// <summary>The user's Sign out waits for the keychain (DQ-389): said with a spinner, in the place of the buttons.</summary>
    public bool ShowsSigningOut => IsSigningOut;

    public bool HasButtons => CanSignIn || CanAnswer || CanCancel || CanSignOut;

    public bool CanSignIn => ButtonsOf(Row).SignIn;

    public string SignInText => Row?.State is ConnectionSignInState.Again or ConnectionSignInState.SignedIn ? SignInSentences.Again : SignInSentences.SignIn;

    public string SignInName => $"{SignInText}: {_connection.Called}";

    /// <summary>The question waits, and isn't drawn: the user went elsewhere before it came, or another dialog was in the way.</summary>
    public bool CanAnswer => Question is not null && _drawn is null && Entry is null;

    public string AnswerName => $"{SignInSentences.Answer}: who gets the access for {_connection.Called}";

    public bool CanCancel => ButtonsOf(Row).Cancel;

    public string CancelName => $"Cancel signing in to {_connection.Called}";

    public bool CanSignOut => ButtonsOf(Row).SignOut;

    public string SignOutName => $"{SignInSentences.SignOut} of {_connection.Called}";

    /// <summary>The user's own client id, being entered; null while none is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEntering), nameof(CanAnswer))]
    public partial ConnectionClientIdEntry? Entry { get; private set; }

    public bool IsEntering => Entry is not null;

    /// <summary>All of it, for a screen reader.</summary>
    internal string Said => string.Join(' ', [Standing, .. Lines, .. (WarnsOfClosing ? (string[])[SignInSentences.OnlyUntilClosed] : []), .. (IsSigningOut ? (string[])[SignInSentences.SigningOut] : [])]);

    // --- the user's presses

    /// <summary>A press of a button begins, by the pointer or by a key.</summary>
    public void PressBegan(ConnectionSignInButton button, bool isPointer) => _presses.Began(button, isPointer);

    /// <summary>The press is made.</summary>
    public void Press(ConnectionSignInButton button)
    {
        if (_presses.Counts(button))
        {
            CommandOf(button).Execute(null);
        }
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        (bool, string, bool, bool, bool) buttons = (CanSignIn, SignInText, CanAnswer, CanCancel, CanSignOut);
        if (buttons != _drawnButtons)
        {
            _drawnButtons = buttons;
            _presses.Restart();
        }
    }

    private IRelayCommand CommandOf(ConnectionSignInButton button) => button switch
    {
        ConnectionSignInButton.SignIn => SignInCommand,
        ConnectionSignInButton.Answer => AnswerCommand,
        ConnectionSignInButton.Cancel => CancelCommand,
        ConnectionSignInButton.SignOut => SignOutCommand,
        _ => throw new ArgumentOutOfRangeException(nameof(button), button, "Not a button of a sign-in."),
    };

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task SignInAsync()
    {
        if (_started is { IsDropped: true })
        {
            // It can still wait for its turn, but comes to nothing: this press isn't the same one.
            _started = null;
            _start = new Once();
        }

        return _start.Run(StartAsync);
    }

    private Task StartAsync()
    {
        if (_signIn is not { } signIn)
        {
            return Task.CompletedTask;
        }

        ConnectionRef connection = _connection.Ref;
        SeenConnection seen = _page.See(connection, _connection.Row);
        seen.IsSignIn = true;
        _started = seen;
        _follows = _page.Moves;
        return _page.ChangeAsync(seen, (_, _) => seen.IsDropped ? Task.FromResult(ConnectionChange.Done) : signIn.StartAsync(connection, CancellationToken.None), change =>
        {
            if (!change.IsDone)
            {
                _follows = null;
            }
        });
    }

    [RelayCommand]
    private void Answer()
    {
        _page.Say(null);
        _isIdGiven = false;
        _follows = _page.Moves;
        Follow();
    }

    /// <summary>
    /// Takes no turn with the page's changes, as what waits there can be long. How it stands after, the row says; the answer counts only when it says why it came too late.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task CancelAsync() => _cancel.Run(() =>
    {
        _follows = null;
        CloseEntry();
        if (_signIn is not { } signIn)
        {
            return Task.CompletedTask;
        }

        ConnectionRef connection = _connection.Ref;
        int at = _page.Moves;
        _page.Say(null);
        return Task.Run(async () =>
        {
            try
            {
                ConnectionChange change = await signIn.CancelAsync(connection, CancellationToken.None).ConfigureAwait(false);
                if (change.Outcome == ConnectionChangeOutcome.NotAccepted)
                {
                    await _page.OnUiAsync(() =>
                    {
                        if (_page.Moves == at)
                        {
                            _page.SayOf(change, connection);
                        }

                        return true;
                    }).ConfigureAwait(false);
                }
            }
#pragma warning disable CA1031 // The row goes on saying that the sign-in is under way, with Cancel beside it.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                Subscription.Faulted?.Invoke(exception);
            }
        });
    });

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task SignOutAsync() => _signOut.Run(() =>
    {
        // Whatever the connection runs by then: an access the user wants gone goes.
        SeenConnection seen = _page.See(_connection.Ref);
        return _connection.Row.CallsRunning == 0 ? _page.SignOutAsync(seen) : _page.AskAsync(
            new DialogRequest(
                $"{SignInSentences.SignOut} of {_connection.Called}?",
                [new DialogRun(SignInSentences.SignOutCutsOff)],
                [],
                [new DialogButton(SignInSentences.Cancel, DialogButtonKind.Ghost), new DialogButton(SignInSentences.SignOut, DialogButtonKind.Danger)],
                FocusedButton: 0,
                CancelButton: 0),
            yes: 1,
            () => _page.SignOutAsync(seen),
            seen);
    });

    // --- the question

    /// <summary>Has what is open be what the engine asks now, and opens it for the user who waits for it here.</summary>
    internal void Follow()
    {
        ConnectionSignInQuestion? question = Question;
        if (_drawn is not null && !SignInDialog.IsSame(_drawn, question))
        {
            CloseDialog();
        }

        if (Entry is { } entry && entry.Question.Id != question?.Id)
        {
            CloseEntry();
        }

        if (question is null || _follows != _page.Moves || _drawn is not null || Entry is not null || (_isIdGiven && question.WantsClientId))
        {
            return;
        }

        _isIdGiven = false;
        if (question.WantsClientId)
        {
            Enter(question);
        }
        else
        {
            _ = AskAsync(question);
        }
    }

    private async Task AskAsync(ConnectionSignInQuestion question)
    {
        DialogPresenter dialogs = _page.Services.Dialogs;
        if (dialogs.Current is not null)
        {
            _follows = null;
            Tell();
            return;
        }

        DialogRequest dialog = SignInDialog.For(question, _connection.Called, _connection.Ref.IsUsers);
        _drawn = question;
        _dialog = dialog;
        Tell();
        int button = await dialogs.ShowAsync(dialog).ConfigureAwait(false);
        await (await _page.OnUiAsync(() => ReferenceEquals(_dialog, dialog) ? Answered(question, button) : Task.CompletedTask).ConfigureAwait(false)).ConfigureAwait(false);
    }

    /// <param name="question">The one that was drawn.</param>
    private async Task Answered(ConnectionSignInQuestion question, int button)
    {
        _drawn = null;
        _dialog = null;
        _follows = null;
        Tell();
        if (button == SignInDialog.ClientIdButton)
        {
            _follows = _page.Moves;
            Enter(question);
            return;
        }

        // What had the keyboard before the dialog went with the press. It goes to what is there once this answer has done its work.
        int at = _page.Moves;
        await (button == SignInDialog.OpenButton ? OpenBrowserAsync(question) : CancelAsync()).ConfigureAwait(false);
        await _page.OnUiAsync(() =>
        {
            if (_page.Moves == at && _page.Services.Dialogs.Current is null)
            {
                _page.AskFocus(ConnectionsFocus.SignIn);
            }

            return true;
        }).ConfigureAwait(false);
    }

    private Task OpenBrowserAsync(ConnectionSignInQuestion question)
    {
        IConnectionSignIn signIn = _signIn!;
        ConnectionRef connection = _connection.Ref;

        // It is the question that says what this is for, and the engine takes no other.
        SeenConnection seen = _page.See(connection);
        return _page.ChangeAsync(seen, (_, _) => signIn.OpenBrowserAsync(connection, question.Id, CancellationToken.None), change =>
        {
            if (change.Outcome == ConnectionChangeOutcome.NotAccepted && _page.IsStill(seen) && Question is { WantsClientId: true } now)
            {
                _follows = _page.Moves;
                Enter(now);
            }
        });
    }

    private void CloseDialog()
    {
        DialogRequest? dialog = _dialog;
        _drawn = null;
        _dialog = null;
        if (dialog is not null && ReferenceEquals(_page.Services.Dialogs.Current, dialog))
        {
            _page.Services.Dialogs.Choose(dialog.CancelButton);
            _page.AskFocus(ConnectionsFocus.SignIn);
        }

        Tell();
    }

    // --- the user's own client id (AC-24)

    private void Enter(ConnectionSignInQuestion question)
    {
        Entry = new ConnectionClientIdEntry(this, question);
        _page.AskFocus(ConnectionsFocus.ClientId);
        _page.Announce(Entry.Said);
    }

    private void CloseEntry() => Entry = null;

    internal string Called => _connection.Called;

    internal bool CanCopy => _page.Services.Clipboard is not null;

    /// <summary>It is a fixed text, the same for everybody, and never the address the browser opens.</summary>
    internal void CopyReturnAddress()
    {
        _page.Services.Clipboard?.SetText(ConnectionSignInQuestion.ReturnAddress);
        _page.Announce(SignInSentences.Copied);
    }

    internal void Back(ConnectionClientIdEntry entry)
    {
        if (ReferenceEquals(Entry, entry))
        {
            CloseEntry();
            _follows = _page.Moves;
            Follow();
        }
    }

    internal Task GiveAsync(ConnectionClientIdEntry entry)
    {
        string id = entry.Text.Trim();
        if (id.Length == 0 && entry.Question.ClientId == ConnectionClientIdUse.None)
        {
            _page.Say(SignInSentences.ClientIdMissing);
            _page.AskFocus(ConnectionsFocus.ClientId);
            return Task.CompletedTask;
        }

        IConnectionSignIn signIn = _signIn!;
        ConnectionRef connection = _connection.Ref;
        SeenConnection seen = _page.See(connection);
        return _page.ChangeAsync(seen, (_, _) => signIn.SetClientIdAsync(connection, entry.Question.Id, id, CancellationToken.None), change =>
        {
            if (!ReferenceEquals(Entry, entry))
            {
                return;
            }

            if (!change.IsDone)
            {
                _page.AskFocus(ConnectionsFocus.ClientId, seen: seen);
                return;
            }

            CloseEntry();
            _isIdGiven = id.Length > 0;
            _page.AskFocus(ConnectionsFocus.SignIn, seen: seen);
            Follow();
        });
    }

    // --- as it is now

    /// <summary>The row, or what is left of sign-ins, is another. Call on the UI thread.</summary>
    internal void Show()
    {
        Lines = [.. LinesOf()];
        _buttons = ButtonsOf(Row);
        Tell();
    }

    /// <summary>The user signs out: what was asked for before that opens nothing any more.</summary>
    internal void Forget() => _follows = null;

    /// <summary>The page shows something else: nothing opens by itself any more, and the sign-in goes on.</summary>
    internal void Leave()
    {
        _follows = null;
        _isIdGiven = false;
        CloseDialog();
        CloseEntry();
    }

    /// <summary>With <paramref name="row"/>, a button that is there goes or another comes: the keyboard can't stay where it is. Before it is shown.</summary>
    internal bool ChangesButtons(ConnectionSignInRow? row) => _signIn is not null && _buttons != ButtonsOf(row);

    /// <summary>While a Sign out waits there is none (DQ-389): the keyboard goes on with what the page has.</summary>
    private (bool SignIn, bool Answer, bool Cancel, bool SignOut) ButtonsOf(ConnectionSignInRow? row) => (
        row is { CanStart: true, Attempt: null } && !IsSigningOut,
        row?.Attempt is { Step: ConnectionSignInStep.Asking },
        row?.Attempt is not null,
        row is { Attempt: null } && !IsSigningOut && (IsLeft || row.State is ConnectionSignInState.SignedIn or ConnectionSignInState.Again));

    private void Tell() => OnPropertyChanged(new PropertyChangedEventArgs(string.Empty));

    private IEnumerable<string> LinesOf()
    {
        if (Row is not { } row)
        {
            yield break;
        }

        bool isSignedIn = row.State == ConnectionSignInState.SignedIn;
        if (SignInSentences.ReadsAs(row.Service) is string service)
        {
            yield return service;
        }

        if (row.Attempt is { } attempt)
        {
            yield return SignInSentences.TextOf(attempt.Step);
            if (isSignedIn)
            {
                yield return SignInSentences.EarlierStays;
            }
        }

        if (row.WhyNot is string not)
        {
            yield return not;
        }

        if (!IsSigningOut && SignInSentences.EndedOf(row, _connection.Ref.IsUsers) is string ended)
        {
            yield return ended;
        }

        if (isSignedIn)
        {
            // R-094 counts on it, so it stays there for as long as the access does.
            yield return SignInSentences.SaidDone;
        }

        if (row is { WantsMore: true, Attempt: null } && !IsSigningOut)
        {
            yield return SignInSentences.WantsMore;
        }

        if (row.WasDeletedForAddress)
        {
            yield return IsLeft ? SignInSentences.UnusedForAddress : SignInSentences.DeletedForAddress;
        }

        if (row.MayCountAt is { } counts)
        {
            yield return SignInSentences.MayCountAt(counts, IsLeft);
            if (SignInSentences.ReadsAs(counts) is string reads)
            {
                yield return reads;
            }
        }

        if (IsLeft)
        {
            yield return row.Attempt is null && !IsSigningOut ? $"{SignInSentences.StillKept} {SignInSentences.OutToTryAgain}" : SignInSentences.StillKept;
        }

        if (CanSignIn)
        {
            yield return SignInSentences.ReadingFirst;
        }
    }
}

/// <summary>The user's own client id for one service, as it is typed (AC-24). It is no secret, and Saffron takes none.</summary>
public sealed partial class ConnectionClientIdEntry : ObservableObject
{
    private readonly ConnectionSignInViewModel _of;
    private readonly Once _save = new();

    internal ConnectionClientIdEntry(ConnectionSignInViewModel of, ConnectionSignInQuestion question)
    {
        _of = of;
        Question = question;
        string? isWanted = question.WantsClientId ? SignInSentences.WantsClientId(question.Service) : null;
        string? isForAnother = question.ClientId == ConnectionClientIdUse.ForAnother ? SignInSentences.OwnIdForAnother : null;
        Intro = string.Join(' ', ((string?[])[isWanted, isForAnother, SignInSentences.ReadsAs(question.Service)]).OfType<string>());
        Register = SignInSentences.Register(question.Service);
        Kept = question.ClientId == ConnectionClientIdUse.None ? SignInSentences.ClientIdKept : $"{SignInSentences.ClientIdKept} {SignInSentences.ClientIdEmpty}";
    }

    /// <summary>The question it is for.</summary>
    internal ConnectionSignInQuestion Question { get; }

    public string Title => SignInSentences.ClientIdTitle(Question.Service);

    /// <summary>As the frame draws a section's heading; its accessible name is <see cref="Title"/>.</summary>
    public string Heading => Title.ToUpperInvariant();

    public string Intro { get; }

    public bool HasIntro => Intro.Length > 0;

    /// <summary>The first step.</summary>
    public string Register { get; }

    public string Kept { get; }

    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    public string FieldName => $"{SignInSentences.ClientIdLabel} of {_of.Called} at {Question.Service.Host}";

    public string SaveName => $"{SignInSentences.UseClientId} for {_of.Called}";

    /// <summary>The question can be answered without one, so there is a way back to it.</summary>
    public bool CanGoBack => !Question.WantsClientId;

    public string BackName => $"{SignInSentences.Back}: without another client id for {_of.Called}";

    public bool CanCopy => _of.CanCopy;

    internal string Said => $"{Title}. {Intro} {Register} {SignInSentences.ReturnAddressText} {ConnectionSignInQuestion.ReturnAddress}. {SignInSentences.ReturnAddressPort} {SignInSentences.EnterIt} {Kept}";

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task SaveAsync() => _save.Run(() => _of.GiveAsync(this), Text);

    [RelayCommand]
    private void Back() => _of.Back(this);

    [RelayCommand]
    private void Copy() => _of.CopyReturnAddress();
}

/// <summary>What is left of the sign-in of a connection that is gone, or that couldn't be deleted, in the page's list (AC-21).</summary>
public sealed class ConnectionSignInLeftRow
{
    private readonly Once _signOut = new();

    private readonly PressesInPlace _presses;

    /// <param name="presses">One for all the rows: each comes where the one before it was when that goes.</param>
    internal ConnectionSignInLeftRow(ConnectionSignInLeft left, Func<ConnectionSignInLeftRow, Task> signOut, PressesInPlace presses)
    {
        _presses = presses;
        Left = left;
        Text = ConnectionSentences.Called(left.Connection, left.ProjectName);
        string?[] notes = [left.IsKept ? SignInSentences.LeftKept : null, left.MayCountAt is { } at ? SignInSentences.MayCountAt(at, left.IsKept) : null, SignInSentences.ReadsAs(left.MayCountAt)];
        Note = string.Join(' ', notes.OfType<string>());
        SignOutName = $"{SignInSentences.SignOut} of {Text}, a sign-in nothing uses";
        SignOutCommand = new AsyncRelayCommand(() => _signOut.Run(() => signOut(this)), AsyncRelayCommandOptions.AllowConcurrentExecutions);
    }

    public ConnectionSignInLeft Left { get; }

    /// <summary>The connection it was for.</summary>
    public string Text { get; }

    public string Note { get; }

    public bool HasNote => Note.Length > 0;

    public bool CanSignOut => Left.IsKept;

    public string SignOutName { get; }

    public IAsyncRelayCommand SignOutCommand { get; }

    /// <summary>Whether a press of Sign out counts, asked as it begins and as it ends.</summary>
    public bool Accepts(bool isPointer) => _presses.Accepts(isPointer);
}
