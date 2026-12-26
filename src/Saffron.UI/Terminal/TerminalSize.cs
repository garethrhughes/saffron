using CommunityToolkit.Mvvm.ComponentModel;
using Saffron.Contracts.Windowing;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Terminal;

/// <summary>
/// How high the user made the drawer (feature 0044, AC-2; DQ-9), one per window. What they chose is kept as it is; it is brought into range only as it is
/// drawn. A read or a write that fails leaves the height in memory. UI thread only.
/// </summary>
public sealed partial class TerminalSize(IWindowSizes? sizes, IUiDispatcher ui, TimeProvider? time = null) : ObservableObject
{
    /// <summary>How long no key has moved the splitter before the height is kept.</summary>
    internal static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(600);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private ITimer? _resting;
    private double? _kept;
    private bool _wasChanged;

    /// <summary>The height the user chose, as last moved; null for the default.</summary>
    [ObservableProperty]
    public partial double? Chosen { get; private set; }

    /// <summary>The last write, for tests to await.</summary>
    internal Task Writing { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// The height drawn: at least 140, at most 60 % of the window, and no more than leaves <paramref name="room"/> to the composer and the thread, but
    /// never under 140 (AC-2).
    /// </summary>
    /// <param name="chosen">What the user chose, or null.</param>
    /// <param name="window">The window's height.</param>
    /// <param name="room">What the column has left for the drawer.</param>
    public static double Drawn(double? chosen, double window, double room) =>
        Math.Round(Math.Max(Metrics.Terminal.MinHeight, Math.Min(chosen ?? Metrics.Terminal.DefaultHeight, Math.Min(window * Metrics.Terminal.MostOfWindow, room))));

    /// <summary>A height the user takes the splitter to: no further than the window can show.</summary>
    public static double Reach(double height, double window) =>
        Math.Clamp(Math.Round(height), Metrics.Terminal.MinHeight, Math.Max(Metrics.Terminal.MinHeight, window * Metrics.Terminal.MostOfWindow));

    /// <summary>Reads what the last launch left; a height moved meanwhile stands.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        if (sizes is null)
        {
            return;
        }

        double? height;
        try
        {
            height = await Task.Run(() => sizes.ReadTerminalHeightAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return;
        }

        ui.Post(() =>
        {
            if (!_wasChanged)
            {
                Chosen = _kept = height;
            }
        });
    }

    /// <summary>The splitter moves: nothing is kept until <see cref="Keep"/>.</summary>
    public void Move(double height)
    {
        _wasChanged = true;
        Chosen = height;
    }

    /// <summary>The drag, or the run of keys, ended: what was chosen is kept, once.</summary>
    public void Keep()
    {
        if (sizes is null || !_wasChanged || Chosen == _kept)
        {
            return;
        }

        double? height = _kept = Chosen;
        Writing = WriteAsync(sizes, Writing, height);
    }

    /// <summary>One press of Up or Down on the splitter: a run of them is kept once, when it ends.</summary>
    public void MoveByKey(double height)
    {
        Move(height);
        _resting ??= _time.CreateTimer(_ => ui.Post(Keep), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _resting.Change(Rest, Timeout.InfiniteTimeSpan);
    }

    /// <summary>A double click on the splitter: the default again.</summary>
    public void Reset()
    {
        _wasChanged = true;
        Chosen = null;
        Keep();
    }

    // One after another: the last one chosen is the one kept.
    private static async Task WriteAsync(IWindowSizes sizes, Task before, double? height)
    {
        await before.ConfigureAwait(false);
        try
        {
            await Task.Run(() => sizes.SetTerminalHeightAsync(height, CancellationToken.None)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The height holds in memory for as long as Saffron runs.
        }
    }
}
