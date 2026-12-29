using System.Text.Json;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Design.Generated;

namespace Saffron.App.Linux;

/// <summary>
/// Compiled only with SAFFRON_FIDELITY_HOOKS. Feature 0050, AC-4 (issue #21): what each fade of the app paints. A colour of its own is laid under each, so that a fade that paints
/// nothing, and one that paints a solid colour, both fail: its clear end must show what is under it, and its other end the colour it fades to.
/// </summary>
public sealed partial class Gtk4Shell
{
    // An end's pixel is a 48th of the way in from it: at most 5 of 255 steps, and one for rounding.
    private const int FadeSteps = 6;

    private static readonly (string Id, string Role, Func<SaffronPalette, Color> Colour, bool ClearAtLeft)[] Fades =
    [
        ("fade:diff right", "term-bg", palette => palette.TermBg, true),
        ("fade:strip left", "surface-alt", palette => palette.SurfaceAlt, false),
        ("fade:strip right", "surface-alt", palette => palette.SurfaceAlt, true),
        ("fade:tabs left", "term-bg", palette => palette.TermBg, false),
        ("fade:tabs right", "term-bg", palette => palette.TermBg, true),
    ];

    // Only then is there something of another colour under them to sample.
    private static bool _laidUnderFades;

    private static async Task LayUnderFadesAsync(Page page)
    {
        _laidUnderFades = true;
        foreach (Border fade in ((IVisualTreeElement)page).GetVisualTreeDescendants().OfType<Border>().Where(border => Fades.Any(known => known.Id == DesignId.GetId(border))).ToArray())
        {
            if (fade.Parent is Grid grid)
            {
                BoxView under = new() { WidthRequest = fade.WidthRequest, HorizontalOptions = fade.HorizontalOptions, InputTransparent = true };
                under.SetDynamicResource(BoxView.ColorProperty, "Color.Danger");
                Grid.SetRow(under, Grid.GetRow(fade));
                Grid.SetColumn(under, Grid.GetColumn(fade));

                // The backend draws an inserted child last whatever its place, so the fade is put back after it.
                grid.Remove(fade);
                grid.Add(under);
                grid.Add(fade);
            }
        }

        await Task.Delay(SettleTime);
    }

    private static void WriteFades(Utf8JsonWriter json, Dictionary<string, Rect> boxes, SaffronPalette palette)
    {
        foreach ((string id, string role, Func<SaffronPalette, Color> colour, bool clearAtLeft) in Fades)
        {
            if (_laidUnderFades && boxes.TryGetValue(id, out Rect box))
            {
                WriteEnd(json, id, "danger, under its clear end", palette.Danger, clearAtLeft ? box.Left : box.Right - 1, box.Center.Y);
                WriteEnd(json, id, role, colour(palette), clearAtLeft ? box.Right - 1 : box.Left, box.Center.Y);
            }
        }
    }

    private static void WriteEnd(Utf8JsonWriter json, string id, string role, Color colour, double x, double y)
    {
        json.WriteStartObject();
        json.WriteString("id", id);
        json.WriteString("role", role);
        json.WriteString("expected", Hex(colour));
        json.WriteNumber("x", Math.Round(x));
        json.WriteNumber("y", Math.Round(y));
        json.WriteNumber("within", FadeSteps);
        json.WriteEndObject();
    }
}
