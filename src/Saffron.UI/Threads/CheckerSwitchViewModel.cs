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
public sealed class CheckerSwitchViewModel(Func<CheckerChoice?, Task<CheckerSwitchResult>> set, Func<DialogRequest, Task<int>> ask)
{
    private string? _problem;
    private bool _isBusy;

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
        { NeedsYes: true } => AnswerSentences.OnModelChanged,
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
            AnswerSentences.AskMe, Press(() => TurnOffAsync(state, close)), isCurrent: !state.IsOn,
            detail: state.OffNotSaved ? AnswerSentences.OffNotSaved : string.Empty, detailIsWarning: true, trailing: state.OffNotSaved ? AnswerSentences.TryAgain : string.Empty);

        bool canChoose = state.Now is { Standing: not CheckerStanding.Failed };
        string known = state.Now is { } model ? $"{model.Name}. {AnswerSentences.Standing(model)}." : AnswerSentences.NoModel + ".";
        yield return PopoverItem.Option(
            state.NeedsYes ? AnswerSentences.ConfirmModel : AnswerSentences.AnswerForMe, Press(() => TurnOnAsync(state, close)), isCurrent: answers,
            detail: known, detailIsWarning: state.Now is not { Standing: CheckerStanding.Passed }, isEnabled: canChoose);
        if (!canChoose)
        {
            yield return PopoverItem.Option(AnswerSentences.ChooseModel, new RelayCommand(() =>
            {
                close();
                openProviders();
            }));
        }

        if (_problem is { } problem)
        {
            yield return PopoverItem.Note(problem);
        }

        yield return PopoverItem.Note(AnswerSentences.Explanation(state.Provider));
    }

    private AsyncRelayCommand Press(Func<Task> press) => new(async () =>
    {
        if (_isBusy)
        {
            return;
        }

        _isBusy = true;
        try
        {
            await press().ConfigureAwait(true);
        }
        finally
        {
            _isBusy = false;
        }
    });

    private async Task TurnOffAsync(CheckerSwitch shown, Action close)
    {
        close();
        if (!shown.IsOn && !shown.OffNotSaved)
        {
            return;
        }

        // The engine's state says that it couldn't be saved, for as long as that is so.
        Show(await set(null).ConfigureAwait(true) == CheckerSwitchResult.NotSaved, null);
    }

    private async Task TurnOnAsync(CheckerSwitch shown, Action close)
    {
        close();
        if (shown is { IsOn: true, NeedsYes: false } || shown.Now is not { Standing: not CheckerStanding.Failed } model)
        {
            return;
        }

        bool warned = false;
        if (model.Standing == CheckerStanding.Untested)
        {
            if (await ask(AnswerSentences.Warning(model)).ConfigureAwait(true) != AnswerSentences.UseButton)
            {
                return;
            }

            warned = true;
        }

        CheckerSwitchResult result = await set(new CheckerChoice(model.Name, warned)).ConfigureAwait(true);
        Show(result != CheckerSwitchResult.Done, result switch
        {
            CheckerSwitchResult.NotSaved => AnswerSentences.OnNotSaved,
            CheckerSwitchResult.NotOffered => AnswerSentences.NotOffered,
            _ => AnswerSentences.Changed,
        });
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
