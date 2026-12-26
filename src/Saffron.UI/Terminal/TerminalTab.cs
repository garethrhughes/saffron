using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;

namespace Saffron.UI.Terminal;

/// <summary>Whole lines selected, by number: from where the selection began to where it was last taken.</summary>
public readonly record struct LineSelection(long Anchor, long Head)
{
    public long From => Math.Min(Anchor, Head);

    public long To => Math.Max(Anchor, Head);

    public long Count => To - From + 1;

    public bool Holds(long number) => number >= From && number <= To;
}

/// <summary>One command's tab in the drawer (feature 0044, AC-5 to AC-8).</summary>
public sealed partial class TerminalTab : ObservableObject
{
    public TerminalTab(long seq, CommandRun run, Action<TerminalTab> select, Action<TerminalTab> close)
    {
        Seq = seq;
        Run = run;
        Output = new CommandOutput(run.Text);
        SelectCommand = new RelayCommand(() => select(this));
        CloseCommand = new RelayCommand(() => close(this));
        ShowRun();
    }

    /// <summary>The command's row in the thread.</summary>
    public long Seq { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Mark), nameof(AccessibleName), nameof(IsRunning))]
    public partial CommandRun Run { get; private set; }

    public CommandOutput Output { get; }

    public string Label => TerminalSentences.Label(Run.Text);

    /// <summary>The whole command, on its tooltip.</summary>
    public string Command => Run.Text;

    public string AccessibleName => TerminalSentences.TabName(Run);

    public string CloseName => TerminalSentences.CloseTab(Run);

    public string RunBy => TerminalSentences.RunBy(Run);

    public bool IsRunning => Run.State == CommandState.Running;

    /// <summary>The running dot, the check for a 0, and the cross for every other end (WsStates: failed or stopped).</summary>
    public StatusMarkKind Mark => Run switch
    {
        { State: CommandState.Running } => StatusMarkKind.Working,
        { State: CommandState.Exited, ExitCode: 0 } => StatusMarkKind.Done,
        _ => StatusMarkKind.Stopped,
    };

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial LineSelection? Selection { get; set; }

    public IRelayCommand SelectCommand { get; }

    public IRelayCommand CloseCommand { get; }

    // The lines that were selected when this thread was last shown, until the output that has them is here.
    internal KeptTab? Restored { get; init; }

    /// <summary>What the lines selected say now; null without any.</summary>
    internal string? SelectedText => Selection is { } lines ? Output.TextOf(lines.From, lines.To) : null;

    private bool _restored;

    /// <summary>Lines are selected, or were when the thread was left and its output, which says whether they still are, isn't here yet.</summary>
    internal bool HoldsSelection => Selection is not null || (!_restored && Restored is { Selection: not null, SelectedText: not null });

    /// <summary>Its kept output was asked for, so it is asked for once.</summary>
    internal bool IsRead { get; set; }

    public void Take(CommandRun run)
    {
        Run = run;
        ShowRun();
    }

    public void ShowLive(ToolOutputChanged output)
    {
        if (IsRunning)
        {
            Keep(Output.ShowLive(output));
        }
    }

    public void ShowKept(KeptOutput kept)
    {
        Keep(Output.ShowKept(kept, Run));

        // Nothing more comes, so what is not selected again by now never is.
        _restored = true;
    }

    private void ShowRun()
    {
        if (!IsRunning && !IsRead)
        {
            Output.ShowEnd(Run);
        }
    }

    // AC-12: a selection goes only when one of its lines is gone or changed; the newest line can go away while a command prints (a progress bar it
    // wiped), and then the lines before it stay selected.
    private void Keep(long? changedFrom)
    {
        if (Selection is { } lines)
        {
            LineSelection left = new(Math.Min(lines.Anchor, Output.LastLine), Math.Min(lines.Head, Output.LastLine));
            Selection = lines.From <= Output.LastLine && Output.Has(left.From, left.To) && !(left.To >= changedFrom) ? left : null;
        }

        if (!_restored && Output.HasLines)
        {
            _restored = true;
            if (Selection is null && Restored is { Selection: { } before, SelectedText: { } text } && Output.Has(before.From, before.To)
                && Output.TextOf(before.From, before.To).StartsWith(text, StringComparison.Ordinal))
            {
                Selection = before;
            }
        }
    }
}
