using System.Globalization;
using Saffron.Contracts.Windowing;
using Saffron.Core.Storage;

namespace Saffron.Core.Workspace;

/// <summary>
/// Feature 0044, AC-2 (DQ-9), and feature 0050, AC-5: the sizes the user gave the window's parts, in the settings table of Saffron's own database and nowhere else. Nothing of them is logged.
/// </summary>
internal sealed class WindowSizesService(IThreadStore store, TimeProvider time) : IWindowSizes
{
    /// <summary>The terminal drawer's height: a JSON number, or <c>null</c> once it was reset. Absent until the user moves the splitter.</summary>
    public const string TerminalHeightKey = "window.terminal_height";

    /// <summary>The width of the panel at the thread's right (feature 0050, AC-5): as the height is kept.</summary>
    public const string PanelWidthKey = "window.panel_width";

    private const string Default = "null";

    public Task<double?> ReadTerminalHeightAsync(CancellationToken cancellationToken) => ReadAsync(TerminalHeightKey, cancellationToken);

    public Task SetTerminalHeightAsync(double? height, CancellationToken cancellationToken) => SetAsync(TerminalHeightKey, height, cancellationToken);

    public Task<double?> ReadPanelWidthAsync(CancellationToken cancellationToken) => ReadAsync(PanelWidthKey, cancellationToken);

    public Task SetPanelWidthAsync(double? width, CancellationToken cancellationToken) => SetAsync(PanelWidthKey, width, cancellationToken);

    private async Task<double?> ReadAsync(string key, CancellationToken cancellationToken)
    {
        string? saved = await store.ReadSettingAsync(key, cancellationToken).ConfigureAwait(false);
        return double.TryParse(saved, NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out double size) && IsSize(size) ? size : null;
    }

    private async Task SetAsync(string key, double? size, CancellationToken cancellationToken)
    {
        if (size is { } chosen && !IsSize(chosen))
        {
            return;
        }

        string json = size?.ToString("R", CultureInfo.InvariantCulture) ?? Default;
        await store.WriteAsync(new WriteCommand([new SetSetting(key, json, time.GetUtcNow())], Flush: true), cancellationToken).ConfigureAwait(false);
    }

    private static bool IsSize(double size) => double.IsFinite(size) && size > 0;
}
