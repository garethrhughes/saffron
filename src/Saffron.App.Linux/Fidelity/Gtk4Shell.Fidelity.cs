using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;
using Saffron.UI.Design;
using Saffron.UI.Shell;

namespace Saffron.App.Linux;

/// <summary>
/// Fidelity hooks (ADR 0015), compiled only with SAFFRON_FIDELITY_HOOKS. With <c>--fidelity-out</c> the app
/// shows a frame's example content, waits for layout to settle, writes the box of every element that carries
/// a design id to <c>geometry.json</c>, and then writes an empty <c>ready</c> file. The script that launched
/// it captures the screen and stops the process.
/// </summary>
public sealed partial class Gtk4Shell
{
    private const string MainFixture = "Main";
    private const string GeometryFileName = "geometry.json";
    private const string ReadyFileName = "ready";
    private const int BoxDecimals = 3;

    // Layout and font loading finish within a few frames; the spike measured content laid out about 1 s after start.
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(1500);

    partial void AfterAttach(Page page, Gtk.Window window)
    {
        if (options.FidelityOutputDirectory is not { } directory)
        {
            return;
        }

        if (options.FidelityFixture == MainFixture && page.BindingContext is ShellViewModel shell)
        {
            // docs/design/Main.dc.html: "1 needs you" in the status pill and the avatar "GH" on the rail.
            shell.ThreadsNeedingYou = 1;
            shell.AvatarInitials = "GH";
        }

        page.Dispatcher.DispatchDelayed(SettleTime, () =>
        {
            try
            {
                Directory.CreateDirectory(directory);
                WriteGeometry(page, window, Path.Combine(directory, GeometryFileName));
                File.WriteAllText(Path.Combine(directory, ReadyFileName), string.Empty);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                FidelityDumpFailed(logger, exception.GetType().Name);
            }
        });
    }

    /// <summary>One entry per design id: the box GTK allocated and drew, in window coordinates.</summary>
    private static void WriteGeometry(Page page, Gtk.Window window, string path)
    {
        using FileStream stream = File.Create(path);
        using Utf8JsonWriter json = new(stream, new JsonWriterOptions { Indented = true });
        json.WriteStartArray();
        foreach (IVisualTreeElement element in ((IVisualTreeElement)page).GetVisualTreeDescendants())
        {
            if (element is not VisualElement visual || DesignId.GetId(visual) is not { } id
                || visual.Handler?.PlatformView is not Gtk.Widget widget || !widget.ComputeBounds(window, out Graphene.Rect bounds))
            {
                continue;
            }

            json.WriteStartObject();
            json.WriteString("id", id);
            json.WriteString("type", visual.GetType().Name);
            json.WriteBoolean("visible", visual.IsVisible && widget.GetMapped());
            json.WriteNumber("x", Math.Round(bounds.GetX(), BoxDecimals));
            json.WriteNumber("y", Math.Round(bounds.GetY(), BoxDecimals));
            json.WriteNumber("w", Math.Round(bounds.GetWidth(), BoxDecimals));
            json.WriteNumber("h", Math.Round(bounds.GetHeight(), BoxDecimals));
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    [LoggerMessage(EventId = 2001, Level = LogLevel.Error, Message = "The fidelity dump could not be written: {Reason}")]
    private static partial void FidelityDumpFailed(ILogger logger, string reason);
}
