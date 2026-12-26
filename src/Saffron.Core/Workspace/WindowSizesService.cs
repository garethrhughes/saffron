using System.Globalization;
using Saffron.Contracts.Windowing;
using Saffron.Core.Storage;

namespace Saffron.Core.Workspace;

/// <summary>
/// Feature 0044, AC-2 (DQ-9): the sizes the user gave the window's parts, in the settings table of Saffron's own database and nowhere else. Nothing of them is logged.
/// </summary>
internal sealed class WindowSizesService(IThreadStore store, TimeProvider time) : IWindowSizes
{
    /// <summary>The terminal drawer's height: a JSON number, or <c>null</c> once it was reset. Absent until the user moves the splitter.</summary>
    public const string TerminalHeightKey = "window.terminal_height";

    private const string Default = "null";

    public async Task<double?> ReadTerminalHeightAsync(CancellationToken cancellationToken)
    {
        string? saved = await store.ReadSettingAsync(TerminalHeightKey, cancellationToken).ConfigureAwait(false);
        return double.TryParse(saved, NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out double height) && IsHeight(height) ? height : null;
    }

    public async Task SetTerminalHeightAsync(double? height, CancellationToken cancellationToken)
    {
        if (height is { } chosen && !IsHeight(chosen))
        {
            return;
        }

        string json = height?.ToString("R", CultureInfo.InvariantCulture) ?? Default;
        await store.WriteAsync(new WriteCommand([new SetSetting(TerminalHeightKey, json, time.GetUtcNow())], Flush: true), cancellationToken).ConfigureAwait(false);
    }

    private static bool IsHeight(double height) => double.IsFinite(height) && height > 0;
}
