using Saffron.Contracts.Windowing;

namespace Saffron.Contracts.Fakes;

/// <summary>The window's sizes in memory (feature 0044, AC-2): the default until changed.</summary>
public sealed class FakeWindowSizes : IWindowSizes
{
    /// <summary>What is kept: a test sets what the last launch left.</summary>
    public double? TerminalHeight { get; set; }

    /// <summary>The panel's width that is kept.</summary>
    public double? PanelWidth { get; set; }

    /// <summary>Every width written, in order.</summary>
    public List<double?> WidthsWritten { get; } = [];

    /// <summary>Every height written, in order.</summary>
    public List<double?> Written { get; } = [];

    /// <summary>Thrown by the next reads and writes: a store that failed.</summary>
    public Exception? Failure { get; set; }

    public Task<double?> ReadTerminalHeightAsync(CancellationToken cancellationToken) =>
        Failure is { } failure ? Task.FromException<double?>(failure) : Task.FromResult(TerminalHeight);

    public Task SetTerminalHeightAsync(double? height, CancellationToken cancellationToken)
    {
        lock (Written)
        {
            Written.Add(height);
        }

        if (Failure is { } failure)
        {
            return Task.FromException(failure);
        }

        TerminalHeight = height;
        return Task.CompletedTask;
    }

    public Task<double?> ReadPanelWidthAsync(CancellationToken cancellationToken) =>
        Failure is { } failure ? Task.FromException<double?>(failure) : Task.FromResult(PanelWidth);

    public Task SetPanelWidthAsync(double? width, CancellationToken cancellationToken)
    {
        lock (WidthsWritten)
        {
            WidthsWritten.Add(width);
        }

        if (Failure is { } failure)
        {
            return Task.FromException(failure);
        }

        PanelWidth = width;
        return Task.CompletedTask;
    }
}
