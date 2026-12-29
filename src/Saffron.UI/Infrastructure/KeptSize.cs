using CommunityToolkit.Mvvm.ComponentModel;

namespace Saffron.UI.Infrastructure;

/// <summary>
/// The size the user gave a part of the window (the drawer's height, feature 0044, AC-2; the right-hand panel's width, feature 0050, AC-5), one per window. What they chose is
/// kept as it is; it is brought into range only as it is drawn. A read or a write that fails leaves the size in memory. UI thread only.
/// </summary>
/// <param name="read">Reads what is kept; null when nothing is.</param>
/// <param name="write">Keeps a size, or with null the default; null when nothing is kept.</param>
public abstract partial class KeptSize(Func<CancellationToken, Task<double?>>? read, Func<double?, CancellationToken, Task>? write, IUiDispatcher ui, TimeProvider? time) : ObservableObject
{
    /// <summary>How long no key has moved the splitter before the size is kept.</summary>
    internal static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(600);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private ITimer? _resting;
    private double? _kept;
    private bool _wasChanged;

    /// <summary>The size the user chose, as last moved; null for the default.</summary>
    [ObservableProperty]
    public partial double? Chosen { get; private set; }

    /// <summary>The last write, for tests to await.</summary>
    internal Task Writing { get; private set; } = Task.CompletedTask;

    /// <summary>Reads what the last launch left; a size moved meanwhile stands.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        if (read is null)
        {
            return;
        }

        double? size;
        try
        {
            size = await Task.Run(() => read(cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return;
        }

        ui.Post(() =>
        {
            if (!_wasChanged)
            {
                Chosen = _kept = size;
            }
        });
    }

    /// <summary>The splitter moves: nothing is kept until <see cref="Keep"/>.</summary>
    public void Move(double size)
    {
        _wasChanged = true;
        Chosen = size;
    }

    /// <summary>The drag, or the run of keys, ended: what was chosen is kept, once.</summary>
    public void Keep()
    {
        if (write is null || !_wasChanged || Chosen == _kept)
        {
            return;
        }

        double? size = _kept = Chosen;
        Writing = WriteAsync(write, Writing, size);
    }

    /// <summary>One press of an arrow key on the splitter: a run of them is kept once, when it ends.</summary>
    public void MoveByKey(double size)
    {
        Move(size);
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
    private static async Task WriteAsync(Func<double?, CancellationToken, Task> write, Task before, double? size)
    {
        await before.ConfigureAwait(false);
        try
        {
            await Task.Run(() => write(size, CancellationToken.None)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The size holds in memory for as long as Saffron runs.
        }
    }
}
