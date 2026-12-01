using CommunityToolkit.Mvvm.ComponentModel;
using Saffron.Contracts.Input;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Controls;

/// <summary>How a run of a dialog's text is drawn: the body's ink, the thread's title in the title ink at 600, a literal in Geist Mono.</summary>
public enum DialogRunStyle
{
    Plain,
    Strong,
    Mono,
}

/// <summary>A run of a dialog's text (frame Dialogs: "<b>Compare embedding models</b>. Its messages…").</summary>
public sealed record DialogRun(string Text, DialogRunStyle Style = DialogRunStyle.Plain);

/// <summary>A dialog button's look, from the frame's three: no border, raised, danger text and border.</summary>
public enum DialogButtonKind
{
    Ghost,
    Raised,
    Danger,
}

public sealed record DialogButton(string Text, DialogButtonKind Kind);

/// <summary>The frame's two widths: 440 (DQ-23 and the answers), 520 where three answers must fit on one row (DQ-50).</summary>
public enum DialogWidth
{
    Standard,
    Wide,
}

/// <summary>
/// What a dialog shows: a title, a body, warning rows with the warn triangle, and buttons. <paramref name="Buttons"/>
/// are in the order drawn, left to right: the frame reads its answers right to left, the most destructive at the right.
/// </summary>
/// <param name="FocusedButton">Where keyboard focus starts (Cancel in every frame).</param>
/// <param name="CancelButton">The answer Escape gives.</param>
public sealed record DialogRequest(
    string Title,
    IReadOnlyList<DialogRun> Body,
    IReadOnlyList<IReadOnlyList<DialogRun>> Warnings,
    IReadOnlyList<DialogButton> Buttons,
    int FocusedButton,
    int CancelButton,
    DialogWidth Width = DialogWidth.Standard);

/// <summary>
/// The window's one modal dialog, drawn inside the window over a scrim (frame Dialogs; no native window). A view model
/// asks with <see cref="ShowAsync"/> and gets the index of the button chosen; the window's dialog host draws
/// <see cref="Current"/> and moves keyboard focus to <see cref="FocusIndex"/>. While a dialog shows it owns Escape
/// (its cancel answer), Tab and Shift+Tab (cycling its buttons, never leaving it) and Enter (the focused button: focus
/// starts on a button, so Enter never acts on anything behind the dialog). Used on the UI thread only.
/// </summary>
public sealed partial class DialogPresenter(IKeyboardService keyboard) : ObservableObject
{
    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);
    private static readonly KeyChord Enter = new(KeyModifiers.None, KeyNames.Enter);
    private static readonly KeyChord Tab = new(KeyModifiers.None, KeyNames.Tab);
    private static readonly KeyChord ShiftTab = new(KeyModifiers.Shift, KeyNames.Tab);

    private readonly List<IDisposable> _keys = [];
    private TaskCompletionSource<int>? _answer;

    /// <summary>The dialog on screen, or null.</summary>
    [ObservableProperty]
    public partial DialogRequest? Current { get; private set; }

    /// <summary>The button that has keyboard focus.</summary>
    [ObservableProperty]
    public partial int FocusIndex { get; private set; }

    /// <summary>
    /// Shows <paramref name="request"/> and completes with the index of the button chosen. A dialog asked for while
    /// another shows is not shown: it is answered with its own cancel button at once.
    /// </summary>
    public Task<int> ShowAsync(DialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Current is not null)
        {
            return Task.FromResult(request.CancelButton);
        }

        _answer = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        FocusIndex = request.FocusedButton;
        Current = request;
        _keys.Add(keyboard.Register(Escape, () => Take(() => Choose(request.CancelButton))));
        _keys.Add(keyboard.Register(Enter, () => Take(() => Choose(FocusIndex))));
        _keys.Add(keyboard.Register(Tab, () => Take(() => MoveFocus(1))));
        _keys.Add(keyboard.Register(ShiftTab, () => Take(() => MoveFocus(-1))));
        return _answer.Task;
    }

    /// <summary>
    /// Shows <paramref name="request"/> from any thread: the dialog is shown on the UI thread through
    /// <paramref name="ui"/>, and the answer completes wherever it is chosen.
    /// </summary>
    public Task<int> ShowFromAnyThreadAsync(IUiDispatcher ui, DialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(ui);
        TaskCompletionSource<int> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(() => _ = RelayAsync(request, answer));
        return answer.Task;
    }

    private async Task RelayAsync(DialogRequest request, TaskCompletionSource<int> answer) =>
        answer.TrySetResult(await ShowAsync(request).ConfigureAwait(false));

    /// <summary>A button was clicked, or Enter or Escape chose one: the dialog closes with that answer.</summary>
    public void Choose(int index)
    {
        if (_answer is not { } answer || Current is null)
        {
            return;
        }

        foreach (IDisposable key in _keys)
        {
            key.Dispose();
        }

        _keys.Clear();
        _answer = null;
        Current = null;
        answer.TrySetResult(index);
    }

    /// <summary>Keyboard focus moved to a button by other means (a click that focused it): Enter now chooses that one.</summary>
    public void FocusMoved(int index)
    {
        if (Current is { } request && index >= 0 && index < request.Buttons.Count)
        {
            FocusIndex = index;
        }
    }

    private void MoveFocus(int step)
    {
        if (Current is not { } request || request.Buttons.Count == 0)
        {
            return;
        }

        int count = request.Buttons.Count;
        FocusIndex = (((FocusIndex + step) % count) + count) % count;
    }

    private bool Take(Action action)
    {
        if (Current is null)
        {
            return false;
        }

        action();
        return true;
    }
}
