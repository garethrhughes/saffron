using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;

namespace Saffron.UI.Threads;

/// <summary>
/// The switch in the permission chip's list (feature 0046, AC-1 to AC-3): whether a model answers this thread's requests to run a command. Only what a press of the user's runs makes a
/// <see cref="CheckerChoice"/>, and it says "warned" only after they went on past the warning. Used on the UI thread.
/// </summary>
/// <param name="set">Turns it on with a choice, or off with null.</param>
/// <param name="ask">Shows a dialog and answers with the button chosen.</param>
public sealed class CheckerSwitchViewModel(Func<CheckerChoice?, CancellationToken, Task<CheckerSwitchResult>> set, Func<DialogRequest, Task<int>> ask)
{
    private string? _problem;

    // Takes back the yes that is on its way, from the press to the engine's answer; null without one.
    private Func<Task>? _takeBack;
    private int _saving;
    private Task _saves = Task.CompletedTask;

    /// <summary>What the list shows of a save has changed; its owner draws it again if it is open.</summary>
    public event Action? SavingEnded;

    /// <summary>What the list shows has changed: a problem to read. The list's owner opens it.</summary>
    public event Action? ProblemShown;

    /// <summary>As the engine, or the form, has it now; null where it isn't offered.</summary>
    public CheckerSwitch? State { get; private set; }

    public void Apply(CheckerSwitch? state) => State = state;

    /// <summary>The chip's words while it is on; null while it is off, when the chip says what it always did.</summary>
    public string? ChipLabel => State switch
    {
        not { IsOn: true } => null,
        { Now: null } => AnswerSentences.OnNoModel,
        { Now.Standing: CheckerStanding.Failed } => AnswerSentences.OnModelFailed,
        { NeedsYes: true } => AnswerSentences.OnNeedsYes,
        { IsUntested: true } => AnswerSentences.OnUntested,
        _ => AnswerSentences.On,
    };

    public string Tooltip => State switch
    {
        { OffNotSaved: true } => AnswerSentences.OffNotSaved,
        { IsOn: true } state => AnswerSentences.Tooltip(state),
        _ => string.Empty,
    };

    /// <summary>The list closed: what went wrong has been read.</summary>
    public void Closed() => _problem = null;

    /// <param name="close">Closes the list.</param>
    /// <param name="openProviders">Where the model is chosen.</param>
    internal IEnumerable<PopoverItem> Items(Action close, Action openProviders)
    {
        if (State is not { } state)
        {
            yield break;
        }

        bool answers = state is { IsOn: true, NeedsYes: false, Now: not null };
        yield return PopoverItem.Option(
            AnswerSentences.AskMe, new AsyncRelayCommand(() => TurnOffAsync(close)), isCurrent: !state.IsOn,
            detail: state.OffNotSaved ? AnswerSentences.OffNotSaved : string.Empty, detailIsWarning: true, trailing: state.OffNotSaved ? AnswerSentences.TryAgain : string.Empty);

        bool canChoose = state.Now is { Standing: not CheckerStanding.Failed };
        string known = state.Now is { } model ? $"{model.Name}. {AnswerSentences.Standing(model)}." : AnswerSentences.NoModel + ".";
        yield return PopoverItem.Option(
            state.NeedsYes && canChoose ? AnswerSentences.ConfirmModel : AnswerSentences.AnswerForMe, new AsyncRelayCommand(() => TurnOnAsync(state, close)), isCurrent: answers,
            detail: known, detailIsWarning: state.Now is not { Standing: CheckerStanding.Passed }, isEnabled: canChoose);
        if (!canChoose)
        {
            yield return PopoverItem.Option(AnswerSentences.ChooseModel, new RelayCommand(() =>
            {
                close();
                openProviders();
            }));
        }

        if (_saving > 0)
        {
            yield return PopoverItem.Note(AnswerSentences.Saving);
        }

        if (_problem is { } problem)
        {
            yield return PopoverItem.Note(problem);
        }

        bool isOfBefore = answers && state.LooksAtEverything;
        if (isOfBefore)
        {
            yield return PopoverItem.Note(AnswerSentences.LooksAtEverything);
        }

        yield return PopoverItem.Note(AnswerSentences.Explanation(state.Provider, state.Registries, onceChosenAgain: isOfBefore));
    }

    /// <summary>Never held back: it goes to the engine at once, and a yes on its way is taken back. Also where the list says that it is off: a yes can have counted since that was drawn.</summary>
    private async Task TurnOffAsync(Action close)
    {
        close();
        Task cancelling = _takeBack?.Invoke() ?? Task.CompletedTask;
        _takeBack = null;

        // The engine's state says that it couldn't be saved, for as long as that is so.
        Show(await SaveAsync(null, CancellationToken.None).ConfigureAwait(true) == CheckerSwitchResult.NotSaved, null);
        await cancelling.ConfigureAwait(true);
    }

    private async Task TurnOnAsync(CheckerSwitch shown, Action close)
    {
        close();
        if (_takeBack is not null || shown is { IsOn: true, NeedsYes: false, LooksAtEverything: false } || shown.Now is not { Standing: not CheckerStanding.Failed } model)
        {
            return;
        }

        using CancellationTokenSource mine = new();
        _takeBack = mine.CancelAsync;
        CheckerSwitchResult result;
        try
        {
            bool warned = false;
            if (model.Standing == CheckerStanding.Untested)
            {
                if (await ask(AnswerSentences.Warning(model)).ConfigureAwait(true) != AnswerSentences.UseButton || mine.IsCancellationRequested)
                {
                    return;
                }

                warned = true;
            }

            result = await SaveAsync(new CheckerChoice(model.Name, warned) { Explanation = CheckerExplanations.Current }, mine.Token).ConfigureAwait(true);
            if (mine.IsCancellationRequested)
            {
                return;
            }
        }
        finally
        {
            // Taken back, there can be another by now.
            _takeBack = mine.IsCancellationRequested ? _takeBack : null;
        }

        Show(result != CheckerSwitchResult.Done, result switch
        {
            CheckerSwitchResult.NotSaved => AnswerSentences.OnNotSaved,
            CheckerSwitchResult.NotOffered => AnswerSentences.NotOffered,
            _ => AnswerSentences.Changed,
        });
    }

    /// <summary>A yes goes after everything before it: sent beside an earlier one's no, it could reach the engine first. A no waits for nothing.</summary>
    private async Task<CheckerSwitchResult> SaveAsync(CheckerChoice? choice, CancellationToken takenBack)
    {
        Task before = _saves;
        TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _saves = Task.WhenAll(before, ended.Task);
        _saving++;
        try
        {
            if (choice is not null)
            {
                await before.ConfigureAwait(true);
            }

            return takenBack.IsCancellationRequested ? CheckerSwitchResult.TurnedOff : await set(choice, takenBack).ConfigureAwait(true);
        }
        finally
        {
            ended.SetResult();
            _saving--;
            SavingEnded?.Invoke();
        }
    }

    private void Show(bool failed, string? problem)
    {
        if (failed)
        {
            _problem = problem;
            ProblemShown?.Invoke();
        }
    }
}
