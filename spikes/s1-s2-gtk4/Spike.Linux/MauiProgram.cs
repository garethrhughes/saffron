using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Hosting;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Essentials.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Spike.UI;

namespace Spike.Linux;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        SpikeOptions.Theme = Env.Get("SPIKE_THEME", "dark");
        SpikeOptions.Corrected = Env.Get("SPIKE_FIX", "0") == "1";

        var builder = MauiApp
            .CreateBuilder()
            .UseMauiAppLinuxGtk4<App>()
            .ConfigureFonts(fonts =>
            {
                // One alias per weight, as the plan proposes.
                fonts.AddFont("Geist-Regular.ttf", "Geist400");
                fonts.AddFont("Geist-Medium.ttf", "Geist500");
                fonts.AddFont("Geist-SemiBold.ttf", "Geist600");
                fonts.AddFont("Geist-Bold.ttf", "Geist700");
                fonts.AddFont("GeistMono-Regular.ttf", "GeistMono400");
                fonts.AddFont("GeistMono-Medium.ttf", "GeistMono500");
                fonts.AddFont("GeistMono-SemiBold.ttf", "GeistMono600");
            });

        builder.AddLinuxGtk4Essentials();
        SpikeOptions.OwnDecorations = Decorations.Mode != "ssd";
        Decorations.Configure(builder);
        S6Chrome.Configure(builder);
        S6Page.NativeAutoSize = Env.Get("SPIKE_S6_AUTOSIZE", "native") == "native";

        if (SpikeOptions.Corrected)
        {
            Workarounds.Register();
            builder.ConfigureMauiHandlers(handlers => handlers.AddHandler<Border, SizedBorderHandler>());
        }

        return builder.Build();
    }
}

public static class Env
{
    public static string Get(string name, string fallback) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : fallback;

    public static int GetInt(string name, int fallback) => int.TryParse(Get(name, ""), out var v) ? v : fallback;
}

/// <summary>
/// The stock BorderHandler measures only its content, so WidthRequest/HeightRequest on a Border are ignored
/// (a 38x38 rail button comes out 18x18, an empty 3x20 indicator 0x0). This honours the explicit size.
/// </summary>
public sealed class SizedBorderHandler : BorderHandler
{
    public override Microsoft.Maui.Graphics.Size GetDesiredSize(double widthConstraint, double heightConstraint)
    {
        var measured = base.GetDesiredSize(widthConstraint, heightConstraint);
        if (VirtualView is not VisualElement element)
            return measured;
        double width = element.WidthRequest >= 0 ? Math.Min(element.WidthRequest, widthConstraint) : measured.Width;
        double height = element.HeightRequest >= 0 ? Math.Min(element.HeightRequest, heightConstraint) : measured.Height;
        return new Microsoft.Maui.Graphics.Size(width, height);
    }

    /// <summary>
    /// Found in S6: with a stroke, the content lands one stroke width too far right and down. MAUI insets the content
    /// by stroke + padding, and GTK's CSS border insets the widget's content box by the stroke again.
    /// </summary>
    public override void PlatformArrange(Microsoft.Maui.Graphics.Rect rect)
    {
        base.PlatformArrange(rect);
        if (Env.Get("SPIKE_BORDER_OFFSET_FIX", "1") != "1")
            return;
        if (VirtualView is Microsoft.Maui.IBorderView { Stroke: not null, StrokeThickness: > 0 } border && VirtualView is Microsoft.Maui.ICrossPlatformLayout layout)
        {
            double stroke = Math.Max(1, (int)border.StrokeThickness);
            layout.CrossPlatformArrange(new Microsoft.Maui.Graphics.Rect(-stroke, -stroke, rect.Width, rect.Height));
        }
    }
}

/// <summary>Mapper additions the stock GTK4 handlers lack. Applied only in the "corrected" pass (SPIKE_FIX=1).</summary>
public static class Workarounds
{
    public static void Register()
    {
        // LabelHandler has no LineBreakMode mapping at all: every label wraps.
        LabelHandler.Mapper.AppendToMapping(nameof(Label.LineBreakMode), (handler, label) =>
        {
            if (label is not Label mauiLabel || handler.PlatformView is not { } native)
                return;
            switch (mauiLabel.LineBreakMode)
            {
                case LineBreakMode.TailTruncation:
                    native.SetWrap(false);
                    native.SetEllipsize(Pango.EllipsizeMode.End);
                    break;
                case LineBreakMode.HeadTruncation:
                    native.SetWrap(false);
                    native.SetEllipsize(Pango.EllipsizeMode.Start);
                    break;
                case LineBreakMode.MiddleTruncation:
                    native.SetWrap(false);
                    native.SetEllipsize(Pango.EllipsizeMode.Middle);
                    break;
                case LineBreakMode.NoWrap:
                    native.SetWrap(false);
                    native.SetEllipsize(Pango.EllipsizeMode.None);
                    break;
                default:
                    native.SetWrap(true);
                    native.SetEllipsize(Pango.EllipsizeMode.None);
                    break;
            }
        });

        // Spans: the stock markup passes the MAUI alias as font_family (Pango does not know it), writes the size
        // and letter spacing in points where MAUI means pixels, and can only say weight="bold".
        LabelHandler.Mapper.AppendToMapping("FormattedText", (handler, label) =>
        {
            if (label is not Label { FormattedText.Spans.Count: > 0 } mauiLabel || handler.PlatformView is not { } native)
                return;
            var markup = new System.Text.StringBuilder();
            foreach (var span in mauiLabel.FormattedText.Spans)
            {
                if (string.IsNullOrEmpty(span.Text))
                    continue;
                var attrs = new System.Text.StringBuilder();
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                if (span.TextColor is { } c)
                    attrs.Append(inv, $" foreground=\"#{(int)Math.Round(c.Red * 255):X2}{(int)Math.Round(c.Green * 255):X2}{(int)Math.Round(c.Blue * 255):X2}\"");
                if (span.FontFamily is { Length: > 0 } alias)
                {
                    var (family, weight) = Families.TryGetValue(alias, out var known) ? known : (alias, 400);
                    attrs.Append(inv, $" font_family=\"{family}\" weight=\"{weight}\"");
                }
                else if (span.FontAttributes.HasFlag(FontAttributes.Bold))
                    attrs.Append(" weight=\"bold\"");
                if (span.FontSize > 0 && span.IsSet(Span.FontSizeProperty))
                    attrs.Append(inv, $" size=\"{(int)Math.Round(span.FontSize * 0.75 * 1024)}\"");
                if (span.CharacterSpacing > 0)
                    attrs.Append(inv, $" letter_spacing=\"{(int)Math.Round(span.CharacterSpacing * 0.75 * 1024)}\"");
                var text = GLib.Functions.MarkupEscapeText(span.Text, -1);
                markup.Append(attrs.Length > 0 ? $"<span{attrs}>{text}</span>" : text);
            }
            native.SetMarkup(markup.ToString());
        });

        // Border: the stock handler truncates StrokeThickness to whole pixels and ignores StrokeDashArray.
        // Try the CSS route: a fractional border-width and border-style: dashed.
        void BorderCss(BorderHandler handler, Microsoft.Maui.IBorderView border)
        {
            if (handler.PlatformView is not { } native)
                return;
            bool dashed = border.StrokeDashPattern is { Length: > 0 };
            bool fractional = border.StrokeThickness != Math.Floor(border.StrokeThickness);
            if (!dashed && !fractional)
                return;
            var css = System.FormattableString.Invariant($"* {{ border-width: {border.StrokeThickness}px; border-style: {(dashed ? "dashed" : "solid")}; }}");
            var provider = Gtk.CssProvider.New();
            provider.LoadFromString(css);
            native.GetStyleContext().AddProvider(provider, Gtk.Constants.STYLE_PROVIDER_PRIORITY_APPLICATION + 10);
        }
        BorderHandler.Mapper.AppendToMapping(nameof(Microsoft.Maui.IBorderView.StrokeThickness), BorderCss);
        BorderHandler.Mapper.AppendToMapping(nameof(Microsoft.Maui.IBorderView.StrokeDashPattern), BorderCss);
    }

    static readonly Dictionary<string, (string Family, int Weight)> Families = new()
    {
        ["Geist400"] = ("Geist", 400), ["Geist500"] = ("Geist", 500), ["Geist600"] = ("Geist", 600), ["Geist700"] = ("Geist", 700),
        ["GeistMono400"] = ("Geist Mono", 400), ["GeistMono500"] = ("Geist Mono", 500), ["GeistMono600"] = ("Geist Mono", 600),
    };
}
