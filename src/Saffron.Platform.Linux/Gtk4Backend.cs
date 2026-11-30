using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Saffron.Platform.Linux.Corrections;
using Saffron.Platform.Linux.Windowing;

namespace Saffron.Platform.Linux;

/// <summary>
/// Registers the whole GTK4 correction layer. Each line is one named gap in the experimental backend
/// (<c>Microsoft.Maui.Platforms.Linux.Gtk4</c> 0.1.0-preview.16) and can be deleted on its own when upstream
/// closes it; the numbers are those in spikes/s1-s2-gtk4/RESULT.md, "Backend bugs and missing handlers hit".
/// </summary>
public static class Gtk4Backend
{
    public static MauiAppBuilder UseSaffronGtk4Corrections(this MauiAppBuilder builder, IReadOnlyDictionary<string, PangoFont> fontsByAlias)
    {
        builder.ConfigureMauiHandlers(handlers => handlers.AddHandler<Border, SizedBorderHandler>()); // gap 1, and the S6 stroke offset
        BorderStrokeIsWholePixels.Register(); // gap 2
        LabelIgnoresLineBreakMode.Register(); // gap 4
        SpanMarkupUsesAliasAndPoints.Register(fontsByAlias); // gap 7
        Gtk4WindowFrame.Register(); // gap 20, and the app's own window frame
        return builder;
    }
}
